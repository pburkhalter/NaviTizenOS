using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Navi.Core
{
    /// <summary>
    /// The TV app's settings: one JSON document (data/config.json in the app's data folder) in the Android app's
    /// format, config version 6 (data/Config.kt), readable and patchable through the API; secrets live in
    /// <see cref="Secrets"/>. The typed accessors own each key's default and validation, one file per area
    /// (Config.Ui.cs, .Fairy.cs, .Sound.cs, .Watch.cs, .Home.cs, .Sources.cs, .Api.cs, .Debug.cs, .Plugins.cs, the
    /// models in .Models.cs); Config.Migration.cs brings the TVs' version 1 files up.
    /// Every TV has its own file: what hangs on its inputs differs per room, so the defaults name no inputs.
    ///
    /// Two processes share the file (the UI app and the background service with the API): every change is kept as a
    /// mutation until it is written, and a write re-reads the file under an exclusive lock (<see cref="FileSync"/>),
    /// applies the mutations not yet written on top and replaces the file atomically and durably, so neither process
    /// overwrites the other's changes. <see cref="WatchDisk"/> picks up the other process's writes within a second (one
    /// look at the file's time and length a second, read only when they changed; paused behind another app).
    ///
    /// Saving like Android: the accessors' setters call <see cref="Changed"/>, which asks for a write
    /// (<see cref="SaveLater"/>: one write <see cref="SaveDelayMs"/> after the last request, at most
    /// <see cref="SaveMaxDelayMs"/> after the first one of a burst, on a timer thread) and tells the listeners;
    /// <see cref="Flush"/> writes at once (before the process ends). The older members (plugin settings, the home
    /// scenes, patches) write at once as before (<see cref="Save"/>).
    /// Thread-safe (one lock for the document).
    /// </summary>
    public sealed partial class Config
    {
        /// <summary>The config format (Android's VERSION); <see cref="ConfigPatch"/> keeps API clients from changing it.</summary>
        public const int Version = 6;
        public const int SaveDelayMs = 350, SaveMaxDelayMs = 2000;

        /// <summary>
        /// The top-level keys of <see cref="Defaults"/> (a check keeps them equal), so a complete file needs no defaults
        /// built: Android's DEFAULT_KEYS without "box" (Tizen is standalone, owner 2026-11-27: no box behind it).
        /// </summary>
        public static readonly string[] DefaultKeys = { "version", "fairy", "sound", "ui", "start", "watch", "music", "sources", "tv",
            "home", "plugins", "api" };

        /// <summary>
        /// The plugin sections <see cref="Defaults"/> fills in (a section added later reaches existing files); equal to its
        /// <c>plugins</c> keys (a check keeps them so: one more here made every start rewrite the file).
        /// </summary>
        internal static readonly string[] DefaultPlugins = { "samsungtv" };

        readonly string file;
        readonly object sync = new object(), saveSync = new object(), pendingLock = new object();
        readonly Action<string> log;
        Dictionary<string, object> root;
        /// <summary>Changes applied in memory but not yet written (re-applied when another process's save is read).</summary>
        readonly List<Action<Dictionary<string, object>>> pending = new List<Action<Dictionary<string, object>>>();
        /// <summary>The file's text as last read or written by this process.</summary>
        string diskText;
        FileWatch watch;
        System.Threading.Timer writer;
        bool scheduled;
        long burstStart, changes;
        readonly List<KeyValuePair<object, Action>> listeners = new List<KeyValuePair<object, Action>>();
        static readonly Stopwatch clock = Stopwatch.StartNew();

        Config(string file, Dictionary<string, object> root, Action<string> log) { this.file = file; this.root = root; this.log = log; }

        // ---- generation and listeners -------------------------------------------------------------------------------

        /// <summary>
        /// Grows with every change of the settings (own, or read from the other process): a cache built from the config
        /// is valid while this stays the same (Android's generation).
        /// </summary>
        public long Generation => Interlocked.Read(ref changes);

        /// <summary>
        /// Where the listeners run: the UI app sets its main thread (Android posts them to the main thread); null runs
        /// them on the thread that made the change (the service, the checks).
        /// </summary>
        public static Action<Action> Dispatch { get; set; }

        /// <summary>[l] runs (on <see cref="Dispatch"/>) after every change, also one read from the other process; [owner] drops it with <see cref="ClearListeners"/>.</summary>
        public void OnChange(object owner, Action l) { lock (listeners) listeners.Add(new KeyValuePair<object, Action>(owner, l)); }

        /// <summary>Drops [owner]'s listeners only (a page or activity going away; the others stay).</summary>
        public void ClearListeners(object owner) { lock (listeners) listeners.RemoveAll(x => ReferenceEquals(x.Key, owner)); }

        /// <summary>Asks for a write and tells the listeners (Android's changed()).</summary>
        public void Changed()
        {
            SaveLater();
            Notify();
        }

        void Notify()
        {
            lock (listeners) if (listeners.Count == 0) return;
            void Run()
            {
                // A copy: a listener may register another one (a page built while handling the change).
                List<KeyValuePair<object, Action>> copy;
                lock (listeners) copy = listeners.ToList();
                foreach (var x in copy)
                {
                    long t0 = Util.UiGuard.Start();
                    try { x.Value(); } catch (Exception e) { log?.Invoke("config listener: " + e.Message); }
                    // Which listener a slow change spent its time in (the TV's /diag named only "Config.Notify 233 ms").
                    Util.UiGuard.Done(t0, () => "config listener " + x.Key?.GetType().Name);
                }
            }
            var d = Dispatch;
            if (d != null) d(Run); else Run();
        }

        // ---- loading ------------------------------------------------------------------------------------------------

        /// <summary>
        /// Reads config.json from [dir]: a file of an older version is migrated (Config.Migration.cs), a missing one
        /// starts from <see cref="Defaults"/>, one that cannot be read is kept as config.json.bad-&lt;time&gt; and
        /// replaced by the defaults; keys added in later versions are filled in. Under the lock file, so the other
        /// process never writes in between. Texts first: the defaults carry localized labels.
        /// </summary>
        public static Config Load(string dir, Action<string> log = null)
        {
            var f = Path.Combine(dir, "config.json");
            using (FileSync.Lock(f, log))
            {
                var text = FileSync.Read(f);
                Dictionary<string, object> o = null;
                if (text == null && File.Exists(f)) FileSync.KeepAside(f, "unreadable", log);
                else if (text != null)
                {
                    try { o = Json.Parse(text) as Dictionary<string, object>; } catch (FormatException) { }
                    if (o == null) { FileSync.KeepAside(f, "does not parse", log); text = null; }
                }
                bool dirty = o == null;
                if (o == null) o = Fresh(dir, log);
                else if (AsLong(o.TryGetValue("version", out var ver) ? ver : null, 1) is long from && from < Version)
                {
                    // The old file stays next to it (config.v<n>.json, written once): the way back for an older build.
                    var keep = Path.Combine(dir, "config.v" + from + ".json");
                    try { if (!File.Exists(keep)) FileSync.Write(keep, text); }
                    catch (Exception e) { log?.Invoke("config: keeping version " + from + " failed: " + e.Message); }
                    o = Migrate(o, dir, log);
                    dirty = true;
                }
                if (Standalone(o, log)) dirty = true;
                if (SeedFromTiles(o)) dirty = true;
                if (SeedApps(o)) dirty = true;
                var cfg = new Config(f, o, log);
                if (cfg.FillDefaults()) dirty = true;
                if (dirty)
                {
                    var written = Json.Write(o);
                    try { FileSync.Write(f, written); cfg.diskText = written; }
                    catch (Exception e) { log?.Invoke("config save failed: " + e.Message); }
                }
                else cfg.diskText = text;
                return cfg;
            }
        }

        /// <summary>
        /// Picks up the other process's saves: a look at the file every [intervalMs] on a timer thread (never on the UI
        /// thread), read only when it changed (<see cref="FileWatch"/>).
        /// </summary>
        public void WatchDisk(int intervalMs = 1000)
        {
            if (watch != null) return;
            watch = new FileWatch(file, Refresh, intervalMs);
        }

        /// <summary>No looks while the UI app is behind another app (<see cref="WatchDisk"/>); <see cref="ResumeWatch"/> looks at once.</summary>
        public void PauseWatch() => watch?.Pause();

        public void ResumeWatch() => watch?.Resume();

        /// <summary>
        /// Takes the file's current content when another process changed it (unsaved own changes stay on top) and tells
        /// the listeners. A missing or unreadable file (mid-rename, broken) changes nothing.
        /// </summary>
        public void Refresh()
        {
            bool changed;
            // Under the save lock: a read between a save's snapshot and its write would bring back the old content.
            lock (saveSync)
            {
                changed = Reread();
                if (changed) FillDefaults();
            }
            if (changed) Notify();
        }

        bool Reread()
        {
            var text = FileSync.Read(file);
            if (text == null) return false;
            lock (sync)
            {
                if (text == diskText) return false;
                Dictionary<string, object> o;
                try { o = Json.Parse(text) as Dictionary<string, object>; } catch (FormatException) { return false; }
                if (o == null) return false;
                diskText = text;
                root = o;
                foreach (var m in pending) m(root);
            }
            Interlocked.Increment(ref changes);
            return true;
        }

        /// <summary>Adds missing top-level sections and plugin sections; true when something was added.</summary>
        bool FillDefaults()
        {
            lock (sync)
            {
                var plugins = root.TryGetValue("plugins", out var pv) ? pv as Dictionary<string, object> : null;
                bool complete = DefaultKeys.All(root.ContainsKey) && plugins != null && DefaultPlugins.All(plugins.ContainsKey);
                if (complete) return false;
                var d = Defaults();
                bool added = false;
                foreach (var kv in d) if (!root.ContainsKey(kv.Key)) { root[kv.Key] = kv.Value; added = true; }
                plugins = Section(root, "plugins");
                foreach (var kv in (Dictionary<string, object>)d["plugins"])
                    if (!plugins.ContainsKey(kv.Key)) { plugins[kv.Key] = kv.Value; added = true; }
                return added;
            }
        }

        // ---- changes and saving -------------------------------------------------------------------------------------

        /// <summary>Applies [change] now and keeps it until it is written.</summary>
        void Mutate(Action<Dictionary<string, object>> change)
        {
            lock (sync)
            {
                change(root);
                pending.Add(change);
            }
            Interlocked.Increment(ref changes);
        }

        /// <summary>A change by a typed setter: applied, written shortly after, listeners told (Android's changed()).</summary>
        void Change(Action<Dictionary<string, object>> change)
        {
            Mutate(change);
            Changed();
        }

        /// <summary>A change written at once when [save] (the older members: their callers expect the file written when they return).</summary>
        void ChangeNow(Action<Dictionary<string, object>> change, bool save = true, bool notify = true)
        {
            Mutate(change);
            if (save) Save();
            if (notify) Notify();
        }

        /// <summary>
        /// Asks for the file to be written (any thread, never waits for the disk; Android's save()): on a timer thread
        /// <see cref="SaveDelayMs"/> after the last request, at most <see cref="SaveMaxDelayMs"/> after the first one
        /// of a burst (a held slider writes once).
        /// </summary>
        public void SaveLater()
        {
            lock (pendingLock)
            {
                long now = clock.ElapsedMilliseconds;
                if (!scheduled) burstStart = now;
                scheduled = true;
                long delay = Math.Min(SaveDelayMs, Math.Max(0, burstStart + SaveMaxDelayMs - now));
                if (writer == null) writer = new System.Threading.Timer(_ => WriteScheduled(), null, Timeout.Infinite, Timeout.Infinite);
                writer.Change(delay, Timeout.Infinite);
            }
        }

        void WriteScheduled()
        {
            lock (pendingLock)
            {
                if (!scheduled) return;
                scheduled = false;
            }
            try { WritePending(); } catch (Exception e) { log?.Invoke("config save failed: " + e.Message); }
        }

        /// <summary>Writes a pending change now and waits for it (before the process ends: a restart, Navi going away).</summary>
        public void Flush()
        {
            lock (pendingLock)
            {
                scheduled = false;
                writer?.Change(Timeout.Infinite, Timeout.Infinite);
            }
            WritePending();
        }

        /// <summary>True while a change waits to be written.</summary>
        public bool Unsaved { get { lock (sync) return pending.Count > 0; } }

        void WritePending() { if (Unsaved) Save(); }

        /// <summary>
        /// Writes the file now: under the lock file, the other process's newest save is read first and this process's
        /// unsaved changes are applied on top, then everything is written atomically. Throws when it cannot be written.
        /// </summary>
        public void Save()
        {
            bool changed;
            lock (saveSync)
                using (FileSync.Lock(file, log))
                {
                    changed = Reread();
                    if (changed) FillDefaults();
                    string text;
                    int written;
                    lock (sync) { text = Json.Write(root); written = pending.Count; }
                    FileSync.Write(file, text);
                    lock (sync)
                    {
                        // Only the changes in [text]: one made while it was written stays unsaved (Flush writes it).
                        pending.RemoveRange(0, written);
                        diskText = text;
                    }
                }
            if (changed) Notify();
        }

        // ---- whole file ---------------------------------------------------------------------------------------------

        /// <summary>A deep copy of the whole config (the API, the developer endpoint).</summary>
        public Dictionary<string, object> Snapshot()
        {
            lock (sync) return Copy(root);
        }

        /// <summary>A copy of the top-level object [key] (empty when there is none; Android's obj(), read-only here: change through the accessors or <see cref="Patch"/>).</summary>
        public Dictionary<string, object> Obj(string key)
        {
            lock (sync) return root.TryGetValue(key, out var v) && v is Dictionary<string, object> d ? Copy(d) : new Dictionary<string, object>();
        }

        /// <summary>
        /// Deep-merges [patch] into the config (objects merge, everything else replaces, null removes; <see cref="ConfigPatch"/>)
        /// and writes it at once. Throws <see cref="InvalidOperationException"/> (the API answers 400, Android's
        /// IllegalArgumentException) for a patch <see cref="ConfigPatch.Problem"/> refuses; nothing changes then.
        /// </summary>
        public void Patch(Dictionary<string, object> patch)
        {
            var problem = ConfigPatch.Problem(patch);
            if (problem != null) throw new InvalidOperationException(problem);
            // A fresh copy for every application: the caller may change its object later, and a mutation can be applied
            // again on top of the other process's file.
            var json = Json.Write(patch);
            ChangeNow(r => ConfigPatch.Merge(r, (Dictionary<string, object>)Json.Parse(json)));
        }

        // ---- helpers for the accessors ------------------------------------------------------------------------------

        static Dictionary<string, object> Section(Dictionary<string, object> o, string key)
        {
            if (o.TryGetValue(key, out var v) && v is Dictionary<string, object> d) return d;
            d = new Dictionary<string, object>();
            o[key] = d;
            return d;
        }

        /// <summary>The value at [section].[key] (section null = the top level), or null.</summary>
        object Get(string section, string key)
        {
            lock (sync)
            {
                var o = section == null ? root : root.TryGetValue(section, out var s) ? s as Dictionary<string, object> : null;
                return o != null && o.TryGetValue(key, out var v) ? v : null;
            }
        }

        string Str(string section, string key, string def = "") => AsString(Get(section, key), def);
        bool Bool(string section, string key, bool def) => AsBool(Get(section, key), def);
        int Int(string section, string key, int def) => (int)AsLong(Get(section, key), def);
        long Long(string section, string key, long def) => AsLong(Get(section, key), def);
        double Double(string section, string key, double def) => AsDouble(Get(section, key), def);

        /// <summary>The non-empty strings of the array at [section].[key] (Android's strings()).</summary>
        List<string> StringList(string section, string key)
        {
            var out_ = new List<string>();
            if (Get(section, key) is List<object> l)
                lock (sync)
                    foreach (var x in l) { var s = AsString(x, ""); if (s.Length > 0) out_.Add(s); }
            return out_;
        }

        /// <summary>Sets [section].[key] (section null = the top level) and calls <see cref="Changed"/>; [notify] false: written, not announced (Android's save()).</summary>
        void Put(string section, string key, object value, bool notify = true)
        {
            var v = Normalize(value);
            Mutate(r => (section == null ? r : Section(r, section))[key] = v is Dictionary<string, object> || v is List<object> ? Clone(v) : v);
            if (notify) Changed(); else SaveLater();
        }

        /// <summary>Removes [section].[key] and calls <see cref="Changed"/>.</summary>
        void Remove(string section, string key)
        {
            Mutate(r => Section(r, section).Remove(key));
            Changed();
        }

        static Dictionary<string, object> Copy(Dictionary<string, object> o) => (Dictionary<string, object>)Json.Parse(Json.Write(o));

        /// <summary>A deep copy of a JSON value (a mutation may be applied again on another root: it must not share objects).</summary>
        static object Clone(object v) => v is Dictionary<string, object> || v is List<object> ? Json.Parse(Json.Write(v)) : v;

        /// <summary>Numbers are kept as double, like parsed JSON (so readers see one type).</summary>
        static object Normalize(object v)
        {
            switch (v)
            {
                case int i: return (double)i;
                case long l: return (double)l;
                case float f: return (double)f;
                default: return v;
            }
        }

        // org.json's opt* rules (Android reads the config through them): a missing or null value gives the default; a
        // number or a "true"/"false" string is read as such, anything else gives the default.

        static string AsString(object v, string def)
        {
            switch (v)
            {
                case null: return def;
                case string s: return s;
                case bool b: return b ? "true" : "false";
                case double d: return d.ToString(CultureInfo.InvariantCulture);
                case Dictionary<string, object> _:
                case List<object> _: return Json.Write(v);
                default: return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }

        internal static bool AsBool(object v, bool def)
        {
            if (v is bool b) return b;
            if (v is string s)
            {
                if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            }
            return def;
        }

        static long AsLong(object v, long def)
        {
            double d;
            if (v is double n) d = n;
            else if (!(v is string s) || !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return def;
            if (double.IsNaN(d) || double.IsInfinity(d)) return def;
            return d >= long.MaxValue ? long.MaxValue : d <= long.MinValue ? long.MinValue : (long)d;
        }

        static double AsDouble(object v, double def)
        {
            if (v is double n) return n;
            return v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : def;
        }

        static long Clamp(long v, long lo, long hi) => v < lo ? lo : v > hi ? hi : v;

        // ---- defaults -----------------------------------------------------------------------------------------------

        /// <summary>
        /// Defaults of a fresh install (Android's defaults(), labels and hints in the current language: the texts load
        /// first). Where Tizen differs, the reason is the platform: no Android packages for the app rows (Tizen finds
        /// its apps by name), no inputs and no "box" (they differ per TV: the living room has its TV box on HDMI 4 and the
        /// PS5 on HDMI 3, the bedroom Frame neither, so each TV's own file names them in sources[]), the Samsung plugin on
        /// this TV itself ("" = its own address), and the API always on at 8770 without an IP allow-list (8765 is the
        /// developer server).
        /// </summary>
        public static Dictionary<string, object> Defaults()
        {
            Dictionary<string, object> O(params (string k, object v)[] kv)
            {
                var d = new Dictionary<string, object>();
                foreach (var x in kv) d[x.k] = x.v;
                return d;
            }
            List<object> L(params object[] items) => items.ToList();
            return O(
                ("version", (double)Version),
                ("fairy", O(("lively", true))),
                ("sound", O(("effects", true), ("volume", 5.0), ("call", true), ("tick", true), ("music", false), ("musicVolume", 10.0))),
                ("ui", O(("language", ""))),
                ("start", L("watch", "music", "play", "apps", "home")),
                ("watch", O()),
                ("music", O()),
                ("sources", L()),
                ("tv", O(("plugin", ""))),
                // Nothing of one household (2026-11-27, like Android 47d2775): no Zuhause weather or scenes (the demo shows
                // DemoHome's scenes while none are chosen, HomeRepo.Choice); no tiles any more (owner 2026-11-28).
                ("home", O(("scenes", L()))),
                // No service address (2026-11-27, like Android): the household enters its own; a stored one stays.
                ("plugins", O(
                    // "" = this TV (its LAN address from the TV's own API: IP Control does not answer on loopback).
                    ("samsungtv", O(("host", ""))))),
                ("api", O(("rest", true), ("mcp", true), ("port", (double)DefaultApiPort))));
        }
    }
}
