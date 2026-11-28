using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using static Check;

/// <summary>
/// The two processes' shared files without needless disk work (perf review): config.json and secrets.json are looked at
/// once a second but read only when they changed, nothing while the UI app is behind another app; ui.json is written at
/// most every 250 ms without a sync, its newest state winning, the last one durably.
/// </summary>
static class FileWatchChecks
{
    static async Task RunAsync()
    {
        var dir = Path.Combine(Check.Dir, "filewatch");
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, "config.json");
        File.WriteAllText(f, "{\"a\":1}");
        int calls = 0;
        using (var w = new FileWatch(f, () => Interlocked.Increment(ref calls), intervalMs: 3_600_000))
        {
            w.Tick();
            Eq(1, calls, "file watch: the first look reads");
            for (int i = 0; i < 5; i++) w.Tick();
            Eq(1, calls, "file watch: an unchanged file is not read");
            File.WriteAllText(f, "{\"a\":12}");
            w.Tick();
            Eq(2, calls, "file watch: a changed file is read");
            for (int i = 0; i < FileWatch.SafetyTicks; i++) w.Tick();
            Eq(3, calls, "file watch: a safety read every " + FileWatch.SafetyTicks + " looks");
            w.Pause();
            File.WriteAllText(f, "{\"a\":123}");
            w.Tick();
            Eq(3, calls, "file watch: no looks while paused");
            w.Resume();
            for (int i = 0; i < 100 && Volatile.Read(ref calls) < 4; i++) await Task.Delay(10);
            Eq(4, calls, "file watch: resume looks at once (the change made while paused)");
        }

        var ui = Path.Combine(dir, "ui.json");
        var lf = new LatestFile(ui, gapMs: 250);
        for (int i = 1; i <= 20; i++) { lf.Write("{\"n\":" + i + "}"); await Task.Delay(5); }
        await Task.Delay(600);
        True(lf.Writes <= 2, "latest file: 20 states in 100 ms make at most two writes (" + lf.Writes + ")");
        Eq("{\"n\":20}", File.ReadAllText(ui), "latest file: the newest state wins");
        lf.Write("{\"n\":20}");
        await Task.Delay(300);
        int before = lf.Writes;
        lf.Write("{\"n\":20}");
        await Task.Delay(300);
        Eq(before, lf.Writes, "latest file: the same state again writes nothing");
        lf.Write("{\"n\":21}");
        lf.Final("{\"final\":true}");
        await Task.Delay(400);
        Eq("{\"final\":true}", File.ReadAllText(ui), "latest file: the final state is last");
        lf.Write("{\"n\":22}");
        await Task.Delay(300);
        Eq("{\"final\":true}", File.ReadAllText(ui), "latest file: nothing after the final state");
    }
}
