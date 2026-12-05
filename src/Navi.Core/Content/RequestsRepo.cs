using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Net;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// Requests for the pages (owner 2026-11-29, Ansehen phase 4, H2; Android's content/RequestsRepo.kt, f542272): the
    /// request service (<see cref="PluginRegistry.Requests"/>: Seerr, with <c>ui.demo</c> <see cref="DemoRequests"/> while
    /// none is ready) behind one <see cref="AsyncCache"/> like <see cref="MediaRepo"/>. Nothing of it shows unless
    /// <see cref="Ready"/>. A request or a reported problem drops what it changes ("rq.mine", "rq.details:" …), and
    /// <see cref="Changes"/> counts up so a page shown again asks anew. Another profile drops everything
    /// (<see cref="AccountChanged"/>: each profile has its own Seerr login). Main thread unless a member says otherwise; the
    /// API waits for the same requests and cache (<see cref="SearchBlocking"/> …).
    /// </summary>
    public static class RequestsRepo
    {
        const string Tag = "NaviRequests";
        const long TtlMs = 2 * 60_000L;
        const int MaxEntries = 60;
        const int WaitS = 30;

        /// <summary>The person's requests and reported problems, the newest first.</summary>
        public sealed class Mine
        {
            public IReadOnlyList<MediaRequest> Requests { get; }
            public IReadOnlyList<MediaIssue> Issues { get; }
            public Mine(IReadOnlyList<MediaRequest> requests, IReadOnlyList<MediaIssue> issues)
            { Requests = requests ?? new MediaRequest[0]; Issues = issues ?? new MediaIssue[0]; }
        }

        static readonly AsyncCache cache = new AsyncCache(Tag, TtlMs, MaxEntries);
        static IMediaRequests source;

        /// <summary>Counts the requests and reports made (a page that showed an older count asks again). Main thread.</summary>
        public static int Changes { get; private set; }

        /// <summary>Why the last request failed (UI language), null after one that answered. Main thread.</summary>
        public static string LastError => cache.LastError;

        /// <summary>The service in use, or null (none set up, or not ready). Cheap, any thread.</summary>
        public static IMediaRequests Service() => PluginRegistry.Requests() is IMediaRequests s && s.Status().Ready ? s : null;

        /// <summary>Requests can be made now: their section, buttons and search row show only then. Cheap, any thread.</summary>
        public static bool Ready() => Service() != null;

        /// <summary>The service in use; another one (demo switched, Seerr set up) drops every answer. Main thread.</summary>
        static IMediaRequests Current()
        {
            var s = Service();
            if (!ReferenceEquals(s, source)) { source = s; cache.Drop(); }
            return s;
        }

        static void Fetch<T>(string key, Action<T> cb, Func<IMediaRequests, Task<T>> block, bool force = false)
        {
            var s = Current();
            if (s == null) { cb(default); return; }
            cache.Get(key, cb, () => block(s), force);
        }

        /// <summary>Films and series by name, also outside the library ([cb] null: failed).</summary>
        public static void Search(string query, Action<IReadOnlyList<RequestTitle>> cb)
        {
            var q = (query ?? "").Trim();
            if (q.Length == 0) { cb(new RequestTitle[0]); return; }
            Fetch("rq.search:" + q.ToLowerInvariant(), cb, s => s.Search(q));
        }

        public static void Discover(DiscoverList list, int page, int? genreId, Action<DiscoverPage> cb) =>
            Fetch("rq.discover:" + list + ":" + page + ":" + (genreId?.ToString() ?? "null"), cb, s => s.Discover(list, page, genreId));

        public static void Genres(MediaKind kind, Action<IReadOnlyList<RequestGenre>> cb) => Fetch("rq.genres:" + kind, cb, s => s.Genres(kind));

        public static void Details(MediaKind kind, int tmdbId, Action<RequestDetails> cb)
        {
            if (tmdbId <= 0) { cb(null); return; }
            Fetch("rq.details:" + RequestTitle.KeyOf(kind, tmdbId), cb, s => s.Details(kind, tmdbId));
        }

        /// <summary>
        /// A title's trailer on the web (its own page asks: it may take the service further calls; Android 67da25a); [cb]
        /// null: none.
        /// </summary>
        public static void Trailer(MediaKind kind, int tmdbId, Action<string> cb)
        {
            if (tmdbId <= 0) { cb(null); return; }
            Fetch("rq.trailer:" + RequestTitle.KeyOf(kind, tmdbId), cb, s => s.Trailer(kind, tmdbId));
        }

        /// <summary>The person's requests and problems; [force] asks again (the list opened, a pull).</summary>
        public static void MineOf(Action<Mine> cb, bool force = false) => Fetch("rq.mine", cb, async s =>
            new Mine(await s.MyRequests().ConfigureAwait(false), await s.MyIssues().ConfigureAwait(false)), force);

        /// <summary>The last answer of <see cref="MineOf"/>, also an old one (Start, the details' chips), or null. Main thread.</summary>
        public static Mine LastMine() => cache.Last<Mine>("rq.mine");

        /// <summary>Asks for a title; [cb] null when done, else why not in the person's words.</summary>
        public static void Request(MediaKind kind, int tmdbId, IReadOnlyList<int> seasons, bool is4k, Action<string> cb) =>
            Change(cb, s => s.Request(kind, tmdbId, seasons, is4k));

        public static void Report(MediaKind kind, int tmdbId, IssueKind issue, int season, int episode, string message, Action<string> cb) =>
            Change(cb, s => s.ReportIssue(kind, tmdbId, issue, season, episode, message));

        static void Change(Action<string> cb, Func<IMediaRequests, Task<string>> block)
        {
            var s = Current();
            if (s == null) { cb(T("requests.unavailable")); return; }
            Bg.Io.StartNew(async () =>
            {
                string answer;
                try { answer = await block(s).ConfigureAwait(false); }
                catch (Exception e)
                {
                    PluginRegistry.Log(Tag + ": change: " + e.Message);
                    answer = Errors.Text(e);
                }
                Bg.Post(() =>
                {
                    if (answer == null) Changed();
                    cb(answer);
                });
            });
        }

        /// <summary>What a request or report changes goes; the pages ask again. Main thread.</summary>
        static void Changed()
        {
            cache.Drop(k => k == "rq.mine" || k.StartsWith("rq.details:", StringComparison.Ordinal) ||
                k.StartsWith("rq.search:", StringComparison.Ordinal) || k.StartsWith("rq.discover:", StringComparison.Ordinal));
            Changes++;
        }

        /// <summary>Another profile is active: its own login, its own requests. Main thread.</summary>
        public static void AccountChanged()
        {
            cache.Drop();
            Changes++;
        }

        /// <summary>Memory is short: every answer goes.</summary>
        public static void Trim() => cache.Drop();

        // ---- words shared by the pages and the API -------------------------------------------------------------------

        /// <summary>Whether the library has [t] in full (its own item is enough when the service has no word yet).</summary>
        public static bool Available(RequestTitle t) => t.Status == Availability.Available;

        /// <summary>A title the person can still ask for (nothing of it on the way or there).</summary>
        public static bool Requestable(RequestTitle t) => t.Status == Availability.Unknown || t.Status == Availability.Partial;

        /// <summary>A request that is still under way (Meine Anfragen → Laufend).</summary>
        public static bool Running(MediaRequest r) =>
            r.State != RequestState.Declined && r.State != RequestState.Failed && r.Title.Status != Availability.Available;

        /// <summary>A request that went wrong (Probleme, with the reported problems).</summary>
        public static bool Failed(MediaRequest r) => r.State == RequestState.Declined || r.State == RequestState.Failed;

        /// <summary>
        /// The request service's view of a library title, corrected by the library (owner 2026-11-29, Android 67e271a: Seerr's
        /// scan lags behind the library's): what the library has is there whatever the service says. A film is available;
        /// every season with episodes in the library ([have]) is; a series is partly available while a season that has
        /// aired ([now], ms) is missing, else available. Android's libraryView (RequestSheets.kt), here for the pages to come.
        /// </summary>
        public static RequestDetails LibraryView(RequestDetails d, ISet<int> have = null, long? now = null)
        {
            var own = have ?? new HashSet<int>();
            long at = now ?? Clock.NowMs;
            var seasons = d.Seasons.Select(s => own.Contains(s.Number) && s.Status != Availability.Available
                ? new RequestSeason(s.Number, s.Episodes, Availability.Available, s.AirDate) : s).ToList();
            var status = d.Title.Kind == MediaKind.Series && seasons.Any(s => s.Status != Availability.Available && s.AirDate <= at)
                ? Availability.Partial : Availability.Available;
            var t = d.Title;
            return new RequestDetails(new RequestTitle(t.Kind, t.TmdbId, t.Title, t.Year, t.Overview, t.Poster, t.Backdrop, status, t.Status4k,
                t.Progress, t.LibraryId), seasons, d.Can4k, d.Partial, d.MediaId);
        }

        /// <summary>The season cards a series' details add for what the library lacks (c1: „Fehlt“, „Demnächst“, asked ones).</summary>
        public static IReadOnlyList<RequestSeason> MissingSeasons(RequestDetails d, ISet<int> have) =>
            (d?.Seasons ?? new RequestSeason[0]).Where(s => !(have?.Contains(s.Number) ?? false) && s.Status != Availability.Available).ToList();

        // ---- "blocking", for the API (awaited off the main thread) ---------------------------------------------------------

        public static Task<IReadOnlyList<RequestTitle>> SearchBlocking(string query) => Await<IReadOnlyList<RequestTitle>>(cb => Search(query, cb));

        public static Task<RequestDetails> DetailsBlocking(MediaKind kind, int tmdbId) => Await<RequestDetails>(cb => Details(kind, tmdbId, cb));

        public static Task<Mine> MineBlocking() => Await<Mine>(cb => MineOf(cb, force: true));

        /// <summary><see cref="Request"/> waited for: null when done, else why not.</summary>
        public static Task<string> RequestBlocking(MediaKind kind, int tmdbId, IReadOnlyList<int> seasons, bool is4k) =>
            Await<string>(cb => Request(kind, tmdbId, seasons, is4k, cb));

        /// <summary>[ask] on the main thread, its answer awaited (never on the main thread); no answer within <see cref="WaitS"/> is an IOException.</summary>
        static async Task<T> Await<T>(Action<Action<T>> ask)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Bg.Post(() => ask(v => done.TrySetResult(v)));
            if (await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(WaitS))).ConfigureAwait(false) != done.Task)
                throw new IOException("The request service did not answer in " + WaitS + " s.");
            return done.Task.Result;
        }
    }
}
