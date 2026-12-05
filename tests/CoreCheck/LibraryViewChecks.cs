using System;
using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using static Check;

/// <summary>
/// Android's LibraryViewTest, case by case: the overview views (docs/design.md of NaviAndroidTV → Overview views) —
/// the per-library look, its query, the geometry, the A–Z jump (Content/LibraryView.cs, P24).
/// </summary>
static class LibraryViewChecks
{
    static readonly float ContentW = 1920f - 2 * 112f;

    static void Near(float want, float got, string what, float eps = 0.001f) => True(Math.Abs(want - got) <= eps, $"{what}: want {want}, got {got}");

    static void Run()
    {
        NothingSetIsPosterMediumByNameWithoutFilters();
        JsonKeepsEverything();
        UnknownValuesKeepTheDefaults();
        TheQueryAsksOnlyWhatTheViewShows();
        AGenresPageAndTheListBringTheirOwn();
        ColumnsPerViewAndSize();
        TheRenderingsGeometry();
        LettersOfTitles();
        TheJumpsBounds();
        EachLibraryKeepsItsOwnLookAcrossARestart();
        PhaseTwoFiltersKeepAndAsk();
        AgesOfRatings();
        FokusSelectionInfo();
        TheGenreRowIsKeptAndSurvivesAReset();
        TheLettersBarIsKeptPerLibrary();
        WithoutTheBarTheGapsWidenToTheRightEdge();
    }

    // theLettersBarIsKeptPerLibrary (Android bd6c6ca): Fokus's „A–Z-Leiste ‹ An | Aus ›“, kept per library, not a filter.
    static void TheLettersBarIsKeptPerLibrary()
    {
        Eq(LibraryView.BarSide.Right, LibraryView.From(null).Letters, "letters: right by default");
        var off = new LibraryView(letters: LibraryView.BarSide.Off);
        Eq("off", off.ToJson()["letters"], "letters: written as \"letters\":\"off\"");
        Eq(off, LibraryView.From((System.Collections.Generic.Dictionary<string, object>)Json.Parse(Json.Write(off.ToJson()))), "letters: the JSON keeps it");
        True(!new LibraryView().ToJson().ContainsKey("letters"), "letters: the default is not written");
        Eq(LibraryView.BarSide.Right, LibraryView.From((System.Collections.Generic.Dictionary<string, object>)Json.Parse("{\"letters\":\"diagonal\"}")).Letters,
            "letters: an unknown side reads as the default");
        // Not a filter: „Zurücksetzen“ keeps it.
        Eq(off, off.Unfiltered(), "letters: Zurücksetzen keeps it");
        True(!off.Equals(new LibraryView()), "letters: off is another view");
    }

    // withoutTheBarTheGapsWidenToTheRightEdge: Fokus at 1080p, the content from 96 to 1824, cards 20 apart, the bar 56 + 24.
    static void WithoutTheBarTheGapsWidenToTheRightEdge()
    {
        const float m = 96f, w = 1728f;
        float End(LibraryView.GridFit f, int cols) => f.X + cols * f.CellW + (cols - 1) * f.GapX;
        foreach (var look in LibraryView.Looks)
            foreach (var size in LibraryView.Sizes)
            {
                bool list = look == LibraryLook.List;
                int cols = list ? 1 : LibraryView.Columns(look, size);
                float gap = LibraryView.ShapeOf(look, size, w, 20f, 1f).GapX;
                var on = LibraryView.Fit(LibraryView.BarSide.Right, cols, m, w, gap, 1f, list);
                var off = LibraryView.Fit(LibraryView.BarSide.Off, cols, m, w, gap, 1f, list);
                // Beside the bar: up to its gap (the bar at 1768); without it: the content's right edge.
                Near(1744f, End(on, cols), $"{look} {size} on", 0.01f);
                Near(1824f, End(off, cols), $"{look} {size} off", 0.01f);
                Near(1768f, on.BarX, "the bar's place", 0.01f);
                Near(m, on.X, "the grid at the margin (bar on)", 0.01f);
                Near(m, off.X, "the grid at the margin (bar off)", 0.01f);
                // The cells keep their size; a list row gets wider.
                if (list) Near(1728f, off.CellW, "a list row takes the width", 0.01f);
                else
                {
                    Near(on.CellW, off.CellW, $"{look} {size}: the cells keep their size", 0.01f);
                    Near(gap, on.GapX, $"{look} {size}: the look's gap beside the bar", 0.01f);
                    True(off.GapX > on.GapX, $"{look} {size}: wider gaps without the bar");
                }
            }
        // Medium sizes: Poster 7 × 218.29, 20 → 33.33 apart; Breitbild 5 × 313.6, 20 → 40; Kompakt 10 × 146.8, 20 → 28.89.
        Near(33.33f, LibraryView.Fit(LibraryView.BarSide.Off, 7, m, w, 20f, 1f, false).GapX, "Poster's gap without the bar", 0.01f);
        Near(40f, LibraryView.Fit(LibraryView.BarSide.Off, 5, m, w, 20f, 1f, false).GapX, "Breitbild's gap without the bar", 0.01f);
        Near(28.89f, LibraryView.Fit(LibraryView.BarSide.Off, 10, m, w, 20f, 1f, false).GapX, "Kompakt's gap without the bar", 0.01f);
    }

    // theGenreRowIsKeptAndSurvivesAReset (Android 5745d5d): Fokus's „Genres · Als Leiste“, kept per library, not a filter.
    static void TheGenreRowIsKeptAndSurvivesAReset()
    {
        True(!LibraryView.From(null).GenreRow, "genre row: off by default");
        var v = new LibraryView(genreRow: true, genreId: "g7", genreName: "Krimi");
        var o = v.ToJson();
        Eq("row", o["genres"], "genre row: written as \"genres\":\"row\"");
        Eq(v, LibraryView.From((System.Collections.Generic.Dictionary<string, object>)Json.Parse(Json.Write(o))), "genre row: the JSON keeps it");
        True(!new LibraryView().ToJson().ContainsKey("genres"), "genre row: the default is not written");
        // „Filter zurücksetzen“ drops the chosen genre, not the row.
        Eq(new LibraryView(genreRow: true), v.Unfiltered(), "genre row: Zurücksetzen keeps the row");
        True(!v.Equals(v.With(genreRow: false)), "genre row: another view");
    }

    // Fokus's „Titeldetails oben“ (Android's LibraryView.selectionInfo): on by default, kept only when off, not a filter.
    static void FokusSelectionInfo()
    {
        True(new LibraryView().SelectionInfo, "Fokus: the title's lines on by default");
        True(!new LibraryView().ToJson().ContainsKey("selectionInfo"), "Fokus: the default is not written");
        var off = new LibraryView().With(selectionInfo: false);
        Eq(off, LibraryView.From((System.Collections.Generic.Dictionary<string, object>)Json.Parse(Json.Write(off.ToJson()))), "Fokus: off is kept");
        True(!off.Equals(new LibraryView()), "Fokus: off is another view");
        Eq(0, off.FilterCount(genrePage: false, listPage: false), "Fokus: no filter");
        True(!off.Unfiltered().SelectionInfo, "Fokus: Zurücksetzen keeps it");
    }

    // phaseTwoFiltersKeepAndAsk
    static void PhaseTwoFiltersKeepAndAsk()
    {
        var v = new LibraryView(uhd: true, subtitles: true, audio: "ger", ageMax: 12, studioId: "s3", studioName: "Nordlicht");
        Eq(v, LibraryView.From((System.Collections.Generic.Dictionary<string, object>)Json.Parse(Json.Write(v.ToJson()))), "F1: the JSON keeps the new filters");
        Eq(5, v.FilterCount(genrePage: false, listPage: false), "F1: five filters on");
        Eq(new LibraryView(), v.Unfiltered(), "F1: Zurücksetzen");
        var q = v.Query(MediaKind.Movie, 0, 60, ratings: new[] { "CH-12", "CH-16", "FSK 6", "PG", "PG-13", "TV-MA", "Approved" });
        True(q.Uhd, "F1: 4K asked");
        True(q.Subtitles, "F1: subtitles asked");
        Eq("ger", q.AudioLanguage, "F1: the language asked");
        Eq("s3", q.Studio, "F1: the studio asked");
        // „bis 12“: the ratings up to 12; PG counts as 12, PG-13 and an unknown rating never pass a limit.
        Eq("CH-12,FSK 6,PG", string.Join(",", q.AgeRatings), "F1: the ratings up to 12");
        Eq(null, new LibraryView().Query(MediaKind.Movie, 0, 60, ratings: new[] { "CH-12" }).AgeRatings, "F1: no limit, no ratings");
        // No rating up to the limit: an empty list (the library answers nothing), never "no limit".
        Eq(0, new LibraryView(ageMax: 0).Query(MediaKind.Movie, 0, 60, ratings: new[] { "CH-12" }).AgeRatings?.Count ?? -1, "F1: none up to 0");
        // Unknown languages and ages are dropped.
        Eq(new LibraryView(), LibraryView.From((System.Collections.Generic.Dictionary<string, object>)Json.Parse(@"{""audio"":""xx"",""age"":99}")),
            "F1: unknown language and age dropped");
    }

    // agesOfRatings
    static void AgesOfRatings()
    {
        Eq("0,6,12,16,17", string.Join(",", LibraryView.Ages(new[] { "CH-12", "FSK-16", "0", "6+", "R", "Unrated", "ab 12" })), "F1: the ages of ratings");
        Eq(12, LibraryView.AgeOf("de/12") ?? -1, "F1: de/12");
        Eq(-1, LibraryView.AgeOf("NR") ?? -1, "F1: NR is no age");
    }

    static string Facts(MediaQuery q) => string.Join(",", q.Facts.OrderBy(f => f));

    // nothingSetIsPosterMediumByNameWithoutFilters
    static void NothingSetIsPosterMediumByNameWithoutFilters()
    {
        var v = LibraryView.From(null);
        Eq(LibraryLook.Poster, v.Look, "default view: Poster");
        Eq(LibrarySize.Medium, v.Size, "default size: Mittel");
        Eq(MediaSort.Name, v.Sort, "default sort: name");
        Eq(false, v.Reversed, "default: A–Z");
        Eq(0, v.FilterCount(genrePage: false, listPage: false), "default: no filter");
        Eq(v, LibraryView.From(O("{}")), "{} = nothing set");
    }

    // jsonKeepsEverything
    static void JsonKeepsEverything()
    {
        var v = new LibraryView(LibraryLook.Compact, LibrarySize.Small, MediaSort.Rating, reversed: true, unplayed: true, favorites: true,
            resumable: true, genreId: "g7", genreName: "Krimi", year: 2021);
        var o = v.ToJson();
        Eq("compact", o.Str("view"), "json: view");
        Eq("small", o.Str("size"), "json: size");
        Eq("rating", o.Str("sort"), "json: sort");
        Eq(3, o.Arr("filters").Count, "json: three filters");
        Eq(v, LibraryView.From(O(Json.Write(o))), "json: read back the same");
    }

    // unknownValuesKeepTheDefaults
    static void UnknownValuesKeepTheDefaults()
    {
        var v = LibraryView.From(O(@"{""view"":""huge"",""size"":""giant"",""sort"":""loudness"",""year"":-3,""filters"":[""nope""],""genre"":{""id"":""""},""genres"":""wall""}"));
        Eq(new LibraryView(), v, "unknown values keep the defaults");
    }

    // theQueryAsksOnlyWhatTheViewShows
    static void TheQueryAsksOnlyWhatTheViewShows()
    {
        var v = new LibraryView(LibraryLook.Poster, sort: MediaSort.Name, reversed: true, unplayed: true, genreId: "g7", genreName: "Krimi", year: 2021);
        var q = v.Query(MediaKind.Series, 60, 60);
        Eq(MediaSort.Name, q.Sort, "query: sort");
        True(q.Reversed, "query: turned round");
        True(q.Unplayed, "query: unwatched");
        Eq(false, q.Favorites, "query: not the favourites");
        Eq("g7", q.Genre, "query: the filter's genre");
        Eq(2021, q.Year, "query: year");
        Eq(60, q.Start, "query: start");
        Eq("Added,Seasons", Facts(q), "query: a series poster's facts");
        Eq((ImageKind?)ImageKind.Poster, q.Image, "query: the poster");
        // Movies have no seasons; the list and the compact view show genres; the wide view nothing beyond the title.
        Eq("Genres,Added", Facts(v.With(look: LibraryLook.List).Query(MediaKind.Movie, 0, 60)), "query: a movie list's facts");
        Eq((ImageKind?)ImageKind.Card, v.With(look: LibraryLook.List).Query(MediaKind.Movie, 0, 60).Image, "query: the list's card picture");
        Eq((ImageKind?)ImageKind.Poster, v.With(look: LibraryLook.Compact).Query(MediaKind.Movie, 0, 60).Image, "query: compact's poster");
        True(v.With(look: LibraryLook.Wide).Query(MediaKind.Movie, 0, 60).Facts.Count == 0, "query: the wide view asks nothing more");
    }

    // aGenresPageAndTheListBringTheirOwn
    static void AGenresPageAndTheListBringTheirOwn()
    {
        var v = new LibraryView(genreId: "g7", genreName: "Krimi", favorites: true, unplayed: true);
        // The page's genre wins over the filter's; Liste is the favourites.
        Eq("g1", v.Query(MediaKind.Movie, 0, 60, genre: "g1").Genre, "the page's genre wins");
        True(new LibraryView().Query(MediaKind.Movie, 0, 60, list: true).Favorites, "Liste asks the favourites");
        // What the toolbar counts: not the page's own genre, not Liste's favourites.
        Eq(3, v.FilterCount(genrePage: false, listPage: false), "three filters");
        Eq(2, v.FilterCount(genrePage: true, listPage: false), "a genre's page: its genre is no filter");
        Eq(2, v.FilterCount(genrePage: false, listPage: true), "Liste: the favourites are no filter");
        Eq(0, v.Unfiltered().FilterCount(genrePage: false, listPage: false), "unfiltered: none");
    }

    // columnsPerViewAndSize
    static void ColumnsPerViewAndSize()
    {
        string Cols(LibraryLook l) => string.Join(",", LibraryView.Sizes.Select(s => LibraryView.Columns(l, s)));
        Eq("4,5,6", Cols(LibraryLook.Wide), "Breitbild 4/5/6");
        Eq("6,7,8", Cols(LibraryLook.Poster), "Poster 6/7/8");
        Eq("8,10,12", Cols(LibraryLook.Compact), "Kompakt 8/10/12");
        Eq("1,1,1", Cols(LibraryLook.List), "Liste one");
    }

    // theRenderingsGeometry
    static void TheRenderingsGeometry()
    {
        // 01: render.py's grid, five 320 × 200 cards from y 350, rows 270 apart (two whole rows, the third peeks in).
        var w = LibraryView.ShapeOf(LibraryLook.Wide, LibrarySize.Medium, ContentW, 24f, 1f);
        Eq(5, w.Columns, "wide: five");
        Near(320f, w.CellW, "wide: 320 wide", 0f);
        Near(200f, w.CellH, "wide: 200 high", 0f);
        Near(270f, w.Pitch, "wide: rows 270 apart", 0f);
        Near(350f, w.Top, "wide: from y 350", 0f);
        Eq(2, w.WholeRows, "wide: two whole rows");
        // 02: seven 2:3 posters 24 apart from y 270, the title 36 and the line 66 under each, rows h + 96 apart.
        var p = LibraryView.ShapeOf(LibraryLook.Poster, LibrarySize.Medium, ContentW, 24f, 1f);
        Near((1696f - 6 * 24f) / 7, p.CellW, "poster: width");
        Near(p.CellW * 1.5f, p.PictureH, "poster: 2:3");
        Near(p.PictureH + 96f, p.Pitch, "poster: rows h + 96 apart");
        Near(270f, p.Top, "poster: from y 270", 0f);
        True(p.CellH >= p.PictureH + 66f, "poster: the two lines in the cell");
        // 03: rows of 68 from y 266, 78 apart: nine whole above the content's bottom line, the tenth peeks in.
        var l = LibraryView.ShapeOf(LibraryLook.List, LibrarySize.Medium, ContentW, 24f, 1f);
        Near(1696f, l.CellW, "list: the content's width", 0f);
        Near(68f, l.CellH, "list: 68 high", 0f);
        Near(78f, l.Pitch, "list: 78 apart", 0f);
        Eq(9, l.WholeRows, "list: nine whole rows");
        // 04: ten posters 20 apart beside the A–Z bar (56 + 24) from y 328; without the bar across the whole width.
        var c = LibraryView.ShapeOf(LibraryLook.Compact, LibrarySize.Medium, ContentW, 24f, 1f, bar: true);
        Near(1616f, c.Width, "compact: beside the bar", 0f);
        Near(143.6f, c.CellW, "compact: width");
        Near(20f, c.GapX, "compact: 20 apart", 0f);
        Near(c.CellH + 20f, c.Pitch, "compact: rows 20 apart", 0f);
        Near(328f, c.Top, "compact: from y 328", 0f);
        Eq(3, c.WholeRows, "compact: three whole rows");
        Near(1696f, LibraryView.ShapeOf(LibraryLook.Compact, LibrarySize.Medium, ContentW, 24f, 1f).Width, "compact without the bar", 0f);
        // Every size fills the content width exactly.
        foreach (var look in new[] { LibraryLook.Wide, LibraryLook.Poster })
            foreach (var size in LibraryView.Sizes)
            {
                var s = LibraryView.ShapeOf(look, size, ContentW, 24f, 1f);
                Near(ContentW, s.Columns * s.CellW + (s.Columns - 1) * s.GapX, $"{look} {size} fills the width", 0.01f);
            }
        // The box's plane is the canvas; a smaller screen scales every length.
        Near(133f, LibraryView.ShapeOf(LibraryLook.List, LibrarySize.Medium, ContentW / 2, 12f, 0.5f).Top, "half scale: top", 0f);
    }

    // lettersOfTitles
    static void LettersOfTitles()
    {
        Eq('H', Letters.Of("Horizont"), "letter: Horizont");
        Eq('B', Letters.Of("The Batman"), "letter: The Batman (article skipped)");
        Eq('A', Letters.Of("A"), "letter: A alone");
        Eq('A', Letters.Of("An Affair"), "letter: An Affair");
        Eq('U', Letters.Of("Über den Wolken"), "letter: Ü under U");
        Eq('E', Letters.Of("été"), "letter: é under E");
        Eq('#', Letters.Of("2001"), "letter: digits under #");
        Eq('#', Letters.Of(""), "letter: nothing under #");
        Eq(27, Letters.All.Length, "letters: # and A–Z");
        Eq(8, Letters.Position('H'), "letter H at 8");
    }

    // theJumpsBounds
    static void TheJumpsBounds()
    {
        Eq(null, Letters.Bound('#', reversed: false), "A–Z: # is the first title");
        Eq("a", Letters.Bound('A', reversed: false), "A–Z: below a");
        Eq("h", Letters.Bound('H', reversed: false), "A–Z: below h");
        // Z–A: what comes after the letter comes first, so the count goes below the next letter.
        Eq("i", Letters.Bound('H', reversed: true), "Z–A: below i");
        Eq("{", Letters.Bound('Z', reversed: true), "Z–A: after z");
        Eq("a", Letters.Bound('#', reversed: true), "Z–A: # after everything");
        Eq(5, Letters.Index(5, 40, reversed: false), "A–Z: the count is the index");
        Eq(28, Letters.Index(12, 40, reversed: true), "Z–A: from the end");
    }

    // eachLibraryKeepsItsOwnLookAcrossARestart
    static void EachLibraryKeepsItsOwnLookAcrossARestart()
    {
        // Tizen: another key of `watch` stands in for Android's watch.player (the player's choice is P23's).
        var dir = Path.Combine(Check.Dir, "config-libraryview");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "config.json"), @"{""version"":6,""watch"":{""liveView"":""list""}}");
        var cfg = Config.Load(dir);
        Eq(null, cfg.LibraryView("movies"), "nothing kept yet");
        cfg.SetLibraryView("movies", new LibraryView(LibraryLook.List, LibrarySize.Large, MediaSort.Added).ToJson());
        cfg.SetLibraryView("series", new LibraryView(LibraryLook.Compact, unplayed: true).ToJson());
        Eq(LibraryLook.List, LibraryView.From(cfg.LibraryView("movies")).Look, "Filme keep Liste");
        Eq(LibraryLook.Compact, LibraryView.From(cfg.LibraryView("series")).Look, "Serien keep Kompakt");
        // The other keys of `watch` stay; a reader gets a copy (changing it changes nothing).
        Eq("list", cfg.Obj("watch").Str("liveView"), "the other keys of watch stay");
        cfg.LibraryView("movies")["view"] = "wide";
        Eq(LibraryLook.List, LibraryView.From(cfg.LibraryView("movies")).Look, "a reader gets a copy");
        // What the file holds reads the same after a restart.
        cfg.Flush();
        var again = Config.Load(dir);
        Eq(new LibraryView(LibraryLook.List, LibrarySize.Large, MediaSort.Added), LibraryView.From(again.LibraryView("movies")), "Filme after a restart");
        Eq(new LibraryView(LibraryLook.Compact, unplayed: true), LibraryView.From(again.LibraryView("series")), "Serien after a restart");
    }
}
