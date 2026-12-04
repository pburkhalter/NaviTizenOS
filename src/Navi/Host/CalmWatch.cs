using System;
using System.Diagnostics;
using Tizen.NUI;

namespace Navi
{
    /// <summary>
    /// Waits until the UI thread is calm (Android's host/CalmWatch.kt): a timer at the fairy's fast frame rate measures its
    /// own intervals, and one over <see cref="SlowMs"/> (a step of ours, DALi's layout of new views, a GC) starts the wait
    /// of <see cref="CalmMs"/> again. It runs only while someone waits (the fairy at the start, StartWarmup), a second or two.
    /// UI thread.
    /// </summary>
    sealed class CalmWatch
    {
        const uint TickMs = 20;
        /// <summary>An interval this long is a slow frame: the UI thread was held.</summary>
        const double SlowMs = 50;
        /// <summary>Calm = this long without a slow frame.</summary>
        const double CalmMs = 500;

        // Kept in a field: a collected NUI timer never fires.
        readonly Timer timer;
        readonly Stopwatch clock = Stopwatch.StartNew();
        double last, calmSince;
        Action whenCalm;

        public CalmWatch()
        {
            timer = new Timer(TickMs);
            timer.Tick += Ui.Tick("calm watch", Tick);
        }

        /// <summary>[whenCalm] runs once the UI thread had <see cref="CalmMs"/> without a slow frame (replaces a wait that runs).</summary>
        public void Wait(Action whenCalm)
        {
            this.whenCalm = whenCalm;
            last = calmSince = clock.Elapsed.TotalMilliseconds;
            timer.Start();
        }

        /// <summary>Nobody waits any more.</summary>
        public void Cancel()
        {
            whenCalm = null;
            timer.Stop();
        }

        bool Tick()
        {
            if (whenCalm == null) return false;
            double now = clock.Elapsed.TotalMilliseconds;
            if (now - last > SlowMs) calmSince = now;
            last = now;
            if (now - calmSince < CalmMs) return true;
            var w = whenCalm;
            whenCalm = null;
            w();
            return whenCalm != null; // it waits again: the timer goes on (DALi stops one whose tick returns false)
        }
    }
}
