using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using static Navi.Text;

namespace Navi
{
    /// <summary>The design's ways of writing media facts ("2025 · Drama · 2 Std. 36 Min.", "Staffel 2 · Folge 4 · 51 Min."; Android's ui/pages/MediaText.kt).</summary>
    static class MediaText
    {
        /// <summary>"28 Min.", "2 Std.", "1 Std. 52 Min."; "" when unknown.</summary>
        public static string Runtime(int min)
        {
            if (min <= 0) return "";
            if (min < 60) return T("runtime.m", min);
            if (min % 60 == 0) return T("runtime.h", min / 60);
            return T("runtime.hm", min / 60, min % 60);
        }

        /// <summary>A movie: year · first genre · running time (what is known).</summary>
        public static string Movie(MediaItem item, IReadOnlyList<string> genres = null) =>
            Join(item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "", genres?.FirstOrDefault() ?? "", Runtime(item.RuntimeMinutes));

        /// <summary>An episode: "Staffel 2 · Folge 4", with [minutes] its running time as well.</summary>
        public static string Episode(MediaItem item, bool minutes = true)
        {
            var parts = new List<string>();
            if (item.SeasonNumber > 0) parts.Add(T("media.season", item.SeasonNumber));
            if (item.EpisodeNumber > 0) parts.Add(T("episode", item.EpisodeNumber));
            if (minutes) parts.Add(Runtime(item.RuntimeMinutes));
            return Join(parts.ToArray());
        }

        // ---- the overview views (design renderings 02–04) ----

        /// <summary>"1 h 48 min", "2 h 04 min", "47 min" (the overviews' lists and lines).</summary>
        public static string RuntimeShort(int min)
        {
            if (min <= 0) return "";
            if (min < 60) return T("runtime.short_m", min);
            return T("runtime.short_hm", min / 60, (min % 60).ToString("00", CultureInfo.InvariantCulture));
        }

        /// <summary>"3 Staffeln", "1 Staffel"; "" when unknown.</summary>
        public static string Seasons(int n)
        {
            if (n <= 0) return "";
            return n == 1 ? T("season_one") : T("seasons", n);
        }

        /// <summary>A series' seasons, else a movie's running time (the poster's line, the list's column).</summary>
        public static string Length(MediaItem item) => item.Kind == MediaKind.Series ? Seasons(item.SeasonCount) : RuntimeShort(item.RuntimeMinutes);

        /// <summary>The poster's line: "2021 · 3 Staffeln", "2019 · 2 h 04 min".</summary>
        public static string PosterLine(MediaItem item) => Join(item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "", Length(item));

        /// <summary>"7,4" in the language's decimals; "" when unrated.</summary>
        public static string Rating(float r)
        {
            if (r <= 0f) return "";
            int tenths = (int)Math.Round(r * 10, MidpointRounding.AwayFromZero);
            return (tenths / 10).ToString(CultureInfo.InvariantCulture) + Core.I18n.Locale.NumberFormat.NumberDecimalSeparator + (tenths % 10).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>What is left of a started title: "noch 47 min" (a movie), "noch 3 Folgen" (a series).</summary>
        public static string Remaining(MediaItem item)
        {
            if (item.Kind == MediaKind.Series)
                return item.UnplayedCount == 1 ? T("remaining_episode") : T("remaining_episodes", item.UnplayedCount);
            return item.RemainingMinutes > 0 ? T("remaining", RuntimeShort(item.RemainingMinutes)) : "";
        }

        /// <summary>The parts that are there, " · " between them.</summary>
        public static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));
    }
}
