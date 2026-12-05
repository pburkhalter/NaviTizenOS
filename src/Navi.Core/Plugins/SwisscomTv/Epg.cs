using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Net;

namespace Navi.Core.Plugins.SwisscomTv
{
    /// <summary>
    /// Swisscom's public TV guide (the port of Android's plugins/swisscomtv Epg.kt): the JSON backend of blue TV
    /// (<c>services.sg101.prd.sctv.ch</c>) or the same API Swisscom runs for Wingo (<c>services.sg101.wingo.winp01.sctv.ch</c>),
    /// no login, Swisscom's channel ids (checked 2026-11-27 for Android's whole preset on both); one instance per host.
    /// Undocumented, so everything fails softly (empty results). Both hosts accept a single cipher the Q60R's libcurl
    /// cannot speak: every request goes through <see cref="DirectHttp"/>.
    ///
    /// - **Broadcasts:** <c>GET &lt;base&gt;/catalog/tv/channels/list/(ids=&lt;id,…&gt;;start=&lt;yyyyMMddHHmm UTC&gt;;end=…;level=minimal)</c>,
    ///   one request per <see cref="Batch"/> channels (the broadcast running at <c>start</c> is included); each broadcast
    ///   keeps its <c>Identifier</c> (<see cref="TvProgram.Id"/>: its page in the operator's app) and names its pictures
    ///   (<c>Content.Nodes.Items</c>, <c>Kind</c> Image): the "Stage" one (else "Landscape") is a still at
    ///   <c>&lt;base&gt;/content/images/&lt;ContentPath&gt;_W1920.jpg</c> (1920 × 1080, only that width; <see cref="Still"/>,
    ///   <see cref="TvProgram.Image"/>). Navi keeps whole hours per
    ///   channel ("slots"); a window asks only for the missing or stale hours (current and future hours older than 5 min;
    ///   the server caches 5 min too), fetched once per hour slot (a second caller waits for the first, ≤ 10 s), and keeps
    ///   <see cref="KeepMs"/> around every window being answered plus the hours around now.
    /// - **Lineup:** <c>GET &lt;base&gt;/portfolio/tv/channels</c> with <c>Accept-Language: de</c> (German-Swiss numbering), ≈ 140 KB
    ///   gzip. Only to find a channel's id by name (phone page, API), at most once a day, kept in memory (Android keeps a
    ///   file; a plugin here has no folder) and read one channel object at a time.
    ///
    /// Personal use on the own TV (Swisscom's legal notice): nothing from it is stored in the repo or passed on.
    /// </summary>
    internal sealed class Epg
    {
        /// <summary>Public channel logos below a host (the artwork the apps show): <c>{id}</c>, <c>{type}</c> (image_7), <c>{size}</c> (W176).</summary>
        public const string LogoPath = "/content/images/tv/channel/{id}_{type}_{size}.png";
        const int Batch = 20;
        const long HourMs = 3_600_000L;
        const long MaxAgeMs = 5 * 60_000L;
        /// <summary>This much of the guide is kept around each window asked for (plus the hours around now).</summary>
        const long KeepMs = 7 * HourMs;
        /// <summary>Now/next look this far ahead.</summary>
        const long NowMs = 3 * HourMs;
        /// <summary>How long a window waits for hours another caller is fetching.</summary>
        const int WaitMs = 10_000;
        const long DayMs = 24 * HourMs;
        /// <summary>A generic client, no device details.</summary>
        static readonly Dictionary<string, string> Headers = Http.Headers(("User-Agent", "Mozilla/5.0"));

        /// <summary>One channel's broadcasts by start, and the hours fetched (hour start → <see cref="Elapsed"/> of the fetch).</summary>
        sealed class Chan
        {
            public readonly SortedDictionary<long, TvProgram> Programs = new SortedDictionary<long, TvProgram>();
            public readonly Dictionary<long, long> Slots = new Dictionary<long, long>();
        }

        readonly Func<long> now;
        readonly Func<string, IDictionary<string, string>, int, Task<Http.Response>> get;
        readonly Action<string> log;

        /// <summary>Guards <see cref="chans"/>, <see cref="loading"/> and <see cref="active"/>; never held during a request.</summary>
        readonly object gate = new object();
        readonly Dictionary<string, Chan> chans = new Dictionary<string, Chan>();
        /// <summary>Channel hours being fetched ("&lt;id&gt;@&lt;hour start&gt;" → the fetch): others wait for it instead of asking too.</summary>
        readonly Dictionary<string, Task> loading = new Dictionary<string, Task>();
        /// <summary>The windows of the calls inside <see cref="Window"/> right now (another call's trim must keep their hours).</summary>
        readonly List<long[]> active = new List<long[]>();
        static readonly Stopwatch Elapsed = Stopwatch.StartNew();

        /// <summary>One lineup download at a time (the guide does not wait for it).</summary>
        readonly System.Threading.SemaphoreSlim lineupGate = new System.Threading.SemaphoreSlim(1, 1);
        volatile IReadOnlyList<TvChannel> lineup;
        long lineupAt;

        /// <param name="root">The backend (a brand's host, or config epgBase); [now] epoch ms; [get] a GET with headers and timeout (checks: a fake).</param>
        public Epg(string root, Action<string> log, Func<long> now = null,
            Func<string, IDictionary<string, string>, int, Task<Http.Response>> get = null)
        {
            Root = (root ?? "").TrimEnd('/');
            this.log = log ?? (_ => { });
            this.now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            this.get = get ?? ((url, h, t) => DirectHttp.Get(url, h, t));
        }

        /// <summary>The backend this guide asks.</summary>
        public string Root { get; }

        static long FloorHour(long t) => t - ((t % HourMs) + HourMs) % HourMs;

        /// <summary>
        /// The broadcasts overlapping [from] … [to] per channel, sorted; fetches the missing or stale hours in batches
        /// (channels that miss the same hours share a request). Hours another caller fetches right now are waited for, not
        /// asked again. A failed request answers with what is known.
        /// </summary>
        public async Task<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>> Window(IReadOnlyList<string> ids, long from, long to)
        {
            long t0 = now();
            long h0 = FloorHour(from);
            long h1 = FloorHour(to) + (to - FloorHour(to) == 0 ? 0 : HourMs);
            var mine = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var mineKeys = new List<string>();
            var others = new List<Task>();
            // (first missing hour << 8 | hours) → ids
            var need = new Dictionary<long, List<string>>();
            var order = new List<long>();
            var win = new[] { from, to };
            lock (gate)
            {
                active.Add(win);
                long at = Elapsed.ElapsedMilliseconds;
                foreach (var id in ids.Distinct())
                {
                    if (!chans.TryGetValue(id, out var c)) chans[id] = c = new Chan();
                    long a = -1, b = -1;
                    for (long h = h0; h < h1; h += HourMs)
                    {
                        bool stale = !c.Slots.TryGetValue(h, out var got) || (h + HourMs > t0 && at - got > MaxAgeMs);
                        if (!stale) continue;
                        if (loading.TryGetValue(id + "@" + h, out var other) && other != mine.Task) others.Add(other);
                        else { if (a < 0) a = h; b = h + HourMs; }
                    }
                    if (a < 0) continue;
                    long k = (a / HourMs << 8) | ((b - a) / HourMs);
                    if (!need.TryGetValue(k, out var list)) { need[k] = list = new List<string>(); order.Add(k); }
                    list.Add(id);
                    for (long h = a; h < b; h += HourMs)
                    {
                        var key = id + "@" + h;
                        if (!loading.ContainsKey(key)) { loading[key] = mine.Task; mineKeys.Add(key); }
                    }
                }
            }
            try
            {
                try
                {
                    foreach (var k in order)
                    {
                        long a = (k >> 8) * HourMs, b = a + (k & 0xFF) * HourMs;
                        var list = need[k];
                        for (int i = 0; i < list.Count; i += Batch)
                        {
                            var chunk = list.Skip(i).Take(Batch).ToList();
                            Dictionary<string, List<TvProgram>> got;
                            try { got = await Download(chunk, a, b).ConfigureAwait(false); }
                            catch (Exception e)
                            {
                                log("swisscomtv: guide: " + e.Message);
                                lock (gate) return Collect(ids, from, to);
                            }
                            long fetched = Elapsed.ElapsedMilliseconds;
                            lock (gate) Store(chunk, a, b, got, fetched);
                        }
                    }
                }
                finally
                {
                    lock (gate) foreach (var key in mineKeys) if (loading.TryGetValue(key, out var t) && t == mine.Task) loading.Remove(key);
                    mine.TrySetResult(true);
                }
                if (others.Count > 0) await Task.WhenAny(Task.WhenAll(others), Task.Delay(WaitMs)).ConfigureAwait(false);
                lock (gate)
                {
                    Trim(t0);
                    return Collect(ids, from, to);
                }
            }
            finally { lock (gate) active.Remove(win); }
        }

        /// <summary>Under <see cref="gate"/>.</summary>
        IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> Collect(IReadOnlyList<string> ids, long from, long to)
        {
            var outp = new Dictionary<string, IReadOnlyList<TvProgram>>();
            foreach (var id in ids)
            {
                if (!chans.TryGetValue(id, out var c)) continue;
                var list = c.Programs.Values.Where(p => p.End > from && p.Start < to).ToList();
                if (list.Count > 0) outp[id] = list;
            }
            return outp;
        }

        /// <summary>Now and next per channel (the window now … now + 3 h).</summary>
        public async Task<IReadOnlyDictionary<string, NowNext>> NowNext(IReadOnlyList<string> ids)
        {
            long t = now();
            var outp = new Dictionary<string, NowNext>();
            foreach (var kv in await Window(ids, t, t + NowMs).ConfigureAwait(false))
            {
                var cur = kv.Value.FirstOrDefault(p => p.Start <= t && t < p.End);
                long after = cur?.End ?? t;
                var next = kv.Value.FirstOrDefault(p => p.Start >= after);
                if (cur != null || next != null) outp[kv.Key] = new NowNext(cur, next);
            }
            return outp;
        }

        /// <summary>
        /// Under <see cref="gate"/>. Keeps <see cref="KeepMs"/> around each window being answered (<see cref="active"/>) and,
        /// always, the hours around [t] that now/next and the guide's start need; the rest is fetched again.
        /// </summary>
        void Trim(long t)
        {
            long lo = t - HourMs, hi = t + NowMs + HourMs;
            bool Kept(long start, long end) => end > lo && start < hi || active.Any(w =>
            {
                long center = (w[0] + w[1]) / 2;
                return end > center - KeepMs / 2 && start < center + KeepMs / 2;
            });
            foreach (var c in chans.Values)
            {
                foreach (var k in c.Programs.Where(kv => !Kept(kv.Value.Start, kv.Value.End)).Select(kv => kv.Key).ToList()) c.Programs.Remove(k);
                foreach (var h in c.Slots.Keys.Where(h => !Kept(h, h + HourMs)).ToList()) c.Slots.Remove(h);
            }
        }

        /// <summary>The request URL for [ids] and the hours [from] … [to] (checks read it).</summary>
        internal string ListUrl(IReadOnlyList<string> ids, long from, long to) =>
            Root + "/catalog/tv/channels/list/(ids=" + string.Join(",", ids) + ";start=" + Stamp(from) + ";end=" + Stamp(to) + ";level=minimal)";

        static string Stamp(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);

        /// <summary>One request for [ids] and the hours [from] … [to]; no shared state (runs outside <see cref="gate"/>).</summary>
        async Task<Dictionary<string, List<TvProgram>>> Download(IReadOnlyList<string> ids, long from, long to)
        {
            var sw = Stopwatch.StartNew();
            var r = await get(ListUrl(ids, from, to), Headers, 8000).ConfigureAwait(false);
            if (!r.Ok) throw new Http.StatusError(r.Code, "guide");
            var got = Parse(r.Json(), Root);
            log("swisscomtv: guide: " + ids.Count + " channels, " + (to - from) / HourMs + " h, " + r.Body.Length + " bytes, " + got.Count + " with data in "
                + sw.ElapsedMilliseconds + " ms");
            return got;
        }

        /// <summary>
        /// The broadcasts of a list answer per channel id (channels come back sorted by id as a string, not in request
        /// order). A broadcast without a title or valid times is left out; its still lies under [root] (the host).
        /// </summary>
        internal static Dictionary<string, List<TvProgram>> Parse(object json, string root = "")
        {
            var got = new Dictionary<string, List<TvProgram>>();
            var channels = json.Obj("Nodes")?.Arr("Items");
            if (channels == null) return got;
            foreach (var c in channels.Objects())
            {
                var items = c.Obj("Content")?.Obj("Nodes")?.Arr("Items");
                if (items == null) continue;
                var id = c.Str("Identifier");
                if (!got.TryGetValue(id, out var list)) got[id] = list = new List<TvProgram>();
                foreach (var b in items.Objects())
                {
                    var d = b.Obj("Content")?.Obj("Description");
                    var title = d?.StrOrNull("Title");
                    var av = b.Arr("Availabilities")?.Objects().FirstOrDefault();
                    var s = Iso(av?.StrOrNull("AvailabilityStart"));
                    var e = Iso(av?.StrOrNull("AvailabilityEnd"));
                    if (title != null && s != null && e != null && e > s) list.Add(new TvProgram(title, s.Value, e.Value, d.StrOrNull("Subtitle"), b.StrOrNull("Identifier"), Still(root, b)));
                }
            }
            return got;
        }

        static readonly string[] StillRoles = { "Stage", "Landscape" };

        /// <summary>The still of broadcast [b] (its "Stage" picture, else its "Landscape" one) under [root], or null (Android's Epg.still).</summary>
        internal static string Still(string root, object b)
        {
            var items = b.Obj("Content")?.Obj("Nodes")?.Arr("Items");
            if (items == null) return null;
            foreach (var role in StillRoles)
                foreach (var n in items)
                    if (n.Str("Kind") == "Image" && n.Str("Role") == role && n.StrOrNull("ContentPath") is string path)
                        return root + "/content/images/" + path + "_W1920.jpg";
            return null;
        }

        /// <summary>Under <see cref="gate"/>: the fetched hours replace what was known there (schedules change).</summary>
        void Store(IReadOnlyList<string> ids, long from, long to, Dictionary<string, List<TvProgram>> got, long at)
        {
            foreach (var id in ids)
            {
                if (!chans.TryGetValue(id, out var c)) chans[id] = c = new Chan();
                // The broadcast running at [from] stays keyed by its own start.
                foreach (var k in c.Programs.Keys.Where(k => k >= from && k < to).ToList()) c.Programs.Remove(k);
                if (got.TryGetValue(id, out var list)) foreach (var p in list) c.Programs[p.Start] = p;
                for (long h = from; h < to; h += HourMs) c.Slots[h] = at;
            }
        }

        static long? Iso(string iso) =>
            iso != null && DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d.ToUnixTimeMilliseconds() : (long?)null;

        /// <summary>The broadcast on [id] at [t] as last fetched (no network), or null.</summary>
        public TvProgram Known(string id, long t)
        {
            lock (gate)
                return chans.TryGetValue(id, out var c) ? c.Programs.Values.FirstOrDefault(p => p.Start <= t && t < p.End) : null;
        }

        // ---- lineup ----------------------------------------------------------------------------------------------------

        /// <summary>The host's lineup (visible, active channels, by number), at most a day old; empty when it cannot be read.</summary>
        public async Task<IReadOnlyList<TvChannel>> Lineup()
        {
            var known = lineup;
            if (known != null && now() - lineupAt < DayMs) return known;
            await lineupGate.WaitAsync().ConfigureAwait(false);
            try
            {
                known = lineup;
                if (known != null && now() - lineupAt < DayMs) return known;
                try
                {
                    var r = await get(Root + "/portfolio/tv/channels", new Dictionary<string, string>(Headers) { ["Accept-Language"] = "de" }, 15_000).ConfigureAwait(false);
                    if (!r.Ok) throw new Http.StatusError(r.Code, "lineup");
                    var list = ParseLineup(r.Text());
                    log("swisscomtv: lineup: " + list.Count + " channels (" + r.Body.Length + " bytes)");
                    lineupAt = now();
                    return lineup = list;
                }
                catch (Exception e)
                {
                    log("swisscomtv: lineup: " + e.Message);
                    return known ?? new TvChannel[0];
                }
            }
            finally { lineupGate.Release(); }
        }

        /// <summary>
        /// The visible, active channels of a lineup answer by number (a channel without one last), parsed one channel object
        /// at a time (the answer is ≈ 1.5 MB of text: no tree of all of it).
        /// </summary>
        internal static List<TvChannel> ParseLineup(string text)
        {
            var outp = new List<TvChannel>();
            foreach (var o in TopLevelObjects(text))
            {
                if (!(Json.Parse(o) is Dictionary<string, object> c)) continue;
                var cid = c.Str("Identifier");
                if (cid.Length == 0 || c.Str("Visibility") != "Visible" || c.Str("State") != "Active") continue;
                int pos = c.Int("Position", -1);
                // "blue Zoom D" has positions 0 and 12: the app shows 12 (the lowest one still running).
                if (pos <= 0)
                {
                    var running = (c.Arr("Positions") ?? new List<object>()).Objects().Where(p => !p.Has("End")).Select(p => p.Int("Position", -1)).Where(p => p > 0).ToList();
                    pos = running.Count > 0 ? running.Min() : 0;
                }
                outp.Add(new TvChannel(cid, pos, c.Str("Title")));
            }
            return outp.OrderBy(ch => ch.Number > 0 ? ch.Number : int.MaxValue).ToList();
        }

        /// <summary>The texts of the objects directly inside a top-level JSON array (strings and nesting are skipped over).</summary>
        static IEnumerable<string> TopLevelObjects(string s)
        {
            int depth = 0, start = -1;
            bool inString = false;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (inString)
                {
                    if (ch == '\\') i++;
                    else if (ch == '"') inString = false;
                    continue;
                }
                if (ch == '"') inString = true;
                else if (ch == '{' || ch == '[')
                {
                    depth++;
                    if (ch == '{' && depth == 2) start = i;
                }
                else if (ch == '}' || ch == ']')
                {
                    if (ch == '}' && depth == 2 && start >= 0) { yield return s.Substring(start, i - start + 1); start = -1; }
                    depth--;
                }
            }
        }
    }
}
