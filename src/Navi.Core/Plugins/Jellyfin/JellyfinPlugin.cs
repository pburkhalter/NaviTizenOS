using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Jellyfin
{
    /// <summary>
    /// Jellyfin as media library (Android's JellyfinPlugin.kt, docs/plugins.md → Jellyfin). Login with Quick Connect; the
    /// whole library (pages, genres, years, details, seasons, episodes, next up, favourites, played) and native playback in
    /// Navi's player (PlaybackInfo with the TV's DeviceProfile, session reports for resume points). Android's playIntent
    /// (an external player app) has no counterpart: the Jellyfin Tizen app takes no item to open.
    ///
    /// Settings (<c>plugins.jellyfin</c>): url, userId (set by the login), deviceId (generated), hlsVideoCodecs (HLS video
    /// codecs; default the device's, else "h264"), tokenInUrl (stream URLs carry the token; Tizen's default true, because
    /// the TV's player sends no headers; subtitles are always fetched with the header), nextUpHidden (the series taken out
    /// of "Als Nächstes", <see cref="HideNextUp"/>), accounts (the profiles' names and picture tags, I1). Secrets:
    /// <c>jellyfin.token</c> (the active account's) and <c>jellyfin.tokens</c> (every profile's login). A
    /// 401 makes <see cref="Status"/> "expired" until Quick Connect stores a new token (or a call succeeds). Ids are checked
    /// before they go into a path (32 hex digits); anything else fails without a request.
    /// </summary>
    public sealed partial class JellyfinPlugin : MediaLibraryBase
    {
        public override string Id => "jellyfin";
        public override string Name => "Jellyfin";
        public override string Description => T("jellyfin.description");
        public override IReadOnlyList<string> SecretNames { get; } = new[] { "token", "tokens" };
        public override IReadOnlyList<Field> Fields => new[] { new Field("url", T("jellyfin.field.url"), hint: T("jellyfin.field.url_hint"), address: true) };

        /// <summary>The HTTP call (method, url, headers, body, timeout); the checks answer with recorded responses.</summary>
        internal Func<string, string, Dictionary<string, string>, byte[], int, Task<Http.Response>> Transport { get; set; } =
            (method, url, headers, body, timeout) => Http.Request(method, url, headers, body, timeoutMs: timeout);

        string Base => S("url").TrimEnd('/');
        string Token => Secret("token");
        string UserId => S("userId");
        JfApi Api => new JfApi(UserId);
        /// <summary>The token the server refused.</summary>
        readonly LoginState login = new LoginState();

        /// <summary>A setting as a boolean ("true"/"false" too); [def] when unset.</summary>
        bool Flag(string key, bool def)
        {
            var v = Host.Setting(Id, key);
            if (v is bool b) return b;
            return v is string s && bool.TryParse(s, out var p) ? p : def;
        }

        public override PluginStatus Status()
        {
            // No default address (2026-11-27, Android's): the household enters its own; a stored one stays.
            if (Base.Length == 0) return new PluginStatus(false, T("jellyfin.status.no_address"), T("plugin.short.not_set_up"));
            if (Token.Length == 0 || UserId.Length == 0) return new PluginStatus(false, T("jellyfin.status.not_connected"), T("plugin.short.not_connected"));
            if (login.Refused(Token)) return new PluginStatus(false, T("jellyfin.status.login_expired"), T("plugin.short.login_expired"));
            return new PluginStatus(true, T("jellyfin.status.connected", Base));
        }

        /// <summary>Logged in: every Jellyfin server answers PlaybackInfo (the profile decides per file).</summary>
        public override bool CanStream => Status().Ready;

        /// <summary>Tizen: the server's public info (no login needed); with a token also the user's views. Reads only.</summary>
        public override async Task<string> Check()
        {
            if (Base.Length == 0) return "no address";
            var o = Http.RequireOk(await Http.Get(Base + "/System/Info/Public", null, 5000).ConfigureAwait(false), "Jellyfin").Json();
            var line = $"reachable: {o.Str("ServerName")} {o.Str("Version")}";
            if (!Status().Ready) return line + ", not signed in";
            // A rejected token (401) or an error status throws: the settings row says so, not "reachable".
            var v = Http.RequireOk(await Http.Get(Base + "/UserViews?userId=" + JfApi.Enc(UserId), Auth(), 5000).ConfigureAwait(false), "Jellyfin");
            return line + $", signed in ({v.Json().Arr("Items").Count} views)";
        }

        /// <summary>Made once; parallel first requests (genres, details) must not each make their own.</summary>
        string DeviceId()
        {
            var id = S("deviceId");
            if (id.Length > 0) return id;
            string made = "";
            Host.EditSettings(Id, st =>
            {
                made = st.Str("deviceId");
                if (made.Length == 0) st["deviceId"] = made = Guid.NewGuid().ToString("N");
            });
            return made;
        }

        Dictionary<string, string> Auth(bool withToken = true) => AuthWith(withToken ? Token : "");

        Dictionary<string, string> AuthWith(string t)
        {
            // Device name as Jellyfin lists it (a fixed identifier, not UI text).
            return Http.Headers(("Authorization", "MediaBrowser Client=\"Navi\", Device=\"Samsung TV\", DeviceId=\"" + DeviceId() + "\", Version=\"1\"" +
                (t.Length > 0 ? ", Token=\"" + t + "\"" : "")));
        }

        void Log(string text) => Host.Log("jellyfin: " + text);

        // ---- HTTP (errors name the call and the status, never the URL: it may carry ids, never the token) ----

        Task<Http.Response> Call(string method, string path, Dictionary<string, object> body = null, int timeoutMs = 8000, string what = "Jellyfin") =>
            login.Watch(Token, async () => Http.RequireOk(
                await Transport(method, Base + path, Auth(), body == null ? null : Encoding.UTF8.GetBytes(Json.Write(body)), timeoutMs).ConfigureAwait(false), what));

        static Dictionary<string, object> ObjectOf(Http.Response r, string what) =>
            r.Json() as Dictionary<string, object> ?? throw new FormatException(what + ": not a JSON object");

        async Task<Dictionary<string, object>> JsonOf(string path) => ObjectOf(await Call("GET", path).ConfigureAwait(false), "Jellyfin");

        async Task<List<JfItem>> ItemsOf(string path) => JfParse.Items((await Call("GET", path).ConfigureAwait(false)).Text(), Base);

        /// <summary>[t]'s result; [fallback] when it fails (a nicety, logged as [what]).</summary>
        async Task<T> Nicety<T>(Task<T> t, T fallback, string what)
        {
            try { return await t.ConfigureAwait(false); }
            catch (Exception e) { Log(what + ": " + e.GetBaseException().Message); return fallback; }
        }

        // ---- continue watching, search (Für dich, Start's live card) ----

        /// <summary>One request (Start's live card asks this while Start is visible).</summary>
        public override async Task<IReadOnlyList<MediaItem>> ContinueWatching(int limit = 1) => await ItemsOf(Api.Resume(limit)).ConfigureAwait(false);

        public override async Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5) => await ItemsOf(Api.Search(query, limit)).ConfigureAwait(false);

        // ---- the full library ----

        public override async Task<MediaPage> Items(MediaQuery query)
        {
            // An age limit no rating of the library meets: nothing (the server would read an empty list as no limit).
            if (query.AgeRatings != null && query.AgeRatings.Count == 0) return new MediaPage(new MediaItem[0], 0);
            MediaPage page;
            if (!query.Resumable || query.Kind != MediaKind.Series) page = JfParse.Page(await JsonOf(Api.Items(query)).ConfigureAwait(false), Base);
            else
            {
                // "Angefangen" for series: Jellyfin's IsResumable looks at an item's own position, which a series never has.
                // The series being watched are those with a next episode (Next Up); the other filters, the sort and the
                // paging run on that set on the server.
                var ids = (await ItemsOf(Api.WatchingSeries()).ConfigureAwait(false)).Select(i => i.SeriesId).Where(s => s != null).Distinct().ToList();
                page = ids.Count == 0 ? new MediaPage(new MediaItem[0], 0) : JfParse.Page(await JsonOf(Api.Items(query, ids)).ConfigureAwait(false), Base);
            }
            return query.Facts.Contains(MediaFact.LastPlayed) ? await WithSeriesPlayed(page).ConfigureAwait(false) : page;
        }

        /// <summary>
        /// The series of [page] with the date their episodes were last played (a series' own user data has none), from the
        /// episodes played last (one request); a series none of them belongs to keeps none (not watched for a long time). A
        /// nicety: when it fails, the page comes without these dates.
        /// </summary>
        async Task<MediaPage> WithSeriesPlayed(MediaPage page)
        {
            if (!page.Items.Any(i => i.Kind == MediaKind.Series && i.LastPlayedAt == 0L)) return page;
            var latest = new Dictionary<string, long>();
            try
            {
                foreach (var e in await ItemsOf(Api.PlayedEpisodes()).ConfigureAwait(false))
                    if (e.LastPlayedAt > 0L && e.SeriesId != null)
                        latest[e.SeriesId] = latest.TryGetValue(e.SeriesId, out var had) ? Math.Max(had, e.LastPlayedAt) : e.LastPlayedAt;
            }
            catch (Exception e) { Log("series last played: " + e.GetBaseException().Message); return page; }
            return new MediaPage(page.Items.Select(i =>
                i.Kind == MediaKind.Series && i.LastPlayedAt == 0L && latest.TryGetValue(i.Id, out var at) ? new SeriesPlayed(i, at) : i).ToList(), page.Total);
        }

        /// <summary>
        /// The years of release per library of [kind] (12.4's filters answer no years without a library), side by side when
        /// there are several, merged; a server without such a library is asked as a whole. One request more than the filters
        /// themselves: the libraries (the repositories keep the years per kind).
        /// </summary>
        public override async Task<IReadOnlyList<int>> Years(MediaKind kind)
        {
            var api = Api;
            var libraries = JfParse.Libraries(await JsonOf(api.Views()).ConfigureAwait(false), JfApi.CollectionTypes(kind));
            if (libraries.Count == 0) return JfParse.Years(await JsonOf(api.Filters(kind)).ConfigureAwait(false));
            return JfParse.Years(await Task.WhenAll(libraries.Select(id => JsonOf(api.Filters(kind, id)))).ConfigureAwait(false));
        }

        /// <summary>
        /// Two requests side by side: the genres, and the best rated items with a backdrop as their pictures. The pictures
        /// are a nicety: when they fail, the genres come without them (like <see cref="Details"/> without <c>similar</c>).
        /// </summary>
        public override async Task<IReadOnlyList<Genre>> Genres(MediaKind kind)
        {
            var sample = Nicety(JsonOf(Api.GenreSample(kind)), new Dictionary<string, object>(), "genre pictures");
            var genres = await JsonOf(Api.Genres(kind)).ConfigureAwait(false);
            return JfParse.Genres(genres, await sample.ConfigureAwait(false), Base, GenreImageWidth);
        }

        /// <summary>
        /// The item and its similar ones side by side; a series' seasons and its next unaired episode follow (its type is
        /// known only then), the trailers when the item has any. Similar titles, the unaired episode and the trailers are
        /// niceties: when they fail, the details come without them.
        /// </summary>
        public override async Task<MediaDetails> Details(string id)
        {
            CheckId(id);
            var similar = Nicety(SimilarOf(id), (IReadOnlyList<MediaItem>)new MediaItem[0], "similar");
            var o = (await JsonOf(Api.Item(id)).ConfigureAwait(false)).Arr("Items").Objects().FirstOrDefault();
            if (o == null) return null;
            var type = o.Str("Type");
            var upcoming = type == "Series" ? Nicety(FirstOf(Api.Upcoming(id)), null, "upcoming") : Task.FromResult<MediaItem>(null);
            var trailers = o.Int("LocalTrailerCount") > 0
                ? Nicety(ListOf(Api.LocalTrailers(id)), (IReadOnlyList<MediaItem>)new MediaItem[0], "trailers")
                : Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[0]);
            var extras = o.Int("SpecialFeatureCount") > 0
                ? Nicety(ListOf(Api.SpecialFeatures(id)), (IReadOnlyList<MediaItem>)new MediaItem[0], "extras")
                : Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[0]);
            var collection = type == "Movie" ? Nicety(CollectionOf(id), null, "collection") : Task.FromResult<CollectionRef>(null);
            var seasons = type == "Series" ? await Seasons(id).ConfigureAwait(false) : new Season[0];
            var like = type == "Movie" || type == "Series" || type == "BoxSet" ? await similar.ConfigureAwait(false) : new MediaItem[0];
            return JfParse.Details(o, like, seasons, Base, await upcoming.ConfigureAwait(false), await trailers.ConfigureAwait(false),
                await extras.ConfigureAwait(false), await collection.ConfigureAwait(false));
        }

        // ---- Ansehen phase 2 (owner 2026-11-29) ----

        public override string Account => UserId.Length == 0 ? null : UserId;

        /// <summary>A movie: the one watched to its end last; series: the series of the episode watched to its end last (two requests).</summary>
        public override async Task<MediaItem> LastFinished(MediaKind kind)
        {
            if (kind == MediaKind.Movie) return await FirstOf(Api.LastFinished("Movie")).ConfigureAwait(false);
            var episode = await FirstOf(Api.LastFinished("Episode")).ConfigureAwait(false);
            var sid = episode?.SeriesId;
            if (sid == null || !IdPattern.IsMatch(sid)) return null;
            return await FirstOf(Api.Item(sid, "Overview,Genres,ChildCount")).ConfigureAwait(false);
        }

        public override async Task<IReadOnlyList<MediaItem>> Similar(string id, int limit = 20) =>
            await ItemsOf(Api.SimilarCards(CheckId(id), limit)).ConfigureAwait(false);

        /// <summary>The person and their titles side by side; the role comes from the titles' people.</summary>
        public override async Task<PersonDetails> Person(string id)
        {
            CheckId(id);
            var titles = Nicety(ItemsOf(Api.PersonTitles(id)), new List<JfItem>(), "person titles");
            Dictionary<string, object> o;
            try { o = await JsonOf(Api.Person(id)).ConfigureAwait(false); }
            catch (Http.StatusError) { return null; }
            if (o.Str("Id").Length == 0) return null;
            return JfParse.Person(o, await titles.ConfigureAwait(false), Base, null);
        }

        public override async Task<IReadOnlyList<MediaItem>> Collection(string id) => await ItemsOf(Api.CollectionItems(CheckId(id))).ConfigureAwait(false);

        /// <summary>Movie id → its collection, made from every collection's children (one request each), kept <see cref="BoxSetsMs"/>.</summary>
        volatile Tuple<long, Dictionary<string, CollectionRef>> boxSets;
        readonly SemaphoreSlim boxSetLock = new SemaphoreSlim(1, 1);

        /// <summary>The collection [movieId] is part of, null = none (a library without collections asks one request per 10 min).</summary>
        async Task<CollectionRef> CollectionOf(string movieId)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            CollectionRef Known(Tuple<long, Dictionary<string, CollectionRef>> b) => b.Item2.TryGetValue(movieId, out var c) ? c : null;
            var had = boxSets;
            if (had != null && now - had.Item1 < BoxSetsMs) return Known(had);
            await boxSetLock.WaitAsync().ConfigureAwait(false);
            try
            {
                had = boxSets;
                if (had != null && now - had.Item1 < BoxSetsMs) return Known(had);
                var map = new Dictionary<string, CollectionRef>();
                foreach (var b in await ItemsOf(Api.BoxSets()).ConfigureAwait(false))
                {
                    if (!IdPattern.IsMatch(b.Id)) continue;
                    var children = (await ItemsOf(Api.CollectionItems(b.Id)).ConfigureAwait(false)).Where(c => c.Type == "Movie").ToList();
                    for (int i = 0; i < children.Count; i++)
                        if (!map.ContainsKey(children[i].Id)) map[children[i].Id] = new CollectionRef(b.Id, b.Name, i + 1, children.Count);
                }
                boxSets = had = Tuple.Create(now, map);
                return Known(had);
            }
            finally { boxSetLock.Release(); }
        }

        /// <summary>The studios with their counts and the stills from one sample request (a nicety: without it, no stills).</summary>
        public override async Task<IReadOnlyList<Studio>> Studios(MediaKind kind)
        {
            var sample = Nicety(JsonOf(Api.StudioSample(kind)), new Dictionary<string, object>(), "studio stills");
            var list = await JsonOf(Api.Studios(kind)).ConfigureAwait(false);
            return JfParse.Studios(list, await sample.ConfigureAwait(false), kind, Base, StudioImageWidth);
        }

        /// <summary>Per library like <see cref="Years"/> (12.4's filters answer no ratings without one).</summary>
        public override async Task<IReadOnlyList<string>> AgeRatings(MediaKind kind)
        {
            var api = Api;
            var libraries = JfParse.Libraries(await JsonOf(api.Views()).ConfigureAwait(false), JfApi.CollectionTypes(kind));
            if (libraries.Count == 0) return JfParse.Ratings(await JsonOf(api.Filters(kind)).ConfigureAwait(false));
            return JfParse.Ratings(await Task.WhenAll(libraries.Select(id => JsonOf(api.Filters(kind, id)))).ConfigureAwait(false));
        }

        async Task<MediaItem> FirstOf(string path) => (await ItemsOf(path).ConfigureAwait(false)).FirstOrDefault();

        async Task<IReadOnlyList<MediaItem>> ListOf(string path) => await ItemsOf(path).ConfigureAwait(false);

        async Task<IReadOnlyList<MediaItem>> SimilarOf(string id) => await ItemsOf(Api.Similar(id)).ConfigureAwait(false);

        public override async Task<IReadOnlyList<Season>> Seasons(string seriesId) =>
            JfParse.Seasons(await JsonOf(Api.Seasons(CheckId(seriesId))).ConfigureAwait(false), seriesId, Base);

        public override async Task<IReadOnlyList<MediaItem>> Episodes(string seriesId, string seasonId) =>
            await ItemsOf(Api.Episodes(CheckId(seriesId), seasonId == null ? null : CheckId(seasonId))).ConfigureAwait(false);

        public override async Task<MediaItem> NextUp(string seriesId) => (await ItemsOf(Api.NextUp(CheckId(seriesId))).ConfigureAwait(false)).FirstOrDefault();

        public override async Task SetFavorite(string id, bool favorite) =>
            await Call(favorite ? "POST" : "DELETE", Api.Favorite(CheckId(id)), favorite ? new Dictionary<string, object>() : null).ConfigureAwait(false);

        /// <summary>One call for a movie, an episode, a season or a series (Jellyfin marks a folder's episodes itself).</summary>
        public override async Task SetPlayed(string id, bool played) =>
            await Call(played ? "POST" : "DELETE", Api.Played(CheckId(id)), played ? new Dictionary<string, object>() : null).ConfigureAwait(false);

        /// <summary>The resume position goes; played and the play count stay (Jellyfin's resume list is position &gt; 0).</summary>
        public override async Task ResetProgress(string id) =>
            await Call("POST", Api.UserData(CheckId(id)), new Dictionary<string, object> { ["PlaybackPositionTicks"] = 0 }).ConfigureAwait(false);

        /// <summary>
        /// Next Up of every series, without those hidden here: Jellyfin has no way to take a series out of Next Up, so
        /// <see cref="HideNextUp"/> keeps <c>plugins.jellyfin.nextUpHidden</c> = {seriesId: the episode that was next}. A
        /// series whose next episode is another one now comes back, and its entry goes.
        /// </summary>
        public override async Task<IReadOnlyList<MediaItem>> NextUpList(int limit = 100)
        {
            var list = await ItemsOf(Api.NextUpList(limit)).ConfigureAwait(false);
            var hidden = Host.Setting(Id, Hidden) as Dictionary<string, object>;
            if (hidden == null || hidden.Count == 0) return list;
            string HiddenAt(string series) => series != null && hidden.TryGetValue(series, out var v) ? v as string : null;
            // A series moved on when none of its episodes in the answer is the hidden one any more.
            var stale = list.Where(e => HiddenAt(e.SeriesId) != null).Select(e => e.SeriesId).Distinct()
                .Where(sid => list.All(e => e.SeriesId != sid || e.Id != HiddenAt(sid))).ToList();
            if (stale.Count > 0) Host.EditSettings(Id, st => { if (st.TryGetValue(Hidden, out var h) && h is Dictionary<string, object> d) foreach (var k in stale) d.Remove(k); });
            return list.Where(e => HiddenAt(e.SeriesId) != e.Id).ToList();
        }

        public override Task HideNextUp(string seriesId, string episodeId)
        {
            CheckId(seriesId);
            CheckId(episodeId);
            Host.EditSettings(Id, st =>
            {
                if (!(st.TryGetValue(Hidden, out var v) && v is Dictionary<string, object> h)) st[Hidden] = h = new Dictionary<string, object>();
                h.Remove(seriesId); // to the end: the newest
                h[seriesId] = episodeId;
                // A household watches a few series at a time: the oldest entries go beyond that.
                while (h.Count > MaxHidden) h.Remove(h.Keys.First());
            });
            return Task.CompletedTask;
        }

        // ---- native playback ----

        /// <summary>
        /// The item (title, resume point, series), its skip segments and PlaybackInfo side by side, then for an episode the
        /// next one (a second PlaybackInfo only to avoid a burn-in, see <see cref="JfPlayback.TextAlternative"/>). Resuming
        /// ([startMs] &lt; 0) needs the item's saved position before PlaybackInfo; a known start does not wait for it. Null
        /// when the item is unknown or the server offers no stream for this TV. Conventions for the player:
        /// <see cref="JfPlayback.Source"/>. [fallback] after a stream that did not play: <see cref="JfPlayback.PlaybackInfoBody"/>.
        /// </summary>
        public override async Task<PlaybackSource> Playback(string itemId, PlaybackDevice device, long startMs = -1, int? audioIndex = null,
            int? subtitleIndex = null, PlaybackFallback fallback = PlaybackFallback.None)
        {
            CheckId(itemId);
            var segments = SegmentsOf(itemId);
            // The chapters come with the item (the player's Kapitel); PlaybackInfo's media source has none.
            var lookup = LookupOf(itemId);
            JfItem resumed = null;
            if (startMs < 0)
            {
                resumed = await lookup.ConfigureAwait(false);
                if (resumed == null) return null;
            }
            long start = resumed != null ? resumed.PositionTicks / JfItem.TicksPerMs : startMs;
            // The next episode as soon as the item tells the series; its failure only costs the "next" button.
            var next = NextOf(lookup, itemId);
            var configured = S("hlsVideoCodecs").Split(',').Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0).ToList();
            var profile = JfPlayback.DeviceProfile(device, configured.Count > 0 ? configured : JfPlayback.HlsVideoOf(device));
            async Task<Dictionary<string, object>> Info(int? subtitle) => ObjectOf(await Call("POST", Api.PlaybackInfo(itemId),
                JfPlayback.PlaybackInfoBody(UserId, device, profile, start * JfItem.TicksPerMs, audioIndex, subtitle, fallback),
                timeoutMs: 20_000, what: "PlaybackInfo").ConfigureAwait(false), "PlaybackInfo");
            var sub = subtitleIndex;
            var info = await Info(sub).ConfigureAwait(false);
            // The person chose nothing and the server's default is a picture subtitle (burnt in = the video encoded): its text
            // twin (same language, same "forced") shows the same without a transcode.
            if (sub == null && JfPlayback.TextAlternative(info) is int alt)
            {
                sub = alt;
                info = await Info(alt).ConfigureAwait(false);
            }
            var item = resumed ?? await lookup.ConfigureAwait(false);
            if (item == null) return null;
            var tokenInUrl = Flag("tokenInUrl", true);
            var src = JfPlayback.Source(info, item, Base, DeviceId(), Auth(), start, audioIndex, sub,
                await segments.ConfigureAwait(false), await next.ConfigureAwait(false), tokenInUrl, device.Hdr, fallback,
                tokenInUrl ? Token : null);
            if (src == null)
                Log($"no stream for this device: {info.StrOrNull("ErrorCode") ?? "no media source"} (fallback {fallback})");
            else if (src.Method != PlayMethod.DirectPlay || fallback != PlaybackFallback.None)
            {
                // Why the server streams it (the diagnostics tell a fallback's outcome); the reasons name no title.
                var reasons = string.Join(",", JfPlayback.TranscodeReasons(src.Url));
                Log($"stream {src.Method} (fallback {fallback}), reasons {(reasons.Length > 0 ? reasons : "none")}");
            }
            return src;
        }

        /// <summary>The chapters and the trickplay tiles come with the item (the player's Kapitel, G3); PlaybackInfo has neither.</summary>
        async Task<JfItem> LookupOf(string itemId) => (await ItemsOf(Api.Item(itemId, fields: "Chapters,Trickplay")).ConfigureAwait(false)).FirstOrDefault();

        async Task<MediaItem> NextOf(Task<JfItem> lookup, string itemId)
        {
            try
            {
                var it = await lookup.ConfigureAwait(false);
                return it?.Type == "Episode" && it.SeriesId != null ? await NextEpisode(it.SeriesId, itemId).ConfigureAwait(false) : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Skip segments (Intro Skipper and the like); none when the server has none for the item.</summary>
        async Task<IReadOnlyList<MediaSegment>> SegmentsOf(string itemId)
        {
            try
            {
                var r = await Transport("GET", Base + Api.Segments(itemId), Auth(), null, 8000).ConfigureAwait(false);
                return r.Ok && r.Json() is Dictionary<string, object> o ? JfParse.Segments(o) : new List<MediaSegment>();
            }
            catch (Exception e) { Log("segments: " + e.GetBaseException().Message); return new MediaSegment[0]; }
        }

        async Task<MediaItem> NextEpisode(string seriesId, string episodeId)
        {
            try
            {
                var eps = await ItemsOf(Api.NextEpisode(seriesId, episodeId)).ConfigureAwait(false);
                return eps.SkipWhile(e => e.Id != episodeId).Skip(1).FirstOrDefault();
            }
            catch (Exception e) { Log("next episode: " + e.GetBaseException().Message); return null; }
        }

        /// <summary>Start, progress (every 10 s, pause, resume) and stop: resume points and "played" for every Jellyfin app. Never throws.</summary>
        public override async Task Report(PlaybackReport report)
        {
            var (path, body) = JfPlayback.Report(report);
            try { await Call("POST", path, body, what: "Report").ConfigureAwait(false); }
            catch (Exception e) { Log($"report {report.Event}: {e.GetBaseException().Message}"); }
        }

        /// <summary>
        /// Quick Connect: show a code, wait until it is approved in another Jellyfin client, store the token. Already
        /// connected: the account and two choices, „Neu verbinden“ (sign out, then Quick Connect at once: another account)
        /// and „Abmelden“ (ux review 2026-11-28 #7; Android 6dd4b63).
        /// </summary>
        public override SetupFlow Setup() => async ui =>
        {
            if (Status().Ready)
            {
                string who;
                try { who = IdPattern.IsMatch(UserId) ? (await JsonOf("/Users/" + UserId).ConfigureAwait(false)).Str("Name") : ""; }
                catch (Exception) { who = ""; }
                var title = who.Length == 0 ? T("jellyfin.setup.already") : T("jellyfin.quick_connect.done", who);
                ui.Show(title, null, T("jellyfin.setup.already_hint"));
                switch (await ui.Choose(title, new[] { T("jellyfin.setup.reconnect"), T("jellyfin.setup.sign_out") }).ConfigureAwait(false))
                {
                    case 0: await SignOut().ConfigureAwait(false); break;
                    case 1:
                        await SignOut().ConfigureAwait(false);
                        ui.Show(T("jellyfin.setup.signed_out"), null, T("jellyfin.setup.signed_out_hint"));
                        return;
                    default: return;
                }
            }
            if (Base.Length == 0)
            {
                ui.Show(T("jellyfin.setup.no_address"), null, T("jellyfin.setup.no_address_hint"));
                return;
            }
            ui.Show(T("jellyfin.quick_connect.requesting"));
            var init = ObjectOf(Http.RequireOk(await Transport("POST", Base + "/QuickConnect/Initiate", Auth(false), new byte[0], 8000).ConfigureAwait(false),
                "Quick Connect"), "Quick Connect");
            var code = init.StrOrNull("Code") ?? throw new FormatException("Quick Connect: no code");
            var secret = init.StrOrNull("Secret") ?? throw new FormatException("Quick Connect: no secret");
            ui.Show(T("jellyfin.quick_connect.waiting"), code, T("jellyfin.quick_connect.hint"));
            var until = DateTime.UtcNow.AddMinutes(5);
            while (!ui.Cancelled && DateTime.UtcNow < until)
            {
                await Task.Delay(2000).ConfigureAwait(false);
                var st = await Transport("GET", Base + "/QuickConnect/Connect?secret=" + JfApi.Enc(secret), Auth(false), null, 8000).ConfigureAwait(false);
                if (!st.Ok || !st.Json().Bool("Authenticated")) continue;
                var body = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { ["Secret"] = secret }));
                var r = ObjectOf(Http.RequireOk(await Transport("POST", Base + "/Users/AuthenticateWithQuickConnect", Auth(false), body, 8000).ConfigureAwait(false),
                    "Login"), "Login");
                var tok = r.StrOrNull("AccessToken") ?? throw new FormatException("Login: no token");
                var user = r.Obj("User");
                var uid = user.StrOrNull("Id") ?? throw new FormatException("Login: no user");
                // A login beside the others (profiles, I1), and the active one.
                await Keep(user, tok).ConfigureAwait(false);
                Activate(uid, tok);
                ui.Show(T("jellyfin.quick_connect.done", user.Str("Name")), "✓");
                return;
            }
            if (!ui.Cancelled) ui.Show(T("jellyfin.quick_connect.expired"), null, T("jellyfin.quick_connect.expired_hint"));
        };

        /// <summary>
        /// Signs out: the server forgets this device's token (<c>/Sessions/Logout</c>, best effort), Navi forgets the token
        /// and the user; the status reads not connected until Quick Connect connects an account again.
        /// </summary>
        async Task SignOut()
        {
            if (UserId.Length > 0) { await SignOutAccount(UserId).ConfigureAwait(false); return; }
            SetSecret("token", null);
        }

        // ---- profiles (owner 2026-11-29, I1) ------------------------------------------------------------------------

        /// <summary>Every account's login (secret <c>jellyfin.tokens</c>: {userId: token}); the active one is also <c>jellyfin.token</c>.</summary>
        Dictionary<string, object> Tokens()
        {
            var raw = Secret("tokens");
            try { return (raw.Length == 0 ? null : Json.Parse(raw) as Dictionary<string, object>) ?? new Dictionary<string, object>(); }
            catch (FormatException) { return new Dictionary<string, object>(); }
        }

        void SaveTokens(Dictionary<string, object> o) => SetSecret("tokens", o.Count == 0 ? null : Json.Write(o));

        /// <summary>The accounts' names and picture tags (config <c>accounts</c>: {userId: {name, imageTag}}).</summary>
        Dictionary<string, object> Known() => Host.Setting(Id, "accounts") as Dictionary<string, object> ?? new Dictionary<string, object>();

        readonly object accountLock = new object();

        /// <summary>A login from before profiles becomes the first account.</summary>
        async Task Adopt()
        {
            var uid = UserId;
            var tok = Token;
            if (uid.Length == 0 || tok.Length == 0) return;
            lock (accountLock)
            {
                var t = Tokens();
                if (t.ContainsKey(uid)) return;
                t[uid] = tok;
                SaveTokens(t);
            }
            if (Known().ContainsKey(uid)) return;
            try
            {
                var u = await JsonOf("/Users/" + JfApi.Enc(uid)).ConfigureAwait(false);
                Remember(uid, u.Str("Name"), u.StrOrNull("PrimaryImageTag"));
            }
            catch (Exception e) { Log("account: " + e.GetBaseException().Message); }
        }

        void Remember(string uid, string name, string tag) => Host.EditSettings(Id, st =>
        {
            // A new map: the section the block gets may share its inner objects with the config.
            var a = new Dictionary<string, object>(st.Obj("accounts") ?? new Dictionary<string, object>());
            a[uid] = new Dictionary<string, object> { ["name"] = name ?? "", ["imageTag"] = tag ?? "" };
            st["accounts"] = a;
        });

        /// <summary>[user]'s login kept beside the others; the first one is the active one too.</summary>
        async Task Keep(Dictionary<string, object> user, string tok)
        {
            await Adopt().ConfigureAwait(false);
            var uid = user.StrOrNull("Id") ?? throw new FormatException("Login: no user");
            lock (accountLock)
            {
                var t = Tokens();
                t[uid] = tok;
                SaveTokens(t);
            }
            Remember(uid, user.Str("Name"), user.StrOrNull("PrimaryImageTag"));
            if (UserId.Length == 0 || Token.Length == 0) Activate(uid, tok);
        }

        /// <summary>The user first, then the token: <see cref="Status"/> is ready only once both belong to this login.</summary>
        void Activate(string uid, string tok)
        {
            Host.EditSettings(Id, s => s["userId"] = uid);
            SetSecret("token", tok);
            login.Succeeded();
        }

        /// <summary>A profile's picture (the picker's circles are 200 px), null without one.</summary>
        string Avatar(string uid, string tag) =>
            string.IsNullOrEmpty(tag) || Base.Length == 0 ? null : Base + "/Users/" + uid + "/Images/Primary?tag=" + JfApi.Enc(tag) + "&maxWidth=" + AvatarWidth;

        public override async Task<IReadOnlyList<LibraryAccount>> Accounts()
        {
            await Adopt().ConfigureAwait(false);
            var k = Known();
            return Tokens().Keys.Select(uid =>
            {
                var o = k.Obj(uid);
                var name = o?.Str("name") ?? "";
                return new LibraryAccount(uid, name.Length > 0 ? name : "?", Avatar(uid, o?.Str("imageTag")));
            }).ToList();
        }

        public override async Task<IReadOnlyList<LibraryAccount>> PublicAccounts()
        {
            if (Base.Length == 0) return new LibraryAccount[0];
            var r = Http.RequireOk(await Transport("GET", Base + "/Users/Public", Auth(false), null, 8000).ConfigureAwait(false), "Users");
            return (r.Json() as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>()
                .Where(u => IdPattern.IsMatch(u.Str("Id")))
                .Select(u => new LibraryAccount(u.Str("Id"), u.Str("Name"), Avatar(u.Str("Id"), u.StrOrNull("PrimaryImageTag")))).ToList();
        }

        public override async Task<string> SignIn(string name, string password)
        {
            if (Base.Length == 0) return T("jellyfin.setup.no_address");
            var body = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { ["Username"] = name ?? "", ["Pw"] = password ?? "" }));
            Http.Response r;
            try { r = await Transport("POST", Base + "/Users/AuthenticateByName", Auth(false), body, 10_000).ConfigureAwait(false); }
            catch (Exception) { return T("jellyfin.profiles.unreachable"); }
            if (r.Code == 401 || r.Code == 400) return T("jellyfin.profiles.wrong");
            if (!r.Ok) return T("jellyfin.profiles.failed", r.Code);
            var j = ObjectOf(r, "Login");
            await Keep(j.Obj("User") ?? throw new FormatException("Login: no user"), j.StrOrNull("AccessToken") ?? throw new FormatException("Login: no token"))
                .ConfigureAwait(false);
            return null;
        }

        static readonly Regex LoginCode = new Regex("^[A-Za-z0-9]{4,16}$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Another app's Quick Connect [code] approved with the active account (H2: Seerr signs the profile in; Android
        /// f542272). Jellyfin answers true (10.9+: a boolean body) or 204; "false" when the code is unknown or expired.
        /// </summary>
        public override async Task<bool> ApproveLogin(string code)
        {
            if (!Status().Ready || code == null || !LoginCode.IsMatch(code)) return false;
            Http.Response r;
            try { r = await Transport("POST", Base + Api.AuthorizeQuickConnect(code), Auth(), new byte[0], 8000).ConfigureAwait(false); }
            catch (Exception e) { Log("approve login: " + e.GetBaseException().Message); return false; }
            return r.Ok && r.Text().Trim() != "false";
        }

        public override async Task<bool> SwitchAccount(string id)
        {
            await Adopt().ConfigureAwait(false);
            var tok = Tokens().Str(id ?? "");
            if (tok.Length == 0) return false;
            Activate(id, tok);
            return true;
        }

        /// <summary>The server forgets this device's login of [id] (<c>/Sessions/Logout</c>, best effort), the TV forgets it too.</summary>
        public override async Task SignOutAccount(string id)
        {
            await Adopt().ConfigureAwait(false);
            var tok = Tokens().Str(id ?? "");
            if (tok.Length > 0 && Base.Length > 0)
            {
                try { await Transport("POST", Base + "/Sessions/Logout", AuthWith(tok), new byte[0], 5000).ConfigureAwait(false); }
                catch (Exception e) { Log("logout: " + e.GetBaseException().Message); }
            }
            Dictionary<string, object> left;
            lock (accountLock)
            {
                left = Tokens();
                left.Remove(id ?? "");
                SaveTokens(left);
            }
            Host.EditSettings(Id, st =>
            {
                if (!(st.Obj("accounts") is Dictionary<string, object> a)) return;
                var copy = new Dictionary<string, object>(a);
                copy.Remove(id ?? "");
                st["accounts"] = copy;
            });
            if (UserId != id && UserId.Length > 0) return;
            var next = left.Keys.FirstOrDefault();
            if (next != null) Activate(next, left.Str(next));
            else
            {
                SetSecret("token", null);
                Host.EditSettings(Id, s => s.Remove("userId"));
            }
        }

        /// <summary>The phone page's action that signs out.</summary>
        public const string SignOutKey = "sign_out";

        /// <summary>The phone page: the address, and while connected the account with „Abmelden“ (Quick Connect runs on the TV).</summary>
        public override IReadOnlyList<PhoneStep> PhoneSteps()
        {
            var steps = base.PhoneSteps().ToList();
            if (Status().Ready)
            {
                steps.Add(new PhoneStep.Done(T("jellyfin.status.connected", Base)));
                steps.Add(new PhoneStep.Action(SignOutKey, T("jellyfin.phone.sign_out")));
            }
            else steps.Add(new PhoneStep.Text(T("jellyfin.phone.connect_on_tv")));
            return steps;
        }

        public override async Task<string> PhoneInput(string key, string value)
        {
            if (key == SignOutKey) await SignOut().ConfigureAwait(false);
            return null;
        }

        static readonly Regex IdPattern = new Regex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant);

        /// <summary>[id] when it is a Jellyfin id (32 hex digits, a GUID without dashes); else nothing is asked.</summary>
        static string CheckId(string id)
        {
            if (id == null || !IdPattern.IsMatch(id)) throw new ArgumentException("Jellyfin: not an item id");
            return id;
        }

        /// <summary>Genre cards are a fifth of the 1696 px content row; twice that stays sharp.</summary>
        const int GenreImageWidth = 640;
        /// <summary>The settings key of the series hidden from Next Up (<see cref="NextUpList"/>).</summary>
        internal const string Hidden = "nextUpHidden";
        const int MaxHidden = 200;
        /// <summary>How long the movie → collection map is kept.</summary>
        const long BoxSetsMs = 10 * 60_000L;
        /// <summary>A profile's picture (the picker's circles are 200 px).</summary>
        const int AvatarWidth = 400;
        /// <summary>A studio tile's stills are 64 px; twice that stays sharp.</summary>
        const int StudioImageWidth = 160;

        /// <summary>A series with its episodes' last played date (Kotlin's <c>MediaItem by item</c>).</summary>
        sealed class SeriesPlayed : MediaItem
        {
            readonly MediaItem item;
            readonly long lastPlayedAt;
            public SeriesPlayed(MediaItem item, long lastPlayedAt) { this.item = item; this.lastPlayedAt = lastPlayedAt; }
            public override long LastPlayedAt => lastPlayedAt;
            public override string Id => item.Id;
            public override string Title => item.Title;
            public override string Subtitle => item.Subtitle;
            public override string Overview => item.Overview;
            public override float Progress => item.Progress;
            public override int RemainingMinutes => item.RemainingMinutes;
            public override string Image(ImageKind kind, int maxWidth) => item.Image(kind, maxWidth);
            public override string Name => item.Name;
            public override MediaKind Kind => item.Kind;
            public override int Year => item.Year;
            public override int RuntimeMinutes => item.RuntimeMinutes;
            public override string SeriesId => item.SeriesId;
            public override string SeriesName => item.SeriesName;
            public override int SeasonNumber => item.SeasonNumber;
            public override int EpisodeNumber => item.EpisodeNumber;
            public override bool Favorite => item.Favorite;
            public override bool Played => item.Played;
            public override float Rating => item.Rating;
            public override int UnplayedCount => item.UnplayedCount;
            public override int SeasonCount => item.SeasonCount;
            public override long AddedAt => item.AddedAt;
            public override IReadOnlyList<string> Genres => item.Genres;
            public override string AgeRating => item.AgeRating;
            public override long PositionMs => item.PositionMs;
            public override SeriesStatus Status => item.Status;
            public override int EndYear => item.EndYear;
            public override long PremiereAt => item.PremiereAt;
            public override int TrailerCount => item.TrailerCount;
            public override int PlayCount => item.PlayCount;
            public override int TmdbId => item.TmdbId;
        }
    }
}
