using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Navi.Core.Content
{
    /// <summary>
    /// The media library for the pages (Android's content/MediaRepo.kt; docs/design.md → layers): UI-free, the pages and
    /// Start's Ansehen card read it, no page talks to a plugin. It wraps the configured <see cref="IMediaLibrary"/>
    /// (<see cref="PluginRegistry.Media"/>; with config ui.demo the demo library while no real one is ready). Every request
    /// runs on a worker thread (<see cref="Bg.Io"/>) and answers on the main thread; answers are cached for
    /// <see cref="TtlMs"/> (<see cref="AsyncCache"/>: one request per key at a time, at most <see cref="MaxEntries"/>).
    /// Pages ask only while they are visible; nothing here polls. Back from playback (<see cref="Playing"/>,
    /// <see cref="AfterPlayback"/>) the answers about progress are dropped and <see cref="Changes"/> tells the pages to ask
    /// again. The API's library tools wait for the same requests and cache (<see cref="PageBlocking"/> …).
    ///
    /// Android's detailsIntent (the library's own app) has no counterpart: the TV plays in Navi's own player.
    /// </summary>
    public static class MediaRepo
    {
        const string Tag = "NaviMedia";
        /// <summary>How long an answer stays fresh; the library changes only when something was watched or added.</summary>
        const long TtlMs = 5 * 60_000L;
        const int MaxEntries = 160;

        /// <summary>
        /// What a library page shows under "Für dich" (owner 2026-11-29, drafts a1/a2): the hero (the first item to continue,
        /// else the newest), [ContinueRow] (movies: every started one, "Weiterschauen"; series: the next episode of each
        /// being watched, "Als Nächstes"), [Row] ("Neu hinzugefügt"), and for an episode as hero its series (title,
        /// overview, picture).
        /// </summary>
        public sealed class ForYouView
        {
            public MediaItem Hero { get; }
            public bool Resume { get; }
            public IReadOnlyList<MediaItem> ContinueRow { get; }
            public IReadOnlyList<MediaItem> Row { get; }
            public MediaItem Series { get; }
            public BecauseRow Because { get; }
            public IReadOnlyList<MediaItem> Again { get; }
            public ForYouView(MediaItem hero, bool resume, IReadOnlyList<MediaItem> continueRow, IReadOnlyList<MediaItem> row, MediaItem series = null,
                BecauseRow because = null, IReadOnlyList<MediaItem> again = null)
            {
                Hero = hero; Resume = resume; ContinueRow = continueRow ?? new MediaItem[0]; Row = row ?? new MediaItem[0]; Series = series;
                Because = because; Again = again ?? new MediaItem[0];
            }
        }

        /// <summary>„Weil du <[Source]> geschaut hast“ (A5): the title finished last and titles like it.</summary>
        public sealed class BecauseRow
        {
            public MediaItem Source { get; }
            public IReadOnlyList<MediaItem> Items { get; }
            public BecauseRow(MediaItem source, IReadOnlyList<MediaItem> items) { Source = source; Items = items; }
        }

        static readonly AsyncCache cache = new AsyncCache(Tag, TtlMs, MaxEntries);
        /// <summary>The library the cached answers belong to (main thread).</summary>
        static IMediaLibrary source;
        /// <summary>The item last handed to the player; Navi in front again means it was (partly) watched (the API sets it too).</summary>
        static volatile string played;

        /// <summary>
        /// Counts the times the library's progress may have changed (back from playback): a page that showed an older
        /// count asks its data again.
        /// </summary>
        public static int Changes { get; private set; }

        /// <summary>
        /// The library in use, or null when there is none. Cheap, any thread (nothing cached changes here). For playback and
        /// the API; pages ask <see cref="Status"/> and the functions below.
        /// </summary>
        public static IMediaLibrary Library() => PluginRegistry.Media();

        /// <summary>The library is set up (no network).</summary>
        public static bool Ready() => Library()?.Status().Ready == true;

        /// <summary>How the library stands (its name, set up or not, what to do), or null when there is none at all. Cheap.</summary>
        public static AreaStatus Status() => Library() is IMediaLibrary l ? AreaStatus.Of(l) : null;

        /// <summary>Why the last request failed (UI language; the status views say it), null after one that answered. Main thread.</summary>
        public static string LastError => cache.LastError;

        /// <summary>
        /// The library in use, after checking it is the one the cache belongs to: another library (demo switched,
        /// watch.library changed) drops every answer. Main thread.
        /// </summary>
        static IMediaLibrary Current()
        {
            var lib = Library();
            if (!ReferenceEquals(lib, source)) { source = lib; cache.Drop(); }
            return lib;
        }

        /// <summary>Memory is short: every answer goes.</summary>
        public static void Trim() => cache.Drop();

        /// <summary>The account the cached answers belong to (I1); null until the first look.</summary>
        static string answersAccount;

        /// <summary>
        /// Another profile's account is active (I1): every answer belonged to the one before; pages that showed an older
        /// <see cref="Changes"/> ask anew. Main thread.
        /// </summary>
        public static void AccountChanged()
        {
            cache.Drop();
            Changes++;
            answersAccount = Account();
            // Each profile has its own request service login (H2, Android's MediaRepo).
            RequestsRepo.AccountChanged();
            Tell();
        }

        static readonly List<Action> listeners = new List<Action>();

        /// <summary>
        /// [l] on the main thread after the library's answers changed (back from playback, a mark, another profile) until
        /// disposed (Android's MediaRepo.listen: Start's Ansehen, Filme and Serien cards ask again). Main thread.
        /// </summary>
        public static IDisposable Listen(Action l)
        {
            listeners.Add(l);
            return new Listening(l);
        }

        sealed class Listening : IDisposable
        {
            Action l;
            public Listening(Action l) { this.l = l; }
            public void Dispose() { if (l != null) listeners.Remove(l); l = null; }
        }

        static void Tell()
        {
            foreach (var l in listeners.ToList()) l();
        }

        /// <summary>
        /// Tizen: the other process (the phone page, the API without the UI's answer) may have made another account active;
        /// true when it did (the answers went, as <see cref="AccountChanged"/>). Main thread.
        /// </summary>
        public static bool FollowAccount()
        {
            var a = Account();
            if (answersAccount == null) { answersAccount = a; return false; }
            if (a == answersAccount) return false;
            AccountChanged();
            return true;
        }

        /// <summary>[itemId] goes to the player (Navi's own).</summary>
        public static void Playing(string itemId) => played = itemId;

        /// <summary>
        /// Navi is in front again: after playback, what was continued, the next episode, progress and "Weiterschauen" are
        /// asked again (true = something was played, <see cref="Changes"/> counted up).
        /// </summary>
        public static bool AfterPlayback()
        {
            if (played == null) return false;
            played = null;
            Changed();
            return true;
        }

        /// <summary>
        /// The player's STOP reached the library (main thread; Android's stopReported). What Navi asked before it is stale:
        /// the player's end shows the page again (<see cref="AfterPlayback"/>) while its STOP is still on the way, so the
        /// pages' answers may still hold the old progress. The answers go, <see cref="Changes"/> counts up and the
        /// <see cref="Listen"/>ers (Start's cards, the view on top of a stack) ask again.
        /// </summary>
        public static void StopReported() => Changed();

        /// <summary>The answers that playback (or a mark, <see cref="Change"/>) makes stale.</summary>
        static readonly string[] Stale = { "resume", "continue:", "new:", "because:", "again:", "nextup:", "details:", "items:", "episodes:",
            "seasons:", "person:", "collection:" };

        /// <summary>Something the pages show changed: the stale answers go and <see cref="Changes"/> counts up. Main thread.</summary>
        static void Changed()
        {
            cache.Drop(k => Stale.Any(p => k.StartsWith(p, StringComparison.Ordinal)));
            Changes++;
            Tell();
        }

        /// <summary>What to continue watching, most recent first (one request for the library's "Für dich" and Start's card).</summary>
        public static void ContinueWatching(Action<IReadOnlyList<MediaItem>> cb) => Fetch("resume", cb, lib => lib.ContinueWatching(Continue));

        /// <summary>
        /// Für dich of [kind]: the row to continue and "Neu hinzugefügt" side by side (two requests), then, when the hero is
        /// an episode, its series (from the new row, else its details: cached for the series page). Null when "Neu
        /// hinzugefügt" did not answer (the library is down: the page says so and offers to try again); a row to continue
        /// that failed is empty.
        /// </summary>
        public static void ForYou(MediaKind kind, Action<ForYouView> cb) => ForYou(kind, AllRows, cb);

        /// <summary>
        /// As above with Für dich's rows switched on (A7: [rows] of <see cref="AllRows"/>): „Weil du … geschaut hast“ and
        /// „Nochmals ansehen“ beside the others, only when on; „Neu hinzugefügt“ is always asked (the hero falls back to it).
        /// </summary>
        public static void ForYou(MediaKind kind, IEnumerable<string> rows, Action<ForYouView> cb)
        {
            IReadOnlyList<MediaItem> cont = null, news = null, again = null;
            BecauseRow because = null;
            bool askBecause = rows.Contains("because"), askAgain = rows.Contains("again");
            int left = 2 + (askBecause ? 1 : 0) + (askAgain ? 1 : 0);
            void All()
            {
                var row = news;
                if (row == null) { cb(null); return; }
                var c = cont ?? new MediaItem[0];
                var hero = c.FirstOrDefault() ?? row.FirstOrDefault();
                bool resume = hero != null && ReferenceEquals(hero, c.FirstOrDefault());
                var a = again ?? new MediaItem[0];
                var sid = hero?.Kind == MediaKind.Episode ? hero.SeriesId : null;
                if (sid == null) { cb(new ForYouView(hero, resume, c, row, null, because, a)); return; }
                var inRow = row.FirstOrDefault(i => i.Id == sid);
                if (inRow != null) { cb(new ForYouView(hero, resume, c, row, inRow, because, a)); return; }
                Details(sid, d => cb(new ForYouView(hero, resume, c, row, d?.Item, because, a)));
            }
            ContinueRow(kind, l => { cont = l; if (--left == 0) All(); });
            Newest(kind, l => { news = l; if (--left == 0) All(); });
            if (askBecause) Fetch<BecauseRow>("because:" + kind, b => { because = b; if (--left == 0) All(); }, async lib =>
            {
                var src = await lib.LastFinished(kind).ConfigureAwait(false);
                if (src == null) return null;
                var like = (await lib.Similar(src.Id, Row).ConfigureAwait(false)).Where(i => i.Id != src.Id).ToList();
                return like.Count == 0 ? null : new BecauseRow(src, like);
            });
            if (askAgain) Fetch<IReadOnlyList<MediaItem>>("again:" + kind, l => { again = l; if (--left == 0) All(); },
                async lib => (await lib.Items(new MediaQuery(kind, MediaSort.Played, played: true, limit: Row,
                    facts: new[] { MediaFact.Seasons, MediaFact.LastPlayed })).ConfigureAwait(false)).Items);
        }

        /// <summary>„Neu hinzugefügt“ of [kind], the newest first (Für dich's row; Start's Filme and Serien cards, Android 123ef79).</summary>
        public static void Newest(MediaKind kind, Action<IReadOnlyList<MediaItem>> cb) =>
            Fetch("new:" + kind, cb, async lib => (await lib.Items(new MediaQuery(kind, MediaSort.Added, limit: Row)).ConfigureAwait(false)).Items);

        /// <summary>Titles like [id] (a details page's „Ähnlich“ beyond its row, A5's row).</summary>
        public static void Similar(string id, Action<IReadOnlyList<MediaItem>> cb) => Fetch("similar:" + id, cb, lib => lib.Similar(id, Row));

        /// <summary>A person's page (E2).</summary>
        public static void Person(string id, Action<PersonDetails> cb) => Fetch("person:" + id, cb, lib => lib.Person(id));

        /// <summary>A collection's movies in order (E5).</summary>
        public static void Collection(string id, Action<IReadOnlyList<MediaItem>> cb) => Fetch("collection:" + id, cb, lib => lib.Collection(id));

        /// <summary>The studios (movies) or networks (series) of [kind] (F5).</summary>
        public static void Studios(MediaKind kind, Action<IReadOnlyList<Studio>> cb) => Fetch("studios:" + kind, cb, lib => lib.Studios(kind));

        /// <summary>The age ratings [kind]'s titles have (F1's „Altersfreigabe“).</summary>
        public static void AgeRatings(MediaKind kind, Action<IReadOnlyList<string>> cb) => Fetch("ratings:" + kind, cb, lib => lib.AgeRatings(kind));

        /// <summary>Whose library this is (A7's settings per account); "" without a library or account. Cheap, any thread.</summary>
        public static string Account() => Library()?.Account ?? "";

        /// <summary>Movies: every started one, the last watched first ("Weiterschauen"); series: "Als Nächstes" (<see cref="IMediaLibrary.NextUpList"/>).</summary>
        public static void ContinueRow(MediaKind kind, Action<IReadOnlyList<MediaItem>> cb) => Fetch("continue:" + kind, cb, async lib =>
            kind == MediaKind.Series ? await lib.NextUpList(ContinueRowMax).ConfigureAwait(false)
                : (await lib.Items(new MediaQuery(kind, MediaSort.Played, resumable: true, limit: ContinueRowMax)).ConfigureAwait(false)).Items);

        /// <summary>One page of [q], cached per query (every field: sort, filters, facts, picture; the A–Z jump's counts too).</summary>
        public static void Page(MediaQuery q, Action<MediaPage> cb) => Fetch(ItemsKey(q), cb, lib => lib.Items(q));

        /// <summary>
        /// [q]'s cache key; a search's text only as a digest (the cache logs the key of a request that failed, and what the
        /// household searches for stays out of the log).
        /// </summary>
        static string ItemsKey(MediaQuery q)
        {
            var key = "items:" + Describe(q);
            if (q.Search == null) return key;
            byte[] digest;
            using (var sha = SHA256.Create()) digest = sha.ComputeHash(Encoding.UTF8.GetBytes(q.Search));
            return key + ":" + string.Concat(digest.Take(8).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        }

        /// <summary>Every field of [q] but its search text (Kotlin's data class toString): one key per distinct query.</summary>
        static string Describe(MediaQuery q) => string.Join("|", new object[]
        {
            q.Kind, q.Sort, q.Genre ?? "-", q.Favorites, q.Start, q.Limit, q.Reversed, q.Unplayed, q.Resumable, q.Year,
            q.NameLessThan ?? "-", string.Join(",", q.Facts), q.Image?.ToString() ?? "-",
            q.Played, q.Studio ?? "-", q.Uhd, q.Subtitles, q.AudioLanguage ?? "-", q.AgeRatings == null ? "-" : "[" + string.Join(",", q.AgeRatings) + "]",
        }.Select(o => Convert.ToString(o, CultureInfo.InvariantCulture)));

        public static void Genres(MediaKind kind, Action<IReadOnlyList<Genre>> cb) => Fetch("genres:" + kind, cb, lib => lib.Genres(kind));

        /// <summary>The years of release of [kind]'s titles, the newest first (the overviews' year filter).</summary>
        public static void Years(MediaKind kind, Action<IReadOnlyList<int>> cb) => Fetch("years:" + kind, cb, lib => lib.Years(kind));

        public static void Details(string id, Action<MediaDetails> cb) => Fetch("details:" + id, cb, lib => lib.Details(id));

        public static void Seasons(string seriesId, Action<IReadOnlyList<Season>> cb) => Fetch("seasons:" + seriesId, cb, lib => lib.Seasons(seriesId));

        public static void Episodes(string seriesId, string seasonId, Action<IReadOnlyList<MediaItem>> cb) =>
            Fetch("episodes:" + seriesId + ":" + (seasonId ?? "null"), cb, lib => lib.Episodes(seriesId, seasonId));

        public static void NextUp(string seriesId, Action<MediaItem> cb) => Fetch("nextup:" + seriesId, cb, lib => lib.NextUp(seriesId));

        /// <summary>Adds or removes [id] from the person's list ("Merken"); [cb] gets whether it worked.</summary>
        public static void SetFavorite(string id, bool favorite, Action<bool> cb) => Change("favorite", cb, lib => lib.SetFavorite(id, favorite));

        /// <summary>Marks [id] watched or not (a season or a series: all its episodes); [cb] gets whether it worked.</summary>
        public static void SetPlayed(string id, bool played, Action<bool> cb) => Change("played", cb, lib => lib.SetPlayed(id, played));

        /// <summary>"Aus Weiterschauen entfernen": [id]'s resume position goes.</summary>
        public static void ResetProgress(string id, Action<bool> cb) => Change("progress", cb, lib => lib.ResetProgress(id));

        /// <summary>"Aus „Als Nächstes“ entfernen": [seriesId] leaves the row while [episodeId] is its next episode.</summary>
        public static void HideNextUp(string seriesId, string episodeId, Action<bool> cb) =>
            Change("next up", cb, lib => lib.HideNextUp(seriesId, episodeId));

        /// <summary>
        /// [block] changes the library on a worker; then (main thread) the answers it makes stale go and <see cref="Changes"/>
        /// counts up; [cb] gets whether it worked. The page that asked updates itself in [cb].
        /// </summary>
        static void Change(string what, Action<bool> cb, Func<IMediaLibrary, Task> block)
        {
            var lib = Current();
            if (lib == null) { cb(false); return; }
            Bg.Io.StartNew(async () =>
            {
                bool ok;
                try { await block(lib).ConfigureAwait(false); ok = true; }
                catch (Exception e) { PluginRegistry.Log(Tag + ": " + what + ": " + e.Message); ok = false; }
                Bg.Post(() => { Changed(); cb(ok); });
            });
        }

        // ---- "blocking", for the API's library tools (docs/api.md → Library): awaited off the main thread ------------------

        /// <summary><see cref="Page"/>, awaited.</summary>
        public static Task<MediaPage> PageBlocking(MediaQuery q) => Await(ItemsKey(q), lib => lib.Items(q));

        public static Task<IReadOnlyList<Genre>> GenresBlocking(MediaKind kind) => Await("genres:" + kind, lib => lib.Genres(kind));

        /// <summary>Up to [limit] items to continue: the pages' own answer while that has enough (<see cref="Continue"/>).</summary>
        public static async Task<IReadOnlyList<MediaItem>> ContinueBlocking(int limit)
        {
            if (limit > Continue) return await Await("resume:" + limit, lib => lib.ContinueWatching(limit)).ConfigureAwait(false);
            var all = await Await("resume", lib => lib.ContinueWatching(Continue)).ConfigureAwait(false);
            return all?.Take(limit).ToList();
        }

        public static Task<MediaDetails> DetailsBlocking(string id) => Await("details:" + id, lib => lib.Details(id));

        public static Task<MediaItem> NextUpBlocking(string seriesId) => Await("nextup:" + seriesId, lib => lib.NextUp(seriesId));

        /// <summary>
        /// The episode Omni shows of [series] (Android 96f3733's episodeForOmni): one being watched, else the library's next
        /// episode, else the first not watched (else the first) of the first regular season. Null when it has none. Awaited
        /// off the main thread.
        /// </summary>
        public static async Task<MediaItem> EpisodeForOmni(MediaDetails series)
        {
            var id = series.Item.Id;
            var watching = (await ContinueBlocking(Continue).ConfigureAwait(false))?.FirstOrDefault(i => i.Kind == MediaKind.Episode && i.SeriesId == id);
            if (watching != null) return watching;
            var next = await NextUpBlocking(id).ConfigureAwait(false);
            if (next != null) return next;
            var seasons = series.Seasons.Count > 0 ? series.Seasons
                : await Await("seasons:" + id, lib => lib.Seasons(id)).ConfigureAwait(false) ?? new Season[0];
            var season = seasons.Where(s => s.Number > 0).OrderBy(s => s.Number).FirstOrDefault() ?? seasons.FirstOrDefault();
            var seasonId = season?.Id;
            var episodes = await Await("episodes:" + id + ":" + (seasonId ?? "null"), lib => lib.Episodes(id, seasonId)).ConfigureAwait(false)
                ?? new MediaItem[0];
            return episodes.FirstOrDefault(e => !e.Played) ?? episodes.FirstOrDefault();
        }

        /// <summary>
        /// <see cref="IMediaLibrary.SetPlayed"/> or <see cref="IMediaLibrary.SetFavorite"/> for the API, awaited off the main
        /// thread; what it throws comes through. The pages' answers about it go afterwards, as for theirs.
        /// </summary>
        public static async Task ChangeBlocking(Func<IMediaLibrary, Task> block)
        {
            var lib = Library() ?? throw new IOException("No media library.");
            await block(lib).ConfigureAwait(false);
            Bg.Post(Changed);
        }

        /// <summary>
        /// [block] through the cache like the pages' requests, awaited by the caller (never on the main thread): the answer,
        /// null without a library (or when the same request of a page failed); what the library threw comes through as
        /// itself, no answer within <see cref="WaitS"/> is an IOException.
        /// </summary>
        static async Task<T> Await<T>(string key, Func<IMediaLibrary, Task<T>> block)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Exception failure = null;
            Bg.Post(() => Fetch<T>(key, v => done.TrySetResult(v), async lib =>
            {
                try { return await block(lib).ConfigureAwait(false); }
                catch (Exception e) { failure = e; throw; }
            }));
            if (await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(WaitS))).ConfigureAwait(false) != done.Task)
                throw new IOException("The media library did not answer in " + WaitS + " s.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
            return done.Task.Result;
        }

        /// <summary>[block] on the library in use through the cache; [cb] on the main thread (null = failed or no library).</summary>
        static void Fetch<T>(string key, Action<T> cb, Func<IMediaLibrary, Task<T>> block)
        {
            var lib = Current();
            if (lib == null) { cb(default); return; }
            cache.Get(key, cb, () => block(lib));
        }

        /// <summary>Cards in a row ("Neu hinzugefügt"): five on screen, the rest scroll sideways.</summary>
        public const int Row = 20;

        /// <summary>Für dich's rows (A7: every one asked unless switched off).</summary>
        public static readonly IReadOnlyCollection<string> AllRows = new[] { "continue", "new", "because", "again" };

        /// <summary>"Weiterschauen" and "Als Nächstes" show every title to continue (owner 2026-11-29: „alle, nicht nur 6“), up to this.</summary>
        public const int ContinueRowMax = 100;

        /// <summary>Items to continue that one request asks for (Für dich, Start's card, the API's short lists).</summary>
        const int Continue = 6;

        /// <summary>How long the API waits for the library (a series' details are up to three requests of 8 s).</summary>
        const int WaitS = 30;
    }
}
