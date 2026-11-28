using System;
using Navi.Core.Data;
using static Check;

/// <summary>
/// The sun's times (Android's data/Sun.kt; its WeatherArtTest checks night): Zurich's known sunrise and sunset, any day of
/// the year sane, and night when the set falls after midnight or the rise before it.
/// </summary>
static class SunChecks
{
    static int Minutes(int h, int m) => h * 60 + m;

    /// <summary>Solar noon: halfway between rise and set.</summary>
    static int Noon(Sun.Times t) => (t.Rise + t.Set) / 2;

    static void Run()
    {
        // Zurich (47.37, 8.54) on the longest day, CEST: sunrise ≈ 05:30, solar noon ≈ 13:30, sunset ≈ 21:26.
        var june = Sun.Compute(new DateTimeOffset(2026, 6, 21, 12, 0, 0, TimeSpan.FromHours(2)), 47.37, 8.54);
        True(Math.Abs(june.Rise - Minutes(5, 30)) <= 5, "June sunrise ≈ 05:30 (" + june.Rise + ")");
        True(Math.Abs(Noon(june) - Minutes(13, 30)) <= 5, "June noon ≈ 13:30 (" + Noon(june) + ")");
        True(Math.Abs(june.Set - Minutes(21, 26)) <= 5, "June sunset ≈ 21:26 (" + june.Set + ")");
        // The shortest day, CET: sunrise ≈ 08:13, sunset ≈ 16:37.
        var dec = Sun.Compute(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.FromHours(1)), 47.37, 8.54);
        True(Math.Abs(dec.Rise - Minutes(8, 13)) <= 5, "December sunrise ≈ 08:13 (" + dec.Rise + ")");
        True(Math.Abs(dec.Set - Minutes(16, 37)) <= 5, "December sunset ≈ 16:37 (" + dec.Set + ")");
        // The offset is the day's own (like Android's Calendar): the times are local, so in UTC noon is two hours earlier.
        var utc = Sun.Compute(new DateTimeOffset(2026, 6, 21, 12, 0, 0, TimeSpan.Zero), 47.37, 8.54);
        Eq(Noon(june) - 120, Noon(utc), "noon in UTC = CEST − 2 h");
        bool sane = true;
        for (int d = 0; d < 365; d++)
        {
            var t = Sun.Compute(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.FromHours(1)).AddDays(d), 47.37, 8.54);
            if (!(t.Rise < t.Set && t.Rise > 0 && t.Set < 24 * 60)) sane = false;
        }
        True(sane, "rise < set within the day on every day of the year");
        // Polar night and midnight sun stay ordered (the hour angle is clamped).
        var polar = Sun.Compute(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.FromHours(1)), 78.2, 15.6);
        True(polar.Rise <= polar.Set, "polar night clamped");

        // A set after local midnight (structure review #41): Reykjavik (64.15, -21.94, UTC) on 21 June sets at ≈ 00:03, so
        // 00:01 is still the evening's light, 00:10 night.
        var rk = Sun.Compute(new DateTimeOffset(2026, 6, 21, 0, 1, 0, TimeSpan.Zero), 64.1466, -21.9426);
        True(rk.Set >= 24 * 60, "Reykjavik in June: the set is after midnight (" + rk.Set + ")");
        Eq(false, Sun.IsNight(new DateTimeOffset(2026, 6, 21, 0, 1, 0, TimeSpan.Zero), 64.1466, -21.9426), "Reykjavik 21 June 00:01: day");
        Eq(true, Sun.IsNight(new DateTimeOffset(2026, 6, 21, 0, 10, 0, TimeSpan.Zero), 64.1466, -21.9426), "Reykjavik 21 June 00:10: night");
        Eq(false, Sun.IsNight(new DateTimeOffset(2026, 6, 21, 23, 59, 0, TimeSpan.Zero), 64.1466, -21.9426), "Reykjavik 21 June 23:59: day (it sets at 00:03)");
        // The mirror: a rise before local midnight (a place far east in its zone: 64.0 N, 25.0 E on UTC rises at ≈ 23:51).
        var early = Sun.Compute(new DateTimeOffset(2026, 6, 21, 12, 0, 0, TimeSpan.Zero), 64.0, 25.0);
        True(early.Rise < 0, "a rise before midnight (" + early.Rise + ")");
        Eq(false, Sun.IsNight(new DateTimeOffset(2026, 6, 21, 23, 55, 0, TimeSpan.Zero), 64.0, 25.0), "a rise before midnight: 23:55 is the morning's light");
        Eq(true, Sun.IsNight(new DateTimeOffset(2026, 6, 21, 23, 0, 0, TimeSpan.Zero), 64.0, 25.0), "… 23:00 is night");
    }
}
