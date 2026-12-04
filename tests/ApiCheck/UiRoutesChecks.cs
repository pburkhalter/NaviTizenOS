using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Net;
using static Check;

/// <summary>
/// P28's UI-bound routes and tools over TLS (Android's Actions/Api/Mcp for navigate, keys, play, the player, the state's
/// destination/nav/player/tv, the TV's power/volume/state and the background; Android has no test of them): the service's
/// requests to the UI go through the real <see cref="UiRequests"/> to a fake UI port (<see cref="FakeTv.Answer"/>) that
/// answers by the request's id on another thread, the commands that raise Navi are recorded, the TV is a fake TV plugin
/// behind <see cref="TvControl"/>, the library the demo's (ui.demo). Runs after RoutesChecks on a server of its own.
/// </summary>
static class UiRoutesChecks
{
    const int Order = 2;
    static int port;
    static string pin;
    static readonly FakeTv tv = new FakeTv();
    static DateTime windowStart = DateTime.MinValue;
    static int inWindow;

    /// <summary>A TV plugin that records its calls and answers as told (TvControl's own checks use the same idea).</summary>
    sealed class FakeRemote : TvRemoteBase
    {
        public bool Ready = true;
        public readonly List<string> Calls = new List<string>();
        public override string Id => "faketv";
        public override string Name => "Fake TV";
        public override PluginStatus Status() => new PluginStatus(Ready, Ready ? "paired" : "not paired");
        public override Task Keys(params string[] keys) { lock (Calls) Calls.Add("keys " + string.Join(",", keys)); return Task.CompletedTask; }
        public override Task<bool> Power(bool on) { lock (Calls) Calls.Add("power " + on); return Task.FromResult(true); }
        public override Task<bool> SetVolume(int level) { lock (Calls) Calls.Add("volume " + level); return Task.FromResult(true); }
        public override Task<bool> StepVolume(int delta) { lock (Calls) Calls.Add("step " + delta); return Task.FromResult(true); }
        public override Task<bool> SetMuted(bool muted) { lock (Calls) Calls.Add("mute " + muted); return Task.FromResult(false); }
        public override Task<TvState> State() => Task.FromResult(new TvState(true, "HDMI4", 11, false));
        public string Last() { lock (Calls) return Calls.LastOrDefault() ?? ""; }
    }

    static async Task<Http.Response> Call(string method, string path, object body = null, string token = null,
        string contentType = "application/json", Dictionary<string, string> headers = null)
    {
        // The server allows 60 requests per 10 s per address: wait for the window when the checks would pass it.
        if (DateTime.UtcNow - windowStart > TimeSpan.FromSeconds(10)) { windowStart = DateTime.UtcNow; inWindow = 0; }
        if (++inWindow > 55)
        {
            await Task.Delay(windowStart.AddSeconds(10.3) - DateTime.UtcNow);
            windowStart = DateTime.UtcNow;
            inWindow = 1;
        }
        var h = WebSetupChecks.Browser(method, path, headers, port);
        if (token != null) h["Authorization"] = "Bearer " + token;
        byte[] b = body == null ? null : body as byte[] ?? Encoding.UTF8.GetBytes(body is string s ? s : Json.Write(body));
        return await Http.Request(method, "https://127.0.0.1:" + port + path, h, b, contentType, timeoutMs: 20_000, pin: pin);
    }

    static Dictionary<string, object> O(params (string k, object v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

    static Dictionary<string, object> Rpc(int id, string method, object ps = null) =>
        O(("jsonrpc", "2.0"), ("id", id), ("method", method), ("params", ps ?? O()));

    static async Task<(string text, bool error)> Tool(string token, string name, Dictionary<string, object> args)
    {
        var r = (await Call("POST", "/mcp", Rpc(1, "tools/call", O(("name", name), ("arguments", args))), token)).Json().Obj("result");
        return (r.Arr("content").FirstOrDefault().Str("text"), r.Bool("isError"));
    }

    static async Task RunAsync()
    {
        Protocol();
        await Timing();
        DemoProvider.Install();
        PluginRegistry.Init(new AppHost { DataDir = Check.Dir });
        tv.DataDir = Check.Dir;
        var cert = ApiTls.LoadOrCreate(Check.Dir, NaviService.SelfSigned.Create, tv.Log);
        var fp = ApiStore.Fingerprint(Path.Combine(Check.Dir, ApiTls.CertFile));
        pin = Tls.NormalizePin(fp);
        var router = new ApiRouter(tv, "en", () => fp);
        // With the service's upload folder: PUT /music and the weather pictures stream their bodies to a file.
        var server = new ApiServer(0, cert, router.Handle, tv.Log, uploadDir: Path.Combine(Check.Dir, "uploads"), uploadRefusal: router.UploadRefusal);
        server.Start();
        port = server.Port;
        var token = ApiStore.AddClient("UI routes check");
        var cfg = PluginRegistry.Config;
        var remote = new FakeRemote();
        var realRemote = TvControl.Remote;
        try
        {
            cfg.Patch(O(("ui", O(("demo", true)))));
            await Tools(token);
            await Navigate(token);
            await Keys(token);
            await Play(token);
            await Player(token);
            TvControl.Remote = () => remote;
            await TvRoutes(token, remote);
            await State(token);
            await Music(token);
            await Weather(token);
            await OmniRoutes(token);
        }
        finally
        {
            TvControl.Remote = realRemote;
            tv.Answer = tv.Plain;
            cfg.Patch(O(("ui", O(("demo", false)))));
            MusicFile.Remove(Check.Dir);
            foreach (var c in ApiStore.Clients()) ApiStore.RemoveClient(c.Id);
            server.Stop();
        }
        True(!tv.Logs.Any(l => l.Contains(token)), "ui routes: no token is ever logged");
    }

    // ---- the request protocol (no server) -------------------------------------------------------------------------------

    /// <summary>The items a request carries and a reply's way back; what cannot be delivered.</summary>
    static void Protocol()
    {
        var items = UiProtocol.RequestItems("key", new Dictionary<string, string> { ["key"] = "Up", ["empty"] = "", ["none"] = null }, "r1");
        Eq("navi.cmd=key,navi.key=Up,navi.req=r1", string.Join(",", items.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)),
            "request items: the command, the non-empty arguments, the id");
        Eq(false, UiProtocol.RequestItems("say", null).ContainsKey(UiProtocol.Request), "a notification has no id");
        var done = UiReply.Done("Paused.", new Dictionary<string, object> { ["active"] = true });
        var (id, back) = UiReply.Read(k => done.Items("r7").TryGetValue(k, out var v) ? v : null);
        True(id == "r7" && back.Ok && back.Text == "Paused." && back.DataOrThrow().Bool("active"), "reply: the id, the message and the data come back");
        var refused = UiReply.Refused(409, "nope");
        (id, back) = UiReply.Read(k => refused.Items("r8").TryGetValue(k, out var v) ? v : null);
        True(back.Status == 409 && back.Text == "nope" && back.Data == null, "reply: a refusal keeps its status and reason");
        try { back.MessageOrThrow(); Fail("a refusal throws"); }
        catch (ApiError e) { True(e.Status == 409 && e.Message == "nope", "a refusal is the API's error"); }
        Eq(400, UiReply.Refused(200, "x").Status, "a refusal is never 200");
        Eq(null, UiReply.Read(k => k == UiProtocol.Request ? "r9" : null).id, "a bundle without a status is no reply");
    }

    /// <summary>Ids match answers to their requests; a late or unknown answer is dropped; no UI is null at once; a busy one 503.</summary>
    static async Task Timing()
    {
        var sent = new List<IDictionary<string, string>>();
        bool deliver = true;
        var requests = new UiRequests(i => { lock (sent) sent.Add(i); return deliver; });
        var a = requests.Ask("player", null, 2000);
        var b = requests.Ask("key", new Dictionary<string, string> { ["key"] = "Up" }, 2000);
        string IdOf(int n) { lock (sent) return sent[n][UiProtocol.Request]; }
        True(IdOf(0) != IdOf(1), "each request its own id");
        True(requests.Received(k => UiReply.Done("second").Items(IdOf(1)).TryGetValue(k, out var v) ? v : null), "an answer finds its request");
        True(requests.Received(k => UiReply.Done("first").Items(IdOf(0)).TryGetValue(k, out var v) ? v : null), "the other answer too");
        Eq("first", (await a).Text, "answers in any order: the first");
        Eq("second", (await b).Text, "answers in any order: the second");
        Eq(false, requests.Received(k => UiReply.Done().Items("nobody").TryGetValue(k, out var v) ? v : null), "an unknown id is dropped");
        deliver = false;
        Eq(null, await requests.Ask("key", null, 2000), "the UI not reachable: null at once");
        Eq(0, requests.Waiting, "nothing waits for an undelivered request");
        deliver = true;
        await Throws(() => requests.Ask("key", null, 100), "Navi is busy", "no answer in time: 503");
        Eq(false, requests.Received(k => UiReply.Done().Items(IdOf(sent.Count - 1)).TryGetValue(k, out var v) ? v : null), "a late answer is dropped");
        Eq(0, requests.Waiting, "nothing waits after a timeout");
    }

    // ---- the routes -------------------------------------------------------------------------------------------------

    static async Task Tools(string token)
    {
        var names = (await Call("POST", "/mcp", Rpc(1, "tools/list"), token)).Json().Obj("result").Arr("tools").Select(t => t.Str("name")).ToList();
        foreach (var n in new[] { "navi_play_media", "navi_player_state", "navi_player_control", "navi_keys", "navi_tv_power", "navi_tv_volume", "navi_tv_state" })
            True(names.Contains(n), "tool listed with its action: " + n);
        // Every tool of McpTools, navi_tv_guide too (always offered, like Android's).
        foreach (var spec in McpTools.Base(ApiActions.Screens, ApiActions.Categories))
            True(names.Contains(spec.Name), "every tool of McpTools has its runner: " + spec.Name);
        var screens = (await Call("POST", "/mcp", Rpc(2, "tools/list"), token)).Json().Obj("result").Arr("tools")
            .First(t => t.Str("name") == "navi_open_screen").Obj("inputSchema").Obj("properties").Obj("screen").Arr("enum").Cast<string>().ToList();
        True(screens.Contains("series") && screens.Contains("for_you") && screens.Contains("phone") && !screens.Contains("share"),
            "navigate's screens: every destination and the phone page, no share: " + string.Join(",", screens));
    }

    static async Task Navigate(string token)
    {
        tv.Running = true; tv.Visible = true;
        var r = await Call("POST", "/api/v1/navigate", O(("screen", "series"), ("view", "poster")), token);
        True(r.Code == 200 && tv.Last() == "ui open screen=series,view=poster", "navigate series + view: Navi raised with both: " + tv.Last());
        r = await Call("POST", "/api/v1/navigate", O(("screen", "movies"), ("view", "wide")), token);
        Eq("Navi shows 'movies'.", r.Json().Str("message"), "navigate view");
        r = await Call("POST", "/api/v1/navigate", O(("screen", "home"), ("view", "all")), token);
        True(r.Code == 200 && tv.Last() == "ui open screen=home,view=all", "navigate home + view all");
        r = await Call("POST", "/api/v1/navigate", O(("screen", "settings"), ("category", "look")), token);
        True(r.Code == 200 && tv.Last() == "ui open screen=settings,category=look", "navigate settings + category: " + tv.Last());
        var lib = MediaRepo.Library();
        var movie = (await lib.Search("Echoes")).First();
        r = await Call("POST", "/api/v1/navigate", O(("itemId", movie.Id)), token);
        True(r.Code == 200 && tv.Last() == "ui open screen=watch,item=" + movie.Id, "navigate itemId: Ansehen with the item: " + tv.Last());
        Eq("Navi shows the details of 'Echoes'.", r.Json().Str("message"), "navigate itemId: its details");
        r = await Call("POST", "/api/v1/navigate", O(("itemId", "nothing-here")), token);
        True(r.Code == 404 && r.Json().Str("error") == "This title is not in the library.", "navigate itemId unknown: 404 in the UI language: " + r.Text());
        int n = tv.Count;
        r = await Call("POST", "/api/v1/navigate", O(("back", true)), token);
        True(r.Code == 200 && r.Json().Str("message") == "Back." && tv.Since(n).SequenceEqual(new[] { "ask key key=XF86Back" }),
            "navigate back: the remote's Back to the UI: " + string.Join(" | ", tv.Since(n)));
        tv.Visible = false;
        r = await Call("POST", "/api/v1/navigate", O(("back", true)), token);
        True(r.Code == 409 && r.Json().Str("error") == ApiActions.NotInFront, "navigate back behind another app: 409: " + r.Text());
        tv.Running = false;
        Eq(409, (await Call("POST", "/api/v1/navigate", O(("back", true)), token)).Code, "navigate back with Navi closed: 409");
        r = await Call("POST", "/api/v1/navigate", O(("home", true)), token);
        True(r.Code == 200 && r.Json().Str("message") == "Navi shows Start." && tv.Last() == "ui home", "navigate home: raised to Start: " + tv.Last());
        r = await Call("POST", "/api/v1/navigate", O(("screen", "setup:jellyfin")), token);
        True(r.Code == 200 && tv.Last() == "ui open screen=setup:jellyfin", "navigate setup:<plugin> with a setup flow");
        r = await Call("POST", "/api/v1/navigate", O(("screen", "setup:homeassistant")), token);
        True(r.Code == 400 && r.Json().Str("error").Contains("setup:<plugin>"), "navigate setup of a plugin without a flow: 400: " + r.Text());
        Eq(400, (await Call("POST", "/api/v1/navigate", O(("screen", "share")), token)).Code, "navigate share: none on a TV");
        PluginRegistry.Config.Patch(O(("ui", O(("navHide", new List<object> { "music" })))));
        r = await Call("POST", "/api/v1/navigate", O(("screen", "music")), token);
        True(r.Code == 400 && r.Json().Str("error").Contains("not available on this TV"), "navigate to a hidden destination: 400: " + r.Text());
        PluginRegistry.Config.Patch(O(("ui", O(("navHide", null)))));
        r = await Call("POST", "/api/v1/navigate", O(("screen", "for_you")), token);
        True(r.Code == 200 && tv.Last() == "ui open screen=for_you", "navigate to a section of Ansehen");
        var t = await Tool(token, "navi_open_screen", O(("screen", "series"), ("view", "compact")));
        True(!t.error && tv.Last() == "ui open screen=series,view=compact", "tool navi_open_screen with a view: " + t.text);
        t = await Tool(token, "navi_open_screen", O(("view", "compact")));
        True(t.error && t.text.Contains("need a screen"), "tool navi_open_screen: a view needs a screen: " + t.text);
    }

    static async Task Keys(string token)
    {
        tv.Running = true; tv.Visible = true;
        int n = tv.Count;
        var r = await Call("POST", "/api/v1/keys", O(("keys", new List<object> { "down", "ok", "play_pause" })), token);
        True(r.Code == 200 && r.Json().Str("message") == "Keys: down, ok, play_pause", "keys: answered: " + r.Text());
        Eq("ask key key=Down|ask key key=Return|ask key key=XF86PlayBack", string.Join("|", tv.Since(n)), "keys: each one in order as DALi names");
        tv.Visible = false;
        r = await Call("POST", "/api/v1/keys", O(("key", "up")), token);
        True(r.Code == 409 && r.Json().Str("error") == ApiActions.NotInFront, "keys behind another app: 409: " + r.Text());
        tv.Running = false;
        Eq(409, (await Call("POST", "/api/v1/keys", O(("key", "up")), token)).Code, "keys with Navi closed: 409");
        // "menu": Start first (Navi raised), the next keys once it is in front.
        n = tv.Count;
        r = await Call("POST", "/api/v1/keys", O(("keys", new List<object> { "menu", "right" })), token);
        True(r.Code == 200 && string.Join("|", tv.Since(n)) == "ui home|ask key key=Right", "keys menu: Start, then the next key: " + string.Join("|", tv.Since(n)));
        // The first keys are pressed before a refusal stops the rest.
        tv.Answer = (cmd, a) => cmd == "key" && a["key"] == "Left" ? UiReply.Refused(409, ApiActions.NotInFront) : tv.Plain(cmd, a);
        n = tv.Count;
        r = await Call("POST", "/api/v1/keys", O(("keys", new List<object> { "up", "left", "down" })), token);
        True(r.Code == 409 && tv.Since(n).Count == 2, "keys: a refusal stops the rest (the keys before were pressed)");
        tv.Answer = tv.Plain;
        r = await Call("POST", "/api/v1/keys", O(("keys", new List<object> { "up", "jump" })), token);
        True(r.Code == 400 && r.Json().Str("error").Contains("unknown key 'jump'"), "keys: names checked: " + r.Text());
        Eq(400, (await Call("POST", "/api/v1/keys", O(("keys", Enumerable.Repeat((object)"up", 17).ToList())), token)).Code, "keys: at most 16");
        var t = await Tool(token, "navi_keys", O(("keys", new List<object> { "back" })));
        True(!t.error && t.text == "Keys: back" && tv.Last() == "ask key key=XF86Back", "tool navi_keys: " + t.text);
    }

    /// <summary>
    /// Omni (Android 96f3733) on the demo: found by kind and query or by id, a series' episode to play; showing needs the
    /// UI's Omni page (until it is there: 503, nothing raised), playing goes the player's way; music plays on its service.
    /// </summary>
    static async Task OmniRoutes(string token)
    {
        tv.Running = true; tv.Visible = true;
        var lib = MediaRepo.Library();
        var movie = (await lib.Search("Echoes")).First();
        var next = (await lib.ContinueWatching(1)).First();
        int n = tv.Count;
        var r = await Call("POST", "/api/v1/omni", O(("kind", "movie"), ("query", "Echoes")), token);
        if (Omni.PageAvailable) True(r.Code == 200 && tv.Last().StartsWith("ask omni omni=", StringComparison.Ordinal), "omni: shown in the UI: " + r.Text());
        else True(r.Code == 503 && r.Json().Str("error") == Omni.Unavailable && tv.Since(n).Count == 0, "omni without its page: 503, nothing raised: " + r.Text());
        r = await Call("POST", "/api/v1/omni", O(("kind", "movie"), ("query", "Echoes"), ("play", true)), token);
        True(r.Code == 200 && tv.Last() == "ask play item=" + movie.Id && r.Json().Str("itemId") == movie.Id, "omni play: the film in the player: " + tv.Last());
        r = await Call("POST", "/api/v1/omni", O(("kind", "series"), ("query", "Aurora"), ("play", true)), token);
        True(r.Code == 200 && tv.Last() == "ask play item=" + next.Id, "omni play a series: the episode being watched: " + tv.Last());
        r = await Call("POST", "/api/v1/omni", O(("kind", "movie"), ("query", "Aurora"), ("play", true)), token);
        Eq(404, r.Code, "omni: a series is no movie");
        r = await Call("POST", "/api/v1/omni", O(("kind", "movie"), ("query", "Nichts davon")), token);
        True(r.Code == 404 && r.Json().Str("error") == "Nothing found for “Nichts davon”.", "omni: nothing found, in the UI language: " + r.Text());
        r = await Call("POST", "/api/v1/omni", O(("itemId", "nothing-here")), token);
        True(r.Code == 404 && r.Json().Str("error") == "This title is not in the library.", "omni: an unknown id: " + r.Text());
        Eq(400, (await Call("POST", "/api/v1/omni", O(("query", "Echoes")), token)).Code, "omni: a query needs its kind");
        r = await Call("POST", "/api/v1/navigate", O(("screen", "omni"), ("itemId", movie.Id)), token);
        Eq(Omni.PageAvailable ? 200 : 503, r.Code, "navigate screen omni with an item: Omni");
        Eq(400, (await Call("POST", "/api/v1/navigate", O(("screen", "omni")), token)).Code, "navigate screen omni alone: no such screen");
        var t = await Tool(token, "navi_omni", O(("kind", "movie"), ("query", "Echoes"), ("play", true)));
        True(!t.error && t.text.Contains("Echoes"), "tool navi_omni plays: " + t.text);
        // Music: the best hit of the ready services; without the page, play plays it on its service.
        var hit = (await SearchRepo.MusicBlocking("a")).FirstOrDefault();
        if (hit != null)
        {
            r = await Call("POST", "/api/v1/omni", O(("kind", "music"), ("query", hit.Item.Title), ("play", true)), token);
            True(r.Code == 200 && r.Json().Str("title") == hit.Item.Title, "omni music play: the exact title: " + r.Text());
        }
        else Fail("omni music: the demo finds no music");
        Eq(404, (await Call("POST", "/api/v1/omni", O(("kind", "music"), ("query", "zzz-nothing-zzz")), token)).Code, "omni music: nothing found");
    }

    static async Task Play(string token)
    {
        tv.Running = true; tv.Visible = true;
        var lib = MediaRepo.Library();
        var next = await lib.ContinueWatching(1);
        var r = await Call("POST", "/api/v1/play", O(("continue", true)), token);
        var o = r.Json();
        True(r.Code == 200 && o.Bool("ok") && o.Str("itemId") == next[0].Id, "play continue: the first Weiterschauen item: " + r.Text());
        True(o.Str("title").StartsWith("Aurora S") && o.Str("title").Contains(" · "), "play: an episode's title with its series and numbers: " + o.Str("title"));
        Eq("Playing '" + o.Str("title") + "'.", o.Str("message"), "play: the message");
        Eq("ask play item=" + next[0].Id, tv.Last(), "play with Navi in front: asked, at the saved position without the question");
        r = await Call("POST", "/api/v1/play", O(("series", "aurora"), ("next", true), ("fromStart", true), ("audio", "de"), ("subtitle", "off")), token);
        True(r.Code == 200 && tv.Last() == "ask play item=" + next[0].Id + ",start=0,audio=de,subtitle=off",
            "play series next: its next-up episode from the start with the track wishes: " + tv.Last());
        tv.Visible = false;
        var movie = (await lib.Search("Echoes")).First();
        r = await Call("POST", "/api/v1/play", O(("query", "Echoes"), ("audio", 2)), token);
        True(r.Code == 200 && tv.Last() == "ui play item=" + movie.Id + ",audio=2", "play behind another app: Navi raised with it: " + tv.Last());
        Eq("Echoes", r.Json().Str("title"), "play: a movie's title");
        tv.Visible = true;
        var series = (await lib.Search("Aurora")).First(i => i.Kind == MediaKind.Series);
        r = await Call("POST", "/api/v1/play", O(("itemId", series.Id)), token);
        True(r.Code == 200 && r.Json().Str("itemId") == next[0].Id, "play a series by id: its next-up episode");
        r = await Call("POST", "/api/v1/play", O(("itemId", movie.Id), ("autoPlay", false)), token);
        True(r.Code == 200 && tv.Last() == "ui open screen=watch,item=" + movie.Id, "play autoPlay false: its details page: " + tv.Last());
        foreach (var (body, error) in new[]
        {
            (O(("query", "Nichts davon")), "Nothing found for “Nichts davon”."),
            (O(("itemId", "nothing-here")), "This title is not in the library."),
            (O(("series", "Echoes")), "No series “Echoes” found."),
        })
        {
            r = await Call("POST", "/api/v1/play", body, token);
            True(r.Code == 404 && r.Json().Str("error") == error, "play: 404 in the UI language: " + r.Text());
        }
        tv.Answer = (cmd, a) => cmd == "play" ? UiReply.Refused(409, "no player here") : tv.Plain(cmd, a);
        r = await Call("POST", "/api/v1/play", O(("continue", true)), token);
        True(r.Code == 409 && r.Json().Str("error") == "no player here", "play: the UI's refusal comes through");
        tv.Answer = tv.Plain;
        Eq(400, (await Call("POST", "/api/v1/play", O(("continue", true), ("query", "x")), token)).Code, "play: exactly one target");
        var t = await Tool(token, "navi_play_media", O(("query", "Echoes")));
        True(!t.error && t.text.Contains("\"itemId\""), "tool navi_play_media: " + t.text);
    }

    static async Task Player(string token)
    {
        tv.Running = true; tv.Visible = true;
        var r = await Call("GET", "/api/v1/player", token: token);
        True(r.Code == 200 && !r.Json().Bool("active", true), "player without a video: inactive");
        var c = await Call("POST", "/api/v1/player", O(("action", "pause")), token);
        True(c.Code == 409 && c.Json().Str("error") == ApiActions.NoVideo, "player command without a video: 409: " + c.Text());
        tv.Running = false;
        Eq(false, (await Call("GET", "/api/v1/player", token: token)).Json().Bool("active", true), "player with Navi closed: inactive");
        Eq(409, (await Call("POST", "/api/v1/player", O(("action", "pause")), token)).Code, "player command with Navi closed: 409");
        tv.Running = true;
        // A player that plays: the UI answers with PlayerRemote's state and words.
        var bodies = new List<string>();
        var state = new Dictionary<string, object> { ["active"] = true, ["state"] = "playing", ["itemId"] = "x1", ["title"] = "Ferne Sterne", ["positionMs"] = 1000L, ["paused"] = false };
        tv.Answer = (cmd, a) =>
        {
            if (cmd != "player") return tv.Plain(cmd, a);
            if (!a.TryGetValue("body", out var body)) return UiReply.Done(data: state);
            lock (bodies) bodies.Add(body);
            var b = (Dictionary<string, object>)Json.Parse(body);
            return b.ContainsKey("audio") ? UiReply.Refused(404, "No such audio track (see GET /player).") : UiReply.Done("Paused.");
        };
        r = await Call("GET", "/api/v1/player", token: token);
        True(r.Json().Bool("active") && r.Json().Str("title") == "Ferne Sterne", "player: the UI's state");
        c = await Call("POST", "/api/v1/player", O(("action", "pause")), token);
        True(c.Code == 200 && c.Json().Str("message") == "Paused.", "player command: the UI's words: " + c.Text());
        Eq("{\"action\":\"pause\"}", bodies.LastOrDefault(), "player command: the body goes to the UI as it came");
        c = await Call("POST", "/api/v1/player", O(("audio", 9)), token);
        True(c.Code == 404 && c.Json().Str("error").StartsWith("No such audio track"), "player: the UI's 404 comes through");
        c = await Call("POST", "/api/v1/player", O(("speed", 1.5)), token);
        True(c.Code == 409 && c.Json().Str("error") == ApiActions.NoSpeed, "player speed 1.5 on a TV: 409 with why: " + c.Text());
        int asked = bodies.Count;
        c = await Call("POST", "/api/v1/player", O(("speed", 1)), token);
        True(c.Code == 200 && bodies.Count == asked + 1, "player speed 1: the player's own answer");
        c = await Call("POST", "/api/v1/player", O(("speed", 3)), token);
        True(c.Code == 400 && c.Json().Str("error").Contains("speed"), "player speed checked by ApiArgs: " + c.Text());
        Eq(400, (await Call("POST", "/api/v1/player", O(("action", "pause"), ("seekMs", 5)), token)).Code, "player: exactly one command");
        var t = await Tool(token, "navi_player_state", O());
        True(!t.error && t.text.Contains("Ferne Sterne"), "tool navi_player_state");
        t = await Tool(token, "navi_player_control", O(("action", "toggle")));
        True(!t.error && t.text == "Paused.", "tool navi_player_control: " + t.text);
        // A UI that does not answer (busy): 503 like Android's main thread.
        tv.Answer = (cmd, a) => null;
        c = await Call("POST", "/api/v1/player", O(("action", "pause")), token);
        True(c.Code == 503 && c.Json().Str("error").Contains("busy"), "player: a UI that does not answer: 503: " + c.Text());
        tv.Answer = tv.Plain;
        Eq(409, (await Call("POST", "/api/v1/player", O(("speed", 2)), token)).Code, "player speed without a video: 409");
        Eq(ApiActions.NoVideo, (await Call("POST", "/api/v1/player", O(("speed", 2)), token)).Json().Str("error"), "player speed without a video: no video");
    }

    static async Task TvRoutes(string token, FakeRemote remote)
    {
        var r = await Call("POST", "/api/v1/tv/power", O(("on", true)), token);
        True(r.Code == 200 && r.Json().Str("message") == "The TV is switching on." && remote.Last() == "power True", "tv power on: " + r.Text());
        r = await Call("POST", "/api/v1/tv/power", O(("on", "false")), token);
        True(r.Code == 200 && r.Json().Str("message") == "The TV goes to standby.", "tv power off (a text boolean): " + r.Text());
        r = await Call("POST", "/api/v1/tv/volume", O(("level", 20)), token);
        True(r.Code == 200 && remote.Last() == "volume 20" && r.Json().Str("message") == "Volume 20.", "tv volume level");
        r = await Call("POST", "/api/v1/tv/volume", O(("step", "-2")), token);
        True(r.Code == 200 && remote.Last() == "step -2", "tv volume step (as text)");
        r = await Call("POST", "/api/v1/tv/volume", O(("mute", true)), token);
        True(r.Code == 409 && r.Json().Str("error").Contains("cannot mute"), "tv mute the plugin cannot do: 409: " + r.Text());
        Eq(400, (await Call("POST", "/api/v1/tv/volume", O(("level", 20), ("step", 1)), token)).Code, "tv volume: exactly one");
        Eq(400, (await Call("POST", "/api/v1/tv/power", O(), token)).Code, "tv power: on is needed");
        var s = (Dictionary<string, object>)(await Call("GET", "/api/v1/tv/state", token: token)).Json();
        True(s.Bool("power") && s.Str("input") == "HDMI4" && s.Long("volume") == 11 && !s.Bool("muted", true), "tv state: the plugin's answer");
        remote.Ready = false;
        r = await Call("POST", "/api/v1/tv/power", O(("on", false)), token);
        True(r.Code == 409 && r.Json().Str("error").StartsWith("No TV is paired"), "tv power off without a paired TV: 409: " + r.Text());
        Eq("The TV is on.", (await Call("POST", "/api/v1/tv/power", O(("on", true)), token)).Json().Str("message"), "tv power on without one: Navi runs on it");
        s = (Dictionary<string, object>)(await Call("GET", "/api/v1/tv/state", token: token)).Json();
        True(s.ContainsKey("power") && s["power"] == null && s["input"] == null, "tv state without one: all null");
        remote.Ready = true;
        var t = await Tool(token, "navi_tv_volume", O(("step", 3)));
        True(!t.error && remote.Last() == "step 3", "tool navi_tv_volume");
        t = await Tool(token, "navi_tv_power", O(("on", true)));
        True(!t.error, "tool navi_tv_power");
        t = await Tool(token, "navi_tv_state", O());
        True(!t.error && t.text.Contains("\"HDMI4\""), "tool navi_tv_state: " + t.text);
    }

    static async Task State(string token)
    {
        tv.Running = true; tv.Visible = true;
        tv.Screen = "series"; tv.Player = null;
        var s = (Dictionary<string, object>)(await Call("GET", "/api/v1/state", token: token)).Json();
        True(s.Str("screen") == "series" && !s.ContainsKey("destination") && !s.ContainsKey("nav"), "state: the screen (no destination, no navigation mode)");
        True(!s.Obj("player").Bool("active", true), "state: no player");
        var tvs = s.Obj("tv");
        True(tvs.Bool("power") && tvs.Str("input") == "HDMI4", "state: the TV's (at most 5 s old)");
        True(!s.ContainsKey("background"), "state: no background mode");
        True(s.Str("platform") == "tizen" && s.Obj("plugins") != null && !s.ContainsKey("services"), "state: Tizen's own fields (no services: standalone)");
        // A player plays: its live state from the UI, else what ui.json kept at its start.
        tv.Player = new Dictionary<string, object> { ["active"] = true, ["state"] = "loading", ["itemId"] = "x1" };
        tv.Answer = (cmd, a) => cmd == "player" && a.ContainsKey("brief")
            ? UiReply.Done(data: new Dictionary<string, object> { ["active"] = true, ["state"] = "playing", ["itemId"] = "x1", ["positionMs"] = 4200L })
            : tv.Plain(cmd, a);
        s = (Dictionary<string, object>)(await Call("GET", "/api/v1/state", token: token)).Json();
        True(s.Obj("player").Str("state") == "playing" && s.Obj("player").Long("positionMs") == 4200, "state: the player's live state");
        tv.Answer = (cmd, a) => null;
        s = (Dictionary<string, object>)(await Call("GET", "/api/v1/state", token: token)).Json();
        True(s.Obj("player").Str("state") == "loading", "state: a UI that does not answer: ui.json's player");
        tv.Answer = tv.Plain;
        tv.Player = null; tv.Screen = "start";
        tv.Running = false;
        s = (Dictionary<string, object>)(await Call("GET", "/api/v1/state", token: token)).Json();
        True(s["screen"] == null && !s.Obj("player").Bool("active", true), "state with Navi closed: nothing shown");
        var t = await Tool(token, "navi_get_state", O());
        True(!t.error && t.text.Contains("\"screen\""), "tool navi_get_state");
    }

    /// <summary>
    /// Start's weather pictures (owner 2026-11-28, docs/api.md → Weather pictures): the ids and the own ones, an upload by
    /// id (a JPEG or PNG by its first bytes; larger than 10 MB: WebSetupChecks.ApiUploads), one or all removed.
    /// </summary>
    static async Task Weather(string token)
    {
        var jpeg = WebSetupChecks.Jpeg(960, 540, 3000);
        var png = WebSetupChecks.Png(1920, 1080);
        var r = await Call("GET", "/api/v1/weather", token: token);
        True(r.Code == 200 && r.Json().Bool("ok") && r.Json().Arr("ids").Count == 16 && r.Json().Arr("own").Count == 0, "weather: 16 ids, none own: " + r.Text());
        tv.Running = true;
        int told = tv.Count;
        r = await Call("PUT", "/api/v1/weather/day-clear", jpeg, token, "image/jpeg");
        True(r.Code == 200 && r.Json().Str("message") == "Own weather picture day-clear saved.", "weather: a JPEG saved: " + r.Text());
        // No folder polling in the UI (perf review 2026-11-28): the service tells it, without raising it.
        True(tv.Since(told).Any(c => c.StartsWith("notify weather")) && !tv.Since(told).Any(c => c.StartsWith("ui ")), "weather: the UI is told over the MessagePort: " + string.Join(" | ", tv.Since(told)));
        var own = Navi.Core.Data.WeatherArt.Own(Check.Dir);
        True(own.ContainsKey("day-clear") && File.ReadAllBytes(own["day-clear"]).SequenceEqual(jpeg), "weather: the body byte for byte under weather/");
        r = await Call("PUT", "/api/v1/weather/night-rain", png, token, "image/png");
        True(r.Code == 200, "weather: a PNG saved: " + r.Text());
        r = await Call("GET", "/api/v1/weather", token: token);
        Eq("day-clear,night-rain", string.Join(",", r.Json().Arr("own")), "weather: the own ones in the ids' order");
        r = await Call("PUT", "/api/v1/weather/day-tornado", jpeg, token, "image/jpeg");
        True(r.Code == 400 && r.Json().Str("error").StartsWith("Unknown weather picture 'day-tornado'. Ids: day-clear, "), "weather: an unknown id → 400: " + r.Text());
        r = await Call("PUT", "/api/v1/weather/day-fog", Encoding.UTF8.GetBytes("<html>not a picture</html>"), token, "image/jpeg");
        True(r.Code == 400 && r.Json().Str("error") == "Not a JPEG or PNG picture (at most 10 MB).", "weather: not a picture → 400: " + r.Text());
        Eq(401, (await Call("PUT", "/api/v1/weather/day-fog", jpeg, null, "image/jpeg")).Code, "weather: no token → 401");
        // Android's rule (owner 2026-11-28): up to 8000 px a side (a photo is fine: DALi decodes it at the card's size),
        // larger by its header → 400 with Android's text.
        r = await Call("PUT", "/api/v1/weather/day-snow", WebSetupChecks.Jpeg(4000, 3000), token, "image/jpeg");
        True(r.Code == 200, "weather: a 4000×3000 photo is taken: " + r.Text());
        r = await Call("PUT", "/api/v1/weather/day-fog", WebSetupChecks.Png(8001, 1080), token, "image/png");
        True(r.Code == 400 && r.Json().Str("error") == "Not a JPEG or PNG picture (at most 10 MB).", "weather: a PNG over 8000 px → 400: " + r.Text());
        r = await Call("PUT", "/api/v1/weather/day-fog", WebSetupChecks.Jpeg(1000, 8001), token, "image/jpeg");
        True(r.Code == 400 && r.Json().Str("error") == "Not a JPEG or PNG picture (at most 10 MB).", "weather: a JPEG over 8000 px high → 400: " + r.Text());
        r = await Call("DELETE", "/api/v1/weather/day-snow", token: token);
        Eq(200, r.Code, "weather: the photo removed again");
        r = await Call("PUT", "/api/v1/weather/day-fog", new byte[] { 0xFF, 0xD8, 0xFF, 0xDB }.Concat(new byte[900]).ToArray(), token, "image/jpeg");
        True(r.Code == 400 && r.Json().Str("error") == "Not a JPEG or PNG picture (at most 10 MB).", "weather: a JPEG without a frame header → 400: " + r.Text());
        True(!Navi.Core.Data.WeatherArt.Own(Check.Dir).ContainsKey("day-fog"), "weather: nothing refused was stored");
        r = await Call("DELETE", "/api/v1/weather/night-rain", token: token);
        True(r.Code == 200 && r.Json().Str("message") == "Weather picture night-rain is the default again.", "weather: one removed: " + r.Text());
        r = await Call("DELETE", "/api/v1/weather/day-tornado", token: token);
        Eq(400, r.Code, "weather: removing an unknown id → 400");
        r = await Call("DELETE", "/api/v1/weather", token: token);
        True(r.Code == 200 && r.Json().Str("message") == "Default weather pictures in use." && Navi.Core.Data.WeatherArt.Own(Check.Dir).Count == 0,
            "weather: every own one removed: " + r.Text());
    }

    /// <summary>The own background music as the request's body (streamed to a file by the server, then moved into place).</summary>
    static async Task Music(string token)
    {
        var picture = Enumerable.Range(0, 3000).Select(i => (byte)i).ToArray();
        var r = await Call("PUT", "/api/v1/music", picture, token, "audio/mpeg");
        True(r.Code == 400 && r.Json().Str("error") == "Not an audio file (MP3, M4A/AAC, Ogg, FLAC or WAV).", "music upload: not an audio file → 400 (Android's text): " + r.Text());
        var song = WebSetupChecks.Sound(3000, "OggS");
        r = await Call("PUT", "/api/v1/music", song, token, "audio/mpeg", new Dictionary<string, string> { ["X-Name"] = "Mein%20Lied.mp3" });
        True(r.Code == 200 && r.Json().Str("message") == "Music saved.", "music upload: " + r.Text());
        True(MusicFile.File(Check.Dir) != null && PluginRegistry.Config.MusicName == "Mein Lied.mp3", "music upload: the file and its name: " + PluginRegistry.Config.MusicName);
        r = await Call("PUT", "/api/v1/music", song, token, "audio/mpeg");
        True(r.Code == 200 && PluginRegistry.Config.MusicName == "music", "music upload without a name: \"music\" (Android's)");
        r = await Call("POST", "/api/v1/background", O(("mode", "night")), token);
        Eq(404, r.Code, "background: no route (one design, 2026-11-28)");
        r = await Call("PUT", "/api/v1/background", picture, token, "image/jpeg");
        Eq(404, r.Code, "background upload: no route");
    }

}
