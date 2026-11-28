using System;
using static Navi.Core.Strings;

namespace Navi.Core.Util
{
    /// <summary>
    /// Times as the UI writes them (Android's util/TimeText.kt): relative days ("heute", "vor 3 Tagen" …), clock times
    /// ("20:15") and lengths ("2:14", "1:24:18").
    /// </summary>
    public static class TimeText
    {
        public static string Ago(long epochMs) => Ago(epochMs, Util.Clock.NowMs);

        public static string Ago(long epochMs, long now)
        {
            long d = (now - epochMs) / 86_400_000L;
            if (d <= 0) return T("time.today");
            if (d == 1) return T("time.yesterday");
            if (d < 30) return T("time.days_ago", d);
            if (d < 60) return T("time.month_ago");
            if (d < 365) return T("time.months_ago", d / 30);
            if (d < 730) return T("time.year_ago");
            return T("time.years_ago", d / 365);
        }

        /// <summary>"20:15": the local clock time of [epochMs] (24 h). No formatter per call: the guide writes many times per frame.</summary>
        public static string Clock(long epochMs)
        {
            var t = DateTimeOffset.FromUnixTimeMilliseconds(epochMs).ToLocalTime();
            return Two(t.Hour) + ":" + Two(t.Minute);
        }

        /// <summary>"2:14" or, from an hour on, "1:24:18": a position or length (a track, a movie: "Fortsetzen ab 1:24:18").</summary>
        public static string Duration(long ms)
        {
            long s = Math.Max(ms / 1000, 0);
            long h = s / 3600, m = s / 60 % 60, sec = s % 60;
            return h > 0 ? h + ":" + Two(m) + ":" + Two(sec) : m + ":" + Two(sec);
        }

        static string Two(long v) => v < 10 ? "0" + v : v.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
