using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Plugins.HomeAssistant;
using Navi.Core.Plugins.Jellyfin;
using Navi.Core.Plugins.Nintendo;
using Navi.Core.Plugins.Psn;
using Navi.Core.Plugins.SamsungTv;
using Navi.Core.Plugins.Seerr;
using Navi.Core.Plugins.Spotify;
using Navi.Core.Plugins.SwisscomTv;
using static Navi.Core.Strings;

namespace Navi.Core
{
    /// <summary>What a process offers the plugins (the UI app, the background service, the checks on the Mac).</summary>
    public interface IAppHost
    {
        /// <summary>The app's private data folder (config.json, secrets.json).</summary>
        string DataDir { get; }
        void Log(string text);
        /// <summary>Starts another app on the TV (it comes to the front).</summary>
        void LaunchApp(string appId);
        /// <summary>Starts [appId] with [operation] and [extra] data (<see cref="IDeviceAccess.LaunchApp"/>).</summary>
        void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra);
        /// <summary>See <see cref="IDeviceAccess.AppState"/>.</summary>
        AppRun AppState(string appId);
        void ReturnToNavi();
        /// <summary>Where browser redirects reach Navi (see <see cref="IPhoneLink.BaseUrl"/>).</summary>
        string BaseUrl { get; }
        string PhoneSetupUrl(string pluginId);
    }

    /// <summary>
    /// The demo stand-ins (config ui.demo; Android's DemoLibrary, DemoHome, DemoLiveTv, DemoMusic and DemoSources). P06
    /// sets <see cref="PluginRegistry.Demo"/> from its own file; until then nothing stands in.
    /// </summary>
    public interface IDemoProvider
    {
        IMediaLibrary Library { get; }
        IHomeControl Home { get; }
        ILiveTv LiveTv { get; }
        IMusicService Music { get; }
        /// <summary>The demo consoles' inputs: a stand-in that switches like a TV; its id is their source refs' plugin part.</summary>
        ISourceControl Sources { get; }
    }

    /// <summary>
    /// The only place that knows concrete plugins (the port of Android's PluginRegistry). Everything else (pages, API,
    /// local server) works through the capability interfaces of Core/.
    ///
    /// Who serves a capability, as on Android: the plugin of that capability (Android's own choices <c>watch.library</c>,
    /// <c>watch.liveTv</c> and <c>tv.plugin</c> pick among several); its status tells what is missing while it is not set
    /// up. Tizen is standalone (owner 2026-11-27): no Navi box serves anything. Config <c>ui.demo</c>: the demo stand-ins
    /// (<see cref="Demo"/>) for every area whose plugin is not ready. Pages ask every time, so a change works without a
    /// restart.
    /// </summary>
    public static class PluginRegistry
    {
        /// <summary>Android's order (Einstellungen → Dienste lists them so).</summary>
        static IPlugin[] Create() => new IPlugin[]
        {
            new JellyfinPlugin(),
            new HomeAssistantPlugin(),
            new SamsungTvPlugin(),
            new SpotifyPlugin(),
            new PsnPlugin(),
            new NintendoPlugin(),
            // Live TV in Swisscom's app on the TV (Wingo TV or blue TV), Android's plugin of the same id.
            new SwisscomTvPlugin(),
            // Requests of missing films and series (H2), Android's plugin of the same id.
            new SeerrPlugin(),
        };

        static volatile IReadOnlyList<IPlugin> plugins = new IPlugin[0];
        /// <summary>Every known plugin, also the disabled ones (their protected keys count too: they may be enabled again).</summary>
        static readonly Lazy<IPlugin[]> catalog = new Lazy<IPlugin[]>(Create);
        static Secrets secrets;
        static IAppHost app;
        static readonly TvRouting local = new TvRouting();

        public static Config Config { get; private set; }
        public static bool Ready => Config != null;

        /// <summary>The demo stand-ins (P06 sets it); null = none.</summary>
        public static IDemoProvider Demo { get; set; }

        /// <summary>
        /// The secret store (for the API's shared state: paired clients, pairing requests, the setup PIN). Never hand a
        /// value out through an endpoint.
        /// </summary>
        public static Secrets SecretStore => secrets;

        /// <summary>Loads config and secrets (without the Navi box's), initialises the enabled plugins. Once, off the UI thread.</summary>
        public static void Init(IAppHost host)
        {
            if (Config != null) return;
            app = host;
            secrets = Secrets.Load(host.DataDir, host.Log);
            var cfg = Config.Load(host.DataDir, host.Log);
            ForgetBox();
            var ph = new AppPluginHost(cfg, secrets, host);
            var list = catalog.Value.Where(p => cfg.PluginEnabled(p.Id)).ToList();
            foreach (var p in list)
            {
                try { p.Init(ph); }
                catch (Exception e) { host.Log("plugin " + p.Id + ": init failed: " + e.Message); }
            }
            plugins = list;
            Config = cfg;
            // The UI app and the background service share both files: pick up the other one's changes.
            cfg.WatchDisk();
            secrets.WatchDisk();
            host.Log("plugins: " + string.Join(", ", list.Select(p => p.Id + (p.Status().Ready ? "+" : "-"))));
        }

        /// <summary>
        /// The UI app behind another app: no looks at config.json and secrets.json (nothing runs then); the service never
        /// pauses. <see cref="ResumeWatch"/> looks at once (on the watch's timer thread).
        /// </summary>
        public static void PauseWatch()
        {
            Config?.PauseWatch();
            secrets?.PauseWatch();
        }

        public static void ResumeWatch()
        {
            Config?.ResumeWatch();
            secrets?.ResumeWatch();
        }

        /// <summary>
        /// Tizen is standalone (owner 2026-11-27): the Navi box's client token and the first provisioning format
        /// (box.json) of a TV that the box served go; its config keys go with the config's own cleanup (Config.Migration).
        /// </summary>
        static void ForgetBox()
        {
            if (secrets.IsSet("navibox.token")) { secrets.Set("navibox.token", null); app.Log("secrets: the Navi box's token removed"); }
            var f = Path.Combine(app.DataDir, "box.json");
            try { if (File.Exists(f)) { File.Delete(f); app.Log("box.json removed"); } }
            catch (Exception e) { app.Log("box.json: " + e.Message); }
        }

        public static IReadOnlyList<IPlugin> All => plugins;

        /// <summary>The process's data folder (config.json, secrets.json, own pictures); null before <see cref="Init"/>.</summary>
        public static string DataDir => app?.DataDir;

        /// <summary>A diagnostics line of the process (secrets scrubbed).</summary>
        internal static void Log(string text) => app?.Log(Scrub(text));

        public static IPlugin Get(string id) => plugins.FirstOrDefault(p => p.Id == id);

        static string WatchLibrary => Config?.WatchLibrary ?? "";
        static string WatchLiveTv => Config?.WatchLiveTv ?? "";

        /// <summary>
        /// Config <c>ui.demo</c> (preview and review, developer/API only): made-up content stands in for every area whose
        /// real plugin is not ready (<see cref="Demo"/>), so pages show full content without logins. This is the one place
        /// that decides it: pages, repositories, Start's cards, the player and the API see only what these return.
        /// </summary>
        static bool DemoOn => Config?.Demo == true && Demo != null;

        static T OrDemo<T>(T real, T standIn) where T : class, IPlugin =>
            DemoOn && standIn != null && real?.Status().Ready != true ? standIn : real;

        // ---- the choice per capability (Android's) --------------------------------------------------------------------

        /// <summary>The plugin [want] among those of capability T, else the first one.</summary>
        static T First<T>(string want = "") where T : class, IPlugin
        {
            var all = plugins.OfType<T>().ToList();
            return all.FirstOrDefault(x => x.Id == want) ?? all.FirstOrDefault();
        }

        /// <summary>The media library shown on "Watch" (config <c>watch.library</c>, else the first one; demo).</summary>
        public static IMediaLibrary Media() => OrDemo(First<IMediaLibrary>(WatchLibrary), Demo?.Library);

        /// <summary>The configured media library itself (never the demo's stand-in; Android's realMedia): logins, profiles.</summary>
        public static IMediaLibrary RealMedia() => First<IMediaLibrary>(WatchLibrary);

        /// <summary>The request service's own plugin (Android's realRequests: Seerr, H2; never the demo's): the wizard sets it up.</summary>
        public static IMediaRequests RealRequests() => First<IMediaRequests>();

        /// <summary>The request service (Seerr, H2), or the demo's while none is ready (Android's requests(); <see cref="Content.IDemoRequests"/>).</summary>
        public static IMediaRequests Requests() => OrDemo(First<IMediaRequests>(), (Demo as Content.IDemoRequests)?.Requests);

        public static IHomeControl Home() => OrDemo(First<IHomeControl>(), Demo?.Home);

        /// <summary>
        /// A live TV plugin with channels (config <c>watch.liveTv</c>, else the first one; demo): Swisscom TV's (the Wingo TV
        /// or blue TV app on the TV). Without one that is ready, Tizen's Live-TV is a source of category live
        /// (<see cref="Config.LiveSources"/>).
        /// </summary>
        public static ILiveTv LiveTv() => OrDemo(First<ILiveTv>(WatchLiveTv), Demo?.LiveTv);

        /// <summary>The live TV plugin when it can be used right now.</summary>
        public static ILiveTv LiveTvReady() => LiveTv() is ILiveTv l && l.Status().Ready ? l : null;

        /// <summary>The game accounts (recently played on Spielen).</summary>
        public static IReadOnlyList<IGameService> Games() => plugins.OfType<IGameService>().ToList();

        /// <summary>
        /// The made-up consoles stand in (demo): neither an enabled console's source plugin nor a game account is ready.
        /// Cheap.
        /// </summary>
        public static bool DemoConsoles() => DemoOn &&
            (Config?.Consoles() ?? new List<ExternalSource>()).All(c => Source(c.Source)?.plugin.Status().Ready != true) &&
            Games().All(g => !g.Status().Ready);

        /// <summary>
        /// Every music service, ready or not (demo while none is ready). Which of them the pages show and control is the
        /// music repository's choice.
        /// </summary>
        public static IReadOnlyList<IMusicService> MusicServices()
        {
            var all = plugins.OfType<IMusicService>().ToList();
            return DemoOn && Demo.Music != null && all.All(m => !m.Status().Ready) ? new[] { Demo.Music } : (IReadOnlyList<IMusicService>)all;
        }

        /// <summary>Tizen's one music service of this TV: the first ready one of <see cref="MusicServices"/>, else the first.</summary>
        public static IMusicService Music()
        {
            var all = MusicServices();
            return all.FirstOrDefault(m => m.Status().Ready) ?? all.FirstOrDefault();
        }

        /// <summary>All TV plugins (one per TV make).</summary>
        public static IReadOnlyList<ITvRemote> Tvs() => plugins.OfType<ITvRemote>().ToList();

        /// <summary>The chosen TV (config <c>tv.plugin</c>; "" = the first TV plugin, "none" = none).</summary>
        public static ITvRemote Tv()
        {
            var want = Config?.TvPlugin ?? "";
            if (want == Config.TvNone) return null;
            var all = Tvs();
            return all.FirstOrDefault(t => t.Id == want) ?? all.FirstOrDefault();
        }

        /// <summary>Source plugins in use: the chosen TV plus TV-independent ones.</summary>
        public static IReadOnlyList<ISourceControl> Sources()
        {
            var t = Tv();
            return plugins.OfType<ISourceControl>().Where(s => !(s is ITvRemote) || ReferenceEquals(s, t)).ToList();
        }

        /// <summary>Resolves "&lt;plugin&gt;:&lt;sourceId&gt;" against the plugins in use; null when no such plugin is in use.</summary>
        public static (ISourceControl plugin, string id)? Source(string sref)
        {
            int i = (sref ?? "").IndexOf(':');
            if (i <= 0 || i == sref.Length - 1) return null;
            string pid = sref.Substring(0, i), sid = sref.Substring(i + 1);
            // The demo consoles' inputs: a stand-in that switches like a TV (demo only).
            var demo = Demo?.Sources;
            if (demo != null && pid == demo.Id) return DemoOn ? (demo, sid) : ((ISourceControl, string)?)null;
            var p = Sources().FirstOrDefault(s => s.Id == pid);
            return p == null ? ((ISourceControl, string)?)null : (p, sid);
        }

        /// <summary>Switches the TV to a source by name, id or input (Tizen's routing over the source plugins in use).</summary>
        public static TvRouting Router() => local;

        // ---- setup ------------------------------------------------------------------------------------------------

        static bool IsSecretField(IPlugin p, string key) => p.SecretNames.Contains(key) || p.Fields.Any(f => f.Key == key && f.Secret);

        /// <summary>
        /// A value for [p] from the phone page or an agent (Android's applyInput): values of declared fields are stored
        /// (config or secret), then the plugin may act on it (log in, check). An <see cref="Field.Address"/> is stored only
        /// when it is one, normalized, and a changed address (also a first one) removes the plugin's secrets: a new server
        /// must not receive the token issued by the old one. Returns null when fine, else a message.
        /// </summary>
        public static async Task<string> ApplyInput(IPlugin p, string key, string value)
        {
            var f = p.Fields.FirstOrDefault(x => x.Key == key);
            var v = (value ?? "").Trim();
            if (f != null && f.Address && v.Length > 0)
            {
                v = Api.ApiStore.NormalizeAddress(v);
                if (v == null) return T("setup.error.address");
            }
            if (f != null && v.Length > 0)
            {
                try
                {
                    if (f.Secret) secrets.Set(p.Id + "." + key, v);
                    else
                    {
                        var old = Config.PluginSetting(p.Id, key) as string ?? "";
                        bool moved = (Api.ApiStore.NormalizeAddress(old) ?? old) != v;
                        Config.SetPluginSetting(p.Id, key, v);
                        if (f.Address && moved) DropSecrets(p);
                    }
                }
                catch (IOException e)
                {
                    app?.Log(p.Id + "." + key + " not stored: " + e.Message);
                    return T("common.error_detail", Net.Errors.Text(e));
                }
            }
            try { return await p.PhoneInput(key, v).ConfigureAwait(false); }
            catch (Exception e) { return Scrub(Net.Errors.Text(e)); }
        }

        static void DropSecrets(IPlugin p)
        {
            foreach (var n in p.SecretNames) if (secrets.IsSet(p.Id + "." + n)) secrets.Set(p.Id + "." + n, null);
        }

        /// <summary>A developer setting; a new address (<see cref="Field.Address"/>) drops the tokens the old one issued.</summary>
        static void SetSettingDroppingTokens(IPlugin p, string key, object value)
        {
            var old = Config.PluginSetting(p.Id, key);
            Config.SetPluginSetting(p.Id, key, value);
            if (p.Fields.Any(f => f.Key == key && f.Address) && old is string o && o.Length > 0 && !o.Equals(value as string)) DropSecrets(p);
        }

        /// <summary>Config keys of plugin [id] that API clients may not change (<see cref="IPlugin.ProtectedKeys"/>; disabled plugins too).</summary>
        public static ISet<string> ProtectedKeys(string id) => catalog.Value.FirstOrDefault(p => p.Id == id)?.ProtectedKeys ?? new HashSet<string>();

        /// <summary>
        /// The keys [p]'s setup offers over the API and the phone page (its fields, its phone page's inputs and actions), and
        /// of those the guarded ones (secret fields and inputs, addresses, protected keys): Android's PluginRegistry.setupKeys,
        /// for <see cref="Api.Access.SetupInputRefusal"/>.
        /// </summary>
        public static (HashSet<string> offered, HashSet<string> guarded) SetupKeys(IPlugin p)
        {
            IReadOnlyList<PhoneStep> steps;
            try { steps = p.PhoneSteps(); } catch (Exception e) { Log(p.Id + ": phone steps failed: " + e.Message); steps = new PhoneStep[0]; }
            var offered = new HashSet<string>();
            var guarded = new HashSet<string>(ProtectedKeys(p.Id));
            foreach (var f in p.Fields) { offered.Add(f.Key); if (f.Secret || f.Address) guarded.Add(f.Key); }
            foreach (var s in steps)
            {
                if (s is PhoneStep.Input i) { offered.Add(i.Key); if (i.Secret) guarded.Add(i.Key); }
                else if (s is PhoneStep.Action a) offered.Add(a.Key);
            }
            return (offered, guarded);
        }

        /// <summary>Secret names that may be written: "api", the guests' Wi-Fi password and every "&lt;plugin&gt;.&lt;name&gt;" a plugin declares.</summary>
        public static bool SecretAllowed(string name) =>
            name == "api" || name == GuestWifi.Secret || plugins.Any(p => p.SecretNames.Any(n => p.Id + "." + n == name));

        /// <summary>
        /// Developer configuration (LocalServer POST /plugin/&lt;id&gt;): plain settings and secrets (only names the plugin
        /// declares). Returns an error or null; secrets are never echoed.
        /// </summary>
        public static string Configure(string id, Dictionary<string, object> config, Dictionary<string, object> secretValues)
        {
            var p = Get(id);
            if (p == null) return "unknown plugin '" + id + "' (enabled: " + string.Join(", ", plugins.Select(x => x.Id)) + ")";
            if (secretValues != null)
                foreach (var kv in secretValues)
                    if (!p.SecretNames.Contains(kv.Key)) return "unknown secret '" + kv.Key + "' (" + string.Join(", ", p.SecretNames) + ")";
            if (config != null)
                foreach (var kv in config)
                {
                    if (IsSecretField(p, kv.Key)) return "'" + kv.Key + "' is a secret: send it under \"secrets\"";
                    if (secretValues != null && secretValues.Count > 0) Config.SetPluginSetting(id, kv.Key, kv.Value);
                    else SetSettingDroppingTokens(p, kv.Key, kv.Value);
                }
            if (secretValues != null)
                foreach (var kv in secretValues) secrets.Set(id + "." + kv.Key, kv.Value as string);
            return null;
        }

        public static List<string> Capabilities(IPlugin p)
        {
            var c = new List<string>();
            if (p is IHomeControl) c.Add("home");
            if (p is IMusicService) c.Add("music");
            if (p is IGameService) c.Add("games");
            if (p is ISourceControl) c.Add("sources");
            if (p is IMediaLibrary) c.Add("media");
            if (p is ILiveTv) c.Add("livetv");
            return c;
        }

        /// <summary>Plugins with status, settings (non-secret), which secrets are set and fields.</summary>
        public static Dictionary<string, object> Describe() => new Dictionary<string, object>
        {
            ["plugins"] = plugins.Select(p => (object)DescribeOne(p, steps: false)).ToList(),
        };

        public static Dictionary<string, object> DescribeOne(IPlugin p, bool steps)
        {
            var st = p.Status();
            var o = new Dictionary<string, object>
            {
                ["id"] = p.Id, ["name"] = p.Name, ["description"] = p.Description, ["ready"] = st.Ready, ["status"] = st.Text,
                ["capabilities"] = Capabilities(p),
                ["settings"] = Config.PluginSection(p.Id),
                ["secrets"] = p.SecretNames.ToDictionary(n => n, n => (object)secrets.IsSet(p.Id + "." + n)),
                ["fields"] = p.Fields.Select(f => (object)new Dictionary<string, object>
                    { ["key"] = f.Key, ["label"] = f.Label, ["secret"] = f.Secret, ["hint"] = f.Hint, ["address"] = f.Address }).ToList(),
                ["setupFlow"] = p.HasSetup,
            };
            var expires = (p as IGameService)?.LoginExpires() ?? (p as IMusicService)?.LoginExpires();
            if (expires > 0) o["loginExpires"] = expires.Value;
            if (steps)
            {
                try { o["steps"] = p.PhoneSteps().Select(s => (object)s.ToJson()).ToList(); }
                catch (Exception e) { o["stepsError"] = Scrub(e.Message); }
            }
            return o;
        }

        /// <summary>Replaces every stored secret value in [text] (error messages, log lines) by "***".</summary>
        public static string Scrub(string text)
        {
            if (string.IsNullOrEmpty(text) || secrets == null) return text ?? "";
            foreach (var p in plugins)
                foreach (var n in p.SecretNames)
                {
                    var v = secrets.Get(p.Id + "." + n);
                    if (v.Length >= 6) text = text.Replace(v, "***");
                }
            return text;
        }
    }
}
