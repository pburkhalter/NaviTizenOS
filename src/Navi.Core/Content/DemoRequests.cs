using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Data;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// The demo's request service (<see cref="DemoRequests"/>): <see cref="DemoProvider"/> implements it next to
    /// <see cref="IDemoProvider"/>, and <see cref="PluginRegistry.Requests"/> hands it out with <c>ui.demo</c> while no request
    /// plugin is ready (Android's PluginRegistry.requests()).
    /// </summary>
    public interface IDemoRequests
    {
        IMediaRequests Requests { get; }
    }

    /// <summary>
    /// Made-up requests (config <c>ui.demo</c>, H2 drafts s1–s4; Android's content/DemoRequests.kt, f542272): the demo
    /// library's titles as the service sees them (available; Aurora's season 4 still to come, Nordlicht's season 3 missing
    /// and 4 to come), titles only the service knows („Nordkap“, „Nordstern“ …), the requests of s3 and the person's own new
    /// ones, approved at once like the owner's server. Steady while the process runs.
    /// </summary>
    public sealed class DemoRequests : MediaRequestsBase
    {
        static readonly Lazy<DemoRequests> instance = new Lazy<DemoRequests>(() => new DemoRequests());
        /// <summary>Made on first use (after the static tables it reads).</summary>
        public static DemoRequests Instance => instance.Value;

        public override string Id => "demo-requests";
        public override string Name => T("demo.requests.name");
        public override string Description => T("demo.requests.name");
        public override PluginStatus Status() => new PluginStatus(true, T("common.ready"));

        const long DayMs = 24 * 3600_000L;
        const long MinMs = 60_000L;
        /// <summary>The process's start (the preview's pinned clock): steady while it runs.</summary>
        static readonly long Now = Clock.NowMs;

        const int Aurora = 20_000;
        const int Nordlicht = 20_001;
        /// <summary>Still Water (s2): the service's scan has not seen its season 2.</summary>
        const int StillWater = 20_002;

        /// <summary>Titles only the service knows: name, kind, year, art of the card cycle, availability, download.</summary>
        sealed class Extra
        {
            public readonly int Tmdb, Year, Art, Seasons;
            public readonly string Title;
            public readonly MediaKind Kind;
            public readonly Availability Status;
            public readonly float Progress;
            public Extra(int tmdb, string title, MediaKind kind, int year, int art, Availability status, float progress = -1f, int seasons = 0)
            { Tmdb = tmdb; Title = title; Kind = kind; Year = year; Art = art; Status = status; Progress = progress; Seasons = seasons; }
        }

        static readonly Extra[] Extras =
        {
            new Extra(30001, "Nordkap", MediaKind.Movie, 2025, 3, Availability.Processing),
            new Extra(30002, "Nordstern", MediaKind.Series, 2023, 1, Availability.Processing, 0.45f, seasons: 2),
            new Extra(30003, "Nordwärts", MediaKind.Movie, 2024, 4, Availability.Unknown),
            new Extra(30004, "Der Nordpfad", MediaKind.Movie, 2021, 5, Availability.Unknown),
            new Extra(30005, "Weissgrat", MediaKind.Series, 2022, 6, Availability.Requested, seasons: 4),
            new Extra(30006, "Gletscherzeit", MediaKind.Movie, 2026, 7, Availability.Unknown),
            new Extra(30007, "Talwärts", MediaKind.Series, 2026, 8, Availability.Unknown, seasons: 1),
            new Extra(30008, "Polarlicht", MediaKind.Movie, 2026, 9, Availability.Unknown),
            new Extra(30009, "Seeblick", MediaKind.Series, 2024, 2, Availability.Unknown, seasons: 3),
            new Extra(30010, "Bergfeuer", MediaKind.Movie, 2026, 0, Availability.Unknown),
        };

        readonly object sync = new object();
        /// <summary>The person's own requests and reports (new ones first); s3's to begin with.</summary>
        readonly List<MediaRequest> requests = new List<MediaRequest>();
        readonly List<MediaIssue> issues = new List<MediaIssue>();
        /// <summary>Seasons asked for per title key (their cards then say so); a film: {0}.</summary>
        readonly Dictionary<string, HashSet<int>> asked = new Dictionary<string, HashSet<int>>();
        /// <summary>Films asked for in 4K.</summary>
        readonly HashSet<string> asked4k = new HashSet<string>();
        /// <summary>The library's 4K films: the service has their 4K version.</summary>
        readonly Lazy<HashSet<string>> uhd = new Lazy<HashSet<string>>(() =>
            new HashSet<string>(Lib.Items(new MediaQuery(MediaKind.Movie, uhd: true, limit: 200)).Result.Items.Select(i => i.Id)));
        int nextId = 100;

        static DemoLibrary Lib => DemoLibrary.Instance;

        DemoRequests()
        {
            requests.Add(new MediaRequest(1, ExtraTitle(30002), new[] { 2 }, requestedAt: Now - 5 * DayMs, state: RequestState.Approved,
                progress: 0.62f, minutesLeft: 14));
            requests.Add(new MediaRequest(2, ExtraTitle(30005), new[] { 3, 4 }, requestedAt: Now - 5 * MinMs, state: RequestState.Pending));
            requests.Add(new MediaRequest(4, ExtraTitle(30001), is4k: true, requestedAt: Now - 11 * DayMs, state: RequestState.Approved));
            asked["tv:30002"] = new HashSet<int> { 2 };
            asked["tv:30005"] = new HashSet<int> { 3, 4 };
        }

        /// <summary>The library's own titles as the service sees them (Lichtfall's request of s3 among them). The demo library answers at once.</summary>
        static List<MediaItem> LibraryTitles() =>
            Lib.Items(new MediaQuery(MediaKind.Movie, limit: 200)).Result.Items
                .Concat(Lib.Items(new MediaQuery(MediaKind.Series, limit: 200)).Result.Items).ToList();

        /// <summary>
        /// A library title as the service sees it: Aurora and Nordlicht partly there, Still Water too although the library has
        /// both its seasons (the service's scan lags: the details must still show it whole), every other one available; a
        /// film's 4K version only for the library's 4K films („4K anfragen“ on the others).
        /// </summary>
        RequestTitle FromLibrary(MediaItem i)
        {
            var key = RequestTitle.KeyOf(i.Kind, i.TmdbId);
            var status = i.TmdbId == Aurora || i.TmdbId == Nordlicht || i.TmdbId == StillWater ? Availability.Partial : Availability.Available;
            Availability status4k;
            if (i.Kind != MediaKind.Movie) status4k = Availability.Unknown;
            else if (uhd.Value.Contains(i.Id)) status4k = Availability.Available;
            else if (asked4k.Contains(key)) status4k = Availability.Processing;
            else status4k = Availability.Unknown;
            return new RequestTitle(i.Kind, i.TmdbId, i.Title, i.Year, i.Overview, i.Image(ImageKind.Poster, 400), i.Image(ImageKind.Backdrop, 1280),
                status, status4k, libraryId: i.Id);
        }

        RequestTitle ExtraTitle(int tmdb)
        {
            var e = Extras.First(x => x.Tmdb == tmdb);
            var art = Images.Art + Images.ArtTile + e.Art;
            var key = RequestTitle.KeyOf(e.Kind, e.Tmdb);
            var status = e.Status == Availability.Unknown && asked.ContainsKey(key) ? Availability.Processing : e.Status;
            return new RequestTitle(e.Kind, e.Tmdb, e.Title, e.Year, T("demo.requests.overview"), art, art, status,
                progress: status == Availability.Processing ? e.Progress : -1f);
        }

        List<RequestTitle> All() =>
            Extras.Select(x => ExtraTitle(x.Tmdb)).Concat(LibraryTitles().Where(i => i.TmdbId > 0).Select(FromLibrary)).ToList();

        public override Task<IReadOnlyList<RequestTitle>> Search(string query)
        {
            var q = (query ?? "").Trim();
            if (q.Length == 0) return Done<RequestTitle>(new RequestTitle[0]);
            lock (sync)
                return Done(All().Where(t => t.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(t => !t.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase)).Take(20));
        }

        public override Task<DiscoverPage> Discover(DiscoverList list, int page = 1, int? genreId = null)
        {
            if (page > 1) return Task.FromResult(new DiscoverPage(new RequestTitle[0]));
            lock (sync)
            {
                var lib = LibraryTitles().Where(i => i.TmdbId > 0).Select(FromLibrary).ToList();
                var extras = Extras.Select(x => ExtraTitle(x.Tmdb)).ToList();
                IEnumerable<RequestTitle> titles;
                switch (list)
                {
                    case DiscoverList.Trending:
                        titles = new[] { lib[2], extras[3], extras[0], extras[2], lib.First(t => t.Kind == MediaKind.Series), lib[5], extras[8], lib[9] };
                        break;
                    case DiscoverList.PopularMovies:
                    case DiscoverList.PopularSeries:
                        titles = lib.Concat(extras).Where(t => t.Kind == list.Kind());
                        break;
                    case DiscoverList.UpcomingMovies:
                        titles = extras.Where(t => t.Kind == MediaKind.Movie && t.Year >= 2026);
                        break;
                    default:
                        titles = extras.Where(t => t.Kind == MediaKind.Series && t.Status == Availability.Unknown);
                        break;
                }
                return Task.FromResult(new DiscoverPage(titles.ToList()));
            }
        }

        public override Task<IReadOnlyList<RequestGenre>> Genres(MediaKind kind) => Done(new[]
        {
            (28, T("requests.genre.action")), (18, T("requests.genre.drama")), (878, T("requests.genre.scifi")), (99, T("requests.genre.documentary")),
        }.Select((g, index) => new RequestGenre(g.Item1, g.Item2, Images.Art + Images.ArtTile + index, kind)));

        public override Task<RequestDetails> Details(MediaKind kind, int tmdbId)
        {
            lock (sync) return Task.FromResult(DetailsOf(kind, tmdbId));
        }

        /// <summary>
        /// Every second title only the service knows has a trailer (Android 67da25a). Android gives an example.com address;
        /// Tizen offers only YouTube addresses (its app is the only way to play one), so the demo's is a YouTube address with
        /// a made-up id of YouTube's shape (11 characters): the button shows for the shots, the TV's YouTube app finds no
        /// such video.
        /// </summary>
        public override Task<string> Trailer(MediaKind kind, int tmdbId) => Task.FromResult(
            Extras.Any(x => x.Tmdb == tmdbId && x.Kind == kind && x.Tmdb % 2 == 0)
                ? "https://www.youtube.com/watch?v=naviDemo" + (tmdbId % 1000).ToString("000", System.Globalization.CultureInfo.InvariantCulture) : null);

        RequestDetails DetailsOf(MediaKind kind, int tmdbId)
        {
            var t = All().FirstOrDefault(x => x.Kind == kind && x.TmdbId == tmdbId);
            if (t == null) return null;
            var seasons = kind != MediaKind.Series ? new List<RequestSeason>()
                : SeasonsOf(t, asked.TryGetValue(t.Key, out var a) ? a : new HashSet<int>());
            return new RequestDetails(t, seasons, can4k: true, partial: true, mediaId: tmdbId);
        }

        /// <summary>
        /// A series' seasons: the library's (available), Aurora's season 4 from the date of its next episode, Nordlicht's
        /// missing season 3 and coming season 4; titles only the service knows have theirs.
        /// </summary>
        static List<RequestSeason> SeasonsOf(RequestTitle t, HashSet<int> asked)
        {
            RequestSeason S(int n, int episodes, bool have, long? air = null) => new RequestSeason(n, episodes,
                have ? Availability.Available : asked.Contains(n) ? Availability.Processing : Availability.Unknown, air ?? Now - 400 * DayMs);
            var own = t.LibraryId != null ? Lib.Seasons(t.LibraryId).Result : new Season[0];
            switch (t.TmdbId)
            {
                case Aurora:
                    return own.Select(s => S(s.Number, s.EpisodeCount, true)).Concat(new[] { S(own.Count + 1, 8, false, Now + 46 * DayMs) }).ToList();
                case Nordlicht:
                    return own.Select(s => S(s.Number, s.EpisodeCount, true))
                        .Concat(new[] { S(own.Count + 1, 5, false), S(own.Count + 2, 6, false, Now + 60 * DayMs) }).ToList();
                // The service has not seen the library's season 2 yet.
                case StillWater:
                    return own.Select(s => S(s.Number, s.EpisodeCount, s.Number < 2)).ToList();
                default:
                    if (own.Count > 0) return own.Select(s => S(s.Number, s.EpisodeCount, true)).ToList();
                    int count = Extras.FirstOrDefault(x => x.Tmdb == t.TmdbId)?.Seasons ?? 1;
                    return Enumerable.Range(1, Math.Max(1, count)).Select(n => S(n, 6 + n, false)).ToList();
            }
        }

        public override Task<string> Request(MediaKind kind, int tmdbId, IReadOnlyList<int> seasons, bool is4k)
        {
            lock (sync)
            {
                var d = DetailsOf(kind, tmdbId);
                if (d == null) return Task.FromResult(T("demo.requests.unknown"));
                var key = d.Title.Key;
                var open = d.Seasons.Where(s => s.Status == Availability.Unknown).Select(s => s.Number).ToList();
                var want = kind == MediaKind.Series ? (seasons ?? open).Where(open.Contains).ToList() : new List<int>();
                if (kind == MediaKind.Series && want.Count == 0) return Task.FromResult(T("demo.requests.nothing_left"));
                if (kind == MediaKind.Movie && is4k)
                {
                    if (d.Title.Status4k != Availability.Unknown) return Task.FromResult(T("demo.requests.exists"));
                    asked4k.Add(key);
                }
                else
                {
                    if (kind == MediaKind.Movie && d.Title.Status != Availability.Unknown) return Task.FromResult(T("demo.requests.exists"));
                    if (!asked.TryGetValue(key, out var set)) asked[key] = set = new HashSet<int>();
                    foreach (var n in want.Count > 0 ? want : new List<int> { 0 }) set.Add(n);
                }
                requests.Insert(0, new MediaRequest(nextId++, DetailsOf(kind, tmdbId).Title, want, is4k, Clock.NowMs, RequestState.Approved));
                return Task.FromResult<string>(null);
            }
        }

        public override Task<IReadOnlyList<MediaRequest>> MyRequests()
        {
            lock (sync)
            {
                // Lichtfall (s3): available since yesterday, in the library.
                var lichtfall = LibraryTitles().FirstOrDefault(i => i.Title == "Lichtfall") is MediaItem l ? FromLibrary(l) : null;
                var list = requests.Select(r =>
                {
                    var now = r.Title.LibraryId == null && Extras.Any(x => x.Tmdb == r.Title.TmdbId) ? ExtraTitle(r.Title.TmdbId) : r.Title;
                    return new MediaRequest(r.Id, new RequestTitle(now.Kind, now.TmdbId, now.Title, now.Year, now.Overview, now.Poster, now.Backdrop,
                        r.Progress >= 0f ? Availability.Processing : now.Status, progress: r.Progress), r.Seasons, r.Is4k, r.RequestedAt, r.State,
                        r.Progress, r.MinutesLeft);
                }).ToList();
                if (lichtfall != null)
                    list.Add(new MediaRequest(3, lichtfall, requestedAt: Now - 9 * DayMs, state: RequestState.Completed, availableAt: Now - DayMs));
                // s3's order: what downloads first, then the newest.
                return Done(list.OrderByDescending(r => r.Progress >= 0f).ThenByDescending(r => r.RequestedAt));
            }
        }

        /// <summary>The demo's household may see everyone's requests (the bell's „Meine · Alle“).</summary>
        public override Task<bool> SeesAllRequests() => Task.FromResult(true);

        /// <summary>Since the service was made (the arrivals below; the preview's clock may be pinned, this one runs).</summary>
        readonly System.Diagnostics.Stopwatch age = System.Diagnostics.Stopwatch.StartNew();
        const long ArriveMs = 20_000L;

        /// <summary>
        /// The bell's titles (owner 2026-12-04, Android 1f2ae65): Lichtfall (available since yesterday: the first sync takes it
        /// as known), then two of the person's own and one of Leo's arrive <see cref="ArriveMs"/> after the start, so the list
        /// shows „Jetzt verfügbar“ once the bell is opened.
        /// </summary>
        public override async Task<IReadOnlyList<MediaRequest>> AvailableRequests(bool everyone, Func<int, bool> named = null)
        {
            var mine = await MyRequests().ConfigureAwait(false);
            lock (sync)
            {
                var all = LibraryTitles();
                var films = all.Where(i => i.Kind == MediaKind.Movie && i.TmdbId > 0 && i.Title != "Lichtfall").ToList();
                var series = all.FirstOrDefault(i => i.Kind == MediaKind.Series && i.TmdbId > 0 && Lib.Seasons(i.Id).Result.Count >= 2);
                var outp = mine.Where(r => r.State == RequestState.Completed).ToList();
                long since = age.ElapsedMilliseconds;
                void Arriving(int id, MediaItem i, long delay, IReadOnlyList<int> seasons = null, string by = "", bool own = true)
                {
                    if (i == null || since < delay) return;
                    var t = FromLibrary(i);
                    outp.Add(new MediaRequest(id, new RequestTitle(t.Kind, t.TmdbId, t.Title, t.Year, t.Overview, t.Poster, t.Backdrop,
                        Availability.Available, libraryId: t.LibraryId), seasons, requestedAt: Now - 3 * DayMs, state: RequestState.Completed,
                        availableAt: Now + delay, requestedBy: by, requesterAccount: own ? "" : "demo-leo", mine: own));
                }
                Arriving(501, films.ElementAtOrDefault(0), ArriveMs);
                Arriving(502, series, ArriveMs + 5_000, new[] { 2 });
                if (everyone) Arriving(503, films.ElementAtOrDefault(1), ArriveMs + 10_000, by: "Leo", own: false);
                return outp.OrderByDescending(r => r.AvailableAt).ToList();
            }
        }

        public override Task<IReadOnlyList<MediaIssue>> MyIssues()
        {
            lock (sync)
            {
                var aurora = LibraryTitles().FirstOrDefault(i => i.TmdbId == Aurora) is MediaItem a ? FromLibrary(a) : null;
                var list = issues.ToList();
                if (aurora != null) list.Add(new MediaIssue(1, aurora, IssueKind.Audio, 2, 4, Now - 2 * MinMs));
                return Done(list);
            }
        }

        public override Task<string> ReportIssue(MediaKind kind, int tmdbId, IssueKind issue, int season, int episode, string message)
        {
            lock (sync)
            {
                var d = DetailsOf(kind, tmdbId);
                if (d == null) return Task.FromResult(T("demo.requests.unknown"));
                issues.Insert(0, new MediaIssue(nextId++, d.Title, issue, season, episode, Clock.NowMs));
                return Task.FromResult<string>(null);
            }
        }

        static Task<IReadOnlyList<T>> Done<T>(IEnumerable<T> list) => Task.FromResult<IReadOnlyList<T>>(list.ToList());
    }
}
