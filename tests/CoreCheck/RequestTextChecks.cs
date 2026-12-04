using System;
using Navi.Core;
using Navi.Pages;
using static Check;

/// <summary>
/// Requests' words (H2, s2/s3; src/Navi/Ui/Pages/RequestText.cs, linked into this project, Android's RequestText): the
/// states' chips, the seasons and moments of a request's line, a request's and a problem's state.
/// </summary>
static class RequestTextChecks
{
    static RequestTitle Title(Availability s, float progress = -1f, string libraryId = null, MediaKind kind = MediaKind.Series) =>
        new RequestTitle(kind, 7, "Aurora", 2024, status: s, progress: progress, libraryId: libraryId);

    static void Run()
    {
        // The chips (s2): a state dark, „+ Anfragen“ light with its ›.
        Eq("check", RequestText.ChipOf(Title(Availability.Available)).Icon, "requests: available ✓");
        Eq("half", RequestText.ChipOf(Title(Availability.Partial)).Icon, "requests: partial ◐");
        Eq("clock", RequestText.ChipOf(Title(Availability.Requested)).Icon, "requests: requested 🕓");
        Eq("clock", RequestText.ChipOf(Title(Availability.Processing)).Icon, "requests: processing without progress is asked");
        var loading = RequestText.ChipOf(Title(Availability.Processing, 0.45f));
        Eq("download", loading.Icon, "requests: a download ⤓");
        Eq(Strings.T("requests.status.loading", 45), loading.Label, "requests: its percent");
        True(RequestText.ChipOf(Title(Availability.Unknown)).Action, "requests: unknown is the action");
        True(!RequestText.ChipOf(Title(Availability.Available)).Action, "requests: a state is no action");
        Eq(100, RequestText.Percent(1.7f), "requests: percent clamped");

        // Seasons and moments of the lines (s3).
        Eq("", RequestText.Seasons(new int[0]), "requests: no seasons");
        Eq(Strings.T("requests.season", 2), RequestText.Seasons(new[] { 2 }), "requests: one season");
        Eq(Strings.T("requests.seasons_two", 3, 4), RequestText.Seasons(new[] { 3, 4 }), "requests: two seasons");
        Eq(Strings.T("requests.seasons", "1, 2", 3), RequestText.Seasons(new[] { 1, 2, 3 }), "requests: three seasons");
        long now = 1_800_000_000_000L;
        Eq("", RequestText.Moment(0, now), "requests: no time");
        Eq(Strings.T("requests.when.now"), RequestText.Moment(now - 30_000, now), "requests: just now");
        Eq(Strings.T("requests.when.minutes", 5L), RequestText.Moment(now - 5 * 60_000, now), "requests: minutes");
        Eq(Strings.T("requests.when.hours", 2L), RequestText.Moment(now - 2 * 3600_000, now), "requests: hours");
        Eq(Strings.T("time.yesterday"), RequestText.Since(now - 86_400_000L - 1000, now), "requests: since yesterday");

        // A request's state (s3): a download first by its bar; available with its link when the library has it.
        var dl = RequestText.StateOf(new MediaRequest(1, Title(Availability.Processing, 0.62f), progress: 0.62f, minutesLeft: 14), now);
        Eq("download", dl.Icon, "requests: downloading");
        Eq(0.62f, dl.Progress, "requests: the bar");
        var there = RequestText.StateOf(new MediaRequest(2, Title(Availability.Available, libraryId: "x"), state: RequestState.Completed), now);
        Eq("check", there.Icon, "requests: available");
        True(there.Link, "requests: available opens the library");
        Eq("clock", RequestText.StateOf(new MediaRequest(3, Title(Availability.Requested)), now).Icon, "requests: pending");
        Eq("remove", RequestText.StateOf(new MediaRequest(4, Title(Availability.Requested), state: RequestState.Declined), now).Icon, "requests: declined");
        Eq("search", RequestText.StateOf(new MediaRequest(5, Title(Availability.Requested), state: RequestState.Approved), now).Icon, "requests: approved, searching");
        var issue = RequestText.IssueStateOf(new MediaIssue(1, Title(Availability.Available), IssueKind.Audio, 2, 4, now - 120_000));
        Eq("warn", issue.Icon, "requests: a problem ⚠");
        Eq(Strings.T("requests.issue.audio") + " · " + Strings.T("requests.issue.open"), issue.Hint, "requests: its kind and state");
        Eq(Strings.T("requests.problem") + " · " + Strings.T("requests.issue.episode", 2, 4) + " · " + Strings.T("requests.reported", Strings.T("requests.when.minutes", 2L)),
            RequestText.IssueLine(new MediaIssue(1, Title(Availability.Available), IssueKind.Audio, 2, 4, now - 120_000), now), "requests: a problem's line");
    }
}
