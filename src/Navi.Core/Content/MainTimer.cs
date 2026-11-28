using System;
using System.Collections.Generic;
using System.Threading;

namespace Navi.Core.Content
{
    /// <summary>
    /// The main thread's delayed runs for the repositories and Start's poller (Android's <c>Bg.main.postDelayed</c> and
    /// <c>removeCallbacks</c>): <see cref="After"/> runs an action on the main thread (<see cref="Bg.Post"/>) after a
    /// delay; disposing the handle drops it, also when its timer already fired and the run waits in the main queue (both
    /// happen on the main thread, so a dropped run never starts). Timers are kept referenced until they ran or were
    /// dropped (a collected System.Threading.Timer never fires). A check replaces <see cref="Schedule"/> with a
    /// hand-moved clock.
    /// </summary>
    public static class MainTimer
    {
        /// <summary>How a delayed run is scheduled: (delay in ms, action) → a handle that drops it.</summary>
        public static Func<long, Action, IDisposable> Schedule { get; set; } = Real;

        /// <summary>Runs [a] on the main thread in [ms]; dispose the handle to drop it.</summary>
        public static IDisposable After(long ms, Action a) => Schedule(ms, a);

        static readonly HashSet<Pending> live = new HashSet<Pending>();

        static IDisposable Real(long ms, Action a) => new Pending(ms, a);

        sealed class Pending : IDisposable
        {
            readonly Action action;
            readonly Timer timer;
            volatile bool dropped;

            public Pending(long ms, Action a)
            {
                action = a;
                lock (live) live.Add(this);
                timer = new Timer(_ => Fire(), null, Math.Max(0, Math.Min(ms, int.MaxValue)), Timeout.Infinite);
            }

            void Fire()
            {
                Forget();
                Bg.Post(() =>
                {
                    if (dropped) return;
                    dropped = true;
                    long t0 = Util.UiGuard.Start();
                    action();
                    Util.UiGuard.Done(t0, action);
                });
            }

            void Forget()
            {
                lock (live) live.Remove(this);
                timer?.Dispose();
            }

            public void Dispose()
            {
                dropped = true;
                Forget();
            }
        }
    }
}
