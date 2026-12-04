using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Content
{
    // The bell's data (owner 2026-12-04, docs/design/benachrichtigungen; Android's content/NotificationsModel.kt, 1f2ae65):
    // what Notifications keeps per Navi profile and how it changes. Plain objects and rules only (no Tizen, no service), so
    // CoreCheck checks them.

    /// <summary>The list's filter: the profile's own titles, or everyone's (only where the request login may see them).</summary>
    public enum NotifyFilter { Mine, All }

    public static class NotifyFilters
    {
        public static string Id(this NotifyFilter f) => f == NotifyFilter.All ? "all" : "mine";
        public static NotifyFilter Of(string id) => id == "all" ? NotifyFilter.All : NotifyFilter.Mine;
    }

    /// <summary>
    /// A requested title that is in the library now („Jetzt verfügbar“): [RequestId] the request service's number, the
    /// title's [Kind], TMDB number, name, [Seasons] asked for (a series' part), [Poster], the library's [LibraryId] (null:
    /// not known yet), who asked ([RequestedBy], [RequesterAccount], [Mine]: the profile's own), [At] when Navi saw it there
    /// (ms), [Read] once the list was opened.
    /// </summary>
    public sealed class NotifyEntry
    {
        public int RequestId { get; }
        public MediaKind Kind { get; }
        public int TmdbId { get; }
        public string Title { get; }
        public IReadOnlyList<int> Seasons { get; }
        public string Poster { get; }
        public string LibraryId { get; }
        public string RequestedBy { get; }
        public string RequesterAccount { get; }
        public bool Mine { get; }
        public long At { get; }
        public bool Read { get; set; }

        public NotifyEntry(int requestId, MediaKind kind, int tmdbId, string title, IReadOnlyList<int> seasons = null, string poster = null,
            string libraryId = null, string requestedBy = "", string requesterAccount = "", bool mine = true, long at = 0L, bool read = false)
        {
            RequestId = requestId; Kind = kind; TmdbId = tmdbId; Title = title ?? ""; Seasons = seasons ?? new int[0]; Poster = poster;
            LibraryId = libraryId; RequestedBy = requestedBy ?? ""; RequesterAccount = requesterAccount ?? ""; Mine = mine; At = at; Read = read;
        }
    }

    /// <summary>What is wrong with a service: no answer at all, a login that ran out, the remote access cut off while signed in.</summary>
    public enum ProblemKind { Unreachable, Login, Disconnected }

    public static class ProblemKinds
    {
        public static string Id(this ProblemKind k) => k == ProblemKind.Login ? "login" : k == ProblemKind.Disconnected ? "disconnected" : "unreachable";
        public static ProblemKind Of(string id) => id == "login" ? ProblemKind.Login : id == "disconnected" ? ProblemKind.Disconnected : ProblemKind.Unreachable;
    }

    /// <summary>
    /// A problem of a configured service („Dienste“): [Id] its plugin, [Service] its name, [Area] the part of Navi it serves
    /// (UI words: „Zuhause“), [Library] whether it is the media library (its own wording), [Since] when Navi first saw it
    /// (ms), [SetupRoute] where „Einrichten ›“ leads (a login).
    /// </summary>
    public sealed class ServiceProblem
    {
        public string Id { get; }
        public ProblemKind Kind { get; }
        public string Service { get; }
        public string Area { get; }
        public long Since { get; }
        public string SetupRoute { get; }
        public bool Library { get; }

        public ServiceProblem(string id, ProblemKind kind, string service, string area, long since, string setupRoute = null, bool library = false)
        { Id = id; Kind = kind; Service = service ?? ""; Area = area ?? ""; Since = since; SetupRoute = setupRoute; Library = library; }
    }

    /// <summary>
    /// One profile's bell: [BaselineAt] the first sync (0: none yet; what was available then is taken as known, no flood of
    /// old titles), [BaselineAll] everyone's requests taken as known too, [Seen] the request numbers handled (an entry made,
    /// or known at the baseline; cleared entries stay seen), [Entries] („Jetzt verfügbar“), the chosen [Filter], [ReadAt]
    /// when the list was last opened (a problem since then is unread). Tizen: [SeesAll] the last poll's answer (the
    /// service's API reads it from the file; Android keeps it in memory).
    /// </summary>
    public sealed class ProfileNotes
    {
        public long BaselineAt;
        public bool BaselineAll;
        /// <summary>In the order they were seen (the oldest go first beyond <see cref="NotifyModel.MaxSeen"/>).</summary>
        public readonly List<int> SeenOrder = new List<int>();
        public readonly HashSet<int> Seen = new HashSet<int>();
        public readonly List<NotifyEntry> Entries = new List<NotifyEntry>();
        public NotifyFilter Filter = NotifyFilter.Mine;
        public long ReadAt;
        public bool SeesAll;

        public void See(int id)
        {
            if (Seen.Add(id)) SeenOrder.Add(id);
        }
    }

    /// <summary>
    /// Everything of the bell in <c>data/notifications.json</c> (Tizen: the UI app polls and writes it, the service's API
    /// reads and clears it; <see cref="Notifications"/>): every profile's notes, when each current problem was first seen,
    /// and (Tizen) the problems themselves as last polled.
    /// </summary>
    public sealed class NotesFile
    {
        public readonly Dictionary<string, ProfileNotes> Profiles = new Dictionary<string, ProfileNotes>();
        public readonly Dictionary<string, long> ProblemSince = new Dictionary<string, long>();
        public List<ServiceProblem> Problems = new List<ServiceProblem>();

        public ProfileNotes Notes(string profile)
        {
            if (!Profiles.TryGetValue(profile, out var p)) Profiles[profile] = p = new ProfileNotes();
            return p;
        }
    }

    public static class NotifyModel
    {
        /// <summary>Entries are kept 30 days per profile (owner 2026-12-04).</summary>
        public const long KeepMs = 30L * 24 * 3600_000L;
        public const int MaxEntries = 100;
        public const int MaxSeen = 1000;

        /// <summary>
        /// The requests in the library now ([fetched], [everyone]: other people's among them) into [p] at [now]: the first
        /// sync only notes them; later, each request not seen yet becomes an entry, dated when it got there (not before the
        /// baseline, not after now). True when something changed.
        /// </summary>
        public static bool Merge(ProfileNotes p, IEnumerable<MediaRequest> fetched, long now, bool everyone)
        {
            if (p.BaselineAt == 0L)
            {
                foreach (var r in fetched) p.See(r.Id);
                p.BaselineAt = now;
                p.BaselineAll = everyone;
                TrimSeen(p);
                return true;
            }
            bool changed = false;
            bool quietOthers = everyone && !p.BaselineAll;
            foreach (var r in fetched)
            {
                if (p.Seen.Contains(r.Id)) continue;
                p.See(r.Id);
                changed = true;
                if (quietOthers && !r.Mine) continue;
                p.Entries.Add(EntryOf(r, Dated(r.AvailableAt, p.BaselineAt, now)));
            }
            if (everyone && !p.BaselineAll) { p.BaselineAll = true; changed = true; }
            TrimSeen(p);
            return Prune(p, now) || changed;
        }

        /// <summary>[availableAt] within [baselineAt] … [now]; [now] when unknown.</summary>
        public static long Dated(long availableAt, long baselineAt, long now) =>
            availableAt <= 0L ? now : Math.Max(Math.Min(availableAt, now), Math.Min(baselineAt, now));

        public static NotifyEntry EntryOf(MediaRequest r, long at) => new NotifyEntry(
            r.Id, r.Title.Kind, r.Title.TmdbId, r.Title.Title, r.Title.Kind == MediaKind.Series ? r.Seasons : null,
            r.Title.Poster, r.Title.LibraryId, r.RequestedBy, r.RequesterAccount, r.Mine, at);

        static void TrimSeen(ProfileNotes p)
        {
            int over = p.SeenOrder.Count - MaxSeen;
            if (over <= 0) return;
            foreach (var id in p.SeenOrder.Take(over)) p.Seen.Remove(id);
            p.SeenOrder.RemoveRange(0, over);
        }

        /// <summary>Entries older than <see cref="KeepMs"/> go, and beyond <see cref="MaxEntries"/> the oldest. True when any went.</summary>
        public static bool Prune(ProfileNotes p, long now)
        {
            int before = p.Entries.Count;
            p.Entries.RemoveAll(e => now - e.At > KeepMs);
            if (p.Entries.Count > MaxEntries)
            {
                var keep = p.Entries.OrderByDescending(e => e.At).Take(MaxEntries).ToList();
                p.Entries.Clear();
                p.Entries.AddRange(keep);
            }
            return p.Entries.Count != before;
        }

        /// <summary>The bell's dot: the profile's own unread titles (other people's never count) and problems since the list was opened.</summary>
        public static int Unread(ProfileNotes p, IReadOnlyList<ServiceProblem> problems) =>
            p.Entries.Count(e => e.Mine && !e.Read) + (problems ?? new ServiceProblem[0]).Count(x => x.Since > p.ReadAt);

        /// <summary>The titles the list shows for [filter] (everyone's only when [seesAll]), the newest first.</summary>
        public static List<NotifyEntry> Shown(ProfileNotes p, NotifyFilter filter, bool seesAll) =>
            (filter == NotifyFilter.All && seesAll ? p.Entries : p.Entries.Where(e => e.Mine)).OrderByDescending(e => e.At).ToList();

        /// <summary>The list was opened at [now]: everything in it is read.</summary>
        public static bool MarkRead(ProfileNotes p, long now)
        {
            bool changed = p.Entries.Any(e => !e.Read) || p.ReadAt < now;
            foreach (var e in p.Entries) e.Read = true;
            p.ReadAt = now;
            return changed;
        }

        /// <summary>„Alle löschen“: every title of the profile goes (they stay seen, so they never come back); problems stay.</summary>
        public static int Clear(ProfileNotes p)
        {
            int n = p.Entries.Count;
            p.Entries.Clear();
            return n;
        }

        /// <summary>
        /// The services that are down now ([down], found at [now]) into [file]: each keeps the time it was first seen (Android's
        /// problemSince), one that is back goes. True when the list changed.
        /// </summary>
        public static bool ApplyProblems(NotesFile file, IReadOnlyList<ServiceProblem> down, long now)
        {
            var ids = new HashSet<string>(down.Select(d => d.Id));
            foreach (var gone in file.ProblemSince.Keys.Where(k => !ids.Contains(k)).ToList()) file.ProblemSince.Remove(gone);
            var before = string.Join("|", file.Problems.Select(x => x.Id + ":" + x.Kind));
            file.Problems = down.Select(d =>
            {
                if (!file.ProblemSince.TryGetValue(d.Id, out var since)) file.ProblemSince[d.Id] = since = now;
                return new ServiceProblem(d.Id, d.Kind, d.Service, d.Area, since, d.SetupRoute, d.Library);
            }).ToList();
            return before != string.Join("|", file.Problems.Select(x => x.Id + ":" + x.Kind));
        }

        // ---- the file (data/notifications.json; Android's files/notifications.json, plus Tizen's "down") ------------------

        public static Dictionary<string, object> ToJson(NotesFile f)
        {
            var ps = new Dictionary<string, object>();
            foreach (var kv in f.Profiles)
            {
                var p = kv.Value;
                ps[kv.Key] = new Dictionary<string, object>
                {
                    ["baselineAt"] = p.BaselineAt, ["baselineAll"] = p.BaselineAll, ["readAt"] = p.ReadAt, ["filter"] = p.Filter.Id(),
                    ["seesAll"] = p.SeesAll, ["seen"] = p.SeenOrder.Cast<object>().ToList(),
                    ["entries"] = p.Entries.Select(EntryJson).Cast<object>().ToList(),
                };
            }
            var since = new Dictionary<string, object>();
            foreach (var kv in f.ProblemSince) since[kv.Key] = kv.Value;
            var down = f.Problems.Select(x => (object)new Dictionary<string, object>
            {
                ["id"] = x.Id, ["kind"] = x.Kind.Id(), ["service"] = x.Service, ["area"] = x.Area, ["setupRoute"] = x.SetupRoute, ["library"] = x.Library,
            }).ToList();
            return new Dictionary<string, object> { ["v"] = 1, ["profiles"] = ps, ["problems"] = since, ["down"] = down };
        }

        static Dictionary<string, object> EntryJson(NotifyEntry e) => new Dictionary<string, object>
        {
            ["id"] = e.RequestId, ["kind"] = e.Kind == MediaKind.Series ? "series" : "movie", ["tmdbId"] = e.TmdbId, ["title"] = e.Title,
            ["seasons"] = e.Seasons.Cast<object>().ToList(), ["poster"] = e.Poster, ["libraryId"] = e.LibraryId, ["by"] = e.RequestedBy,
            ["byAccount"] = e.RequesterAccount, ["mine"] = e.Mine, ["at"] = e.At, ["read"] = e.Read,
        };

        /// <summary>The file's profiles and problems; anything unreadable is left out (a bell starts afresh, never fails).</summary>
        public static NotesFile FromJson(object o)
        {
            var f = new NotesFile();
            if (!(o is Dictionary<string, object> root)) return f;
            if (root.Obj("profiles") is Dictionary<string, object> ps)
                foreach (var kv in ps)
                {
                    if (!(kv.Value is Dictionary<string, object> j)) continue;
                    var p = new ProfileNotes
                    {
                        BaselineAt = j.Long("baselineAt"), BaselineAll = j.Bool("baselineAll", false), ReadAt = j.Long("readAt"),
                        Filter = NotifyFilters.Of(j.Str("filter")), SeesAll = j.Bool("seesAll", false),
                    };
                    foreach (var v in j.Arr("seen")) if (v is double d) p.See((int)d);
                    j.Arr("entries").ForEachObject(e => { if (EntryOf(e) is NotifyEntry n) p.Entries.Add(n); });
                    f.Profiles[kv.Key] = p;
                }
            if (root.Obj("problems") is Dictionary<string, object> since)
                foreach (var kv in since)
                    if (since.Long(kv.Key) is long at && at > 0) f.ProblemSince[kv.Key] = at;
            root.Arr("down").ForEachObject(x =>
            {
                var id = x.StrOrNull("id");
                if (id == null || !f.ProblemSince.TryGetValue(id, out var at)) return;
                f.Problems.Add(new ServiceProblem(id, ProblemKinds.Of(x.Str("kind")), x.Str("service"), x.Str("area"), at, x.StrOrNull("setupRoute"),
                    x.Bool("library", false)));
            });
            return f;
        }

        static NotifyEntry EntryOf(Dictionary<string, object> j)
        {
            int id = j.Int("id");
            var title = j.StrOrNull("title");
            if (id == 0 || title == null) return null;
            var seasons = j.Arr("seasons").OfType<double>().Select(d => (int)d).Where(n => n > 0).ToList();
            return new NotifyEntry(id, j.Str("kind") == "series" ? MediaKind.Series : MediaKind.Movie, j.Int("tmdbId"), title, seasons,
                j.StrOrNull("poster"), j.StrOrNull("libraryId"), j.Str("by"), j.Str("byAccount"), j.Bool("mine", true), j.Long("at"), j.Bool("read", false));
        }
    }
}
