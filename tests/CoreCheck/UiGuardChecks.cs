using System;
using System.Collections.Generic;
using System.Diagnostics;
using Navi.Core.Util;
using static Check;

/// <summary>
/// The UI thread's guard (Tizen only, owner 2026-11-27: „keine Lags“): a section over 16 ms is reported with its origin,
/// a quick one not; a delegate is named by the type and method that wrote it, a lambda's compiler names taken apart; a
/// failing callback's notes are counted per origin.
/// </summary>
static class UiGuardChecks
{
    static void Run()
    {
        var report = UiGuard.Report;
        var got = new List<(string origin, double ms)>();
        UiGuard.Report = (o, ms) => got.Add((o, ms));
        try
        {
            long quick = UiGuard.Start();
            UiGuard.Done(quick, "quick");
            Eq(0, got.Count, "a quick section is not reported");
            long slow = Stopwatch.GetTimestamp() - Stopwatch.Frequency / 10; // began 100 ms ago
            UiGuard.Done(slow, "config listener Start");
            Eq(1, got.Count, "a slow section is reported");
            Eq("config listener Start", got[0].origin, "with its origin");
            True(got[0].ms >= 99, "and its time");
            int made = 0;
            UiGuard.Done(UiGuard.Start(), () => { made++; return "lazy"; });
            Eq(0, made, "a quick section's origin text is never made");
            UiGuard.Done(slow, () => { made++; return "lazy"; });
            Eq(1, made, "a slow one's once");
            Action lambda = () => made++;
            UiGuard.Done(slow, lambda);
            Eq("UiGuardChecks.Run", got[got.Count - 1].origin, "a lambda: the type and method it was written in");
            Eq("UiGuardChecks.Named", UiGuard.Name(new Action(Named)), "a method: its own name");
            Eq("?", UiGuard.Name(null), "none");
            // A callback that throws is caught by the app and noted: the first three of an origin, then every thousandth.
            var noted = new List<int>();
            for (int i = 0; i < 2000; i++) { int n = UiGuard.Failed("checks frame"); if (UiGuard.Noted(n)) noted.Add(n); }
            Eq("1,2,3,1000,2000", string.Join(",", noted), "a failing loop is noted three times, then every thousandth");
            Eq(1, UiGuard.Failed("checks other"), "each origin counts on its own");
        }
        finally { UiGuard.Report = report; }
    }

    static void Named() { }
}
