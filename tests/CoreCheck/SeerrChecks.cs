using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.Seerr;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// Seerr (H2; Android's SeerrPluginTest, f542272, case by case): a fake Seerr as its v3.5.2 source answers — Quick Connect
/// per account, sessions by cookie, a 403 without one — and every query parameter against Seerr's spec. No network.
/// </summary>
static class SeerrChecks
{
    const string Base = "http://seerr.test:5055";
    const string Account = "11111111111111111111111111111111";
    const string Other = "22222222222222222222222222222222";

    /// <summary>
    /// Seerr's query parameters per call (seerr-api.yml v3.5.2): name → its allowed values (null: any). POSTs and the calls
    /// without parameters take none.
    /// </summary>
    static readonly Dictionary<string, Dictionary<string, string[]>> Spec = new Dictionary<string, Dictionary<string, string[]>>
    {
        ["GET /settings/public"] = new Dictionary<string, string[]>(),
        ["GET /auth/me"] = new Dictionary<string, string[]>(),
        ["GET /search"] = P(("query", null), ("page", null), ("language", null)),
        ["GET /discover/trending"] = P(("page", null), ("language", null), ("mediaType", new[] { "all", "movie", "tv" }), ("timeWindow", new[] { "day", "week" })),
        ["GET /discover/movies"] = P(("page", null), ("language", null), ("sortBy", new[] { "popularity.desc" }), ("genre", null)),
        ["GET /discover/tv"] = P(("page", null), ("language", null), ("sortBy", new[] { "popularity.desc" }), ("genre", null)),
        ["GET /discover/genreslider/movie"] = P(("language", null)),
        ["GET /discover/genreslider/tv"] = P(("language", null)),
        ["GET /discover/movies/upcoming"] = P(("page", null), ("language", null)),
        ["GET /discover/tv/upcoming"] = P(("page", null), ("language", null)),
        ["GET /movie/{id}"] = P(("language", null)),
        ["GET /tv/{id}"] = P(("language", null)),
        ["GET /request"] = P(("take", null), ("skip", null), ("sortDirection", new[] { "asc", "desc" }), ("requestedBy", null),
            ("mediaType", new[] { "movie", "tv", "all" }), ("sort", new[] { "added", "modified" }),
            ("filter", new[] { "all", "approved", "available", "pending", "processing", "unavailable", "failed", "deleted", "completed" })),
        ["GET /issue"] = P(("take", null), ("skip", null), ("requestedBy", null), ("sort", new[] { "added", "modified" }), ("filter", new[] { "all", "open", "resolved" })),
        ["POST /request"] = new Dictionary<string, string[]>(),
        ["POST /issue"] = new Dictionary<string, string[]>(),
        ["POST /auth/jellyfin"] = new Dictionary<string, string[]>(),
        ["POST /auth/jellyfin/quickconnect/initiate"] = new Dictionary<string, string[]>(),
        ["POST /auth/jellyfin/quickconnect/authenticate"] = new Dictionary<string, string[]>(),
    };

    static Dictionary<string, string[]> P(params (string name, string[] values)[] ps) => ps.ToDictionary(p => p.name, p => p.values);

    sealed class Req
    {
        public string Method, Url, Body;
        public IDictionary<string, string> Headers;
        public string Path { get { var p = Url.Substring((Base + "/api/v1").Length); int q = p.IndexOf('?'); return q < 0 ? p : p.Substring(0, q); } }
        public string Query { get { int q = Url.IndexOf('?'); return q < 0 ? "" : Url.Substring(q + 1); } }
        public Dictionary<string, object> Json => (Dictionary<string, object>)Navi.Core.Json.Parse(Body ?? "{}");
    }

    /// <summary>Seerr as its v3.5.2 source answers: Quick Connect, sessions by cookie, a 403 without one.</summary>
    sealed class FakeSeerr
    {
        public readonly List<Req> Requests = new List<Req>();
        /// <summary>Valid session cookies → Seerr user id.</summary>
        public readonly Dictionary<string, int> Sessions = new Dictionary<string, int>();
        public bool QuickConnect = true;
        /// <summary>The account's permission bits in <c>/auth/me</c> (the bell's „Alle“).</summary>
        public long Permissions;
        int nextSession = 1;
        readonly Dictionary<string, (int code, string body)> routes = new Dictionary<string, (int, string)>();

        public FakeSeerr On(string method, string path, string body, int code = 200) { routes[method + " " + path] = (code, body); return this; }

        static Http.Response R(int code, string body, string setCookie = null) =>
            new Http.Response(code, Encoding.UTF8.GetBytes(body ?? ""), setCookie == null ? null : new Dictionary<string, string> { ["set-cookie"] = setCookie });

        public Task<Http.Response> Handle(string method, string url, IDictionary<string, string> headers, byte[] body) =>
            Task.FromResult(Answer(method, url, headers, body));

        Http.Response Answer(string method, string url, IDictionary<string, string> headers, byte[] body)
        {
            var r = new Req { Method = method, Url = url, Headers = headers, Body = body == null ? null : Encoding.UTF8.GetString(body) };
            lock (Requests) Requests.Add(r);
            string cookie = null;
            if (headers.TryGetValue("Cookie", out var c)) { var m = Regex.Match(c, "connect\\.sid=([^;]+)"); if (m.Success) cookie = m.Groups[1].Value; }
            switch (r.Path)
            {
                case "/settings/public":
                    return R(200, "{\"movie4kEnabled\":false,\"series4kEnabled\":true,\"partialRequestsEnabled\":true,\"cacheImages\":true}");
                case "/auth/jellyfin/quickconnect/initiate":
                    return !QuickConnect ? R(404, "") : R(200, "{\"code\":\"123456\",\"secret\":\"" + new string('s', 32) + "\"}");
                case "/auth/jellyfin/quickconnect/authenticate":
                {
                    var sid = "s%3Asession" + nextSession++ + ".sig";
                    lock (Sessions) Sessions[sid] = 7;
                    return R(200, "{\"id\":7,\"jellyfinUserId\":\"" + Account + "\"}", "connect.sid=" + sid + "; Path=/; Expires=Wed, 29 Dec 2026 10:00:00 GMT; HttpOnly; SameSite=Lax");
                }
                case "/auth/jellyfin":
                {
                    if (r.Json.Str("password") != "geheim") return R(401, "");
                    var sid = "s%3Apw" + nextSession++ + ".sig";
                    lock (Sessions) Sessions[sid] = 9;
                    return R(200, "{\"id\":9,\"jellyfinUserId\":\"" + Other + "\"}", "connect.sid=" + sid + "; Path=/");
                }
            }
            int user;
            lock (Sessions) if (cookie == null || !Sessions.TryGetValue(cookie, out user)) return R(403, "{\"status\":403,\"error\":\"You do not have permission to access this endpoint\"}");
            if (r.Path == "/auth/me") return R(200, "{\"id\":" + user + ",\"permissions\":" + Permissions + "}");
            return routes.TryGetValue(method + " " + r.Path + "?" + r.Query, out var a) || routes.TryGetValue(method + " " + r.Path, out a)
                ? R(a.code, a.body) : R(404, "{}");
        }
    }

    sealed class Bench
    {
        public readonly AccountFakes.Host Host = new AccountFakes.Host { LibraryAccount = Account, Approves = true };
        public readonly FakeSeerr Seerr = new FakeSeerr();
        public readonly SeerrPlugin P = new SeerrPlugin();

        public Bench()
        {
            Host.Settings("seerr")["url"] = Base;
            P.Init(Host);
            P.Transport = Seerr.Handle;
            P.Clock = () => 1_790_000_000_000L;
        }

        public Dictionary<string, object> Sessions => (Dictionary<string, object>)Json.Parse(Host.Secret("seerr.sessions"));
    }

    static string Movie(int id, string title, int? status = null) =>
        "{\"id\":" + id + ",\"mediaType\":\"movie\",\"title\":\"" + title + "\",\"releaseDate\":\"2024-03-01\",\"posterPath\":\"/p" + id + ".jpg\"" +
        (status != null ? ",\"mediaInfo\":{\"id\":" + id * 10 + ",\"status\":" + status + "}" : "") + "}";

    static string Results(params string[] items) => "{\"results\":[" + string.Join(",", items) + "]}";

    static async Task RunAsync()
    {
        await TheFirstCallSignsInByQuickConnectAndKeepsTheSessionPerAccount();
        await AnExpiredSessionIsRenewedOnce();
        await ARefusedQuickConnectIsNotReady();
        await ASeriesIsRequestedWithItsSeasons();
        await DetailsNameTheSeasonsAndWhat4kAllows();
        await MyRequestsReadTheProgressAndNameTheirTitles();
        await AnIssueNeedsSeerrsOwnNumberOfTheTitle();
        await ACsrfProtectedServerGetsItsToken();
        DownloadsWithoutSizesReadAsUnknown();
        await PopularListsAcceptResultsWithoutMediaType();
        await EveryQueryParameterIsInSeerrsSpec();
        await OnlyTheirOwnIssues();
        await StatusAndPhoneSteps();
        await OnlyRequestsInTheLibraryComeAndOnlyNewOnesAreNamed();
        await EveryonesRequestsNeedAnAdminOrTheRightToSeeThem();
        A4kRequestNeedsThe4kVersion();
        await ATrailerInTheDisplayLanguageNeedsNoFurtherCall();
        await SeerrsEnglishTrailersComeAfterTheOriginalLanguage();
        await ChoosingTheTrailer();
        VideosAreYouTubesTrailersAndTeasers();
    }

    // ---- the trailer (owner 2026-12-05; Android's SeerrPluginTest, 67da25a) ------------------------------------------

    /// <summary>Seerr's <c>relatedVideos</c> as its <c>mapVideos</c> writes them (site, key, name, size, type, url).</summary>
    static Dictionary<string, object> Video(string key, string type, string site = "YouTube") => new Dictionary<string, object>
    {
        ["site"] = site, ["key"] = key, ["name"] = type + " " + key, ["size"] = 1080, ["type"] = type, ["url"] = "https://www.youtube.com/watch?v=" + key,
    };

    static string WithVideos(string o, string original, params Dictionary<string, object>[] v)
    {
        var d = (Dictionary<string, object>)Json.Parse(o);
        d["originalLanguage"] = original;
        d["relatedVideos"] = v.Cast<object>().ToList();
        return Json.Write(d);
    }

    static async Task ATrailerInTheDisplayLanguageNeedsNoFurtherCall()
    {
        var b = new Bench();
        b.P.Language = () => "de";
        // A German trailer and teaser of an English film: the trailer, and the teaser proves the answer is German.
        b.Seerr.On("GET", "/movie/603", WithVideos(Movie(603, "Matrix"), "en", Video("deTeaser01", "Teaser"),
            Video("clip", "Clip"), Video("deTrailer1", "Trailer"), Video("vimeo", "Trailer", site: "Vimeo")));
        b.Seerr.On("GET", "/movie/603?language=en", WithVideos(Movie(603, "Matrix"), "en", Video("enTrailer1", "Trailer")));
        await b.P.Details(MediaKind.Movie, 603);
        int before = b.Seerr.Requests.Count;
        Eq("https://www.youtube.com/watch?v=deTrailer1", await b.P.Trailer(MediaKind.Movie, 603), "seerr trailer: the display language's");
        // The details' own answer is kept; English is asked once to tell German trailers from Seerr's English ones.
        Eq("language=en", string.Join(",", b.Seerr.Requests.Skip(before).Select(r => r.Query)), "seerr trailer: only English asked");
    }

    static async Task SeerrsEnglishTrailersComeAfterTheOriginalLanguage()
    {
        var b = new Bench();
        b.P.Language = () => "de";
        var s = b.Seerr;
        // A French film without a German trailer: Seerr adds the English one; French has its own.
        s.On("GET", "/movie/77?language=de", WithVideos(Movie(77, "Amélie"), "fr", Video("enTrailer1", "Trailer")));
        s.On("GET", "/movie/77?language=en", WithVideos(Movie(77, "Amélie"), "fr", Video("enTrailer1", "Trailer")));
        s.On("GET", "/movie/77?language=fr", WithVideos(Movie(77, "Amélie"), "fr", Video("frTrailer1", "Trailer")));
        Eq("https://www.youtube.com/watch?v=frTrailer1", await b.P.Trailer(MediaKind.Movie, 77), "seerr trailer: the original language's");
        // No French video either: English.
        s.On("GET", "/movie/78?language=de", WithVideos(Movie(78, "Delicatessen"), "fr", Video("enTrailer2", "Trailer")));
        s.On("GET", "/movie/78?language=en", WithVideos(Movie(78, "Delicatessen"), "fr", Video("enTrailer2", "Trailer")));
        s.On("GET", "/movie/78?language=fr", WithVideos(Movie(78, "Delicatessen"), "fr", Video("enTrailer2", "Trailer")));
        Eq("https://www.youtube.com/watch?v=enTrailer2", await b.P.Trailer(MediaKind.Movie, 78), "seerr trailer: English last");
        // Nothing at all: no trailer, no button.
        s.On("GET", "/tv/5?language=de", WithVideos("{\"id\":5,\"name\":\"Stille\"}", "de"));
        s.On("GET", "/tv/5?language=en", WithVideos("{\"id\":5,\"name\":\"Stille\"}", "de"));
        Eq(null, await b.P.Trailer(MediaKind.Series, 5), "seerr trailer: none");
        // A title Seerr does not know.
        Eq(null, await b.P.Trailer(MediaKind.Movie, 404), "seerr trailer: unknown title");
    }

    static async Task ChoosingTheTrailer()
    {
        SeerrParse.Video V(string key, bool trailer) => new SeerrParse.Video(key, trailer);
        async Task<string> Pick(string display, string original, SeerrParse.Video[] first, Dictionary<string, SeerrParse.Video[]> other)
        {
            var asked = new List<string>();
            var got = await SeerrParse.Trailer(display, new SeerrParse.Videos(first, original), l =>
            {
                asked.Add(l);
                return Task.FromResult<IReadOnlyList<SeerrParse.Video>>(other.TryGetValue(l, out var v) ? v : new SeerrParse.Video[0]);
            });
            return (got?.Key ?? "null") + " / " + string.Join(",", asked);
        }
        var none = new Dictionary<string, SeerrParse.Video[]>();
        var en = new[] { V("e1", true), V("e2", false) };
        var withEn = new Dictionary<string, SeerrParse.Video[]> { ["en"] = en };
        // English display: the answer as it is, a trailer before a teaser, nothing asked.
        Eq("e1 / ", await Pick("en", "fr", new[] { V("e2", false), V("e1", true) }, none), "seerr trailer: English as it is");
        // Only trailers, the original is the display language or English: whichever they are, they are next. No call.
        Eq("x / ", await Pick("de", "en", new[] { V("x", true) }, withEn), "seerr trailer: only trailers, no call");
        // A German teaser beats Seerr's English trailers (English lists them too).
        Eq("t / en", await Pick("de", "en", new[] { V("t", false), V("e1", true) }, withEn), "seerr trailer: German teaser over English trailer");
        // German teaser and German trailer: the trailer.
        Eq("g / en", await Pick("de", "en", new[] { V("t", false), V("g", true) }, withEn), "seerr trailer: German trailer over teaser");
        // Nothing German, a Japanese film: Japanese before English, its teaser too.
        Eq("j / ja", await Pick("de", "ja", new SeerrParse.Video[0],
            new Dictionary<string, SeerrParse.Video[]> { ["ja"] = new[] { V("j", false) }, ["en"] = en }), "seerr trailer: the original's teaser");
        // Nothing anywhere but an English teaser.
        Eq("e2 / ja,en", await Pick("de", "ja", new SeerrParse.Video[0],
            new Dictionary<string, SeerrParse.Video[]> { ["en"] = new[] { V("e2", false) } }), "seerr trailer: an English teaser at last");
        Eq("null / en", await Pick("de", null, new SeerrParse.Video[0], none), "seerr trailer: nothing");
    }

    static void VideosAreYouTubesTrailersAndTeasers()
    {
        var v = SeerrParse.VideosOf((Dictionary<string, object>)Json.Parse(WithVideos("{}", "FR", Video("a", "Featurette"), Video("b", "Teaser"),
            Video("c", "Trailer", site: "Vimeo"), Video("d e", "Trailer"), Video("dQw4w9WgXcQ", "Trailer"))));
        Eq("b,dQw4w9WgXcQ", string.Join(",", v.List.Select(x => x.Key)), "seerr videos: YouTube's trailers and teasers");
        Eq("False,True", string.Join(",", v.List.Select(x => x.IsTrailer)), "seerr videos: which is a trailer");
        Eq("fr", v.Original, "seerr videos: the original language");
        Eq("https://www.youtube.com/watch?v=dQw4w9WgXcQ", v.List.Last().Url, "seerr videos: the address");
        // An older Seerr without videos.
        True(SeerrParse.VideosOf((Dictionary<string, object>)Json.Parse("{\"id\":1}")).List.Count == 0, "seerr videos: none");
    }

    // ---- the bell's calls (owner 2026-12-04; Android's SeerrAvailableTest, 1f2ae65) ------------------------------------

    static string BellMedia(int id, int tmdb, string type, int status, string seasons = null) =>
        "{\"id\":" + id + ",\"mediaType\":\"" + type + "\",\"tmdbId\":" + tmdb + ",\"status\":" + status + ",\"mediaAddedAt\":\"2026-09-01T10:00:00.000Z\"" +
        (seasons != null ? ",\"seasons\":" + seasons : "") + "}";

    static string BellSeason(int n, int status, string at = "2026-09-20T08:00:00.000Z") =>
        "{\"seasonNumber\":" + n + ",\"status\":" + status + ",\"updatedAt\":\"" + at + "\"}";

    static string BellRequest(int id, int status, string media, int by, params int[] seasons) =>
        "{\"id\":" + id + ",\"status\":" + status + ",\"media\":" + media + ",\"requestedBy\":{\"id\":" + by + ",\"displayName\":\"" +
        (by == 7 ? "Anna" : "Leo") + "\",\"jellyfinUserId\":\"AB-CD" + by + "\"},\"seasons\":[" +
        string.Join(",", seasons.Select(s => "{\"seasonNumber\":" + s + "}")) + "]}";

    static async Task OnlyRequestsInTheLibraryComeAndOnlyNewOnesAreNamed()
    {
        var b = new Bench();
        var seasons = "[" + BellSeason(2, 5) + "," + BellSeason(3, 3) + "]";
        b.Seerr.On("GET", "/request", Results(
            // A film Seerr marked completed.
            BellRequest(1, 5, BellMedia(11, 603, "movie", 5), 7),
            // Still downloading.
            BellRequest(2, 2, BellMedia(12, 604, "movie", 3), 7),
            // A series' season 2 is there, season 3 not: the request for 2 is available, the one for 2 and 3 is not.
            BellRequest(3, 2, BellMedia(13, 1399, "tv", 4, seasons), 9, 2),
            BellRequest(4, 2, BellMedia(13, 1399, "tv", 4, seasons), 7, 2, 3)));
        b.Seerr.On("GET", "/movie/603", "{\"id\":603,\"mediaType\":\"movie\",\"title\":\"Matrix\"}");
        b.Seerr.On("GET", "/tv/1399", "{\"id\":1399,\"name\":\"Drachen\"}");
        var got = await b.P.AvailableRequests(everyone: true, named: id => id == 1);
        Eq("1,3", string.Join(",", got.Select(r => r.Id)), "seerr bell: only requests in the library");
        Eq("Matrix", got[0].Title.Title, "seerr bell: a new one is named");
        // Request 3 was not to be named: its number alone, no lookup.
        Eq("#1399", got[1].Title.Title, "seerr bell: an old one keeps its number");
        True(!b.Seerr.Requests.Any(r => r.Path == "/tv/1399"), "seerr bell: no lookup for it");
        True(got.All(r => r.Title.Status == Availability.Available), "seerr bell: available");
        True(got[0].Mine && !got[1].Mine, "seerr bell: whose they are");
        Eq("Leo", got[1].RequestedBy, "seerr bell: who asked");
        Eq("abcd9", got[1].RequesterAccount, "seerr bell: the library account behind it");
        Eq("2", string.Join(",", got[1].Seasons), "seerr bell: the seasons asked for");
        // The season's own change is when it got there.
        Eq(SeerrParse.IsoMillis("2026-09-20T08:00:00.000Z"), (long?)got[1].AvailableAt, "seerr bell: when the season got there");
        // Everyone's: no requestedBy; the latest changes first.
        var q = b.Seerr.Requests.Last(r => r.Path == "/request").Query;
        True(!q.Contains("requestedBy") && q.Contains("sort=modified"), "seerr bell: everyone's, the latest changes first");
        await b.P.AvailableRequests(everyone: false, named: _ => false);
        True(b.Seerr.Requests.Last(r => r.Path == "/request").Query.Contains("requestedBy=7"), "seerr bell: the own only");
    }

    static async Task EveryonesRequestsNeedAnAdminOrTheRightToSeeThem()
    {
        var b = new Bench();
        b.Seerr.Permissions = 32L; // REQUEST only
        True(!await b.P.SeesAllRequests(), "seerr bell: REQUEST alone sees the own");
        var p2 = new SeerrPlugin();
        p2.Init(b.Host);
        p2.Transport = b.Seerr.Handle;
        p2.Clock = () => 1_790_000_000_000L;
        b.Seerr.Permissions = 16384L; // REQUEST_VIEW
        True(await p2.SeesAllRequests(), "seerr bell: REQUEST_VIEW sees everyone's");
        True(SeerrParse.SeesAll(2L) && SeerrParse.SeesAll(16L | 32L) && !SeerrParse.SeesAll(0L), "seerr bell: admin and manage requests");
        // Asked once per account for a while.
        int asked = b.Seerr.Requests.Count(r => r.Path == "/auth/me");
        await p2.SeesAllRequests();
        Eq(asked, b.Seerr.Requests.Count(r => r.Path == "/auth/me"), "seerr bell: asked once per account");
    }

    static void A4kRequestNeedsThe4kVersion()
    {
        var m = (Dictionary<string, object>)Json.Parse(BellMedia(20, 700, "movie", 5));
        m["status4k"] = 3.0;
        var r = (Dictionary<string, object>)Json.Parse(BellRequest(5, 2, "{}", 7));
        r["media"] = m;
        r["is4k"] = true;
        True(!SeerrParse.RequestAvailable(r), "seerr bell: the 4K version is not there");
        m["status4k"] = 5.0;
        True(SeerrParse.RequestAvailable(r), "seerr bell: the 4K version is there");
        Eq(MediaKind.Movie, SeerrParse.Request(r, 0L, (k, t) => null, 7, available: true).Title.Kind, "seerr bell: a 4K film");
    }

    static async Task TheFirstCallSignsInByQuickConnectAndKeepsTheSessionPerAccount()
    {
        var b = new Bench();
        b.Seerr.On("GET", "/search", Results(Movie(603, "Matrix", 5), "{\"id\":1,\"mediaType\":\"person\",\"name\":\"X\"}"));
        True(!b.P.Status().Ready, "seerr: not ready before a login");
        var hits = await b.P.Search("die matrix");
        Eq("Matrix", string.Join(",", hits.Select(h => h.Title)), "seerr: films and series only");
        Eq(Availability.Available, hits[0].Status, "seerr: available");
        // Seerr's own image cache, at a poster's size.
        Eq(Base + "/imageproxy/tmdb/t/p/w342/p603.jpg", hits[0].Poster, "seerr: the poster through Seerr's cache");
        Eq("123456", string.Join(",", b.Host.Approved), "seerr: the library approved the code");
        True(b.Seerr.Requests.First(r => r.Path == "/search").Query.StartsWith("query=die%20matrix&", StringComparison.Ordinal), "seerr: a space as %20");
        True(b.Host.Secret("seerr.sessions").Contains(Account), "seerr: the session kept per account");
        True(b.P.Status().Ready, "seerr: ready after the login");
        // Another profile signs in by itself, with its own session.
        b.Host.LibraryAccount = Other;
        True(b.P.Status().Ready, "seerr: another profile is ready (Quick Connect worked once)");
        await b.P.Search("x");
        Eq(2, b.Host.Approved.Count, "seerr: the other profile signed in");
        var all = b.Sessions;
        True(all.Obj(Account).Str("c") != all.Obj(Other).Str("c"), "seerr: a session per account");
    }

    static async Task AnExpiredSessionIsRenewedOnce()
    {
        var b = new Bench();
        b.Seerr.On("GET", "/discover/trending", Results(Movie(1, "A")));
        await b.P.Discover(DiscoverList.Trending);
        lock (b.Seerr.Sessions) b.Seerr.Sessions.Clear();
        Eq(1, (await b.P.Discover(DiscoverList.Trending)).Titles.Count, "seerr: answered after a renewal");
        Eq(2, b.Host.Approved.Count, "seerr: renewed once");
    }

    static async Task ARefusedQuickConnectIsNotReady()
    {
        var b = new Bench();
        b.Host.Approves = false;
        await Throws(() => b.P.Search("x"), "did not approve", "seerr: the library refused the code");
        True(!b.P.Status().Ready, "seerr: not ready without a login");
        // An old Seerr (no Quick Connect): the phone page's login with user and password.
        b.Host.Approves = true;
        b.Seerr.QuickConnect = false;
        await Throws(() => b.P.Search("x"), "before 3.4", "seerr: no Quick Connect");
        Eq(T("seerr.phone.user_first"), await b.P.PhoneInput(SeerrPlugin.LoginPassword, "geheim"), "seerr phone: the user first");
        await b.P.PhoneInput(SeerrPlugin.LoginUser, "ben");
        Eq(T("seerr.phone.refused"), await b.P.PhoneInput(SeerrPlugin.LoginPassword, "falsch"), "seerr phone: a wrong password");
        Eq(null, await b.P.PhoneInput(SeerrPlugin.LoginPassword, "geheim"), "seerr phone: signed in");
        // The session is the Jellyfin user's who signed in; the password is nowhere.
        True(b.Sessions.ContainsKey(Other), "seerr phone: the session belongs to the user who signed in");
        True(!b.Host.Secrets.Values.Any(v => v.Contains("geheim")) && !Json.Write(b.Host.Settings("seerr")).Contains("geheim"), "seerr phone: the password is not kept");
        b.Host.LibraryAccount = Other;
        True(b.P.Status().Ready, "seerr phone: that profile is ready");
    }

    static async Task ASeriesIsRequestedWithItsSeasons()
    {
        var b = new Bench();
        b.Seerr.On("POST", "/request", "{}", 201);
        Eq(null, await b.P.Request(MediaKind.Series, 1399, new[] { 3, 2, 3 }, true), "seerr: a series requested");
        var body = b.Seerr.Requests.Last(r => r.Path == "/request").Json;
        Eq("tv", body.Str("mediaType"), "seerr request: tv");
        Eq(1399, body.Int("mediaId"), "seerr request: the TMDB number");
        Eq("[2,3]", Json.Write(body["seasons"]), "seerr request: the seasons, each once, sorted");
        True(body.Bool("is4k"), "seerr request: 4K");
        Eq(null, await b.P.Request(MediaKind.Series, 1399, null, false), "seerr: every season");
        Eq("all", b.Seerr.Requests.Last(r => r.Path == "/request").Json.Str("seasons"), "seerr request: all");
        Eq(null, await b.P.Request(MediaKind.Movie, 603, null, false), "seerr: a film");
        True(!b.Seerr.Requests.Last(r => r.Path == "/request").Json.ContainsKey("seasons"), "seerr request: a film has no seasons");
        b.Seerr.On("POST", "/request", "{\"message\":\"exists\"}", 409);
        Eq(T("seerr.error.exists"), await b.P.Request(MediaKind.Movie, 603, null, false), "seerr: requested already");
        b.Seerr.On("POST", "/request", "{\"message\":\"No seasons available to request\"}", 202);
        Eq(T("seerr.error.nothing_left"), await b.P.Request(MediaKind.Series, 1399, null, false), "seerr: nothing left");
    }

    static string Season(int n, int episodes) => "{\"seasonNumber\":" + n + ",\"episodeCount\":" + episodes + ",\"airDate\":\"2012-04-01\"}";

    static async Task DetailsNameTheSeasonsAndWhat4kAllows()
    {
        var b = new Bench();
        b.Seerr.On("GET", "/tv/1399", "{\"id\":1399,\"name\":\"Drachen\",\"firstAirDate\":\"2011-04-17\",\"seasons\":[" +
            string.Join(",", Season(0, 3), Season(1, 10), Season(2, 10), Season(3, 8)) +
            "],\"mediaInfo\":{\"id\":44,\"status\":4,\"seasons\":[{\"seasonNumber\":1,\"status\":5},{\"seasonNumber\":2,\"status\":3}]}}");
        var d = await b.P.Details(MediaKind.Series, 1399);
        Eq(Availability.Partial, d.Title.Status, "seerr details: partly available");
        Eq("1,2,3", string.Join(",", d.Seasons.Select(s => s.Number)), "seerr details: the seasons without the specials");
        Eq("Available,Processing,Unknown", string.Join(",", d.Seasons.Select(s => s.Status)), "seerr details: each season's state");
        True(d.Can4k, "seerr details: a series' 4K");
        Eq(44, d.MediaId, "seerr details: Seerr's own number");
        Eq(2011, d.Title.Year, "seerr details: the year");
        // Not at Seerr.
        Eq(null, await b.P.Details(MediaKind.Movie, 5), "seerr details: unknown");
    }

    static async Task MyRequestsReadTheProgressAndNameTheirTitles()
    {
        var b = new Bench();
        var media = "{\"id\":12,\"mediaType\":\"movie\",\"tmdbId\":603,\"status\":3,\"downloadStatus\":[" +
            "{\"size\":1000,\"sizeLeft\":250,\"estimatedCompletionTime\":\"2026-09-21T14:33:20.000Z\"},{\"size\":\"?\"}]}";
        var tv = "{\"id\":13,\"mediaType\":\"tv\",\"tmdbId\":1399,\"status\":5,\"mediaAddedAt\":\"2026-09-01T10:00:00.000Z\"}";
        b.Seerr.On("GET", "/request", Results(
            "{\"id\":1,\"status\":2,\"is4k\":false,\"createdAt\":\"2026-09-20T10:00:00.000Z\",\"media\":" + media + "}",
            "{\"id\":2,\"status\":5,\"media\":" + tv + ",\"seasons\":[{\"seasonNumber\":2},{\"seasonNumber\":1}]}",
            "{\"id\":3,\"status\":2}"));
        b.Seerr.On("GET", "/movie/603", Movie(603, "Matrix"));
        b.Seerr.On("GET", "/tv/1399", "{\"id\":1399,\"name\":\"Drachen\"}");
        var mine = await b.P.MyRequests();
        Eq("Matrix,Drachen", string.Join(",", mine.Select(r => r.Title.Title)), "seerr mine: the titles named");
        True(Math.Abs(mine[0].Progress - 0.75f) < 0.001f, "seerr mine: the download's progress");
        Eq(RequestState.Approved, mine[0].State, "seerr mine: approved");
        Eq(Availability.Processing, mine[0].Title.Status, "seerr mine: processing");
        // 1 790 000 000 000 → 1 790 001 200 000: 20 minutes.
        Eq(20, mine[0].MinutesLeft, "seerr mine: minutes left");
        Eq("1,2", string.Join(",", mine[1].Seasons), "seerr mine: the seasons sorted");
        True(mine[1].AvailableAt > 0, "seerr mine: available since");
        Eq(-1f, mine[1].Progress, "seerr mine: nothing downloads");
        // The person's own: Seerr's user number from the login.
        True(b.Seerr.Requests.Last(r => r.Path == "/request").Query.Contains("requestedBy=7"), "seerr mine: requestedBy the user");
    }

    static async Task AnIssueNeedsSeerrsOwnNumberOfTheTitle()
    {
        var b = new Bench();
        b.Seerr.On("GET", "/movie/603", Movie(603, "Matrix", 5));
        b.Seerr.On("POST", "/issue", "{}", 201);
        Eq(null, await b.P.ReportIssue(MediaKind.Movie, 603, IssueKind.Subtitles, 0, 0, ""), "seerr issue: reported");
        var body = b.Seerr.Requests.Last(r => r.Path == "/issue").Json;
        Eq(6030, body.Int("mediaId"), "seerr issue: Seerr's number of the title");
        Eq(3, body.Int("issueType"), "seerr issue: subtitles");
        Eq(T("seerr.issue.no_note"), body.Str("message"), "seerr issue: a note when none");
        True(!body.ContainsKey("problemSeason"), "seerr issue: the whole title");
        b.Seerr.On("GET", "/movie/604", Movie(604, "Neu"));
        Eq(T("seerr.error.unknown_title"), await b.P.ReportIssue(MediaKind.Movie, 604, IssueKind.Video, 0, 0, "x"), "seerr issue: a title Seerr does not hold");
    }

    static async Task ACsrfProtectedServerGetsItsToken()
    {
        var b = new Bench();
        var inner = b.Seerr;
        b.P.Transport = async (m, u, h, body) =>
        {
            if (m == "POST" && (!h.TryGetValue("X-XSRF-TOKEN", out var t) || t != "tok")) return new Http.Response(403, Encoding.UTF8.GetBytes("{\"error\":\"invalid csrf token\"}"));
            var r = await inner.Handle(m, u, h, body);
            return u.EndsWith("/settings/public", StringComparison.Ordinal)
                ? new Http.Response(r.Code, r.Body, new Dictionary<string, string> { ["set-cookie"] = "_csrf=sec; Path=/; HttpOnly, XSRF-TOKEN=tok; Path=/" })
                : r;
        };
        inner.On("GET", "/search", Results());
        await b.P.Search("x");
        var init = inner.Requests.First(r => r.Path == "/auth/jellyfin/quickconnect/initiate");
        True(init.Headers["Cookie"].Contains("_csrf=sec"), "seerr csrf: the secret cookie sent");
    }

    static void DownloadsWithoutSizesReadAsUnknown()
    {
        Eq((-1f, -1), SeerrParse.Download(O("{\"downloadStatus\":[{\"sizeLeft\":5}]}"), false, 0), "seerr download: no size");
        Eq((-1f, -1), SeerrParse.Download(null, false, 0), "seerr download: none");
        Eq("s%3Aabc.def", SeerrParse.SessionCookie("x=1; Path=/, connect.sid=s%3Aabc.def; Path=/; Expires=Wed, 29 Dec 2026 10:00:00 GMT"), "seerr: the session cookie");
        // A picture path that leaves TMDB's tree is refused.
        Eq(null, new SeerrParse.Images(Base, false).Poster("//evil.test/x.jpg"), "seerr: a foreign picture refused");
        Eq("https://image.tmdb.org/t/p/w342/a.jpg", new SeerrParse.Images(Base, false).Poster("/a.jpg"), "seerr: TMDB's picture");
    }

    static async Task PopularListsAcceptResultsWithoutMediaType()
    {
        var b = new Bench();
        b.Seerr.On("GET", "/discover/movies", Results("{\"id\":603,\"title\":\"Matrix\"}"));
        b.Seerr.On("GET", "/discover/tv", Results("{\"id\":1399,\"name\":\"Drachen\"}"));
        Eq(MediaKind.Movie, (await b.P.Discover(DiscoverList.PopularMovies)).Titles.Single().Kind, "seerr: popular films without mediaType");
        Eq(MediaKind.Series, (await b.P.Discover(DiscoverList.PopularSeries)).Titles.Single().Kind, "seerr: popular series without mediaType");
    }

    /// <summary>
    /// Seerr's OpenAPI validator answers 400 to a query parameter its spec does not name (live 2026-11-29: <c>/issue?
    /// createdBy=</c> broke Meine Anfragen). Every call the plugin makes, against the query parameters and values of
    /// seerr-api.yml v3.5.2.
    /// </summary>
    static async Task EveryQueryParameterIsInSeerrsSpec()
    {
        var b = new Bench();
        var s = b.Seerr;
        s.On("GET", "/search", Results());
        foreach (var d in new[] { "/discover/trending", "/discover/movies", "/discover/tv", "/discover/movies/upcoming", "/discover/tv/upcoming" }) s.On("GET", d, Results());
        s.On("GET", "/movie/603", Movie(603, "Matrix", 5));
        s.On("GET", "/tv/1399", "{\"id\":1399,\"name\":\"Drachen\"}");
        s.On("GET", "/request", Results());
        s.On("GET", "/issue", Results());
        s.On("POST", "/request", "{}", 201);
        s.On("POST", "/issue", "{}", 201);
        await b.P.Search("die matrix");
        foreach (DiscoverList l in Enum.GetValues(typeof(DiscoverList))) await b.P.Discover(l);
        s.On("GET", "/discover/genreslider/movie", "[{\"id\":878,\"name\":\"Science Fiction\",\"backdrops\":[\"/scifi.jpg\"]}]");
        s.On("GET", "/discover/genreslider/tv", "[]");
        Eq(878, (await b.P.Genres(MediaKind.Movie)).Single().Id, "seerr genres: one");
        Eq(Base + "/imageproxy/tmdb/t/p/w1280/scifi.jpg", (await b.P.Genres(MediaKind.Movie)).Single().Backdrop, "seerr genres: its backdrop");
        True((await b.P.Genres(MediaKind.Series)).Count == 0, "seerr genres: none");
        s.On("GET", "/discover/movies", "{\"totalPages\":3,\"results\":[{\"id\":99,\"title\":\"Science Fiction\"}]}");
        var filtered = await b.P.Discover(DiscoverList.PopularMovies, page: 2, genreId: 878);
        Eq(MediaKind.Movie, filtered.Titles.Single().Kind, "seerr discover: a genre's films");
        True(filtered.HasMore, "seerr discover: more pages");
        True(s.Requests.Last(r => r.Path == "/discover/movies").Query.Contains("genre=878"), "seerr discover: the genre asked");
        await b.P.Details(MediaKind.Movie, 603);
        await b.P.Details(MediaKind.Series, 1399);
        b.P.Language = () => "de";
        await b.P.Trailer(MediaKind.Movie, 603);
        b.P.Language = () => "en";
        await b.P.MyRequests();
        await b.P.AvailableRequests(everyone: false);
        await b.P.AvailableRequests(everyone: true);
        await b.P.MyIssues();
        await b.P.Request(MediaKind.Series, 1399, new[] { 1 }, false);
        await b.P.ReportIssue(MediaKind.Movie, 603, IssueKind.Audio, 0, 0, "x");
        True(s.Requests.Count > 10, "seerr spec: the calls were made");
        foreach (var r in s.Requests)
        {
            var path = Regex.Replace(r.Path, "^/(movie|tv)/\\d+$", "/$1/{id}");
            if (!Spec.TryGetValue(r.Method + " " + path, out var allowed)) { Fail("seerr spec: " + r.Method + " " + path + " is not in Seerr's spec"); continue; }
            foreach (var pair in r.Query.Split('&').Where(x => x.Length > 0))
            {
                int eq = pair.IndexOf('=');
                var name = eq < 0 ? pair : pair.Substring(0, eq);
                var value = Uri.UnescapeDataString(eq < 0 ? "" : pair.Substring(eq + 1));
                if (!allowed.TryGetValue(name, out var values)) { Fail("seerr spec: " + r.Method + " " + path + ": unknown query parameter '" + name + "'"); continue; }
                if (values != null && !values.Contains(value)) Fail("seerr spec: " + r.Method + " " + path + ": " + name + "=" + value + " not one of " + string.Join(",", values));
                else Pass();
            }
        }
    }

    static async Task OnlyTheirOwnIssues()
    {
        var b = new Bench();
        string Issue(int id, int by) => "{\"id\":" + id + ",\"issueType\":2,\"status\":1,\"createdBy\":{\"id\":" + by + "},\"media\":{\"mediaType\":\"movie\",\"tmdbId\":603}}";
        b.Seerr.On("GET", "/movie/603", Movie(603, "Matrix", 5));
        b.Seerr.On("GET", "/issue", Results(Issue(1, 7), Issue(2, 3), Issue(3, 7)));
        // The signed-in user is Seerr's user 7 (the fake's Quick Connect login).
        var mine = await b.P.MyIssues();
        Eq("1,3", string.Join(",", mine.Select(i => i.Id)), "seerr issues: only their own");
        Eq("Matrix", mine[0].Title.Title, "seerr issues: the title named");
        Eq(IssueKind.Audio, mine[0].Kind, "seerr issues: the kind");
    }

    /// <summary>Tizen's own: the statuses, the setup and the phone page's steps by state (Android's, no network).</summary>
    static async Task StatusAndPhoneSteps()
    {
        var host = new AccountFakes.Host();
        var p = new SeerrPlugin();
        p.Init(host);
        Eq(T("seerr.status.no_url"), p.Status().Text, "seerr status: no address");
        Eq(T("plugin.short.not_set_up"), p.Status().Short, "seerr short: not set up");
        True(!p.HasSetup && p.Setup() == null, "seerr: no setup without an address");
        Eq(1, p.PhoneSteps().Count, "seerr phone: the address alone");
        True(p.ProtectedKeys.Contains("url"), "seerr: the address is protected");
        Eq("sessions", string.Join(",", p.SecretNames), "seerr: one secret");
        Eq("no address", await p.Check(), "seerr check: no address");
        host.Settings("seerr")["url"] = Base;
        Eq(T("seerr.status.no_library"), p.Status().Text, "seerr status: no library account");
        True(p.HasSetup, "seerr: a setup once the address is set");
        host.LibraryAccount = Account;
        Eq(T("seerr.status.signed_out"), p.Status().Text, "seerr status: signed out");
        var steps = p.PhoneSteps();
        Eq("input,text,action,input,input", string.Join(",", steps.Select(s => s.Kind)), "seerr phone: the login's steps");
        True(steps.OfType<PhoneStep.Input>().Single(i => i.Key == SeerrPlugin.LoginPassword).Secret, "seerr phone: the password is a secret field");
        var fake = new FakeSeerr();
        p.Transport = fake.Handle;
        Eq("reachable, not signed in", await p.Check(), "seerr check: reachable, read-only");
        True(fake.Requests.All(r => r.Method == "GET"), "seerr check: nothing changes");
        host.Approves = true;
        Eq(null, await p.PhoneInput(SeerrPlugin.SignInKey, ""), "seerr phone: Automatisch anmelden");
        True(p.PhoneSteps().Any(s => s is PhoneStep.Done), "seerr phone: signed in");
        Eq("reachable, signed in", await p.Check(), "seerr check: signed in");
        host.Approves = false;
        host.LibraryAccount = Other;
        Eq(T("seerr.phone.quick_connect_failed"), await p.PhoneInput(SeerrPlugin.SignInKey, ""), "seerr phone: Automatisch anmelden failed");
    }
}
