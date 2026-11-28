using System;
using Navi.Preview;

namespace Tizen.NUI
{
    /// <summary>
    /// DALi's timer on the UI thread (an Ecore timer). Start (re)starts it from now; setting Interval stops it and starts
    /// it again with the new interval, as DALi's SetInterval does (also when it was stopped). A tick that returns false
    /// stops it; Stop inside a tick wins over its return value. The loop holds a timer only weakly, as DALi holds no
    /// reference to the C# object: a running timer that nothing references any more is collected and stops.
    /// </summary>
    public class Timer : BaseHandle
    {
        public class TickEventArgs : EventArgs
        {
        }

        readonly TimerCore core;

        public Timer(uint milliSecond)
        {
            core = new TimerCore { Interval = milliSecond };
            var self = new WeakReference<Timer>(this);
            core.Fire = () => self.TryGetTarget(out var t) && !t.IsDisposedInternal && t.OnTick();
        }

        public event EventHandlerWithReturnType<object, TickEventArgs, bool> Tick;

        bool OnTick() => Tick == null || Tick(this, new TickEventArgs());

        public uint Interval
        {
            get => core.Interval;
            set
            {
                MainLoop.AssertUiThread("Timer.Interval");
                core.Stop();
                core.Interval = value;
                core.Start();
            }
        }

        public void Start()
        {
            MainLoop.AssertUiThread("Timer.Start");
            core.Start();
        }

        public void Stop() => core.Stop();

        public bool IsRunning() => core.Running;

        protected override void Dispose(DisposeTypes type)
        {
            if (disposed) return;
            if (type == DisposeTypes.Explicit) core.Stop(); else MainLoop.Post(core.Stop);
            base.Dispose(type);
        }
    }
}
