using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Navi.Core.Util
{
    /// <summary>
    /// The process's memory and CPU time for the performance overlay and the developer server's /perf (Android reads them
    /// through Debug.getMemoryInfo and Process.getElapsedCpuTime). Tizen.System.ProcessMemoryUsage throws
    /// UnauthorizedAccess on the Q60R (docs/research/player-tizen.md §9), so Navi reads its own /proc files: smaps for
    /// PSS (as Android's numbers), else status for RSS, else .NET's working set (the Mac preview). Any thread; reading
    /// smaps walks every mapping (a few ms), so a caller reads memory at most every 5 s.
    /// </summary>
    public static class ProcStats
    {
        /// <summary>The kernel's clock ticks per second in /proc's CPU times (USER_HZ, 100 on every Linux ABI).</summary>
        const int TicksPerSecond = 100;

        /// <summary>One reading in kB; −1 = not known.</summary>
        public sealed class Memory
        {
            /// <summary>Where it comes from: "smaps" (PSS), "status" (RSS), "process" (.NET's working set) or "none".</summary>
            public string Source { get; internal set; } = "none";
            public long PssKb { get; internal set; } = -1;
            public long RssKb { get; internal set; } = -1;
            /// <summary>Anonymous memory (the managed and native heaps, JIT code, stacks): smaps' Anonymous, status' RssAnon.</summary>
            public long AnonKb { get; internal set; } = -1;
            /// <summary>
            /// The PSS of the GPU's and the display buffers' mappings, found by name (<see cref="IsGraphics"/>; smaps
            /// only). 0 where the driver maps them without page accounting, as Android's emulator shows 0.
            /// </summary>
            public long GraphicsKb { get; internal set; } = -1;
            /// <summary>The managed heap (GC.GetTotalMemory).</summary>
            public long ManagedKb { get; internal set; } = -1;
            /// <summary>Every device and dma-buf mapping with its PSS (smaps only), so a reading on a TV shows what counts as graphics.</summary>
            public IDictionary<string, long> Devices { get; } = new SortedDictionary<string, long>(StringComparer.Ordinal);
        }

        /// <summary>The memory of the process whose /proc folder is [proc] (default: this one) and the managed heap.</summary>
        public static Memory ReadMemory(string proc = "/proc/self")
        {
            var m = new Memory();
            try
            {
                using (var r = new StreamReader(proc + "/smaps")) ParseSmaps(r, m);
            }
            catch (Exception) { m = new Memory(); } // not there (the Mac) or not readable: the next source
            if (m.Source == "none")
            {
                try { ParseStatus(File.ReadAllText(proc + "/status"), m); }
                catch (Exception) { }
            }
            if (m.Source == "none")
            {
                try
                {
                    using (var p = Process.GetCurrentProcess())
                    {
                        m.RssKb = p.WorkingSet64 / 1024;
                        m.Source = "process";
                    }
                }
                catch (Exception) { }
            }
            m.ManagedKb = GC.GetTotalMemory(false) / 1024;
            return m;
        }

        /// <summary>
        /// Sums /proc/&lt;pid&gt;/smaps into [m]: PSS, RSS and anonymous memory of every mapping, graphics and the device
        /// list from the mappings' names. Leaves [m] untouched when the text has no mapping.
        /// </summary>
        public static void ParseSmaps(TextReader r, Memory m)
        {
            long pss = 0, rss = 0, anon = 0, gfx = 0;
            bool any = false;
            string device = null;
            string line;
            while ((line = r.ReadLine()) != null)
            {
                if (IsHeader(line))
                {
                    any = true;
                    var name = MappingName(line);
                    device = IsDevice(name) ? name : null;
                    continue;
                }
                if (line.StartsWith("Pss:", StringComparison.Ordinal))
                {
                    long kb = Kb(line);
                    pss += kb;
                    if (device != null)
                    {
                        m.Devices[device] = (m.Devices.TryGetValue(device, out var had) ? had : 0) + kb;
                        if (IsGraphics(device)) gfx += kb;
                    }
                }
                else if (line.StartsWith("Rss:", StringComparison.Ordinal)) rss += Kb(line);
                else if (line.StartsWith("Anonymous:", StringComparison.Ordinal)) anon += Kb(line);
            }
            if (!any) return;
            m.Source = "smaps";
            m.PssKb = pss;
            m.RssKb = rss;
            m.AnonKb = anon;
            m.GraphicsKb = gfx;
        }

        /// <summary>RSS and anonymous RSS from /proc/&lt;pid&gt;/status into [m] (source "status" once VmRSS is there).</summary>
        public static void ParseStatus(string text, Memory m)
        {
            foreach (var line in (text ?? "").Split('\n'))
            {
                if (line.StartsWith("VmRSS:", StringComparison.Ordinal)) { m.RssKb = Kb(line); m.Source = "status"; }
                else if (line.StartsWith("RssAnon:", StringComparison.Ordinal)) m.AnonKb = Kb(line);
            }
        }

        /// <summary>The process's CPU time (user + system) in ms since it started; −1 if unknown.</summary>
        public static long CpuMs()
        {
            try
            {
                long t = CpuTicks(File.ReadAllText("/proc/self/stat"));
                if (t >= 0) return t * 1000 / TicksPerSecond;
            }
            catch (Exception) { }
            try
            {
                using (var p = Process.GetCurrentProcess()) return (long)p.TotalProcessorTime.TotalMilliseconds;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>The calling thread's CPU time in ms (/proc/thread-self, Linux 3.17+); −1 where there is none (the Mac).</summary>
        public static long ThreadCpuMs()
        {
            try
            {
                long t = CpuTicks(File.ReadAllText("/proc/thread-self/stat"));
                return t >= 0 ? t * 1000 / TicksPerSecond : -1;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>utime + stime in clock ticks from a /proc …/stat line (the name in brackets may hold spaces); −1 if malformed.</summary>
        public static long CpuTicks(string stat)
        {
            int close = stat?.LastIndexOf(')') ?? -1;
            if (close < 0) return -1;
            // After the name: field 3 (state) first, so utime (field 14) and stime (15) are the 12th and 13th.
            var f = stat.Substring(close + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 13 || !long.TryParse(f[11], NumberStyles.None, CultureInfo.InvariantCulture, out var user)
                || !long.TryParse(f[12], NumberStyles.None, CultureInfo.InvariantCulture, out var sys)) return -1;
            return user + sys;
        }

        /// <summary>A mapping's first line ("7f12-7f34 r-xp 00000000 08:01 1234 /path"): its first word is a range, not "Name:".</summary>
        static bool IsHeader(string line)
        {
            int sp = line.IndexOf(' ');
            if (sp <= 0) return false;
            int dash = line.IndexOf('-');
            return dash > 0 && dash < sp && line[sp - 1] != ':';
        }

        /// <summary>The mapped file's name (the sixth field, may hold spaces), or "" for an anonymous mapping.</summary>
        static string MappingName(string header)
        {
            var f = header.Split((char[])null, 6, StringSplitOptions.RemoveEmptyEntries);
            return f.Length == 6 ? f[5].Trim() : "";
        }

        /// <summary>A device file (not /dev/zero, an anonymous mapping by another name) or a dma-buf.</summary>
        static bool IsDevice(string name) =>
            name.StartsWith("/dev/", StringComparison.Ordinal) && !name.StartsWith("/dev/zero", StringComparison.Ordinal)
            || name.IndexOf("dmabuf", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("dma_buf", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("dma-buf", StringComparison.OrdinalIgnoreCase) >= 0;

        static readonly string[] GraphicsNames = { "mali", "/dev/dri", "pvr", "kgsl", "gpu", "/dev/ion", "dma_heap", "dmabuf", "dma_buf", "dma-buf", "tbm", "gfx" };

        /// <summary>A device mapping of the GPU or the display buffers (Mali, DRM, PowerVR, Adreno, ION, dma-buf, Tizen's TBM).</summary>
        public static bool IsGraphics(string device)
        {
            foreach (var g in GraphicsNames)
                if (device.IndexOf(g, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>The number of a "Name:   1234 kB" line; 0 if there is none.</summary>
        static long Kb(string line)
        {
            int i = line.IndexOf(':') + 1;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t')) i++;
            long v = 0;
            while (i < line.Length && line[i] >= '0' && line[i] <= '9') v = v * 10 + (line[i++] - '0');
            return v;
        }
    }
}
