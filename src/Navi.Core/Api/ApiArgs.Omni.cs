using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Api
{
    /// <summary>
    /// <c>POST /api/v1/omni</c> and MCP <c>navi_omni</c> (Android 96f3733): [Kind] movie, series or music with a [Query],
    /// or a library [ItemId] (a video); [Play] opens the player and plays instead of showing the title.
    /// </summary>
    public sealed class OmniArgs
    {
        public string Kind { get; }
        public string Query { get; }
        public string ItemId { get; }
        public bool Play { get; }
        public OmniArgs(string kind, string query, string itemId, bool play) { Kind = kind; Query = query; ItemId = itemId; Play = play; }
    }

    public static partial class ApiArgs
    {
        /// <summary>Omni's catalogues.</summary>
        public static readonly IReadOnlyList<string> OmniKinds = new[] { "movie", "series", "music" };

        /// <summary>Exactly one of query (with its kind) or a library itemId (a video; music takes a query).</summary>
        public static OmniArgs Omni(Dictionary<string, object> o)
        {
            Known(o, "kind", "query", "itemId", "play");
            var kind = Text(o, "kind")?.ToLowerInvariant();
            var query = Text(o, "query");
            var itemId = Text(o, "itemId");
            if ((query == null) == (itemId == null)) Bad("Give exactly one of query or itemId");
            if (itemId != null && !ItemIdPattern.IsMatch(itemId)) Bad("Invalid library itemId");
            if (query != null && kind == null) Bad("kind is required with query");
            if (kind != null && !OmniKinds.Contains(kind)) Bad("kind: movie, series or music");
            if (kind == "music" && itemId != null) Bad("music uses query");
            return new OmniArgs(kind, query, itemId, Bool(o, "play") ?? false);
        }
    }
}
