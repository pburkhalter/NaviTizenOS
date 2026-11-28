using System;
using Navi.Core.Util;
using static Check;

/// <summary>The one "now" (Util/Clock): NAVI_CLOCK's forms for the preview, the real time without it.</summary>
static class ClockChecks
{
    static void Run()
    {
        var today = new DateTimeOffset(new DateTime(2026, 11, 26, 9, 0, 0, DateTimeKind.Local));
        var t = Clock.Parse("21:30", today);
        Eq("2026-11-26 21:30:00", t?.ToString("yyyy-MM-dd HH:mm:ss"), "HH:mm = today at that time");
        Eq(TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 26, 21, 30, 0)), t?.Offset, "in local time");
        Eq("07:05:09", Clock.Parse("7:05:09", today)?.ToString("HH:mm:ss"), "H:mm:ss");
        var iso = Clock.Parse("2026-11-26T21:15:00+01:00", today);
        Eq(new DateTimeOffset(2026, 11, 26, 21, 15, 0, TimeSpan.FromHours(1)), iso, "ISO with an offset");
        Eq(21, iso?.Hour, "its wall-clock hour (the greeting's)");
        Eq("2026-06-21 21:00", Clock.Parse("2026-06-21T21:00", today)?.ToString("yyyy-MM-dd HH:mm"), "ISO without an offset is local");
        Eq(null, Clock.Parse("", today), "empty: the real time");
        Eq(null, Clock.Parse(null, today), "unset: the real time");
        Eq(null, Clock.Parse("25:00", today), "not a time of day");
        Eq(null, Clock.Parse("evening", today), "garbage");
        // The checks run without NAVI_CLOCK: the real time.
        if (Environment.GetEnvironmentVariable("NAVI_CLOCK") == null)
        {
            Eq(null, Clock.Pinned, "nothing pinned without NAVI_CLOCK");
            True(Math.Abs(Clock.NowMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) < 5000, "now is the real time");
        }
    }
}
