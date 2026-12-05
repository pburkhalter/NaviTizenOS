using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Plugins.Spotify.SpotifyJson;
using static Navi.Core.Plugins.Spotify.SpotifyPaging;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Spotify
{
    /// <summary>
    /// Spotify through the official Web API (port of Android's SpotifyPlugin): browsing (recently played, playlists, saved
    /// albums, followed artists, an artist's albums, the queue) and playback control via Spotify Connect. Audio plays in
    /// this TV's own Spotify app (spike S1: a .NET TV app cannot be a Connect device itself; Android's Web Playback SDK
    /// player has no counterpart yet) or on any other Connect device of the account.
    ///
    /// Where a play without a device goes (<see cref="Target"/>, Tizen's routing): this TV's Spotify app when it is
    /// registered (it is only while it runs and is signed in); else the app is started and Navi waits until it registers,
    /// then comes back to the front. Where it stays silent, the TV's app stays in front with its own sign-in and the call
    /// fails (Tizen is standalone since 2026-11-27: no fallback to the Navi box's app).
    ///
    /// Login: Authorization Code with PKCE (no client secret on the TV), step by step on the phone page (owner 2026-11-27:
    /// a friend opens the developer portal with one button and follows the steps): ① create a Spotify app (Development
    /// Mode, needs Premium) with the redirect URI <see cref="RedirectUri"/>, ② paste its client id, ③ sign in, ④ paste the
    /// address the browser ended on. Spotify takes no LAN address as redirect, so a TV without a public https address
    /// sends the login to http://127.0.0.1:8770/callback/spotify (<see cref="RedirectFor"/>): the phone's browser cannot
    /// load it, and its address carries the code (phone input "callback", <see cref="ParseReturn"/>). Behind a reverse
    /// proxy (config api.url) the background service receives the redirect itself (<see cref="OnCallback"/> at
    /// /callback/spotify). The TV's setup page shows the same steps and follows them (<see cref="Setup"/>). The refresh
    /// token (secret "spotify.refresh") keeps the TV logged in for six months (Spotify's limit since 2026-07); access
    /// tokens (1 h) are renewed automatically. The UI app and the background service share the token: a refused one is
    /// re-read from the file before it is dropped (the other process may have just rotated it).
    ///
    /// Only endpoints Development Mode apps may still use (Feb 2026 changes, Android's docs/plugins.md → Spotify): no
    /// artist top tracks, related artists, recommendations or browse categories; playlist contents only of own and
    /// collaborative playlists (others still play). No polling here: the launcher decides when to ask.
    /// Settings (<c>plugins.spotify</c>): clientId, redirectUri (optional), user, userId, loginAt, scopes, tvDevice and
    /// tvDeviceName (this TV's app as a Connect device), tvApp (Tizen: this TV's Spotify app's id, <see cref="TvApp"/>).
    /// </summary>
    public sealed partial class SpotifyPlugin : MusicServiceBase, IHttpCallback
    {
        readonly ITransport net;
        readonly Func<long> clock;
        readonly Func<long, Task> sleep;

        public SpotifyPlugin() : this(UrlTransport.Instance, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ms => Task.Delay(TimeSpan.FromMilliseconds(ms))) { }

        /// <summary>The checks' seam: [net] carries every request, [clock] is the time (epoch ms), [sleep] waits that many ms.</summary>
        public SpotifyPlugin(ITransport net, Func<long> clock, Func<long, Task> sleep)
        {
            this.net = net; this.clock = clock; this.sleep = sleep;
            token = new AccessToken(clock);
            TvName = DeviceApiName;
        }

        public override string Id => "spotify";
        public override string Name => "Spotify";
        public override string Description => T("spotify.description");
        public override IReadOnlyList<string> SecretNames { get; } = new[] { "refresh" };
        public override IReadOnlyList<Field> Fields => new[] { new Field("clientId", T("spotify.field.client_id"), hint: T("spotify.field.client_id_hint")) };

        /// <summary>Tizen-only: the redirect override is where Spotify sends the login's code, so no API client may change it.</summary>
        public override ISet<string> ProtectedKeys => new HashSet<string> { "redirectUri" };

        string ClientId => S("clientId").Trim();

        /// <summary>Config redirectUri (Tizen-only), else <see cref="RedirectFor"/> of the API's address.</summary>
        public string RedirectUri => S("redirectUri").Length > 0 ? S("redirectUri") : RedirectFor(Host.BaseUrl);

        /// <summary>
        /// Where Spotify sends the login's code for a Navi at [baseUrl]. Spotify takes https or a loopback IP over http, and
        /// nothing else (no LAN address, no "localhost"; the URI must match exactly): an https address under a name (a
        /// reverse proxy, config api.url) gets &lt;base&gt;/callback/spotify, which the phone reaches; any other gets
        /// http://127.0.0.1:&lt;its port&gt;/callback/spotify — one fixed URI for every TV, whose page the phone cannot load
        /// (its address is pasted, <see cref="ParseReturn"/>).
        /// </summary>
        public static string RedirectFor(string baseUrl)
        {
            var b = (baseUrl ?? "").Trim().TrimEnd('/');
            if (!Uri.TryCreate(b, UriKind.Absolute, out var u)) return "http://127.0.0.1:" + Config.DefaultApiPort + "/callback/spotify";
            if (u.Scheme == "https" && u.HostNameType == UriHostNameType.Dns && u.Host.IndexOf('.') > 0 && !u.IsLoopback) return b + "/callback/spotify";
            return "http://127.0.0.1:" + (u.IsDefaultPort ? Config.DefaultApiPort : u.Port) + "/callback/spotify";
        }

        /// <summary>The login comes back to a page the phone cannot load: its address is pasted on the phone page.</summary>
        bool Pasted => Uri.TryCreate(RedirectUri, UriKind.Absolute, out var u) && u.IsLoopback;

        /// <summary>The access token of the login stamped <c>loginAt</c> (a login in the other process renews it at once).</summary>
        readonly AccessToken token;
        /// <summary>The account (<c>userId</c>) the remembered library belongs to.</summary>
        volatile string libraryOf;
        /// <summary>After a long 429: no request before this time (epoch ms).</summary>
        long blockedUntil;
        /// <summary>The refresh token Spotify refused ("" once a refused one was deleted).</summary>
        readonly LoginState login = new LoginState();

        /// <summary>Logins started from the phone page: state → (PKCE verifier, started); a few minutes.</summary>
        readonly ConcurrentDictionary<string, (string verifier, long at)> logins = new ConcurrentDictionary<string, (string, long)>();

        public override PluginStatus Status()
        {
            var refresh = Secret("refresh");
            if (ClientId.Length == 0) return new PluginStatus(false, T("spotify.status.no_client_id"), T("plugin.short.not_set_up"));
            if (login.Refused(refresh)) return new PluginStatus(false, T("spotify.status.login_expired"), T("plugin.short.login_expired"));
            if (refresh.Length == 0) return new PluginStatus(false, T("spotify.status.signed_out"), T("plugin.short.signed_out"));
            return new PluginStatus(true, T("spotify.status.signed_in"));
        }

        /// <summary>Stations are missing on purpose: the Web API has no radio (recommendations and Spotify's mixes are closed).</summary>
        public override IReadOnlyCollection<MusicFeature> Features => Status().Ready ? AllFeatures : new MusicFeature[0];

        /// <summary>The Spotify user id stored at login.</summary>
        public override string AccountId => S("userId");

        public override async Task<string> Check()
        {
            if (!Status().Ready) return Status().Text;
            var me = await Api("GET", "/me").ConfigureAwait(false);
            return "signed in as " + me.Str("display_name");
        }

        // ---- setup (phone page; the TV only shows the QR code) ------------------------------------------------------

        public string AuthorizeUrl()
        {
            long now = clock();
            foreach (var kv in logins) if (now - kv.Value.at > 15 * 60_000L) logins.TryRemove(kv.Key, out _);
            var state = OAuth.Random(16);
            var verifier = OAuth.Random(48);
            logins[state] = (verifier, now);
            return "https://accounts.spotify.com/authorize?response_type=code&client_id=" + OAuth.Enc(ClientId) +
                "&redirect_uri=" + OAuth.Enc(RedirectUri) + "&code_challenge_method=S256&code_challenge=" + OAuth.Challenge(verifier) +
                "&state=" + state + "&scope=" + OAuth.Enc(Scopes);
        }

        /// <summary>
        /// The phone page's steps by state: ① the developer portal and how to create the app there (the redirect URI to
        /// copy), ② the client id; once it is saved ③ the login and ④ the address to paste (<see cref="Pasted"/>); signed in,
        /// the account, the TV's app and a new login.
        /// </summary>
        public override IReadOnlyList<PhoneStep> PhoneSteps()
        {
            if (ClientId.Length == 0)
                return new PhoneStep[]
                {
                    new PhoneStep.Text(T("spotify.phone.intro")),
                    new PhoneStep.Link(T("spotify.step", 1, T("spotify.phone.open_dashboard")), "https://developer.spotify.com/dashboard"),
                    new PhoneStep.Text(T("spotify.phone.create_app")),
                    new PhoneStep.Copy(T("spotify.phone.redirect_uri"), RedirectUri),
                    new PhoneStep.Text(T("spotify.phone.create_app_save")),
                    new PhoneStep.Input("clientId", T("spotify.step", 2, T("spotify.phone.client_id")), hint: T("spotify.phone.client_id_hint")),
                    new PhoneStep.Text(T("spotify.phone.next_steps")),
                };
            if (Secret("refresh").Length == 0)
            {
                var steps = new List<PhoneStep>
                {
                    new PhoneStep.Done(T("spotify.phone.client_id_saved")),
                    new PhoneStep.Copy(T("spotify.phone.redirect_uri_check"), RedirectUri),
                    new PhoneStep.Link(T("spotify.step", 3, T("spotify.phone.login")), AuthorizeUrl()),
                    new PhoneStep.Text(T("spotify.phone.login_hint")),
                };
                if (Pasted)
                {
                    steps.Add(new PhoneStep.Text(T("spotify.step", 4, T("spotify.phone.paste_steps"))));
                    steps.Add(PasteInput());
                }
                steps.Add(new PhoneStep.Input("clientId", T("spotify.phone.client_id_change")));
                return steps;
            }
            var done = new List<PhoneStep>();
            var user = S("user");
            done.Add(new PhoneStep.Done(user.Length > 0 ? T("spotify.phone.signed_in_as", user) : T("spotify.phone.signed_in")));
            if (S("tvDeviceName").Length > 0) done.Add(new PhoneStep.Done(T("spotify.phone.tv_device", S("tvDeviceName"))));
            var until = LoginExpires();
            if (until != null) done.Add(new PhoneStep.Text(T("spotify.phone.valid_until", I18n.Date(until.Value))));
            done.Add(new PhoneStep.Text(T("spotify.phone.tv_app")));
            done.Add(new PhoneStep.Action("openTvApp", T("spotify.phone.open_box_app")));
            if (!FollowGranted()) done.Add(new PhoneStep.Text(T("spotify.phone.follow_scope")));
            done.Add(new PhoneStep.Link(T("spotify.phone.login_again"), AuthorizeUrl()));
            if (Pasted)
            {
                done.Add(new PhoneStep.Text(T("spotify.phone.paste_steps")));
                done.Add(PasteInput());
            }
            return done;
        }

        PhoneStep PasteInput() => new PhoneStep.Input("callback", T("spotify.phone.paste_address"),
            hint: T("spotify.phone.paste_address_hint", RedirectUri), button: T("spotify.phone.connect"));

        /// <summary>
        /// When the refresh token runs out: six months after the login (Spotify, since 2026-07-20; months counted in local
        /// time like Android's Calendar); null for logins from before Navi stored the time.
        /// </summary>
        public override long? LoginExpires()
        {
            long at = N("loginAt");
            if (at <= 0) return null;
            var local = DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime;
            return new DateTimeOffset(local.AddMonths(6)).ToUnixTimeMilliseconds();
        }

        /// <summary>
        /// The TV's side (Einstellungen → Dienste &amp; Zugänge → Spotify, the wizard's Spotify step): the QR code to the
        /// phone page with the steps in short, which follow the phone (client id saved, signed in).
        /// </summary>
        public override SetupFlow Setup() => async ui =>
        {
            // Connected already: the QR stays, the phone page signs in anew (the renewal every 6 months, new scopes),
            // changes the Client-ID and opens the TV's app (Android, owner 2026-11-25).
            if (Status().Ready)
            {
                ui.Show(T("spotify.setup.connected"), null, T("spotify.setup.connected_hint_tv"));
                ui.Link(Host.PhoneSetupUrl(Id), T("spotify.setup.manage"));
                while (!ui.Cancelled) await Task.Delay(700).ConfigureAwait(false);
                return;
            }
            bool? shown = null;
            while (!ui.Cancelled && !Status().Ready)
            {
                bool saved = ClientId.Length > 0;
                if (saved != shown)
                {
                    shown = saved;
                    ui.Show(saved ? T("spotify.setup.title_login") : T("spotify.setup.title"), null, TvSteps(saved));
                    ui.Link(Host.PhoneSetupUrl(Id), T("spotify.setup.waiting"));
                }
                await Task.Delay(700).ConfigureAwait(false);
            }
            if (ui.Cancelled) return;
            var user = S("user");
            ui.Show(T("spotify.setup.done"), "✓", user.Length > 0 ? T("spotify.phone.signed_in_as", user) : "");
        };

        /// <summary>The phone page's steps in one line for the TV; [saved]: the first two are done.</summary>
        string TvSteps(bool saved)
        {
            var steps = new List<string>();
            if (saved) steps.Add(T("spotify.setup.step.done"));
            else
            {
                steps.Add(T("spotify.step", 1, T("spotify.setup.step.app")));
                steps.Add(T("spotify.step", 2, T("spotify.setup.step.client_id")));
            }
            steps.Add(T("spotify.step", 3, T("spotify.phone.login")));
            if (Pasted) steps.Add(T("spotify.step", 4, T("spotify.setup.step.paste")));
            return string.Join(" · ", steps);
        }

        /// <summary>"openTvApp" (the phone page's button) starts this TV's Spotify app; "callback" is the pasted address of the login's end.</summary>
        public override async Task<string> PhoneInput(string key, string value)
        {
            if (key == "openTvApp")
            {
                Host.LaunchInBackground(TvApp, 0);
                return null;
            }
            if (key != "callback") return null;
            var q = ParseReturn(value, RedirectUri, out var problem);
            if (q == null) return problem;
            var msg = await OnCallback(q).ConfigureAwait(false);
            return Secret("refresh").Length > 0 && msg == T("spotify.callback.done") ? null : msg;
        }

        /// <summary>
        /// The address the browser ended on after the login, as pasted (Spotify's redirect to [redirect]: ?code=…&amp;state=…,
        /// or ?error=…&amp;state=…): its parameters, or null with [problem] the reason in the person's words. Forgiving:
        /// whitespace anywhere (an address wrapped while copying), quotes or brackets around it, no scheme, only the query.
        /// An address of Spotify's own (a login page, its error page for a wrong redirect URI or client id) says so.
        /// </summary>
        public static Dictionary<string, string> ParseReturn(string pasted, string redirect, out string problem)
        {
            problem = null;
            var s = Regex.Replace(pasted ?? "", "\\s+", "").Trim('"', '\'', '<', '>', '\u201C', '\u201D', '\u201E', '\u00AB', '\u00BB');
            if (s.IndexOf("accounts.spotify.com", StringComparison.OrdinalIgnoreCase) >= 0) { problem = T("spotify.error.spotify_page"); return null; }
            var q = new Dictionary<string, string>();
            foreach (Match m in Regex.Matches(s, "(?:^|[?&#])(code|state|error)=([^&#]*)"))
            {
                var k = m.Groups[1].Value;
                if (q.ContainsKey(k) || m.Groups[2].Value.Length == 0) continue;
                try { q[k] = Uri.UnescapeDataString(m.Groups[2].Value.Replace('+', ' ')); }
                catch (UriFormatException) { }
            }
            if (q.ContainsKey("error")) return q;
            if (!q.ContainsKey("code")) { problem = q.ContainsKey("state") ? T("spotify.error.no_code") : T("spotify.error.wrong_address", redirect); return null; }
            if (!q.ContainsKey("state")) { problem = T("spotify.error.wrong_address", redirect); return null; }
            return q;
        }

        /// <summary>
        /// The end of a login (the redirect at /callback/spotify, or the pasted address): a state this plugin handed out
        /// (one attempt each), then the code for tokens. A message for the person either way.
        /// </summary>
        public async Task<string> OnCallback(IDictionary<string, string> query)
        {
            query.TryGetValue("state", out var state);
            if (query.TryGetValue("error", out var err))
            {
                if (state != null) logins.TryRemove(state, out _);
                return err == "access_denied" ? T("spotify.callback.cancelled") : T("spotify.callback.denied", err);
            }
            if (state == null || !logins.TryRemove(state, out var started)) return T("spotify.callback.expired");
            if (!query.TryGetValue("code", out var code)) return T("spotify.error.no_code");
            try
            {
                var r = await TokenRequest(("grant_type", "authorization_code"), ("code", code), ("redirect_uri", RedirectUri),
                    ("client_id", ClientId), ("code_verifier", started.verifier)).ConfigureAwait(false);
                // invalid_grant: the code ran out (minutes) or was used already (a second paste).
                if (r.Code == 400) return T("spotify.callback.code_used");
                if (!r.Ok) return T("spotify.callback.failed", r.Code);
                var before = S("userId");
                long at = clock();
                Put("scopes", null); // the new login's own (sent with its tokens)
                TakeTokens(r.Json(), Stamp(at));
                // The login's stamp first: the token just taken belongs to it (and the other process renews its own).
                Host.EditSettings(Id, st => st["loginAt"] = at);
                Dictionary<string, object> me = null;
                try { me = await Api("GET", "/me").ConfigureAwait(false); }
                catch (IOException e) { Host.Log("spotify me: " + e.Message); }
                var uid = me.Str("id");
                // Another account (or one that cannot be told): nothing of the old one may stay, not even its devices.
                bool other = uid.Length == 0 || uid != before;
                Host.EditSettings(Id, st =>
                {
                    st["loginAt"] = at;
                    if (other) foreach (var k in AccountSettings) st.Remove(k);
                    if (uid.Length > 0) { st["userId"] = uid; st["user"] = me.Str("display_name"); }
                });
                if (other) ForgetAccount();
                libraryOf = S("userId");
                return T("spotify.callback.done");
            }
            catch (Exception e) { return Errors.Text(e); }
        }

        /// <summary>The login a token belongs to: <c>loginAt</c> as text ("0" for logins from before it was stored).</summary>
        static string Stamp(long loginAt) => loginAt.ToString(System.Globalization.CultureInfo.InvariantCulture);

        string Login() => Stamp(N("loginAt"));

        /// <summary>
        /// Another account signed in (in this process or the other one: <c>userId</c> changed): nothing remembered of the
        /// old library is served any more.
        /// </summary>
        void FollowAccount()
        {
            var uid = S("userId");
            if (libraryOf == uid) return;
            if (libraryOf != null) ForgetAccount();
            libraryOf = uid;
        }

        /// <summary>Drops what Navi remembers of the account's library (a login with another account must not show the old one).</summary>
        void ForgetAccount()
        {
            closed.Clear();
            lock (albumTracks) albumTracks.Clear();
            lock (marks) marks.Clear();
            lock (cursors) cursors.Clear();
            totals.Clear();
            artistsFollowed = true;
            lastContext = null;
        }

        Task<Reply> TokenRequest(params (string k, string v)[] form) =>
            net.Request("POST", TokenUrl, new Dictionary<string, string>(), OAuth.FormBody(form), OAuth.Form);

        /// <summary>Stores a token answer of the login [stamp]; returns the access token.</summary>
        string TakeTokens(Dictionary<string, object> o, string stamp)
        {
            var a = token.Take(o.Str("access_token"), o.Long("expires_in", 3600), stamp);
            var refresh = o.StrOrNull("refresh_token");
            if (refresh != null) SetSecret("refresh", refresh);
            login.Succeeded();
            // The granted scopes decide what is offered (followed artists need a login since this version).
            var scope = o.StrOrNull("scope");
            if (scope != null && scope != S("scopes")) Host.EditSettings(Id, st => st["scopes"] = scope);
            return a;
        }

        bool FollowGranted() => S("scopes").Split(' ').Contains("user-follow-read");

        Task<string> Token()
        {
            FollowAccount();
            return token.Get(Login(), Renew);
        }

        /// <summary>The refresh behind <see cref="Token"/> (one at a time, <see cref="Renewal"/>).</summary>
        async Task<string> Renew()
        {
            var stamp = Login();
            var a = token.Valid(stamp);
            if (a != null) return a;
            // A login in the other process brought a new refresh token: read it from the file, not the copy of a second ago.
            var refresh = FreshSecret("refresh");
            if (refresh.Length == 0) throw new AuthExpired(T("spotify.error.signed_out"));
            Reply r;
            for (int tries = 0; ; tries++)
            {
                r = await TokenRequest(("grant_type", "refresh_token"), ("refresh_token", refresh), ("client_id", ClientId)).ConfigureAwait(false);
                if (r.Code != 400) break;
                // The other Navi process (UI app or service) may have just renewed it (Spotify can rotate refresh tokens)
                // or signed in anew: the token it stored is tried too.
                var now = FreshSecret("refresh");
                if (now.Length > 0 && now != refresh && tries < 2) { refresh = now; continue; }
                // invalid_grant: revoked or older than six months. Do not retry; the phone page offers a new login. Only the
                // refused token goes: one the other process stored meanwhile stays.
                if (ClearRefresh(refresh))
                {
                    Host.EditSettings(Id, st => { st.Remove("loginAt"); st.Remove("scopes"); });
                    login.Refuse("");
                }
                throw new AuthExpired(T("spotify.error.login_expired"));
            }
            if (!r.Ok) throw Refused(r.Code);
            return TakeTokens(r.Json(), stamp);
        }

        /// <summary>Deletes the refresh token if it still is [refused]; false when the file holds another one now.</summary>
        bool ClearRefresh(string refused)
        {
            var now = FreshSecret("refresh");
            if (now.Length > 0 && now != refused) return false;
            SetSecret("refresh", null);
            return true;
        }

        /// <summary>
        /// A Web API call; null for 204 or an empty body. A 401 renews the token once; a 429 waits once when Spotify asks
        /// for at most <see cref="MaxWaitS"/>, else every call fails without a request until the wait is over.
        /// </summary>
        async Task<Dictionary<string, object>> Api(string method, string path, Dictionary<string, object> body = null)
        {
            bool renewed = false, waited = false;
            while (true)
            {
                if (clock() < Interlocked.Read(ref blockedUntil)) throw new SpotifyException(429, T("spotify.error.rate_limited"));
                var b = body != null ? Encoding.UTF8.GetBytes(Json.Write(body)) : method == "PUT" || method == "POST" ? new byte[0] : null;
                var headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + await Token().ConfigureAwait(false) };
                var r = await net.Request(method, ApiBase + path, headers, b, JsonType).ConfigureAwait(false);
                if (r.Ok)
                {
                    login.Succeeded();
                    if (r.Code == 204 || r.Body.Length == 0) return null;
                    try { return r.Json(); } catch (FormatException) { return null; }
                }
                if (r.Code == 401 && !renewed) { token.Drop(); renewed = true; continue; }
                if (r.Code == 429)
                {
                    long wait = Math.Max(1, r.RetryAfterS ?? DefaultWaitS);
                    if (!waited && wait <= MaxWaitS) { waited = true; await sleep(wait * 1000).ConfigureAwait(false); continue; }
                    Interlocked.Exchange(ref blockedUntil, clock() + wait * 1000);
                    Host.Log("spotify: rate limited for " + wait + " s (" + method + " " + path.Split('?')[0] + ")");
                    throw new SpotifyException(429, T("spotify.error.rate_limited"));
                }
                if (r.Code == 401)
                {
                    // Refused again with a fresh access token: the login itself (app removed, access revoked).
                    login.Refuse(Secret("refresh"));
                    throw new AuthExpired(T("spotify.error.unauthorized"));
                }
                if (r.Code == 404 && path.StartsWith("/me/player")) throw new SpotifyException(404, T("spotify.error.no_active_device"));
                if (r.Code == 403) throw new SpotifyException(403, T("spotify.error.forbidden"));
                throw Refused(r.Code);
            }
        }

        /// <summary>Any other status, worded by its meaning (Tizen: the pages show the message; Android's "Spotify: HTTP n").</summary>
        static SpotifyException Refused(int code) => new SpotifyException(code, code >= 500 ? T("net.server_error", code) : T("net.refused", code));

        /// <summary>A refused (403) or missing (404) read: "nothing there", which is how removed endpoints answer.</summary>
        static bool Absent(SpotifyException e) => e.Code == 403 || e.Code == 404;

        /// <summary>Library reads: refused or missing (<see cref="Absent"/>) means an empty list.</summary>
        async Task<IReadOnlyList<MusicItem>> OrEmpty(string what, Func<Task<IReadOnlyList<MusicItem>>> block)
        {
            try { return await block().ConfigureAwait(false); }
            catch (SpotifyException e) when (Absent(e))
            {
                Host.Log("spotify " + what + ": HTTP " + e.Code);
                return new MusicItem[0];
            }
        }

        // ---- helpers ----------------------------------------------------------------------------------------------

        /// <summary>The id of "spotify:&lt;type&gt;:&lt;id&gt;" (or a bare id), checked: letters, digits, - and _ only (Spotify's are base62).</summary>
        static string IdOf(string uri)
        {
            var id = uri.Substring(uri.LastIndexOf(':') + 1);
            if (!IdPattern.IsMatch(id)) throw new ArgumentException("Spotify: not an id");
            return id;
        }

        /// <summary>Nothing that could change a request path ("/", "?", "#", "%", ".").</summary>
        static readonly Regex IdPattern = new Regex("^[0-9A-Za-z_-]+$");
        const string ApiBase = "https://api.spotify.com/v1";
        const string TokenUrl = "https://accounts.spotify.com/api/token";
        const string JsonType = "application/json";
        /// <summary>Android's without the Web Playback SDK's streaming, user-read-email and user-read-private (S1: no SDK on the TV).</summary>
        const string Scopes = "user-read-playback-state user-modify-playback-state user-read-currently-playing " +
            "user-read-recently-played user-top-read user-library-read user-follow-read playlist-read-private playlist-read-collaborative";
        static readonly IReadOnlyCollection<MusicFeature> AllFeatures = new[]
        {
            MusicFeature.Albums, MusicFeature.Artists, MusicFeature.Playlists, MusicFeature.Queue, MusicFeature.Seek, MusicFeature.Shuffle,
        };
        /// <summary>A count older than this is asked again (the person saves and follows in other apps too).</summary>
        const long CountTtlMs = 10 * 60_000L;
        /// <summary>A 429 asking for at most this many seconds is waited out once; longer ones fail at once.</summary>
        const long MaxWaitS = 2;
        /// <summary>A 429 without <c>Retry-After</c> (Development Mode's quota answer may lack it).</summary>
        const long DefaultWaitS = 30;
        /// <summary>Settings that belong to the signed-in account (dropped when another one logs in).</summary>
        static readonly string[] AccountSettings = { "user", "userId", "tvDevice", "tvDeviceName" };
        /// <summary>Tracks per request (the Web API's maximum for album tracks and playlist items).</summary>
        public const int PageSize = 50;
        /// <summary>Only what a track row needs (the playlist items endpoint can filter, the others cannot).</summary>
        const string PlaylistFields = "total,items(is_local,item(type,id,uri,name,duration_ms,is_playable,artists(name,uri),album(name,images)))";

        /// <summary>A small map that drops its least recently used entry beyond [max] (Android's LinkedHashMap in access order). Callers lock it.</summary>
        sealed class Lru<TK, TV> where TV : class
        {
            readonly int max;
            readonly Dictionary<TK, LinkedListNode<KeyValuePair<TK, TV>>> map = new Dictionary<TK, LinkedListNode<KeyValuePair<TK, TV>>>();
            readonly LinkedList<KeyValuePair<TK, TV>> order = new LinkedList<KeyValuePair<TK, TV>>();

            public Lru(int max) { this.max = max; }

            public TV Get(TK key)
            {
                if (!map.TryGetValue(key, out var node)) return null;
                order.Remove(node);
                order.AddLast(node);
                return node.Value.Value;
            }

            public void Put(TK key, TV value)
            {
                if (map.TryGetValue(key, out var old)) order.Remove(old);
                map[key] = order.AddLast(new KeyValuePair<TK, TV>(key, value));
                if (map.Count > max) { map.Remove(order.First.Value.Key); order.RemoveFirst(); }
            }

            public void Clear() { map.Clear(); order.Clear(); }
        }
    }
}
