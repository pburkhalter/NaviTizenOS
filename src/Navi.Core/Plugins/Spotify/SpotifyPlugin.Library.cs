using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Plugins.Spotify.SpotifyJson;
using static Navi.Core.Plugins.Spotify.SpotifyPaging;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Spotify
{
    public sealed partial class SpotifyPlugin
    {
        // ---- browsing ---------------------------------------------------------------------------------------------

        /// <summary>
        /// The four shelves at once (Android asks one after the other; the TV waits longer per request), in Android's order.
        /// Tizen: when not one shelf answered, the first failure (the page says why) instead of an empty page.
        /// </summary>
        public override async Task<IReadOnlyList<MusicShelf>> Shelves()
        {
            Exception failure = null;
            int answered = 0;
            async Task<MusicShelf> Shelf(string title, Func<Task<IReadOnlyList<MusicItem>>> load)
            {
                try
                {
                    var items = await load().ConfigureAwait(false);
                    Interlocked.Increment(ref answered);
                    return items.Count > 0 ? new MusicShelf(title, items) : null;
                }
                catch (Exception e)
                {
                    Host.Log("spotify " + title + ": " + e.Message);
                    Interlocked.CompareExchange(ref failure, e, null);
                    return null;
                }
            }
            var all = await Task.WhenAll(
                Shelf(T("spotify.shelf.recent"), async () =>
                {
                    var seen = new HashSet<string>();
                    var list = new List<MusicItem>();
                    Items(await Api("GET", "/me/player/recently-played?limit=40").ConfigureAwait(false)).ForEachObject(o =>
                    {
                        var tr = o.Obj("track");
                        // Local files have no id: they count by uri.
                        if (tr != null && seen.Add(tr.StrOrNull("id") ?? tr.Str("uri"))) list.Add(Track(tr, o.Obj("context").StrOrNull("uri")));
                    });
                    return list.Take(20).ToList();
                }),
                Shelf(T("spotify.shelf.playlists"), async () => (await PlaylistPage(0, 30).ConfigureAwait(false)).Items),
                Shelf(T("spotify.shelf.top"), async () =>
                    Items(await Api("GET", "/me/top/tracks?limit=20&time_range=short_term").ConfigureAwait(false)).Objects()
                        .Select(t => Track(t, null)).ToList()),
                Shelf(T("spotify.shelf.saved"), async () =>
                    Items(await Api("GET", "/me/tracks?limit=20").ConfigureAwait(false)).Objects()
                        .Select(o => o.Obj("track")).Where(t => t != null).Select(t => Track(t, null)).ToList())).ConfigureAwait(false);
            if (answered == 0 && failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
            return all.Where(x => x != null).ToList();
        }

        /// <summary>Search allows at most 10 per type since 2026; 5 keep the answer small.</summary>
        public override async Task<IReadOnlyList<MusicItem>> Search(string query)
        {
            var o = await Api("GET", "/search?type=track,playlist,album,artist&limit=5&market=from_token&q=" + OAuth.Enc(query)).ConfigureAwait(false);
            var outp = new List<MusicItem>();
            if (o == null) return outp;
            var me = S("userId").Length > 0 ? S("userId") : null;
            Items(o.Obj("playlists")).ForEachObject(p => outp.Add(Playlist(p, Foreign(p, me))));
            Items(o.Obj("albums")).ForEachObject(al => outp.Add(Album(al)));
            Items(o.Obj("tracks")).ForEachObject(t => outp.Add(Track(t, null)));
            Items(o.Obj("artists")).ForEachObject(a => outp.Add(SpotifyJson.Artist(a)));
            return outp;
        }

        // ---- Für dich (owner 2026-11-29, Musik variant A; Android ccb5757; Development Mode endpoints only) ---------------

        /// <summary>
        /// The containers of what was played lately, newest first, each once: an album (from the track itself), a playlist
        /// (<c>GET /playlists/{id}</c>) or an artist (<c>GET /artists/{id}</c>); a track played without one counts as its
        /// album. A container that cannot be read is left out; the lookups are kept (<see cref="contexts"/>).
        /// </summary>
        public override async Task<IReadOnlyList<MusicItem>> RecentContexts(int limit = 20)
        {
            var outp = new List<MusicItem>();
            var seen = new HashSet<string>();
            foreach (var o in Items(await Api("GET", "/me/player/recently-played?limit=50").ConfigureAwait(false)).Objects())
            {
                if (outp.Count >= limit) break;
                var tr = o.Obj("track");
                if (tr == null) continue;
                var key = o.Obj("context").StrOrNull("uri") ?? tr.Obj("album").StrOrNull("uri");
                if (key == null || !seen.Add(key)) continue;
                var item = await Context(key, tr).ConfigureAwait(false);
                if (item != null) outp.Add(item);
            }
            return outp;
        }

        /// <summary>The container [uri] as a row's item ([track] gives an album without a request).</summary>
        async Task<MusicItem> Context(string uri, Dictionary<string, object> track)
        {
            lock (contexts) { var known = contexts.Get(uri); if (known != null) return known; }
            MusicItem item = null;
            try
            {
                if (uri.StartsWith("spotify:album:", StringComparison.Ordinal))
                {
                    var al = track?.Obj("album");
                    if (al == null || al.StrOrNull("uri") != uri)
                        al = await Api("GET", "/albums/" + IdOf(uri) + "?market=from_token").ConfigureAwait(false);
                    if (al != null)
                    {
                        var a = Album(al);
                        item = new MusicItem(a.Id, a.Title, T("spotify.album_by", a.Subtitle), a.ImageUrl, a.Uri, kind: MusicKind.Album,
                            artistUri: a.ArtistUri, largeImageUrl: a.LargeImageUrl);
                    }
                }
                else if (uri.StartsWith("spotify:playlist:", StringComparison.Ordinal) || uri.Contains(":playlist:"))
                {
                    var p = await Api("GET", "/playlists/" + IdOf(uri)).ConfigureAwait(false);
                    if (p != null)
                    {
                        var me = S("userId");
                        var pl = Playlist(p, Foreign(p, me.Length > 0 ? me : null));
                        int n = (p.Obj("items") ?? p.Obj("tracks")).Int("total", -1);
                        item = new MusicItem(pl.Id, pl.Title, n >= 0 ? T("spotify.playlist_count", n) : T("spotify.playlist"), pl.ImageUrl, pl.Uri,
                            kind: MusicKind.Playlist, detail: pl.Detail, largeImageUrl: pl.LargeImageUrl, tracksHidden: pl.TracksHidden);
                    }
                }
                else if (uri.StartsWith("spotify:artist:", StringComparison.Ordinal))
                {
                    var o = await Api("GET", "/artists/" + IdOf(uri)).ConfigureAwait(false);
                    if (o != null) item = SpotifyJson.Artist(o);
                }
            }
            catch (Exception e) when (e is IOException || e is ArgumentException)
            {
                Host?.Log("spotify: context " + uri + ": " + e.Message);
                return null;
            }
            if (item != null) lock (contexts) contexts.Put(uri, item);
            return item;
        }

        /// <summary>Containers read before (<see cref="Context"/>); a few dozen at most.</summary>
        readonly Lru<string, MusicItem> contexts = new Lru<string, MusicItem>(64);

        public override async Task<IReadOnlyList<MusicItem>> TopArtists(int limit = 20) =>
            Items(await Api("GET", "/me/top/artists?limit=" + Math.Max(1, Math.Min(50, limit)) + "&time_range=medium_term").ConfigureAwait(false))
                .Objects().Select(SpotifyJson.Artist).ToList();

        /// <summary>
        /// The last track played, its container and when; where it stopped from the player when it holds that track paused
        /// (<c>GET /me/player</c>; nothing there: 0).
        /// </summary>
        public override async Task<LastPlayed> LastPlayed()
        {
            var o = Items(await Api("GET", "/me/player/recently-played?limit=1").ConfigureAwait(false)).Objects().FirstOrDefault();
            var tr = o?.Obj("track");
            if (tr == null) return null;
            var ctxUri = o.Obj("context").StrOrNull("uri") ?? tr.Obj("album").StrOrNull("uri");
            if (ctxUri == null) return null;
            var ctx = await Context(ctxUri, tr).ConfigureAwait(false);
            if (ctx == null) return null;
            var playedAt = o.StrOrNull("played_at");
            long at = playedAt != null && DateTimeOffset.TryParse(playedAt, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t.ToUnixTimeMilliseconds() : 0L;
            Dictionary<string, object> player = null;
            try { player = await Api("GET", "/me/player").ConfigureAwait(false); }
            catch (IOException) { }
            long pos = player != null && !player.Bool("is_playing") && player.Obj("item").StrOrNull("uri") == tr.StrOrNull("uri") ? player.Long("progress_ms") : 0L;
            return new LastPlayed(ctx, Track(tr, ctxUri), at, pos);
        }

        /// <summary>The track in its album or playlist at its position (an artist: from its start); without [deviceId] see <see cref="Target"/>.</summary>
        public override async Task Resume(LastPlayed last, string deviceId = null)
        {
            if (string.IsNullOrEmpty(deviceId)) deviceId = await Target().ConfigureAwait(false);
            var path = "/me/player/play?device_id=" + OAuth.Enc(deviceId);
            var ctx = OffsetContext(last.Context.Uri);
            var body = ctx != null
                ? new Dictionary<string, object>
                {
                    ["context_uri"] = ctx, ["offset"] = new Dictionary<string, object> { ["uri"] = last.Track.Uri },
                    ["position_ms"] = (double)Math.Max(0, last.PositionMs),
                }
                : new Dictionary<string, object> { ["context_uri"] = last.Context.Uri };
            await Api("PUT", path, body).ConfigureAwait(false);
        }

        /// <summary>spotify:album:ID → https://open.spotify.com/album/ID (a Sonos plays these through its own Spotify).</summary>
        public override string ShareLink(string uri) => ShareLinkOf(uri);

        public override async Task<IReadOnlyList<MusicItem>> RecentlyPlayed(int limit = 1)
        {
            var a = Items(await Api("GET", "/me/player/recently-played?limit=" + Math.Max(1, Math.Min(50, limit))).ConfigureAwait(false));
            return a.Objects().Where(o => o.Obj("track") != null).Select(o => Track(o.Obj("track"), o.Obj("context").StrOrNull("uri"))).ToList();
        }

        // ---- library ----------------------------------------------------------------------------------------------

        /// <summary>
        /// Saved albums. Each comes with its first 50 tracks (Spotify sends them along, there is no lighter request), so
        /// <see cref="Tracks(MusicItem)"/> of a saved album usually needs no request at all.
        /// </summary>
        public override Task<IReadOnlyList<MusicItem>> Albums(int start = 0, int limit = 50) => OrEmpty("albums", () =>
            Paged(start, limit, 50, async (off, n) =>
            {
                var o = await Api("GET", "/me/albums?limit=" + n + "&offset=" + off + "&market=from_token").ConfigureAwait(false);
                NoteTotal(MusicKind.Album, o);
                var a = Items(o);
                var list = a.Objects().Select(x => x.Obj("album")).Where(al => al != null).Select(al =>
                {
                    var item = Album(al);
                    Remember(al, item);
                    return item;
                }).ToList();
                return new Page(list, a.Count, o.Int("total"));
            }));

        /// <summary>Where <see cref="Artists"/> came from at start 0, so later pages continue the same list.</summary>
        volatile bool artistsFollowed = true;
        /// <summary><c>after</c> cursors of the followed artists by offset (that endpoint pages by cursor, not offset).</summary>
        readonly Dictionary<int, string> cursors = new Dictionary<int, string>();

        /// <summary>
        /// Followed artists. Without the permission (a login from before this version) or when the person follows none,
        /// the most played artists stand in, so the tab is never empty for no reason.
        /// </summary>
        public override async Task<IReadOnlyList<MusicItem>> Artists(int start = 0, int limit = 50)
        {
            if (start <= 0)
            {
                await Token().ConfigureAwait(false); // a renewal tells the granted scopes (free while the access token is valid)
                artistsFollowed = FollowGranted();
            }
            if (artistsFollowed)
            {
                IReadOnlyList<MusicItem> list;
                try { list = await Followed(Math.Max(0, start), Math.Max(1, limit)).ConfigureAwait(false); }
                catch (SpotifyException e) when (Absent(e))
                {
                    Host.Log("spotify followed artists: HTTP " + e.Code);
                    list = null;
                }
                if (list != null && (list.Count > 0 || start > 0)) return list;
                artistsFollowed = false;
            }
            return await OrEmpty("top artists", () => Paged(start, limit, 50, async (off, n) =>
            {
                var o = await Api("GET", "/me/top/artists?limit=" + n + "&offset=" + off + "&time_range=medium_term").ConfigureAwait(false);
                NoteTotal(MusicKind.Artist, o);
                var a = Items(o);
                return new Page(a.Objects().Select(SpotifyJson.Artist).ToList(), a.Count, o.Int("total"));
            })).ConfigureAwait(false);
        }

        async Task<IReadOnlyList<MusicItem>> Followed(int start, int limit)
        {
            int offset;
            string after;
            lock (cursors)
            {
                if (start == 0) cursors.Clear();
                offset = cursors.Keys.Where(k => k <= start).DefaultIfEmpty(0).Max();
                cursors.TryGetValue(offset, out after);
            }
            var outp = new List<MusicItem>();
            while (outp.Count < limit)
            {
                // Walk up to [start] first (only when a page in between was never read), then collect.
                int n = offset < start ? Math.Min(50, start - offset) : Math.Min(50, limit - outp.Count);
                var o = (await Api("GET", "/me/following?type=artist&limit=" + n + (after != null ? "&after=" + OAuth.Enc(after) : ""))
                    .ConfigureAwait(false)).Obj("artists");
                if (o == null) break;
                if (o.Int("total") > 0) NoteTotal(MusicKind.Artist, o); // none followed: the top artists stand in
                var a = Items(o);
                if (offset >= start) a.ForEachObject(x => outp.Add(SpotifyJson.Artist(x)));
                offset += a.Count;
                after = o.Obj("cursors").StrOrNull("after");
                if (after != null) lock (cursors) cursors[offset] = after;
                if (after == null || a.Count < n) break;
            }
            return outp;
        }

        /// <summary>Own and followed playlists (only own and collaborative ones show their tracks, see <see cref="Tracks(MusicItem, int, int)"/>).</summary>
        public override Task<IReadOnlyList<MusicItem>> Playlists(int start = 0, int limit = 50) =>
            OrEmpty("playlists", () => Paged(start, limit, 50, PlaylistPage));

        async Task<Page> PlaylistPage(int offset, int limit)
        {
            var o = await Api("GET", "/me/playlists?limit=" + limit + "&offset=" + offset).ConfigureAwait(false);
            NoteTotal(MusicKind.Playlist, o);
            var a = Items(o);
            var me = await UserId().ConfigureAwait(false);
            var list = a.Objects().Select(p =>
            {
                bool hidden = Foreign(p, me);
                if (hidden) closed[p.Str("id")] = true; else closed.TryRemove(p.Str("id"), out _);
                return Playlist(p, hidden);
            }).ToList();
            return new Page(list, a.Count, o.Int("total"));
        }

        /// <summary>The account's user id (stored at login; asked once for logins from before).</summary>
        async Task<string> UserId()
        {
            if (S("userId").Length > 0) return S("userId");
            Dictionary<string, object> me;
            try { me = await Api("GET", "/me").ConfigureAwait(false); }
            catch (SpotifyException) { return null; }
            var uid = me.StrOrNull("id");
            if (uid == null) return null;
            Host.EditSettings(Id, st =>
            {
                st["userId"] = uid;
                var name = me.StrOrNull("display_name");
                if (name != null) st["user"] = name;
            });
            return uid;
        }

        /// <summary>Playlists whose contents Spotify does not show this app (other people's); asking would only give a 403.</summary>
        readonly ConcurrentDictionary<string, bool> closed = new ConcurrentDictionary<string, bool>();

        /// <summary>Tracks of saved albums (album id → tracks), from <see cref="Albums"/>; a few dozen albums, least recently used out.</summary>
        readonly Lru<string, IReadOnlyList<MusicItem>> albumTracks = new Lru<string, IReadOnlyList<MusicItem>>(64);

        /// <summary>Keeps the tracks a saved album came with, when they are all of them.</summary>
        void Remember(Dictionary<string, object> al, MusicItem item)
        {
            var tr = al.Obj("tracks");
            if (tr == null) return;
            var a = Items(tr);
            if (a.Count == 0 || a.Count < tr.Int("total", int.MaxValue)) return;
            var list = a.Objects().Where(t => Playable(t)).Select(t => Track(t, item.Uri, item.ImageUrl, item.Title, item.LargeImageUrl)).ToList();
            lock (albumTracks) albumTracks.Put(item.Id, list);
        }

        /// <summary>The first page of an album's or playlist's tracks (one request; <see cref="PageSize"/> tracks).</summary>
        public override Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container) => Tracks(container, 0, PageSize);

        /// <summary>
        /// An album's or playlist's tracks from [start] in order, each with the container as context (playback continues
        /// there). Local files, episodes, vanished tracks and tracks not available in the account's country are left out;
        /// [start] counts the tracks returned, so pages follow each other without gaps or doubles although Spotify's
        /// offsets count the left-out entries too (see <see cref="Walk"/>).
        /// </summary>
        public override async Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container, int start, int limit)
        {
            var uri = container.Uri;
            bool album = uri.StartsWith("spotify:album:"), playlist = uri.StartsWith("spotify:playlist:");
            if (!album && !playlist) return new MusicItem[0];
            var cid = IdOf(uri);
            int from = Math.Max(0, start), n = Math.Max(1, limit);
            if (album)
            {
                IReadOnlyList<MusicItem> known;
                FollowAccount();
                lock (albumTracks) known = albumTracks.Get(cid);
                if (known != null) return known.Skip(from).Take(n).ToList();
                var got = await OrEmpty("album tracks", () => Walk(uri, from, n, async (off, count) =>
                {
                    var o = await Api("GET", "/albums/" + cid + "/tracks?limit=" + count + "&offset=" + off + "&market=from_token").ConfigureAwait(false);
                    var list = Items(o).Select(x => x is Dictionary<string, object> t && Playable(t)
                        ? Track(t, uri, container.ImageUrl, container.Title, container.LargeImageUrl) : null).ToList();
                    return new Entries(list, o.Int("total"));
                })).ConfigureAwait(false);
                if (from == 0 && got.Count > 0 && got.Count < n) lock (albumTracks) albumTracks.Put(cid, got);
                return got;
            }
            if (container.TracksHidden || closed.ContainsKey(cid)) return new MusicItem[0];
            try
            {
                return await Walk(uri, from, n, async (off, count) =>
                {
                    var o = await Api("GET", "/playlists/" + cid + "/items?limit=" + count + "&offset=" + off + "&market=from_token&fields=" +
                        OAuth.Enc(PlaylistFields)).ConfigureAwait(false);
                    var list = Items(o).Select(x =>
                    {
                        if (!(x is Dictionary<string, object> e)) return null;
                        var t = e.Obj("item") ?? e.Obj("track");
                        return Playable(t, e.Bool("is_local")) ? Track(t, uri) : null;
                    }).ToList();
                    return new Entries(list, o.Int("total"));
                }).ConfigureAwait(false);
            }
            catch (SpotifyException e) when (Absent(e))
            {
                // Someone else's playlist (Development Mode shows only own and collaborative ones); it still plays.
                closed[cid] = true;
                return new MusicItem[0];
            }
        }

        /// <summary>One page as Spotify sent it: one element per entry (null = left out) and the list's total.</summary>
        sealed class Entries
        {
            public readonly IReadOnlyList<MusicItem> Items;
            public readonly int Total;
            public Entries(IReadOnlyList<MusicItem> items, int total) { Items = items; Total = total; }
        }

        /// <summary>Per track list (its uri): track index → Spotify offset where an earlier page ended; a few dozen lists.</summary>
        readonly Lru<string, SortedDictionary<int, int>> marks = new Lru<string, SortedDictionary<int, int>>(32);

        /// <summary>
        /// [limit] tracks from track index [start] of the list [key], in requests of at most <see cref="PageSize"/>:
        /// continues at the offset where an earlier page ended, else walks there from the nearest known one. Start 0
        /// forgets the marks (the playlist may have changed since).
        /// </summary>
        async Task<IReadOnlyList<MusicItem>> Walk(string key, int start, int limit, Func<int, int, Task<Entries>> fetch)
        {
            SortedDictionary<int, int> m;
            lock (marks)
            {
                m = marks.Get(key);
                if (m == null) marks.Put(key, m = new SortedDictionary<int, int>());
            }
            int index, offset;
            lock (m)
            {
                if (start == 0) m.Clear();
                if (!m.ContainsKey(0)) m[0] = 0;
                index = m.Keys.Where(k => k <= start).Max();
                offset = m[index];
            }
            var outp = new List<MusicItem>();
            while (outp.Count < limit)
            {
                int count = Math.Min(PageSize, start - Math.Min(index, start) + limit - outp.Count);
                var p = await fetch(offset, count).ConfigureAwait(false);
                foreach (var item in p.Items)
                {
                    if (outp.Count == limit) break;
                    offset++;
                    if (item == null) continue;
                    if (index >= start) outp.Add(item);
                    index++;
                }
                lock (m) m[index] = offset;
                if (p.Items.Count < count || offset >= p.Total) break;
            }
            return outp;
        }

        /// <summary>
        /// An artist's page: albums and singles (the endpoint allows 10 per request since 2026) and, instead of the top
        /// tracks Spotify removed in Feb 2026, the best search hits by this artist. No related artists (closed since
        /// Nov 2024). [artist] may also be a track or an album: then its first artist (<see cref="MusicItem.ArtistUri"/>,
        /// one request for the artist's name and picture; e.g. "go to artist" in the player).
        /// </summary>
        public override async Task<ArtistPage> Artist(MusicItem artist)
        {
            var a = await ResolveArtist(artist).ConfigureAwait(false);
            if (a == null) return null;
            var aid = IdOf(a.Uri);
            var albums = await OrEmpty("artist albums", async () =>
                Items(await Api("GET", "/artists/" + aid + "/albums?include_groups=album,single&market=from_token&limit=10").ConfigureAwait(false))
                    .Objects().Select(Album).ToList()).ConfigureAwait(false);
            var top = await OrEmpty("artist tracks", async () =>
            {
                var q = "artist:\"" + a.Title.Replace("\"", "") + "\"";
                var found = Items((await Api("GET", "/search?type=track&limit=10&market=from_token&q=" + OAuth.Enc(q)).ConfigureAwait(false)).Obj("tracks"));
                return found.Objects().Where(tr => tr.Arr("artists").Objects().Any(x => x.StrOrNull("id") == aid)).Select(tr => Track(tr, null)).ToList();
            }).ConfigureAwait(false);
            return new ArtistPage(a, top, albums);
        }

        async Task<MusicItem> ResolveArtist(MusicItem item)
        {
            var uri = item.Uri;
            if (uri.StartsWith("spotify:artist:")) return item;
            try
            {
                // Tracks and albums carry their first artist (MusicItem.ArtistUri); older items ask the track or album.
                string aid = item.ArtistUri != null && item.ArtistUri.StartsWith("spotify:artist:") ? IdOf(item.ArtistUri) : null;
                if (aid == null)
                {
                    string path = uri.StartsWith("spotify:track:") ? "/tracks/" : uri.StartsWith("spotify:album:") ? "/albums/" : null;
                    if (path == null) return null;
                    aid = (await Api("GET", path + IdOf(uri)).ConfigureAwait(false)).Arr("artists").Objects().FirstOrDefault().StrOrNull("id");
                    if (aid == null) return null;
                }
                // The artist object of a track carries no picture; the artist's own one does.
                var o = await Api("GET", "/artists/" + IdOf(aid)).ConfigureAwait(false);
                return o != null ? SpotifyJson.Artist(o) : null;
            }
            catch (SpotifyException e) when (Absent(e)) { return null; }
        }
    }
}
