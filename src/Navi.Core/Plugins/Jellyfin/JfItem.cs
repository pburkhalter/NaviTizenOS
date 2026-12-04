using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Jellyfin
{
    /// <summary>A Jellyfin item (BaseItemDto) as far as cards and details pages need it (Android's JfItem.kt).</summary>
    internal sealed class JfItem : MediaItem
    {
        /// <summary>1 tick = 100 ns.</summary>
        public const long TicksPerMs = 10_000L;
        const long TicksPerMinute = 600_000_000L;

        string id, name, type, seriesId, seriesName, seasonId, overview, baseUrl, ageRating;
        string primaryTag, backdropItem, backdropTag, logoItem, logoTag, thumbItem, thumbTag, seriesPrimaryTag;
        int year, seasonNumber, episodeNumber, unplayedCount, childCount, endDateYear, trailerCount, playCount, tmdbId;
        long runTicks, positionTicks, addedAt, lastPlayedAt, premiereAt;
        SeriesStatus status;
        double playedPct;
        float rating;
        bool favorite, played;
        IReadOnlyList<string> genres;
        IReadOnlyList<MediaChapter> chapters;
        IReadOnlyList<Person> people;
        Dictionary<string, object> trickplay;

        JfItem() { }

        public override string Id => id;
        /// <summary>The item's own name (an episode's title; <see cref="Title"/> is its series).</summary>
        public override string Name => name;
        /// <summary>Jellyfin's type name ("Movie", "Series", "Episode" …).</summary>
        public string Type => type;
        public override string SeriesId => seriesId;
        public override string SeriesName => seriesName;
        public string SeasonId => seasonId;
        public override int Year => year;
        public override int SeasonNumber => seasonNumber;
        public override int EpisodeNumber => episodeNumber;
        public long RunTicks => runTicks;
        /// <summary>Saved resume position (UserData), 0 = from the start.</summary>
        public long PositionTicks => positionTicks;
        public override bool Favorite => favorite;
        public override bool Played => played;
        public override string Overview => overview;
        public override float Rating => rating;
        public override int UnplayedCount => unplayedCount;
        public override long AddedAt => addedAt;
        public override IReadOnlyList<string> Genres => genres;
        public override long LastPlayedAt => lastPlayedAt;
        /// <summary>Only when asked for (<c>fields=Chapters</c>, the player's lookup); each with its still when the server made one.</summary>
        public IReadOnlyList<MediaChapter> Chapters => chapters;
        public override string AgeRating => ageRating;
        public override SeriesStatus Status => status;
        /// <summary>Only an ended series has a last year (a running one's <c>EndDate</c> is just its latest episode).</summary>
        public override int EndYear => status == SeriesStatus.Ended ? endDateYear : 0;
        public override long PremiereAt => premiereAt;
        public override int TrailerCount => trailerCount;
        public override int PlayCount => playCount;
        /// <summary><c>ProviderIds.Tmdb</c> (asked with the details: H2's requests, Android f542272).</summary>
        public override int TmdbId => tmdbId;
        /// <summary>Only when asked for (<c>fields=People</c>): who is in it (a person's page reads their role).</summary>
        public IReadOnlyList<Person> People => people;
        /// <summary><c>Trickplay</c> as the server sends it (media source id → width → its tiles), only when asked for (the player's lookup).</summary>
        public Dictionary<string, object> TrickplaySets => trickplay;
        public override long PositionMs => positionTicks / TicksPerMs;

        public override string Title => type == "Episode" ? seriesName ?? name : name;

        public override string Subtitle
        {
            get
            {
                switch (type)
                {
                    case "Episode": return seasonNumber > 0 && episodeNumber > 0 ? T("jellyfin.episode", seasonNumber, episodeNumber, name) : name;
                    case "Movie": case "Series": return year > 0 ? year.ToString(CultureInfo.InvariantCulture) : "";
                    default: return "";
                }
            }
        }

        public override MediaKind Kind
        {
            get
            {
                switch (type)
                {
                    case "Movie": return MediaKind.Movie;
                    case "Series": return MediaKind.Series;
                    case "Season": return MediaKind.Season;
                    case "Episode": return MediaKind.Episode;
                    case "BoxSet": return MediaKind.Collection;
                    default: return MediaKind.Other;
                }
            }
        }

        public override int RuntimeMinutes => (int)(runTicks / TicksPerMinute);

        /// <summary>A series' seasons (<c>ChildCount</c>, asked only for <see cref="MediaFact.Seasons"/>).</summary>
        public override int SeasonCount => type == "Series" ? childCount : 0;

        public override float Progress => (float)(playedPct / 100.0);

        public override int RemainingMinutes => runTicks > 0 && positionTicks > 0 ? (int)((runTicks - positionTicks) / TicksPerMinute) : 0;

        public override string Image(ImageKind kind, int maxWidth)
        {
            switch (kind)
            {
                case ImageKind.Backdrop: return Backdrop(maxWidth);
                case ImageKind.Card:
                    if (type == "Episode" && primaryTag != null) return Img(id, "Primary", primaryTag, maxWidth);
                    if (thumbItem != null) return Img(thumbItem, "Thumb", thumbTag, maxWidth);
                    return Backdrop(maxWidth);
                case ImageKind.Logo: return logoItem != null ? Img(logoItem, "Logo", logoTag, maxWidth, 90) : null;
                default:
                    // An episode's own primary image is a 16:9 still; its poster is the series'.
                    if (type == "Episode" && seriesId != null && seriesPrimaryTag != null) return Img(seriesId, "Primary", seriesPrimaryTag, maxWidth);
                    if (primaryTag != null) return Img(id, "Primary", primaryTag, maxWidth);
                    if (seriesId != null && seriesPrimaryTag != null) return Img(seriesId, "Primary", seriesPrimaryTag, maxWidth);
                    return null;
            }
        }

        string Backdrop(int w) => backdropItem != null ? Img(backdropItem, "Backdrop", backdropTag, w)
            : primaryTag != null ? Img(id, "Primary", primaryTag, w) : null;

        /// <summary>The server scales to [w]; the tag makes the URL change when the picture does (and lets the server cache it).</summary>
        string Img(string item, string kind, string tag, int w, int quality = 85) =>
            $"{baseUrl}/Items/{item}/Images/{kind}?maxWidth={w}&quality={quality}" + (tag != null ? "&tag=" + tag : "");

        public static JfItem From(Dictionary<string, object> o, string baseUrl)
        {
            var tags = o.Obj("ImageTags");
            var backdrops = o.Arr("BackdropImageTags");
            var parentBackdrops = o.Arr("ParentBackdropImageTags");
            var id = o.Str("Id");
            var ud = o.Obj("UserData");
            bool ownBackdrop = backdrops.Count > 0;
            bool parentBackdrop = !ownBackdrop && parentBackdrops.Count > 0;
            var pct = ud.Num("PlayedPercentage");
            var rating = o.Num("CommunityRating");
            return new JfItem
            {
                id = id,
                name = o.Str("Name"),
                type = o.Str("Type"),
                seriesId = o.StrOrNull("SeriesId"),
                seriesName = o.StrOrNull("SeriesName"),
                seasonId = o.StrOrNull("SeasonId"),
                year = o.Int("ProductionYear"),
                seasonNumber = o.Int("ParentIndexNumber"),
                episodeNumber = o.Int("IndexNumber"),
                runTicks = o.Long("RunTimeTicks"),
                positionTicks = ud.Long("PlaybackPositionTicks"),
                playedPct = double.IsNaN(pct) ? 0 : pct,
                favorite = ud.Bool("IsFavorite"),
                played = ud.Bool("Played"),
                overview = o.StrOrNull("Overview"),
                baseUrl = baseUrl,
                primaryTag = tags.StrOrNull("Primary"),
                backdropItem = ownBackdrop ? id : parentBackdrop ? o.StrOrNull("ParentBackdropItemId") : null,
                backdropTag = ownBackdrop ? First(backdrops) : parentBackdrop ? First(parentBackdrops) : null,
                logoItem = tags.Has("Logo") ? id : o.StrOrNull("ParentLogoItemId"),
                logoTag = tags.StrOrNull("Logo") ?? o.StrOrNull("ParentLogoImageTag"),
                thumbItem = tags.Has("Thumb") ? id : o.StrOrNull("ParentThumbItemId"),
                thumbTag = tags.StrOrNull("Thumb") ?? o.StrOrNull("ParentThumbImageTag"),
                seriesPrimaryTag = o.StrOrNull("SeriesPrimaryImageTag"),
                rating = double.IsNaN(rating) ? 0f : (float)rating,
                unplayedCount = ud.Int("UnplayedItemCount"),
                childCount = o.Int("ChildCount"),
                addedAt = o.StrOrNull("DateCreated") is string added ? Instant(added) : 0L,
                genres = o.Arr("Genres").Strings(),
                lastPlayedAt = ud.StrOrNull("LastPlayedDate") is string last ? Instant(last) : 0L,
                chapters = ChaptersOf(o, id, baseUrl),
                ageRating = o.StrOrNull("OfficialRating"),
                status = o.Str("Status") == "Continuing" ? SeriesStatus.Continuing : o.Str("Status") == "Ended" ? SeriesStatus.Ended : SeriesStatus.Unknown,
                endDateYear = Year4(o.StrOrNull("EndDate")),
                premiereAt = o.StrOrNull("PremiereDate") is string premiere ? Instant(premiere) : 0L,
                trailerCount = o.Int("LocalTrailerCount"),
                playCount = ud.Int("PlayCount"),
                tmdbId = TmdbOf(o.Obj("ProviderIds")),
                people = JfParse.People(o, baseUrl),
                trickplay = o.Obj("Trickplay"),
            };
        }

        /// <summary>The TMDB number of <c>ProviderIds</c> ("Tmdb", some servers "tmdb"); 0 when none.</summary>
        static int TmdbOf(Dictionary<string, object> ids)
        {
            var v = ids.StrOrNull("Tmdb") ?? ids.StrOrNull("tmdb");
            return v != null && int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
        }

        /// <summary>The year of an ISO date ("2024-05-02T…"); 0 when it has none.</summary>
        static int Year4(string iso) => iso != null && iso.Length >= 4 && int.TryParse(iso.Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int y) ? y : 0;

        /// <summary>The first entry of a tag list as text; null when it is empty.</summary>
        static string First(List<object> tags) => tags.Count > 0 && tags[0] is string s && s.Length > 0 ? s : null;

        static readonly Regex Iso = new Regex(@"^(\d{4})-(\d\d)-(\d\d)T(\d\d):(\d\d):(\d\d)(?:\.(\d{1,9}))?(Z|[+-]\d\d:\d\d)$", RegexOptions.CultureInvariant);

        /// <summary>An ISO 8601 time of the server ("2026-11-20T14:33:12.1234567Z") in ms (Java's Instant.parse); 0 when it does not parse.</summary>
        public static long Instant(string s)
        {
            var m = Iso.Match(s ?? "");
            if (!m.Success) return 0L;
            try
            {
                int G(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
                var z = m.Groups[8].Value;
                var offset = z == "Z" ? TimeSpan.Zero
                    : TimeSpan.FromMinutes((z[0] == '-' ? -1 : 1) * (int.Parse(z.Substring(1, 2), CultureInfo.InvariantCulture) * 60 + int.Parse(z.Substring(4, 2), CultureInfo.InvariantCulture)));
                var t = new DateTimeOffset(G(1), G(2), G(3), G(4), G(5), G(6), offset);
                var frac = m.Groups[7].Value;
                long ms = frac.Length == 0 ? 0 : int.Parse((frac + "00").Substring(0, 3), CultureInfo.InvariantCulture);
                return t.ToUnixTimeMilliseconds() + ms;
            }
            catch (ArgumentException) { return 0L; }
        }

        /// <summary><c>Chapters</c> (start, name, still): the still by index (<c>/Items/{id}/Images/Chapter/{i}</c>) when it has a tag.</summary>
        static IReadOnlyList<MediaChapter> ChaptersOf(Dictionary<string, object> o, string id, string baseUrl) =>
            o.Arr("Chapters").Objects().Select((c, i) => new MediaChapter(
                c.StrOrNull("Name") ?? T("jellyfin.chapter", i + 1),
                c.Long("StartPositionTicks") / TicksPerMs,
                c.StrOrNull("ImageTag") is string tag ? $"{baseUrl}/Items/{id}/Images/Chapter/{i}?maxWidth={ChapterImageWidth}&quality=80&tag={tag}" : null)).ToList();

        /// <summary>The player's chapter cards are 288 px wide; a little more stays sharp.</summary>
        const int ChapterImageWidth = 400;
    }

    /// <summary>Parsing of Jellyfin's answers into the contracts' models (Android's JfParse); pure, so the checks feed it recorded answers.</summary>
    internal static class JfParse
    {
        /// <summary>A BaseItemDto list: a bare array (<c>/Items/Latest</c>) or a query result <c>{Items, TotalRecordCount}</c>.</summary>
        public static List<JfItem> Items(string text, string baseUrl)
        {
            var v = Json.Parse(text);
            var arr = v as List<object> ?? v.Arr("Items");
            return arr.Objects().Select(o => JfItem.From(o, baseUrl)).ToList();
        }

        /// <summary>The years of release in filters answers (<c>/Items/Filters</c>, one per library), merged, the newest first.</summary>
        public static List<int> Years(params Dictionary<string, object>[] answers) =>
            answers.SelectMany(o => o.Arr("Years").OfType<double>()).Select(d => (int)d).Where(y => y > 0).Distinct().OrderByDescending(y => y).ToList();

        /// <summary>The ids of the libraries in a <c>/UserViews</c> answer whose collection type is one of [types], in their order.</summary>
        public static List<string> Libraries(Dictionary<string, object> o, IReadOnlyCollection<string> types) =>
            o.Arr("Items").Objects().Where(v => types.Contains(v.Str("CollectionType").ToLowerInvariant()))
                .Select(v => v.StrOrNull("Id")).Where(id => id != null).ToList();

        public static MediaPage Page(Dictionary<string, object> o, string baseUrl)
        {
            var list = o.Arr("Items").Objects().Select(i => (MediaItem)JfItem.From(i, baseUrl)).ToList();
            return new MediaPage(list, o.Int("TotalRecordCount", list.Count));
        }

        /// <summary>
        /// Genres with a picture each: the first item of [sample] (best rated first) that has the genre and is not yet another
        /// genre's picture; a genre none of them has keeps no image.
        /// </summary>
        public static List<Genre> Genres(Dictionary<string, object> genres, Dictionary<string, object> sample, string baseUrl, int width)
        {
            var candidates = new List<(string Id, string Tag, HashSet<string> Genres)>();
            foreach (var o in sample.Arr("Items").Objects())
            {
                var tag = o.Arr("BackdropImageTags").FirstOrDefault() as string;
                if (string.IsNullOrEmpty(tag)) continue;
                var ids = new HashSet<string>();
                foreach (var g in o.Arr("GenreItems").Objects())
                {
                    if (g.StrOrNull("Id") is string gid) ids.Add(gid);
                    if (g.StrOrNull("Name") is string gname) ids.Add("name:" + gname);
                }
                foreach (var n in o.Arr("Genres").Strings()) ids.Add("name:" + n);
                candidates.Add((o.Str("Id"), tag, ids));
            }
            var used = new HashSet<string>();
            var outp = new List<Genre>();
            foreach (var g in genres.Arr("Items").Objects())
            {
                var id = g.StrOrNull("Id");
                if (id == null) continue;
                var name = g.Str("Name");
                var has = candidates.Where(c => c.Genres.Contains(id) || c.Genres.Contains("name:" + name)).ToList();
                var pick = has.FirstOrDefault(c => !used.Contains(c.Id));
                if (pick.Id == null) pick = has.FirstOrDefault();
                if (pick.Id != null) used.Add(pick.Id);
                outp.Add(new Genre(id, name, pick.Id == null ? null : $"{baseUrl}/Items/{pick.Id}/Images/Backdrop?maxWidth={width}&quality=85&tag={pick.Tag}"));
            }
            return outp;
        }

        public static MediaDetails Details(Dictionary<string, object> item, IReadOnlyList<MediaItem> similar, IReadOnlyList<Season> seasons, string baseUrl,
            MediaItem upcoming = null, IReadOnlyList<MediaItem> trailers = null, IReadOnlyList<MediaItem> extras = null, CollectionRef collection = null)
        {
            var i = JfItem.From(item, baseUrl);
            return new MediaDetails(i, item.Arr("Genres").Strings(), similar, seasons, upcoming, trailers,
                people: i.People, trailerUrls: TrailerUrls(item), extras: extras, collection: collection);
        }

        /// <summary><c>People</c> (fields=People): cast first as the server orders them; a portrait when the person has one.</summary>
        public static List<Person> People(Dictionary<string, object> o, string baseUrl)
        {
            var outp = new List<Person>();
            foreach (var p in o.Arr("People").Objects())
            {
                var id = p.StrOrNull("Id");
                var name = p.StrOrNull("Name");
                if (id == null || name == null) continue;
                outp.Add(new Person(id, name, p.StrOrNull("Role"), PersonKindOf(p.StrOrNull("Type")),
                    p.StrOrNull("PrimaryImageTag") is string tag ? $"{baseUrl}/Items/{id}/Images/Primary?maxWidth={PersonImageWidth}&quality=85&tag={tag}" : null));
            }
            return outp;
        }

        public static PersonKind PersonKindOf(string type)
        {
            switch (type)
            {
                case "Actor": return PersonKind.Actor;
                case "Director": return PersonKind.Director;
                case "Writer": return PersonKind.Writer;
                case "Producer": return PersonKind.Producer;
                case "GuestStar": return PersonKind.GuestStar;
                default: return PersonKind.Other;
            }
        }

        /// <summary><c>RemoteTrailers</c>: web trailers (https only: a player app opens them).</summary>
        public static List<string> TrailerUrls(Dictionary<string, object> o) =>
            o.Arr("RemoteTrailers").Objects().Select(t => t.StrOrNull("Url")).Where(u => u != null && u.StartsWith("https://", StringComparison.Ordinal))
                .Distinct().ToList();

        /// <summary>
        /// A person's page: the person item ([o]: biography, <c>PremiereDate</c> = born, <c>ProductionLocations</c> = where) and
        /// the titles with them; [personRole] the role on the title the page was opened from.
        /// </summary>
        public static PersonDetails Person(Dictionary<string, object> o, IReadOnlyList<JfItem> titles, string baseUrl, Person personRole)
        {
            var id = o.Str("Id");
            var image = o.Obj("ImageTags").StrOrNull("Primary") is string tag ? $"{baseUrl}/Items/{id}/Images/Primary?maxWidth={PersonPageWidth}&quality=85&tag={tag}" : null;
            var person = new Person(id, o.Str("Name"), personRole?.Role, personRole?.Kind ?? PersonKind.Other, image ?? personRole?.Image);
            var roles = new Dictionary<string, string>();
            foreach (var t in titles)
            {
                var role = t.People?.FirstOrDefault(p => p.Id == id)?.Role;
                if (!string.IsNullOrWhiteSpace(role)) roles[t.Id] = role;
            }
            return new PersonDetails(person, o.StrOrNull("Overview"), o.StrOrNull("PremiereDate") is string born ? JfItem.Instant(born) : 0L,
                o.Arr("ProductionLocations").Strings().FirstOrDefault(), titles.Cast<MediaItem>().ToList(), roles);
        }

        /// <summary>
        /// Studios with their counts ([kind]'s: <c>MovieCount</c> or <c>SeriesCount</c>, else <c>ChildCount</c>) and up to three
        /// stills each from [sample] (titles with their studios and a backdrop, the newest first); those without titles are
        /// left out, the most titles first.
        /// </summary>
        public static List<Studio> Studios(Dictionary<string, object> o, Dictionary<string, object> sample, MediaKind kind, string baseUrl, int width)
        {
            var stills = new Dictionary<string, List<string>>();
            foreach (var t in sample.Arr("Items").Objects())
            {
                var tag = First(t.Arr("BackdropImageTags"));
                if (tag == null) continue;
                var url = $"{baseUrl}/Items/{t.Str("Id")}/Images/Backdrop?maxWidth={width}&quality=80&tag={tag}";
                foreach (var st in t.Arr("Studios").Objects())
                {
                    var sid = st.StrOrNull("Id");
                    if (sid == null) continue;
                    if (!stills.TryGetValue(sid, out var l)) stills[sid] = l = new List<string>();
                    if (l.Count < 3) l.Add(url);
                }
            }
            var countKey = kind == MediaKind.Series ? "SeriesCount" : "MovieCount";
            var outp = new List<Studio>();
            foreach (var st in o.Arr("Items").Objects())
            {
                var id = st.StrOrNull("Id");
                if (id == null) continue;
                int n = st.Int(countKey, st.Int("ChildCount"));
                if (n > 0) outp.Add(new Studio(id, st.Str("Name"), n, stills.TryGetValue(id, out var l) ? l : null));
            }
            return outp.OrderByDescending(x => x.Count).ThenBy(x => x.Name.ToLowerInvariant(), StringComparer.Ordinal).ToList();
        }

        /// <summary>The ratings in filters answers (<c>OfficialRatings</c>, one per library), merged.</summary>
        public static List<string> Ratings(params Dictionary<string, object>[] answers) =>
            answers.SelectMany(a => a.Arr("OfficialRatings").Strings()).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().ToList();

        /// <summary>A portrait in a cast row is 160 px; a person's page 350.</summary>
        const int PersonImageWidth = 320;
        const int PersonPageWidth = 700;

        /// <summary>
        /// The seasons with their counts and a card picture each (<see cref="SeasonImageWidth"/>): the season's own thumb or
        /// backdrop (landscape), else its poster (seasons differ by it), else the series' backdrop.
        /// </summary>
        public static List<Season> Seasons(Dictionary<string, object> o, string seriesId, string baseUrl) =>
            o.Arr("Items").Objects().Select(s =>
            {
                int n = s.Int("IndexNumber");
                var id = s.Str("Id");
                var tags = s.Obj("ImageTags");
                string Img(string item, string kind, string tag) =>
                    $"{baseUrl}/Items/{item}/Images/{kind}?maxWidth={SeasonImageWidth}&quality=85" + (tag != null ? "&tag=" + tag : "");
                var own = First(s.Arr("BackdropImageTags"));
                var parent = First(s.Arr("ParentBackdropImageTags"));
                string image = tags.StrOrNull("Thumb") is string thumb ? Img(id, "Thumb", thumb)
                    : own != null ? Img(id, "Backdrop", own)
                    : tags.StrOrNull("Primary") is string primary ? Img(id, "Primary", primary)
                    : parent != null && s.StrOrNull("ParentBackdropItemId") is string pid ? Img(pid, "Backdrop", parent)
                    : null;
                return new Season(
                    id,
                    s.StrOrNull("SeriesId") ?? seriesId,
                    n,
                    s.StrOrNull("Name") ?? T("jellyfin.season", n),
                    // RecursiveItemCount leaves missing episodes out; ChildCount is the fallback.
                    s.Int("RecursiveItemCount", s.Int("ChildCount")),
                    s.Obj("UserData").Int("UnplayedItemCount"),
                    image);
            }).ToList();

        /// <summary>A season card is a fifth of the 1696 px content row; twice that stays sharp.</summary>
        const int SeasonImageWidth = 640;

        /// <summary>The first entry of a tag list as text; null when it is empty.</summary>
        static string First(List<object> tags) => tags.Count > 0 && tags[0] is string s && s.Length > 0 ? s : null;

        /// <summary>Intro, outro, recap, preview, commercial (lowercase Jellyfin types); "Unknown" is left out.</summary>
        public static List<MediaSegment> Segments(Dictionary<string, object> o)
        {
            var outp = new List<MediaSegment>();
            foreach (var s in o.Arr("Items").Objects())
            {
                var type = s.Str("Type").ToLowerInvariant();
                if (type.Length == 0 || type == "unknown") continue;
                long start = s.Long("StartTicks") / JfItem.TicksPerMs, end = s.Long("EndTicks") / JfItem.TicksPerMs;
                if (end > start) outp.Add(new MediaSegment(type, start, end));
            }
            return outp.OrderBy(s => s.StartMs).ToList();
        }
    }
}
