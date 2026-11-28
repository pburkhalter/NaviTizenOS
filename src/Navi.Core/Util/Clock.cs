using System;
using System.Globalization;

namespace Navi.Core.Util
{
    /// <summary>
    /// The one source of "now" for what the UI shows by the time of day: the greeting, the sun's phase (Start's
    /// landscape), the top bar's clock, relative days and the programme guide. It is the real local time, unless the
    /// developer pins it with the environment variable NAVI_CLOCK ("21:30" = today at that time, or an ISO date-time such
    /// as "2026-11-26T21:30" or "2026-11-26T21:30+01:00"), so the Mac preview shows the Android reference shots' evening
    /// (all taken 21:00–22:00). A pinned clock does not advance. Nobody sets it on a TV (the launcher passes no
    /// environment); timers, animations and network timeouts never use it.
    /// </summary>
    public static class Clock
    {
        /// <summary>The pinned time, or null for the real one (read once per process).</summary>
        public static DateTimeOffset? Pinned { get; } = Parse(Environment.GetEnvironmentVariable("NAVI_CLOCK"), DateTimeOffset.Now);

        /// <summary>Now in local time with its UTC offset (Android's Calendar.getInstance()).</summary>
        public static DateTimeOffset Now => Pinned ?? DateTimeOffset.Now;

        /// <summary>Now as epoch milliseconds (Android's System.currentTimeMillis()).</summary>
        public static long NowMs => Now.ToUnixTimeMilliseconds();

        /// <summary>
        /// [value] as a pinned time: "HH:mm" (or "H:mm", "HH:mm:ss") on [today]'s date in local time, or an ISO date-time
        /// (local when it names no offset); null for nothing or anything else.
        /// </summary>
        public static DateTimeOffset? Parse(string value, DateTimeOffset today)
        {
            var v = (value ?? "").Trim();
            if (v.Length == 0) return null;
            if (TimeSpan.TryParseExact(v, new[] { "h\\:mm", "hh\\:mm", "h\\:mm\\:ss", "hh\\:mm\\:ss" }, CultureInfo.InvariantCulture, out var t)
                && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1))
            {
                var local = today.ToLocalTime().Date + t;
                return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
            }
            if (DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d)) return d;
            return null;
        }
    }
}
