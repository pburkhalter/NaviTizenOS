using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.Spotify;
using static AccountFakes;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// Spotify against recorded-shape Web API answers (invented values): Android's SpotifyPluginTest case by case (same
/// names; its 63 cases, the box's own app read as this TV's app), then Tizen's routing (the TV's app started until it
/// registers, the Navi box as fallback where it hangs on this TV) and the phone page's lines. Texts are compared with
/// T(…), the English bundle the runner loads.
/// </summary>
static class SpotifyChecks
{
    /// <summary>One case's world (Android's setUp): a signed-in plugin, the token endpoint answering token.json.</summary>
    sealed class Ctx
    {
        public readonly Host Host = new Host();
        public readonly Net Net = new Net();
        public long Now = 1_795_000_000_000L;
        public readonly List<long> Slept = new List<long>();
        public readonly SpotifyPlugin Spotify;

        public Ctx()
        {
            Host.Settings("spotify")["clientId"] = "test-client";
            Host.Settings("spotify")["userId"] = "navi-test-user";
            Host.Secrets["spotify.refresh"] = "refresh-test";
            Net.On("POST", "/api/token", Ok("token.json"));
            Spotify = New();
        }

        /// <summary>A plugin on this world's host and network; [sleep] null = record the wait and let the time pass.</summary>
        public SpotifyPlugin New(Func<long, Task> sleep = null)
        {
            var s = new SpotifyPlugin(Net, () => Now, sleep ?? (ms => { Slept.Add(ms); Now += ms; return Task.CompletedTask; }));
            s.Init(Host);
            s.TvName = () => Task.FromResult<string>(null);
            return s;
        }

        public Dictionary<string, object> St => Host.Settings("spotify");
        public string Setting(string key) => St.TryGetValue(key, out var v) ? Convert.ToString(v) : "";
    }

    static MusicItem Item(string uri, MusicKind kind, string title = "", string image = null) =>
        new MusicItem(uri.Substring(uri.LastIndexOf(':') + 1), title, "", image, uri, kind: kind);

    static string L(IEnumerable<object> xs) => string.Join("|", xs);
    static void Seq(IEnumerable<object> want, IEnumerable<object> got, string what) => Is(L(want), L(got), what);

    /// <summary>The case running now: every line names it.</summary>
    static string current;
    static void Is(object want, object got, string what) => Eq(want, got, "spotify " + current + ": " + what);
    static void Yes(bool c, string what) => True(c, "spotify " + current + ": " + what);

    static async Task Throws<TEx>(Func<Task> f, string what, string message = null) where TEx : Exception
    {
        try { await f(); Fail("spotify " + current + ": " + what + ": no exception"); }
        catch (TEx e)
        {
            if (message == null || e.Message == message) Pass();
            else Fail("spotify " + current + ": " + what + ": message «" + e.Message + "», want «" + message + "»");
        }
        catch (Exception e) { Fail("spotify " + current + ": " + what + ": " + e.GetType().Name + " " + e.Message); }
    }

    static Task RateLimited(Func<Task> f, string what) => Throws<IOException>(f, what, T("spotify.error.rate_limited"));

    static Reply Raw(int code, string body) => new Reply(code, Encoding.UTF8.GetBytes(body));

    static Dictionary<string, object> Obj(params (string k, object v)[] kv) => kv.ToDictionary(p => p.k, p => p.v);

    /// <summary>One entry of the listening history (Android's played): a track of [album] by Lena Merten, in [context] (null = none).</summary>
    static Dictionary<string, object> Played(string at, string track, string album, string context)
    {
        var artists = new List<object> { Obj(("name", "Lena Merten"), ("uri", "spotify:artist:art9")) };
        var tr = Obj(("id", track), ("name", "Titel " + track), ("uri", "spotify:track:" + track), ("duration_ms", 200_000), ("artists", artists));
        if (album != null) tr["album"] = Obj(("id", album), ("name", "Album " + album), ("uri", "spotify:album:" + album), ("artists", artists));
        var o = Obj(("played_at", at), ("track", tr));
        if (context != null) o["context"] = Obj(("uri", context));
        return o;
    }

    static Reply Recent(params Dictionary<string, object>[] items) => Ok(Obj(("items", items.Cast<object>().ToList())));

    static async Task RunAsync()
    {
        var cases = new (string name, Func<Ctx, Task> run)[]
        {
            // ---- features ----
            ("featuresWithoutStations", async c =>
            {
                Seq(new object[] { MusicFeature.Albums, MusicFeature.Artists, MusicFeature.Playlists, MusicFeature.Queue, MusicFeature.Seek, MusicFeature.Shuffle },
                    c.Spotify.Features.Cast<object>(), "features");
                Yes(!c.Spotify.Features.Contains(MusicFeature.Stations), "no stations");
                Is(0, (await c.Spotify.Stations()).Count, "stations empty");
                Is(0, c.Net.Calls.Count, "features need no network");
            }),
            ("noFeaturesWhenSignedOut", c =>
            {
                c.Host.Secrets.Clear();
                Is(0, c.Spotify.Features.Count, "no features");
                return Task.CompletedTask;
            }),
            ("loginExpiresSixMonthsAfterTheLogin", c =>
            {
                Is(null, c.Spotify.LoginExpires(), "a login from before Navi stored the time");
                var at = new DateTime(2026, 1, 15, 20, 0, 0, DateTimeKind.Local);
                c.St["loginAt"] = new DateTimeOffset(at).ToUnixTimeMilliseconds();
                Is((long?)new DateTimeOffset(at.AddMonths(6)).ToUnixTimeMilliseconds(), c.Spotify.LoginExpires(), "six months later");
                return Task.CompletedTask;
            }),

            // ---- albums ----
            ("savedAlbums", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Ok("me_albums.json"));
                var albums = await c.Spotify.Albums();
                Is(2, albums.Count, "count");
                var a = albums[0];
                Is(MusicKind.Album, a.Kind, "kind");
                Is("alb1", a.Id, "id");
                Is("Nordlicht", a.Title, "title");
                Is("Invented Band, Guest Singer", a.Subtitle, "subtitle");
                Is("https://img.example/alb1-300", a.ImageUrl, "image");
                Is("spotify:album:alb1", a.Uri, "uri");
                Is("2021 · " + T("spotify.tracks", 3), a.Detail, "detail");
                Is("spotify:artist:art1", a.ArtistUri, "artist uri");
                Is("https://img.example/alb1-640", a.LargeImageUrl, "large image");
                Is("1999 · " + T("spotify.tracks", 60), albums[1].Detail, "detail 2");
                Is(null, albums[1].LargeImageUrl, "a single cover is not repeated as the large one");
                var call = c.Net.Of("GET", "/v1/me/albums").Single();
                Is("limit=50|market=from_token|offset=0", L(call.Query.OrderBy(kv => kv.Key).Select(kv => (object)(kv.Key + "=" + kv.Value))), "query");
                Is("Bearer access-test-1", call.Headers["Authorization"], "bearer");
            }),
            ("savedAlbumTracksNeedNoRequest", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Ok("me_albums.json"));
                var album = (await c.Spotify.Albums())[0];
                int before = c.Net.Calls.Count;
                var tracks = await c.Spotify.Tracks(album);
                Is(before, c.Net.Calls.Count, "the album came with all its tracks");
                Seq(new object[] { "Erstes Licht", "Polarnacht" }, tracks.Select(t => t.Title), "t2 is not playable here");
                foreach (var t in tracks)
                {
                    Is(MusicKind.Track, t.Kind, "kind");
                    Is("spotify:album:alb1", t.ContextUri, "context");
                    Is("Nordlicht", t.Detail, "detail");
                    Is("https://img.example/alb1-300", t.ImageUrl, "image");
                    Is("https://img.example/alb1-640", t.LargeImageUrl, "large image");
                    Is("spotify:artist:art1", t.ArtistUri, "artist uri");
                }
                Is(245_000L, tracks[1].DurationMs, "duration");
                Is("Invented Band, Guest Singer", tracks[1].Subtitle, "subtitle");
            }),
            ("albumTracksArePaged", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Ok("me_albums.json"));
                c.Net.On("GET", "/v1/albums/alb2/tracks", Ok(TrackPage("lt", 0, 50, 60)), Ok(TrackPage("lt", 50, 10, 60)));
                var album = (await c.Spotify.Albums())[1]; // came with 1 of 60 tracks
                var tracks = await c.Spotify.Tracks(album, 0, 100);
                Is(60, tracks.Count, "count");
                Is("lt59", tracks.Last().Id, "last");
                var calls = c.Net.Of("GET", "/v1/albums/alb2/tracks");
                Seq(new object[] { "0", "50" }, calls.Select(x => x.Q("offset")), "offsets");
                Seq(new object[] { "50", "50" }, calls.Select(x => x.Q("limit")), "limits");
                Yes(calls.All(x => x.Q("market") == "from_token"), "market");
                Yes(tracks.All(t => t.ContextUri == "spotify:album:alb2" && t.ImageUrl == "https://img.example/alb2-640" && t.Detail == "Long Album"), "container stands in");
                Is("spotify:artist:art2", tracks[0].ArtistUri, "built from the artist's id");
                // The whole album came: later pages from memory.
                Seq(new object[] { "lt50", "lt51" }, (await c.Spotify.Tracks(album, 50, 2)).Select(t => t.Id), "page from memory");
                Is(50, (await c.Spotify.Tracks(album)).Count, "first page from memory");
                Is(2, c.Net.Of("GET", "/v1/albums/alb2/tracks").Count, "no more requests");
            }),
            ("firstPageIsOneRequest", async c =>
            {
                c.Net.On("GET", "/v1/albums/big/tracks", Ok(TrackPage("b", 0, 50, 1000)), Ok(TrackPage("b", 50, 50, 1000)));
                var big = Item("spotify:album:big", MusicKind.Album);
                Is(SpotifyPlugin.PageSize, (await c.Spotify.Tracks(big)).Count, "one page");
                Is(1, c.Net.Of("GET", "/v1/albums/big/tracks").Count, "one request");
                // No cap any more: the next page continues where the first ended.
                Is("b50", (await c.Spotify.Tracks(big, 50, 50)).First().Id, "next page");
                Is("50", c.Net.Of("GET", "/v1/albums/big/tracks")[1].Q("offset"), "next offset");
            }),
            ("albumsPageBeyondFifty", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Ok(AlbumPage(0, 50, 70)), Ok(AlbumPage(50, 20, 70)));
                Is(70, (await c.Spotify.Albums(0, 80)).Count, "count");
                Seq(new object[] { "0/50", "50/30" }, c.Net.Of("GET", "/v1/me/albums").Select(x => x.Q("offset") + "/" + x.Q("limit")), "pages");
            }),
            ("albumsFromAnOffset", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Ok(AlbumPage(20, 5, 25)));
                Is(5, (await c.Spotify.Albums(20, 10)).Count, "count");
                var call = c.Net.Of("GET", "/v1/me/albums").Single();
                Is("20", call.Q("offset"), "offset");
                Is("10", call.Q("limit"), "limit");
            }),

            // ---- playlists ----
            ("playlists", async c =>
            {
                c.Net.On("GET", "/v1/me/playlists", Ok("me_playlists.json"));
                var list = await c.Spotify.Playlists();
                Seq(new object[] { "Abendrunde", "Gemeinsam", "Fremde Liste" }, list.Select(p => p.Title), "titles");
                Yes(list.All(p => p.Kind == MusicKind.Playlist), "kind");
                Is(T("spotify.tracks", 6), list[0].Subtitle, "count");
                Is(T("spotify.tracks_one"), list[1].Subtitle, "one");
                Is(T("spotify.playlist"), list[2].Subtitle, "someone else's: Spotify tells no count");
                Is("Another Curator", list[2].Detail, "owner");
                Is("https://img.example/pl-foreign-300", list[2].ImageUrl, "image");
                Is("https://img.example/pl-foreign-640", list[2].LargeImageUrl, "large image");
                Is("https://img.example/pl-own", list[0].ImageUrl, "own covers come without a size");
                Is(null, list[0].LargeImageUrl, "no large own cover");
                Yes(list.All(p => p.ArtistUri == null), "no artist");
            }),
            ("ownPlaylistTracks", async c =>
            {
                c.Net.On("GET", "/v1/me/playlists", Ok("me_playlists.json"));
                c.Net.On("GET", "/v1/playlists/pl-own/items", Ok("playlist_items.json"));
                var own = (await c.Spotify.Playlists())[0];
                var tracks = await c.Spotify.Tracks(own);
                // Left out: a local file, an episode, a vanished track, one not playable in the account's country.
                Seq(new object[] { "p1", "p6" }, tracks.Select(t => t.Id), "playable only");
                Yes(tracks.All(t => t.ContextUri == "spotify:playlist:pl-own" && t.Kind == MusicKind.Track), "context");
                Is("Nordlicht", tracks[0].Detail, "album");
                Is("https://img.example/alb1-300", tracks[0].ImageUrl, "image");
                Is(199_000L, tracks[0].DurationMs, "duration");
                Is("Guest Singer", tracks[1].Subtitle, "the deprecated \"track\" key still reads");
                Is("spotify:artist:art1", tracks[0].ArtistUri, "artist uri");
                Is("https://img.example/alb1-640", tracks[0].LargeImageUrl, "large image");
                Is(null, tracks[1].ArtistUri, "its artist came without uri or id");
                var call = c.Net.Of("GET", "/v1/playlists/pl-own/items").Single();
                Is("from_token", call.Q("market"), "market");
                Yes(call.Q("fields").StartsWith("total,items(is_local,item("), "fields");
                Yes(call.Q("fields").Contains("artists(name,uri)"), "fields: artists");
            }),
            ("foreignPlaylistAsksNothing", async c =>
            {
                c.Net.On("GET", "/v1/me/playlists", Ok("me_playlists.json"));
                var list = await c.Spotify.Playlists();
                Seq(new object[] { false, false, true }, list.Select(p => (object)p.TracksHidden), "hidden");
                int before = c.Net.Calls.Count;
                Is(0, (await c.Spotify.Tracks(list[2])).Count, "empty");
                Is(before, c.Net.Calls.Count, "no request");
            }),
            ("hiddenTracksAreNeverAsked", async c =>
            {
                // A fresh plugin that never listed the playlist: the item's own flag suffices.
                var p = new MusicItem("pl-x", "X", "", null, "spotify:playlist:pl-x", kind: MusicKind.Playlist, tracksHidden: true);
                Is(0, (await c.Spotify.Tracks(p, 0, 20)).Count, "empty");
                Is(0, c.Net.Calls.Count, "no request");
            }),
            ("playlistPagesFollowEachOtherDespiteLeftOutEntries", async c =>
            {
                Func<int, bool> local = i => i % 7 == 3; // 17 of 120 entries are local files
                c.Net.Serve("GET", "/v1/playlists/pl-long/items", PlaylistServer(120, local));
                var p = Item("spotify:playlist:pl-long", MusicKind.Playlist);
                var expected = Enumerable.Range(0, 120).Where(i => !local(i)).Select(i => "pl" + i).ToList();
                Is(103, expected.Count, "entries");
                Seq(expected.Take(SpotifyPlugin.PageSize), (await c.Spotify.Tracks(p)).Select(t => t.Id), "first page");
                var got = new List<string>();
                int pageCalls = c.Net.Calls.Count;
                while (true)
                {
                    var page = await c.Spotify.Tracks(p, got.Count, 40);
                    var calls = c.Net.Calls.Skip(pageCalls).Where(x => x.Path == "/v1/playlists/pl-long/items").ToList();
                    if (got.Count > 0 && calls.Count > 0)
                    {
                        // Each page starts where the previous one ended (Spotify offsets count the local files too).
                        var last = c.Net.Calls.Take(pageCalls).Last(x => x.Path == "/v1/playlists/pl-long/items");
                        Is(int.Parse(last.Q("offset")) + int.Parse(last.Q("limit")), int.Parse(calls.First().Q("offset")), "continues at " + got.Count);
                    }
                    pageCalls = c.Net.Calls.Count;
                    got.AddRange(page.Select(t => t.Id));
                    if (page.Count < 40) break;
                }
                Seq(expected, got, "all, in order");
                Is(got.Count, got.Distinct().Count(), "no doubles");
                Yes(c.Net.Of("GET", "/v1/playlists/pl-long/items").All(x => int.Parse(x.Q("limit")) <= SpotifyPlugin.PageSize), "limits");
            }),
            ("playlistPageFromAnUnreadStartWalksThere", async c =>
            {
                Func<int, bool> local = i => i % 7 == 3;
                c.Net.Serve("GET", "/v1/playlists/pl-long/items", PlaylistServer(120, local));
                var expected = Enumerable.Range(0, 120).Where(i => !local(i)).Select(i => "pl" + i).ToList();
                var page = await c.Spotify.Tracks(Item("spotify:playlist:pl-long", MusicKind.Playlist), 50, 10);
                Seq(expected.Skip(50).Take(10), page.Select(t => t.Id), "page");
                Is("0", c.Net.Of("GET", "/v1/playlists/pl-long/items").First().Q("offset"), "walks from 0");
                Yes(page.All(t => t.ArtistUri == "spotify:artist:art1" && t.ContextUri == "spotify:playlist:pl-long"), "artist and context");
            }),
            ("refusedPlaylistIsEmptyAndRemembered", async c =>
            {
                c.Net.On("GET", "/v1/playlists/zz/items", Status(403));
                var p = Item("spotify:playlist:zz", MusicKind.Playlist);
                Is(0, (await c.Spotify.Tracks(p)).Count, "empty");
                Is(0, (await c.Spotify.Tracks(p)).Count, "empty again");
                Is(1, c.Net.Of("GET", "/v1/playlists/zz/items").Count, "asked once");
            }),
            ("unknownUserIdIsAskedOnce", async c =>
            {
                c.St.Remove("userId");
                c.Net.On("GET", "/v1/me", Ok("me.json"));
                c.Net.On("GET", "/v1/me/playlists", Ok("me_playlists.json"));
                await c.Spotify.Playlists();
                await c.Spotify.Playlists();
                Is(1, c.Net.Of("GET", "/v1/me").Count, "once");
                Is("navi-test-user", c.Setting("userId"), "stored");
            }),

            // ---- artists ----
            ("followedArtistsPageByCursor", async c =>
            {
                c.Net.On("GET", "/v1/me/following", Ok("following_page1.json"), Ok("following_page2.json"));
                var first = await c.Spotify.Artists(0, 2);
                Seq(new object[] { "Invented Band", "Various Inventions" }, first.Select(a => a.Title), "first page");
                Yes(first.All(a => a.Kind == MusicKind.Artist && a.Subtitle == T("spotify.artist")), "kind and subtitle");
                Is("https://img.example/art1-320", first[0].ImageUrl, "image");
                Is("https://img.example/art1-640", first[0].LargeImageUrl, "large image");
                Is(null, first[1].ImageUrl, "no image");
                Is(null, first[1].LargeImageUrl, "no large image");
                var second = await c.Spotify.Artists(2, 2);
                Seq(new object[] { "art9" }, second.Select(a => a.Id), "second page");
                var calls = c.Net.Of("GET", "/v1/me/following");
                Seq(new object[] { null, "art2" }, calls.Select(x => x.Q("after")), "cursors");
                Yes(calls.All(x => x.Q("type") == "artist"), "type");
                Is(0, c.Net.Of("GET", "/v1/me/top/artists").Count, "no top artists");
            }),
            ("followedArtistsWalkToAnUnreadOffset", async c =>
            {
                c.Net.On("GET", "/v1/me/following", Ok("following_page1.json"), Ok("following_page2.json"));
                var list = await c.Spotify.Artists(2, 5); // page 0..1 never read: walk there first
                Seq(new object[] { "art9" }, list.Select(a => a.Id), "page");
                var calls = c.Net.Of("GET", "/v1/me/following");
                Seq(new object[] { "2", "5" }, calls.Select(x => x.Q("limit")), "limits");
                Seq(new object[] { null, "art2" }, calls.Select(x => x.Q("after")), "cursors");
            }),
            ("withoutFollowPermissionTopArtistsStandIn", async c =>
            {
                c.Net.On("POST", "/api/token", Ok("token_no_follow.json"));
                c.Net.On("GET", "/v1/me/top/artists", Ok("top_artists.json"));
                c.Net.On("GET", "/v1/me/player/recently-played", Ok("recently_played.json"));
                await c.Spotify.RecentlyPlayed(1); // any call: learns the granted scopes
                var list = await c.Spotify.Artists();
                Seq(new object[] { "Most Played", "Second Favourite" }, list.Select(a => a.Title), "top artists");
                Is(0, c.Net.Of("GET", "/v1/me/following").Count, "not asked");
                Is("medium_term", c.Net.Of("GET", "/v1/me/top/artists").Single().Q("time_range"), "time range");
                Yes(c.Spotify.PhoneSteps().Any(s => s is PhoneStep.Text t && t.Value == T("spotify.phone.follow_scope")), "phone page asks for a new login");
            }),
            ("followingNoneTopArtistsStandIn", async c =>
            {
                c.Net.On("GET", "/v1/me/player/recently-played", Ok("recently_played.json"));
                await c.Spotify.RecentlyPlayed(1); // learns the scopes (incl. user-follow-read)
                c.Net.On("GET", "/v1/me/following", Ok("following_empty.json"));
                c.Net.On("GET", "/v1/me/top/artists", Ok("top_artists.json"));
                Is(2, (await c.Spotify.Artists()).Count, "top artists");
                Is(1, c.Net.Of("GET", "/v1/me/following").Count, "followed asked once");
                Yes(!c.Spotify.PhoneSteps().Any(s => s is PhoneStep.Text t && t.Value == T("spotify.phone.follow_scope")), "no new login needed");
            }),
            ("artistPage", async c =>
            {
                c.Net.On("GET", "/v1/artists/art1/albums", Ok("artist_albums.json"));
                c.Net.On("GET", "/v1/search", Ok("search_artist_tracks.json"));
                var artist = Item("spotify:artist:art1", MusicKind.Artist, "Invented Band", "https://img.example/art1-320");
                var page = await c.Spotify.Artist(artist);
                Is(artist, page.Artist, "the artist itself");
                Seq(new object[] { "Nordlicht", "Funke" }, page.Albums.Select(a => a.Title), "albums");
                Is("2024 · " + T("spotify.tracks_one"), page.Albums[1].Detail, "single");
                Seq(new object[] { "t3", "s1" }, page.TopTracks.Select(t => t.Id), "the tribute band's cover is not theirs");
                Yes(page.TopTracks.All(t => t.ContextUri == null), "no context");
                Is(0, page.Related.Count, "no related");
                var albums = c.Net.Of("GET", "/v1/artists/art1/albums").Single();
                Is("album,single", albums.Q("include_groups"), "groups");
                Is("10", albums.Q("limit"), "albums limit");
                var search = c.Net.Of("GET", "/v1/search").Single();
                Is("artist:\"Invented Band\"", search.Q("q"), "query");
                Is("track", search.Q("type"), "type");
                Is("10", search.Q("limit"), "search limit");
            }),
            ("artistPageSurvivesRemovedEndpoints", async c =>
            {
                c.Net.On("GET", "/v1/artists/art1/albums", Status(404));
                c.Net.On("GET", "/v1/search", Status(403));
                var page = await c.Spotify.Artist(Item("spotify:artist:art1", MusicKind.Artist, "Invented Band"));
                Yes(page != null, "a page");
                Yes(page != null && page.Albums.Count == 0 && page.TopTracks.Count == 0, "empty");
            }),
            ("artistOfATrack", async c =>
            {
                c.Net.On("GET", "/v1/tracks/t1", Ok("track.json"));
                c.Net.On("GET", "/v1/artists/art1", Ok("artist.json"));
                c.Net.On("GET", "/v1/artists/art1/albums", Ok("artist_albums.json"));
                c.Net.On("GET", "/v1/search", Ok("search_artist_tracks.json"));
                var page = await c.Spotify.Artist(Item("spotify:track:t1", MusicKind.Track, "Erstes Licht"));
                Is("spotify:artist:art1", page.Artist.Uri, "uri");
                Is(MusicKind.Artist, page.Artist.Kind, "kind");
                Is("https://img.example/art1-320", page.Artist.ImageUrl, "picture");
                Is(2, page.Albums.Count, "albums");
            }),
            ("artistOfATrackInOneRequest", async c =>
            {
                c.Net.On("GET", "/v1/artists/art1", Ok("artist.json"));
                c.Net.On("GET", "/v1/artists/art1/albums", Ok("artist_albums.json"));
                c.Net.On("GET", "/v1/search", Ok("search_artist_tracks.json"));
                c.Net.On("GET", "/v1/me/player/queue", Ok("queue.json"));
                var queued = (await c.Spotify.Queue()).Last(); // Polarnacht by art1, as the player shows it
                Is("spotify:artist:art1", queued.ArtistUri, "artist uri");
                var page = await c.Spotify.Artist(queued);
                Is("Invented Band", page.Artist.Title, "artist");
                Is(0, c.Net.Of("GET", "/v1/tracks/t3").Count, "no request for the track itself");
                Is(1, c.Net.Of("GET", "/v1/artists/art1").Count, "one for the artist");
            }),
            ("unknownArtistIsNull", async c =>
            {
                c.Net.On("GET", "/v1/tracks/gone", Status(404));
                Is(null, await c.Spotify.Artist(Item("spotify:track:gone", MusicKind.Track)), "gone");
                Is(null, await c.Spotify.Artist(Item("spotify:show:x", MusicKind.Track)), "the uri decides, not the kind");
            }),

            // ---- player ----
            ("nowPlayingAndQueue", async c =>
            {
                c.Net.On("GET", "/v1/me/player", Ok("player.json"));
                c.Net.On("GET", "/v1/me/player/queue", Ok("queue.json"));
                var np = await c.Spotify.NowPlaying();
                Is("Dämmerung", np.Title, "title");
                Is("Invented Band", np.Artist, "artist");
                Is("Nordlicht", np.Album, "album");
                Is("spotify:track:p1", np.TrackUri, "track uri");
                Is("spotify:playlist:pl-own", np.ContextUri, "context uri");
                Is(61_000L, np.ProgressMs, "progress");
                Is(199_000L, np.DurationMs, "duration");
                Is((int?)42, np.Volume, "volume");
                Is("dev-box", np.DeviceId, "device");
                Is((bool?)false, np.Shuffle, "shuffle");
                Is("https://img.example/alb1-640", np.LargeImageUrl, "large cover");
                var q = await c.Spotify.Queue();
                Seq(new object[] { "p6", "t3" }, q.Select(t => t.Id), "no episode");
                Yes(q.All(t => t.ContextUri == "spotify:playlist:pl-own" && t.Kind == MusicKind.Track), "the playing context");
                Is("Solo", q[0].Detail, "album");
                Is(210_000L, q[0].DurationMs, "duration");
            }),
            ("nothingPlaying", async c =>
            {
                c.Net.On("GET", "/v1/me/player", NoContent);
                c.Net.On("GET", "/v1/me/player/queue", NoContent);
                Is(null, await c.Spotify.NowPlaying(), "nothing");
                Is(0, (await c.Spotify.Queue()).Count, "no queue");
            }),
            ("queueWithoutDeviceIsEmpty", async c =>
            {
                c.Net.On("GET", "/v1/me/player/queue", Status(404));
                Is(0, (await c.Spotify.Queue()).Count, "empty");
            }),
            ("controlsGoToTheirEndpoints", async c =>
            {
                foreach (var p in new[] { "play", "pause" }) c.Net.On("PUT", "/v1/me/player/" + p, NoContent);
                foreach (var p in new[] { "next", "previous" }) c.Net.On("POST", "/v1/me/player/" + p, NoContent);
                await c.Spotify.Control(MusicControl.Play);
                await c.Spotify.Control(MusicControl.Pause);
                await c.Spotify.Control(MusicControl.Next);
                await c.Spotify.Control(MusicControl.Previous);
                Seq(new object[] { "PUT /v1/me/player/play", "PUT /v1/me/player/pause", "POST /v1/me/player/next", "POST /v1/me/player/previous" },
                    c.Net.Calls.Where(x => x.Path.StartsWith("/v1/me/player/")).Select(x => x.Method + " " + x.Path), "endpoints");
            }),
            ("toggleAsksWhatPlaysFirst", async c =>
            {
                // player.json plays: toggle pauses.
                c.Net.On("GET", "/v1/me/player", Ok("player.json"));
                c.Net.On("PUT", "/v1/me/player/pause", NoContent);
                await c.Spotify.Control(MusicControl.Toggle);
                Is(1, c.Net.Of("PUT", "/v1/me/player/pause").Count, "paused");
                Is(0, c.Net.Of("PUT", "/v1/me/player/play").Count, "not played");
            }),
            ("controlIdsRoundTrip", c =>
            {
                // The API, MCP and Start's card name controls by id; an unknown name is no control.
                var all = Enum.GetValues(typeof(MusicControl)).Cast<MusicControl>().ToList();
                foreach (var ctl in all) Is((MusicControl?)ctl, MusicControls.Of(ctl.Id()), "round trip " + ctl);
                Seq(new object[] { "toggle", "play", "pause", "next", "previous" }, all.Select(x => x.Id()), "ids");
                Is(null, MusicControls.Of("stop"), "stop is none");
                Is(null, MusicControls.Of(null), "null is none");
                return Task.CompletedTask;
            }),
            ("theControlToolRefusesUnknownActions", async c =>
            {
                var tool = c.Spotify.Tools().First(t => t.Name == "music_control");
                c.Net.On("POST", "/v1/me/player/next", NoContent);
                Is("ok", await tool.Run(new Dictionary<string, object> { ["action"] = "next" }), "next");
                await Throws<ToolError>(() => tool.Run(new Dictionary<string, object> { ["action"] = "rewind" }), "rewind refused");
                Is(1, c.Net.Calls.Count(x => x.Path.StartsWith("/v1/me/player/")), "one control sent");
            }),
            ("seek", async c =>
            {
                c.Net.On("PUT", "/v1/me/player/seek", NoContent);
                await c.Spotify.Seek(83_000);
                await c.Spotify.Seek(-5);
                Seq(new object[] { "83000", "0" }, c.Net.Of("PUT", "/v1/me/player/seek").Select(x => x.Q("position_ms")), "positions");
            }),
            ("shuffle", async c =>
            {
                c.Net.On("PUT", "/v1/me/player/shuffle", NoContent);
                await c.Spotify.Shuffle(true);
                await c.Spotify.Shuffle(false);
                Seq(new object[] { "true", "false" }, c.Net.Of("PUT", "/v1/me/player/shuffle").Select(x => x.Q("state")), "states");
                var on = FixtureJson("player.json");
                on["shuffle_state"] = true;
                c.Net.On("GET", "/v1/me/player", Ok(on));
                Is((bool?)true, (await c.Spotify.NowPlaying()).Shuffle, "on");
                on.Remove("shuffle_state");
                c.Net.On("GET", "/v1/me/player", Ok(on));
                Is(null, (await c.Spotify.NowPlaying()).Shuffle, "unknown");
            }),

            // ---- counts ----
            ("countsComeWithThePagesRead", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Ok("me_albums.json"));
                c.Net.On("GET", "/v1/me/playlists", Ok("me_playlists.json"));
                c.Net.On("GET", "/v1/me/following", Ok("following_page1.json"));
                await c.Spotify.Albums();
                await c.Spotify.Playlists();
                await c.Spotify.Artists(0, 2);
                int before = c.Net.Calls.Count;
                Is(2, await c.Spotify.Count(MusicKind.Album), "albums");
                Is(3, await c.Spotify.Count(MusicKind.Playlist), "playlists");
                Is(3, await c.Spotify.Count(MusicKind.Artist), "the followed total, not the page's two");
                Is(before, c.Net.Calls.Count, "no extra request");
                Is(-1, await c.Spotify.Count(MusicKind.Track), "tracks");
                Is(-1, await c.Spotify.Count(MusicKind.Station), "stations");
                Is(before, c.Net.Calls.Count, "still none");
            }),
            ("countAloneAsksForOneEntry", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Ok(AlbumPage(0, 1, 42)));
                c.Net.On("GET", "/v1/me/playlists", Ok("me_playlists.json"));
                c.Net.On("GET", "/v1/me/following", Ok("following_page1.json"));
                Is(42, await c.Spotify.Count(MusicKind.Album), "albums");
                Is(3, await c.Spotify.Count(MusicKind.Playlist), "playlists");
                Is(3, await c.Spotify.Count(MusicKind.Artist), "artists");
                Is("1", c.Net.Of("GET", "/v1/me/albums").Single().Q("limit"), "albums limit");
                Is("1", c.Net.Of("GET", "/v1/me/playlists").Single().Q("limit"), "playlists limit");
                Is("1", c.Net.Of("GET", "/v1/me/following").Single().Q("limit"), "following limit");
                // Within ten minutes from memory, then asked again.
                await c.Spotify.Count(MusicKind.Album);
                Is(1, c.Net.Of("GET", "/v1/me/albums").Count, "from memory");
                c.Now += 11 * 60_000L;
                await c.Spotify.Count(MusicKind.Album);
                Is(2, c.Net.Of("GET", "/v1/me/albums").Count, "asked again");
            }),
            ("artistCountFollowsTheListShown", async c =>
            {
                // No follow permission: the top artists are shown, so they are counted.
                c.Net.On("POST", "/api/token", Ok("token_no_follow.json"));
                c.Net.On("GET", "/v1/me/top/artists", Ok("top_artists.json"));
                Is(2, await c.Spotify.Count(MusicKind.Artist), "top artists");
                Is(0, c.Net.Of("GET", "/v1/me/following").Count, "followed not asked");
            }),
            ("followingNoneCountsTheTopArtists", async c =>
            {
                c.Net.On("GET", "/v1/me/following", Ok("following_empty.json"));
                c.Net.On("GET", "/v1/me/top/artists", Ok("top_artists.json"));
                Is(2, await c.Spotify.Count(MusicKind.Artist), "count");
                await c.Spotify.Artists();
                Is(2, await c.Spotify.Count(MusicKind.Artist), "after the list");
            }),
            ("countErrorsAreUnknown", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Status(500));
                c.Net.On("GET", "/v1/me/playlists", Status(403));
                c.Net.On("GET", "/v1/me/following", Status(429, retryAfterS: 120));
                Is(-1, await c.Spotify.Count(MusicKind.Album), "server error");
                Is(-1, await c.Spotify.Count(MusicKind.Playlist), "refused");
                Is(-1, await c.Spotify.Count(MusicKind.Artist), "rate limited");
                // Signed out: no token, no request.
                c.Host.Secrets.Clear();
                var fresh = c.New(_ => Task.CompletedTask);
                int before = c.Net.Calls.Count;
                Is(-1, await fresh.Count(MusicKind.Album), "signed out");
                Is(before, c.Net.Calls.Count, "no request");
            }),
            ("playTrackInItsContext", async c =>
            {
                c.Net.On("PUT", "/v1/me/player/play", NoContent);
                await c.Spotify.Play(new MusicItem("p1", "Dämmerung", "", null, "spotify:track:p1", "spotify:playlist:pl-own"), "dev-box");
                var call = c.Net.Of("PUT", "/v1/me/player/play").Single();
                Is("dev-box", call.Q("device_id"), "device");
                Is("spotify:playlist:pl-own", call.Json().Str("context_uri"), "context");
                Is("spotify:track:p1", call.Json().Obj("offset").Str("uri"), "offset");
            }),
            ("queuedTrackOutsideTheContextPlaysAlone", async c =>
            {
                c.Net.On("PUT", "/v1/me/player/play", Status(404), NoContent);
                await c.Spotify.Play(new MusicItem("x", "Queued", "", null, "spotify:track:x", "spotify:album:alb1"), "dev-box");
                var calls = c.Net.Of("PUT", "/v1/me/player/play");
                Is(2, calls.Count, "retried");
                Is("spotify:track:x", calls[1].Json().Arr("uris").FirstOrDefault(), "alone");
                Yes(!calls[1].Json().ContainsKey("context_uri"), "no context");
            }),
            ("playContainersAsAWhole", async c =>
            {
                c.Net.On("PUT", "/v1/me/player/play", NoContent);
                var uris = new[] { "spotify:album:alb1", "spotify:playlist:pl-foreign", "spotify:artist:art1" };
                foreach (var uri in uris) await c.Spotify.Play(Item(uri, MusicKind.Album), "dev-box");
                Seq(uris, c.Net.Of("PUT", "/v1/me/player/play").Select(x => x.Json().Str("context_uri")), "contexts");
            }),

            // ---- browsing ----
            ("recentlyPlayedKeepsOnlyOffsetContexts", async c =>
            {
                c.Net.On("GET", "/v1/me/player/recently-played", Ok("recently_played.json"));
                var r = await c.Spotify.RecentlyPlayed(2);
                Is("spotify:album:alb1", r[0].ContextUri, "album context");
                Is(null, r[1].ContextUri, "an artist context takes no offset");
                Is("Nordlicht", r[0].Detail, "album");
                Is(245_000L, r[0].DurationMs, "duration");
            }),
            // ---- Für dich (owner 2026-11-29; Android ccb5757) ----
            ("recentContextsAreTheContainersEachOnce", async c =>
            {
                c.Net.On("GET", "/v1/me/player/recently-played", Recent(
                    Played("2026-11-29T10:05:00Z", "t1", "alb1", "spotify:album:alb1"),
                    Played("2026-11-29T10:00:00Z", "t2", "alb1", "spotify:album:alb1"),
                    Played("2026-11-29T09:00:00Z", "t3", "alb2", "spotify:playlist:pl1"),
                    Played("2026-11-29T08:00:00Z", "t4", "alb3", "spotify:artist:art9"),
                    Played("2026-11-29T07:00:00Z", "t5", "alb4", null)));
                c.Net.On("GET", "/v1/playlists/pl1", Ok(Obj(("id", "pl1"), ("name", "Abendruhe"), ("uri", "spotify:playlist:pl1"),
                    ("owner", Obj(("id", "navi-test-user"), ("display_name", "Navi"))), ("items", Obj(("total", 24))))));
                c.Net.On("GET", "/v1/artists/art9", Ok(Obj(("id", "art9"), ("name", "Lena Merten"), ("uri", "spotify:artist:art9"))));
                var r = await c.Spotify.RecentContexts(10);
                Seq(new object[] { "spotify:album:alb1", "spotify:playlist:pl1", "spotify:artist:art9", "spotify:album:alb4" }, r.Select(x => x.Uri), "containers once");
                Seq(new object[] { MusicKind.Album, MusicKind.Playlist, MusicKind.Artist, MusicKind.Album }, r.Select(x => (object)x.Kind), "kinds");
                Is(T("spotify.playlist_count", 24), r[1].Subtitle, "a playlist's count");
                Is(T("spotify.album_by", "Lena Merten"), r[0].Subtitle, "an album's artist");
                Is(0, c.Net.Of("GET", "/v1/albums/alb1").Count, "the album comes from the track itself");
                Is("50", c.Net.Of("GET", "/v1/me/player/recently-played").Single().Q("limit"), "the history's length");
                // The lookups are kept: a second round reads only the history.
                await c.Spotify.RecentContexts(10);
                Is(1, c.Net.Of("GET", "/v1/playlists/pl1").Count, "the playlist was kept");
                Is(2, (await c.Spotify.RecentContexts(2)).Count, "limit");
            }),
            ("aContainerThatCannotBeReadIsLeftOut", async c =>
            {
                c.Net.On("GET", "/v1/me/player/recently-played", Recent(
                    Played("2026-11-29T10:00:00Z", "t1", "alb1", "spotify:playlist:gone"),
                    Played("2026-11-29T09:00:00Z", "t2", "alb2", "spotify:album:alb2")));
                c.Net.On("GET", "/v1/playlists/gone", Status(404));
                Seq(new object[] { "spotify:album:alb2" }, (await c.Spotify.RecentContexts(10)).Select(x => x.Uri), "left out");
            }),
            ("topArtistsFromTheirEndpoint", async c =>
            {
                c.Net.On("GET", "/v1/me/top/artists", Ok("top_artists.json"));
                var a = await c.Spotify.TopArtists(12);
                Yes(a.Count > 0, "some");
                Yes(a.All(x => x.Kind == MusicKind.Artist), "artists");
                Is("12", c.Net.Of("GET", "/v1/me/top/artists").Single().Q("limit"), "limit");
            }),
            ("lastPlayedWithWhereItStopped", async c =>
            {
                c.Net.On("GET", "/v1/me/player/recently-played", Recent(Played("2026-11-28T20:00:00Z", "t1", "alb1", "spotify:album:alb1")));
                c.Net.On("GET", "/v1/me/player", Ok(Obj(("is_playing", false), ("progress_ms", 134_000), ("item", Obj(("uri", "spotify:track:t1"))))));
                var last = await c.Spotify.LastPlayed();
                Is("spotify:album:alb1", last.Context.Uri, "context");
                Is("spotify:track:t1", last.Track.Uri, "track");
                Is(134_000L, last.PositionMs, "where it stopped");
                Is(DateTimeOffset.Parse("2026-11-28T20:00:00Z").ToUnixTimeMilliseconds(), last.PlayedAt, "when");
                // Another track in the player: from the start.
                c.Net.On("GET", "/v1/me/player", Ok(Obj(("is_playing", false), ("progress_ms", 5_000), ("item", Obj(("uri", "spotify:track:other"))))));
                Is(0L, (await c.Spotify.LastPlayed()).PositionMs, "another track: from the start");
                // Resume: the album at the track and its position.
                c.Net.On("PUT", "/v1/me/player/play", NoContent);
                await c.Spotify.Resume(last, "dev-box");
                var call = c.Net.Of("PUT", "/v1/me/player/play").Last();
                Is("dev-box", call.Q("device_id"), "device");
                var body = call.Json();
                Is("spotify:album:alb1", body.Str("context_uri"), "resume context");
                Is("spotify:track:t1", body.Obj("offset").Str("uri"), "resume offset");
                Is(134_000L, body.Long("position_ms"), "resume position");
            }),
            ("shareLinks", c =>
            {
                Is("https://open.spotify.com/album/abc123", c.Spotify.ShareLink("spotify:album:abc123"), "album");
                Is("https://open.spotify.com/playlist/P1", c.Spotify.ShareLink("spotify:user:someone:playlist:P1"), "a user's playlist");
                Is(null, c.Spotify.ShareLink("spotify:album:../x"), "no path");
                Is(null, c.Spotify.ShareLink("https://example.com"), "no uri");
                Is(null, c.Spotify.ShareLink("spotify:collection:tracks"), "no container");
                return Task.CompletedTask;
            }),
            ("searchHasKinds", async c =>
            {
                c.Net.On("GET", "/v1/search", Ok("search.json"));
                var hits = await c.Spotify.Search("nord");
                Seq(new object[] { MusicKind.Playlist, MusicKind.Album, MusicKind.Track, MusicKind.Artist }, hits.Select(h => (object)h.Kind), "kinds");
                Yes(hits[0].TracksHidden, "someone else's playlist");
                Is("spotify:artist:art1", hits[1].ArtistUri, "album's artist");
                Is("spotify:artist:art1", hits[2].ArtistUri, "track's artist");
                var call = c.Net.Of("GET", "/v1/search").Single();
                Is("5", call.Q("limit"), "limit");
                Is("track,playlist,album,artist", call.Q("type"), "types");
            }),

            // ---- errors ----
            ("unauthorizedRenewsTheTokenOnce", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Status(401), Ok("me_albums.json"));
                Is(2, (await c.Spotify.Albums()).Count, "albums");
                var refreshes = c.Net.Of("POST", "/api/token");
                Is(2, refreshes.Count, "the first token, then the renewal after the 401");
                Yes(refreshes.All(x => x.Body.Contains("grant_type=refresh_token") && x.Body.Contains("client_id=test-client")), "refresh grants");
                Yes(c.Setting("scopes").Contains("user-follow-read"), "scopes kept");
            }),
            ("tokenIsReusedUntilItExpires", async c =>
            {
                c.Net.On("GET", "/v1/me/player", NoContent);
                await c.Spotify.NowPlaying();
                c.Now += 30 * 60_000L;
                await c.Spotify.NowPlaying();
                Is(1, c.Net.Of("POST", "/api/token").Count, "reused");
                c.Now += 31 * 60_000L;
                await c.Spotify.NowPlaying();
                Is(2, c.Net.Of("POST", "/api/token").Count, "renewed");
            }),
            ("expiredLoginSignsOut", async c =>
            {
                c.St["loginAt"] = c.Now - 1000;
                c.St["scopes"] = "user-follow-read";
                c.Net.On("POST", "/api/token", Raw(400, "{\"error\":\"invalid_grant\",\"error_description\":\"Refresh token expired\"}"));
                await Throws<IOException>(() => c.Spotify.Albums(), "error", T("spotify.error.login_expired"));
                Is("", c.Host.Secret("spotify.refresh"), "secret deleted");
                Yes(!c.Spotify.Status().Ready, "not ready");
                Yes(!c.St.ContainsKey("loginAt"), "login time dropped");
                Is(0, c.Net.Api.Count, "no Web API call");
            }),
            ("shortRateLimitIsWaitedOut", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Status(429, retryAfterS: 1), Ok("me_albums.json"));
                Is(2, (await c.Spotify.Albums()).Count, "albums");
                Seq(new object[] { 1000L }, c.Slept.Cast<object>(), "waited");
            }),
            ("longRateLimitFailsFastUntilOver", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Status(429, retryAfterS: 120), Ok("me_albums.json"));
                await RateLimited(() => c.Spotify.Albums(), "first");
                Is(0, c.Slept.Count, "no wait");
                c.Now += 60_000;
                await RateLimited(() => c.Spotify.Albums(), "while it lasts");
                Is(1, c.Net.Of("GET", "/v1/me/albums").Count, "no request while the wait lasts");
                c.Now += 61_000;
                Is(2, (await c.Spotify.Albums()).Count, "afterwards");
            }),
            ("rateLimitWithoutRetryAfterWaitsThirtySeconds", async c =>
            {
                c.Net.On("GET", "/v1/me/player", Status(429), NoContent);
                await RateLimited(() => c.Spotify.NowPlaying(), "first");
                c.Now += 29_000;
                await RateLimited(() => c.Spotify.NowPlaying(), "29 s later");
                c.Now += 2_000;
                Is(null, await c.Spotify.NowPlaying(), "31 s later");
            }),
            ("otherErrorsAreNotHidden", async c =>
            {
                // Tizen: worded by its meaning (the page shows it), Android's "Spotify: HTTP 500".
                c.Net.On("GET", "/v1/me/albums", Status(500));
                await Throws<IOException>(() => c.Spotify.Albums(), "error", T("net.server_error", 500));
            }),
            ("refusedLibraryEndpointsAreEmpty", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Status(403));
                c.Net.On("GET", "/v1/me/playlists", Status(404));
                Is(0, (await c.Spotify.Albums()).Count, "albums");
                Is(0, (await c.Spotify.Playlists()).Count, "playlists");
            }),

            // ---- login ----
            ("loginWithAnotherAccountForgetsTheOldOne", async c =>
            {
                c.St["user"] = "Test Person";
                c.St["tvDevice"] = "tv-old";
                c.St["tvDeviceName"] = "Wohnzimmer TV";
                c.Net.On("GET", "/v1/me/albums", Ok("me_albums.json"));
                Is(2, await c.Spotify.Count(MusicKind.Album), "count");
                c.Net.On("GET", "/v1/me", Me("someone-else", "Other Person"));
                Is(T("spotify.callback.done"), await LogIn(c), "logged in");
                Is("someone-else", c.Setting("userId"), "user id");
                Is("Other Person", c.Setting("user"), "user");
                Yes(!c.St.ContainsKey("tvDevice") && !c.St.ContainsKey("tvDeviceName"), "the old account's devices");
                Yes(long.Parse(c.Setting("loginAt")) > 0, "login time");
                await c.Spotify.Count(MusicKind.Album);
                Is(2, c.Net.Of("GET", "/v1/me/albums").Count, "the old account's count is not reused");
            }),
            ("loginAgainWithTheSameAccountKeepsTheBoxDevice", async c =>
            {
                c.St["tvDevice"] = "tv-1";
                c.St["tvDeviceName"] = "Wohnzimmer TV";
                c.Net.On("GET", "/v1/me/albums", Ok("me_albums.json"));
                await c.Spotify.Count(MusicKind.Album);
                c.Net.On("GET", "/v1/me", Ok("me.json"));
                Is(T("spotify.callback.done"), await LogIn(c), "logged in");
                Is("tv-1", c.Setting("tvDevice"), "the TV's device kept");
                await c.Spotify.Count(MusicKind.Album);
                Is(1, c.Net.Of("GET", "/v1/me/albums").Count, "cached for the same account");
            }),
            ("loginWhoseAccountCannotBeToldForgetsTheOldOne", async c =>
            {
                c.St["tvDevice"] = "tv-1";
                c.Net.On("GET", "/v1/me", Status(500));
                Is(T("spotify.callback.done"), await LogIn(c), "logged in");
                Yes(!c.St.ContainsKey("tvDevice"), "device dropped");
                Yes(!c.St.ContainsKey("userId"), "user id dropped");
                Yes(long.Parse(c.Setting("loginAt")) > 0, "signed in all the same");
            }),

            // ---- Tizen: two processes (a login in the service reaches the UI's plugin through the shared files) ----
            ("aLoginInTheOtherProcessRenewsTheTokenAtOnce", async c =>
            {
                c.Net.On("GET", "/v1/me/player", NoContent);
                await c.Spotify.NowPlaying();
                Is(1, c.Net.Of("POST", "/api/token").Count, "the first token");
                c.St["loginAt"] = c.Now + 5;
                c.St["userId"] = "someone-else";
                c.Host.Secrets["spotify.refresh"] = "refresh-other";
                var other = FixtureJson("token.json");
                other["access_token"] = "access-other";
                c.Net.On("POST", "/api/token", Ok(other));
                await c.Spotify.NowPlaying();
                var renewals = c.Net.Of("POST", "/api/token");
                Is(2, renewals.Count, "renewed at once, not after the hour");
                Yes(renewals[1].Body.Contains("refresh_token=refresh-other"), "with the new login's refresh token");
                Is("Bearer access-other", c.Net.Of("GET", "/v1/me/player").Last().Headers["Authorization"], "the new account's token");
                await c.Spotify.NowPlaying();
                Is(2, c.Net.Of("POST", "/api/token").Count, "then kept");
            }),
            ("aLoginInTheOtherProcessForgetsTheOldLibrary", async c =>
            {
                c.Net.On("GET", "/v1/me/albums", Ok("me_albums.json"));
                await c.Spotify.Count(MusicKind.Album);
                await c.Spotify.Count(MusicKind.Album);
                Is(1, c.Net.Of("GET", "/v1/me/albums").Count, "cached");
                c.St["userId"] = "someone-else";
                c.St["loginAt"] = c.Now + 5;
                await c.Spotify.Count(MusicKind.Album);
                Is(2, c.Net.Of("GET", "/v1/me/albums").Count, "the old account's count is not reused");
            }),
            ("aRefusedRefreshTokenIsDeletedOnlyIfItIsStillStored", async c =>
            {
                // Each refused token is replaced by the other process meanwhile (a rotation, a new login): the newest stays.
                int n = 0;
                c.Net.Serve("POST", "/api/token", call =>
                {
                    c.Host.Secrets["spotify.refresh"] = "refresh-" + (++n + 1);
                    return Raw(400, "{\"error\":\"invalid_grant\"}");
                });
                c.St["loginAt"] = c.Now - 1000;
                await Throws<AuthExpired>(() => c.Spotify.Albums(), "refused", T("spotify.error.login_expired"));
                Is(3, c.Net.Of("POST", "/api/token").Count, "the stored token, then the two the other process stored");
                Is("refresh-4", c.Host.Secret("spotify.refresh"), "the token stored after the last refusal stays");
                Yes(c.St.ContainsKey("loginAt"), "the login is kept");
            }),

            // ---- login state, ids, JSON null ----
            ("aRefusedRefreshTokenSaysExpiredUntilTheNextLogin", async c =>
            {
                c.Net.On("POST", "/api/token", Raw(400, "{\"error\":\"invalid_grant\"}"));
                await Throws<AuthExpired>(() => c.Spotify.Albums(), "expired");
                Yes(!c.Spotify.Status().Ready, "not ready");
                Is(T("spotify.status.login_expired"), c.Spotify.Status().Text, "status");
                var token = FixtureJson("token.json");
                token["refresh_token"] = "refresh-new";
                c.Net.On("POST", "/api/token", Ok(token));
                c.Net.On("GET", "/v1/me", Ok("me.json"));
                Is(T("spotify.callback.done"), await LogIn(c), "logged in");
                Yes(c.Spotify.Status().Ready, "ready again");
            }),
            ("aLoginRefusedWithAFreshTokenNeedsANewOne", async c =>
            {
                c.Net.On("GET", "/v1/me/player", Status(401));
                await Throws<AuthExpired>(() => c.Spotify.NowPlaying(), "refused");
                Is(T("spotify.status.login_expired"), c.Spotify.Status().Text, "status");
                Is("refresh-test", c.Host.Secret("spotify.refresh"), "the refresh token stays (the phone page offers a new login)");
            }),
            ("aJsonNullRefreshTokenIsNotStored", async c =>
            {
                var token = FixtureJson("token.json");
                token["refresh_token"] = null;
                c.Net.On("POST", "/api/token", Ok(token));
                c.Net.On("GET", "/v1/me/player", NoContent);
                await c.Spotify.NowPlaying();
                Is("refresh-test", c.Host.Secret("spotify.refresh"), "kept");
            }),
            ("devicesWithoutAnIdAreLeftOut", async c =>
            {
                var devices = new List<object>
                {
                    new Dictionary<string, object> { ["id"] = "dev-box", ["name"] = "Box", ["type"] = "TV", ["is_active"] = true, ["volume_percent"] = 40 },
                    new Dictionary<string, object> { ["id"] = null, ["name"] = "Restricted", ["type"] = "Speaker", ["is_active"] = false, ["volume_percent"] = null },
                };
                c.Net.On("GET", "/v1/me/player/devices", Ok(new Dictionary<string, object> { ["devices"] = devices }));
                var list = await c.Spotify.Devices();
                Seq(new object[] { "dev-box" }, list.Select(d => d.Id), "ids");
                Is((int?)40, list[0].Volume, "volume");
            }),
            ("theRunningBoxAppIsFoundByTheBoxsNameAndRemembered", async c =>
            {
                // Android, owner 2026-11-25: the app ran under the device's name, Navi had no id for it and opened the app.
                // Here: this TV's app under the TV's name (the device API's "[TV] " prefix aside); the box is never taken for it.
                c.Spotify.TvName = () => Task.FromResult("[TV] Samsung Q60 Series (65)");
                c.Net.On("GET", "/v1/me/player/devices", Devices(("phone-1", "Phone", "Smartphone"), ("box-1", "TV-Box 1", "TV"), ("tv-new", "Samsung Q60 Series (65)", "TV")));
                c.Net.On("PUT", "/v1/me/player/play", NoContent);
                await c.Spotify.Play(Item("spotify:album:alb1", MusicKind.Album));
                Yes(c.Net.Of("PUT", "/v1/me/player/play").Single().Url.EndsWith("device_id=tv-new"), "played on the TV's app");
                Is("tv-new", c.Setting("tvDevice"), "id remembered");
                Is("Samsung Q60 Series (65)", c.Setting("tvDeviceName"), "name remembered");
                Is(0, c.Host.Launched.Count, "the app was not opened");
            }),
            ("aNewIdUnderTheRememberedNameIsTheBox", async c =>
            {
                c.St["tvDevice"] = "tv-old";
                c.St["tvDeviceName"] = "Wohnzimmer TV";
                c.Net.On("GET", "/v1/me/player/devices", Devices(("tv-other", "Samsung Q60R", "TV"), ("tv-2", "Wohnzimmer TV", "TV")));
                c.Net.On("PUT", "/v1/me/player/play", NoContent);
                await c.Spotify.Play(Item("spotify:album:alb1", MusicKind.Album));
                Yes(c.Net.Of("PUT", "/v1/me/player/play").Single().Url.EndsWith("device_id=tv-2"), "played on the new id");
                Is("tv-2", c.Setting("tvDevice"), "new id remembered");
            }),
            ("idsThatCouldChangeAPathAskNothing", async c =>
            {
                foreach (var uri in new[] { "spotify:album:../me", "spotify:playlist:a/b", "spotify:album:x?y=1" })
                    await Throws<ArgumentException>(() => c.Spotify.Tracks(Item(uri, MusicKind.Album)), "refused " + uri);
                await Throws<ArgumentException>(() => c.Spotify.Artist(Item("spotify:artist:a%2Fb", MusicKind.Artist)), "refused a bad artist");
                Is(0, c.Net.Api.Count, "no Web API call");
            }),

            // ---- Tizen: where a play without a device goes ----
            ("tvAppStartedUntilItRegisters", async c =>
            {
                c.Net.On("GET", "/v1/me/player/devices", Devices(("phone-1", "Phone", "Smartphone")), Devices(("phone-1", "Phone", "Smartphone"), ("tv-x", "Schlafzimmer", "TV")));
                c.Net.On("PUT", "/v1/me/player/play", NoContent);
                await c.Spotify.Play(Item("spotify:album:alb1", MusicKind.Album));
                Seq(new object[] { c.Spotify.TvApp }, c.Host.Launched, "the TV's app started");
                Is(1, c.Host.Returns, "Navi back in front");
                Yes(c.Net.Of("PUT", "/v1/me/player/play").Single().Url.EndsWith("device_id=tv-x"), "played on the new TV device");
                Is("tv-x", c.Setting("tvDevice"), "remembered");
            }),
            // Tizen is standalone (owner 2026-11-27): a TV box's app in the account is never this TV's and never the fallback.
            ("silentTvAppStaysInFront", async c =>
            {
                c.Net.On("GET", "/v1/me/player/devices", Devices(("phone-1", "Phone", "Smartphone"), ("box-1", "TV-Box 1", "TV")));
                await Throws<IOException>(() => c.Spotify.Play(Item("spotify:album:alb1", MusicKind.Album)), "silent", T("spotify.error.tv_app_silent"));
                Is(1, c.Host.Launched.Count, "started");
                Is(0, c.Host.Returns, "its sign-in stays in front");
                Is(0, c.Net.Of("PUT", "/v1/me/player/play").Count, "nothing plays behind the owner's back");
                await Throws<IOException>(() => c.Spotify.Play(Item("spotify:album:alb1", MusicKind.Album)), "silent again");
                Is(2, c.Host.Launched.Count, "the TV's app is tried every time");
            }),
            ("aGivenDeviceIsNotRouted", async c =>
            {
                c.Net.On("PUT", "/v1/me/player/play", NoContent);
                await c.Spotify.Play(Item("spotify:album:alb1", MusicKind.Album), "speaker-1");
                Is(0, c.Net.Of("GET", "/v1/me/player/devices").Count, "no device list");
                Is(0, c.Host.Launched.Count, "no app started");
            }),

            // ---- Tizen: the phone page ----
            ("phonePageShowsTheLoginExpiryAndTheTvsApp", async c =>
            {
                c.St["loginAt"] = c.Now;
                c.St["tvDeviceName"] = "Samsung Q60 Series (65)";
                var steps = c.Spotify.PhoneSteps();
                var until = c.Spotify.LoginExpires().Value;
                Yes(steps.Any(s => s is PhoneStep.Text t && t.Value == T("spotify.phone.valid_until", I18n.Date(until))), "valid until");
                Yes(steps.Any(s => s is PhoneStep.Done d && d.Value == T("spotify.phone.tv_device", "Samsung Q60 Series (65)")), "plays on this TV");
                var open = steps.OfType<PhoneStep.Action>().Single();
                Is("openTvApp", open.Key, "button");
                Is(null, await c.Spotify.PhoneInput(open.Key, ""), "pressed");
                Seq(new object[] { c.Spotify.TvApp }, c.Host.Launched, "the TV's app opened");
            }),
            ("theRedirectIsProtected", c =>
            {
                // A paired API client must not repoint the login's code (Tizen's redirectUri override; Android has none).
                Yes(c.Spotify.ProtectedKeys.Contains("redirectUri"), "redirectUri protected");
                Yes(!c.Spotify.ProtectedKeys.Contains("clientId"), "the client id is no address (the phone page sets it)");
                return Task.CompletedTask;
            }),
            ("pastedAddressFinishesTheLogin", async c =>
            {
                c.Host.Secrets.Clear();
                c.Host.BaseUrl = Lan;
                var token = FixtureJson("token.json");
                token["refresh_token"] = "refresh-new";
                c.Net.On("POST", "/api/token", Ok(token));
                c.Net.On("GET", "/v1/me", Ok("me.json"));
                Is(T("spotify.error.wrong_address", Loopback), await c.Spotify.PhoneInput("callback", "https://example.com/"), "wrong address");
                var state = State(c);
                // As copied on a phone: no scheme, wrapped in two, with spaces around.
                Is(null, await c.Spotify.PhoneInput("callback", "  127.0.0.1:8770/callback/spotify?code=code-\n test&state=" + state + " \n"), "signed in");
                Is("refresh-new", c.Host.Secret("spotify.refresh"), "refresh token stored");
                Yes(c.Spotify.Status().Ready, "ready");
                var grant = c.Net.Of("POST", "/api/token").Single();
                Yes(grant.Body.Contains("grant_type=authorization_code") && grant.Body.Contains("code=code-test"), "the code exchanged");
                Is(Loopback, FormValue(grant.Body, "redirect_uri"), "the same redirect URI as the login's");
                Is(T("spotify.callback.expired"), await c.Spotify.PhoneInput("callback", Loopback + "?code=code-test&state=" + state), "the same address twice: one attempt per state");
            }),

            // ---- Tizen: the redirect (owner 2026-11-27: Spotify takes no LAN address, only https or a loopback IP) ----
            ("theRedirectIsTheLoopbackWithoutAPublicAddress", c =>
            {
                c.Host.BaseUrl = Lan;
                Is(Loopback, c.Spotify.RedirectUri, "a TV in the home: the same URI for every TV");
                Is("http://127.0.0.1:8770/callback/spotify", SpotifyPlugin.RedirectFor("https://192.168.1.30:8770/"), "another TV, a trailing slash");
                Is("http://127.0.0.1:9000/callback/spotify", SpotifyPlugin.RedirectFor("https://[fd00::10]:9000"), "an IPv6 literal, its port");
                Is("http://127.0.0.1:8770/callback/spotify", SpotifyPlugin.RedirectFor("https://tv:8770"), "no LAN address found (\"tv\")");
                Is("http://127.0.0.1:8770/callback/spotify", SpotifyPlugin.RedirectFor("http://navi.example"), "plain http under a name");
                Is("http://127.0.0.1:8770/callback/spotify", SpotifyPlugin.RedirectFor("https://localhost:8770"), "localhost (Spotify refuses it)");
                Is("http://127.0.0.1:8770/callback/spotify", SpotifyPlugin.RedirectFor(""), "no address at all");
                Is("https://navi.example.com/callback/spotify", SpotifyPlugin.RedirectFor("https://navi.example.com"), "a reverse proxy (api.url): the phone comes back");
                Is("https://navi.example/tv/callback/spotify", SpotifyPlugin.RedirectFor("https://navi.example/tv/"), "a proxy's path stays");
                c.St["redirectUri"] = "https://elsewhere.example/callback/spotify";
                Is("https://elsewhere.example/callback/spotify", c.Spotify.RedirectUri, "the config's redirectUri wins");
                return Task.CompletedTask;
            }),
            ("thePhonePageLeadsStepByStep", c =>
            {
                c.Host.BaseUrl = Lan;
                c.Host.Secrets.Clear();
                c.St.Remove("clientId");
                var steps = c.Spotify.PhoneSteps();
                var dash = steps.OfType<PhoneStep.Link>().Single();
                Is("https://developer.spotify.com/dashboard", dash.Url, "① the developer portal");
                Is(T("spotify.step", 1, T("spotify.phone.open_dashboard")), dash.Label, "① numbered");
                Is(Loopback, steps.OfType<PhoneStep.Copy>().Single().Value, "the redirect URI to copy");
                Yes(steps.OfType<PhoneStep.Text>().Any(t => t.Value == T("spotify.phone.create_app_save")), "Web API, terms, save, Client ID");
                var id = steps.OfType<PhoneStep.Input>().Single();
                Is("clientId", id.Key, "② the client id");
                Is(T("spotify.step", 2, T("spotify.phone.client_id")), id.Label, "② numbered");
                Yes(steps.ToList().IndexOf(dash) < steps.ToList().IndexOf(id), "the portal before the field");
                c.St["clientId"] = "test-client";
                steps = c.Spotify.PhoneSteps();
                var login = steps.OfType<PhoneStep.Link>().Single();
                Is(T("spotify.step", 3, T("spotify.phone.login")), login.Label, "③ the login");
                Yes(login.Url.StartsWith("https://accounts.spotify.com/authorize?") && login.Url.Contains("redirect_uri=" + OAuth.Enc(Loopback)), "③ to the loopback redirect");
                Yes(steps.OfType<PhoneStep.Text>().Any(t => t.Value == T("spotify.step", 4, T("spotify.phone.paste_steps"))), "④ what the browser shows");
                var paste = steps.OfType<PhoneStep.Input>().First();
                Is("callback", paste.Key, "④ the address field first");
                Is(T("spotify.phone.connect"), paste.Button, "④ „Verbinden“");
                Is("clientId", steps.OfType<PhoneStep.Input>().Last().Key, "the client id stays changeable");
                c.Host.BaseUrl = "https://navi.example";
                Yes(!c.Spotify.PhoneSteps().OfType<PhoneStep.Input>().Any(i => i.Key == "callback"), "behind a public address the phone comes back by itself: no ④");
                return Task.CompletedTask;
            }),
            ("pastedAddressesInPlainWords", async c =>
            {
                c.Host.Secrets.Clear();
                c.Host.BaseUrl = Lan;
                string Why(string pasted) { SpotifyPlugin.ParseReturn(pasted, Loopback, out var p); return p; }
                Is(T("spotify.error.wrong_address", Loopback), Why("hello"), "garbage");
                Is(T("spotify.error.wrong_address", Loopback), Why(""), "nothing");
                Is(T("spotify.error.wrong_address", Loopback), Why(Loopback + "?code=abc"), "a code without its state");
                Is(T("spotify.error.no_code"), Why(Loopback + "?state=abc"), "a state without its code");
                Is(T("spotify.error.no_code"), Why(Loopback + "?code=&state=abc"), "an empty code");
                // Spotify's error page for a wrong redirect URI or client id stays on its authorize address.
                Is(T("spotify.error.spotify_page"), Why("https://accounts.spotify.com/authorize?response_type=code&client_id=x&redirect_uri=" +
                    OAuth.Enc("https://192.168.1.30:8770/callback/spotify") + "&code_challenge_method=S256&code_challenge=y&state=s1&scope=z"), "Spotify's error page");
                Is(T("spotify.error.spotify_page"), Why("accounts.spotify.com/de/login?continue=https%3A%2F%2Faccounts.spotify.com%2Fauthorize%3Fstate%3Ds1"), "Spotify's login page");
                var q = SpotifyPlugin.ParseReturn("„" + Loopback + "?code=a%2Bb&state=s1#_=_“", Loopback, out var none);
                Is(null, none, "quotes around it, a fragment after it");
                Is("a+b", q["code"], "the code decoded");
                Is("s1", q["state"], "the state");
                q = SpotifyPlugin.ParseReturn("code=c1&state=s1", Loopback, out none);
                Is("c1", q?["code"], "only the query");
                // Through the plugin: Spotify's answers in the person's words.
                var state = State(c);
                Is(T("spotify.callback.cancelled"), await c.Spotify.PhoneInput("callback", Loopback + "?error=access_denied&state=" + state), "„Abbrechen“ at Spotify");
                Is(T("spotify.callback.expired"), await c.Spotify.PhoneInput("callback", Loopback + "?code=c1&state=" + state), "that attempt is over");
                Is(T("spotify.callback.denied", "server_error"), await c.Spotify.PhoneInput("callback", Loopback + "?error=server_error&state=" + State(c)), "another error");
                Is(T("spotify.callback.expired"), await c.Spotify.PhoneInput("callback", Loopback + "?code=c1&state=from-yesterday"), "a state Navi did not hand out");
                c.Net.On("POST", "/api/token", Raw(400, "{\"error\":\"invalid_grant\"}"));
                Is(T("spotify.callback.code_used"), await c.Spotify.PhoneInput("callback", Loopback + "?code=old&state=" + State(c)), "a code Spotify no longer takes");
                c.Net.On("POST", "/api/token", Status(500));
                Is(T("spotify.callback.failed", 500), await c.Spotify.PhoneInput("callback", Loopback + "?code=c2&state=" + State(c)), "Spotify fails");
                Yes(!c.Spotify.Status().Ready, "nothing stored");
                Is("", c.Host.Secret("spotify.refresh"), "no token");
            }),
            ("theTvFollowsThePhone", async c =>
            {
                c.Host.BaseUrl = Lan;
                c.Host.Secrets.Clear();
                c.St.Remove("clientId");
                var ui = new FlowUi();
                var run = c.Spotify.Setup()(ui);
                await Until(() => ui.Count >= 1);
                var first = ui.Shows[0];
                Is(T("spotify.setup.title"), first.status, "the title");
                Is(string.Join(" · ", T("spotify.step", 1, T("spotify.setup.step.app")), T("spotify.step", 2, T("spotify.setup.step.client_id")),
                    T("spotify.step", 3, T("spotify.phone.login")), T("spotify.step", 4, T("spotify.setup.step.paste"))), first.hint, "the four steps in short");
                Yes(ui.Links.Count == 1 && ui.Links[0] == c.Host.PhoneSetupUrl("spotify"), "the QR code to Spotify's part of the phone page");
                c.St["clientId"] = "test-client";
                await Until(() => ui.Count >= 2);
                Is(T("spotify.setup.title_login"), ui.Shows[1].status, "client id saved: sign in now");
                Yes(ui.Shows[1].hint.StartsWith(T("spotify.setup.step.done") + " · "), "① ② done: " + ui.Shows[1].hint);
                Is(2, ui.Links.Count, "the QR code stays");
                c.St["user"] = "Test Person";
                c.Host.Secrets["spotify.refresh"] = "refresh-new";
                await Until(() => ui.Count >= 3);
                await run;
                Is((T("spotify.setup.done"), "✓", T("spotify.phone.signed_in_as", "Test Person")), ui.Shows[2], "signed in: done with the account");
            }),
        };
        foreach (var (name, run) in cases)
        {
            current = name;
            Ctx ctx;
            try { ctx = new Ctx(); }
            catch (Exception e) { Fail("spotify " + name + ": setup " + e.Message); continue; }
            try { await run(ctx); }
            catch (Exception e) { Fail("spotify " + name + ": " + e.GetType().Name + " " + e.Message); }
        }
    }

    /// <summary>A login on the phone: the link's state comes back with Spotify's code.</summary>
    static Task<string> LogIn(Ctx c) => c.Spotify.OnCallback(new Dictionary<string, string> { ["state"] = State(c), ["code"] = "code-test" });

    /// <summary>The state of the phone page's login link (a fresh one per page).</summary>
    static string State(Ctx c)
    {
        var link = c.Spotify.PhoneSteps().OfType<PhoneStep.Link>().Last(l => l.Url.Contains("state="));
        return link.Url.Substring(link.Url.IndexOf("state=") + 6).Split('&')[0];
    }

    /// <summary>A TV in the home (the API's own address) and the redirect it gets.</summary>
    const string Lan = "https://192.168.1.31:8770", Loopback = "http://127.0.0.1:8770/callback/spotify";

    static string FormValue(string form, string key) =>
        form.Split('&').Select(kv => kv.Split(new[] { '=' }, 2)).Where(kv => kv[0] == key).Select(kv => Uri.UnescapeDataString(kv[1].Replace('+', ' '))).FirstOrDefault();

    static async Task Until(Func<bool> done, int ms = 5000)
    {
        for (int waited = 0; !done() && waited < ms; waited += 20) await Task.Delay(20);
    }

    /// <summary>The TV's side of a setup flow: what it shows and links, until a check cancels it.</summary>
    sealed class FlowUi : ISetupUi
    {
        public readonly List<(string status, string code, string hint)> Shows = new List<(string, string, string)>();
        public readonly List<string> Links = new List<string>();
        public int Count { get { lock (Shows) return Shows.Count; } }
        public void Show(string status, string code = null, string hint = "") { lock (Shows) Shows.Add((status, code, hint)); }
        public void Link(string url, string caption = "") { lock (Links) Links.Add(url); }
        public Task<string> Ask(string prompt, bool numeric) => Task.FromResult<string>(null);
        public Task<int> Choose(string prompt, IReadOnlyList<string> options) => Task.FromResult(-1);
        public bool Cancelled => false;
    }

    static Reply Me(string id, string name)
    {
        var me = FixtureJson("me.json");
        me["id"] = id;
        me["display_name"] = name;
        return Ok(me);
    }
}
