using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Navi.Core.Api
{
    /// <summary>
    /// The library tools' answers (docs/api.md → Library), for agents and the small language model of a voice assistant:
    /// flat, no pictures, ids to play or show, and the facts a wish asks about (watched, started, episodes not watched,
    /// when last played). Unknown values are <c>null</c>. Dates are ISO 8601 in the TV's time zone
    /// ("2026-11-23T21:15:00+01:00"), so "yesterday" needs no conversion. The port of Android's api/LibraryJson.kt (pure:
    /// ApiCheck's LibraryJsonChecks).
    /// </summary>
    public static class LibraryJson
    {
        /// <summary>A list's overviews are cut to this many characters (whole words, "…"); the details carry the whole text.</summary>
        public const int Overview = 200;

        static readonly Regex Spaces = new Regex("\\s+");

        /// <summary><c>GET /library</c>: <c>{total, items}</c>.</summary>
        public static Dictionary<string, object> Page(MediaPage p, TimeZoneInfo zone = null) => new Dictionary<string, object>
        {
            ["total"] = p.Total, ["items"] = p.Items.Select(i => (object)Item(i, zone ?? TimeZoneInfo.Local, Overview)).ToList(),
        };

        /// <summary><c>GET /library/genres</c>: <c>{genres: [{id, name}]}</c>.</summary>
        public static Dictionary<string, object> Genres(IReadOnlyList<Genre> list) => new Dictionary<string, object>
        {
            ["genres"] = list.Select(g => (object)new Dictionary<string, object> { ["id"] = g.Id, ["name"] = g.Name }).ToList(),
        };

        /// <summary><c>GET /library/continue</c>: the "Weiterschauen" list; a movie has no series, season or episode.</summary>
        public static List<object> ContinueList(IReadOnlyList<MediaItem> list, TimeZoneInfo zone = null) => list.Select(i =>
        {
            var o = new Dictionary<string, object> { ["itemId"] = i.Id, ["kind"] = Kind(i.Kind), ["title"] = i.Name };
            EpisodeFacts(o, i, always: true);
            o["progressPercent"] = Percent(i);
            o["lastPlayed"] = Date(i.LastPlayedAt, zone ?? TimeZoneInfo.Local);
            return (object)o;
        }).ToList();

        /// <summary>
        /// <c>GET /library/item/&lt;id&gt;</c>: [d]'s facts with the whole overview; a series also its seasons (with
        /// <c>played</c>), its status and last year, [nextUp] (the episode <c>/play</c> plays for it) and <c>upcoming</c> (its
        /// next episode not aired yet, with its date); others <c>null</c> there. No <c>lastPlayed</c>: a series' details do
        /// not know it (the library search does).
        /// </summary>
        public static Dictionary<string, object> Details(MediaDetails d, MediaItem nextUp, TimeZoneInfo zone = null)
        {
            var i = d.Item;
            var o = Item(i, zone ?? TimeZoneInfo.Local, overviewMax: null);
            o.Remove("lastPlayed");
            if (d.Genres.Count > 0) o["genres"] = d.Genres.Cast<object>().ToList();
            bool series = i.Kind == MediaKind.Series;
            o["seasons"] = !series ? null : d.Seasons.Select(s =>
            {
                bool counted = s.EpisodeCount > 0;
                return (object)new Dictionary<string, object>
                {
                    ["id"] = s.Id, ["number"] = s.Number, ["episodeCount"] = counted ? (object)s.EpisodeCount : null,
                    ["unplayed"] = counted ? (object)s.UnplayedCount : null, ["played"] = counted ? (object)s.Played : null,
                };
            }).ToList();
            o["status"] = !series ? null : i.Status == SeriesStatus.Continuing ? "continuing" : i.Status == SeriesStatus.Ended ? "ended" : null;
            o["endYear"] = series && i.EndYear > 0 ? (object)i.EndYear : null;
            o["nextUp"] = nextUp == null || !series ? null : EpisodeRef(nextUp);
            if (d.Upcoming != null && series)
            {
                var u = EpisodeRef(d.Upcoming);
                u["date"] = Date(d.Upcoming.PremiereAt, zone ?? TimeZoneInfo.Local);
                o["upcoming"] = u;
            }
            else o["upcoming"] = null;
            // Phase 2 (E2, E4, E5, E6): the first of the cast, the collection it is part of, its extras and trailers.
            o["cast"] = d.People.Take(Cast).Select(p => (object)new Dictionary<string, object>
            {
                ["personId"] = p.Id, ["name"] = p.Name, ["role"] = string.IsNullOrEmpty(p.Role) ? null : p.Role, ["kind"] = KindId(p.Kind),
            }).ToList();
            o["collection"] = d.Collection == null ? null : new Dictionary<string, object>
            {
                ["id"] = d.Collection.Id, ["name"] = d.Collection.Name, ["part"] = d.Collection.Index, ["of"] = d.Collection.Count,
            };
            o["extras"] = d.Extras.Count;
            o["trailer"] = d.Trailers.Count > 0 ? "local" : d.TrailerUrls.Count > 0 ? "web" : null;
            return o;
        }

        /// <summary>The cast a details answer names (the rest is on the person's and the title's pages).</summary>
        public const int Cast = 10;

        /// <summary>Kotlin's enum name in lowercase ("actor", "guest_star" …).</summary>
        static string KindId(PersonKind k)
        {
            switch (k)
            {
                case PersonKind.Actor: return "actor";
                case PersonKind.Director: return "director";
                case PersonKind.Writer: return "writer";
                case PersonKind.Producer: return "producer";
                case PersonKind.GuestStar: return "guest_star";
                default: return "other";
            }
        }

        /// <summary>An episode named by its id, numbers and title (a series' next-up or upcoming episode).</summary>
        static Dictionary<string, object> EpisodeRef(MediaItem n) => new Dictionary<string, object>
        {
            ["itemId"] = n.Id, ["season"] = n.SeasonNumber > 0 ? (object)n.SeasonNumber : null,
            ["episode"] = n.EpisodeNumber > 0 ? (object)n.EpisodeNumber : null, ["title"] = n.Name,
        };

        /// <summary><c>POST /library/item/&lt;id&gt;/played|favorite</c>: what is now so, <c>{ok, itemId, title, &lt;key&gt;: value}</c>.</summary>
        public static Dictionary<string, object> Changed(MediaItem i, string key, bool value) => new Dictionary<string, object>
        {
            ["ok"] = true, ["itemId"] = i.Id, ["title"] = i.Name, [key] = value,
        };

        /// <summary>One title; [overviewMax] null = the whole overview. An episode also names its series, season and episode.</summary>
        public static Dictionary<string, object> Item(MediaItem i, TimeZoneInfo zone, int? overviewMax)
        {
            var o = new Dictionary<string, object> { ["itemId"] = i.Id, ["kind"] = Kind(i.Kind), ["title"] = i.Name };
            EpisodeFacts(o, i, always: false);
            var overview = i.Overview?.Trim();
            if (overview?.Length == 0) overview = null;
            o["year"] = i.Year > 0 ? (object)i.Year : null;
            o["genres"] = i.Genres.Cast<object>().ToList();
            o["rating"] = i.Rating > 0f ? (object)(Math.Floor(i.Rating * 10f + 0.5f) / 10.0) : null;
            o["runtimeMinutes"] = i.RuntimeMinutes > 0 ? (object)i.RuntimeMinutes : null;
            o["overview"] = overview == null ? null : overviewMax == null ? overview : Cut(overview, overviewMax.Value);
            var age = i.AgeRating?.Trim();
            o["ageRating"] = string.IsNullOrEmpty(age) ? null : age;
            o["played"] = i.Played;
            o["favorite"] = i.Favorite;
            o["progressPercent"] = Percent(i);
            o["remainingMinutes"] = i.RemainingMinutes > 0 && Percent(i) != null && i.Kind != MediaKind.Series ? (object)i.RemainingMinutes : null;
            o["unplayedEpisodes"] = i.Kind == MediaKind.Series ? (object)i.UnplayedCount : null;
            o["lastPlayed"] = Date(i.LastPlayedAt, zone);
            return o;
        }

        /// <summary>series, season, episode: for an episode; [always] also for the others (as <c>null</c>).</summary>
        static void EpisodeFacts(Dictionary<string, object> o, MediaItem i, bool always)
        {
            bool episode = i.Kind == MediaKind.Episode;
            if (!episode && !always) return;
            o["series"] = episode ? i.SeriesName : null;
            o["season"] = episode && i.SeasonNumber > 0 ? (object)i.SeasonNumber : null;
            o["episode"] = episode && i.EpisodeNumber > 0 ? (object)i.EpisodeNumber : null;
        }

        public static string Kind(MediaKind k) => k.ToString().ToLowerInvariant();

        /// <summary>How far it is watched (a series: its episodes), 0–100; null = not started (or watched and reset).</summary>
        static object Percent(MediaItem i) => i.Progress > 0f ? (object)Math.Max(0, Math.Min(100, (int)Math.Floor(i.Progress * 100f + 0.5f))) : null;

        /// <summary>ISO 8601 with the zone's offset ("Z" for none, as Java writes it), to the second; <c>null</c> for 0 (never or unknown).</summary>
        public static object Date(long ms, TimeZoneInfo zone)
        {
            if (ms <= 0L) return null;
            var t = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ms), zone ?? TimeZoneInfo.Local);
            var off = t.Offset;
            var zoneText = off == TimeSpan.Zero ? "Z" : (off < TimeSpan.Zero ? "-" : "+") + off.Duration().ToString("hh\\:mm", CultureInfo.InvariantCulture);
            return t.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + zoneText;
        }

        /// <summary>[s] on one line, at most [max] characters: cut after a whole word with "…".</summary>
        public static string Cut(string s, int max)
        {
            var t = Spaces.Replace(s, " ").Trim();
            if (t.Length <= max) return t;
            var head = t.Substring(0, max - 1);
            int space = head.LastIndexOf(' ');
            if (space > max / 2) head = head.Substring(0, space);
            if (head.Length > 0 && char.IsHighSurrogate(head[head.Length - 1])) head = head.Substring(0, head.Length - 1);
            return head.TrimEnd(' ', ',', ';', ':', '-', '–') + "…";
        }
    }
}
