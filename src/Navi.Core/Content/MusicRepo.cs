using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Navi.Core.Util;

namespace Navi.Core.Content
{
    /// <summary>
    /// A music service as the pages see it: its id, name and what it offers now. Never the plugin itself
    /// (<see cref="MusicRepo"/> acts for it: play, controls, seek, queue, devices); one per plugin, so pages may compare them.
    /// </summary>
    public sealed class MusicSource
    {
        /// <summary>The plugin behind it: the repository's only (internal; pages live in another assembly).</summary>
        internal IMusicService Plugin { get; }

        internal MusicSource(IMusicService plugin) { Plugin = plugin; }

        public string Id => Plugin.Id;
        public string Name => Plugin.Name;
        /// <summary>What it offers now (a service that is not ready offers nothing).</summary>
        public IReadOnlyCollection<MusicFeature> Features => Plugin.Features;
    }

    /// <summary>A music item and the service it comes from (several services may be ready at once).</summary>
    public sealed class MusicEntry
    {
        public MusicSource Service { get; }
        public MusicItem Item { get; }
        public MusicEntry(MusicSource service, MusicItem item) { Service = service; Item = item; }
    }

    /// <summary>What plays now and on which service; [At] the uptime of the answer (the page runs the progress on from there).</summary>
    public sealed class MusicNow
    {
        public MusicSource Service { get; }
        public NowPlaying Np { get; }
        public long At { get; }
        public MusicNow(MusicSource service, NowPlaying np, long at) { Service = service; Np = np; At = at; }

        /// <summary>The position now, estimated from the answer while it plays.</summary>
        public long PositionMs() => PositionMs(Idle.Clock());

        public long PositionMs(long now) =>
            Np.Playing ? Math.Min(Np.ProgressMs + (now - At), Math.Max(Np.DurationMs, Np.ProgressMs)) : Np.ProgressMs;
    }

    /// <summary>One look at the music (Start's card): what plays now, else what played last ([Last], null = nothing known).</summary>
    public sealed class MusicGlance
    {
        public MusicNow Now { get; }
        public MusicEntry Last { get; }
        public MusicGlance(MusicNow now, MusicEntry last) { Now = now; Last = last; }
    }

    /// <summary>
    /// The music for the pages (Android's content/MusicRepo.kt; docs/design.md → layers): UI-free, every ready
    /// <see cref="IMusicService"/> merged (Spotify today), or one of them (<see cref="Selected"/>, the
    /// Musik page's service switch). It is the only place that picks among the services (<see cref="PluginRegistry.MusicServices"/> only
    /// lists them; with ui.demo and none ready, the demo one): the pages, Start's card, the background music's "never
    /// over other music" and the API ask here. Library requests run on worker threads (<see cref="Bg.Io"/>) and answer on
    /// the main thread; playback (play, controls, seek, shuffle, device) starts on <see cref="Bg.Flows"/>, so a service
    /// that first wakes its player never holds up the io threads. Library lists are cached for <see cref="TtlMs"/>
    /// (<see cref="AsyncCache"/>, at most <see cref="MaxEntries"/>); what plays is asked only while a page watches it
    /// (<see cref="Watch"/>: every <see cref="PollMs"/>, not after <see cref="Idle.IdleMs"/> without a key).
    /// </summary>
    public static partial class MusicRepo
    {
        const string Tag = "NaviMusic";
        const long TtlMs = 5 * 60_000L;
        const long PollMs = 5_000L;
        const int MaxEntries = 120;
        /// <summary>Items per request (Spotify's limit).</summary>
        public const int Page = 50;

        static readonly AsyncCache cache = new AsyncCache(Tag, TtlMs, MaxEntries);

        static string selected;

        /// <summary>The chosen service's id (the switch on the Musik page), null = all merged.</summary>
        public static string Selected
        {
            get => selected;
            set { if (value != selected) { selected = value; cache.Drop(); } }
        }

        /// <summary>
        /// The ready services (<see cref="PluginRegistry.MusicServices"/>; the demo one with ui.demo), for the repositories
        /// and the API. Pages get them as <see cref="Sources"/>. Cheap, any thread.
        /// </summary>
        public static IReadOnlyList<IMusicService> Services() => PluginRegistry.MusicServices().Where(s => s.Status().Ready).ToList();

        /// <summary>The ready services as the pages see them. Cheap, any thread.</summary>
        public static IReadOnlyList<MusicSource> Sources() => Services().Select(SourceOf).ToList();

        /// <summary>Some music service is ready. Cheap, any thread.</summary>
        public static bool Ready() => Services().Count > 0;

        /// <summary>[item] of service [s] as the pages get it (search hits).</summary>
        public static MusicEntry Entry(IMusicService s, MusicItem item) => new MusicEntry(SourceOf(s), item);

        /// <summary>One <see cref="MusicSource"/> per plugin (made on any thread: the library lists are built on workers).</summary>
        static readonly ConditionalWeakTable<IMusicService, MusicSource> sourceOf = new ConditionalWeakTable<IMusicService, MusicSource>();

        static MusicSource SourceOf(IMusicService s) => sourceOf.GetValue(s, p => new MusicSource(p));

        /// <summary>
        /// While no music service is ready: how the first one stands (the pages' status views, the API), else null; null
        /// too when there is none at all. Cheap.
        /// </summary>
        public static AreaStatus ToConnect()
        {
            var all = PluginRegistry.MusicServices();
            return all.Count > 0 && all.All(s => !s.Status().Ready) ? AreaStatus.Of(all[0]) : null;
        }

        static long warmedAt;
        const long WarmMs = 60_000L;

        /// <summary>
        /// A Musik view shows: every ready service gets its player ready without showing anything, on a worker thread, at
        /// most once per <see cref="WarmMs"/>, so the first ▷ does not wait for it.
        /// </summary>
        public static void WarmUp()
        {
            long t = Idle.Clock();
            if (warmedAt != 0 && t - warmedAt < WarmMs) return;
            warmedAt = t;
            foreach (var s in Services())
                Bg.Flows.StartNew(async () =>
                {
                    try { await s.WarmUp().ConfigureAwait(false); }
                    catch (Exception e) { PluginRegistry.Log(Tag + ": warm up " + s.Id + ": " + e.Message); }
                });
        }

        /// <summary>How many [kind] items the services in scope have ("42 Alben"), or -1 when one of them cannot tell; [cb] main thread.</summary>
        public static void Count(MusicKind kind, Action<int> cb)
        {
            var svcs = Scope();
            cache.Get<int?>("count:" + kind + ":" + Ids(svcs), n => cb(n ?? -1), async () =>
            {
                int sum = 0;
                foreach (var s in svcs)
                {
                    int n = await s.Count(kind).ConfigureAwait(false);
                    if (n < 0) { sum = -1; break; }
                    sum += n;
                }
                return sum;
            });
        }

        /// <summary>Memory is short: every cached list goes.</summary>
        public static void Trim() => cache.Drop();

        /// <summary>Whose lists are cached: every music service's id, ready state and account (<see cref="IMusicService.AccountId"/>).</summary>
        static string accounts;

        /// <summary>
        /// Drops the cached lists (and what played) when the music accounts changed: another Spotify login, a service that
        /// became ready or stopped being so. Cheap (config and status reads); the Musik pages check when they show.
        /// </summary>
        public static void CheckAccounts()
        {
            var k = string.Join(",", PluginRegistry.MusicServices().Select(s => s.Id + ":" + s.Status().Ready + ":" + s.AccountId));
            if (k == accounts) return;
            if (accounts != null) { cache.Drop(); Now = null; PluginRegistry.Log(Tag + ": music accounts changed: cached lists dropped"); }
            accounts = k;
        }

        /// <summary>The services the page shows now (the selected one, else all).</summary>
        public static IReadOnlyList<IMusicService> Scope()
        {
            var all = Services();
            var one = all.Where(s => s.Id == selected).ToList();
            return one.Count > 0 ? one : all;
        }

        /// <summary>What some service in scope offers (the page's tabs).</summary>
        public static ISet<MusicFeature> Features() => new HashSet<MusicFeature>(Scope().SelectMany(s => s.Features));

        /// <summary>
        /// Why the last request failed (UI language, <see cref="Net.Errors.Text"/>), null after one that answered (Tizen:
        /// Musik shows it in its status view). Main thread.
        /// </summary>
        public static string LastError => cache.LastError;

        /// <summary>One page of albums, artists, playlists or stations of every service in scope, merged in service order (null: not read).</summary>
        public static void List(MusicFeature feature, int start, int limit, Action<IReadOnlyList<MusicEntry>> cb)
        {
            var svcs = Scope();
            cache.Get<IReadOnlyList<MusicEntry>>("list:" + feature + ":" + start + ":" + limit + ":" + Ids(svcs), cb, async () =>
            {
                var all = new List<MusicEntry>();
                foreach (var s in svcs)
                {
                    if (!s.Features.Contains(feature)) continue;
                    IReadOnlyList<MusicItem> items;
                    switch (feature)
                    {
                        case MusicFeature.Albums: items = await s.Albums(start, limit).ConfigureAwait(false); break;
                        case MusicFeature.Artists: items = await s.Artists(start, limit).ConfigureAwait(false); break;
                        case MusicFeature.Playlists: items = await s.Playlists(start, limit).ConfigureAwait(false); break;
                        case MusicFeature.Stations: items = start == 0 ? await s.Stations().ConfigureAwait(false) : new MusicItem[0]; break;
                        default: items = new MusicItem[0]; break;
                    }
                    all.AddRange(items.Select(i => Entry(s, i)));
                }
                return all;
            });
        }

        /// <summary>One page of an album's or playlist's tracks.</summary>
        public static void Tracks(MusicEntry e, int start, int limit, Action<IReadOnlyList<MusicEntry>> cb) =>
            cache.Get<IReadOnlyList<MusicEntry>>("tracks:" + e.Service.Id + ":" + e.Item.Uri + ":" + start + ":" + limit, cb, async () =>
                (await e.Service.Plugin.Tracks(e.Item, start, limit).ConfigureAwait(false)).Select(i => new MusicEntry(e.Service, i)).ToList());

        /// <summary>An artist's page; [e] may also be a track or album (its first artist).</summary>
        public static void Artist(MusicEntry e, Action<ArtistPage> cb) =>
            cache.Get("artist:" + e.Service.Id + ":" + (e.Item.ArtistUri ?? e.Item.Uri), cb, () => e.Service.Plugin.Artist(e.Item));

        /// <summary>Plays [e] (its container continues), on the service's preferred device; [cb] gets an error text or null.</summary>
        public static void Play(MusicEntry e, Action<string> cb = null) => Perform(cb, () => e.Service.Plugin.Play(e.Item));

        /// <summary>Plays [e] (an album or playlist) shuffled: shuffle on, then the container; [cb] gets an error text or null.</summary>
        public static void Shuffle(MusicEntry e, Action<string> cb = null) => Perform(cb, async () =>
        {
            var p = e.Service.Plugin;
            await p.Shuffle(true).ConfigureAwait(false);
            await p.Play(e.Item).ConfigureAwait(false);
        });

        public static void Control(MusicSource s, MusicControl action, Action<string> cb = null) => Perform(cb, () => s.Plugin.Control(action));

        public static void Seek(MusicSource s, long ms, Action<string> cb = null) => Perform(cb, () => s.Plugin.Seek(ms));

        /// <summary>The output devices of [src] (the music player's Audioausgabe); null when they could not be asked.</summary>
        public static void Devices(MusicSource src, Action<IReadOnlyList<MusicDevice>> cb) => Bg.Io.StartNew(async () =>
        {
            IReadOnlyList<MusicDevice> list;
            try { list = await src.Plugin.Devices().ConfigureAwait(false); }
            catch (Exception e) { PluginRegistry.Log(Tag + ": devices: " + e.Message); list = null; }
            Bg.Post(() => cb(list));
        });

        /// <summary>Moves playback on [src] to [deviceId]; [cb] gets an error text or null.</summary>
        public static void Transfer(MusicSource src, string deviceId, Action<string> cb = null) => Perform(cb, () => src.Plugin.Transfer(deviceId));

        /// <summary>What plays after the current track (not cached: it changes with every track).</summary>
        public static void Queue(MusicSource s, Action<IReadOnlyList<MusicEntry>> cb) => Bg.Io.StartNew(async () =>
        {
            IReadOnlyList<MusicEntry> q;
            try { q = (await s.Plugin.Queue().ConfigureAwait(false)).Select(i => new MusicEntry(s, i)).ToList(); }
            catch (Exception e) { PluginRegistry.Log(Tag + ": queue: " + e.Message); q = null; }
            Bg.Post(() => cb(q));
        });

        /// <summary>Whether [e] plays live (a station: no seeking, no queue).</summary>
        public static bool Live(MusicItem e) => e?.Kind == MusicKind.Station;

        // ---- what plays: polled only while someone watches -----------------------------------------------------------

        static readonly List<KeyValuePair<object, Action<MusicNow>>> watchers = new List<KeyValuePair<object, Action<MusicNow>>>();
        static volatile MusicNow now;
        static bool asking;
        /// <summary>Asked again as soon as the running request is answered (a control's refresh came while it ran).</summary>
        static bool again;
        /// <summary>
        /// Counts playback requests (at their start and at their end): an answer to a question asked before the latest one
        /// describes what played until then and is dropped.
        /// </summary>
        static int gen;
        static IDisposable pollTimer, soonTimer;

        /// <summary>The last answer about what plays (the main thread writes; the API reads it to pick a service).</summary>
        public static MusicNow Now { get => now; private set => now = value; }

        /// <summary>
        /// [cb] gets what plays now (at once with the last answer, then every 5 s while a key was pressed in the last 10
        /// minutes, <see cref="Idle"/>) until <see cref="Unwatch"/>.
        /// </summary>
        public static void Watch(object owner, Action<MusicNow> cb)
        {
            watchers.RemoveAll(w => Equals(w.Key, owner));
            watchers.Add(new KeyValuePair<object, Action<MusicNow>>(owner, cb));
            cb(now);
            Cancel(ref pollTimer);
            Poll();
        }

        public static void Unwatch(object owner)
        {
            watchers.RemoveAll(w => Equals(w.Key, owner));
            if (watchers.Count == 0) { Cancel(ref pollTimer); Cancel(ref soonTimer); }
        }

        /// <summary>Asks again soon (after a control: the real state follows the optimistic one).</summary>
        public static void RefreshSoon()
        {
            Cancel(ref pollTimer);
            Cancel(ref soonTimer);
            soonTimer = MainTimer.After(700, Soon);
        }

        /// <summary>The refresh after a control: asked even while an older question runs (then right after its answer).</summary>
        static void Soon()
        {
            soonTimer = null;
            if (watchers.Count == 0) return;
            Ask(queue: true);
            Cancel(ref pollTimer);
            pollTimer = MainTimer.After(PollMs, Poll);
        }

        static void Poll()
        {
            pollTimer = null;
            if (watchers.Count == 0) return;
            // Idle: no request; the tick stays (no network), so the first key after a long pause asks within 5 s.
            if (!Idle.IsIdle()) Ask();
            pollTimer = MainTimer.After(PollMs, Poll);
        }

        static void Cancel(ref IDisposable timer)
        {
            timer?.Dispose();
            timer = null;
        }

        static void Ask(bool queue = false)
        {
            if (asking) { if (queue) again = true; return; }
            asking = true;
            again = false;
            int g = gen;
            var svcs = Services();
            Run(() => LookAt(svcs), new Look(null, false)).ContinueWith(t =>
            {
                var answer = t.Result.Now;
                Bg.Post(() =>
                {
                    asking = false;
                    // Asked before the latest play or control request: what played until then, not now.
                    if (g == gen)
                    {
                        now = answer;
                        foreach (var w in watchers.ToList()) w.Value(answer);
                    }
                    if (again && watchers.Count > 0) Ask();
                });
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        /// <summary>
        /// One look for Start's card (not polled: the card asks at its own rhythm): what plays, else what played last.
        /// [cb] on the main thread; null when no service answered (offline: the card keeps what it shows).
        /// </summary>
        public static void Glance(Action<MusicGlance> cb)
        {
            var svcs = Services();
            if (svcs.Count == 0) { cb(new MusicGlance(null, null)); return; }
            int g = gen;
            Run(async () =>
            {
                var l = await LookAt(svcs).ConfigureAwait(false);
                MusicEntry last = null;
                if (l.Now == null && l.Answered)
                    foreach (var s in svcs)
                    {
                        try { var item = (await s.RecentlyPlayed(1).ConfigureAwait(false)).FirstOrDefault(); if (item != null) { last = Entry(s, item); break; } }
                        catch (Exception) { }
                    }
                return (l, last);
            }, (new Look(null, false), (MusicEntry)null)).ContinueWith(t =>
            {
                var (l, last) = t.Result;
                Bg.Post(() =>
                {
                    if (!l.Answered) { cb(null); return; }
                    if (g == gen) now = l.Now;
                    cb(new MusicGlance(l.Now, last));
                });
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        /// <summary>Whether music plays on any ready service (any device of the account). Network; off the main thread.</summary>
        public static async Task<bool> PlayingBlocking() => (await LookAt(Services()).ConfigureAwait(false)).Now?.Np.Playing == true;

        /// <summary>What plays now (the same rule as the pages). Network; off the main thread (the API).</summary>
        public static async Task<MusicNow> NowBlocking() => (await LookAt(Services()).ConfigureAwait(false)).Now;

        /// <summary>
        /// The service an action is for (the API): [id] when given, else the one that played at the last answer, else the
        /// first ready one. Cheap, any thread.
        /// </summary>
        public static IMusicService Service(string id = null)
        {
            var all = Services();
            if (!string.IsNullOrEmpty(id)) return all.FirstOrDefault(s => s.Id == id);
            var playing = now?.Service.Id;
            return (playing != null ? all.FirstOrDefault(s => s.Id == playing) : null) ?? all.FirstOrDefault();
        }

        sealed class Look
        {
            public readonly MusicNow Now;
            public readonly bool Answered;
            public Look(MusicNow now, bool answered) { Now = now; Answered = answered; }
        }

        /// <summary>
        /// The one rule for "what plays" over several services: the first that plays, else the first that has something.
        /// [Answered] false when every service failed (offline). Network.
        /// </summary>
        static async Task<Look> LookAt(IReadOnlyList<IMusicService> svcs)
        {
            MusicNow first = null;
            bool answered = false;
            foreach (var s in svcs)
            {
                NowPlaying np;
                try { np = await s.NowPlaying().ConfigureAwait(false); answered = true; }
                catch (Exception e) { PluginRegistry.Log(Tag + ": now playing " + s.Id + ": " + e.Message); np = null; }
                if (np == null) continue;
                var n = new MusicNow(SourceOf(s), np, Idle.Clock());
                if (np.Playing) return new Look(n, true);
                if (first == null) first = n;
            }
            return new Look(first, answered);
        }

        // ---- plumbing -------------------------------------------------------------------------------------------------

        static void Perform(Action<string> cb, Func<Task> block)
        {
            gen++;
            Bg.Flows.StartNew(async () =>
            {
                string err = null;
                try { await block().ConfigureAwait(false); }
                catch (Exception e) { PluginRegistry.Log(Tag + ": music: " + e.Message); err = Net.Errors.Text(e); }
                Bg.Post(() => { gen++; cb?.Invoke(err); RefreshSoon(); });
            });
        }

        /// <summary>[block] started on an io thread; [fallback] when it throws anyway.</summary>
        static Task<T> Run<T>(Func<Task<T>> block, T fallback) =>
            Bg.Io.StartNew(block).Unwrap().ContinueWith(t => t.Status == TaskStatus.RanToCompletion ? t.Result : fallback, TaskContinuationOptions.ExecuteSynchronously);

        static string Ids(IEnumerable<IMusicService> svcs) => string.Join(",", svcs.Select(s => s.Id));
    }
}
