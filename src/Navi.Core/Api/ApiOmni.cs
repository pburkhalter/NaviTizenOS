using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core.Content;
using static Navi.Core.Strings;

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

    public sealed partial class ApiActions
    {
        /// <summary>
        /// Brings a title to the front (Android's Actions.omni): music searches every ready service (an exact title, a track
        /// first; else a track with every word; else the first hit), a video the library (an exact title of the kind, else
        /// the first) or takes the item; a series shows the episode <see cref="MediaRepo.EpisodeForOmni"/> picks. [Play]: a
        /// video plays in Navi's player (a series its episode, <see cref="Play"/>); music opens Omni's player. While this
        /// Navi has no Omni page (<see cref="Omni.PageAvailable"/>) showing is a 503 and music's play plays on its service.
        /// Not found: 404 in the UI language. Answers <c>{ok, title, itemId?, message}</c>.
        /// </summary>
        public async Task<object> Omni(OmniArgs a)
        {
            if (a.Kind == "music")
            {
                if (!MusicRepo.Ready()) throw new ApiError(409, "No music service is ready.");
                var query = a.Query;
                var hits = await SearchRepo.MusicBlocking(query).ConfigureAwait(false);
                var entry = BestMusic(hits, query) ?? throw new ApiError(404, T("api.play.not_found", query));
                if (!Content.Omni.PageAvailable)
                {
                    if (!a.Play) throw new ApiError(503, Content.Omni.Unavailable);
                    await entry.Service.Plugin.Play(entry.Item).ConfigureAwait(false);
                    return O(("ok", true), ("title", entry.Item.Title), ("message", "Playing '" + entry.Item.Title + "'."));
                }
                await ShowOmni(new OmniContent.Audio(entry.Service.Id, entry.Item, a.Play)).ConfigureAwait(false);
                return O(("ok", true), ("title", entry.Item.Title),
                    ("message", a.Play ? "Opening the music player." : "Navi shows '" + entry.Item.Title + "' in Omni."));
            }
            var lib = ReadyLibrary();
            var accepted = a.Kind == "movie" ? new[] { MediaKind.Movie }
                : a.Kind == "series" ? new[] { MediaKind.Series, MediaKind.Episode }
                : new[] { MediaKind.Movie, MediaKind.Series, MediaKind.Episode };
            var id = a.ItemId;
            if (id == null)
            {
                var hits = (await lib.Search(a.Query, 25).ConfigureAwait(false)).Where(i => accepted.Contains(i.Kind)).ToList();
                id = (hits.FirstOrDefault(i => string.Equals(i.Title, a.Query, StringComparison.OrdinalIgnoreCase)) ?? hits.FirstOrDefault())?.Id
                    ?? throw new ApiError(404, T("api.play.not_found", a.Query));
            }
            var detail = await Details(lib, id).ConfigureAwait(false);
            if (detail == null || !accepted.Contains(detail.Item.Kind)) throw new ApiError(404, T("api.play.unknown_item"));
            var item = detail.Item;
            var episode = item.Kind == MediaKind.Series ? await MediaRepo.EpisodeForOmni(detail).ConfigureAwait(false)
                : item.Kind == MediaKind.Episode ? item : null;
            if (a.Play)
            {
                var playable = item.Kind != MediaKind.Series ? id : episode?.Id ?? throw new ApiError(404, T("api.play.no_next", item.Title));
                return await Play(new PlayArgs(new PlayTarget.Item(playable), fromStart: false, audio: null, subtitle: null, autoPlay: true)).ConfigureAwait(false);
            }
            if (!Content.Omni.PageAvailable) throw new ApiError(503, Content.Omni.Unavailable);
            await ShowOmni(new OmniContent.Video(id, episode?.Id, item.Title)).ConfigureAwait(false);
            return O(("ok", true), ("title", item.Title), ("itemId", id), ("message", "Navi shows '" + item.Title + "' in Omni."));
        }

        /// <summary>Android's choice among the music hits: an exact title (a track first), a track with every word, a track, any hit.</summary>
        internal static MusicEntry BestMusic(IReadOnlyList<MusicEntry> hits, string query)
        {
            var tracks = hits.Where(h => h.Item.Kind == MusicKind.Track).ToList();
            var words = Regex.Split(query.Trim(), "\\s+");
            bool Has(string text, string w) => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
            return tracks.FirstOrDefault(h => string.Equals(h.Item.Title, query, StringComparison.OrdinalIgnoreCase))
                ?? hits.FirstOrDefault(h => string.Equals(h.Item.Title, query, StringComparison.OrdinalIgnoreCase))
                ?? tracks.FirstOrDefault(h => words.All(w => Has(h.Item.Title, w) || Has(h.Item.Subtitle, w)))
                ?? tracks.FirstOrDefault() ?? hits.FirstOrDefault();
        }

        /// <summary>
        /// [c] to the UI's Omni: Navi in front takes it at once (its answer comes back: a refusal is the API's), otherwise
        /// Navi is raised with it (it starts when it does not run; Android's showOmni).
        /// </summary>
        async Task ShowOmni(OmniContent c)
        {
            var args = A(("omni", c.ToJson()));
            var reply = host.UiState().Visible ? await host.Ask("omni", args).ConfigureAwait(false) : null;
            if (reply != null) reply.MessageOrThrow();
            else host.Ui("omni", args);
        }
    }
}
