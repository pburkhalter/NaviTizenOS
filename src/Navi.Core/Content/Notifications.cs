using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Util;

namespace Navi.Core.Content
{
    /// <summary>
    /// The bell (owner 2026-12-04, docs/design/benachrichtigungen; Android's content/Notifications.kt, 1f2ae65): requested
    /// titles now in the library (<see cref="RequestsSource"/>) and problems of configured services
    /// (<see cref="ServiceProblems"/>), with the read state, the filter and the titles kept per Navi profile (the library
    /// account; <see cref="NotifyModel"/>) in <c>data/notifications.json</c>.
    ///
    /// Tizen's two processes: the UI app polls (at the start, after a profile switch, when the list opens and every
    /// <see cref="PollMs"/> while Navi is in front and not idle, <see cref="Tick"/>; never in the background: the shell's
    /// ticker stops with it) and keeps the file's state in memory for the bell (main thread); the background service's API
    /// only reads the file (<see cref="Read"/>, <see cref="SnapshotOf"/>) and clears a profile's titles
    /// (<see cref="ClearIn"/>), then tells the UI (MessagePort command <c>notifications</c>: <see cref="Reload"/>). Every
    /// write is a change of the file read again under its lock file and replaced atomically (<see cref="Update"/>,
    /// <see cref="FileSync"/>), so neither process loses the other's. Files and the network only on workers. Nothing pops up:
    /// the bell's dot and its list only.
    /// </summary>
    public static class Notifications
    {
        public const string FileName = "notifications.json";
        /// <summary>A poll at most this often by itself (the bell opening or a profile switch asks at once).</summary>
        public const long PollMs = 5 * 60_000L;
        /// <summary>The key of the bell without any profile (no media library).</summary>
        public const string NoProfile = "_";

        /// <summary>
        /// What a list shows: [Problems] first, [Available] (filtered), the profile's [Filter] and whether [SeesAll]; [All]
        /// every kept title (the API), [Total] how many.
        /// </summary>
        public sealed class Snapshot
        {
            public readonly string Profile;
            public readonly IReadOnlyList<ServiceProblem> Problems;
            public readonly IReadOnlyList<NotifyEntry> Available, All;
            public readonly int Total, Unread;
            public readonly NotifyFilter Filter;
            public readonly bool SeesAll;

            public Snapshot(string profile, IReadOnlyList<ServiceProblem> problems, IReadOnlyList<NotifyEntry> available, int total,
                NotifyFilter filter, bool seesAll, int unread, IReadOnlyList<NotifyEntry> all)
            {
                Profile = profile; Problems = problems; Available = available; Total = total; Filter = filter; SeesAll = seesAll; Unread = unread; All = all;
            }
        }

        // ---- the file (both processes) -------------------------------------------------------------------------------

        /// <summary>The file in [dataDir] (the package's data folder).</summary>
        public static string PathIn(string dataDir) => Path.Combine(dataDir ?? ".", FileName);

        /// <summary>The bell's state in [path] (a fresh one when there is none or it does not parse). Any thread but the UI's.</summary>
        public static NotesFile Read(string path)
        {
            var text = FileSync.Read(path);
            if (string.IsNullOrWhiteSpace(text)) return new NotesFile();
            try { return NotifyModel.FromJson(Json.Parse(text)); }
            catch (FormatException)
            {
                FileSync.KeepAside(path, "does not parse", PluginRegistry.Log);
                return new NotesFile();
            }
        }

        /// <summary>
        /// [change] on the file read again under its lock (true: it changed and is written, atomically); the state after it.
        /// Any thread but the UI's.
        /// </summary>
        public static NotesFile Update(string path, Func<NotesFile, bool> change)
        {
            using (FileSync.Lock(path, PluginRegistry.Log))
            {
                var f = Read(path);
                if (change(f))
                {
                    try { FileSync.Write(path, Json.Write(NotifyModel.ToJson(f))); }
                    catch (Exception e) { PluginRegistry.Log("notify: write " + e.Message); }
                }
                return f;
            }
        }

        /// <summary>The list of [profile] in [f]: problems, the titles of its filter, what is unread.</summary>
        public static Snapshot SnapshotOf(NotesFile f, string profile)
        {
            var p = f.Profiles.TryGetValue(profile, out var n) ? n : new ProfileNotes();
            var all = p.Entries.OrderByDescending(e => e.At).ToList();
            return new Snapshot(profile, f.Problems, NotifyModel.Shown(p, p.Filter, p.SeesAll), p.Entries.Count, p.Filter, p.SeesAll,
                NotifyModel.Unread(p, f.Problems), all);
        }

        /// <summary>The API's „Alle löschen“ ([profile]'s titles go; problems stay): how many went. A worker.</summary>
        public static int ClearIn(string path, string profile)
        {
            int n = 0;
            Update(path, f => f.Profiles.TryGetValue(profile, out var p) && (n = NotifyModel.Clear(p)) > 0);
            return n;
        }

        /// <summary>The active profile's key: its library account, else <see cref="NoProfile"/>. Cheap, any thread.</summary>
        public static string ProfileId() => Profiles.Active() is string a && a.Length > 0 ? a : NoProfile;

        // ---- the UI app's state (main thread) ------------------------------------------------------------------------

        static NotesFile state = new NotesFile();
        static bool loaded, loading, running, again;
        static readonly List<Action> waiting = new List<Action>();
        /// <summary>The file's changes in order, one after the other (a worker each).</summary>
        static Task queue = Task.CompletedTask;
        static readonly object queueLock = new object();
        static readonly List<KeyValuePair<object, Action>> listeners = new List<KeyValuePair<object, Action>>(2);
        static readonly object wakeOwner = new object();
        /// <summary>The last poll's start (<see cref="Idle.Clock"/>; 0 none yet) and the profile it was for.</summary>
        static long lastPoll;
        static string lastProfile;

        static string FilePath => PathIn(PluginRegistry.DataDir);

        /// <summary>[cb] runs after every change (a poll's answer, read, cleared, the filter, the other process's) until <see cref="Unlisten"/>.</summary>
        public static void Listen(object owner, Action cb)
        {
            Unlisten(owner);
            listeners.Add(new KeyValuePair<object, Action>(owner, cb));
        }

        public static void Unlisten(object owner) => listeners.RemoveAll(l => ReferenceEquals(l.Key, owner));

        static void Changed()
        {
            foreach (var l in listeners.ToList()) l.Value();
        }

        /// <summary>Runs [then] once the file was read (at once after the first time).</summary>
        static void EnsureLoaded(Action then)
        {
            if (loaded) { then(); return; }
            waiting.Add(then);
            if (loading) return;
            loading = true;
            var path = FilePath;
            Bg.Io.StartNew(() =>
            {
                var f = Read(path);
                Bg.Post(() =>
                {
                    if (!loaded) { state = f; loaded = true; }
                    loading = false;
                    var w = waiting.ToList();
                    waiting.Clear();
                    foreach (var a in w) a();
                    Changed();
                });
            });
        }

        /// <summary>
        /// [change] on the file (a worker, after the changes before it); [change] also ran on the state in memory, so the
        /// bell follows at once. The file's state after it becomes the state in memory (the other process's changes too).
        /// </summary>
        static void Write(Func<NotesFile, bool> change)
        {
            var path = FilePath;
            lock (queueLock)
                queue = queue.ContinueWith(_ =>
                {
                    NotesFile f;
                    try { f = Update(path, change); }
                    catch (Exception e) { PluginRegistry.Log("notify: " + e.Message); return; }
                    Bg.Post(() => { state = f; Changed(); });
                }, TaskScheduler.Default);
        }

        /// <summary>The other process changed the file (the API cleared a profile's titles): read it again.</summary>
        public static void Reload()
        {
            if (!loaded) return;
            var path = FilePath;
            lock (queueLock)
                queue = queue.ContinueWith(_ =>
                {
                    var f = Read(path);
                    Bg.Post(() => { state = f; Changed(); });
                }, TaskScheduler.Default);
        }

        // ---- polling -------------------------------------------------------------------------------------------------

        /// <summary>Asks the services now ([why] for the log): at the start, the list opened, „Erneut versuchen“.</summary>
        public static void Refresh(string why) => EnsureLoaded(() => Poll(why));

        /// <summary>
        /// The shell's minute (only while Navi is in front): a poll when <see cref="PollMs"/> passed and someone is there;
        /// while idle the next key brings it (<see cref="Idle.OnWake"/>). A profile switch asks at once.
        /// </summary>
        public static void Tick()
        {
            if (ProfileId() != lastProfile) { Refresh(lastProfile == null ? "start" : "profile"); return; }
            if (Idle.Clock() - lastPoll < PollMs) return;
            if (Idle.IsIdle()) Idle.OnWake(wakeOwner, () => Refresh("wake"));
            else Refresh("timer");
        }

        /// <summary>Another profile may be active (the header's initial follows a switch): its bell is asked for at once.</summary>
        public static bool ProfileMaybeChanged()
        {
            if (lastProfile == null || ProfileId() == lastProfile) return false;
            Refresh("profile");
            return true;
        }

        static void Poll(string why)
        {
            if (running) { again = true; return; }
            running = true;
            lastPoll = Idle.Clock();
            var profile = ProfileId();
            lastProfile = profile;
            var p = state.Notes(profile);
            bool baseline = p.BaselineAt == 0L;
            var seen = new HashSet<int>(p.Seen);
            // The plugins' states, the probes and the answers on a worker (the TV's /diag of 2026-12-05: the first poll's
            // statuses held the UI thread up to 191 ms before Start was ready); only the model's merge comes back.
            Bg.Io.StartNew(async () =>
            {
                List<ServiceProblems.Probe> probes;
                try { probes = ServiceProblems.Collect(); }
                catch (Exception e) { PluginRegistry.Log("notify: services " + e.Message); probes = new List<ServiceProblems.Probe>(); }
                var service = RequestsRepo.Service();
                PluginRegistry.Log("notify: poll (" + why + "): " + probes.Count + " services, requests " + (service != null ? "yes" : "no"));
                List<ServiceProblems.Probe> down;
                try { down = await ServiceProblems.Check(probes).ConfigureAwait(false); }
                catch (Exception e) { PluginRegistry.Log("notify: check " + e.Message); down = new List<ServiceProblems.Probe>(); }
                var found = service == null ? null : await RequestsSource.Fetch(service, id => !baseline && !seen.Contains(id)).ConfigureAwait(false);
                long now = Clock.NowMs;
                var problems = down.Select(d => d.Problem(now)).ToList();
                Bg.Post(() =>
                {
                    running = false;
                    bool Change(NotesFile f)
                    {
                        bool changed = NotifyModel.ApplyProblems(f, problems, now);
                        var n = f.Notes(profile);
                        if (found?.Requests != null)
                        {
                            if (n.SeesAll != found.SeesAll) { n.SeesAll = found.SeesAll; changed = true; }
                            changed |= NotifyModel.Merge(n, found.Requests, now, found.SeesAll);
                        }
                        else changed |= NotifyModel.Prune(n, now);
                        return changed;
                    }
                    // The bell and the list rebind only when the poll changed what they show (TV: 41 ms per poll's post).
                    bool shown = Change(state);
                    Write(Change);
                    if (shown) Changed();
                    if (again) { again = false; Poll("again"); }
                });
            });
        }

        // ---- what the bell shows (main thread) -------------------------------------------------------------------------

        /// <summary>The bell's dot: anything unread for the active profile (0 until the file was read).</summary>
        public static int Unread() => !loaded ? 0 : NotifyModel.Unread(state.Notes(ProfileId()), state.Problems);

        /// <summary>The list of the active profile (empty until the file was read).</summary>
        public static Snapshot Current() => SnapshotOf(state, ProfileId());

        /// <summary>The list was opened: everything in it is read (its rows keep their dots while it shows).</summary>
        public static void MarkRead()
        {
            if (!loaded) return;
            var profile = ProfileId();
            long now = Clock.NowMs;
            if (!NotifyModel.MarkRead(state.Notes(profile), now)) return;
            Write(f => NotifyModel.MarkRead(f.Notes(profile), now));
            Changed();
        }

        /// <summary>„Meine · Alle“ for the active profile.</summary>
        public static void SetFilter(NotifyFilter filter)
        {
            var profile = ProfileId();
            var p = state.Notes(profile);
            if (p.Filter == filter) return;
            p.Filter = filter;
            Write(f =>
            {
                var n = f.Notes(profile);
                if (n.Filter == filter) return false;
                n.Filter = filter;
                return true;
            });
            Changed();
        }

        /// <summary>„Alle löschen“: the active profile's titles go; problems stay until their service is back.</summary>
        public static int Clear()
        {
            var profile = ProfileId();
            if (!state.Profiles.TryGetValue(profile, out var p)) return 0;
            int n = NotifyModel.Clear(p);
            if (n == 0) return 0;
            Write(f => f.Profiles.TryGetValue(profile, out var x) && NotifyModel.Clear(x) > 0);
            Changed();
            return n;
        }
    }
}
