using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Psn
{
    /// <summary>
    /// PlayStation Network (unofficial: the API of Sony's PlayStation app, as used by psn-api / PSNAWP / Home Assistant),
    /// port of Android's PsnPlugin: recently played PS4/PS5 titles with cover, last played and play time, and the PS5
    /// presence ("playing now").
    ///
    /// Login: the owner copies the NPSSO (playstation.com, then ca.account.sony.com/api/v1/ssocookie, in a private browser
    /// window that is closed WITHOUT logging out — logging out kills it) into the phone setup page. Sony's lifetimes
    /// (2026): access token 1 h, refresh token only 10 days (fixed, not extended by use), the NPSSO itself about 60 days.
    /// So the NPSSO is kept (secret) and used again to get a new refresh token whenever the old one runs out; only after
    /// the NPSSO's ~60 days does the owner paste a new one (no automatic way exists: Sony blocks password logins with bot
    /// protection). The NPSSO's real expiry comes from the ssocookie endpoint. Read-only, few requests.
    ///
    /// Only a refusal renews: a 400/401 from the token endpoint (refresh token refused → the NPSSO gets a new one; the old
    /// refresh token is dropped once that worked). A network error keeps everything. Sony refusing the NPSSO itself makes
    /// <see cref="Status"/> "expired" until a new one is pasted.
    /// Settings (<c>plugins.psn</c>): source (default "ps5"), npssoExpires, refreshExpires (epoch ms).
    /// Secrets: <c>psn.npsso</c>, <c>psn.refresh</c>.
    /// </summary>
    public sealed class PsnPlugin : GameServiceBase
    {
        public override string Id => "psn";
        public override string Name => "PlayStation";
        public override string Description => T("psn.description");
        // The NPSSO is typed on the phone page (PhoneSteps) and kept: it renews the 10-day refresh token.
        public override IReadOnlyList<string> SecretNames { get; } = new[] { "npsso", "refresh" };
        public override IReadOnlyList<string> SourceIds => new[] { S("source", "ps5") };

        const string Auth = "https://ca.account.sony.com/api/authz/v3/oauth";
        const string ApiBase = "https://m.np.playstation.com/api";
        // Public client of Sony's PlayStation app (as published in psn-api / PSNAWP).
        const string ClientId = "09515159-7237-4370-9b40-3806e67c0891";
        const string Basic = "MDk1MTUxNTktNzIzNy00MzcwLTliNDAtMzgwNmU2N2MwODkxOnVjUGprYTV0bnRCMktxc1A=";
        const string Redirect = "com.scee.psxandroid.scecompcall://redirect";
        const string Scope = "psn:mobile.v2.core psn:clientapp";

        /// <summary>The access token of the NPSSO it came from (a new NPSSO, pasted in the other process too, renews it at once).</summary>
        readonly AccessToken token = new AccessToken(() => NowMs);
        /// <summary>Whether Sony refused the kept NPSSO (the login a person can replace).</summary>
        readonly LoginState login = new LoginState();

        /// <summary>Where a request goes (the checks point Sony's addresses at a local server).</summary>
        internal Func<string, string> Route { get; set; } = url => url;

        string Npsso => Secret("npsso");

        public override PluginStatus Status()
        {
            long now = NowMs, npssoExp = N("npssoExpires"), refreshExp = N("refreshExpires");
            bool hasNpsso = Npsso.Length > 0 && (npssoExp == 0 || npssoExp > now);
            bool refreshOk = Secret("refresh").Length > 0 && (refreshExp == 0 || refreshExp > now);
            if (login.Refused(Npsso) || !hasNpsso && !refreshOk && npssoExp >= 1 && npssoExp < now)
                return new PluginStatus(false, T("psn.status.expired"), T("plugin.short.login_expired"));
            if (!hasNpsso && !refreshOk) return new PluginStatus(false, T("psn.status.no_npsso"), T("plugin.short.signed_out"));
            return new PluginStatus(true, T("psn.status.signed_in"));
        }

        /// <summary>
        /// When the owner must paste a new NPSSO: Sony's own date for it. The refresh token's 10 days are not the login's
        /// end while the NPSSO is kept (it renews the refresh token; owner 2026-11-25 on Android: Navi said „läuft in 9
        /// Tagen ab“, the NPSSO lives ≈ 60 days). Without a kept NPSSO the refresh token's date it is.
        /// </summary>
        public override long? LoginExpires()
        {
            long npssoExp = N("npssoExpires");
            if (npssoExp > 0) return npssoExp;
            if (Npsso.Length > 0) return null;
            long refreshExp = N("refreshExpires");
            return refreshExp > 0 ? (long?)refreshExp : null;
        }

        public override async Task<string> Check()
        {
            if (!Status().Ready) return Status().Text;
            var r = await Recent(1).ConfigureAwait(false);
            return "signed in, " + (r.Count > 0 ? "last: " + r[0].Name : "no titles");
        }

        public override IReadOnlyList<PhoneStep> PhoneSteps()
        {
            long exp = LoginExpires() ?? 0;
            bool ok = Status().Ready;
            var steps = new List<PhoneStep>();
            if (ok) steps.Add(new PhoneStep.Done(exp > 0 ? T("psn.phone.signed_in_until", I18n.Date(exp)) : T("psn.phone.signed_in")));
            // Said where the login is set up (owner 2026-11-28, Android 26e3499): Sony's app login, no public interface.
            steps.Add(new PhoneStep.Text(T("psn.unofficial")));
            steps.Add(new PhoneStep.Text((ok ? T("psn.phone.renews") + " " : "") + T("psn.phone.private_window")));
            steps.Add(new PhoneStep.Link(T("psn.phone.login"), "https://www.playstation.com/"));
            steps.Add(new PhoneStep.Link(T("psn.phone.show_npsso"), "https://ca.account.sony.com/api/v1/ssocookie"));
            steps.Add(new PhoneStep.Input("npsso", T("psn.phone.paste"), secret: true, hint: T("psn.phone.paste_hint")));
            return steps;
        }

        /// <summary>The NPSSO: the whole ssocookie page may be pasted, the 64-character value is picked out.</summary>
        public override async Task<string> PhoneInput(string key, string value)
        {
            if (key != "npsso") return null;
            var v = ExtractNpsso(value);
            if (v == null) return T("psn.error.not_npsso");
            SetSecret("npsso", v);
            try
            {
                await login.Watch(v, ExchangeNpsso).ConfigureAwait(false);
                await ReadNpssoExpiry().ConfigureAwait(false);
                return null;
            }
            catch (Exception e) { return string.IsNullOrEmpty(e.Message) ? T("psn.error.login_failed") : Errors.Text(e); }
        }

        public static string ExtractNpsso(string value) => Regex.Match(value ?? "", "[A-Za-z0-9]{64}") is var m && m.Success ? m.Value : null;

        public override SetupFlow Setup() => async ui =>
        {
            ui.Show(T("psn.setup.title"), null, T("psn.setup.hint") + " " + T("psn.unofficial"));
            ui.Link(Host.PhoneSetupUrl(Id), T("psn.setup.waiting"));
            while (!ui.Cancelled && Secret("refresh").Length == 0) await Task.Delay(700).ConfigureAwait(false);
            if (ui.Cancelled) return;
            string n;
            try { n = string.Join(", ", (await Recent(3).ConfigureAwait(false)).Select(t => t.Name)); }
            catch (Exception) { n = ""; }
            ui.Show(T("psn.setup.done"), "✓", n.Length > 0 ? T("psn.setup.recent", n) : "");
        };

        // ---- auth --------------------------------------------------------------------------------------------------

        /// <summary>
        /// NPSSO → authorization code (from the redirect, not followed) → tokens. The NPSSO is kept for the next renewal.
        /// No code in an answer from Sony = the NPSSO is refused (<see cref="AuthExpired"/>); a server error or none at all
        /// is not. True when Sony sent a refresh token along.
        /// </summary>
        async Task<bool> ExchangeNpsso() => (await ExchangeForToken().ConfigureAwait(false)).refresh;

        /// <summary><see cref="ExchangeNpsso"/> with the access token it brought.</summary>
        async Task<(bool refresh, string access)> ExchangeForToken()
        {
            var npsso = Npsso;
            if (npsso.Length == 0) throw new AuthExpired(T("psn.error.no_npsso"));
            var q = "access_type=offline&client_id=" + ClientId + "&redirect_uri=" + OAuth.Enc(Redirect) + "&response_type=code&scope=" + OAuth.Enc(Scope);
            var r = await Http.Request("GET", Route(Auth + "/authorize?" + q), Http.Headers(("Cookie", "npsso=" + npsso), ("Accept", "*/*")),
                timeoutMs: 8000, followRedirects: false).ConfigureAwait(false);
            var code = CodeFromRedirect(r.Header("Location"));
            if (code == null)
                throw r.Code >= 500 || r.Code == 429 ? new IOException(T("psn.error.login_http", r.Code)) : new AuthExpired(T("psn.error.npsso_invalid"));
            return await Token(OAuth.FormBody(("grant_type", "authorization_code"), ("code", code), ("redirect_uri", Redirect), ("token_format", "jwt")), npsso).ConfigureAwait(false);
        }

        public static string CodeFromRedirect(string location)
        {
            var m = Regex.Match(location ?? "", "[?&]code=([^&]+)");
            return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null;
        }

        /// <summary>When <see cref="ReadNpssoExpiry"/> last asked (a failed answer is not asked again for six hours).</summary>
        long expiryAskedAt;

        /// <summary>
        /// The NPSSO's remaining lifetime from Sony (<c>expires_in</c>, seconds), stored as npssoExpires. Asked at login and
        /// at every renewal, and with the next data request while it is unknown (it was missing after a renewal).
        /// </summary>
        async Task ReadNpssoExpiry()
        {
            var npsso = Npsso;
            if (npsso.Length == 0) return;
            Interlocked.Exchange(ref expiryAskedAt, NowMs);
            try
            {
                var r = await Http.Get(Route("https://ca.account.sony.com/api/v1/ssocookie"), Http.Headers(("Cookie", "npsso=" + npsso)), 8000).ConfigureAwait(false);
                long left = r.Code == 200 ? r.Json().Long("expires_in") : 0;
                // The answer's shape only, never the NPSSO.
                Host.Log("psn ssocookie: HTTP " + r.Code + ", expires_in " + (left > 0 ? left / 86_400 + " d" : "missing"));
                if (left > 0) Host.EditSettings(Id, st => st["npssoExpires"] = NowMs + left * 1000);
            }
            catch (Exception e) when (e is IOException || e is FormatException) { Host.Log("psn ssocookie: " + e.Message); }
        }

        /// <summary>The NPSSO's date is unknown and was not asked for six hours: ask now (with a data request).</summary>
        bool ExpiryUnknown() => N("npssoExpires") == 0 && Npsso.Length > 0 && NowMs - Interlocked.Read(ref expiryAskedAt) > 6 * 3_600_000L;

        /// <summary>
        /// Sony's token endpoint; a 400/401 means the grant (refresh token or code) was refused (<see cref="AuthExpired"/>).
        /// The access token is kept as the one of [npsso]; returned with whether the answer brought a refresh token (stored).
        /// </summary>
        async Task<(bool refresh, string access)> Token(byte[] form, string npsso)
        {
            var r = await Http.Request("POST", Route(Auth + "/token"), Http.Headers(("Authorization", "Basic " + Basic)), form, OAuth.Form).ConfigureAwait(false);
            if (r.Code == 400 || r.Code == 401) throw new AuthExpired(T("psn.error.login_http", r.Code));
            if (!r.Ok) throw new IOException(T("psn.error.login_http", r.Code));
            var o = r.Json();
            var a = token.Take(o.Str("access_token"), o.Long("expires_in", 3600), npsso);
            var refresh = o.StrOrNull("refresh_token");
            if (refresh != null) SetSecret("refresh", refresh);
            long left = o.Long("refresh_token_expires_in");
            if (left > 0) Host.EditSettings(Id, st => st["refreshExpires"] = NowMs + left * 1000);
            return (refresh != null, a);
        }

        /// <summary>
        /// A valid access token: refreshed with the refresh token; when that has run out (10 days) or Sony refuses it, the
        /// kept NPSSO gets a new one (and the NPSSO's expiry is read again). A network error fails without renewing.
        /// </summary>
        Task<string> Bearer() => token.Get(Npsso, Renew);

        /// <summary>
        /// The renewal behind <see cref="Bearer"/> (one at a time, shared by its waiters: <see cref="Renewal"/>). A new NPSSO
        /// (another login, also one pasted in the other process) is exchanged itself: the stored refresh token may still be
        /// the old account's.
        /// </summary>
        async Task<string> Renew()
        {
            var npsso = Npsso;
            var a = token.Valid(npsso);
            if (a != null) return a;
            var held = token.HeldLogin;
            if (held != null && held != npsso) return await RenewWithNpsso().ConfigureAwait(false);
            var refresh = FreshSecret("refresh");
            long exp = N("refreshExpires");
            bool refreshExpired = exp >= 1 && exp <= NowMs + 60_000;
            if (refresh.Length == 0 || refreshExpired) return await RenewWithNpsso().ConfigureAwait(false);
            try
            {
                return (await Token(OAuth.FormBody(("grant_type", "refresh_token"), ("refresh_token", refresh), ("scope", Scope), ("token_format", "jwt")), npsso).ConfigureAwait(false)).access;
            }
            catch (AuthExpired e) { Host.Log("psn: refresh token refused (" + e.Message + "), renewing with the NPSSO"); }
            return await RenewWithNpsso().ConfigureAwait(false);
        }

        /// <summary>A new refresh token from the NPSSO; the old one is dropped only after that worked and brought none.</summary>
        async Task<string> RenewWithNpsso()
        {
            var t = await ExchangeForToken().ConfigureAwait(false);
            if (!t.refresh) SetSecret("refresh", null);
            await ReadNpssoExpiry().ConfigureAwait(false);
            return t.access;
        }

        /// <summary>A Web API call; a 401 is tried once more with a fresh access token, a second one is a refusal.</summary>
        Task<object> Api(string path) => login.Watch(Npsso, async () =>
        {
            // Its date is a nicety: asked beside the call (Tizen), so an unreachable Sony costs one time limit, not two.
            if (ExpiryUnknown()) _ = ReadNpssoExpiry();
            var r = await Http.Get(Route(ApiBase + path), Http.Headers(("Authorization", "Bearer " + await Bearer().ConfigureAwait(false)))).ConfigureAwait(false);
            if (r.Code != 401) return Http.RequireOk(r, "PlayStation").Json();
            token.Drop();
            r = await Http.Get(Route(ApiBase + path), Http.Headers(("Authorization", "Bearer " + await Bearer().ConfigureAwait(false)))).ConfigureAwait(false);
            return Http.RequireOk(r, "PlayStation").Json();
        });

        // ---- data --------------------------------------------------------------------------------------------------

        public override async Task<IReadOnlyList<PlayedTitle>> Recent(int limit = 12) =>
            ParseTitles(await Api("/gamelist/v2/users/me/titles?categories=ps4_game,ps5_native_game&limit=" + limit + "&offset=0").ConfigureAwait(false));

        /// <summary>What runs on the console now (the primary presence); null when Sony does not tell or the call failed.</summary>
        public override async Task<GamePresence> Presence()
        {
            try { return ParsePresence(await Api("/userProfile/v1/internal/users/me/basicPresences?type=primary").ConfigureAwait(false)); }
            catch (Exception e) { Host.Log("psn presence: " + e.Message); return null; }
        }

        public static List<PlayedTitle> ParseTitles(object o) => o.Arr("titles").Objects().Select(t =>
        {
            long last = Time(t.Str("lastPlayedDateTime")), minutes = Minutes(t.Str("playDuration"));
            return new PlayedTitle(t.Str("titleId"), t.Str("name"), t.StrOrNull("imageUrl"), last > 0 ? (long?)last : null, minutes >= 0 ? (long?)minutes : null);
        }).ToList();

        /// <summary>The primary presence: online, the title that runs now (or null) and the platform ("PS5"); null without one.</summary>
        public static GamePresence ParsePresence(object o)
        {
            var p = o.Obj("basicPresence");
            if (p == null) return null;
            var platform = p.Obj("primaryPlatformInfo");
            var g = p.Arr("gameTitleInfoList").Objects().FirstOrDefault();
            var playing = g == null ? null
                : new PlayedTitle(g.Str("npTitleId"), g.Str("titleName"), g.StrOrNull("conceptIconUrl") ?? g.StrOrNull("npTitleIconUrl"), null, null);
            return new GamePresence(platform.StrOrNull("onlineStatus") == "online", playing, platform.StrOrNull("platform"));
        }

        static long Time(string iso) =>
            DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.ToUnixTimeMilliseconds() : 0;

        /// <summary>ISO 8601 duration (PT228H56M33S, P1DT2H) → minutes; -1 when unknown.</summary>
        public static long Minutes(string d)
        {
            var m = Regex.Match(d ?? "", @"^P(?:(\d+)D)?T?(?:(\d+)H)?(?:(\d+)M)?");
            if (!m.Success || d.Length < 2) return -1;
            long L(int i) => m.Groups[i].Success ? long.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
            return L(1) * 1440 + L(2) * 60 + L(3);
        }
    }
}
