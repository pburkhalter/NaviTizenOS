using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Navigation;
using static Check;

/// <summary>
/// The navigation model (Android's nav/Nav.kt; docs/navigation.md → The model): the destinations with their parents,
/// availability from the plugins and `ui.navHide` (Start and Einstellungen cannot be hidden; Ansehen goes with its last
/// section, Einstellungen → Bereiche's model), Ansehen's sections, Start's keys and entries from config `start`.
/// Live TV and Filme/Serien follow whatever the registry holds in this run (other areas may have initialised it).
/// </summary>
static class NavChecks
{
    static string Keys(System.Collections.Generic.IEnumerable<Destination> l) => string.Join(",", l.Select(d => d.Key));

    public static void Run()
    {
        Eq("start,watch,for_you,live,movies,series,requests,music,play,apps,home,settings", string.Join(",", Nav.Keys), "nav: every destination, sections after their page");
        // Apps (owner 2026-12-04, Android 1f2ae65): a page of its own between Spielen and Zuhause, no section of Ansehen.
        var apps = Nav.Get(Nav.Apps);
        True(apps.Parent == null && apps.Screen == Nav.Apps && apps.Section == null && !Nav.WatchSections.Contains(Nav.Apps), "nav: Apps is a page");
        Eq(Strings.T("nav.apps.start"), apps.StartSubtitle(), "nav: Apps' line on Start");
        Eq("watch", Nav.Get("series").Parent, "nav: a section's parent");
        Eq("series", Nav.Get("series").Section, "nav: a section");
        Eq("watch", Nav.Get("series").Screen, "nav: a section's page");
        Eq(null, Nav.Get("music").Section, "nav: a page has no section");
        Eq(null, Nav.Get("wizard"), "nav: a subpage is no destination");
        Eq(Strings.T("nav.watch.start"), Nav.Get("watch").StartSubtitle(), "nav: Start's own subtitle");
        Eq(Strings.T("nav.for_you.subtitle"), Nav.Get("for_you").StartSubtitle(), "nav: the subtitle when there is no Start subtitle");
        Eq(Strings.T("settings.title"), Nav.Get("settings").Title(), "nav: a title");

        var dir = Path.Combine(Check.Dir, "nav-config");
        Directory.CreateDirectory(dir);
        var cfg = Config.Load(dir);
        var live = Navi.Core.Content.GamesRepo.LiveSources().Count > 0 || PluginRegistry.LiveTvReady() != null;
        var library = PluginRegistry.Media() != null;
        // Without live TV and a library Ansehen has no section: it is gone, Für dich with it (Android's NavAreasTest).
        var ansehen = live || library;
        var sections = ansehen ? "for_you" + (live ? ",live" : "") + (library ? ",movies,series" : "") : "";
        Eq(sections, Keys(Nav.Sections(Nav.Watch, cfg)), "nav: Ansehen's sections that exist now");
        Eq("watch,movies,series,music,play,apps,home,settings", string.Join(",", Nav.StartKeys), "nav: what config start may list");
        Eq((ansehen ? "watch," : "") + "music,play,apps,home", string.Join(",", Nav.StartEntries(cfg).Select(e => e.Key)), "nav: Start's entries by default");
        var first = Nav.StartEntries(cfg)[0];
        Eq(ansehen ? Strings.T("nav.watch") + "|" + Strings.T("nav.watch.start") : Strings.T("nav.music") + "|" + Strings.T("nav.music.start"),
            first.Title + "|" + first.Subtitle, "nav: an entry's texts");

        // ui.navHide hides any destination but Start and Einstellungen; Start's entries follow.
        cfg.Patch(O(@"{ ""ui"": { ""navHide"": [""play"", ""start"", ""for_you"", ""settings""] } }"));
        // A patch of `start` lists pages only (ConfigPatchChecks); a file edited by hand may hold more: Start leaves it out.
        cfg.Flush();
        var file = Path.Combine(dir, "config.json");
        var doc = (System.Collections.Generic.Dictionary<string, object>)Json.Parse(File.ReadAllText(file));
        doc["start"] = Json.Parse(@"[""home"", ""live"", ""play"", ""nope"", ""settings"", ""watch""]");
        File.WriteAllText(file, Json.Write(doc));
        cfg = Config.Load(dir);
        True(!Nav.Available(Nav.Get("play"), cfg), "nav: hidden by ui.navHide");
        True(Nav.Available(Nav.Get("start"), cfg), "nav: Start cannot be hidden");
        True(Nav.Available(Nav.Get("settings"), cfg), "nav: Einstellungen cannot be hidden");
        Eq("home,settings" + (ansehen ? ",watch" : ""), string.Join(",", Nav.StartEntries(cfg).Select(e => e.Key)), "nav: Start's entries: config order, pages only, hidden and unknown left out");

        Areas();
    }

    /// <summary>Einstellungen → Bereiche's model (Android's NavAreasTest): the list, the writes, availability with them.</summary>
    static void Areas()
    {
        bool Av(string key, params string[] hidden) => Nav.Available(Nav.Get(key), hidden);
        Eq("live,movies,series,requests,music,play,apps,home", Keys(Nav.Switchable()), "areas: Ansehen's sections (no Für dich, a tab of Filme and Serien), then pages; never Start or Einstellungen");
        Eq("live", string.Join(",", Nav.WithHidden(new string[0], "live", false)), "areas: off adds the key");
        Eq("live", string.Join(",", Nav.WithHidden(new[] { "live" }, "live", false)), "areas: once");
        Eq("play", string.Join(",", Nav.WithHidden(new[] { "live", "play" }, "live", true)), "areas: on takes it out");
        Eq("music", string.Join(",", Nav.WithHidden(new[] { "watch", "movies", "music" }, "movies", true)), "areas: a section on brings its page back");
        Eq("", string.Join(",", Nav.WithHidden(new string[0], "settings", false)), "areas: Einstellungen is never written");
        True(Nav.Shown("live", new string[0]) && !Nav.Shown("live", new[] { "watch" }) && Nav.Shown("music", new[] { "watch" }), "areas: shown follows the key and its page");
        bool ansehen = Nav.Get("live").Available() || Nav.Get("movies").Available();
        Eq(ansehen, Av("watch"), "areas: Ansehen while one of its sections exists");
        // Its three sections off: Ansehen is gone with them, and so is Für dich, which stands for it.
        True(!Av("watch", "live", "movies", "series"), "areas: Ansehen goes with its last section");
        True(!Av("for_you", "live", "movies", "series"), "areas: and Für dich with it");
        True(!Av("for_you", "watch"), "areas: a section goes with its hidden page");
        // Apps is a page of its own: Ansehen hidden leaves it, its own switch hides it.
        True(Av(Nav.Apps) && Av(Nav.Apps, "watch") && !Av(Nav.Apps, Nav.Apps), "areas: Apps is a page");
        True(Nav.Get("live").Missing().Length > 0 && Nav.Get("movies").Missing().Length > 0 && Nav.Get("play").Missing() == "", "areas: why a section is missing");
    }
}
