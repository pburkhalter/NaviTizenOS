using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Util;
using static Check;

/// <summary>
/// Android's DemoLibraryTest: the demo library answers the overviews' queries like a server (docs/design.md → Overview
/// views): filters, both directions of each sort, pages, and the A–Z jump's count, which must land on the letter's first
/// title of the list.
/// </summary>
static class DemoLibraryChecks
{
    static readonly DemoLibrary Lib = DemoLibrary.Instance;

    static async Task RunAsync()
    {
        await TheLetterJumpLandsOnTheFirstTitleOfTheLetter();
        await SortsTurnRoundAndFiltersFilter();
        await TheAgentsSearchesAnswerLikeAServer();
        await TheRowsToContinueAsDrawn();
        await RemovedFromTheRowsToContinue();
        await WatchedMarksForEpisodesSeasonsAndSeries();
        await SeriesDetailsCarryThePhaseOneFacts();
        await PhaseTwoRowsPeopleCollectionsStudiosAndFilters();
    }

    /// <summary>a1/a2: every started movie, the last watched first; the next episode of each series being watched.</summary>
    static async Task TheRowsToContinueAsDrawn()
    {
        DemoLibrary.Forget();
        var started = (await Lib.Items(new MediaQuery(MediaKind.Movie, MediaSort.Played, resumable: true, limit: 100))).Items;
        Eq("Orion,Nebelpfad,Eiswind,Lichtfall,Das Archiv", string.Join(",", started.Take(5).Select(i => i.Title)), "demo: the movies to continue as drawn");
        True(started.All(i => i.PositionMs > 0 && i.RemainingMinutes > 0), "demo: started movies have a position");
        var next = await Lib.NextUpList(100);
        Eq("Aurora 2.4,Nordlicht 1.3,Still Water 2.1,Monolith 1.6,Hafenstadt 2.2",
            string.Join(",", next.Take(5).Select(i => i.SeriesName + " " + i.SeasonNumber + "." + i.EpisodeNumber)), "demo: Als Nächstes as drawn");
        True(next[0].Progress > 0f && next[1].Progress == 0f, "demo: Aurora's next one started, Nordlicht's not");
    }

    static async Task RemovedFromTheRowsToContinue()
    {
        DemoLibrary.Forget();
        var q = new MediaQuery(MediaKind.Movie, MediaSort.Played, resumable: true, limit: 100);
        var orion = (await Lib.Items(q)).Items.First();
        await Lib.ResetProgress(orion.Id);
        True((await Lib.Items(q)).Items.All(i => i.Id != orion.Id), "demo: reset leaves Weiterschauen");
        True(!orion.Played, "demo: its watched state stays");
        var first = (await Lib.NextUpList(100)).First();
        await Lib.HideNextUp(first.SeriesId, first.Id);
        True((await Lib.NextUpList(100)).All(i => i.SeriesId != first.SeriesId), "demo: hidden from Als Nächstes");
        // Another episode next: the series is back.
        await Lib.SetPlayed(first.Id, true);
        Eq(first.SeriesId, (await Lib.NextUpList(100)).First().SeriesId, "demo: back with another episode");
        DemoLibrary.Forget();
    }

    static async Task WatchedMarksForEpisodesSeasonsAndSeries()
    {
        DemoLibrary.Forget();
        var seasons = await Lib.Seasons("s0");
        Eq("True,False,False", string.Join(",", seasons.Select(x => x.Played)), "demo: Aurora's seasons watched");
        Eq("0,2,5", string.Join(",", seasons.Select(x => x.UnplayedCount)), "demo: Aurora's seasons unwatched");
        await Lib.SetPlayed(seasons[2].Id, true);
        True((await Lib.Seasons("s0"))[2].Played, "demo: a season marked");
        await Lib.SetPlayed(seasons[0].Id, false);
        Eq(5, (await Lib.Seasons("s0"))[0].UnplayedCount, "demo: a season unmarked");
        await Lib.SetPlayed("s0", true);
        var aurora = await Lib.Details("s0");
        True(aurora.Item.Played, "demo: the series marked");
        Eq(0, aurora.Item.UnplayedCount, "demo: nothing unwatched");
        Eq(null, await Lib.NextUp("s0"), "demo: nothing next");
        await Lib.SetPlayed("s0", false);
        Eq(15, (await Lib.Details("s0")).Item.UnplayedCount, "demo: the series unmarked");
        var n = await Lib.NextUp("s0");
        Eq("1.1", n.SeasonNumber + "." + n.EpisodeNumber, "demo: the first episode is next");
        // A mark forgets the position, as Jellyfin does.
        var started = (await Lib.NextUpList(100)).First(i => i.Progress > 0f);
        await Lib.SetPlayed(started.Id, false);
        Eq(0f, (await Lib.Episodes(started.SeriesId, null)).First(i => i.Id == started.Id).Progress, "demo: a mark forgets the position");
        DemoLibrary.Forget();
    }

    static async Task SeriesDetailsCarryThePhaseOneFacts()
    {
        DemoLibrary.Forget();
        var d = await Lib.Details("s0");
        Eq(4, d.Upcoming?.SeasonNumber ?? 0, "demo: Aurora's upcoming season");
        True(d.Upcoming.PremiereAt > Clock.NowMs, "demo: upcoming in the future");
        True(d.Seasons.All(x => x.Image != null), "demo: season pictures");
        True(d.Item.AgeRating != null, "demo: an age rating");
        Eq(1, (await Lib.Details("m0")).Trailers.Count, "demo: Echoes' trailer");
        Eq(0, (await Lib.Details("m1")).Trailers.Count, "demo: no other trailers");
    }

    static async Task PhaseTwoRowsPeopleCollectionsStudiosAndFilters()
    {
        DemoLibrary.Forget();
        // a5: the title finished last and titles like it; a6: what was watched, the last first.
        Eq("Aurora", (await Lib.LastFinished(MediaKind.Series))?.Title, "demo: the series finished last");
        var film = await Lib.LastFinished(MediaKind.Movie);
        True(film != null && film.Played, "demo: the film finished last");
        var like = await Lib.Similar(film.Id, 20);
        True(like.Count > 0 && like.All(i => i.Id != film.Id), "demo: titles like it, without itself");
        var again = (await Lib.Items(new MediaQuery(MediaKind.Movie, MediaSort.Played, played: true))).Items;
        True(again.Count > 0 && again.All(i => i.Played), "demo: watched only");
        True(again.Zip(again.Skip(1), (a, b) => a.LastPlayedAt >= b.LastPlayedAt).All(x => x), "demo: the last watched first");
        True(again.Any(i => i.PlayCount == 2), "demo: watched twice");
        // e2: Aurora's cast, a person's page with the titles they are in.
        var cast = (await Lib.Details("s0")).People;
        Eq("Lena Varga", cast[0].Name, "demo: Aurora's first actor");
        Eq("Mara Venn", cast[0].Role, "demo: their role");
        var person = await Lib.Person(cast[0].Id);
        True(person.Titles.Any(i => i.Id == "s0"), "demo: a person's titles");
        Eq("Mara Venn", person.Roles.TryGetValue("s0", out var role) ? role : null, "demo: the role per title");
        Eq(null, await Lib.Person("p99"), "demo: an unknown person");
        // e5: Orion and its sequels in order.
        var orion = (await Lib.Details("m1")).Collection;
        Eq("1/3", orion.Index + "/" + orion.Count, "demo: Orion is the first of three");
        Eq("2021,2023,2025", string.Join(",", (await Lib.Collection(orion.Id)).Select(i => i.Year)), "demo: the collection in order");
        Eq(null, (await Lib.Details("m2")).Collection, "demo: no collection");
        // e6: Echoes' extras play like any item.
        var extras = (await Lib.Details("m0")).Extras;
        Eq(4, extras.Count, "demo: Echoes' extras");
        Eq(extras[0].Title, (await Lib.Details(extras[0].Id))?.Item.Title, "demo: an extra is found");
        // f5: studios by count, a studio's titles.
        var studios = await Lib.Studios(MediaKind.Movie);
        True(studios.Zip(studios.Skip(1), (a, b) => a.Count >= b.Count).All(x => x), "demo: studios by count");
        Eq(studios[0].Count, (await Lib.Items(new MediaQuery(MediaKind.Movie, studio: studios[0].Id))).Total, "demo: a studio's titles");
        True((await Lib.Studios(MediaKind.Series)).All(x => x.Id.StartsWith("nw", StringComparison.Ordinal)), "demo: networks for series");
        // f1: the new filters.
        var uhd = (await Lib.Items(new MediaQuery(MediaKind.Movie, uhd: true))).Total;
        True(uhd >= 1 && uhd < 38, "demo: 4K filters");
        True((await Lib.Items(new MediaQuery(MediaKind.Movie, audioLanguage: "eng"))).Items.Count > 0, "demo: a sound language");
        var ages = await Lib.AgeRatings(MediaKind.Movie);
        True(ages.Contains("CH-12"), "demo: the age ratings");
        True((await Lib.Items(new MediaQuery(MediaKind.Movie, ageRatings: new[] { "CH-12" }, limit: 100))).Items.All(i => i.AgeRating == "CH-12"),
            "demo: an age rating filters");
        Eq("demo", Lib.Account, "demo: its account");
    }

    /// <summary>Every title of [q], page by page (60 a page, like the overview asks).</summary>
    static async Task<List<MediaItem>> All(MediaQuery q)
    {
        var o = new List<MediaItem>();
        var start = 0;
        MediaPage p;
        do
        {
            p = await Lib.Items(q.With(start: start, limit: 60));
            o.AddRange(p.Items);
            start += 60;
        } while (start < p.Total);
        return o;
    }

    // theLetterJumpLandsOnTheFirstTitleOfTheLetter
    static async Task TheLetterJumpLandsOnTheFirstTitleOfTheLetter()
    {
        foreach (var kind in new[] { MediaKind.Movie, MediaKind.Series })
            foreach (var reversed in new[] { false, true })
            {
                var q = new MediaQuery(kind, MediaSort.Name, reversed: reversed);
                var list = await All(q);
                foreach (var letter in Letters.All)
                {
                    var bound = Letters.Bound(letter, reversed);
                    var i = bound == null ? 0 : Letters.Index((await Lib.Items(q.With(nameLessThan: bound, limit: 1))).Total, list.Count, reversed);
                    var first = list.FindIndex(m => Letters.Of(m.Title) == letter);
                    // No title with the letter: the jump lands where it would be (the next title on, or the end).
                    if (first >= 0) Eq(first, i, $"demo {kind} {(reversed ? "Z–A" : "A–Z")} {letter}");
                    else True(i >= 0 && i <= list.Count, $"demo {kind} {(reversed ? "Z–A" : "A–Z")} {letter}: in the list");
                }
            }
    }

    // sortsTurnRoundAndFiltersFilter
    static async Task SortsTurnRoundAndFiltersFilter()
    {
        var byName = (await All(new MediaQuery(MediaKind.Movie, MediaSort.Name))).Select(m => m.Id).ToList();
        Eq(string.Join(",", Enumerable.Reverse(byName)), string.Join(",", (await All(new MediaQuery(MediaKind.Movie, MediaSort.Name, reversed: true))).Select(m => m.Id)),
            "demo: names Z–A = A–Z turned round");
        var newest = await All(new MediaQuery(MediaKind.Movie, MediaSort.Added));
        True(newest.Zip(newest.Skip(1), (a, b) => a.AddedAt >= b.AddedAt).All(x => x), "demo: newest first");
        var oldest = await All(new MediaQuery(MediaKind.Movie, MediaSort.Added, reversed: true));
        True(oldest.Zip(oldest.Skip(1), (a, b) => a.AddedAt <= b.AddedAt).All(x => x), "demo: oldest first");
        var unwatched = await All(new MediaQuery(MediaKind.Series, unplayed: true));
        True(unwatched.Count > 0 && unwatched.All(m => !m.Played), "demo: unwatched series");
        var started = await All(new MediaQuery(MediaKind.Series, resumable: true));
        True(started.Count > 0 && started.All(m => m.Progress > 0f && !m.Played && m.UnplayedCount > 0), "demo: series being watched");
        var years = await Lib.Years(MediaKind.Movie);
        var year = years.First();
        True((await All(new MediaQuery(MediaKind.Movie, year: year))).All(m => m.Year == year), "demo: a year's movies");
        Eq(string.Join(",", years.OrderByDescending(y => y)), string.Join(",", years), "demo: years newest first");
        // A series has its seasons and a rating; some titles are new.
        var s = (await All(new MediaQuery(MediaKind.Series))).First(m => m.Title == "Aurora");
        Eq(3, s.SeasonCount, "demo: Aurora's seasons");
        True(s.Rating > 0f, "demo: Aurora's rating");
        True((await All(new MediaQuery(MediaKind.Movie))).Any(m => Clock.NowMs - m.AddedAt < 14 * 24 * 3600_000L), "demo: some movies are new");
    }

    // theAgentsSearchesAnswerLikeAServer
    static async Task TheAgentsSearchesAnswerLikeAServer()
    {
        // A text over movies and series together; filters on both kinds.
        var hits = await All(new MediaQuery(MediaKind.Other, search: "or"));
        True(hits.Count > 0 && hits.All(m => m.Title.IndexOf("or", StringComparison.OrdinalIgnoreCase) >= 0), "demo search: every hit matches");
        True(hits.Any(m => m.Kind == MediaKind.Movie) && hits.Any(m => m.Kind == MediaKind.Series), "demo search: movies and series");
        True((await All(new MediaQuery(MediaKind.Other, unplayed: true, genre: "Komödie"))).All(m => !m.Played && m.Genres.Contains("Komödie")),
            "demo search: filters on both kinds");
        // The last watched first; never watched at the end.
        var played = await All(new MediaQuery(MediaKind.Series, MediaSort.Played));
        Eq("Aurora", played.First().Title, "demo: the last watched series first");
        True(played.Zip(played.Skip(1), (a, b) => a.LastPlayedAt >= b.LastPlayedAt).All(x => x), "demo: last watched first");
        True((await Lib.ContinueWatching(1)).Single().LastPlayedAt > 0, "demo: continue watching was watched");
        // A season's episodes and the unwatched ones, as its episode list says.
        var aurora = played.First();
        var seasons = await Lib.Seasons(aurora.Id);
        foreach (var season in seasons)
        {
            var eps = await Lib.Episodes(aurora.Id, season.Id);
            Eq(eps.Count, season.EpisodeCount, "demo: " + season.Title + " episode count");
            Eq(eps.Count(e => !e.Played), season.UnplayedCount, "demo: " + season.Title + " unwatched");
        }
        Eq(aurora.UnplayedCount, seasons.Sum(x => x.UnplayedCount), "demo: Aurora's unwatched = its seasons'");
    }
}
