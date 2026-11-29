using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using static Check;

/// <summary>Android's LibraryJsonTest, case by case: the library tools' answers keep the contract another agent builds against.</summary>
static class LibraryJsonChecks
{
    static readonly TimeZoneInfo Zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    static readonly long Yesterday = DateTimeOffset.Parse("2026-11-23T20:15:30.789Z").ToUnixTimeMilliseconds();

    sealed class Item : MediaItem
    {
        readonly string id, title, overview, name, seriesName, ageRating;
        readonly MediaKind kind;
        readonly float progress, rating;
        readonly int year, runtime, unplayed, season, episode, remaining, endYear;
        readonly IReadOnlyList<string> genres;
        readonly bool played, favorite;
        readonly long lastPlayed, premiereAt;
        readonly SeriesStatus status;

        public Item(string id, string title, MediaKind kind, string overview = null, float progress = 0f, int year = 0, int runtimeMinutes = 0,
            float rating = 0f, IReadOnlyList<string> genres = null, bool played = false, int unplayedCount = 0, long lastPlayedAt = 0L,
            string name = null, string seriesName = null, int seasonNumber = 0, int episodeNumber = 0, string ageRating = null,
            bool favorite = false, int remainingMinutes = 0, SeriesStatus status = SeriesStatus.Unknown, int endYear = 0, long premiereAt = 0L)
        {
            this.id = id; this.title = title; this.kind = kind; this.overview = overview; this.progress = progress; this.year = year;
            runtime = runtimeMinutes; this.rating = rating; this.genres = genres ?? new string[0]; this.played = played; unplayed = unplayedCount;
            lastPlayed = lastPlayedAt; this.name = name ?? title; this.seriesName = seriesName; season = seasonNumber; episode = episodeNumber;
            this.ageRating = ageRating; this.favorite = favorite; remaining = remainingMinutes; this.status = status; this.endYear = endYear;
            this.premiereAt = premiereAt;
        }

        public override string AgeRating => ageRating;
        public override bool Favorite => favorite;
        public override SeriesStatus Status => status;
        public override int EndYear => endYear;
        public override long PremiereAt => premiereAt;

        public override string Id => id;
        public override string Title => title;
        public override string Subtitle => "";
        public override string Overview => overview;
        public override float Progress => progress;
        public override int RemainingMinutes => remaining;
        public override string Image(ImageKind k, int maxWidth) => "http://server/must-not-show";
        public override string Name => name;
        public override MediaKind Kind => kind;
        public override int Year => year;
        public override int RuntimeMinutes => runtime;
        public override string SeriesName => seriesName;
        public override int SeasonNumber => season;
        public override int EpisodeNumber => episode;
        public override bool Played => played;
        public override float Rating => rating;
        public override int UnplayedCount => unplayed;
        public override IReadOnlyList<string> Genres => genres;
        public override long LastPlayedAt => lastPlayed;
    }

    static readonly Item Movie = new Item("m1", "Orion", MediaKind.Movie, overview: "Ein Signal aus der Tiefe.", progress: 0.624f, year: 2021,
        runtimeMinutes: 118, rating: 7.83f, genres: new[] { "Drama", "Science-Fiction" }, lastPlayedAt: Yesterday);
    static readonly Item Series = new Item("s1", "Aurora", MediaKind.Series, progress: 8f / 15f, year: 2025, rating: 8f, played: false, unplayedCount: 7);
    // Jellyfin: an episode's title is its series, its name its own.
    static readonly Item Episode = new Item("e1", "Aurora", MediaKind.Episode, name: "Ferne Sterne", seriesName: "Aurora", seasonNumber: 2,
        episodeNumber: 4, progress: 0.42f, lastPlayedAt: Yesterday);

    /// <summary>[o] as a client reads it: written and parsed again.</summary>
    static Dictionary<string, object> Wire(object o) => (Dictionary<string, object>)Json.Parse(Json.Write(o));

    static string Keys(Dictionary<string, object> o) => string.Join(",", o.Keys.OrderBy(k => k, StringComparer.Ordinal));

    static string Keys(params string[] k) => string.Join(",", k.OrderBy(x => x, StringComparer.Ordinal));

    static bool IsNull(Dictionary<string, object> o, string k) => o.ContainsKey(k) && o[k] == null;

    static void Run()
    {
        APageOfTitles();
        UnknownFactsAreNull();
        OverviewsAreCutInListsAndWholeInDetails();
        ContinueWatching();
        DetailsOfASeries();
        DetailsOfAMovie();
        Genres();
        PhaseOneFacts();
        WhatAChangeAnswers();
        DetailsNameCastCollectionExtrasAndTrailer();
    }

    static void DetailsNameCastCollectionExtrasAndTrailer()
    {
        var people = Enumerable.Range(0, 12).Select(k => new Person("p" + k, "Name " + k, k == 0 ? "Mara Venn" : null,
            k == 11 ? PersonKind.Director : PersonKind.Actor)).ToList();
        var o = Wire(LibraryJson.Details(new MediaDetails(Movie, people: people, trailerUrls: new[] { "https://example.com/t" },
            extras: new[] { Movie }, collection: new CollectionRef("c1", "Die Reihe", 2, 3)), null, Zurich));
        var cast = o.Arr("cast");
        Eq(LibraryJson.Cast, cast.Count, "phase 2: the first ten of the cast");
        var c0 = cast[0] as Dictionary<string, object>;
        Eq(Keys("personId", "name", "role", "kind"), Keys(c0), "phase 2: cast keys");
        Eq("Mara Venn", c0.Str("role"), "phase 2: a role");
        Eq("actor", c0.Str("kind"), "phase 2: a kind");
        True(IsNull(cast[1] as Dictionary<string, object>, "role"), "phase 2: no role is null");
        var c = o.Obj("collection");
        Eq("Die Reihe", c.Str("name"), "phase 2: the collection");
        Eq(2L, c.Long("part"), "phase 2: its part");
        Eq(3L, c.Long("of"), "phase 2: of");
        Eq(1L, o.Long("extras"), "phase 2: the extras counted");
        Eq("web", o.Str("trailer"), "phase 2: a trailer on the web");
        var none = Wire(LibraryJson.Details(new MediaDetails(Movie), null, Zurich));
        Eq(0, none.Arr("cast").Count, "phase 2: no cast");
        True(IsNull(none, "collection") && IsNull(none, "trailer"), "phase 2: no collection, no trailer");
        Eq(0L, none.Long("extras"), "phase 2: no extras");
    }

    static void PhaseOneFacts()
    {
        var started = new Item("m2", "Nebelpfad", MediaKind.Movie, progress: 0.25f, ageRating: "CH-12", favorite: true, remainingMinutes: 72);
        var m = Wire(LibraryJson.Item(started, Zurich, LibraryJson.Overview));
        Eq("CH-12", m.Str("ageRating"), "phase 1: age rating as it is");
        True(m.Bool("favorite"), "phase 1: on the list");
        Eq(72L, m.Long("remainingMinutes"), "phase 1: minutes left");
        // Not started: nothing left to say.
        True(IsNull(Wire(LibraryJson.Item(new Item("m3", "X", MediaKind.Movie, remainingMinutes: 90), Zurich, null)), "remainingMinutes"),
            "phase 1: not started has no minutes left");

        var running = new Item("s2", "Aurora", MediaKind.Series, status: SeriesStatus.Continuing);
        var upcoming = new Item("e9", "Aurora", MediaKind.Episode, name: "Neue Ufer", seriesName: "Aurora", seasonNumber: 4, episodeNumber: 1,
            premiereAt: DateTimeOffset.Parse("2027-01-14T08:00:00Z").ToUnixTimeMilliseconds());
        var o = Wire(LibraryJson.Details(new MediaDetails(running, upcoming: upcoming), null, Zurich));
        Eq("continuing", o.Str("status"), "phase 1: a running series");
        True(IsNull(o, "endYear"), "phase 1: no end year while running");
        var u = o.Obj("upcoming");
        Eq(Keys("itemId", "season", "episode", "title", "date"), Keys(u), "phase 1: upcoming keys");
        Eq(4L, u.Long("season"), "phase 1: upcoming season");
        Eq("2027-01-14T09:00:00+01:00", u.Str("date"), "phase 1: upcoming date");
        var ended = Wire(LibraryJson.Details(new MediaDetails(new Item("s3", "Rotfels", MediaKind.Series, status: SeriesStatus.Ended, endYear: 2024)), null, Zurich));
        Eq("ended", ended.Str("status"), "phase 1: an ended series");
        Eq(2024L, ended.Long("endYear"), "phase 1: its end year");
        // A movie has no series facts.
        var film = Wire(LibraryJson.Details(new MediaDetails(Movie), null, Zurich));
        foreach (var k in new[] { "status", "endYear", "upcoming" }) True(IsNull(film, k), "phase 1: a movie's " + k + " is null");
    }

    static void WhatAChangeAnswers()
    {
        var o = Wire(LibraryJson.Changed(Episode, "played", true));
        Eq(Keys("ok", "itemId", "title", "played"), Keys(o), "change: keys");
        Eq("Ferne Sterne", o.Str("title"), "change: the item's own title");
        True(o.Bool("ok") && o.Bool("played"), "change: ok and played");
    }

    static void APageOfTitles()
    {
        var text = Json.Write(LibraryJson.Page(new MediaPage(new MediaItem[] { Movie, Series }, 42), Zurich));
        var o = (Dictionary<string, object>)Json.Parse(text);
        Eq(Keys("total", "items"), Keys(o), "page: keys");
        Eq(42L, o.Long("total"), "page: total");
        var m = o.Arr("items")[0] as Dictionary<string, object>;
        Eq(Keys("itemId", "kind", "title", "year", "genres", "rating", "ageRating", "runtimeMinutes", "overview", "played", "favorite", "progressPercent",
            "remainingMinutes", "unplayedEpisodes", "lastPlayed"), Keys(m), "page item: keys");
        Eq("m1", m.Str("itemId"), "page item: itemId");
        Eq("movie", m.Str("kind"), "page item: kind");
        Eq("Orion", m.Str("title"), "page item: title");
        Eq(2021L, m.Long("year"), "page item: year");
        Eq("Drama,Science-Fiction", string.Join(",", m.Arr("genres").Strings()), "page item: genres");
        Eq(7.8, m.Num("rating"), "page item: rating to one decimal");
        Eq(118L, m.Long("runtimeMinutes"), "page item: runtime");
        Eq(62L, m.Long("progressPercent"), "page item: progress");
        True(IsNull(m, "unplayedEpisodes"), "page item: a movie has no unplayed episodes");
        // The TV's local time with its offset, to the second.
        Eq("2026-11-23T21:15:30+01:00", m.Str("lastPlayed"), "page item: lastPlayed");
        var s = o.Arr("items")[1] as Dictionary<string, object>;
        Eq("series", s.Str("kind"), "page series: kind");
        Eq(7L, s.Long("unplayedEpisodes"), "page series: unplayed episodes");
        Eq(53L, s.Long("progressPercent"), "page series: progress");
        True(!s.Bool("played", true), "page series: not played");
        foreach (var k in new[] { "runtimeMinutes", "overview", "lastPlayed" }) True(IsNull(s, k), "page series: " + k + " unknown is null");
        True(!text.Contains("must-not-show"), "page: no pictures");
    }

    static void UnknownFactsAreNull()
    {
        var bare = Wire(LibraryJson.Item(new Item("x", "X", MediaKind.Movie), Zurich, LibraryJson.Overview));
        foreach (var k in new[] { "year", "rating", "ageRating", "runtimeMinutes", "overview", "progressPercent", "remainingMinutes", "lastPlayed", "unplayedEpisodes" })
            True(IsNull(bare, k), "bare item: " + k + " is null");
        Eq(0, bare.Arr("genres").Count, "bare item: no genres");
    }

    static void OverviewsAreCutInListsAndWholeInDetails()
    {
        var longText = string.Join(" ", Enumerable.Range(1, 80).Select(i => "Wort" + i));
        var cut = LibraryJson.Item(new Item("x", "X", MediaKind.Movie, overview: longText), Zurich, LibraryJson.Overview)["overview"] as string;
        True(cut.Length <= LibraryJson.Overview, "overview cut to " + LibraryJson.Overview);
        True(cut.EndsWith("…", StringComparison.Ordinal), "overview cut with …");
        var head = cut.Substring(0, cut.Length - 1);
        True(longText.StartsWith(head, StringComparison.Ordinal) && longText[cut.Length - 1] == ' ', "overview cut after whole words");
        Eq("Zwei Zeilen.", LibraryJson.Cut("Zwei\n  Zeilen.", 200), "overview on one line");
        var d = LibraryJson.Details(new MediaDetails(new Item("x", "X", MediaKind.Movie, overview: longText)), null, Zurich);
        Eq(longText, d["overview"], "details: the whole overview");
    }

    static void ContinueWatching()
    {
        var a = (List<object>)Json.Parse(Json.Write(LibraryJson.ContinueList(new MediaItem[] { Episode, Movie }, Zurich)));
        var e = a[0] as Dictionary<string, object>;
        Eq(Keys("itemId", "kind", "title", "series", "season", "episode", "progressPercent", "lastPlayed"), Keys(e), "continue: keys");
        Eq("episode", e.Str("kind"), "continue: kind episode");
        Eq("Ferne Sterne", e.Str("title"), "continue: an episode's own title");
        Eq("Aurora", e.Str("series"), "continue: its series");
        Eq(2L, e.Long("season"), "continue: season");
        Eq(4L, e.Long("episode"), "continue: episode");
        Eq(42L, e.Long("progressPercent"), "continue: progress");
        var m = a[1] as Dictionary<string, object>;
        Eq("Orion", m.Str("title"), "continue: a movie");
        foreach (var k in new[] { "series", "season", "episode" }) True(IsNull(m, k), "continue: a movie's " + k + " is null");
    }

    static void DetailsOfASeries()
    {
        var d = new MediaDetails(Series, new[] { "Drama", "Abenteuer" }, seasons: new[]
        {
            new Season("se1", "s1", 1, "Staffel 1", episodeCount: 5, unplayedCount: 0),
            new Season("se2", "s1", 2, "Staffel 2", episodeCount: 5, unplayedCount: 2),
            new Season("se3", "s1", 3, "Staffel 3"),
        });
        var o = Wire(LibraryJson.Details(d, Episode, Zurich));
        Eq(Keys("itemId", "kind", "title", "year", "genres", "rating", "ageRating", "runtimeMinutes", "overview", "played", "favorite", "progressPercent",
            "remainingMinutes", "unplayedEpisodes", "seasons", "status", "endYear", "nextUp", "upcoming", "cast", "collection", "extras", "trailer"),
            Keys(o), "series details: keys");
        Eq(2, o.Arr("genres").Count, "series details: the details' genres");
        var seasons = o.Arr("seasons");
        Eq(3, seasons.Count, "series details: seasons");
        var s2 = seasons[1] as Dictionary<string, object>;
        Eq(Keys("id", "number", "episodeCount", "unplayed", "played"), Keys(s2), "season: keys");
        True(!s2.Bool("played", true), "season 2: not all watched");
        True(seasons[0] is Dictionary<string, object> s1 && s1.Bool("played"), "season 1: watched");
        Eq("se2", s2.Str("id"), "season: id");
        Eq(2L, s2.Long("number"), "season: number");
        Eq(5L, s2.Long("episodeCount"), "season: episodes");
        Eq(2L, s2.Long("unplayed"), "season: unplayed");
        Eq(0L, seasons[0].Long("unplayed", -1), "season 1: none unplayed");
        // Counts the library does not know: null, not 0.
        var s3 = seasons[2] as Dictionary<string, object>;
        True(IsNull(s3, "episodeCount") && IsNull(s3, "unplayed") && IsNull(s3, "played"), "season 3: counts unknown are null");
        var next = o.Obj("nextUp");
        Eq(Keys("itemId", "season", "episode", "title"), Keys(next), "nextUp: keys");
        Eq("e1", next.Str("itemId"), "nextUp: itemId");
        Eq("Ferne Sterne", next.Str("title"), "nextUp: title");
        Eq(2L, next.Long("season"), "nextUp: season");
        Eq(4L, next.Long("episode"), "nextUp: episode");
    }

    static void DetailsOfAMovie()
    {
        var o = Wire(LibraryJson.Details(new MediaDetails(Movie, new[] { "Drama" }), null, Zurich));
        True(IsNull(o, "seasons"), "movie details: seasons null");
        True(IsNull(o, "nextUp"), "movie details: nextUp null");
        True(!o.ContainsKey("lastPlayed"), "movie details: no lastPlayed");
        Eq("Ein Signal aus der Tiefe.", o.Str("overview"), "movie details: overview");
    }

    static void Genres()
    {
        var o = Wire(LibraryJson.Genres(new[] { new Genre("g1", "Komödie", "http://server/must-not-show") }));
        var g = o.Arr("genres")[0] as Dictionary<string, object>;
        Eq(Keys("id", "name"), Keys(g), "genre: keys");
        Eq("Komödie", g.Str("name"), "genre: name");
    }
}
