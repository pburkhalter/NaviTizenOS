using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;

namespace Navi.Core.Api
{
    /// <summary>
    /// The requests' answers (H2, docs/api.md → Requests; Android's api/RequestJson.kt, f542272): flat like the library's
    /// (<see cref="LibraryJson"/>), no pictures; a title by its kind and TMDB number (what <c>POST /requests</c> takes), the
    /// library's itemId when it has the title. Pure (ApiCheck's RequestJsonChecks).
    /// </summary>
    public static class RequestJson
    {
        public static Dictionary<string, object> Title(RequestTitle t) => new Dictionary<string, object>
        {
            ["kind"] = t.Kind == MediaKind.Series ? "series" : "movie",
            ["tmdbId"] = t.TmdbId,
            ["title"] = t.Title,
            ["year"] = t.Year > 0 ? (object)t.Year : null,
            ["status"] = t.Status.ToString().ToLowerInvariant(),
            ["progressPercent"] = Percent(t.Progress),
            ["itemId"] = t.LibraryId,
        };

        public static Dictionary<string, object> Request(MediaRequest r, TimeZoneInfo zone) => new Dictionary<string, object>
        {
            ["id"] = r.Id,
            ["title"] = Title(r.Title),
            ["seasons"] = r.Seasons.Cast<object>().ToList(),
            ["is4k"] = r.Is4k,
            ["state"] = r.State.ToString().ToLowerInvariant(),
            ["running"] = RequestsRepo.Running(r),
            ["progressPercent"] = Percent(r.Progress),
            ["minutesLeft"] = r.MinutesLeft >= 0 ? (object)r.MinutesLeft : null,
            ["requestedAt"] = LibraryJson.Date(r.RequestedAt, zone),
            ["availableAt"] = LibraryJson.Date(r.AvailableAt, zone),
        };

        public static Dictionary<string, object> Issue(MediaIssue i, TimeZoneInfo zone) => new Dictionary<string, object>
        {
            ["id"] = i.Id,
            ["title"] = Title(i.Title),
            ["kind"] = i.Kind.ToString().ToLowerInvariant(),
            ["season"] = i.Season > 0 ? (object)i.Season : null,
            ["episode"] = i.Episode > 0 ? (object)i.Episode : null,
            ["open"] = i.Open,
            ["createdAt"] = LibraryJson.Date(i.CreatedAt, zone),
        };

        /// <summary><c>GET /requests</c>: <c>{requests, issues}</c>, the newest first.</summary>
        public static Dictionary<string, object> Mine(RequestsRepo.Mine m, TimeZoneInfo zone = null)
        {
            var z = zone ?? TimeZoneInfo.Local;
            return new Dictionary<string, object>
            {
                ["requests"] = m.Requests.Select(r => (object)Request(r, z)).ToList(),
                ["issues"] = m.Issues.Select(i => (object)Issue(i, z)).ToList(),
            };
        }

        /// <summary>0–100 while something downloads, null when nothing is known (Kotlin's roundToInt: half up).</summary>
        static object Percent(float p) => p < 0f ? null : (object)(int)Math.Floor(Math.Max(0f, Math.Min(1f, p)) * 100f + 0.5f);
    }
}
