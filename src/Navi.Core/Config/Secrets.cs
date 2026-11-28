using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Navi.Core
{
    /// <summary>
    /// Tokens and passwords (data/secrets.json in the app's private data folder), kept apart from the config and never
    /// exposed by the API (write-only, Android's Secrets): "api" and "&lt;plugin&gt;.&lt;name&gt;" for the names a plugin
    /// declares (e.g. "jellyfin.token") → value. No endpoint returns a value, nothing logs one; only the plugins read
    /// them through their host. <see cref="IsSet"/> tells whether one exists (for status pages).
    ///
    /// Copy-on-write like Android: a change is written as a changed copy and published only once it is on disk, so
    /// readers always see one complete state and memory never claims a token the file does not hold. A file that does
    /// not parse is kept as secrets.json.bad-&lt;time&gt;, never written over.
    ///
    /// Shared by the UI app and the background service: every change re-reads the file under an exclusive lock and
    /// writes it atomically (<see cref="FileSync"/>); <see cref="WatchDisk"/> picks up the other process's changes
    /// within a second. The API's own state lives here too ("api.clients", "api.pair.&lt;id&gt;", "api.setup").
    /// </summary>
    public sealed class Secrets
    {
        readonly string file;
        readonly object sync = new object();
        readonly Action<string> log;
        volatile Dictionary<string, string> values = new Dictionary<string, string>();
        string diskText;
        FileWatch watch;

        Secrets(string file, Action<string> log) { this.file = file; this.log = log; }

        public static Secrets Load(string dir, Action<string> log = null)
        {
            var s = new Secrets(Path.Combine(dir, "secrets.json"), log);
            using (FileSync.Lock(s.file, log))
            {
                var text = FileSync.Read(s.file);
                if (text == null) return s;
                var parsed = Parse(text);
                if (parsed != null) { s.values = parsed; s.diskText = text; }
                else FileSync.KeepAside(s.file, "does not parse", log);
            }
            return s;
        }

        static Dictionary<string, string> Parse(string text)
        {
            try
            {
                if (!(Json.Parse(text) is Dictionary<string, object> o)) return null;
                var d = new Dictionary<string, string>();
                foreach (var kv in o) if (kv.Value is string v && v.Length > 0) d[kv.Key] = v;
                return d;
            }
            catch (FormatException) { return null; }
        }

        /// <summary>Picks up the other process's changes like <see cref="Config.WatchDisk"/> (read only when the file changed).</summary>
        public void WatchDisk(int intervalMs = 1000)
        {
            if (watch != null) return;
            watch = new FileWatch(file, Refresh, intervalMs);
        }

        /// <summary>No looks while the UI app is behind another app; <see cref="ResumeWatch"/> looks at once.</summary>
        public void PauseWatch() => watch?.Pause();

        public void ResumeWatch() => watch?.Resume();

        /// <summary>Takes the file's content when another process changed it (a missing or broken file changes nothing).</summary>
        public void Refresh()
        {
            // Under the write lock (as Config does): a read just before an own write would otherwise bring the old content back.
            lock (sync)
            {
                var text = FileSync.Read(file);
                if (text == null || text == diskText) return;
                var parsed = Parse(text);
                if (parsed == null) return;
                values = parsed;
                diskText = text;
            }
        }

        public string Get(string name) => values.TryGetValue(name ?? "", out var v) ? v : "";

        public bool IsSet(string name) => Get(name).Length > 0;

        /// <summary>Android's name for <see cref="IsSet"/>.</summary>
        public bool Has(string name) => IsSet(name);

        /// <summary>The names that start with [prefix] (e.g. "api.pair.").</summary>
        public List<string> Names(string prefix) => values.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();

        /// <summary>Sets a secret; null or "" deletes it. Saved at once; throws when it cannot be written (nothing changes then).</summary>
        public void Set(string name, string value) => Update(name, _ => value);

        /// <summary>
        /// Read-modify-write of one secret against the newest file (between processes too): [change] gets the current
        /// value ("" when unset) and returns the new one (null or "" deletes it). Returns the value written.
        /// </summary>
        public string Update(string name, Func<string, string> change)
        {
            lock (sync)
                using (FileSync.Lock(file, log))
                {
                    var cur = values;
                    var text = FileSync.Read(file);
                    if (text != null && text != diskText)
                    {
                        var parsed = Parse(text);
                        if (parsed != null) { cur = parsed; diskText = text; values = parsed; }
                        else FileSync.KeepAside(file, "does not parse", log);
                    }
                    cur.TryGetValue(name, out var old);
                    var value = change(old ?? "");
                    var next = new Dictionary<string, string>(cur);
                    if (string.IsNullOrEmpty(value)) { if (!next.Remove(name)) return ""; }
                    else if (old == value) return value;
                    else next[name] = value;
                    text = Json.Write(next.ToDictionary(kv => kv.Key, kv => (object)kv.Value));
                    FileSync.Write(file, text);
                    diskText = text;
                    values = next;
                    return value ?? "";
                }
        }
    }
}
