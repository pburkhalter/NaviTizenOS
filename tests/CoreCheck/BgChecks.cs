using System;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using static Check;

/// <summary>Core's Bg (Android's core/Bg.kt): the main-thread queue, OnMain's wait and drop rule, the io threads.</summary>
static class BgChecks
{
    static async Task RunAsync()
    {
        int mainThread = -1;
        Eq(42, Bg.OnMain(() => { mainThread = Thread.CurrentThread.ManagedThreadId; return 42; }), "on main: the result");
        True(mainThread != Thread.CurrentThread.ManagedThreadId, "on main: another thread");
        try { Bg.OnMain<int>(() => throw new InvalidOperationException("boom")); Fail("on main: no exception"); }
        catch (InvalidOperationException e) { Eq("boom", e.Message, "on main: the block's exception"); }
        // A busy main thread: the caller is told after 3 s, and a block that had not started is dropped.
        using (var release = new ManualResetEventSlim())
        {
            Bg.Post(() => release.Wait(5000));
            bool ran = false;
            var t0 = DateTime.UtcNow;
            try { Bg.OnMain(() => ran = true); Fail("on main busy: no timeout"); }
            catch (TimeoutException) { Pass(); }
            True((DateTime.UtcNow - t0).TotalMilliseconds < 4000, "on main busy: about 3 s");
            release.Set();
            Eq(7, Bg.OnMain(() => 7), "on main: free again");
            Eq(false, ran, "on main busy: the late block was dropped");
        }
        var io = await Bg.Io.StartNew(() => Thread.CurrentThread.Name);
        Eq("navi-io", io, "io: its own threads");
    }
}
