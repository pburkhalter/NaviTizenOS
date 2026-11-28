using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Navi.Core
{
    /// <summary>
    /// Files shared by Navi's two processes (the UI app and the background service write the same config.json and
    /// secrets.json in the package's data folder): an exclusive lock file per data file (FileShare.None, which .NET
    /// implements with flock on Linux and macOS, between processes and between threads) and an atomic, durable replace
    /// (write a temporary file, flush it to the disk, then rename over the old one), so a reader never sees half a
    /// file and a power cut leaves the old or the new state (Android's JsonFiles through AtomicFile). A file that cannot
    /// be read is never overwritten: it is kept as &lt;name&gt;.bad-&lt;time&gt; (<see cref="KeepAside"/>).
    /// </summary>
    public static class FileSync
    {
        /// <summary>
        /// Takes "&lt;path&gt;.lock" exclusively (waits up to [waitMs]); null when it cannot (then the caller goes on
        /// without, after noting it in [log]). Dispose releases it.
        /// </summary>
        public static IDisposable Lock(string path, Action<string> log = null, int waitMs = 3000)
        {
            var lockPath = path + ".lock";
            var sw = Stopwatch.StartNew();
            while (true)
            {
                try { return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None); }
                catch (IOException e)
                {
                    if (sw.ElapsedMilliseconds < waitMs) { Thread.Sleep(10); continue; }
                    log?.Invoke("lock " + Path.GetFileName(path) + ": " + e.Message + " (going on without)");
                    return null;
                }
                catch (UnauthorizedAccessException e)
                {
                    log?.Invoke("lock " + Path.GetFileName(path) + ": " + e.Message + " (going on without)");
                    return null;
                }
            }
        }

        /// <summary>The file's text, or null when it does not exist or cannot be read right now.</summary>
        public static string Read(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>
        /// Writes [text] atomically and durably: a temporary file next to it, synced, then a rename over the old file.
        /// [durable] false leaves out the sync (a hint written often, <see cref="LatestFile"/>: still never half a file).
        /// </summary>
        public static void Write(string path, string text, bool durable = true) => WriteBytes(path, System.Text.Encoding.UTF8.GetBytes(text ?? ""), durable);

        /// <summary>Writes [data] atomically and durably (see <see cref="Write"/>); throws when that fails (the old file stays then).</summary>
        public static void WriteBytes(string path, byte[] data, bool durable = true)
        {
            var tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.None))
                {
                    f.Write(data, 0, data.Length);
                    f.Flush(durable); // durable: on the disk before the rename makes it the file
                }
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch
            {
                try { File.Delete(tmp); } catch { }
                throw;
            }
        }

        /// <summary>
        /// Moves [path] to "&lt;path&gt;.bad-&lt;epoch ms&gt;" so nothing writes over it ([why] goes to [log]); the new path,
        /// or null when there was no file or it could not be moved.
        /// </summary>
        public static string KeepAside(string path, string why, Action<string> log = null)
        {
            if (!File.Exists(path)) return null;
            var bad = path + ".bad-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            try
            {
                File.Move(path, bad);
                log?.Invoke(Path.GetFileName(path) + " " + why + ": kept as " + Path.GetFileName(bad));
                return bad;
            }
            catch (Exception e)
            {
                log?.Invoke(Path.GetFileName(path) + " " + why + " and cannot be moved aside: " + e.Message);
                return null;
            }
        }
    }

    /// <summary>
    /// Watches a data file for the other process's writes (Config and Secrets: the UI app and the service share them):
    /// every [intervalMs] on a timer thread one look at its modified time and length, and [changed] — which reads the
    /// file — only when they differ from the last look (a write replaces the file: new time, mostly a new length), plus
    /// once every <see cref="SafetyTicks"/> ticks in case a write kept both. <see cref="Pause"/> while the UI app is
    /// behind another app; <see cref="Resume"/> looks at once (on the timer thread, never the caller's).
    /// </summary>
    public sealed class FileWatch : IDisposable
    {
        /// <summary>A full read at least this often (30 s at the default second) even when the file looks unchanged.</summary>
        public const int SafetyTicks = 30;

        readonly string path;
        readonly Action changed;
        readonly int intervalMs;
        readonly Timer timer;
        readonly object sync = new object();
        long seenTicks = -1, seenLength = -1;
        int quiet;
        bool paused, disposed;

        public FileWatch(string path, Action changed, int intervalMs = 1000)
        {
            this.path = path; this.changed = changed; this.intervalMs = intervalMs;
            timer = new Timer(_ => Tick(), null, intervalMs, intervalMs);
        }

        /// <summary>How often a look went on to read the file (for the checks).</summary>
        public int Reads;

        /// <summary>One look; the file is read (through [changed]) only when it looks changed or the safety read is due.</summary>
        public void Tick()
        {
            lock (sync)
            {
                if (paused || disposed) return;
                long ticks = -1, length = -1;
                try
                {
                    var fi = new FileInfo(path);
                    if (fi.Exists) { ticks = fi.LastWriteTimeUtc.Ticks; length = fi.Length; }
                }
                catch (IOException) { return; }
                catch (UnauthorizedAccessException) { return; }
                bool same = ticks == seenTicks && length == seenLength;
                if (same && ++quiet < SafetyTicks) return;
                quiet = 0;
                seenTicks = ticks; seenLength = length;
                Reads++;
            }
            try { changed(); } catch { }
        }

        /// <summary>No looks until <see cref="Resume"/> (nothing runs while Navi is behind another app).</summary>
        public void Pause()
        {
            lock (sync)
            {
                if (disposed) return;
                paused = true;
                timer.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }

        /// <summary>Looks at once on the timer thread, then every [intervalMs] again.</summary>
        public void Resume()
        {
            lock (sync)
            {
                if (disposed) return;
                paused = false;
                timer.Change(0, intervalMs);
            }
        }

        public void Dispose()
        {
            lock (sync) { disposed = true; timer.Dispose(); }
        }
    }
}
