using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Navi.Core.Data;
using Navi.Core.Player;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// A made-up library for the preview (config <c>ui.demo</c>, developer/API only, never on by default): the movies and
    /// series of the design's catalog (<c>Navi/Design/design-system/catalog.json</c>, with its art: landscape, aurora, lake)
    /// plus further made-up titles, so the long lists (Alle, Genres) scroll. Pictures are art names the design resolves
    /// (<see cref="Images.Art"/>). Genres follow the design's example pages (55, 153 … 166), Aurora's seasons and episodes
    /// its pages 58, 12 and 59; "Merken", watched marks, "Aus Weiterschauen entfernen" and "Aus „Als Nächstes“ entfernen"
    /// work on local state (gone with the process). Nothing leaves the TV. The port of Android's
    /// content/DemoLibrary.kt (no playIntent: the TV plays in Navi's own player).
    /// </summary>
    public sealed class DemoLibrary : MediaLibraryBase
    {
        public static readonly DemoLibrary Instance = new DemoLibrary();

        DemoLibrary() { }

        public override string Id => "demo";
        public override string Name => T("demo.library.name");
        public override string Description => T("demo.library.name");

        public override PluginStatus Status() => new PluginStatus(true, T("common.ready"));

        sealed class Item : MediaItem
        {
            readonly string id, title, overview, subtitle, seriesId, seriesName, poster, ageRating;
            readonly MediaKind kind;
            readonly int year, runtimeMinutes, seasonNumber, episodeNumber, seasonCount, endYear, trailerCount;
            /// <summary>As made up (a movie or episode: 1 = watched); marks and resets go over it (<see cref="Progress"/>, <see cref="Played"/>).</summary>
            readonly float baseProgress;
            readonly float rating;
            readonly long addedAt, lastPlayedAt, premiereAt;
            readonly bool basePlayed;
            readonly SeriesStatus status;
            readonly IReadOnlyList<string> genres;

            /// <summary>[poster]: a crop of the art, in the cycle of <see cref="PosterArt"/> (the art is landscape; the page crops it).</summary>
            public Item(string id, string title, MediaKind kind, string art, int year, int runtimeMinutes, string overview, string subtitle = "",
                float progress = 0f, string seriesId = null, string seriesName = null, int seasonNumber = 0, int episodeNumber = 0,
                IReadOnlyList<string> genres = null, float rating = 0f, long addedAt = 0L, bool played = false,
                int seasonCount = 0, string poster = null, long lastPlayedAt = 0L, string ageRating = null,
                SeriesStatus status = SeriesStatus.Unknown, int endYear = 0, long premiereAt = 0L, int trailerCount = 0)
            {
                this.id = id; this.title = title; this.kind = kind; Art = art; this.year = year; this.runtimeMinutes = runtimeMinutes;
                this.overview = overview; this.subtitle = subtitle; baseProgress = progress; this.seriesId = seriesId; this.seriesName = seriesName;
                this.seasonNumber = seasonNumber; this.episodeNumber = episodeNumber; this.genres = genres ?? new string[0]; this.rating = rating;
                this.addedAt = addedAt; basePlayed = played; this.seasonCount = seasonCount;
                this.poster = poster ?? art; this.lastPlayedAt = lastPlayedAt; this.ageRating = ageRating; this.status = status;
                this.endYear = endYear; this.premiereAt = premiereAt; this.trailerCount = trailerCount;
                SortName = SortNameOf(title);
            }

            public string Art { get; }
            bool IsSeries => kind == MediaKind.Series;
            /// <summary>A series' episodes (made up once; empty while they are being made).</summary>
            IReadOnlyList<Item> Own => IsSeries ? SeriesEpisodes(id) : (IReadOnlyList<Item>)new Item[0];

            public override string Id => id;
            public override string Title => title;
            public override MediaKind Kind => kind;
            public override int Year => year;
            public override int RuntimeMinutes => runtimeMinutes;
            public override string Overview => overview;
            public override string Subtitle => subtitle;
            /// <summary>A series: the share of its episodes watched; else where it stands (0 once marked or reset, like Jellyfin).</summary>
            public override float Progress
            {
                get
                {
                    if (IsSeries)
                    {
                        var e = Own;
                        return e.Count > 0 ? (float)e.Count(x => x.Played) / e.Count : baseProgress;
                    }
                    if (marks.ContainsKey(id) || resets.ContainsKey(id)) return 0f;
                    return baseProgress < 0.999f ? baseProgress : 0f;
                }
            }
            public override string SeriesId => seriesId;
            public override string SeriesName => seriesName;
            public override int SeasonNumber => seasonNumber;
            public override int EpisodeNumber => episodeNumber;
            public override IReadOnlyList<string> Genres => genres;
            public override float Rating => rating;
            public override long AddedAt => addedAt;
            public override bool Played
            {
                get
                {
                    if (IsSeries) { var e = Own; return e.Count > 0 && e.All(x => x.Played); }
                    return marks.TryGetValue(id, out var m) ? m : basePlayed || baseProgress >= 0.999f;
                }
            }
            public override int UnplayedCount => IsSeries ? Own.Count(x => !x.Played) : 0;
            public override long PositionMs => IsSeries ? 0L : (long)(runtimeMinutes * 60_000L * Progress);
            public override string AgeRating => ageRating;
            public override SeriesStatus Status => status;
            public override int EndYear => endYear;
            public override long PremiereAt => premiereAt;
            public override int TrailerCount => trailerCount;
            public override int SeasonCount => seasonCount;
            public override long LastPlayedAt => lastPlayedAt;
            public override int RemainingMinutes => (int)(runtimeMinutes * (1f - Progress));
            public override bool Favorite => favorites.ContainsKey(id);

            public override string Image(ImageKind kind, int maxWidth)
            {
                switch (kind)
                {
                    case ImageKind.Logo: return null;
                    case ImageKind.Poster: return Images.Art + poster;
                    default: return Images.Art + Art;
                }
            }

            /// <summary>As the server's sort names: lowercase, accents on their base letter.</summary>
            public string SortName { get; }

            static string SortNameOf(string title)
            {
                var d = title.ToLowerInvariant().Normalize(NormalizationForm.FormD);
                var s = new StringBuilder(d.Length);
                foreach (var c in d)
                {
                    var cat = CharUnicodeInfo.GetUnicodeCategory(c);
                    if (cat != UnicodeCategory.NonSpacingMark && cat != UnicodeCategory.SpacingCombiningMark && cat != UnicodeCategory.EnclosingMark) s.Append(c);
                }
                return s.ToString();
            }
        }

        static readonly ConcurrentDictionary<string, bool> favorites = new ConcurrentDictionary<string, bool>();

        /// <summary>The local state goes (the checks start from the made-up library).</summary>
        public static void Forget()
        {
            marks.Clear();
            resets.Clear();
            hiddenNextUp.Clear();
            favorites.Clear();
        }

        /// <summary>Watched marks (<see cref="SetPlayed"/>): id → watched; a mark also forgets the position (Jellyfin does).</summary>
        static readonly ConcurrentDictionary<string, bool> marks = new ConcurrentDictionary<string, bool>();
        /// <summary>Positions forgotten (<see cref="ResetProgress"/>).</summary>
        static readonly ConcurrentDictionary<string, bool> resets = new ConcurrentDictionary<string, bool>();
        /// <summary>Series out of "Als Nächstes" (<see cref="HideNextUp"/>): series id → the episode that was next.</summary>
        static readonly ConcurrentDictionary<string, string> hiddenNextUp = new ConcurrentDictionary<string, string>();

        const long DayMs = 24 * 3600_000L;
        /// <summary>"Now" for the made-up days added (the process's start: steady while it runs; the preview's pinned clock).</summary>
        static readonly long Now = Clock.NowMs;

        /// <summary>The design's eight genres (23/24), in its order.</summary>
        static readonly string[] GenreNames = { "Drama", "Abenteuer", "Science-Fiction", "Dokumentation", "Komödie", "Thriller", "Familie", "Animation" };

        // catalog.json: film-* and serie-* in order, then made-up titles (the design's card cycle, tile_art).
        static readonly (string title, string art)[] MovieTitles = new[]
        {
            ("Echoes", "landscape"), ("Orion", "aurora"), ("Sturmküste", "lake"), ("Morgenrot", "landscape"), ("Nebelpfad", "lake"),
            ("Horizont", "lake"), ("Die Brücke", "landscape"), ("Eiswind", "aurora"), ("Lichtfall", "lake"), ("Das Archiv", "landscape"),
        }.Concat(new[] { "Polarnacht", "Gezeiten", "Silberwald", "Nordwind", "Glutrot", "Mondsee", "Sternfall", "Weitblick", "Bergruf",
            "Kaltfront", "Seewind", "Talgrund", "Frühlicht", "Firnfeld", "Grenzland", "Hochmoor", "Inselzeit", "Lawinenwinter",
            "Nachtzug", "Ostwind", "Quellgrund", "Randzone", "Schneeblind", "Uferlos", "Wolkenbruch", "Zwielicht" }
            .Select((n, i) => (n, Tile(i)))).ToArray();

        static readonly (string title, string art)[] SeriesTitles = new[]
        {
            ("Aurora", "lake"), ("Nordlicht", "aurora"), ("Still Water", "lake"), ("Monolith", "landscape"), ("Valley", "lake"),
            ("Der Aufbruch", "lake"), ("Zwischenwelten", "landscape"), ("Hafenstadt", "aurora"), ("Farnland", "lake"), ("Rotfels", "landscape"),
        }.Concat(new[] { "Bergwacht", "Dünenland", "Eisgrenze", "Fjordnächte", "Gipfelsturm", "Heimathafen", "Kometen", "Leuchtfeuer",
            "Moorland", "Nebelinseln", "Passhöhe", "Sternwarte", "Tiefsee", "Wildwasser" }
            .Select((n, i) => (n, Tile(i + 2)))).ToArray();

        /// <summary>The i-th picture of the design's card cycle (<c>tile_art</c>), as an art name (<see cref="Images.ArtTile"/>).</summary>
        static string Tile(int i) => Images.ArtTile + i;

        /// <summary>
        /// Design 55/153…159 (65/160…166): every genre but Drama is a window of five along the ten catalog titles (wrapping),
        /// Drama has its own five; the made-up titles get one genre each.
        /// </summary>
        static IReadOnlyList<string> GenresOf(int i, MediaKind kind)
        {
            if (i >= 10) return new[] { GenreNames[i % GenreNames.Length] };
            var drama = kind == MediaKind.Series ? i < 5 : MovieDrama.Contains(i);
            var windows = Enumerable.Range(1, GenreNames.Length - 1).Where(g => (i - (g - 1) + 10) % 10 < 5).Select(g => GenreNames[g]);
            return (drama ? new[] { GenreNames[0] } : new string[0]).Concat(windows).ToList();
        }

        static readonly HashSet<int> MovieDrama = new HashSet<int> { 0, 1, 3, 5, 6 };

        static string Overview(int i)
        {
            switch (i % 5)
            {
                case 0: return T("demo.media.overview_0");
                case 1: return T("demo.media.overview_1");
                case 2: return T("demo.media.overview_2");
                case 3: return T("demo.media.overview_3");
                default: return T("demo.media.overview_4");
            }
        }

        /// <summary>
        /// The overviews' facts (design 02–04), made up but steady: a rating from 6.0 to 8.4, the days added in the catalog's
        /// order (the newest first, so "Neu hinzugefügt" and Für dich's row keep the design's order; the first few within
        /// two weeks: „Neu“), some movies started or watched, some series being watched.
        /// </summary>
        static float Rating(int i) => 6f + (i * 37 % 25) / 10f;
        static long Added(int i, int days) => Now - (i * days + 1) * DayMs;
        /// <summary>What was watched, [hours] apart in the catalog's order (the first a few hours ago); 0 = never.</summary>
        static long LastPlayed(int i, int hours, bool watched) => watched ? Now - (i + 1) * hours * 3600_000L : 0L;

        /// <summary>The poster crops cycle through the design's art (render 02 uses the rooms' pictures too).</summary>
        static readonly string[] PosterArt = { "landscape", "aurora", "lake", "bedroom", "kitchen", "living-room" };

        static readonly Lazy<List<Item>> movies = new Lazy<List<Item>>(() => MovieTitles.Select((m, i) =>
        {
            // Started: the five of the design's "Weiterschauen" row (Orion, Nebelpfad, Eiswind, Lichtfall, Das Archiv) and a
            // few made-up ones; watched: every fourth of the others.
            var progress = Started.TryGetValue(i, out var st) ? st : i >= 10 && i % 11 == 3 ? 0.33f : 0f;
            var played = progress == 0f && i % 4 == 2;
            return new Item("m" + i, m.title, MediaKind.Movie, m.art, i == 0 ? 2025 : 2025 - i % 8, i == 0 ? 156 : 88 + (i * 13) % 60,
                i == 0 ? T("demo.media.echoes") : Overview(i), genres: GenresOf(i, MediaKind.Movie), progress: progress,
                rating: Rating(i), addedAt: Added(i, 3), played: played, poster: PosterArt[i % PosterArt.Length],
                lastPlayedAt: LastPlayed(i, 9, progress > 0f || played), ageRating: Ages[i % Ages.Length],
                trailerCount: i == 0 ? 1 : 0);
        }).ToList());

        static readonly Dictionary<int, float> Started = new Dictionary<int, float> { [1] = 0.62f, [4] = 0.25f, [7] = 0.86f, [8] = 0.41f, [9] = 0.58f };
        static readonly string[] Ages = { "CH-12", "CH-16", "CH-6", "TV-14", "CH-12", "PG-13", "CH-0", "CH-16" };

        /// <summary>Echoes' trailer (design 11's film; the Trailer button under „Mehr“).</summary>
        static readonly Lazy<Item> trailer = new Lazy<Item>(() =>
            new Item("m0:trailer", T("demo.media.trailer", MovieTitles[0].title), MediaKind.Other, MovieTitles[0].art, 2025, 2, null));

        /// <summary>
        /// Episodes watched per series (12 each, 2 seasons of 6): the design's "Als Nächstes" (Nordlicht S1 · F3, Still Water
        /// S2 · F1 started, Monolith S1 · F6, Hafenstadt S2 · F2) and made-up ones; every fifth from 4 on watched whole.
        /// Aurora's own episodes say its state (design 12: season 1 and three of season 2, the fourth started).
        /// </summary>
        static int WatchedOf(int i) =>
            Watching.TryGetValue(i, out var n) ? n : i % 5 == 4 ? 12 : i >= 10 && i % 4 == 1 ? 3 + i % 5 : 0;

        static readonly Dictionary<int, int> Watching = new Dictionary<int, int> { [1] = 2, [2] = 6, [3] = 5, [7] = 7 };

        static readonly Lazy<List<Item>> series = new Lazy<List<Item>>(() => SeriesTitles.Select((s, i) =>
        {
            bool watching = i == 0 || WatchedOf(i) >= 1 && WatchedOf(i) <= 11;
            return new Item("s" + i, s.title, MediaKind.Series, s.art, 2023 - i % 6, 0,
                i == 0 ? T("demo.media.aurora") : Overview(i + 2), genres: GenresOf(i, MediaKind.Series),
                rating: Rating(i + 3), addedAt: Added(i, 4),
                seasonCount: i == 0 ? Aurora.Length : 2, poster: PosterArt[(i + 2) % PosterArt.Length],
                // The design's order of "Als Nächstes": Aurora, Nordlicht, Still Water, Monolith, Hafenstadt.
                lastPlayedAt: LastPlayed(i, 7, watching || WatchedOf(i) > 0), ageRating: Ages[(i + 4) % Ages.Length],
                status: i % 3 == 2 ? SeriesStatus.Ended : SeriesStatus.Continuing,
                endYear: i % 3 == 2 ? 2025 - i % 3 : 0);
        }).ToList());

        /// <summary>Aurora's next episode, not aired yet (c1's badge line: „Nächste Folge: 14. Jan. (S4 · F1)“).</summary>
        static readonly Lazy<Item> auroraNext = new Lazy<Item>(() =>
        {
            var s = series.Value[0];
            return new Item(s.Id + "e4.1", T("demo.media.aurora_next"), MediaKind.Episode, "lake", s.Year, 48, null, seriesId: s.Id,
                seriesName: s.Title, seasonNumber: Aurora.Length + 1, episodeNumber: 1, premiereAt: Now + 46 * DayMs);
        });

        // Aurora's seasons from the design (58: Staffel 1, 12: Staffel 2, 59: Staffel 3): title, minutes, art.
        static readonly (string title, int minutes, string art)[][] Aurora =
        {
            new[] { ("Der Anfang", 47, "lake"), ("Das Signal", 44, "aurora"), ("Die Reise", 48, "landscape"),
                ("Ferne Sterne", 46, "aurora"), ("Ankunft", 49, "lake") },
            new[] { ("Ankunft", 48, "lake"), ("Ferne Welten", 46, "landscape"), ("Aufbruch", 49, "aurora"),
                ("Die verlorene Stadt", 51, "lake"), ("Heimkehr", 47, "landscape") },
            new[] { ("Neuer Horizont", 47, "lake"), ("Verborgene Signale", 46, "aurora"), ("Die Karte", 48, "landscape"),
                ("Fremde Spuren", 45, "lake"), ("Konvergenz", 47, "landscape") },
        };

        static readonly string[] EpisodeTitles = { "Der Anfang", "Das Signal", "Die Reise", "Ferne Sterne", "Ankunft", "Heimkehr",
            "Neuer Horizont", "Die Karte" };

        /// <summary>The episodes are being made up (a series' facts ask none meanwhile).</summary>
        [ThreadStatic] static bool making;

        static readonly Lazy<Dictionary<string, List<Item>>> episodes = new Lazy<Dictionary<string, List<Item>>>(() =>
        {
            making = true;
            try { return MakeEpisodes(); }
            finally { making = false; }
        });

        static Dictionary<string, List<Item>> MakeEpisodes()
        {
            var m = new Dictionary<string, List<Item>>();
            var all = series.Value;
            for (int si = 0; si < all.Count; si++)
            {
                var s = all[si];
                var seasons = si == 0 ? Aurora.Length : 2;
                int watched = WatchedOf(si);
                for (int season = 1; season <= seasons; season++)
                {
                    var list = new List<Item>();
                    if (si == 0)
                    {
                        var eps = Aurora[season - 1];
                        for (int e = 0; e < eps.Length; e++)
                        {
                            var progress = season == 2 && e == 3 ? 0.76f : season == 1 || season == 2 && e < 3 ? 1f : 0f;
                            // The one being watched when the series was; the watched ones a day before.
                            var last = progress == 0f ? 0L : s.LastPlayedAt - (progress < 1f ? 0L : DayMs);
                            list.Add(new Item(s.Id + "e" + season + "." + (e + 1), eps[e].title, MediaKind.Episode, eps[e].art, s.Year, eps[e].minutes,
                                EpisodeText(season, e), progress: progress, seriesId: s.Id, seriesName: s.Title, seasonNumber: season,
                                episodeNumber: e + 1, lastPlayedAt: last));
                        }
                    }
                    else
                    {
                        for (int e = 0; e < 6; e++)
                        {
                            int k = (season - 1) * 6 + e;
                            // Still Water's next one is started (the design's bar on its card).
                            var progress = k < watched ? 1f : k == watched && si == 2 ? 0.12f : 0f;
                            var title = EpisodeTitles[(e + si + season) % EpisodeTitles.Length];
                            list.Add(new Item(s.Id + "e" + season + "." + (e + 1), title, MediaKind.Episode, Tile(e + si), s.Year, 42 + (e * 3 + si) % 12,
                                Overview(e + si), progress: progress, seriesId: s.Id, seriesName: s.Title, seasonNumber: season, episodeNumber: e + 1,
                                lastPlayedAt: progress > 0f ? s.LastPlayedAt - Math.Max(0, watched - k) * DayMs : 0L));
                        }
                    }
                    m[s.Id + ":" + season] = list;
                }
            }
            return m;
        }

        /// <summary>Aurora's episode texts from the design (season 2 as on page 12, the first of seasons 1 and 3).</summary>
        static string EpisodeText(int season, int e)
        {
            switch (season * 10 + e)
            {
                case 10: return T("demo.media.aurora_1_1");
                case 20: return T("demo.media.aurora_2_1");
                case 21: return T("demo.media.aurora_2_2");
                case 22: return T("demo.media.aurora_2_3");
                case 23: return T("demo.media.aurora_2_4");
                case 24: return T("demo.media.aurora_2_5");
                case 30: return T("demo.media.aurora_3_1");
                default: return Overview(season + e);
            }
        }

        /// <summary>[kind]'s titles; any other kind (the API's search over both) the movies and the series.</summary>
        static List<Item> All(MediaKind kind)
        {
            switch (kind)
            {
                case MediaKind.Series: return series.Value;
                case MediaKind.Movie: return movies.Value;
                default: return movies.Value.Concat(series.Value).ToList();
            }
        }

        /// <summary>[seriesId]'s episodes in order (none while they are being made up: the series' facts ask them).</summary>
        static IReadOnlyList<Item> SeriesEpisodes(string seriesId)
        {
            if (making) return new Item[0];
            return episodes.Value.Keys.Where(k => k.StartsWith(seriesId + ":", StringComparison.Ordinal))
                .OrderBy(k => int.Parse(k.Substring(k.IndexOf(':') + 1), CultureInfo.InvariantCulture))
                .SelectMany(k => episodes.Value[k]).ToList();
        }

        static Item Find(string id) =>
            movies.Value.FirstOrDefault(i => i.Id == id) ?? series.Value.FirstOrDefault(i => i.Id == id)
            ?? episodes.Value.Values.Select(list => list.FirstOrDefault(i => i.Id == id)).FirstOrDefault(i => i != null)
            ?? (trailer.Value.Id == id ? trailer.Value : null);

        static bool Matches(string title, string text) => title.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

        // ---- IMediaLibrary --------------------------------------------------------------------------------------------

        public override Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5) =>
            Done(movies.Value.Concat(series.Value).Where(i => Matches(i.Title, query)).Take(limit));

        /// <summary>Like Jellyfin's resume list: every started movie and episode, the last watched first.</summary>
        public override Task<IReadOnlyList<MediaItem>> ContinueWatching(int limit = 1) =>
            Done(movies.Value.Concat(episodes.Value.Values.SelectMany(l => l)).Where(i => i.Progress >= 0.01f && i.Progress <= 0.95f && !i.Played)
                .OrderByDescending(i => i.LastPlayedAt).Take(limit));

        /// <summary>Like a library's server: filters, the sort (the name breaking ties; <see cref="MediaQuery.Reversed"/>), the page.</summary>
        public override Task<MediaPage> Items(MediaQuery query)
        {
            IEnumerable<Item> list = All(query.Kind);
            if (query.Genre != null) list = list.Where(i => i.Genres.Contains(query.Genre));
            if (query.Favorites) list = list.Where(i => i.Favorite);
            if (query.Unplayed) list = list.Where(i => !i.Played);
            if (query.Resumable) list = list.Where(i => i.Progress >= 0.01f && i.Progress <= 0.99f && !i.Played);
            if (query.Year > 0) list = list.Where(i => i.Year == query.Year);
            if (query.Search != null) list = list.Where(i => Matches(i.Title, query.Search));
            var byName = StringComparer.Ordinal;
            bool r = query.Reversed;
            switch (query.Sort)
            {
                case MediaSort.Name: list = r ? list.OrderByDescending(i => i.SortName, byName) : list.OrderBy(i => i.SortName, byName); break;
                case MediaSort.Added: list = list.OrderBy(i => r ? i.AddedAt : -i.AddedAt).ThenBy(i => i.SortName, byName); break;
                case MediaSort.Released: list = list.OrderBy(i => r ? i.Year : -i.Year).ThenBy(i => i.SortName, byName); break;
                case MediaSort.Rating: list = list.OrderBy(i => r ? i.Rating : -i.Rating).ThenBy(i => i.SortName, byName); break;
                case MediaSort.Played: list = list.OrderBy(i => r ? i.LastPlayedAt : -i.LastPlayedAt).ThenBy(i => i.SortName, byName); break;
            }
            // The A–Z jump's count: the titles whose sort name comes before the bound.
            if (query.NameLessThan != null) list = list.Where(i => string.CompareOrdinal(i.SortName, query.NameLessThan) < 0);
            var all = list.ToList();
            return Task.FromResult(new MediaPage(all.Skip(query.Start).Take(query.Limit).ToList<MediaItem>(), all.Count));
        }

        public override Task<IReadOnlyList<Genre>> Genres(MediaKind kind) =>
            Task.FromResult<IReadOnlyList<Genre>>(GenreNames.Select((g, i) => new Genre(g, g, Images.Art + Tile(i))).ToList());

        public override Task<IReadOnlyList<int>> Years(MediaKind kind) =>
            Task.FromResult<IReadOnlyList<int>>(All(kind).Select(i => i.Year).Distinct().OrderByDescending(y => y).ToList());

        public override async Task<MediaDetails> Details(string id)
        {
            var item = Find(id);
            if (item == null) return null;
            var list = All(item.Kind);
            var i = list.IndexOf(item);
            var similar = i < 0 ? new List<MediaItem>() : Enumerable.Range(1, 5).Select(k => (MediaItem)list[(i + k) % list.Count]).ToList();
            var seasons = item.Kind == MediaKind.Series ? await Seasons(id).ConfigureAwait(false) : new Season[0];
            return new MediaDetails(item, item.Genres, similar, seasons, id == series.Value[0].Id ? auroraNext.Value : null,
                item.TrailerCount > 0 ? new MediaItem[] { trailer.Value } : new MediaItem[0]);
        }

        public override Task<IReadOnlyList<Season>> Seasons(string seriesId)
        {
            var s = series.Value.FirstOrDefault(i => i.Id == seriesId);
            if (s == null) return Task.FromResult<IReadOnlyList<Season>>(new Season[0]);
            var count = ReferenceEquals(s, series.Value[0]) ? Aurora.Length : 2;
            return Task.FromResult<IReadOnlyList<Season>>(Enumerable.Range(1, count).Select(n =>
            {
                var eps = episodes.Value.TryGetValue(seriesId + ":" + n, out var l) ? l : new List<Item>();
                return new Season(seriesId + ":" + n, seriesId, n, T("media.season", n), eps.Count, eps.Count(e => !e.Played),
                    eps.Count > 0 ? Images.Art + eps[0].Art : null);
            }).ToList());
        }

        public override Task<IReadOnlyList<MediaItem>> Episodes(string seriesId, string seasonId)
        {
            // The player's own demo series (its test clips: the menu's Folgen and ⏮).
            if (seriesId == DemoMedia.Series) return Task.FromResult(DemoMedia.Episodes());
            if (seasonId != null) return Done(episodes.Value.TryGetValue(seasonId, out var l) ? l : new List<Item>());
            return Done(SeriesEpisodes(seriesId));
        }

        /// <summary>
        /// Like Jellyfin's Next Up: the started episode, else the one after the last watched (the first when none was); null
        /// when every episode is watched.
        /// </summary>
        public override Task<MediaItem> NextUp(string seriesId) => Task.FromResult<MediaItem>(Next(seriesId));

        static Item Next(string seriesId)
        {
            var all = SeriesEpisodes(seriesId);
            var started = all.FirstOrDefault(e => e.Progress >= 0.01f && e.Progress <= 0.95f && !e.Played);
            if (started != null) return started;
            int last = -1;
            for (int i = 0; i < all.Count; i++) if (all[i].Played) last = i;
            return all.Skip(last + 1).FirstOrDefault(e => !e.Played);
        }

        /// <summary>Every series with a watched or started episode and one to come, the last watched first, without the hidden.</summary>
        public override Task<IReadOnlyList<MediaItem>> NextUpList(int limit = 100)
        {
            return Done(series.Value.Where(s => SeriesEpisodes(s.Id).Any(e => e.Played || e.Progress >= 0.01f))
                .OrderByDescending(s => s.LastPlayedAt)
                .Select(s => Next(s.Id) is Item e && Shown(s.Id, e.Id) ? e : null).Where(e => e != null).Take(limit));
        }

        /// <summary>Whether [episodeId] shows for [seriesId] in "Als Nächstes": hidden while it is the one hidden; another one ends that.</summary>
        static bool Shown(string seriesId, string episodeId)
        {
            if (!hiddenNextUp.TryGetValue(seriesId, out var hidden)) return true;
            if (hidden == episodeId) return false;
            hiddenNextUp.TryRemove(seriesId, out _);
            return true;
        }

        public override Task HideNextUp(string seriesId, string episodeId)
        {
            hiddenNextUp[seriesId] = episodeId;
            return Task.CompletedTask;
        }

        public override Task SetFavorite(string id, bool favorite)
        {
            if (favorite) favorites[id] = true;
            else favorites.TryRemove(id, out _);
            return Task.CompletedTask;
        }

        /// <summary>A series or season marks its episodes; every mark forgets the position.</summary>
        public override Task SetPlayed(string id, bool played)
        {
            IEnumerable<Item> targets = series.Value.Any(s => s.Id == id) ? SeriesEpisodes(id)
                : episodes.Value.TryGetValue(id, out var season) ? (IEnumerable<Item>)season
                : Find(id) is Item one ? new[] { one } : new Item[0];
            foreach (var t in targets) { marks[t.Id] = played; resets.TryRemove(t.Id, out _); }
            return Task.CompletedTask;
        }

        public override Task ResetProgress(string id)
        {
            resets[id] = true;
            return Task.CompletedTask;
        }

        // Navi's player plays the Mac's test clips (DemoMedia: preview only).
        public override bool CanStream => true;

        public override Task<PlaybackSource> Playback(string itemId, PlaybackDevice device, long startMs = -1, int? audioIndex = null,
            int? subtitleIndex = null, PlaybackFallback fallback = PlaybackFallback.None) =>
            Task.FromResult(DemoMedia.Playback(itemId, device, startMs, audioIndex, subtitleIndex, fallback));

        public override Task Report(PlaybackReport report)
        {
            DemoMedia.Report(report);
            return Task.CompletedTask;
        }

        static Task<IReadOnlyList<MediaItem>> Done(IEnumerable<MediaItem> items) => Task.FromResult<IReadOnlyList<MediaItem>>(items.ToList());
    }
}
