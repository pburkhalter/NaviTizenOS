using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Preview;

namespace Tizen.Applications
{
    public static class AppControlOperations
    {
        public const string Default = "http://tizen.org/appcontrol/operation/default";
        public const string Main = "http://tizen.org/appcontrol/operation/main";
        public const string View = "http://tizen.org/appcontrol/operation/view";
        public const string Search = "http://tizen.org/appcontrol/operation/search";
    }

    /// <summary>
    /// A launch request. SendLaunchRequest in the preview: to Navi itself it brings Navi to the front; to Navi's
    /// background service it does nothing (the service is not part of the preview; the API on 8770 stays off); to
    /// another installed app it puts that app in front, so Navi pauses as on the TV (scripts/preview.sh launch brings
    /// Navi back); an unknown id fails like a missing app.
    /// </summary>
    public class AppControl
    {
        readonly ExtraDataCollection extra = new ExtraDataCollection();

        public AppControl() { }
        public AppControl(bool enableAppStartedResultEvent) { }

        public string ApplicationId { get; set; }
        public string Operation { get; set; }
        public string Uri { get; set; }
        public string Mime { get; set; }
        public string Category { get; set; }
        public ExtraDataCollection ExtraData => extra;

        public static void SendLaunchRequest(AppControl launchRequest)
        {
            if (launchRequest == null) throw new ArgumentNullException(nameof(launchRequest));
            var id = launchRequest.ApplicationId ?? "";
            var keys = string.Join(",", launchRequest.ExtraData.GetKeys());
            if (id == Host.AppId)
            {
                Host.Note("launch request to Navi" + (keys.Length > 0 ? " (" + keys + ")" : "") + ": to the front");
                MainLoop.Post(() => Tizen.NUI.NUIApplication.Instance?.Front("launch request to itself"));
                return;
            }
            if (id == Host.AppId + ".service")
            {
                // Its one command the preview plays: start Navi again once it has ended (scripts/preview.sh's loop).
                if (launchRequest.ExtraData.TryGet("navi.cmd", out string cmd) && cmd == "relaunch")
                {
                    Host.RelaunchWanted = true;
                    Host.Note("launch request to the background service: start Navi again once it ends (the preview restarts it)");
                    return;
                }
                Host.NoteOnce("service", "launch request to the background service ignored: it is not part of the preview (no API on 8770)");
                return;
            }
            if (!FakeApps.All.Any(a => a.id == id)) throw new InvalidOperationException("App not found: " + id);
            Host.Note($"launch request: {id} ({launchRequest.Operation}) comes to the front, Navi pauses");
            MainLoop.Post(() => Tizen.NUI.NUIApplication.Instance?.Away("launched " + id));
        }

        /// <summary>
        /// With a reply: as above, then (a known app) AppStarted on the main loop, as the TV answers a request made with
        /// enableAppStartedResultEvent; an unknown id throws like a missing app.
        /// </summary>
        public static void SendLaunchRequest(AppControl launchRequest, AppControlReplyCallback replyAfterLaunching)
        {
            SendLaunchRequest(launchRequest);
            if (launchRequest.ApplicationId == Host.AppId || replyAfterLaunching == null) return;
            Host.Note($"launch request: {launchRequest.ApplicationId} extra " + string.Join(",", launchRequest.ExtraData.GetKeys().Select(k =>
                k + "=" + (launchRequest.ExtraData.TryGet(k, out string v) ? v : "[list]"))));
            MainLoop.Post(() => replyAfterLaunching(launchRequest, null, AppControlReplyResult.AppStarted));
        }

        public static IEnumerable<string> GetMatchedApplicationIds(AppControl control) =>
            control?.ApplicationId != null && FakeApps.All.Any(a => a.id == control.ApplicationId) ? new[] { control.ApplicationId } : new string[0];

        /// <summary>Extra data of a launch request: strings or string lists by key.</summary>
        public class ExtraDataCollection
        {
            readonly Dictionary<string, object> items = new Dictionary<string, object>();

            internal ExtraDataCollection() { }

            public void Add(string key, string value) => items[key] = value;
            public void Add(string key, IEnumerable<string> value) => items[key] = value.ToList();
            public object Get(string key) => items.TryGetValue(key, out var v) ? v : throw new KeyNotFoundException(key);
            public T Get<T>(string key) => (T)Get(key);
            public IEnumerable<string> GetKeys() => items.Keys.ToList();
            public bool IsCollection(string key) => items.TryGetValue(key, out var v) && !(v is string);
            public int Count() => items.Count;
            public void Remove(string key) => items.Remove(key);

            public bool TryGet(string key, out string value)
            {
                if (items.TryGetValue(key, out var v) && v is string s) { value = s; return true; }
                value = null;
                return false;
            }

            public bool TryGet(string key, out IEnumerable<string> value)
            {
                if (items.TryGetValue(key, out var v) && v is List<string> l) { value = l; return true; }
                value = null;
                return false;
            }
        }
    }

    public enum AppControlReplyResult { AppStarted = 1, Succeeded = 0, Failed = -1, Canceled = -2 }

    public delegate void AppControlReplyCallback(AppControl launchRequest, AppControl replyRequest, AppControlReplyResult result);

    /// <summary>The launch request the app received (here: Smart Hub's, without extra data).</summary>
    public class ReceivedAppControl : AppControl
    {
        internal ReceivedAppControl() { }

        internal static ReceivedAppControl Launch() => new ReceivedAppControl { ApplicationId = Host.AppId, Operation = AppControlOperations.Default };

        public string CallerApplicationId => "";
        public bool IsReplyRequest => false;
    }

    public class AppControlReceivedEventArgs : EventArgs
    {
        public AppControlReceivedEventArgs(ReceivedAppControl appControl) { ReceivedAppControl = appControl; }
        public ReceivedAppControl ReceivedAppControl { get; }
    }

    /// <summary>
    /// Installed apps: a fixed, neutral list (no personal data, no third-party icons: IconPath is empty, so Ansehen shows
    /// its generic tile icon), with a few entries the app's filters must drop (a service, a hidden one, a system tool).
    /// Running: only Navi.
    /// </summary>
    public static class ApplicationManager
    {
        public static Task<IEnumerable<ApplicationInfo>> GetInstalledApplicationsAsync() =>
            Task.FromResult<IEnumerable<ApplicationInfo>>(FakeApps.All.Select(a => new ApplicationInfo(a.id)).ToList());

        public static ApplicationInfo GetInstalledApplication(string applicationId) => new ApplicationInfo(applicationId);

        public static bool IsRunning(string applicationId) => applicationId == Host.AppId;
    }

    /// <summary>A running app (only Navi runs here: it is in front).</summary>
    public class ApplicationRunningContext : IDisposable
    {
        public enum AppState { Undefined, Foreground, Background, Service, Terminated }

        public ApplicationRunningContext(string applicationId)
        {
            if (applicationId != Host.AppId) throw new InvalidOperationException(applicationId + " is not running");
            ApplicationId = applicationId;
        }

        public string ApplicationId { get; }
        public AppState State => AppState.Foreground;
        public void Dispose() { }
    }

    public class ApplicationInfo : IDisposable
    {
        readonly (string id, string label, bool noDisplay, string type) app;

        public ApplicationInfo(string applicationId)
        {
            app = FakeApps.All.FirstOrDefault(a => a.id == applicationId);
            if (app.id == null) app = (applicationId, "", false, "");
        }

        public string ApplicationId => app.id;
        public string PackageId => app.id.Contains('.') ? app.id.Substring(0, app.id.IndexOf('.')) : app.id;
        public string Label => app.label;
        public string IconPath => "";
        public bool IsNoDisplay => app.noDisplay;
        public string ApplicationType => app.type;
        public bool IsOnBoot => false;
        public bool IsPreload => !app.id.StartsWith("PreviewApp.");
        public string ExecutablePath => "";
        public string SharedDataPath => "";
        public string SharedResourcePath => "";
        public string SharedTrustedPath => "";
        public string ExternalSharedDataPath => "";
        public IDictionary<string, string> Metadata => new Dictionary<string, string>();
        public string GetLocalizedLabel(string locale) => app.label;

        public void Dispose() { }
    }
}

namespace Navi.Preview
{
    internal static class FakeApps
    {
        /// <summary>Store-like ids "PreviewApp.*" (ten characters before the dot, like the TV store's) and TV built-ins.</summary>
        public static readonly (string id, string label, bool noDisplay, string type)[] All =
        {
            (Host.AppId, "Navi", false, "dotnet-nui"),
            (Host.AppId + ".service", "Navi Service", true, "dotnet"),
            ("org.tizen.netflix-app", "Netflix", false, "webapp"),
            ("PreviewApp.YouTube", "YouTube", false, "webapp"),
            // The YouTube app's app-control id on Samsung TVs (YouTubeApp: web trailers), not listed like a launcher entry.
            ("111299001912", "YouTube", true, "webapp"),
            ("org.tizen.primevideo", "Prime Video", false, "webapp"),
            ("PreviewApp.DisneyPlus", "Disney+", false, "webapp"),
            ("PreviewApp.Jellyfin", "Jellyfin", false, "webapp"),
            ("PreviewApp.Spotify", "Spotify - Music and Podcasts", false, "webapp"),
            ("PreviewApp.ArteTV", "ARTE", false, "webapp"),
            ("org.tizen.browser", "Internet", false, "capp"),
            ("PreviewApp.Example", "Example Service", false, "webapp"),
            ("PreviewApp.Hidden", "Hidden Helper", true, "webapp"),
            ("org.tizen.settings", "Settings", false, "capp"),
        };
    }
}
