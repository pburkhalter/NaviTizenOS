using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// An app of the Apps page: the TV's application [Id], its [Label] and [Icon] (a local file, null = none; Tizen apps
    /// have an icon, no TV banner); [Live]: the operator's TV app of the live TV plugin (its stage shows what runs on the
    /// channel watched last, its tile resumes live TV).
    /// </summary>
    public sealed class AppItem
    {
        public string Id { get; }
        public string Label { get; }
        public string Icon { get; }
        public bool Live { get; }

        public AppItem(string id, string label, string icon = null, bool live = false)
        {
            Id = id ?? "";
            Label = label ?? "";
            Icon = string.IsNullOrEmpty(icon) ? null : icon;
            Live = live;
        }
    }

    /// <summary>
    /// The Apps page's data (Android's content/AppsRepo.kt, owner 2026-12-04): every app of the TV people open
    /// (<see cref="TvApps.IsUserApp"/>; the list is the platform's, <see cref="Installed"/>) plus the operator's TV app of
    /// the live TV plugin, minus the hidden ones (`apps.hidden`), in the owner's order (`apps.order`, new apps appended;
    /// <see cref="AppsModel"/>); and the launches Navi made (`data/app_launches.json`, read and written on a worker under a
    /// lock file: the UI and the service both record) for „Zuletzt geöffnet“ and the apps used last. Pages, Start's
    /// sources and the API read it here. UI-free; [Load]'s answers and the listeners on the main thread.
    /// </summary>
    public static class AppsRepo
    {
        const string File = "app_launches.json";

        /// <summary>The apps the page shows, in order, and those hidden.</summary>
        public sealed class Lists
        {
            public IReadOnlyList<AppItem> Shown { get; }
            public IReadOnlyList<AppItem> Hidden { get; }
            public Lists(IReadOnlyList<AppItem> shown, IReadOnlyList<AppItem> hidden) { Shown = shown; Hidden = hidden; }
        }

        /// <summary>
        /// The TV's apps people open, in the list's order (the UI: Data/Apps, asked on its worker, answered on the main
        /// thread; set once at the start). Null: none known (the checks).
        /// </summary>
        public static Action<Action<IReadOnlyList<AppItem>>> Installed;

        /// <summary>The launches by app (what the worker read or wrote last); empty until read. Main thread.</summary>
        static IReadOnlyDictionary<string, IReadOnlyList<long>> snapshot = new Dictionary<string, IReadOnlyList<long>>();
        static bool read, reading;
        static readonly List<Action> listeners = new List<Action>();
        static readonly object fileGate = new object();

        static Config Cfg => PluginRegistry.Config;

        /// <summary>The page's apps and the hidden ones; [cb] on the main thread (the list is asked on a worker).</summary>
        public static void Load(Action<Lists> cb)
        {
            Warm();
            var src = Installed;
            if (src == null) { cb(ListsOf(new AppItem[0])); return; }
            src(all => cb(ListsOf(all)));
        }

        /// <summary>
        /// The page's lists from [all] (the TV's apps in the list's order): the operator's TV app first (it may be no app of
        /// the list: its tile resumes live TV, „Live-TV“), then every other app, the owner's order and the hidden ones applied.
        /// Pure but for the config and the live TV plugin (the API calls it on a worker with the service's list).
        /// </summary>
        public static Lists ListsOf(IReadOnlyList<AppItem> all)
        {
            var items = new Dictionary<string, AppItem>();
            var ids = new List<string>();
            var live = LiveTvRepo.Plugin()?.AppPackage;
            if (!string.IsNullOrEmpty(live))
            {
                var installed = all.FirstOrDefault(a => a.Id == live);
                items[live] = new AppItem(live, T("watch.live_tv"), installed?.Icon, live: true);
                ids.Add(live);
            }
            foreach (var a in all)
                if (a.Id.Length > 0 && !items.ContainsKey(a.Id)) { items[a.Id] = a; ids.Add(a.Id); }
            var cfg = Cfg;
            var hidden = new HashSet<string>(cfg?.AppsHidden ?? new List<string>());
            var order = AppsModel.Arrange(ids, cfg?.AppsOrder ?? new List<string>(), hidden);
            return new Lists(order.Select(p => items[p]).ToList(), ids.Where(hidden.Contains).Select(p => items[p]).ToList());
        }

        /// <summary>The page shows [shown] in this order now (Anordnen dropped an app): stored as the owner's order.</summary>
        public static void SetOrder(IReadOnlyList<string> shown)
        {
            Cfg.AppsOrder = AppsModel.StoreOrder(shown, Cfg.AppsOrder);
            Changed();
        }

        /// <summary>„Ausblenden“ ([hide] true) or back on the page (Einstellungen → Apps).</summary>
        public static void SetHidden(string id, bool hide)
        {
            var h = Cfg.AppsHidden;
            Cfg.AppsHidden = hide ? h.Concat(new[] { id }).ToList() : h.Where(x => x != id).ToList();
            Changed();
        }

        public static bool IsHidden(string id) => Cfg?.AppsHidden.Contains(id) == true;

        // ---- launches -----------------------------------------------------------------------------------------------

        static string PathOf() => PluginRegistry.DataDir == null ? null : Path.Combine(PluginRegistry.DataDir, File);

        /// <summary>Reads the launches once (on a worker); the listeners hear when they are there. Main thread.</summary>
        public static void Warm()
        {
            if (read || reading) return;
            var path = PathOf();
            if (path == null) return;
            reading = true;
            Bg.Io.StartNew(() =>
            {
                var m = ReadFile(path);
                Bg.Post(() => { snapshot = m; read = true; reading = false; Changed(); });
            });
        }

        /// <summary>
        /// Navi started app [id] (a tile, Start, the API, a channel in the operator's app): kept per TV, written on a worker
        /// under the data folder's lock (the other process may have written meanwhile). Any thread.
        /// </summary>
        public static void Launched(string id)
        {
            var path = PathOf();
            if (path == null || string.IsNullOrEmpty(id)) return;
            long now = Clock.NowMs;
            Bg.Io.StartNew(() =>
            {
                Dictionary<string, IReadOnlyList<long>> m;
                lock (fileGate)
                    using (FileSync.Lock(path, PluginRegistry.Log))
                    {
                        m = ReadFile(path);
                        m[id] = AppsModel.Record(m.TryGetValue(id, out var t) ? t : new long[0], now);
                        try { FileSync.Write(path, Json.Write(m.ToDictionary(kv => kv.Key, kv => (object)kv.Value.Select(x => (object)(double)x).ToList())), durable: false); }
                        catch (Exception e) { PluginRegistry.Log("apps: launches " + e.Message); }
                    }
                Bg.Post(() => { snapshot = m; read = true; Changed(); });
            });
        }

        /// <summary>The launches stored in [path] (none when it is missing or unreadable). Worker.</summary>
        static Dictionary<string, IReadOnlyList<long>> ReadFile(string path)
        {
            var m = new Dictionary<string, IReadOnlyList<long>>();
            try
            {
                if (!System.IO.File.Exists(path)) return m;
                if (Json.Parse(FileSync.Read(path) ?? "") is Dictionary<string, object> o)
                    foreach (var kv in o)
                        if (kv.Value is List<object> l)
                            m[kv.Key] = l.Select(x => x is double d ? (long)d : x is long n ? n : 0L).Where(x => x > 0).ToList();
            }
            catch (Exception e) { PluginRegistry.Log("apps: launches " + e.Message); }
            return m;
        }

        /// <summary>When Navi last started [id] (epoch ms), or 0.</summary>
        public static long LastLaunch(string id) => snapshot.TryGetValue(id, out var t) && t.Count > 0 ? t.Max() : 0L;

        /// <summary>The page's apps of [shown] started last, newest first (at most [n]).</summary>
        public static List<AppItem> Recent(IReadOnlyList<AppItem> shown, int n)
        {
            var by = new Dictionary<string, AppItem>();
            foreach (var a in shown) by[a.Id] = a;
            return AppsModel.Recent(snapshot, shown.Select(a => a.Id).ToList(), n).Select(p => by[p]).ToList();
        }

        /// <summary>„Zuletzt geöffnet gestern, 21:40“ and „Diese Woche 4×“ (from two launches), or „Über Navi noch nicht geöffnet“.</summary>
        public static List<string> OpenedParts(string id) => OpenedParts(id, Clock.NowMs);

        public static List<string> OpenedParts(string id, long now)
        {
            if (!snapshot.TryGetValue(id, out var times) || times.Count == 0) return new List<string> { T("apps.never") };
            long last = times.Max();
            long d = (now - last) / 86_400_000L;
            var first = d <= 1 ? T("apps.opened_at", TimeText.Ago(last, now), TimeText.Clock(last)) : T("apps.opened", TimeText.Ago(last, now));
            int week = AppsModel.Week(times, now);
            return week >= 2 ? new List<string> { first, T("apps.week", week) } : new List<string> { first };
        }

        /// <summary>
        /// The kind of app in the UI language („Filme und Serien“, „Fernsehen“ for the live TV app). Tizen's apps say no
        /// category (Android's ApplicationInfo.category): known names of the TVs' stores decide, else „App“.
        /// </summary>
        public static string Kind(AppItem item) => T("apps.kind." + KindOf(item));

        static string KindOf(AppItem item)
        {
            if (item.Live) return "live";
            var l = item.Label.ToLowerInvariant();
            if (Audio.Any(n => l.StartsWith(n, StringComparison.Ordinal))) return "audio";
            if (Video.Any(n => l.StartsWith(n, StringComparison.Ordinal))) return "video";
            return "app";
        }

        static readonly string[] Video = { "netflix", "youtube", "prime video", "disney", "apple tv", "jellyfin", "sky", "plex", "wingo", "blue tv",
            "swisscom", "zattoo", "rakuten", "paramount", "dazn", "max", "mubi" };
        static readonly string[] Audio = { "spotify", "youtube music", "deezer", "tidal", "tunein", "apple music", "amazon music" };

        // ---- changes ------------------------------------------------------------------------------------------------

        /// <summary>[cb] on the main thread whenever the order, the hidden apps or the launches change; dispose to stop.</summary>
        public static IDisposable Listen(Action cb)
        {
            listeners.Add(cb);
            return new Unlisten(() => listeners.Remove(cb));
        }

        sealed class Unlisten : IDisposable
        {
            Action a;
            public Unlisten(Action a) { this.a = a; }
            public void Dispose() { a?.Invoke(); a = null; }
        }

        /// <summary>The TV's apps changed (installed, removed) or the page's choice: the listeners ask again. Main thread.</summary>
        public static void Changed()
        {
            foreach (var l in listeners.ToList()) l();
        }
    }
}
