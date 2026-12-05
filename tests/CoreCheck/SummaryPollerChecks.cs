using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Data;
using Navi.Core.Summary;
using Navi.Core.Util;
using static Check;

/// <summary>
/// Start's live cards (P05; Android's summary/ has no JVM test): the four summaries on fake plugins, and the poller's
/// rhythms on the bench's clock: every source when shown, each at its own rhythm, only changed answers delivered, pushes
/// coalesced, resting 10 minutes after the last key and waking with the next, nothing while hidden.
/// </summary>
static class SummaryPollerChecks
{
    /// <summary>After RegistryChecks: the registry and its config must be there.</summary>
    const int Order = 1;

    static void Run()
    {
        using (var b = new ContentBench())
        {
            if (!b.Ready) return;
            Summaries(b);
            Poller(b);
            Favourites(b);
        }
    }

    /// <summary>One answer of [s], the source of destination [key] (the label of the lines).</summary>
    static DestinationSummary Load(ContentBench b, string key, ISummarySource s = null)
    {
        s = s ?? Navi.Core.Summary.Summaries.Source(key);
        DestinationSummary got = null;
        bool done = false, failed = false;
        s.Load((x, f) => { got = x; failed = f; done = true; });
        b.Pump(() => done, key + ": loaded");
        Eq(false, failed, key + ": not failed");
        return got;
    }

    static void Summaries(ContentBench b)
    {
        Eq(null, Navi.Core.Summary.Summaries.Source("settings"), "summary: no source for settings");
        var watch = Load(b, "watch");
        Eq(Strings.T("start.card.watch.resume"), watch?.Status, "summary watch: continue watching");
        Eq("Der Film", watch?.Title, "summary watch: the item to continue");
        Eq("https://img.invalid/m1/Backdrop/480", watch?.Image, "summary watch: its backdrop");
        Eq(0.4f, watch?.Progress, "summary watch: its progress");
        Eq(WatchSummary.Resume + "m1", watch?.Actions.Single().Id, "summary watch: „Weiter ansehen“ plays the item on");
        Eq(Strings.T("start.card.watch.action"), watch?.Actions.Single().Label, "summary watch: the button's label");

        var music = Load(b, "music");
        Eq("Album", music?.Title, "summary music: the album");
        Eq("Band", music?.Detail, "summary music: the artist while it plays");
        Eq(ArtShape.Square, music?.ImageShape, "summary music: a cover");
        Eq("previous,toggle,next", string.Join(",", music?.Actions.Select(a => a.Id) ?? new string[0]), "summary music: the controls");
        Eq("pause", music?.Actions[1].Icon, "summary music: pause while it plays");
        True(Equals(music, Load(b, "music")), "summary: equal answers are equal values");

        var play = Load(b, "play");
        Eq(Strings.T("start.card.play.ready"), play?.Status, "summary play: status");
        Eq("start:ps5", play?.Actions.Single().Id, "summary play: start the console");
        Eq(Strings.T("start.card.play.action"), play?.Actions.Single().Label, "summary play: „Konsole öffnen“");

        var home = Load(b, "home");
        // The weather (owner 2026-11-28): its picture by day or night, the temperature as the main line, the condition
        // (the place before it when location.name is set).
        Eq(Strings.T("start.card.home.balance"), home?.Status, "summary home: all reachable (no place set)");
        Eq("12 °C", home?.Title, "summary home: the temperature");
        Eq("Cloudy", home?.Detail, "summary home: the condition (no place set)");
        bool night = Sun.IsNight(Clock.Now, Config.DefaultLat, Config.DefaultLon);
        Eq(WeatherArt.Default((night ? "night" : "day") + "-cloudy"), home?.Image, "summary home: the weather picture (no condition: cloudy), by the sun");
        var cfg = PluginRegistry.Config;
        cfg.Patch(new Dictionary<string, object> { ["location"] = new Dictionary<string, object> { ["name"] = "Bern" } });
        home = Load(b, "home");
        Eq("Bern", home?.Status, "summary home: the place as the status");
        Eq("Bern · Cloudy", home?.Detail, "summary home: the place and the condition");
        cfg.Patch(new Dictionary<string, object> { ["location"] = new Dictionary<string, object> { ["name"] = "" } });
        // An own picture: the service stores it and tells the UI (its "weather" command reads the folder once): the card's
        // watch hears it, the next load names its file; removed, the default again. A load alone reads no folder (perf
        // review 2026-11-28: it listed the folder on every Home Assistant push).
        var id = (night ? "night" : "day") + "-cloudy";
        var upload = System.IO.Path.Combine(Check.Dir, "wx-summary.tmp");
        System.IO.File.WriteAllBytes(upload, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });
        WeatherArt.Save(PluginRegistry.DataDir, id, upload);
        var homeSrc = Navi.Core.Summary.Summaries.Source("home");
        Eq(WeatherArt.Default(id), Load(b, "home", homeSrc)?.Image, "summary home: a load reads no folder (the old reading still names the default)");
        int changes = 0;
        using (homeSrc.Watch(() => changes++))
        {
            WeatherArt.Refresh();
            b.Pump(() => changes == 1, "summary home: the watch hears the new own picture");
            Eq(WeatherArt.Own(PluginRegistry.DataDir)[id], Load(b, "home", homeSrc)?.Image, "summary home: the own picture's file");
            WeatherArt.Remove(PluginRegistry.DataDir);
            WeatherArt.Refresh();
            b.Pump(() => changes == 2, "summary home: the watch hears it go");
            Eq(WeatherArt.Default(id), Load(b, "home", homeSrc)?.Image, "summary home: the default picture again");
        }
        Eq("open:light.a,open:scene.movie", string.Join(",", home?.Actions.Select(a => a.Id) ?? new string[0]), "summary home: the first two favourites");
        // The full-screen Start's last slide (owner 2026-12-05, Android e212c68): „Zuhause“ over the temperature, one „Zuhause öffnen“.
        var slide = Load(b, "home", Navi.Core.Summary.SpotlightSummaries.Source("home"));
        Eq(Strings.T("nav.home"), slide?.Status, "spotlight home: „Zuhause“ over it");
        Eq("12 °C", slide?.Title, "spotlight home: the temperature");
        Eq("Cloudy", slide?.Detail, "spotlight home: the condition");
        Eq(WeatherArt.Default(id), slide?.Image, "spotlight home: the weather picture");
        Eq("home", slide?.Actions.Single().Id, "spotlight home: one button, the area");
        Eq(Strings.T("settings.open_area", Strings.T("nav.home")), slide?.Actions.Single().Label, "spotlight home: „Zuhause öffnen“");
        Eq("open", slide?.Actions.Single().Icon, "spotlight home: the open sign");
        // Without favourites the row is „Favoriten wählen ›“ (owner 2026-11-28: every live card has its action row; Android
        // 4c43097), the weather stays; nothing to switch here.
        var favs = cfg.HomeFavorites;
        cfg.HomeFavorites = new List<string>();
        home = Load(b, "home");
        Eq(HomeSummary.Pick, home?.Actions.Single().Id, "summary home: no favourites, „Favoriten wählen ›“");
        Eq(Strings.T("start.card.home.pick_favorites"), home?.Actions.Single().Label, "summary home: its label");
        Eq(false, home?.Actions.Single().Tile, "summary home: a wide button, not a mini tile");
        Eq("12 °C", home?.Title, "summary home: the weather without favourites");
        Eq(Strings.T("start.card.home.balance"), home?.Status, "summary home: a weather without favourites: in balance");
        string performed = "x";
        homeSrc.Perform("open:light.a", m => performed = m);
        Eq(null, performed, "summary home: a favourite opens (the Start page does it), nothing is switched");
        performed = "x";
        homeSrc.Perform(HomeSummary.Pick, m => performed = m);
        Eq(null, performed, "summary home: „Favoriten wählen ›“ opens (the Start page does it)");
        // Start's weather by config home.weather: the one chosen, not the home's first; "" the first again (Android ebf7e69).
        Eq("weather.home", HomeRepo.Weather(), "summary home: none chosen = the home's first weather entity");
        cfg.HomeWeather = "weather.other";
        Eq("weather.other", HomeRepo.Weather(), "summary home: the chosen weather");
        home = Load(b, "home");
        Eq(HomeSummary.Pick, home?.Actions.Single().Id, "summary home: a chosen weather without a state and no favourites: only the button");
        Eq("", home?.Status, "summary home: nothing to show: the Start subtitle");
        Eq("", home?.Title, "summary home: no weather line");
        Eq(null, home?.Image, "summary home: Zuhause's own art");
        slide = Load(b, "home", Navi.Core.Summary.SpotlightSummaries.Source("home"));
        Eq("", slide?.Status, "spotlight home: nothing chosen, no status");
        Eq(Strings.T("nav.home"), slide?.Title, "spotlight home: „Zuhause“ as the title");
        Eq(Strings.T("nav.home.start"), slide?.Detail, "spotlight home: the area's line");
        Eq(Images.Asset + "designs/clear/living-room.jpg", slide?.Image, "spotlight home: the living room without a weather");
        cfg.HomeWeather = "";
        Eq("weather.home", HomeRepo.Weather(), "summary home: automatic again");
        cfg.HomeFavorites = favs;

        // A control of the music card goes to the service that shows; Spielen's start puts the console on the TV.
        var src = Navi.Core.Summary.Summaries.Source("music");
        Load(b, "music", src);
        string said = "x";
        src.Perform("next", m => said = m);
        b.Pump(() => said == null, "summary music: next");
        True(((FakeMusic)b.Demo.Music).Controls.Contains("next"), "summary music: next reached the service");
        int shown = 0;
        var playSrc = Navi.Core.Summary.Summaries.Source("play", sourceShown: () => shown++);
        said = "x";
        b.ClearEvents();
        playSrc.Perform("start:ps5", m => said = m);
        b.Pump(() => said == null, "summary play: started");
        Eq(1, shown, "summary play: the UI is told the console is on the TV");
        True(b.Saw("input HDMI3"), "summary play: the input switched");
    }

    static void Poller(ContentBench b)
    {
        var music = (FakeMusic)b.Demo.Music;
        var home = (FakeHome)b.Demo.Home;
        var got = new Dictionary<string, int>();
        var last = new Dictionary<string, DestinationSummary>();
        int answers = 0;
        var poller = new SummaryPoller((k, s) => { got[k] = got.TryGetValue(k, out var n) ? n + 1 : 1; last[k] = s; }) { OnAnswer = () => answers++ };
        int Got(string k) => got.TryGetValue(k, out var n) ? n : 0;
        b.Key();
        b.Advance(60_000);
        b.Settle();
        poller.SetKeys(new[] { "watch", "music", "play", "home", "settings" });
        Eq(0, got.Count, "poller: nothing asked while hidden");
        True(!poller.Answered, "poller: not answered before it asked (Start waits, the fairy too)");
        int opened = home.WatchesOpened, closed = home.WatchesClosed;
        poller.OnShow();
        b.Pump(() => Got("watch") == 1 && Got("music") == 1 && Got("play") >= 1 && Got("home") == 1, "poller: every card when shown");
        b.Pump(() => poller.Answered, "poller: every source answered once");
        Eq(4, answers, "poller: one first answer per source (settings has none)");
        Eq(opened + 1, home.WatchesOpened, "poller: Zuhause's push opened while shown");
        b.Settle();
        int asked = music.NowAsked;
        // Music every 10 s, checked every 5 s: nothing at 5 s, asked at 10 s; the same answer is not delivered again.
        b.Advance(5_000);
        b.Settle();
        Eq(asked, music.NowAsked, "poller: music not due after 5 s");
        b.Advance(5_000);
        b.Pump(() => music.NowAsked == asked + 1, "poller: music after 10 s");
        b.Settle();
        Eq(1, Got("music"), "poller: an equal answer is not delivered again");
        music.Np = new NowPlaying("Anderes Lied", "Band", null, false, 5_000, 200_000, "Fernseher", "tv", 30, album: "Anderes Album");
        b.Advance(10_000);
        b.Pump(() => Got("music") == 2, "poller: a changed answer");
        Eq("Anderes Album", last["music"]?.Title, "poller: the changed answer");
        Eq(Strings.T("start.card.music.paused", "Band"), last["music"]?.Detail, "poller: paused");

        // Pushed changes of Zuhause ask the card again, coalesced to at most one per 400 ms.
        int homeGot = Got("home");
        home.Push(home.Real["light.a"].With(display: "An", active: true));
        b.Pump(() => Got("home") == homeGot + 1, "poller: a push");
        var dimmable = new[] { HomeFeature.Toggle, HomeFeature.Level };
        home.Push(home.Real["light.a"].With(display: "75 %", active: true, level: 75, controls: dimmable));
        home.Push(home.Real["light.a"].With(display: "80 %", active: true, level: 80, controls: dimmable));
        b.Settle();
        Eq(homeGot + 1, Got("home"), "poller: pushes right after a load wait");
        b.Advance(SummaryPoller.PushMs);
        // (The favourites' scene has no state yet: the load asks the home for it first.)
        b.Pump(() => Got("home") >= homeGot + 2, "poller: then a load");
        b.Settle();
        Eq(homeGot + 2, Got("home"), "poller: then one load for both");
        Eq(Strings.T("format.percent", 80), last["home"]?.Actions[0].State, "poller: with the newest state");

        // A control inside a card: the real state a moment later.
        int beforePerform = music.NowAsked;
        string message = "none";
        poller.Perform("music", "toggle", m => message = m);
        b.Pump(() => music.Controls.Contains("toggle") || music.Controls.Any(c => c.StartsWith("play ", StringComparison.Ordinal)), "poller: the control");
        b.Advance(700);
        b.Pump(() => music.NowAsked > beforePerform, "poller: asked again after the control");
        Eq("none", message, "poller: no message when it worked");

        // 10 minutes without a key: the poller rests (no tick, no push), the next key wakes it.
        b.Advance(Idle.IdleMs);
        b.Settle();
        b.Pump(() => home.WatchesClosed == closed + 1, "poller: resting closes the push");
        int restAsked = music.NowAsked;
        b.Advance(5 * 60_000);
        b.Settle();
        Eq(restAsked, music.NowAsked, "poller: nothing asked while resting");
        b.Key();
        b.Pump(() => music.NowAsked == restAsked + 1, "poller: the next key wakes it (every source older than 30 s)");
        Eq(opened + 2, home.WatchesOpened, "poller: the push opened again");

        // Hidden: nothing.
        poller.OnHide();
        b.Pump(() => home.WatchesClosed == closed + 2, "poller: hidden closes the push");
        int hiddenAsked = music.NowAsked;
        b.Advance(60_000);
        b.Settle();
        Eq(hiddenAsked, music.NowAsked, "poller: nothing asked while hidden");
        // Shown again a minute later: every card is older than 30 s and asked.
        poller.OnShow();
        b.Pump(() => music.NowAsked == hiddenAsked + 1, "poller: shown again, asked again");
        poller.OnHide();
        b.Settle();
    }

    static void Favourites(ContentBench b)
    {
        // Zuhause's mini tiles are the first two favourites; OK opens them, nothing is switched.
        var home = (FakeHome)b.Demo.Home;
        home.Push(home.Real["light.a"].With(display: "75 %", active: true, level: 75));
        b.Settle();
        var src = Navi.Core.Summary.Summaries.Source("home");
        var s = Load(b, "home", src);
        Eq("open:light.a,open:scene.movie", string.Join(",", s?.Actions.Select(a => a.Id) ?? new string[0]), "favourites: the first two");
        Eq(true, s?.Actions[0].Opens, "favourites: OK opens them");
        Eq(Strings.T("home.scene"), s?.Actions[1].State, "favourites: a scene reads Szene");
        Eq(true, s?.Actions[0].Active, "favourites: a light that is on glows");
        Eq("Deckenlicht", s?.Actions[0].Label, "favourites: the device's own name");
        b.ClearEvents();
        string said = "x";
        src.Perform("open:light.a", m => said = m);
        b.Settle();
        Eq(null, said, "favourites: nothing to say");
        Eq("", b.Seen(), "favourites: nothing switched");

        // A chosen scene (owner 2026-11-28: the scenes on Zuhause and as favourites) reads its label and "Szene" whatever
        // state its entity has: a switch used as „Gute Nacht“ is no "Kaffee · Aus" and never glows.
        var cfg = PluginRegistry.Config;
        var scenes = cfg.HomeScenes().Select(x => (object)x.ToJson()).ToList();
        var favs = cfg.HomeFavorites;
        cfg.Patch(new Dictionary<string, object>
        {
            ["home"] = new Dictionary<string, object>
            {
                ["scenes"] = new List<object> { new Dictionary<string, object> { ["label"] = "Gute Nacht", ["entity"] = "switch.s", ["confirm"] = true } },
                ["favorites"] = new List<object> { "switch.s", "light.a" },
            },
        });
        home.Push(home.Real["switch.s"].With(display: "An", active: true));
        b.Settle();
        s = Load(b, "home", src);
        Eq("Gute Nacht", s?.Actions[0].Label, "favourites: a chosen scene by its label");
        Eq(Strings.T("home.scene"), s?.Actions[0].State, "favourites: a chosen scene reads Szene");
        Eq(false, s?.Actions[0].Active, "favourites: a scene never glows");
        Eq("Gute Nacht", HomeRepo.ChosenScene("switch.s")?.Name, "favourites: the chosen scene behind the id");
        Eq(true, HomeRepo.ChosenScene("switch.s")?.Confirm, "favourites: with how it runs");
        Eq(null, HomeRepo.ChosenScene("light.a"), "favourites: a device is no chosen scene");
        cfg.Patch(new Dictionary<string, object> { ["home"] = new Dictionary<string, object> { ["scenes"] = scenes, ["favorites"] = favs.Select(f => (object)f).ToList() } });
    }
}
