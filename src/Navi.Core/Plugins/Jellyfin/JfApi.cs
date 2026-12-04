using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace Navi.Core.Plugins.Jellyfin
{
    /// <summary>
    /// The request paths of the Jellyfin API (Android's JfApi.kt; checked against the server's own OpenAPI document,
    /// 12.4.0, at <c>/api-docs/openapi.json</c>). Pure string building, so the checks test every parameter. Each list asks
    /// only for the fields a card shows (<c>fields</c>, one image per type, user data); the server scales images
    /// (<see cref="JfItem.Image"/> <c>maxWidth</c>).
    /// </summary>
    internal sealed class JfApi
    {
        readonly string userId;

        public JfApi(string userId) { this.userId = userId; }

        /// <summary>Path plus query; null values are left out, commas stay readable (Jellyfin splits comma lists itself).</summary>
        public sealed class Q
        {
            readonly StringBuilder sb;
            bool first;

            public Q(string path) { sb = new StringBuilder(path); first = path.IndexOf('?') < 0; }

            public Q P(string name, object value)
            {
                if (value == null) return this;
                sb.Append(first ? '?' : '&').Append(name).Append('=').Append(Enc(Text(value)).Replace("%2C", ","));
                first = false;
                return this;
            }

            /// <summary>The image and user data parameters every card list shares.</summary>
            public Q Cards(string fields = "Overview", string images = ImageTypes) =>
                P("fields", fields).P("enableImageTypes", images).P("imageTypeLimit", 1).P("enableUserData", true);

            public override string ToString() => sb.ToString();
        }

        /// <summary>A value as Kotlin's toString() writes it (booleans lowercase, numbers invariant).</summary>
        static string Text(object v) => v is bool b ? (b ? "true" : "false") : Convert.ToString(v, CultureInfo.InvariantCulture);

        /// <summary>
        /// Java's URLEncoder (UTF-8): letters, digits and <c>.-*_</c> stay, a space becomes '+', every other byte %XX
        /// (upper case), so the URLs are the same as Android's.
        /// </summary>
        public static string Enc(string s)
        {
            var sb = new StringBuilder();
            foreach (var b in Encoding.UTF8.GetBytes(s ?? ""))
            {
                char c = (char)b;
                if (c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '-' || c == '*' || c == '_') sb.Append(c);
                else if (c == ' ') sb.Append('+');
                else sb.Append('%').Append(((int)b).ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>Java's URLDecoder: '+' is a space, %XX a UTF-8 byte.</summary>
        public static string Dec(string s) => WebUtility.UrlDecode(s ?? "");

        Q Qu(string path) => new Q(path).P("userId", userId);

        // ---- continue watching, search ----

        public string Resume(int limit) => Qu("/UserItems/Resume").P("limit", limit).P("mediaTypes", "Video").Cards().ToString();

        public string Search(string term, int limit) => Qu("/Items").P("searchTerm", term).P("recursive", true)
            .P("includeItemTypes", "Movie,Series,Episode").P("limit", limit).P("enableTotalRecordCount", false).Cards().ToString();

        // ---- the full library ----

        /// <summary>
        /// One page of [query]; <c>collapseBoxSetItems=false</c> so "Alle Filme" lists movies, never their collections.
        /// Only the fields and picture types the view shows (<see cref="MediaQuery.Facts"/>, <see cref="MediaQuery.Image"/>).
        /// [ids]: only these items (the series being watched: Jellyfin's <c>IsResumable</c> looks at an item's own position,
        /// which a series never has).
        /// </summary>
        public string Items(MediaQuery query, IReadOnlyList<string> ids = null)
        {
            var (sortBy, order) = Sort(query.Sort, query.Kind, query.Reversed);
            var filters = new List<string>();
            if (query.Unplayed) filters.Add("IsUnplayed");
            if (query.Played) filters.Add("IsPlayed");
            if (query.Resumable && ids == null) filters.Add("IsResumable");
            if (query.Favorites) filters.Add("IsFavorite");
            return Qu("/Items").P("ids", ids == null ? null : string.Join(",", ids)).P("includeItemTypes", TypeOf(query.Kind)).P("recursive", true)
                .P("sortBy", sortBy).P("sortOrder", order)
                .P("genreIds", query.Genre).P("years", query.Year > 0 ? (object)query.Year : null).P("filters", filters.Count > 0 ? string.Join(",", filters) : null)
                .P("nameLessThan", query.NameLessThan).P("searchTerm", query.Search)
                // Phase 2's filters (F1, F5); studios and ratings pipe-delimited, languages comma-delimited (the server's own).
                .P("studioIds", query.Studio).P("is4K", query.Uhd ? (object)true : null).P("hasSubtitles", query.Subtitles ? (object)true : null)
                .P("audioLanguages", query.AudioLanguage == null ? null : Languages(query.AudioLanguage)).P("officialRatings", query.AgeRatings == null ? null : string.Join("|", query.AgeRatings))
                .P("isMissing", query.Kind == MediaKind.Episode ? (object)false : null)
                .P("collapseBoxSetItems", false)
                .P("startIndex", query.Start).P("limit", query.Limit).P("enableTotalRecordCount", true)
                .Cards(Fields(query.Facts), Images(query.Image)).ToString();
        }

        /// <summary>
        /// A language and its other ISO 639-2 spelling (files carry the bibliographic "ger", some the terminological "deu";
        /// measured on a real library 2026-11-29: 152 films "ger", 1 "deu").
        /// </summary>
        static string Languages(string code) => LanguageTwins.TryGetValue(code, out var twin) ? code + "," + twin : code;

        /// <summary>ISO 639-2/B → /T where they differ.</summary>
        static readonly Dictionary<string, string> LanguageTwins = new Dictionary<string, string>
        {
            ["ger"] = "deu", ["fre"] = "fra", ["dut"] = "nld", ["chi"] = "zho", ["cze"] = "ces",
            ["gre"] = "ell", ["per"] = "fas", ["rum"] = "ron", ["slo"] = "slk", ["ice"] = "isl",
        };

        /// <summary>The series the person is watching (a next episode each, the last watched first; ids only).</summary>
        public string WatchingSeries(int limit = Watching) => Qu("/Shows/NextUp").P("limit", limit).P("enableResumable", true)
            .P("enableRewatching", false).P("enableImages", false).P("enableUserData", false)
            .P("enableTotalRecordCount", false).ToString();

        /// <summary>
        /// The episodes played last, the latest first, without pictures: a series' own user data has no last played date
        /// (measured on 12.4), its episodes do (<see cref="MediaFact.LastPlayed"/>).
        /// </summary>
        public string PlayedEpisodes(int limit = PlayedEpisodesLimit) => Qu("/Items").P("includeItemTypes", "Episode").P("recursive", true)
            .P("sortBy", "DatePlayed").P("sortOrder", "Descending").P("limit", limit).P("enableImages", false)
            .P("enableUserData", true).P("enableTotalRecordCount", false).ToString();

        /// <summary>
        /// The filters of [kind]'s titles in the library [parentId] (legacy endpoint: the only one with the years of
        /// release). Without a library 12.4 answers empty lists (measured 2026-11-26), so <see cref="JellyfinPlugin.Years"/>
        /// asks per library (<see cref="Views"/>); null only when the person has none of that kind.
        /// </summary>
        public string Filters(MediaKind kind, string parentId = null) => Qu("/Items/Filters").P("includeItemTypes", TypeOf(kind))
            .P("parentId", parentId).ToString();

        /// <summary>The person's libraries (<c>CollectionType</c> "movies", "tvshows" …; <see cref="JfParse.Libraries"/>).</summary>
        public string Views() => Qu("/UserViews").P("includeExternalContent", false).ToString();

        public string Genres(MediaKind kind) => Qu("/Genres").P("includeItemTypes", TypeOf(kind)).P("sortBy", "SortName")
            .P("sortOrder", "Ascending").P("enableImages", false).P("enableTotalRecordCount", false).ToString();

        /// <summary>
        /// The best rated items of [kind] that have a backdrop, with their genres: one request gives every genre its picture
        /// (<see cref="JfParse.Genres"/>) instead of one request per genre.
        /// </summary>
        public string GenreSample(MediaKind kind, int limit = GenreSampleLimit) => Qu("/Items").P("includeItemTypes", TypeOf(kind))
            .P("recursive", true).P("imageTypes", "Backdrop").P("sortBy", "CommunityRating,SortName")
            .P("sortOrder", "Descending,Ascending").P("limit", limit).P("fields", "Genres")
            .P("enableImageTypes", "Backdrop").P("imageTypeLimit", 1).P("enableUserData", false)
            .P("enableTotalRecordCount", false).ToString();

        /// <summary>One item with what a details page shows (<c>/Items/{id}</c> would send every field incl. media streams).</summary>
        public string Item(string id, string fields = DetailFields) => Qu("/Items").P("ids", id).P("recursive", true)
            .P("enableTotalRecordCount", false).Cards(fields).ToString();

        public string Similar(string id, int limit = 12) => Qu("/Items/" + id + "/Similar").P("limit", limit).P("fields", "Overview").ToString();

        /// <summary>
        /// Seasons with one picture of each type for their cards (<see cref="JfParse.Seasons"/>), each with its episodes and the
        /// unwatched ones (<c>RecursiveItemCount</c> and <c>UserData.UnplayedItemCount</c>, counted without missing episodes).
        /// </summary>
        public string Seasons(string seriesId) => Qu("/Shows/" + seriesId + "/Seasons").P("isMissing", false)
            .Cards("RecursiveItemCount", "Primary,Thumb,Backdrop").ToString();

        public string Episodes(string seriesId, string seasonId) => Qu("/Shows/" + seriesId + "/Episodes").P("seasonId", seasonId)
            .P("isMissing", false).Cards().ToString();

        /// <summary>The episode after [episodeId] in the series' order (the list starts at the episode itself).</summary>
        public string NextEpisode(string seriesId, string episodeId) => Qu("/Shows/" + seriesId + "/Episodes").P("startItemId", episodeId)
            .P("isMissing", false).P("limit", 2).Cards().ToString();

        /// <summary>Resume or the next unwatched episode; for a given series Jellyfin also answers the first one.</summary>
        public string NextUp(string seriesId) => Qu("/Shows/NextUp").P("seriesId", seriesId).P("limit", 1).P("enableResumable", true)
            .P("enableTotalRecordCount", false).Cards().ToString();

        public string Favorite(string id) => Qu("/UserFavoriteItems/" + id).ToString();

        /// <summary>POST marks [id] played, DELETE unplayed (a season or series: all its episodes).</summary>
        public string Played(string id) => Qu("/UserPlayedItems/" + id).ToString();

        /// <summary>The person's data of [id] (POST <c>{PlaybackPositionTicks: 0}</c> forgets the resume position).</summary>
        public string UserData(string id) => Qu("/UserItems/" + id + "/UserData").ToString();

        /// <summary>The next episode of every series being watched, the last watched first (the cards' fields and pictures).</summary>
        public string NextUpList(int limit) => Qu("/Shows/NextUp").P("limit", limit).P("enableResumable", true).P("enableRewatching", false)
            .P("enableTotalRecordCount", false).Cards().ToString();

        /// <summary>
        /// The series' next episode that has not aired yet (premiere in the future; the library knows it when its metadata
        /// lists the episode). One item at most, no pictures.
        /// </summary>
        public string Upcoming(string seriesId) => Qu("/Items").P("parentId", seriesId).P("recursive", true).P("includeItemTypes", "Episode")
            .P("isUnaired", true).P("sortBy", "PremiereDate,SortName").P("sortOrder", "Ascending,Ascending").P("limit", 1)
            .P("enableImages", false).P("enableUserData", false).P("enableTotalRecordCount", false).ToString();

        /// <summary>[id]'s own trailers (items of their own, played like any other).</summary>
        public string LocalTrailers(string id) => Qu("/Items/" + id + "/LocalTrailers").ToString();

        // ---- Ansehen phase 2 ----

        /// <summary>The title of [type] ("Movie", "Episode") played to its end last (one, the cards' fields).</summary>
        public string LastFinished(string type) => Qu("/Items").P("includeItemTypes", type).P("recursive", true).P("filters", "IsPlayed")
            .P("sortBy", "DatePlayed").P("sortOrder", "Descending").P("limit", 1).P("enableTotalRecordCount", false)
            .Cards().ToString();

        /// <summary>Titles like [id] as a row's cards (their genres and seasons for the cards' line).</summary>
        public string SimilarCards(string id, int limit) => Qu("/Items/" + id + "/Similar").P("limit", limit)
            .Cards("ChildCount,Genres").ToString();

        /// <summary>A person (biography, birth date and place).</summary>
        public string Person(string id) => Qu("/Items/" + id).ToString();

        /// <summary>The library's movies and series with [personId], the newest first, each with its people (the person's role).</summary>
        public string PersonTitles(string personId, int limit = PersonTitlesLimit) => Qu("/Items").P("personIds", personId).P("recursive", true)
            .P("includeItemTypes", "Movie,Series").P("sortBy", "PremiereDate,SortName").P("sortOrder", "Descending,Ascending")
            .P("limit", limit).P("enableTotalRecordCount", false).Cards("People").ToString();

        /// <summary>The movies of a collection in their order (release; the name breaks ties).</summary>
        public string CollectionItems(string boxSetId) => Qu("/Items").P("parentId", boxSetId).P("sortBy", "PremiereDate,ProductionYear,SortName")
            .P("sortOrder", "Ascending,Ascending,Ascending").P("enableTotalRecordCount", false).Cards("DateCreated,Overview").ToString();

        /// <summary>Every collection (ids and names only).</summary>
        public string BoxSets() => Qu("/Items").P("includeItemTypes", "BoxSet").P("recursive", true).P("limit", BoxSetsLimit).P("enableImages", false)
            .P("enableUserData", false).P("enableTotalRecordCount", false).ToString();

        /// <summary>[id]'s extras (making-of, interviews …), played like any item.</summary>
        public string SpecialFeatures(string id) => Qu("/Items/" + id + "/SpecialFeatures").ToString();

        /// <summary>The studios (networks) of [kind] with their counts.</summary>
        public string Studios(MediaKind kind) => Qu("/Studios").P("includeItemTypes", TypeOf(kind)).P("fields", "ItemCounts")
            .P("enableImages", false).P("enableTotalRecordCount", false).ToString();

        /// <summary>Titles of [kind] with their studios and a backdrop: one request gives the studios their stills.</summary>
        public string StudioSample(MediaKind kind, int limit = StudioSampleLimit) => Qu("/Items").P("includeItemTypes", TypeOf(kind))
            .P("recursive", true).P("imageTypes", "Backdrop").P("sortBy", "DateCreated,SortName").P("sortOrder", "Descending,Ascending")
            .P("limit", limit).P("fields", "Studios").P("enableImageTypes", "Backdrop").P("imageTypeLimit", 1)
            .P("enableUserData", false).P("enableTotalRecordCount", false).ToString();

        // ---- playback ----

        /// <summary>Another app's Quick Connect [code] approved with this account (H2: Seerr's login, Android f542272).</summary>
        public string AuthorizeQuickConnect(string code) => new Q("/QuickConnect/Authorize").P("code", code).P("userId", userId).ToString();

        public string PlaybackInfo(string id) => Qu("/Items/" + id + "/PlaybackInfo").ToString();

        public string Segments(string id) => "/MediaSegments/" + id;

        public const string ImageTypes = "Primary,Backdrop,Thumb,Logo";
        /// <summary>A details page: the text, the genres and whether there are trailers (rating, age, status, dates come anyway).</summary>
        public const string DetailFields = "Overview,Genres,LocalTrailerCount,People,RemoteTrailers,SpecialFeatureCount,ProviderIds";
        public const int GenreSampleLimit = 200;
        /// <summary>A person's titles at most (their page's row).</summary>
        public const int PersonTitlesLimit = 60;
        /// <summary>Collections at most (the movie → collection map asks each one's children).</summary>
        public const int BoxSetsLimit = 200;
        /// <summary>Titles asked for the studios' stills (≈ 0.4 KB each).</summary>
        public const int StudioSampleLimit = 400;
        /// <summary>Series being watched at most (their ids go into one URL: ≈ 3.3 KB).</summary>
        public const int Watching = 100;
        /// <summary>Episodes asked for the series' last played dates (≈ 0.6 KB each without pictures): weeks of watching.</summary>
        public const int PlayedEpisodesLimit = 200;

        /// <summary>Jellyfin's <c>fields</c> for what a view shows; null = none beyond the default DTO.</summary>
        public static string Fields(IEnumerable<MediaFact> facts)
        {
            var names = new List<string>();
            foreach (var f in facts)
            {
                switch (f)
                {
                    case MediaFact.Overview: names.Add("Overview"); break;
                    case MediaFact.Genres: names.Add("Genres"); break;
                    case MediaFact.Added: names.Add("DateCreated"); break;
                    case MediaFact.Seasons: names.Add("ChildCount"); break;
                    // Not a field: the series' episodes tell it (PlayedEpisodes).
                    case MediaFact.LastPlayed: break;
                }
            }
            names.Sort(StringComparer.Ordinal);
            return names.Count > 0 ? string.Join(",", names) : null;
        }

        /// <summary>The picture types for [kind] (null: every type a card may use). <see cref="JfItem.Image"/> falls back to Primary.</summary>
        public static string Images(ImageKind? kind)
        {
            switch (kind)
            {
                case null: return ImageTypes;
                case ImageKind.Poster: return "Primary";
                case ImageKind.Card: return "Primary,Backdrop,Thumb";
                case ImageKind.Backdrop: return "Primary,Backdrop";
                default: return "Logo";
            }
        }

        /// <summary>The libraries' collection types that hold [kind]'s titles.</summary>
        public static IReadOnlyCollection<string> CollectionTypes(MediaKind kind)
        {
            switch (kind)
            {
                case MediaKind.Movie: return new[] { "movies" };
                case MediaKind.Series: case MediaKind.Season: case MediaKind.Episode: return new[] { "tvshows" };
                case MediaKind.Collection: return new[] { "boxsets" };
                default: return new[] { "movies", "tvshows" };
            }
        }

        public static string TypeOf(MediaKind kind)
        {
            switch (kind)
            {
                case MediaKind.Movie: return "Movie";
                case MediaKind.Series: return "Series";
                case MediaKind.Season: return "Season";
                case MediaKind.Episode: return "Episode";
                case MediaKind.Collection: return "BoxSet";
                default: return "Movie,Series";
            }
        }

        /// <summary>
        /// sortBy/sortOrder pairs; the name breaks ties so pages never shuffle between requests. [reversed] turns the order
        /// round (the name as a tie-breaker stays A–Z; sorted by name alone it turns too).
        /// </summary>
        public static (string By, string Order) Sort(MediaSort sort, MediaKind kind, bool reversed = false)
        {
            string by, order;
            switch (sort)
            {
                // A series counts as new when an episode was added (owner 2026-11-29: „Neu hinzugefügt“ shows new episodes of
                // series the library had before), not only when the series came.
                case MediaSort.Added: by = kind == MediaKind.Series ? "DateLastContentAdded,SortName" : "DateCreated,SortName"; order = "Descending,Ascending"; break;
                case MediaSort.Released: by = "PremiereDate,ProductionYear,SortName"; order = "Descending,Descending,Ascending"; break;
                case MediaSort.Rating: by = "CommunityRating,SortName"; order = "Descending,Ascending"; break;
                // A series is "played" when one of its episodes was (SeriesDatePlayed), not the series item itself.
                case MediaSort.Played: by = kind == MediaKind.Series ? "SeriesDatePlayed,SortName" : "DatePlayed,SortName"; order = "Descending,Ascending"; break;
                default: by = "SortName"; order = "Ascending"; break;
            }
            if (!reversed) return (by, order);
            var keys = by.Split(',');
            var dirs = order.Split(',');
            return (by, string.Join(",", dirs.Select((d, i) =>
                keys[i] == "SortName" && keys.Length > 1 ? d : d == "Ascending" ? "Descending" : "Ascending")));
        }
    }
}
