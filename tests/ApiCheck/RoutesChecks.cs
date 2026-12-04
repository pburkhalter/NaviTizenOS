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
/// P13's routes and tools over TLS with the demo's data (config ui.demo): the library for agents, home, music, games and
/// live TV through the repositories, the clients and secrets that only the admin token manages, the switches api.rest
/// and api.mcp (the UI-bound routes: UiRoutesChecks). Runs after ServerChecks (its registry and data folder;
/// its clients are revoked by then) on a server of its own.
/// </summary>
static class RoutesChecks
{
    const int Order = 1;
    static int port;
    static string pin;
    static readonly FakeTv tv = new FakeTv();

    // The server allows 60 requests per 10 s per address: the checks wait for the window when they would pass it.
    static DateTime windowStart = DateTime.MinValue;
    static int inWindow;

    static async Task<Http.Response> Call(string method, string path, object body = null, string token = null, string contentType = "application/json")
    {
        if (DateTime.UtcNow - windowStart > TimeSpan.FromSeconds(10)) { windowStart = DateTime.UtcNow; inWindow = 0; }
        if (++inWindow > 55)
        {
            await Task.Delay(windowStart.AddSeconds(10.3) - DateTime.UtcNow);
            windowStart = DateTime.UtcNow;
            inWindow = 1;
        }
        var h = new Dictionary<string, string>();
        if (token != null) h["Authorization"] = "Bearer " + token;
        byte[] b = body == null ? null : body is string s ? Encoding.UTF8.GetBytes(s) : Encoding.UTF8.GetBytes(Json.Write(body));
        return await Http.Request(method, "https://127.0.0.1:" + port + path, h, b, contentType, timeoutMs: 15_000, pin: pin);
    }

    static Dictionary<string, object> O(params (string k, object v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

    static Dictionary<string, object> Rpc(int id, string method, object ps = null) =>
        O(("jsonrpc", "2.0"), ("id", id), ("method", method), ("params", ps ?? O()));

    static Dictionary<string, object> ToolCall(int id, string name, Dictionary<string, object> args) => Rpc(id, "tools/call", O(("name", name), ("arguments", args)));

    /// <summary>A tool call's text and whether it is an error.</summary>
    static async Task<(string text, bool error)> Tool(string token, string name, Dictionary<string, object> args)
    {
        var r = (await Call("POST", "/mcp", ToolCall(1, name, args), token)).Json().Obj("result");
        return (r.Arr("content").FirstOrDefault().Str("text"), r.Bool("isError"));
    }

    static async Task<List<string>> ToolNames(string token) =>
        (await Call("POST", "/mcp", Rpc(1, "tools/list"), token)).Json().Obj("result").Arr("tools").Select(t => t.Str("name")).ToList();

    static async Task RunAsync()
    {
        DemoProvider.Install();
        PluginRegistry.Init(new AppHost { DataDir = Check.Dir });
        tv.DataDir = Check.Dir;
        var cert = ApiTls.LoadOrCreate(Check.Dir, NaviService.SelfSigned.Create, tv.Log);
        var fp = ApiStore.Fingerprint(Path.Combine(Check.Dir, ApiTls.CertFile));
        pin = Tls.NormalizePin(fp);
        var server = new ApiServer(0, cert, new ApiRouter(tv, "en", () => fp).Handle, tv.Log);
        server.Start();
        port = server.Port;
        var client = ApiStore.AddClient("Routes check");
        var admin = ApiStore.IssueAdmin();
        var cfg = PluginRegistry.Config;
        try
        {
            await Health();
            await Seams(client);
            await LibraryWithoutOne(client);
            await RequestsWithoutOne(client);
            cfg.Patch(O(("ui", O(("demo", true)))));
            await Library(client);
            await LibraryTools(client);
            await Requests(client);
            await Home(client);
            await Music(client);
            await Speakers(client);
            await GamesAndLiveTv(client);
            await SetupInputs(client, admin);
            await Clients(client, admin);
            await Profiles(client, admin);
            admin = await Secrets(client, admin);
            await Switches(client, admin);
        }
        finally
        {
            cfg.ApiRest = true;
            cfg.ApiMcp = true;
            cfg.Patch(O(("ui", O(("demo", false)))));
            ApiStore.SetAdmin(null);
            foreach (var c in ApiStore.Clients()) ApiStore.RemoveClient(c.Id);
            server.Stop();
        }
        True(!tv.Logs.Any(l => l.Contains(client) || l.Contains(admin)), "routes: no token is ever logged");
    }

    /// <summary>
    /// Profiles (I1) with the demo's three accounts: the list for anyone paired, the switch only with the admin token
    /// (it passes a PIN); with the UI running it switches there ("profile"), else the service does.
    /// </summary>
    static async Task Profiles(string client, string admin)
    {
        var r = await Call("GET", "/api/v1/profiles", token: client);
        Eq(200, r.Code, "profiles: listed: " + r.Text());
        var list = r.Json().Arr("profiles");
        Eq("demo,demo-ben,demo-kids", string.Join(",", list.Select(p => p.Str("id"))), "profiles: the demo's accounts");
        True(list[0].Bool("active") && !list[1].Bool("active"), "profiles: Anna active");
        True(r.Json().Bool("ask"), "profiles: asked at a start by default");
        r = await Call("POST", "/api/v1/profiles/active", O(("id", "demo-ben")), client);
        Eq(403, r.Code, "profiles: a client cannot switch");
        var (text, err) = await Tool(client, "navi_switch_profile", O(("id", "demo-ben")));
        True(err && text.Contains("admin token"), "profiles: nor through MCP: " + text);
        r = await Call("POST", "/api/v1/profiles/active", O(("id", "nobody")), admin);
        Eq(404, r.Code, "profiles: an unknown profile");
        r = await Call("POST", "/api/v1/profiles/active", O(("id", "a b")), admin);
        Eq(400, r.Code, "profiles: a malformed id");
        r = await Call("POST", "/api/v1/profiles/active", O(("id", "demo-ben"), ("pin", "1")), admin);
        Eq(400, r.Code, "profiles: no other keys");
        // The UI runs: it switches (its pages ask anew); the service does not.
        bool keep = tv.Running;
        int from = tv.Commands.Count;
        tv.Running = true;
        var answer = tv.Answer;
        tv.Answer = (cmd, args) => cmd == "profile" ? UiReply.Done() : answer(cmd, args);
        try
        {
            r = await Call("POST", "/api/v1/profiles/active", O(("id", "demo-ben")), admin);
            Eq(200, r.Code, "profiles: switched with the admin token: " + r.Text());
            True(tv.Since(from).Contains("ask profile id=demo-ben"), "profiles: the UI switches: " + string.Join(" | ", tv.Since(from)));
            Eq("demo", MediaRepo.Account(), "profiles: not the service while the UI does");
        }
        finally { tv.Answer = answer; tv.Running = false; }
        // The UI does not run: the service switches.
        (text, err) = await Tool(admin, "navi_switch_profile", O(("id", "demo-ben")));
        True(!err && text.Contains("Ben"), "profiles: MCP with the admin token: " + text);
        Eq("demo-ben", MediaRepo.Account(), "profiles: Ben active");
        await MediaRepo.Library().SwitchAccount("demo");
        tv.Running = keep;
    }

    /// <summary>
    /// Security review 2026-11-28: navi_setup_input and POST /setup/input set no secret field, address field or protected
    /// key for a paired client (it could otherwise replace a token, or send one to a host it controls); the admin token can.
    /// </summary>
    static async Task SetupInputs(string client, string admin)
    {
        const string refused = " can only be set with the admin token or on the phone setup page";
        var before = PluginRegistry.SecretStore.Has("homeassistant.token");
        var r = await Call("POST", "/api/v1/setup/input", O(("plugin", "homeassistant"), ("key", "token"), ("value", "planted")), client);
        True(r.Code == 403 && r.Json().Str("error") == "'homeassistant.token'" + refused, "setup input: no secret field for a paired client: " + r.Text());
        Eq(before, PluginRegistry.SecretStore.Has("homeassistant.token"), "setup input: the secret stays as it was");
        var url = PluginRegistry.Config.PluginSetting("homeassistant", "url");
        r = await Call("POST", "/api/v1/setup/input", O(("plugin", "homeassistant"), ("key", "url"), ("value", "http://10.9.9.9:8123")), client);
        True(r.Code == 403 && r.Json().Str("error") == "'homeassistant.url'" + refused, "setup input: no address field for a paired client: " + r.Text());
        Eq(url, PluginRegistry.Config.PluginSetting("homeassistant", "url"), "setup input: the address stays");
        var t = await Tool(client, "navi_setup_input", O(("plugin", "jellyfin"), ("key", "url"), ("value", "http://10.9.9.9:8096")));
        True(t.error && t.text == "'jellyfin.url'" + refused, "MCP setup input: no address for a paired client: " + t.text);
        r = await Call("POST", "/api/v1/tools/navi_setup_input", O(("plugin", "jellyfin"), ("key", "url"), ("value", "http://10.9.9.9:8096")), client);
        True(r.Json().Bool("ok", true) == false && r.Json().Str("error") == "'jellyfin.url'" + refused, "REST tool twin: the same refusal: " + r.Text());
        // A key the plugin does not offer: 400 for every caller (a typo or a probe); the arguments as Android's ApiArgs.setupInput.
        r = await Call("POST", "/api/v1/setup/input", O(("plugin", "jellyfin"), ("key", "nothing"), ("value", "x")), admin);
        True(r.Code == 400 && r.Json().Str("error") == "unknown key 'nothing' for jellyfin", "setup input: an unknown key → 400: " + r.Text());
        r = await Call("POST", "/api/v1/setup/input", O(("key", "url")), admin);
        True(r.Code == 400 && r.Json().Str("error") == "plugin missing", "setup input: no plugin → 400: " + r.Text());
        r = await Call("POST", "/api/v1/setup/input", O(("plugin", "jellyfin")), admin);
        True(r.Code == 400 && r.Json().Str("error") == "key missing", "setup input: no key → 400: " + r.Text());
        r = await Call("POST", "/api/v1/setup/input", O(("plugin", "jellyfin"), ("key", "url"), ("value", 5)), admin);
        True(r.Code == 400 && r.Json().Str("error") == "value: a text", "setup input: a value that is no text → 400: " + r.Text());
        r = await Call("POST", "/api/v1/setup/input", O(("plugin", "jellyfin"), ("key", "url"), ("value", new string('a', 4097))), admin);
        True(r.Code == 400 && r.Json().Str("error") == "value: at most 4096 characters", "setup input: at most 4096 characters → 400: " + r.Text());
        // The admin token sets them (an unreachable address: nothing is contacted but a closed local port).
        r = await Call("POST", "/api/v1/setup/input", O(("plugin", "homeassistant"), ("key", "url"), ("value", "http://127.0.0.1:9")), admin);
        Eq(200, r.Code, "setup input: the admin token may set an address: " + r.Text());
        Eq("http://127.0.0.1:9", PluginRegistry.Config.PluginSetting("homeassistant", "url"), "setup input: the admin's address stored");
        t = await Tool(admin, "navi_setup_input", O(("plugin", "homeassistant"), ("key", "url"), ("value", "http://127.0.0.1:10")));
        True(!t.error, "MCP setup input with the admin token: " + t.text);
        if (url != null) PluginRegistry.Config.SetPluginSetting("homeassistant", "url", url);
    }

    static async Task Health()
    {
        var h = (await Call("GET", "/api/v1/health")).Json();
        True(h.Bool("rest") && h.Bool("mcp"), "health: rest and mcp on by default");
        Eq("navi-tizen", h.Str("app"), "health: the app");
    }

    /// <summary>Navigate's arguments are checked by ApiArgs (the UI-bound routes themselves: UiRoutesChecks); the library tools are listed.</summary>
    static async Task Seams(string token)
    {
        var r = await Call("POST", "/api/v1/navigate", O(("screen", "watch"), ("page", 2)), token);
        True(r.Code == 400 && r.Json().Str("error").Contains("unknown argument"), "navigate: arguments checked by ApiArgs: " + r.Text());
        r = await Call("POST", "/api/v1/navigate", O(("screen", "settings"), ("category", "secret")), token);
        True(r.Code == 400 && r.Json().Str("error").Contains("category: one of"), "navigate: a category is checked: " + r.Text());
        var names = await ToolNames(token);
        foreach (var n in new[] { "navi_library_search", "navi_library_genres", "navi_continue_watching", "navi_item_details" })
            True(names.Contains(n), "tool " + n);
        True(!names.Contains("home_rooms"), "a plugin's tools only while it is ready (Home Assistant without a token)");
    }

    static async Task LibraryWithoutOne(string token)
    {
        // Jellyfin is set up (ServerChecks gave it an address) but not logged in: 409 with its status.
        var r = await Call("GET", "/api/v1/library", token: token);
        True(r.Code == 409 && r.Json().Str("error").StartsWith("Jellyfin", StringComparison.Ordinal), "library without a ready one: 409: " + r.Text());
        var t = await Tool(token, "navi_continue_watching", O());
        True(t.error && t.text.StartsWith("Jellyfin", StringComparison.Ordinal), "continue tool without a library: an error: " + t.text);
    }

    /// <summary>Seerr is not set up (no address) and the demo is off: both routes and both tools say so (409).</summary>
    static async Task RequestsWithoutOne(string token)
    {
        var r = await Call("GET", "/api/v1/requests", token: token);
        True(r.Code == 409 && r.Json().Str("error") == Strings.T("api.requests.unavailable"), "requests without a service: 409: " + r.Text());
        r = await Call("POST", "/api/v1/requests", O(("query", "Dune")), token);
        Eq(409, r.Code, "request without a service: 409");
        var t = await Tool(token, "navi_my_requests", O());
        True(t.error && t.text == Strings.T("api.requests.unavailable"), "my requests tool without a service: an error: " + t.text);
    }

    /// <summary>
    /// H2's requests with the demo's request service (Android's DemoRequests): the person's requests and problems, a title
    /// asked for by name and by its TMDB number, the refusals (in the library, requested already, nothing found, arguments).
    /// </summary>
    static async Task Requests(string token)
    {
        var r = await Call("GET", "/api/v1/requests", token: token);
        Eq(200, r.Code, "requests: the demo's: " + r.Text());
        var mine = r.Json();
        var first = mine.Arr("requests").FirstOrDefault() as Dictionary<string, object>;
        True(first != null && first.Obj("title").Str("title") == "Nordstern" && first.Long("progressPercent") == 62 && first.Bool("running"),
            "requests: what downloads first (s3): " + r.Text());
        foreach (var k in new[] { "id", "title", "seasons", "is4k", "state", "running", "progressPercent", "minutesLeft", "requestedAt", "availableAt" })
            True(first.ContainsKey(k), "request: " + k);
        True(mine.Arr("issues").Any(i => i.Obj("title").Str("title") == "Aurora" && i.Str("kind") == "audio"), "requests: Aurora's reported problem");
        True(!r.Text().Contains("http") && !r.Text().Contains("art:"), "requests: no pictures");
        r = await Call("POST", "/api/v1/requests", O(("query", "Gletscherzeit"), ("kind", "movie")), token);
        True(r.Code == 200 && r.Json().Bool("ok") && r.Json().Obj("title").Long("tmdbId") == 30006, "request by name: " + r.Text());
        Eq(Strings.T("api.requests.done", "Gletscherzeit"), r.Json().Str("message"), "request: the message in the UI language");
        r = await Call("POST", "/api/v1/requests", O(("query", "Gletscherzeit")), token);
        True(r.Code == 409 && r.Json().Str("error") == Strings.T("demo.requests.exists"), "request: asked already → 409: " + r.Text());
        True((await Call("GET", "/api/v1/requests", token: token)).Json().Arr("requests").Any(x => x.Obj("title").Str("title") == "Gletscherzeit"),
            "requests: the new one is listed (the cache dropped)");
        r = await Call("POST", "/api/v1/requests", O(("query", "Morgenrot")), token);
        True(r.Code == 409 && r.Json().Str("error") == Strings.T("api.requests.available", "Morgenrot"), "request: in the library → 409: " + r.Text());
        r = await Call("POST", "/api/v1/requests", O(("query", "Xyzzy")), token);
        True(r.Code == 404 && r.Json().Str("error") == Strings.T("api.requests.none", "Xyzzy"), "request: nothing found → 404: " + r.Text());
        r = await Call("POST", "/api/v1/requests", O(("tmdbId", 1), ("kind", "movie")), token);
        True(r.Code == 404 && r.Json().Str("error") == Strings.T("api.requests.unknown"), "request: an unknown TMDB number → 404: " + r.Text());
        Eq(400, (await Call("POST", "/api/v1/requests", O(("tmdbId", 30007)), token)).Code, "request: tmdbId needs kind");
        // A series' seasons by its TMDB number, through MCP.
        var t = await Tool(token, "navi_request_media", O(("tmdbId", 30007), ("kind", "series"), ("seasons", new List<object> { 1 })));
        True(!t.error && t.text.Contains("Talwärts"), "MCP request: a series' season: " + t.text);
        t = await Tool(token, "navi_my_requests", O());
        True(!t.error && t.text.Contains("Talwärts"), "MCP my requests: " + t.text.Substring(0, Math.Min(80, t.text.Length)));
        var names = await ToolNames(token);
        True(names.Contains("navi_request_media") && names.Contains("navi_my_requests"), "the request tools are offered");
    }

    static async Task Library(string token)
    {
        var r = await Call("GET", "/api/v1/library", token: token);
        Eq(200, r.Code, "library: demo");
        var page = r.Json();
        True(page.Long("total") > 10 && page.Arr("items").Count == ApiArgs.LibraryDefault, "library: total and the default limit: " + page.Long("total"));
        var first = page.Arr("items")[0] as Dictionary<string, object>;
        foreach (var k in new[] { "itemId", "kind", "title", "year", "genres", "rating", "runtimeMinutes", "overview", "played", "progressPercent", "unplayedEpisodes", "lastPlayed" })
            True(first.ContainsKey(k), "library item: " + k);
        True(!r.Text().Contains("\"image\""), "library: no pictures");
        var s = (await Call("GET", "/api/v1/library?kind=series&sort=played&limit=3", token: token)).Json();
        True(s.Arr("items").Count <= 3 && s.Arr("items").All(i => i.Str("kind") == "series"), "library: series by last played");
        // A genre by any spelling (Home Assistant sends what it heard), the other parameters empty as its templates do.
        foreach (var g in new[] { "Kom%C3%B6die", "komoedie", "KOMODIE" })
        {
            r = await Call("GET", "/api/v1/library?genre=" + g + "&query=&kind=&limit=", token: token);
            True(r.Code == 200 && r.Json().Arr("items").Count > 0, "library genre " + g + ": " + r.Code);
        }
        r = await Call("GET", "/api/v1/library?genre=Western", token: token);
        True(r.Code == 404 && r.Json().Str("error") == "Genre “Western” not found.", "library: an unknown genre in the UI language: " + r.Text());
        r = await Call("GET", "/api/v1/library?resumable=true", token: token);
        True(r.Code == 400 && r.Json().Str("error").Contains("resumable needs kind"), "library: resumable needs kind");
        Eq(400, (await Call("GET", "/api/v1/library?limit=31", token: token)).Code, "library: limit checked");
        Eq(400, (await Call("GET", "/api/v1/library?genres=Drama", token: token)).Code, "library: unknown parameter");
        var genres = (await Call("GET", "/api/v1/library/genres", token: token)).Json().Arr("genres");
        True(genres.Count > 0 && genres.All(g => g.Str("id").Length > 0 && g.Str("name").Length > 0), "genres of both: " + genres.Count);
        Eq(genres.Count, genres.Select(g => g.Str("name")).Distinct().Count(), "genres: each name once");
        Eq(200, (await Call("GET", "/api/v1/library/genres?kind=movie", token: token)).Code, "genres of movies");
        var cont = (await Call("GET", "/api/v1/library/continue?limit=2", token: token)).Json() as List<object>;
        True(cont != null && cont.Count > 0 && cont.Count <= 2, "continue: up to the limit: " + cont?.Count);
        True(cont.All(i => (i as Dictionary<string, object>).ContainsKey("series") && i.Str("itemId").Length > 0), "continue: itemId, series");
        // A series' details with its seasons and next-up episode; a movie's without.
        var series = (await Call("GET", "/api/v1/library?kind=series&limit=1", token: token)).Json().Arr("items")[0].Str("itemId");
        var d = (Dictionary<string, object>)(await Call("GET", "/api/v1/library/item/" + series, token: token)).Json();
        True(d.Arr("seasons").Count > 0 && !d.ContainsKey("lastPlayed"), "item: a series' seasons, no lastPlayed");
        True(d.Obj("nextUp") != null && d.Obj("nextUp").Str("itemId").Length > 0, "item: a series' next-up episode");
        var movie = (await Call("GET", "/api/v1/library?kind=movie&limit=1", token: token)).Json().Arr("items")[0].Str("itemId");
        d = (Dictionary<string, object>)(await Call("GET", "/api/v1/library/item/" + movie, token: token)).Json();
        True(d.ContainsKey("seasons") && d["seasons"] == null && d["nextUp"] == null, "item: a movie has neither");
        r = await Call("GET", "/api/v1/library/item/nothing-here", token: token);
        True(r.Code == 404 && r.Json().Str("error") == "This title is not in the library.", "item: unknown in the UI language: " + r.Text());
        Eq(400, (await Call("GET", "/api/v1/library/item/a%20b", token: token)).Code, "item: the id is checked");
        // Watched and the list (Ansehen phase 1): the demo's movie marked and back, the answer says what is now so.
        r = await Call("POST", "/api/v1/library/item/" + movie + "/played", "{\"played\":true}", token);
        var ch = (Dictionary<string, object>)r.Json();
        True(r.Code == 200 && ch.Bool("ok") && ch.Bool("played") && ch.Str("itemId") == movie, "item played: " + r.Text());
        True(((Dictionary<string, object>)(await Call("GET", "/api/v1/library/item/" + movie, token: token)).Json()).Bool("played"), "item played: the details say so");
        Eq(200, (await Call("POST", "/api/v1/library/item/" + movie + "/played", "{\"played\":false}", token)).Code, "item played: back");
        r = await Call("POST", "/api/v1/library/item/" + movie + "/favorite", "{\"favorite\":true}", token);
        True(r.Code == 200 && ((Dictionary<string, object>)r.Json()).Bool("favorite"), "item favorite: " + r.Text());
        Eq(200, (await Call("POST", "/api/v1/library/item/" + movie + "/favorite", "{\"favorite\":false}", token)).Code, "item favorite: back");
        Eq(400, (await Call("POST", "/api/v1/library/item/" + movie + "/played", "{}", token)).Code, "item played: the state is required");
        Eq(400, (await Call("POST", "/api/v1/library/item/" + movie + "/played", "{\"itemId\":\"x\",\"played\":true}", token)).Code,
            "item played: the id only in the path");
        Eq(404, (await Call("POST", "/api/v1/library/item/nothing-here/played", "{\"played\":true}", token)).Code, "item played: unknown");
    }

    static async Task LibraryTools(string token)
    {
        var schema = (await Call("POST", "/mcp", Rpc(1, "tools/list"), token)).Json().Obj("result").Arr("tools")
            .First(t => t.Str("name") == "navi_library_search").Obj("inputSchema");
        Eq(false, schema["additionalProperties"], "tool schema: no other arguments");
        Eq("integer", schema.Obj("properties").Obj("limit").Str("type"), "tool schema: typed");
        var t = await Tool(token, "navi_library_search", O(("kind", "series"), ("sort", "played"), ("limit", 2)));
        True(!t.error && ((Dictionary<string, object>)Json.Parse(t.text)).Arr("items").Count <= 2, "tool library search: " + t.text.Length);
        t = await Tool(token, "navi_library_search", O(("bogus", 1)));
        True(t.error && t.text.Contains("unknown argument"), "tool library search: arguments checked: " + t.text);
        t = await Tool(token, "navi_library_genres", O(("kind", "movie")));
        True(!t.error && t.text.Contains("\"genres\""), "tool genres");
        t = await Tool(token, "navi_item_details", O());
        True(t.error && t.text.Contains("itemId"), "tool item details needs itemId: " + t.text);
        var r = await Call("POST", "/api/v1/tools/navi_continue_watching", O(("limit", 1)), token);
        True(r.Code == 200 && r.Json().Bool("ok") && r.Json().Arr("result").Count == 1, "REST twin: continue watching: " + r.Text().Length);
        r = await Call("POST", "/api/v1/tools/navi_item_details", O(), token);
        True(r.Code == 200 && !r.Json().Bool("ok", true) && r.Json().Str("error").Contains("itemId"), "REST twin: a refusal is ok:false at 200");
    }

    static async Task Home(string token)
    {
        // Start's weather and the favourites (Android ebf7e69: the tiles are gone).
        var keepFavs = PluginRegistry.Config.HomeFavorites;
        PluginRegistry.Config.Patch(O(("home", O(("weather", ""),
            ("favorites", new List<object> { "light.living_room", "light.floor_lamp" }),
            ("scenes", new List<object> { O(("label", "Filmabend"), ("icon", "movie"), ("entity", "scene.filmabend")) })))));
        var h = (await Call("GET", "/api/v1/home", token: token)).Json();
        True(h.Bool("ready"), "home: the demo is ready");
        True(h.Arr("tiles").Count == 0 && h.Obj("tiles") == null, "home: no tiles any more");
        var weather = h.Obj("weather");
        True(weather != null && weather.Str("entity").StartsWith("weather.") && weather.Str("value").Length > 0 && weather.Str("label").Length > 0,
            "home: Start's weather (none chosen: the home's first) with its value: " + Json.Write(weather));
        var favs = h.Arr("favorites");
        Eq("light.living_room,light.floor_lamp", string.Join(",", favs.Select(f => f.Str("entity"))), "home: the favourites in order");
        True(favs.All(t => t.Str("display").Length > 0 && t.Bool("available") && t.Bool("canActivate") && t.Str("label").Length > 0), "home: states from the repository");
        bool was = favs[1].Bool("active");
        Eq("Filmabend", h.Arr("scenes")[0].Str("label"), "home: the scenes");
        var r = await Call("POST", "/api/v1/home/activate", O(("entity", "light.floor_lamp")), token);
        Eq(200, r.Code, "home activate: " + r.Text());
        h = (await Call("GET", "/api/v1/home", token: token)).Json();
        Eq(!was, h.Arr("favorites")[1].Bool("active"), "home activate: the favourite switched");
        PluginRegistry.Config.HomeWeather = "weather.gone";
        h = (await Call("GET", "/api/v1/home", token: token)).Json();
        Eq("weather.gone", h.Obj("weather")?.Str("entity"), "home: the chosen weather (config home.weather)");
        PluginRegistry.Config.HomeWeather = "";
        PluginRegistry.Config.HomeFavorites = keepFavs;
        r = await Call("POST", "/api/v1/home/activate", O(("entity", "sensor.waschmaschine")), token);
        True(r.Code == 400 && r.Json().Str("error").Contains("cannot be switched"), "home activate: a sensor cannot be switched: " + r.Text());
        r = await Call("POST", "/api/v1/home/scene", O(("name", "filmabend")), token);
        Eq("Filmabend triggered.", r.Json().Str("message"), "home scene by its label, any case");
        r = await Call("POST", "/api/v1/home/scene", O(("name", "Kino")), token);
        True(r.Code == 400 && r.Json().Str("error").Contains("Scenes: Filmabend"), "home scene unknown: " + r.Text());
        var t = await Tool(token, "home_state", O(("entities", "light.living_room")));
        True(!t.error && t.text.Contains("light.living_room"), "tool home_state through the repository: " + t.text);
        t = await Tool(token, "navi_home_scene", O(("name", "Filmabend")));
        True(!t.error, "tool navi_home_scene: " + t.text);
    }

    static async Task Music(string token)
    {
        var m = (Dictionary<string, object>)(await Call("GET", "/api/v1/music?shelves=0", token: token)).Json();
        True(m.Bool("ready") && m.Str("service").Length > 0 && !m.ContainsKey("shelves"), "music: the demo service, no shelves asked");
        True(m.Arr("devices").Count > 0, "music: devices");
        True((await Call("GET", "/api/v1/music", token: token)).Json().Arr("shelves").Count > 0, "music: shelves");
        True((await Call("GET", "/api/v1/music/devices", token: token)).Json().Arr("devices").Count > 0, "music devices");
        Eq(200, (await Call("POST", "/api/v1/music/control", O(("action", "pause"), ("service", "demo-music")), token)).Code, "music control on a service");
        var r = await Call("POST", "/api/v1/music/control", O(("action", "pause"), ("service", "spotify")), token);
        True(r.Code == 400 && r.Json().Str("error") == "No music service active.", "music control: a service that is not ready: " + r.Text());
        r = await Call("POST", "/api/v1/music/transfer", O(("device", "x"), ("service", "nope")), token);
        Eq(400, r.Code, "music transfer: an unknown service");
        var t = await Tool(token, "music_now_playing", O());
        True(!t.error, "tool music_now_playing (stand-in): " + t.text);
    }

    /// <summary>
    /// The home's speakers (owner 2026-11-29) with the demo home and music: nothing makes a sound (the demo home changes its own
    /// state; a share link of the demo music is a made-up address only the demo home knows).
    /// </summary>
    static async Task Speakers(string token)
    {
        var r = await Call("GET", "/api/v1/music/speakers", token: token);
        Eq(200, r.Code, "speakers: listed: " + r.Text());
        var list = r.Json().Arr("speakers");
        Eq("media_player.speaker_living,media_player.speaker_kitchen,media_player.speaker_bedroom,media_player.speakers_all",
            string.Join(",", list.Select(s => s.Str("id"))), "speakers: the demo's three rooms and their group");
        var kitchen = list[1];
        True(kitchen.Bool("playing") && kitchen.Str("title") == "Sommerwind" && kitchen.Long("volume") == 40, "speakers: the kitchen plays: " + Json.Write(kitchen));
        var all = list[3];
        True(all.Bool("group") && all.Arr("members").Count == 3 && all.Bool("playing"), "speakers: a group plays when a member does: " + Json.Write(all));
        Eq(15L, all.Long("volume"), "speakers: a group's volume is its quietest member's");
        Eq("Sommerwind", all.Str("title"), "speakers: a group shows the member that plays");
        r = await Call("POST", "/api/v1/music/speakers", O(("speaker", "media_player.speakers_all"), ("action", "volume"), ("volume", 30)), token);
        Eq(200, r.Code, "speakers: a group's volume: " + r.Text());
        list = (await Call("GET", "/api/v1/music/speakers", token: token)).Json().Arr("speakers");
        True(list.Take(3).All(s => s.Long("volume") == 30), "speakers: a group's volume sets every member");
        r = await Call("POST", "/api/v1/music/speakers", O(("speaker", "media_player.speaker_living"), ("action", "send")), token);
        True(r.Code == 200 && r.Json().Str("message").StartsWith("Playing on "), "speakers: what plays goes to the living room: " + r.Text());
        var living = (await Call("GET", "/api/v1/music/speakers", token: token)).Json().Arr("speakers")[0];
        True(living.Bool("playing") && living.Str("title").Length > 0, "speakers: the living room plays it: " + Json.Write(living));
        var paused = (Dictionary<string, object>)(await Call("GET", "/api/v1/music?shelves=0", token: token)).Json();
        True(!paused.Obj("nowPlaying").Bool("playing"), "speakers: Navi's own music paused after send");
        r = await Call("POST", "/api/v1/music/speakers", O(("speaker", "media_player.speaker_living"), ("action", "group"),
            ("members", new List<object> { "media_player.speaker_bedroom" })), token);
        Eq(200, r.Code, "speakers: the bedroom joins: " + r.Text());
        list = (await Call("GET", "/api/v1/music/speakers", token: token)).Json().Arr("speakers");
        Eq(2, list[0].Arr("grouped").Count, "speakers: they play together");
        r = await Call("POST", "/api/v1/music/speakers", O(("speaker", "media_player.speaker_living"), ("action", "group"),
            ("members", new List<object> { "media_player.speakers_all" })), token);
        True(r.Code == 404 && r.Json().Str("error").Contains("unknown speakers"), "speakers: a group cannot join: " + r.Text());
        Eq(200, (await Call("POST", "/api/v1/music/speakers", O(("speaker", "media_player.speaker_bedroom"), ("action", "ungroup")), token)).Code, "speakers: ungroup");
        Eq(200, (await Call("POST", "/api/v1/music/speakers", O(("speaker", "media_player.speaker_living"), ("action", "pause")), token)).Code, "speakers: pause");
        r = await Call("POST", "/api/v1/music/speakers", O(("speaker", "media_player.nope"), ("action", "play")), token);
        True(r.Code == 404 && r.Json().Str("error").Contains("unknown speaker"), "speakers: an unknown one: " + r.Text());
        r = await Call("POST", "/api/v1/music/speakers", O(("speaker", "media_player.speaker_living"), ("action", "louder")), token);
        Eq(400, r.Code, "speakers: an unknown action");
        var t = await Tool(token, "navi_speakers", O());
        True(!t.error && t.text.Contains("media_player.speaker_kitchen"), "tool navi_speakers: " + t.text);
        t = await Tool(token, "navi_speaker", O(("speaker", "media_player.speaker_kitchen"), ("action", "toggle")));
        True(!t.error, "tool navi_speaker: " + t.text);
        True((await ToolNames(token)).Contains("navi_speaker"), "tools: navi_speaker is listed");
    }

    static async Task GamesAndLiveTv(string token)
    {
        var g = (await Call("GET", "/api/v1/games/recent", token: token)).Json();
        True(g.Arr("titles").Count == 0 && g.Str("hint").Contains("not connected"), "games: real accounts only, a hint: " + g.Str("hint"));
        // The demo's made-up lineup stands in for Swisscom TV's app (none on the fake TV): the guide and the channel tools.
        var r = await Call("GET", "/api/v1/tv/guide?hours=1", token: token);
        Eq(200, r.Code, "tv guide: the demo's lineup");
        var chans = r.Json().Arr("channels");
        True(chans.Count == 10 && chans.All(c => c.Arr("programs").Count > 0), "tv guide: every demo channel with broadcasts");
        var names = await ToolNames(token);
        True(names.Contains("navi_tv_guide") && names.Contains("navi_tv_channels") && names.Contains("navi_tv_channel"), "the channel tools with a live TV");
        var t = await Tool(token, "navi_tv_channels", O());
        True(!t.error && t.text.Contains("Navi Eins"), "tool navi_tv_channels: the demo's channels");
        t = await Tool(token, "navi_tv_channel", O(("channel", "Bergsicht")));
        True(t.error && t.text.Contains("Bergsicht would now start"), "tool navi_tv_channel: the demo says what would start: " + t.text);
    }

    static async Task Clients(string client, string admin)
    {
        var r = await Call("GET", "/api/v1/clients", token: client);
        True(r.Code == 403 && r.Json().Str("error").Contains("admin token"), "clients: not with a client token");
        Eq(403, (await Call("POST", "/api/v1/clients", O(("name", "x")), client)).Code, "clients: no minting with a client token");
        r = await Call("GET", "/api/v1/clients", token: admin);
        var list = r.Json().Arr("clients");
        True(r.Code == 200 && list.Any(c => c.Str("name") == "Routes check" && c.Str("id").Length > 0 && c.Long("created") > 0), "clients: listed with the admin token");
        True(!r.Text().Contains("hash"), "clients: no hashes");
        r = await Call("POST", "/api/v1/clients", O(("name", "Home Assistant")), admin);
        var minted = r.Json();
        True(minted.Bool("ok") && minted.Str("name") == "Home Assistant" && minted.Str("token").Length == 43, "clients: minted with the admin token");
        Eq(200, (await Call("GET", "/api/v1/state", token: minted.Str("token"))).Code, "clients: the minted token works");
        Eq(200, (await Call("GET", "/api/v1/state", token: admin)).Code, "admin: every route a client has");
        Eq(200, (await Call("POST", "/mcp", Rpc(1, "initialize"), admin)).Code, "admin: MCP too");
        r = await Call("DELETE", "/api/v1/clients/" + minted.Str("id"), token: admin);
        Eq(200, r.Code, "clients: removed");
        Eq(401, (await Call("GET", "/api/v1/state", token: minted.Str("token"))).Code, "clients: the removed token stops at once");
        Eq(404, (await Call("DELETE", "/api/v1/clients/" + minted.Str("id"), token: admin)).Code, "clients: removing again is 404");
        r = await Call("DELETE", "/api/v1/clients/bad%20id", token: admin);
        True(r.Code == 400 && r.Json().Str("error") == "unknown client id", "clients: the id is checked");
        Eq(400, (await Call("POST", "/api/v1/clients", O(), admin)).Code, "clients: a name is needed");
        Eq(400, (await Call("POST", "/api/v1/clients", O(("name", new string('x', 41))), admin)).Code, "clients: name at most 40");

        // An approved pairing is handed out only when the client could be stored, and never past the 50 clients; the
        // request waits meanwhile (the TV decided, the poll comes again).
        var extra = new List<string>();
        while (ApiStore.Clients().Count < ApiActions.MaxClients) extra.Add(ApiStore.Mint("Filler").id);
        var pair = ApiStore.CreatePair("Late", "127.0.0.1");
        True(ApiStore.Decide(pair.Id, true), "pairing: the TV allows");
        r = await Call("GET", "/api/v1/pair/" + pair.Id);
        True(r.Code == 409 && r.Json().Str("error").StartsWith("Too many clients (50)"), "pairing poll at 50 clients → 409: " + r.Text());
        Eq("approved", ApiStore.GetPair(pair.Id)?.Status, "pairing: the approval waits");
        foreach (var id in extra) ApiStore.RemoveClient(id);
        r = await Call("GET", "/api/v1/pair/" + pair.Id);
        True(r.Json().Str("status") == "approved" && r.Json().Str("token").Length == 43, "pairing: with room again the token comes: " + r.Text());
        Eq(null, ApiStore.GetPair(pair.Id), "pairing: the request goes once the client is stored");
        foreach (var c in ApiStore.Clients().Where(c => c.Name == "Late").ToList()) ApiStore.RemoveClient(c.Id);
    }

    /// <summary>Secrets over REST with the admin token only; the new admin token it ends with.</summary>
    static async Task<string> Secrets(string client, string admin)
    {
        var r = await Call("PUT", "/api/v1/secrets/jellyfin.token", "abc123456", client, "text/plain");
        True(r.Code == 403 && r.Json().Str("error").Contains("admin token"), "secrets: not with a client token");
        r = await Call("PUT", "/api/v1/secrets/nope.thing", "abc123456", admin, "text/plain");
        True(r.Code == 404 && r.Json().Str("error") == "unknown secret", "secrets: unknown name: " + r.Text());
        r = await Call("PUT", "/api/v1/secrets/jellyfin.token", "fake-token-123456", admin, "text/plain");
        Eq("secret 'jellyfin.token' set", r.Json().Str("message"), "secrets: set as text");
        True(PluginRegistry.SecretStore.IsSet("jellyfin.token"), "secrets: stored");
        r = await Call("PUT", "/api/v1/secrets/jellyfin.token", O(("value", "")), admin);
        Eq("secret 'jellyfin.token' removed", r.Json().Str("message"), "secrets: removed as JSON");
        True(!PluginRegistry.SecretStore.IsSet("jellyfin.token"), "secrets: gone");
        // "api" is the admin token itself, kept as its hash.
        var next = ApiStore.RandomToken(32);
        Eq(200, (await Call("PUT", "/api/v1/secrets/api", O(("value", next)), admin)).Code, "secrets: a new admin token");
        Eq(401, (await Call("GET", "/api/v1/clients", token: admin)).Code, "secrets: the old admin token stops");
        Eq(200, (await Call("GET", "/api/v1/clients", token: next)).Code, "secrets: the new one manages clients");
        var file = File.ReadAllText(Path.Combine(Check.Dir, "secrets.json"));
        True(!file.Contains(next) && file.Contains(ApiStore.Sha256Hex(next)), "secrets: the admin token only as its hash");
        return next;
    }

    static async Task Switches(string client, string admin)
    {
        var cfg = PluginRegistry.Config;
        // As the TV switches it (Einstellungen → Dienste & Zugänge → Steuerung von aussen): effective at the next request.
        cfg.ApiRest = false;
        var h = (await Call("GET", "/api/v1/health")).Json();
        True(!h.Bool("rest") && h.Bool("mcp"), "switch rest off: health says so");
        var off = Strings.T("api.off.rest");
        foreach (var token in new[] { client, admin, null })
        {
            var r = await Call("GET", "/api/v1/state", token: token);
            True(r.Code == 403 && r.Json().Str("code") == "disabled" && r.Json().Str("error") == off, "rest off: 403 disabled for every caller: " + r.Text());
        }
        Eq(403, (await Call("POST", "/api/v1/pair", O(("name", "x")))).Code, "rest off: no pairing");
        Eq("disabled", (await Call("POST", "/api/v1/tools/navi_get_state", O(), client)).Json().Str("code"), "rest off: the tools' REST twins too");
        Eq("disabled", (await Call("PATCH", "/api/v1/config", O(("api", O(("rest", true)))), admin)).Json().Str("code"), "rest off: never switched on through itself");
        Eq(200, (await Call("GET", "/setup")).Code, "rest off: the phone page stays");
        Eq(403, (await Call("GET", "/api/v1/library/genres", token: client)).Code, "rest off: the library too");
        var init = (await Call("POST", "/mcp", Rpc(3, "initialize"), client)).Json();
        True(init.Obj("result") != null, "rest off: MCP still answers");
        cfg.ApiRest = true;
        cfg.ApiMcp = false;
        var offMcp = Strings.T("api.off.mcp");
        var m = await Call("POST", "/mcp", Rpc(7, "initialize"), client);
        var e = m.Json().Obj("error");
        True(m.Code == 200 && m.Json().Long("id") == 7 && e.Num("code") == ApiSwitch.McpError && e.Obj("data").Str("code") == "disabled" && e.Str("message") == offMcp,
            "mcp off: a JSON-RPC error at 200: " + m.Text());
        var batch = (await Call("POST", "/mcp", "[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"},{\"jsonrpc\":\"2.0\",\"method\":\"notifications/x\"}]", client)).Json() as List<object>;
        True(batch?.Count == 1, "mcp off: one error per request of a batch");
        Eq(403, (await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("method", "notifications/initialized")), client)).Code, "mcp off: notifications only → 403");
        Eq("disabled", (await Call("GET", "/mcp", token: client)).Json().Str("code"), "mcp off: GET /mcp");
        var twin = await Call("POST", "/api/v1/tools/navi_get_state", O(), client);
        True(twin.Code == 200 && twin.Json().Bool("ok"), "mcp off: the REST twins follow REST");
        True(!(await Call("GET", "/api/v1/health")).Json().Bool("mcp"), "mcp off: health says so");
        var p = await Call("PATCH", "/api/v1/config", O(("api", O(("mcp", true)))), client);
        True(p.Code == 403 && p.Json().Str("error").StartsWith("api ", StringComparison.Ordinal), "mcp off: a client cannot switch it back on: " + p.Text());
        cfg.ApiMcp = true;
        True((await Call("POST", "/mcp", Rpc(8, "ping"), client)).Json().Obj("result") != null, "mcp on again at the next request");
    }

}
