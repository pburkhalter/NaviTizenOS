using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Util;
using static Check;
using Console = Navi.Core.Content.Console;

/// <summary>
/// The content repositories (P05; Android has no JVM test of them) against fake plugins on the bench's hand-moved clock:
/// one request per key, the TTLs, answers asked before a change dropped, the optimistic home with pushes that correct it,
/// watch open/close counts, the polls and the 10-minute idle, the games' 5-minute rule for pages and the API together.
/// </summary>
static class RepositoryChecks
{
    /// <summary>After RegistryChecks: the registry and its config must be there.</summary>
    const int Order = 1;

    const long FiveMin = 5 * 60_000L;

    static void Run()
    {
        using (var b = new ContentBench())
        {
            if (!b.Ready) return;
            Media(b);
            Home(b);
            NoPushHome(b);
            Music(b);
            Games(b);
            LiveSources(b);
            Live(b);
        }
    }

    static void Media(ContentBench b)
    {
        var lib = (FakeLibrary)b.Demo.Library;
        Eq("Bibliothek", MediaRepo.Status()?.Name, "media: the demo hook's library");
        Eq("phone:fakelib", MediaRepo.Status()?.SetupRoute, "media: set up on the phone page");

        // One request per key, every caller gets it.
        lib.Gate = new TaskCompletionSource<bool>();
        IReadOnlyList<MediaItem> first = null, second = null;
        int answers = 0;
        MediaRepo.ContinueWatching(l => { first = l; answers++; });
        MediaRepo.ContinueWatching(l => { second = l; answers++; });
        b.Pump(() => lib.ContinueAsked == 1, "media: the request");
        b.Settle();
        Eq(1, lib.ContinueAsked, "media: one request for two callers");
        Eq(0, answers, "media: no answer before the library's");
        lib.Gate.SetResult(true);
        lib.Gate = null;
        b.Pump(() => answers == 2, "media: both answers");
        True(first != null && ReferenceEquals(first, second), "media: the same answer for both");
        // Fresh for 5 minutes: at once, nothing asked.
        int later = 0;
        MediaRepo.ContinueWatching(l => later++);
        Eq(1, later, "media: a fresh answer at once");
        b.Advance(FiveMin - 1);
        MediaRepo.ContinueWatching(l => later++);
        Eq(2, later, "media: still fresh just before 5 min");
        Eq(1, lib.ContinueAsked, "media: not asked again within 5 min");
        b.Advance(2);
        MediaRepo.ContinueWatching(l => later++);
        b.Pump(() => later == 3, "media: asked again");
        Eq(2, lib.ContinueAsked, "media: asked again after 5 min");

        // Back from playback: the answer asked before is handed on but not cached; "Weiterschauen" asked again.
        int changes = MediaRepo.Changes;
        MediaRepo.Playing("m1");
        b.Advance(FiveMin + 1);
        lib.Gate = new TaskCompletionSource<bool>();
        IReadOnlyList<MediaItem> before = null;
        MediaRepo.ContinueWatching(l => before = l);
        b.Pump(() => lib.ContinueAsked == 3, "media: a request under way");
        True(MediaRepo.AfterPlayback(), "media: something was played");
        Eq(changes + 1, MediaRepo.Changes, "media: the pages are told");
        Eq(false, MediaRepo.AfterPlayback(), "media: only once");
        lib.Gate.SetResult(true);
        lib.Gate = null;
        b.Pump(() => before != null, "media: the old answer");
        int again = 0;
        MediaRepo.ContinueWatching(l => again++);
        b.Pump(() => again == 1, "media: asked after playback");
        Eq(4, lib.ContinueAsked, "media: the answer from before playback was not cached");

        // For you (a1/a2): the row to continue (series: Next Up; movies: every started one) and the new row; the episode to
        // continue brings its series.
        MediaRepo.ForYouView series = null, movies = null;
        MediaRepo.ForYou(MediaKind.Series, f => series = f);
        MediaRepo.ForYou(MediaKind.Movie, f => movies = f);
        b.Pump(() => series != null && movies != null, "media: for you");
        Eq("e1", series?.Hero?.Id, "media: for you (series): the episode to continue");
        Eq(true, series?.Resume, "media: for you: it continues");
        Eq("s1", series?.Series?.Id, "media: for you: its series from the row");
        Eq("e1", series?.ContinueRow.FirstOrDefault()?.Id, "media: for you (series): Als Nächstes");
        Eq("m1", movies?.Hero?.Id, "media: for you (movies): the movie to continue");
        Eq(MediaRepo.ContinueRowMax, movies?.ContinueRow.Count, "media: for you (movies): every started one");
        Eq(MediaRepo.Row, movies?.Row.Count, "media: for you: a row of 20");

        // The API waits for the same request and cache; what the library threw comes through as itself.
        var q = new MediaQuery(MediaKind.Movie, MediaSort.Added, limit: 10);
        int items = lib.ItemsAsked;
        var page = Task.Run(() => MediaRepo.PageBlocking(q));
        b.Pump(() => page.IsCompleted, "media: the API's page");
        Eq(10, page.Result?.Items.Count, "media: the API's page");
        MediaPage cached = null;
        MediaRepo.Page(q, p => cached = p);
        True(cached != null, "media: a page finds the API's answer at once");
        Eq(items + 1, lib.ItemsAsked, "media: one items request for the API and the page");
        lib.ItemsFail = new IOException("Server weg");
        var failed = Task.Run(() => MediaRepo.PageBlocking(q.With(start: 10)));
        b.Pump(() => failed.IsCompleted, "media: the API's failure");
        Eq("Server weg", failed.Exception?.GetBaseException().Message, "media: the library's exception for the API");
        lib.ItemsFail = null;
        // A search is its own request.
        MediaPage found = null;
        MediaRepo.Page(q.With(search: "Tatort"), p => found = p);
        b.Pump(() => found != null, "media: a search");
        Eq(items + 3, lib.ItemsAsked, "media: a search's text makes its own key");
        // Phase 2's filters (F1) are their own requests too: a 4K page never comes from the cache of the page without.
        int filtered = 0;
        foreach (var fq in new[] { q.With(uhd: true), q.With(subtitles: true), q.With(audioLanguage: "ger"), q.With(studio: "st1"),
                     q.With(played: true), q.With(ageRatings: new[] { "CH-12" }, setAgeRatings: true) })
            MediaRepo.Page(fq, p => filtered++);
        b.Pump(() => filtered == 6, "media: the filters' pages");
        Eq(items + 9, lib.ItemsAsked, "media: each filter makes its own key");

        // Another library (the demo switched, watch.library changed): every answer goes.
        var other = new FakeLibrary();
        b.Demo.Library = other;
        int fromOther = 0;
        MediaRepo.ContinueWatching(l => fromOther++);
        b.Pump(() => fromOther == 1, "media: another library");
        Eq(1, other.ContinueAsked, "media: another library is asked, not the cache");
        b.Demo.Library = lib;
    }

    static void Home(ContentBench b)
    {
        var home = (FakeHome)b.Demo.Home;
        Eq("Zuhause", HomeRepo.Status()?.Name, "home: the demo hook's home");
        // Start's weather: none chosen = the home's first weather entity, asked like the rooms (Android ebf7e69).
        Eq(null, HomeRepo.Weather(), "home: no weather known before the home was asked");
        string weather = "x";
        HomeRepo.Weather(w => weather = w);
        b.Pump(() => weather != "x", "home: the weather asked");
        Eq("weather.home", weather, "home: the home's first weather entity");
        Eq("weather.home,weather.other", string.Join(",", HomeRepo.KnownWeathers.Select(e => e.Id)), "home: its weather entities for Einstellungen");

        // A watch is one subscription of the home; a push lands in the cache and reaches the watch.
        int seen = 0;
        var w = HomeRepo.Watch(new[] { "light.a", "light.dim" }, s => seen++);
        b.Pump(() => home.WatchesOpened == 1, "home: the subscription");
        b.Drain();
        home.Push(new EntityState("light.a", "Aus", false, true, name: "Deckenlicht", controls: new[] { HomeFeature.Toggle }, kind: DeviceKind.Light));
        b.Pump(() => seen == 1, "home: the push");
        Eq(false, HomeRepo.State("light.a")?.Active, "home: the pushed state is cached");
        Eq("Deckenlicht", HomeRepo.Name("light.a"), "home: a name from the state");
        // A state the push did not bring is asked once, 1.5 s after the watch opened.
        Eq(0, home.StatesAsked, "home: nothing asked while pushes come");
        b.Advance(1_500);
        b.Pump(() => HomeRepo.State("light.dim") != null, "home: the missing state");
        Eq(1, home.StatesAsked, "home: the missing state asked once");
        Eq(50, HomeRepo.State("light.dim")?.Level, "home: the missing state's level");

        // Optimistic: the toggle shows at once; the push corrects it.
        string error = null;
        HomeRepo.Toggle("light.a", e => error = e);
        Eq(true, HomeRepo.State("light.a")?.Active, "home: the toggle shows at once");
        b.Pump(() => b.Saw("activate light.a"), "home: the toggle's call");
        home.Push(home.Real["light.a"].With(display: "Aus", active: false));
        b.Pump(() => HomeRepo.State("light.a")?.Active == false, "home: the correcting push");
        Eq(false, HomeRepo.State("light.a")?.Active, "home: a push corrects the optimistic state");
        Eq(null, error, "home: no error");

        // A level being set: pushes wait 1.5 s, then the newest one applies.
        HomeRepo.SetLevel("light.dim", 80, e => error = e);
        Eq(80, HomeRepo.State("light.dim")?.Level, "home: the level shows at once");
        b.Pump(() => b.Saw("level light.dim 80"), "home: the level's call");
        home.Push(home.Real["light.dim"].With(level: 60));
        home.Push(home.Real["light.dim"].With(level: 70));
        b.Settle();
        Eq(80, HomeRepo.State("light.dim")?.Level, "home: a push while the slider is held waits");
        b.Advance(1_550);
        Eq(70, HomeRepo.State("light.dim")?.Level, "home: then the newest push applies");

        // A failed call says why (in plain words) and asks the real state again.
        home.FailActivate = true;
        int asked = home.StatesAsked;
        HomeRepo.Toggle("light.a", e => error = e);
        Eq(true, HomeRepo.State("light.a")?.Active, "home: optimistic before the failure");
        b.Pump(() => error != null && home.StatesAsked == asked + 1, "home: the failure");
        b.Settle();
        Eq("Licht antwortet nicht", error, "home: the failure's message");
        Eq(false, HomeRepo.State("light.a")?.Active, "home: the real state again after a failure");
        home.FailActivate = false;

        // The API: watched states from the cache, the rest asked once (and cached for the pages).
        asked = home.StatesAsked;
        var states = Task.Run(() => HomeRepo.StatesBlocking(new[] { "light.a", "switch.s" }));
        b.Pump(() => states.IsCompleted, "home: the API's states");
        Eq("light.a,switch.s", string.Join(",", states.Result.Keys.OrderBy(k => k)), "home: the API's states");
        Eq(asked + 1, home.StatesAsked, "home: only the unwatched one asked");
        b.Pump(() => HomeRepo.State("switch.s") != null, "home: the API's answer cached");
        var toggled = Task.Run(() => HomeRepo.ToggleBlocking("switch.s"));
        b.Pump(() => toggled.IsCompleted, "home: the API's toggle");
        Eq(true, toggled.Result, "home: the API's toggle");
        Eq(true, HomeRepo.State("switch.s")?.Active, "home: the pages show the API's toggle");
        var notSwitchable = Task.Run(() => HomeRepo.ToggleBlocking("weather.home"));
        b.Pump(() => notSwitchable.IsCompleted, "home: the API's toggle of the weather");
        Eq(false, notSwitchable.Result, "home: the weather cannot be switched");

        // Closing the watch closes the subscription; pushes then reach no page.
        w.Dispose();
        b.Pump(() => home.WatchesClosed == 1, "home: the subscription closed");
        int quiet = seen;
        home.Push(home.Real["light.a"].With(active: true));
        b.Settle();
        Eq(quiet, seen, "home: a closed watch gets nothing");
        // A home that is not set up opens nothing; a watch closed before the home answered closes its subscription.
        home.IsReady = false;
        HomeRepo.Watch(new[] { "light.a" }, s => { }).Dispose();
        home.IsReady = true;
        HomeRepo.Watch(new[] { "light.a" }, s => { }).Dispose();
        b.Pump(() => home.WatchesClosed == 2, "home: a watch closed early");
        Eq(2, home.WatchesOpened, "home: no subscription while not set up");

        // Favourites: at most six, stored in the config.
        Eq("light.a,scene.movie", string.Join(",", HomeRepo.Favorites()), "home: the favourites from the config");
        Eq(HomeFavorites.Added.Added, HomeRepo.AddFavorite("switch.s"), "home: a favourite added");
        True(HomeRepo.IsFavorite("switch.s"), "home: it is one");
        HomeRepo.RemoveFavorite("switch.s");
        Eq("light.a,scene.movie", string.Join(",", PluginRegistry.Config.HomeFavorites), "home: removed again");

        // Scenes: the chosen one runs its action on its target; the last one is remembered.
        string done = "x";
        HomeRepo.Activate(new HomeRepo.Scene(new HomeScene { Label = "Kino", Action = "script.turn_on", Entity = "script.kino" }), e => done = e);
        b.Pump(() => done == null, "home: a scene");
        True(b.Saw("scene script.turn_on|script.kino"), "home: the scene's action on its target");
        Eq("Kino", HomeRepo.LastScene, "home: the last scene");

        // The wake device of a console: its natural action; never throws.
        var woke = Task.Run(() => HomeRepo.WakeBlocking("button.wake"));
        b.Pump(() => woke.IsCompleted, "home: a wake");
        Eq(true, woke.Result, "home: woken");
        home.FailActivate = true;
        var wakeFailed = Task.Run(() => HomeRepo.WakeBlocking("button.wake"));
        b.Pump(() => wakeFailed.IsCompleted, "home: a failed wake");
        Eq(false, wakeFailed.Result, "home: a failed wake is false, not an exception");
        home.FailActivate = false;
    }

    static void NoPushHome(ContentBench b)
    {
        // A home without push (the Navi box): asked every 10 s while a page shows it and a key was pressed lately.
        var hub = new FakeHome(b.Events) { Pushes = false };
        var push = b.Demo.Home;
        b.Demo.Home = hub;
        b.Key();
        var w = HomeRepo.Watch(new[] { "light.a" }, s => { });
        b.Pump(() => hub.StatesAsked == 1, "poll: at once");
        b.Advance(10_000);
        b.Pump(() => hub.StatesAsked == 2, "poll: after 10 s");
        b.Advance(10_000);
        b.Pump(() => hub.StatesAsked == 3, "poll: every 10 s");
        b.Advance(Idle.IdleMs);
        b.Settle();
        int idle = hub.StatesAsked;
        b.Advance(60_000);
        b.Settle();
        Eq(idle, hub.StatesAsked, "poll: nothing asked 10 min after the last key");
        b.Key();
        b.Advance(10_000);
        b.Pump(() => hub.StatesAsked == idle + 1, "poll: the next key asks within 10 s");
        w.Dispose();
        b.Advance(60_000);
        b.Settle();
        Eq(idle + 1, hub.StatesAsked, "poll: a closed watch asks nothing");
        Eq(0, hub.WatchesOpened, "poll: no subscription");
        b.Demo.Home = push;
    }

    static void Music(ContentBench b)
    {
        var music = (FakeMusic)b.Demo.Music;
        Eq("fakemusic", string.Join(",", MusicRepo.Sources().Select(s => s.Id)), "music: the demo hook's service");
        True(ReferenceEquals(MusicRepo.Sources()[0], MusicRepo.Sources()[0]), "music: one source per service");
        b.Key();
        object owner = new object();
        MusicNow seen = null;
        int calls = 0;
        MusicRepo.Watch(owner, n => { seen = n; calls++; });
        Eq(1, calls, "music: the last answer at once");
        b.Pump(() => calls == 2, "music: what plays");
        Eq(1, music.NowAsked, "music: asked at once");
        Eq("Lied", seen?.Np.Title, "music: what plays");
        Eq(4_000L, seen?.PositionMs(seen.At + 3_000), "music: the position runs on from the answer");
        b.Advance(5_000);
        b.Pump(() => music.NowAsked == 2, "music: every 5 s");
        b.Advance(Idle.IdleMs);
        b.Settle();
        int idle = music.NowAsked;
        b.Advance(30_000);
        b.Settle();
        Eq(idle, music.NowAsked, "music: nothing asked 10 min after the last key");
        b.Key();
        b.Advance(5_000);
        b.Pump(() => music.NowAsked == idle + 1, "music: the next key asks within 5 s");
        b.Settle();

        // An answer asked before a control describes what played until then: dropped. The refresh 700 ms later shows the new.
        music.Gate = new TaskCompletionSource<bool>();
        b.Advance(5_000);
        b.Pump(() => music.NowAsked == idle + 2, "music: a question under way");
        int beforeControl = calls;
        string err = "x";
        MusicRepo.Control(MusicRepo.Sources()[0], MusicControl.Next, e => err = e);
        b.Pump(() => err == null, "music: the control");
        Eq("next", string.Join(",", music.Controls), "music: the control reached the service");
        music.Np = new NowPlaying("Nächstes Lied", "Band", null, true, 0, 180_000, "Fernseher", "tv", 30);
        music.Gate.SetResult(true);
        music.Gate = null;
        b.Settle();
        Eq(beforeControl, calls, "music: the answer from before the control is dropped");
        b.Advance(700);
        b.Pump(() => calls == beforeControl + 1, "music: the refresh after the control");
        Eq("Nächstes Lied", seen?.Np.Title, "music: the new track");
        MusicRepo.Unwatch(owner);
        int after = music.NowAsked;
        b.Advance(30_000);
        b.Settle();
        Eq(after, music.NowAsked, "music: nothing asked without a watcher");

        // Start's glance: what plays, else what played last.
        MusicGlance g = null;
        MusicRepo.Glance(x => g = x);
        b.Pump(() => g != null, "music: a glance");
        Eq("Nächstes Lied", g?.Now?.Np.Title, "music: the glance sees what plays");
        music.Np = null;
        g = null;
        MusicRepo.Glance(x => g = x);
        b.Pump(() => g != null, "music: a glance at nothing playing");
        Eq(null, g?.Now, "music: nothing plays");
        Eq("Altes Lied", g?.Last?.Item.Title, "music: what played last");
        var playing = Task.Run(() => MusicRepo.PlayingBlocking());
        b.Pump(() => playing.IsCompleted, "music: the API's question");
        Eq(false, playing.Result, "music: nothing plays for the API");

        music.Np = new NowPlaying("Lied", "Band", null, true, 1_000, 200_000, "Fernseher", "tv", 30, album: "Album");
        b.Settle();
    }

    static void Games(ContentBench b)
    {
        var games = b.Games;
        // At once from the config, then with what the account says.
        IReadOnlyList<Console> got = null;
        int answers = 0;
        GamesRepo.Consoles(l => { got = l; answers++; });
        Eq(1, answers, "games: the consoles at once");
        Eq("ps5,switch", string.Join(",", got.Select(c => c.Id)), "games: the config's consoles");
        Eq(ConsoleState.Ready, got[0].State, "games: the TV can switch to it");
        Eq("HDMI 3", got[0].Input, "games: its input");
        Eq(ConsoleState.Unknown, got[1].State, "games: input unknown, no account");
        b.Pump(() => answers == 2, "games: the account's answer");
        Eq(1, games.RecentAsked, "games: the account asked once");
        Eq("Astro,Horizon", string.Join(",", got[0].Recent.Select(t => t.Name)), "games: recently played");
        // Every page, card and API call together: nothing asked again within 5 minutes.
        GamesRepo.Consoles(l => answers++);
        Eq(3, answers, "games: again at once");
        var played = Task.Run(() => GamesRepo.PlayedBlocking("ps5"));
        b.Pump(() => played.IsCompleted, "games: the API");
        b.Settle();
        Eq(1, games.RecentAsked, "games: the API's call uses the pages' answer");
        Eq("PlayStation", played.Result.Single().Name, "games: the API's account");
        Eq("Astro", played.Result.Single().Recent.FirstOrDefault()?.Name, "games: the API's titles");
        b.Advance(FiveMin + 1);
        games.Playing = new PlayedTitle("g", "Gran Turismo", null, null, null);
        GamesRepo.Consoles(l => { got = l; answers++; });
        b.Pump(() => games.RecentAsked == 2, "games: after 5 minutes");
        b.Pump(() => got[0].State == ConsoleState.Online, "games: online");
        Eq("Gran Turismo", got[0].Playing?.Name, "games: what runs now");
        True(got[0].Online, "games: the console is online");
        Eq(2, games.PresenceAsked, "games: presence asked with the titles");

        // Starting it: the wake device first, then the input.
        b.ClearEvents();
        string err = "x";
        GamesRepo.Start(got[0], e => err = e);
        b.Pump(() => err == null, "games: started");
        Eq("activate button.wake,input HDMI3", b.Seen(), "games: woken, then switched");
        string hint = null;
        GamesRepo.Start(got[1], e => hint = e);
        Eq("Eingang unbekannt", hint, "games: an unknown input says what to do");
        Eq("asset:sources/ps5_card.jpg", WithAssets(() => GamesRepo.ArtUrl("ps5")), "games: the shipped card picture");
        Eq(null, WithAssets(() => GamesRepo.ArtUrl("atari")), "games: no picture for an unknown console");
        // The whole key art at 1920 where a console fills the screen (Android 6dd827b); without one the card.
        Eq("asset:sources/ps5_wall.jpg", WithAssets(() => GamesRepo.WallUrl("ps5")), "games: the shipped wall picture");
        Eq(null, WithAssets(() => GamesRepo.WallUrl("atari")), "games: no wall for an unknown console");
        Eq("phone:fakepsn", GamesRepo.Account(got[0])?.SetupRoute, "games: the account's status");
    }

    static void LiveSources(ContentBench b)
    {
        // Tizen's live TV (owner 2026-11-27): a source of category live (the TV box on an input), not a console, started
        // like one: its wake device, then its input (Samsung's Anynet+ then wakes the box).
        var cfg = PluginRegistry.Config;
        var before = cfg.Sources();
        Eq(0, GamesRepo.LiveSources().Count, "live: none among the bench's sources");
        var lineup = b.Demo.LiveTv;
        b.Demo.LiveTv = null;
        True(!Nav.Sections(Nav.Watch, cfg).Any(d => d.Key == "live"), "live: no Live-TV section without one (nor a live TV plugin)");
        b.Demo.LiveTv = lineup;
        var list = before.ToList();
        list.Insert(0, new ExternalSource { Id = "tvbox", Category = ExternalSource.Live, Name = "TV-Box", Short = "TV-Box", Source = "fakesrc:HDMI4",
            Wake = "button.wake" });
        cfg.SetSources(list);
        var live = GamesRepo.LiveSources();
        Eq("tvbox", string.Join(",", live.Select(c => c.Id)), "live: the live source");
        Eq("HDMI 4|Ready", live[0].Input + "|" + live[0].State, "live: its input, and the TV can switch to it");
        True(GamesRepo.Current().All(c => c.Id != "tvbox"), "live: not a console on Spielen");
        Eq("tvbox", GamesRepo.ConsoleOf("tvbox")?.Id, "live: found by its id (the API, Start)");
        True(Nav.Sections(Nav.Watch, cfg).Any(d => d.Key == "live"), "live: Ansehen's Live-TV section");
        b.ClearEvents();
        string err = "x";
        GamesRepo.Start(live[0], e => err = e);
        b.Pump(() => err == null, "live: started");
        Eq("activate button.wake,input HDMI4", b.Seen(), "live: woken, then switched");
        cfg.SetSources(before);
    }

    /// <summary>[f] with the app's resource folder (src/Navi/res, where the console pictures are shipped).</summary>
    static T WithAssets<T>(Func<T> f)
    {
        var dir = GamesRepo.AssetDir;
        GamesRepo.AssetDir = Path.Combine(Repo, "src/Navi/res");
        try { return f(); }
        finally { GamesRepo.AssetDir = dir; }
    }

    static void Live(ContentBench b)
    {
        var live = (FakeLiveTv)b.Demo.LiveTv;
        IReadOnlyList<TvChannel> ch = null;
        LiveTvRepo.Channels(l => ch = l);
        b.Pump(() => ch != null, "live: the lineup");
        Eq("Eins,Zwei", string.Join(",", ch.Select(c => c.Name)), "live: the lineup in order");
        Eq(2, LiveTvRepo.ChannelsNow().Count, "live: the lineup as last read");
        int n = 0;
        LiveTvRepo.Guide(ch, 0, 3_600_000, x => n++);
        LiveTvRepo.Guide(ch, 0, 3_600_000, x => n++);
        b.Pump(() => n == 2, "live: the guide");
        Eq(1, live.GuideAsked, "live: one request for every page");
        LiveTvRepo.Channels(l => { });
        Eq(1, live.ChannelsAsked, "live: the lineup cached");
        var guide = Task.Run(() => LiveTvRepo.GuideBlocking(0, 3_600_000));
        b.Pump(() => guide.IsCompleted, "live: the API's guide");
        Eq("Sendung 1", guide.Result?.Guide["1"].FirstOrDefault()?.Title, "live: the API's guide");
    }
}
