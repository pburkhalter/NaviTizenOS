using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Summary;
using static Check;

/// <summary>
/// Start's Filme and Serien cards (Android 123ef79's SectionSummary) and the full-screen Start's data (Android d9e6c57's
/// SpotlightSummaries with resumeRank) on the bench's fake library; MediaRepo.Listen tells them when the answers changed.
/// </summary>
static class SectionSummaryChecks
{
    /// <summary>After RegistryChecks: the registry and its config must be there.</summary>
    const int Order = 1;

    static DestinationSummary Load(ContentBench b, ISummarySource s, string what)
    {
        DestinationSummary got = null;
        bool done = false, failed = false;
        s.Load((x, f) => { got = x; failed = f; done = true; });
        b.Pump(() => done, what + ": loaded");
        Eq(false, failed, what + ": not failed");
        return got;
    }

    static void Run()
    {
        using (var b = new ContentBench())
        {
            if (!b.Ready) return;
            True(Summaries.Source("movies") is SectionSummary m && m.Kind == MediaKind.Movie, "summary movies: a section card");
            True(Summaries.Source("series") is SectionSummary s && s.Kind == MediaKind.Series, "summary series: a section card");

            // Filme: the film to continue (the row's first), its time left and bar, „Weiterschauen ›“ resumes it.
            var movies = Load(b, Summaries.Source("movies"), "summary movies");
            Eq(Strings.T("start.card.movies.resume"), movies?.Status, "summary movies: continue");
            Eq("Titel 1", movies?.Title, "summary movies: the film");
            Eq(Strings.T("remaining", Strings.T("runtime.m", 30)), movies?.Detail, "summary movies: the time left");
            Eq(0.4f, movies?.Progress, "summary movies: its bar");
            Eq("https://img.invalid/m1/Backdrop/480", movies?.Image, "summary movies: the backdrop");
            Eq(WatchSummary.Resume + "m1", movies?.Actions.Single().Id, "summary movies: resumes");
            Eq(Strings.T("start.card.section.resume"), movies?.Actions.Single().Label, "summary movies: „Weiterschauen“");

            // Serien: the next episode of „Als Nächstes“.
            var series = Load(b, Summaries.Source("series"), "summary series");
            Eq(Strings.T("start.card.series.next"), series?.Status, "summary series: next episode");
            Eq("Die Serie", series?.Title, "summary series: the series");
            Eq(WatchSummary.Resume + "e1", series?.Actions.Single().Id, "summary series: plays the episode");

            // The full-screen Start: what was watched last leads, with its place in „Weiterschauen“.
            var fm = Load(b, SpotlightSummaries.Source("movies"), "spotlight movies");
            Eq("Der Film", fm?.Title, "spotlight movies: the film watched last");
            Eq(0, fm?.ResumeRank, "spotlight movies: first in Weiterschauen");
            Eq(Strings.T("start.fullscreen.movie"), fm?.Status, "spotlight movies: status");
            Eq(WatchSummary.Resume + "m1", fm?.Actions.Single().Id, "spotlight movies: resumes");
            Eq("https://img.invalid/m1/Backdrop/1920", fm?.Image, "spotlight movies: the large backdrop");
            var fs = Load(b, SpotlightSummaries.Source("series"), "spotlight series");
            Eq(1, fs?.ResumeRank, "spotlight series: the episode second in Weiterschauen");
            Eq(WatchSummary.Resume + "e1", fs?.Actions.Single().Id, "spotlight series: resumes the episode");
            Eq(null, SpotlightSummaries.Source("settings"), "spotlight: nothing for settings");
            True(SpotlightSummaries.StartsAtBeginning(SpotlightSummaries.Play + "m2"), "spotlight: play from the start");
            Eq("m2", SpotlightSummaries.StartingItem(SpotlightSummaries.Play + "m2"), "spotlight: the item it plays");
            Eq(int.MaxValue, movies?.ResumeRank, "a live card has no rank");

            // Nothing to continue: the newest, „Ansehen ›“ opens its details.
            var lib = (FakeLibrary)b.Demo.Library;
            var keep = lib.Resume;
            lib.Resume = new System.Collections.Generic.List<MediaItem>();
            MediaRepo.Trim();
            var fresh = Load(b, SpotlightSummaries.Source("movies"), "spotlight movies without resume");
            Eq(int.MaxValue, fresh?.ResumeRank, "spotlight movies: no rank without one to continue");
            lib.Resume = keep;

            // MediaRepo.Listen: another profile (or playback) tells the cards; disposed, nothing more.
            int told = 0;
            var l = Summaries.Source("movies").Watch(() => told++);
            MediaRepo.AccountChanged();
            Eq(1, told, "listen: an account change tells the card");
            l.Dispose();
            MediaRepo.AccountChanged();
            Eq(1, told, "listen: not after disposing");
            MediaRepo.Trim();
        }
    }
}
