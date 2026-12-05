using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Settings;
using Navi.Core.Util;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// The settings model (P17; Android's settings/ has no JVM test): every category builds with fake hosts (with and
/// without licences), its headings without building equal the built ones, the Android box's rows are absent and Tizen's
/// own rows present, and the rows act on the config, the host and the API store.
/// </summary>
static class SettingsChecks
{
    /// <summary>After RegistryChecks: the registry, its config and the secrets must be there.</summary>
    const int Order = 1;

    sealed class FakeSettingsHost : ISettingsHost
    {
        public readonly List<string> Opened = new List<string>(), Played = new List<string>();
        public int Calls, MusicChanges, Changes;
        public IReadOnlyList<string> Licenses { get; set; } = new[] { "Roboto (OFL-1.1)" };
        public string Tv => "Samsung";
        /// <summary>The system under Navi (SystemRows sets it; the default: nothing known beyond the name).</summary>
        public Navi.Core.Settings.Platform PlatformNow = new Navi.Core.Settings.Platform("Tizen 5.0", null, null, null, null);
        public Navi.Core.Settings.Platform Platform() => PlatformNow;
        public ApiState Api { get; set; }
        public string DeveloperServer => "listening on 8765";
        /// <summary>The favourites a page shows while the config names no apps (Apps.ForPage finds them by name on the TV).</summary>
        public IReadOnlyList<string> Favourites = new[] { "fav.netflix", "fav.youtube" };
        public IReadOnlyList<string> AppsOf(string page) =>
            PluginRegistry.Config.Obj(page).ContainsKey("apps") ? PluginRegistry.Config.Apps(page).Select(a => a.Pkg).ToList() : Favourites;
        public void Open(string key) => Opened.Add(key);
        public void PlaySound(string name) => Played.Add(name);
        public void FairyCall() => Calls++;
        public void MusicVolumeChanged() => MusicChanges++;
        public void Changed() => Changes++;
        public int Restarts;
        public void Restart() => Restarts++;
    }

    /// <summary>A game account whose login runs out at [Expires] (PlayStation's NPSSO, about every two months).</summary>
    sealed class ExpiringAccount : GameServiceBase
    {
        public long? Expires;
        public override string Id => "expiring";
        public override string Name => "PlayStation";
        public override PluginStatus Status() => new PluginStatus(true, "");
        public override IReadOnlyList<string> SourceIds => new[] { "ps5" };
        public override long? LoginExpires() => Expires;
        public override Task<IReadOnlyList<PlayedTitle>> Recent(int limit = 12) => Task.FromResult<IReadOnlyList<PlayedTitle>>(new PlayedTitle[0]);
    }

    static void Run()
    {
        using (var b = new ContentBench())
        {
            if (!b.Ready) return;
            Categories();
            Platform();
            General();
            Areas();
            Look();
            Sounds();
            Watch();
            Sources(b);
            Home();
            Services(b);
            SystemRows();
            Login();
        }
    }

    static IReadOnlyList<SettingItem> Items(ISettingsHost host, string id) => SettingsModel.Categories(host).Single(c => c.Id == id).Items();

    static IEnumerable<string> Labels(IEnumerable<SettingItem> items) => items.Select(i =>
        i is SettingItem.Toggle t ? t.Label : i is SettingItem.Choice c ? c.Label : i is SettingItem.Slider s ? s.Label :
        i is SettingItem.Action a ? a.Label : i is SettingItem.Removable r ? r.Label : i is SettingItem.Info n ? n.Label :
        i is SettingItem.Heading h ? h.Text : i is SettingItem.Note o ? o.Text : "");

    static T Find<T>(IEnumerable<SettingItem> items, string label) where T : SettingItem =>
        items.OfType<T>().FirstOrDefault(i => Labels(new[] { (SettingItem)i }).Single() == label);

    /// <summary>The order, the API's list, and each category's headings as the builder writes them, with and without licences.</summary>
    static void Categories()
    {
        var full = new FakeSettingsHost();
        Eq(string.Join(",", SettingsModel.Ids), string.Join(",", SettingsModel.Categories(full).Select(c => c.Id)), "settings: the categories in Android's order");
        Eq(string.Join(",", SettingsModel.Ids), string.Join(",", ApiActions.Categories), "settings: the API's navigate categories are the model's");
        Eq("settings,auto_awesome,volume_up,play_arrow,music_note,apps,input,home,api,info",
            string.Join(",", SettingsModel.Categories(full).Select(c => c.Icon)), "settings: Android's icons");
        var hosts = new (string name, FakeSettingsHost host)[]
        {
            ("full", full),
            ("bare", new FakeSettingsHost { Licenses = new string[0] }),
        };
        foreach (var (name, host) in hosts)
            foreach (var c in SettingsModel.Categories(host))
            {
                var items = c.Items();
                True(items.Count > 0, $"settings {name}/{c.Id}: builds");
                Eq(string.Join("|", c.Headings()), string.Join("|", SettingsCategory.HeadingsOf(items)), $"settings {name}/{c.Id}: headings() = the built headings");
                True(items[0] is SettingItem.Heading, $"settings {name}/{c.Id}: starts with a heading");
            }
    }

    /// <summary>The Android box's rows are left out; Tizen's own rows are in.</summary>
    static void Platform()
    {
        var host = new FakeSettingsHost();
        var all = SettingsModel.Categories(host).SelectMany(c => c.Items()).ToList();
        var labels = new HashSet<string>(Labels(all));
        foreach (var key in new[]
        {
            "settings.menu_key", "settings.power_on", "settings.section.box", "settings.home_app", "share.install_other",
            "settings.section.android", "settings.setup.android_settings", "settings.setup.developer_options",
            "settings.debug.dirty", "settings.debug.overdraw", "settings.watch.player", "settings.tunnel.heading",
            "settings.restart_now", "settings.nav.label", "settings.theme.label", "settings.background.picture",
        })
            True(!labels.Contains(T(key)), "settings: no Android row " + key);
        foreach (var key in new[]
        {
            "settings.check_services", "settings.info.tv", "settings.info.server",
            "settings.info.licenses", "settings.restart_needed",
        })
            True(labels.Contains(T(key)), "settings: Tizen's row " + key);
        True(all.All(i => !(i is SettingItem.Apps a) || a.Page == "apps" || a.Page == "music"), "settings: app lists for Apps and Musik");
    }

    static void General()
    {
        var cfg = PluginRegistry.Config;
        var host = new FakeSettingsHost();
        var items = Items(host, "general");
        var lang = Find<SettingItem.Choice>(items, T("settings.language.label"));
        Eq("", lang?.Options[0].Value, "general: Auto first");
        Eq(I18n.Languages.Count + 1, lang?.Options.Count, "general: every bundle by its own name");
        var note = items.OfType<SettingItem.Note>().Single(n => n.Text == T("settings.restart_needed"));
        var old = cfg.Language;
        cfg.Language = I18n.Language;
        Eq(false, note.Visible(), "general: no restart note while the language is the loaded one");
        var other = I18n.Languages.FirstOrDefault(l => l != I18n.Language);
        if (other != null)
        {
            lang.Set(other);
            Eq(other, cfg.Language, "general: the choice writes ui.language");
            Eq(true, note.Visible(), "general: the note says it applies after a restart");
        }
        cfg.Language = "xx";
        Eq("", lang.Get(), "general: a language without a bundle reads as Auto");
        cfg.Language = old;

        var style = Find<SettingItem.Choice>(items, T("settings.start_style.label"));
        Eq("design,cards,fullscreen", string.Join(",", style?.Options.Select(o => o.Value) ?? new string[0]), "general: Start's three looks");
        var oldStyle = cfg.StartStyle;
        cfg.StartStyle = "pills";
        Eq("design", style.Get(), "general: another value reads as the art cards");
        style.Set("cards");
        Eq("cards", cfg.StartStyle, "general: the look written (ui.startStyle)");
        Eq(T("settings.start_style.cards_sub"), style.Describe("cards"), "general: the look's own line");
        True(Items(host, "general").OfType<SettingItem.Order>().Any(), "general: Start's cards offered with the cards");
        style.Set("fullscreen");
        Eq("fullscreen", style.Get(), "general: the full-screen Start is a look of its own (Vollbild)");
        Eq(T("settings.start_style.fullscreen_sub"), style.Describe("fullscreen"), "general: Vollbild's own line");
        True(!Items(host, "general").OfType<SettingItem.Order>().Any(), "general: no Start cards row with the full-screen Start");
        cfg.StartStyle = oldStyle;

        Find<SettingItem.Action>(items, T("settings.setup.wizard"))?.Run();
        Find<SettingItem.Action>(items, T("phone.title"))?.Run();
        Eq(Routes.Wizard + "," + Routes.Phone, string.Join(",", host.Opened), "general: the wizard and the phone page open");

        // „Beispielinhalte“ (Android d5f0b20): only while the demo is on, so it can be switched off here.
        bool demo = cfg.Demo;
        cfg.Demo = false;
        True(!Labels(Items(host, "general")).Contains(T("settings.demo")), "general: no demo row while the demo is off");
        cfg.Demo = true;
        var demoRow = Find<SettingItem.Toggle>(Items(host, "general"), T("settings.demo"));
        True(demoRow != null && demoRow.Get(), "general: the demo row while it is on");
        demoRow?.Set(false);
        True(!cfg.Demo, "general: the row switches ui.demo off");
        cfg.Demo = demo;
    }

    /// <summary>Allgemein → Bereiche (Android's AreasRowsTest): one switch per area, written to `ui.navHide`.</summary>
    static void Areas()
    {
        var hidden = new List<string>();
        var rows = SettingsModel.Areas(() => hidden, v => hidden = v);
        Eq(T("settings.section.areas"), (rows[0] as SettingItem.Heading)?.Text, "areas: the heading");
        True(rows[1] is SettingItem.Note, "areas: the note");
        var toggles = rows.OfType<SettingItem.Toggle>().ToList();
        Eq(string.Join(",", new[] { "watch.tab.live", "watch.tab.movies", "watch.tab.series", "watch.tab.requests", "nav.music", "nav.play", "nav.apps", "nav.home" }.Select(k => T(k))),
            string.Join(",", toggles.Select(t => t.Label)), "areas: Ansehen's sections, then the pages; no Für dich (a tab of Filme and Serien), no Start, no Einstellungen");
        var live = toggles.Single(t => t.Label == T("watch.tab.live"));
        True(live.Get(), "areas: on while not hidden");
        live.Set(false);
        Eq("live", string.Join(",", hidden), "areas: off writes ui.navHide");
        toggles.Single(t => t.Label == T("nav.play")).Set(false);
        Eq("live,play", string.Join(",", hidden), "areas: in order");
        live.Set(true);
        Eq("play", string.Join(",", hidden), "areas: on takes it out again");
        Eq(Nav.Get("live").Available() ? T("settings.areas.in_watch") : T("settings.areas.no_live"), live.Subtitle(),
            "areas: a section's line, or why it does not exist");
        Eq(Nav.Get("movies").Available() ? T("settings.areas.in_watch") : T("settings.areas.no_library"),
            toggles.Single(t => t.Label == T("watch.tab.movies")).Subtitle(), "areas: a section's line");
        Eq("", toggles.Single(t => t.Label == T("nav.apps")).Subtitle(), "areas: Apps is a page (Android 1f2ae65): no line");
        Eq("", toggles.Single(t => t.Label == T("nav.home")).Subtitle(), "areas: a page has none");
        // The real config: the row writes ui.navHide there, and the model follows.
        var cfg = PluginRegistry.Config;
        var old = cfg.NavHidden;
        var row = Items(new FakeSettingsHost(), "general").OfType<SettingItem.Toggle>().Single(t => t.Label == T("nav.home"));
        row.Set(false);
        True(cfg.NavHidden.Contains("home") && !Nav.Available(Nav.Get("home"), cfg), "areas: Zuhause switched off in the config");
        row.Set(true);
        True(!cfg.NavHidden.Contains("home") && Nav.Available(Nav.Get("home"), cfg), "areas: and on again");
        cfg.NavHidden = old;
    }

    static void Look()
    {
        var cfg = PluginRegistry.Config;
        var host = new FakeSettingsHost();
        var items = Items(host, "look");
        Eq(T("settings.section.design") + "|" + T("settings.section.fairy"), string.Join("|", items.OfType<SettingItem.Heading>().Select(h => h.Text)),
            "look: Design, then the fairy (Android f542272)");
        var motion = Find<SettingItem.Choice>(items, T("settings.fairy.motion"));
        var old = cfg.FairyLively;
        motion.Set("calm");
        Eq(false, cfg.FairyLively, "look: Ruhig writes fairy.lively");
        Eq("calm", motion.Get(), "look: and reads it");
        cfg.FairyLively = old;

        // The design: every design offered; the same one again restarts nothing, another one saves and restarts at once (7da59ec).
        var oldDesign = cfg.Design;
        var fairyOn = cfg.FairyEnabled;
        var oldMode = cfg.DesignMode;
        var design = Find<SettingItem.Choice>(items, T("settings.design.label"));
        Eq(string.Join(",", Navi.Core.Theming.Designs.All.Select(d => d.Id)), string.Join(",", design.Options.Select(o => o.Value)), "look: every design");
        design.Set(cfg.Design);
        Eq(0, host.Restarts, "look: the design shown restarts nothing");
        cfg.Design = Navi.Core.Theming.Designs.Clear;
        Eq(null, Find<SettingItem.Choice>(Items(host, "look"), T("settings.design.mode")), "look: Klar has no brightness");
        Find<SettingItem.Choice>(Items(host, "look"), T("settings.design.label")).Set(Navi.Core.Theming.Designs.Focus);
        Eq(Navi.Core.Theming.Designs.Focus, cfg.Design, "look: Fokus is saved");
        Eq(1, host.Restarts, "look: and Navi restarts");
        var mode = Find<SettingItem.Choice>(Items(host, "look"), T("settings.design.mode"));
        Eq("dark,light", string.Join(",", mode.Options.Select(o => o.Value)), "look: Fokus's brightness");
        mode.Set(Navi.Core.Theming.Designs.Light);
        Eq(Navi.Core.Theming.Designs.Light, cfg.DesignMode, "look: Hell is saved");
        Eq(2, host.Restarts, "look: and Navi restarts");
        cfg.Design = oldDesign;
        cfg.DesignMode = oldMode;
        if (cfg.FairyEnabled != fairyOn) cfg.FairyEnabled = fairyOn;
    }

    static void Sounds()
    {
        var cfg = PluginRegistry.Config;
        var host = new FakeSettingsHost();
        var items = Items(host, "sounds");
        bool effects = cfg.SoundEffects, call = cfg.SoundCall;
        int music = cfg.MusicVolume;
        Find<SettingItem.Toggle>(items, T("settings.sounds.effects")).Set(false);
        Eq(false, cfg.SoundEffects, "sounds: effects off written");
        Eq("select", host.Played.LastOrDefault(), "sounds: the click with the new setting");
        var slider = Find<SettingItem.Slider>(items, T("settings.sounds.music_volume"));
        Eq(5, slider.Step, "sounds: 5 % steps");
        slider.Set(35);
        Eq(35, cfg.MusicVolume, "sounds: music volume written");
        Eq(1, host.MusicChanges, "sounds: a playing loop follows");
        cfg.SoundCall = false;
        Find<SettingItem.Toggle>(items, T("settings.sounds.call")).Set(true);
        Eq(1, host.Calls, "sounds: switching the call on calls");
        cfg.SoundEffects = effects;
        cfg.SoundCall = call;
        cfg.MusicVolume = music;
        bool fairy = cfg.FairyEnabled;
        cfg.FairyEnabled = false;
        Eq(T("settings.sounds.call_fairy_off"), Find<SettingItem.Toggle>(Items(host, "sounds"), T("settings.sounds.call")).Subtitle(), "sounds: the call needs the fairy");
        cfg.FairyEnabled = fairy;
    }

    static void Watch()
    {
        var cfg = PluginRegistry.Config;
        var items = Items(new FakeSettingsHost(), "watch");
        var audio = Find<SettingItem.Choice>(items, T("settings.watch.audio_language"));
        Eq("," + string.Join(",", Navi.Core.Player.Langs.Choices), string.Join(",", audio?.Options.Select(o => o.Value) ?? new string[0]), "watch: Original, then the languages");
        Eq(T("settings.watch.language.original_sub"), audio.Describe(""), "watch: what Original means");
        var mode = Find<SettingItem.Choice>(items, T("settings.watch.subtitle_mode"));
        Eq("default,always,forced,off", string.Join(",", mode.Options.Select(o => o.Value)), "watch: the subtitle modes");
        var oldMode = cfg.SubtitleMode;
        mode.Set("forced");
        Eq("forced", cfg.SubtitleMode, "watch: the mode written");
        cfg.SubtitleMode = oldMode;
        True(!items.OfType<SettingItem.Apps>().Any(), "watch: no app list (Apps is a page of its own, Android 1f2ae65)");
        var apps = Items(new FakeSettingsHost(), "music").OfType<SettingItem.Apps>().Single();
        var named = cfg.Obj("music").ContainsKey("apps");
        var original = cfg.Apps("music");
        cfg.Patch(new Dictionary<string, object> { ["music"] = new Dictionary<string, object> { ["apps"] = null } });
        Eq(true, apps.IsOn("fav.youtube"), "music apps: no apps configured, the favourites the page shows are on");
        Eq(false, apps.Toggle("fav.netflix"), "music apps: OK on a favourite removes it");
        Eq("fav.youtube", string.Join(",", cfg.Apps("music").Select(a => a.Pkg)), "music apps: the first change starts from the favourites");
        cfg.SetApps("music", new List<AppRef> { new AppRef("fav.youtube") });
        Eq(false, apps.IsOn("fav.netflix"), "music apps: a configured list is the page's");
        Eq(true, apps.Toggle("check.app"), "music apps: OK adds");
        Eq(true, apps.IsOn("check.app"), "music apps: on");
        Eq("fav.youtube,check.app", string.Join(",", cfg.Apps("music").Select(a => a.Pkg)), "music apps: added at the end");
        Eq(false, apps.Toggle("check.app"), "music apps: OK again removes");
        Eq("fav.youtube", string.Join(",", cfg.Apps("music").Select(a => a.Pkg)), "music apps: back as before");
        if (named) cfg.SetApps("music", original);
        else cfg.Patch(new Dictionary<string, object> { ["music"] = new Dictionary<string, object> { ["apps"] = null } });

        // Einstellungen → Apps (Android 1f2ae65): every app on; OK hides it from the Apps page and brings it back.
        var page = Items(new FakeSettingsHost(), SettingsModel.AppsPage).OfType<SettingItem.Apps>().Single();
        var hiddenBefore = cfg.AppsHidden;
        Eq(true, page.IsOn("check.page"), "apps page: an app is on");
        Eq(false, page.Toggle("check.page"), "apps page: OK hides it");
        True(cfg.AppsHidden.Contains("check.page") && !page.IsOn("check.page"), "apps page: hidden in apps.hidden");
        Eq(true, page.Toggle("check.page"), "apps page: OK again shows it");
        Eq(string.Join(",", hiddenBefore), string.Join(",", cfg.AppsHidden), "apps page: back as before");
    }

    static void Sources(ContentBench b)
    {
        var cfg = PluginRegistry.Config;
        var host = new FakeSettingsHost();
        var items = Items(host, "sources");
        var ps5 = Find<SettingItem.Toggle>(items, "PlayStation 5");
        Eq(ExternalSource.CategoryName("console") + " · HDMI3 · " + T("settings.sources.wakes", HomeRepo.Name("button.wake")), ps5?.Sub,
            "sources: category, input and what wakes it");
        Eq(ExternalSource.CategoryName("console") + " · " + T("settings.sources.input_unknown"), Find<SettingItem.Toggle>(items, "Nintendo Switch")?.Sub,
            "sources: an input not known yet");
        ps5.Set(false);
        Eq(false, cfg.Sources().Single(s => s.Id == "ps5").Enabled, "sources: hidden");
        Eq(false, ps5.Get(), "sources: reads it");
        ps5.Set(true);
        var wake = Find<SettingItem.Action>(items, T("settings.sources.wake"));
        True(wake != null, "sources: Aufwecken with a home");
        wake?.Run();
        Eq(Routes.PhoneAt(WebSetup.AnchorWake), host.Opened.LastOrDefault(), "sources: Aufwecken opens the phone page's wake section");
    }

    static void Home()
    {
        var cfg = PluginRegistry.Config;
        var host = new FakeSettingsHost();
        var keep = cfg.HomeScenes();
        cfg.SetHomeScenes(new List<HomeScene> { new HomeScene { Label = "Kino", Icon = "movie", Entity = "scene.kino" },
            new HomeScene { Label = "Licht aus", Icon = "light", Entity = "script.aus" } });
        var items = Items(host, "home");
        var scenes = cfg.HomeScenes();
        Eq(scenes.Count, items.OfType<SettingItem.Removable>().Count(), "home: every scene (no tiles any more)");
        // Start's weather (Android ebf7e69) while a home is ready: „Automatisch“ (the home's first) or one of its weather entities.
        var weather = items.OfType<SettingItem.Choice>().FirstOrDefault(c => c.Label == T("settings.home.weather"));
        Eq(HomeRepo.Ready(), weather != null, "home: „Wetter auf der Startseite“ with a ready home");
        if (weather != null) Eq(("", T("settings.home.weather_auto")), (weather.Options[0].Value, weather.Options[0].Label), "home: Automatisch first");
        var first = items.OfType<SettingItem.Removable>().First();
        Eq(scenes[0].Entity, first.Sub, "home: the entity as the second line");
        first.Remove();
        Eq(scenes.Count - 1, cfg.HomeScenes().Count, "home: removed");
        True(cfg.HomeScenes().All(t => t.Entity != scenes[0].Entity), "home: that one");
        cfg.SetHomeScenes(keep);
        Find<SettingItem.Action>(items, T("settings.home.phone")).Run();
        Eq(Routes.PhoneAt(WebSetup.AnchorHome), host.Opened.LastOrDefault(), "home: Am Handy anpassen");
    }

    static void Services(ContentBench b)
    {
        var host = new FakeSettingsHost();
        var items = Items(host, "services");
        var plugins = PluginRegistry.All.Select(p => p.Name).ToList();
        var rows = items.OfType<SettingItem.Action>().Take(plugins.Count).ToList();
        Eq(string.Join(",", plugins), string.Join(",", rows.Select(r => r.Label)), "services: one row per plugin");
        Eq("jellyfin,homeassistant,samsungtv,spotify,psn,nintendo,swisscomtv,seerr", string.Join(",", PluginRegistry.All.Select(p => p.Id)),
            "services: Android's order (no Navi box: Tizen is standalone)");
        foreach (var p in PluginRegistry.All)
        {
            var row = rows.Single(r => r.Label == p.Name);
            var route = Routes.SetupOrNull(p);
            Eq(route != null, row.Chevron, "services: " + p.Id + " chevron where a setup opens");
            if (!p.Status().Ready) Eq(route != null ? T("settings.services.set_up") : "", row.Value, "services: " + p.Id + " Einrichten");
        }
        Eq(T("settings.check_services"), items.OfType<SettingItem.Action>().ElementAt(plugins.Count).Label, "services: „Dienste prüfen“ after the plugins");
        // One accounts rule for Dienste & Zugänge and Profil (Android 69c942f, SettingsModel.accounts): the state in a few
        // words for list rows — the plugin's short state, „Nicht eingerichtet“ where a setup opens, else „Nicht bereit“;
        // a ready one „Verbunden“ or when its login runs out. No length cut of the whole status any more.
        var accounts = SettingsModel.Accounts();
        Eq(string.Join(",", PluginRegistry.All.Select(p => p.Id)), string.Join(",", accounts.Select(a => a.Id)), "accounts: every plugin, the registry's order");
        foreach (var a in accounts)
        {
            var p = PluginRegistry.Get(a.Id);
            var st = p.Status();
            var route = Routes.SetupOrNull(p);
            var login = SettingsModel.LoginLine(p);
            Eq(st.Ready ? (login.Length > 0 ? login : T("profile.connected")) : st.Short ?? (route != null ? T("plugin.short.not_set_up") : T("profile.not_ready")),
                a.Short, "accounts: " + a.Id + "'s state in a few words");
            Eq(st.Ready ? login : st.Text, a.Line, "accounts: " + a.Id + "'s whole state");
            Eq(route, a.Route, "accounts: " + a.Id + "'s setup");
            True(a.Short.Length > 0 && a.Short.Length <= 40, "accounts: " + a.Id + "'s short state is short: " + a.Short);
        }
        True(accounts.Any(a => !a.Ready && PluginRegistry.Get(a.Id).Status().Short != null), "accounts: a plugin that is not set up says so in its own short word");
        var check = Find<SettingItem.Action>(items, T("settings.check_services"));
        check.Run();
        b.Pump(() => host.Changes > 0, "services: the check's answers");

        var (id, _) = ApiStore.Mint("Settings check");
        var withClient = Items(host, "services").OfType<SettingItem.Removable>().SingleOrDefault(r => r.Label == "Settings check");
        True(withClient != null, "services: a paired client");
        True(withClient?.Sub.StartsWith(T("settings.clients.since", "").TrimEnd()) == true, "services: since when");
        withClient?.Remove();
        True(ApiStore.Clients().All(c => c.Id != id), "services: OK twice revokes it");
        var rest = Find<SettingItem.Toggle>(items, T("settings.outside.rest"));
        Eq(PluginRegistry.Config.ApiRest ? T("settings.outside.rest_on_tv") : T("settings.outside.rest_off_tv"), rest.Subtitle(), "services: REST's line per state (the TV's words: no Samsung app reads the API)");
    }

    static void SystemRows()
    {
        var host = new FakeSettingsHost();
        var items = Items(host, "system");
        var api = items.OfType<SettingItem.Info>().Single(i => i.Label == T("settings.info.api"));
        Eq("", api.Value, "system: no address before the first reading");
        host.Api = new ApiState("https://192.168.1.30:8770", "AB:CD", running: false);
        items = Items(host, "system");
        Eq("https://192.168.1.30:8770/api/v1  (" + T("settings.info.api_off") + ")", items.OfType<SettingItem.Info>().Single(i => i.Label == T("settings.info.api")).Value,
            "system: the address, and that the service is not running");
        var tls = items.OfType<SettingItem.Info>().Single(i => i.Label == T("settings.info.tls"));
        Eq("AB:​CD", tls.Value, "system: the fingerprint breaks after a colon");
        True(tls.Stacked, "system: the fingerprint below its label");
        host.Api = new ApiState("https://192.168.1.30:8770", "", running: true);
        Eq("https://192.168.1.30:8770/mcp", Items(host, "system").OfType<SettingItem.Info>().Single(i => i.Label == T("settings.info.mcp")).Value,
            "system: running, no note");
        Eq(host.Licenses[0], items.OfType<SettingItem.Note>().Last().Text, "system: the shipped parts' licences last");
        // Owner 2026-11-28 (Android 24561b6): the list is complete, the icons (Material Symbols, Apache-2.0) first, always.
        var notes = items.SkipWhile(i => !(i is SettingItem.Heading h && h.Text == T("settings.info.licenses"))).OfType<SettingItem.Note>().Select(n => n.Text).ToList();
        Eq(T("settings.licenses.navi") + "|" + T("settings.licenses.icons") + "|" + host.Licenses[0], string.Join("|", notes),
            "system: Open Source lists Navi's licence, the icons, then the font (owner 2026-11-28: MIT, the list complete)");
        Eq(T("settings.info.no_tls"), Items(host, "system").OfType<SettingItem.Info>().Single(i => i.Label == T("settings.info.tls")).Value,
            "system: no certificate yet");

        // P29: Entwicklung between Steuerung and Open Source (Android: after its Android section), the overlay's switch.
        var heads = items.OfType<SettingItem.Heading>().Select(h => h.Text).ToList();
        Eq(heads.IndexOf(T("settings.section.api")) + 1, heads.IndexOf(T("settings.section.development")), "system: Entwicklung after Steuerung");
        Eq(heads.IndexOf(T("settings.section.development")) + 1, heads.IndexOf(T("settings.info.licenses")), "system: Open Source last");
        var perf = Find<SettingItem.Toggle>(items, T("settings.debug.perf"));
        Eq(T("settings.debug.perf_sub"), perf?.Subtitle(), "system: Leistungsanzeige with Android's line");
        var cfg = PluginRegistry.Config;
        var was = cfg.DebugPerfOverlay;
        perf?.Set(!was);
        Eq(!was, cfg.DebugPerfOverlay, "system: the switch writes debug.perfOverlay");
        Eq(!was, perf?.Get(), "system: and reads it");
        cfg.DebugPerfOverlay = was;
        SystemVersions(host);
    }

    // Android d24b38f (owner 2026-12-05): System's sections Navi, the platform (Tizen), Steuerung, Entwicklung, Open
    // Source; the versions with their build dates, the kernel's; Tizen has no security patch level.
    static void SystemVersions(FakeSettingsHost host)
    {
        var heads = Items(host, "system").OfType<SettingItem.Heading>().Select(h => h.Text).ToList();
        Eq(string.Join("|", new[] { T("settings.section.navi"), T("settings.section.tizen"), T("settings.section.api"), T("settings.section.development"),
            T("settings.info.licenses") }), string.Join("|", heads), "system: Navi, Tizen, Steuerung, Entwicklung, Open Source");
        Eq(string.Join("|", heads), string.Join("|", SettingsModel.Categories(host).Single(c => c.Id == "system").Headings()),
            "system: the headings without building");
        List<string> Versions() => Items(host, "system").OfType<SettingItem.Info>().Where(i => i.Label == T("settings.info.version")).Select(i => i.Value).ToList();
        string Kernel() => Items(host, "system").OfType<SettingItem.Info>().Single(i => i.Label == T("settings.info.kernel")).Value;
        // The checks' own assembly carries no build time: Navi's date is unknown here.
        Eq(T("settings.info.built_unknown", "Navi " + NaviVersion.Value), Versions()[0], "system: Navi's version, its build date unknown without one");
        Eq(T("settings.info.built_unknown", "Tizen 5.0"), Versions()[1], "system: Tizen's version, no build date known");
        Eq(T("settings.info.unknown"), Kernel(), "system: the kernel unknown until read");
        Eq("Samsung", Items(host, "system").OfType<SettingItem.Info>().Single(i => i.Label == T("settings.info.tv")).Value, "system: the TV in the Tizen section");
        long built = Navi.Core.Settings.Platform.Ms(new DateTime(2019, 1, 16)), kernel = Navi.Core.Settings.Platform.Ms(new DateTime(2019, 1, 17));
        host.PlatformNow = new Navi.Core.Settings.Platform("Tizen 5.0", built, null, "Linux 4.1.10", kernel);
        Eq(T("settings.info.built", "Tizen 5.0", I18n.Date(built)), Versions()[1], "system: Tizen's version with its build date");
        Eq(T("settings.info.built", "Linux 4.1.10", I18n.Date(kernel)), Kernel(), "system: the kernel's version with its build date");
        host.PlatformNow = new Navi.Core.Settings.Platform("Tizen 5.0", null, built, "Linux 4.1.10", null);
        Eq(4, Items(host, "system").OfType<SettingItem.Info>().Count(i => i.Label != T("settings.info.api") && i.Label != T("settings.info.mcp") &&
            i.Label != T("settings.info.tls") && i.Label != T("settings.info.server")), "system: no security patch row on Tizen (Navi, Tizen, the TV, the kernel)");
        Eq(T("settings.info.built_unknown", "Linux 4.1.10"), Kernel(), "system: the kernel without a date");
        host.PlatformNow = new Navi.Core.Settings.Platform("Tizen 5.0", null, null, null, null);
    }

    static void Login()
    {
        var m = new ExpiringAccount();
        long now = Clock.NowMs, day = 86_400_000L;
        Eq("", SettingsModel.LoginLine(m), "login: none that runs out");
        m.Expires = now - day / 2;
        Eq(T("settings.services.login_expired"), SettingsModel.LoginLine(m), "login: expired");
        m.Expires = now + day / 2;
        Eq(T("settings.services.login_today"), SettingsModel.LoginLine(m), "login: today");
        m.Expires = now + day + day / 2;
        Eq(T("settings.services.login_day"), SettingsModel.LoginLine(m), "login: tomorrow");
        m.Expires = now + 12 * day + day / 2;
        Eq(T("settings.services.login_days", 12), SettingsModel.LoginLine(m), "login: in 12 days");
    }
}
