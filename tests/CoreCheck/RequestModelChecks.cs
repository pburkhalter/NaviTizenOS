using System.Linq;
using Navi.Core;
using static Check;

/// <summary>The request service's models (Android's core/Requests.kt, f542272): keys, kinds, the "none" defaults.</summary>
static class RequestModelChecks
{
    static void Run()
    {
        var film = new RequestTitle(MediaKind.Movie, 603, "The Matrix", 1999);
        Eq("movie:603", film.Key, "request title: a film's key");
        Eq("tv:1399", new RequestTitle(MediaKind.Series, 1399, "Serie").Key, "request title: a series' key");
        Eq("tv:7", RequestTitle.KeyOf(MediaKind.Series, 7), "request title: KeyOf");
        Eq("Unknown|Unknown|-1|True|True", film.Status + "|" + film.Status4k + "|" + film.Progress + "|" + (film.LibraryId == null) + "|" + (film.Poster == null),
            "request title: unknown, nothing known of a download, not in the library");
        Eq("", new RequestTitle(MediaKind.Movie, 1, null).Title, "request title: a title never null");

        var req = new MediaRequest(5, film);
        Eq("0|Pending|-1|-1|0|False", req.Seasons.Count + "|" + req.State + "|" + req.Progress + "|" + req.MinutesLeft + "|" + req.AvailableAt + "|" + req.Is4k,
            "request: Android's defaults");
        var details = new RequestDetails(film);
        Eq("0|False|True|0", details.Seasons.Count + "|" + details.Can4k + "|" + details.Partial + "|" + details.MediaId, "details: Android's defaults");
        var issue = new MediaIssue(1, film, IssueKind.Audio);
        Eq("0|0|True", issue.Season + "|" + issue.Episode + "|" + issue.Open, "issue: the whole title, open");
        Eq(0L, new RequestSeason(1, 10, Availability.Partial).AirDate, "season: air date unknown");

        // The suggestion lists' kinds (Android's DiscoverList(kind)).
        Eq("|Movie|Series|Movie|Series", string.Join("|", new[] { DiscoverList.Trending, DiscoverList.PopularMovies, DiscoverList.PopularSeries,
            DiscoverList.UpcomingMovies, DiscoverList.UpcomingSeries }.Select(l => l.Kind()?.ToString() ?? "")), "discover: each list's kind");
        Eq("0|False", new DiscoverPage(null).Titles.Count + "|" + new DiscoverPage(null).HasMore, "discover page: empty");

        // A genre is a value (Android's data class).
        True(new RequestGenre(28, "Action", null, MediaKind.Movie).Equals(new RequestGenre(28, "Action", null, MediaKind.Movie)), "genre: a value");
        True(!new RequestGenre(28, "Action", null, MediaKind.Movie).Equals(new RequestGenre(28, "Action", null, MediaKind.Series)), "genre: the kind counts");

        // Seerr offers them (H2); its own plugin, not the demo's, while ui.demo is off.
        Eq("seerr", PluginRegistry.RealRequests()?.Id, "registry: the request service is Seerr's plugin");
    }
}
