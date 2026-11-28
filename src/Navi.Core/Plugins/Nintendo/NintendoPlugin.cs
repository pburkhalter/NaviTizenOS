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

namespace Navi.Core.Plugins.Nintendo
{
    /// <summary>
    /// Nintendo (unofficial: the API of Nintendo's Store app), port of Android's NintendoPlugin: the play history of
    /// Switch / Switch 2 — titles with cover, last played and total play time (Nintendo updates it while the console
    /// sleeps online, up to a day late). Talks only to Nintendo, no third-party servers; no live presence (that would need
    /// one).
    ///
    /// Login once on the phone setup page: sign in at Nintendo, long-press "Select this person", copy the link, paste
    /// it. The session token (≈ 2 years) stays on the TV ("nintendo.session"). Nintendo refusing it (400 at the token
    /// endpoint, a 401 even with a fresh access token) makes <see cref="Status"/> "expired" until the next login.
    /// Settings (<c>plugins.nintendo</c>): source (default "switch"), userAgent, locale (default de-DE), sessionExpires.
    /// </summary>
    public sealed class NintendoPlugin : GameServiceBase
    {
        public override string Id => "nintendo";
        public override string Name => "Nintendo";
        public override string Description => T("nintendo.description");
        public override IReadOnlyList<string> SecretNames { get; } = new[] { "session" };
        public override IReadOnlyList<string> SourceIds => new[] { S("source", "switch") };

        const string Accounts = "https://accounts.nintendo.com/connect/1.0.0";
        // Since 2026 the Store app's API lives on app-api.znej (the old mypage-api.entry host no longer resolves).
        const string History = "https://app-api.znej.nintendo.com/api/v2.0/users/me/play_histories";
        // Nintendo Store app (as used by the open-source "switch-game-play-history" extension); configurable UA.
        const string ClientId = "5c38e31cd085304b";
        public const string Redirect = "npf5c38e31cd085304b://auth";
        const string Scope = "openid user user.mii user.email user.links[].id";
        const string UserAgent = "com.nintendo.znej/1.13.0 (Android/7.1.2)";

        /// <summary>The access token of the session it came from (a new login, also in the other process, renews it at once).</summary>
        readonly AccessToken token = new AccessToken(() => NowMs);
        /// <summary>The session Nintendo refused ("" once the refused one was deleted).</summary>
        readonly LoginState login = new LoginState();

        /// <summary>Where a request goes (the checks point Nintendo's addresses at a local server).</summary>
        internal Func<string, string> Route { get; set; } = url => url;
        /// <summary>The login started from the phone page (one at a time): PKCE verifier, authorize URL, started.</summary>
        volatile Tuple<string, string, DateTime> pending;

        string Session => Secret("session");

        public override PluginStatus Status()
        {
            if (login.Refused(Session)) return new PluginStatus(false, T("nintendo.status.login_expired"), T("plugin.short.login_expired"));
            if (Session.Length == 0) return new PluginStatus(false, T("nintendo.status.signed_out"), T("plugin.short.signed_out"));
            return new PluginStatus(true, T("nintendo.status.signed_in"));
        }

        public override long? LoginExpires() => N("sessionExpires") > 0 ? (long?)N("sessionExpires") : null;

        public override async Task<string> Check()
        {
            if (!Status().Ready) return Status().Text;
            var r = await Recent(1).ConfigureAwait(false);
            return "signed in, " + (r.Count > 0 ? "last: " + r[0].Name : "no history yet");
        }

        string AuthUrl()
        {
            var p = pending;
            if (p != null && DateTime.UtcNow - p.Item3 < TimeSpan.FromMinutes(15)) return p.Item2;
            var verifier = OAuth.Random(32);
            var state = OAuth.Random(24);
            var challenge = OAuth.Challenge(verifier);
            var url = Accounts + "/authorize?state=" + state + "&redirect_uri=" + OAuth.Enc(Redirect) + "&client_id=" + ClientId +
                "&scope=" + OAuth.Enc(Scope) + "&response_type=session_token_code&session_token_code_challenge=" + challenge +
                "&session_token_code_challenge_method=S256&theme=login_form";
            pending = Tuple.Create(verifier, url, DateTime.UtcNow);
            return url;
        }

        public override IReadOnlyList<PhoneStep> PhoneSteps()
        {
            var steps = new List<PhoneStep>();
            bool ready = Status().Ready;
            if (ready) steps.Add(new PhoneStep.Done(T("nintendo.phone.signed_in")));
            // Said where the login is set up (owner 2026-11-28, Android 26e3499): the Store app's login, no public interface.
            steps.Add(new PhoneStep.Text(T("nintendo.unofficial")));
            steps.Add(new PhoneStep.Link(!ready ? T("nintendo.phone.login") : T("nintendo.phone.login_again"), AuthUrl()));
            steps.Add(new PhoneStep.Text(T("nintendo.phone.copy_link")));
            steps.Add(new PhoneStep.Input("link", T("nintendo.phone.paste"), hint: T("nintendo.phone.paste_hint", Redirect)));
            return steps;
        }

        public override async Task<string> PhoneInput(string key, string value)
        {
            if (key != "link") return null;
            var code = SessionCode(value);
            if (code == null) return T("nintendo.error.wrong_link");
            var verifier = pending?.Item1;
            if (verifier == null) return T("nintendo.error.expired");
            try
            {
                var r = await Http.Request("POST", Route(Accounts + "/api/session_token"), null,
                    OAuth.FormBody(("client_id", ClientId), ("session_token_code", code), ("session_token_code_verifier", verifier)), OAuth.Form).ConfigureAwait(false);
                if (!r.Ok) return T("nintendo.error.login_failed", r.Code);
                SetSecret("session", r.Json().Str("session_token"));
                Host.EditSettings(Id, st => st["sessionExpires"] = NowMs + 2L * 365 * 86_400_000L);
                login.Succeeded();
                pending = null;
                return null;
            }
            catch (Exception e) { return Errors.Text(e); }
        }

        public static string SessionCode(string link)
        {
            var m = Regex.Match(link ?? "", "session_token_code=([^&#\\s]+)");
            return m.Success ? m.Groups[1].Value : null;
        }

        public override SetupFlow Setup() => async ui =>
        {
            ui.Show(T("nintendo.setup.title"), null, T("nintendo.setup.hint") + " " + T("nintendo.unofficial"));
            ui.Link(Host.PhoneSetupUrl(Id), T("nintendo.setup.waiting"));
            while (!ui.Cancelled && Session.Length == 0) await Task.Delay(700).ConfigureAwait(false);
            if (ui.Cancelled) return;
            string n;
            try { n = string.Join(", ", (await Recent(3).ConfigureAwait(false)).Select(t => t.Name)); }
            catch (Exception) { n = ""; }
            ui.Show(T("nintendo.setup.done"), "✓", n.Length > 0 ? T("nintendo.setup.recent", n) : T("nintendo.setup.no_history"));
        };

        // ---- data --------------------------------------------------------------------------------------------------

        Task<string> Bearer() => token.Get(Session, Renew);

        /// <summary>The renewal behind <see cref="Bearer"/> (one at a time, shared by its waiters: <see cref="Renewal"/>).</summary>
        async Task<string> Renew()
        {
            var session = Session;
            var a = token.Valid(session);
            if (a != null) return a;
            // Never signed in is no refusal: the status keeps saying "not signed in".
            if (session.Length == 0) throw new IOException(T("nintendo.error.signed_out"));
            var r = await Http.PostJson(Route(Accounts + "/api/token"), new Dictionary<string, object>
            {
                ["client_id"] = ClientId, ["session_token"] = session,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer-session-token",
            }).ConfigureAwait(false);
            if (r.Code == 400)
            {
                // The session is revoked or ran out: deleted, and the status says "expired" (not "never signed in"). Only that
                // one: a new login stored meanwhile by the other process stays.
                var now = FreshSecret("session");
                if (now.Length == 0 || now == session)
                {
                    SetSecret("session", null);
                    login.Refuse("");
                }
                throw new AuthExpired(T("nintendo.error.session_expired"));
            }
            var o = Http.RequireOk(r, "Nintendo").Json();
            return token.Take(o.Str("access_token"), o.Long("expires_in", 900), session);
        }

        /// <summary>The play history, newest first. Nintendo tells no presence (the base's null).</summary>
        public override async Task<IReadOnlyList<PlayedTitle>> Recent(int limit = 12)
        {
            var ua = S("userAgent");
            if (ua.Length == 0) ua = UserAgent;
            async Task<Http.Response> HistoryPage() => await Http.Get(Route(History), Http.Headers(("Authorization", "Bearer " + await Bearer().ConfigureAwait(false)),
                ("User-Agent", ua), ("Accept", "application/json"), ("gentry-locale", S("locale", "de-DE")))).ConfigureAwait(false);
            var r = await login.Watch(Session, async () =>
            {
                // An access token revoked before its time: once more with a fresh one; a second 401 is a refusal.
                var first = await HistoryPage().ConfigureAwait(false);
                if (first.Code == 401) { token.Drop(); first = await HistoryPage().ConfigureAwait(false); }
                return Http.RequireOk(first, "Nintendo play history");
            }).ConfigureAwait(false);
            return ParseHistory(r.Json()).Take(limit).ToList();
        }

        public static List<PlayedTitle> ParseHistory(object o) => o.Arr("playHistories").Objects().Select(t =>
        {
            long last = DateTimeOffset.TryParse(t.Str("lastPlayedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToUnixTimeMilliseconds() : 0;
            long minutes = t.Long("totalPlayedMinutes", -1);
            return new PlayedTitle(t.Str("titleId"), t.Str("titleName"), t.StrOrNull("imageUrl"), last > 0 ? (long?)last : null, minutes >= 0 ? (long?)minutes : null);
        }).OrderByDescending(t => t.LastPlayed ?? 0).ToList();
    }
}
