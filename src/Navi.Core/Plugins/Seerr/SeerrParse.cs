using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Navi.Core.Plugins.Seerr
{
    /// <summary>
    /// Seerr's answers (API v1, checked against the v3.5.2 source) into the core's request models (Android's SeerrParse.kt,
    /// f542272). Defensive throughout: fields missing in older versions read as "unknown"; <c>mediaInfo.downloadStatus</c>
    /// is in the source, not the docs.
    /// </summary>
    static class SeerrParse
    {
        /// <summary>Seerr's MediaStatus: 1 unknown, 2 pending, 3 processing, 4 partially available, 5 available, 6 blocklisted, 7 deleted.</summary>
        public static Availability AvailabilityOf(int code)
        {
            switch (code)
            {
                case 2: return Availability.Requested;
                case 3: return Availability.Processing;
                case 4: return Availability.Partial;
                case 5: return Availability.Available;
                case 6: return Availability.Blocked;
                default: return Availability.Unknown;
            }
        }

        /// <summary>MediaRequestStatus: 1 pending, 2 approved, 3 declined, 4 failed, 5 completed.</summary>
        public static RequestState State(int code)
        {
            switch (code)
            {
                case 2: return RequestState.Approved;
                case 3: return RequestState.Declined;
                case 4: return RequestState.Failed;
                case 5: return RequestState.Completed;
                default: return RequestState.Pending;
            }
        }

        public static IssueKind IssueKindOf(int code)
        {
            switch (code)
            {
                case 1: return IssueKind.Video;
                case 2: return IssueKind.Audio;
                case 3: return IssueKind.Subtitles;
                default: return IssueKind.Other;
            }
        }

        public static int IssueCode(IssueKind k)
        {
            switch (k)
            {
                case IssueKind.Video: return 1;
                case IssueKind.Audio: return 2;
                case IssueKind.Subtitles: return 3;
                default: return 4;
            }
        }

        public static MediaKind? KindOf(string mediaType)
        {
            switch (mediaType)
            {
                case "movie": return MediaKind.Movie;
                case "tv": return MediaKind.Series;
                default: return null;
            }
        }

        public static string TypeOf(MediaKind kind) => kind == MediaKind.Series ? "tv" : "movie";

        /// <summary>An ISO 8601 time ("2026-09-21T14:33:20.000Z") in ms; null when there is none or it does not parse (Android's isoMillis).</summary>
        public static long? IsoMillis(string s) =>
            !string.IsNullOrEmpty(s) && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
                ? d.ToUnixTimeMilliseconds() : (long?)null;

        /// <summary>A number at [k] (org.json's optDouble: numeric texts too); NaN when missing or not a number.</summary>
        static double Number(Dictionary<string, object> o, string k)
        {
            if (o == null || !o.TryGetValue(k, out var v) || v == null) return double.NaN;
            if (v is double d) return d;
            return v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : double.NaN;
        }

        /// <summary>
        /// The download of [info] (<c>mediaInfo</c>; [k4] the 4K one): 1 − bytes left / bytes, and the minutes until the
        /// estimated end ([now] ms); (-1, -1) when nothing downloads.
        /// </summary>
        public static (float Progress, int Minutes) Download(Dictionary<string, object> info, bool k4, long now)
        {
            double size = 0, left = 0;
            long end = 0;
            foreach (var d in info.Arr(k4 ? "downloadStatus4k" : "downloadStatus").Objects())
            {
                var s = Number(d, "size");
                if (double.IsNaN(s) || s <= 0) continue;
                size += s;
                // Missing or not a number: nothing left (org.json's optDouble default).
                var l = Number(d, "sizeLeft");
                left += double.IsNaN(l) ? 0 : Math.Max(0, Math.Min(s, l));
                if (IsoMillis(d.StrOrNull("estimatedCompletionTime")) is long at && at > end) end = at;
            }
            if (size <= 0) return (-1f, -1);
            int minutes = end > now ? (int)((end - now + 59_999) / 60_000) : -1;
            return ((float)Math.Max(0, Math.Min(1, 1 - left / size)), minutes);
        }

        /// <summary>A search or discover result, a movie's or a series' details; null for a person or a collection.</summary>
        public static RequestTitle Title(Dictionary<string, object> o, Images images, long now, MediaKind? fallbackKind = null)
        {
            var kind = KindOf(o.StrOrNull("mediaType")) ?? fallbackKind;
            if (kind == null) return null;
            int tmdb = o.Int("id");
            if (tmdb <= 0) return null;
            var info = o.Obj("mediaInfo");
            var (progress, _) = Download(info, false, now);
            bool series = kind == MediaKind.Series;
            var name = (series ? o.StrOrNull("name") : o.StrOrNull("title")) ?? o.StrOrNull("title") ?? o.StrOrNull("name");
            if (name == null) return null;
            var date = series ? o.StrOrNull("firstAirDate") : o.StrOrNull("releaseDate");
            int year = date != null && date.Length >= 4 && int.TryParse(date.Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : 0;
            return new RequestTitle(kind.Value, tmdb, name, year, o.StrOrNull("overview"),
                o.StrOrNull("posterPath") is string p ? images.Poster(p) : null,
                o.StrOrNull("backdropPath") is string b ? images.Backdrop(b) : null,
                AvailabilityOf(info?.Int("status", 1) ?? 1), AvailabilityOf(info?.Int("status4k", 1) ?? 1), progress,
                info.StrOrNull("jellyfinMediaId"));
        }

        /// <summary><c>{results: [...]}</c> of search and discover: the films and series (people and collections left out).</summary>
        public static List<RequestTitle> Titles(Dictionary<string, object> o, Images images, long now, MediaKind? kind = null) =>
            o.Arr("results").Objects().Select(x => Title(x, images, now, kind)).Where(t => t != null).ToList();

        /// <summary>
        /// <c>/movie/{id}</c> or <c>/tv/{id}</c>: the title, its seasons (season 0, the specials, left out) with the library's
        /// state of each from <c>mediaInfo.seasons</c>, and the server's settings ([can4k], [partial]).
        /// </summary>
        public static RequestDetails Details(Dictionary<string, object> o, MediaKind kind, Images images, bool can4k, bool partial, long now)
        {
            var t = Title(o, images, now, kind);
            if (t == null) return null;
            var info = o.Obj("mediaInfo");
            var states = new Dictionary<int, int>();
            info.Arr("seasons").ForEachObject(s => states[s.Int("seasonNumber", -1)] = s.Int("status", 1));
            var seasons = kind != MediaKind.Series ? new List<RequestSeason>() : o.Arr("seasons").Objects()
                .Where(s => s.Int("seasonNumber") > 0)
                .Select(s =>
                {
                    int n = s.Int("seasonNumber");
                    return new RequestSeason(n, s.Int("episodeCount"), AvailabilityOf(states.TryGetValue(n, out var st) ? st : 1), Day(s.StrOrNull("airDate")));
                }).ToList();
            return new RequestDetails(t, seasons, can4k, partial, info?.Int("id") ?? 0);
        }

        /// <summary>The kind and TMDB number a request's or issue's media names (to read its title first); null when it names none.</summary>
        public static (MediaKind Kind, int Tmdb)? MediaOf(Dictionary<string, object> o, bool withType)
        {
            var media = o.Obj("media");
            if (media == null) return null;
            var kind = KindOf(media.StrOrNull("mediaType") ?? (withType ? o.StrOrNull("type") : null));
            int tmdb = media.Int("tmdbId");
            return kind == null || tmdb <= 0 ? null : ((MediaKind, int)?)(kind.Value, tmdb);
        }

        /// <summary>
        /// One request of <c>/request</c> ([titleOf]: the title of its media, which a request does not carry; [now] for the
        /// download's minutes; [me] the person's Seerr user number, 0 unknown: who asked and whether it is theirs;
        /// [available]: it is known to be in the library (<see cref="RequestAvailable"/>), with the time it got there;
        /// Android 1f2ae65).
        /// </summary>
        public static MediaRequest Request(Dictionary<string, object> o, long now, Func<MediaKind, int, RequestTitle> titleOf, int me = 0,
            bool available = false)
        {
            var m = MediaOf(o, true);
            if (m == null) return null;
            var (kind, tmdb) = m.Value;
            var media = o.Obj("media");
            bool is4k = o.Bool("is4k", false);
            var (progress, minutes) = Download(media, is4k, now);
            var status = available ? Availability.Available : AvailabilityOf(media.Int(is4k ? "status4k" : "status", 1));
            var title = titleOf(kind, tmdb) ?? new RequestTitle(kind, tmdb, "#" + tmdb);
            var by = o.Obj("requestedBy");
            var withStatus = new RequestTitle(title.Kind, title.TmdbId, title.Title, title.Year, title.Overview, title.Poster, title.Backdrop,
                status, title.Status4k, progress, media.StrOrNull("jellyfinMediaId") ?? title.LibraryId);
            long availableAt = available ? AvailableAt(o)
                : status == Availability.Available ? IsoMillis(media.StrOrNull("mediaAddedAt")) ?? IsoMillis(media.StrOrNull("updatedAt")) ?? 0L
                : 0L;
            return new MediaRequest(
                o.Int("id"),
                withStatus,
                o.Arr("seasons").Objects().Select(s => s.Int("seasonNumber")).Where(n => n > 0).OrderBy(n => n).ToList(),
                is4k,
                IsoMillis(o.StrOrNull("createdAt")) ?? 0L,
                State(o.Int("status", 1)),
                progress,
                minutes,
                availableAt,
                by.StrOrNull("displayName") ?? by.StrOrNull("jellyfinUsername") ?? by.StrOrNull("username") ?? "",
                by.StrOrNull("jellyfinUserId")?.Replace("-", "").ToLowerInvariant() ?? "",
                me <= 0 || by == null || by.Int("id") == me);
        }

        /// <summary>The asked-for seasons of request [o] (empty: a film, or a series asked for whole).</summary>
        static List<int> AskedSeasons(Dictionary<string, object> o) =>
            o.Arr("seasons").Objects().Select(s => s.Int("seasonNumber")).Where(n => n > 0).ToList();

        /// <summary>
        /// Whether request [o] is in the library now (the bell, Android 1f2ae65): Seerr marked it completed (v3: when its
        /// media became available), its media is available (in 4K for a 4K request), or every season it asked for is.
        /// </summary>
        public static bool RequestAvailable(Dictionary<string, object> o)
        {
            var media = o.Obj("media");
            if (media == null) return false;
            if (o.Int("status", 1) == 5) return true;
            var key = o.Bool("is4k", false) ? "status4k" : "status";
            if (media.Int(key, 1) == 5) return true;
            var asked = AskedSeasons(o);
            if (asked.Count == 0) return false;
            var have = new Dictionary<int, int>();
            media.Arr("seasons").ForEachObject(s => have[s.Int("seasonNumber", -1)] = s.Int(key, 1));
            return asked.All(n => have.TryGetValue(n, out var st) && st == 5);
        }

        /// <summary>
        /// When request [o] got into the library: the latest change of its asked-for seasons, else its media's
        /// <c>mediaAddedAt</c> (or last change); 0 unknown.
        /// </summary>
        public static long AvailableAt(Dictionary<string, object> o)
        {
            var media = o.Obj("media");
            if (media == null) return 0L;
            var asked = new HashSet<int>(AskedSeasons(o));
            if (asked.Count > 0)
            {
                var times = media.Arr("seasons").Objects().Where(s => asked.Contains(s.Int("seasonNumber", -1)))
                    .Select(s => IsoMillis(s.StrOrNull("updatedAt"))).Where(t => t != null).Select(t => t.Value).ToList();
                if (times.Count > 0) return times.Max();
            }
            return IsoMillis(media.StrOrNull("mediaAddedAt")) ?? IsoMillis(media.StrOrNull("updatedAt")) ?? IsoMillis(o.StrOrNull("updatedAt")) ?? 0L;
        }

        /// <summary>
        /// Seerr's permission bits that show everyone's requests (server/lib/permissions.ts): ADMIN 2, MANAGE_REQUESTS 16,
        /// REQUEST_VIEW 16384.
        /// </summary>
        public static bool SeesAll(long permissions) => (permissions & (2L | 16L | 16384L)) != 0L;

        /// <summary>One issue of <c>/issue</c> (status 1 open, 2 resolved).</summary>
        public static MediaIssue Issue(Dictionary<string, object> o, Func<MediaKind, int, RequestTitle> titleOf)
        {
            var m = MediaOf(o, false);
            if (m == null) return null;
            var (kind, tmdb) = m.Value;
            return new MediaIssue(
                o.Int("id"),
                titleOf(kind, tmdb) ?? new RequestTitle(kind, tmdb, "#" + tmdb),
                IssueKindOf(o.Int("issueType", 4)),
                o.Int("problemSeason"),
                o.Int("problemEpisode"),
                IsoMillis(o.StrOrNull("createdAt")) ?? 0L,
                o.Int("status", 1) != 2);
        }

        /// <summary>"2026-01-14" as ms at midnight UTC; 0 for none.</summary>
        public static long Day(string s) => s != null && s.Length >= 10 ? IsoMillis(s.Substring(0, 10) + "T00:00:00Z") ?? 0L : 0L;

        static readonly Regex SessionPattern = new Regex(@"connect\.sid=([^;,\s]+)", RegexOptions.CultureInvariant);

        /// <summary>The session cookie in a <c>Set-Cookie</c> header (the connection joins several with ", ").</summary>
        public static string SessionCookie(string setCookie)
        {
            if (setCookie == null) return null;
            var m = SessionPattern.Match(setCookie);
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>Picture addresses: Seerr's own image cache when it keeps one ([proxy]), else TMDB's.</summary>
        public sealed class Images
        {
            readonly string baseUrl;
            readonly bool proxy;
            public Images(string baseUrl, bool proxy) { this.baseUrl = baseUrl; this.proxy = proxy; }

            public string Poster(string path) => Url("w342", path);
            public string Backdrop(string path) => Url("w1280", path);

            string Url(string size, string path)
            {
                if (path == null || !path.StartsWith("/", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
                    path.Contains("..") || path.Contains("://")) return null;
                return proxy ? baseUrl + "/imageproxy/tmdb/t/p/" + size + path : "https://image.tmdb.org/t/p/" + size + path;
            }
        }
    }
}
