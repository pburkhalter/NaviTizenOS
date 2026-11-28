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
            Eq(eps.Count(e => e.Progress < 1f), season.UnplayedCount, "demo: " + season.Title + " unwatched");
        }
        Eq(aurora.UnplayedCount, seasons.Sum(x => x.UnplayedCount), "demo: Aurora's unwatched = its seasons'");
    }
}
