using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Util;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Timer = Tizen.NUI.Timer;

namespace Navi
{
    /// <summary>
    /// "Leistungsanzeige" (config <c>debug.perfOverlay</c>, Einstellungen → System → Entwicklung; Android's
    /// debug/PerfOverlay.kt): what Navi's UI does, on a small plate in the top right corner, once a second: frames per
    /// second of Navi's frame loop (the fairy's; 0 while it rests: she is away or off, the player shows — like Android's
    /// idle UI), the late ones (over 1.5 × the wanted interval) in that second and since the plate is on, the intervals'
    /// p50 / p90 / max, CPU of the process (100 % = one core); PSS with its graphics part (RSS where smaps is not
    /// readable), the managed heap and the anonymous memory (every 5 s); the page and its number of views (counted when
    /// the page changes); the UI thread's time for the last key and the slowest one. The display's refresh rate and the
    /// GPU time are "–": DALi on API 5 tells neither (<see cref="PerfText"/>).
    ///
    /// It must not change what it measures, and costs nothing while off:
    /// - Frames and keys come from <see cref="Diag"/>'s taps, set only while the plate shows: nothing runs per frame for it.
    /// - The plate is a layer of its own above every other (raised again once a second when the player's came later);
    ///   nothing in it takes the focus or the pointer, and it is not among the page's views. Its size is fixed; seven
    ///   one-line labels, each text set only when it changed, at most once a second (spike S3: a label's re-layout costs
    ///   3–6 ms on the Q60R, so one label per line, not one text for all).
    /// - CPU and memory are read on a thread of its own (smaps every 5 s), whose own CPU time is left out.
    /// - The config listener exists while Navi is in front (<see cref="DevTools"/>); taps, thread, timer and layer only
    ///   while the setting is on.
    /// UI thread (but the sampler).
    /// </summary>
    sealed class PerfOverlay
    {
        // Android's plate (navi/debug/01): 16 px from the top right corner, 544 × 226, corners of 16, opaque #101418 (over
        // the top bar the clock and the gear showed through); seven lines of 24 px text, 28 px apart from 14 px inside,
        // 20 px from its left edge.
        const int Edge = 16, Width = 544, Height = 226, Radius = 16, PadX = 20, PadY = 14, Lines = 7;
        const float TextPx = 24f;
        const uint Fill = 0xFF101418, Ink = 0xFFFFFFFF;

        static PerfOverlay session;

        readonly Func<(string key, View root)> page;
        Config cfg;
        /// <summary>False after <see cref="Detach"/>: a config change already posted must not start it again.</summary>
        bool attached = true;
        Sampler sampler;
        Layer layer;
        View plate;
        readonly TextLabel[] labels = new TextLabel[Lines];
        readonly string[] shown = new string[Lines];
        // Kept in a field: a collected NUI timer stops.
        Timer tick;
        readonly FrameWindow window = new FrameWindow();
        readonly Stopwatch since = new Stopwatch();
        long jankAll;
        float lastKey = -1, maxKey = -1;
        string countedKey;
        View countedRoot;
        int views;
        PerfText text;

        PerfOverlay(Func<(string key, View root)> page) { this.page = page; }

        /// <summary>Navi in front: shows the plate while the setting is on and follows its changes. [page]: the shown page's key and views.</summary>
        public static void Attach(Func<(string key, View root)> page)
        {
            if (session != null) return;
            var s = session = new PerfOverlay(page);
            if (PluginRegistry.Ready) s.Listen();
            else Services.Ready.ContinueWith(_ => Ui.Post(() => { if (session == s) s.Listen(); }), TaskScheduler.Default);
        }

        /// <summary>Navi behind another app: listener, taps, thread, timer and layer go.</summary>
        public static void Detach()
        {
            var s = session;
            if (s == null) return;
            session = null;
            s.attached = false;
            s.cfg?.ClearListeners(s);
            s.Stop();
        }

        /// <summary>The plate while it shows (the scene export draws it), else null.</summary>
        public static View Plate => session?.plate;

        void Listen()
        {
            cfg = PluginRegistry.Config;
            cfg.OnChange(this, Sync);
            Sync();
        }

        /// <summary>On or off as the config says.</summary>
        void Sync()
        {
            if (attached && cfg.DebugPerfOverlay) Start(); else Stop();
        }

        void Start()
        {
            if (sampler != null) return;
            text = new PerfText();
            sampler = new Sampler();
            ShowPlate();
            Diag.FrameTap = (ms, late) => window.Add(ms, late);
            Diag.KeyTap = ms =>
            {
                lastKey = ms;
                if (ms > maxKey) maxKey = ms;
            };
            since.Restart();
            tick = new Timer(1000);
            tick.Tick += Ui.Tick("performance overlay", () => { Show(); return true; }, keepOnError: true);
            tick.Start();
        }

        void Stop()
        {
            var s = sampler;
            if (s == null) return;
            sampler = null;
            s.Quit();
            Diag.FrameTap = null;
            Diag.KeyTap = null;
            tick.Stop();
            tick.Dispose();
            tick = null;
            layer.Remove(plate);
            Window.Instance.RemoveLayer(layer);
            Ui.DisposeTree(plate);
            layer.Dispose();
            layer = null;
            plate = null;
            for (int i = 0; i < Lines; i++) { labels[i] = null; shown[i] = null; }
            window.Take();
            jankAll = 0;
            lastKey = maxKey = -1;
            countedKey = null;
            countedRoot = null;
        }

        void ShowPlate()
        {
            layer = new Layer();
            Window.Instance.AddLayer(layer);
            plate = new View();
            Ui.TopLeftPlaced(plate);
            plate.Size2D = new Size2D(Width, Height);
            plate.Position2D = new Position2D(Ui.W - Edge - Width, Edge);
            var bg = Basics.NinePatch(Basics.Fill(Radius));
            bg.Size2D = new Size2D(Width, Height);
            Basics.Tint(bg, Fill);
            plate.Add(bg);
            int line = (int)Fonts.LineHeight(TextPx);
            for (int i = 0; i < Lines; i++)
            {
                // The first line says it is waiting for its first second (Android: "…").
                var l = Labels.Label(i == 0 ? "…" : "", TextPx / 2f, Fonts.Regular, Ink);
                l.Size2D = new Size2D(Width - 2 * PadX, line);
                l.Position2D = new Position2D(PadX, PadY + i * line);
                plate.Add(l);
                labels[i] = l;
                shown[i] = l.Text;
            }
            layer.Add(plate);
        }

        /// <summary>Once a second: the numbers of the second that passed; a label changes only for a new text.</summary>
        void Show()
        {
            if (plate == null) return;
            long ms = since.ElapsedMilliseconds;
            since.Restart();
            var f = window.Take();
            jankAll += f.Late;
            // Frames per second of this interval (a stalled UI thread makes the tick late: counted per second, not per tick).
            int fps = ms <= 0 ? f.Frames : (int)Math.Round(f.Frames * 1000.0 / ms);
            var r = sampler.Latest;
            var (key, root) = page();
            if (key != countedKey || !ReferenceEquals(root, countedRoot))
            {
                countedKey = key;
                countedRoot = root;
                views = DevTools.Count(root);
            }
            Set(0, text.Frames(fps, f.Late, jankAll));
            Set(1, text.Times(f));
            Set(2, text.GpuCpu(r.Cpu));
            Set(3, text.Memory(r.Memory));
            Set(4, text.Heap(r.Memory));
            Set(5, text.Page(key, views));
            Set(6, text.Keys(lastKey, maxKey));
            // The player's layer comes with its first video: the plate stays above it.
            if (layer.Depth + 1 < Window.Instance.LayerCount) layer.RaiseToTop();
        }

        void Set(int i, string s)
        {
            if (shown[i] == s) return;
            shown[i] = s;
            labels[i].Text = s;
        }

        /// <summary>
        /// One period with the plate on: a thread that reads the process's CPU time once a second (on a fixed grid: a late
        /// sample makes the next interval shorter, never longer) and its memory every 5 s; the UI takes the newest reading.
        /// </summary>
        sealed class Sampler
        {
            public sealed class Reading
            {
                /// <summary>CPU of the process but this thread in % of one core; −1 before the first second.</summary>
                public readonly int Cpu;
                public readonly ProcStats.Memory Memory;
                public Reading(int cpu, ProcStats.Memory memory) { Cpu = cpu; Memory = memory; }
            }

            readonly ManualResetEventSlim quit = new ManualResetEventSlim();
            volatile Reading latest = new Reading(-1, null);

            public Sampler() => new Thread(Run) { IsBackground = true, Name = "navi-perf" }.Start();

            public Reading Latest => latest;

            public void Quit() => quit.Set();

            void Run()
            {
                var wall = Stopwatch.StartNew();
                var mem = ProcStats.ReadMemory();
                latest = new Reading(-1, mem);
                long lastAt = wall.ElapsedMilliseconds, lastCpu = ProcStats.CpuMs(), lastOwn = ProcStats.ThreadCpuMs();
                long nextAt = lastAt + 1000;
                for (int ticks = 1; ; ticks++)
                {
                    if (quit.Wait((int)Math.Max(0, nextAt - wall.ElapsedMilliseconds))) return;
                    // Reading smaps costs a few ms of this thread: every 5 s is enough (before the CPU time, so it is left out).
                    if (ticks % 5 == 0) mem = ProcStats.ReadMemory();
                    long now = wall.ElapsedMilliseconds, cpu = ProcStats.CpuMs(), own = ProcStats.ThreadCpuMs();
                    long span = Math.Max(1, now - lastAt);
                    long busy = Math.Max(0, cpu - lastCpu - (own >= 0 && lastOwn >= 0 ? own - lastOwn : 0));
                    latest = new Reading(cpu < 0 || lastCpu < 0 ? -1 : (int)((busy * 100 + span / 2) / span), mem);
                    lastAt = now;
                    lastCpu = cpu;
                    lastOwn = own;
                    nextAt += 1000;
                    if (nextAt <= now) nextAt = now + 1000;
                }
            }
        }
    }
}
