using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using Navi.Core.Util;

namespace Navi.Core.Content
{
    /// <summary>
    /// The repositories' one cache of answers (Android's content/AsyncCache.kt; docs/design.md → layers). <see cref="Get"/>
    /// starts a request on a worker thread (<see cref="Bg.Io"/> unless told otherwise) and answers on the main thread;
    /// callers of a key whose request is under way wait for that one (one request per key), a fresh answer (ttlMs) comes at
    /// once. At most max answers are kept, the least used go first. <see cref="Drop()"/> forgets answers and counts a
    /// generation: an answer to a request asked before it is handed to its callers but not cached (a "Weiterschauen" from
    /// before playback must not stay for minutes). Main thread only.
    ///
    /// Keys carry their kind as a prefix ("details:&lt;id&gt;"), so one key always holds one type of answer.
    ///
    /// Tizen: callers wait at most [limitMs] (<see cref="LimitMs"/>) for a request; then they get the failure ("no answer
    /// in time"), and an answer that still comes is cached for the next caller. The plugins' own time limits end their
    /// requests sooner; this is the guarantee that no page waits for good. <see cref="LastError"/> says why the last request
    /// failed, for the pages' status views.
    /// </summary>
    public sealed class AsyncCache
    {
        sealed class Entry
        {
            public readonly object Value;
            public readonly long At;
            public Entry(object value, long at) { Value = value; At = at; }
        }

        readonly string tag;
        readonly long ttlMs;
        readonly int max;
        readonly Action<Action> main;
        readonly Func<long> clock;
        readonly long limitMs;

        /// <summary>Access-ordered: the first node is the least used answer, the first to go when there are more than max.</summary>
        readonly LinkedList<KeyValuePair<string, Entry>> order = new LinkedList<KeyValuePair<string, Entry>>();
        readonly Dictionary<string, LinkedListNode<KeyValuePair<string, Entry>>> cache = new Dictionary<string, LinkedListNode<KeyValuePair<string, Entry>>>();
        readonly Dictionary<string, List<Action<object>>> pending = new Dictionary<string, List<Action<object>>>();
        int gen;

        /// <summary>The longest wait for a request (real time): a page's whole call, above every plugin's own limits.</summary>
        public const long LimitMs = 20_000L;

        /// <param name="main">Where answers are handed on: the main thread (<see cref="Bg.Post"/>; checks run them inline).</param>
        /// <param name="clock">Uptime in ms (<see cref="Idle.Clock"/>; checks move it by hand).</param>
        /// <param name="limitMs">How long callers wait for a request (real time; 0 = for ever).</param>
        public AsyncCache(string tag, long ttlMs, int max, Action<Action> main = null, Func<long> clock = null, long limitMs = LimitMs)
        {
            this.tag = tag;
            this.ttlMs = ttlMs;
            this.max = max;
            this.main = main != null ? main : new Action<Action>(Bg.Post);
            this.clock = clock != null ? clock : () => Idle.Clock();
            this.limitMs = limitMs;
        }

        /// <summary>
        /// Why the last request failed, in the UI language (<see cref="Net.Errors.Text"/>; ran out of time: "no answer in
        /// time"); null after one that succeeded. Main thread: set just before the failed request's callers are told.
        /// </summary>
        public string LastError { get; private set; }

        /// <summary>
        /// [cb] gets the answer for [key] (default = failed, or the request's own null): a fresh cached one at once, else
        /// [block]'s, started on [executor] (default <see cref="Bg.Io"/>). [force] asks again even when a fresh answer is cached.
        /// </summary>
        public void Get<T>(string key, Action<T> cb, Func<Task<T>> block, bool force = false, Action<Action> executor = null)
        {
            long now = clock();
            if (!force && Lookup(key) is Entry e && now - e.At < ttlMs) { cb(As<T>(e.Value)); return; }
            Action<object> waiter = v => cb(As<T>(v));
            if (pending.TryGetValue(key, out var waiting)) { waiting.Add(waiter); return; }
            pending[key] = new List<Action<object>> { waiter };
            int g = gen;
            var callers = pending[key];
            // 0 = under way; 1 = answered or ran out (whoever comes first tells the callers).
            int told = 0;
            (executor ?? Io)(() =>
            {
                Task<T> task;
                try { task = block() ?? Task.FromException<T>(new InvalidOperationException("no request")); }
                catch (Exception ex) { task = Task.FromException<T>(ex); }
                var limit = limitMs > 0 && !task.IsCompleted ? new CancellationTokenSource() : null;
                if (limit != null)
                    Task.Delay(TimeSpan.FromMilliseconds(limitMs), limit.Token).ContinueWith(_ =>
                    {
                        if (Interlocked.Exchange(ref told, 1) != 0) return;
                        PluginRegistry.Log(tag + ": " + Kind(key) + ": no answer in " + limitMs + " ms");
                        main(() => Tell(key, callers, null, Strings.T("net.timeout")));
                    }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                task.ContinueWith(t =>
                {
                    if (limit != null) { limit.Cancel(); limit.Dispose(); }
                    bool ok = t.Status == TaskStatus.RanToCompletion;
                    object v = ok ? (object)t.Result : null;
                    if (!ok) PluginRegistry.Log(tag + ": " + key + ": " + (t.Exception?.GetBaseException().Message ?? "cancelled"));
                    bool late = Interlocked.Exchange(ref told, 1) != 0;
                    string error = ok ? null : t.Exception != null ? Errors.Text(t.Exception) : Strings.T("common.error");
                    main(() =>
                    {
                        // Asked before a drop (another source, back from playback): handed on, not cached.
                        if (ok && g == gen) Put(key, new Entry(v, clock()));
                        // After its callers were told it ran out: only cached, for the next one.
                        if (!late) Tell(key, callers, v, error);
                    });
                }, TaskContinuationOptions.ExecuteSynchronously);
            });
        }

        /// <summary>Main thread: hands [v] (null and [error] for a failure) to [callers], the waiters of one request for [key].</summary>
        void Tell(string key, List<Action<object>> callers, object v, string error)
        {
            LastError = error;
            // A later request for the key has callers of its own.
            if (pending.TryGetValue(key, out var ws) && ReferenceEquals(ws, callers)) pending.Remove(key);
            foreach (var w in callers)
            {
                long t0 = UiGuard.Start();
                w(v);
                // A page that binds an answer at once (the TV's /diag named only the cache's handler).
                UiGuard.Done(t0, () => tag + " answer " + Kind(key));
            }
        }

        /// <summary>Whether a fresh answer for [key] is cached.</summary>
        public bool Fresh(string key) => Lookup(key) is Entry e && clock() - e.At < ttlMs;

        /// <summary>The last answer for [key], also one that ran out (shown until a new one arrives), or default.</summary>
        public T Last<T>(string key) => Lookup(key) is Entry e ? As<T>(e.Value) : default;

        /// <summary>Forgets every answer (another source, memory short).</summary>
        public void Drop()
        {
            cache.Clear();
            order.Clear();
            gen++;
        }

        /// <summary>Forgets the answers whose key [stale] matches (after a change those answers describe).</summary>
        public void Drop(Func<string, bool> stale)
        {
            foreach (var k in cache.Keys.Where(stale).ToList())
            {
                order.Remove(cache[k]);
                cache.Remove(k);
            }
            gen++;
        }

        static void Io(Action a) => Bg.Io.StartNew(a);

        /// <summary>A key's kind, its prefix ("details" of "details:&lt;id&gt;"): logs name no ids.</summary>
        static string Kind(string key)
        {
            int i = key.IndexOf(':');
            return i < 0 ? key : key.Substring(0, i);
        }

        static T As<T>(object v) => v is T t ? t : default;

        /// <summary>The entry of [key], marked as used now (an access-ordered map's get), or null.</summary>
        Entry Lookup(string key)
        {
            if (!cache.TryGetValue(key, out var node)) return null;
            order.Remove(node);
            order.AddLast(node);
            return node.Value.Value;
        }

        void Put(string key, Entry e)
        {
            if (cache.TryGetValue(key, out var old)) order.Remove(old);
            cache[key] = order.AddLast(new KeyValuePair<string, Entry>(key, e));
            while (cache.Count > max)
            {
                var eldest = order.First;
                order.RemoveFirst();
                cache.Remove(eldest.Value.Key);
            }
        }
    }
}
