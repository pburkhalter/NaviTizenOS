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
    public sealed class SpotifyPlugin : MusicServiceBase, IHttpCallback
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

        // ---- browsing ---------------------------------------------------------------------------------------------

        /// <summary>
        /// The four shelves at once (Android asks one after the other; the TV waits longer per request), in Android's order.
        /// Tizen: when not one shelf answered, the first failure (the page says why) instead of an empty page.
        /// </summary>
        public override async Task<IReadOnlyList<MusicShelf>> Shelves()
        {
            Exception failure = null;
            int answered = 0;
            async Task<MusicShelf> Shelf(string title, Func<Task<IReadOnlyList<MusicItem>>> load)
            {
                try
                {
                    var items = await load().ConfigureAwait(false);
                    Interlocked.Increment(ref answered);
                    return items.Count > 0 ? new MusicShelf(title, items) : null;
                }
                catch (Exception e)
                {
                    Host.Log("spotify " + title + ": " + e.Message);
                    Interlocked.CompareExchange(ref failure, e, null);
                    return null;
                }
            }
            var all = await Task.WhenAll(
                Shelf(T("spotify.shelf.recent"), async () =>
                {
                    var seen = new HashSet<string>();
                    var list = new List<MusicItem>();
                    Items(await Api("GET", "/me/player/recently-played?limit=40").ConfigureAwait(false)).ForEachObject(o =>
                    {
                        var tr = o.Obj("track");
                        // Local files have no id: they count by uri.
                        if (tr != null && seen.Add(tr.StrOrNull("id") ?? tr.Str("uri"))) list.Add(Track(tr, o.Obj("context").StrOrNull("uri")));
                    });
                    return list.Take(20).ToList();
                }),
                Shelf(T("spotify.shelf.playlists"), async () => (await PlaylistPage(0, 30).ConfigureAwait(false)).Items),
                Shelf(T("spotify.shelf.top"), async () =>
                    Items(await Api("GET", "/me/top/tracks?limit=20&time_range=short_term").ConfigureAwait(false)).Objects()
                        .Select(t => Track(t, null)).ToList()),
                Shelf(T("spotify.shelf.saved"), async () =>
                    Items(await Api("GET", "/me/tracks?limit=20").ConfigureAwait(false)).Objects()
                        .Select(o => o.Obj("track")).Where(t => t != null).Select(t => Track(t, null)).ToList())).ConfigureAwait(false);
            if (answered == 0 && failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
            return all.Where(x => x != null).ToList();
        }

        /// <summary>Search allows at most 10 per type since 2026; 5 keep the answer small.</summary>
        public override async Task<IReadOnlyList<MusicItem>> Search(string query)
        {
            var o = await Api("GET", "/search?type=track,playlist,album,artist&limit=5&market=from_token&q=" + OAuth.Enc(query)).ConfigureAwait(false);
            var outp = new List<MusicItem>();
            if (o == null) return outp;
            var me = S("userId").Length > 0 ? S("userId") : null;
            Items(o.Obj("playlists")).ForEachObject(p => outp.Add(Playlist(p, Foreign(p, me))));
            Items(o.Obj("albums")).ForEachObject(al => outp.Add(Album(al)));
            Items(o.Obj("tracks")).ForEachObject(t => outp.Add(Track(t, null)));
            Items(o.Obj("artists")).ForEachObject(a => outp.Add(SpotifyJson.Artist(a)));
            return outp;
        }

        // ---- Für dich (owner 2026-11-29, Musik variant A; Android ccb5757; Development Mode endpoints only) ---------------

        /// <summary>
        /// The containers of what was played lately, newest first, each once: an album (from the track itself), a playlist
        /// (<c>GET /playlists/{id}</c>) or an artist (<c>GET /artists/{id}</c>); a track played without one counts as its
        /// album. A container that cannot be read is left out; the lookups are kept (<see cref="contexts"/>).
        /// </summary>
        public override async Task<IReadOnlyList<MusicItem>> RecentContexts(int limit = 20)
        {
            var outp = new List<MusicItem>();
            var seen = new HashSet<string>();
            foreach (var o in Items(await Api("GET", "/me/player/recently-played?limit=50").ConfigureAwait(false)).Objects())
            {
                if (outp.Count >= limit) break;
                var tr = o.Obj("track");
                if (tr == null) continue;
                var key = o.Obj("context").StrOrNull("uri") ?? tr.Obj("album").StrOrNull("uri");
                if (key == null || !seen.Add(key)) continue;
                var item = await Context(key, tr).ConfigureAwait(false);
                if (item != null) outp.Add(item);
            }
            return outp;
        }

        /// <summary>The container [uri] as a row's item ([track] gives an album without a request).</summary>
        async Task<MusicItem> Context(string uri, Dictionary<string, object> track)
        {
            lock (contexts) { var known = contexts.Get(uri); if (known != null) return known; }
            MusicItem item = null;
            try
            {
                if (uri.StartsWith("spotify:album:", StringComparison.Ordinal))
                {
                    var al = track?.Obj("album");
                    if (al == null || al.StrOrNull("uri") != uri)
                        al = await Api("GET", "/albums/" + IdOf(uri) + "?market=from_token").ConfigureAwait(false);
                    if (al != null)
                    {
                        var a = Album(al);
                        item = new MusicItem(a.Id, a.Title, T("spotify.album_by", a.Subtitle), a.ImageUrl, a.Uri, kind: MusicKind.Album,
                            artistUri: a.ArtistUri, largeImageUrl: a.LargeImageUrl);
                    }
                }
                else if (uri.StartsWith("spotify:playlist:", StringComparison.Ordinal) || uri.Contains(":playlist:"))
                {
                    var p = await Api("GET", "/playlists/" + IdOf(uri)).ConfigureAwait(false);
                    if (p != null)
                    {
                        var me = S("userId");
                        var pl = Playlist(p, Foreign(p, me.Length > 0 ? me : null));
                        int n = (p.Obj("items") ?? p.Obj("tracks")).Int("total", -1);
                        item = new MusicItem(pl.Id, pl.Title, n >= 0 ? T("spotify.playlist_count", n) : T("spotify.playlist"), pl.ImageUrl, pl.Uri,
                            kind: MusicKind.Playlist, detail: pl.Detail, largeImageUrl: pl.LargeImageUrl, tracksHidden: pl.TracksHidden);
                    }
                }
                else if (uri.StartsWith("spotify:artist:", StringComparison.Ordinal))
                {
                    var o = await Api("GET", "/artists/" + IdOf(uri)).ConfigureAwait(false);
                    if (o != null) item = SpotifyJson.Artist(o);
                }
            }
            catch (Exception e) when (e is IOException || e is ArgumentException)
            {
                Host?.Log("spotify: context " + uri + ": " + e.Message);
                return null;
            }
            if (item != null) lock (contexts) contexts.Put(uri, item);
            return item;
        }

        /// <summary>Containers read before (<see cref="Context"/>); a few dozen at most.</summary>
        readonly Lru<string, MusicItem> contexts = new Lru<string, MusicItem>(64);

        public override async Task<IReadOnlyList<MusicItem>> TopArtists(int limit = 20) =>
            Items(await Api("GET", "/me/top/artists?limit=" + Math.Max(1, Math.Min(50, limit)) + "&time_range=medium_term").ConfigureAwait(false))
                .Objects().Select(SpotifyJson.Artist).ToList();

        /// <summary>
        /// The last track played, its container and when; where it stopped from the player when it holds that track paused
        /// (<c>GET /me/player</c>; nothing there: 0).
        /// </summary>
        public override async Task<LastPlayed> LastPlayed()
        {
            var o = Items(await Api("GET", "/me/player/recently-played?limit=1").ConfigureAwait(false)).Objects().FirstOrDefault();
            var tr = o?.Obj("track");
            if (tr == null) return null;
            var ctxUri = o.Obj("context").StrOrNull("uri") ?? tr.Obj("album").StrOrNull("uri");
            if (ctxUri == null) return null;
            var ctx = await Context(ctxUri, tr).ConfigureAwait(false);
            if (ctx == null) return null;
            var playedAt = o.StrOrNull("played_at");
            long at = playedAt != null && DateTimeOffset.TryParse(playedAt, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t.ToUnixTimeMilliseconds() : 0L;
            Dictionary<string, object> player = null;
            try { player = await Api("GET", "/me/player").ConfigureAwait(false); }
            catch (IOException) { }
            long pos = player != null && !player.Bool("is_playing") && player.Obj("item").StrOrNull("uri") == tr.StrOrNull("uri") ? player.Long("progress_ms") : 0L;
            return new LastPlayed(ctx, Track(tr, ctxUri), at, pos);
        }

        /// <summary>The track in its album or playlist at its position (an artist: from its start); without [deviceId] see <see cref="Target"/>.</summary>
        public override async Task Resume(LastPlayed last, string deviceId = null)
        {
            if (string.IsNullOrEmpty(deviceId)) deviceId = await Target().ConfigureAwait(false);
            var path = "/me/player/play?device_id=" + OAuth.Enc(deviceId);
            var ctx = OffsetContext(last.Context.Uri);
            var body = ctx != null
                ? new Dictionary<string, object>
                {
                    ["context_uri"] = ctx, ["offset"] = new Dictionary<string, object> { ["uri"] = last.Track.Uri },
                    ["position_ms"] = (double)Math.Max(0, last.PositionMs),
                }
                : new Dictionary<string, object> { ["context_uri"] = last.Context.Uri };
            await Api("PUT", path, body).ConfigureAwait(false);
        }

        /// <summary>spotify:album:ID → https://open.spotify.com/album/ID (a Sonos plays these through its own Spotify).</summary>
        public override string ShareLink(string uri) => ShareLinkOf(uri);

        public override async Task<IReadOnlyList<MusicItem>> RecentlyPlayed(int limit = 1)
        {
            var a = Items(await Api("GET", "/me/player/recently-played?limit=" + Math.Max(1, Math.Min(50, limit))).ConfigureAwait(false));
            return a.Objects().Where(o => o.Obj("track") != null).Select(o => Track(o.Obj("track"), o.Obj("context").StrOrNull("uri"))).ToList();
        }

        // ---- library ----------------------------------------------------------------------------------------------

        /// <summary>
        /// Saved albums. Each comes with its first 50 tracks (Spotify sends them along, there is no lighter request), so
        /// <see cref="Tracks(MusicItem)"/> of a saved album usually needs no request at all.
        /// </summary>
        public override Task<IReadOnlyList<MusicItem>> Albums(int start = 0, int limit = 50) => OrEmpty("albums", () =>
            Paged(start, limit, 50, async (off, n) =>
            {
                var o = await Api("GET", "/me/albums?limit=" + n + "&offset=" + off + "&market=from_token").ConfigureAwait(false);
                NoteTotal(MusicKind.Album, o);
                var a = Items(o);
                var list = a.Objects().Select(x => x.Obj("album")).Where(al => al != null).Select(al =>
                {
                    var item = Album(al);
                    Remember(al, item);
                    return item;
                }).ToList();
                return new Page(list, a.Count, o.Int("total"));
            }));

        /// <summary>Where <see cref="Artists"/> came from at start 0, so later pages continue the same list.</summary>
        volatile bool artistsFollowed = true;
        /// <summary><c>after</c> cursors of the followed artists by offset (that endpoint pages by cursor, not offset).</summary>
        readonly Dictionary<int, string> cursors = new Dictionary<int, string>();

        /// <summary>
        /// Followed artists. Without the permission (a login from before this version) or when the person follows none,
        /// the most played artists stand in, so the tab is never empty for no reason.
        /// </summary>
        public override async Task<IReadOnlyList<MusicItem>> Artists(int start = 0, int limit = 50)
        {
            if (start <= 0)
            {
                await Token().ConfigureAwait(false); // a renewal tells the granted scopes (free while the access token is valid)
                artistsFollowed = FollowGranted();
            }
            if (artistsFollowed)
            {
                IReadOnlyList<MusicItem> list;
                try { list = await Followed(Math.Max(0, start), Math.Max(1, limit)).ConfigureAwait(false); }
                catch (SpotifyException e) when (Absent(e))
                {
                    Host.Log("spotify followed artists: HTTP " + e.Code);
                    list = null;
                }
                if (list != null && (list.Count > 0 || start > 0)) return list;
                artistsFollowed = false;
            }
            return await OrEmpty("top artists", () => Paged(start, limit, 50, async (off, n) =>
            {
                var o = await Api("GET", "/me/top/artists?limit=" + n + "&offset=" + off + "&time_range=medium_term").ConfigureAwait(false);
                NoteTotal(MusicKind.Artist, o);
                var a = Items(o);
                return new Page(a.Objects().Select(SpotifyJson.Artist).ToList(), a.Count, o.Int("total"));
            })).ConfigureAwait(false);
        }

        async Task<IReadOnlyList<MusicItem>> Followed(int start, int limit)
        {
            int offset;
            string after;
            lock (cursors)
            {
                if (start == 0) cursors.Clear();
                offset = cursors.Keys.Where(k => k <= start).DefaultIfEmpty(0).Max();
                cursors.TryGetValue(offset, out after);
            }
            var outp = new List<MusicItem>();
            while (outp.Count < limit)
            {
                // Walk up to [start] first (only when a page in between was never read), then collect.
                int n = offset < start ? Math.Min(50, start - offset) : Math.Min(50, limit - outp.Count);
                var o = (await Api("GET", "/me/following?type=artist&limit=" + n + (after != null ? "&after=" + OAuth.Enc(after) : ""))
                    .ConfigureAwait(false)).Obj("artists");
                if (o == null) break;
                if (o.Int("total") > 0) NoteTotal(MusicKind.Artist, o); // none followed: the top artists stand in
                var a = Items(o);
                if (offset >= start) a.ForEachObject(x => outp.Add(SpotifyJson.Artist(x)));
                offset += a.Count;
                after = o.Obj("cursors").StrOrNull("after");
                if (after != null) lock (cursors) cursors[offset] = after;
                if (after == null || a.Count < n) break;
            }
            return outp;
        }

        /// <summary>Own and followed playlists (only own and collaborative ones show their tracks, see <see cref="Tracks(MusicItem, int, int)"/>).</summary>
        public override Task<IReadOnlyList<MusicItem>> Playlists(int start = 0, int limit = 50) =>
            OrEmpty("playlists", () => Paged(start, limit, 50, PlaylistPage));

        async Task<Page> PlaylistPage(int offset, int limit)
        {
            var o = await Api("GET", "/me/playlists?limit=" + limit + "&offset=" + offset).ConfigureAwait(false);
            NoteTotal(MusicKind.Playlist, o);
            var a = Items(o);
            var me = await UserId().ConfigureAwait(false);
            var list = a.Objects().Select(p =>
            {
                bool hidden = Foreign(p, me);
                if (hidden) closed[p.Str("id")] = true; else closed.TryRemove(p.Str("id"), out _);
                return Playlist(p, hidden);
            }).ToList();
            return new Page(list, a.Count, o.Int("total"));
        }

        /// <summary>The account's user id (stored at login; asked once for logins from before).</summary>
        async Task<string> UserId()
        {
            if (S("userId").Length > 0) return S("userId");
            Dictionary<string, object> me;
            try { me = await Api("GET", "/me").ConfigureAwait(false); }
            catch (SpotifyException) { return null; }
            var uid = me.StrOrNull("id");
            if (uid == null) return null;
            Host.EditSettings(Id, st =>
            {
                st["userId"] = uid;
                var name = me.StrOrNull("display_name");
                if (name != null) st["user"] = name;
            });
            return uid;
        }

        /// <summary>Playlists whose contents Spotify does not show this app (other people's); asking would only give a 403.</summary>
        readonly ConcurrentDictionary<string, bool> closed = new ConcurrentDictionary<string, bool>();

        /// <summary>Tracks of saved albums (album id → tracks), from <see cref="Albums"/>; a few dozen albums, least recently used out.</summary>
        readonly Lru<string, IReadOnlyList<MusicItem>> albumTracks = new Lru<string, IReadOnlyList<MusicItem>>(64);

        /// <summary>Keeps the tracks a saved album came with, when they are all of them.</summary>
        void Remember(Dictionary<string, object> al, MusicItem item)
        {
            var tr = al.Obj("tracks");
            if (tr == null) return;
            var a = Items(tr);
            if (a.Count == 0 || a.Count < tr.Int("total", int.MaxValue)) return;
            var list = a.Objects().Where(t => Playable(t)).Select(t => Track(t, item.Uri, item.ImageUrl, item.Title, item.LargeImageUrl)).ToList();
            lock (albumTracks) albumTracks.Put(item.Id, list);
        }

        /// <summary>The first page of an album's or playlist's tracks (one request; <see cref="PageSize"/> tracks).</summary>
        public override Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container) => Tracks(container, 0, PageSize);

        /// <summary>
        /// An album's or playlist's tracks from [start] in order, each with the container as context (playback continues
        /// there). Local files, episodes, vanished tracks and tracks not available in the account's country are left out;
        /// [start] counts the tracks returned, so pages follow each other without gaps or doubles although Spotify's
        /// offsets count the left-out entries too (see <see cref="Walk"/>).
        /// </summary>
        public override async Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container, int start, int limit)
        {
            var uri = container.Uri;
            bool album = uri.StartsWith("spotify:album:"), playlist = uri.StartsWith("spotify:playlist:");
            if (!album && !playlist) return new MusicItem[0];
            var cid = IdOf(uri);
            int from = Math.Max(0, start), n = Math.Max(1, limit);
            if (album)
            {
                IReadOnlyList<MusicItem> known;
                FollowAccount();
                lock (albumTracks) known = albumTracks.Get(cid);
                if (known != null) return known.Skip(from).Take(n).ToList();
                var got = await OrEmpty("album tracks", () => Walk(uri, from, n, async (off, count) =>
                {
                    var o = await Api("GET", "/albums/" + cid + "/tracks?limit=" + count + "&offset=" + off + "&market=from_token").ConfigureAwait(false);
                    var list = Items(o).Select(x => x is Dictionary<string, object> t && Playable(t)
                        ? Track(t, uri, container.ImageUrl, container.Title, container.LargeImageUrl) : null).ToList();
                    return new Entries(list, o.Int("total"));
                })).ConfigureAwait(false);
                if (from == 0 && got.Count > 0 && got.Count < n) lock (albumTracks) albumTracks.Put(cid, got);
                return got;
            }
            if (container.TracksHidden || closed.ContainsKey(cid)) return new MusicItem[0];
            try
            {
                return await Walk(uri, from, n, async (off, count) =>
                {
                    var o = await Api("GET", "/playlists/" + cid + "/items?limit=" + count + "&offset=" + off + "&market=from_token&fields=" +
                        OAuth.Enc(PlaylistFields)).ConfigureAwait(false);
                    var list = Items(o).Select(x =>
                    {
                        if (!(x is Dictionary<string, object> e)) return null;
                        var t = e.Obj("item") ?? e.Obj("track");
                        return Playable(t, e.Bool("is_local")) ? Track(t, uri) : null;
                    }).ToList();
                    return new Entries(list, o.Int("total"));
                }).ConfigureAwait(false);
            }
            catch (SpotifyException e) when (Absent(e))
            {
                // Someone else's playlist (Development Mode shows only own and collaborative ones); it still plays.
                closed[cid] = true;
                return new MusicItem[0];
            }
        }

        /// <summary>One page as Spotify sent it: one element per entry (null = left out) and the list's total.</summary>
        sealed class Entries
        {
            public readonly IReadOnlyList<MusicItem> Items;
            public readonly int Total;
            public Entries(IReadOnlyList<MusicItem> items, int total) { Items = items; Total = total; }
        }

        /// <summary>Per track list (its uri): track index → Spotify offset where an earlier page ended; a few dozen lists.</summary>
        readonly Lru<string, SortedDictionary<int, int>> marks = new Lru<string, SortedDictionary<int, int>>(32);

        /// <summary>
        /// [limit] tracks from track index [start] of the list [key], in requests of at most <see cref="PageSize"/>:
        /// continues at the offset where an earlier page ended, else walks there from the nearest known one. Start 0
        /// forgets the marks (the playlist may have changed since).
        /// </summary>
        async Task<IReadOnlyList<MusicItem>> Walk(string key, int start, int limit, Func<int, int, Task<Entries>> fetch)
        {
            SortedDictionary<int, int> m;
            lock (marks)
            {
                m = marks.Get(key);
                if (m == null) marks.Put(key, m = new SortedDictionary<int, int>());
            }
            int index, offset;
            lock (m)
            {
                if (start == 0) m.Clear();
                if (!m.ContainsKey(0)) m[0] = 0;
                index = m.Keys.Where(k => k <= start).Max();
                offset = m[index];
            }
            var outp = new List<MusicItem>();
            while (outp.Count < limit)
            {
                int count = Math.Min(PageSize, start - Math.Min(index, start) + limit - outp.Count);
                var p = await fetch(offset, count).ConfigureAwait(false);
                foreach (var item in p.Items)
                {
                    if (outp.Count == limit) break;
                    offset++;
                    if (item == null) continue;
                    if (index >= start) outp.Add(item);
                    index++;
                }
                lock (m) m[index] = offset;
                if (p.Items.Count < count || offset >= p.Total) break;
            }
            return outp;
        }

        /// <summary>
        /// An artist's page: albums and singles (the endpoint allows 10 per request since 2026) and, instead of the top
        /// tracks Spotify removed in Feb 2026, the best search hits by this artist. No related artists (closed since
        /// Nov 2024). [artist] may also be a track or an album: then its first artist (<see cref="MusicItem.ArtistUri"/>,
        /// one request for the artist's name and picture; e.g. "go to artist" in the player).
        /// </summary>
        public override async Task<ArtistPage> Artist(MusicItem artist)
        {
            var a = await ResolveArtist(artist).ConfigureAwait(false);
            if (a == null) return null;
            var aid = IdOf(a.Uri);
            var albums = await OrEmpty("artist albums", async () =>
                Items(await Api("GET", "/artists/" + aid + "/albums?include_groups=album,single&market=from_token&limit=10").ConfigureAwait(false))
                    .Objects().Select(Album).ToList()).ConfigureAwait(false);
            var top = await OrEmpty("artist tracks", async () =>
            {
                var q = "artist:\"" + a.Title.Replace("\"", "") + "\"";
                var found = Items((await Api("GET", "/search?type=track&limit=10&market=from_token&q=" + OAuth.Enc(q)).ConfigureAwait(false)).Obj("tracks"));
                return found.Objects().Where(tr => tr.Arr("artists").Objects().Any(x => x.StrOrNull("id") == aid)).Select(tr => Track(tr, null)).ToList();
            }).ConfigureAwait(false);
            return new ArtistPage(a, top, albums);
        }

        async Task<MusicItem> ResolveArtist(MusicItem item)
        {
            var uri = item.Uri;
            if (uri.StartsWith("spotify:artist:")) return item;
            try
            {
                // Tracks and albums carry their first artist (MusicItem.ArtistUri); older items ask the track or album.
                string aid = item.ArtistUri != null && item.ArtistUri.StartsWith("spotify:artist:") ? IdOf(item.ArtistUri) : null;
                if (aid == null)
                {
                    string path = uri.StartsWith("spotify:track:") ? "/tracks/" : uri.StartsWith("spotify:album:") ? "/albums/" : null;
                    if (path == null) return null;
                    aid = (await Api("GET", path + IdOf(uri)).ConfigureAwait(false)).Arr("artists").Objects().FirstOrDefault().StrOrNull("id");
                    if (aid == null) return null;
                }
                // The artist object of a track carries no picture; the artist's own one does.
                var o = await Api("GET", "/artists/" + IdOf(aid)).ConfigureAwait(false);
                return o != null ? SpotifyJson.Artist(o) : null;
            }
            catch (SpotifyException e) when (Absent(e)) { return null; }
        }

        // ---- playback ---------------------------------------------------------------------------------------------

        /// <summary>The album or playlist playing, from the last <see cref="NowPlaying"/>; the queue's tracks continue in it.</summary>
        volatile string lastContext;

        public override async Task<NowPlaying> NowPlaying()
        {
            var p = await Api("GET", "/me/player").ConfigureAwait(false);
            if (p == null) return null;
            var ctx = p.Obj("context").StrOrNull("uri");
            lastContext = OffsetContext(ctx);
            var tr = p.Obj("item");
            if (tr == null) return null;
            var dev = p.Obj("device");
            var covers = tr.Obj("album").Arr("images");
            return new NowPlaying(tr.Str("name"), SpotifyJson.Artists(tr), Images(covers), p.Bool("is_playing"), p.Long("progress_ms"), tr.Long("duration_ms"),
                dev.StrOrNull("name"), dev.StrOrNull("id"), dev.IntOrNull("volume_percent"),
                album: tr.Obj("album").StrOrNull("name"), trackUri: tr.StrOrNull("uri"), contextUri: ctx,
                largeImageUrl: LargeImage(covers), shuffle: p.BoolOrNull("shuffle_state"));
        }

        /// <summary>The next tracks (Spotify sends up to about 20, the person's own queue first).</summary>
        public override async Task<IReadOnlyList<MusicItem>> Queue()
        {
            Dictionary<string, object> o;
            try { o = await Api("GET", "/me/player/queue").ConfigureAwait(false); }
            catch (SpotifyException e) when (Absent(e)) { o = null; }
            if (o == null) return new MusicItem[0];
            var ctx = lastContext;
            return o.Arr("queue").Objects().Where(x => x.Str("type", "track") == "track").Select(x => Track(x, ctx)).ToList();
        }

        public override Task Seek(long positionMs) => Api("PUT", "/me/player/seek?position_ms=" + Math.Max(0, positionMs));

        /// <summary>On the active device (as play/pause); <see cref="NowPlaying"/> tells the state afterwards.</summary>
        public override Task Shuffle(bool on) => Api("PUT", "/me/player/shuffle?state=" + (on ? "true" : "false"));

        // ---- counts -----------------------------------------------------------------------------------------------

        /// <summary>The library's sizes by kind, from the <c>total</c> of every page Navi reads anyway (albums, artists, playlists).</summary>
        readonly ConcurrentDictionary<MusicKind, (int n, long at)> totals = new ConcurrentDictionary<MusicKind, (int, long)>();

        void NoteTotal(MusicKind kind, Dictionary<string, object> page)
        {
            if (page != null && page.Has("total")) totals[kind] = (page.Int("total"), clock());
        }

        /// <summary>
        /// "42 Alben": the total of the last page read (no request), else one request for a single entry. Artists count
        /// the list <see cref="Artists"/> shows: the followed ones, or the most played when there are none (or no
        /// permission). -1 when Spotify does not tell (an error is not worth an exception for a number).
        /// </summary>
        public override async Task<int> Count(MusicKind kind)
        {
            if (kind != MusicKind.Album && kind != MusicKind.Artist && kind != MusicKind.Playlist) return -1;
            FollowAccount();
            if (totals.TryGetValue(kind, out var known) && clock() - known.at < CountTtlMs) return known.n;
            try
            {
                switch (kind)
                {
                    case MusicKind.Album: NoteTotal(kind, await Api("GET", "/me/albums?limit=1&market=from_token").ConfigureAwait(false)); break;
                    case MusicKind.Playlist: NoteTotal(kind, await Api("GET", "/me/playlists?limit=1").ConfigureAwait(false)); break;
                    default:
                        await Token().ConfigureAwait(false); // a renewal tells the granted scopes
                        Dictionary<string, object> followed = null;
                        if (FollowGranted())
                            try { followed = (await Api("GET", "/me/following?type=artist&limit=1").ConfigureAwait(false)).Obj("artists"); }
                            catch (SpotifyException e) when (Absent(e)) { }
                        if (followed != null && followed.Int("total") > 0) NoteTotal(kind, followed);
                        else NoteTotal(kind, await Api("GET", "/me/top/artists?limit=1&time_range=medium_term").ConfigureAwait(false));
                        break;
                }
                return totals.TryGetValue(kind, out var now) ? now.n : -1;
            }
            catch (IOException e)
            {
                Host.Log("spotify count " + kind + ": " + e.Message);
                return -1;
            }
        }

        public override async Task<IReadOnlyList<MusicDevice>> Devices()
        {
            var a = (await Api("GET", "/me/player/devices").ConfigureAwait(false)).Arr("devices");
            // A device without an id (JSON null: a restricted one) cannot be played on or moved to.
            return a.Objects().Where(d => d.StrOrNull("id") != null)
                .Select(d => new MusicDevice(d.Str("id"), d.Str("name"), d.Str("type"), d.Bool("is_active"), d.IntOrNull("volume_percent"))).ToList();
        }

        // ---- where a play without a device goes (Tizen's routing, see the class) ----------------------------------

        /// <summary>The Q60R's Spotify app: <see cref="TvApp"/> until the UI found this TV's.</summary>
        public const string DefaultTvApp = "rJeHak5zRg.Spotify";

        /// <summary>
        /// This TV's Spotify app (its AppControl id; Android: the package com.spotify.tv.android): setting <c>tvApp</c>, which
        /// the UI writes once it found the installed app by its name (Apps.FollowSpotify), so the background service's plays
        /// (API, MCP) start the same app; <see cref="DefaultTvApp"/> while unset. Setting it saves only a change.
        /// </summary>
        public override string TvAppName => "Spotify";

        public override string TvApp
        {
            get { var v = Host == null ? "" : S("tvApp"); return v.Length > 0 ? v : DefaultTvApp; }
            set
            {
                var want = string.IsNullOrEmpty(value) ? null : value;
                if (Host.Setting(Id, "tvApp") as string != want) Host.SetSetting(Id, "tvApp", want);
            }
        }

        /// <summary>
        /// The name this TV's Spotify app registers under, null when unknown (Android's boxName: the box's device name). By
        /// default the TV's own name from its device API (device.name of http://127.0.0.1:8001/api/v2/, which Samsung
        /// prefixes with "[TV] "; <see cref="SameName"/> ignores that); the checks replace it.
        /// </summary>
        public Func<Task<string>> TvName { get; set; }

        volatile string deviceApiName;

        async Task<string> DeviceApiName()
        {
            if (deviceApiName != null) return deviceApiName;
            try
            {
                var r = await Http.Get("http://127.0.0.1:8001/api/v2/", null, 3000).ConfigureAwait(false);
                if (!r.Ok) return null;
                // The answer may carry control characters, which JSON forbids (as SamsungTvPlugin.DeviceIp knows).
                var clean = new StringBuilder();
                foreach (char c in r.Text()) if (c >= 0x20) clean.Append(c);
                return deviceApiName = Json.Parse(clean.ToString()).Obj("device").StrOrNull("name");
            }
            catch (Exception e) when (e is IOException || e is FormatException) { return null; }
        }

        /// <summary>"[TV] Samsung Q60 Series (65)" and "Samsung Q60 Series (65)" are the same name (any case).</summary>
        static bool SameName(string a, string b)
        {
            string Plain(string s) => (s.StartsWith("[TV]") ? s.Substring(4) : s).Trim();
            return a != null && b != null && string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A Swisscom TV box in the account registers as "TV-Box 1" (its Android device name): never this TV's app.</summary>
        static bool LooksLikeBox(MusicDevice d) => d.Name.StartsWith("TV-Box", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// This TV's own Spotify app among [list] (Android's box()): the remembered id; else the TV device with this TV's
        /// name (<see cref="TvName"/>) or the remembered one (the app registers under it, with a new id after a sign-in, an
        /// update or a new account); else, after the app was started, a TV device that was not in [before]. Never a TV box's
        /// app. Remembered when found by anything but the id.
        /// </summary>
        async Task<MusicDevice> Tv(IReadOnlyList<MusicDevice> list, ISet<string> before = null)
        {
            var tvId = S("tvDevice");
            if (tvId.Length > 0 && list.FirstOrDefault(d => d.Id == tvId) is MusicDevice known) return known;
            var candidates = list.Where(d => d.Type.Equals("TV", StringComparison.OrdinalIgnoreCase) && !LooksLikeBox(d)).ToList();
            if (candidates.Count == 0) return null;
            string own = null;
            try { own = TvName != null ? await TvName().ConfigureAwait(false) : null; }
            catch (Exception e) { Host.Log("spotify tv name: " + e.Message); }
            var names = new[] { own, S("tvDeviceName") }.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            var d0 = candidates.FirstOrDefault(d => names.Any(n => SameName(d.Name, n)))
                ?? (before != null ? candidates.FirstOrDefault(d => !before.Contains(d.Id)) : null);
            if (d0 == null) return null;
            Host.Log("spotify: tv device " + d0.Name + "/" + d0.Type);
            Host.EditSettings(Id, st => { st["tvDevice"] = d0.Id; st["tvDeviceName"] = d0.Name; });
            return d0;
        }

        /// <summary>
        /// The device to play on (see the class): this TV's Spotify app, else that app started until it registers (at most
        /// 12 s).
        /// </summary>
        async Task<string> Target()
        {
            var list = await Devices().ConfigureAwait(false);
            var tv = await Tv(list).ConfigureAwait(false);
            if (tv != null) return tv.Id;
            // Not registered (the app does not run, or is signed out): start it; a signed-in app registers within seconds.
            Host.Log("spotify devices before start: " + string.Join(", ", list.Select(d => d.Name + "/" + d.Type)));
            var before = new HashSet<string>(list.Select(d => d.Id));
            Host.LaunchInBackground(TvApp, 0);
            long until = clock() + 12_000;
            while (clock() < until)
            {
                await sleep(800).ConfigureAwait(false);
                list = await Devices().ConfigureAwait(false);
                var fresh = await Tv(list, before).ConfigureAwait(false);
                if (fresh != null)
                {
                    Host.ReturnToNavi();
                    await sleep(600).ConfigureAwait(false); // let it settle before playback starts
                    return fresh.Id;
                }
            }
            Host.Log("spotify: the TV's app did not register: " + string.Join(", ", list.Select(d => d.Name + "/" + d.Type)));
            // Most likely signed out: the app stays in front with its own sign-in, and nothing plays on another device
            // behind the owner's back (the Music page's device choice can pick one).
            throw new IOException(T("spotify.error.tv_app_silent"));
        }

        /// <summary>
        /// A track with an album or playlist as context starts there (playback continues in it); when the context does not
        /// hold the track (a track the person queued), the track plays alone. Albums, playlists and artists play as a whole.
        /// Without [deviceId] see <see cref="Target"/>.
        /// </summary>
        public override async Task Play(MusicItem item, string deviceId = null)
        {
            if (string.IsNullOrEmpty(deviceId)) deviceId = await Target().ConfigureAwait(false);
            var path = "/me/player/play?device_id=" + OAuth.Enc(deviceId);
            var ctx = OffsetContext(item.ContextUri);
            bool single = item.Uri.StartsWith("spotify:track:") || item.Uri.StartsWith("spotify:episode:");
            var alone = new Dictionary<string, object> { ["uris"] = new List<object> { item.Uri } };
            if (single && ctx != null)
            {
                try
                {
                    await Api("PUT", path, new Dictionary<string, object>
                    {
                        ["context_uri"] = ctx, ["offset"] = new Dictionary<string, object> { ["uri"] = item.Uri },
                    }).ConfigureAwait(false);
                }
                catch (SpotifyException e) when (e.Code == 400 || e.Code == 404) { await Api("PUT", path, alone).ConfigureAwait(false); }
            }
            else if (single) await Api("PUT", path, alone).ConfigureAwait(false);
            else await Api("PUT", path, new Dictionary<string, object> { ["context_uri"] = item.Uri }).ConfigureAwait(false);
        }

        public override async Task Control(MusicControl action)
        {
            switch (action)
            {
                case MusicControl.Toggle:
                    await Control((await NowPlaying().ConfigureAwait(false))?.Playing == true ? MusicControl.Pause : MusicControl.Play).ConfigureAwait(false);
                    break;
                case MusicControl.Play: await Api("PUT", "/me/player/play").ConfigureAwait(false); break;
                case MusicControl.Pause: await Api("PUT", "/me/player/pause").ConfigureAwait(false); break;
                case MusicControl.Next: await Api("POST", "/me/player/next").ConfigureAwait(false); break;
                case MusicControl.Previous: await Api("POST", "/me/player/previous").ConfigureAwait(false); break;
            }
        }

        public override Task SetVolume(int percent) => Api("PUT", "/me/player/volume?volume_percent=" + Math.Max(0, Math.Min(100, percent)));

        public override Task Transfer(string deviceId) =>
            Api("PUT", "/me/player", new Dictionary<string, object> { ["device_ids"] = new List<object> { deviceId }, ["play"] = true });

        /// <summary>Android's tools without music_web_player (no Web Playback SDK on the TV, S1). Tizen's MCP has its own music tools today.</summary>
        public override IReadOnlyList<Tool> Tools() => new[]
        {
            new Tool("music_play", "Plays music from Spotify: searches for the term (track, album, playlist, artist) and plays the best match on this TV.",
                new[] { new ToolParam("query", "Search term") }, async a =>
                {
                    var hit = (await Search(a.Str("query")).ConfigureAwait(false)).FirstOrDefault() ?? throw new ToolError("Nothing found.");
                    await Play(hit).ConfigureAwait(false);
                    return (object)("Playing: " + hit.Title + (hit.Subtitle.Length > 0 ? " – " + hit.Subtitle : ""));
                }),
            new Tool("music_control", "Controls Spotify playback.",
                new[] { new ToolParam("action", "Action", options: Enum.GetValues(typeof(MusicControl)).Cast<MusicControl>().Select(c => c.Id()).ToList()) },
                async a =>
                {
                    var c = MusicControls.Of(a.Str("action")) ?? throw new ToolError("Unknown action '" + a.Str("action") + "'.");
                    await Control(c).ConfigureAwait(false);
                    return (object)"ok";
                }),
            new Tool("music_devices", "Lists the Spotify Connect devices of the signed-in account (name, type, active).", null, async _ =>
            {
                var list = await Devices().ConfigureAwait(false);
                return list.Count == 0 ? "No devices. Spotify only reports devices where the app is open and signed in to this account."
                    : (object)string.Join("\n", list.Select(d => d.Name + " (" + d.Type + ")" + (d.Active ? " – active" : "")));
            }),
            new Tool("music_now_playing", "What is playing on Spotify right now?", null, async _ =>
            {
                var np = await NowPlaying().ConfigureAwait(false);
                return np == null ? "Nothing." : (object)(np.Title + " – " + np.Artist + (np.Playing ? "" : " (paused)") + " on " + np.Device);
            }),
        };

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
