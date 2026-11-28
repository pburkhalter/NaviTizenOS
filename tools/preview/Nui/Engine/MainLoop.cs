using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Navi.Preview
{
    /// <summary>
    /// The UI thread, like DALi's event thread on the Ecore main loop: one thread runs everything the app does with
    /// NUI. Each turn runs the posts of the synchronisation context (in order), the due timers (Ecore's schedule: a timer
    /// that fell behind fires again at once, only more than 15 s behind it starts over), then DALi's "process events"
    /// (size negotiation of what changed) and, while animations play, one update frame at 60 Hz whose finished
    /// animations signal in the next turn, as the update thread's notifications do. An exception that leaves a post,
    /// a timer tick or a signal handler ends the process, as it crashes the app on the TV.
    /// </summary>
    internal static class MainLoop
    {
        public static Thread UiThread { get; private set; }
        public static bool OnUiThread => Thread.CurrentThread == UiThread;

        static readonly Stopwatch clock = Stopwatch.StartNew();
        /// <summary>Milliseconds on the loop's clock (monotonic).</summary>
        public static double Now => clock.Elapsed.TotalMilliseconds;

        static readonly object gate = new object();
        static readonly Queue<(SendOrPostCallback cb, object state)> posts = new Queue<(SendOrPostCallback, object)>();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static volatile bool quit;

        const double FrameMs = 1000.0 / 60;
        static double nextFrame;

        /// <summary>Timers that are running, by due time (UI thread only).</summary>
        static readonly List<TimerCore> timers = new List<TimerCore>();
        /// <summary>Signal handlers to run at the start of the next turn (animation Finished after a frame).</summary>
        static readonly Queue<Action> signals = new Queue<Action>();

        /// <summary>Runs [cb] on the UI thread (any thread; the synchronisation context's Post).</summary>
        public static void Post(SendOrPostCallback cb, object state)
        {
            lock (gate) posts.Enqueue((cb, state));
            wake.Set();
        }

        public static void Post(Action a) => Post(_ => a(), null);

        /// <summary>The loop ends after the current turn (the app's Exit).</summary>
        public static void Quit() { quit = true; wake.Set(); }

        public static void Signal(Action a) => signals.Enqueue(a);

        public static void Schedule(TimerCore t)
        {
            timers.Remove(t);
            if (t.Running) timers.Add(t);
            wake.Set();
        }

        /// <summary>Wakes the loop for a frame soon (an animation started, a view changed size).</summary>
        public static void RequestFrame() => wake.Set();

        public static void AssertUiThread(string what)
        {
            if (UiThread != null && !OnUiThread)
                Host.NoteOnce("thread:" + what, $"warning: {what} called on thread '{Thread.CurrentThread.Name ?? Thread.CurrentThread.ManagedThreadId.ToString()}', not the UI thread (DALi is not thread-safe; on the TV this can crash)");
        }

        /// <summary>Runs the loop on the calling thread until <see cref="Quit"/>; [start] runs first (the app's OnCreate …).</summary>
        public static void Run(Action start)
        {
            UiThread = Thread.CurrentThread;
            if (UiThread.Name == null) UiThread.Name = "ui";
            Guard("start", start);
            while (!quit)
            {
                while (signals.Count > 0) Guard("signal", signals.Dequeue());
                RunPosts();
                RunTimers();
                Stage.ProcessEvents();
                double now = Now;
                if (Stage.Animating && now >= nextFrame)
                {
                    Stage.UpdateFrame(now);
                    nextFrame = now + FrameMs;
                }
                if (quit) break;
                Wait();
            }
        }

        static void RunPosts()
        {
            int n;
            lock (gate) n = posts.Count;
            // Only what was queued when the batch began: a post that posts again runs in the next turn.
            for (int i = 0; i < n; i++)
            {
                (SendOrPostCallback cb, object state) p;
                lock (gate) p = posts.Dequeue();
                Guard("post", () => p.cb(p.state));
            }
        }

        static void RunTimers()
        {
            double now = Now;
            // Snapshot the due ones in due order: a tick may start, stop or retime any timer.
            var due = timers.FindAll(t => t.Due <= now);
            due.Sort((a, b) => a.Due.CompareTo(b.Due));
            foreach (var t in due)
            {
                if (!t.Running || t.Due > now) continue;
                var gen = t.Generation;
                bool again = false;
                Guard("timer tick", () => again = t.Fire());
                if (!t.Running || t.Generation != gen) continue; // stopped or restarted in its tick
                if (!again) { t.Stop(); continue; }
                // Ecore: the next tick is one interval after the scheduled one, unless far behind.
                t.Due += t.Interval;
                if (t.Due < Now - 15_000) t.Due = Now + t.Interval;
            }
        }

        static void Wait()
        {
            double now = Now, until = double.MaxValue;
            lock (gate) if (posts.Count > 0) return;
            if (signals.Count > 0) return;
            foreach (var t in timers) until = Math.Min(until, t.Due);
            if (Stage.Animating) until = Math.Min(until, nextFrame);
            if (Stage.Dirty) return;
            int ms = until == double.MaxValue ? 1000 : (int)Math.Max(0, Math.Ceiling(until - now));
            if (ms > 0) wake.WaitOne(Math.Min(ms, 1000));
        }

        static void Guard(string what, Action a)
        {
            try { a(); }
            catch (Exception e)
            {
                // On the TV an exception that leaves a NUI callback crashes the app; the preview ends the same way.
                Console.Out.WriteLine($"preview: unhandled exception in a {what} on the UI thread, the app ends (the TV app would crash):");
                Console.Out.WriteLine(e.ToString());
                Console.Out.Flush();
                Environment.Exit(70);
            }
        }
    }

    /// <summary>The scheduling part of a NUI Timer (the public Tizen.NUI.Timer owns one).</summary>
    internal sealed class TimerCore
    {
        public uint Interval;
        public double Due;
        public bool Running;
        /// <summary>Changes on every start, so the loop knows a tick restarted its timer.</summary>
        public int Generation;
        public Func<bool> Fire;

        public void Start()
        {
            Running = true;
            Generation++;
            Due = MainLoop.Now + Interval;
            MainLoop.Schedule(this);
        }

        public void Stop()
        {
            if (!Running) return;
            Running = false;
            Generation++;
            MainLoop.Schedule(this);
        }
    }
}
