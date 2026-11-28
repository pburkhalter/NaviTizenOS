using System;
using System.Globalization;
using static Navi.Core.Strings;

namespace Navi.Core.Util
{
    /// <summary>
    /// One second of frames for the performance overlay (Android's PerfOverlay.Sampler: this second's frame times,
    /// sorted in place at the sample, nearest-rank percentiles). Tizen: the intervals of Navi's frame loop in ms and
    /// whether each was late (over 1.5 × the wanted interval, <c>Diag.Frame</c>). One thread adds and takes (the UI's).
    /// </summary>
    public sealed class FrameWindow
    {
        /// <summary>Frames kept per second (Android's MAX_FRAMES).</summary>
        public const int Max = 256;
        readonly float[] times = new float[Max];
        int frames, late;

        public void Add(float ms, bool isLate)
        {
            if (frames < Max) times[frames] = ms;
            frames++;
            if (isLate) late++;
        }

        /// <summary>This window's numbers; the next window starts empty.</summary>
        public Summary Take()
        {
            int n = Math.Min(frames, Max);
            var s = new Summary(frames, late, -1, -1, -1);
            if (n > 0)
            {
                Array.Sort(times, 0, n);
                s = new Summary(frames, late, times[Rank(n, 50)], times[Rank(n, 90)], times[n - 1]);
            }
            frames = 0;
            late = 0;
            return s;
        }

        /// <summary>Nearest rank: the index of the smallest value with at least [p] % of the [n] sorted values at or below it.</summary>
        public static int Rank(int n, int p) => Math.Max(0, Math.Min(n - 1, (n * p + 99) / 100 - 1));

        /// <summary>A window's frames, the late ones, and the times in ms (−1 without frames).</summary>
        public readonly struct Summary
        {
            public readonly int Frames, Late;
            public readonly float P50, P90, Max;
            public Summary(int frames, int late, float p50, float p90, float max) { Frames = frames; Late = late; P50 = p50; P90 = p90; Max = max; }
        }
    }

    /// <summary>
    /// The performance overlay's seven lines (Android's PerfOverlay: texts made once, the numbers go in once a second).
    /// What Tizen cannot tell shows "–" like Android's GPU time on the emulator: the display's refresh rate and the GPU
    /// time (DALi on API 5 has neither). Memory is PSS where /proc/self/smaps is readable, else RSS; the heap line is
    /// the managed heap and the anonymous memory (Android: Java and native heap); the last line is the time the UI
    /// thread took for the last key and the slowest since the overlay is on (Android: the redrawn share, HWUI only).
    /// </summary>
    public sealed class PerfText
    {
        public const string None = "–";
        /// <summary>Characters of a line (Android's plate: 36 columns); a page key is cut to leave room for its views.</summary>
        public const int Cols = 36;

        readonly string frames = T("debug.perf.frames"), times = T("debug.perf.times"), gpuCpu = T("debug.perf.gpu_cpu"),
            pss = T("debug.perf.memory"), rss = T("debug.perf.memory_rss"), heap = T("debug.perf.heap_tv"),
            page = T("debug.perf.page"), keys = T("debug.perf.keys");

        /// <summary>Frames in this second (per second), the refresh rate ("–"), late frames in it and since the overlay is on.</summary>
        public string Frames(int fps, int jank, long jankAll) => Format(frames, new object[] { fps, None, jank, jankAll });

        public string Times(FrameWindow.Summary s) => s.Frames == 0 || s.P50 < 0
            ? Format(times, new object[] { None, None, None })
            : Format(times, new object[] { Ms(s.P50), Ms(s.P90), Ms(s.Max) });

        /// <summary>GPU time ("–") and the process's CPU in % of one core (−1: unknown).</summary>
        public string GpuCpu(int cpu) => Format(gpuCpu, new object[] { None, cpu < 0 ? None : cpu.ToString(CultureInfo.InvariantCulture) });

        public string Memory(ProcStats.Memory m) => m != null && m.PssKb >= 0
            ? Format(pss, new object[] { Mb(m.PssKb), Mb(m.GraphicsKb) })
            : Format(rss, new object[] { Mb(m?.RssKb ?? -1), None });

        public string Heap(ProcStats.Memory m) => Format(heap, new object[] { Mb(m?.ManagedKb ?? -1), Mb(m?.AnonKb ?? -1) });

        public string Page(string key, int views)
        {
            var k = string.IsNullOrEmpty(key) ? None : key.Length > Cols - 12 ? key.Substring(0, Cols - 12) : key;
            return Format(page, new object[] { k, views });
        }

        /// <summary>The last key's time and the slowest one's in ms (−1: none yet).</summary>
        public string Keys(double last, double max) => Format(keys, new object[] { last < 0 ? None : Ms(last), max < 0 ? None : Ms(max) });

        /// <summary>Milliseconds with one decimal in the UI's language (Android: "%.1f" with I18n.locale).</summary>
        public static string Ms(double ms) => ms.ToString("F1", I18n.Locale);

        static string Mb(long kb) => kb < 0 ? None : (kb / 1024).ToString(CultureInfo.InvariantCulture);
    }
}
