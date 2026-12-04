using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core.Content;
using static Navi.Core.Strings;
using Session = Navi.Core.Api.Setup.SetupSessions.Session;
using Flash = Navi.Core.Api.Setup.SetupSessions.Flash;

namespace Navi.Core.Api.Setup
{
    /// <summary>
    /// The phone page's routes (Android's SetupPage). Every POST/PUT must come from the page itself (its <c>Origin</c>, else
    /// <c>Sec-Fetch-Site</c>), except the guest Wi-Fi forms, which carry a synchronizer token instead (a phone browser or proxy
    /// may drop origin information). A save answers 303 back to its section (<c>/setup?at=&lt;section&gt;#&lt;section&gt;</c>)
    /// with its message kept in the session (<see cref="Flash"/>); the page's script follows that redirect itself and swaps in
    /// only the section. Runs in the background service (the API server's threads).
    /// </summary>
    internal sealed class SetupPage
    {
        const int NameMax = 200;
        /// <summary>A section id in an address (<c>at</c>): plugin ids and the page's anchors.</summary>
        static readonly Regex AnchorPattern = new Regex("^[a-z0-9_-]{1,40}$", RegexOptions.CultureInvariant);

        readonly WebSetup web;
        public readonly SetupSessions Sessions = new SetupSessions();

        public SetupPage(WebSetup web) { this.web = web; }

        public async Task<ApiResponse> Handle(ApiRequest req)
        {
            var path = req.Path.TrimEnd('/');
            // The page's own stylesheet and script: no session (the PIN page uses them too), nothing secret in them.
            if (req.Method == "GET") { var asset = SetupAssets.Serve(path); if (asset != null) return asset; }
            bool guestForm = req.Method == "POST" && (path == WebSetup.GuestSave || path == WebSetup.GuestRemove);
            if (!guestForm && web.CrossSite(req)) return web.CrossSitePage();
            var session = Sessions.Of(req);
            req.Query.TryGetValue("at", out var atRaw);
            var at = Anchor(atRaw);
            if (path == "/setup" && req.Method == "GET")
            {
                req.Query.TryGetValue("pin", out var q);
                if (session == null && q != null) return Login(q, at);
                if (session == null) return SetupHtml.PinPage(null, at);
                // A QR code scanned again: its section is the TV's now; the PIN leaves the address.
                if (q != null) { session.TvAnchor = at; return Redirect(at); }
                return await Page(session, at).ConfigureAwait(false);
            }
            if (path == "/setup" && req.Method == "POST")
            {
                var f = ApiServer.ParseForm(req.Text());
                f.TryGetValue("at", out var formAtRaw);
                var formAt = Anchor(formAtRaw);
                return f.TryGetValue("pin", out var pin) ? Login(pin, formAt) : SetupHtml.PinPage(null, formAt);
            }
            if (session == null)
            {
                if (path == "/setup/now") return ApiResponse.Json(401, new Dictionary<string, object> { ["ok"] = false });
                return SetupHtml.PinPage(T("web.session_expired"));
            }
            if (guestForm) return SaveGuestForm(session, path, ApiServer.ParseForm(req.Text()));
            if (path == "/setup/now" && req.Method == "GET")
                return ApiResponse.Json(200, new Dictionary<string, object> { ["sig"] = await Signature().ConfigureAwait(false) });
            if (path == "/setup/input" && req.Method == "POST") return await SaveInput(session, ApiServer.ParseFormList(req.Text())).ConfigureAwait(false);
            if (path == "/setup/search" && req.Method == "POST")
            {
                ApiServer.ParseForm(req.Text()).TryGetValue("q", out var q);
                q = Regex.Replace(q ?? "", "\\s+", " ").Trim();
                if (q.Length > SetupExtras.SearchMax) q = q.Substring(0, SetupExtras.SearchMax);
                if (q.Length == 0) return Back(session, T("web.search.empty"), false, WebSetup.AnchorSearch);
                bool taken = web.Dictated != null && await web.Dictated(q).ConfigureAwait(false);
                return taken ? Back(session, T("web.search.sent"), true, WebSetup.AnchorSearch) : Back(session, T("web.search.nobody"), false, WebSetup.AnchorSearch);
            }
            if (path == "/setup/note" && req.Method == "POST")
            {
                ApiServer.ParseForm(req.Text()).TryGetValue("note", out var q);
                q = (q ?? "").Trim();
                if (q.Length > SetupExtras.NoteMax) q = q.Substring(0, SetupExtras.NoteMax);
                if (q.Length == 0) return Back(session, T("web.note.empty"), false, WebSetup.AnchorNote);
                // The UI's dictation takes it: the problem sheet waits for words (Suche's field the same way, H1).
                bool taken = web.Dictated != null && await web.Dictated(q).ConfigureAwait(false);
                return taken ? Back(session, T("web.note.sent"), true, WebSetup.AnchorNote) : Back(session, T("web.note.nobody"), false, WebSetup.AnchorNote);
            }
            if (path.StartsWith("/setup/profiles/", StringComparison.Ordinal) && req.Method == "POST")
                return await ProfilesForm(session, path, ApiServer.ParseForm(req.Text())).ConfigureAwait(false);
            if (path == "/setup/home" && req.Method == "POST")
            {
                var err = await SetupSaves.Home(ApiServer.ParseFormList(req.Text())).ConfigureAwait(false);
                if (err == null) web.Saved();
                return Back(session, err ?? T("web.home.saved"), err == null, WebSetup.AnchorHome);
            }
            if (path == "/setup/wake" && req.Method == "POST")
            {
                SetupSaves.Wake(ApiServer.ParseForm(req.Text()));
                web.Saved();
                return Back(session, T("web.wake.saved"), true, WebSetup.AnchorWake);
            }
            if (path == "/setup/music" && req.Method == "PUT")
            {
                // The page shows this error to the person: UI language.
                if (req.Upload == null || new FileInfo(req.Upload).Length < 1024) return JsonError(T("web.music.empty"));
                if (!MusicFile.IsAudio(req.Upload)) return JsonError(T("web.music.not_audio"));
                MusicFile.Save(web.DataDir, req.Upload, req.Header("x-name") ?? "");
                web.Saved();
                return ApiResponse.Json(200, new Dictionary<string, object> { ["ok"] = true });
            }
            if (path == "/setup/music/remove" && req.Method == "POST")
            {
                MusicFile.Remove(web.DataDir);
                web.Saved();
                return Back(session, T("web.music.removed"), true, WebSetup.AnchorMusic);
            }
            if (path == "/setup/weather/remove" && req.Method == "POST")
            {
                Data.WeatherArt.Remove(web.DataDir);
                web.WeatherChanged?.Invoke();
                web.Saved();
                return Back(session, T("web.weather.reset_done"), true, WebSetup.AnchorWeather);
            }
            if (path.StartsWith(WebSetup.WeatherUpload, StringComparison.Ordinal) && req.Method == "PUT")
            {
                // One picture of the section's picker, scaled on the phone (a 960 × 540 JPEG); its id from the file's name.
                var id = path.Substring(WebSetup.WeatherUpload.Length);
                if (!Data.WeatherArt.IsId(id) || req.Upload == null || new FileInfo(req.Upload).Length > Data.WeatherArt.MaxBytes || !Data.WeatherArt.IsPicture(req.Upload)
                    || Data.WeatherArt.SizeProblem(req.Upload) != null)
                    return JsonError(T("common.error"));
                Data.WeatherArt.Save(web.DataDir, id, req.Upload);
                web.WeatherChanged?.Invoke();
                web.Saved();
                return ApiResponse.Json(200, new Dictionary<string, object> { ["ok"] = true });
            }
            return ApiResponse.Empty(404);
        }

        static ApiResponse JsonError(string text) => ApiResponse.Json(400, new Dictionary<string, object> { ["ok"] = false, ["error"] = text });

        async Task<ApiResponse> Page(Session session, string at)
        {
            var step = web.Step();
            var plugins = SetupSections.Views(web.Log).Select(SetupSections.Of).ToList();
            var customize = await SetupExtras.Customize(web.DataDir, session.GuestFormToken).ConfigureAwait(false);
            return SetupHtml.Page(web.Device(), plugins, customize, SetupExtras.Tools(web.NoteWaiting?.Invoke() == true), at.Length > 0 ? at : null, session.TakeFlash(), session.TvAnchor,
                step, SetupHtml.Signature(plugins, step));
        }

        /// <summary>The page's signature without building its sections (the script asks every few seconds).</summary>
        Task<string> Signature()
        {
            var step = web.Step();
            return Task.FromResult(SetupHtml.Signature(SetupSections.Views().Select(SetupSections.Of), step));
        }

        ApiResponse Login(string given, string at)
        {
            switch (SetupSessions.Check(given))
            {
                // Android's words name its own way to the code; Tizen's the TV's (the same menu path today).
                case "not_open": return SetupHtml.PinPage(T("web.not_open"), at);
                case "wrong": return SetupHtml.PinPage(T("web.wrong_pin"), at);
            }
            return Sessions.Start(Location(at), ApiStore.BaseUrl().StartsWith("https", StringComparison.Ordinal), at);
        }

        /// <summary>
        /// A service's fields (<c>v.&lt;key&gt;</c>, in the form's order: an address before its token; empty ones are kept as
        /// they are) or one key and value (<c>key</c>, <c>value</c>; <c>action=1</c> for a button). Only keys the plugin offers
        /// on this page; the page's session may set all of them, secrets and addresses too (the admin's rights, as the TV's own
        /// menus).
        /// </summary>
        async Task<ApiResponse> SaveInput(Session session, List<(string key, string value)> form)
        {
            var f = new Dictionary<string, string>();
            foreach (var (k, v) in form) f[k] = v;
            f.TryGetValue("plugin", out var pid);
            var p = PluginRegistry.Get(pid ?? "");
            if (p == null) return Back(session, T("web.unknown_service"), false, "");
            var fields = form.Where(x => x.key.StartsWith("v.", StringComparison.Ordinal)).Select(x => (key: x.key.Substring(2), value: x.value)).ToList();
            f.TryGetValue("key", out var oneKey);
            f.TryGetValue("value", out var oneValue);
            var pairs = fields.Count > 0 ? fields.Where(x => !string.IsNullOrWhiteSpace(x.value)).ToList()
                : new List<(string key, string value)> { (oneKey ?? "", oneValue ?? "") };
            var (offered, guarded) = PluginRegistry.SetupKeys(p);
            if (fields.Select(x => x.key).Concat(pairs.Select(x => x.key)).Any(k => Access.SetupInputRefusal(true, p.Id, k, offered, guarded) != null))
                return Back(session, T("web.unknown_service"), false, p.Id);
            if (pairs.Count == 0) return Back(session, T("web.nothing"), false, p.Id);
            bool was = Ready(p);
            string err = null, warn = "";
            foreach (var (key, value) in pairs)
            {
                err = await PluginRegistry.ApplyInput(p, key, value).ConfigureAwait(false);
                if (err != null) break;
                // A token would travel in the clear across the internet: saved, but said.
                if (p.Fields.Any(x => x.Key == key && x.Address) && Access.CleartextOutside(value)) warn = " " + T("web.cleartext_warning");
            }
            web.Saved();
            // A token that connects in the background (a WebSocket's first answer): a moment's wait, so the page can say so.
            if (err == null && !was && pairs.Any(x => p.Fields.Any(fd => fd.Key == x.key && fd.Secret)))
            {
                var until = DateTime.UtcNow.AddMilliseconds(2500);
                while (!Ready(p) && DateTime.UtcNow < until) await Task.Delay(250).ConfigureAwait(false);
            }
            bool connected = err == null && !was && Ready(p);
            var done = f.ContainsKey("action") ? T("web.action_done") : connected ? T("web.connected", p.Name) : T("web.saved");
            return Back(session, (err ?? done) + warn, err == null, p.Id, connected);
        }

        async Task<ApiResponse> ProfilesForm(Session session, string path, Dictionary<string, string> f)
        {
            const string at = WebSetup.AnchorProfiles;
            var lib = MediaRepo.Library();
            if (lib == null) return Back(session, T("web.unknown_service"), false, at);
            if (path == "/setup/profiles/add")
            {
                f.TryGetValue("name", out var name);
                name = Cap((name ?? "").Trim());
                if (name.Length == 0) return Back(session, T("web.profiles.no_name"), false, at);
                f.TryGetValue("password", out var password);
                string err;
                try { err = await lib.SignIn(name, Cap(password ?? "")).ConfigureAwait(false); }
                catch (Exception e) { err = e.GetBaseException().Message; }
                web.Saved();
                if (err == null) await Profiles.Read().ConfigureAwait(false);
                return Back(session, err ?? T("web.profiles.added", name), err == null, at);
            }
            f.TryGetValue("account", out var id);
            if (!await Signed(lib, id).ConfigureAwait(false)) return Back(session, T("web.unknown_service"), false, at);
            string msg;
            switch (path)
            {
                case "/setup/profiles/pin":
                {
                    f.TryGetValue("pin", out var pin);
                    pin = (pin ?? "").Trim();
                    if (pin.Length > 0 && !Profiles.Pin.IsMatch(pin)) return Back(session, T("web.profiles.pin_format"), false, at);
                    Profiles.SetPin(id, pin);
                    await Profiles.Read().ConfigureAwait(false);
                    msg = T(pin.Length == 0 ? "web.profiles.pin_removed" : "web.profiles.pin_set");
                    break;
                }
                case "/setup/profiles/name":
                {
                    // The profile's name in Navi (Android d7b94b3); empty: from the user name again.
                    f.TryGetValue("name", out var name);
                    name = Regex.Replace(name ?? "", "\\s+", " ").Trim();
                    if (name.Length > Profiles.NameMax || name.Any(char.IsControl)) return Back(session, T("web.profiles.name_format", Profiles.NameMax), false, at);
                    Profiles.Rename(id, name);
                    msg = T(name.Length == 0 ? "web.profiles.name_reset" : "web.profiles.name_saved");
                    break;
                }
                case "/setup/profiles/remove":
                {
                    // The UI follows when the active one goes (another becomes active: MediaRepo.FollowAccount).
                    await lib.SignOutAccount(id).ConfigureAwait(false);
                    Profiles.SetPin(id, null);
                    var cfg = PluginRegistry.Config;
                    if (cfg != null && cfg.ProfilesGuest == id) cfg.ProfilesGuest = "";
                    await Profiles.Read().ConfigureAwait(false);
                    msg = T("web.profiles.removed");
                    break;
                }
                default: return ApiResponse.Empty(404);
            }
            web.Saved();
            return Back(session, msg, true, at);
        }

        /// <summary>[id] is one of the accounts signed in on this TV.</summary>
        static async Task<bool> Signed(IMediaLibrary lib, string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            try { return (await lib.Accounts().ConfigureAwait(false)).Any(a => a.Id == id); }
            catch (Exception) { return false; }
        }

        ApiResponse SaveGuestForm(Session session, string path, Dictionary<string, string> form)
        {
            const string at = WebSetup.AnchorGuests;
            form.TryGetValue(WebSetup.GuestFormToken, out var given);
            if (!Same(session.GuestFormToken, given ?? "")) return Back(session, T("web.guests.form_expired"), false, at);
            var cfg = PluginRegistry.Config;
            var secrets = PluginRegistry.SecretStore;
            try
            {
                if (path == WebSetup.GuestRemove)
                {
                    secrets.Set(GuestWifi.Secret, null);
                    cfg.GuestSsid = "";
                    web.Saved();
                    return Back(session, T("web.guests.removed"), true, at);
                }
                form.TryGetValue("ssid", out var ssidRaw);
                form.TryGetValue("password", out var entered);
                form.TryGetValue("open", out var open);
                var ssid = (ssidRaw ?? "").Trim();
                var pw = GuestWifi.PasswordForSave(entered ?? "", open == "1", () => secrets.Get(GuestWifi.Secret));
                switch (GuestWifi.Problem(ssid, pw))
                {
                    case "ssid": return Back(session, T("web.guests.ssid_format", GuestWifi.SsidMax), false, at);
                    case "password": return Back(session, T("web.guests.password_format", GuestWifi.PasswordMin, GuestWifi.PasswordMax), false, at);
                }
                secrets.Set(GuestWifi.Secret, pw);
                cfg.GuestSsid = ssid;
                web.Saved();
                return Back(session, T("web.guests.saved"), true, at);
            }
            catch (IOException) { return Back(session, T("common.error"), false, at); }
        }

        /// <summary>Compares in constant time (Android's MessageDigest.isEqual).</summary>
        static bool Same(string a, string b)
        {
            var x = System.Text.Encoding.UTF8.GetBytes(a ?? "");
            var y = System.Text.Encoding.UTF8.GetBytes(b ?? "");
            int diff = x.Length ^ y.Length;
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++) diff |= x[i] ^ y[i];
            return diff == 0 && x.Length > 0;
        }

        static bool Ready(IPlugin p)
        {
            try { return p.Status().Ready; } catch { return false; }
        }

        /// <summary>At most <see cref="NameMax"/> characters (an account's name, a password).</summary>
        static string Cap(string s) => s.Length > NameMax ? s.Substring(0, NameMax) : s;

        /// <summary>Back to the page at section [at], which shows [msg] once (<see cref="Flash"/>, kept in the session, never in the address).</summary>
        static ApiResponse Back(Session session, string msg, bool ok, string at, bool connected = false)
        {
            session.Flash = new Flash(msg, ok, at, connected);
            return Redirect(at);
        }

        static ApiResponse Redirect(string at) => ApiResponse.Redirect(Location(at));

        static string Location(string at) => at.Length == 0 ? "/setup" : "/setup?at=" + at + "#" + at;

        /// <summary>[s] when it is a section id, else "" (it goes into a Location header and the page).</summary>
        public static string Anchor(string s)
        {
            var t = s?.Trim();
            return t != null && AnchorPattern.IsMatch(t) ? t : "";
        }
    }
}
