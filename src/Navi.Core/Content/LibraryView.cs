using System;
using System.Collections.Generic;
using Navi.Core.Theming;

namespace Navi.Core.Content
{
    /// <summary>Breitbild (16:10 cards), Poster (2:3 with two lines under them), Liste (one row each), Kompakt (posters only).</summary>
    public enum LibraryLook { Wide, Poster, List, Compact }

    /// <summary>An overview's size: cells a row (Liste: the row height).</summary>
    public enum LibrarySize { Large, Medium, Small }

    /// <summary>
    /// How one library's overview grids look (Android's ui/pages/LibraryView.kt; Alle, a genre's titles, Liste;
    /// docs/design.md of NaviAndroidTV → Overview views): the view (<see cref="Look"/>), its <see cref="Size"/>, the sort
    /// and the filters. Kept per library (config `watch.views.&lt;key&gt;`, key "movies" or "series"), so Filme and Serien
    /// each keep theirs. Pure (CoreCheck runs it): its JSON, its query, the geometry of each view.
    ///
    /// C#: the enums are <see cref="LibraryLook"/> and <see cref="LibrarySize"/> beside the class (a nested type may not
    /// share its name with the property); Kotlin's copy is <see cref="With"/>, the companion's shape() is
    /// <see cref="ShapeOf"/> (the nested class is <see cref="Shape"/>).
    /// </summary>
    public sealed class LibraryView : IEquatable<LibraryView>
    {
        /// <summary>The filters' ids in the JSON (Android's UNPLAYED, FAVORITES, RESUMABLE; the properties keep the field names).</summary>
        public const string FilterUnplayed = "unplayed";
        public const string FilterFavorites = "favorites";
        public const string FilterResumable = "resumable";
        public const string FilterUhd = "uhd";
        public const string FilterSubtitles = "subtitles";
        /// <summary>The sound languages the filter offers (ISO 639-2/B, as libraries name them), in this order.</summary>
        public static readonly string[] Audio = { "ger", "eng", "fre", "ita", "spa", "jpn" };
        /// <summary>A title this new is „Neu“ (design 02–04: a badge, a dot).</summary>
        public const long NewMs = 14 * 24 * 3600_000L;
        /// <summary>Under a poster: its title (baseline 36 below) and its line (66), with the descent.</summary>
        public const float Caption = 76f;
        /// <summary>The A–Z bar's width (design 04) and the gap between it and the grid.</summary>
        public const float BarW = 56f;
        public const float BarGap = 24f;
        /// <summary>A list row's height per size.</summary>
        static readonly float[] ListRows = { 84f, 68f, 56f };

        public LibraryLook Look { get; }
        public LibrarySize Size { get; }
        public MediaSort Sort { get; }
        public bool Reversed { get; }
        public bool Unplayed { get; }
        public bool Favorites { get; }
        public bool Resumable { get; }
        /// <summary>A genre as a filter (its id and the name the chip shows); a genre's own page has its genre instead.</summary>
        public string GenreId { get; }
        public string GenreName { get; }
        /// <summary>Released in this year; 0 = any.</summary>
        public int Year { get; }
        /// <summary>F1 (owner 2026-11-29): 4K only, only with subtitles.</summary>
        public bool Uhd { get; }
        public bool Subtitles { get; }
        /// <summary>A sound track in this language (ISO 639-2/B as libraries name it: "ger"); null = any.</summary>
        public string AudioLanguage { get; }
        /// <summary>Only titles rated for this age or younger („bis 12“); -1 = any.</summary>
        public int AgeMax { get; }
        /// <summary>A studio (series: a network) as a filter, its id and the name the row shows.</summary>
        public string StudioId { get; }
        public string StudioName { get; }
        /// <summary>
        /// Fokus's „Titeldetails oben“ (Android's LibraryView.selectionInfo, default on): the focused title's name and line
        /// above the titles of Fokus's overview. Klar's overview does not read it.
        /// </summary>
        public bool SelectionInfo { get; }
        /// <summary>
        /// Fokus's genre row (owner 2026-12-05, Android 5745d5d: „Genres · Als Leiste“, JSON <c>"genres":"row"</c>): the
        /// genres as a row of tabs under the header, choosing <see cref="GenreId"/> there; false: the panel's „Genre“ row
        /// chooses it (the default). Kept by <see cref="Unfiltered"/> (a layout, no filter). Klar does not read it.
        /// </summary>
        public bool GenreRow { get; }
        /// <summary>
        /// Where Fokus's A–Z bar stands while sorted by name (owner 2026-12-05, Android bd6c6ca: „über das Einstellungsmenü
        /// ein- und ausschaltbar“; JSON <c>"letters":"off"</c>, absent = right), <see cref="BarSide.Right"/> the default;
        /// <see cref="BarSide.Off"/> the grid takes the whole width. Kept by <see cref="Unfiltered"/> (a layout, no filter).
        /// </summary>
        public BarSide Letters { get; }

        /// <summary>
        /// The A–Z bar's place beside the grid (Android's LibraryView.BarSide). A bar at the left is one more entry with
        /// <see cref="AtLeft"/> (<see cref="Fit"/> places it already); the owner chose the right (2026-12-05), so the panel
        /// offers only An | Aus.
        /// </summary>
        public sealed class BarSide
        {
            public string Id { get; }
            public bool Shown { get; }
            public bool AtLeft { get; }
            BarSide(string id, bool shown = true, bool atLeft = false) { Id = id; Shown = shown; AtLeft = atLeft; }
            public static readonly BarSide Right = new BarSide("right");
            public static readonly BarSide Off = new BarSide("off", shown: false);
            /// <summary>Every side, in the panel's order.</summary>
            public static readonly BarSide[] All = { Right, Off };
            public static BarSide Of(string id) => Array.Find(All, b => b.Id == id) ?? Right;
            public override string ToString() => Id;
        }

        /// <summary>Where an overview's grid and its A–Z bar go (<see cref="Fit"/>): the grid's left edge and width, a cell's width, the gap, the bar's left edge.</summary>
        public struct GridFit
        {
            public float X, Width, CellW, GapX, BarX;
        }

        /// <summary>
        /// The grid of a Fokus overview and its A–Z bar across the content ([contentX], [contentW]; Android's
        /// LibraryView.fit, bd6c6ca/df9d205): the cells keep the size they have beside the bar ([columns] of them in
        /// [contentW] less the bar's room, [gap] apart; a list row the width), whichever side the bar is on or whether it
        /// shows, and the room the grid has is shared out between the columns, so the last one ends on the content's edge —
        /// beside the bar on its gap, without it on the right edge (owner 2026-12-05: „das Spacing muss dann dynamisch
        /// wechseln“). A side <see cref="BarSide.AtLeft"/> puts the bar at [contentX] and the grid after it. Pure (CoreCheck).
        /// </summary>
        public static GridFit Fit(BarSide side, int columns, float contentX, float contentW, float gap, float scale, bool list)
        {
            float room = (BarW + BarGap) * scale;
            float beside = contentW - room;
            float width = side.Shown ? beside : contentW;
            float cellW = list ? width : CoverSize.CellWidth(beside, gap, columns);
            float gapX = list || columns < 2 ? 0f : (width - columns * cellW) / (columns - 1);
            float x = contentX + (side.Shown && side.AtLeft ? room : 0f);
            float barX = side.AtLeft ? contentX : contentX + contentW - BarW * scale;
            return new GridFit { X = x, Width = width, CellW = cellW, GapX = gapX, BarX = barX };
        }

        public LibraryView(LibraryLook look = LibraryLook.Poster, LibrarySize size = LibrarySize.Medium, MediaSort sort = MediaSort.Name,
            bool reversed = false, bool unplayed = false, bool favorites = false, bool resumable = false, string genreId = null,
            string genreName = "", int year = 0, bool uhd = false, bool subtitles = false, string audio = null, int ageMax = -1,
            string studioId = null, string studioName = "", bool selectionInfo = true, bool genreRow = false, BarSide letters = null)
        {
            SelectionInfo = selectionInfo;
            GenreRow = genreRow;
            Letters = letters ?? BarSide.Right;
            Look = look;
            Size = size;
            Sort = sort;
            Reversed = reversed;
            Unplayed = unplayed;
            Favorites = favorites;
            Resumable = resumable;
            GenreId = genreId;
            GenreName = genreName ?? "";
            Year = year;
            Uhd = uhd;
            Subtitles = subtitles;
            AudioLanguage = audio;
            AgeMax = ageMax;
            StudioId = studioId;
            StudioName = studioName ?? "";
        }

        /// <summary>Marks the genre arguments of <see cref="With"/> as "keep" (null sets the genre to none).</summary>
        public const string Keep = "\u0000keep";

        /// <summary>A copy with the given fields changed (Kotlin's copy).</summary>
        public LibraryView With(LibraryLook? look = null, LibrarySize? size = null, MediaSort? sort = null, bool? reversed = null,
            bool? unplayed = null, bool? favorites = null, bool? resumable = null, string genreId = Keep, string genreName = Keep, int? year = null,
            bool? uhd = null, bool? subtitles = null, string audio = Keep, int? ageMax = null, string studioId = Keep, string studioName = Keep,
            bool? selectionInfo = null, bool? genreRow = null, BarSide letters = null) =>
            new LibraryView(look ?? Look, size ?? Size, sort ?? Sort, reversed ?? Reversed, unplayed ?? Unplayed, favorites ?? Favorites,
                resumable ?? Resumable, genreId == Keep ? GenreId : genreId, genreName == Keep ? GenreName : genreName, year ?? Year,
                uhd ?? Uhd, subtitles ?? Subtitles, audio == Keep ? AudioLanguage : audio, ageMax ?? AgeMax,
                studioId == Keep ? StudioId : studioId, studioName == Keep ? StudioName : studioName, selectionInfo ?? SelectionInfo,
                genreRow ?? GenreRow, letters ?? Letters);

        /// <summary>
        /// The filters that are on, as the toolbar counts them: on a genre's page ([genrePage]) its genre is no filter, on
        /// Liste ([listPage]) the favourites are none.
        /// </summary>
        public int FilterCount(bool genrePage, bool listPage)
        {
            int n = 0;
            if (Unplayed) n++;
            if (Favorites && !listPage) n++;
            if (Resumable) n++;
            if (GenreId != null && !genrePage) n++;
            if (Year > 0) n++;
            if (Uhd) n++;
            if (Subtitles) n++;
            if (AudioLanguage != null) n++;
            if (AgeMax >= 0) n++;
            if (StudioId != null) n++;
            return n;
        }

        /// <summary>Without any filter (the empty result's „Filter zurücksetzen“, the panel's „Zurücksetzen“).</summary>
        public LibraryView Unfiltered() => With(unplayed: false, favorites: false, resumable: false, genreId: null, genreName: "", year: 0,
            uhd: false, subtitles: false, audio: null, ageMax: -1, studioId: null, studioName: "");

        /// <summary>
        /// The query for [kind]'s titles in this look, from [start]: [genre] the page's own genre (else the filter's),
        /// [list] Liste (the favourites); [ratings] the library's age ratings (for <see cref="AgeMax"/>: those up to it).
        /// </summary>
        public MediaQuery Query(MediaKind kind, int start, int limit, string genre = null, bool list = false, IReadOnlyList<string> ratings = null) =>
            new MediaQuery(kind, Sort, genre ?? GenreId, Favorites || list, start, limit, Reversed, Unplayed, Resumable, Year,
                facts: Facts(Look, kind), image: Image(Look), studio: StudioId, uhd: Uhd, subtitles: Subtitles, audioLanguage: AudioLanguage,
                ageRatings: AgeMax < 0 ? null : UpTo(ratings ?? new string[0], AgeMax));

        public Dictionary<string, object> ToJson()
        {
            var filters = new List<object>();
            if (Unplayed) filters.Add(FilterUnplayed);
            if (Favorites) filters.Add(FilterFavorites);
            if (Resumable) filters.Add(FilterResumable);
            if (Uhd) filters.Add(FilterUhd);
            if (Subtitles) filters.Add(FilterSubtitles);
            var o = new Dictionary<string, object>
            {
                ["view"] = Id(Look),
                ["size"] = Id(Size),
                ["sort"] = Sort.ToString().ToLowerInvariant(),
                ["reverse"] = Reversed,
                ["filters"] = filters,
            };
            if (GenreId != null) o["genre"] = new Dictionary<string, object> { ["id"] = GenreId, ["name"] = GenreName };
            if (Year > 0) o["year"] = (double)Year;
            if (AudioLanguage != null) o["audio"] = AudioLanguage;
            if (AgeMax >= 0) o["age"] = (double)AgeMax;
            if (StudioId != null) o["studio"] = new Dictionary<string, object> { ["id"] = StudioId, ["name"] = StudioName };
            if (!SelectionInfo) o["selectionInfo"] = false;
            if (GenreRow) o["genres"] = "row";
            if (Letters != BarSide.Right) o["letters"] = Letters.Id;
            return o;
        }

        /// <summary>The defaults (Poster, Mittel, Name A–Z, no filter) with what [o] sets; unknown values keep the default.</summary>
        public static LibraryView From(Dictionary<string, object> o)
        {
            if (o == null) return new LibraryView();
            var on = new HashSet<string>();
            foreach (var f in o.Arr("filters")) on.Add(f as string ?? (f == null ? "" : Json.Write(f)));
            var g = o.Obj("genre");
            var genreId = g.Str("id");
            var st = o.Obj("studio");
            var studioId = st.Str("id");
            var audio = o.Str("audio");
            int age = o.Int("age", -1);
            return new LibraryView(
                look: LookOf(o.Str("view")) ?? LibraryLook.Poster,
                size: SizeOf(o.Str("size")) ?? LibrarySize.Medium,
                sort: SortOf(o.Str("sort")) ?? MediaSort.Name,
                reversed: o.Bool("reverse", false),
                unplayed: on.Contains(FilterUnplayed),
                favorites: on.Contains(FilterFavorites),
                resumable: on.Contains(FilterResumable),
                genreId: genreId.Length == 0 ? null : genreId,
                genreName: g.Str("name"),
                year: Math.Max(0, o.Int("year", 0)),
                uhd: on.Contains(FilterUhd),
                subtitles: on.Contains(FilterSubtitles),
                audio: Array.IndexOf(Audio, audio) >= 0 ? audio : null,
                ageMax: age >= 0 && age <= 21 ? age : -1,
                studioId: studioId.Length == 0 ? null : studioId,
                studioName: st.Str("name"),
                selectionInfo: o.Bool("selectionInfo", true),
                genreRow: o.Str("genres") == "row",
                letters: BarSide.Of(o.Str("letters")));
        }

        // ---- age ratings (F1's „bis 12“) ----------------------------------------------------------------------------

        /// <summary>An age as the rating boards write it: "CH-12", "FSK-16", "FSK 16", "DE-12", "12", "18+", "ab 12".</summary>
        public static readonly System.Text.RegularExpressions.Regex AgeRating = new System.Text.RegularExpressions.Regex(
            @"^(?:(?:fsk|fsf|ch|de|at|ab)[-\s/]?)?(\d{1,2})\+?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>US ratings at the age they suit, on the safe side (PG at 12: a limit „bis 12“ keeps PG-13 out).</summary>
        static readonly Dictionary<string, int> Us = new Dictionary<string, int>
        {
            ["G"] = 0, ["TV-Y"] = 0, ["TV-G"] = 0, ["TV-Y7"] = 7, ["PG"] = 12, ["TV-PG"] = 12, ["PG-13"] = 13,
            ["TV-14"] = 14, ["R"] = 17, ["TV-MA"] = 17, ["NC-17"] = 18,
        };

        /// <summary>The age a rating stands for („FSK 12“, „CH-12“, „12+“: 12; US ratings by the age they suit), null: unknown.</summary>
        public static int? AgeOf(string rating)
        {
            var r = (rating ?? "").Trim();
            var m = AgeRating.Match(r);
            if (m.Success) return int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            return Us.TryGetValue(r.ToUpperInvariant(), out var a) ? a : (int?)null;
        }

        /// <summary>The ages [ratings] stand for, youngest first (the filter's „bis 6“, „bis 12“ …).</summary>
        public static List<int> Ages(IEnumerable<string> ratings)
        {
            var outp = new List<int>();
            foreach (var r in ratings) { var a = AgeOf(r); if (a.HasValue && !outp.Contains(a.Value)) outp.Add(a.Value); }
            outp.Sort();
            return outp;
        }

        /// <summary>Of [ratings], those for [max] or younger; an unknown rating never passes a limit.</summary>
        public static List<string> UpTo(IEnumerable<string> ratings, int max)
        {
            var outp = new List<string>();
            foreach (var r in ratings) { var a = AgeOf(r); if (a.HasValue && a.Value <= max) outp.Add(r); }
            return outp;
        }

        // ---- the ids of the JSON and the API ----------------------------------------------------------------------------

        static readonly string[] LookIds = { "wide", "poster", "list", "compact" };
        static readonly string[] SizeIds = { "large", "medium", "small" };

        /// <summary>A look's id in the JSON and the API's navigate ("wide", "poster", "list", "compact").</summary>
        public static string Id(LibraryLook l) => LookIds[(int)l];

        public static string Id(LibrarySize s) => SizeIds[(int)s];

        /// <summary>The look of an id, or null.</summary>
        public static LibraryLook? LookOf(string id)
        {
            int i = Array.IndexOf(LookIds, id);
            return i < 0 ? (LibraryLook?)null : (LibraryLook)i;
        }

        public static LibrarySize? SizeOf(string id)
        {
            int i = Array.IndexOf(SizeIds, id);
            return i < 0 ? (LibrarySize?)null : (LibrarySize)i;
        }

        static MediaSort? SortOf(string name)
        {
            foreach (MediaSort s in Enum.GetValues(typeof(MediaSort)))
                if (string.Equals(s.ToString(), name, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        /// <summary>Every look, in the toolbar's order; every size, Gross first.</summary>
        public static readonly LibraryLook[] Looks = { LibraryLook.Wide, LibraryLook.Poster, LibraryLook.List, LibraryLook.Compact };
        public static readonly LibrarySize[] Sizes = { LibrarySize.Large, LibrarySize.Medium, LibrarySize.Small };

        // ---- what a view asks and how it is laid out ------------------------------------------------------------------

        /// <summary>What [look] shows beyond the title (the request asks only for that).</summary>
        public static ISet<MediaFact> Facts(LibraryLook look, MediaKind kind)
        {
            var s = new HashSet<MediaFact>();
            if (look == LibraryLook.Wide) return s;
            if (kind == MediaKind.Series) s.Add(MediaFact.Seasons);
            s.Add(MediaFact.Added);
            if (look == LibraryLook.List || look == LibraryLook.Compact) s.Add(MediaFact.Genres);
            return s;
        }

        /// <summary>The picture [look] shows: the poster (2:3), else the landscape card picture (thumb, backdrop).</summary>
        public static ImageKind Image(LibraryLook look) => look == LibraryLook.Poster || look == LibraryLook.Compact ? ImageKind.Poster : ImageKind.Card;

        /// <summary>Cells a row per size: Breitbild 4/5/6, Poster 6/7/8, Kompakt 8/10/12; Liste one (its size is the row height).</summary>
        public static int Columns(LibraryLook look, LibrarySize size)
        {
            switch (look)
            {
                case LibraryLook.Wide: return 4 + (int)size;
                case LibraryLook.Poster: return 6 + (int)size;
                case LibraryLook.List: return 1;
                default: return 8 + 2 * (int)size;
            }
        }

        /// <summary>One view's grid in screen px (see <see cref="ShapeOf"/>).</summary>
        public sealed class Shape
        {
            public int Columns { get; }
            public float CellW { get; }
            /// <summary>A cell's height: a poster's picture and its two lines.</summary>
            public float CellH { get; }
            /// <summary>A cell's picture height (a poster 2:3; else the cell).</summary>
            public float PictureH { get; }
            public float GapX { get; }
            public float Pitch { get; }
            /// <summary>The first row's top.</summary>
            public float Top { get; }
            /// <summary>The grid's width from the margin.</summary>
            public float Width { get; }
            /// <summary><see cref="PageMetrics.ContentBottom"/> in screen px.</summary>
            readonly float bottom;

            public Shape(int columns, float cellW, float cellH, float pictureH, float gapX, float pitch, float top, float width, float bottom)
            {
                Columns = columns; CellW = cellW; CellH = cellH; PictureH = pictureH; GapX = gapX; Pitch = pitch; Top = top; Width = width;
                this.bottom = bottom;
            }

            /// <summary>Rows that fit whole above the content's bottom line (the panel's „9 Zeilen auf einmal“).</summary>
            public int WholeRows => Math.Max(1, (int)((bottom - Top - CellH) / Pitch) + 1);
        }

        /// <summary>
        /// The grid of [look] at [size] (design renderings 01–04, design px × [scale]): across [contentW] (the margins'
        /// width), [gap] apart (Kompakt 20); [bar] the A–Z bar takes the right 56 + 24 px (Kompakt sorted by name).
        /// Breitbild: render.py's grid (320 × 200 at five, rows 70 apart, from y 350); Poster: 2:3 from y 270, the two
        /// lines under each (36 and 66 below), rows 96 apart; Liste: rows 84/68/56 high, 10 apart, from y 266; Kompakt:
        /// 2:3 from y 328, 20 apart both ways.
        /// </summary>
        public static Shape ShapeOf(LibraryLook look, LibrarySize size, float contentW, float gap, float scale, bool bar = false)
        {
            float Px(float v) => v * scale;
            float bottom = Px(PageMetrics.ContentBottom);
            int c = Columns(look, size);
            switch (look)
            {
                case LibraryLook.Wide:
                {
                    float w = CoverSize.CellWidth(contentW, gap, c), h = CoverSize.CellHeight(contentW, gap, c, Px(200f));
                    return new Shape(c, w, h, h, gap, h + Px(70f), Px(350f), contentW, bottom);
                }
                case LibraryLook.Poster:
                {
                    float w = CoverSize.CellWidth(contentW, gap, c), h = w * 1.5f;
                    return new Shape(c, w, h + Px(Caption), h, gap, h + Px(96f), Px(270f), contentW, bottom);
                }
                case LibraryLook.List:
                {
                    float h = Px(ListRows[(int)size]);
                    return new Shape(1, contentW, h, h, 0f, h + Px(10f), Px(266f), contentW, bottom);
                }
                default:
                {
                    float width = bar ? contentW - Px(BarW + 24f) : contentW, g = Px(20f);
                    float w = CoverSize.CellWidth(width, g, c), h = w * 1.5f;
                    return new Shape(c, w, h, h, g, h + g, Px(328f), width, bottom);
                }
            }
        }

        /// <summary>A title added within <see cref="NewMs"/> of [now] and not started.</summary>
        public static bool IsNew(MediaItem item, long now)
        {
            long age = now - item.AddedAt;
            return item.AddedAt > 0 && age >= 0 && age <= NewMs && item.Progress < 0.01f && !item.Played;
        }

        /// <summary>Watched part way: a movie between 1 and 95 %, a series with some episodes watched and some left.</summary>
        public static bool Started(MediaItem item) =>
            item.Kind == MediaKind.Series ? item.Progress >= 0.01f && item.UnplayedCount > 0 && !item.Played
                : item.Progress >= 0.01f && item.Progress <= 0.95f;

        public bool Equals(LibraryView o) =>
            o != null && Look == o.Look && Size == o.Size && Sort == o.Sort && Reversed == o.Reversed && Unplayed == o.Unplayed &&
            Favorites == o.Favorites && Resumable == o.Resumable && GenreId == o.GenreId && GenreName == o.GenreName && Year == o.Year &&
            Uhd == o.Uhd && Subtitles == o.Subtitles && AudioLanguage == o.AudioLanguage && AgeMax == o.AgeMax && StudioId == o.StudioId &&
            StudioName == o.StudioName && SelectionInfo == o.SelectionInfo && GenreRow == o.GenreRow && Letters == o.Letters;

        public override bool Equals(object obj) => Equals(obj as LibraryView);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (int)Look;
                h = h * 31 + (int)Size;
                h = h * 31 + (int)Sort;
                h = h * 31 + (Reversed ? 1 : 0) + (Unplayed ? 2 : 0) + (Favorites ? 4 : 0) + (Resumable ? 8 : 0);
                h = h * 31 + (GenreId ?? "").GetHashCode();
                h = h * 31 + (Uhd ? 1 : 0) + (Subtitles ? 2 : 0);
                h = h * 31 + (AudioLanguage ?? "").GetHashCode();
                h = h * 31 + AgeMax;
                h = h * 31 + (StudioId ?? "").GetHashCode();
                return h * 31 + Year;
            }
        }

        public override string ToString() => Json.Write(ToJson());
    }

    /// <summary>
    /// The A–Z bar's letters and the jump (design 04; Android's Letters in LibraryView.kt): the index of a letter's first
    /// title in a paged list comes from one count (the library's titles whose sort name is below a bound: Jellyfin's
    /// `NameLessThan`). Pure (CoreCheck runs it).
    /// </summary>
    public static class Letters
    {
        /// <summary>'#' (digits and signs) and A–Z, top to bottom.</summary>
        public static readonly char[] All = "#ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray();

        static readonly string[] Articles = { "the ", "an ", "a " };

        /// <summary>
        /// The letter [title] files under: its first letter (English articles skipped, as the server's sort names do;
        /// accented letters under their base letter), '#' for anything else. No allocation (it runs per key).
        /// </summary>
        public static char Of(string title)
        {
            title = title ?? "";
            int i = 0;
            while (i < title.Length && title[i] == ' ') i++;
            foreach (var a in Articles)
                if (string.Compare(title, i, a, 0, a.Length, StringComparison.OrdinalIgnoreCase) == 0 && title.Length > i + a.Length) { i += a.Length; break; }
            if (i >= title.Length) return '#';
            var c = char.ToUpperInvariant(title[i]);
            if (c >= 'A' && c <= 'Z') return c;
            switch (c)
            {
                case 'À': case 'Á': case 'Â': case 'Ã': case 'Ä': case 'Å': case 'Æ': return 'A';
                case 'Ç': return 'C';
                case 'È': case 'É': case 'Ê': case 'Ë': return 'E';
                case 'Ì': case 'Í': case 'Î': case 'Ï': return 'I';
                case 'Ñ': return 'N';
                case 'Ò': case 'Ó': case 'Ô': case 'Õ': case 'Ö': case 'Ø': return 'O';
                case 'Ù': case 'Ú': case 'Û': case 'Ü': return 'U';
                case 'Ý': return 'Y';
                default: return '#';
            }
        }

        /// <summary>The position of [c] in <see cref="All"/>.</summary>
        public static int Position(char c) => Math.Max(0, Array.IndexOf(All, c));

        /// <summary>
        /// The bound to count below for [letter]'s first title (lowercase, like the server's sort names), or null when it is
        /// the first title (A–Z: '#'). A–Z ([reversed] false): the titles before it are those below the letter; Z–A: the
        /// titles from the next letter on come first, so it counts those below the next letter (<see cref="Index"/>).
        /// </summary>
        public static string Bound(char letter, bool reversed)
        {
            if (!reversed) return letter == '#' ? null : char.ToLowerInvariant(letter).ToString();
            if (letter == '#') return "a";
            // After 'z' in the sort names' order: '{'.
            if (letter == 'Z') return "{";
            return ((char)(char.ToLowerInvariant(letter) + 1)).ToString();
        }

        /// <summary>The index of the letter's first title from the count [below] its <see cref="Bound"/>, of [total] titles.</summary>
        public static int Index(int below, int total, bool reversed) => reversed ? Math.Max(0, total - below) : below;
    }
}
