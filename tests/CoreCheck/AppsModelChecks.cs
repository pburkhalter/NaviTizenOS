using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using static Check;

/// <summary>
/// The Apps page's rules (Android's AppsModelTest, owner 2026-12-04): order, new apps, hidden ones, moving, the launches
/// kept; the order seeded once from Ansehen's chosen apps (ConfigTest.appsOrderSeededOnceFromAnsehensApps); the channel
/// watched last of the demo's live TV (Android's DemoLiveTv).
/// </summary>
static class AppsModelChecks
{
    const long Day = 86_400_000L;

    static string S(IEnumerable<string> l) => string.Join(",", l);

    static void Run()
    {
        // ownOrderFirstNewAppsAfterHiddenOnesOut
        var installed = new[] { "live", "a", "b", "c", "d" };
        Eq("live,a,b,c,d", S(AppsModel.Arrange(installed, new string[0], new HashSet<string>())), "apps: the list's order without an own one");
        Eq("c,a,live,d", S(AppsModel.Arrange(installed, new[] { "c", "gone", "a", "c" }, new HashSet<string> { "b" })),
            "apps: the owner's order first (gone apps skipped), the others after it, hidden ones left out");

        // moveClampsAndKeepsTheRest
        Eq("b,a,c", S(AppsModel.Move(new[] { "a", "b", "c" }, 0, 1)), "apps: move");
        Eq("b,c,a", S(AppsModel.Move(new[] { "a", "b", "c" }, 0, 9)), "apps: move clamped");
        Eq("a,b,c", S(AppsModel.Move(new[] { "a", "b", "c" }, 5, 0)), "apps: move from outside changes nothing");

        // storedOrderKeepsWhatThePageDoesNotShow
        Eq("b,a,hidden", S(AppsModel.StoreOrder(new[] { "b", "a" }, new[] { "a", "hidden", "b" })), "apps: the stored order keeps hidden apps at the end");

        // launchesKeepAMonthAndCountTheWeek
        long now = 100 * Day;
        var times = AppsModel.Record(new[] { now - 40 * Day, now - 8 * Day, now - 2 * Day }, now);
        Eq(string.Join(",", new[] { now - 8 * Day, now - 2 * Day, now }), string.Join(",", times), "apps: launches of a month, newest last");
        Eq(2, AppsModel.Week(times, now), "apps: launches this week");
        Eq(AppsModel.Keep, AppsModel.Record(Enumerable.Range(0, 60).Select(i => now - i).ToList(), now).Count, "apps: at most Keep launches");

        // recentNewestFirstOnlyShownAndLaunched
        var l = new Dictionary<string, IReadOnlyList<long>> { ["a"] = new[] { 5L }, ["b"] = new[] { 9L, 1L }, ["hidden"] = new[] { 20L } };
        Eq("b,a", S(AppsModel.Recent(l, new[] { "a", "b", "c" }, 4)), "apps: recent, newest first, only shown and launched");
        Eq("b", S(AppsModel.Recent(l, new[] { "a", "b", "c" }, 1)), "apps: recent, at most n");

        Seed();
        LastChannel();
    }

    /// <summary>Android's appsOrderSeededOnceFromAnsehensApps: Ansehen's chosen apps seed the order once and go.</summary>
    static void Seed()
    {
        var old = O("{\"watch\":{\"apps\":[{\"pkg\":\"tv.a\",\"label\":\"A\"},{\"pkg\":\"tv.b\"},{\"pkg\":\"tv.a\"}]}}");
        True(Config.SeedApps(old), "apps seed: from watch.apps");
        Eq("tv.a,tv.b", S(((List<object>)old.Obj("apps")["order"]).Strings()), "apps seed: the order, each once");
        Eq(0, ((List<object>)old.Obj("apps")["hidden"]).Count, "apps seed: nothing hidden");
        True(!old.Obj("watch").ContainsKey("apps"), "apps seed: watch.apps goes");
        True(!Config.SeedApps(old), "apps seed: once");
        var fresh = O("{}");
        True(Config.SeedApps(fresh), "apps seed: a fresh config gets apps");
        Eq(0, ((List<object>)fresh.Obj("apps")["order"]).Count, "apps seed: an empty order");
        var own = O("{\"apps\":{\"order\":[\"x\"],\"hidden\":[\"y\"]},\"watch\":{\"apps\":[{\"pkg\":\"z\"}]}}");
        True(!Config.SeedApps(own), "apps seed: a config with apps keeps it");
        Eq("x", S(((List<object>)own.Obj("apps")["order"]).Strings()), "apps seed: its own order");
    }

    /// <summary>The demo's live TV remembers the channel asked for last (Live-TV and the Apps stage lead with it).</summary>
    static void LastChannel()
    {
        var demo = DemoLiveTv.Instance;
        Eq(DemoLiveTv.App, demo.AppPackage, "live tv demo: a made-up app of its own");
        var c = demo.Channels().Result[2];
        try { demo.Play(c).Wait(); } catch (System.AggregateException) { }
        Eq(c.Id, demo.LastChannel().Result, "live tv demo: the channel asked for last");
    }
}
