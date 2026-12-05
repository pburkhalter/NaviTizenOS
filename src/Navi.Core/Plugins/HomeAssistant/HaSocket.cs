using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;

namespace Navi.Core.Plugins.HomeAssistant
{
    /// <summary>A text-message transport (a WebSocket); the checks use a fake.</summary>
    internal interface IHaWire
    {
        void Send(string text);

        /// <summary>The next message; <see cref="SocketTimeoutException"/> after [timeoutMs] without one, another <see cref="IOException"/> once closed.</summary>
        string Read(int timeoutMs);

        void Close();
    }

    /// <summary>
    /// One shared connection to Home Assistant's WebSocket API (<c>/api/websocket</c>) for everything that is not a single
    /// action: live states (<see cref="Watch"/>, <c>subscribe_entities</c> with compact diffs), one-shot states
    /// (<see cref="Snapshot"/>) and registry lists (<see cref="Call"/>). Port of Android's HaSocket.kt.
    ///
    /// It opens on demand on its own thread ("navi-ha"), authenticates with the token and re-subscribes every open watch
    /// after a reconnect (backoff 1 s … 60 s). After the last watch closes it lingers <see cref="Timing.WatchLingerMs"/> (a
    /// page that is hidden and shown again, or the next page, reuses it), after one-shot calls <see cref="Timing.LingerMs"/>
    /// (a page that polls); then the socket thread closes it and nothing runs. Only that thread decides to close, under
    /// [gate] together with clearing [wire], so a watch that attaches meanwhile either keeps the socket or starts a new one
    /// at once. A refused token is not retried until it changes (Home Assistant bans addresses after repeated failed logins).
    ///
    /// Callbacks (<see cref="Watch"/>'s onChange) run on the socket thread and must not block; the waiting calls fail there.
    /// Tizen: the socket thread blocks on its wire (as Android's); callers wait without holding a thread (Android's
    /// <c>lock.wait</c> is <see cref="Signal"/>'s task for them), so a slow home never ties up the thread pool that the
    /// network's own completions need.
    /// </summary>
    internal sealed partial class HaSocket
    {
        public sealed class Endpoint
        {
            public readonly string Url, Token;
            public Endpoint(string url, string token) { Url = url; Token = token; }
        }

        public sealed class Timing
        {
            public readonly int ConnectMs, ReadMs;
            public readonly long IdlePingMs, PongMs, LingerMs, WatchLingerMs;
            public readonly Func<int, long> BackoffMs;

            public Timing(int connectMs = 5_000, int readMs = 10_000, long idlePingMs = 50_000, long pongMs = 15_000, long lingerMs = 30_000,
                long watchLingerMs = 3_000, Func<int, long> backoffMs = null)
            {
                ConnectMs = connectMs; ReadMs = readMs; IdlePingMs = idlePingMs; PongMs = pongMs; LingerMs = lingerMs; WatchLingerMs = watchLingerMs;
                BackoffMs = backoffMs ?? (n => Math.Min(60_000L, 1_000L << Math.Min(n - 1, 6)));
            }
        }

        /// <summary>A command's answer: its <c>result</c>, or the error text.</summary>
        public sealed class Reply
        {
            public readonly object Result;
            public readonly string Error;
            public Reply(object result, string error) { Result = result; Error = error; }
        }

        /// <summary>The token was refused; nothing is retried until it changes.</summary>
        public sealed class AuthRejected : IOException
        {
            public AuthRejected() : base("auth_invalid") { }
        }

        readonly Func<Endpoint> endpoint;
        readonly Func<Endpoint, IHaWire> open;
        /// <summary>Maps an entity (with every raw state the watch holds, e.g. a light group's members) for Navi.</summary>
        readonly Func<string, IReadOnlyDictionary<string, RawState>, EntityState> mapper;
        readonly Timing timing;
        readonly Action<string> log;

        /// <summary>Android's <c>lock</c>: guards the connection state below.</summary>
        readonly object gate = new object();
        readonly object sendLock = new object();
        /// <summary>Completed and replaced by every <see cref="Signal"/>: what a caller awaits instead of <c>lock.wait</c>.</summary>
        TaskCompletionSource<bool> changed = NewSignal();
        IHaWire wire;
        int gen;
        volatile Thread thread;
        int nextId = 1;
        readonly Dictionary<int, Action<Reply>> replies = new Dictionary<int, Action<Reply>>();
        readonly Dictionary<int, Action<Dictionary<string, object>>> events = new Dictionary<int, Action<Dictionary<string, object>>>();
        readonly List<Watcher> watches = new List<Watcher>();
        int waiting;
        /// <summary>Until then the socket stays open without users (see <see cref="Timing.LingerMs"/>, <see cref="Timing.WatchLingerMs"/>).</summary>
        long lingerUntil = long.MinValue;
        int failedAttempts;
        bool backingOff;
        bool kick;
        IOException lastError;
        /// <summary>Written under [gate]; read without it by <see cref="Refused"/> (status, any thread).</summary>
        volatile string rejectedToken;
        volatile bool unitKnown;
        volatile string unit = "°C";

        public HaSocket(Func<Endpoint> endpoint, Func<Endpoint, IHaWire> open, Func<string, IReadOnlyDictionary<string, RawState>, EntityState> mapper,
            Timing timing = null, Action<string> log = null)
        {
            this.endpoint = endpoint; this.open = open; this.mapper = mapper; this.timing = timing ?? new Timing(); this.log = log ?? (_ => { });
        }

        /// <summary>The home's temperature unit (<c>get_config</c> → unit_system.temperature), asked on connecting until known.</summary>
        public string Unit => unit;

        public bool OnSocketThread => Thread.CurrentThread == thread;

        /// <summary>Connected and authenticated (for the checks and status).</summary>
        public bool Connected { get { lock (gate) return wire != null; } }

        /// <summary>Whether Home Assistant refused [token] (<c>auth_invalid</c>); it is not tried again until the token changes.</summary>
        public bool Refused(string token) => rejectedToken == token;

        // ---- public operations --------------------------------------------------------------------------------------

        /// <summary>Pushes every change of [ids] to [onChange] (socket thread) until the handle is disposed. Never waits for the home.</summary>
        public IDisposable Watch(IEnumerable<string> ids, Action<EntityState> onChange)
        {
            var x = new Watcher(this, ids, onChange);
            Attach(x, wake: true);
            return x;
        }

        /// <summary>
        /// The raw states of [ids] (plus the members of light groups among them) from one short subscription. Throws
        /// <see cref="IOException"/> when Home Assistant cannot be reached in [timeoutMs] (fails at once while reconnecting).
        /// </summary>
        public Task<Dictionary<string, RawState>> Snapshot(IEnumerable<string> ids, int timeoutMs)
        {
            if (OnSocketThread) throw new IOException("blocking call on the socket thread");
            return Session(timeoutMs, async (w, deadline) =>
            {
                var x = new Watcher(this, ids, null);
                Attach(x, wake: false);
                try
                {
                    while (true)
                    {
                        Task signal;
                        long rem;
                        lock (gate)
                        {
                            if (x.Ready) break;
                            if (x.Error != null) throw new IOException("Home Assistant: " + x.Error);
                            if (wire == null) throw lastError ?? Lost();
                            rem = deadline - Now();
                            if (rem <= 0) throw new SocketTimeoutException("Home Assistant: no answer");
                            signal = changed.Task;
                        }
                        await Await(signal, rem).ConfigureAwait(false);
                    }
                }
                finally { x.Dispose(); }
                return x.Copy();
            });
        }

        /// <summary>States the open watches already hold for all of [ids] (no network), else null.</summary>
        public Dictionary<string, EntityState> Cached(IEnumerable<string> ids)
        {
            List<Watcher> live;
            lock (gate)
            {
                if (wire == null) return null;
                live = watches.Where(w => w.Ready && w.SubscribedGen == gen).ToList();
            }
            var outp = new Dictionary<string, EntityState>();
            foreach (var id in ids)
            {
                var st = live.Select(w => w.Last(id)).FirstOrDefault(s => s != null);
                if (st == null) return null;
                outp[id] = st;
            }
            return outp;
        }

        /// <summary>The raw state of [id] if an open watch holds it (a copy), else null.</summary>
        public RawState CachedRaw(string id)
        {
            List<Watcher> live;
            lock (gate)
            {
                if (wire == null) return null;
                live = watches.Where(w => w.Ready && w.SubscribedGen == gen).ToList();
            }
            return live.Select(w => w.Raw(id)).FirstOrDefault(r => r != null);
        }

        /// <summary>Sends [msgs] together (each gets its id) and waits for all their results.</summary>
        public Task<List<Reply>> Call(IReadOnlyList<Dictionary<string, object>> msgs, int timeoutMs)
        {
            if (OnSocketThread) throw new IOException("blocking call on the socket thread");
            return Session(timeoutMs, async (w, deadline) =>
            {
                var outp = new Reply[msgs.Count];
                var ids = new List<int>(msgs.Count);
                try
                {
                    for (int i = 0; i < msgs.Count; i++)
                    {
                        int k = i;
                        ids.Add(Post(w, msgs[i], onReply: r => { lock (gate) { outp[k] = r; Signal(); } }));
                    }
                    while (true)
                    {
                        Task signal;
                        long rem;
                        lock (gate)
                        {
                            if (outp.All(r => r != null)) break;
                            rem = deadline - Now();
                            if (rem <= 0) throw new IOException("Home Assistant: no answer");
                            signal = changed.Task;
                        }
                        await Await(signal, rem).ConfigureAwait(false);
                    }
                }
                finally { lock (gate) foreach (var id in ids) replies.Remove(id); }
                return outp.ToList();
            });
        }

        // ---- connection ---------------------------------------------------------------------------------------------

        static long Now() => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);

        static TaskCompletionSource<bool> NewSignal() => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Under [gate]: Android's <c>lock.notifyAll()</c>: wakes the socket thread's wait and every caller's.</summary>
        void Signal()
        {
            Monitor.PulseAll(gate);
            var s = changed;
            changed = NewSignal();
            s.TrySetResult(true);
        }

        /// <summary>Outside [gate]: until [signal] (taken under it) fires, at most [ms].</summary>
        static async Task Await(Task signal, long ms)
        {
            using (var cts = new CancellationTokenSource())
            {
                await Task.WhenAny(signal, Task.Delay((int)Math.Min(ms, int.MaxValue), cts.Token)).ConfigureAwait(false);
                cts.Cancel();
            }
        }

        /// <summary>Whether anybody needs the socket (under [gate]).</summary>
        bool Wanted() => watches.Count > 0 || waiting > 0 || Now() < lingerUntil;

        /// <summary>Under [gate]: keeps the socket at least [ms] from now.</summary>
        void Linger(long ms) => lingerUntil = Math.Max(lingerUntil, Now() + ms);

        /// <summary>Under [gate].</summary>
        void EnsureThread()
        {
            if (thread != null) return;
            // Below normal: a background thread, like Bg.Io.
            thread = new Thread(Run) { IsBackground = true, Name = "navi-ha", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        /// <summary>Runs [block] with a connected wire; counts as a user of the socket meanwhile.</summary>
        async Task<T> Session<T>(int timeoutMs, Func<IHaWire, long, Task<T>> block)
        {
            long deadline = Now() + timeoutMs;
            int failed;
            lock (gate)
            {
                waiting++;
                Linger(timing.LingerMs);
                EnsureThread();
                // Fails at once while the socket backs off.
                if (wire == null && backingOff)
                {
                    waiting--;
                    throw lastError ?? Lost();
                }
                failed = failedAttempts;
            }
            IHaWire w;
            try { w = await AwaitWire(failed, deadline).ConfigureAwait(false); }
            catch
            {
                lock (gate) waiting--;
                throw;
            }
            try
            {
                return await block(w, deadline).ConfigureAwait(false);
            }
            finally
            {
                lock (gate) { waiting--; Linger(timing.LingerMs); }
            }
        }

        /// <summary>The connected wire, waiting until [deadline]; fails as soon as an attempt after [failed] failed.</summary>
        async Task<IHaWire> AwaitWire(int failed, long deadline)
        {
            while (true)
            {
                Task signal;
                long rem;
                lock (gate)
                {
                    if (wire != null) return wire;
                    if (failedAttempts != failed) throw lastError ?? Lost();
                    rem = deadline - Now();
                    if (rem <= 0) throw new SocketTimeoutException("Home Assistant: no answer");
                    signal = changed.Task;
                }
                await Await(signal, rem).ConfigureAwait(false);
            }
        }

        void Attach(Watcher x, bool wake)
        {
            IHaWire w;
            int g;
            lock (gate)
            {
                watches.Add(x);
                EnsureThread();
                if (wake && wire == null) { kick = true; Signal(); }
                w = wire;
                g = gen;
            }
            if (w != null) x.Subscribe(w, g);
        }

        /// <summary>The connection is gone: worded as a dropped connection in the UI language (<see cref="Errors.Text"/>), the message for the log.</summary>
        static IOException Lost() => new IOException("Home Assistant: connection lost", new EndOfStreamException());

        /// <summary>The socket thread. Tizen: an exception leaving a thread ends the process, so nothing may escape the loop.</summary>
        void Run()
        {
            try { Loop(); }
            catch (Exception e)
            {
                lock (gate)
                {
                    if (thread == Thread.CurrentThread) thread = null;
                    lastError = new IOException(e.GetType().Name + ": " + e.Message, e);
                    failedAttempts++;
                    Signal();
                }
                try { log("stopped: " + e.Message); } catch (Exception) { }
            }
        }

        void Loop()
        {
            int attempt = 0;
            while (true)
            {
                Endpoint ep;
                lock (gate)
                {
                    backingOff = false;
                    kick = false; // this attempt is what a kick asked for
                    if (!Wanted()) { thread = null; Signal(); return; }
                    var e = endpoint();
                    if (e == null || e.Token == rejectedToken)
                    {
                        lastError = e == null ? new IOException(Strings.T("homeassistant.status.no_token")) : (IOException)new AuthRejected();
                        failedAttempts++;
                        thread = null;
                        Signal();
                        return;
                    }
                    ep = e;
                }
                IHaWire w = null;
                IOException error = null;
                bool authed = false, idle = false;
                try
                {
                    w = open(ep);
                    Authenticate(w, ep.Token);
                    authed = true;
                    List<Watcher> list;
                    int g;
                    lock (gate)
                    {
                        wire = w;
                        g = ++gen;
                        attempt = 0;
                        lastError = null;
                        list = watches.ToList();
                        Signal();
                    }
                    log("connected, " + list.Count + " watches");
                    // Answered before the subscriptions' first events (Home Assistant answers in order).
                    if (!unitKnown) PostQuietly(w, new Dictionary<string, object> { ["type"] = "get_config" }, onReply: r =>
                    {
                        var t = (r.Result as Dictionary<string, object>).Obj("unit_system").StrOrNull("temperature");
                        if (t != null) { unit = t; unitKnown = true; }
                    });
                    foreach (var x in list) x.Subscribe(w, g);
                    ReadLoop(w);
                    idle = true;
                }
                catch (AuthRejected e)
                {
                    error = e;
                    lock (gate) rejectedToken = ep.Token;
                    log("token refused");
                }
                catch (IOException e) { error = e; }
                catch (FormatException e) { error = new IOException("bad message: " + e.Message, e); }
                catch (Exception e) { error = new IOException(e.GetType().Name + ": " + e.Message, e); }
                finally
                {
                    try { w?.Close(); } catch (Exception) { }
                    List<Action<Reply>> pending;
                    lock (gate)
                    {
                        if (wire == w) wire = null;
                        if (error != null) lastError = error;
                        if (!authed) failedAttempts++;
                        pending = replies.Values.ToList();
                        replies.Clear();
                        events.Clear();
                        Signal();
                    }
                    var lost = new Reply(null, error?.Message ?? "connection closed");
                    foreach (var cb in pending) try { cb(lost); } catch (Exception) { }
                }
                // Closed because nobody needed it: no failure, no wait (a watch that came meanwhile reconnects at once).
                if (error is AuthRejected || idle) continue;
                lock (gate)
                {
                    if (!Wanted()) continue;
                    attempt++;
                    log((error?.Message ?? "closed") + "; retry #" + attempt);
                    backingOff = true;
                    // A newly opened watch (a page) cuts the wait short.
                    long until = Now() + timing.BackoffMs(attempt);
                    while (!kick && Wanted())
                    {
                        long rem = until - Now();
                        if (rem <= 0) break;
                        Monitor.Wait(gate, (int)Math.Min(rem, int.MaxValue));
                    }
                    kick = false;
                }
            }
        }

        void Authenticate(IHaWire w, string token)
        {
            var hello = Json.Parse(w.Read(timing.ConnectMs)) as Dictionary<string, object>;
            if (hello.StrOrNull("type") != "auth_required") throw new IOException("unexpected " + hello.StrOrNull("type"));
            w.Send(Json.Write(new Dictionary<string, object> { ["type"] = "auth", ["access_token"] = token }));
            var r = Json.Parse(w.Read(timing.ConnectMs)) as Dictionary<string, object>;
            switch (r.StrOrNull("type"))
            {
                case "auth_ok": return;
                case "auth_invalid": throw new AuthRejected();
                default: throw new IOException("unexpected " + r.StrOrNull("type"));
            }
        }

        /// <summary>
        /// Reads until the connection breaks or nobody needs it (returns; [wire] is cleared in the same step, under [gate]);
        /// pings Home Assistant when it has been quiet.
        /// </summary>
        void ReadLoop(IHaWire w)
        {
            long lastMessage = Now();
            long pingAt = 0;
            while (true)
            {
                int wait;
                lock (gate)
                {
                    if (!Wanted()) { if (wire == w) wire = null; Signal(); return; }
                    // Lingering: wake when the linger ends (a frame that has begun is never cut off, see WebSocket).
                    wait = watches.Count > 0 || waiting > 0 ? timing.ReadMs : (int)Math.Max(1L, Math.Min(lingerUntil - Now(), timing.ReadMs));
                }
                string text;
                try
                {
                    text = w.Read(wait);
                }
                catch (SocketTimeoutException)
                {
                    long t = Now();
                    if (pingAt != 0)
                    {
                        if (t - pingAt > timing.PongMs) throw new SocketTimeoutException("no answer to ping");
                    }
                    else if (t - lastMessage > timing.IdlePingMs)
                    {
                        pingAt = t;
                        Post(w, new Dictionary<string, object> { ["type"] = "ping" });
                    }
                    continue;
                }
                lastMessage = Now();
                pingAt = 0;
                var m = Json.Parse(text);
                // Coalesced messages ("[…]") only come when a client asks for them; handled anyway.
                if (m is List<object> batch) batch.ForEachObject(Dispatch);
                else if (m is Dictionary<string, object> one) Dispatch(one);
            }
        }

        void Dispatch(Dictionary<string, object> m)
        {
            int id = (int)m.Long("id", -1);
            switch (m.StrOrNull("type"))
            {
                case "result":
                {
                    Action<Reply> cb;
                    lock (gate) { if (replies.TryGetValue(id, out cb)) replies.Remove(id); }
                    if (cb == null) return;
                    string error = null;
                    if (!m.Bool("success", false))
                    {
                        var e = m.Obj("error");
                        error = e != null ? (e.StrOrNull("code") ?? "null") + ": " + (e.StrOrNull("message") ?? "null") : "failed";
                    }
                    cb(new Reply(m.TryGetValue("result", out var result) ? result : null, error));
                    break;
                }
                case "event":
                {
                    Action<Dictionary<string, object>> cb;
                    lock (gate) events.TryGetValue(id, out cb);
                    if (cb == null) return;
                    var ev = m.Obj("event");
                    if (ev != null) cb(ev);
                    break;
                }
            }
        }

        /// <summary>
        /// Sends [msg] with the next id (Home Assistant wants increasing ids, so numbering and sending happen together).
        /// [onReply] gets its result, [onEvent] the events of a subscription. Throws when [w] is no longer the connection.
        /// </summary>
        int Post(IHaWire w, Dictionary<string, object> msg, Action<Reply> onReply = null, Action<Dictionary<string, object>> onEvent = null)
        {
            lock (sendLock)
            {
                int id = nextId++;
                msg["id"] = id;
                lock (gate)
                {
                    if (wire != w) throw Lost();
                    if (onReply != null) replies[id] = onReply;
                    if (onEvent != null) events[id] = onEvent;
                }
                try
                {
                    w.Send(Json.Write(msg));
                }
                catch (IOException)
                {
                    lock (gate) { replies.Remove(id); events.Remove(id); }
                    throw;
                }
                return id;
            }
        }

        int PostQuietly(IHaWire w, Dictionary<string, object> msg, Action<Reply> onReply = null, Action<Dictionary<string, object>> onEvent = null)
        {
            try { return Post(w, msg, onReply, onEvent); }
            catch (IOException) { return -1; }
        }

        IHaWire WireOf(int g) { lock (gate) return gen == g ? wire : null; }

        static Dictionary<string, object> SubscribeMsg(IEnumerable<string> ids) => new Dictionary<string, object>
        {
            ["type"] = "subscribe_entities",
            ["entity_ids"] = ids.OrderBy(x => x, StringComparer.Ordinal).Cast<object>().ToList(),
        };
    }
}
