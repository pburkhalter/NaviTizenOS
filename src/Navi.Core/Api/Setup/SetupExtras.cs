using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Navi.Core.Content;
using static Navi.Core.Api.Setup.SetupHtml;
using static Navi.Core.Strings;

namespace Navi.Core.Api.Setup
{
    /// <summary>
    /// The page's sections besides the services (Android's SetupExtras): „Anpassen“ (Zuhause, Quellen aufwecken, Profile,
    /// Wetterbilder, Hintergrundmusik, Gäste-WLAN) and „Werkzeuge“ (Suche). Zuhause asks the home for its devices (the
    /// server's thread, at most 15 s); the problem's note (H2, s4) only while the TV's problem sheet waits for it.
    /// </summary>
    internal static class SetupExtras
    {
        public const int SearchMax = 100, NoteMax = 2000;

        public static async Task<List<Section>> Customize(string dataDir, string guestToken)
        {
            var out_ = new List<Section>();
            await Home(out_).ConfigureAwait(false);
            var p = await Profiles().ConfigureAwait(false);
            if (p != null) out_.Add(p);
            out_.Add(Weather(dataDir));
            out_.Add(Music(dataDir));
            out_.Add(Guests(guestToken));
            return out_;
        }

        /// <summary>„Werkzeuge“: Suche's field, then [note] the problem's note (the TV's sheet waits for it).</summary>
        public static List<Section> Tools(bool note = false)
        {
            var out_ = new List<Section>
            {
                // Suche's field (H1): the phone's keyboard types or dictates, the TV searches.
                new Section(WebSetup.AnchorSearch, T("web.search.title"), "", "", T("web.search.sub"), null, sb =>
                {
                    sb.Append("<p>").Append(Esc(T("web.search.intro"))).Append("</p>");
                    Form(sb, "/setup/search", WebSetup.AnchorSearch);
                    sb.Append("<label class=\"lab\" for=\"q\">").Append(Esc(T("web.search.title"))).Append("</label><input id=\"q\" name=\"q\" type=\"search\" enterkeyhint=\"search\" autocomplete=\"off\" maxlength=\"")
                        .Append(SearchMax).Append("\" required>");
                    Button(sb, T("web.search.send"), "pri");
                    sb.Append("</form>");
                }),
            };
            // A reported problem's note (H2, s4): only while the TV's sheet waits for it.
            if (note) out_.Add(new Section(WebSetup.AnchorNote, T("web.note.title"), "", "", T("web.note.sub"), null, sb =>
            {
                sb.Append("<p>").Append(Esc(T("web.note.intro"))).Append("</p>");
                Form(sb, "/setup/note", WebSetup.AnchorNote);
                sb.Append("<label class=\"lab\" for=\"note-t\">").Append(Esc(T("web.note.title"))).Append("</label><textarea id=\"note-t\" name=\"note\" rows=\"4\" maxlength=\"")
                    .Append(NoteMax).Append("\" required></textarea>");
                Button(sb, T("web.note.send"), "pri");
                sb.Append("</form>");
            }));
            return out_;
        }

        // ---- Zuhause and the sources' wake devices -----------------------------------------------------------------------

        /// <summary>The home's entities and offered scenes, or null when it does not answer within 15 s.</summary>
        public static async Task<(IReadOnlyList<EntityInfo> all, IReadOnlyList<EntityInfo> offered)?> AskHome()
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

        /// <summary>Zuhause (and, with enabled sources, Quellen aufwecken: it needs the home's devices).</summary>
        static async Task Home(List<Section> out_)
        {
            var h = HomeRepo.Status();
            if (h == null) return;
            if (!h.Ready)
            {
                out_.Add(new Section(WebSetup.AnchorHome, T("home.title"), T("web.status.open"), "warn", T("web.home.setup_first", h.Name), null,
                    sb => sb.Append("<p>").Append(Esc(T("web.home.setup_first", h.Name))).Append("</p>")));
                return;
            }
            var asked = await AskHome().ConfigureAwait(false);
            if (asked == null)
            {
                out_.Add(new Section(WebSetup.AnchorHome, T("home.title"), T("web.status.no_answer"), "warn", T("web.home.no_answer", h.Name), null,
                    sb => sb.Append("<p>").Append(Esc(T("web.home.no_answer", h.Name))).Append("</p>")));
                return;
            }
            var (all, offered) = asked.Value;
            var cfg = PluginRegistry.Config;
            int favCount = HomeFavorites.Normalize(cfg.HomeFavorites).Count;
            out_.Add(new Section(WebSetup.AnchorHome, T("home.title"), T("web.home.badge"), "", T("web.home.sub", favCount, cfg.HomeScenes().Count), null,
                sb => HomeBody(sb, all, offered)));
            var sources = cfg.Sources().Where(s => s.Enabled).ToList();
            if (sources.Count > 0)
            {
                int waking = sources.Count(s => s.Wake.Length > 0);
                out_.Add(new Section(WebSetup.AnchorWake, T("web.wake.title"), T("web.wake.count", waking, sources.Count), "", T("web.wake.sub"), null,
                    sb => WakeBody(sb, all, offered)));
            }
        }

        static void HomeBody(StringBuilder sb, IReadOnlyList<EntityInfo> all, IReadOnlyList<EntityInfo> offered)
        {
            var cfg = PluginRegistry.Config;
            var scenes = new HashSet<string>(cfg.HomeScenes().Select(x => x.Entity));
            // What the home offers as scenes, plus the scenes already chosen (e.g. a switch used as one), so saving keeps them.
            var sceneIds = offered.Select(e => e.Id).Concat(scenes.Where(id => all.Any(e => e.Id == id))).Distinct().ToList();
            sb.Append("<p>").Append(Esc(T("web.home.intro"))).Append("</p>");
            Form(sb, "/setup/home", WebSetup.AnchorHome);
            // Start's weather: one of the home's weather entities, or the first one ("" = automatic); a chosen one the home no
            // longer lists stays selected, so saving keeps it.
            var weathers = all.Where(e => e.Kind == DeviceKind.Weather).ToList();
            var weather = cfg.HomeWeather;
            sb.Append("<label class=\"lab\" for=\"home-wx\">").Append(Esc(T("web.home.weather"))).Append("</label><select id=\"home-wx\" name=\"weather\">");
            Option(sb, "", T("settings.home.weather_auto"), weather.Length == 0);
            if (weather.Length > 0 && weathers.All(e => e.Id != weather)) Option(sb, weather, weather, true);
            foreach (var e in weathers) Option(sb, e.Id, e.Name + " · " + e.Id, e.Id == weather);
            sb.Append("</select><fieldset><legend class=\"lab\">").Append(Esc(T("home.scenes"))).Append("</legend>");
            var names = new Dictionary<string, string>();
            foreach (var e in offered.Concat(all)) names[e.Id] = e.Name;
            foreach (var id in sceneIds) Check(sb, "scene", id, names.TryGetValue(id, out var nm) ? nm : id, scenes.Contains(id));
            // Zuhause's favourites (config home.favorites): the chosen ones first in their order, then every device and scene;
            // ↑ ↓ move a row, and the boxes are sent in the page's order, which is the order stored.
            var favs = HomeFavorites.Normalize(cfg.HomeFavorites);
            sb.Append("</fieldset><fieldset><legend class=\"lab\">").Append(Esc(T("web.home.favorites"))).Append("</legend>")
                .Append(Hidden("favs", "1")).Append("<div class=\"rows\">");
            foreach (var id in favs.Concat(all.Select(e => e.Id)).Concat(sceneIds).Distinct())
            {
                sb.Append("<div class=\"row\">");
                Check(sb, "fav", id, names.TryGetValue(id, out var fn) ? fn : id, favs.Contains(id));
                sb.Append("<button type=\"button\" class=\"mini\" aria-label=\"").Append(Esc(T("web.home.up"))).Append("\" data-move=\"-1\">↑</button>")
                    .Append("<button type=\"button\" class=\"mini\" aria-label=\"").Append(Esc(T("web.home.down"))).Append("\" data-move=\"1\">↓</button></div>");
            }
            sb.Append("</div></fieldset>");
            Button(sb, T("web.save"), "pri");
            sb.Append("</form>");
        }

        /// <summary>
        /// Which Home device wakes a source before Navi puts it on the TV (config sources[].wake, e.g. the Switch 2's ESP32
        /// waker): one choice per enabled source among the home's buttons and scenes.
        /// </summary>
        static void WakeBody(StringBuilder sb, IReadOnlyList<EntityInfo> all, IReadOnlyList<EntityInfo> offered)
        {
            var sources = PluginRegistry.Config.Sources().Where(s => s.Enabled).ToList();
            var options = all.Where(e => e.Kind == DeviceKind.Button).Concat(offered).GroupBy(e => e.Id).Select(g => g.First()).ToList();
            sb.Append("<p>").Append(Esc(T("web.wake.intro"))).Append("</p>");
            Form(sb, "/setup/wake", WebSetup.AnchorWake);
            foreach (var s in sources)
            {
                var id = "wake-" + new string(s.Id.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
                sb.Append("<label class=\"lab\" for=\"").Append(Esc(id)).Append("\">").Append(Esc(s.Name)).Append("</label><select id=\"")
                    .Append(Esc(id)).Append("\" name=\"wake.").Append(Esc(s.Id)).Append("\">");
                Option(sb, "", T("web.wake.none"), s.Wake.Length == 0);
                // A chosen device the home no longer lists stays selected, so saving keeps it.
                if (s.Wake.Length > 0 && options.All(e => e.Id != s.Wake)) Option(sb, s.Wake, s.Wake, true);
                foreach (var e in options) Option(sb, e.Id, e.Name + " · " + e.Id, e.Id == s.Wake);
                sb.Append("</select>");
            }
            Button(sb, T("web.save"), "pri");
            sb.Append("</form>");
        }

        // ---- Profiles (I1) -----------------------------------------------------------------------------------------------

        /// <summary>
        /// The profiles: each account signed in on the TV with its name, PIN (four digits, empty removes it) and „Abmelden“;
        /// then „Profil hinzufügen“ (one of the server's accounts or a typed name, and its password; it is not stored).
        /// </summary>
        static async Task<Section> Profiles()
        {
            var lib = MediaRepo.Library();
            if (lib == null || !lib.Status().Ready) return null;
            IReadOnlyList<LibraryAccount> accounts, open;
            try { accounts = await lib.Accounts().ConfigureAwait(false); } catch (Exception) { accounts = new LibraryAccount[0]; }
            try { open = await lib.PublicAccounts().ConfigureAwait(false); } catch (Exception) { open = new LibraryAccount[0]; }
            if (accounts.Count == 0 && open.Count == 0) return null;
            // The name in Navi (Android d7b94b3): kept on the library's server when it keeps one (96f3733); synced before the page.
            foreach (var a in accounts) ProfilePreferences.Sync(a.Id);
            var active = lib.Account;
            var chip = accounts.Count == 1 ? T("web.profiles.one") : T("web.profiles.count", accounts.Count);
            return new Section(WebSetup.AnchorProfiles, T("web.profiles.title"), chip, "", T("web.profiles.sub"), null, sb =>
            {
                sb.Append("<p>").Append(Esc(T("web.profiles.intro"))).Append("</p>");
                for (int i = 0; i < accounts.Count; i++)
                {
                    var a = accounts[i];
                    bool pin = Content.Profiles.HasPin(a.Id);
                    var shown = Content.Profiles.DisplayName(a);
                    sb.Append("<div class=\"sub\"><h3>").Append(Esc(shown));
                    if (a.Id == active) sb.Append(" <span class=\"chip ok\">").Append(Esc(T("web.profiles.active"))).Append("</span>");
                    if (pin) sb.Append(" <span class=\"chip\">").Append(Esc(T("web.profiles.has_pin"))).Append("</span>");
                    sb.Append("</h3>");
                    Form(sb, "/setup/profiles/name", WebSetup.AnchorProfiles);
                    sb.Append(Hidden("account", a.Id)).Append("<label class=\"lab\" for=\"pn-").Append(i).Append("\">").Append(Esc(T("web.profiles.name_label")))
                        .Append("</label><input id=\"pn-").Append(i).Append("\" name=\"name\" maxlength=\"").Append(Content.Profiles.NameMax)
                        .Append("\" autocomplete=\"off\" value=\"").Append(Esc(shown)).Append("\"><small class=\"hint\">").Append(Esc(T("web.profiles.name_hint", a.Name)))
                        .Append("</small>");
                    Button(sb, T("web.profiles.name_save"), "");
                    sb.Append("</form>");
                    Form(sb, "/setup/profiles/pin", WebSetup.AnchorProfiles);
                    sb.Append(Hidden("account", a.Id)).Append("<label class=\"lab\" for=\"pp-").Append(i).Append("\">").Append(Esc(T("web.profiles.pin_label")))
                        .Append("</label><input id=\"pp-").Append(i).Append("\" name=\"pin\" type=\"password\" inputmode=\"numeric\" pattern=\"[0-9]{4}\" maxlength=\"4\" autocomplete=\"off\">");
                    Button(sb, T(pin ? "web.profiles.pin_change" : "web.profiles.pin_save"), "");
                    sb.Append("</form>");
                    Form(sb, "/setup/profiles/remove", WebSetup.AnchorProfiles);
                    sb.Append(Hidden("account", a.Id));
                    Button(sb, T("web.profiles.remove"), "bad");
                    sb.Append("</form></div>");
                }
                var addable = open.Where(p => accounts.All(a => a.Id != p.Id)).ToList();
                sb.Append("<div class=\"sub\"><h3>").Append(Esc(T("web.profiles.add"))).Append("</h3>");
                Form(sb, "/setup/profiles/add", WebSetup.AnchorProfiles);
                sb.Append("<label class=\"lab\" for=\"pname\">").Append(Esc(T("web.profiles.user"))).Append("</label>");
                if (addable.Count > 0)
                {
                    sb.Append("<select id=\"pname\" name=\"name\">");
                    foreach (var p in addable) Option(sb, p.Name, p.Name, false);
                    sb.Append("</select>");
                }
                else sb.Append("<input id=\"pname\" name=\"name\" autocomplete=\"off\" autocapitalize=\"none\" required>");
                sb.Append("<label class=\"lab\" for=\"ppw\">").Append(Esc(T("web.profiles.password"))).Append("</label>")
                    .Append("<input id=\"ppw\" name=\"password\" type=\"password\" autocomplete=\"off\">")
                    .Append("<small class=\"hint\">").Append(Esc(T("web.profiles.password_hint"))).Append("</small>");
                Button(sb, T("web.profiles.sign_in"), "pri");
                sb.Append("</form></div>");
            });
        }

        // ---- weather pictures, music, guests -----------------------------------------------------------------------------

        /// <summary>
        /// Start's weather pictures: a picker for up to 16 files, each named for its weather (<see cref="Data.WeatherArt.Aliases"/>);
        /// the script scales each to 960 × 540 (cover) and sends it as a JPEG (<c>PUT /setup/weather/&lt;id&gt;</c>), then says how
        /// many it saved and which names it did not know. „Standardbilder verwenden“ removes the own ones.
        /// </summary>
        static Section Weather(string dataDir)
        {
            int own = Data.WeatherArt.Own(dataDir).Count;
            return new Section(WebSetup.AnchorWeather, T("web.weather.title"), own > 0 ? T("weather.art.own", own) : T("weather.art.default"),
                "", T("web.weather.sub"), null, sb =>
                {
                    sb.Append("<p>").Append(Esc(T("web.weather.text"))).Append("</p>");
                    sb.Append("<label class=\"btn pri file\">").Append(Esc(T("web.weather.pick")))
                        .Append("<input type=\"file\" accept=\"image/*\" multiple data-upload=\"weather\"></label><small class=\"hint\" data-status></small>")
                        .Append("<noscript><p class=\"hint\">").Append(Esc(T("web.needs_script"))).Append("</p></noscript>");
                    if (own > 0)
                    {
                        Form(sb, "/setup/weather/remove", WebSetup.AnchorWeather);
                        Button(sb, T("web.weather.reset"), "bad");
                        sb.Append("</form>");
                    }
                });
        }

        static Section Music(string dataDir)
        {
            var f = MusicFile.File(dataDir);
            return new Section(WebSetup.AnchorMusic, T("settings.sounds.music"), f != null ? T("web.music.own") : "Waldlicht", "", T("web.music.sub"), null, sb =>
            {
                // Tizen's words: the file stays on this TV (Android: on the box).
                sb.Append("<p>").Append(Esc(T("web.music.intro_tv"))).Append("</p>");
                if (f != null)
                {
                    long kb = 0;
                    try { kb = new FileInfo(f).Length / 1024; } catch (IOException) { }
                    sb.Append("<p class=\"done\">").Append(Esc(PluginRegistry.Config.MusicName ?? T("music.title"))).Append(" (").Append(kb).Append(" KB)</p>");
                }
                sb.Append("<label class=\"btn pri file\">").Append(Esc(T("web.music.choose")))
                    .Append("<input type=\"file\" accept=\"audio/*\" data-upload=\"music\"></label><small class=\"hint\" data-status></small>")
                    .Append("<noscript><p class=\"hint\">").Append(Esc(T("web.needs_script"))).Append("</p></noscript>");
                if (f != null)
                {
                    Form(sb, "/setup/music/remove", WebSetup.AnchorMusic);
                    Button(sb, T("web.music.remove"), "bad");
                    sb.Append("</form>");
                }
            });
        }

        /// <summary>The Wi-Fi's name (shown) and password (never shown: the field stays empty, empty keeps the stored one).</summary>
        static Section Guests(string token)
        {
            var ssid = PluginRegistry.Config.GuestSsid;
            bool hasPw = PluginRegistry.SecretStore.IsSet(GuestWifi.Secret);
            var chip = ssid.Length > 0 ? ssid : T("plugin.short.not_set_up");
            return new Section(WebSetup.AnchorGuests, T("web.guests.title"), chip, ssid.Length > 0 ? "ok" : "", T("web.guests.sub"), null, sb =>
            {
                var tokenField = Hidden(WebSetup.GuestFormToken, token);
                // Tizen's words: the password stays on this TV (Android: on the box).
                sb.Append("<p>").Append(Esc(T("web.guests.intro_tv"))).Append("</p>");
                Form(sb, WebSetup.GuestSave, WebSetup.AnchorGuests);
                sb.Append(tokenField)
                    .Append("<label class=\"lab\" for=\"gs\">").Append(Esc(T("web.guests.ssid"))).Append("</label>")
                    .Append("<input id=\"gs\" name=\"ssid\" type=\"text\" autocomplete=\"off\" autocapitalize=\"none\" spellcheck=\"false\" maxlength=\"")
                    .Append(GuestWifi.SsidMax).Append("\" value=\"").Append(Esc(ssid)).Append("\" required>")
                    .Append("<label class=\"lab\" for=\"gp\">").Append(Esc(T("web.guests.password"))).Append("</label>")
                    .Append("<input id=\"gp\" name=\"password\" type=\"password\" autocomplete=\"new-password\" maxlength=\"").Append(GuestWifi.PasswordMax)
                    .Append("\" placeholder=\"").Append(Esc(hasPw ? T("web.saved_secret") : "")).Append("\">");
                if (hasPw) sb.Append("<small class=\"hint ok\">✓ ").Append(Esc(T("web.secret_saved"))).Append("</small>");
                sb.Append("<label class=\"check\"><input type=\"checkbox\" name=\"open\" value=\"1\"").Append(ssid.Length > 0 && !hasPw ? " checked" : "")
                    .Append("><span>").Append(Esc(T("web.guests.open"))).Append("</span></label>");
                Button(sb, T("web.save"), "pri");
                sb.Append("</form>");
                if (ssid.Length > 0)
                {
                    Form(sb, WebSetup.GuestRemove, WebSetup.AnchorGuests);
                    sb.Append(tokenField);
                    Button(sb, T("web.guests.remove"), "bad");
                    sb.Append("</form>");
                }
            });
        }
    }
}
