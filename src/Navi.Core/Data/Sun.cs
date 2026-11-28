using System;

namespace Navi.Core.Data
{
    /// <summary>
    /// Sunrise and sunset for a day and place (NOAA approximation, ±2 min), in local minutes after midnight (Android's
    /// data/Sun.kt): day or night for Zuhause's weather picture when the weather service does not say, the same in both
    /// apps.
    /// </summary>
    public static class Sun
    {
        /// <summary>Rise and set in local minutes after midnight; a set after midnight is past 1440, a rise before it negative.</summary>
        public struct Times { public int Rise, Set; }

        /// <summary>The times of [day] (its date and its UTC offset, like Android's Calendar) at [lat]/[lon].</summary>
        public static Times Compute(DateTimeOffset day, double lat, double lon)
        {
            int n = day.DayOfYear;
            double g = 2 * Math.PI / 365.0 * (n - 1);
            double eq = 229.18 * (0.000075 + 0.001868 * Math.Cos(g) - 0.032077 * Math.Sin(g) - 0.014615 * Math.Cos(2 * g) - 0.040849 * Math.Sin(2 * g));
            double decl = 0.006918 - 0.399912 * Math.Cos(g) + 0.070257 * Math.Sin(g) - 0.006758 * Math.Cos(2 * g) + 0.000907 * Math.Sin(2 * g)
                - 0.002697 * Math.Cos(3 * g) + 0.00148 * Math.Sin(3 * g);
            double la = lat * Math.PI / 180;
            double c = Math.Cos(90.833 * Math.PI / 180) / (Math.Cos(la) * Math.Cos(decl)) - Math.Tan(la) * Math.Tan(decl);
            double ha = Math.Acos(Math.Max(-1, Math.Min(1, c))) * 180 / Math.PI;
            double tz = day.Offset.TotalMinutes;
            double noon = 720 - 4 * lon - eq + tz;
            return new Times { Rise = (int)(noon - 4 * ha), Set = (int)(noon + 4 * ha) };
        }

        /// <summary>Whether the sun is below the horizon at [now] (polar night: always; midnight sun: never).</summary>
        public static bool IsNight(DateTimeOffset now, double lat, double lon)
        {
            var t = Compute(now, lat, lon);
            // Midnight sun: rise and set a whole day apart (the sun never sets; polar night has them at noon, always night).
            if (t.Set - t.Rise >= 24 * 60 - 1) return false;
            int m = now.Hour * 60 + now.Minute;
            // Near the polar circle the set can fall after local midnight (Reykjavik in June: 00:03) or the rise before
            // it: those first or last minutes of the day are still the evening's or already the morning's light.
            if (t.Set >= 24 * 60 && m < t.Set - 24 * 60) return false;
            if (t.Rise < 0 && m >= t.Rise + 24 * 60) return false;
            return m < t.Rise || m >= t.Set;
        }
    }
}
