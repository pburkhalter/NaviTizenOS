using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Net;
using static Check;

/// <summary>
/// The HTTPS server with the service's own certificate against a fake TV: pairing (decided in a second process), auth,
/// REST, MCP, the phone setup page, limits, revoking. Commands: <c>serve [port] [data folder]</c> keeps a server running
/// for a browser (prints the setup URL with its PIN); <c>ui</c> is the child process playing the UI app.
/// </summary>
static class ServerChecks
{
    static int port;
    static readonly FakeTv tv = new FakeTv();

    /// <summary>
    /// Command <c>ui &lt;dir&gt; &lt;action&gt; [arg]</c>, a child process playing the UI app: its own PluginRegistry on the
    /// same data folder (like the TV's UI process next to the service). "decide &lt;id&gt;" allows a pairing request,
    /// "openpin" prints the setup PIN, "revoke" removes every client.
    /// </summary>
    public static int Ui(string[] args)
    {
        string dir = args[0], action = args[1], arg = args.Length > 2 ? args[2] : "";
        PluginRegistry.Init(new AppHost { DataDir = dir });
        switch (action)
        {
            case "decide":
                var open = ApiStore.PendingPairs();
                Console.WriteLine(open.Any(r => r.Id == arg) && ApiStore.Decide(arg, true) ? "allowed" : "not open");
                return 0;
            case "openpin": Console.WriteLine(ApiStore.OpenSetup()); return 0;
            case "revoke": foreach (var c in ApiStore.Clients()) ApiStore.RemoveClient(c.Id); Console.WriteLine("revoked"); return 0;
        }
        return 2;
    }

    static string RunUi(string action, string arg = "")
    {
        var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath, $"ui \"{Check.Dir}\" {action} {arg}") { UseShellExecute = false, RedirectStandardOutput = true });
        var outp = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(30_000);
        return outp;
    }

    // ---- the server ---------------------------------------------------------------------------------------------------

    /// <summary>The server on port [p] (0 = a free one, <see cref="ApiServer.Port"/>).</summary>
    static ApiServer StartServer(int p)
    {
        tv.DataDir = Check.Dir;
        var host = new AppHost { DataDir = Check.Dir };
        PluginRegistry.Init(host);
        var cert = ApiTls.LoadOrCreate(Check.Dir, NaviService.SelfSigned.Create, tv.Log);
        var fp = ApiStore.Fingerprint(Path.Combine(Check.Dir, ApiTls.CertFile));
        var router = new ApiRouter(tv, "en", () => fp);
        var server = new ApiServer(p, cert, router.Handle, tv.Log);
        server.Start();
        // Phones would reach this test server here (config api.url, like a reverse proxy in front of the TV).
        PluginRegistry.Config.Patch(new Dictionary<string, object> { ["api"] = new Dictionary<string, object> { ["url"] = "https://127.0.0.1:" + server.Port } });
        return server;
    }

    /// <summary>
    /// Command <c>serve [port] [data folder]</c>: a server with a fake TV for a browser (prints the setup URL with its PIN).
    /// With a data folder — the Mac preview's (build/preview/apps/ch.pburkhalter.navi/data) — it plays the TV's background
    /// service next to that UI on the same files: uploads (the weather pictures, the music) land where the
    /// preview reads them, and a client token for curl is written to api-check.token there (mode 600; a local test token).
    /// </summary>
    public static async Task<int> Serve(string[] args)
    {
        int p = args.Length > 0 ? int.Parse(args[0]) : 8770;
        if (args.Length > 1) return await ServeBeside(p, Path.GetFullPath(args[1]));
        var server = StartServer(p);
        Console.WriteLine(server.Status);
        Console.WriteLine("setup: " + ApiStore.SetupUrl());
        Console.WriteLine("TLS: " + ApiStore.Fingerprint(Path.Combine(Check.Dir, ApiTls.CertFile)));
        await Task.Delay(Timeout.Infinite);
        return 0;
    }

    static async Task<int> ServeBeside(int p, string dir)
    {
        if (!File.Exists(Path.Combine(dir, "config.json"))) { Console.WriteLine("no config.json in " + dir + " (start the preview first)"); return 2; }
        // For a look at the page as the TV would serve it: the texts in German (NAVI_LANG=de) and, as the UI's ui.json
        // would say it, the wizard's step on the TV (NAVI_SETUP_STEP=<section>:<n>:<count>:<title>).
        var lang = Environment.GetEnvironmentVariable("NAVI_LANG");
        if (lang == "de")
        {
            var texts = TextBundle.ReadTexts(Path.Combine(Check.Repo, "src/Navi/res/i18n"), "de");
            Strings.Translate = (k, a) => Strings.Format(texts.TryGetValue(k, out var s) ? s : "!" + k, a);
        }
        var step = (Environment.GetEnvironmentVariable("NAVI_SETUP_STEP") ?? "").Split(':');
        if (step.Length == 4 && int.TryParse(step[1], out var n) && int.TryParse(step[2], out var count))
        {
            tv.Running = tv.Visible = true;
            tv.Setup = new Navi.Core.Api.Setup.TvStep(step[0], n, count, step[3]);
        }
        tv.DataDir = dir;
        PluginRegistry.Init(new AppHost { DataDir = dir });
        var cert = ApiTls.LoadOrCreate(dir, NaviService.SelfSigned.Create, tv.Log);
        var fp = ApiStore.Fingerprint(Path.Combine(dir, ApiTls.CertFile));
        var router = new ApiRouter(tv, "de", () => fp);
        var uploads = Path.Combine(dir, "uploads");
        Directory.CreateDirectory(uploads);
        var server = new ApiServer(p, cert, router.Handle, tv.Log, uploadDir: uploads, uploadRefusal: router.UploadRefusal);
        server.Start();
        var tokenFile = Path.Combine(dir, "api-check.token");
        File.WriteAllText(tokenFile, ApiStore.AddClient("api-check serve"));
        File.SetUnixFileMode(tokenFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Console.WriteLine(server.Status);
        Console.WriteLine("setup: https://127.0.0.1:" + server.Port + "/setup?pin=" + ApiStore.OpenSetup());
        Console.WriteLine("token: " + tokenFile);
        await Task.Delay(Timeout.Infinite);
        return 0;
    }

    static string Pin => Tls.NormalizePin(ApiStore.Fingerprint(Path.Combine(Check.Dir, ApiTls.CertFile)));

    static string Base => "https://127.0.0.1:" + port;

    static Task<Http.Response> Call(string method, string path, object body = null, string token = null, IDictionary<string, string> headers = null, string contentType = "application/json", bool redirects = true)
    {
        var h = WebSetupChecks.Browser(method, path, headers, port);
        if (token != null) h["Authorization"] = "Bearer " + token;
        byte[] b = body == null ? null : body is string s ? Encoding.UTF8.GetBytes(s) : Encoding.UTF8.GetBytes(Json.Write(body));
        return Http.Request(method, Base + path, h, b, contentType, timeoutMs: 15_000, followRedirects: redirects, pin: Pin);
    }

    static Dictionary<string, object> O(params (string k, object v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

    /// <summary>A redirect's target ("" when there is none).</summary>
    static string Loc(Http.Response r) => r.Header("Location") ?? "";

    static async Task RunAsync()
    {
        var server = StartServer(0);
        port = server.Port;
        True(server.Status.Contains("https"), "server listens with TLS: " + server.Status);
        var cerFile = Path.Combine(Check.Dir, ApiTls.CertFile);
        True(File.Exists(cerFile) && File.Exists(Path.Combine(Check.Dir, ApiTls.PfxFile)), "certificate files in the data folder");
        var fp = ApiStore.Fingerprint(cerFile);
        Eq(95, fp.Length, "fingerprint AB:CD:… (32 bytes)");
        // The same certificate after a restart (it is created once).
        var again = ApiTls.LoadOrCreate(Check.Dir, () => throw new Exception("must not create again"), null);
        Eq(Pin, Tls.Sha256Hex(again.RawData), "certificate kept across restarts");
        // A damaged certificate file is put aside, never overwritten (review 2026-11-28: a transient failure changed the key).
        var damaged = Path.Combine(Check.Dir, "tls-damaged");
        Directory.CreateDirectory(damaged);
        File.WriteAllBytes(Path.Combine(damaged, ApiTls.PfxFile), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(damaged, ApiTls.CertFile), new byte[] { 4, 5 });
        var fresh = ApiTls.LoadOrCreate(damaged, NaviService.SelfSigned.Create, null);
        True(fresh.HasPrivateKey, "a damaged certificate: a new one");
        True(Directory.GetFiles(damaged, ApiTls.PfxFile + ".bad-*").Length == 1 && Directory.GetFiles(damaged, ApiTls.CertFile + ".bad-*").Length == 1,
            "a damaged certificate and its .cer are kept aside: " + string.Join(", ", Directory.GetFiles(damaged).Select(Path.GetFileName)));

        // Health is open and names the pin.
        var r = await Call("GET", "/api/v1/health");
        Eq(200, r.Code, "health");
        Eq(fp, r.Json().Str("tlsSha256"), "health shows the fingerprint");
        Eq(true, r.Json().Bool("tls"), "health tls");
        // A wrong pin fails the TLS check (the client must not talk to another certificate).
        try { await Http.Request("GET", Base + "/api/v1/health", pin: new string('0', 64), timeoutMs: 5000); Fail("wrong pin accepted"); }
        catch (Exception) { Pass(); }

        // No token, a wrong token, loopback included: 401.
        Eq(401, (await Call("GET", "/api/v1/state")).Code, "state without token");
        Eq(401, (await Call("GET", "/api/v1/state", token: "nope")).Code, "state with a wrong token");
        Eq(401, (await Call("POST", "/mcp", "{}")).Code, "mcp without token");

        // Pairing: the request opens the TV's dialog while Navi is in front (never raised: Android's rule, parity review
        // 2026-11-28); the TV's answer (UI app) is read from secrets.json.
        tv.Running = true; tv.Visible = true; tv.Player = null;
        r = await Call("POST", "/api/v1/pair", O(("name", "Home Assistant")));
        Eq(200, r.Code, "pair request");
        var pairId = r.Json().Str("id");
        Eq(4, r.Json().Str("code").Length, "pair code has 4 digits");
        Eq(120L, r.Json().Long("expiresIn"), "pair expiry");
        True(tv.Last().StartsWith("notify pair id=" + pairId), "Navi in front: the TV shows the dialog without a raise: " + tv.Last());
        Eq(429, (await Call("POST", "/api/v1/pair", O(("name", "again")))).Code, "second request within 5 s refused");
        Eq("pending", (await Call("GET", "/api/v1/pair/" + pairId)).Json().Str("status"), "pending until the TV answers");
        var pending = ApiStore.PendingPairs();
        Eq(1, pending.Count, "the TV sees one open request");
        Eq("Home Assistant", pending[0].Name, "with the client's name");
        // The UI app decides in its own process (its own PluginRegistry on the same secrets.json).
        Eq("allowed", RunUi("decide", pairId), "TV allows (another process)");
        True(!ApiStore.Decide(pairId, false), "a decided request does not change again");
        r = await Call("GET", "/api/v1/pair/" + pairId);
        Eq("approved", r.Json().Str("status"), "approved");
        var token = r.Json().Str("token");
        Eq(43, token.Length, "256-bit token (base64url)");
        Eq(fp, r.Json().Str("tlsSha256"), "pairing answer has the fingerprint");
        Eq("expired", (await Call("GET", "/api/v1/pair/" + pairId)).Json().Str("status"), "the token is handed out once");
        var secretsText = File.ReadAllText(Path.Combine(Check.Dir, "secrets.json"));
        True(!secretsText.Contains(token), "the token is not stored in plain");
        True(secretsText.Contains(ApiStore.Sha256Hex(token)), "only its SHA-256");
        Eq(1, ApiStore.Clients().Count, "one paired client");
        Eq("Home Assistant", ApiStore.Clients()[0].Name, "client name");
        Eq("expired", (await Call("GET", "/api/v1/pair/unknown")).Json().Str("status"), "unknown request");
        // A denied request; Navi behind another app: nothing comes to the front (the dialog waits for Navi's next start).
        await Task.Delay(5100);
        tv.Visible = false;
        int before = tv.Count;
        var den = (await Call("POST", "/api/v1/pair", O(("name", "Fremd")))).Json().Str("id");
        Eq(before, tv.Count, "Navi behind another app: an unauthenticated pairing request raises nothing");
        True(ApiStore.PendingPairs().Any(x => x.Id == den), "the request waits for Navi's next start");
        True(ApiStore.Decide(den, false), "TV denies");
        Eq("denied", (await Call("GET", "/api/v1/pair/" + den)).Json().Str("status"), "denied");
        Eq(1, ApiStore.Clients().Count, "denied adds no client");
        // A video plays in Navi: no dialog over it either.
        await Task.Delay(5100);
        tv.Visible = true; tv.Player = new Dictionary<string, object> { ["active"] = true };
        before = tv.Count;
        var vid = (await Call("POST", "/api/v1/pair", O(("name", "Video")))).Json().Str("id");
        Eq(before, tv.Count, "a video plays: no pairing dialog over it");
        ApiStore.Decide(vid, false);
        await Call("GET", "/api/v1/pair/" + vid);
        tv.Player = null;

        // State with the token.
        r = await Call("GET", "/api/v1/state", token: token);
        Eq(200, r.Code, "state with token");
        Eq("tizen", r.Json().Str("platform"), "state platform");
        True(r.Json().Obj("plugins").ContainsKey("spotify"), "state lists plugins");
        True(!((Dictionary<string, object>)r.Json()).ContainsKey("services"), "state: no who-serves-what (Tizen is standalone)");

        // Navi's screens and the fairy.
        tv.Running = false; tv.Visible = false;
        r = await Call("POST", "/api/v1/fairy/say", O(("text", "Die Wäsche ist fertig")), token);
        Eq(409, r.Code, "fairy: not in front → 409");
        True(r.Json().Str("error").Contains("front"), "fairy explains front: " + r.Json().Str("error"));
        r = await Call("POST", "/api/v1/fairy/say", O(("text", "Die Wäsche ist fertig"), ("front", true), ("seconds", 8)), token);
        Eq(200, r.Code, "fairy with front");
        Eq("ui say text=Die Wäsche ist fertig,seconds=8", tv.Last(), "fairy opened Navi first");
        r = await Call("POST", "/api/v1/fairy/say", O(("text", "Hallo")), token);
        Eq(200, r.Code, "fairy while in front");
        Eq("notify say text=Hallo,seconds=6", tv.Last(), "in front: no raise, a message");
        Eq(400, (await Call("POST", "/api/v1/fairy/say", O(("text", " ")), token)).Code, "fairy without text");
        // The arguments as MCP's and Android's (ApiArgs.FairySay): seconds 1-60 (outside: 400, nothing shown), front in any
        // case, no unknown keys.
        r = await Call("POST", "/api/v1/fairy/say", O(("text", "Lang"), ("seconds", 86400)), token);
        True(r.Code == 400 && r.Json().Str("error") == "seconds: 1 to 60" && tv.Last() == "notify say text=Hallo,seconds=6", "fairy: a day's seconds → 400: " + r.Text());
        r = await Call("POST", "/api/v1/fairy/say", O(("text", "Kurz"), ("seconds", 60)), token);
        True(r.Code == 200 && tv.Last() == "notify say text=Kurz,seconds=60", "fairy: 60 seconds pass: " + tv.Last());
        r = await Call("POST", "/api/v1/fairy/say", O(("text", "x"), ("colour", "red")), token);
        True(r.Code == 400 && r.Json().Str("error").StartsWith("unknown argument 'colour'"), "fairy: unknown arguments refused: " + r.Text());
        tv.Visible = false;
        r = await Call("POST", "/api/v1/fairy/say", O(("text", "Auf"), ("front", "TRUE")), token);
        True(r.Code == 200 && tv.Last().StartsWith("ui say text=Auf"), "fairy: front \"TRUE\" opens Navi like MCP's: " + tv.Last());
        r = await Call("POST", "/api/v1/navigate", O(("screen", "Watch")), token);
        Eq(200, r.Code, "navigate");
        Eq("ui open screen=watch", tv.Last(), "navigate opens the page");
        Eq(400, (await Call("POST", "/api/v1/navigate", O(("screen", "kitchen")), token)).Code, "unknown screen");

        // Apps.
        r = await Call("GET", "/api/v1/apps", token: token);
        Eq(3, (r.Json() as List<object>)?.Count, "apps listed");
        Eq("org.tizen.netflix-app", (r.Json() as List<object>)[0].Str("package"), "app id as package (Android's key)");
        // Android 1f2ae65: the Apps page's apps first, in its order (`page`), its hidden ones (`hidden`).
        True((r.Json() as List<object>).All(a => a is Dictionary<string, object> d && d.ContainsKey("page")), "apps: page says whether the Apps page shows it");
        r = await Call("POST", "/api/v1/launch", O(("app", "netflix")), token);
        Eq("Netflix started.", r.Json().Str("message"), "launch by name");
        Eq("launch org.tizen.netflix-app", tv.Last(), "launch id");
        Eq(400, (await Call("POST", "/api/v1/launch", O(("app", "Gameboy")), token)).Code, "launch unknown");

        // Inputs, live TV, home, music without set-up services: clear errors, no network.
        r = await Call("POST", "/api/v1/tv/source", O(("target", "gameboy")), token);
        Eq(400, r.Code, "unknown source: 400 (Android's)");
        True(r.Json().Str("error").StartsWith("No source 'gameboy'. Possible: box, ") && r.Json().Str("error").EndsWith(", HDMI1-4, TV"),
            "source error text lists what there is: " + r.Json().Str("error"));
        r = await Call("POST", "/api/v1/tv/source", O(), token);
        True(r.Code == 400 && r.Json().Str("error") == "target missing", "no target: 400, nothing switched: " + r.Text());
        // A source whose input is not known yet: its hint as a 400 like Android's ("<name>: <hint>"), not a 502.
        var sourcesBefore = PluginRegistry.Config.Snapshot().Arr("sources");
        PluginRegistry.Config.Patch(new Dictionary<string, object> { ["sources"] = new List<object> {
            new Dictionary<string, object> { ["id"] = "switch2", ["category"] = "console", ["name"] = "Switch 2", ["source"] = "", ["hint"] = "Eingang noch nicht erkannt" } } });
        r = await Call("POST", "/api/v1/tv/source", O(("target", "switch2")), token);
        True(r.Code == 400 && r.Json().Str("error") == "Switch 2: Eingang noch nicht erkannt", "source without an input: 400 with its hint: " + r.Text());
        PluginRegistry.Config.Patch(new Dictionary<string, object> { ["sources"] = sourcesBefore ?? new List<object>() });
        r = await Call("POST", "/api/v1/launch", O(), token);
        True(r.Code == 400 && r.Json().Str("error") == "app missing", "no app: 400, nothing started: " + r.Text());
        r = await Call("POST", "/api/v1/tv/keys", O(), token);
        True(r.Code == 400 && r.Json().Str("error") == "keys missing", "no keys: 400: " + r.Text());
        r = await Call("POST", "/api/v1/tv/keys", O(("keys", Enumerable.Repeat((object)"KEY_VOLUP", 21).ToList())), token);
        True(r.Code == 400 && r.Json().Str("error") == "at most 20 keys", "21 keys: 400: " + r.Text());
        r = await Call("GET", "/api/v1/tv/guide?hours=abc", token: token);
        True(r.Code == 400 && r.Json().Str("error") == "hours: a whole number", "guide: hours not a number → 400 (Android's text): " + r.Text());
        r = await Call("GET", "/api/v1/tv/guide?hours=9", token: token);
        True(r.Code == 400 && r.Json().Str("error") == "hours: 1 to 6", "guide: hours out of range → 400: " + r.Text());
        r = await Call("GET", "/api/v1/tv/guide?from=yesterday", token: token);
        True(r.Code == 400 && r.Json().Str("error") == "from: a whole number", "guide: from not a number → 400: " + r.Text());
        r = await Call("GET", "/api/v1/tv/guide", token: token);
        Eq(400, r.Code, "no live TV channels without a Swisscom TV app");
        True(r.Json().Str("error").Contains("Swisscom TV is not ready (Wingo TV app not installed)"), "live TV error says why: " + r.Json().Str("error"));
        r = await Call("GET", "/api/v1/home", token: token);
        Eq(200, r.Code, "home answers");
        Eq(false, r.Json().Bool("ready"), "home not ready without a token");
        r = await Call("GET", "/api/v1/music", token: token);
        Eq(false, r.Json().Bool("ready"), "music not ready");
        r = await Call("GET", "/api/v1/games/recent?source=ps5", token: token);
        True(r.Json().Str("hint").Contains("PlayStation"), "games hint: " + r.Json().Str("hint"));
        r = await Call("POST", "/api/v1/music/control", O(("action", "dance")), token);
        True(r.Code == 400 && r.Json().Str("error") == "action: one of toggle, play, pause, next, previous", "music control checks the action: " + r.Text());
        r = await Call("POST", "/api/v1/music/control", O(), token);
        True(r.Code == 400 && r.Json().Str("error") == "action missing", "music control: no action → 400: " + r.Text());
        r = await Call("POST", "/api/v1/music/play", O(("title", "x")), token);
        True(r.Code == 400 && r.Json().Str("error") == "uri missing", "music play: no uri → 400: " + r.Text());
        r = await Call("POST", "/api/v1/music/transfer", O(), token);
        True(r.Code == 400 && r.Json().Str("error") == "device missing", "music transfer: no device → 400: " + r.Text());
        r = await Call("POST", "/api/v1/home/scene", O(), token);
        True(r.Code == 400 && r.Json().Str("error") == "name missing", "home scene: no name → 400: " + r.Text());
        r = await Call("POST", "/api/v1/home/activate", O(), token);
        True(r.Code == 400 && r.Json().Str("error") == "entity missing", "home activate: no entity → 400: " + r.Text());
        r = await Call("POST", "/api/v1/home/activate", O(("entity", "light.x; rm")), token);
        True(r.Code == 400 && r.Json().Str("error") == "entity: letters, digits and : _ . - only (at most 128)", "home activate: the id is checked: " + r.Text());
        r = await Call("POST", "/api/v1/fairy/say", O(), token);
        True(r.Code == 400 && r.Json().Str("error") == "text missing", "fairy: no text → 400: " + r.Text());
        r = await Call("POST", "/api/v1/launch", O(("app", "Netflix"), ("x", 1)), token);
        True(r.Code == 400 && r.Json().Str("error").StartsWith("unknown argument 'x'"), "launch: unknown arguments refused: " + r.Text());
        r = await Call("POST", "/api/v1/launch", O(("package", "Netflix")), token);
        Eq(200, r.Code, "launch: package as REST took it before");
        r = await Call("POST", "/api/v1/tv/keys", O(("keys", new List<object> { "rm -rf" })), token);
        True(r.Code == 400 && r.Json().Str("error") == "Not a Samsung key: rm -rf", "keys are checked: " + r.Text());
        Eq(400, (await Call("POST", "/api/v1/launch", "{not json", token)).Code, "invalid JSON → 400");
        // A page of another site gets nothing from the API or MCP, a valid token or not (Android's Access.sameOrigin).
        var foreign = new Dictionary<string, string> { ["Origin"] = "https://evil.example" };
        r = await Call("GET", "/api/v1/state", token: token, headers: foreign);
        True(r.Code == 403 && r.Json().Str("error") == "cross-origin request refused", "API: a foreign Origin → 403: " + r.Text());
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 1), ("method", "ping")), token, foreign);
        True(r.Code == 403 && r.Json().Str("error") == "cross-origin request refused", "MCP: a foreign Origin → 403: " + r.Text());
        r = await Call("GET", "/api/v1/state", token: token, headers: new Dictionary<string, string> { ["Origin"] = Base });
        Eq(200, r.Code, "API: the server's own Origin passes");

        // Config: readable without secrets; addresses, pins and api.* are protected.
        r = await Call("GET", "/api/v1/config", token: token);
        Eq(200, r.Code, "config");
        True(!r.Text().Contains(token) && !r.Text().Contains("api.clients"), "config has no secrets");
        Eq(403, (await Call("PATCH", "/api/v1/config", O(("api", O(("url", "https://evil")))), token)).Code, "api.* protected");
        Eq(403, (await Call("PATCH", "/api/v1/config", O(("plugins", O(("homeassistant", O(("url", "http://evil")))))), token)).Code, "service address protected");
        Eq(403, (await Call("PATCH", "/api/v1/config", O(("plugins", O(("samsungtv", O(("certSha256", "00")))))), token)).Code, "pin protected");
        Eq(403, (await Call("PATCH", "/api/v1/config", O(("plugins", null)), token)).Code, "plugins cannot be dropped");
        // Start's entries are pages (Android's startProblem), a scene only what the home plugin runs (security review 2026-11-28).
        r = await Call("PATCH", "/api/v1/config", O(("start", new List<object> { "watch", "live" })), token);
        True(r.Code == 400 && r.Json().Str("error").StartsWith("start: 'live' is not a page Start can show"), "start: no section: " + r.Text());
        r = await Call("PATCH", "/api/v1/config", O(("home", O(("scenes", new List<object> { O(("label", "x"), ("service", "lock.unlock"), ("entity", "lock.door")) })))), token);
        True(r.Code == 400 && r.Json().Str("error").StartsWith("home.scenes[0]: 'lock.unlock' is not a scene action for 'lock.door'"), "home.scenes: no lock.unlock: " + r.Text());
        r = await Call("PATCH", "/api/v1/config", O(("home", O(("scenes", new List<object> { O(("label", "x"), ("service", "script.turn_on")) })))), token);
        True(r.Code == 400 && r.Json().Str("error") == "home.scenes[0]: entity missing", "home.scenes: a scene needs its entity (Android's): " + r.Text());
        r = await Call("PATCH", "/api/v1/config", O(("home", O(("scenes", new List<object> { "x" })))), token);
        True(r.Code == 400 && r.Json().Str("error") == "home.scenes[0]: must be an object with label and entity", "home.scenes: an object each: " + r.Text());
        r = await Call("PATCH", "/api/v1/config", O(("home", O(("scenes", "x")))), token);
        True(r.Code == 400 && r.Json().Str("error") == "home.scenes: must be a list of scenes", "home.scenes: a list: " + r.Text());
        True(!PluginRegistry.Config.Snapshot().Obj("home").Arr("scenes").Any(x => x.Str("service") == "lock.unlock"), "the refused scene was not stored");
        r = await Call("PATCH", "/api/v1/config", O(("sound", O(("volume", 35)))), token);
        Eq(200, r.Code, "sound patch");
        Eq(35, PluginRegistry.Config.SoundVolume, "config changed");

        // The argument checks above made many requests: the address's window (60 per 10 s) passes before MCP's.
        await Task.Delay(10_500);

        // MCP (JSON-RPC 2.0 over Streamable HTTP).
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 1), ("method", "initialize"), ("params", O(("protocolVersion", "2025-03-26")))), token);
        Eq("2025-03-26", r.Json().Obj("result").Str("protocolVersion"), "mcp version negotiated");
        Eq("navi-tizen", r.Json().Obj("result").Obj("serverInfo").Str("name"), "mcp server name");
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 2), ("method", "initialize"), ("params", O(("protocolVersion", "1999-01-01")))), token);
        Eq("2025-06-18", r.Json().Obj("result").Str("protocolVersion"), "mcp unknown version → newest");
        Eq(202, (await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("method", "notifications/initialized")), token)).Code, "notification → 202");
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 3), ("method", "tools/list")), token);
        var names = r.Json().Obj("result").Arr("tools").Select(t => t.Str("name")).ToList();
        foreach (var n in new[] { "navi_get_state", "navi_open_screen", "navi_list_apps", "navi_launch_app", "navi_tv_source", "navi_fairy_say",
            "navi_home_scene", "navi_setup_list", "navi_setup_input", "tv_input", "tv_state", "tv_key" })
            True(names.Contains(n), "tool " + n);
        True(names.Contains("navi_tv_guide") && !names.Contains("navi_tv_channel"), "the guide tool always (Android's; it says why without one), no channel tools");
        var x = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 4), ("method", "tools/call"), ("params", O(("name", "navi_tv_guide"), ("arguments", O(("hours", "x")))))), token);
        True(x.Json().Obj("result").Bool("isError") && x.Json().Obj("result").Arr("content")[0].Str("text") == "hours: a whole number",
            "MCP guide: the same argument check: " + x.Text());
        x = await Call("POST", "/mcp", "{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"ping\"}", token);
        True(x.Code == 200 && x.Json() is Dictionary<string, object> nullId && nullId.ContainsKey("id") && nullId["id"] == null && x.Json().Obj("result") != null,
            "MCP: an \"id\": null is a request, answered with id null (Android's): " + x.Text());
        x = await Call("POST", "/mcp", "[1]", token);
        True(x.Code == 200 && x.Json().Obj("error") == null && x.Text().Contains("-32600") && x.Text().Contains("invalid request"), "MCP: a message that is no object → -32600: " + x.Text());
        var batch = "[" + string.Join(",", Enumerable.Range(0, 21).Select(i => "{\"jsonrpc\":\"2.0\",\"id\":" + i + ",\"method\":\"ping\"}")) + "]";
        x = await Call("POST", "/mcp", batch, token);
        True(x.Json().Obj("error").Num("code") == -32600 && x.Json().Obj("error").Str("message") == "batch too large", "MCP: a batch over 20 → -32600: " + x.Text());
        x = await Call("POST", "/mcp", "{not json", token);
        True(x.Code == 200 && x.Json().Obj("error").Num("code") == -32700 && x.Json().Obj("error").Str("message").StartsWith("parse error: "),
            "MCP: invalid JSON → -32700 at HTTP 200: " + x.Text());
        x = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 5), ("method", "tools/call"), ("params", O(("name", "navi_fairy_say"), ("arguments", O(("text", "x"), ("seconds", 0)))))), token);
        True(x.Json().Obj("result").Bool("isError") && x.Json().Obj("result").Arr("content")[0].Str("text") == "seconds: 1 to 60", "MCP fairy: the same 1-60 check: " + x.Text());
        True(!names.Contains("music_play"), "no music tools while Spotify is not set up");
        var schema = r.Json().Obj("result").Arr("tools").First(t => t.Str("name") == "navi_open_screen").Obj("inputSchema");
        Eq("start,watch,for_you,live,movies,series,requests,music,play,apps,home,settings,phone,omni", string.Join(",", schema.Obj("properties").Obj("screen").Arr("enum")),
            "screen enum: every destination of the model, the phone page and omni (with an itemId)");
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 4), ("method", "tools/call"), ("params", O(("name", "navi_get_state"), ("arguments", O())))), token);
        Eq(false, r.Json().Obj("result").Bool("isError"), "tools/call state");
        True(r.Json().Obj("result").Arr("content")[0].Str("text").Contains("\"platform\":\"tizen\""), "tool answer is JSON text");
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 5), ("method", "tools/call"), ("params", O(("name", "navi_open_screen"), ("arguments", O(("screen", "nowhere")))))), token);
        Eq(true, r.Json().Obj("result").Bool("isError"), "tool error is isError");
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 6), ("method", "tools/call"), ("params", O(("name", "navi_no_such_tool")))), token);
        Eq(-32602.0, r.Json().Obj("error").Num("code"), "unknown tool → -32602");
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 7), ("method", "resources/list")), token);
        Eq(-32601.0, r.Json().Obj("error").Num("code"), "unknown method → -32601");
        r = await Call("POST", "/mcp", "[{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"ping\"},{\"jsonrpc\":\"2.0\",\"method\":\"notifications/x\"}]", token);
        Eq(1, (r.Json() as List<object>)?.Count, "batch: one answer for one request");
        Eq(405, (await Call("GET", "/mcp", token: token)).Code, "GET /mcp → 405");
        r = await Call("POST", "/api/v1/tools/navi_launch_app", O(("app", "YouTube")), token);
        Eq("YouTube started.", r.Json().Str("result"), "REST tools route");
        // Android's rule: the tools' REST twin answers 200, a failure as {ok:false,error}.
        r = await Call("POST", "/api/v1/tools/navi_nothing", O(), token);
        True(r.Code == 200 && r.Json().Bool("ok", true) == false && r.Json().Str("error").Contains("unknown tool"), "REST unknown tool: " + r.Code + " " + r.Text());
        r = await Call("POST", "/mcp", O(("jsonrpc", "2.0"), ("id", 9), ("method", "tools/call"), ("params", O(("name", "navi_setup_list"), ("arguments", O())))), token);
        var setupText = r.Json().Obj("result").Arr("content")[0].Str("text");
        True(setupText.Contains("\"plugin\":\"spotify\"") && setupText.Contains("/callback/spotify"), "setup list with Spotify's redirect URI");
        r = await Call("POST", "/api/v1/setup/input", O(("plugin", "spotify"), ("key", "clientId"), ("value", "0123456789abcdef0123456789abcdef")), token);
        Eq(200, r.Code, "setup input over REST");
        Eq("0123456789abcdef0123456789abcdef", PluginRegistry.Config.PluginSetting("spotify", "clientId"), "client id stored");
        Eq(400, (await Call("POST", "/api/v1/setup/input", O(("plugin", "spotify"), ("key", "refresh"), ("value", "x")), token)).Code, "only offered fields");

        // The checks above made many requests from this one address: let the rate window (60 per 10 s) pass.
        await Task.Delay(10_500);
        await SetupPage(token);
        await Task.Delay(10_500);
        await Limits(token, fp);

        // Revoking (Einstellungen → Zugänge, the UI process) ends the token within the service's next file check.
        Eq("revoked", RunUi("revoke"), "revoke in the UI process");
        await Task.Delay(1200);
        Eq(401, (await Call("GET", "/api/v1/state", token: token)).Code, "revoked token refused"); 
        True(!tv.Logs.Any(l => l.Contains(token)), "the token is never logged");
        server.Stop();
    }

    static async Task SetupPage(string token)
    {
        var r = await Call("GET", "/setup");
        Eq(200, r.Code, "setup page answers without a session");
        True(r.Text().Contains("name=\"pin\""), "PIN form");
        r = await Call("GET", "/setup?pin=123456", redirects: false);
        True(r.Text().Contains("not open"), "closed setup says so");
        var pin = RunUi("openpin"); // the TV's QR page opens it in the UI process
        Eq(6, pin.Length, "6-digit PIN");
        Eq(pin, ApiStore.OpenSetup(), "the open PIN is reused");
        True(ApiStore.SetupUrl("spotify").EndsWith("/setup?pin=" + pin + "&at=spotify#spotify"), "setup URL with PIN and section (at= and #)");
        var wrong = pin == "000000" ? "111111" : "000000";
        r = await Call("POST", "/setup", "pin=" + wrong, contentType: "application/x-www-form-urlencoded");
        True(r.Text().Contains("Wrong PIN"), "wrong PIN");
        for (int i = 0; i < 4; i++) await Call("POST", "/setup", "pin=" + wrong, contentType: "application/x-www-form-urlencoded");
        Eq(null, ApiStore.SetupPin(), "five wrong PINs close the setup");
        pin = ApiStore.OpenSetup();
        r = await Call("GET", "/setup?pin=" + pin, redirects: false);
        Eq(303, r.Code, "right PIN → session");
        // The cookie (HttpClient keeps none: read it from the raw answer).
        var cookie = await RawCookie("/setup?pin=" + pin);
        True(cookie.StartsWith("navi_setup="), "session cookie");
        True(cookie.Contains("HttpOnly") && cookie.Contains("Path=/setup") && cookie.Contains("Secure") && cookie.Contains("SameSite=Lax"), "cookie flags: " + cookie);
        var jar = new Dictionary<string, string> { ["Cookie"] = cookie.Split(';')[0] };
        r = await Call("GET", "/setup", headers: jar);
        var html = r.Text();
        Eq(200, r.Code, "setup page with session");
        foreach (var id in new[] { "homeassistant", "spotify", "psn", "nintendo", "samsungtv", "jellyfin", "home" })
            True(html.Contains("<details class=\"sec\" id=\"" + id + "\""), "section " + id);
        True(!html.Contains("id=\"navibox\"") && !html.Contains("id=\"tailscale\""), "no Navi box or remote access section (Tizen is standalone)");
        // api.url is an IP here: Spotify takes no such redirect, the page offers the loopback (the phone pastes the address).
        True(html.Contains("http://127.0.0.1:" + port + "/callback/spotify"), "Spotify redirect URI on the page");
        True(!html.Contains("0123456789abcdef0123456789abcdee"), "nothing secret on the page");
        True(html.Contains("type=\"password\""), "secret fields are password fields");
        True(html.Contains("Set up Home Assistant first."), "Home: set up Home Assistant first");
        File.WriteAllText(Path.Combine(Check.Dir, "..", "navi-setup-page.html"), html);
        // A field: stored, back with a message.
        r = await Call("POST", "/setup/input", "plugin=jellyfin&key=url&value=" + Uri.EscapeDataString("http://127.0.0.1:9"),
            headers: jar, contentType: "application/x-www-form-urlencoded", redirects: false);
        Eq(303, r.Code, "input → back to the page");
        True(Loc(r) == "/setup?at=jellyfin#jellyfin", "back at the section, no message in the address: " + Loc(r));
        var back = (await Call("GET", Loc(r), headers: jar)).Text();
        True(back.Contains("<details class=\"sec\" id=\"jellyfin\" open>") && back.Contains("<p class=\"msg ok\" role=\"status\" tabindex=\"-1\" data-flash>"),
            "the message once, in its open section");
        Eq("http://127.0.0.1:9", PluginRegistry.Config.PluginSetting("jellyfin", "url"), "field stored");
        r = await Call("POST", "/setup/input", "plugin=jellyfin&key=nope&value=x", headers: jar, contentType: "application/x-www-form-urlencoded", redirects: false);
        True((await Call("GET", Loc(r), headers: jar)).Text().Contains("<p class=\"msg\" role=\"status\" tabindex=\"-1\" data-flash>"), "unknown key refused");
        r = await Call("POST", "/setup/input", "plugin=jellyfin&key=url&value=x", contentType: "application/x-www-form-urlencoded", redirects: false);
        True(r.Text().Contains("expired"), "no session → PIN page");
        // Headers: no framing, no foreign content.
        var raw = await RawGet("/setup");
        True(raw.Contains("Content-Security-Policy: default-src 'none'"), "CSP");
        True(raw.Contains("X-Frame-Options: DENY") && raw.Contains("Referrer-Policy: same-origin") && !raw.Contains("Referrer-Policy: no-referrer") &&
            raw.Contains("Cache-Control: no-store"), "security headers (same-origin: a browser's own POSTs carry the page's Origin)");
        // The OAuth redirect lands on the page (an unknown login: a message, nothing stored).
        r = await Call("GET", "/callback/spotify?code=abc&state=unknown");
        True(r.Text().Contains("expired"), "callback with an unknown state");
        r = await Call("GET", "/callback/nothing");
        Eq(404, r.Code, "callback of an unknown plugin");
        ApiStore.CloseSetup();
        r = await Call("GET", "/setup?pin=" + pin, redirects: false);
        True(r.Text().Contains("not open"), "closed after CloseSetup");
        r = await Call("GET", "/setup", headers: jar);
        Eq(200, r.Code, "a running session keeps working after the TV page closed");
    }

    /// <summary>The Set-Cookie header of a GET (HttpClient with UseCookies=false hides nothing, but the raw header line is what the browser sees).</summary>
    static async Task<string> RawCookie(string path)
    {
        var raw = await RawGet(path);
        foreach (var line in raw.Split("\r\n")) if (line.StartsWith("Set-Cookie: ")) return line.Substring(12);
        return "";
    }

    static async Task<string> RawGet(string path) => await Raw("GET " + path + " HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");

    /// <summary>A hand-made request over TLS (for limits and headers).</summary>
    static async Task<string> Raw(string request, byte[] extra = null, int readMs = 15_000)
    {
        using (var c = new TcpClient())
        {
            await c.ConnectAsync("127.0.0.1", port);
            using (var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, e) => true))
            {
                await ssl.AuthenticateAsClientAsync("127.0.0.1");
                var b = Encoding.UTF8.GetBytes(request);
                try
                {
                    await ssl.WriteAsync(b, 0, b.Length);
                    if (extra != null) await ssl.WriteAsync(extra, 0, extra.Length);
                }
                catch (IOException) { }
                var ms = new MemoryStream();
                var buf = new byte[8192];
                var sw = Stopwatch.StartNew();
                try
                {
                    while (sw.ElapsedMilliseconds < readMs)
                    {
                        var t = ssl.ReadAsync(buf, 0, buf.Length);
                        if (await Task.WhenAny(t, Task.Delay(readMs)) != t) break;
                        int n = t.Result;
                        if (n <= 0) break;
                        ms.Write(buf, 0, n);
                    }
                }
                catch (Exception) { }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    static async Task Limits(string token, string fp)
    {
        var big = new string('a', ApiServer.MaxBody + 10);
        var r = await Raw("POST /api/v1/launch HTTP/1.1\r\nHost: x\r\nContent-Length: " + big.Length + "\r\nAuthorization: Bearer " + token + "\r\n\r\n");
        True(r.StartsWith("HTTP/1.1 413"), "body over 64 KB → 413: " + First(r));
        r = await Raw("GET /api/v1/health HTTP/1.1\r\nHost: x\r\nX-Big: " + new string('b', 9000) + "\r\n\r\n");
        True(r.StartsWith("HTTP/1.1 431"), "headers over 8 KB → 431: " + First(r));
        r = await Raw("POST /api/v1/launch HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n");
        True(r.StartsWith("HTTP/1.1 411"), "chunked bodies refused: " + First(r));
        r = await Raw("NONSENSE\r\n\r\n");
        True(r.StartsWith("HTTP/1.1 400"), "bad request line: " + First(r));
        // Plain HTTP on the TLS port gets nothing useful.
        using (var c = new TcpClient())
        {
            await c.ConnectAsync("127.0.0.1", port);
            var s = c.GetStream();
            var req = Encoding.ASCII.GetBytes("GET /api/v1/health HTTP/1.1\r\nHost: x\r\n\r\n");
            await s.WriteAsync(req, 0, req.Length);
            var buf = new byte[256];
            int n = 0;
            try { var t = s.ReadAsync(buf, 0, buf.Length); if (await Task.WhenAny(t, Task.Delay(12_000)) == t) n = t.Result; } catch { }
            True(!Encoding.ASCII.GetString(buf, 0, n).Contains("\"ok\""), "plain HTTP gets no API answer");
        }
        // A slow client (sends half a request) is cut off after the read time.
        var sw = Stopwatch.StartNew();
        r = await Raw("GET /api/v1/health HTTP/1.1\r\nHost: x\r\n", readMs: 20_000);
        True(sw.ElapsedMilliseconds < 14_000 && !r.Contains("200"), $"half a request is dropped after the read time ({sw.ElapsedMilliseconds} ms)");
        // 20 wrong tokens in a minute block the address (also for right ones) for the rest of the minute.
        for (int i = 0; i < 20; i++) await Call("GET", "/api/v1/state", token: "wrong" + i);
        var blocked = await Call("GET", "/api/v1/state", token: token);
        Eq(429, blocked.Code, "failed logins block the address");
        Eq(200, (await Call("GET", "/api/v1/health")).Code, "health stays open");
        // Requests per 10 s per address.
        // 70 within the sliding 10 s: some refused. One TLS connection each: on a busy Mac the 70 can take longer than the
        // window, and then none needs to be refused (the window's rule itself: RateWindowChecks).
        int limited = 0;
        var burst = Stopwatch.StartNew();
        for (int i = 0; i < 70; i++) if ((await Call("GET", "/api/v1/health")).Code == 429) limited++;
        True(limited > 0 || burst.ElapsedMilliseconds >= 10_000, $"rate limit per address ({limited} of 70 refused in {burst.ElapsedMilliseconds} ms)");
        Console.WriteLine("waiting for the windows to pass (60 s) …");
        await Task.Delay(61_000);
        Eq(200, (await Call("GET", "/api/v1/state", token: token)).Code, "address free again after a minute");
    }

    static string First(string raw) => raw.Split('\n').FirstOrDefault()?.Trim() ?? "";

}
