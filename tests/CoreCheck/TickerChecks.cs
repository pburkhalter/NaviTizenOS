using System;
using System.Collections.Generic;
using Navi;
using Navi.Core.Content;
using static Check;

/// <summary>
/// The launcher's clock (src/Navi/Host/Ticker.cs, linked into this project; Android's TickerTest), on a main-thread timer
/// that runs only what the check fires.
/// </summary>
static class TickerChecks
{
    sealed class Due : IDisposable
    {
        public Action Run;
        public bool Dropped;
        public void Dispose() => Dropped = true;
    }

    static void Run()
    {
        var real = MainTimer.Schedule;
        var due = new List<Due>();
        MainTimer.Schedule = (ms, a) => { var d = new Due { Run = a }; due.Add(d); return d; };
        try
        {
            // comingToTheFrontRedrawsClocksButLeavesTheMinuteWork: android.jar's stub View posts nothing, so every tick
            // there is the one start() runs at once; here the scheduled ticks are simply never fired.
            var ticker = new Ticker();
            int clocks = 0, minutes = 0;
            ticker.Listen(() => clocks++);
            ticker.OnMinute = () => minutes++;
            ticker.Start();
            ticker.Stop();
            ticker.Start();
            ticker.Stop();
            // The clocks show the time at once; the slow landscape crossfade is not started by Navi coming back (the app
            // shows the background of now without a fade).
            Eq(2, clocks, "clocks updated at each start");
            Eq(0, minutes, "no minute work at a start");

            // Tizen: the next minute's tick runs the minute work and schedules the one after; Stop drops what is due.
            due.Clear();
            ticker.Start();
            Eq(1, due.Count, "a start schedules the next minute");
            ticker.Start();
            Eq(1, due.Count, "a second start while running schedules nothing more");
            due[0].Run();
            Eq(1, minutes, "the minute's tick runs the minute work");
            Eq(4, clocks, "and updates the clocks");
            Eq(2, due.Count, "and schedules the following minute");
            ticker.Stop();
            Eq(true, due[1].Dropped, "Stop drops the scheduled tick");
        }
        finally { MainTimer.Schedule = real; }
    }
}
