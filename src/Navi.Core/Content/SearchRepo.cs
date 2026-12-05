using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// The search across Navi's areas (Android's content/SearchRepo.kt, docs/design.md → search): media
    /// (<see cref="MediaRepo"/>'s library), music (every ready <see cref="IMusicService"/>, <see cref="MusicRepo"/>) and the
    /// home (rooms and devices by name, <see cref="HomeRepo"/>). UI-free. A <see cref="Session"/> takes the query as it is
    /// typed: it waits <see cref="DebounceMs"/> after the last change, asks every source on a worker thread at once and
    /// hands each answer to the page as it comes (main thread); answers to an older query are dropped. The last
    /// <see cref="RecentMax"/> searches that led somewhere are kept on the TV ("Zuletzt gesucht").
    ///
    /// Tizen: the recent searches live in the app's data folder (<c>navi_search.json</c>, Android's SharedPreferences
    /// "navi_search"; the folder takes the place of Android's Context); the debounce is a <see cref="MainTimer"/> run.
    /// </summary>
    public static class SearchRepo
    {
        const string Tag = "NaviSearch";
        public const long DebounceMs = 300;
        /// <summary>Android's RECENT: the searches kept.</summary>
        public const int RecentMax = 5;
        const int PerSource = 20;
        const string FileName = "navi_search.json";

        public enum Kind { Media, Music, Room, Device, Request }

        /// <summary>One hit: [Title], a kind word ("Film", "Album", "Raum"), an image URL, and what it is ([Media], [Music] …).</summary>
        public sealed class Hit
        {
            public Kind Kind { get; }
            public string Title { get; }
            public string What { get; }
            public string Image { get; }
            public MediaItem Media { get; }
            public MusicEntry Music { get; }
            public Room Room { get; }
            public string Device { get; }
            /// <summary>A title the library does not have, as the request service knows it (H2: „Nicht in der Bibliothek“).</summary>
            public RequestTitle Request { get; }

            public Hit(Kind kind, string title, string what, string image, MediaItem media = null, MusicEntry music = null, Room room = null,
                string device = null, RequestTitle request = null)
            {
                Kind = kind; Title = title ?? ""; What = what ?? ""; Image = image; Media = media; Music = music; Room = room; Device = device;
                Request = request;
            }
        }

        /// <summary>
        /// What a query found so far: the hits in the order media, music, home; [Done] when every source answered;
        /// [Failures] why the sources that could not be asked failed, in the UI language (<see cref="Errors.Text"/>; each
        /// reason once), so a search that found nothing because the library is down says so instead of „Keine Treffer“.
        /// </summary>
        public sealed class Results
        {
            public string Query { get; }
            public IReadOnlyList<Hit> Hits { get; }
            public bool Done { get; }
            public IReadOnlyList<string> Failures { get; }
            public Results(string query, IReadOnlyList<Hit> hits, bool done, IReadOnlyList<string> failures = null)
            {
                Query = query ?? ""; Hits = hits ?? NoHits; Done = done; Failures = failures ?? new string[0];
            }
        }

        static readonly IReadOnlyList<Hit> NoHits = new Hit[0];

        /// <summary>
        /// One search page's typing: <see cref="Query"/> on every change, [onResults] with every partial answer. Main thread.
        /// <see cref="RequestsOnly"/>: the request service alone, every title it finds (Anfragen's search, H2); else its titles
        /// the library lacks come last.
        /// </summary>
        public sealed class Session
        {
            readonly Action<Results> onResults;
            volatile int gen;
            string q = "";
            readonly IReadOnlyList<Hit>[] parts = new IReadOnlyList<Hit>[4];
            /// <summary>Per source: why it failed (UI language), null = it answered.</summary>
            readonly string[] errors = new string[4];

            /// <summary>Anfragen's own search (H2): the request service alone.</summary>
            public bool RequestsOnly { get; set; }

            /// <summary>
            /// Tizen: whether the request service's titles join the other hits (Android always). Suche's page switches it on
            /// (since wave 3 it shows and opens them); off for a caller that cannot open them (a hit nothing opens must not appear).
            /// </summary>
            public bool WithRequests { get; set; }
            int waiting;
            /// <summary>Devices the home was asked for in this session and did not know: not asked again at every keystroke.</summary>
            readonly HashSet<string> unknown = new HashSet<string>();
            IDisposable pending;

            public Session(Action<Results> onResults) { this.onResults = onResults; }

            /// <summary>The query changed: asked <see cref="DebounceMs"/> after the last change; "" clears at once.</summary>
            public void Query(string text)
            {
                q = (text ?? "").Trim();
                gen++;
                Drop();
                if (q.Length == 0) { onResults(new Results("", NoHits, true)); return; }
                pending = MainTimer.After(DebounceMs, Start);
            }

            /// <summary>The page closed: nothing more arrives.</summary>
            public void Cancel()
            {
                gen++;
                Drop();
            }

            void Drop()
            {
                pending?.Dispose();
                pending = null;
            }

            void Start()
            {
                pending = null;
                int g = gen;
                var query = q;
                Array.Clear(parts, 0, parts.Length);
                Array.Clear(errors, 0, errors.Length);
                // The sources are picked here, on the main thread; the workers only ask them.
                var rq = RequestsRepo.Service();
                if (RequestsOnly)
                {
                    waiting = 1;
                    Ask(g, 3, () => RequestHits(rq, query, all: true));
                    return;
                }
                // Decided before any source answers: the home's hits may come at once and count [waiting] down.
                bool withRequests = WithRequests && rq != null;
                waiting = withRequests ? 4 : 3;
                var lib = MediaRepo.Library() is IMediaLibrary l && l.Status().Ready ? l : null;
                var services = MusicRepo.Services();
                Ask(g, 0, () => MediaHits(lib, query));
                Ask(g, 1, () => MusicHits(services, query));
                HomeHits(query, unknown, (hits, error) => Deliver(g, 2, hits, error));
                if (withRequests) Ask(g, 3, () => RequestHits(rq, query, all: false));
            }

            void Ask(int g, int i, Func<Task<IReadOnlyList<Hit>>> block)
            {
                Bg.Io.StartNew(async () =>
                {
                    // A newer query started meanwhile: this one is not asked at all.
                    if (g != gen) return;
                    IReadOnlyList<Hit> r;
                    string error = null;
                    try { r = await block().ConfigureAwait(false); }
                    catch (Exception e) { PluginRegistry.Log(Tag + ": source " + i + ": " + e.Message); r = NoHits; error = Errors.Text(e); }
                    Bg.Post(() => Deliver(g, i, r, error));
                });
            }

            void Deliver(int g, int i, IReadOnlyList<Hit> hits, string error)
            {
                if (g != gen) return;
                parts[i] = hits;
                errors[i] = error;
                waiting--;
                onResults(new Results(q, parts.SelectMany(p => p ?? NoHits).ToList(), waiting <= 0, errors.Where(e => e != null).Distinct().ToList()));
            }
        }

        static async Task<IReadOnlyList<Hit>> MediaHits(IMediaLibrary lib, string q)
        {
            if (lib == null) return NoHits;
            var found = await lib.Search(q, PerSource).ConfigureAwait(false);
            return found.Select(m =>
            {
                string what;
                switch (m.Kind)
                {
                    case MediaKind.Movie: what = T("search.kind.movie"); break;
                    case MediaKind.Series: what = T("search.kind.series"); break;
                    case MediaKind.Episode: what = T("search.kind.episode"); break;
                    default: what = T("search.kind.video"); break;
                }
                var title = m.Kind == MediaKind.Episode && m.SeriesName != null ? m.SeriesName + " · " + m.Name : m.Title;
                return new Hit(Kind.Media, title, what, m.Image(ImageKind.Card, 320), media: m);
            }).ToList();
        }

        /// <summary>
        /// The request service's titles (H2): [all] of them (Anfragen's own search), else only those the library lacks
        /// („Nicht in der Bibliothek“; its own titles are the media hits already).
        /// </summary>
        static async Task<IReadOnlyList<Hit>> RequestHits(IMediaRequests rq, string q, bool all)
        {
            if (rq == null) return NoHits;
            var found = await rq.Search(q).ConfigureAwait(false);
            return found.Where(r => all || r.LibraryId == null && r.Status != Availability.Available).Select(r =>
            {
                var kind = r.Kind == MediaKind.Series ? T("search.kind.series") : T("search.kind.movie");
                // Beside the library's hits the kind alone (the state's chip needs the room); Anfragen's own search the year too.
                return new Hit(Kind.Request, r.Title, all && r.Year > 0 ? kind + " · " + r.Year : kind, r.Poster, request: r);
            }).ToList();
        }

        /// <summary>
        /// The hits of every service that answered; when none did, the first failure is thrown (Android's merged): the
        /// source failed (its reason shows), it did not find nothing.
        /// </summary>
        /// <summary>
        /// Every hit of every ready music service for [query] (the API's Omni, Android's musicBlocking): no limit per
        /// service; when none answered, the first failure is thrown. Awaited off the main thread.
        /// </summary>
        public static async Task<IReadOnlyList<MusicEntry>> MusicBlocking(string query) =>
            (await MusicHits(MusicRepo.Services(), query, int.MaxValue).ConfigureAwait(false)).Select(h => h.Music).Where(m => m != null).ToList();

        static async Task<IReadOnlyList<Hit>> MusicHits(IReadOnlyList<IMusicService> services, string q, int limit = PerSource)
        {
            var outp = new List<Hit>();
            Exception failed = null;
            bool answered = services.Count == 0;
            foreach (var s in services)
            {
                IReadOnlyList<MusicItem> found;
                try { found = (await s.Search(q).ConfigureAwait(false)).Take(limit).ToList(); answered = true; }
                catch (Exception e) { PluginRegistry.Log(Tag + ": " + s.Id + ": " + e.Message); found = new MusicItem[0]; failed = failed ?? e; }
                foreach (var item in found)
                {
                    string what;
                    switch (item.Kind)
                    {
                        case MusicKind.Album: what = T("search.kind.album"); break;
                        case MusicKind.Artist: what = T("search.kind.artist"); break;
                        case MusicKind.Playlist: what = T("search.kind.playlist"); break;
                        case MusicKind.Station: what = T("search.kind.station"); break;
                        default: what = T("search.kind.track"); break;
                    }
                    outp.Add(new Hit(Kind.Music, item.Title, what, item.ImageUrl, music: MusicRepo.Entry(s, item)));
                }
            }
            if (failed != null && !answered) throw failed;
            return outp;
        }

        /// <summary>
        /// Rooms and devices whose name contains [q]; the rooms (and the devices' names) are asked once if not known.
        /// Devices the home did not answer for go to [unknown] and are not asked again in this session. [cb] gets the hits
        /// and, when the rooms could not be read, why (UI language). Main thread.
        /// </summary>
        static void HomeHits(string q, HashSet<string> unknown, Action<IReadOnlyList<Hit>, string> cb)
        {
            if (!HomeRepo.Ready()) { cb(NoHits, null); return; }
            HomeRepo.Rooms(rooms =>
            {
                // The rooms could not be read: why (UI language).
                if (rooms == null) { cb(NoHits, HomeRepo.LastError ?? T("status.unreachable_text")); return; }
                var missing = rooms.SelectMany(r => r.EntityIds).Where(id => HomeRepo.State(id) == null && !unknown.Contains(id)).Distinct().ToList();
                void Match()
                {
                    var outp = new List<Hit>();
                    foreach (var r in rooms)
                        if (Contains(r.Name, q)) outp.Add(new Hit(Kind.Room, r.Name, T("search.kind.room"), null, room: r));
                    foreach (var r in rooms)
                        foreach (var id in r.EntityIds)
                        {
                            var name = HomeRepo.State(id)?.Name;
                            if (name == null || !Contains(name, q)) continue;
                            outp.Add(new Hit(Kind.Device, name + " · " + r.Name, HomeText.KindLabel(r.Kind(id)), null, room: r, device: id));
                        }
                    cb(outp, null);
                }
                if (missing.Count == 0) { Match(); return; }
                HomeRepo.Fetch(missing, (r, _) =>
                {
                    // Answered without them (or not at all): those ids are not asked again while the page is open.
                    foreach (var id in missing) if (r == null || !r.ContainsKey(id)) unknown.Add(id);
                    Match();
                });
            });
        }

        static bool Contains(string s, string q) => s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

        // ---- recent searches ------------------------------------------------------------------------------------------

        /// <summary>The list as last read or written (UI thread), and the file it belongs to.</summary>
        static List<string> recent;
        static string recentPath;
        static readonly object writeGate = new object();
        static string pendingWrite;

        /// <summary>The last searches that led somewhere, newest first (kept in [dataDir]).</summary>
        public static IReadOnlyList<string> Recent(string dataDir) => Load(dataDir).ToList();

        /// <summary>[q] led to a result: first in the list, at most <see cref="RecentMax"/> kept (written off the main thread).</summary>
        public static void Remember(string dataDir, string q)
        {
            var v = (q ?? "").Trim();
            if (v.Length == 0) return;
            var list = new[] { v }.Concat(Load(dataDir).Where(x => !string.Equals(x, v, StringComparison.OrdinalIgnoreCase))).Take(RecentMax).ToList();
            recent = list;
            var path = recentPath;
            var json = Json.Write(new Dictionary<string, object> { ["recent"] = list.Cast<object>().ToList() });
            lock (writeGate) pendingWrite = json;
            Bg.Io.StartNew(() =>
            {
                lock (writeGate)
                {
                    if (pendingWrite == null) return;
                    try { FileSync.Write(path, pendingWrite); }
                    catch (Exception e) { PluginRegistry.Log(Tag + ": " + FileName + ": " + e.Message); }
                    pendingWrite = null;
                }
            });
        }

        /// <summary>
        /// Reads the recent searches on a worker and hands them to the main thread (the app's start: Suche's constructor and
        /// its first showing then find them in memory; the UI thread does no file work).
        /// </summary>
        public static void Warm(string dataDir)
        {
            var path = Path.Combine(dataDir ?? "", FileName);
            Bg.Io.StartNew(() =>
            {
                var list = Read(path);
                Bg.Post(() => { if (recent == null || recentPath != path) { recentPath = path; recent = list; } });
            });
        }

        static List<string> Load(string dataDir)
        {
            var path = Path.Combine(dataDir ?? "", FileName);
            if (recent != null && path == recentPath) return recent;
            recentPath = path;
            return recent = Read(path);
        }

        static List<string> Read(string path)
        {
            try
            {
                return FileSync.Read(path) is string t && Json.Parse(t) is Dictionary<string, object> o
                    ? o.Arr("recent").Strings().Where(s => !string.IsNullOrWhiteSpace(s)).ToList()
                    : new List<string>();
            }
            catch (Exception) { return new List<string>(); }
        }
    }
}
