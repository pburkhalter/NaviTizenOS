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
            readonly int basePlayCount;

            /// <summary>[poster]: a crop of the art, in the cycle of <see cref="PosterArt"/> (the art is landscape; the page crops it).</summary>
            public Item(string id, string title, MediaKind kind, string art, int year, int runtimeMinutes, string overview, string subtitle = "",
                float progress = 0f, string seriesId = null, string seriesName = null, int seasonNumber = 0, int episodeNumber = 0,
                IReadOnlyList<string> genres = null, float rating = 0f, long addedAt = 0L, bool played = false,
                int seasonCount = 0, string poster = null, long lastPlayedAt = 0L, string ageRating = null,
                SeriesStatus status = SeriesStatus.Unknown, int endYear = 0, long premiereAt = 0L, int trailerCount = 0,
                int studio = -1, bool uhd = false, bool subs = false, IReadOnlyList<string> langs = null, int playCount = 0)
            {
                this.id = id; this.title = title; this.kind = kind; Art = art; this.year = year; this.runtimeMinutes = runtimeMinutes;
                this.overview = overview; this.subtitle = subtitle; baseProgress = progress; this.seriesId = seriesId; this.seriesName = seriesName;
                this.seasonNumber = seasonNumber; this.episodeNumber = episodeNumber; this.genres = genres ?? new string[0]; this.rating = rating;
                this.addedAt = addedAt; basePlayed = played; this.seasonCount = seasonCount;
                this.poster = poster ?? art; this.lastPlayedAt = lastPlayedAt; this.ageRating = ageRating; this.status = status;
                this.endYear = endYear; this.premiereAt = premiereAt; this.trailerCount = trailerCount;
                Studio = studio; Uhd = uhd; Subs = subs; Langs = langs ?? new string[0]; basePlayCount = playCount;
                SortName = SortNameOf(title);
            }

            public string Art { get; }
            /// <summary>Phase 2's facts: a studio or network (index), 4K, subtitles, sound tracks (ISO 639-2).</summary>
            public int Studio { get; }
            public bool Uhd { get; }
            public bool Subs { get; }
            public IReadOnlyList<string> Langs { get; }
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
            public override int PlayCount => Played ? Math.Max(1, basePlayCount) : 0;
            /// <summary>Made-up TMDB numbers (H2's requests, <see cref="DemoRequests"/>; Android f542272): films 10000 + n, series 20000 + n.</summary>
            public override int TmdbId => kind == MediaKind.Movie || kind == MediaKind.Series
                ? int.TryParse(id.Substring(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n)
                    ? n + (kind == MediaKind.Movie ? 10_000 : 20_000) : 0
                : 0;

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
            "Nachtzug", "Ostwind", "Quellgrund", "Randzone", "Schneeblind", "Uferlos", "Wolkenbruch", "Zwielicht",
            // e5's collection „Die Orion-Reihe“: Orion and its two sequels.
            "Orion – Das Echo", "Orion – Heimkehr" }
            .Select((n, i) => (n, Tile(i)))).ToArray();

        /// <summary>The years the catalog's rule would give the Orion films differently (e5: 2021, 2023, 2025).</summary>
        static readonly Dictionary<int, int> YearsOf = new Dictionary<int, int> { [1] = 2021, [36] = 2023, [37] = 2025 };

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
            return new Item("m" + i, m.title, MediaKind.Movie, m.art, YearsOf.TryGetValue(i, out var y) ? y : i == 0 ? 2025 : 2025 - i % 8,
                i == 0 ? 156 : 88 + (i * 13) % 60,
                i == 0 ? T("demo.media.echoes") : Overview(i), genres: GenresOf(i, MediaKind.Movie), progress: progress,
                rating: Rating(i), addedAt: Added(i, 3), played: played, poster: PosterArt[i % PosterArt.Length],
                lastPlayedAt: LastPlayed(i, 9, progress > 0f || played), ageRating: Ages[i % Ages.Length],
                trailerCount: i == 0 ? 1 : 0, studio: (i * 7) % Studios_.Length, uhd: i % 6 == 0, subs: i % 3 != 1,
                langs: i % 2 == 0 ? new[] { "ger", "eng" } : new[] { "ger" }, playCount: i % 8 == 2 ? 2 : 1);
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
                endYear: i % 3 == 2 ? 2025 - i % 3 : 0, studio: i % Networks.Length, uhd: i % 5 == 0, subs: i % 3 != 2,
                langs: i % 2 == 1 ? new[] { "ger", "eng" } : new[] { "ger" });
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
            movies.Value.FirstOrDefault(i => i.Id == id) ?? series.Value.FirstOrDefault(i => i.Id == id) ?? (id == OrionId ? orionSet.Value : null)
            ?? episodes.Value.Values.Select(list => list.FirstOrDefault(i => i.Id == id)).FirstOrDefault(i => i != null)
            ?? (trailer.Value.Id == id ? trailer.Value : null)
            ?? extras.Value.FirstOrDefault(i => i.Id == id);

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
            if (query.Played) list = list.Where(i => i.Played);
            if (query.Studio != null) list = list.Where(i => StudioId(i) == query.Studio);
            if (query.Uhd) list = list.Where(i => i.Uhd);
            if (query.Subtitles) list = list.Where(i => i.Subs);
            if (query.AudioLanguage != null) list = list.Where(i => i.Langs.Contains(query.AudioLanguage));
            if (query.AgeRatings != null) list = list.Where(i => query.AgeRatings.Contains(i.AgeRating));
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
                item.TrailerCount > 0 ? new MediaItem[] { trailer.Value } : new MediaItem[0],
                people: CastOf(item), extras: item.Id == movies.Value[0].Id ? extras.Value.ToList<MediaItem>() : null, collection: CollectionRefOf(item));
        }

        // ---- phase 2: similar, the last finished, people, collections, studios, ratings -------------------------------------

        public override string Account => activeAccount;

        // ---- profiles (I1): three demo accounts, one with the design's picture ----

        volatile string activeAccount = "demo";
        readonly List<LibraryAccount> demoAccounts = new List<LibraryAccount>
        {
            // A user name as Jellyfin keeps them (owner 2026-11-29, Android d7b94b3): Navi shows „Anna Keller“, greets „Anna“.
            new LibraryAccount("demo", "anna.keller"),
            new LibraryAccount("demo-ben", "Ben"),
            new LibraryAccount("demo-kids", T("demo.profile.kids"), Images.Art + "aurora"),
        };

        public override Task<IReadOnlyList<LibraryAccount>> Accounts()
        {
            lock (demoAccounts) return Task.FromResult<IReadOnlyList<LibraryAccount>>(demoAccounts.ToList());
        }

        public override async Task<IReadOnlyList<LibraryAccount>> PublicAccounts() =>
            (await Accounts().ConfigureAwait(false)).Concat(new[] { new LibraryAccount(DemoVisit, T("demo.profile.visit")) }).ToList();

        /// <summary>The visit's account: on the phone page's list, added by the demo's code (<see cref="BeginAccountLogin"/>).</summary>
        const string DemoVisit = "demo-guest";
        /// <summary>The demo's code approves itself after this long.</summary>
        internal static long DemoApproveMs = 8_000L;

        public override bool AddsAccounts => true;

        /// <summary>„Profil hinzufügen“ in the demo (owner 2026-12-05, Android 46dd7b4): a code that approves itself after a moment (the visit), no network.</summary>
        public override Task<AccountLogin> BeginAccountLogin() =>
            Task.FromResult<AccountLogin>(new DemoLogin(this, DateTime.UtcNow.AddMilliseconds(DemoApproveMs), (100_000 + new Random().Next(900_000)).ToString()));

        sealed class DemoLogin : AccountLogin
        {
            readonly DemoLibrary lib;
            readonly DateTime at;
            readonly string code;

            public DemoLogin(DemoLibrary lib, DateTime at, string code) { this.lib = lib; this.at = at; this.code = code; }

            public override string Code => code;
            public override string Hint => T("demo.profile.add_hint");

            public override Task<LibraryAccount> Poll()
            {
                if (DateTime.UtcNow < at) return Task.FromResult<LibraryAccount>(null);
                var visit = new LibraryAccount(DemoVisit, T("demo.profile.visit"));
                lock (lib.demoAccounts) if (lib.demoAccounts.All(a => a.Id != visit.Id)) lib.demoAccounts.Add(visit);
                return Task.FromResult(visit);
            }
        }

        public override async Task<string> SignIn(string name, string password)
        {
            var a = (await PublicAccounts().ConfigureAwait(false)).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (a == null) return T("demo.profile.unknown");
            lock (demoAccounts) if (demoAccounts.All(x => x.Id != a.Id)) demoAccounts.Add(a);
            return null;
        }

        public override Task<bool> SwitchAccount(string id)
        {
            lock (demoAccounts) if (demoAccounts.All(x => x.Id != id)) return Task.FromResult(false);
            activeAccount = id;
            return Task.FromResult(true);
        }

        public override Task SignOutAccount(string id)
        {
            lock (demoAccounts)
            {
                demoAccounts.RemoveAll(x => x.Id == id);
                if (activeAccount == id) activeAccount = demoAccounts.FirstOrDefault()?.Id ?? "demo";
            }
            return Task.CompletedTask;
        }

        public override Task<MediaItem> LastFinished(MediaKind kind)
        {
            if (kind == MediaKind.Movie)
                return Task.FromResult<MediaItem>(movies.Value.Where(i => i.Played).OrderByDescending(i => i.LastPlayedAt).FirstOrDefault());
            var sid = episodes.Value.Values.SelectMany(l => l).Where(i => i.Played).OrderByDescending(i => i.LastPlayedAt).FirstOrDefault()?.SeriesId;
            return Task.FromResult<MediaItem>(sid == null ? null : series.Value.FirstOrDefault(i => i.Id == sid));
        }

        public override Task<IReadOnlyList<MediaItem>> Similar(string id, int limit = 20)
        {
            var item = Find(id);
            if (item == null) return Done(new Item[0]);
            var list = All(item.Kind);
            var i = list.IndexOf(item);
            if (i < 0) return Done(new Item[0]);
            return Done(Enumerable.Range(1, Math.Min(limit, list.Count - 1)).Select(k => list[(i + k * 3) % list.Count]).Distinct());
        }

        /// <summary>e2's cast (Aurora's and, from a pool, every other title's): six people each, Aurora twelve more.</summary>
        static readonly string[] People = { "Lena Varga", "Jon Aellig", "Mira Solano", "Theo Brandt", "Ida Kessler", "Elias Moor",
            "Noa Frei", "Sami Keller", "Lou Berger", "Rafi Odermatt", "Tessa Lind", "Jakob Imhof" };
        static readonly string[] Roles = { "Mara Venn", "Ilan Brook", "Dr. Ada Kern", "Kapitän Roe", "Juno", "Tavi", "Pilotin Sera", "Funker Ode",
            "Lotsin Ivy", "Arzt Neel", "Kartografin Una", "Wächter Bo" };
        static readonly string[] Portraits = { "lake", "aurora", "landscape" };

        static Person PersonOf(int i, string role, PersonKind kind = PersonKind.Actor) =>
            new Person("p" + i, People[i], role, kind, Images.Art + Portraits[i % Portraits.Length]);

        static List<Person> CastOf(Item item)
        {
            if (item.Kind != MediaKind.Movie && item.Kind != MediaKind.Series) return new List<Person>();
            if (item.Id == series.Value[0].Id)
                return Enumerable.Range(0, 6).Select(k => PersonOf(k, Roles[k]))
                    .Concat(Enumerable.Range(0, 12).Select(k => PersonOf((k + 6) % People.Length, Roles[(k + 6) % Roles.Length])))
                    .Concat(new[] { PersonOf(4, null, PersonKind.Director) }).ToList();
            int n = int.TryParse(item.Id.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;
            return Enumerable.Range(0, 6).Select(k => (n + k * 5) % People.Length).Select(p => PersonOf(p, Roles[(p + n) % Roles.Length])).ToList();
        }

        public override Task<PersonDetails> Person(string id)
        {
            if (id == null || !id.StartsWith("p", StringComparison.Ordinal)
                || !int.TryParse(id.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out var i) || i >= People.Length)
                return Task.FromResult<PersonDetails>(null);
            var titles = movies.Value.Concat(series.Value).Where(t => CastOf(t).Any(p => p.Id == id)).OrderByDescending(t => t.Year).ToList();
            var roles = new Dictionary<string, string>();
            foreach (var t in titles)
            {
                var role = CastOf(t).First(p => p.Id == id).Role ?? "";
                if (!roles.ContainsKey(t.Id) && role.Length > 0) roles[t.Id] = role;
            }
            return Task.FromResult(new PersonDetails(PersonOf(i, null), T("demo.person.bio", People[i]), Now - (37L + i * 3) * 365 * DayMs,
                Cities[i % Cities.Length], titles.ToList<MediaItem>(), roles));
        }

        static readonly string[] Cities = { "Bern", "Luzern", "Chur", "Sitten" };

        /// <summary>e5: „Die Orion-Reihe“ (Orion and its two sequels).</summary>
        static List<Item> Orion => new List<Item> { movies.Value[1], movies.Value[36], movies.Value[37] };

        const string OrionId = "c:orion";
        /// <summary>The collection as an item (its overview, „Merken“).</summary>
        static readonly Lazy<Item> orionSet = new Lazy<Item>(() =>
            new Item(OrionId, T("demo.media.orion_series"), MediaKind.Collection, MovieTitles[1].art, 2021, 0, T("demo.media.orion_overview")));

        public override Task<IReadOnlyList<MediaItem>> Collection(string id) => Done(id == OrionId ? Orion : new List<Item>());

        static CollectionRef CollectionRefOf(Item item)
        {
            var k = Orion.IndexOf(item);
            return k < 0 ? null : new CollectionRef(OrionId, T("demo.media.orion_series"), k + 1, Orion.Count);
        }

        /// <summary>e6: Echoes' extras.</summary>
        static readonly Lazy<List<Item>> extras = new Lazy<List<Item>>(() => new[]
        {
            (T("demo.media.extra_making_of"), 24), (T("demo.media.extra_behind"), 12), (T("demo.media.extra_deleted"), 9), (T("demo.media.extra_talk"), 8),
        }.Select((e, k) => new Item("m0:extra" + k, e.Item1, MediaKind.Other, Portraits[k % Portraits.Length], 2025, e.Item2, null)).ToList());

        /// <summary>f5's studios (movies) and made-up networks (series).</summary>
        static readonly string[] Studios_ = { "Studio Seeland", "Alpenfilm", "Lumen & Co.", "Föhn Studios", "Bergwerk Film", "Glarner Filmhaus",
            "Weitblick Media", "Silberfaden", "Kino Aare", "Nordwand Film" };
        static readonly string[] Networks = { "Kanal Seeland", "Alpen TV", "Nordwelle", "Talfunk" };

        static string StudioId(Item item) => item.Studio < 0 ? null : (item.Kind == MediaKind.Series ? "nw" : "st") + item.Studio;

        public override Task<IReadOnlyList<Studio>> Studios(MediaKind kind)
        {
            var names = kind == MediaKind.Series ? Networks : Studios_;
            var list = All(kind);
            var outp = new List<Studio>();
            for (int k = 0; k < names.Length; k++)
            {
                var of = list.Where(i => i.Studio == k).ToList();
                if (of.Count > 0) outp.Add(new Studio(StudioId(of[0]), names[k], of.Count, of.Take(3).Select(i => Images.Art + i.Art).ToList()));
            }
            return Task.FromResult<IReadOnlyList<Studio>>(outp.OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.Ordinal).ToList());
        }

        public override Task<IReadOnlyList<string>> AgeRatings(MediaKind kind) =>
            Task.FromResult<IReadOnlyList<string>>(All(kind).Select(i => i.AgeRating).Where(a => a != null).Distinct().ToList());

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
