using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Net;
using Tizen.Applications;
using Tizen.Applications.Messages;

namespace NaviService
{
    /// <summary>
    /// The service's work: loads Navi.Core's plugins (the same config.json and secrets.json as the UI app, kept
    /// coherent between the two processes), creates the TLS certificate once and serves the API on its own threads.
    /// What needs the screen goes to the UI app: AppControl brings it to the front (open a page, Start, playback, a fairy
    /// message with "front", the pairing dialog); MessagePort reaches it without raising it (a message while Navi is in
    /// front, "step aside" after a source switch) and carries the requests that wait for the UI's answer (keys, the
    /// player, playback while Navi is in front: <see cref="UiRequests"/>), answered on the service's own port.
    /// Diagnostics go to dlog (tag NaviService) and data/service.json (the UI app's developer /diag shows them).
    ///
    /// The API's data comes through Navi.Core's repositories (Content/, as on Android): their main thread here is
    /// <see cref="Bg"/>'s own serial dispatcher ("navi-main", never set to Tizen's loop), so the blocking variants the
    /// API's connection threads await post there and wait; nothing runs on it but the repositories' short main-thread
    /// steps. The service opens no watches (no pushes are kept open).
    /// </summary>
    static class Service
    {
        const string Tag = "NaviService";
        static readonly object sync = new object();
        static bool started;
        static ApiServer server;
        static MessagePort port;
        /// <summary>The requests that wait for the UI's answer (sent to its port "navi.ui", answered on ours).</summary>
        static readonly UiRequests requests = new UiRequests(SendToUi);
        static string tls = "";
        static readonly List<string> notes = new List<string>();
        static readonly long startedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        static Timer diagTimer;
        static string lastDiag = "", settingsText;
        static volatile TextBundle texts;

        static string DataDir => Application.Current.DirectoryInfo.Data;
        static string ResDir => Application.Current.DirectoryInfo.Resource;

        public static void Note(string s)
        {
            s = PluginRegistry.Scrub(s);
            lock (notes) { notes.Add(DateTime.Now.ToString("HH:mm:ss") + " " + s); if (notes.Count > 60) notes.RemoveAt(0); }
            try { Tizen.Log.Info(Tag, s); } catch { }
        }

        /// <summary>Once per process, on the main thread (the MessagePort belongs to it); the rest runs on a worker.</summary>
        public static void Start()
        {
            lock (sync)
            {
                if (started) return;
                started = true;
            }
            try
            {
                // Our own port: MessagePort.Send needs a listening local port, and the UI answers requests on it.
                port = new MessagePort(UiProtocol.ServicePort, true);
                port.MessageReceived += (s, e) =>
                {
                    // An item a reply leaves out (no message, no data) is null, also where the bundle throws for it.
                    string Item(string k)
                    {
                        try { return e.Message.TryGetItem(k, out string v) ? v : null; }
                        catch { return null; }
                    }
                    try { requests.Received(Item); }
                    catch (Exception x) { Note("messageport reply: " + x.Message); }
                };
                port.Listen();
            }
            catch (Exception e) { Note("messageport: " + e.Message); port = null; }
            new Thread(Run) { IsBackground = true, Name = "service-start" }.Start();
        }

        /// <summary>
        /// The UI app ends itself to start again (a design switch: tokens, backgrounds and pages are built once per process;
        /// a Tizen UI app cannot relaunch itself, Android's SettingsHost.restart): once it is gone — at most
        /// <see cref="RelaunchWaitMs"/> —, it is launched. A worker; nothing else waits for it.
        /// </summary>
        public static void RelaunchUi()
        {
            Note("relaunch: waiting for the UI to end");
            Task.Run(async () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < RelaunchWaitMs)
                {
                    bool running;
                    try { running = ApplicationManager.IsRunning(TvApps.NaviId); } catch { running = false; }
                    if (!running) break;
                    await Task.Delay(100).ConfigureAwait(false);
                }
                // The platform lets go of the ended process (its window, its ports) a moment after it is gone.
                await Task.Delay(300).ConfigureAwait(false);
                try
                {
                    AppControl.SendLaunchRequest(new AppControl { ApplicationId = TvApps.NaviId, Operation = AppControlOperations.Default });
                    Note($"relaunch: launched after {sw.ElapsedMilliseconds} ms");
                }
                catch (Exception e) { Note("relaunch: " + e.Message); }
            });
        }

        const long RelaunchWaitMs = 10_000;

        public static void Stop()
        {
            try { server?.Stop(); } catch { }
            // The phone page's saves (wake devices, favourites, the music's name) go through debounced setters: written
            // before standby ends the process, as the UI app does at its end.
            try { PluginRegistry.Config?.Flush(); } catch (Exception e) { Note("config flush: " + e.Message); }
            WriteDiag();
        }

        static void Run()
        {
            try
            {
                LoadTexts();
                Navi.Core.Content.DemoProvider.Install();
                PluginRegistry.Init(new PluginHost());
                // The language chosen on the TV (config ui.language) applies without a restart: the config's own change
                // listener (it re-reads the other process's saves), not a file read every 5 s.
                PluginRegistry.Config.OnChange(typeof(Service), CheckLanguage);
                Note("plugins: " + string.Join(", ", PluginRegistry.All.Select(p => p.Id + (p.Status().Ready ? "+" : "-"))));
                System.Security.Cryptography.X509Certificates.X509Certificate2 cert = null;
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    cert = ApiTls.LoadOrCreate(DataDir, SelfSigned.Create, Note);
                    tls = ApiStore.Fingerprint(Path.Combine(DataDir, ApiTls.CertFile));
                    Note($"tls ready in {sw.ElapsedMilliseconds} ms ({cert.PublicKey.Oid.FriendlyName})");
                }
                catch (Exception e) { tls = ""; Note("tls failed: " + e.GetType().Name + " " + e.Message); }
                if (cert == null) { Note("api not started: no TLS certificate (plain HTTP is never used for tokens)"); return; }
                var router = new ApiRouter(new TvHost(), texts?.Language ?? "en", () => tls);
                // The phone page names this TV on top (several TVs at home): its name from its own device API, asked once.
                router.Setup.DeviceName = () => tvName;
                Task.Run(async () =>
                {
                    try
                    {
                        var r = Http.RequireOk(await Http.Get(TvDeviceApi.Url, null, 3000).ConfigureAwait(false), "TV device API");
                        tvName = TvName(TvDeviceApi.Device(r.Text()).Str("name"));
                    }
                    catch (Exception e) { Note("tv name: " + e.Message); }
                });
                // Uploads (the phone page's own music file) on the data folder's file system: storing one is a rename.
                server = new ApiServer(PluginRegistry.Config.ApiPort, cert, router.Handle, Note,
                    uploadDir: Path.Combine(DataDir, "uploads"), uploadRefusal: router.UploadRefusal);
                server.Start();
                Note("api: " + server.Status + ", " + ApiStore.BaseUrl());
            }
            catch (Exception e) { Note("start failed: " + e.GetType().Name + " " + e.Message); }
            finally
            {
                WriteDiag();
                diagTimer = new Timer(_ => WriteDiag(), null, 5000, 5000);
            }
        }

        /// <summary>This TV's name as its device API gives it, for the phone page; null until known.</summary>
        static volatile string tvName;

        /// <summary>The device API's name without Samsung's "[TV] " prefix ("[TV] Samsung Q60 Series" → "Samsung Q60 Series").</summary>
        internal static string TvName(string raw)
        {
            var n = (raw ?? "").Trim();
            if (n.StartsWith("[TV]", StringComparison.Ordinal)) n = n.Substring(4).Trim();
            return n.Length == 0 ? null : n;
        }

        // ---- texts (the UI language for status lines and the phone page) -----------------------------------------------

        static void LoadTexts()
        {
            string locale = null;
            try { locale = Tizen.System.SystemSettings.LocaleLanguage; } catch (Exception e) { Note("locale: " + e.Message); }
            settingsText = PluginRegistry.Config?.Language ?? Config.PeekLanguage(DataDir);
            texts = TextBundle.Load(Path.Combine(ResDir, "i18n"), DataDir, locale, Note);
            Strings.Translate = (k, a) => texts.T(k, a);
            Note("i18n: " + texts.Language);
        }

        /// <summary>The language chosen on the TV (config ui.language) applies to the service without a restart (a config change).</summary>
        static void CheckLanguage()
        {
            try
            {
                var now = PluginRegistry.Config?.Language;
                if (now != null && now != settingsText) LoadTexts();
            }
            catch (Exception e) { Note("i18n: " + e.Message); }
        }

        static void WriteDiag()
        {
            try
            {
                string[] n;
                lock (notes) n = notes.ToArray();
                var cfg = PluginRegistry.Config;
                var text = Json.Write(new Dictionary<string, object>
                {
                    ["service"] = "navi", ["version"] = NaviVersion.Value, ["started"] = startedAt, ["api"] = server?.Status ?? "not started",
                    ["port"] = server?.Port ?? 0, ["rest"] = cfg?.ApiRest ?? true, ["mcp"] = cfg?.ApiMcp ?? true, ["tlsSha256"] = tls,
                    ["language"] = texts?.Language ?? "", ["uiWaiting"] = requests.Waiting, ["notes"] = n.ToList(),
                });
                if (text == lastDiag) return;
                lastDiag = text;
                FileSync.Write(Path.Combine(DataDir, UiProtocol.ServiceStateFile), text);
            }
            catch { }
        }

        // ---- what the plugins get ----------------------------------------------------------------------------------------

        sealed class PluginHost : IAppHost
        {
            public string DataDir => Service.DataDir;
            public void Log(string text) => Note(text);
            public void LaunchApp(string appId) => TvHost.LaunchApp(appId);
            public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra)
            {
                Navi.AppRunner.Launch(appId, operation, extra);
                Note("launch " + appId + " " + operation + (extra != null && extra.Count > 0 ? " (" + string.Join(",", extra.Keys) + ")" : ""));
            }
            public AppRun AppState(string appId) => Navi.AppRunner.State(appId);
            public void ReturnToNavi() => TvHost.Raise(null, null);
            public string BaseUrl => ApiStore.BaseUrl();
            public string PhoneSetupUrl(string pluginId) => ApiStore.SetupUrl(pluginId);
        }

        // ---- what the API gets ----------------------------------------------------------------------------------------

        sealed class TvHost : IApiHost
        {
            public string Version => NaviVersion.Value;
            public string DataDir => Service.DataDir;
            public void Log(string text) => Note(text);

            IReadOnlyList<AppInfo> apps;
            DateTime appsAt;

            public async Task<IReadOnlyList<AppInfo>> Apps()
            {
                if (apps != null && DateTime.UtcNow - appsAt < TimeSpan.FromMinutes(1)) return apps;
                var all = await ApplicationManager.GetInstalledApplicationsAsync().ConfigureAwait(false);
                var list = new List<AppInfo>();
                foreach (var a in all)
                {
                    try
                    {
                        if (!a.IsNoDisplay && !string.IsNullOrEmpty(a.Label) && TvApps.IsUserApp(a.ApplicationId, a.Label))
                            list.Add(new AppInfo { Id = a.ApplicationId, Label = TvApps.CleanLabel(a.Label) });
                    }
                    finally { a.Dispose(); }
                }
                apps = list.OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase).ToList();
                appsAt = DateTime.UtcNow;
                return apps;
            }

            public void Launch(string appId) => LaunchApp(appId);

            public static void LaunchApp(string appId)
            {
                try { AppControl.SendLaunchRequest(new AppControl { ApplicationId = appId, Operation = AppControlOperations.Default }); }
                catch (Exception e) { throw new ActionError(appId + " could not be started: " + e.Message, 502); }
                Note("launch " + appId);
            }

            /// <summary>The UI app to the front (it starts when it does not run) with a command.</summary>
            public static void Raise(string command, IDictionary<string, string> args)
            {
                var ac = new AppControl { ApplicationId = TvApps.NaviId, Operation = AppControlOperations.Default };
                if (!string.IsNullOrEmpty(command))
                {
                    ac.ExtraData.Add(UiProtocol.Command, command);
                    if (args != null)
                        foreach (var kv in args)
                            if (!string.IsNullOrEmpty(kv.Value)) ac.ExtraData.Add(UiProtocol.ArgPrefix + kv.Key, kv.Value);
                }
                try { AppControl.SendLaunchRequest(ac); }
                catch (Exception e) { throw new ActionError("Navi could not be opened on the TV: " + e.Message, 502); }
                Note("ui " + (command ?? "front"));
            }

            public void Ui(string command, IDictionary<string, string> args) => Raise(command, args);

            public bool Notify(string command, IDictionary<string, string> args)
            {
                bool sent = SendToUi(UiProtocol.RequestItems(command, args));
                if (sent) Note("notify " + command);
                return sent;
            }

            public Task<UiReply> Ask(string command, IDictionary<string, string> args, int timeoutMs) => requests.Ask(command, args, timeoutMs);

            /// <summary>Running and in front from the app manager; the page from the UI app's ui.json.</summary>
            public UiState UiState()
            {
                var s = new UiState();
                Dictionary<string, object> ui = null;
                try { ui = Json.Parse(FileSync.Read(Path.Combine(DataDir, UiProtocol.UiStateFile)) ?? "{}") as Dictionary<string, object>; } catch { }
                try { s.Running = ApplicationManager.IsRunning(TvApps.NaviId); }
                catch { s.Running = ui.Bool("running"); }
                if (s.Running)
                {
                    try { using (var ctx = new ApplicationRunningContext(TvApps.NaviId)) s.Visible = ctx.State == ApplicationRunningContext.AppState.Foreground; }
                    catch { s.Visible = ui.Bool("visible"); }
                    s.Screen = ui.Str("screen");
                    s.Focused = ui.Str("focused");
                    var player = ui.Obj("player");
                    s.Player = player != null && player.Bool("active") ? player : null;
                    s.Setup = Navi.Core.Api.Setup.TvStep.From(ui.Obj("setup"));
                }
                return s;
            }
        }

        /// <summary>
        /// Hands [items] (a command, maybe a request id) to the UI app's port "navi.ui" without raising it; false when the
        /// UI does not run or does not listen. Our own port is the sender (the UI answers requests on it).
        /// </summary>
        static bool SendToUi(IDictionary<string, string> items)
        {
            var p = port;
            if (p == null) return false;
            items.TryGetValue(UiProtocol.Command, out var command);
            try
            {
                using (var remote = new RemotePort(TvApps.NaviId, UiProtocol.UiPort, true))
                    if (!remote.IsRunning()) return false;
                using (var b = new Bundle())
                {
                    foreach (var kv in items) b.AddItem(kv.Key, kv.Value);
                    p.Send(b, TvApps.NaviId, UiProtocol.UiPort, true);
                }
                return true;
            }
            catch (Exception e) { Note("ui " + command + ": " + e.Message); return false; }
        }
    }
}
