using System;
using Navi.Core.Util;
using static Check;

/// <summary>Relative days, clock times and lengths (Android's util/TimeText.kt has no test; its boundaries).</summary>
static class TimeTextChecks
{
    const long Day = 86_400_000L;

    static void Run()
    {
        long now = 1_800_000_000_000L;
        string Ago(long days) => TimeText.Ago(now - days * Day, now);
        Eq("today", Ago(0), "0 days");
        Eq("today", TimeText.Ago(now + Day, now), "the future is today");
        Eq("today", TimeText.Ago(now - Day + 1, now), "under a day");
        Eq("yesterday", Ago(1), "1 day");
        Eq("3 days ago", Ago(3), "3 days");
        Eq("29 days ago", Ago(29), "29 days");
        Eq("a month ago", Ago(30), "30 days");
        Eq("a month ago", Ago(59), "59 days");
        Eq("2 months ago", Ago(60), "60 days");
        Eq("12 months ago", Ago(364), "364 days");
        Eq("a year ago", Ago(365), "365 days");
        Eq("a year ago", Ago(729), "729 days");
        Eq("2 years ago", Ago(730), "730 days");

        long At(int h, int m) => new DateTimeOffset(new DateTime(2026, 11, 26, h, m, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();
        Eq("20:15", TimeText.Clock(At(20, 15)), "clock 20:15");
        Eq("07:05", TimeText.Clock(At(7, 5)), "clock with leading zeros");
        Eq("00:00", TimeText.Clock(At(0, 0)), "midnight");

        Eq("0:00", TimeText.Duration(0), "duration 0");
        Eq("0:00", TimeText.Duration(-5000), "a negative length is 0");
        Eq("0:59", TimeText.Duration(59_999), "under a minute");
        Eq("2:14", TimeText.Duration(134_000), "2:14");
        Eq("1:00:00", TimeText.Duration(3_600_000), "an hour");
        Eq("1:24:18", TimeText.Duration(5_058_000), "1:24:18");
    }
}
