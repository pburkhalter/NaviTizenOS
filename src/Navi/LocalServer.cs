using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;

namespace Navi
{
    /// <summary>
    /// The app's small HTTP server on the TV (port 8765), for the developer Mac only (security review 2026-11-28: no open
    /// door in any build, <see cref="DevAccess"/>): it exists only in a build that carries a developer token (its SHA-256
    /// as assembly metadata: scripts/deploy.sh, scripts/preview.sh), every request carries the token (header
    /// X-Navi-Dev-Token) and comes from the developer host (the IP the TV trusts in developer mode) or the TV itself; no
    /// Origin header (web pages), the Host header an IP address (no DNS rebinding).
    /// GET /diag · GET /scene (for tools/shot.py) · GET /file?p= (collected files only: other apps' icons, cached
    /// pictures, baked glows) · GET /perf (frames and keys since /reset, memory, CPU time, page and views: tools/measure.py,
    /// <see cref="DevTools.PerfJson"/>) · POST /key/&lt;name&gt; · POST /reset · POST /probe.
    /// Other apps (deep-link research, <see cref="AppProbe"/>): GET /appinfo?id=&lt;appId&gt;[&amp;op=&lt;operation&gt;,…] (read-only:
    /// application and package info, metadata, which operations match it) · POST /appcontrol {"appId","operation","uri",
    /// "mime","extra":{key: value | [values]}} (one launch request; the developer host only, never loopback).
    /// Plugins (developer setup until the phone page exists): GET /plugins (status, settings, which secrets are set) ·
    /// GET /plugin/&lt;id&gt; (the same with its setup steps) · POST /plugin/&lt;id&gt;
    /// {"config":{…},"secrets":{…},"input":{"key":…,"value":…}} · POST /plugin/&lt;id&gt;/check (read-only connection
    /// check) · POST /image-test {"url","w","h"} (direct download and local shrink, no cache) · POST /navigate {"screen","view","category","itemId","back","home"} (the API's navigate body, checked like the API's,
    /// so the preview replays the reference shots' steps) · POST /command {"cmd","args":{…}} (a command of the background
    /// service as the UI answers it over the MessagePort: {status, message, data}; the preview has no service) · POST
    /// /pointer {"action":"move"|"down"|"up"|"click"|"wheel","x","y","button","dir","z"} (the preview has no mouse: the
    /// app's pointer path without DALi's signals) · POST /say {"text","seconds"} (the API's fairy message as the service
    /// hands it over: the bubble, or the toast while she is off) · POST /pair-test {"name"} (a pairing request as the
    /// API's POST /pair stores it, then the prompt as the service raises it; the preview has no service) · POST /music-test
    /// {"action":"toggle"|"play"|"pause"|"next"|"previous","service"} (the API's music control: the service that plays).
    /// API (served by the background service on 8770): /diag adds the service's service.json and ui.json;
    /// POST /api-token {"name"} issues a paired client's token without the TV prompt and POST /admin-token the admin token
    /// (a new one replaces the old) — the developer host only, never loopback: like the Android box's AdminReceiver over
    /// adb; the only replies that contain a secret.
    /// Replies never contain a secret (only whether one is set); error texts are scrubbed of stored secrets; /scene shows no
    /// PIN, code or link with a PIN (<see cref="Scene.Secret"/>) and /file never the QR code.
    /// Limits: 8 KB of headers, 16 KB of body, 5 s to read a request, 4 connections at a time.
    /// </summary>
    static class LocalServer
    {
        public static Func<string> Scene;
        /// <summary>The API's navigate (a JSON object): an error text, or null. UI thread.</summary>
        public static Func<Dictionary<string, object>, string> Navigate;
        /// <summary>A pointer event (a JSON object): an error text, or null. UI thread.</summary>
        public static Func<Dictionary<string, object>, string> Pointer;
        /// <summary>A key press (down and up) by its DALi name: POST /key/&lt;name&gt;. UI thread.</summary>
        public static Action<string> OnKey;
        /// <summary>A key held for some ms (a long OK): POST /key/&lt;name&gt;?hold=&lt;ms&gt;. UI thread.</summary>
        public static Action<string, int> OnHold;
        /// <summary>
        /// Files /file may serve besides the app's cache folder and its own weather pictures (other apps' icons: collected as
        /// they are used, at most <see cref="FileList.Max"/>).
        /// </summary>
        public static readonly FileList Files = new FileList();
        static readonly SemaphoreSlim slots = new SemaphoreSlim(4);
        static string devIp = "";
        static long devIpAt;
        /// <summary>This build's developer token hash; null = no developer server.</summary>
        static readonly string devHash = DevAccess.HashOf(typeof(LocalServer).Assembly);

        public static void Start(int port)
        {
            if (devHash == null)
            {
                Diag.Listen = "off (this build carries no developer token: scripts/deploy.sh)";
                Diag.Note("server: " + Diag.Listen);
                return;
            }
            new Thread(() =>
            {
                try
                {
#if PREVIEW
                    // The Mac preview (tools/preview): loopback only, so the Mac's network never sees the developer server;
                    // NAVI_PREVIEW_PORT lets previews of several worktrees run side by side (scripts/preview.sh).
                    if (int.TryParse(Environment.GetEnvironmentVariable("NAVI_PREVIEW_PORT"), out var p) && p > 0) port = p;
                    var l = new TcpListener(IPAddress.Loopback, port);
#else
                    var l = new TcpListener(IPAddress.Any, port);
#endif
                    l.Start();
                    Diag.Listen = "listening on " + port;
                    Diag.Note("server: " + Diag.Listen);
                    while (true)
                    {
                        var c = l.AcceptTcpClient();
                        if (!slots.Wait(0)) { c.Dispose(); continue; }
                        new Thread(() => { try { Serve(c); } finally { slots.Release(); } }) { IsBackground = true }.Start();
                    }
                }
                catch (Exception e) { Diag.Listen = "failed: " + e.Message; Diag.Note("server " + Diag.Listen); }
            }) { IsBackground = true, Name = "local-server" }.Start();
        }

        /// <summary>Runs [fn] on the UI thread and waits for its result (scene export).</summary>
        static string UiCall(Func<string> fn)
        {
            var tcs = new TaskCompletionSource<string>();
            Ui.Post(() => { try { tcs.TrySetResult(fn()); } catch (Exception e) { tcs.TrySetResult("{\"error\":" + Json.Quote(e.Message) + "}"); } });
            return tcs.Task.Wait(3000) ? tcs.Task.Result : "{\"error\":\"ui busy (paused?)\"}";
        }

        static void Serve(TcpClient c)
        {
            using (c)
            using (var s = c.GetStream())
            {
                try
                {
                    s.ReadTimeout = 5000;
                    var req = Read(s, DateTime.UtcNow.AddSeconds(5));
                    if (req == null) return;
                    var remote = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
                    switch (DevAccess.Check(devHash, Trusted(remote), req.Value.host, req.Value.origin, req.Value.token))
                    {
                        case DevAccess.Verdict.Forbidden: Reply(s, 403, "{\"error\":\"forbidden\"}"); return;
                        case DevAccess.Verdict.Unauthorized:
                            Reply(s, 401, "{\"error\":\"developer token missing or wrong (header " + DevAccess.Header + ")\"}");
                            return;
                    }
                    var (method, path, body) = (req.Value.method, req.Value.path, req.Value.body);
                    if (method == "GET" && path.StartsWith("/file?p=")) { ServeImage(s, Uri.UnescapeDataString(path.Substring(8))); return; }
                    if (method == "GET" && path == "/scene") { Reply(s, 200, Scene != null ? UiCall(Scene) : "{}"); return; }
                    if (method == "GET" && (path == "/diag" || path == "/")) { Reply(s, 200, DiagWithService()); return; }
                    if (method == "GET" && path == "/perf") { Reply(s, 200, DevTools.PerfJson(UiCall)); return; }
                    if (method == "GET" && (path == "/appinfo" || path.StartsWith("/appinfo?")))
                    {
                        var q = Query(path);
                        var id = q.TryGetValue("id", out var v) ? v : "";
                        if (id.Length == 0) { Reply(s, 400, Error("id expected")); return; }
                        var ops = q.TryGetValue("op", out var op) ? op.Split(',').Select(x => x.Trim()) : null;
                        Reply(s, 200, Json.Write(AppProbe.Describe(id, ops)));
                        return;
                    }
                    // SPIKE S3 (docs/research/design-on-nui.md): the design's pieces, the bench and the text metrics.
                    if (method == "GET" && path == "/config")
                    {
                        if (!Services.Ready.Wait(5000)) { Reply(s, 503, "{\"error\":\"services not ready\"}"); return; }
                        Reply(s, 200, Json.Write(PluginRegistry.Config.Snapshot())); // no secrets live in the config
                        return;
                    }
                    if (method == "GET" && (path == "/plugins" || path.StartsWith("/plugin/")))
                    {
                        if (!Services.Ready.Wait(5000)) { Reply(s, 503, "{\"error\":\"services not ready\"}"); return; }
                        if (path == "/plugins") { Reply(s, 200, Json.Write(PluginRegistry.Describe())); return; }
                        var p = PluginRegistry.Get(path.Substring(8));
                        Reply(s, p == null ? 404 : 200, p == null ? Error("unknown plugin") : Json.Write(PluginRegistry.DescribeOne(p, steps: true)));
                        return;
                    }
                    if (method != "POST") { Reply(s, 405, "{\"error\":\"use POST\"}"); return; }
                    if (path.StartsWith("/key/"))
                    {
                        var k = path.Substring(5);
                        int q = k.IndexOf("?hold=", StringComparison.Ordinal);
                        if (q > 0 && int.TryParse(k.Substring(q + 6), out int ms) && ms > 0 && ms <= 5000)
                        {
                            var name = k.Substring(0, q);
                            Ui.Post(() => OnHold?.Invoke(name, ms));
                        }
                        else Ui.Post(() => OnKey?.Invoke(k));
                        Reply(s, 200, "{\"ok\":true}");
                    }
                    else if (path == "/reset") { Diag.Reset(); Reply(s, 200, "{\"ok\":true}"); }
                    else if (path == "/command")
                    {
                        if (!(Json.Parse(body) is Dictionary<string, object> o)) { Reply(s, 400, Error("JSON object expected")); return; }
                        var args = (o.Obj("args") ?? new Dictionary<string, object>())
                            .ToDictionary(kv => kv.Key, kv => Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture));
                        Reply(s, 200, UiCall(() =>
                        {
                            var r = Commands.Run(o.Str("cmd"), args);
                            return Json.Write(new Dictionary<string, object>
                                { ["status"] = r.Status, ["message"] = r.Text, ["data"] = r.Data == null ? null : Json.Parse(r.Data) });
                        }));
                    }
                    else if (path == "/navigate" || path == "/pointer")
                    {
                        var o = body.Trim().Length > 0 ? Json.Parse(body) as Dictionary<string, object> : new Dictionary<string, object>();
                        var fn = path == "/navigate" ? Navigate : Pointer;
                        if (o == null || fn == null) { Reply(s, 400, Error("JSON object expected")); return; }
                        var err = UiCall(() => fn(o) ?? "");
                        Reply(s, err.Length == 0 ? 200 : 400, err.Length == 0 ? "{\"ok\":true}" : Error(err));
                    }
                    else if (path == "/say")
                    {
                        var o = body.Trim().Length > 0 ? Json.Parse(body) as Dictionary<string, object> : null;
                        if (o == null) { Reply(s, 400, Error("JSON object expected")); return; }
                        var args = new Dictionary<string, string> { ["text"] = o.Str("text"), ["seconds"] = o.Int("seconds", 6).ToString(System.Globalization.CultureInfo.InvariantCulture) };
                        var err = UiCall(() => { var r = Commands.Run("say", args); return r.Ok ? "" : r.Text; });
                        Reply(s, err.Length == 0 ? 200 : 400, err.Length == 0 ? "{\"ok\":true}" : Error(err));
                    }
                    else if (path == "/pair-test")
                    {
                        if (!Services.Ready.Wait(5000)) { Reply(s, 503, "{\"error\":\"services not ready\"}"); return; }
                        var o = body.Trim().Length > 0 ? Json.Parse(body) as Dictionary<string, object> : new Dictionary<string, object>();
                        if (o == null) { Reply(s, 400, Error("JSON object expected")); return; }
                        var r = Navi.Core.Api.ApiStore.CreatePair(o.Str("name", "Developer"), remote.ToString());
                        UiCall(() => { Commands.Run("pair", new Dictionary<string, string>()); return ""; });
                        Reply(s, 200, "{\"ok\":true,\"id\":" + Json.Quote(r.Id) + "}");
                    }
                    else if (path == "/music-test")
                    {
                        if (!Services.Ready.Wait(5000)) { Reply(s, 503, "{\"error\":\"services not ready\"}"); return; }
                        var o = body.Trim().Length > 0 ? Json.Parse(body) as Dictionary<string, object> : null;
                        var action = o == null ? null : MusicControls.Of(o.Str("action").Trim().ToLowerInvariant());
                        if (action == null) { Reply(s, 400, Error("action toggle, play, pause, next or previous expected")); return; }
                        var music = Navi.Core.Content.MusicRepo.Service(o.StrOrNull("service"));
                        if (music == null) { Reply(s, 409, Error("no music service active")); return; }
                        try { music.Control(action.Value).Wait(10_000); }
                        catch (Exception e) { Reply(s, 502, Error(PluginRegistry.Scrub(e.GetBaseException().Message))); return; }
                        Reply(s, 200, "{\"ok\":true}");
                    }
                    else if (path == "/api-token")
                    {
                        if (IPAddress.IsLoopback(remote)) { Reply(s, 403, Error("developer host only")); return; }
                        if (!Services.Ready.Wait(5000)) { Reply(s, 503, "{\"error\":\"services not ready\"}"); return; }
                        var name = body.Trim().Length > 0 ? Json.Parse(body).Str("name") : "";
                        var token = Navi.Core.Api.ApiStore.AddClient(name.Length > 0 ? name : "Developer");
                        Diag.Note("api: client token issued over the developer server");
                        Reply(s, 200, "{\"ok\":true,\"token\":" + Json.Quote(token) + "}");
                    }
                    else if (path == "/admin-token")
                    {
                        // The admin token (clients and secrets over the API, docs/api.md → Authentication); only its hash is kept.
                        if (IPAddress.IsLoopback(remote)) { Reply(s, 403, Error("developer host only")); return; }
                        if (!Services.Ready.Wait(5000)) { Reply(s, 503, "{\"error\":\"services not ready\"}"); return; }
                        var token = Navi.Core.Api.ApiStore.IssueAdmin();
                        Diag.Note("api: admin token issued over the developer server");
                        Reply(s, 200, "{\"ok\":true,\"token\":" + Json.Quote(token) + "}");
                    }
                    else if (path == "/appcontrol")
                    {
                        // Starts another app with data (a deep-link test): the developer host only, never loopback (the TV's
                        // other apps), like /api-token.
                        if (IPAddress.IsLoopback(remote)) { Reply(s, 403, Error("developer host only")); return; }
                        if (!(Json.Parse(body) is Dictionary<string, object> o)) { Reply(s, 400, Error("JSON object expected")); return; }
                        var err = UiCall(() => AppProbe.Launch(o) ?? "");
                        Reply(s, err.Length == 0 ? 200 : 400, err.Length == 0 ? "{\"ok\":true}" : Error(err));
                    }
                    else if (path == "/probe") { Diag.Probe(); Reply(s, 200, Diag.Json()); }
                    else if (path == "/config")
                    {
                        // This TV's own settings (sources[], home, sound …), deep-merged; plugins go through /plugin/<id>.
                        if (!Services.Ready.Wait(5000)) { Reply(s, 503, "{\"error\":\"services not ready\"}"); return; }
                        if (!(Json.Parse(body) is Dictionary<string, object> o)) { Reply(s, 400, Error("JSON object expected")); return; }
                        if (o.ContainsKey("plugins")) { Reply(s, 400, Error("use /plugin/<id>")); return; }
                        PluginRegistry.Config.Patch(o); // the app follows at once (its config listener)
                        Diag.Note("config patched: " + string.Join(", ", o.Keys));
                        Reply(s, 200, Json.Write(PluginRegistry.Config.Snapshot()));
                    }
                    else if (path.StartsWith("/plugin/")) Plugin(s, path.Substring(8), body);
                    else if (path == "/play-test")
                    {
                        // Developer check of the video player: {"url","ms","title"} a public test stream (no library, no
                        // reports), or {"itemId","startMs"} an item of the media library as the pages and the API play it
                        // (startMs: none = at the saved position asking, -2 = there without asking, else there).
                        var o = Json.Parse(body);
                        var item = o.Str("itemId");
                        if (item.Length > 0)
                        {
                            long start = o.Long("startMs", Playback.PlayerScreen.Ask);
                            Ui.Post(() => { var err = Playback.PlayerScreen.Play(item, start); if (err != null) Diag.Note("play-test: " + err); });
                            Reply(s, 200, "{\"ok\":true}");
                            return;
                        }
                        var url = o.Str("url");
                        if (!url.StartsWith("http")) { Reply(s, 400, Error("http(s) url or itemId expected")); return; }
                        Ui.Post(() => Playback.PlayerScreen.PlayUrl(url, o.Long("ms"), o.Str("title", "Test")));
                        Reply(s, 200, "{\"ok\":true}");
                    }
                    else if (path == "/image-test")
                    {
                        var o = Json.Parse(body);
                        try
                        {
                            var res = ImageCache.Test(o.Str("url"), o.Int("w", 200), o.Int("h", 200));
                            Reply(s, 200, "{\"ok\":true,\"result\":" + Json.Quote(res) + "}");
                        }
                        catch (Exception e) { Reply(s, 200, Error(ImageCache.Why(e))); }
                    }
                    else Reply(s, 404, "{\"error\":\"not found\"}");
                }
                catch (Exception e) { Diag.Log("serve: " + e.Message); }
            }
        }

        /// <summary>/diag with the background service's diagnostics and the ui.json it reads.</summary>
        static string DiagWithService()
        {
            var dir = Tizen.Applications.Application.Current.DirectoryInfo.Data;
            string Part(string file)
            {
                var t = FileSync.Read(Path.Combine(dir, file));
                try { if (t != null) Json.Parse(t); } catch { t = null; }
                return t ?? "null";
            }
            var d = Diag.Json();
            return d.Substring(0, d.Length - 1) + ",\"service\":" + Part(Navi.Core.Api.UiProtocol.ServiceStateFile) +
                ",\"ui\":" + Part(Navi.Core.Api.UiProtocol.UiStateFile) + ",\"previousRun\":" + (RunLog.Previous ?? "null") + "}";
        }

        /// <summary>The query of [path] (after "?") as key → value, percent-decoded ("+" is a space); the last of a repeated key.</summary>
        static Dictionary<string, string> Query(string path)
        {
            var d = new Dictionary<string, string>();
            int i = path.IndexOf('?');
            if (i < 0) return d;
            string Dec(string x) => Uri.UnescapeDataString(x.Replace('+', ' '));
            foreach (var part in path.Substring(i + 1).Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                d[Dec(eq < 0 ? part : part.Substring(0, eq))] = eq < 0 ? "" : Dec(part.Substring(eq + 1));
            }
            return d;
        }

        static string Error(string message) => "{\"ok\":false,\"error\":" + Json.Quote(PluginRegistry.Scrub(message)) + "}";

        /// <summary>POST /plugin/&lt;id&gt; (configure) and /plugin/&lt;id&gt;/check (read-only check). Secrets are never echoed.</summary>
        static void Plugin(Stream s, string rest, string body)
        {
            if (!Services.Ready.Wait(5000)) { Reply(s, 503, "{\"error\":\"services not ready\"}"); return; }
            bool check = rest.EndsWith("/check");
            var id = check ? rest.Substring(0, rest.Length - 6) : rest;
            var p = PluginRegistry.Get(id);
            if (p == null) { Reply(s, 404, Error("unknown plugin '" + id + "'")); return; }
            if (check)
            {
                var t = p.Check();
                try
                {
                    if (!t.Wait(20_000)) { Reply(s, 504, Error("check timed out")); return; }
                    Reply(s, 200, "{\"ok\":true,\"check\":" + Json.Quote(PluginRegistry.Scrub(t.Result)) + "}");
                }
                catch (Exception e) { Reply(s, 200, Error(e.GetBaseException().Message)); }
                return;
            }
            var o = body.Trim().Length > 0 ? Json.Parse(body) as Dictionary<string, object> : new Dictionary<string, object>();
            if (o == null) { Reply(s, 400, Error("JSON object expected")); return; }
            var err = PluginRegistry.Configure(id, o.Obj("config"), o.Obj("secrets"));
            if (err != null) { Reply(s, 400, Error(err)); return; }
            string input = null;
            var inp = o.Obj("input");
            if (inp != null)
            {
                var t = PluginRegistry.ApplyInput(p, inp.Str("key"), inp.Str("value"));
                input = t.Wait(30_000) ? t.Result : "input timed out";
            }
            Diag.Note("plugin " + id + " configured (" + string.Join(",", (o.Obj("config") ?? new Dictionary<string, object>()).Keys) +
                (o.Obj("secrets") != null ? "; secrets " + string.Join(",", o.Obj("secrets").Keys) : "") + ")");
            var reply = new Dictionary<string, object> { ["ok"] = input == null, ["plugin"] = PluginRegistry.DescribeOne(p, steps: false) };
            if (input != null) reply["input"] = PluginRegistry.Scrub(input);
            Reply(s, 200, Json.Write(reply));
        }

        /// <summary>The developer host (from the TV's own info API, cached a minute) or the TV itself (the token is checked too).</summary>
        static bool Trusted(IPAddress remote)
        {
            if (IPAddress.IsLoopback(remote)) return true;
            if (Environment.TickCount - devIpAt > 60_000 || devIp.Length == 0) { devIp = DeveloperIp(); devIpAt = Environment.TickCount; }
            return devIp.Length > 0 && remote.ToString() == devIp;
        }

        static void Reply(Stream s, int status, string json)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\n" +
                $"Content-Type: application/json; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
            s.Write(head, 0, head.Length);
            s.Write(bytes, 0, bytes.Length);
        }

        /// <summary>
        /// Pictures for tools/shot.py (they only exist on the TV): the app's cache folder (downloaded pictures, shapes, baked
        /// glows) but the QR code (it carries the phone page's PIN), its own weather pictures, other apps' icons the Watch page
        /// collected; at most 2 MB.
        /// </summary>
        static void ServeImage(Stream s, string file)
        {
            byte[] data = null;
            try
            {
                var full = Path.GetFullPath(file);
                if (Files.May(full) && new FileInfo(full).Length < 2_000_000) data = File.ReadAllBytes(full);
            }
            catch { }
            if (data == null) { Reply(s, 404, "{\"error\":\"not found\"}"); return; }
            var ext = Path.GetExtension(file).ToLowerInvariant();
            var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: image/{(ext == ".png" ? "png" : "jpeg")}\r\n" +
                $"Content-Length: {data.Length}\r\nConnection: close\r\n\r\n");
            s.Write(head, 0, head.Length);
            s.Write(data, 0, data.Length);
        }

        struct Req { public string method, path, host, origin, token, body; }

        static Req? Read(Stream s, DateTime deadline)
        {
            var buf = new byte[4096];
            var head = new MemoryStream();
            int end = -1;
            while (end < 0)
            {
                if (DateTime.UtcNow > deadline || head.Length > 8192) return null;
                int n = s.Read(buf, 0, buf.Length);
                if (n <= 0) return null;
                head.Write(buf, 0, n);
                end = IndexOf(head.GetBuffer(), (int)head.Length);
            }
            var all = head.ToArray();
            var lines = Encoding.ASCII.GetString(all, 0, end).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length < 2) return null;
            int length = 0;
            string host = "", origin = null, token = null;
            foreach (var line in lines)
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(line.Substring(15).Trim(), out length);
                if (line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) host = line.Substring(5).Trim();
                if (line.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase)) origin = line.Substring(7).Trim();
                if (line.StartsWith(DevAccess.Header + ":", StringComparison.OrdinalIgnoreCase)) token = line.Substring(DevAccess.Header.Length + 1).Trim();
            }
            if (length > 16384) return null;
            var body = new MemoryStream();
            body.Write(all, end + 4, all.Length - end - 4);
            while (body.Length < length)
            {
                if (DateTime.UtcNow > deadline) return null;
                int n = s.Read(buf, 0, Math.Min(buf.Length, length - (int)body.Length));
                if (n <= 0) break;
                body.Write(buf, 0, n);
            }
            return new Req { method = first[0], path = first[1], host = host, origin = origin, token = token, body = Encoding.UTF8.GetString(body.ToArray()) };
        }

        static int IndexOf(byte[] b, int len)
        {
            for (int i = 0; i + 3 < len; i++)
                if (b[i] == '\r' && b[i + 1] == '\n' && b[i + 2] == '\r' && b[i + 3] == '\n') return i;
            return -1;
        }

        static string DeveloperIp()
        {
            try
            {
                using (var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(3) })
                {
                    return Navi.Core.Net.TvDeviceApi.DeveloperIp(h.GetStringAsync(Navi.Core.Net.TvDeviceApi.Url).Result);
                }
            }
            catch { return ""; }
        }
    }

    /// <summary>
    /// What /file may serve (perf review 2026-11-28: a set of every picture ever shown grew for weeks): the app's cache
    /// folder and its own weather pictures by their folder, never the QR code; other files (other apps' icons) as they
    /// are named here, at most <see cref="Max"/> (the oldest names go first).
    /// </summary>
    sealed class FileList
    {
        public const int Max = 1024;
        readonly ConcurrentQueue<string> order = new ConcurrentQueue<string>();
        readonly ConcurrentDictionary<string, bool> named = new ConcurrentDictionary<string, bool>();
        string[] folders;

        /// <summary>[path] (a full path) may be served; paths in the served folders need no entry.</summary>
        public bool this[string path]
        {
            set
            {
                if (!value || InFolder(path) || !named.TryAdd(path, true)) return;
                order.Enqueue(path);
                while (named.Count > Max && order.TryDequeue(out var old)) named.TryRemove(old, out _);
            }
        }

        public int Count => named.Count;

        public bool May(string full) =>
            !Path.GetFileName(full).StartsWith("qr_", StringComparison.Ordinal) && (InFolder(full) || named.ContainsKey(full));

        bool InFolder(string full)
        {
            if (folders == null)
            {
                try
                {
                    var d = Tizen.Applications.Application.Current.DirectoryInfo;
                    folders = new[] { d.Cache, Path.Combine(d.Data, Navi.Core.Data.WeatherArt.Folder) }
                        .Select(f => Path.GetFullPath(f).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).ToArray();
                }
                catch { return false; }
            }
            foreach (var f in folders) if (full.StartsWith(f, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
