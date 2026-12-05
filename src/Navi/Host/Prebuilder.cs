using Navi.Kit;
using System;
using System.Collections.Generic;
using System.Linq;
using Tizen.NUI;

namespace Navi
{
    /// <summary>
    /// Builds pages ahead in idle time after start (Android's host/Prebuilder.kt; CLAUDE.md → rows built in calm
    /// frames), so their first opening does not stall. One small step at a time, never a page in one go: the views, their
    /// place on the window, the cards of their recycling rows and grids a few a step (<see cref="Basics.BuildingAhead"/>:
    /// on the Q60R a page's views and pools in one step held the UI thread for 80–180 ms, 2026-11-28), the views its data
    /// needs (<see cref="Screen.PrepareViews"/>), the data, the background and the pictures the page warms, then one real
    /// GPU frame. A step waits while a key came in the last second, the fairy flies or the start's warm-up waits for Start or for calm
    /// (<see cref="IHost.Busy"/>); while she waits for the pages (<see cref="IHost.Hurry"/>) the pauses are short. The
    /// steps of a page that is shown meanwhile are dropped. Nothing runs while Navi is
    /// behind another app (<see cref="Pause"/> … <see cref="Resume"/>): what it loaded then stayed in memory past the
    /// pause's trim, and its work competed with the app starting in front. Android's step that records the page's display
    /// lists has no DALi counterpart (DALi records nothing on the CPU): the GPU frame lays it out and draws it once.
    ///
    /// Tizen also builds ahead what a page opens next (<see cref="AddAhead"/>, after every page: the likely views as
    /// their stack's spares, <see cref="Screen.BuildAhead"/>): one view or one card of its pool per step. DALi makes views
    /// on the UI thread only, and a view with its cards cost the first opening's key 0.2–1.4 s on the Q60R (Android makes
    /// them in a few ms, so it builds no views ahead). UI thread.
    /// </summary>
    sealed class Prebuilder
    {
        /// <summary>What the app does for it.</summary>
        public interface IHost
        {
            /// <summary>A key came within the last second, the fairy flies, or the warm-up waits for Start or for calm (<see cref="StartWarmup"/>): the next step waits.</summary>
            bool Busy { get; }
            /// <summary>The fairy waits for the pages (<see cref="PagesDone"/>): short pauses, also between two pages.</summary>
            bool Hurry { get; }
            /// <summary>/perf: the last key's age and the fairy's motion.</summary>
            string BusyWhy { get; }
            bool IsBuilt(string key);
            /// <summary>Builds page [key] hidden, not yet on the window (<see cref="Attach"/>).</summary>
            Screen BuildHidden(string key);
            /// <summary>Puts the hidden page [s] into the page container, at its place (nothing when it is there).</summary>
            void Attach(Screen s);
            bool IsCurrent(Screen s);
            /// <summary>[s] is still one of the pages (not dropped: a one-request page).</summary>
            bool IsLive(Screen s);
            /// <summary>Loads [s]'s background (it stays decoded for the first opening); [done] on the UI thread.</summary>
            void LoadBackground(Screen s, Action done);
        }

        sealed class Job
        {
            public readonly string Key;
            public Screen Screen;
            public int Step = Build;
            /// <summary>Counts the background requests: only the answer to the latest one counts (a pause asks again).</summary>
            public int Asked;
            /// <summary>Steps of building ahead what the page opens next (<see cref="Ahead"/>).</summary>
            public int Steps;
            /// <summary>The page's recycling rows and grids, their cards made a few a step (<see cref="Grow"/>).</summary>
            public List<IGrowable> Pools;
            public Job(string key) { Key = key; }
            public bool IsAhead => Step == Ahead;
        }

        const int Build = 0, Attach = 1, Grow = 2, Views = 3, Data = 4, Background = 5, Waiting = 6, Gpu = 7, Ahead = 8;
        static string StepName(int step) => step == Build ? "build" : step == Attach ? "attach" : step == Grow ? "grow" : step == Views ? "views"
            : step == Data ? "data" : step == Background ? "background" : step == Gpu ? "gpu" : step == Ahead ? "ahead" : "wait";
        /// <summary>
        /// Between two steps of a page: each lands in its own idle moment, between frames; while the fairy waits for the
        /// pages (<see cref="IHost.Hurry"/>: nothing moves on Start then) shorter, also between two pages.
        /// </summary>
        const uint StepMs = 60, HurriedMs = 30;
        /// <summary>Between two pages.</summary>
        const uint PageMs = 400;
        /// <summary>A grow step makes cards while it took less than this (one at least): one on the TV, many on a fast machine.</summary>
        const double GrowMs = 12;
        /// <summary>Busy (a key, the fairy flying): look again after this.</summary>
        const uint BusyMs = 250;
        /// <summary>The longest wait for a page's background and pictures (a decode takes well under a second).</summary>
        const uint WaitMs = 10_000;
        /// <summary>How long a page is drawn nearly transparent for its GPU frame (a few frames at 50–60 Hz).</summary>
        const uint GpuMs = 100;

        readonly IHost host;
        readonly List<Job> jobs = new List<Job>();
        // One timer per purpose, kept in fields (a collected NUI timer never fires).
        readonly Timer timer, wait, warm;
        Screen warming;
        bool scheduled, ticking;
        uint next;
        /// <summary>Navi is behind another app: no step runs (a tick that comes anyway finds this and stops).</summary>
        bool paused;

        public Prebuilder(IHost host)
        {
            this.host = host;
            timer = new Timer(StepMs);
            timer.Tick += (s, e) =>
            {
                ticks++;
                scheduled = false;
                var j = jobs.FirstOrDefault();
                string what = j == null ? "" : j.Key + " " + StepName(j.Step);
                long t0 = Navi.Core.Util.UiGuard.Start();
                var w0 = Diag.WorkCounts();
                ticking = true;
                try { Step(); }
                catch (Exception ex)
                {
                    // A step that throws must not stop the queue (nothing would schedule it again): the job goes.
                    Diag.Note("prebuild " + what + ": " + ex.GetType().Name + " " + ex.Message);
                    if (jobs.Count > 0) Done();
                }
                finally { ticking = false; }
                Navi.Core.Util.UiGuard.Done(t0, () => "prebuild " + what);
                // The preview: what the step gave DALi (its views, labels, texts, pictures), the measure of a step's TV time.
                if (w0 != null && what.EndsWith(" build", StringComparison.Ordinal) && Diag.WorkCounts() is long[] w1)
                    Diag.Note($"prebuild {what}: {w1[0] - w0[0]} views, {w1[1] - w0[1]} labels, {w1[2] - w0[2]} texts, {w1[3] - w0[3]} pictures");
                // DALi stops a timer whose tick returns false, also when the tick started it again (the Q60R, 2026-11-28:
                // one tick after the start, then nothing for minutes): the next step's timer starts after this tick.
                if (scheduled) { uint ms = next; Ui.Post(() => Arm(ms)); }
                return false;
            };
            wait = new Timer(WaitMs);
            wait.Tick += Ui.Tick("prebuild wait", () => { WaitedTooLong(); return false; });
            warm = new Timer(GpuMs);
            warm.Tick += Ui.Tick("prebuild warmed", () => { Warmed(); return false; });
        }

        /// <summary>
        /// Builds [keys] ahead, in this order, after the pages queued already and before what they open next (pages built
        /// meanwhile are skipped).
        /// </summary>
        public void Add(IEnumerable<string> keys)
        {
            int at = jobs.FindIndex(j => j.IsAhead);
            if (at < 0) at = jobs.Count;
            // A page built already is not queued again (its no-op job waited a page pause: the warm-up's end came late).
            foreach (var k in keys) if (!host.IsBuilt(k) && jobs.All(j => j.IsAhead || j.Key != k)) jobs.Insert(at++, new Job(k));
            Schedule(0);
        }

        /// <summary>
        /// Builds what page [s] opens next ahead (<see cref="Screen.BuildAhead"/>), after every page: when it was built
        /// ahead or shown, when it handed out what was built (a view pushed), when memory was trimmed.
        /// </summary>
        public void AddAhead(Screen s)
        {
            if (s == null || jobs.Any(j => j.IsAhead && j.Screen == s)) return;
            jobs.Add(new Job(s.Key) { Screen = s, Step = Ahead });
            Schedule(0);
        }

        /// <summary>
        /// [s] shows now: the parts of its build that still wait (<see cref="Basics.Ahead"/>) are made first, so it never
        /// shows without them (its recycling views grow themselves when their data comes). UI thread.
        /// </summary>
        public void Flush(Screen s)
        {
            var j = jobs.FirstOrDefault(x => !x.IsAhead && x.Screen == s && x.Pools != null);
            if (j == null) return;
            for (int i = 0; i < j.Pools.Count; i++)
                if (j.Pools[i] is AheadPart p && p.Pending) Basics.GrowingAhead(j.Pools, p, parts: false);
        }

        /// <summary>Nothing queued: every page and what they open next are built (/perf, tools/measure.py waits for it).</summary>
        public bool Idle => jobs.Count == 0;

        /// <summary>No page is queued (what they open next may be): the first pass is done.</summary>
        public bool PagesDone => jobs.All(j => j.IsAhead);

        /// <summary>The last queued page is done (<see cref="PagesDone"/>): the start's warm-up waits for it (<see cref="StartWarmup"/>).</summary>
        public Action OnPagesDone;

        int ticks, busyTicks;

        /// <summary>/perf: the steps run and waited, why it waits, paused, scheduled, the queue's length and head.</summary>
        public string State => $"ticks {ticks} busy {busyTicks} ({host.BusyWhy}) " + (paused ? "paused " : "") + (scheduled ? "scheduled " : "") + jobs.Count + ": "
            + string.Join(", ", jobs.Take(4).Select(j => j.Key + " " + StepName(j.Step) + (j.IsAhead ? " " + j.Steps : "")));

        /// <summary>Navi left the front (Pause): the queue rests; nothing is scheduled until <see cref="Resume"/>.</summary>
        public void Pause() => paused = true;

        /// <summary>
        /// Navi is in front again: the queue goes on. A page that waited for its background asks for it again (the
        /// pause's trim may have freed that picture).
        /// </summary>
        public void Resume()
        {
            if (!paused) return;
            paused = false;
            var j = jobs.FirstOrDefault();
            if (j != null && j.Step == Waiting) j.Step = Background;
            Schedule(0);
        }

        void Schedule(uint ms)
        {
            if (scheduled || paused || jobs.Count == 0) return;
            scheduled = true;
            if (ticking) next = ms; // started once the tick returned (above)
            else Arm(ms);
        }

        void Arm(uint ms)
        {
            if (paused) { scheduled = false; return; } // Resume schedules again
            timer.Interval = Math.Max(1u, ms);
            timer.Start();
        }

        /// <summary>When the running step began (<see cref="Navi.Core.Util.UiGuard.Start"/>).</summary>
        long stepAt;

        void Step()
        {
            stepAt = System.Diagnostics.Stopwatch.GetTimestamp();
            if (paused) return; // Resume schedules again
            var j = jobs.FirstOrDefault();
            if (j == null) return;
            if (host.Busy) { busyTicks++; Schedule(BusyMs); return; }
            var s = j.Screen;
            // Shown meanwhile: the app showed it for real (what it opens next is still built ahead, also while it shows).
            if (s != null && !j.IsAhead && host.IsCurrent(s)) { Done(); return; }
            switch (j.Step)
            {
                case Build:
                    if (host.IsBuilt(j.Key)) { Done(); return; }
                    // Its recycling rows and grids wait with their cards (made in the grow steps, or at once when data comes).
                    // The page's parts it names (Basics.Ahead) come in grow steps of their own.
                    j.Screen = Basics.BuildingAhead(() => host.BuildHidden(j.Key), out j.Pools, parts: true);
                    j.Step = Attach;
                    break;
                case Attach:
                    host.Attach(s);
                    j.Step = Grow;
                    break;
                case Grow:
                {
                    // Cards of the pools that still grow while the step is short (one at least); none left: on in this step.
                    bool grew = false;
                    // A deferred part of the page's build is a step of its own (it may make tens of views).
                    while (j.Pools.Count > 0 && (!grew || Navi.Core.Util.UiGuard.Ms(stepAt) < GrowMs && !(j.Pools[0] is AheadPart)))
                    {
                        bool part = j.Pools[0] is AheadPart;
                        if (Basics.GrowingAhead(j.Pools, j.Pools[0])) grew = true;
                        else j.Pools.RemoveAt(0);
                        if (part && grew) break;
                    }
                    if (grew) break;
                    j.Step = Views;
                    goto case Views;
                }
                case Views:
                    // The views the data needs, in a step of their own when the page has some (Musik's tabs).
                    j.Step = Data;
                    if (s.PrepareViews()) break;
                    goto case Data;
                case Data:
                    s.Prepare();
                    j.Step = Background;
                    break;
                case Background:
                {
                    j.Step = Waiting;
                    int ask = ++j.Asked;
                    // The answer to this request, for the page still first in the queue, while Navi is in front.
                    bool Answers() => jobs.FirstOrDefault() == j && j.Asked == ask && j.Step == Waiting && !paused;
                    // The background and the pictures the page warms: the GPU frame comes once both are there.
                    bool bg = false, pictures = false;
                    void Ready()
                    {
                        if (!bg || !pictures) return;
                        wait.Stop();
                        j.Step = Gpu;
                        Schedule(StepPause);
                    }
                    host.LoadBackground(s, () => { if (Answers()) { bg = true; Ready(); } });
                    s.WarmPictures(() => { if (Answers()) { pictures = true; Ready(); } });
                    // A load that never answers must not hold the pages after this one: this page then draws for the
                    // first time when it opens.
                    if (j.Step == Waiting) { wait.Stop(); wait.Start(); }
                    return;
                }
                case Waiting:
                    return; // the answer (or its timeout) goes on; another Add meanwhile must not poll
                case Gpu:
                    GpuWarm(s);
                    Done();
                    return;
                case Ahead:
                    if (!host.IsLive(s) || !s.BuildAhead()) { Done(); return; }
                    j.Steps++;
                    break;
            }
            Schedule(StepPause);
        }

        /// <summary>The pause before a page's next step.</summary>
        uint StepPause => host.Hurry ? HurriedMs : StepMs;

        void WaitedTooLong()
        {
            var j = jobs.FirstOrDefault();
            if (j == null || j.Step != Waiting || paused) return;
            Diag.Note("prebuild " + j.Key + ": no background or pictures after " + WaitMs + " ms, not drawn ahead");
            Done();
        }

        void Done()
        {
            var j = jobs.FirstOrDefault();
            if (j != null)
            {
                jobs.RemoveAt(0);
                bool worked = j.IsAhead ? j.Steps > 0 : j.Screen != null;
                if (j.IsAhead) { if (worked) Diag.Note($"built ahead {j.Key}: {j.Steps} steps @{Diag.SinceStartMs:F0}"); }
                else if (worked) { Diag.Note($"prebuilt {j.Key} @{Diag.SinceStartMs:F0}"); AddAhead(j.Screen); }
                if (worked && jobs.Count == 0) Diag.Note($"prebuild idle @{Diag.SinceStartMs:F0}");
                if (!j.IsAhead && PagesDone) OnPagesDone?.Invoke();
            }
            Schedule(host.Hurry ? HurriedMs : jobs.FirstOrDefault()?.IsAhead == true ? StepMs : PageMs);
        }

        /// <summary>
        /// Draws a prebuilt page for real for a few frames, nearly transparent above Start, so DALi lays it out, compiles
        /// its shaders and uploads its textures now instead of on the first opening.
        /// </summary>
        void GpuWarm(Screen s)
        {
            if (warming != null) Warmed();
            warming = s;
            s.Root.Opacity = 0.004f;
            s.Root.Show();
            warm.Start();
        }

        void Warmed()
        {
            warm.Stop();
            var s = warming;
            warming = null;
            if (s == null || host.IsCurrent(s)) return; // shown meanwhile: its own fade animates it
            s.Root.Hide();
            s.Root.Opacity = 1f;
        }
    }
}
