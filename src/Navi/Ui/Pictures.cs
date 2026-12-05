using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Navi
{
    /// <summary>
    /// The one way a picture that came from a worker reaches its view (perf round 2026-12-05; before: ImageCache's three per
    /// 20 ms only, while the shapes baked late came at once): ImageCache's answers, the baked pictures
    /// (<see cref="RoundPictures"/>) and the shapes baked late (<see cref="Shapes.Get"/>). Each 20 ms window gives them at
    /// most <see cref="BudgetMs"/> of the UI thread (measured: a slow TV hands out fewer per window than the Mac) and at most
    /// <see cref="PerWindow"/> pictures, one at least, in the order they came; the rest wait for the next window on a 20 ms
    /// ticker. A burst — a grid's posters from the disk cache, a row scrolled, Ansehen opened — is spread over frames. UI thread.
    /// </summary>
    static class Pictures
    {
        /// <summary>The UI thread's time per window for handing pictures out (a frame of the fairy's flight is 20 ms).</summary>
        const double BudgetMs = 4;
        /// <summary>And at most this many a window (S3: each is a picture map change DALi works on).</summary>
        const int PerWindow = 3;
        const uint WindowMs = 20;
        static readonly long WindowTicks = Stopwatch.Frequency * WindowMs / 1000;
        static readonly Queue<Action> queue = new Queue<Action>();
        static long windowAt;
        static double spent;
        static int given;
        // Kept in a field: a collected NUI timer never fires.
        static Tizen.NUI.Timer timer;
        /// <summary>/perf: pictures handed out, and the longest queue seen.</summary>
        public static int HandedOut, MaxQueued;

        /// <summary>This window has time and room left.</summary>
        static bool Room => spent < BudgetMs && given < PerWindow;

        /// <summary>[a] (setting a picture on its view) now when this window has room and nothing waits, else in order later.</summary>
        public static void HandOut(Action a)
        {
            NewWindow();
            if (queue.Count == 0 && Room) { Run(a); return; }
            queue.Enqueue(a);
            if (queue.Count > MaxQueued) MaxQueued = queue.Count;
            if (timer == null)
            {
                timer = new Tizen.NUI.Timer(WindowMs);
                // One view's handler that fails must not hold back the others' (each runs under the guard).
                timer.Tick += Ui.Tick("pictures", Tick, keepOnError: true);
            }
            if (!timer.IsRunning()) timer.Start();
        }

        static bool Tick()
        {
            if (queue.Count == 0) return false;
            NewWindow();
            // One at least, then while the window has room.
            do Run(queue.Dequeue());
            while (queue.Count > 0 && Room);
            return queue.Count > 0;
        }

        static void NewWindow()
        {
            long now = Stopwatch.GetTimestamp();
            if (now - windowAt < WindowTicks) return;
            windowAt = now;
            spent = 0;
            given = 0;
        }

        static void Run(Action a)
        {
            long t0 = Stopwatch.GetTimestamp();
            Ui.Safe("picture", a);
            spent += (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            given++;
            HandedOut++;
        }
    }
}
