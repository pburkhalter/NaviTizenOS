using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Player;
using static Check;

/// <summary>Android's ApiArgsTest, case by case: the API's arguments, checked in one place for REST bodies and MCP tools.</summary>
static class ApiArgsChecks
{
    static Dictionary<string, object> J(string s) => Check.O(s);

    /// <summary>[block] is refused with 400 and a message naming [hint].</summary>
    static void Refused(string hint, Action block)
    {
        try
        {
            block();
            Fail("accepted, expected a 400 about '" + hint + "'");
        }
        catch (ApiError e)
        {
            Eq(400, e.Status, "refusal status for '" + hint + "'");
            True(e.Message.Contains(hint), "'" + e.Message + "' should mention '" + hint + "'");
        }
    }

    static void Run()
    {
        PlayTargets();
        PlayOptions();
        PlayRefusals();
        PlayerActions();
        PlayerValues();
        PlayerRefusals();
        Navigate();
        NavigateRefusals();
        Keys();
        Tv();
        Clients();
        LibraryDefaultsAndTheQueryItAsks();
        LibraryArgumentsMapToTheQuery();
        LibraryQueryParametersAsHomeAssistantSendsThem();
        LibraryRefusals();
        LibraryItemIds();
        PlayedAndFavorite();
        GenresByIdOrNameUmlautsAsTheyCome();
        Speaker();
        OmniAcceptsTypedSearchOrALibraryId();
    }

    /// <summary>Android's speaker (3bfaaeb): a speaker of the home, the action, its value.</summary>
    static void Speaker()
    {
        var send = ApiArgs.Speaker(J("{\"speaker\":\"media_player.living\",\"action\":\"send\"}"));
        Eq("media_player.living", send.Speaker, "speaker: the id");
        Eq("send", send.Action, "speaker: send");
        Eq(null, send.Uri, "speaker: send what plays");
        Eq("spotify:album:x", ApiArgs.Speaker(J("{\"speaker\":\"media_player.living\",\"action\":\"send\",\"uri\":\"spotify:album:x\"}")).Uri, "speaker: send a uri");
        Eq(35, ApiArgs.Speaker(J("{\"speaker\":\"media_player.living\",\"action\":\"volume\",\"volume\":35}")).Volume, "speaker: volume");
        Eq("media_player.kitchen", string.Join(",", ApiArgs.Speaker(J("{\"speaker\":\"media_player.living\",\"action\":\"group\",\"members\":[\"media_player.kitchen\"]}")).Members),
            "speaker: group members");
        Eq("next", ApiArgs.Speaker(J("{\"speaker\":\"media_player.living\",\"action\":\"NEXT\"}")).Action, "speaker: any case");
        Refused("speaker missing", () => ApiArgs.Speaker(J("{\"action\":\"play\"}")));
        Refused("speaker: letters", () => ApiArgs.Speaker(J("{\"speaker\":\"a b\",\"action\":\"play\"}")));
        Refused("action: one of", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"louder\"}")));
        Refused("volume: 0 to 100", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"volume\",\"volume\":120}")));
        Refused("volume: 0 to 100", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"volume\"}")));
        Refused("members missing", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"group\"}")));
        Refused("members: speaker ids", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"group\",\"members\":[\"a b\"]}")));
        Refused("members: a list", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"group\",\"members\":\"media_player.y\"}")));
        Refused("uri only with send", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"play\",\"uri\":\"spotify:album:x\"}")));
        Refused("uri: at most 256", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"send\",\"uri\":\"" + new string('a', 257) + "\"}")));
        Refused("unknown", () => ApiArgs.Speaker(J("{\"speaker\":\"media_player.x\",\"action\":\"play\",\"room\":\"x\"}")));
    }

    /// <summary>Android's ApiArgsTest.omniAcceptsTypedSearchOrALibraryId (96f3733).</summary>
    static void OmniAcceptsTypedSearchOrALibraryId()
    {
        var music = ApiArgs.Omni(J("{\"kind\":\"music\",\"query\":\"Self Control\",\"play\":true}"));
        Eq("music", music.Kind, "omni: the kind");
        Eq("Self Control", music.Query, "omni: the query");
        True(music.Play, "omni: play");
        True(!ApiArgs.Omni(J("{\"itemId\":\"demo:movie\"}")).Play, "omni: shows by default");
        Eq("movie", ApiArgs.Omni(J("{\"kind\":\"Movie\",\"query\":\"x\"}")).Kind, "omni: the kind in any case");
        var nav = ApiArgs.Navigate(J("{\"screen\":\"omni\",\"itemId\":\"demo:movie\"}"), Cats);
        True(nav.Screen == "omni" && nav.ItemId == "demo:movie", "navigate: screen omni with an itemId");
        Eq(null, ApiArgs.Navigate(J("{\"itemId\":\"demo:movie\"}"), Cats).Screen, "navigate: an itemId alone has no screen");
        Refused("kind", () => ApiArgs.Omni(J("{\"query\":\"Dune\"}")));
        Refused("exactly one", () => ApiArgs.Omni(J("{\"kind\":\"movie\",\"query\":\"Dune\",\"itemId\":\"demo:movie\"}")));
        Refused("exactly one", () => ApiArgs.Omni(J("{\"kind\":\"movie\"}")));
        Refused("music uses query", () => ApiArgs.Omni(J("{\"kind\":\"music\",\"itemId\":\"demo:movie\"}")));
        Refused("kind: movie, series or music", () => ApiArgs.Omni(J("{\"kind\":\"game\",\"query\":\"x\"}")));
        Refused("Invalid library itemId", () => ApiArgs.Omni(J("{\"itemId\":\"../x\"}")));
        Refused("unknown argument", () => ApiArgs.Omni(J("{\"title\":\"x\"}")));
        Refused("itemId stands alone", () => ApiArgs.Navigate(J("{\"screen\":\"omni\",\"itemId\":\"x\",\"view\":\"poster\"}"), Cats));
    }

    static void PlayedAndFavorite()
    {
        Eq(("s0", true), ApiArgs.ItemFlag(J("{\"itemId\":\"s0\",\"played\":true}"), "played"), "played: an item and true");
        Eq(("s0:2", false), ApiArgs.ItemFlag(J("{\"itemId\":\"s0:2\",\"played\":\"false\"}"), "played"), "played: a season and a text false");
        Eq(("m1", true), ApiArgs.ItemFlag(J("{\"itemId\":\"m1\",\"favorite\":true}"), "favorite"), "favorite: an item");
        Refused("played", () => ApiArgs.ItemFlag(J("{\"itemId\":\"s0\"}"), "played"));
        Refused("played", () => ApiArgs.ItemFlag(J("{\"itemId\":\"s0\",\"played\":\"ja\"}"), "played"));
        Refused("itemId", () => ApiArgs.ItemFlag(J("{\"played\":true}"), "played"));
        Refused("itemId", () => ApiArgs.ItemFlag(J("{\"itemId\":\"../x\",\"played\":true}"), "played"));
        Refused("unknown", () => ApiArgs.ItemFlag(J("{\"itemId\":\"s0\",\"favorite\":true}"), "played"));
    }

    // ---- play -------------------------------------------------------------------------------------------------------

    static void PlayTargets()
    {
        Eq(new PlayTarget.Query("Dune"), ApiArgs.Play(J("{\"query\":\"  Dune \"}")).Target, "play: query trimmed");
        Eq(new PlayTarget.Item("demo:movie"), ApiArgs.Play(J("{\"itemId\":\"demo:movie\"}")).Target, "play: itemId");
        Eq(PlayTarget.Continue, ApiArgs.Play(J("{\"continue\":true}")).Target, "play: continue");
        Eq(new PlayTarget.SeriesNext("Slow Horses"), ApiArgs.Play(J("{\"series\":\"Slow Horses\",\"next\":true}")).Target, "play: series next");
        // next is optional with series; Home Assistant's templates send booleans as text.
        Eq(new PlayTarget.SeriesNext("Slow Horses"), ApiArgs.Play(J("{\"series\":\"Slow Horses\"}")).Target, "play: series without next");
        Eq(PlayTarget.Continue, ApiArgs.Play(J("{\"continue\":\"true\"}")).Target, "play: continue as text");
    }

    static void PlayOptions()
    {
        var a = ApiArgs.Play(J("{\"continue\":true,\"fromStart\":true,\"audio\":\"DE\",\"subtitle\":\"off\"}"));
        True(a.FromStart, "play: fromStart");
        Eq(new TrackArg.Language("de"), a.Audio, "play: audio language");
        Eq(TrackArg.Off, a.Subtitle, "play: subtitle off");
        True(a.AutoPlay, "play: autoPlay by default");
        var b = ApiArgs.Play(J("{\"query\":\"x\",\"audio\":2,\"subtitle\":\"3\",\"autoPlay\":false}"));
        True(!b.FromStart, "play: not fromStart");
        Eq(new TrackArg.Index(2), b.Audio, "play: audio index");
        Eq(new TrackArg.Index(3), b.Subtitle, "play: subtitle index as text");
        True(!b.AutoPlay, "play: autoPlay false");
    }

    static void PlayRefusals()
    {
        Refused("one of", () => ApiArgs.Play(J("{}")));
        Refused("one of", () => ApiArgs.Play(J("{\"query\":\"a\",\"itemId\":\"b\"}")));
        Refused("continue", () => ApiArgs.Play(J("{\"continue\":false}")));
        Refused("next needs series", () => ApiArgs.Play(J("{\"next\":true}")));
        Refused("itemId", () => ApiArgs.Play(J("{\"itemId\":\"../../etc\"}")));
        Refused("at most", () => ApiArgs.Play(J("{\"query\":\"" + new string('x', 201) + "\"}")));
        Refused("audio", () => ApiArgs.Play(J("{\"query\":\"x\",\"audio\":\"off\"}")));
        Refused("subtitle", () => ApiArgs.Play(J("{\"query\":\"x\",\"subtitle\":\"deutsch\"}")));
        Refused("unknown argument", () => ApiArgs.Play(J("{\"query\":\"x\",\"volume\":3}")));
        Refused("fromStart", () => ApiArgs.Play(J("{\"query\":\"x\",\"fromStart\":\"yes\"}")));
    }

    // ---- player -----------------------------------------------------------------------------------------------------

    static void PlayerActions()
    {
        Eq(new PlayerCommand.Act(PlayerAction.Pause), ApiArgs.Player(J("{\"action\":\"pause\"}")), "player: pause");
        Eq(new PlayerCommand.Act(PlayerAction.Forward, 30), ApiArgs.Player(J("{\"action\":\"forward\"}")), "player: forward 30 s by default");
        Eq(new PlayerCommand.Act(PlayerAction.Back, 10), ApiArgs.Player(J("{\"action\":\"back\"}")), "player: back 10 s by default");
        Eq(new PlayerCommand.Act(PlayerAction.Forward, 90), ApiArgs.Player(J("{\"action\":\"forward\",\"seconds\":\"90\"}")), "player: seconds as text");
        Refused("action", () => ApiArgs.Player(J("{\"action\":\"jump\"}")));
        Refused("seconds", () => ApiArgs.Player(J("{\"action\":\"pause\",\"seconds\":5}")));
        Refused("seconds", () => ApiArgs.Player(J("{\"action\":\"forward\",\"seconds\":0}")));
        Refused("seconds", () => ApiArgs.Player(J("{\"action\":\"back\",\"seconds\":7200}")));
    }

    static void PlayerValues()
    {
        Eq(new PlayerCommand.SeekTo(120_000), ApiArgs.Player(J("{\"seekMs\":120000}")), "player: seekMs");
        Eq(new PlayerCommand.SeekPercent(50.0), ApiArgs.Player(J("{\"seekPercent\":50}")), "player: seekPercent");
        Eq(new PlayerCommand.Audio(new TrackArg.Index(1)), ApiArgs.Player(J("{\"audio\":1}")), "player: audio index");
        Eq(new PlayerCommand.Audio(new TrackArg.Language("de")), ApiArgs.Player(J("{\"audio\":\"de\"}")), "player: audio language");
        Eq(new PlayerCommand.Subtitle(TrackArg.Off), ApiArgs.Player(J("{\"subtitle\":\"off\"}")), "player: subtitle off");
        Eq(new PlayerCommand.Speed(1.5f), ApiArgs.Player(J("{\"speed\":1.5}")), "player: speed 1.5");
        Eq(new PlayerCommand.Speed(1f), ApiArgs.Player(J("{\"speed\":1}")), "player: speed 1");
        Eq(new PlayerCommand.SetQuality(Quality.Original), ApiArgs.Player(J("{\"quality\":\"original\"}")), "player: quality original");
        Eq(new PlayerCommand.SetQuality(Quality.Auto), ApiArgs.Player(J("{\"quality\":\"Auto\"}")), "player: quality auto");
        Eq(new PlayerCommand.SetQuality(10_000_000), ApiArgs.Player(J("{\"quality\":10}")), "player: quality 10 Mbit/s");
        Eq(new PlayerCommand.SetFit(Fit.Fill), ApiArgs.Player(J("{\"fit\":\"fill\"}")), "player: fit fill");
    }

    static void PlayerRefusals()
    {
        Refused("exactly one", () => ApiArgs.Player(J("{}")));
        Refused("exactly one", () => ApiArgs.Player(J("{\"action\":\"pause\",\"speed\":1}")));
        Refused("seekMs", () => ApiArgs.Player(J("{\"seekMs\":-1}")));
        Refused("seekMs", () => ApiArgs.Player(J("{\"seekMs\":\"soon\"}")));
        Refused("seekPercent", () => ApiArgs.Player(J("{\"seekPercent\":101}")));
        Refused("speed", () => ApiArgs.Player(J("{\"speed\":3}")));
        Refused("quality", () => ApiArgs.Player(J("{\"quality\":8}")));
        Refused("quality", () => ApiArgs.Player(J("{\"quality\":\"best\"}")));
        Refused("fit", () => ApiArgs.Player(J("{\"fit\":\"zoom\"}")));
        Refused("audio", () => ApiArgs.Player(J("{\"audio\":-1}")));
        Refused("audio", () => ApiArgs.Player(J("{\"audio\":true}")));
    }

    // ---- navigate ---------------------------------------------------------------------------------------------------

    static readonly IReadOnlyList<string> Cats = new[] { "general", "look", "watch" };

    static void Navigate()
    {
        Eq("start", ApiArgs.Navigate(J("{}"), Cats).Screen, "navigate: start by default");
        Eq("series", ApiArgs.Navigate(J("{\"screen\":\"Series\"}"), Cats).Screen, "navigate: screen lowercase");
        var v = ApiArgs.Navigate(J("{\"screen\":\"series\",\"view\":\"poster\"}"), Cats);
        Eq("series", v.Screen, "navigate: series with a view");
        Eq("poster", v.View, "navigate: the view");
        Eq("all", ApiArgs.Navigate(J("{\"screen\":\"home\",\"view\":\"all\"}"), Cats).View, "navigate: home's view");
        Eq("look", ApiArgs.Navigate(J("{\"screen\":\"settings\",\"category\":\"look\"}"), Cats).Category, "navigate: a settings category");
        var i = ApiArgs.Navigate(J("{\"itemId\":\"demo:movie\"}"), Cats);
        Eq("demo:movie", i.ItemId, "navigate: itemId");
        Eq(null, i.Screen, "navigate: itemId without a screen");
        True(ApiArgs.Navigate(J("{\"back\":true}"), Cats).Back, "navigate: back");
        True(ApiArgs.Navigate(J("{\"home\":true}"), Cats).Home, "navigate: home");
    }

    static void NavigateRefusals()
    {
        Refused("view for series", () => ApiArgs.Navigate(J("{\"screen\":\"series\",\"view\":\"all\"}"), Cats));
        Refused("view goes with", () => ApiArgs.Navigate(J("{\"screen\":\"music\",\"view\":\"poster\"}"), Cats));
        Refused("need a screen", () => ApiArgs.Navigate(J("{\"view\":\"poster\"}"), Cats));
        Refused("category goes with", () => ApiArgs.Navigate(J("{\"screen\":\"watch\",\"category\":\"look\"}"), Cats));
        Refused("category: one of", () => ApiArgs.Navigate(J("{\"screen\":\"settings\",\"category\":\"secret\"}"), Cats));
        Refused("stand alone", () => ApiArgs.Navigate(J("{\"back\":true,\"screen\":\"start\"}"), Cats));
        Refused("stand alone", () => ApiArgs.Navigate(J("{\"back\":true,\"home\":true}"), Cats));
        Refused("itemId stands alone", () => ApiArgs.Navigate(J("{\"itemId\":\"x\",\"screen\":\"home\"}"), Cats));
        Refused("unknown argument", () => ApiArgs.Navigate(J("{\"page\":\"start\"}"), Cats));
    }

    // ---- keys, TV, clients ------------------------------------------------------------------------------------------

    static void Keys()
    {
        var k = ApiArgs.RemoteKeys(J("{\"keys\":[\"up\",\"OK\",\"back\",\"menu\",\"play_pause\"]}"));
        Eq("up,ok,back,menu,play_pause", string.Join(",", k.Select(x => x.Name)), "keys: names lowercase");
        // Tizen: DALi's key names (Android: KeyEvent codes).
        Eq("Up", k[0].Key, "keys: up");
        Eq("Return", k[1].Key, "keys: ok");
        Eq("XF86Back", k[2].Key, "keys: back");
        Eq(ApiArgs.Menu, k[3].Key, "keys: menu is Navi's Start");
        Eq("XF86PlayBack", k[4].Key, "keys: play_pause");
        Eq(1, ApiArgs.RemoteKeys(J("{\"key\":\"down\"}")).Count, "keys: one key");
        Refused("unknown key", () => ApiArgs.RemoteKeys(J("{\"keys\":[\"home\"]}")));
        Refused("1 to", () => ApiArgs.RemoteKeys(J("{\"keys\":[]}")));
        Refused("1 to", () => ApiArgs.RemoteKeys(J("{\"keys\":[" + string.Join(",", Enumerable.Repeat("\"up\"", 17)) + "]}")));
        Refused("key names", () => ApiArgs.RemoteKeys(J("{\"keys\":[1]}")));
    }

    static void Tv()
    {
        True(ApiArgs.Power(J("{\"on\":true}")), "tv: power on");
        True(!ApiArgs.Power(J("{\"on\":\"false\"}")), "tv: power off as text");
        Refused("on", () => ApiArgs.Power(J("{}")));
        Eq(30, ApiArgs.Volume(J("{\"level\":30}")).Level, "tv: level");
        // JSON's "+2" as Home Assistant may write it, and as text.
        Eq(2, ApiArgs.Volume(J("{\"step\":+2}")).Step, "tv: step +2");
        Eq(2, ApiArgs.Volume(J("{\"step\":\"+2\"}")).Step, "tv: step \"+2\"");
        Eq(-3, ApiArgs.Volume(J("{\"step\":-3}")).Step, "tv: step -3");
        Eq(true, ApiArgs.Volume(J("{\"mute\":true}")).Muted, "tv: mute");
        Refused("level", () => ApiArgs.Volume(J("{\"level\":101}")));
        Refused("step", () => ApiArgs.Volume(J("{\"step\":0}")));
        Refused("step", () => ApiArgs.Volume(J("{\"step\":50}")));
        Refused("exactly one", () => ApiArgs.Volume(J("{\"level\":3,\"mute\":true}")));
    }

    static void Clients()
    {
        Eq("Home Assistant", ApiArgs.ClientName(J("{\"name\":\" Home Assistant \"}")), "clients: name trimmed");
        Refused("name", () => ApiArgs.ClientName(J("{}")));
        Refused("name", () => ApiArgs.ClientName(J("{\"name\":\"" + new string('x', 41) + "\"}")));
        Refused("name", () => ApiArgs.ClientName(J("{\"name\":\"a\\u0007b\"}")));
        Eq("abc_DEF-1", ApiArgs.ClientId("abc_DEF-1"), "clients: an id");
        Refused("client id", () => ApiArgs.ClientId("../x"));
    }

    // ---- library ----------------------------------------------------------------------------------------------------

    static void LibraryDefaultsAndTheQueryItAsks()
    {
        var a = ApiArgs.Library(J("{}"));
        Eq(null, a.Kind, "library: no kind");
        Eq(MediaSort.Name, a.Sort, "library: by name");
        Eq(ApiArgs.LibraryDefault, a.Limit, "library: default limit");
        var q = a.MediaQuery(null);
        // Without kind: movies and series together; only the facts the answer shows, the smallest picture.
        Eq(MediaKind.Other, q.Kind, "library: both kinds");
        Eq("Overview,Genres,LastPlayed", string.Join(",", q.Facts), "library: the facts it shows");
        Eq((ImageKind?)ImageKind.Poster, q.Image, "library: the poster");
        Eq(0, q.Start, "library: from the start");
        Eq(null, q.Search, "library: no search");
        Eq(null, q.Genre, "library: no genre");
    }

    static void LibraryArgumentsMapToTheQuery()
    {
        var a = ApiArgs.Library(J("{\"kind\":\"Series\",\"query\":\" Aurora \",\"genre\":\"Komödie\",\"unplayed\":true,\"resumable\":\"true\"," +
            "\"sort\":\"played\",\"reversed\":\"false\",\"year\":\"2021\",\"limit\":30}"));
        Eq("Komödie", a.Genre, "library: the genre as given");
        var q = a.MediaQuery("g17");
        Eq(MediaKind.Series, q.Kind, "library: kind series");
        Eq("Aurora", q.Search, "library: search trimmed");
        Eq("g17", q.Genre, "library: the genre's id");
        True(q.Unplayed, "library: unplayed");
        True(q.Resumable, "library: resumable");
        Eq(MediaSort.Played, q.Sort, "library: sort played");
        True(!q.Reversed, "library: not reversed");
        Eq(2021, q.Year, "library: year as text");
        Eq(30, q.Limit, "library: limit");
        Eq(MediaKind.Movie, ApiArgs.Library(J("{\"kind\":\"movie\"}")).MediaQuery(null).Kind, "library: kind movie");
        foreach (var s in ApiArgs.Sorts)
            Eq(s, ApiArgs.Library(J("{\"kind\":\"movie\",\"sort\":\"" + s + "\"}")).Sort.ToString().ToLowerInvariant(), "library: sort " + s);
    }

    static Dictionary<string, object> Q(params (string k, string v)[] kv) => kv.ToDictionary(x => x.k, x => (object)x.v);

    static void LibraryQueryParametersAsHomeAssistantSendsThem()
    {
        // REST: every value a text; an empty one is "not given".
        var a = ApiArgs.Library(Q(("kind", ""), ("query", ""), ("genre", ""), ("unplayed", ""), ("sort", ""), ("year", ""), ("limit", "5")));
        Eq(null, a.Kind, "library params: empty kind");
        Eq(null, a.Text, "library params: empty query");
        Eq(null, a.Genre, "library params: empty genre");
        True(!a.Unplayed, "library params: empty unplayed");
        Eq(MediaSort.Name, a.Sort, "library params: empty sort");
        Eq(0, a.Year, "library params: empty year");
        Eq(5, a.Limit, "library params: limit 5");
        Eq(null, ApiArgs.LibraryKind(Q(("kind", ""))), "genres params: empty kind");
        Eq((MediaKind?)MediaKind.Series, ApiArgs.LibraryKind(Q(("kind", "series"))), "genres params: kind series");
        Eq(ApiArgs.LibraryDefault, ApiArgs.ContinueLimit(J("{}")), "continue: default limit");
        Eq(3, ApiArgs.ContinueLimit(Q(("limit", "3"))), "continue: limit as text");
    }

    static void LibraryRefusals()
    {
        Refused("unknown argument 'genres'", () => ApiArgs.Library(J("{\"genres\":\"Drama\"}")));
        Refused("kind", () => ApiArgs.Library(J("{\"kind\":\"episode\"}")));
        Refused("sort", () => ApiArgs.Library(J("{\"sort\":\"random\"}")));
        Refused("limit", () => ApiArgs.Library(J("{\"limit\":31}")));
        Refused("limit", () => ApiArgs.Library(J("{\"limit\":0}")));
        Refused("limit", () => ApiArgs.ContinueLimit(J("{\"limit\":\"lots\"}")));
        Refused("year", () => ApiArgs.Library(J("{\"year\":21}")));
        Refused("unplayed", () => ApiArgs.Library(J("{\"unplayed\":\"yes\"}")));
        Refused("at most", () => ApiArgs.Library(J("{\"query\":\"" + new string('x', 201) + "\"}")));
        // A movie's progress and a series' are different things: these two need the kind.
        Refused("resumable needs kind", () => ApiArgs.Library(J("{\"resumable\":true}")));
        Refused("sort played needs kind", () => ApiArgs.Library(J("{\"sort\":\"played\"}")));
        Refused("unknown argument", () => ApiArgs.LibraryKind(J("{\"kind\":\"movie\",\"limit\":3}")));
    }

    static void LibraryItemIds()
    {
        Eq("0f3c0000000000000000000000000001", ApiArgs.LibraryItem(J("{\"itemId\":\"0f3c0000000000000000000000000001\"}")), "item: a Jellyfin id");
        Eq("s0e2.4", ApiArgs.LibraryItem(J("{\"itemId\":\"s0e2.4\"}")), "item: a demo id");
        Refused("itemId", () => ApiArgs.LibraryItem(J("{}")));
        Refused("itemId", () => ApiArgs.LibraryItem(J("{\"itemId\":\"../../Users\"}")));
        Refused("itemId", () => ApiArgs.LibraryItem(J("{\"itemId\":\"a b\"}")));
    }

    static void GenresByIdOrNameUmlautsAsTheyCome()
    {
        var genres = new[] { new Genre("g1", "Drama"), new Genre("g2", "Komödie"), new Genre("g3", "Science-Fiction"), new Genre("g4", "Abenteuer") };
        Eq("g2", ApiArgs.GenreOf("g2", genres)?.Id, "genre by id");
        foreach (var n in new[] { "Komödie", "komödie", "KOMÖDIE", "Komoedie", "komodie", " Komödie " }) Eq("g2", ApiArgs.GenreOf(n, genres)?.Id, "genre " + n);
        Eq("g3", ApiArgs.GenreOf("science-fiction", genres)?.Id, "genre science-fiction");
        Eq("g4", ApiArgs.GenreOf("abenteuer", genres)?.Id, "genre abenteuer");
        Eq(null, ApiArgs.GenreOf("Western", genres), "genre unknown");
        // Movies and series together: each name once.
        var union = ApiArgs.GenreUnion(new[] { new Genre("g1", "Drama"), new Genre("g2", "Komödie") }, new[] { new Genre("g1", "Drama"), new Genre("g9", "Krimi") });
        Eq("Drama,Komödie,Krimi", string.Join(",", union.Select(g => g.Name)), "genres of both, each name once");
    }
}
