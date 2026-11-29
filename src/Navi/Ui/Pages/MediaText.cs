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

        // ---- Ansehen phase 1 (owner 2026-11-29: drafts a1/a2, b, c1/c2, d1) ----

        /// <summary>"S2 · F4"; "" without numbers.</summary>
        public static string EpisodeCode(MediaItem item) =>
            item.SeasonNumber > 0 && item.EpisodeNumber > 0 ? T("media.episode_code", item.SeasonNumber, item.EpisodeNumber) : "";

        /// <summary>An episode's card line: "S2 · F4 · Die verlorene Stadt".</summary>
        public static string EpisodeLine(MediaItem item) => Join(EpisodeCode(item), item.Name);

        /// <summary>What is left of a started movie or episode in the long form: "noch 42 Min.", "noch 1 Std. 12 Min."; "" when not started.</summary>
        public static string Left(MediaItem item) =>
            item.Progress >= 0.01f && item.RemainingMinutes > 0 ? T("remaining", Runtime(item.RemainingMinutes)) : "";

        /// <summary>A resume position as the player shows it: "39:10", "1:05:10".</summary>
        public static string Clock(long ms)
        {
            long s = ms / 1000, h = s / 3600, m = s % 3600 / 60, sec = s % 60;
            return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m}:{sec:00}";
        }

        /// <summary>Ratings that say nothing ("not rated"): shown as none.</summary>
        static readonly HashSet<string> Unrated = new HashSet<string> { "nr", "not rated", "unrated", "ur", "n/a" };
        /// <summary>An age as the rating boards write it: "CH-12", "FSK-16", "FSK 16", "DE-12", "12", "18+", "ab 12".</summary>
        static readonly System.Text.RegularExpressions.Regex Age = new System.Text.RegularExpressions.Regex(
            @"^(?:(?:fsk|fsf|ch|de|at|ab)[-\s/]?)?(\d{1,2})\+?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>
        /// An age rating in a calm form (owner 2026-11-29, E3): an age becomes „ab 12“ ("12+" in English), any other rating
        /// stays as the library has it ("TV-MA", "PG-13"); "" for none or "not rated".
        /// </summary>
        public static string AgeOf(string raw)
        {
            var r = (raw ?? "").Trim();
            if (r.Length == 0 || Unrated.Contains(r.ToLowerInvariant())) return "";
            var m = Age.Match(r);
            return m.Success ? T("media.age", int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) : r;
        }

        /// <summary>A series' years: „2023–“ while it runs, „2019–2023“ when it ended, else the first year.</summary>
        public static string Years(MediaItem item)
        {
            if (item.Year <= 0) return "";
            var y = item.Year.ToString(CultureInfo.InvariantCulture);
            if (item.Status == SeriesStatus.Continuing) return y + "–";
            if (item.EndYear > item.Year) return y + "–" + item.EndYear.ToString(CultureInfo.InvariantCulture);
            return y;
        }

        /// <summary>A day as the badges write it: „14. Jan.“ ("Jan 14").</summary>
        public static string Day(long ms) => Core.I18n.Format(ms, "format.day_month");

        /// <summary>A movie's details line (c2): „2025 · ab 12 · 2 Std. 36 Min. · Drama“ (the ★ rating follows it, drawn).</summary>
        public static string MovieLine(MediaItem item, IReadOnlyList<string> genres) =>
            Join(item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "", AgeOf(item.AgeRating), Runtime(item.RuntimeMinutes),
                genres?.FirstOrDefault() ?? "");

        /// <summary>A card of „Weil du … geschaut hast“ (a5): „Science-Fiction · 2 Staffeln“, „Drama · 2021“.</summary>
        public static string LikeLine(MediaItem item) => Join(item.Genres?.FirstOrDefault() ?? "",
            item.Kind == MediaKind.Series ? Seasons(item.SeasonCount) : item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "");

        /// <summary>
        /// A card of „Nochmals ansehen“ (a6): a series „alle 2 Staffeln gesehen“, a title watched more than once „zweimal
        /// gesehen“, else when: „gesehen im Oktober“ this year, „gesehen 2025“ before.
        /// </summary>
        public static string WatchedLine(MediaItem item, long now = -1)
        {
            if (item.Kind == MediaKind.Series && item.Played && item.SeasonCount > 1) return T("media.all_seasons", item.SeasonCount);
            if (item.Kind == MediaKind.Series && item.Played) return T("media.all_watched");
            if (item.PlayCount == 2) return T("media.watched_twice");
            if (item.PlayCount > 2) return T("media.watched_times", item.PlayCount);
            if (item.LastPlayedAt <= 0) return "";
            var then = DateTimeOffset.FromUnixTimeMilliseconds(item.LastPlayedAt).ToLocalTime();
            var year = DateTimeOffset.FromUnixTimeMilliseconds(now < 0 ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : now).ToLocalTime().Year;
            return then.Year == year ? T("media.watched_in", then.ToString("MMMM", Core.I18n.Locale)) : T("media.watched_year", then.Year);
        }

        /// <summary>"5 Folgen", "1 Folge".</summary>
        public static string Episodes(int n) => n == 1 ? T("media.episode_one") : T("media.episodes", n);

        /// <summary>A season card's line: „5 Folgen · gesehen“, „5 Folgen · 2 ungesehen“.</summary>
        public static string SeasonLine(int episodeCount, int unplayed)
        {
            if (episodeCount <= 0) return "";
            return unplayed == 0 ? Join(Episodes(episodeCount), T("media.watched")) : Join(Episodes(episodeCount), T("media.unplayed", unplayed));
        }
    }
}
