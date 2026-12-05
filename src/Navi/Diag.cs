using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;

namespace Navi
{
    /// <summary>
    /// Measurements: time marks since the process started (cold start), frame intervals of the fairy loop against
    /// the wanted interval, the UI thread's time per key, notes (probes, launches, errors). Served as JSON by
    /// <see cref="LocalServer"/> (/diag, /perf) and written to dlog (tag NAVI); the performance overlay taps frames and
    /// keys while it shows (<see cref="PerfOverlay"/>).
    /// </summary>
    static class Diag
    {
        const string Tag = "NAVI";
        static readonly DateTime ProcessStart = SafeStart();
        static readonly List<string> marks = new List<string>();
        static readonly List<string> notes = new List<string>();
        static readonly List<float> frames = new List<float>();
        static readonly List<float> keys = new List<float>();
        static int late, total, gc0, gc1, gc2, keyTotal;
        static float lastKey = -1;
        public static string Listen = "not started";

        /// <summary>The shown page and its top view ("watch/DetailsPage"), for the key frames (App sets it).</summary>
        public static Func<string> Where = () => null;

        /// <summary>The performance overlay's taps, set only while it shows (UI thread): a frame interval in ms and whether it was late.</summary>
        public static Action<float, bool> FrameTap;
        /// <summary>The same for a key's handling time in ms.</summary>
        public static Action<float> KeyTap;

        static DateTime SafeStart()
        {
            try { return Process.GetCurrentProcess().StartTime; } catch { return DateTime.Now; }
        }

        public static double SinceStartMs => (DateTime.Now - ProcessStart).TotalMilliseconds;

        public static void Mark(string what)
        {
            string s = $"{what} @{SinceStartMs:F0} ms";
            lock (marks) marks.Add(s);
            Log(s);
        }

        public static void Note(string s)
        {
            lock (notes) { notes.Add(s); if (notes.Count > 80) notes.RemoveAt(0); }
            RunLog.Add(s);
            Log(s);
        }

        public static void Log(string s)
        {
            try { Tizen.Log.Info(Tag, s); } catch { }
        }

        /// <summary>
        /// One frame interval in ms against the wanted interval; late = more than 1.5 × wanted. In the first minute every
        /// frame over 80 ms is noted with its time and the GCs since the previous one (start stutter, see CLAUDE.md).
        /// </summary>
        public static void Frame(float ms, float wanted)
        {
            bool isLate = ms > wanted * 1.5f;
            lock (frames)
            {
                frames.Add(ms);
                total++;
                if (isLate) late++;
                if (ms > 80 && SinceStartMs < 60_000)
                {
                    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                    Note($"slow frame {ms:F0} ms @{SinceStartMs:F0} gc {g0 - gc0}/{g1 - gc1}/{g2 - gc2}");
                    gc0 = g0; gc1 = g1; gc2 = g2;
                }
                if (frames.Count >= 2000) frames.RemoveRange(0, 1000);
            }
            FrameTap?.Invoke(ms, isLate);
            KeyFrames(ms);
        }

        /// <summary>
        /// The UI thread's time for one key (App.HandleKey: the focus move, the page's own work, views built for it); DALi's
        /// layout and rendering after it are not in it. Android has no counterpart (its frame times hold it).
        /// </summary>
        public static void Key(float ms)
        {
            lock (keys)
            {
                keys.Add(ms);
                keyTotal++;
                lastKey = ms;
                if (keys.Count >= 2000) keys.RemoveRange(0, 1000);
                if (openKey != null && openKey.Ms < 0) openKey.Ms = ms;
            }
            KeyTap?.Invoke(ms);
        }

        // ---- slow UI-thread sections (UiGuard): where the main thread was held, by origin -------------------------------

        sealed class Slow
        {
            public int N;
            public double Max, Total, LastAt;
        }

        /// <summary>Since the start (/diag) and since the last <see cref="Reset"/> (/perf).</summary>
        static readonly Dictionary<string, Slow> slowAll = new Dictionary<string, Slow>(), slowStep = new Dictionary<string, Slow>();

        /// <summary>
        /// A UI-thread section over <see cref="Navi.Core.Util.UiGuard.SlowMs"/> (set as UiGuard's report): counted per
        /// origin; the first one of an origin is also a note (/diag, dlog) with its time since the start.
        /// </summary>
        public static void SlowUi(string origin, double ms)
        {
            bool first;
            lock (slowAll)
            {
                first = Add(slowAll, origin, ms);
                Add(slowStep, origin, ms);
            }
            if (first) Note($"slow ui {origin}: {ms:F0} ms @{SinceStartMs:F0}");
        }

        /// <summary>
        /// The Mac preview's estimate of what a UI-thread section costs the Q60R (UiGuard.Cost from the stand-in's work
        /// counts: <see cref="TvMs"/>), by origin: /diag `tvCost` since the start, /perf `tvCost` since its reset.
        /// </summary>
        static readonly Dictionary<string, Slow> costAll = new Dictionary<string, Slow>(), costStep = new Dictionary<string, Slow>();

        /// <summary>
        /// The Q60R's milliseconds for DALi work: a view made, a label made, a text set, a picture set. Fitted to its /diag of
        /// 2026-12-05 against the preview's counts of the same prebuild steps where its own code was little (Ansehen 108
        /// views / 48 labels: 72 ms, Musik 106 / 45: 59 ms); the pages with much code of their own took 2–10× their counts
        /// (Spielen 40 / 15: 316 ms), the one-time compiling that <see cref="JitWarm"/> moves to a worker. So the estimate
        /// is the lasting part of a step's cost, not its first time.
        /// </summary>
        public const double TvViewMs = 0.3, TvLabelMs = 0.8, TvTextMs = 0.5, TvPictureMs = 0.3;

        /// <summary>The work counted so far as Q60R milliseconds (the preview; 0 on the TV).</summary>
        public static double TvMs()
        {
            var c = Counts.Now();
            return c.Views < 0 ? 0 : c.Views * TvViewMs + c.Labels * TvLabelMs + c.Texts * TvTextMs + c.Pictures * TvPictureMs;
        }

        /// <summary>The preview's counts so far (views, labels, texts, pictures), or null on the TV.</summary>
        public static long[] WorkCounts()
        {
            var c = Counts.Now();
            return c.Views < 0 ? null : new[] { c.Views, c.Labels, c.Texts, c.Pictures };
        }

        /// <summary>The preview: a section estimated over UiGuard.CostMs on the TV.</summary>
        public static void CostUi(string origin, double ms)
        {
            lock (slowAll)
            {
                Add(costAll, origin, ms);
                Add(costStep, origin, ms);
            }
        }

        /// <summary>The preview's estimates (UiGuard's cost hooks), set at the start.</summary>
        public static void CountCosts()
        {
            if (!Counted) return;
            Navi.Core.Util.UiGuard.Cost = TvMs;
            Navi.Core.Util.UiGuard.ReportCost = CostUi;
        }

        static bool Add(Dictionary<string, Slow> into, string origin, double ms)
        {
            bool first = !into.TryGetValue(origin, out var e);
            if (first) into[origin] = e = new Slow();
            e.N++;
            e.Total += ms;
            e.Max = Math.Max(e.Max, ms);
            e.LastAt = SinceStartMs;
            return first;
        }

        /// <summary>The slowest origins first (at most [max]): origin, n, maxMs, totalMs, lastAt.</summary>
        static List<object> SlowList(Dictionary<string, Slow> from, int max)
        {
            lock (slowAll)
                return from.OrderByDescending(kv => kv.Value.Max).Take(max).Select(kv => (object)new Dictionary<string, object>
                {
                    ["origin"] = kv.Key, ["n"] = kv.Value.N, ["maxMs"] = Math.Round(kv.Value.Max, 1),
                    ["totalMs"] = Math.Round(kv.Value.Total), ["lastAt"] = Math.Round(kv.Value.LastAt),
                }).ToList();
        }

        public static void Reset()
        {
            lock (slowAll) { slowStep.Clear(); costStep.Clear(); }
            lock (frames) { frames.Clear(); late = 0; total = 0; }
            lock (keys) { keys.Clear(); keyTotal = 0; lastKey = -1; keyFrames.Clear(); openKey = lastKeyFrame = null; }
        }

        // ---- a key's frame: what a key (a first opening above all) gives the UI thread before the next frame ----------

        /// <summary>
        /// One key since the last <see cref="Reset"/> (tools/measure.py → first openings): its handling's time, the frame
        /// interval that followed it (the key's frame: the key and everything that ran before the fairy's next tick), and
        /// in the preview the work done in it — views and labels created, label texts set (each a re-layout on the TV),
        /// pictures set — then the busiest frame after it until the next key (rows bound in steps show here). The TV has
        /// no counters (−1): its frame intervals are the reading there.
        /// </summary>
        sealed class KeyFrame
        {
            public string Key, Page;
            public float Ms = -1, FrameMs = -1, MaxFrameAfter = -1;
            public Counts At, Work, MaxAfter, After;
            public int FramesAfter;
            public bool Open = true;
        }

        /// <summary>The preview's work counters (<c>Navi.Preview.Work</c>); all −1 on the TV.</summary>
        struct Counts
        {
            public long Views, Labels, Texts, Pictures;

            public static Counts Now()
            {
#if PREVIEW
                return new Counts { Views = Preview.Work.Views, Labels = Preview.Work.Labels, Texts = Preview.Work.Texts, Pictures = Preview.Work.Pictures };
#else
                return new Counts { Views = -1, Labels = -1, Texts = -1, Pictures = -1 };
#endif
            }

            public Counts Minus(Counts o) => Views < 0 ? this : new Counts { Views = Views - o.Views, Labels = Labels - o.Labels, Texts = Texts - o.Texts, Pictures = Pictures - o.Pictures };
            public Counts Max(Counts o) => new Counts { Views = Math.Max(Views, o.Views), Labels = Math.Max(Labels, o.Labels), Texts = Math.Max(Texts, o.Texts), Pictures = Math.Max(Pictures, o.Pictures) };
            public Counts Plus(Counts o) => Views < 0 ? this : new Counts { Views = Views + o.Views, Labels = Labels + o.Labels, Texts = Texts + o.Texts, Pictures = Pictures + o.Pictures };

            public Dictionary<string, object> Json() => new Dictionary<string, object> { ["views"] = Views, ["labels"] = Labels, ["texts"] = Texts, ["pictures"] = Pictures };
        }

        static readonly List<KeyFrame> keyFrames = new List<KeyFrame>();
        /// <summary>The work is counted (the preview); the TV reads only times.</summary>
        static readonly bool Counted = Counts.Now().Views >= 0;
        static KeyFrame openKey, lastKeyFrame;
        static Counts frameAt;

        /// <summary>A key (or a developer navigate) begins on the UI thread: its frame is counted from here.</summary>
        public static void KeyBegin(string key)
        {
            var now = Counts.Now();
            lock (keys)
            {
                openKey = new KeyFrame { Key = key, At = now };
                keyFrames.Add(openKey);
                if (keyFrames.Count > 300) keyFrames.RemoveAt(0);
            }
        }

        /// <summary>
        /// The open key's own handling time: from <see cref="Key"/>, or from a developer navigate (which is no key: it stays
        /// out of the keys' statistics).
        /// </summary>
        public static void KeyEnded(float ms)
        {
            lock (keys) if (openKey != null && openKey.Ms < 0) openKey.Ms = ms;
        }

        /// <summary>A frame of the frame loop: it closes the open key's frame, or adds to the work after the last key.</summary>
        static void KeyFrames(float ms)
        {
            var now = Counts.Now();
            lock (keys)
            {
                var k = openKey;
                if (k != null && k.Open)
                {
                    k.Open = false;
                    k.FrameMs = ms;
                    k.Work = now.Minus(k.At);
                    k.Page = Where();
                    lastKeyFrame = k;
                    openKey = null;
                }
                else if (lastKeyFrame != null)
                {
                    var w = now.Minus(frameAt);
                    var l = lastKeyFrame;
                    l.FramesAfter++;
                    l.MaxFrameAfter = Math.Max(l.MaxFrameAfter, ms);
                    l.MaxAfter = l.MaxAfter.Max(w);
                    l.After = l.After.Plus(w);
                    // The preview names a frame that made views after a key (rows built at once, a view made late).
                    if (w.Views > 12 || w.Labels > 5) Note($"busy frame after {l.Key}: {w.Views} views, {w.Labels} labels, {w.Texts} texts ({Where()}) @{SinceStartMs:F0}");
                }
            }
            frameAt = now;
        }

        /// <summary>
        /// Frames and keys since the last <see cref="Reset"/> as numbers for /perf (ms, nearest rank like the overlay;
        /// −1 without any): frames n, late, p50, p90, p99, max; keys n, p50, p90, max, last.
        /// </summary>
        public static Dictionary<string, object> Numbers()
        {
            Dictionary<string, object> Stats(List<float> list, int n, params int[] ps)
            {
                var sorted = list.ToArray();
                Array.Sort(sorted);
                var d = new Dictionary<string, object> { ["n"] = n };
                foreach (var p in ps) d["p" + p] = sorted.Length == 0 ? -1f : sorted[Core.Util.FrameWindow.Rank(sorted.Length, p)];
                d["max"] = sorted.Length == 0 ? -1f : sorted[sorted.Length - 1];
                return d;
            }
            Dictionary<string, object> f, k;
            lock (frames) { f = Stats(frames, total, 50, 90, 99); f["late"] = late; }
            var list = new List<object>();
            lock (keys)
            {
                k = Stats(keys, keyTotal, 50, 90);
                k["last"] = lastKey;
                foreach (var e in keyFrames)
                    list.Add(new Dictionary<string, object>
                    {
                        ["key"] = e.Key, ["page"] = e.Page, ["ms"] = e.Ms, ["frameMs"] = e.FrameMs,
                        ["work"] = e.Open || !Counted ? null : e.Work.Json(), ["framesAfter"] = e.FramesAfter, ["maxFrameAfter"] = e.MaxFrameAfter,
                        ["maxAfter"] = Counted ? e.MaxAfter.Json() : null, ["after"] = Counted ? e.After.Json() : null,
                    });
            }
            return new Dictionary<string, object> { ["frames"] = f, ["keys"] = k, ["keyFrames"] = list, ["slowUi"] = SlowList(slowStep, 20),
                ["tvCost"] = Counted ? SlowList(costStep, 20) : null };
        }

        static string FrameStats()
        {
            if (frames.Count == 0) return "none";
            var f = frames.OrderBy(x => x).ToList();
            float P(double q) => f[Math.Min(f.Count - 1, (int)(q * f.Count))];
            return $"n={total} p50={P(0.5):F1}ms p90={P(0.9):F1}ms p99={P(0.99):F1}ms max={f[f.Count - 1]:F0}ms late={late}";
        }

        /// <summary>Which of the TV's own local interfaces can the app reach?</summary>
        public static void Probe()
        {
            var lan = Navi.Core.Api.ApiStore.LanAddress() ?? "127.0.0.1"; // IP Control answers on the TV's LAN address only
            foreach (var (host, port) in new[] { ("127.0.0.1", 1515), (lan, 1515), ("127.0.0.1", 8001), ("127.0.0.1", 8002) })
            {
                try
                {
                    using (var c = new TcpClient())
                    {
                        var t = c.ConnectAsync(host, port);
                        Note($"probe {host}:{port} " + (t.Wait(1500) && c.Connected ? "open" : "timeout"));
                    }
                }
                catch (Exception e) { Note($"probe {host}:{port} closed ({e.GetBaseException().GetType().Name})"); }
            }
        }

        public static string Json()
        {
            string m, n, fr;
            lock (marks) m = string.Join(",", marks.Select(Navi.Core.Json.Quote));
            lock (notes) n = string.Join(",", notes.Select(Navi.Core.Json.Quote));
            lock (frames) fr = FrameStats();
            var cost = Counted ? ",\"tvCost\":" + Navi.Core.Json.Write(SlowList(costAll, 40)) : "";
            return $"{{\"app\":\"navi-tizen\",\"listen\":{Navi.Core.Json.Quote(Listen)},\"marks\":[{m}],\"notes\":[{n}],\"frames\":{Navi.Core.Json.Quote(fr)},\"slowUi\":{Navi.Core.Json.Write(SlowList(slowAll, 40))}{cost}}}";
        }
    }
}
