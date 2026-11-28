using System.IO;
using System.Linq;
using Navi.Core.Util;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// The performance overlay's numbers and lines (P29; Android's debug/PerfOverlay.kt has no JVM test): the nearest
/// rank and one second of frames (<see cref="FrameWindow"/>), the seven lines with "–" where Tizen cannot measure
/// (<see cref="PerfText"/>), and the process's memory and CPU time from /proc text (<see cref="ProcStats"/>).
/// </summary>
static class PerfChecks
{
    static void Run()
    {
        Ranks();
        Window();
        Lines();
        Smaps();
        Status();
        Cpu();
        ThisProcess();
    }

    /// <summary>Android's rank(): the smallest value with at least p % of the values at or below it.</summary>
    static void Ranks()
    {
        Eq(0, FrameWindow.Rank(1, 50), "rank: one value");
        Eq(4, FrameWindow.Rank(10, 50), "rank: p50 of 10 is the 5th");
        Eq(8, FrameWindow.Rank(10, 90), "rank: p90 of 10 is the 9th");
        Eq(89, FrameWindow.Rank(100, 90), "rank: p90 of 100 is the 90th");
        Eq(2, FrameWindow.Rank(3, 90), "rank: never past the end");
    }

    static void Window()
    {
        var w = new FrameWindow();
        var none = w.Take();
        Eq(0, none.Frames, "window: empty");
        Eq(-1f, none.P50, "window: no times without frames");
        foreach (var ms in new[] { 40f, 20f, 60f, 21f, 22f }) w.Add(ms, ms > 30f);
        var s = w.Take();
        Eq(5, s.Frames, "window: every frame");
        Eq(2, s.Late, "window: the late ones");
        Eq(22f, s.P50, "window: p50 sorted");
        Eq(60f, s.P90, "window: p90");
        Eq(60f, s.Max, "window: max");
        Eq(0, w.Take().Frames, "window: the next second starts empty");
        for (int i = 0; i < FrameWindow.Max + 44; i++) w.Add(i < FrameWindow.Max ? 20f : 500f, false);
        var many = w.Take();
        Eq(FrameWindow.Max + 44, many.Frames, "window: frames beyond the kept ones are counted");
        Eq(20f, many.Max, "window: times only of the kept ones (Android's MAX_FRAMES)");
    }

    static void Lines()
    {
        var t = new PerfText();
        Eq("25 fps · – Hz · jank 1 (3)", t.Frames(25, 1, 3), "lines: frames with the refresh rate Tizen cannot read");
        Eq(Format(T("debug.perf.times"), new object[] { "–", "–", "–" }), t.Times(new FrameWindow().Take()), "lines: no times without frames");
        var w = new FrameWindow();
        w.Add(40f, false);
        w.Add(41.26f, false);
        Eq(Format(T("debug.perf.times"), new object[] { "40.0", "41.3", "41.3" }), t.Times(w.Take()), "lines: times with one decimal");
        Eq("GPU – ms · CPU – %", t.GpuCpu(-1), "lines: no GPU time on DALi, CPU before the first second");
        Eq(Format(T("debug.perf.gpu_cpu"), new object[] { "–", "37" }), t.GpuCpu(37), "lines: CPU");
        var pss = new ProcStats.Memory();
        ProcStats.ParseSmaps(new StringReader(SmapsText), pss);
        Eq(Format(T("debug.perf.memory"), new object[] { "2", "1" }), t.Memory(pss), "lines: PSS and graphics from smaps");
        var rss = new ProcStats.Memory();
        ProcStats.ParseStatus("VmRSS:\t  81920 kB\n", rss);
        Eq(Format(T("debug.perf.memory_rss"), new object[] { "80", "–" }), t.Memory(rss), "lines: RSS where smaps is not readable");
        Eq(Format(T("debug.perf.memory_rss"), new object[] { "–", "–" }), t.Memory(null), "lines: memory before the first reading");
        Eq(Format(T("debug.perf.heap_tv"), new object[] { "–", "–" }), t.Heap(rss), "lines: heap unknown");
        Eq(Format(T("debug.perf.page"), new object[] { "settings", 48 }), t.Page("settings", 48), "lines: the page and its views");
        Eq(Format(T("debug.perf.page"), new object[] { new string('x', PerfText.Cols - 12), 1 }), t.Page(new string('x', 40), 1), "lines: a long key is cut");
        Eq(Format(T("debug.perf.page"), new object[] { "–", 0 }), t.Page(null, 0), "lines: no page yet");
        Eq(Format(T("debug.perf.keys"), new object[] { "–", "–" }), t.Keys(-1, -1), "lines: no key yet");
        Eq(Format(T("debug.perf.keys"), new object[] { "3.5", "12.0" }), t.Keys(3.46, 12), "lines: the last key and the slowest");
    }

    // Two anonymous mappings, a library, a deleted file with spaces in its name, /dev/zero (anonymous by another name),
    // the GPU (Mali), a dma-buf, and an input device that is listed but not graphics.
    const string SmapsText =
        "00400000-0040b000 r-xp 00000000 08:01 1234       /usr/lib/libdali.so\n" +
        "Size:                 44 kB\nRss:                  40 kB\nPss:                 20 kB\nPss_Anon:              0 kB\nAnonymous:             0 kB\n" +
        "AnonHugePages:         0 kB\nVmFlags: rd ex mr mw me\n" +
        "7f000000-7f100000 rw-p 00000000 00:00 0\n" +
        "Rss:                 600 kB\nPss:                 600 kB\nAnonymous:           600 kB\n" +
        "7f100000-7f200000 rw-p 00000000 00:00 0          [heap]\n" +
        "Rss:                 400 kB\nPss:                 400 kB\nAnonymous:           400 kB\n" +
        "7f200000-7f300000 rw-s 00000000 00:05 77         /tmp/a b (deleted)\n" +
        "Rss:                  50 kB\nPss:                  50 kB\n" +
        "7f300000-7f400000 rw-p 00000000 00:05 78         /dev/zero (deleted)\n" +
        "Rss:                  30 kB\nPss:                  30 kB\nAnonymous:            30 kB\n" +
        "7f400000-7f500000 rw-s 00010000 00:06 79         /dev/mali0\n" +
        "Rss:                 700 kB\nPss:                 700 kB\n" +
        "7f500000-7f600000 rw-s 00000000 00:07 80         /dmabuf:\n" +
        "Rss:                 400 kB\nPss:                 400 kB\n" +
        "7f600000-7f601000 r--s 00000000 00:08 81         /dev/input/event0\n" +
        "Rss:                   4 kB\nPss:                   4 kB\n";

    static void Smaps()
    {
        var m = new ProcStats.Memory();
        ProcStats.ParseSmaps(new StringReader(SmapsText), m);
        Eq("smaps", m.Source, "smaps: the source");
        Eq(2204L, m.PssKb, "smaps: PSS of every mapping");
        Eq(2224L, m.RssKb, "smaps: RSS of every mapping");
        Eq(1030L, m.AnonKb, "smaps: anonymous (not Pss_Anon or AnonHugePages)");
        Eq(1100L, m.GraphicsKb, "smaps: graphics = the GPU's and the dma-buf's mappings");
        Eq("/dev/input/event0,/dev/mali0,/dmabuf:", string.Join(",", m.Devices.Keys), "smaps: every device and dma-buf mapping, not /dev/zero");
        Eq(700L, m.Devices["/dev/mali0"], "smaps: a device's PSS");
        var empty = new ProcStats.Memory();
        ProcStats.ParseSmaps(new StringReader("garbage\nRss: 4 kB\n"), empty);
        Eq("none", empty.Source, "smaps: no mapping, no reading");
        Eq(-1L, empty.PssKb, "smaps: nothing set");
        True(ProcStats.IsGraphics("/dev/dri/renderD128") && !ProcStats.IsGraphics("/dev/input/event0"), "smaps: graphics by name");
    }

    static void Status()
    {
        var m = new ProcStats.Memory();
        ProcStats.ParseStatus("Name:\tNavi\nVmPeak:\t  300000 kB\nVmRSS:\t  123456 kB\nRssAnon:\t   80000 kB\nRssFile:\t   40000 kB\n", m);
        Eq("status", m.Source, "status: the source");
        Eq(123456L, m.RssKb, "status: VmRSS");
        Eq(80000L, m.AnonKb, "status: RssAnon");
        Eq(-1L, m.PssKb, "status: no PSS");
        var none = new ProcStats.Memory();
        ProcStats.ParseStatus("Name:\tNavi\n", none);
        Eq("none", none.Source, "status: without VmRSS no reading");
    }

    static void Cpu()
    {
        Eq(300L, ProcStats.CpuTicks("4321 (Navi (ui) x) S 1 2 3 4 5 6 7 8 9 10 250 50 7 8 20 0 12"), "cpu: utime + stime after a name with spaces and brackets");
        Eq(-1L, ProcStats.CpuTicks("4321 Navi S 1 2"), "cpu: no name in brackets");
        Eq(-1L, ProcStats.CpuTicks("4321 (Navi) S 1 2 3"), "cpu: too few fields");
        Eq(-1L, ProcStats.CpuTicks(null), "cpu: nothing");
    }

    /// <summary>This process (the Mac: .NET's working set; Linux: smaps).</summary>
    static void ThisProcess()
    {
        var m = ProcStats.ReadMemory();
        True(m.Source != "none", "process: some memory source (" + m.Source + ")");
        True(m.RssKb > 0, "process: RSS");
        True(m.ManagedKb > 0, "process: the managed heap");
        True(ProcStats.CpuMs() >= 0, "process: CPU time");
        True(m.Devices.Keys.All(k => !k.StartsWith("/dev/zero")), "process: /dev/zero is no device");
    }
}
