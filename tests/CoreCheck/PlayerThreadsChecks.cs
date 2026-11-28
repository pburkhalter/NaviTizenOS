using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Player;
using static Check;

/// <summary>
/// The player's threads on real ones (Android's Resolution, Reports, Releases, HandlerTimers and StreamProbe, which its
/// JVM tests leave out): reports in order behind each other and a failing one; the release queue's wait; a resolution
/// with the TV's device and the menu's quality, ordered behind the reports; the main-thread timers; the probe's status
/// against a loopback server and a closed port.
/// </summary>
static class PlayerThreadsChecks
{
    sealed class Lib : MediaLibraryBase
    {
        public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>();
        public PlaybackDevice Device;
        public override string Id => "lib";
        public override string Name => "Lib";
        public override PluginStatus Status() => new PluginStatus(true, "");
        public override Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5) => Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[0]);

        public override async Task Report(PlaybackReport r)
        {
            // The STOP takes long on the server (it ends a transcode): what comes after still waits for it.
            if (r.Event == PlaybackEvent.Stop) await Task.Delay(80).ConfigureAwait(false);
            if (r.Event == PlaybackEvent.Pause) throw new InvalidOperationException("server said no");
            Log.Enqueue(r.Event + " " + r.PositionMs);
        }

        public override Task<PlaybackSource> Playback(string itemId, PlaybackDevice device, long startMs = -1, int? audioIndex = null, int? subtitleIndex = null,
            PlaybackFallback fallback = PlaybackFallback.None)
        {
            Device = device;
            Log.Enqueue("playback " + itemId + " " + fallback);
            if (itemId == "gone") throw new System.IO.IOException("404");
            return Task.FromResult(new PlaybackSource(itemId, "http://s/" + itemId, null, PlayMethod.DirectPlay, startMs, 1000, itemId,
                audioIndex: audioIndex, subtitleIndex: subtitleIndex));
        }
    }

    static bool Wait(Func<bool> done, int ms = 3000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!done() && DateTime.UtcNow < end) Thread.Sleep(5);
        return done();
    }

    static void Run()
    {
        ReportsInOrder();
        ReleasesWait();
        Resolutions();
        Timers();
        Probe();
    }

    static void ReportsInOrder()
    {
        var lib = new Lib();
        var src = PlayerTest.Source();
        Reports.Send(lib, new PlaybackReport(PlaybackEvent.Start, src, 0, false));
        Reports.Send(lib, new PlaybackReport(PlaybackEvent.Pause, src, 5, true));
        Reports.Send(lib, new PlaybackReport(PlaybackEvent.Stop, src, 10, false));
        // The next item's resolution queues behind the STOP (a new stream of the same item: the server ends the old job first).
        var done = new ManualResetEventSlim();
        new Resolution(lib, "next", 0).Start(ordered: true).Observe(_ => done.Set());
        Reports.Send(lib, new PlaybackReport(PlaybackEvent.Start, src, 0, false));
        True(Wait(() => lib.Log.Count == 4) && done.Wait(3000), "reports: all ran");
        Eq("Start 0|Stop 10|playback next None|Start 0", string.Join("|", lib.Log), "reports: in order, a failed one skipped, the thread goes on");
    }

    static void ReleasesWait()
    {
        True(Releases.Await(10), "releases: nothing queued");
        var gate = new ManualResetEventSlim();
        int freed = 0;
        Releases.Release(() => { gate.Wait(2000); Interlocked.Increment(ref freed); });
        Releases.Release(() => Interlocked.Increment(ref freed));
        True(Releases.Busy, "releases: busy while one runs");
        True(!Releases.Await(50), "releases: the wait times out");
        gate.Set();
        True(Releases.Await(2000), "releases: every queued release done");
        Eq(2, freed, "releases: both, in order");
        True(!Releases.Busy, "releases: idle");
        Releases.Release(() => throw new InvalidOperationException("platform"));
        True(Releases.Await(2000) && !Releases.Busy, "releases: a failing release does not stop the queue");
    }

    static void Resolutions()
    {
        var lib = new Lib();
        DeviceCaps.Use(DeviceFacts.Assumed);
        Resolution got = null;
        var done = new ManualResetEventSlim();
        var r = new Resolution(lib, "m1", 95_000, audioIndex: 2, quality: 6_000_000).Start();
        r.Observe(x => { got = x; done.Set(); });
        True(done.Wait(3000), "resolution: answered on the main thread");
        Eq("m1", got?.Source?.ItemId, "resolution: the source");
        True(got.Done && got.Error == null && got.Explicit, "resolution: done, explicit tracks");
        Eq(6_000_000, lib.Device.MaxBitrate, "resolution: the quality's limit");
        Eq("Navi (Samsung TV)", lib.Device.Name, "resolution: the TV's device");
        // Original: far above any file; Automatisch: the TV's own.
        var original = new ManualResetEventSlim();
        new Resolution(lib, "m1", 0, quality: Quality.Original).Start().Observe(_ => original.Set());
        True(original.Wait(3000), "resolution original: answered");
        Eq(Quality.Unlimited, lib.Device.MaxBitrate, "resolution original: unlimited");
        // A failure reaches the observer as its error; an observer added later gets it at once.
        var failed = new Resolution(lib, "gone", 0, fallback: PlaybackFallback.Remux).Start();
        True(Wait(() => failed.Done), "resolution failed: done");
        True(failed.Source == null && failed.Error is System.IO.IOException, "resolution failed: the error");
        Resolution late = null;
        Bg.OnMain(() => { failed.Observe(x => late = x); return 0; });
        Eq(failed, late, "resolution: a late observer at once");
        // Cancelled: nothing reaches the screen that left.
        bool told = false;
        var gone = new Resolution(lib, "m2", 0);
        gone.Observe(_ => told = true);
        gone.Cancel();
        gone.Start();
        True(Wait(() => gone.Done), "resolution cancelled: still resolves");
        True(!told, "resolution cancelled: nobody told");
    }

    static void Timers()
    {
        var t = new PostTimers();
        var ran = new ConcurrentQueue<string>();
        Action a = () => ran.Enqueue("a"), b = () => ran.Enqueue("b"), c = () => ran.Enqueue("c");
        Bg.OnMain(() =>
        {
            t.PostDelayed(b, 60);
            t.PostDelayed(a, 10);
            t.PostDelayed(c, 30);
            t.Cancel(c);
            t.Post(() => ran.Enqueue("now"));
            return 0;
        });
        True(Wait(() => ran.Count >= 3), "timers: ran");
        Thread.Sleep(80);
        Eq("now|a|b", string.Join("|", ran), "timers: in time order, the cancelled one not");
    }

    static void Probe()
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        string range = null;
        var serve = Task.Run(() =>
        {
            for (int i = 0; i < 2; i++)
                using (var client = server.AcceptTcpClient())
                {
                    var s = client.GetStream();
                    var buf = new byte[4096];
                    int n = s.Read(buf, 0, buf.Length);
                    var req = Encoding.ASCII.GetString(buf, 0, n);
                    range = req.Split('\n').FirstOrDefault(l => l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))?.Trim();
                    var status = req.StartsWith("GET /gone") ? "404 Not Found" : "206 Partial Content";
                    var answer = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Length: 1\r\nConnection: close\r\n\r\nx");
                    s.Write(answer, 0, answer.Length);
                }
        });
        Eq(404, StreamProbe.Status("http://127.0.0.1:" + port + "/gone", new Dictionary<string, string> { ["Authorization"] = "x" }), "probe: 404");
        Eq(206, StreamProbe.Status("http://127.0.0.1:" + port + "/stream", null), "probe: 206 for the first byte");
        Eq("Range: bytes=0-0", range, "probe: one byte asked");
        serve.Wait(3000);
        server.Stop();
        // The port is closed now: refused.
        Eq(StreamProbe.Unreachable, StreamProbe.Status("http://127.0.0.1:" + port + "/stream", null), "probe: a closed port is unreachable");
        Eq(200, StreamProbe.Status("file:///x.mp4", null), "probe: not HTTP, left to the platform");
    }
}
