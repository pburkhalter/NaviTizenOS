using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Navigation;
using static Check;

/// <summary>
/// Android f542272's `start` and `home.hiddenOverview`: Filme and Serien may be Start's cards (Nav.START_SECTIONS, off by
/// default; NavAreasTest.startMayShowFilmeAndSerien, ConfigPatchTest), and Zuhause's shelves hide scenes and rooms by
/// override (Config.HomeShelf).
/// </summary>
static class StartAndShelvesChecks
{
    static void Run()
    {
        // Start's cards: the pages and Ansehen's Filme and Serien, no other section; off by default.
        Eq("watch,movies,series,music,play,apps,home,settings", string.Join(",", Nav.StartKeys), "start: what it may list");
        Eq("movies,series", string.Join(",", Nav.StartSections), "start: Ansehen's sections it may show");
        Eq(null, ConfigPatch.Problem(O("{\"start\":[\"watch\",\"movies\",\"series\",\"music\"]}")), "start patch: may list Filme and Serien");
        True(ConfigPatch.Problem(O("{\"start\":[\"for_you\"]}")) != null, "start patch: no other section");
        Eq("watch,music,play,apps,home", string.Join(",", Config.StartDefault), "start: the default without Filme and Serien (Apps since Android 1f2ae65)");

        var dir = Path.Combine(Check.Dir, "start-shelves");
        Directory.CreateDirectory(dir);
        var cfg = Config.Load(dir);
        Eq(string.Join(",", Config.StartDefault), string.Join(",", cfg.StartPages), "start: a fresh config's entries are the default");
        cfg.SetStartPages(new[] { "watch", "movies", "series", "home" });
        Eq("watch,movies,series,home", string.Join(",", cfg.StartPages), "start: set");
        cfg.SetStartPages(null);
        Eq(string.Join(",", Config.StartDefault), string.Join(",", cfg.StartPages), "start: null → the default again");

        // home.hiddenOverview: nothing hidden at first; hide, show; a repeated change changes nothing.
        Eq(0, cfg.HiddenHomeItems(Config.HomeShelf.Scenes).Count, "home shelf: nothing hidden");
        cfg.SetHomeItemVisible(Config.HomeShelf.Scenes, "scene.b", false);
        cfg.SetHomeItemVisible(Config.HomeShelf.Scenes, "scene.a", false);
        cfg.SetHomeItemVisible(Config.HomeShelf.Scenes, "scene.a", false);
        cfg.SetHomeItemVisible(Config.HomeShelf.Rooms, "kitchen", false);
        Eq("scene.a,scene.b", string.Join(",", cfg.HiddenHomeItems(Config.HomeShelf.Scenes).OrderBy(x => x)), "home shelf: scenes hidden");
        Eq("kitchen", string.Join(",", cfg.HiddenHomeItems(Config.HomeShelf.Rooms)), "home shelf: a room hidden, the shelves apart");
        cfg.SetHomeItemVisible(Config.HomeShelf.Scenes, "scene.b", true);
        cfg.SetHomeItemVisible(Config.HomeShelf.Scenes, "scene.z", true);
        cfg.Flush();
        var again = Config.Load(dir);
        Eq("scene.a", string.Join(",", again.HiddenHomeItems(Config.HomeShelf.Scenes)), "home shelf: shown again, kept in the file");
        var home = again.Obj("home").Obj("hiddenOverview");
        Eq("rooms,scenes", string.Join(",", home.Keys.OrderBy(k => k)), "home shelf: Android's keys");
    }
}
