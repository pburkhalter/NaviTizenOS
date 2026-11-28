using System;
using System.Collections.Generic;
using Navi.Core.Content;
using Navi.Core.Util;

namespace Navi
{
    /// <summary>
    /// The launcher's clock (Android's host/Ticker.kt): ticks on every minute boundary while Navi is
    /// in front (<see cref="Start"/> … <see cref="Stop"/>). Clocks on screen (<see cref="Listen"/>) update on every tick;
    /// <see cref="OnMinute"/> runs on every tick but the first after <see cref="Start"/> (Tizen: what was built ahead for a
    /// page not shown for ten minutes goes),
    /// <see cref="OnHour"/> when the hour changed (Start's greeting). One timer for the app (<see cref="MainTimer"/>: the
    /// UI thread); nothing runs while Navi is behind another app. The time is <see cref="Clock"/>'s (the preview may pin it).
    /// No NUI: checked on the Mac (TickerChecks).
    /// </summary>
    sealed class Ticker
    {
        readonly List<Action> clocks = new List<Action>(2);
        bool running;
        int lastHour = -1;
        /// <summary>The tick <see cref="Start"/> runs at once: no <see cref="OnMinute"/>.</summary>
        bool starting;
        IDisposable next;

        public Action OnMinute { get; set; }
        public Action<int> OnHour { get; set; }

        /// <summary>[clock] updates on every tick (and at <see cref="Start"/>).</summary>
        public void Listen(Action clock) => clocks.Add(clock);

        public void Start()
        {
            if (running) return;
            running = true;
            starting = true;
            Tick();
        }

        public void Stop()
        {
            running = false;
            next?.Dispose();
            next = null;
        }

        void Tick()
        {
            next = null;
            Update();
            if (running) next = MainTimer.After(60_000L - Clock.NowMs % 60_000L + 30L, Tick);
        }

        void Update()
        {
            int h = Clock.Now.Hour;
            foreach (var c in clocks) c();
            if (!starting) OnMinute?.Invoke();
            starting = false;
            if (h != lastHour)
            {
                bool first = lastHour == -1;
                lastHour = h;
                if (!first) OnHour?.Invoke(h);
            }
        }
    }
}
