using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static Navi.Core.Strings;
using static JfTest;

/// <summary>
/// Android's TestSupport.kt for the Jellyfin checks: the recorded answers (tests/CoreCheck/Fixtures/jellyfin, Android's
/// fixtures), a host with the plugin's settings and secrets in memory, a server that answers by method and path and
/// records every request.
/// </summary>
static class JfTest
{
    public const string BASE = "http://jellyfin.test:8096";
    public const string USER = "11111111111111111111111111111111";
    public const string DEVICE = "0123456789abcdef0123456789abcdef";
    public const string TOKEN = "test-token-0000";

    public static string Fixture(string name) => File.ReadAllText(Path.Combine(Repo, "tests/CoreCheck/Fixtures/jellyfin", name));

    /// <summary>A fixture as parsed JSON (to change it in a check).</summary>
    public static Dictionary<string, object> FixtureJson(string name) => O(Fixture(name));

    /// <summary>[v] as the server reads it: written and parsed again (numbers become doubles, as in an answer).</summary>
    public static Dictionary<string, object> Rt(object v) => O(Json.Write(v));

    public static List<Dictionary<string, object>> Objs(this Dictionary<string, object> o, string key) => o.Arr(key).Objects();

    /// <summary>The Android box of the owner as its player would measure it (4K, HDR10/HLG, Dolby audio, stereo out).</summary>
    public static readonly PlaybackDevice BoxDevice = new PlaybackDevice("Navi TV-Box",
        new[] { "h264", "hevc", "vp9", "mpeg2video" },
        new[] { "aac", "mp3", "ac3", "eac3", "flac", "opus", "vorbis" },
        new[] { "mp4", "m4v", "mkv", "webm", "ts", "mov" },
        3840, 2160, hdr: new[] { "hdr10", "hlg" }, maxBitrate: 60_000_000, maxAudioChannels: 2);

    /// <summary>
    /// The Q60R as docs/research/player-tizen.md §3 tables it (2019 UHD, the weakest TV): what P12's DeviceCaps will build
    /// for it, with Tizen's three facts (MKV takes AC3/E-AC3, HLS h264+hevc, at most 32 streams).
    /// </summary>
    public static readonly PlaybackDevice Q60R = new PlaybackDevice("Navi (Samsung TV)",
        new[] { "h264", "hevc", "vp9", "mpeg2video", "vc1" },
        new[] { "aac", "mp3", "mp2", "ac3", "eac3", "opus", "vorbis", "pcm_s16le", "pcm_s24le" },
        new[] { "mp4", "m4v", "mov", "mkv", "ts", "webm" }, 3840, 2160,
        hdr: new[] { "hdr10", "hdr10plus", "hlg" }, maxBitrate: 60_000_000, maxAudioChannels: 6,
        video: new[]
        {
            new VideoCodecCaps("h264", 3840, 2160, profiles: new[] { "high", "main", "baseline", "constrained baseline" }, level: 51),
            new VideoCodecCaps("hevc", 3840, 2160, tenBit: true, profiles: new[] { "main", "main 10" }, level: 153),
            new VideoCodecCaps("vp9", 3840, 2160, tenBit: true, profiles: new[] { "profile 0", "profile 2" }),
            new VideoCodecCaps("mpeg2video", 1920, 1080),
            new VideoCodecCaps("vc1", 1920, 1080),
        },
        containerAudio: new Dictionary<string, string[]>
        {
            ["mkv"] = new[] { "aac", "mp3", "mp2", "ac3", "eac3", "opus", "vorbis", "pcm_s16le", "pcm_s24le" },
            ["mp4"] = new[] { "aac", "mp3", "ac3", "eac3", "pcm_s16le", "pcm_s24le" },
            ["m4v"] = new[] { "aac", "mp3", "ac3", "eac3" },
            ["mov"] = new[] { "aac", "mp3", "ac3", "eac3", "pcm_s16le" },
            ["webm"] = new[] { "vorbis", "opus" },
            ["ts"] = new[] { "aac", "mp3", "mp2", "ac3", "eac3", "pcm_s16le", "pcm_s24le" },
        },
        hlsVideoCodecs: new[] { "h264", "hevc" }, maxStreams: 32);

    /// <summary>The plugin's side of Navi: its settings section and secrets in memory, log lines recorded; nothing on disk.</summary>
    public sealed class Host : IPluginHost
    {
        public Dictionary<string, object> Settings;
        readonly Dictionary<string, string> secrets;
        public readonly List<string> Logs = new List<string>();

        /// <summary>
        /// Android's FakeHost: url (with a trailing slash), userId, deviceId; and tokenInUrl off, so Android's assertions
        /// hold as they are ([androidUrls] false: the TV's default, on, has its own checks).
        /// </summary>
        public Host(Dictionary<string, string> secrets = null, bool androidUrls = true)
        {
            this.secrets = secrets ?? new Dictionary<string, string> { ["jellyfin.token"] = TOKEN };
            Settings = new Dictionary<string, object> { ["url"] = BASE + "/", ["userId"] = USER, ["deviceId"] = DEVICE };
            if (androidUrls) Settings["tokenInUrl"] = false;
        }

        public object Setting(string pluginId, string key) { lock (this) return Settings.TryGetValue(key, out var v) ? v : null; }
        public void SetSetting(string pluginId, string key, object value) { lock (this) { if (value == null) Settings.Remove(key); else Settings[key] = value; } }
        public void EditSettings(string pluginId, Action<Dictionary<string, object>> block)
        {
            lock (this) { var copy = new Dictionary<string, object>(Settings); block(copy); Settings = copy; }
        }
        public string Secret(string name) { lock (secrets) return secrets.TryGetValue(name, out var v) ? v : ""; }
        public void SetSecret(string name, string value) { lock (secrets) { if (string.IsNullOrEmpty(value)) secrets.Remove(name); else secrets[name] = value; } }
        public string FreshSecret(string name) => Secret(name);
        public Config Config => null;
        public string BaseUrl => "https://navi.test";
        public string PhoneSetupUrl(string pluginId) => "";
        public void Log(string text) { lock (Logs) Logs.Add(text); }
        public void LaunchInBackground(string appId, long returnAfterMs) { }
        public void ReturnToNavi() { }
        public AppRun AppState(string appId) => AppRun.Missing;
        public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra) { }
        public string LibraryAccount => "";
        public System.Threading.Tasks.Task<bool> ApproveLibraryLogin(string code) => System.Threading.Tasks.Task.FromResult(false);
    }

    /// <summary>One request the plugin made.</summary>
    public sealed class Req
    {
        public string Method { get; }
        public string Url { get; }
        public Dictionary<string, string> Headers { get; }
        public string Body { get; }

        public Req(string method, string url, Dictionary<string, string> headers = null, string body = null)
        { Method = method; Url = url; Headers = headers ?? new Dictionary<string, string>(); Body = body; }

        public string Path
        {
            get
            {
                var p = Url.StartsWith(BASE, StringComparison.Ordinal) ? Url.Substring(BASE.Length) : Url;
                int q = p.IndexOf('?');
                return q < 0 ? p : p.Substring(0, q);
            }
        }

        /// <summary>The query parameters, decoded as Java's URLDecoder does.</summary>
        public Dictionary<string, string> Params
        {
            get
            {
                var outp = new Dictionary<string, string>();
                int q = Url.IndexOf('?');
                if (q < 0) return outp;
                foreach (var kv in Url.Substring(q + 1).Split('&').Where(s => s.Length > 0))
                {
                    int eq = kv.IndexOf('=');
                    outp[eq < 0 ? kv : kv.Substring(0, eq)] = WebUtility.UrlDecode(eq < 0 ? "" : kv.Substring(eq + 1));
                }
                return outp;
            }
        }

        public string Param(string name) => Params.TryGetValue(name, out var v) ? v : null;

        public Dictionary<string, object> Json => O(Body ?? "{}");
    }

    /// <summary>Answers by method + path with fixture files; records every request (the plugin asks in parallel).</summary>
    public sealed class FakeServer
    {
        readonly List<Req> requests = new List<Req>();
        readonly Dictionary<string, (int Code, string Text)> routes = new Dictionary<string, (int, string)>();

        public List<Req> Requests { get { lock (requests) return requests.ToList(); } }
        public void Clear() { lock (requests) requests.Clear(); }
        public void Record(Req r) { lock (requests) requests.Add(r); }

        public FakeServer On(string method, string path, string fixtureName, int code = 200)
        {
            routes[method + " " + path] = (code, fixtureName == null ? "" : Fixture(fixtureName));
            return this;
        }

        /// <summary>Answers with [body] itself (a fixture changed in the check).</summary>
        public FakeServer OnBody(string method, string path, string body)
        {
            routes[method + " " + path] = (200, body);
            return this;
        }

        /// <summary>Answers requests of [path] that carry the query parameter [name] = [value] (before the path's own route).</summary>
        public FakeServer OnParam(string method, string path, string name, string value, string fixtureName, int code = 200)
        {
            routes[method + " " + path + " " + name + "=" + value] = (code, fixtureName == null ? "" : Fixture(fixtureName));
            return this;
        }

        /// <summary>Answers requests of [path] with the query parameter [name] = [value] with [body] itself.</summary>
        public FakeServer OnBodyParam(string method, string path, string name, string value, string body)
        {
            routes[method + " " + path + " " + name + "=" + value] = (200, body);
            return this;
        }

        public Task<Http.Response> Transport(string method, string url, Dictionary<string, string> headers, byte[] body, int timeout)
        {
            var r = new Req(method, url, headers, body == null ? null : Encoding.UTF8.GetString(body));
            Record(r);
            (int, string)? byParam = null;
            foreach (var kv in r.Params) if (routes.TryGetValue(method + " " + r.Path + " " + kv.Key + "=" + kv.Value, out var hit)) { byParam = hit; break; }
            var (code, text) = byParam ?? (routes.TryGetValue(method + " " + r.Path, out var a) ? a : (404, ""));
            return Task.FromResult(new Http.Response(code, Encoding.UTF8.GetBytes(text)));
        }

        public Req Only(string method, string path)
        {
            var found = Requests.Where(r => r.Method == method && r.Path == path).ToList();
            if (found.Count != 1) throw new InvalidOperationException($"{found.Count} requests {method} {path}");
            return found[0];
        }
    }

    public static JellyfinPlugin Plugin(FakeServer server, Host host = null)
    {
        var p = new JellyfinPlugin();
        p.Init(host ?? new Host());
        p.Transport = server.Transport;
        return p;
    }

    /// <summary>An item of a fixture as the plugin parses it.</summary>
    internal static JfItem Item(string fixtureName, int index) => JfParse.Items(Fixture(fixtureName), BASE)[index];

    public static async Task Throws<T>(Func<Task> f, string what) where T : Exception
    {
        try { await f(); Fail(what + ": no exception"); }
        catch (T) { Pass(); }
        catch (Exception e) { Fail(what + ": " + e.GetType().Name + " " + e.Message); }
    }

    public static void Near(double want, double got, double eps, string what)
    {
        if (Math.Abs(want - got) <= eps) Pass(); else Fail($"{what}: want «{want}», got «{got}»");
    }

    public static string Join<T>(IEnumerable<T> v) => string.Join(",", v);

    /// <summary>Java's Instant.parse(…).toEpochMilli().</summary>
    public static long Ms(string iso) => DateTimeOffset.Parse(iso, System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
}

/// <summary>Android's JellyfinPluginTest: whole calls against recorded answers — which requests, how many, and what comes out.</summary>
static class JellyfinChecks
{
    const string movie = "a0000000000000000000000000000001";
    const string series = "b0000000000000000000000000000001";
    const string episode = "d0000000000000000000000000000102";

    static async Task RunAsync()
    {
        // everyRequestCarriesTheTokenHeader
        {
            var server = new FakeServer().On("GET", "/Items", "items_movies.json");
            await Plugin(server).Items(new MediaQuery(MediaKind.Movie));
            var auth = server.Requests.Single().Headers["Authorization"];
            True(auth.StartsWith("MediaBrowser Client=\"Navi\"", StringComparison.Ordinal), "jf: auth header client");
            True(auth.Contains($"DeviceId=\"{DEVICE}\""), "jf: auth header device");
            True(auth.EndsWith($"Token=\"{TOKEN}\"", StringComparison.Ordinal), "jf: auth header token");
            True(!server.Requests.Single().Url.Contains(TOKEN), "jf: no token in a request URL");
        }
        // itemsIsOneRequest
        {
            var server = new FakeServer().On("GET", "/Items", "items_movies.json");
            var page = await Plugin(server).Items(new MediaQuery(MediaKind.Movie, MediaSort.Rating, start: 60, limit: 2));
            Eq(1, server.Requests.Count, "jf items: one request");
            Eq(142, page.Total, "jf items: total");
            Eq("CommunityRating,SortName", server.Requests[0].Param("sortBy"), "jf items: sortBy");
            True(server.Requests[0].Url.StartsWith($"{BASE}/Items?userId={USER}&", StringComparison.Ordinal), "jf items: path and user first");
        }
        // genresAreTwoRequests: both go to /Items and /Genres; the sample is told apart by its imageTypes filter.
        {
            var server = new FakeServer().On("GET", "/Genres", "genres.json").On("GET", "/Items", "genre_sample.json");
            var g = await Plugin(server).Genres(MediaKind.Movie);
            Eq(2, server.Requests.Count, "jf genres: two requests");
            Eq("Backdrop", server.Only("GET", "/Items").Param("imageTypes"), "jf genres: sample asks backdrops");
            Eq(4, g.Count, "jf genres: count");
            True(g[0].Image.Contains("tag=b0001"), "jf genres: first picture");
        }
        // genresSurviveFailedPictures: the picture sample (/Items) fails; /Genres answered.
        {
            var server = new FakeServer().On("GET", "/Genres", "genres.json");
            var g = await Plugin(server).Genres(MediaKind.Movie);
            Eq(4, g.Count, "jf genres without pictures: count");
            True(g.All(x => x.Image == null), "jf genres without pictures: none");
        }
        // movieDetailsAskItemSimilarAndTheCollections
        {
            var server = new FakeServer().On("GET", "/Items", "details_movie.json").On("GET", $"/Items/{movie}/Similar", "similar.json")
                .OnParam("GET", "/Items", "includeItemTypes", "BoxSet", "empty.json");
            var d = await Plugin(server).Details(movie);
            Eq(3, server.Requests.Count, "jf movie details: three requests");
            Eq(movie, server.Requests.Single(r => r.Path == "/Items" && r.Param("ids") != null).Param("ids"), "jf movie details: by id");
            Eq(null, d.Collection, "jf movie details: no collection");
            Eq("Drama,Abenteuer", Join(d.Genres), "jf movie details: genres");
            Eq(2, d.Similar.Count, "jf movie details: similar");
            Eq(0, d.Seasons.Count, "jf movie details: no seasons");
        }
        // seriesDetailsAddSeasonsAndTheNextUnairedEpisode
        {
            var server = new FakeServer().On("GET", "/Items", "details_series.json").OnParam("GET", "/Items", "isUnaired", "true", "upcoming.json")
                .On("GET", $"/Items/{series}/Similar", "similar.json").On("GET", $"/Shows/{series}/Seasons", "seasons.json");
            var d = await Plugin(server).Details(series);
            Eq(4, server.Requests.Count, "jf series details: four requests");
            Eq(MediaKind.Series, d.Item.Kind, "jf series details: kind");
            Eq("1,2,3", Join(d.Seasons.Select(s => s.Number)), "jf series details: seasons");
            var u = d.Upcoming;
            Eq(3, u?.SeasonNumber ?? 0, "jf series details: upcoming season");
            Eq(1, u?.EpisodeNumber ?? 0, "jf series details: upcoming episode");
            Eq(Ms("2027-01-14T00:00:00Z"), u?.PremiereAt ?? 0, "jf series details: upcoming date");
            // No trailers on the item: none asked.
            True(server.Requests.All(r => !r.Path.EndsWith("/LocalTrailers", StringComparison.Ordinal)), "jf series details: no trailers asked");
            Eq(0, d.Trailers.Count, "jf series details: no trailers");
        }
        // seriesDetailsSurviveAFailedUpcoming
        {
            var server = new FakeServer().On("GET", "/Items", "details_series.json").OnParam("GET", "/Items", "isUnaired", "true", null, code: 500)
                .On("GET", $"/Items/{series}/Similar", "similar.json").On("GET", $"/Shows/{series}/Seasons", "seasons.json");
            var d = await Plugin(server).Details(series);
            Eq(null, d.Upcoming, "jf series details: a failed upcoming is none");
            Eq(3, d.Seasons.Count, "jf series details: seasons all the same");
        }
        // trailersOnlyWhenTheItemHasSome
        {
            var item = FixtureJson("details_movie.json");
            item.Objs("Items")[0]["LocalTrailerCount"] = 1;
            var trailer = Json.Write(new List<object> { new Dictionary<string, object> { ["Id"] = "a0000000000000000000000000000009", ["Name"] = "Trailer", ["Type"] = "Trailer" } });
            var server = new FakeServer().OnBody("GET", "/Items", Json.Write(item)).On("GET", $"/Items/{movie}/Similar", "similar.json")
                .OnBody("GET", $"/Items/{movie}/LocalTrailers", trailer);
            var d = await Plugin(server).Details(movie);
            Eq(1, d.Item.TrailerCount, "jf trailers: counted");
            Eq("a0000000000000000000000000000009", Join(d.Trailers.Select(t => t.Id)), "jf trailers: asked");
        }
        // playedIsOneCallForAnyItem
        {
            var server = new FakeServer().On("POST", $"/UserPlayedItems/{series}", null).On("DELETE", $"/UserPlayedItems/{series}", null);
            var p = Plugin(server);
            await p.SetPlayed(series, true);
            await p.SetPlayed(series, false);
            Eq("POST,DELETE", Join(server.Requests.Select(r => r.Method)), "jf played: one call each");
            True(server.Requests.All(r => r.Param("userId") == USER), "jf played: for the user");
        }
        // resetProgressForgetsOnlyThePosition
        {
            var server = new FakeServer().On("POST", $"/UserItems/{movie}/UserData", null);
            await Plugin(server).ResetProgress(movie);
            var r = server.Only("POST", $"/UserItems/{movie}/UserData");
            Eq(USER, r.Param("userId"), "jf reset: for the user");
            Eq(0L, r.Json.Long("PlaybackPositionTicks", -1), "jf reset: position 0");
            Eq(1, r.Json.Count, "jf reset: nothing else");
        }
        // hiddenSeriesLeaveNextUpUntilAnotherEpisodeIsNext
        {
            var host = new Host();
            var server = new FakeServer().On("GET", "/Shows/NextUp", "next_episode.json");
            var p = Plugin(server, host);
            var all = await p.NextUpList(100);
            Eq("100", server.Requests.Single().Param("limit"), "jf next up list: limit");
            var shown = all.First();
            await p.HideNextUp(shown.SeriesId, shown.Id);
            True((await p.NextUpList(100)).All(e => e.Id != shown.Id), "jf next up list: hidden");
            Eq(shown.Id, (host.Settings["nextUpHidden"] as Dictionary<string, object>)?[shown.SeriesId] as string, "jf next up list: kept per series");
            // Another episode is next now: the series is back and its entry gone.
            host.EditSettings("jellyfin", st => ((Dictionary<string, object>)st["nextUpHidden"])[shown.SeriesId] = episode.Replace('2', '9'));
            Eq(Join(all.Select(e => e.Id)), Join((await p.NextUpList(100)).Select(e => e.Id)), "jf next up list: back with another episode");
            True(!((Dictionary<string, object>)host.Settings["nextUpHidden"]).ContainsKey(shown.SeriesId), "jf next up list: entry gone");
        }
        // hideNextUpRefusesForeignIds
        {
            var host = new Host();
            await Throws<ArgumentException>(() => Plugin(new FakeServer(), host).HideNextUp("../x", episode), "jf hide next up: foreign id");
            True(!host.Settings.ContainsKey("nextUpHidden"), "jf hide next up: nothing kept");
        }
        // detailsSurviveAFailedSimilar
        {
            var server = new FakeServer().On("GET", "/Items", "details_movie.json").On("GET", $"/Items/{movie}/Similar", null, code: 500)
                .OnParam("GET", "/Items", "includeItemTypes", "BoxSet", "empty.json");
            Eq(0, (await Plugin(server).Details(movie)).Similar.Count, "jf details: a failed similar is none");
        }
        // lastFinishedSeriesIsTheSeriesOfTheEpisodeFinishedLast
        {
            var server = new FakeServer().OnParam("GET", "/Items", "includeItemTypes", "Episode", "next_episode.json")
                .OnParam("GET", "/Items", "ids", series, "details_series.json");
            var s = await Plugin(server).LastFinished(MediaKind.Series);
            Eq(series, s?.Id, "jf last finished: the episode's series");
            Eq(2, server.Requests.Count, "jf last finished: two requests");
            Eq("IsPlayed", server.Requests[0].Param("filters"), "jf last finished: played");
        }
        // aMoviesCollectionFromTheCollectionsChildren
        {
            const string boxSet = "e0000000000000000000000000000099";
            var sets = new Dictionary<string, object> { ["Items"] = new List<object> {
                new Dictionary<string, object> { ["Id"] = boxSet, ["Name"] = "Die Reihe", ["Type"] = "BoxSet" } } };
            var children = new Dictionary<string, object> { ["Items"] = new List<object> {
                new Dictionary<string, object> { ["Id"] = "a0000000000000000000000000000007", ["Name"] = "Teil 1", ["Type"] = "Movie" },
                new Dictionary<string, object> { ["Id"] = movie, ["Name"] = "Teil 2", ["Type"] = "Movie" } } };
            var server = new FakeServer().On("GET", "/Items", "details_movie.json").On("GET", $"/Items/{movie}/Similar", "similar.json")
                .OnBodyParam("GET", "/Items", "includeItemTypes", "BoxSet", Json.Write(sets))
                .OnBodyParam("GET", "/Items", "parentId", boxSet, Json.Write(children));
            var p = Plugin(server);
            var c = (await p.Details(movie)).Collection;
            Eq("Die Reihe", c?.Name, "jf collection: its name");
            Eq("2/2", c?.Index + "/" + c?.Count, "jf collection: the second of two");
            // Kept: the next details ask no collection again.
            int before = server.Requests.Count(r => r.Param("includeItemTypes") == "BoxSet");
            await p.Details(movie);
            Eq(before, server.Requests.Count(r => r.Param("includeItemTypes") == "BoxSet"), "jf collection: kept");
        }
        // unknownDetails
        Eq(null, await Plugin(new FakeServer().On("GET", "/Items", "empty.json")).Details("ffffffffffffffffffffffffffffffff"), "jf details: unknown");
        // idsThatAreNoJellyfinIdsAskNothing
        {
            var server = new FakeServer().On("GET", "/Items", "empty.json");
            var p = Plugin(server);
            foreach (var bad in new[] { "x", "../Users", "A0000000000000000000000000000001", "a0000000000000000000000000000001/Similar" })
            {
                await Throws<ArgumentException>(() => p.Details(bad), "jf bad id: details " + bad);
                await Throws<ArgumentException>(() => p.Seasons(bad), "jf bad id: seasons " + bad);
                await Throws<ArgumentException>(() => p.Episodes(series, bad), "jf bad id: episodes " + bad);
                await Throws<ArgumentException>(() => p.SetFavorite(bad, true), "jf bad id: favourite " + bad);
                await Throws<ArgumentException>(() => p.Playback(bad, BoxDevice), "jf bad id: playback " + bad);
            }
            Eq(0, server.Requests.Count, "jf bad ids ask nothing");
        }
        // aRefusedTokenNeedsALogin
        {
            var host = new Host();
            var p = Plugin(new FakeServer().On("POST", $"/UserFavoriteItems/{movie}", null, code: 401), host);
            True(p.Status().Ready, "jf: ready before the refusal");
            await Throws<AuthExpired>(() => p.SetFavorite(movie, true), "jf: 401 is AuthExpired");
            True(!p.Status().Ready, "jf: not ready after a refusal");
            Eq(T("jellyfin.status.login_expired"), p.Status().Text, "jf: login expired text");
            host.SetSecret("jellyfin.token", "a-new-token");
            True(p.Status().Ready, "jf: a new token is a new login");
        }
        // episodesSeasonsNextUp
        {
            var server = new FakeServer().On("GET", $"/Shows/{series}/Episodes", "episodes.json")
                .On("GET", $"/Shows/{series}/Seasons", "seasons.json").On("GET", "/Shows/NextUp", "next_episode.json");
            var p = Plugin(server);
            var eps = await p.Episodes(series, "c0000000000000000000000000000001");
            Eq(3, eps.Count, "jf episodes: count");
            Eq(MediaKind.Episode, eps[0].Kind, "jf episodes: kind");
            Eq(3, (await p.Seasons(series)).Count, "jf seasons: count");
            Eq(episode, (await p.NextUp(series)).Id, "jf next up: episode");
            Eq(series, server.Only("GET", "/Shows/NextUp").Param("seriesId"), "jf next up: series");
        }
        // startedSeriesAreThoseWithANextEpisode: Next Up names them (one id per series), then one page of exactly those.
        {
            var server = new FakeServer().On("GET", "/Shows/NextUp", "nextup_series.json").On("GET", "/Items", "items_series_cards.json");
            var page = await Plugin(server).Items(new MediaQuery(MediaKind.Series, MediaSort.Added, resumable: true, limit: 30));
            Eq(2, server.Requests.Count, "jf started series: two requests");
            Eq($"{series},b0000000000000000000000000000003", server.Only("GET", "/Items").Param("ids"), "jf started series: their ids");
            Eq(null, server.Only("GET", "/Items").Param("filters"), "jf started series: no IsResumable");
            Eq(22, page.Total, "jf started series: total");
            // Movies filter on the server directly.
            var movies = new FakeServer().On("GET", "/Items", "items_movies.json");
            await Plugin(movies).Items(new MediaQuery(MediaKind.Movie, resumable: true));
            Eq("IsResumable", movies.Requests.Single().Param("filters"), "jf started movies: IsResumable");
        }
        // noSeriesStartedIsAnEmptyPage
        {
            var server = new FakeServer().On("GET", "/Shows/NextUp", "empty.json");
            var page = await Plugin(server).Items(new MediaQuery(MediaKind.Series, resumable: true));
            Eq(1, server.Requests.Count, "jf no started series: one request");
            Eq(0, page.Total, "jf no started series: empty");
        }
        // yearsFromTheLegacyFiltersPerLibrary: 12.4 answers no years without a library: the filters of each movie library
        // (two here), merged newest first.
        {
            var server = new FakeServer().On("GET", "/UserViews", "views.json");
            var p = Plugin(server);
            p.Transport = (m, url, h, b, t) =>
            {
                if (!url.Contains("/Items/Filters")) return server.Transport(m, url, h, b, t);
                server.Record(new Req(m, url, h));
                var years = url.Contains("parentId=f0000000000000000000000000000004") ? "[2025, 2021]" : "[2019, 2024, 0, 2021, 2024]";
                return Task.FromResult(new Http.Response(200, Encoding.UTF8.GetBytes(@"{""Genres"":[],""Years"":" + years + "}")));
            };
            Eq("2025,2024,2021,2019", Join(await p.Years(MediaKind.Movie)), "jf years: merged per library");
            // The libraries first, then their filters (side by side).
            Eq("/UserViews", server.Requests.First().Path, "jf years: the libraries first");
            Eq(3, server.Requests.Count, "jf years: one request per library more");
            var asked = server.Requests.Where(r => r.Path == "/Items/Filters").ToList();
            Eq("f0000000000000000000000000000001,f0000000000000000000000000000004", Join(asked.Select(r => r.Param("parentId")).OrderBy(x => x)), "jf years: the movie libraries");
            True(asked.All(r => r.Param("includeItemTypes") == "Movie"), "jf years: kind");
            // Series: the one shows library.
            server.Clear();
            await p.Years(MediaKind.Series);
            Eq("f0000000000000000000000000000002", server.Only("GET", "/Items/Filters").Param("parentId"), "jf years series: the shows library");
            Eq("Series", server.Only("GET", "/Items/Filters").Param("includeItemTypes"), "jf years series: kind");
        }
        // yearsWithoutALibraryOfTheKindAskTheWholeServer
        {
            var server = new FakeServer().On("GET", "/UserViews", "empty.json").On("GET", "/Items/Filters", "filters_legacy.json");
            Eq("2024,2021,2019", Join(await Plugin(server).Years(MediaKind.Movie)), "jf years without libraries");
            Eq("/UserViews,/Items/Filters", Join(server.Requests.Select(r => r.Path)), "jf years without libraries: requests");
            Eq(null, server.Only("GET", "/Items/Filters").Param("parentId"), "jf years without libraries: the whole server");
        }
        // favorite
        {
            var server = new FakeServer().On("POST", $"/UserFavoriteItems/{movie}", null).On("DELETE", $"/UserFavoriteItems/{movie}", null);
            var p = Plugin(server);
            await p.SetFavorite(movie, true);
            await p.SetFavorite(movie, false);
            Eq("POST,DELETE", Join(server.Requests.Select(r => r.Method)), "jf favourite: methods");
            True(server.Requests.All(r => r.Param("userId") == USER), "jf favourite: user");
        }
        // failuresThrow
        await Throws<IOException>(() => Plugin(new FakeServer().On("POST", $"/UserFavoriteItems/{movie}", null, code: 401)).SetFavorite(movie, true),
            "jf: failures throw");
        // playbackResumesFromUserData
        {
            var server = new FakeServer().On("GET", "/Items", "items_movies.json")
                .On("POST", $"/Items/{movie}/PlaybackInfo", "playbackinfo_directplay.json")
                .On("GET", $"/MediaSegments/{movie}", null, code: 404);
            var s = await Plugin(server).Playback(movie, BoxDevice);
            // Item, segments, PlaybackInfo; no next episode for a movie.
            Eq(3, server.Requests.Count, "jf resume: three requests");
            var body = server.Only("POST", $"/Items/{movie}/PlaybackInfo").Json;
            Eq(23_400_000_000L, body.Long("StartTimeTicks"), "jf resume: start ticks");
            Eq(USER, body.Str("UserId"), "jf resume: user");
            Eq("ts", body.Obj("DeviceProfile").Objs("TranscodingProfiles")[0].Str("Container"), "jf resume: HLS in TS");
            // Only the chapters (the player's Kapitel), no overview or genres.
            // Only the chapters (the player's Kapitel) and the previews' tiles (G3), no overview or genres.
            Eq("Chapters,Trickplay", server.Only("GET", "/Items").Param("fields"), "jf resume: item with chapters and trickplay only");
            Eq(PlayMethod.DirectPlay, s.Method, "jf resume: direct play");
            Eq(2_340_000L, s.StartMs, "jf resume: start");
            True(s.Headers["Authorization"].Contains($"Token=\"{TOKEN}\""), "jf resume: header token");
            True(!s.Url.Contains(TOKEN), "jf resume: no token in the URL (tokenInUrl off)");
            Eq(0, s.Segments.Count, "jf resume: no segments");
            Eq(null, s.Next, "jf resume: no next");
        }
        // aKnownStartDoesNotWaitForTheItem
        {
            var server = new FakeServer().On("GET", "/Items", "items_movies.json")
                .On("POST", $"/Items/{movie}/PlaybackInfo", "playbackinfo_directplay.json")
                .On("GET", $"/MediaSegments/{movie}", null, code: 404);
            var s = await Plugin(server).Playback(movie, BoxDevice, startMs: 60_000);
            Eq(600_000_000L, server.Only("POST", $"/Items/{movie}/PlaybackInfo").Json.Long("StartTimeTicks"), "jf known start: ticks");
            Eq(60_000L, s.StartMs, "jf known start: start");
            Eq(3, server.Requests.Count, "jf known start: the title still comes from the item");
            True(s.Title.Length > 0, "jf known start: title");
        }
        // playbackOfAnEpisode
        {
            var server = new FakeServer().On("GET", "/Items", "next_episode.json")
                .On("POST", $"/Items/{episode}/PlaybackInfo", "playbackinfo_transcode.json")
                .On("GET", $"/MediaSegments/{episode}", "segments.json")
                .On("GET", $"/Shows/{series}/Episodes", "next_episode.json");
            var host = new Host();
            host.Settings["hlsVideoCodecs"] = "h264, HEVC";
            var s = await Plugin(server, host).Playback(episode, BoxDevice, startMs: 0, audioIndex: 1, subtitleIndex: 2);
            Eq(4, server.Requests.Count, "jf episode: four requests");
            var body = server.Only("POST", $"/Items/{episode}/PlaybackInfo").Json;
            Eq(0L, body.Long("StartTimeTicks", -1), "jf episode: start ticks");
            Eq(1, body.Int("AudioStreamIndex"), "jf episode: audio");
            Eq(2, body.Int("SubtitleStreamIndex"), "jf episode: subtitle");
            Eq("h264,hevc", body.Obj("DeviceProfile").Objs("TranscodingProfiles")[0].Str("VideoCodec"), "jf episode: configured HLS codecs");
            Eq(episode, server.Only("GET", $"/Shows/{series}/Episodes").Param("startItemId"), "jf episode: next from here");
            Eq(PlayMethod.Transcode, s.Method, "jf episode: transcode");
            Eq("intro,outro", Join(s.Segments.Select(x => x.Kind)), "jf episode: segments");
            Eq("d0000000000000000000000000000201", s.Next.Id, "jf episode: next");
            Eq(0L, s.StartMs, "jf episode: start");
        }
        // canStreamOnceLoggedIn
        True(Plugin(new FakeServer()).CanStream, "jf: can stream when logged in");
        True(!Plugin(new FakeServer(), new Host(new Dictionary<string, string>())).CanStream, "jf: cannot stream without a token");
        // aPictureDefaultSubtitleIsSwappedForItsTextTwin
        {
            var info = FixtureJson("playbackinfo_directplay.json");
            var ms = info.Objs("MediaSources")[0];
            ms["DefaultSubtitleStreamIndex"] = 4.0;
            ms.Objs("MediaStreams")[3]["Language"] = "eng";
            var server = new FakeServer().On("GET", "/Items", "items_movies.json").OnBody("POST", $"/Items/{movie}/PlaybackInfo", Json.Write(info));
            var s = await Plugin(server).Playback(movie, BoxDevice);
            var asked = server.Requests.Where(r => r.Path == $"/Items/{movie}/PlaybackInfo").Select(r => r.Json).ToList();
            Eq(2, asked.Count, "jf text twin: asked twice");
            True(!asked[0].ContainsKey("SubtitleStreamIndex"), "jf text twin: first the server's choice");
            Eq(3, asked[1].Int("SubtitleStreamIndex"), "jf text twin: then the twin");
            Eq(3, s.SubtitleIndex, "jf text twin: chosen");
            True(s.Subtitles.ContainsKey(3), "jf text twin: as SRT");
        }
        // aChosenSubtitleIsNeverSwapped
        {
            var info = FixtureJson("playbackinfo_directplay.json");
            var ms = info.Objs("MediaSources")[0];
            ms["DefaultSubtitleStreamIndex"] = 4.0;
            ms.Objs("MediaStreams")[3]["Language"] = "eng";
            var server = new FakeServer().On("GET", "/Items", "items_movies.json").OnBody("POST", $"/Items/{movie}/PlaybackInfo", Json.Write(info));
            var s = await Plugin(server).Playback(movie, BoxDevice, subtitleIndex: 4);
            Eq(1, server.Requests.Count(r => r.Path == $"/Items/{movie}/PlaybackInfo"), "jf chosen subtitle: asked once");
            Eq(4, s.SubtitleIndex, "jf chosen subtitle: kept");
        }
        // aFallbackAsksForTheServersStreamAtTheSamePlace: what the player sends after a direct play that did not play.
        {
            var server = new FakeServer().On("GET", "/Items", "next_episode.json")
                .On("POST", $"/Items/{episode}/PlaybackInfo", "playbackinfo_transcode.json")
                .On("GET", $"/MediaSegments/{episode}", "segments.json")
                .On("GET", $"/Shows/{series}/Episodes", "next_episode.json");
            var s = await Plugin(server).Playback(episode, BoxDevice, startMs: 734_400, audioIndex: 1, subtitleIndex: 2, fallback: PlaybackFallback.Remux);
            var body = server.Only("POST", $"/Items/{episode}/PlaybackInfo").Json;
            True(!body.Bool("EnableDirectPlay", true), "jf fallback: no direct play");
            True(!body.Bool("EnableDirectStream", true), "jf fallback: no direct stream");
            True(body.Bool("AllowAudioStreamCopy"), "jf fallback: audio copied");
            Eq(7_344_000_000L, body.Long("StartTimeTicks"), "jf fallback: same place");
            Eq(1, body.Int("AudioStreamIndex"), "jf fallback: same audio");
            Eq(2, body.Int("SubtitleStreamIndex"), "jf fallback: same subtitle");
            Eq(PlayMethod.Transcode, s.Method, "jf fallback: server stream");
            Eq(734_400L, s.StartMs, "jf fallback: start");
            // The last step: nothing copied.
            server.Clear();
            var encoded = await Plugin(server).Playback(episode, BoxDevice, startMs: 734_400, audioIndex: 1, subtitleIndex: 2, fallback: PlaybackFallback.Transcode);
            True(!server.Only("POST", $"/Items/{episode}/PlaybackInfo").Json.Bool("AllowVideoStreamCopy", true), "jf last fallback: no video copy");
            True(encoded.Url.Contains("allowVideoStreamCopy=false"), "jf last fallback: in the URL");
        }
        // playbackWithoutStream
        Eq(null, await Plugin(new FakeServer().On("GET", "/Items", "items_movies.json")
            .On("POST", $"/Items/{movie}/PlaybackInfo", "playbackinfo_error.json")).Playback(movie, BoxDevice), "jf: no stream");
        // reportsGoToTheSessionsApi
        {
            var server = new FakeServer().On("GET", "/Items", "items_movies.json")
                .On("POST", $"/Items/{movie}/PlaybackInfo", "playbackinfo_directplay.json")
                .On("POST", "/Sessions/Playing", null, code: 204).On("POST", "/Sessions/Playing/Progress", null, code: 204);
            var p = Plugin(server);
            var s = await p.Playback(movie, BoxDevice, startMs: 0);
            server.Clear();
            await p.Report(new PlaybackReport(PlaybackEvent.Start, s, 0, false));
            await p.Report(new PlaybackReport(PlaybackEvent.Progress, s, 10_000, false));
            // Stopped answers 404 here: a failed report is logged, never thrown into the player.
            await p.Report(new PlaybackReport(PlaybackEvent.Stop, s, 20_000, false));
            Eq("/Sessions/Playing,/Sessions/Playing/Progress,/Sessions/Playing/Stopped", Join(server.Requests.Select(r => r.Path)), "jf reports: endpoints");
            Eq(200_000_000L, server.Requests[2].Json.Long("PositionTicks"), "jf reports: position");
        }
        // seriesTakeTheirEpisodesLastPlayedDate: a series' own user data has no date; the episodes played last tell it.
        {
            var server = new FakeServer().On("GET", "/Items", "items_series_cards.json");
            const string played = @"{""Items"":[
                {""Id"":""d01"",""Name"":""x"",""Type"":""Episode"",""SeriesId"":""b0000000000000000000000000000001"",""UserData"":{""LastPlayedDate"":""2026-11-23T20:15:00.0000000Z"",""Played"":true}},
                {""Id"":""d02"",""Name"":""y"",""Type"":""Episode"",""SeriesId"":""b0000000000000000000000000000001"",""UserData"":{""LastPlayedDate"":""2026-11-20T10:00:00.0000000Z""}},
                {""Id"":""d03"",""Name"":""z"",""Type"":""Episode"",""SeriesId"":""b0000000000000000000000000000009"",""UserData"":{}}]}";
            var p = Plugin(server);
            int playedCode = 200;
            p.Transport = (m, url, h, b, t) =>
            {
                if (!url.Contains("sortBy=DatePlayed")) return server.Transport(m, url, h, b, t);
                server.Record(new Req(m, url, h));
                return Task.FromResult(new Http.Response(playedCode, Encoding.UTF8.GetBytes(played)));
            };
            var page = await p.Items(new MediaQuery(MediaKind.Series, facts: new[] { MediaFact.Overview, MediaFact.LastPlayed }));
            Eq(2, server.Requests.Count, "jf series played: two requests");
            Eq("Episode", server.Requests[1].Param("includeItemTypes"), "jf series played: episodes asked");
            Eq(Ms("2026-11-23T20:15:00Z"), page.Items[0].LastPlayedAt, "jf series played: the latest episode's date");
            Eq("Leuchtfeuer", page.Items[0].Title, "jf series played: the rest of the item stays");
            Eq(6, page.Items[0].UnplayedCount, "jf series played: unplayed stays");
            Eq(0L, page.Items[1].LastPlayedAt, "jf series played: none for the other");
            Eq(22, page.Total, "jf series played: total");
            // Not asked for: one request, as before; the dates failing: the page without them.
            server.Clear();
            await p.Items(new MediaQuery(MediaKind.Series));
            Eq(1, server.Requests.Count, "jf series not asked: one request");
            playedCode = 500;
            Eq(0L, (await p.Items(new MediaQuery(MediaKind.Series, facts: new[] { MediaFact.LastPlayed }))).Items[0].LastPlayedAt, "jf series played: failing dates");
        }

        // ---- Tizen ----

        // theTvPlayerGetsTheTokenInTheUrl: Tizen's player sends no headers, so tokenInUrl is on by default: the file's URL
        // carries the token, the server's HLS URL keeps its own; subtitles are fetched by Navi with the header.
        {
            var server = new FakeServer().On("GET", "/Items", "items_movies.json")
                .On("POST", $"/Items/{movie}/PlaybackInfo", "playbackinfo_directplay.json");
            var s = await Plugin(server, new Host(androidUrls: false)).Playback(movie, BoxDevice, startMs: 0);
            Eq(TOKEN, new Req("GET", s.Url).Param("ApiKey"), "jf tizen: the token in the file's URL");
            True(s.Subtitles.Values.All(u => !u.Contains(TOKEN)), "jf tizen: no token in a subtitle URL");
            True(s.Headers["Authorization"].Contains(TOKEN), "jf tizen: the header still has it");
            var hls = new FakeServer().On("GET", "/Items", "next_episode.json").On("POST", $"/Items/{episode}/PlaybackInfo", "playbackinfo_transcode.json");
            var t = await Plugin(hls, new Host(androidUrls: false)).Playback(episode, BoxDevice, startMs: 0);
            True(t.Url.Contains("ApiKey=not-a-real-token"), "jf tizen: the HLS URL keeps the server's token");
        }
        // theDevicesHlsCodecsUnlessConfigured: the TV's own HLS codecs (h264 first); the config still wins.
        {
            var server = new FakeServer().On("GET", "/Items", "items_movies.json")
                .On("POST", $"/Items/{movie}/PlaybackInfo", "playbackinfo_directplay.json");
            await Plugin(server).Playback(movie, Q60R, startMs: 0);
            Eq("h264,hevc", server.Only("POST", $"/Items/{movie}/PlaybackInfo").Json.Obj("DeviceProfile").Objs("TranscodingProfiles")[0].Str("VideoCodec"),
                "jf tizen: the device's HLS codecs");
            var host = new Host();
            host.Settings["hlsVideoCodecs"] = "h264";
            server.Clear();
            await Plugin(server, host).Playback(movie, Q60R, startMs: 0);
            Eq("h264", server.Only("POST", $"/Items/{movie}/PlaybackInfo").Json.Obj("DeviceProfile").Objs("TranscodingProfiles")[0].Str("VideoCodec"),
                "jf tizen: the config overrides the device");
        }
        // aQuickConnectStoresTheUserThenTheToken (Android's setup flow, untested there): the code shown, the login stored.
        {
            var host = new Host(new Dictionary<string, string>());
            host.Settings.Remove("userId");
            var server = new FakeServer()
                .OnBody("POST", "/QuickConnect/Initiate", @"{""Code"":""123456"",""Secret"":""s e/c""}")
                .OnBody("GET", "/QuickConnect/Connect", @"{""Authenticated"":true}")
                .OnBody("POST", "/Users/AuthenticateWithQuickConnect", @"{""AccessToken"":""new-token"",""User"":{""Id"":""" + USER + @""",""Name"":""Mia""}}");
            var p = Plugin(server, host);
            var ui = new SetupUi();
            await p.Setup()(ui);
            Eq("123456", ui.Codes.FirstOrDefault(c => c != null && c != "✓"), "jf quick connect: the code shown");
            Eq(T("jellyfin.quick_connect.done", "Mia"), ui.Last, "jf quick connect: done");
            Eq("new-token", host.Secret("jellyfin.token"), "jf quick connect: token stored");
            Eq(USER, host.Setting("jellyfin", "userId"), "jf quick connect: user stored");
            Eq("s e/c", server.Only("GET", "/QuickConnect/Connect").Param("secret"), "jf quick connect: the secret encoded");
            True(!server.Requests.Any(r => r.Headers["Authorization"].Contains("Token=")), "jf quick connect: no token sent");
            True(p.Status().Ready, "jf quick connect: ready");
            Eq(USER, string.Join(",", Navi.Core.Json.Parse(host.Secret("jellyfin.tokens")) is Dictionary<string, object> qt ? qt.Keys : Enumerable.Empty<string>()),
                "jf quick connect: the login kept for the profiles");
        }
        await Profiles();
    }

    /// <summary>Profiles (I1; Android's ProfilesTest): one login per account, switching, signing one out, the server's public list.</summary>
    static async Task Profiles()
    {
        const string ben = "22222222222222222222222222222222";
        FakeServer Server() => new FakeServer()
            .OnBody("GET", "/Users/" + USER, @"{""Id"":""" + USER + @""",""Name"":""Anna"",""PrimaryImageTag"":""t1""}")
            .OnBody("POST", "/Users/AuthenticateByName", @"{""AccessToken"":""tok-ben"",""User"":{""Id"":""" + ben + @""",""Name"":""Ben""}}")
            .OnBody("GET", "/Users/Public", @"[{""Id"":""" + USER + @""",""Name"":""Anna"",""PrimaryImageTag"":""t1""},{""Id"":""" + ben + @""",""Name"":""Ben""},{""Id"":""nope"",""Name"":""X""}]")
            .On("POST", "/Sessions/Logout", null, code: 204);
        async Task<string> Names(JellyfinPlugin p) => string.Join(",", (await p.Accounts()).Select(a => a.Name));
        IEnumerable<string> Keys(Host h) => Navi.Core.Json.Parse(h.Secret("jellyfin.tokens")) is Dictionary<string, object> d ? d.Keys : Enumerable.Empty<string>();
        // theOldLoginIsTheFirstAccountAndASignInAddsOne
        {
            var host = new Host();
            var server = Server();
            var p = Plugin(server, host);
            Eq("Anna", await Names(p), "jf profiles: the old login is the first account");
            Eq(BASE + "/Users/" + USER + "/Images/Primary?tag=t1&maxWidth=400", (await p.Accounts()).Single().Image, "jf profiles: its picture");
            Eq(null, await p.SignIn("Ben", ""), "jf profiles: Ben signed in");
            var body = server.Only("POST", "/Users/AuthenticateByName");
            Eq("Ben", body.Json.Str("Username"), "jf profiles: the account's name sent");
            True(!body.Headers["Authorization"].Contains("Token="), "jf profiles: no token when signing in");
            Eq("Anna,Ben", await Names(p), "jf profiles: Ben beside Anna");
            Eq(USER, p.Account, "jf profiles: signing in keeps the active one");
            Eq(TOKEN, host.Secret("jellyfin.token"), "jf profiles: the active token stays");
            Eq(USER + "," + ben, string.Join(",", Keys(host).OrderBy(k => k)), "jf profiles: both logins kept");
        }
        // switchingTakesThatAccountsLogin
        {
            var host = new Host();
            var p = Plugin(Server(), host);
            await p.SignIn("Ben", "");
            True(await p.SwitchAccount(ben), "jf profiles: switched to Ben");
            Eq(ben, p.Account, "jf profiles: Ben active");
            Eq("tok-ben", host.Secret("jellyfin.token"), "jf profiles: Ben's token active");
            True(!await p.SwitchAccount("33333333333333333333333333333333"), "jf profiles: no login, no switch");
            Eq(ben, p.Account, "jf profiles: still Ben");
        }
        // signingTheActiveOneOutMakesTheNextActive
        {
            var host = new Host();
            var server = Server();
            var p = Plugin(server, host);
            await p.SignIn("Ben", "");
            await p.SignOutAccount(USER);
            Eq(ben, p.Account, "jf profiles: the next one active");
            Eq("tok-ben", host.Secret("jellyfin.token"), "jf profiles: its token active");
            Eq("Ben", await Names(p), "jf profiles: Anna gone");
            True(server.Only("POST", "/Sessions/Logout").Headers["Authorization"].EndsWith("Token=\"" + TOKEN + "\"", StringComparison.Ordinal),
                "jf profiles: the server forgets the signed-out login, with its own token");
            await p.SignOutAccount(ben);
            Eq(null, p.Account, "jf profiles: none left");
            Eq("", host.Secret("jellyfin.token"), "jf profiles: no token");
            Eq("", await Names(p), "jf profiles: no account");
        }
        // aWrongPasswordSaysSo
        {
            var server = new FakeServer().On("POST", "/Users/AuthenticateByName", null, code: 401);
            Eq(T("jellyfin.profiles.wrong"), await Plugin(server).SignIn("Ben", "x"), "jf profiles: a wrong password");
        }
        // theServersPublicAccountsWithoutForeignIds
        {
            var list = await Plugin(Server()).PublicAccounts();
            Eq("Anna,Ben", string.Join(",", list.Select(a => a.Name)), "jf profiles: the server's public accounts");
            Eq(null, list[1].Image, "jf profiles: no picture without a tag");
        }
    }

    sealed class SetupUi : ISetupUi
    {
        public readonly List<string> Codes = new List<string>();
        public string Last;
        public void Show(string status, string code = null, string hint = "") { Last = status; Codes.Add(code); }
        public Task<string> Ask(string prompt, bool numeric) => Task.FromResult<string>(null);
        public Task<int> Choose(string prompt, IReadOnlyList<string> options) => Task.FromResult(-1);
        public void Link(string url, string caption = "") { }
        public bool Cancelled => false;
    }
}
