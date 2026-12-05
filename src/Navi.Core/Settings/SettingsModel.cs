using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Data;
using Navi.Core.Navigation;
using Navi.Core.Player;
using Navi.Core.Util;
using static Navi.Core.Strings;
using static Navi.Core.Settings.SettingItem;

namespace Navi.Core.Settings
{
    /// <summary>
    /// Every setting of Navi (Android's settings/SettingsModel.kt, Android's docs/design.md → Einstellungen). A
    /// category's rows are built when it is shown; what does not apply to the TV is left out. Every setting is also
    /// reachable through the API (`/api/v1/config`).
    ///
    /// Tizen: the rows of the Android box are left out (Menü-Taste, Navi beim Einschalten, Navi als Startbildschirm,
    /// Auf anderem Fernseher installieren, Android-Einstellungen, Entwickleroptionen, Neu gezeichnete Bereiche,
    /// Überzeichnung, the Moonfin player, Fernzugang); the restart after a language change is a note (an app cannot
    /// relaunch itself). Tizen's own rows: „Dienste prüfen“ (Dienste &amp; Zugänge), the TV and the developer server
    /// (System), Roboto's licence (Open Source).
    /// </summary>
    public static class SettingsModel
    {
        /// <summary>Every category's id in their order (the control API's `navigate` category; keep in step with <see cref="Categories"/>).</summary>
        public static readonly IReadOnlyList<string> Ids = new[] { "general", "look", "sounds", "watch", "music", "apps", "sources", "home", "services", "system" };

        static Config Cfg => PluginRegistry.Config;

        /// <summary>
        /// The categories; each with its section headings as the builder below writes them (keep both in step: the headings
        /// are read without building the rows, which may ask secrets and every plugin's status).
        /// </summary>
        public static IReadOnlyList<SettingsCategory> Categories(ISettingsHost host) => new[]
        {
            new SettingsCategory("general", T("settings.cat.general"), "settings",
                () => NotNull(T("settings.section.language"), T("settings.section.controls"), T("settings.section.areas"),
                    Profiles.Known.Count > 0 ? T("settings.section.profiles") : null, T("settings.cat.setup")),
                () => General(host)),
            // The design (Klar, Fokus) and its brightness, then the fairy (Android f542272); the id stays for the API.
            new SettingsCategory("look", T("settings.cat.look"), "auto_awesome",
                () => new[] { T("settings.section.design"), T("settings.section.fairy") }, () => LookRows(host)),
            new SettingsCategory("sounds", T("settings.cat.sounds"), "volume_up",
                () => new[] { T("settings.section.ui"), T("settings.section.start") }, () => Sounds(host)),
            new SettingsCategory("watch", T("settings.cat.watch"), "play_arrow",
                () => new[] { T("settings.section.playback"), T("settings.section.subtitles"),
                    Cfg.SkipSeen.Count > 0 ? T("settings.section.skip") : null, T("settings.section.pauses"),
                    T("settings.section.for_you") }.Where(x => x != null).ToArray(),
                () => Watch(host)),
            new SettingsCategory("music", T("settings.cat.music"), "music_note", () => new[] { T("settings.apps.music") }, () => AppRows(host, "music")),
            // The Apps page (owner 2026-12-04, Android 1f2ae65): which apps it shows; „Ausblenden“ on the page hides one, this brings it back.
            new SettingsCategory(AppsPage, T("nav.apps"), "apps", () => new[] { T("settings.apps.page") }, AppsPageRows),
            new SettingsCategory("sources", T("settings.cat.sources"), "input", () => new[] { T("settings.sources.title") }, () => Sources(host)),
            new SettingsCategory("home", T("settings.cat.home"), "home",
                () => NotNull(T("settings.home.section"), Cfg.HomeScenes().Count > 0 ? T("settings.home.scenes") : null),
                () => Home(host)),
            new SettingsCategory("services", T("settings.cat.services_access"), "api",
                () => new[] { T("settings.cat.services"), T("settings.outside.heading"), T("settings.cat.clients") }, () => Services(host)),
            new SettingsCategory("system", T("settings.cat.system"), "info",
                () => new[] { T("settings.section.navi"), T("settings.section.tizen"), T("settings.section.api"), T("settings.section.development"), T("settings.info.licenses") },
                () => SystemRows(host)),
        };

        static IReadOnlyList<string> NotNull(params string[] s) => s.Where(x => x != null).ToList();

        // ---- Allgemein ---------------------------------------------------------------------------------------------

        /// <summary>
        /// Language (Auto = the TV's system language, or a bundle by its own name; texts are built once, so a change
        /// applies after a restart, which a note says right below), Start's look, Navi's areas, the setup wizard and the
        /// phone page.
        /// </summary>
        static IReadOnlyList<SettingItem> General(ISettingsHost host)
        {
            var cfg = Cfg;
            var outp = new List<SettingItem>();
            outp.Add(new Heading(T("settings.section.language")));
            var options = new List<(string, string)> { ("", T("settings.language_auto_is", I18n.NameOf(I18n.Resolve("")))) };
            options.AddRange(I18n.Languages.Select(l => (l, I18n.NameOf(l))));
            outp.Add(new Choice(T("settings.language.label"), options,
                () => cfg.Language.Length == 0 || I18n.Languages.Contains(cfg.Language) ? cfg.Language : "", v => cfg.Language = v));
            // Android offers „Jetzt neu starten“ here; a TV app cannot relaunch itself, so the note says when it applies.
            outp.Add(new Note(T("settings.restart_needed"), () => I18n.Resolve(cfg.Language) != I18n.Language));

            outp.Add(new Heading(T("settings.section.controls")));
            // How Start shows its entries (docs/navigation.md → Start styles): the design's art cards, live cards or the
            // full-screen Start („Vollbild“, Android d9e6c57); applies at once. Any other value reads as the art cards.
            outp.Add(new Choice(T("settings.start_style.label"),
                new[]
                {
                    (Config.StartDesign, T("settings.start_style.design")), (Config.StartCards, T("settings.start_style.cards")),
                    (Config.StartFullscreen, T("settings.start_style.fullscreen")),
                },
                () => cfg.StartStyle == Config.StartCards || cfg.StartStyle == Config.StartFullscreen ? cfg.StartStyle : Config.StartDesign,
                v => cfg.StartStyle = v,
                k => k == Config.StartCards ? T("settings.start_style.cards_sub")
                    : k == Config.StartFullscreen ? T("settings.start_style.fullscreen_sub") : T("settings.start_style.design_sub")));
            // The full-screen Start shows its own slides, not Start's cards (Android 1f2ae65: the row is hidden there).
            if (cfg.StartStyle != Config.StartFullscreen) outp.Add(StartCards(cfg));

            outp.AddRange(Areas(() => cfg.NavHidden, v => cfg.NavHidden = v));

            outp.AddRange(ProfileRows(host));

            outp.Add(new Heading(T("settings.cat.setup")));
            outp.Add(new SettingItem.Action(T("settings.setup.wizard"), () => host.Open(Routes.Wizard)));
            // The demo's made-up content where no service is ready (Android d5f0b20: its Play build offers it in the wizard;
            // its sideload build and Tizen show the row only while `ui.demo` is on, so it can go again here).
            if (cfg.Demo) outp.Add(new Toggle(T("settings.demo"), T("settings.demo_sub"), () => cfg.Demo, v => cfg.Demo = v));
            // Addresses and tokens are typed on a phone: QR code to the phone setup page.
            outp.Add(new SettingItem.Action(T("phone.title"), () => host.Open(Routes.Phone)));
            return outp;
        }

        /// <summary>
        /// Start's cards (config `start`, owner 2026-11-29, Android 123ef79): every page Start can show and Ansehen's Filme and
        /// Serien (<see cref="Nav.StartKeys"/>), on or off and in order like Für dich's rows; one that does not exist on this
        /// TV says why. Not offered while Start is the full-screen one (its slides are its own).
        /// </summary>
        static SettingItem StartCards(Config cfg)
        {
            List<KeyValuePair<string, bool>> Get()
            {
                var keys = Nav.StartKeys;
                var on = cfg.StartPages.Where(keys.Contains).Distinct().ToList();
                return on.Select(k => new KeyValuePair<string, bool>(k, true))
                    .Concat(keys.Where(k => !on.Contains(k)).Select(k => new KeyValuePair<string, bool>(k, false))).ToList();
            }
            return new SettingItem.Order(T("settings.start_cards.label"), T("settings.start_cards.title"), T("settings.start_cards.text"), "",
                k =>
                {
                    var d = Nav.Get(k);
                    return (d?.Title() ?? k, d != null && !d.Available() ? d.Missing() : "");
                },
                Get, rows =>
                {
                    var on = rows?.Where(r => r.Value).Select(r => r.Key).ToList();
                    cfg.SetStartPages(on != null && on.Count > 0 ? on : null);
                },
                meta: (n, on) => T("settings.start_cards.meta", n, on));
        }

        /// <summary>
        /// Profile (owner 2026-11-29, I1): „Beim Start fragen“, the guest (one of the accounts, or none) and the phone page,
        /// where accounts are added, PINs set and accounts signed out. Shown once the library has an account.
        /// </summary>
        static IReadOnlyList<SettingItem> ProfileRows(ISettingsHost host)
        {
            var cfg = Cfg;
            var known = Profiles.Known;
            if (known.Count == 0) return new SettingItem[0];
            var guests = new List<(string, string)> { ("", T("settings.profiles.guest_none")) };
            guests.AddRange(known.Select(p => (p.Id, p.Name)));
            return new SettingItem[]
            {
                new Heading(T("settings.section.profiles")),
                new Toggle(T("settings.profiles.ask"), T("settings.profiles.ask_sub"), () => cfg.ProfilesAsk, v => cfg.ProfilesAsk = v),
                new Choice(T("settings.profiles.guest"), guests,
                    () => known.Any(p => p.Id == cfg.ProfilesGuest) ? cfg.ProfilesGuest : "",
                    v => { cfg.ProfilesGuest = v; Profiles.List(_ => { }); },
                    v => v.Length == 0 ? T("settings.profiles.guest_none_sub") : T("settings.profiles.guest_sub")),
                new SettingItem.Action(T("settings.profiles.phone"), () => host.Open(Routes.PhoneAt(WebSetup.AnchorProfiles)), T("settings.profiles.phone_sub")),
            };
        }

        /// <summary>
        /// Bereiche (Android's docs/navigation.md → Areas, config `ui.navHide`): one switch per destination but Start and
        /// Einstellungen, applied at once wherever the navigation model leads (Start, Ansehen's sections, the API).
        /// One that does not exist anyway (no live TV source, no media library) says why; it keeps its switch for when it
        /// comes.
        /// </summary>
        internal static List<SettingItem> Areas(Func<List<string>> hidden, Action<List<string>> write)
        {
            var outp = new List<SettingItem> { new Heading(T("settings.section.areas")), new Note(T("settings.areas.note")) };
            foreach (var d in Nav.Switchable())
            {
                var dest = d;
                bool section = dest.Parent == Nav.Watch;
                outp.Add(new Toggle(dest.Title(), "", () => Nav.Shown(dest.Key, hidden()), on => write(Nav.WithHidden(hidden(), dest.Key, on)),
                    _ => !dest.Available() ? dest.Missing() : section ? T("settings.areas.in_watch") : ""));
            }
            return outp;
        }

        // ---- Aussehen ----------------------------------------------------------------------------------------------

        /// <summary>
        /// The design and its brightness (Android 7da59ec: choosing another one saves and restarts Navi at once, no button of
        /// its own — tokens, backgrounds and pages are built once per process; <see cref="ISettingsHost.Restart"/>), then the
        /// fairy: shown or not, lively or calm. A design switch hands the fairy back to the new design's default
        /// (<see cref="Config.Design"/>).
        /// </summary>
        static IReadOnlyList<SettingItem> LookRows(ISettingsHost host)
        {
            var cfg = Cfg;
            var outp = new List<SettingItem> { new Heading(T("settings.section.design")) };
            outp.Add(new Choice(T("settings.design.label"), Theming.Designs.All.Select(d => (d.Id, d.Name())).ToList(),
                () => cfg.Design, v => { if (v != cfg.Design) { cfg.Design = v; host.Restart(); } },
                id => Theming.Designs.ById(id).Description()));
            // The brightness of the configured design (the rows are built when the category shows: after a switch, next time).
            var modes = Theming.Designs.ById(cfg.Design).Modes;
            if (modes.Count > 1)
                outp.Add(new Choice(T("settings.design.mode"), modes.Select(m => (m, Theming.Designs.ModeName(m))).ToList(),
                    () => cfg.DesignMode, v => { if (v != cfg.DesignMode) { cfg.DesignMode = v; host.Restart(); } }));
            outp.Add(new Heading(T("settings.section.fairy")));
            outp.Add(new Toggle(T("settings.fairy.show"), T("settings.fairy.sub"), () => cfg.FairyEnabled, v => cfg.FairyEnabled = v));
            outp.Add(new Choice(T("settings.fairy.motion"), new[] { ("lively", T("settings.fairy.lively")), ("calm", T("settings.fairy.calm")) },
                () => cfg.FairyLively ? "lively" : "calm", v => cfg.FairyLively = v == "lively"));
            return outp;
        }

        // ---- Klänge ------------------------------------------------------------------------------------------------

        /// <summary>Effects, their volume, the tick, the fairy's call; background music on Start and its volume (config `sound`).</summary>
        static IReadOnlyList<SettingItem> Sounds(ISettingsHost host)
        {
            var cfg = Cfg;
            return new SettingItem[]
            {
                new Heading(T("settings.section.ui")),
                // The click sound plays before the change: switching the effects on is heard right after.
                new Toggle(T("settings.sounds.effects"), "", () => cfg.SoundEffects, v => { cfg.SoundEffects = v; host.PlaySound("select"); }),
                // Two volumes in 5 % steps (owner): effects (default 5 %) and background music (default 10 %).
                new Slider(T("settings.sounds.effects_volume"), () => cfg.SoundVolume, v => { cfg.SoundVolume = v; host.PlaySound("select"); }),
                new Toggle(T("settings.sounds.tick"), "", () => cfg.SoundTick, v => cfg.SoundTick = v),
                new Toggle(T("settings.sounds.call"), cfg.FairyEnabled ? "" : T("settings.sounds.call_fairy_off"), () => cfg.SoundCall, v =>
                {
                    cfg.SoundCall = v;
                    if (v) host.FairyCall();
                }),
                new Heading(T("settings.section.start")),
                new Toggle(T("settings.sounds.music"), T("settings.sounds.music_sub"), () => cfg.Music, v => cfg.Music = v),
                new Slider(T("settings.sounds.music_volume"), () => cfg.MusicVolume, v => { cfg.MusicVolume = v; host.MusicVolumeChanged(); }),
            };
        }

        // ---- Ansehen, Musik ----------------------------------------------------------------------------------------

        static IReadOnlyList<SettingItem> Watch(ISettingsHost host)
        {
            var cfg = Cfg;
            var outp = new List<SettingItem>();
            // Navi's player chooses the tracks itself (docs/design.md → player → menu); nothing is written to the server.
            // Android's Player row (Navi or the library's app, Moonfin) is platform: no library app takes a deep link here.
            outp.Add(new Heading(T("settings.section.playback")));
            var langs = Langs.Choices.Select(c => (c, Langs.Name(c, I18n.Language) ?? c)).ToList();
            outp.Add(new Choice(T("settings.watch.audio_language"), new[] { ("", T("settings.watch.language.original")) }.Concat(langs).ToList(),
                () => cfg.AudioLanguage, v => cfg.AudioLanguage = v, v => v.Length == 0 ? T("settings.watch.language.original_sub") : ""));
            outp.Add(new Toggle(T("settings.watch.remember"), T("settings.watch.remember_sub"), () => cfg.RememberPerSeries, v => cfg.RememberPerSeries = v));
            outp.Add(new Heading(T("settings.section.subtitles")));
            outp.Add(new Choice(T("settings.watch.subtitle_mode"),
                new[]
                {
                    ("default", T("settings.watch.subtitles.default")), ("always", T("settings.watch.subtitles.always")),
                    ("forced", T("settings.watch.subtitles.forced")), ("off", T("settings.watch.subtitles.off")),
                },
                () => cfg.SubtitleMode, v => cfg.SubtitleMode = v, v =>
                {
                    switch (v)
                    {
                        case "always": return T("settings.watch.subtitles.always_sub");
                        case "forced": return T("settings.watch.subtitles.forced_sub");
                        case "off": return "";
                        default: return T("settings.watch.subtitles.default_sub");
                    }
                }));
            outp.Add(new Choice(T("settings.watch.subtitle_language"), new[] { ("", T("settings.watch.language.auto")) }.Concat(langs).ToList(),
                () => cfg.SubtitleLanguage, v => cfg.SubtitleLanguage = v));
            outp.Add(new Choice(T("settings.watch.subtitle_size"), Config.SubtitleSizes.Select(v => (v, PlayerText.SubtitleSize(v))).ToList(),
                () => cfg.SubtitleSize, v => cfg.SubtitleSize = v));
            outp.Add(new Choice(T("settings.watch.subtitle_background"), Config.SubtitleBackgrounds.Select(v => (v, PlayerText.SubtitleBackground(v))).ToList(),
                () => cfg.SubtitleBackground, v => cfg.SubtitleBackground = v));
            outp.Add(new Choice(T("settings.watch.subtitle_position"), Config.SubtitlePositions.Select(v => (v, PlayerText.SubtitlePosition(v))).ToList(),
                () => cfg.SubtitlePosition, v => cfg.SubtitlePosition = v));
            outp.AddRange(Skipping());
            outp.AddRange(ForYou());
            return outp;
        }

        /// <summary>
        /// The player's skippable parts and its pause (owner 2026-11-29, G1/G2, draft g1-g2-einstellungen): „Intro
        /// überspringen · Fragen“ … for each kind of part the library has delivered (`watch.skipSeen`), and „Schaust du
        /// noch? · nach 3 Folgen“.
        /// </summary>
        static IEnumerable<SettingItem> Skipping()
        {
            var cfg = Cfg;
            var seen = cfg.SkipSeen;
            if (seen.Count > 0)
            {
                yield return new Heading(T("settings.section.skip"));
                var modes = new List<(string, string)>
                {
                    ("ask", T("settings.watch.skip.ask")), ("auto", T("settings.watch.skip.auto")), ("never", T("settings.watch.skip.never")),
                };
                foreach (var t in Config.SkipTypes.Where(seen.Contains))
                {
                    var type = t;
                    yield return new Choice(Marks.Label(type), modes, () => cfg.SkipMode(type), v => cfg.SetSkipMode(type, v),
                        v => v == "auto" ? T("settings.watch.skip.auto_sub") : v == "never" ? T("settings.watch.skip.never_sub") : T("settings.watch.skip.ask_sub"));
                }
            }
            yield return new Heading(T("settings.section.pauses"));
            var still = Enumerable.Range(2, 4).Select(n => (n.ToString(CultureInfo.InvariantCulture), T("settings.watch.still.after", n)))
                .Concat(new[] { ("0", T("settings.watch.still.off")) }).ToList();
            yield return new Choice(T("settings.watch.still"), still, () => cfg.StillWatching.ToString(CultureInfo.InvariantCulture),
                v => cfg.StillWatching = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 3,
                v => v == "0" ? T("settings.watch.still.off_sub") : T("settings.watch.still_sub", v));
        }

        /// <summary>
        /// Für dich's rows of Filme and of Serien (owner 2026-11-29, A7): on or off and their order, kept per library account
        /// (until there are profiles: the one account) in `watch.forYou`.
        /// </summary>
        static IEnumerable<SettingItem> ForYou()
        {
            var cfg = Cfg;
            var account = MediaRepo.Account();
            Func<string, (string, string)> Names(string kind) => id =>
            {
                switch (id)
                {
                    case "continue": return (kind == "series" ? T("row.next_up") : T("row.continue_movies"), "");
                    case "new": return (T("row.new"), "");
                    case "because": return (T("row.similar"), T("settings.for_you.because_hint"));
                    default: return (T("row.again"), "");
                }
            };
            yield return new Heading(T("settings.section.for_you"));
            foreach (var (kind, what) in new[] { ("movies", T("watch.tab.movies")), ("series", T("watch.tab.series")) })
                yield return new Order(T("settings.for_you.row", what), T("settings.for_you.title"), T("settings.for_you.text"), what, Names(kind),
                    () => cfg.ForYouRows(account, kind), rows => cfg.SetForYouRows(account, kind, rows));
        }

        /// <summary>The Apps page's list of apps (<see cref="SettingItem.Apps.Page"/> = this; else Musik's row).</summary>
        public const string AppsPage = "apps";

        /// <summary>The heading of an app list (<see cref="SettingItem.Apps.Page"/>: `apps` the Apps page, `music` Musik's row).</summary>
        public static string AppsTitle(string page) => page == AppsPage ? T("settings.apps.page") : T("settings.apps.music");

        /// <summary>What OK does in that list.</summary>
        public static string AppsHint(string page) => page == AppsPage ? T("settings.apps.page_hint") : T("settings.apps.hint");

        /// <summary>
        /// The Apps page's apps (every app of the TV, <see cref="AppsRepo"/>): on = shown, OK hides it or brings it back (the
        /// page's „Ausblenden“ is the other way to hide one).
        /// </summary>
        static IReadOnlyList<SettingItem> AppsPageRows() => new SettingItem[]
        {
            new Heading(AppsTitle(AppsPage)),
            new Note(AppsHint(AppsPage)),
            new SettingItem.Apps(AppsPage, id => !AppsRepo.IsHidden(id), id =>
            {
                bool show = AppsRepo.IsHidden(id);
                AppsRepo.SetHidden(id, !show);
                return show;
            }),
        };

        /// <summary>All apps; OK adds/removes an app from the page's row (order = order of adding).</summary>
        static IReadOnlyList<SettingItem> AppRows(ISettingsHost host, string page)
        {
            var cfg = Cfg;
            return new SettingItem[]
            {
                new Heading(AppsTitle(page)),
                new Note(AppsHint(page)),
                new SettingItem.Apps(page, id => host.AppsOf(page).Contains(id), id =>
                {
                    // A config that names no apps shows the page's favourites (Tizen has no default ids): the first
                    // change starts from them, as Android's starts from its default packages.
                    var refs = cfg.Obj(page).ContainsKey("apps") ? cfg.Apps(page) : host.AppsOf(page).Select(a => new AppRef(a)).ToList();
                    var existing = refs.FirstOrDefault(r => r.Pkg == id);
                    if (existing != null) refs.Remove(existing); else refs.Add(new AppRef(id));
                    cfg.SetApps(page, refs);
                    return existing == null;
                }),
            };
        }

        // ---- Quellen -----------------------------------------------------------------------------------------------

        /// <summary>External sources: one switch per source (shown or hidden); consoles appear on Spielen.</summary>
        static IReadOnlyList<SettingItem> Sources(ISettingsHost host)
        {
            var cfg = Cfg;
            var outp = new List<SettingItem> { new Heading(T("settings.sources.title")), new Note(T("settings.sources.note")) };
            var all = cfg.Sources();
            if (all.Count == 0) outp.Add(new Note(T("settings.sources.none")));
            foreach (var c in all)
            {
                var id = c.Id;
                int colon = c.Source.IndexOf(':');
                var input = c.Source.Length > 0 ? (colon >= 0 ? c.Source.Substring(colon + 1) : c.Source) : T("settings.sources.input_unknown");
                var wakes = c.Wake.Length > 0 ? " · " + T("settings.sources.wakes", HomeRepo.Name(c.Wake)) : "";
                outp.Add(new Toggle(c.Name, ExternalSource.CategoryName(c.Category) + " · " + input + wakes,
                    () => cfg.Sources().FirstOrDefault(s => s.Id == id)?.Enabled ?? false, on =>
                    {
                        var list = cfg.Sources();
                        foreach (var s in list) if (s.Id == id) s.Enabled = on;
                        cfg.SetSources(list);
                    }));
            }
            // Which Home device wakes a source (a console that the TV cannot wake) is chosen on the phone, like Zuhause's scenes.
            if (all.Count > 0 && HomeRepo.Ready())
                outp.Add(new SettingItem.Action(T("settings.sources.wake"), () => host.Open(Routes.PhoneAt(WebSetup.AnchorWake)), T("settings.sources.wake_sub")));
            return outp;
        }

        // ---- Zuhause -----------------------------------------------------------------------------------------------

        /// <summary>
        /// Start's weather (one of the home's weather entities, config home.weather; „Automatisch“ = the first; Android
        /// ebf7e69: the tiles are gone), Start's weather pictures — the default set or the own ones (uploaded on the phone
        /// page, which OK opens), and the way back to the defaults while there are own ones — and the scenes of the Home
        /// page: OK twice removes one; choosing new ones is easier on the phone. Which own pictures exist is read off the UI
        /// thread (<see cref="WeatherArt.Refresh"/>), the home's weather entities are asked like its rooms
        /// (<see cref="HomeRepo.Weathers"/>): the rows show the last reading and follow a new one.
        /// </summary>
        static IReadOnlyList<SettingItem> Home(ISettingsHost host)
        {
            var cfg = Cfg;
            int own = WeatherArt.Shown.Count;
            WeatherArt.Refresh(host.Changed);
            var outp = new List<SettingItem>
            {
                new Heading(T("settings.home.section")),
                new SettingItem.Action(T("settings.home.phone"), () => host.Open(Routes.PhoneAt(WebSetup.AnchorHome)), T("settings.home.phone_sub")),
            };
            if (HomeRepo.Ready())
            {
                // The home's weather entities as asked last; a new answer rebuilds the category (a cached one equals it).
                var known = HomeRepo.KnownWeathers;
                HomeRepo.Weathers(list => { if (!list.Select(e => e.Id).SequenceEqual(known.Select(e => e.Id))) host.Changed(); });
                var chosen = cfg.HomeWeather;
                var options = new List<(string, string)> { ("", T("settings.home.weather_auto")) };
                options.AddRange(known.Select(e => (e.Id, e.Name)));
                if (chosen.Length > 0 && known.All(e => e.Id != chosen)) options.Add((chosen, HomeRepo.Name(chosen)));
                outp.Add(new SettingItem.Choice(T("settings.home.weather"), options, () => cfg.HomeWeather, v => cfg.HomeWeather = v));
            }
            outp.Add(
                new SettingItem.Action(T("weather.art.title"), () => host.Open(Routes.PhoneAt(WebSetup.AnchorWeather)), T("weather.art.hint"),
                    own > 0 ? T("weather.art.own", own) : T("weather.art.default")));
            if (own > 0)
                outp.Add(new SettingItem.Action(T("weather.art.reset"), () =>
                {
                    var dir = PluginRegistry.DataDir;
                    Bg.Io.StartNew(() => WeatherArt.Remove(dir)).ContinueWith(_ => WeatherArt.Refresh(host.Changed));
                }, chevron: false));
            var scenes = cfg.HomeScenes();
            if (scenes.Count > 0) outp.Add(new Heading(T("settings.home.scenes")));
            foreach (var sc in scenes)
            {
                var entity = sc.Entity;
                outp.Add(new Removable(sc.Label, sc.Entity, () => cfg.SetHomeScenes(cfg.HomeScenes().Where(s => s.Entity != entity).ToList())));
            }
            return outp;
        }

        // ---- Dienste & Zugänge -------------------------------------------------------------------------------------

        /// <summary>
        /// Plugins with their status (OK sets one up: login, pairing) and the last read-only check's answer, Tizen's
        /// „Dienste prüfen“, the switches of the control API and the paired API clients.
        /// </summary>
        static IReadOnlyList<SettingItem> Services(ISettingsHost host)
        {
            var outp = new List<SettingItem> { new Heading(T("settings.cat.services")) };
            foreach (var a in Accounts())
            {
                // Not ready: the reason as the second line; ready: the last check's answer and when a login runs out
                // (Spotify every 6 months, PlayStation about every 2). "Einrichten" only where OK opens a setup.
                var sub = a.Ready ? Join(ServiceChecks.Of(a.Id), a.Line) : a.Line;
                var value = a.Ready ? T("common.ready") : a.Route != null ? T("settings.services.set_up") : "";
                var route = a.Route;
                outp.Add(new SettingItem.Action(a.Name, route == null ? (System.Action)null : () => host.Open(route), sub, value, chevron: route != null));
            }
            outp.Add(new SettingItem.Action(T("settings.check_services"), () => ServiceChecks.Run(host.Changed), chevron: false));
            outp.AddRange(OutsideControl());
            outp.Add(new Heading(T("settings.cat.clients")));
            outp.Add(new Note(T("settings.clients.note")));
            var list = ApiStore.Clients();
            if (list.Count == 0) outp.Add(new Note(T("settings.clients.none")));
            foreach (var c in list)
            {
                var id = c.Id;
                outp.Add(new Removable(c.Name, T("settings.clients.since", I18n.Date(c.Created)), () => ApiStore.RemoveClient(id)));
            }
            return outp;
        }

        static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + " · " + b;

        /// <summary>
        /// One service as the account lists show it (Einstellungen → Dienste &amp; Zugänge, Profil; Android's Account):
        /// [Line] the whole state (not ready: why; ready: when its login runs out, else ""), [Short] the state alone for a
        /// list row („Nicht eingerichtet“, „Anmeldung läuft in 12 Tagen ab“, „Verbunden“), [Route] where OK sets it up (its
        /// guided flow, else its section of the phone page; <see cref="Routes.SetupOrNull"/>), null: nothing to set up.
        /// </summary>
        public sealed class Account
        {
            public readonly string Id, Name, Line, Short, Route;
            public readonly bool Ready;

            public Account(string id, string name, bool ready, string line, string shortText, string route)
            {
                Id = id; Name = name; Ready = ready; Line = line; Short = shortText; Route = route;
            }
        }

        /// <summary>Every plugin as an <see cref="Account"/>, in the registry's order (Android's accounts(); no tunnel on a TV).</summary>
        public static IReadOnlyList<Account> Accounts() => PluginRegistry.All.Select(p =>
        {
            var st = p.Status();
            var route = Routes.SetupOrNull(p);
            var login = st.Ready ? LoginLine(p) : "";
            var shortText = st.Ready ? (login.Length > 0 ? login : T("profile.connected"))
                : st.Short ?? (route != null ? T("plugin.short.not_set_up") : T("profile.not_ready"));
            return new Account(p.Id, p.Name, st.Ready, st.Ready ? login : st.Text, shortText, route);
        }).ToList();

        /// <summary>
        /// Steuerung von aussen (docs/api.md → Switching the API off): the REST API and the MCP server, each on or off at
        /// once; off, the second line says what stops. The phone page stays on and paired clients keep their tokens.
        /// </summary>
        static IReadOnlyList<SettingItem> OutsideControl()
        {
            var cfg = Cfg;
            return new SettingItem[]
            {
                new Heading(T("settings.outside.heading")),
                new Note(T("settings.outside.note")),
                new Toggle(T("settings.outside.rest"), "", () => cfg.ApiRest, v => cfg.ApiRest = v,
                    // Tizen's words: on a TV no Samsung app reads Navi's API (Android's line names it).
                    on => on ? T("settings.outside.rest_on_tv") : T("settings.outside.rest_off_tv")),
                new Toggle(T("settings.outside.mcp"), "", () => cfg.ApiMcp, v => cfg.ApiMcp = v,
                    on => on ? T("settings.outside.mcp_on") : T("settings.outside.mcp_off")),
            };
        }

        /// <summary>
        /// "Anmeldung läuft in 12 Tagen ab" for a service whose login runs out (IMusicService/IGameService.LoginExpires),
        /// else "" (the lists of services: Dienste &amp; Zugänge, Profil).
        /// </summary>
        public static string LoginLine(IPlugin p)
        {
            var at = (p as IMusicService)?.LoginExpires() ?? (p as IGameService)?.LoginExpires();
            if (at == null) return "";
            var days = (long)Math.Floor((at.Value - Clock.NowMs) / 86_400_000.0);
            if (days < 0) return T("settings.services.login_expired");
            if (days == 0) return T("settings.services.login_today");
            if (days == 1) return T("settings.services.login_day");
            return T("settings.services.login_days", days);
        }

        // ---- System ------------------------------------------------------------------------------------------------

        /// <summary>
        /// Navi's version with its build date; the system under it (owner 2026-12-05, Android d24b38f: „Tizen 5.0 · Build
        /// vom …“, the TV, the kernel's version and build date; Tizen has no security patch level); the API and MCP
        /// addresses, the TLS fingerprint (clients pin it), the developer server; Entwicklung; the open-source parts. The
        /// API's and the platform's values are the host's last reading (files, the system and the network off the UI thread).
        /// </summary>
        static IReadOnlyList<SettingItem> SystemRows(ISettingsHost host)
        {
            var p = host.Platform();
            var api = host.Api;
            var off = api == null || api.Running ? "" : "  (" + T("settings.info.api_off") + ")";
            var baseUrl = api?.BaseUrl ?? "";
            var fp = api?.Fingerprint ?? "";
            var outp = new List<SettingItem>
            {
                new Heading(T("settings.section.navi")),
                new Info(T("settings.info.version"), Built("Navi " + NaviVersion.Value, NaviVersion.BuiltMs)),
                new Heading(T("settings.section.tizen")),
                new Info(T("settings.info.version"), Built(p.Os, p.OsBuilt)),
                new Info(T("settings.info.tv"), host.Tv),
            };
            // Android's „Sicherheitspatch“ row (p.Patch) has no Tizen counterpart: the TV names no patch level.
            outp.AddRange(new SettingItem[]
            {
                new Info(T("settings.info.kernel"), p.Kernel != null ? Built(p.Kernel, p.KernelBuilt) : T("settings.info.unknown")),
                new Heading(T("settings.section.api")),
                new Info(T("settings.info.api"), baseUrl.Length > 0 ? baseUrl + "/api/v1" + off : ""),
                new Info(T("settings.info.mcp"), baseUrl.Length > 0 ? baseUrl + "/mcp" + off : ""),
                // The fingerprint may break after any colon (zero-width spaces), not inside a byte.
                new Info(T("settings.info.tls"), fp.Length > 0 ? fp.Replace(":", ":​") : T("settings.info.no_tls"), stacked: true),
                new Info(T("settings.info.server"), host.DeveloperServer),
            });
            outp.AddRange(Development());
            outp.AddRange(Licenses(host));
            return outp;
        }

        /// <summary>„Navi 0.2.0 · Build vom 5.12.2026“: a version with its build date ([at] epoch ms; null: not known).</summary>
        static string Built(string version, long? at) =>
            at.HasValue ? T("settings.info.built", version, I18n.Date(at.Value)) : T("settings.info.built_unknown", version);

        /// <summary>
        /// Entwicklung (Android's development(): debug/DevTools, off by default): Navi's performance overlay. Android's
        /// redrawn areas and HWUI's overdraw view are platform-specific.
        /// </summary>
        static IReadOnlyList<SettingItem> Development() => new SettingItem[]
        {
            new Heading(T("settings.section.development")),
            new Toggle(T("settings.debug.perf"), T("settings.debug.perf_sub"), () => Cfg.DebugPerfOverlay, v => Cfg.DebugPerfOverlay = v),
        };

        /// <summary>
        /// Navi's own licence and what it ships of others' open source, one line each (owner 2026-11-28: MIT for both apps,
        /// the list complete; Android 24561b6): Navi (MIT), the icons (Material Symbols, Apache-2.0: res/images/icon_*.png),
        /// the host's (the Roboto font, OFL), then each plugin's; the texts in res/licenses/navi.txt. The last section, so the
        /// panel shows it whole with the last row in focus.
        /// </summary>
        static IReadOnlyList<SettingItem> Licenses(ISettingsHost host) =>
            new SettingItem[] { new Heading(T("settings.info.licenses")) }.Concat(LicenseLines(host).Select(l => (SettingItem)new Note(l))).ToList();

        static IReadOnlyList<string> LicenseLines(ISettingsHost host) =>
            new[] { T("settings.licenses.navi"), T("settings.licenses.icons") }.Concat(host.Licenses).Concat(PluginRegistry.All.SelectMany(p => p.Licenses)).ToList();
    }
}
