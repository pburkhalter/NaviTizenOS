using System;
using System.Diagnostics;
using Tizen.NUI;

namespace Navi
{
    /// <summary>
    /// The fairy's frame loop (Android: FairyLayer's choreographer callbacks; here a NUI timer): 50 fps only while she really
    /// moves (<see cref="Fairy.Fast"/>: a flight until she is close to her target, faster than 120 dp/s, a dash, a trick,
    /// leaving; sparkles alone stay at 25), 25 fps hovering, none once she is gone (0 % CPU), switched off, Navi is behind
    /// another app or the player shows. Her target is the focused item's anchor, else the page's spot; it is read again
    /// only when the focus or the page's <see cref="Screen.Version"/> changed (CLAUDE.md: no value objects per frame).
    /// Any key (<see cref="Wake"/>) brings her back from the sky. UI thread.
    /// </summary>
    sealed class FairyLoop
    {
        readonly Fairy fairy;
        readonly Func<(float x, float y, float s)> anchor;
        readonly Func<(int, int)> version;
        // Kept in a field: a collected NUI timer stops.
        readonly Timer loop;
        readonly Stopwatch watch = Stopwatch.StartNew();
        double last;
        bool first = true, marked, running, started, paused, held;
        (int, int) shownVersion = (-1, -1);
        (float x, float y, float s) target;

        /// <summary>[anchor]: where she flies now; it is asked again only when [version] changes.</summary>
        public FairyLoop(Fairy fairy, Func<(float x, float y, float s)> anchor, Func<(int, int)> version)
        {
            this.fairy = fairy;
            this.anchor = anchor;
            this.version = version;
            fairy.Loop = this;
            loop = new Timer(20);
            // A frame that throws is noted and the loop runs on (its own state decides: Ui.Tick's keepOnError).
            loop.Tick += Ui.Tick("fairy frame", () =>
            {
                // The app's first frame tick (the cold start's mark), with or without her.
                if (!marked) { marked = true; Diag.Mark("first frame"); }
                if (!running) return false;
                long t0 = Stopwatch.GetTimestamp();
                Frame();
                Slow(t0);
                return running;
            }, keepOnError: true);
        }

        /// <summary>She flies, dashes, leaves or does a trick (Android's inMotion: the prebuild and calm work wait).</summary>
        public bool InMotion => running && fairy.Fast;

        /// <summary>The window is up: frames may run from now on (while she is shown).</summary>
        public void Start()
        {
            started = true;
            fairy.Wake();
            if (!running) loop.Start(); // one tick for the first-frame mark
        }

        /// <summary>A key or a command: she comes back if she left, and the time she waits for one starts again.</summary>
        public void Wake() => fairy.Wake();

        /// <summary>Navi went behind another app: no frames.</summary>
        public void Pause()
        {
            paused = true;
            Stop();
        }

        /// <summary>Navi is in front again.</summary>
        public void Resume()
        {
            paused = false;
            fairy.Wake();
        }

        /// <summary>The player shows ([on]) or left: she is hidden and her frames rest meanwhile.</summary>
        public void Hold(bool on)
        {
            held = on;
            fairy.Covered = on;
            if (on) { Stop(); return; }
            fairy.Wake();
        }

        /// <summary>Frames from now on (Android's wake: only while she is shown, her sprites exist and Navi is in front).</summary>
        internal void Run()
        {
            if (!started || paused || held || running || !fairy.FairyOn || !fairy.Attached) return;
            running = true;
            last = watch.Elapsed.TotalSeconds;
            first = true;
            loop.Interval = 20;
            loop.Start();
        }

        /// <summary>No more frames (switched off, Navi behind another app, the player).</summary>
        internal void Stop()
        {
            running = false;
            loop.Stop();
        }

        void Frame()
        {
            double now = watch.Elapsed.TotalSeconds;
            // The first frame after a start: one 50 fps step (Android: 0.02 s), not the time since the loop last stopped.
            float dt = first ? 0.02f : (float)Math.Max(0.001, Math.Min(0.05, now - last));
            if (!first) Diag.Frame((float)((now - last) * 1000), loop.Interval);
            first = false;
            last = now;
            var v = version();
            if (!v.Equals(shownVersion))
            {
                shownVersion = v;
                target = anchor();
            }
            fairy.Step(dt, target.x, target.y, target.s);
            // Adaptive frame rate: full rate only while she really moves; sparkles drift slowly and look the same at half.
            if (fairy.Done)
            {
                Stop();
                Diag.Note("fairy away: loop stopped");
                return;
            }
            uint want = fairy.Fast ? 20u : 40u;
            if (loop.Interval != want) loop.Interval = want;
        }

        /// <summary>Start diagnostics: a frame that took over 30 ms in the first minute is noted in /diag.</summary>
        static void Slow(long t0) => Navi.Core.Util.UiGuard.Done(t0, "fairy frame");
    }
}
