using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using static Check;

/// <summary>
/// The bell (owner 2026-12-04; Android's NotificationsTest, 1f2ae65, case by case): what a profile keeps, what counts as
/// unread, what „Alle löschen“ does, the words; Tizen's shared file (the UI writes, the service's API reads and clears)
/// and the probes of the services. The checks' texts are English.
/// </summary>
static class NotificationsChecks
{
    const long Day = 24 * 3600_000L;
    const long T0 = 1_790_000_000_000L;

    static MediaRequest Req(int id, string title, bool mine = true, long at = 0L, MediaKind kind = MediaKind.Movie, IReadOnlyList<int> seasons = null) =>
        new MediaRequest(id, new RequestTitle(kind, 100 + id, title, status: Availability.Available, libraryId: "lib" + id), seasons,
            availableAt: at, requestedBy: mine ? "Me" : "Leo", requesterAccount: mine ? "me" : "leo", mine: mine);

    static string Titles(IEnumerable<NotifyEntry> e) => string.Join(",", e.Select(x => x.Title));

    static async Task RunAsync()
    {
        TheFirstSyncTakesWhatIsThereAsKnown();
        ATimeIsNeverBeforeTheBaselineNorAfterNow();
        OtherPeoplesTitlesShowOnlyUnderAllAndNeverCountAsUnread();
        EveryonesOldRequestsDoNotFloodWhenTheRightComesLater();
        OpeningReadsClearingKeepsThemSeenAndProblemsStay();
        EntriesAreKeptThirtyDays();
        TheFileKeepsEveryProfileApart();
        TheWords();
        TheSharedFile();
        await TheProbes();
    }

    static void TheFirstSyncTakesWhatIsThereAsKnown()
    {
        var p = new ProfileNotes();
        True(NotifyModel.Merge(p, new[] { Req(1, "Old"), Req(2, "Older") }, T0, everyone: false), "bell: the first sync changes the notes");
        Eq(0, p.Entries.Count, "bell: the first sync makes no entries");
        Eq(T0, p.BaselineAt, "bell: the baseline's time");
        // The next poll: only what came since.
        NotifyModel.Merge(p, new[] { Req(3, "Sternenpfad", at: T0 + 60_000), Req(1, "Old") }, T0 + 300_000, everyone: false);
        Eq("Sternenpfad", Titles(p.Entries), "bell: only what came since the baseline");
        Eq(T0 + 60_000, p.Entries[0].At, "bell: dated when it got there");
        Eq(1, NotifyModel.Unread(p, new ServiceProblem[0]), "bell: one unread");
        // Seen once, never twice.
        True(!NotifyModel.Merge(p, new[] { Req(3, "Sternenpfad") }, T0 + 600_000, everyone: false), "bell: a seen request changes nothing");
        Eq(1, p.Entries.Count, "bell: seen once, never twice");
    }

    static void ATimeIsNeverBeforeTheBaselineNorAfterNow()
    {
        Eq(T0, NotifyModel.Dated(T0 - 400 * Day, T0, T0 + 1000), "bell: not before the baseline");
        Eq(T0 + 1000, NotifyModel.Dated(T0 + 99 * Day, T0, T0 + 1000), "bell: not after now");
        Eq(T0 + 1000, NotifyModel.Dated(0L, T0, T0 + 1000), "bell: unknown is now");
        Eq(T0 + 500, NotifyModel.Dated(T0 + 500, T0, T0 + 1000), "bell: in between as it is");
    }

    static void OtherPeoplesTitlesShowOnlyUnderAllAndNeverCountAsUnread()
    {
        var p = new ProfileNotes();
        NotifyModel.Merge(p, new MediaRequest[0], T0, everyone: true);
        NotifyModel.Merge(p, new[] { Req(5, "Mine", at: T0 + 10), Req(6, "Leo's", mine: false, at: T0 + 20) }, T0 + 100, everyone: true);
        Eq(1, NotifyModel.Unread(p, new ServiceProblem[0]), "bell: other people's never count");
        Eq("Mine", Titles(NotifyModel.Shown(p, NotifyFilter.Mine, seesAll: true)), "bell: Meine");
        Eq("Leo's,Mine", Titles(NotifyModel.Shown(p, NotifyFilter.All, seesAll: true)), "bell: Alle, the newest first");
        // „Alle“ without the right to see everyone's is the profile's own.
        Eq("Mine", Titles(NotifyModel.Shown(p, NotifyFilter.All, seesAll: false)), "bell: Alle without the right");
    }

    static void EveryonesOldRequestsDoNotFloodWhenTheRightComesLater()
    {
        var p = new ProfileNotes();
        NotifyModel.Merge(p, new[] { Req(1, "Mine") }, T0, everyone: false);
        NotifyModel.Merge(p, new[] { Req(1, "Mine"), Req(7, "Leo's old", mine: false), Req(8, "New of mine") }, T0 + 100, everyone: true);
        Eq("New of mine", Titles(p.Entries), "bell: everyone's old requests stay quiet");
        NotifyModel.Merge(p, new[] { Req(9, "Leo's new", mine: false) }, T0 + 200, everyone: true);
        Eq(2, p.Entries.Count, "bell: everyone's new ones come");
    }

    static void OpeningReadsClearingKeepsThemSeenAndProblemsStay()
    {
        var p = new ProfileNotes();
        NotifyModel.Merge(p, new MediaRequest[0], T0, everyone: false);
        NotifyModel.Merge(p, new[] { Req(3, "A"), Req(4, "B") }, T0 + 10, everyone: false);
        var down = new List<ServiceProblem> { new ServiceProblem("homeassistant", ProblemKind.Unreachable, "Home Assistant", "Home", since: T0 + 5) };
        Eq(3, NotifyModel.Unread(p, down), "bell: titles and a problem unread");
        NotifyModel.MarkRead(p, T0 + 20);
        Eq(0, NotifyModel.Unread(p, down), "bell: opening reads everything");
        // A problem that came after the list was opened is unread again.
        Eq(1, NotifyModel.Unread(p, down.Concat(new[] { new ServiceProblem("spotify", ProblemKind.Login, "Spotify", "Music", since: T0 + 30) }).ToList()),
            "bell: a newer problem is unread");
        Eq(2, NotifyModel.Clear(p), "bell: clear says how many");
        Eq(0, p.Entries.Count, "bell: cleared");
        NotifyModel.Merge(p, new[] { Req(3, "A") }, T0 + 40, everyone: false);
        Eq(0, p.Entries.Count, "bell: a cleared title never comes back");
    }

    static void EntriesAreKeptThirtyDays()
    {
        var p = new ProfileNotes();
        NotifyModel.Merge(p, new MediaRequest[0], T0, everyone: false);
        NotifyModel.Merge(p, new[] { Req(3, "A", at: T0 + 1) }, T0 + 1, everyone: false);
        True(!NotifyModel.Prune(p, T0 + 29 * Day), "bell: kept 29 days");
        True(NotifyModel.Prune(p, T0 + 31 * Day), "bell: gone after 30 days");
        Eq(0, p.Entries.Count, "bell: pruned");
    }

    static void TheFileKeepsEveryProfileApart()
    {
        var f = new NotesFile();
        var a = f.Notes("acc-a");
        NotifyModel.Merge(a, new[] { Req(1, "X") }, T0, false);
        a.Filter = NotifyFilter.All;
        NotifyModel.Merge(a, new[] { Req(2, "Hochland", kind: MediaKind.Series, seasons: new[] { 2 }) }, T0 + 5, false);
        f.Notes("acc-b");
        NotifyModel.ApplyProblems(f, new[] { new ServiceProblem("homeassistant", ProblemKind.Unreachable, "Home Assistant", "Zuhause", 0) }, T0);
        var back = NotifyModel.FromJson(Json.Parse(Json.Write(NotifyModel.ToJson(f))));
        Eq("acc-a,acc-b", string.Join(",", back.Profiles.Keys.OrderBy(k => k)), "bell file: every profile");
        var b = back.Profiles["acc-a"];
        Eq(NotifyFilter.All, b.Filter, "bell file: the filter");
        Eq("1,2", string.Join(",", b.Seen.OrderBy(x => x)), "bell file: what was seen");
        Eq("2", string.Join(",", b.Entries[0].Seasons), "bell file: the seasons");
        Eq("lib2", b.Entries[0].LibraryId, "bell file: the library's item");
        Eq(MediaKind.Series, b.Entries[0].Kind, "bell file: the kind");
        Eq(T0, back.ProblemSince["homeassistant"], "bell file: a problem's time");
        Eq("homeassistant|Zuhause|" + T0, back.Problems.Select(x => x.Id + "|" + x.Area + "|" + x.Since).Single(), "bell file (Tizen): the problems for the API");
        // A broken file is a fresh bell, never a failure.
        Eq(0, NotifyModel.FromJson(Json.Parse("{\"profiles\":{\"x\":\"nope\"},\"down\":[{\"id\":\"y\"}]}")).Profiles.Count, "bell file: broken parts left out");
        // A problem keeps its first time; one that is back goes.
        NotifyModel.ApplyProblems(f, new[] { new ServiceProblem("homeassistant", ProblemKind.Unreachable, "Home Assistant", "Zuhause", 0) }, T0 + 99);
        Eq(T0, f.Problems[0].Since, "bell: a problem keeps its first time");
        True(NotifyModel.ApplyProblems(f, new ServiceProblem[0], T0 + 200), "bell: a service back changes the list");
        Eq(0, f.ProblemSince.Count, "bell: its time goes");
    }

    static void TheWords()
    {
        var e = NotifyModel.EntryOf(Req(2, "Hochland", kind: MediaKind.Series, seasons: new[] { 2 }), T0);
        Eq("Hochland · Season 2 is available.", NotifyText.Title(e), "bell words: a season");
        Eq("Sternenpfad is available.", NotifyText.Title(NotifyModel.EntryOf(Req(3, "Sternenpfad"), T0)), "bell words: a film");
        Eq("Series · requested by you · 12 min ago", NotifyText.Line(e, _ => null, T0 + 12 * 60_000), "bell words: the line");
        var leo = NotifyModel.EntryOf(Req(4, "Nebel", mine: false), T0);
        Eq("requested by Leo", NotifyText.By(leo, _ => null), "bell words: the service's name");
        Eq("requested by Leonie", NotifyText.By(leo, a => a == "leo" ? "Leonie" : null), "bell words: the profile's name");
        Eq("just now", NotifyText.Ago(T0, T0 + 10_000), "bell words: just now");
        Eq("Media library unreachable", NotifyText.Title(new ServiceProblem("jellyfin", ProblemKind.Unreachable, "Jellyfin", "Watch", T0, library: true)),
            "bell words: the library");
        var login = new ServiceProblem("spotify", ProblemKind.Login, "Spotify", "Music", T0, setupRoute: "setup:spotify");
        Eq("Spotify sign-in expired", NotifyText.Title(login), "bell words: a login");
        Eq("Set up ›", NotifyText.Action(login), "bell words: a login's action");
        Eq("Try again", NotifyText.Action(new ServiceProblem("homeassistant", ProblemKind.Unreachable, "Home Assistant", "Home", T0)), "bell words: retry");
        Eq("Music · since yesterday", NotifyText.Line(login, T0 + Day), "bell words: since yesterday");
    }

    /// <summary>Tizen: the UI writes the file, the service's API reads it and clears a profile's titles under the same lock.</summary>
    static void TheSharedFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "navi-bell-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Navi.Core.Content.Notifications.PathIn(dir);
            Eq(0, Navi.Core.Content.Notifications.Read(path).Profiles.Count, "bell store: no file is a fresh bell");
            Navi.Core.Content.Notifications.Update(path, f =>
            {
                var p = f.Notes("acc");
                NotifyModel.Merge(p, new MediaRequest[0], T0, false);
                NotifyModel.Merge(p, new[] { Req(3, "A"), Req(4, "B", mine: false) }, T0 + 10, false);
                p.SeesAll = true;
                return true;
            });
            var s = Navi.Core.Content.Notifications.SnapshotOf(Navi.Core.Content.Notifications.Read(path), "acc");
            Eq("2|1|True|A", s.Total + "|" + s.Unread + "|" + s.SeesAll + "|" + Titles(s.Available), "bell store: the snapshot (Meine)");
            Eq(2, s.All.Count, "bell store: every title for the API");
            Eq(2, Navi.Core.Content.Notifications.ClearIn(path, "acc"), "bell store: the API clears");
            Eq(0, Navi.Core.Content.Notifications.ClearIn(path, "nobody"), "bell store: an unknown profile has nothing");
            var after = Navi.Core.Content.Notifications.Read(path).Profiles["acc"];
            Eq("0|2", after.Entries.Count + "|" + after.Seen.Count, "bell store: cleared, still seen");
            // A file that does not parse is kept aside, never written over.
            File.WriteAllText(path, "{broken");
            Eq(0, Navi.Core.Content.Notifications.Read(path).Profiles.Count, "bell store: a broken file is a fresh bell");
            True(Directory.GetFiles(dir, Navi.Core.Content.Notifications.FileName + ".bad-*").Length == 1, "bell store: the broken file kept aside");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>„Dienste“: what is known without the network is a problem; an address only when it gives no answer at all.</summary>
    static async Task TheProbes()
    {
        var probes = new[]
        {
            new ServiceProblems.Probe("spotify", ProblemKind.Login, "Spotify", "Music", "setup:spotify"),
            new ServiceProblems.Probe("jellyfin", null, "Jellyfin", "Watch", null, "http://jf.test", library: true),
            new ServiceProblems.Probe("homeassistant", null, "Home Assistant", "Home", null, "http://ha.test"),
        };
        var down = await ServiceProblems.Check(probes, url => Task.FromResult(url.Contains("ha.")));
        Eq("spotify,jellyfin", string.Join(",", down.Select(d => d.Id)), "bell probes: a login and an unreachable library");
        True(!ServiceProblems.Unreachable(new System.Security.Authentication.AuthenticationException("x")), "bell probes: a refused TLS is an answer");
        True(ServiceProblems.Unreachable(new IOException("x", new System.Net.Sockets.SocketException(61))), "bell probes: a refused connection is none");
        // A closed port: no answer at all.
        True(!await ServiceProblems.Reachable("http://127.0.0.1:9"), "bell probes: a closed port is down");
    }
}
