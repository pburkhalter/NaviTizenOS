using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Navi.Core.Api.Setup;
using System.Threading.Tasks;
using Navi.Core.Content;
using static Navi.Core.Strings;

namespace Navi.Core.Api
{
    /// <summary>
    /// The phone setup page (&lt;base&gt;/setup), the front the rest of Navi uses (Android's WebSetup): the TV side's flows (a QR
    /// code that reports what is still open), the section anchors, and the service's page itself in
    /// <see cref="Navi.Core.Api.Setup"/>: SetupSessions (session cookie, the last save's message; the PIN lives in
    /// <see cref="ApiStore"/>, shared with the UI app), SetupPage (routes and saves), SetupHtml and its sections (one page, a
    /// section per service or topic, compact when done), SetupAssets (its stylesheet and script, served by itself so the
    /// page's CSP allows no inline code). The TV shows a QR code with a PIN (<see cref="Flow"/>; <see cref="ApiStore.SetupUrl"/>);
    /// the first visit with the right PIN starts a 30-minute session, five wrong PINs close it. Secrets are written, never
    /// shown. Texts in the TV's UI language (the same bundles as the TV). The wizard's step comes from the UI app's ui.json
    /// (<see cref="TvStepNow"/>).
    /// </summary>
    public sealed class WebSetup
    {
        /// <summary>Sections of the page besides the plugins (their ids are the plugin ids).</summary>
        public const string AnchorHome = "home", AnchorWake = "wake", AnchorMusic = "music", AnchorWeather = "weather";
        /// <summary>The search's dictation field (H1: Suche's „Sprechen“ without speech recognition on the TV).</summary>
        public const string AnchorSearch = "search";
        /// <summary>Profiles (I1): accounts added, PINs, signing out.</summary>
        public const string AnchorProfiles = "profiles";
        /// <summary>A reported problem's note (H2, s4): the phone's keyboard writes it, the TV's sheet takes it.</summary>
        public const string AnchorNote = "note";
        /// <summary>Musik's „Gäste“: the Wi-Fi guests join (its forms carry a synchronizer token instead of the origin check).</summary>
        public const string AnchorGuests = "guests";
        public const string GuestSave = "/setup/guests";
        public const string GuestRemove = "/setup/guests/remove";
        public const string GuestFormToken = "guest_form_token";
        /// <summary>A weather picture from the page: <c>PUT</c> this + its id (an upload route, <see cref="ApiServer.UploadPrefixes"/>).</summary>
        public const string WeatherUpload = "/setup/weather/";

        /// <summary>The package's data folder (the own music file and the weather pictures live there, next to the config).</summary>
        internal readonly string DataDir;
        readonly SetupPage page;
        /// <summary>Counts the saves of this process (diagnostics; the TV's page reads <see cref="ApiStore.SetupSaves"/>).</summary>
        public int Saves;
        /// <summary>An own weather picture was stored or removed: the UI reads them again (set by the router: MessagePort).</summary>
        public Action WeatherChanged;
        /// <summary>The page's search field sent words (H1): true when Suche on the TV took them (set by the router: MessagePort).</summary>
        public Func<string, Task<bool>> Dictated;
        /// <summary>
        /// The TV's problem sheet waits for a note (H2, s4; Tizen: the TV shows the note's phone page, <c>phone:note</c> in
        /// ui.json; Android asks its PhoneDictation): only then the page offers the note's field (set by the router).
        /// </summary>
        public Func<bool> NoteWaiting;
        /// <summary>The wizard's step the TV shows now, null when none (set by the router: the UI's ui.json while Navi is in front).</summary>
        public Func<TvStep> TvStepNow;
        /// <summary>This TV's name for the line on top (set by the service: the TV's device API), null or "": „Fernseher“.</summary>
        public Func<string> DeviceName;
        /// <summary>Where a plugin's failure on the page goes (the service's notes).</summary>
        public Action<string> Logger;

        public WebSetup(string language, string dataDir)
        {
            SetupHtml.Lang = language ?? "en";
            DataDir = dataDir;
            page = new SetupPage(this);
        }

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
        public bool HasSession(ApiRequest req) => page.Sessions.Of(req) != null;

        /// <summary>
        /// A form or upload from another site's page (CSRF, security review 2026-11-28: the session cookie's SameSite=Lax
        /// alone lets every site of the same domain post): Android's rule, <see cref="Access.CrossSite"/>.
        /// </summary>
        public bool CrossSite(ApiRequest req) => Access.CrossSite(req.Method, req.Header("origin"), req.Header("sec-fetch-site"), req.Header("host"));

        /// <summary>The answer to a request <see cref="CrossSite"/> refuses: a page that says so (Android's page403, 403).</summary>
        public ApiResponse CrossSitePage() => SetupHtml.Page403(T("web.cross_site"));

        /// <summary>Every request under <c>/setup</c> (the API routes it here before any token check).</summary>
        public Task<ApiResponse> Handle(ApiRequest req) => page.Handle(req);

        /// <summary>A small page with one message (the end of a phone login, e.g. Spotify's redirect): [ok] the plugin is ready now.</summary>
        public ApiResponse Message(string text, bool ok = true) => SetupHtml.Message(text, ok);

        public static string Esc(string s) => SetupHtml.Esc(s);

        /// <summary>A save on the page: the TV's page says "Gespeichert" (it runs in the other process).</summary>
        internal void Saved()
        {
            Interlocked.Increment(ref Saves);
            try { ApiStore.NoteSetupSave(); } catch (IOException) { }
        }

        internal TvStep Step()
        {
            try { return TvStepNow?.Invoke(); } catch (Exception) { return null; }
        }

        internal string Device()
        {
            string d = null;
            try { d = DeviceName?.Invoke(); } catch (Exception) { }
            return string.IsNullOrWhiteSpace(d) ? T("web.device") : d.Trim();
        }

        internal void Log(string text) => Logger?.Invoke("setup: " + text);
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
