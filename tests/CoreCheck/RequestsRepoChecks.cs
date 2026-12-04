using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static JfTest;
using static Navi.Core.Strings;

/// <summary>
/// H2 beside the Seerr plugin (SeerrChecks): Jellyfin approves another app's Quick Connect code and reads the TMDB number
/// (Android's ApproveLoginTest), the repository's words and the library's view of a title („What the library has is there,
/// whatever Seerr says“, Android 67e271a), and the demo's request service.
/// </summary>
static class RequestsRepoChecks
{
    static async Task RunAsync()
    {
        await JellyfinApprovesWithTheActiveLogin();
        TheTmdbNumberComesFromTheProviderIds();
        TheLibraryWinsOverTheService();
        TheWords();
        await TheDemo();
    }

    static async Task JellyfinApprovesWithTheActiveLogin()
    {
        var server = new FakeServer().OnBody("POST", "/QuickConnect/Authorize", "true");
        var p = Plugin(server);
        True(await p.ApproveLogin("123456"), "jf approve: the code approved");
        var r = server.Only("POST", "/QuickConnect/Authorize");
        Eq("123456", r.Param("code"), "jf approve: the code");
        Eq(USER, r.Param("userId"), "jf approve: the active account");
        True(r.Headers["Authorization"].EndsWith("Token=\"" + TOKEN + "\"", StringComparison.Ordinal), "jf approve: with the account's login");
        // Not a code: nothing is asked.
        True(!await p.ApproveLogin("12 34&x=1"), "jf approve: not a code");
        Eq(1, server.Requests.Count(x => x.Path == "/QuickConnect/Authorize"), "jf approve: not asked for a non-code");
        True(!await Plugin(new FakeServer().OnBody("POST", "/QuickConnect/Authorize", "false")).ApproveLogin("123456"), "jf approve: refused");
    }

    static void TheTmdbNumberComesFromTheProviderIds()
    {
        var o = "{\"Items\":[{\"Id\":\"" + new string('a', 32) + "\",\"Name\":\"X\",\"Type\":\"Movie\",\"ProviderIds\":{\"Tmdb\":\"603\",\"Imdb\":\"tt0133093\"}}]}";
        Eq(603, JfParse.Items(o, BASE).Single().TmdbId, "jf: the TMDB number");
        Eq(0, JfParse.Items("{\"Items\":[{\"Id\":\"" + new string('b', 32) + "\",\"Name\":\"Y\",\"Type\":\"Movie\"}]}", BASE).Single().TmdbId, "jf: none");
        True(JfApi.DetailFields.Contains("ProviderIds"), "jf: the details ask for the provider ids");
    }

    static void TheLibraryWinsOverTheService()
    {
        const long Now = 1_790_000_000_000L;
        var series = new RequestTitle(MediaKind.Series, 7, "Still Water", status: Availability.Partial, libraryId: "s2");
        var d = new RequestDetails(series, new[]
        {
            new RequestSeason(1, 6, Availability.Available, Now - 400 * 86_400_000L),
            new RequestSeason(2, 6, Availability.Unknown, Now - 300 * 86_400_000L),
            new RequestSeason(3, 6, Availability.Unknown, Now + 30 * 86_400_000L),
        });
        // The library has seasons 1 and 2; Seerr has not seen season 2 yet; season 3 airs later.
        var v = RequestsRepo.LibraryView(d, new HashSet<int> { 1, 2 }, Now);
        Eq("Available,Available,Unknown", string.Join(",", v.Seasons.Select(s => s.Status)), "library view: the library's seasons are there");
        Eq(Availability.Available, v.Title.Status, "library view: nothing aired is missing");
        Eq("3", string.Join(",", RequestsRepo.MissingSeasons(v, new HashSet<int> { 1, 2 }).Select(s => s.Number)), "library view: only the coming season is missing");
        var lacking = RequestsRepo.LibraryView(d, new HashSet<int> { 1 }, Now);
        Eq(Availability.Partial, lacking.Title.Status, "library view: an aired season missing → partly");
        var film = RequestsRepo.LibraryView(new RequestDetails(new RequestTitle(MediaKind.Movie, 8, "Morgenrot", status: Availability.Unknown)), null, Now);
        Eq(Availability.Available, film.Title.Status, "library view: a library film is available whatever Seerr says");
    }

    static void TheWords()
    {
        var t = new RequestTitle(MediaKind.Movie, 1, "A", status: Availability.Processing);
        True(RequestsRepo.Running(new MediaRequest(1, t, state: RequestState.Approved)), "words: approved and downloading runs");
        True(!RequestsRepo.Running(new MediaRequest(1, t, state: RequestState.Declined)), "words: declined does not run");
        True(RequestsRepo.Failed(new MediaRequest(1, t, state: RequestState.Failed)), "words: failed");
        True(!RequestsRepo.Running(new MediaRequest(1, new RequestTitle(MediaKind.Movie, 1, "A", status: Availability.Available), state: RequestState.Completed)),
            "words: available is done");
        True(RequestsRepo.Requestable(new RequestTitle(MediaKind.Series, 1, "A", status: Availability.Partial)), "words: a partial series can be asked for");
        True(!RequestsRepo.Requestable(t), "words: under way is not asked again");
    }

    /// <summary>Android's DemoRequests: the library's titles with their TMDB numbers, a request that comes and stays, a report.</summary>
    static async Task TheDemo()
    {
        var demo = DemoRequests.Instance;
        True(demo.Status().Ready, "demo requests: ready");
        var morgenrot = (await demo.Search("Morgenrot")).Single();
        Eq(10_003, morgenrot.TmdbId, "demo requests: a library film's made-up TMDB number");
        Eq(Availability.Available, morgenrot.Status, "demo requests: a library film is available");
        Eq("m3", morgenrot.LibraryId, "demo requests: its library item");
        var trending = await demo.Discover(DiscoverList.Trending);
        Eq(8, trending.Titles.Count, "demo requests: s1's trending row");
        Eq(0, (await demo.Discover(DiscoverList.Trending, page: 2)).Titles.Count, "demo requests: one page");
        Eq(4, (await demo.Genres(MediaKind.Movie)).Count, "demo requests: four genres");
        var aurora = await demo.Details(MediaKind.Series, 20_000);
        True(aurora.Seasons.Last().Status == Availability.Unknown && aurora.Seasons.Last().AirDate > aurora.Seasons.First().AirDate, "demo requests: Aurora's coming season");
        var before = (await demo.MyRequests()).Count;
        Eq(null, await demo.Request(MediaKind.Movie, 30_003, null, false), "demo requests: Nordwärts requested");
        Eq(T("demo.requests.exists"), await demo.Request(MediaKind.Movie, 30_003, null, false), "demo requests: requested already");
        Eq(Availability.Processing, (await demo.Details(MediaKind.Movie, 30_003)).Title.Status, "demo requests: on its way");
        Eq(before + 1, (await demo.MyRequests()).Count, "demo requests: in the list");
        Eq(T("demo.requests.unknown"), await demo.Request(MediaKind.Movie, 1, null, false), "demo requests: an unknown title");
        Eq(null, await demo.ReportIssue(MediaKind.Series, 20_000, IssueKind.Video, 1, 2, "x"), "demo requests: a problem reported");
        Eq(IssueKind.Video, (await demo.MyIssues())[0].Kind, "demo requests: the newest problem first");
    }
}
