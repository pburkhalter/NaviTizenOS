using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Seerr
{
    /// <summary>
    /// Seerr (github.com/seerr-team/seerr, API v1; H2, owner 2026-11-29; Android's SeerrPlugin.kt, f542272): finds films and
    /// series also outside the library, asks for them (the server approves by itself), follows the person's requests and
    /// reports problems. Optional: nothing of it shows unless <see cref="Status"/> is ready.
    ///
    /// Login per media-library account (I1's profiles), each with its own Seerr session (the <c>connect.sid</c> cookie,
    /// secret <c>seerr.sessions</c>: account → cookie and Seerr's user number). Zero-click through Seerr's Jellyfin Quick
    /// Connect (since v3.4): Seerr starts it, the library approves the code with the account's own login
    /// (<see cref="ILibraryBroker.ApproveLibraryLogin"/>), Seerr signs in. A refused or expired session is renewed that way
    /// once. Older servers: the phone page sends a Jellyfin user and password once to <c>/auth/jellyfin</c> (the password is
    /// never kept).
    ///
    /// Android-only: Android routes the Seerr address through its Tailscale tunnel (PluginRegistry.requestAddresses); Tizen
    /// has no tunnel, so the address is reached directly. Tizen's own: <see cref="Check"/> (read-only).
    /// </summary>
    public sealed class SeerrPlugin : MediaRequestsBase
    {
        public const string Url = "url";
        public const string Sessions = "sessions";
        /// <summary>Config: a Quick Connect login worked once, so every profile signs in by itself.</summary>
        public const string QuickConnect = "quickConnect";
        public const string LoginUser = "loginUser";
        public const string LoginPassword = "loginPassword";
        public const string SignInKey = "signIn";
        const string Cookie = "connect.sid";
        const string CsrfSecret = "_csrf";
        const string CsrfToken = "XSRF-TOKEN";
        const int Page = 20;
        /// <summary>Issues asked at once: everybody's for an admin, so more than the person's own <see cref="Page"/>.</summary>
        const int IssuesAsked = 50;
        /// <summary>Requests asked at once for the bell: everybody's latest changes, so more than the person's own <see cref="Page"/>.</summary>
        const int AvailablePage = 50;
        const long PublicMs = 10 * 60_000L;
        const int MaxTitles = 500;
        const int MaxVideos = 200;
        const string Example = "https://seerr.example.com";

        public override string Id => "seerr";
        public override string Name => "Seerr";
        public override string Description => T("seerr.description");
        public override IReadOnlyList<string> SecretNames { get; } = new[] { Sessions };
        public override IReadOnlyList<Field> Fields => new[] { new Field(Url, T("seerr.field.url"), hint: Example, address: true) };

        /// <summary>One HTTP exchange (method, URL, headers, body); the checks answer with a fake Seerr.</summary>
        internal Func<string, string, IDictionary<string, string>, byte[], Task<Http.Response>> Transport { get; set; } =
            (m, u, h, b) => Http.Request(m, u, h, b, timeoutMs: 8000);

        internal Func<long> Clock { get; set; } = () => NowMs;

        /// <summary>The display language Seerr is asked in (the checks set another one).</summary>
        internal Func<string> Language { get; set; } = DisplayLanguage;

        /// <summary>The CSRF cookies of a server with CSRF protection (<c>_csrf</c>, <c>XSRF-TOKEN</c>), kept from any answer.</summary>
        readonly ConcurrentDictionary<string, string> csrf = new ConcurrentDictionary<string, string>();
        /// <summary>One renewal per account at a time (<see cref="Renewal"/>).</summary>
        readonly ConcurrentDictionary<string, Renewal> renewals = new ConcurrentDictionary<string, Renewal>();
        /// <summary>Accounts whose Quick Connect login Seerr refused (an account it does not know): not ready until the next start.</summary>
        readonly ConcurrentDictionary<string, bool> refused = new ConcurrentDictionary<string, bool>();
        /// <summary>Titles already read (a request names only its TMDB number), by <see cref="RequestTitle.Key"/>; a few hundred at most.</summary>
        readonly ConcurrentDictionary<string, RequestTitle> titles = new ConcurrentDictionary<string, RequestTitle>();
        readonly object keepLock = new object();
        volatile Tuple<long, Dictionary<string, object>> publicSettings;
        /// <summary>Titles' videos per language ("movie:603:de"), from their details: a trailer asks only what it lacks.</summary>
        readonly ConcurrentDictionary<string, SeerrParse.Videos> videos = new ConcurrentDictionary<string, SeerrParse.Videos>();
        /// <summary>Per account: when <see cref="SeesAllRequests"/> was asked and its answer.</summary>
        readonly ConcurrentDictionary<string, Tuple<long, bool>> seesAll = new ConcurrentDictionary<string, Tuple<long, bool>>();

        string Base => S(Url).TrimEnd('/');
        string Account => Host.LibraryAccount ?? "";

        bool Flag(string key)
        {
            var v = Host.Setting(Id, key);
            return v is bool b ? b : v is string s && bool.TryParse(s, out var p) && p;
        }

        void Log(string text) => Host.Log("seerr: " + text);

        public override PluginStatus Status()
        {
            var acc = Account;
            if (Base.Length == 0) return new PluginStatus(false, T("seerr.status.no_url"), T("plugin.short.not_set_up"));
            if (acc.Length == 0) return new PluginStatus(false, T("seerr.status.no_library"), T("plugin.short.signed_out"));
            if (refused.ContainsKey(acc)) return new PluginStatus(false, T("seerr.status.refused"), T("plugin.short.signed_out"));
            if (Session(acc) != null || Flag(QuickConnect)) return new PluginStatus(true, T("seerr.status.ready"));
            return new PluginStatus(false, T("seerr.status.signed_out"), T("plugin.short.signed_out"));
        }

        /// <summary>The wizard and Einstellungen: the zero-click login, else the phone page's. Only once the address is set.</summary>
        public override SetupFlow Setup() => Base.Length == 0 ? null : (SetupFlow)(async ui =>
        {
            ui.Show(T("seerr.setup.signing_in"));
            Exception problem = null;
            try { await SignIn(Account).ConfigureAwait(false); }
            catch (Exception e) { Log("login: " + e.Message); problem = e; }
            if (problem == null) { ui.Show(T("seerr.setup.done")); return; }
            ui.Show(T("seerr.setup.phone"), hint: T("seerr.setup.phone_hint"));
            ui.Link(Host.PhoneSetupUrl(Id), T("seerr.setup.phone_caption"));
            while (!ui.Cancelled && Session(Account) == null) await Task.Delay(1000).ConfigureAwait(false);
            if (Session(Account) != null) ui.Show(T("seerr.setup.done"));
        });

        public override bool HasSetup => Base.Length > 0;

        public override IReadOnlyList<PhoneStep> PhoneSteps()
        {
            var outp = new List<PhoneStep> { new PhoneStep.Input(Url, T("seerr.field.url"), hint: Example) };
            if (Base.Length == 0) return outp;
            var acc = Account;
            if (acc.Length == 0) outp.Add(new PhoneStep.Text(T("seerr.status.no_library")));
            else if (Session(acc) != null) outp.Add(new PhoneStep.Done(T("seerr.phone.signed_in")));
            else
            {
                outp.Add(new PhoneStep.Text(T("seerr.phone.text")));
                outp.Add(new PhoneStep.Action(SignInKey, T("seerr.phone.quick_connect")));
                outp.Add(new PhoneStep.Input(LoginUser, T("seerr.phone.user"), hint: S(LoginUser)));
                outp.Add(new PhoneStep.Input(LoginPassword, T("seerr.phone.password"), secret: true, button: T("seerr.phone.sign_in")));
            }
            return outp;
        }

        public override async Task<string> PhoneInput(string key, string value)
        {
            switch (key)
            {
                // A new address: Navi dropped the sessions already; try the zero-click login at once.
                case Url:
                case SignInKey:
                    try
                    {
                        csrf.Clear();
                        publicSettings = null;
                        await SignIn(Account).ConfigureAwait(false);
                        return null;
                    }
                    catch (Exception e)
                    {
                        Log("login: " + e.Message);
                        return key == Url ? null : T("seerr.phone.quick_connect_failed");
                    }
                case LoginUser:
                    Host.EditSettings(Id, st => st[LoginUser] = (value ?? "").Trim());
                    return null;
                case LoginPassword:
                    return await PasswordLogin(S(LoginUser), value ?? "").ConfigureAwait(false);
                default:
                    return null;
            }
        }

        /// <summary>Tizen-only: read-only (Seerr's public settings, and whether the active profile's session still counts); never signs in.</summary>
        public override async Task<string> Check()
        {
            if (Base.Length == 0) return "no address";
            var r = await Send("GET", "/settings/public", null, null).ConfigureAwait(false);
            Http.RequireOk(r, "Seerr");
            var line = "reachable";
            var acc = Account;
            if (acc.Length == 0) return line + ", no library account";
            var cookie = Session(acc);
            if (cookie == null) return line + (Flag(QuickConnect) ? ", signs in on first use" : ", not signed in");
            return line + (await Me(cookie).ConfigureAwait(false) != null ? ", signed in" : ", session expired (renewed on first use)");
        }

        // ---- IMediaRequests -------------------------------------------------------------------------------------------

        public override async Task<IReadOnlyList<RequestTitle>> Search(string query)
        {
            var q = (query ?? "").Trim();
            if (q.Length == 0) return new RequestTitle[0];
            // Seerr wants %20, not "+", for a space.
            var o = await Get("/search?query=" + Uri.EscapeDataString(q) + "&page=1&language=" + Lang()).ConfigureAwait(false);
            return Remember(SeerrParse.Titles(o, await Images().ConfigureAwait(false), Clock()));
        }

        public override async Task<DiscoverPage> Discover(DiscoverList list, int page = 1, int? genreId = null)
        {
            string path;
            switch (list)
            {
                case DiscoverList.Trending: path = "/discover/trending"; break;
                case DiscoverList.PopularMovies: path = "/discover/movies"; break;
                case DiscoverList.PopularSeries: path = "/discover/tv"; break;
                case DiscoverList.UpcomingMovies: path = "/discover/movies/upcoming"; break;
                default: path = "/discover/tv/upcoming"; break;
            }
            var options = list == DiscoverList.PopularMovies || list == DiscoverList.PopularSeries
                ? "&sortBy=popularity.desc" + (genreId is int g ? "&genre=" + g : "") : "";
            var result = await Get(path + "?page=" + page + "&language=" + Lang() + options).ConfigureAwait(false);
            var found = Remember(SeerrParse.Titles(result, await Images().ConfigureAwait(false), Clock(), list.Kind()));
            return new DiscoverPage(found, page < result.Int("totalPages", page));
        }

        public override async Task<IReadOnlyList<RequestGenre>> Genres(MediaKind kind)
        {
            var path = "/discover/genreslider/" + SeerrParse.TypeOf(kind);
            var r = await Call("GET", path + "?language=" + Lang(), null).ConfigureAwait(false);
            if (r.Code == 403) throw new Http.Unauthorized("Seerr " + path);
            var entries = Http.RequireOk(r, "Seerr " + path).Json() as List<object> ?? new List<object>();
            var images = await Images().ConfigureAwait(false);
            var outp = new List<RequestGenre>();
            foreach (var genre in entries.Objects())
            {
                int id = genre.Int("id");
                var name = genre.StrOrNull("name");
                if (id <= 0 || name == null) continue;
                var backdrop = genre.Arr("backdrops").FirstOrDefault() as string;
                outp.Add(new RequestGenre(id, name, backdrop != null && backdrop.StartsWith("/", StringComparison.Ordinal) ? images.Backdrop(backdrop) : null, kind));
            }
            return outp;
        }

        public override async Task<RequestDetails> Details(MediaKind kind, int tmdbId)
        {
            if (tmdbId <= 0) return null;
            Dictionary<string, object> o;
            var lang = Lang();
            try { o = await Get("/" + SeerrParse.TypeOf(kind) + "/" + tmdbId + "?language=" + lang).ConfigureAwait(false); }
            catch (Http.StatusError e) when (e.Code == 404) { return null; }
            var pub = await Public().ConfigureAwait(false);
            bool can4k = kind == MediaKind.Series ? pub.Bool("series4kEnabled") : pub.Bool("movie4kEnabled");
            videos[VideosKey(kind, tmdbId, lang)] = SeerrParse.VideosOf(o);
            var d = SeerrParse.Details(o, kind, ImagesOf(pub), can4k, pub.Bool("partialRequestsEnabled", true), Clock());
            if (d != null) Remember(d.Title);
            return d;
        }

        /// <summary>
        /// The title's trailer (Android 67da25a): the display language's from the details' own answer (kept), proved or
        /// replaced by the English and the original language's answers only when needed (<see cref="SeerrParse.Trailer"/>).
        /// </summary>
        public override async Task<string> Trailer(MediaKind kind, int tmdbId)
        {
            if (tmdbId <= 0) return null;
            var display = Lang();
            var first = await VideosIn(kind, tmdbId, display).ConfigureAwait(false);
            if (first == null) return null;
            var v = await SeerrParse.Trailer(display, first, async l =>
                (await VideosIn(kind, tmdbId, l).ConfigureAwait(false))?.List ?? new SeerrParse.Video[0]).ConfigureAwait(false);
            return v?.Url;
        }

        /// <summary>The title's videos asked in [language] (Seerr's details; kept, the details' own answer too); null: unknown.</summary>
        async Task<SeerrParse.Videos> VideosIn(MediaKind kind, int tmdbId, string language)
        {
            var key = VideosKey(kind, tmdbId, language);
            if (videos.TryGetValue(key, out var kept)) return kept;
            Dictionary<string, object> o;
            try { o = await Get("/" + SeerrParse.TypeOf(kind) + "/" + tmdbId + "?language=" + Uri.EscapeDataString(language)).ConfigureAwait(false); }
            catch (Http.StatusError e) when (e.Code == 404) { return null; }
            var v = SeerrParse.VideosOf(o);
            videos[key] = v;
            return v;
        }

        string VideosKey(MediaKind kind, int tmdbId, string language)
        {
            if (videos.Count > MaxVideos) videos.Clear();
            return RequestTitle.KeyOf(kind, tmdbId) + ":" + language;
        }

        public override async Task<string> Request(MediaKind kind, int tmdbId, IReadOnlyList<int> seasons, bool is4k)
        {
            var body = new Dictionary<string, object> { ["mediaType"] = SeerrParse.TypeOf(kind), ["mediaId"] = tmdbId, ["is4k"] = is4k };
            if (kind == MediaKind.Series) body["seasons"] = seasons != null ? (object)seasons.Distinct().OrderBy(n => n).ToList() : "all";
            var r = await Call("POST", "/request", body).ConfigureAwait(false);
            if (r.Code == 201 || r.Code == 200) return null;
            // NoSeasonsAvailableError comes as 202: nothing left to ask for.
            if (r.Code == 202) return T("seerr.error.nothing_left");
            if (r.Code == 409) return T("seerr.error.exists");
            if (r.Code == 403) return T("seerr.error.denied");
            throw new Http.StatusError(r.Code, "Seerr request");
        }

        public override async Task<IReadOnlyList<MediaRequest>> MyRequests()
        {
            int me = await UserId().ConfigureAwait(false);
            var o = await Get("/request?take=" + Page + "&skip=0&sort=added&filter=all" + (me > 0 ? "&requestedBy=" + me : "")).ConfigureAwait(false);
            long now = Clock();
            var results = o.Arr("results").Objects();
            var known = await TitlesOf(results.Select(x => SeerrParse.MediaOf(x, true))).ConfigureAwait(false);
            return results.Select(x => SeerrParse.Request(x, now, (k, t) => Known(known, k, t))).Where(r => r != null).ToList();
        }

        /// <summary>
        /// Whether the account may see everyone's requests (<see cref="SeerrParse.SeesAll"/> of <c>/auth/me</c>'s permissions;
        /// the bell, Android 1f2ae65), asked at most every <see cref="PublicMs"/> per account.
        /// </summary>
        public override async Task<bool> SeesAllRequests()
        {
            var acc = Account;
            if (Base.Length == 0 || acc.Length == 0) return false;
            if (seesAll.TryGetValue(acc, out var kept) && Clock() - kept.Item1 < PublicMs) return kept.Item2;
            var cookie = Session(acc) ?? await Renew(acc, null).ConfigureAwait(false);
            var me = await Me(cookie).ConfigureAwait(false) ?? await Me(await Renew(acc, cookie).ConfigureAwait(false)).ConfigureAwait(false);
            if (me == null) return false;
            bool v = SeerrParse.SeesAll(me.Long("permissions"));
            seesAll[acc] = Tuple.Create(Clock(), v);
            return v;
        }

        /// <summary>
        /// Requests in the library now (the bell): one page of the latest changed (<c>sort=modified</c>: Seerr marks a request
        /// completed when its media becomes available), the person's own unless [everyone] (Seerr itself shows only the own
        /// to an account without the right). Titles are looked up only for the ids [named] asks for.
        /// </summary>
        public override async Task<IReadOnlyList<MediaRequest>> AvailableRequests(bool everyone, Func<int, bool> named = null)
        {
            int me = await UserId().ConfigureAwait(false);
            var o = await Get("/request?take=" + AvailablePage + "&skip=0&sort=modified&filter=all" + (!everyone && me > 0 ? "&requestedBy=" + me : ""))
                .ConfigureAwait(false);
            long now = Clock();
            var results = o.Arr("results").Objects().Where(SeerrParse.RequestAvailable).ToList();
            bool Named(Dictionary<string, object> r) => named == null || named(r.Int("id"));
            var known = await TitlesOf(results.Where(Named).Select(x => SeerrParse.MediaOf(x, true))).ConfigureAwait(false);
            return results.Select(r => SeerrParse.Request(r, now, (k, t) => Named(r) ? Known(known, k, t)
                : titles.TryGetValue(RequestTitle.KeyOf(k, t), out var x) ? x : null, me, available: true)).Where(r => r != null).ToList();
        }

        /// <summary>
        /// The person's own problems. <c>/issue</c> takes no <c>createdBy</c> (its OpenAPI validator answers 400 to any query
        /// parameter the spec does not name, and the spec's <c>requestedBy</c> is not read by the route): the list is filtered
        /// here by <c>createdBy.id</c> (an account without the right to see all issues gets only its own anyway).
        /// </summary>
        public override async Task<IReadOnlyList<MediaIssue>> MyIssues()
        {
            int me = await UserId().ConfigureAwait(false);
            var o = await Get("/issue?take=" + IssuesAsked + "&skip=0&sort=added&filter=all").ConfigureAwait(false);
            var mine = o.Arr("results").Objects().Where(x =>
            {
                int by = x.Obj("createdBy")?.Int("id") ?? 0;
                return me <= 0 || by == 0 || by == me;
            }).ToList();
            var known = await TitlesOf(mine.Select(x => SeerrParse.MediaOf(x, false))).ConfigureAwait(false);
            return mine.Select(x => SeerrParse.Issue(x, (k, t) => Known(known, k, t))).Where(i => i != null).ToList();
        }

        public override async Task<string> ReportIssue(MediaKind kind, int tmdbId, IssueKind issue, int season, int episode, string message)
        {
            int media = (await Details(kind, tmdbId).ConfigureAwait(false))?.MediaId ?? 0;
            if (media <= 0) return T("seerr.error.unknown_title");
            var note = (message ?? "").Trim();
            if (note.Length > 2000) note = note.Substring(0, 2000);
            var body = new Dictionary<string, object>
            {
                ["mediaId"] = media, ["issueType"] = SeerrParse.IssueCode(issue), ["message"] = note.Length > 0 ? note : T("seerr.issue.no_note"),
            };
            if (season > 0) body["problemSeason"] = season;
            if (season > 0 && episode > 0) body["problemEpisode"] = episode;
            var r = await Call("POST", "/issue", body).ConfigureAwait(false);
            if (r.Ok) return null;
            if (r.Code == 403) return T("seerr.error.denied");
            throw new Http.StatusError(r.Code, "Seerr issue");
        }

        // ---- requests ------------------------------------------------------------------------------------------------

        async Task<Dictionary<string, object>> Get(string path)
        {
            var r = await Call("GET", path, null).ConfigureAwait(false);
            int q = path.IndexOf('?');
            var what = "Seerr " + (q < 0 ? path : path.Substring(0, q));
            if (r.Code == 403) throw new Http.Unauthorized(what);
            return Http.RequireOk(r, what).Json() as Dictionary<string, object> ?? throw new IOException(what + ": not a JSON object");
        }

        /// <summary>
        /// [path] under <c>/api/v1</c> with the account's session, signing in first when it has none; a 401/403 renews the
        /// session once (Quick Connect) and asks again. The answer as it is (the caller reads its code).
        /// </summary>
        async Task<Http.Response> Call(string method, string path, Dictionary<string, object> body)
        {
            var acc = Account;
            if (Base.Length == 0 || acc.Length == 0) throw new AuthExpired("Seerr: not set up");
            var first = Session(acc) ?? await Renew(acc, null).ConfigureAwait(false);
            var r = await Send(method, path, body, first).ConfigureAwait(false);
            if (r.Code != 401 && r.Code != 403) return r;
            // A 403 is also a missing permission: only a session Seerr no longer knows is renewed.
            if (r.Code == 403 && await Me(first).ConfigureAwait(false) != null) return r;
            return await Send(method, path, body, await Renew(acc, first).ConfigureAwait(false)).ConfigureAwait(false);
        }

        async Task<Http.Response> Send(string method, string path, Dictionary<string, object> body, string cookie)
        {
            var h = new Dictionary<string, string>();
            var cookies = new List<string>();
            if (cookie != null) cookies.Add(Cookie + "=" + cookie);
            if (csrf.TryGetValue(CsrfSecret, out var secret)) cookies.Add(CsrfSecret + "=" + secret);
            if (cookies.Count > 0) h["Cookie"] = string.Join("; ", cookies);
            if (method != "GET" && csrf.TryGetValue(CsrfToken, out var token)) h["X-XSRF-TOKEN"] = token;
            var r = await Transport(method, Base + "/api/v1" + path, h, body == null ? null : Encoding.UTF8.GetBytes(Json.Write(body))).ConfigureAwait(false);
            KeepCsrf(r.Header("set-cookie"));
            return r;
        }

        void KeepCsrf(string setCookie)
        {
            if (setCookie == null) return;
            foreach (var name in new[] { CsrfSecret, CsrfToken })
            {
                var m = Regex.Match(setCookie, "(?:^|[,;]\\s*)" + Regex.Escape(name) + "=([^;,\\s]+)");
                if (m.Success) csrf[name] = m.Groups[1].Value;
            }
        }

        /// <summary>The Seerr user behind [cookie] (<c>/auth/me</c>), null when the session is gone.</summary>
        async Task<Dictionary<string, object>> Me(string cookie)
        {
            if (cookie == null) return null;
            Http.Response r;
            try { r = await Send("GET", "/auth/me", null, cookie).ConfigureAwait(false); }
            catch (IOException) { return null; }
            if (!r.Ok) return null;
            try { return r.Json() as Dictionary<string, object>; }
            catch (Exception) { return null; }
        }

        async Task<Dictionary<string, object>> Public()
        {
            var cached = publicSettings;
            if (cached != null && Clock() - cached.Item1 < PublicMs) return cached.Item2;
            var r = await Send("GET", "/settings/public", null, null).ConfigureAwait(false);
            Dictionary<string, object> o = null;
            if (r.Ok) { try { o = r.Json() as Dictionary<string, object>; } catch (Exception) { o = null; } }
            o = o ?? new Dictionary<string, object>();
            publicSettings = Tuple.Create(Clock(), o);
            return o;
        }

        SeerrParse.Images ImagesOf(Dictionary<string, object> pub) => new SeerrParse.Images(Base, pub.Bool("cacheImages", false));

        async Task<SeerrParse.Images> Images() => ImagesOf(await Public().ConfigureAwait(false));

        string Lang() => Language();

        static string DisplayLanguage()
        {
            var l = string.IsNullOrEmpty(I18n.Language) ? "en" : I18n.Language;
            int i = l.IndexOf('-');
            return i < 0 ? l : l.Substring(0, i);
        }

        // ---- login ---------------------------------------------------------------------------------------------------

        /// <summary>The account's renewed session: Quick Connect, shared by every caller while it runs. [stale] is dropped first.</summary>
        Task<string> Renew(string acc, string stale) => renewals.GetOrAdd(acc, _ => new Renewal()).Run(async () =>
        {
            var now = Session(acc);
            return now != null && now != stale ? now : await SignIn(acc).ConfigureAwait(false);
        });

        /// <summary>
        /// Zero-click login for [acc]: Seerr starts Jellyfin's Quick Connect, the library approves the code with [acc]'s own
        /// login, Seerr signs in. Throws <see cref="AuthExpired"/> when Seerr cannot (an older version: 404) or refused the account.
        /// </summary>
        internal async Task<string> SignIn(string acc)
        {
            if (Base.Length == 0 || string.IsNullOrEmpty(acc)) throw new AuthExpired("Seerr: not set up");
            if (acc != Account) throw new AuthExpired("Seerr: another profile is active");
            // A CSRF-protected server hands out its token with any answer.
            await Public().ConfigureAwait(false);
            var init = await Send("POST", "/auth/jellyfin/quickconnect/initiate", new Dictionary<string, object>(), null).ConfigureAwait(false);
            if (init.Code == 404) throw new AuthExpired("Seerr: no Quick Connect login (Seerr before 3.4)");
            var start = Http.RequireOk(init, "Seerr Quick Connect").Json();
            var code = start.StrOrNull("code") ?? throw new IOException("Seerr Quick Connect: no code");
            var secret = start.StrOrNull("secret") ?? throw new IOException("Seerr Quick Connect: no secret");
            if (!await Host.ApproveLibraryLogin(code).ConfigureAwait(false))
                throw new AuthExpired("Seerr Quick Connect: the library did not approve the code");
            var r = await Send("POST", "/auth/jellyfin/quickconnect/authenticate", new Dictionary<string, object> { ["secret"] = secret }, null)
                .ConfigureAwait(false);
            if (r.Code == 403 || r.Code == 401)
            {
                refused[acc] = true;
                throw new AuthExpired("Seerr Quick Connect: refused (HTTP " + r.Code + ")");
            }
            Http.RequireOk(r, "Seerr Quick Connect");
            var cookie = SeerrParse.SessionCookie(r.Header("set-cookie")) ?? throw new IOException("Seerr Quick Connect: no session");
            int user;
            try { user = r.Json().Int("id"); } catch (Exception) { user = 0; }
            Keep(acc, cookie, user);
            Put(QuickConnect, true);
            refused.TryRemove(acc, out _);
            Log("signed in (Quick Connect)");
            return cookie;
        }

        /// <summary>The phone page's login: [user] and [password] go once to Seerr; only the session is kept.</summary>
        async Task<string> PasswordLogin(string user, string password)
        {
            if (string.IsNullOrWhiteSpace(user)) return T("seerr.phone.user_first");
            if (Base.Length == 0) return T("seerr.status.no_url");
            Http.Response r;
            try
            {
                await Public().ConfigureAwait(false);
                r = await Send("POST", "/auth/jellyfin", new Dictionary<string, object> { ["username"] = user, ["password"] = password }, null)
                    .ConfigureAwait(false);
            }
            catch (IOException) { return T("seerr.phone.unreachable"); }
            if (r.Code == 401 || r.Code == 403) return T("seerr.phone.refused");
            if (!r.Ok) return T("seerr.phone.failed", r.Code.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var cookie = SeerrParse.SessionCookie(r.Header("set-cookie"));
            if (cookie == null) return T("seerr.phone.failed", "cookie");
            Dictionary<string, object> u;
            try { u = r.Json() as Dictionary<string, object> ?? new Dictionary<string, object>(); }
            catch (Exception) { u = new Dictionary<string, object>(); }
            // The session belongs to the Jellyfin user who signed in: that account's, else the active one's.
            var owner = u.StrOrNull("jellyfinUserId")?.Replace("-", "").ToLowerInvariant() ?? Account;
            if (owner.Length == 0) return T("seerr.status.no_library");
            Keep(owner, cookie, u.Int("id"));
            refused.TryRemove(owner, out _);
            return null;
        }

        // ---- sessions (secret seerr.sessions: {account: {c: cookie, u: Seerr user id}}) --------------------------------

        Dictionary<string, object> AllSessions()
        {
            var raw = Secret(Sessions);
            if (string.IsNullOrEmpty(raw)) return new Dictionary<string, object>();
            try { return Json.Parse(raw) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
            catch (Exception) { return new Dictionary<string, object>(); }
        }

        string Session(string acc) => AllSessions().Obj(Norm(acc)).StrOrNull("c");

        /// <summary>The account's Seerr user number (kept with its session; signs in first when there is none).</summary>
        async Task<int> UserId()
        {
            var raw = Account;
            if (Base.Length == 0 || raw.Length == 0) throw new AuthExpired("Seerr: not set up");
            var cookie = Session(raw) ?? await Renew(raw, null).ConfigureAwait(false);
            var acc = Norm(raw);
            int kept = AllSessions().Obj(acc)?.Int("u") ?? 0;
            if (kept > 0) return kept;
            int u = (await Me(cookie).ConfigureAwait(false))?.Int("id") ?? 0;
            if (u > 0)
                lock (keepLock)
                {
                    var all = AllSessions();
                    if (all.Obj(acc) is Dictionary<string, object> s)
                    {
                        s["u"] = u;
                        SetSecret(Sessions, Json.Write(all));
                    }
                }
            return u;
        }

        void Keep(string acc, string cookie, int user)
        {
            lock (keepLock)
            {
                var all = AllSessions();
                all[Norm(acc)] = new Dictionary<string, object> { ["c"] = cookie, ["u"] = user };
                SetSecret(Sessions, Json.Write(all));
            }
        }

        /// <summary>Jellyfin writes a user's id with and without dashes.</summary>
        static string Norm(string acc) => (acc ?? "").Replace("-", "").ToLowerInvariant();

        // ---- titles --------------------------------------------------------------------------------------------------

        List<RequestTitle> Remember(List<RequestTitle> list)
        {
            foreach (var t in list) Remember(t);
            return list;
        }

        void Remember(RequestTitle t)
        {
            if (titles.Count > MaxTitles) titles.Clear();
            titles[t.Key] = t;
        }

        /// <summary>The titles of [media] (a request names only its TMDB number), read before or asked once each.</summary>
        async Task<Dictionary<string, RequestTitle>> TitlesOf(IEnumerable<(MediaKind Kind, int Tmdb)?> media)
        {
            var outp = new Dictionary<string, RequestTitle>();
            foreach (var m in media)
            {
                if (m == null) continue;
                var key = RequestTitle.KeyOf(m.Value.Kind, m.Value.Tmdb);
                if (!outp.ContainsKey(key)) outp[key] = await TitleOf(m.Value.Kind, m.Value.Tmdb).ConfigureAwait(false);
            }
            return outp;
        }

        static RequestTitle Known(Dictionary<string, RequestTitle> known, MediaKind kind, int tmdb) =>
            known.TryGetValue(RequestTitle.KeyOf(kind, tmdb), out var t) ? t : null;

        /// <summary>A request's title: read before, else its details (one call; a failure leaves the number).</summary>
        async Task<RequestTitle> TitleOf(MediaKind kind, int tmdb)
        {
            if (titles.TryGetValue(RequestTitle.KeyOf(kind, tmdb), out var t)) return t;
            try
            {
                var o = await Get("/" + SeerrParse.TypeOf(kind) + "/" + tmdb + "?language=" + Lang()).ConfigureAwait(false);
                var title = SeerrParse.Title(o, await Images().ConfigureAwait(false), Clock(), kind);
                if (title != null) Remember(title);
                return title;
            }
            catch (IOException e) { Log("title " + tmdb + ": " + e.Message); return null; }
        }
    }
}
