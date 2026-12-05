using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Util;

namespace Navi
{
    /// <summary>
    /// What the last run left behind (owner 2026-12-05: Navi vanished on the Q60R while Filme and Serien were switched fast,
    /// and nothing on the TV says why: no dlog, no crash dumps over the secure sdb). A worker keeps <c>data/runlog.json</c>
    /// current: the run's start, uptime, how it ended (<c>running</c> until Terminate writes <c>terminated</c>; an
    /// exception that leaves Navi writes <c>exception</c> with its stack), the memory every 5 s (the last minute and the
    /// peak: RSS, PSS, anonymous, the managed heap), Tizen's low-memory signals, and the last 120 breadcrumbs (keys with
    /// the page they reached, every <see cref="Diag.Note"/>: the <c>ui &lt;origin&gt;:</c> errors, slow sections, prebuilt
    /// pages). The next start reads it before the first write and /diag shows it as <c>previousRun</c>; a run still
    /// <c>running</c> there ended without Tizen's Terminate (a native crash, the TV's memory killer, a kill over sdb).
    /// No secrets: the notes are what /diag shows anyway, and an exception's text goes through
    /// <see cref="PluginRegistry.Scrub"/>. Any thread; the file is written by the worker (at most once a second, a
    /// temporary file renamed over it), only Terminate, a low-memory signal and an exception write at once.
    /// </summary>
    static class RunLog
    {
        public const string FileName = "runlog.json";
        const int MaxCrumbs = 120, Series = 12, MemoryEverySeconds = 5;

        static readonly object gate = new object(), writeGate = new object();
        static readonly Queue<string> crumbs = new Queue<string>();
        static readonly Queue<Dictionary<string, object>> memory = new Queue<Dictionary<string, object>>();
        static readonly List<string> lowMemory = new List<string>();
        static Dictionary<string, object> peak;
        static long peakRss = -1;
        static string dir, ended = "running", exception;
        static readonly DateTime started = DateTime.Now;
        static volatile bool dirty, ready;
        static string previous;

        /// <summary>The previous run's log (its JSON text) once the worker read it, else null.</summary>
        public static string Previous => previous;

        /// <summary>
        /// Starts the log in [dataDir]: the previous run's file is read first on the worker, then this run's is written.
        /// Hooks the runtime's last-chance exception handler (an exception leaving a thread or a native callback).
        /// </summary>
        public static void Start(string dataDir)
        {
            dir = dataDir;
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception, e.IsTerminating);
            TaskScheduler.UnobservedTaskException += (s, e) => Add("unobserved task: " + Short(e.Exception?.GetBaseException()));
            new Thread(Loop) { IsBackground = true, Name = "runlog", Priority = ThreadPriority.BelowNormal }.Start();
        }

        /// <summary>A breadcrumb with its time since the start (any thread).</summary>
        public static void Add(string s)
        {
            if (s == null) return;
            var line = Secs() + "s " + s;
            lock (gate)
            {
                crumbs.Enqueue(line.Length > 300 ? line.Substring(0, 300) : line);
                while (crumbs.Count > MaxCrumbs) crumbs.Dequeue();
            }
            dirty = true;
        }

        /// <summary>Seconds since the start, one decimal, a point whatever the TV's language.</summary>
        static string Secs() => (Diag.SinceStartMs / 1000.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Tizen's low-memory signal (Program.OnLowMemory): noted with the memory now, written at once.</summary>
        public static void LowMemory(string status)
        {
            var m = ProcStats.ReadMemory();
            var s = Secs() + "s " + $"{status} rss {Mb(m.RssKb)} pss {Mb(m.PssKb)} managed {Mb(m.ManagedKb)}";
            lock (gate) { lowMemory.Add(s); if (lowMemory.Count > 20) lowMemory.RemoveAt(0); }
            Diag.Note("low memory: " + s);
            Write();
        }

        /// <summary>Tizen's Terminate: the run ended as Tizen ends an app (written at once).</summary>
        public static void Terminated()
        {
            ended = "terminated";
            Write();
        }

        static void Crash(Exception e, bool terminating)
        {
            try
            {
                var text = PluginRegistry.Scrub(e?.ToString() ?? "unknown exception");
                if (terminating) { ended = "exception"; exception = text.Length > 6000 ? text.Substring(0, 6000) : text; }
                Add((terminating ? "fatal: " : "exception: ") + Short(e));
                Write();
            }
            catch (Exception) { } // the last chance must not throw
        }

        static string Short(Exception e) => e == null ? "null" : e.GetType().Name + " " + PluginRegistry.Scrub(e.Message ?? "");

        static void Loop()
        {
            try
            {
                var f = Path.Combine(dir, FileName);
                if (File.Exists(f))
                {
                    var t = File.ReadAllText(f);
                    try { Json.Parse(t); previous = t; } catch (Exception) { previous = Json.Quote(t.Length > 4000 ? t.Substring(0, 4000) : t); }
                    Summary(previous);
                }
            }
            catch (Exception e) { Diag.Note("runlog: " + e.Message); }
            ready = true;
            dirty = true;
            for (int tick = 0; ; tick++)
            {
                try
                {
                    if (tick % MemoryEverySeconds == 0) Sample();
                    if (dirty) Write();
                }
                catch (Exception e) { if (tick < 3) Diag.Log("runlog: " + e.Message); }
                Thread.Sleep(1000);
            }
        }

        /// <summary>The previous run in one /diag note: how it ended, its uptime, its peak.</summary>
        static void Summary(string text)
        {
            try
            {
                var o = Json.Parse(text);
                Diag.Note($"previous run: {o.Str("ended", "?")} after {o.Long("uptimeMs") / 1000} s, peak rss {o.Obj("peak").Long("rssKb") / 1024} MB" +
                          (o.Arr("lowMemory")?.Count > 0 ? ", low memory " + o.Arr("lowMemory").Count + "×" : ""));
            }
            catch (Exception) { }
        }

        static void Sample()
        {
            var m = ProcStats.ReadMemory();
            var d = new Dictionary<string, object>
            {
                ["s"] = Math.Round(Diag.SinceStartMs / 1000.0, 1),
                ["rssKb"] = m.RssKb, ["pssKb"] = m.PssKb, ["anonKb"] = m.AnonKb, ["managedKb"] = m.ManagedKb,
                ["gc"] = $"{GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}",
                ["threads"] = Threads(),
            };
            lock (gate)
            {
                memory.Enqueue(d);
                while (memory.Count > Series) memory.Dequeue();
                if (m.RssKb > peakRss) { peakRss = m.RssKb; peak = d; }
            }
            // The flash is spared while nothing happens: a reading alone is written when the memory moved by a MB or a
            // minute passed (keys and notes write within a second anyway).
            long now = (long)Diag.SinceStartMs;
            if (Math.Abs(m.RssKb - writtenRss) >= 1024 || now - writtenAt >= 60_000) dirty = true;
        }

        static long writtenRss, writtenAt;

        static int Threads()
        {
            try { using (var p = Process.GetCurrentProcess()) return p.Threads.Count; } catch (Exception) { return -1; }
        }

        static string Mb(long kb) => kb < 0 ? "?" : (kb / 1024) + " MB";

        /// <summary>This run's file, written over the old one (a temporary file renamed: never half a file).</summary>
        static void Write()
        {
            if (!ready || dir == null) return;
            string text;
            lock (gate)
            {
                dirty = false;
                writtenRss = memory.Count > 0 ? (long)memory.Last()["rssKb"] : 0;
                writtenAt = (long)Diag.SinceStartMs;
                text = Json.Write(new Dictionary<string, object>
                {
                    ["version"] = NaviVersion.Value,
                    ["started"] = started.ToString("yyyy-MM-dd HH:mm:ss"),
                    ["uptimeMs"] = (long)Diag.SinceStartMs,
                    ["ended"] = ended,
                    ["exception"] = exception,
                    ["peak"] = peak,
                    ["memory"] = new List<object>(memory),
                    ["lowMemory"] = new List<object>(lowMemory),
                    ["crumbs"] = new List<object>(crumbs),
                });
            }
            lock (writeGate) // one writer at a time (the worker, Terminate, a signal, an exception)
            {
                var f = Path.Combine(dir, FileName);
                var tmp = f + ".tmp";
                File.WriteAllText(tmp, text);
                if (File.Exists(f)) File.Replace(tmp, f, null);
                else File.Move(tmp, f);
            }
        }
    }
}
