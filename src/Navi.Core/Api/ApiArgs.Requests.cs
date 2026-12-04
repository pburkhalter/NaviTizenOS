using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Navi.Core.Api
{
    /// <summary><c>POST /requests</c>, MCP <c>navi_request_media</c>: a title by [Query] or by [TmdbId] with [Kind]; a series' [Seasons] (null: every missing one).</summary>
    public sealed class RequestArgs
    {
        public string Query { get; }
        public MediaKind? Kind { get; }
        public int TmdbId { get; }
        public IReadOnlyList<int> Seasons { get; }
        public bool Is4k { get; }
        public RequestArgs(string query, MediaKind? kind, int tmdbId, IReadOnlyList<int> seasons, bool is4k)
        { Query = query; Kind = kind; TmdbId = tmdbId; Seasons = seasons; Is4k = is4k; }
    }

    public static partial class ApiArgs
    {
        // ---- requests (H2, Android's ApiArgs.request, f542272) ----------------------------------------------------------

        public const int MaxSeasons = 100;

        /// <summary><c>POST /requests</c>, MCP <c>navi_request_media</c> (docs/api.md → Requests).</summary>
        public static RequestArgs Request(Dictionary<string, object> o)
        {
            Known(o, "query", "kind", "tmdbId", "seasons", "is4k");
            var query = Text(o, "query");
            var kind = Kind(o);
            var tmdb = Int(o, "tmdbId");
            if ((query == null) == (tmdb == null)) Bad("give one of query or tmdbId (with kind)");
            if (tmdb != null && tmdb <= 0) Bad("tmdbId: a positive number (from GET /api/v1/requests or the title's page)");
            if (tmdb != null && kind == null) Bad("tmdbId needs kind (movie or series)");
            List<int> seasons = null;
            if (o.TryGetValue("seasons", out var raw) && raw != null)
            {
                var a = raw as List<object> ?? Bad<List<object>>("seasons: a list of season numbers");
                if (a.Count == 0 || a.Count > MaxSeasons) Bad("seasons: 1 to " + MaxSeasons + " season numbers (leave it out for every missing one)");
                seasons = a.Select(SeasonNumber).Distinct().OrderBy(n => n).ToList();
            }
            if (seasons != null && kind == MediaKind.Movie) Bad("seasons: only for a series");
            return new RequestArgs(query, kind, tmdb ?? 0, seasons, Bool(o, "is4k") ?? false);
        }

        /// <summary>A season's number, 1–999 (a whole number or its digits).</summary>
        static int SeasonNumber(object v)
        {
            int? n = null;
            if (v is double d && d == System.Math.Floor(d) && d >= 1 && d <= 999) n = (int)d;
            else if (v is int i) n = i;
            else if (v is long l && l >= 1 && l <= 999) n = (int)l;
            else if (v is string s && int.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p)) n = p;
            if (n == null || n < 1 || n > 999) Bad("seasons: season numbers from 1");
            return n.Value;
        }
    }
}
