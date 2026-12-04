using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core.Content;
using static Navi.Core.Strings;

namespace Navi.Core.Api
{
    /// <summary>
    /// The phone setup page (&lt;base&gt;/setup), a port of the Android app's WebSetup: every plugin's steps
    /// (<see cref="PhoneStep"/>: explanations, buttons that open the provider's pages, values with a copy button,
    /// fields), Zuhause's weather on Start, scenes and favourites (↑ ↓), the Home device that wakes a source, an own music file and
    /// own weather pictures for Start's Zuhause card. The TV shows a QR code with a PIN (<see cref="Flow"/>: Einstellungen → Allgemein → „Am Handy einrichten“, the
    /// wizard's phone step; <see cref="ApiStore.OpenSetup"/>); the first visit with the right PIN starts a 30-minute
    /// session (cookie, HttpOnly, path /setup), so logins that leave the page and come back need no PIN again; five wrong
    /// PINs close it. Secrets are written, never shown. Texts in the TV's UI language (the same bundles as the TV).
    /// </summary>
    public sealed partial class WebSetup
    {
        const string Cookie = "navi_setup";
        /// <summary>Sections of the page besides the plugins (their ids are the plugin ids).</summary>
        public const string AnchorHome = "home", AnchorWake = "wake", AnchorMusic = "music", AnchorWeather = "weather";
        /// <summary>The search's dictation field (H1: Suche's „Sprechen“ without speech recognition on the TV).</summary>
        public const string AnchorSearch = "search";
        /// <summary>Profiles (I1): accounts added, PINs, signing out.</summary>
        public const string AnchorProfiles = "profiles";
        /// <summary>A reported problem's note (H2, s4): the phone's keyboard writes it, the TV's sheet takes it.</summary>
        public const string AnchorNote = "note";
        const int SearchMax = 100, NameMax = 200, NoteMax = 2000;
        /// <summary>A weather picture from the page: <c>PUT</c> this + its id (an upload route, <see cref="ApiServer.UploadPrefixes"/>).</summary>
        public const string WeatherUpload = "/setup/weather/";
        readonly ConcurrentDictionary<string, long> sessions = new ConcurrentDictionary<string, long>();
        readonly string language;
        /// <summary>The package's data folder (the own music file lives there, next to the config).</summary>
        readonly string dataDir;
        /// <summary>Counts the saves of this process (diagnostics; the TV's page reads <see cref="ApiStore.SetupSaves"/>).</summary>
        public int Saves;
        /// <summary>An own weather picture was stored or removed: the UI reads them again (set by the router: MessagePort).</summary>
        public Action WeatherChanged;
        /// <summary>The page's search field sent words (H1): true when Suche on the TV took them (set by the router: MessagePort).</summary>
        public Func<string, Task<bool>> Dictated;
        /// <summary>
        /// The TV's problem sheet waits for a note (H2, s4; Tizen: the TV shows the note's phone page, <c>phone:note</c> in
        /// ui.json; Android asks its PhoneDictation): only then the page offers the note's field.
        /// </summary>
        public Func<bool> NoteWaiting;

        public WebSetup(string language, string dataDir)
        {
            this.language = language ?? "en";
            this.dataDir = dataDir;
        }

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // ---- the TV side ------------------------------------------------------------------------------------------------

        /// <summary>
        /// The TV side (Android's flow): a QR code to the page (PIN filled in, scrolled to [anchor]); it stays open and
        /// reports what is still missing, and "Gespeichert" after every save on the phone (the service's page counts them in
        /// the shared secrets, <see cref="ApiStore.SetupSaves"/>). [notice]: Tizen's line instead of what is open while the
        /// page cannot be reached (the background service is not up), null when it can; asked every two seconds.
        /// </summary>
        public static SetupFlow Flow(string anchor = "", Func<string> notice = null) => async ui =>
        {
            string url = null;
            string shown = notice?.Invoke();
            void Report(string prefix)
            {
                // The page cannot be reached: only the notice (and the TV's „Nochmals“), no PIN and no link to scan — and no
                // „PIN“ above it either: „Keine Verbindung“, as the pages' status views say it.
                if (shown != null) { ui.Show(T("error.hero"), null, shown); return; }
                url = url ?? ApiStore.SetupUrl(anchor);
                var todo = PluginRegistry.All.Where(p =>
                {
                    try { return p.PhoneSteps().Count > 0 && !p.Status().Ready; } catch { return false; }
                }).Select(p => p.Name).ToList();
                ui.Show(prefix, ApiStore.SetupPin(), todo.Count == 0 ? T("web.tv.all_done") : T("web.tv.open", string.Join(", ", todo)));
                ui.Link(url, T("web.tv.scan"));
            }
            // The panel's title names the code it shows (Android's web.tv.pin: the page's own title stood there twice).
            Report(T("web.tv.pin"));
            long seen = ApiStore.SetupSaves();
            for (int tick = 1; !ui.Cancelled; tick++)
            {
                await Task.Delay(500).ConfigureAwait(false);
                if (ui.Cancelled) return;
                long saves = ApiStore.SetupSaves();
                var now = notice != null && tick % 4 == 0 ? notice() : shown;
                if (saves != seen) { seen = saves; shown = now; Report(T("web.tv.saved")); }
                else if (now != shown) { shown = now; Report(T("web.tv.pin")); }
            }
        };

        /// <summary>
        /// The TV side of Suche's dictation (H1, Android's searchFlow): the QR code to the page's search field (PIN filled in);
        /// Suche takes the words when they come. [notice] as in <see cref="Flow"/>.
        /// </summary>
        public static SetupFlow SearchFlow(Func<string> notice = null) => async ui =>
        {
            string shown = null;
            for (int tick = 0; !ui.Cancelled; tick++)
            {
                var now = notice != null && tick % 4 == 0 ? notice() : shown;
                if (tick == 0 || now != shown)
                {
                    shown = now;
                    if (shown != null) ui.Show(T("error.hero"), null, shown);
                    else
                    {
                        // The address first: it opens the PIN the panel shows.
                        var url = ApiStore.SetupUrl(AnchorSearch);
                        ui.Show(T("web.tv.pin"), ApiStore.SetupPin(), T("web.tv.search"));
                        ui.Link(url, T("web.tv.scan_search"));
                    }
                }
                await Task.Delay(500).ConfigureAwait(false);
            }
        };

        /// <summary>
        /// The TV side of a problem's note (H2, s4; Android's noteFlow): the QR code to the page's note field (PIN filled in);
        /// the sheet takes the words when they come. [notice] as in <see cref="Flow"/>.
        /// </summary>
        public static SetupFlow NoteFlow(Func<string> notice = null) => async ui =>
        {
            string shown = null;
            for (int tick = 0; !ui.Cancelled; tick++)
            {
                var now = notice != null && tick % 4 == 0 ? notice() : shown;
                if (tick == 0 || now != shown)
                {
                    shown = now;
                    if (shown != null) ui.Show(T("error.hero"), null, shown);
                    else
                    {
                        var url = ApiStore.SetupUrl(AnchorNote);
                        ui.Show(T("web.tv.pin"), ApiStore.SetupPin(), T("web.tv.note"));
                        ui.Link(url, T("web.tv.scan_note"));
                    }
                }
                await Task.Delay(500).ConfigureAwait(false);
            }
        };

        // ---- HTTP -------------------------------------------------------------------------------------------------------

        /// <summary>The request carries a valid page session (checked before an upload's body is read).</summary>
        public bool HasSession(ApiRequest req) => SessionOf(req) != null;

        /// <summary>
        /// A form or upload from another site's page (CSRF, security review 2026-11-28: the session cookie's SameSite=Lax
        /// alone lets every site of the same domain post): Android's rule, <see cref="Access.CrossSite"/>.
        /// </summary>
        public bool CrossSite(ApiRequest req) => Access.CrossSite(req.Method, req.Header("origin"), req.Header("sec-fetch-site"), req.Header("host"));

        /// <summary>The answer to a request <see cref="CrossSite"/> refuses: a page that says so (Android's page403, 403).</summary>
        public ApiResponse CrossSitePage() =>
            Shell("<h1>" + Esc(T("web.title")) + "</h1><p class=\"msg\">" + Esc(T("web.cross_site")) + "</p>", 403);

        public async Task<ApiResponse> Handle(ApiRequest req)
        {
            var path = req.Path.TrimEnd('/');
            // The guests' Wi-Fi form carries a synchronizer token (a phone's browser or proxy may leave out or rewrite the origin).
            bool guestForm = GuestForm(req, path);
            if (!guestForm && CrossSite(req)) return CrossSitePage();
            var session = SessionOf(req);
            if (path == "/setup" && req.Method == "GET")
            {
                if (session == null && req.Query.TryGetValue("pin", out var q)) return Login(q);
                req.Query.TryGetValue("msg", out var msg);
                req.Query.TryGetValue("at", out var at);
                return session != null ? await Page(new Note(msg, req.Query.TryGetValue("ok", out var ok) && ok == "1", at), session).ConfigureAwait(false) : PinPage(null);
            }
            if (path == "/setup" && req.Method == "POST")
            {
                var f = ApiServer.ParseForm(req.Text());
                return f.TryGetValue("pin", out var pin) ? Login(pin) : PinPage(null);
            }
            if (session == null) return PinPage(T("web.session_expired"));
            if (guestForm) return SaveGuestForm(session, path, ApiServer.ParseForm(req.Text()));
            if (path == "/setup/input" && req.Method == "POST")
            {
                var f = ApiServer.ParseForm(req.Text());
                f.TryGetValue("plugin", out var pid);
                var p = PluginRegistry.Get(pid ?? "");
                if (p == null) return Back(T("web.unknown_service"), false, "");
                f.TryGetValue("key", out var key);
                f.TryGetValue("value", out var value);
                key = key ?? "";
                value = value ?? "";
                // Only keys the plugin offers on this page (fields, inputs, actions); the page's session may set all of them.
                var (offered, guarded) = PluginRegistry.SetupKeys(p);
                if (Access.SetupInputRefusal(true, p.Id, key, offered, guarded) != null) return Back(T("web.unknown_service"), false, p.Id);
                bool was = Ready(p);
                var err = await PluginRegistry.ApplyInput(p, key, value).ConfigureAwait(false);
                Saved();
                // A save that connected the service (a pasted login, a token) says so; the section shows the account.
                var done = f.ContainsKey("action") ? T("web.action_done") : !was && Ready(p) ? T("web.connected", p.Name) : T("web.saved");
                // A token would travel in the clear across the internet: saved, but said (Android's).
                var warn = err == null && p.Fields.Any(x => x.Key == key && x.Address) && Access.CleartextOutside(value) ? " " + T("web.cleartext_warning") : "";
                return Back((err ?? done) + warn, err == null, p.Id);
            }
            if (path == "/setup/search" && req.Method == "POST")
            {
                ApiServer.ParseForm(req.Text()).TryGetValue("q", out var q);
                q = Regex.Replace(q ?? "", "\\s+", " ").Trim();
                if (q.Length > SearchMax) q = q.Substring(0, SearchMax);
                if (q.Length == 0) return Back(T("web.search.empty"), false, AnchorSearch);
                bool taken = Dictated != null && await Dictated(q).ConfigureAwait(false);
                return taken ? Back(T("web.search.sent"), true, AnchorSearch) : Back(T("web.search.nobody"), false, AnchorSearch);
            }
            if (path == "/setup/note" && req.Method == "POST")
            {
                ApiServer.ParseForm(req.Text()).TryGetValue("note", out var q);
                q = (q ?? "").Trim();
                if (q.Length > NoteMax) q = q.Substring(0, NoteMax);
                if (q.Length == 0) return Back(T("web.note.empty"), false, AnchorNote);
                // The UI's dictation takes it: the problem sheet waits for words (Suche's field the same way, H1).
                bool taken = Dictated != null && await Dictated(q).ConfigureAwait(false);
                return taken ? Back(T("web.note.sent"), true, AnchorNote) : Back(T("web.note.nobody"), false, AnchorNote);
            }
            if (path == "/setup/profiles/add" && req.Method == "POST")
            {
                var f = ApiServer.ParseForm(req.Text());
                var lib = MediaRepo.Library();
                if (lib == null) return Back(T("web.unknown_service"), false, AnchorProfiles);
                f.TryGetValue("name", out var name);
                name = Cap((name ?? "").Trim());
                if (name.Length == 0) return Back(T("web.profiles.no_name"), false, AnchorProfiles);
                f.TryGetValue("password", out var password);
                string err;
                try { err = await lib.SignIn(name, Cap(password ?? "")).ConfigureAwait(false); }
                catch (Exception e) { err = e.GetBaseException().Message; }
                Saved();
                if (err == null) await Profiles.Read().ConfigureAwait(false);
                return Back(err ?? T("web.profiles.added", name), err == null, AnchorProfiles);
            }
            if (path == "/setup/profiles/pin" && req.Method == "POST")
            {
                var f = ApiServer.ParseForm(req.Text());
                f.TryGetValue("account", out var id);
                if (!await Signed(id).ConfigureAwait(false)) return Back(T("web.unknown_service"), false, AnchorProfiles);
                f.TryGetValue("pin", out var pin);
                pin = (pin ?? "").Trim();
                if (pin.Length > 0 && !Profiles.Pin.IsMatch(pin)) return Back(T("web.profiles.pin_format"), false, AnchorProfiles);
                Profiles.SetPin(id, pin);
                await Profiles.Read().ConfigureAwait(false);
                Saved();
                return Back(T(pin.Length == 0 ? "web.profiles.pin_removed" : "web.profiles.pin_set"), true, AnchorProfiles);
            }
            if (path == "/setup/profiles/name" && req.Method == "POST")
            {
                // The profile's name in Navi (Android d7b94b3); empty: from the user name again.
                var f = ApiServer.ParseForm(req.Text());
                f.TryGetValue("account", out var id);
                if (!await Signed(id).ConfigureAwait(false)) return Back(T("web.unknown_service"), false, AnchorProfiles);
                f.TryGetValue("name", out var name);
                name = Regex.Replace(name ?? "", "\\s+", " ").Trim();
                if (name.Length > Profiles.NameMax || name.Any(char.IsControl)) return Back(T("web.profiles.name_format", Profiles.NameMax), false, AnchorProfiles);
                Profiles.Rename(id, name);
                Saved();
                return Back(T(name.Length == 0 ? "web.profiles.name_reset" : "web.profiles.name_saved"), true, AnchorProfiles);
            }
            if (path == "/setup/profiles/remove" && req.Method == "POST")
            {
                ApiServer.ParseForm(req.Text()).TryGetValue("account", out var id);
                if (!await Signed(id).ConfigureAwait(false)) return Back(T("web.unknown_service"), false, AnchorProfiles);
                // The UI follows when the active one goes (another becomes active: MediaRepo.FollowAccount).
                await MediaRepo.Library().SignOutAccount(id).ConfigureAwait(false);
                Profiles.SetPin(id, null);
                var cfg = PluginRegistry.Config;
                if (cfg != null && cfg.ProfilesGuest == id) cfg.ProfilesGuest = "";
                await Profiles.Read().ConfigureAwait(false);
                Saved();
                return Back(T("web.profiles.removed"), true, AnchorProfiles);
            }
            if (path == "/setup/home" && req.Method == "POST")
            {
                var err = await SaveHome(ApiServer.ParseFormList(req.Text())).ConfigureAwait(false);
                if (err == null) Saved();
                return Back(err ?? T("web.home.saved"), err == null, AnchorHome);
            }
            if (path == "/setup/wake" && req.Method == "POST")
            {
                SaveWake(ApiServer.ParseForm(req.Text()));
                Saved();
                return Back(T("web.wake.saved"), true, AnchorWake);
            }
            if (path == "/setup/music" && req.Method == "PUT")
            {
                // The page shows this error to the person: UI language.
                if (req.Upload == null || new FileInfo(req.Upload).Length < 1024)
                    return ApiResponse.Json(400, new Dictionary<string, object> { ["ok"] = false, ["error"] = T("web.music.empty") });
                if (!MusicFile.IsAudio(req.Upload))
                    return ApiResponse.Json(400, new Dictionary<string, object> { ["ok"] = false, ["error"] = T("web.music.not_audio") });
                MusicFile.Save(dataDir, req.Upload, req.Header("x-name") ?? "");
                Saved();
                return ApiResponse.Json(200, new Dictionary<string, object> { ["ok"] = true });
            }
            if (path == "/setup/music/remove" && req.Method == "POST")
            {
                MusicFile.Remove(dataDir);
                Saved();
                return Back(T("web.music.removed"), true, AnchorMusic);
            }
            if (path.StartsWith(WeatherUpload, StringComparison.Ordinal) && req.Method == "PUT")
            {
                // One picture of the section's picker, scaled on the phone (a 960 × 540 JPEG); its id from the file's name.
                var id = path.Substring(WeatherUpload.Length);
                if (!Data.WeatherArt.IsId(id) || req.Upload == null || new FileInfo(req.Upload).Length > Data.WeatherArt.MaxBytes || !Data.WeatherArt.IsPicture(req.Upload)
                    || Data.WeatherArt.SizeProblem(req.Upload) != null)
                    return ApiResponse.Json(400, new Dictionary<string, object> { ["ok"] = false, ["error"] = T("common.error") });
                Data.WeatherArt.Save(dataDir, id, req.Upload);
                WeatherChanged?.Invoke();
                Saved();
                return ApiResponse.Json(200, new Dictionary<string, object> { ["ok"] = true });
            }
            if (path == "/setup/weather/remove" && req.Method == "POST")
            {
                Data.WeatherArt.Remove(dataDir);
                WeatherChanged?.Invoke();
                Saved();
                return Back(T("web.weather.reset_done"), true, AnchorWeather);
            }
            return ApiResponse.Empty(404);
        }

        /// <summary>At most <see cref="NameMax"/> characters (an account's name, a password).</summary>
        static string Cap(string s) => s.Length > NameMax ? s.Substring(0, NameMax) : s;

        /// <summary>[id] is one of the accounts signed in on this TV.</summary>
        static async Task<bool> Signed(string id)
        {
            var lib = MediaRepo.Library();
            if (lib == null || string.IsNullOrEmpty(id)) return false;
            try { return (await lib.Accounts().ConfigureAwait(false)).Any(a => a.Id == id); }
            catch (Exception) { return false; }
        }

        static bool Ready(IPlugin p)
        {
            try { return p.Status().Ready; } catch { return false; }
        }

        /// <summary>A save on the page: the TV's page says "Gespeichert" (it runs in the other process).</summary>
        void Saved()
        {
            Saves++;
            try { ApiStore.NoteSetupSave(); } catch (IOException) { }
        }

        ApiResponse Login(string given)
        {
            switch (ApiStore.CheckSetupPin(given))
            {
                case ApiStore.PinResult.NotOpen: return PinPage(T("web.not_open_tv"));
                case ApiStore.PinResult.Wrong: return PinPage(T("web.wrong_pin"));
            }
            foreach (var kv in sessions) if (kv.Value < Now) sessions.TryRemove(kv.Key, out _);
            var id = ApiStore.RandomToken(24);
            sessions[id] = Now + ApiStore.SetupTtlMs;
            bool secure = ApiStore.BaseUrl().StartsWith("https");
            return ApiResponse.Redirect("/setup", Cookie + "=" + id + "; Path=/setup; Max-Age=" + ApiStore.SetupTtlMs / 1000 + "; HttpOnly; SameSite=Lax" + (secure ? "; Secure" : ""));
        }

        string SessionOf(ApiRequest req)
        {
            var c = req.Header("cookie");
            if (c == null) return null;
            foreach (var part in c.Split(';'))
            {
                var p = part.Trim();
                if (!p.StartsWith(Cookie + "=")) continue;
                var id = p.Substring(Cookie.Length + 1);
                if (sessions.TryGetValue(id, out var until) && until > Now) return id;
            }
            return null;
        }

        /// <summary>Back to the page with [msg], scrolled to the section [anchor], which shows the message (<see cref="Note"/>).</summary>
        static ApiResponse Back(string msg, bool ok, string anchor) =>
            ApiResponse.Redirect("/setup?msg=" + Uri.EscapeDataString(msg ?? "") + "&ok=" + (ok ? "1" : "0") +
                (anchor.Length > 0 ? "&at=" + Uri.EscapeDataString(anchor) + "#" + anchor : ""));

        /// <summary>
        /// The message of the last save. It stands in the section it came from (the page opens scrolled there: a message on
        /// top would be out of sight), else on top.
        /// </summary>
        sealed class Note
        {
            readonly string html, at;
            bool placed;

            public Note(string message, bool ok, string at)
            {
                html = message == null ? null : "<p class=\"msg" + (ok ? " ok" : "") + "\">" + Esc(message) + "</p>";
                this.at = at ?? "";
            }

            /// <summary>After a section's heading: the message when it came from [section].</summary>
            public void Put(StringBuilder sb, string section)
            {
                if (html == null || placed || section != at) return;
                sb.Append(html);
                placed = true;
            }

            /// <summary>The page is built: a message no section took goes on top (at [top]).</summary>
            public void Rest(StringBuilder sb, int top)
            {
                if (html != null && !placed) sb.Insert(top, html);
            }
        }

        // ---- pages --------------------------------------------------------------------------------------------------

        const string Style = ":root{color-scheme:dark}body{margin:0;font:16px/1.45 system-ui,-apple-system,sans-serif;background:#0e1330;color:#eef2ff}" +
            "main{max-width:560px;margin:0 auto;padding:18px 16px 48px}h1{font-size:24px;margin:6px 0 2px}h2{font-size:19px;margin:0;display:flex;justify-content:space-between;align-items:center;gap:8px}" +
            "p{color:#c6cee4;margin:8px 0}section{border:1px solid #2c3566;border-radius:16px;margin:16px 0;padding:14px}" +
            ".badge{font-size:13px;font-weight:600;padding:3px 10px;border-radius:99px;background:#3a3420;color:#ffd98a;white-space:nowrap}.badge.ok{background:#1f3a2a;color:#9fe0b5}" +
            "a.btn,button{display:block;width:100%;box-sizing:border-box;padding:13px;border:0;border-radius:12px;background:#cfe2ff;color:#0e1330;font-size:16px;font-weight:600;text-align:center;text-decoration:none;margin:8px 0}" +
            "button.small{display:inline-block;width:auto;padding:8px 14px;margin:0 0 0 8px;font-size:14px}" +
            "label{display:block;margin:10px 0 4px;font-weight:500}input[type=text],input[type=password],input:not([type]),select{width:100%;box-sizing:border-box;padding:12px;border-radius:10px;border:1px solid #3a4580;background:#151b40;color:#fff;font-size:16px}" +
            "small{color:#9aa5c8;display:block;margin-top:4px}.copy{display:flex;align-items:center;background:#151b40;border-radius:10px;padding:8px 8px 8px 12px;margin:8px 0}" +
            ".copy code{flex:1;word-break:break-all;font-size:14px}.done{color:#9fe0b5;font-weight:600}.msg{padding:12px;border-radius:10px;background:#3a1f2a}.msg.ok{background:#1f3a2a}" +
            ".check{display:flex;align-items:center;gap:10px;padding:6px 0}.check input{width:22px;height:22px}.muted{color:#9aa5c8}" +
            ".check .check{flex:1;padding:0;margin:0}.field{display:flex;align-items:center;gap:8px}.field input{flex:1;min-width:0}.field button.small{margin:0}";

        public static string Esc(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

        ApiResponse Shell(string body, int status = 200)
        {
            var r = ApiResponse.Html(status, "<!doctype html><html lang=\"" + Esc(language) + "\"><head><meta charset=\"utf-8\">" +
                "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>" + Esc(T("web.title")) + "</title><style>" + Style +
                "</style></head><body><main>" + body + "</main></body></html>");
            // No framing, no foreign scripts; the page's own small script and styles are inline, its uploads go to itself, and
            // a chosen weather picture is read from its blob: address to be scaled in a canvas.
            r.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src blob:; connect-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
            r.Headers["X-Frame-Options"] = "DENY";
            return r;
        }

        ApiResponse PinPage(string message) => Shell(
            "<h1>" + Esc(T("web.title")) + "</h1><p>" + Esc(T("web.pin.intro_tv")) + "</p>" +
            (message != null ? "<p class=\"msg\">" + Esc(message) + "</p>" : "") +
            "<form method=\"post\" action=\"/setup\"><label for=\"pin\">" + Esc(T("web.pin.label")) + "</label>" +
            "<input id=\"pin\" name=\"pin\" inputmode=\"numeric\" autocomplete=\"one-time-code\" required><button>" + Esc(T("common.next")) + "</button></form>");

        async Task<ApiResponse> Page(Note note, string session)
        {
            var sb = new StringBuilder("<h1>" + Esc(T("web.title")) + "</h1><p>" + Esc(T("web.intro")) + "</p>");
            int top = sb.Length, n = 0;
            foreach (var p in PluginRegistry.All)
            {
                IReadOnlyList<PhoneStep> steps;
                try { steps = p.PhoneSteps(); } catch { continue; }
                if (steps.Count == 0) continue;
                var st = p.Status();
                sb.Append("<section id=\"").Append(Esc(p.Id)).Append("\"><h2>").Append(Esc(p.Name))
                    .Append("<span class=\"badge").Append(st.Ready ? " ok" : "").Append("\">").Append(Esc(st.Ready ? T("common.ready") : st.Text)).Append("</span></h2>");
                note.Put(sb, p.Id);
                foreach (var s in steps)
                {
                    switch (s)
                    {
                        case PhoneStep.Text t: sb.Append("<p>").Append(Esc(t.Value)).Append("</p>"); break;
                        case PhoneStep.Link l:
                            if (!(l.Url.StartsWith("https://") || l.Url.StartsWith("http://"))) break;
                            sb.Append("<a class=\"btn\" target=\"_blank\" rel=\"noopener noreferrer\" href=\"").Append(Esc(l.Url)).Append("\">").Append(Esc(l.Label)).Append("</a>");
                            break;
                        case PhoneStep.Copy c:
                        {
                            var id = "c" + n++;
                            sb.Append("<label>").Append(Esc(c.Label)).Append("</label><div class=\"copy\"><code id=\"").Append(id).Append("\">")
                                .Append(Esc(c.Value)).Append("</code><button type=\"button\" class=\"small\" data-copy=\"").Append(id).Append("\">").Append(Esc(T("web.copy"))).Append("</button></div>");
                            break;
                        }
                        case PhoneStep.Input i:
                        {
                            // Beside the field „Einfügen“ (the clipboard where the browser lets the page read it, else the
                            // field focused with a hint to paste by hand): client ids, tokens and addresses are copied.
                            var cur = i.Secret ? "" : Convert.ToString(PluginRegistry.Config.PluginSetting(p.Id, i.Key) ?? "", System.Globalization.CultureInfo.InvariantCulture);
                            var id = "f" + n++;
                            sb.Append("<form method=\"post\" action=\"/setup/input\"><input type=\"hidden\" name=\"plugin\" value=\"").Append(Esc(p.Id))
                                .Append("\"><input type=\"hidden\" name=\"key\" value=\"").Append(Esc(i.Key)).Append("\"><label for=\"").Append(id).Append("\">").Append(Esc(i.Label)).Append("</label>")
                                .Append("<div class=\"field\"><input id=\"").Append(id).Append("\" name=\"value\" autocomplete=\"off\" autocapitalize=\"none\" spellcheck=\"false\" ")
                                .Append(i.Secret ? "type=\"password\"" : "type=\"text\" value=\"" + Esc(cur) + "\"").Append(" required>")
                                .Append("<button type=\"button\" class=\"small\" data-paste=\"").Append(id).Append("\">").Append(Esc(T("web.paste"))).Append("</button></div>")
                                .Append("<small id=\"").Append(id).Append("p\" hidden></small>");
                            if (i.Hint.Length > 0) sb.Append("<small>").Append(Esc(i.Hint)).Append("</small>");
                            sb.Append("<button>").Append(Esc(i.Button.Length > 0 ? i.Button : T("web.save"))).Append("</button></form>");
                            break;
                        }
                        case PhoneStep.Done d: sb.Append("<p class=\"done\">✓ ").Append(Esc(d.Value)).Append("</p>"); break;
                        case PhoneStep.Action a:
                            sb.Append("<form method=\"post\" action=\"/setup/input\"><input type=\"hidden\" name=\"plugin\" value=\"").Append(Esc(p.Id))
                                .Append("\"><input type=\"hidden\" name=\"key\" value=\"").Append(Esc(a.Key)).Append("\"><input type=\"hidden\" name=\"value\" value=\"1\">")
                                .Append("<input type=\"hidden\" name=\"action\" value=\"1\"><button>").Append(Esc(a.Label)).Append("</button></form>");
                            break;
                    }
                }
                sb.Append("</section>");
            }
            var home = await HomeSection(sb, note).ConfigureAwait(false);
            if (home != null) WakeSection(sb, note, home.Value.all, home.Value.offered);
            WeatherSection(sb, note);
            MusicSection(sb, note);
            GuestsSection(sb, note, session);
            await ProfilesSection(sb, note).ConfigureAwait(false);
            // Suche's field (H1): the phone's keyboard types or dictates, the TV searches.
            sb.Append("<section id=\"").Append(AnchorSearch).Append("\"><h2>").Append(Esc(T("web.search.title"))).Append("</h2>");
            note.Put(sb, AnchorSearch);
            sb.Append("<p>").Append(Esc(T("web.search.intro"))).Append("</p><form method=\"post\" action=\"/setup/search\">")
                .Append("<input name=\"q\" type=\"search\" enterkeyhint=\"search\" autocomplete=\"off\" maxlength=\"").Append(SearchMax)
                .Append("\" required><button>").Append(Esc(T("web.search.send"))).Append("</button></form></section>");
            // A reported problem's note (H2, s4): only while the TV's sheet waits for it.
            if (NoteWaiting?.Invoke() == true)
            {
                sb.Append("<section id=\"").Append(AnchorNote).Append("\"><h2>").Append(Esc(T("web.note.title"))).Append("</h2>");
                note.Put(sb, AnchorNote);
                sb.Append("<p>").Append(Esc(T("web.note.intro"))).Append("</p><form method=\"post\" action=\"/setup/note\">")
                    .Append("<textarea name=\"note\" rows=\"4\" maxlength=\"").Append(NoteMax)
                    .Append("\" required></textarea><button>").Append(Esc(T("web.note.send"))).Append("</button></form></section>");
            }
            note.Rest(sb, top);
            // Texts for the script as JSON ('<' escaped, so a text can never close the script tag). Handlers are delegated
            // (no inline ones): copy, paste into a field, move a favourite up or down (the boxes are sent in the page's order),
            // upload a file.
            var js = Json.Write(new Dictionary<string, object>
            {
                ["copied"] = T("web.copied"), ["uploading"] = T("web.uploading"), ["saved"] = T("web.saved"), ["error"] = T("common.error_detail", "{0}"),
                ["pasteHint"] = T("web.paste_hint"), ["wxSaved"] = T("web.weather.saved", "{0}"), ["wxUnknown"] = T("web.weather.unknown", "{0}"),
                // The weather pictures' file names: the ids and the design packages' German names (Data.WeatherArt.Match).
                ["wxNames"] = Data.WeatherArt.Aliases.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
            }).Replace("<", "\\u003c");
            sb.Append("<script>var T=").Append(js).Append(";document.addEventListener('click',function(e){var b=e.target.closest('[data-copy]');if(b){" +
                "var t=document.getElementById(b.getAttribute('data-copy')).textContent;var done=function(){b.textContent=T.copied};" +
                "if(navigator.clipboard&&window.isSecureContext)navigator.clipboard.writeText(t).then(done);else{var r=document.createRange();" +
                "r.selectNodeContents(document.getElementById(b.getAttribute('data-copy')));var s=getSelection();s.removeAllRanges();s.addRange(r);document.execCommand('copy');done()}return}" +
                "b=e.target.closest('[data-paste]');if(b){var id=b.getAttribute('data-paste'),f=document.getElementById(id),h=document.getElementById(id+'p');" +
                "var hand=function(){f.focus();f.select();h.textContent=T.pasteHint;h.hidden=false};" +
                "if(navigator.clipboard&&navigator.clipboard.readText)navigator.clipboard.readText().then(function(t){t=(t||'').trim();if(t){f.value=t;h.hidden=true}else hand()},hand);else hand();return}" +
                "b=e.target.closest('[data-mv]');if(b){var d=+b.getAttribute('data-mv'),w=b.parentNode,p=w.parentNode,n=d<0?w.previousElementSibling:w.nextElementSibling;" +
                "if(n)p.insertBefore(d<0?w:n,d<0?n:w)}});" +
                "document.addEventListener('change',function(e){var i=e.target;if(!i.hasAttribute('data-up'))return;var f=i.files[0];if(!f)return;" +
                "var s=document.getElementById('upst');s.textContent=T.uploading;var fail=function(m){s.textContent=T.error.replace('{0}',m)};" +
                "fetch('/setup/music',{method:'PUT',body:f,headers:{'Content-Type':f.type||'application/octet-stream','X-Name':encodeURIComponent(f.name)}})" +
                ".then(function(r){return r.json()}).then(function(j){if(j.ok){s.textContent=T.saved;location.reload()}else fail(j.error)},function(x){fail(x.message)})});" +
                // Weather pictures: each file's name gives its id; scaled to 960 × 540 (cover) in a canvas and sent as a JPEG,
                // one after the other; then the page again with what was saved and what was not recognised.
                "function wxId(n){var d=n.lastIndexOf('.');return T.wxNames[(d>=0?n.substring(0,d):n).trim().toLowerCase()]||null}" +
                "function wxJpeg(f){return new Promise(function(ok,no){var u=URL.createObjectURL(f),i=new Image();i.onload=function(){var c=document.createElement('canvas');" +
                "c.width=960;c.height=540;var k=Math.max(960/i.naturalWidth,540/i.naturalHeight),w=i.naturalWidth*k,h=i.naturalHeight*k;" +
                "c.getContext('2d').drawImage(i,(960-w)/2,(540-h)/2,w,h);URL.revokeObjectURL(u);c.toBlob(function(b){b?ok(b):no(new Error(f.name))},'image/jpeg',0.85)};" +
                "i.onerror=function(){URL.revokeObjectURL(u);no(new Error(f.name))};i.src=u})}" +
                "document.addEventListener('change',function(e){var i=e.target;if(!i.hasAttribute('data-weather'))return;var fs=[].slice.call(i.files),n=0,bad=[],err=[];" +
                "if(!fs.length)return;document.getElementById('wxst').textContent=T.uploading;(function next(){var f=fs.shift();if(!f){var m=[T.wxSaved.replace('{0}',n)];" +
                "if(bad.length)m.push(T.wxUnknown.replace('{0}',bad.join(', ')));if(err.length)m.push(T.error.replace('{0}',err.join(', ')));" +
                "location.href='/setup?msg='+encodeURIComponent(m.join(' · '))+'&ok='+(bad.length||err.length?0:1)+'&at=" + AnchorWeather + "#" + AnchorWeather + "';return}" +
                "var id=wxId(f.name);if(!id){bad.push(f.name);next();return}wxJpeg(f).then(function(b){return fetch('" + WeatherUpload + "'+id,{method:'PUT',body:b,headers:{'Content-Type':'image/jpeg'}})})" +
                ".then(function(r){return r.json()}).then(function(j){if(j.ok)n++;else err.push(f.name);next()},function(){err.push(f.name);next()})})()})</script>");
            return Shell(sb.ToString());
        }

        // ---- Zuhause ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// The Zuhause section; the home's entities and offered scenes when it could ask them (for <see cref="WakeSection"/>).
        /// </summary>
        async Task<(IReadOnlyList<EntityInfo> all, IReadOnlyList<EntityInfo> offered)?> HomeSection(StringBuilder sb, Note note)
        {
            var h = HomeRepo.Status();
            if (h == null) return null;
            sb.Append("<section id=\"").Append(AnchorHome).Append("\"><h2>").Append(Esc(T("home.title"))).Append("<span class=\"badge ok\">").Append(Esc(T("web.home.badge"))).Append("</span></h2>");
            note.Put(sb, AnchorHome);
            if (!h.Ready) { sb.Append("<p>").Append(Esc(T("web.home.setup_first", h.Name))).Append("</p></section>"); return null; }
            var asked = await Ask().ConfigureAwait(false);
            if (asked == null) { sb.Append("<p>").Append(Esc(T("web.home.no_answer", h.Name))).Append("</p></section>"); return null; }
            var (all, offered) = asked.Value;
            var cfg = PluginRegistry.Config;
            var scenes = new HashSet<string>(cfg.HomeScenes().Select(x => x.Entity));
            // What the home offers as scenes, plus the scenes already chosen (e.g. a switch used as one), so saving keeps them.
            var sceneIds = offered.Select(e => e.Id).Concat(scenes.Where(id => all.Any(e => e.Id == id))).Distinct().ToList();
            sb.Append("<p>").Append(Esc(T("web.home.intro"))).Append("</p><form method=\"post\" action=\"/setup/home\">");
            // Start's weather (owner 2026-11-28, Android ebf7e69: the tiles are gone): one of the home's weather entities, or
            // the first one ("" = automatic); a chosen one the home no longer lists stays selected, so saving keeps it.
            var weathers = all.Where(e => e.Kind == DeviceKind.Weather).ToList();
            var weather = cfg.HomeWeather;
            sb.Append("<label for=\"weather\">").Append(Esc(T("web.home.weather"))).Append("</label><select id=\"weather\" name=\"weather\">");
            Option(sb, "", T("settings.home.weather_auto"), weather.Length == 0);
            if (weather.Length > 0 && weathers.All(e => e.Id != weather)) Option(sb, weather, weather, true);
            foreach (var e in weathers) Option(sb, e.Id, e.Name + " · " + e.Id, e.Id == weather);
            sb.Append("</select><label>").Append(Esc(T("home.scenes"))).Append("</label>");
            var names = new Dictionary<string, string>();
            foreach (var e in offered.Concat(all)) names[e.Id] = e.Name;
            foreach (var id in sceneIds) Check(sb, "scene", id, names.TryGetValue(id, out var nm) ? nm : id, scenes.Contains(id));
            // the favourites (config home.favorites): the chosen ones first in their order, then every device and scene;
            // ↑ ↓ move a row, and the boxes are sent in the page's order, which is the order stored.
            var favs = HomeFavorites.Normalize(cfg.HomeFavorites);
            sb.Append("<label>").Append(Esc(T("web.home.favorites"))).Append("</label><input type=\"hidden\" name=\"favs\" value=\"1\"><div>");
            foreach (var id in favs.Concat(all.Select(e => e.Id)).Concat(sceneIds).Distinct())
            {
                sb.Append("<div class=\"check\">");
                Check(sb, "fav", id, names.TryGetValue(id, out var fn) ? fn : id, favs.Contains(id));
                sb.Append("<button type=\"button\" class=\"small\" aria-label=\"").Append(Esc(T("web.home.up"))).Append("\" data-mv=\"-1\">↑</button>")
                    .Append("<button type=\"button\" class=\"small\" aria-label=\"").Append(Esc(T("web.home.down"))).Append("\" data-mv=\"1\">↓</button></div>");
            }
            sb.Append("</div><button>").Append(Esc(T("web.save"))).Append("</button></form></section>");
            return (all, offered);
        }

        /// <summary>The home's entities and offered scenes, or null when it does not answer within 15 s.</summary>
        static async Task<(IReadOnlyList<EntityInfo> all, IReadOnlyList<EntityInfo> offered)?> Ask()
        {
            try
            {
                var both = Task.WhenAll(HomeRepo.EntitiesBlocking(), HomeRepo.OfferedScenesBlocking());
                if (await Task.WhenAny(both, Task.Delay(15_000)).ConfigureAwait(false) != both) return null;
                var r = await both.ConfigureAwait(false);
                return (r[0] ?? new EntityInfo[0], r[1] ?? new EntityInfo[0]);
            }
            catch { return null; }
        }

        /// <summary>
        /// Which Home device wakes a source before Navi puts it on the TV (config sources[].wake, e.g. the Switch 2's ESP32
        /// waker): one choice per enabled source among the home's buttons and scenes.
        /// </summary>
        static void WakeSection(StringBuilder sb, Note note, IReadOnlyList<EntityInfo> all, IReadOnlyList<EntityInfo> offered)
        {
            var sources = PluginRegistry.Config.Sources().Where(s => s.Enabled).ToList();
            if (sources.Count == 0) return;
            var options = all.Where(e => e.Kind == DeviceKind.Button).Concat(offered).GroupBy(e => e.Id).Select(g => g.First()).ToList();
            sb.Append("<section id=\"").Append(AnchorWake).Append("\"><h2>").Append(Esc(T("web.wake.title"))).Append("</h2>");
            note.Put(sb, AnchorWake);
            sb.Append("<p>").Append(Esc(T("web.wake.intro"))).Append("</p><form method=\"post\" action=\"/setup/wake\">");
            foreach (var s in sources)
            {
                sb.Append("<label for=\"wake_").Append(Esc(s.Id)).Append("\">").Append(Esc(s.Name)).Append("</label><select id=\"wake_")
                    .Append(Esc(s.Id)).Append("\" name=\"wake.").Append(Esc(s.Id)).Append("\">");
                Option(sb, "", T("web.wake.none"), s.Wake.Length == 0);
                // A chosen device the home no longer lists stays selected, so saving keeps it.
                if (s.Wake.Length > 0 && options.All(e => e.Id != s.Wake)) Option(sb, s.Wake, s.Wake, true);
                foreach (var e in options) Option(sb, e.Id, e.Name + " · " + e.Id, e.Id == s.Wake);
                sb.Append("</select>");
            }
            sb.Append("<button>").Append(Esc(T("web.save"))).Append("</button></form></section>");
        }

        // ---- Profiles (I1) -----------------------------------------------------------------------------------------------

        /// <summary>
        /// The profiles: each account signed in on the TV with its PIN (four digits, empty removes it) and „Abmelden“; then
        /// „Profil hinzufügen“ (one of the server's accounts or a typed name, and its password; the password is not stored).
        /// </summary>
        async Task ProfilesSection(StringBuilder sb, Note note)
        {
            var lib = MediaRepo.Library();
            if (lib == null || !lib.Status().Ready) return;
            IReadOnlyList<LibraryAccount> accounts, open;
            try { accounts = await lib.Accounts().ConfigureAwait(false); } catch (Exception) { accounts = new LibraryAccount[0]; }
            try { open = await lib.PublicAccounts().ConfigureAwait(false); } catch (Exception) { open = new LibraryAccount[0]; }
            if (accounts.Count == 0 && open.Count == 0) return;
            var active = lib.Account;
            sb.Append("<section id=\"").Append(AnchorProfiles).Append("\"><h2>").Append(Esc(T("web.profiles.title"))).Append("</h2>");
            note.Put(sb, AnchorProfiles);
            sb.Append("<p>").Append(Esc(T("web.profiles.intro"))).Append("</p>");
            foreach (var a in accounts)
            {
                bool pin = Profiles.HasPin(a.Id);
                // The name in Navi (Android d7b94b3): kept on the library's server when it keeps one (96f3733).
                ProfilePreferences.Sync(a.Id);
                var shown = Profiles.DisplayName(a);
                sb.Append("<h3>").Append(Esc(shown))
                    .Append(a.Id == active ? " <span class=\"badge ok\">" + Esc(T("web.profiles.active")) + "</span>" : "")
                    .Append(pin ? " <span class=\"badge\">" + Esc(T("web.profiles.has_pin")) + "</span>" : "").Append("</h3>")
                    .Append("<form method=\"post\" action=\"/setup/profiles/name\"><input type=\"hidden\" name=\"account\" value=\"").Append(Esc(a.Id))
                    .Append("\"><label>").Append(Esc(T("web.profiles.name_label"))).Append("</label><input name=\"name\" maxlength=\"").Append(Profiles.NameMax)
                    .Append("\" autocomplete=\"off\" value=\"").Append(Esc(shown)).Append("\"><small>").Append(Esc(T("web.profiles.name_hint", a.Name)))
                    .Append("</small><button>").Append(Esc(T("web.profiles.name_save"))).Append("</button></form>")
                    .Append("<form method=\"post\" action=\"/setup/profiles/pin\"><input type=\"hidden\" name=\"account\" value=\"").Append(Esc(a.Id))
                    .Append("\"><label>").Append(Esc(T("web.profiles.pin_label"))).Append("</label><input name=\"pin\" type=\"password\" inputmode=\"numeric\" ")
                    .Append("pattern=\"[0-9]{4}\" maxlength=\"4\" autocomplete=\"off\"><button>").Append(Esc(T(pin ? "web.profiles.pin_change" : "web.profiles.pin_save")))
                    .Append("</button></form><form method=\"post\" action=\"/setup/profiles/remove\"><input type=\"hidden\" name=\"account\" value=\"")
                    .Append(Esc(a.Id)).Append("\"><button>").Append(Esc(T("web.profiles.remove"))).Append("</button></form>");
            }
            var addable = open.Where(p => accounts.All(a => a.Id != p.Id)).ToList();
            sb.Append("<h3>").Append(Esc(T("web.profiles.add"))).Append("</h3><form method=\"post\" action=\"/setup/profiles/add\">")
                .Append("<label for=\"pname\">").Append(Esc(T("web.profiles.user"))).Append("</label>");
            if (addable.Count > 0)
            {
                sb.Append("<select id=\"pname\" name=\"name\">");
                foreach (var p in addable) Option(sb, p.Name, p.Name, false);
                sb.Append("</select>");
            }
            else sb.Append("<input id=\"pname\" name=\"name\" autocomplete=\"off\" autocapitalize=\"none\" required>");
            sb.Append("<label for=\"ppw\">").Append(Esc(T("web.profiles.password"))).Append("</label>")
                .Append("<input id=\"ppw\" name=\"password\" type=\"password\" autocomplete=\"off\">")
                .Append("<small>").Append(Esc(T("web.profiles.password_hint"))).Append("</small>")
                .Append("<button>").Append(Esc(T("web.profiles.sign_in"))).Append("</button></form></section>");
        }

        static void Option(StringBuilder sb, string value, string label, bool selected) =>
            sb.Append("<option value=\"").Append(Esc(value)).Append("\"").Append(selected ? " selected" : "").Append(">").Append(Esc(label)).Append("</option>");

        /// <summary>The wake devices the page sent (wake.&lt;source id&gt;); sources it does not name keep theirs.</summary>
        static void SaveWake(Dictionary<string, string> form)
        {
            var cfg = PluginRegistry.Config;
            var wakes = form.Where(kv => kv.Key.StartsWith("wake.", StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key.Substring("wake.".Length), kv => kv.Value.Trim());
            var list = cfg.Sources();
            bool changed = false;
            foreach (var s in list)
            {
                if (!wakes.TryGetValue(s.Id, out var w) || w == s.Wake) continue;
                s.Wake = w;
                changed = true;
            }
            if (changed) cfg.SetSources(list);
        }

        static void Check(StringBuilder sb, string name, string id, string label, bool on) =>
            sb.Append("<label class=\"check\"><input type=\"checkbox\" name=\"").Append(name).Append("\" value=\"").Append(Esc(id)).Append("\"")
                .Append(on ? " checked" : "").Append("><span>").Append(Esc(label)).Append(" <span class=\"muted\">").Append(Esc(id)).Append("</span></span></label>");

        /// <summary>
        /// Up to 5 scenes; the order of what was there stays, new ones come last (like Android). New scenes get the natural
        /// action (the home plugin's Activate), so nothing here knows a home's service names; scenes already chosen keep what
        /// they had. Start's weather as chosen (a form without the field keeps it). The favourites in the order the page
        /// sent them (a form without the section keeps them). Tizen: only what the home offers (or what is chosen already) is
        /// taken, and a home that does not answer saves nothing.
        /// </summary>
        async Task<string> SaveHome(List<(string key, string value)> form)
        {
            var h = PluginRegistry.Home();
            if (h == null) return T("home.no_plugin");
            var asked = await Ask().ConfigureAwait(false);
            if (asked == null) return T("web.home.no_answer", h.Name);
            var (all, offered) = asked.Value;
            var known = new Dictionary<string, EntityInfo>();
            foreach (var e in offered.Concat(all)) known[e.Id] = e;
            var cfg = PluginRegistry.Config;
            var oldScenes = cfg.HomeScenes();
            var wantScenes = form.Where(f => f.key == "scene" && known.ContainsKey(f.value)).Select(f => f.value).Distinct().Take(5).ToList();
            // Keep the order of what was there, new ones at the end.
            var scenes = oldScenes.Where(s => wantScenes.Contains(s.Entity)).ToList();
            scenes.AddRange(wantScenes.Where(e => oldScenes.All(s => s.Entity != e))
                .Select(e => new HomeScene { Label = Short(known[e].Name), Icon = "auto_awesome", Action = "", Entity = e }));
            List<string> favs = null;
            if (form.Any(f => f.key == "favs"))
            {
                var current = new HashSet<string>(cfg.HomeFavorites);
                favs = HomeFavorites.Normalize(form.Where(f => f.key == "fav" && (known.ContainsKey(f.value) || current.Contains(f.value))).Select(f => f.value)).ToList();
            }
            // Start's weather: "" (the home's first) or one the home offers, or the one chosen already.
            var w = form.LastOrDefault(f => f.key == "weather");
            string weather = w.key == null ? null : (w.value ?? "").Trim();
            if (weather != null && weather.Length > 0 && !known.ContainsKey(weather) && weather != cfg.HomeWeather) weather = null;
            cfg.SetHomeScenes(scenes);
            if (weather != null && weather != cfg.HomeWeather) cfg.HomeWeather = weather;
            if (favs != null && !favs.SequenceEqual(cfg.HomeFavorites)) cfg.HomeFavorites = favs;
            return null;
        }

        static string Short(string name) => (name ?? "").Length > 22 ? name.Substring(0, 22) : name ?? "";

        // ---- music ------------------------------------------------------------------------------------------------------

        void MusicSection(StringBuilder sb, Note note)
        {
            var f = MusicFile.File(dataDir);
            sb.Append("<section id=\"").Append(AnchorMusic).Append("\"><h2>").Append(Esc(T("settings.sounds.music"))).Append("<span class=\"badge ok\">")
                .Append(Esc(f != null ? T("web.music.own") : "Waldlicht")).Append("</span></h2>");
            note.Put(sb, AnchorMusic);
            sb.Append("<p>").Append(Esc(T("web.music.intro_tv"))).Append("</p>");
            if (f != null)
                sb.Append("<p class=\"done\">✓ ").Append(Esc(PluginRegistry.Config.MusicName ?? T("music.title")))
                    .Append(" (").Append(new FileInfo(f).Length / 1024).Append(" KB)</p>");
            sb.Append("<label>").Append(Esc(T("web.music.choose"))).Append("</label><input type=\"file\" accept=\"audio/*\" data-up><small id=\"upst\"></small>");
            if (f != null) sb.Append("<form method=\"post\" action=\"/setup/music/remove\"><button>").Append(Esc(T("web.music.remove"))).Append("</button></form>");
            sb.Append("</section>");
        }

        // ---- weather pictures ---------------------------------------------------------------------------------------------

        /// <summary>
        /// Own weather pictures for Start's Zuhause card (owner 2026-11-28: the repo's set is the default, a home may use its
        /// own): up to 16 files whose names say what they are for (<see cref="Data.WeatherArt.Match"/>), the page
        /// scales and sends them; „Standardbilder verwenden“ removes the own set.
        /// </summary>
        void WeatherSection(StringBuilder sb, Note note)
        {
            int own = Data.WeatherArt.Own(dataDir).Count;
            sb.Append("<section id=\"").Append(AnchorWeather).Append("\"><h2>").Append(Esc(T("web.weather.title"))).Append("<span class=\"badge ok\">")
                .Append(Esc(own > 0 ? T("weather.art.own", own) : T("weather.art.default"))).Append("</span></h2>");
            note.Put(sb, AnchorWeather);
            sb.Append("<p>").Append(Esc(T("web.weather.text"))).Append("</p>");
            sb.Append("<label>").Append(Esc(T("web.weather.pick"))).Append("</label><input type=\"file\" accept=\"image/*\" multiple data-weather><small id=\"wxst\"></small>");
            if (own > 0) sb.Append("<form method=\"post\" action=\"/setup/weather/remove\"><button>").Append(Esc(T("web.weather.reset"))).Append("</button></form>");
            sb.Append("</section>");
        }

        // ---- helpers ----------------------------------------------------------------------------------------------------

        /// <summary>A small page with one message (the end of a phone login, e.g. Spotify's redirect).</summary>
        public ApiResponse Message(string text, bool ok = true) =>
            Shell("<p class=\"msg" + (ok ? " ok" : "") + "\">" + Esc(text) + "</p><a class=\"btn\" href=\"/setup\">" + Esc(T("web.back_to_setup")) + "</a>");
    }

    /// <summary>
    /// The owner's own background music file (Android's MusicFile): stored by the service in the package's data folder
    /// (never in the repo), played by the UI's Music on Start instead of „Waldlicht“; its name in config sound.musicName.
    /// </summary>
    public static class MusicFile
    {
        public const string FileName = "music_custom.bin";

        /// <summary>The own file in [dataDir], null when there is none.</summary>
        public static string File(string dataDir)
        {
            if (string.IsNullOrEmpty(dataDir)) return null;
            var f = Path.Combine(dataDir, FileName);
            try { return System.IO.File.Exists(f) && new FileInfo(f).Length > 0 ? f : null; } catch (IOException) { return null; }
        }

        /// <summary>
        /// [file] starts like an audio file the TV's player plays (MP3 with ID3 or a frame sync, AAC ADTS, MP4/M4A "ftyp",
        /// Ogg, FLAC, WAV; Android's MusicFile.isAudio); the weather pictures are checked the same way (security review
        /// 2026-11-28: any upload was kept).
        /// </summary>
        public static bool IsAudio(string file)
        {
            var b = new byte[12];
            int n;
            try { using (var s = System.IO.File.OpenRead(file)) n = s.Read(b, 0, b.Length); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            bool At(int i, string t) => n >= i + t.Length && t.Select((c, k) => b[i + k] == c).All(x => x);
            return At(0, "ID3") || n >= 2 && b[0] == 0xFF && (b[1] & 0xE0) == 0xE0 || At(4, "ftyp") || At(0, "OggS") || At(0, "fLaC")
                || At(0, "RIFF") && At(8, "WAVE");
        }

        /// <summary>Takes over [upload] (the request's body on disk, <see cref="ApiServer"/>; <see cref="IsAudio"/>) as the own music file named [name] (URL-encoded).</summary>
        public static void Save(string dataDir, string upload, string name)
        {
            if (!IsAudio(upload)) throw new ArgumentException("not an audio file");
            UploadFiles.MoveInto(upload, Path.Combine(dataDir, FileName));
            string n;
            try { n = WebUtility.UrlDecode(name ?? ""); } catch { n = name ?? ""; }
            PluginRegistry.Config.MusicName = n.Trim();
        }

        public static void Remove(string dataDir)
        {
            try { System.IO.File.Delete(Path.Combine(dataDir, FileName)); } catch (IOException) { }
            PluginRegistry.Config.MusicName = null;
        }
    }

    /// <summary>Uploads the API stores (Android's moveInto).</summary>
    public static class UploadFiles
    {
        /// <summary>
        /// Puts an uploaded file in place of [dest] in one step (a rename on the same file system; readers of the old file
        /// keep it until they close it), else through a copy next to it.
        /// </summary>
        public static void MoveInto(string upload, string dest)
        {
            try { Rename(upload, dest); return; }
            catch (IOException) { }
            var tmp = dest + ".tmp";
            System.IO.File.Copy(upload, tmp, true);
            try { Rename(tmp, dest); }
            catch (IOException) { try { System.IO.File.Delete(tmp); } catch { } throw new IOException("cannot store " + Path.GetFileName(dest)); }
        }

        /// <summary>rename(2): File.Replace when [dest] exists (Move never overwrites on .NET Core 2.1).</summary>
        static void Rename(string from, string dest)
        {
            if (System.IO.File.Exists(dest)) System.IO.File.Replace(from, dest, null);
            else System.IO.File.Move(from, dest);
        }
    }
}
