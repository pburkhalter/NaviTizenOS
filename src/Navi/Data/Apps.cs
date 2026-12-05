using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Tizen.Applications;

namespace Navi
{
    /// <summary>
    /// A launchable app with its label (Android's AppEntry; its AppRef is the Tizen application id). Its picture is not
    /// held here: a tile asks <see cref="Apps.Art"/> for it at its size once it is shown.
    /// </summary>
    sealed class AppEntry
    {
        public readonly string Id;
        public readonly string Label;
        internal readonly string IconPath;
        /// <summary>The icon file exists (asked once, where the entry is made: a worker, not the tile's UI thread).</summary>
        internal readonly bool HasIcon;

        public AppEntry(string id, string label, string iconPath)
        {
            Id = id;
            Label = label;
            IconPath = iconPath ?? "";
            HasIcon = IconPath.Length > 0 && File.Exists(IconPath);
        }

        AppEntry(AppEntry e, string label)
        {
            Id = e.Id;
            Label = label;
            IconPath = e.IconPath;
            HasIcon = e.HasIcon;
        }

        /// <summary>The same app under another label (a configured shortcut's own name).</summary>
        public AppEntry Named(string label) => label == null || label == Label ? this : new AppEntry(this, label);
    }

    /// <summary>
    /// Installed apps people open (Android's Apps): the TV's store apps and a few built-ins (<see cref="TvApps"/>), labels
    /// and icons, loaded on a worker thread and cached. Icons are files of the apps that DALi decodes at the tile's size
    /// when a tile shows; nothing is decoded here. Package events (an update sends several) are merged into one refresh.
    ///
    /// The cold start does not list the TV's apps (≈ 300 with the system's, an IPC each, while Start's cards come in; Start's
    /// Apps card waits for an answer, and so the fairy and the pages built ahead): it answers from the list the last run
    /// kept (<see cref="CacheFile"/>), and the TV is asked once Start is loaded (<see cref="StartCalm"/>, the warm-up's
    /// end; perf round 2026-12-05). Only the very first start, without that file, lists them at once.
    /// </summary>
    static class Apps
    {
        static List<AppEntry> all;
        static readonly List<Action<List<AppEntry>>> listeners = new List<Action<List<AppEntry>>>();
        static bool loading;
        /// <summary>The last list (id, label, icon file) in the data folder, written after every listing.</summary>
        const string CacheFile = "apps_list.json";
        /// <summary>Start is loaded: the TV's list may be asked. [fromCache]: <see cref="all"/> is the last run's list.</summary>
        static bool calm, fromCache;

        static string CachePath => Path.Combine(Tizen.Applications.Application.Current.DirectoryInfo.Data, CacheFile);

        /// <summary>Start is loaded (App's warm-up ended): a list answered from the last run's file is asked of the TV now.</summary>
        public static void StartCalm()
        {
            if (calm) return;
            calm = true;
            if (fromCache) Refresh();
        }

        /// <summary>Calls [cb] on the UI thread with all apps (immediately when cached).</summary>
        public static void All(Action<List<AppEntry>> cb)
        {
            var known = all;
            if (known != null) { cb(known); return; }
            listeners.Add(cb);
            if (loading) return;
            loading = true;
            bool early = !calm;
            string cache = CachePath;
            Task.Run(async () =>
            {
                List<AppEntry> list = early ? ReadCache(cache) : null;
                bool cached = list != null;
                if (list == null)
                {
                    try { list = await Query(); WriteCache(cache, list); }
                    catch (Exception e) { Diag.Note("apps: " + e.Message); list = new List<AppEntry>(); }
                }
                // The configured apps the list leaves out (system apps), looked up here: the pages' rows ask on the UI thread.
                try
                {
                    var cfg = PluginRegistry.Ready ? PluginRegistry.Config : null;
                    if (cfg != null)
                        foreach (var page in new[] { "watch", "music" })
                            foreach (var r in cfg.Apps(page))
                                if (list.All(e => e.Id != r.Pkg)) Lookup(r.Pkg);
                }
                catch (Exception e) { Diag.Note("apps: " + e.Message); }
                Ui.Post(() =>
                {
                    all = list;
                    fromCache = cached;
                    loading = false;
                    var ls = listeners.ToList();
                    listeners.Clear();
                    // Each listener in a post of its own, named by its method (the TV's /diag of 2026-12-05 named only
                    // „Apps.All 60 ms“ for all of them together).
                    foreach (var l in ls) Ui.Post(() =>
                    {
                        long t0 = Navi.Core.Util.UiGuard.Start();
                        l(list);
                        Navi.Core.Util.UiGuard.Done(t0, l);
                    });
                    if (cached && calm) Refresh();
                });
            });
        }

        /// <summary>The TV's list asked anew on a worker (once Start is loaded); a list that differs tells the listeners.</summary>
        static void Refresh()
        {
            fromCache = false;
            string cache = CachePath;
            Task.Run(async () =>
            {
                List<AppEntry> list;
                try { list = await Query(); }
                catch (Exception e) { Diag.Note("apps: " + e.Message); return; }
                WriteCache(cache, list);
                Ui.Post(() =>
                {
                    if (all == null) return; // an install meanwhile: the next use lists them anyway
                    bool same = all.Select(Key).SequenceEqual(list.Select(Key));
                    all = list;
                    if (!same) foreach (var l in changeListeners.ToList()) l.l();
                });
            });
        }

        static string Key(AppEntry e) => e.Id + "\n" + e.Label + "\n" + e.IconPath;

        /// <summary>The last run's list, or null (none, unreadable). Worker.</summary>
        static List<AppEntry> ReadCache(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                if (!(Json.Parse(File.ReadAllText(path)) is List<object> items)) return null;
                var list = new List<AppEntry>();
                foreach (var o in items)
                    if (o is Dictionary<string, object> d && d.TryGetValue("id", out var id) && d.TryGetValue("label", out var label))
                        list.Add(new AppEntry(id as string ?? "", label as string ?? "", d.TryGetValue("icon", out var icon) ? icon as string : null));
                return list.Count > 0 ? list : null;
            }
            catch (Exception e) { Diag.Note("apps: cache " + e.Message); return null; }
        }

        /// <summary>Keeps [list] for the next cold start (atomically). Worker.</summary>
        static void WriteCache(string path, List<AppEntry> list)
        {
            try
            {
                var json = Json.Write(list.Select(e => (object)new Dictionary<string, object> { ["id"] = e.Id, ["label"] = e.Label, ["icon"] = e.IconPath }).ToList());
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception e) { Diag.Note("apps: cache " + e.Message); }
        }

        /// <summary>Installed or removed: reloaded on next use.</summary>
        public static void Invalidate()
        {
            all = null;
            fromCache = false;
            looked.Clear();
        }

        static readonly List<(object owner, Action l)> changeListeners = new List<(object, Action)>();
        static Tizen.NUI.Timer applyTimer;

        static readonly object tvAppsOwner = new object();
        static bool followingTvApps;

        /// <summary>
        /// A music service starts this TV's app of it for a play on the TV (Spotify's): its id is the installed app whose
        /// label starts with the service's <see cref="IMusicService.TvAppName"/>, found once and again after every install;
        /// the plugin keeps it in its config (<c>plugins.spotify.tvApp</c>), so the background service's plays start it too.
        /// Called once by App when Start is loaded (the list of every installed app costs the TV's CPU: not during the cold
        /// start; review 2026-11-28); while every service's stored app is still installed, nothing is listed. UI thread.
        /// </summary>
        public static void FollowTvApps()
        {
            if (followingTvApps || !PluginRegistry.Ready) return;
            followingTvApps = true;
            var services = PluginRegistry.All.OfType<IMusicService>().Where(s => !string.IsNullOrEmpty(s.TvAppName)).ToList();
            if (services.Count == 0) return;
            void Apply(List<AppEntry> list)
            {
                var found = services.Select(s => (s, app: list.FirstOrDefault(a => a.Label != null && a.Label.StartsWith(s.TvAppName, StringComparison.OrdinalIgnoreCase))))
                    .Where(x => x.app != null && x.s.TvApp != x.app.Id).ToList();
                if (found.Count == 0) return;
                // The id goes to the plugin's config: a save, on a worker.
                Task.Run(() =>
                {
                    foreach (var (s, app) in found)
                    {
                        try { s.TvApp = app.Id; Diag.Note(s.Id + ": this TV's app is " + app.Id); }
                        catch (Exception e) { Diag.Note(s.Id + ": tv app " + e.Message); }
                    }
                });
            }
            OnChange(tvAppsOwner, () => All(Apply));
            // The stored apps still installed (one look-up each, on a worker): nothing to list.
            Task.Run(() =>
            {
                bool known = services.All(s => s.TvApp.Length > 0 && Lookup(s.TvApp) != null);
                if (!known) Ui.Post(() => All(Apply));
            });
        }

        /// <summary>Apps installed, removed or updated: the cache is dropped and [l] runs (the Spotify app's id is looked for again).</summary>
        static void OnChange(object owner, Action l) => changeListeners.Add((owner, l));

        /// <summary>
        /// An app was installed, removed or updated: handled once after the burst of events. UI thread. (Android hears it
        /// from a package receiver; the TV's PackageManager events are wired by the app host.)
        /// </summary>
        public static void Changed()
        {
            if (applyTimer == null)
            {
                applyTimer = new Tizen.NUI.Timer(ChangeMs);
                applyTimer.Tick += Ui.Tick("apps changed", () =>
                {
                    Invalidate();
                    foreach (var l in changeListeners.ToList()) l.l();
                    return false;
                });
            }
            applyTimer.Stop();
            applyTimer.Start();
        }

        static async Task<List<AppEntry>> Query()
        {
            var infos = (await ApplicationManager.GetInstalledApplicationsAsync()).ToList();
            var seen = new HashSet<string>();
            var outp = new List<AppEntry>();
            foreach (var a in infos)
            {
                if (!a.IsNoDisplay && !string.IsNullOrEmpty(a.Label) && TvApps.IsUserApp(a.ApplicationId, a.Label) && seen.Add(a.ApplicationId))
                    outp.Add(new AppEntry(a.ApplicationId, TvApps.CleanLabel(a.Label), a.IconPath));
                a.Dispose();
            }
            return outp.OrderBy(x => x.Label.ToLowerInvariant()).ToList();
        }

        /// <summary>
        /// Resolves a configured shortcut (an app id, an optional own label): null when it is not installed.
        /// </summary>
        public static AppEntry Resolve(string id, string label = null)
        {
            var hit = all?.FirstOrDefault(e => e.Id == id) ?? Lookup(id);
            return hit?.Named(label);
        }

        /// <summary>Apps looked up by id (null: not installed), kept until the next install event; any thread.</summary>
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, AppEntry> looked =
            new System.Collections.Concurrent.ConcurrentDictionary<string, AppEntry>();

        /// <summary>
        /// The installed app [id] by the platform (an IPC call: the list's worker does it ahead for the configured apps, so a
        /// page's row on the UI thread finds it here), or null.
        /// </summary>
        static AppEntry Lookup(string id)
        {
            if (looked.TryGetValue(id, out var e)) return e;
            try
            {
                using (var info = ApplicationManager.GetInstalledApplication(id))
                    e = info == null || string.IsNullOrEmpty(info.ApplicationId) || string.IsNullOrEmpty(info.Label) ? null
                        : new AppEntry(id, TvApps.CleanLabel(info.Label), info.IconPath);
            }
            catch (Exception) { e = null; }
            looked[id] = e;
            return e;
        }

        /// <summary>
        /// Apps a page shows when its config names none (Tizen's stand-in for Android's default packages): found by name,
        /// because the TVs' application ids differ between TV generations (on the 2019 Q60R Netflix is
        /// org.tizen.netflix-app, YouTube 9Ur5IzDKqV.TizenYouTube). Musik: Android's Spotify and YouTube Music.
        /// </summary>
        static readonly Dictionary<string, string[]> Favourites = new Dictionary<string, string[]>
        {
            ["watch"] = new[] { "Netflix", "YouTube", "Prime Video", "Disney+", "Apple TV", "Swisscom blue TV", "Wingo TV", "Sky", "Jellyfin" },
            ["music"] = new[] { "Spotify", "YouTube Music" },
        };

        /// <summary>
        /// The app row of [page] (`watch.apps`, `music.apps`) on this TV, in order: the configured apps that are installed;
        /// a config without the key (a fresh file: Tizen has no default ids) gets the page's favourites found by name in
        /// [all] (an empty list stays empty: the person removed them). UI thread.
        /// </summary>
        public static List<AppEntry> ForPage(Config cfg, string page, List<AppEntry> all)
        {
            if (cfg.Obj(page).ContainsKey("apps"))
                return cfg.Apps(page).Select(r => Resolve(r.Pkg, r.Label)).Where(e => e != null).ToList();
            if (!Favourites.TryGetValue(page, out var names)) return new List<AppEntry>();
            return names.Select(n => all.FirstOrDefault(e => e.Label.Equals(n, StringComparison.OrdinalIgnoreCase))).Where(e => e != null).ToList();
        }

        /// <summary>
        /// [e]'s picture for a tile of [w]×[h] px (Android's AppArt; Tizen apps have their icon only, no TV banner): its icon
        /// file, a local file DALi decodes at the tile's size ([cb] at once; null = none). The file is offered to
        /// tools/shot.py (the developer server serves only collected paths). UI thread.
        /// </summary>
        public static void Art(AppEntry e, int w, int h, Action<string> cb)
        {
            if (w <= 0 || h <= 0) return;
            var p = e.IconPath;
            if (!e.HasIcon) { cb(null); return; }
            LocalServer.Files[Path.GetFullPath(p)] = true;
            cb(p);
        }

        static readonly object repoOwner = new object();

        /// <summary>
        /// The Apps page's list (Navi.Core's <see cref="Navi.Core.Content.AppsRepo.Installed"/>): this list, asked on its
        /// worker, with each app's icon file; an install or removal tells the repository's listeners. Once at the start.
        /// </summary>
        public static void ServeRepo()
        {
            Navi.Core.Content.AppsRepo.Installed = cb => All(list =>
                cb(list.Select(e => new Navi.Core.Content.AppItem(e.Id, e.Label, e.HasIcon ? e.IconPath : null)).ToList()));
            OnChange(repoOwner, Navi.Core.Content.AppsRepo.Changed);
        }

        /// <summary>
        /// The apps a settings list of [page] offers, by name (Einstellungen's app lists): the Apps page's (shown and
        /// hidden, <see cref="Navi.Core.Content.AppsRepo"/>: „Live-TV“ for the operator's app), else every app. UI thread.
        /// </summary>
        public static void ForChoice(string page, Action<List<(string id, string label)>> cb)
        {
            if (page == Navi.Core.Settings.SettingsModel.AppsPage)
                Navi.Core.Content.AppsRepo.Load(l => cb(l.Shown.Concat(l.Hidden).OrderBy(a => a.Label.ToLowerInvariant())
                    .Select(a => (a.Id, a.Label)).ToList()));
            else All(all => cb(all.Select(e => (e.Id, e.Label)).ToList()));
        }

        /// <summary>
        /// The icon file of an app of the Apps page (null: none), offered to tools/shot.py (the developer server serves only
        /// collected paths). UI thread.
        /// </summary>
        public static string Icon(Navi.Core.Content.AppItem a)
        {
            if (a?.Icon == null) return null;
            LocalServer.Files[Path.GetFullPath(a.Icon)] = true;
            return a.Icon;
        }

        /// <summary>Starts the app [id] (another app comes to the front; Navi pauses).</summary>
        public static bool Launch(string id)
        {
            try
            {
                AppControl.SendLaunchRequest(new AppControl { ApplicationId = id, Operation = AppControlOperations.Default });
                Diag.Note("launch " + id + " ok");
                return true;
            }
            catch (Exception x)
            {
                Diag.Note("launch " + id + ": " + x.Message);
                return false;
            }
        }

        /// <summary>Package events of one install or update come together: handled once after this pause.</summary>
        const uint ChangeMs = 1500;
    }
}
