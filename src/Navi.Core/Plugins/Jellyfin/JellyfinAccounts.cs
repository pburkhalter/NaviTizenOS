using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Jellyfin
{
    // The profiles (owner 2026-11-29, I1; Android's JellyfinPlugin.kt): one login per account, switching, signing out, the
    // server's public accounts, „Profil hinzufügen“ with Quick Connect on the TV (2026-12-05), Seerr's login approval.
    public sealed partial class JellyfinPlugin
    {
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

        /// <summary>
        /// [user]'s login kept beside the others; the first one is the active one too, and the active account signed in
        /// again keeps its new login (a known account is renewed, never added twice; Android 46dd7b4).
        /// </summary>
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
            if (UserId.Length == 0 || Token.Length == 0 || UserId == uid) Activate(uid, tok);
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

        public override bool AddsAccounts => true;

        /// <summary>
        /// „Profil hinzufügen“ on the TV (owner 2026-12-05, Android 46dd7b4): Quick Connect's code, approved in a Jellyfin app
        /// signed in with the account that is to come; <see cref="AccountLogin.Poll"/> keeps that login beside the others and
        /// leaves the active one.
        /// </summary>
        public override async Task<AccountLogin> BeginAccountLogin()
        {
            var (code, secret) = await Initiate().ConfigureAwait(false);
            return new QuickConnectLogin(this, code, secret);
        }

        sealed class QuickConnectLogin : AccountLogin
        {
            readonly JellyfinPlugin p;
            readonly string code, secret;

            public QuickConnectLogin(JellyfinPlugin p, string code, string secret) { this.p = p; this.code = code; this.secret = secret; }

            public override string Code => code;
            public override string Hint => T("jellyfin.profiles.add_hint");

            public override async Task<LibraryAccount> Poll()
            {
                var got = await p.Connected(secret).ConfigureAwait(false);
                if (got == null) return null;
                var (user, _) = got.Value;
                var uid = user.Str("Id");
                var name = user.Str("Name");
                return new LibraryAccount(uid, name.Length > 0 ? name : "?", p.Avatar(uid, user.StrOrNull("PrimaryImageTag")));
            }
        }

        static readonly Regex LoginCode =new Regex("^[A-Za-z0-9]{4,16}$", RegexOptions.CultureInvariant);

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
    }
}
