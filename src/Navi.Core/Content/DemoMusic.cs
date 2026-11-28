using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Data;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// Made-up music for the preview (config <c>ui.demo</c> while no music service is ready): the albums and artists of the
    /// design's catalog (<c>Navi/Design/design-system/catalog.json</c>) with its art, its playlists and radio stations (25,
    /// 26), "Good Company" with the tracks of 13 and "Ruhige Momente" with those of 52, plus made-up titles so the lists
    /// scroll. Playback is simulated on local state (play, pause, next, seek, a queue), so the player can be tried; nothing
    /// plays. The port of Android's content/DemoMusic.kt.
    /// </summary>
    public sealed class DemoMusic : MusicServiceBase
    {
        public static readonly DemoMusic Instance = new DemoMusic();

        DemoMusic() { }

        public override string Id => "demo-music";
        public override string Name => T("demo.music.name");
        public override string Description => T("demo.music.name");

        public override PluginStatus Status() => new PluginStatus(true, T("common.ready"));

        static readonly IReadOnlyCollection<MusicFeature> All = new[] { MusicFeature.Albums, MusicFeature.Artists, MusicFeature.Playlists,
            MusicFeature.Stations, MusicFeature.Queue, MusicFeature.Seek, MusicFeature.Shuffle };

        public override IReadOnlyCollection<MusicFeature> Features => All;

        public override Task<int> Count(MusicKind kind)
        {
            switch (kind)
            {
                case MusicKind.Album: return Task.FromResult(albums.Value.Count);
                case MusicKind.Artist: return Task.FromResult(artists.Value.Count);
                case MusicKind.Playlist: return Task.FromResult(playlists.Value.Count);
                default: return Task.FromResult(-1);
            }
        }

        static string Img(string art) => Images.Art + art;
        static readonly string[] Art = { "lake", "landscape", "aurora", "lake", "landscape" };

        // catalog.json: album-* (title, artist, art) in the design's order, then made-up ones.
        static readonly (string title, string artist, string art)[] AlbumList = new[]
        {
            ("Good Company", "Balmorhea", "lake"), ("Waldlicht", "Lena Merten", "landscape"), ("Awake", "Tycho", "lake"),
            ("Dive", "Ólafur Arnalds", "aurora"), ("Home", "Dustin O’Halloran", "landscape"), ("Reflections", "Hania Rani", "lake"),
            ("Horizons", "Max Richter", "landscape"), ("Dust", "Nils Frahm", "aurora"), ("Sturmküste", "Kiasmos", "lake"),
            ("Tides", "Helios", "landscape"),
        }.Concat(new[] { "Morgenstille", "Lichtungen", "Flussabwärts", "Nachtfahrt", "Sommerregen", "Bergnebel" }.Select((n, i) =>
            (n, new[] { "Laura Masotto", "Peter Broderick", "Balmorhea", "Tycho" }[i % 4], Art[i % Art.Length]))).ToArray();

        static readonly (string name, string art)[] ArtistList =
        {
            ("Balmorhea", "lake"), ("Tycho", "landscape"), ("Nils Frahm", "aurora"), ("Ólafur Arnalds", "lake"), ("Hania Rani", "landscape"),
            ("Max Richter", "lake"), ("Helios", "landscape"), ("Kiasmos", "aurora"), ("Peter Broderick", "lake"), ("Laura Masotto", "landscape"),
        };

        static readonly string[] PlaylistNames = { "Ruhige Momente", "Fokus", "Abendlicht", "Unterwegs", "Klassik", "Neuentdeckungen" };
        static readonly string[] StationNames = { "Ambient Radio", "Piano", "Klassik", "Elektronisch", "Jazz", "Entdecken" };
        static readonly string[] TrackNames = { "Anfang", "Wege", "Good Company", "Abend", "Heimwärts", "Lichtung", "Stille", "Flug", "Ufer",
            "Atem", "Weite", "Nachklang" };

        static readonly Lazy<List<MusicItem>> albums = new Lazy<List<MusicItem>>(() => AlbumList.Select((a, i) =>
            new MusicItem("a" + i, a.title, a.artist, Img(a.art), "demo:album:" + i, kind: MusicKind.Album, detail: T("demo.music.genre"),
                artistUri: "demo:artist:" + Array.FindIndex(ArtistList, r => r.name == a.artist), largeImageUrl: Img(a.art))).ToList());

        static readonly Lazy<List<MusicItem>> artists = new Lazy<List<MusicItem>>(() => ArtistList.Select((r, i) =>
            new MusicItem("r" + i, r.name, "", Img(r.art), "demo:artist:" + i, kind: MusicKind.Artist, detail: T("demo.music.artist_detail"),
                largeImageUrl: Img(r.art))).ToList());

        static readonly Lazy<List<MusicItem>> playlists = new Lazy<List<MusicItem>>(() => PlaylistNames.Select((n, i) =>
            new MusicItem("p" + i, n, T("demo.music.playlist_by"), Img(Art[(i + 1) % Art.Length]), "demo:playlist:" + i, kind: MusicKind.Playlist,
                detail: T("demo.music.playlist_detail"), largeImageUrl: Img(Art[(i + 1) % Art.Length]))).ToList());

        static readonly Lazy<List<MusicItem>> stations = new Lazy<List<MusicItem>>(() => StationNames.Select((n, i) =>
            new MusicItem("s" + i, n, T("demo.music.station_detail"), Img(Art[(i + 2) % Art.Length]), "demo:station:" + i, kind: MusicKind.Station,
                largeImageUrl: Img(Art[(i + 2) % Art.Length]))).ToList());

        /// <summary>The tracks of an album or a playlist (design 13 and 52; the others five made-up titles each).</summary>
        static List<MusicItem> TracksOf(MusicItem c)
        {
            var all = albums.Value;
            IEnumerable<(string name, MusicItem from)> names;
            if (c.Uri == "demo:album:0") names = TrackNames.Take(5).Select(t => (t, (MusicItem)null));
            else if (c.Uri == "demo:playlist:0") names = all.Take(5).Select(a => (a.Title, a));
            else if (c.Kind == MusicKind.Playlist)
                names = Enumerable.Range(0, 8 + Number(c) * 3).Select(k => (TrackNames[(k + 5) % TrackNames.Length], all[(k * 3 + 1) % all.Count]));
            else names = Enumerable.Range(0, 5).Select(k => (TrackNames[(k + Number(c)) % TrackNames.Length], (MusicItem)null));
            return names.Select((t, k) =>
            {
                var src = t.from ?? c;
                return new MusicItem(c.Id + "t" + k, t.name, t.from != null ? t.from.Subtitle : c.Subtitle, src.ImageUrl, c.Uri + ":track:" + k,
                    contextUri: c.Uri, durationMs: 180_000L + (k * 37 + c.Title.Length * 11) % 170 * 1000L, detail: src.Title,
                    artistUri: src.ArtistUri, largeImageUrl: src.LargeImageUrl);
            }).ToList();
        }

        /// <summary>The number in a made-up item's id ("p3" → 3).</summary>
        static int Number(MusicItem c) => int.Parse(c.Id.Substring(1), CultureInfo.InvariantCulture);

        static MusicItem Container(string uri) => albums.Value.Concat(playlists.Value).FirstOrDefault(i => i.Uri == uri);

        static Task<IReadOnlyList<MusicItem>> Done(IEnumerable<MusicItem> items) => Task.FromResult<IReadOnlyList<MusicItem>>(items.ToList());

        public override Task<IReadOnlyList<MusicItem>> Albums(int start = 0, int limit = 50) => Done(albums.Value.Skip(start).Take(limit));
        public override Task<IReadOnlyList<MusicItem>> Artists(int start = 0, int limit = 50) => Done(artists.Value.Skip(start).Take(limit));
        public override Task<IReadOnlyList<MusicItem>> Playlists(int start = 0, int limit = 50) => Done(playlists.Value.Skip(start).Take(limit));
        public override Task<IReadOnlyList<MusicItem>> Stations() => Done(stations.Value);
        public override Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container) => Done(TracksOf(container));

        public override Task<ArtistPage> Artist(MusicItem artist) => Task.FromResult(PageOf(artist));

        static ArtistPage PageOf(MusicItem artist)
        {
            var uri = artist.Kind == MusicKind.Artist ? artist.Uri : artist.ArtistUri;
            var a = artists.Value.FirstOrDefault(i => i.Uri == uri);
            if (a == null) return null;
            var own = albums.Value.Where(i => i.Subtitle == a.Title).ToList();
            return new ArtistPage(a, own.SelectMany(TracksOf).Take(10).ToList(), own, artists.Value.Where(i => !ReferenceEquals(i, a)).Take(5).ToList());
        }

        public override Task<IReadOnlyList<MusicShelf>> Shelves() =>
            Task.FromResult<IReadOnlyList<MusicShelf>>(new[] { new MusicShelf(T("demo.music.name"), albums.Value.Take(5).ToList()) });

        public override Task<IReadOnlyList<MusicItem>> Search(string query) =>
            Done(albums.Value.Concat(artists.Value).Concat(playlists.Value).Where(i => i.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0));

        public override Task<IReadOnlyList<MusicItem>> RecentlyPlayed(int limit = 1) => Done(albums.Value.Take(limit));

        // ---- simulated playback ---------------------------------------------------------------------------------------

        readonly object sync = new object();
        /// <summary>Monotonic time for the position (Android's SystemClock.uptimeMillis).</summary>
        readonly Stopwatch uptime = Stopwatch.StartNew();
        readonly Random random = new Random();
        List<MusicItem> queue = new List<MusicItem>();
        int index;
        MusicItem live;
        bool playing = true;
        long posMs = 134_000L;
        long since;
        bool shuffled;

        /// <summary>Shuffle on: the next Play of a container plays its tracks in a random order.</summary>
        public override Task Shuffle(bool on)
        {
            lock (sync) shuffled = on;
            return Task.CompletedTask;
        }

        MusicItem Current() => live ?? (index >= 0 && index < queue.Count ? queue[index] : null);

        /// <summary>Moves the position on with the clock; at a track's end the next one starts.</summary>
        void Advance()
        {
            var now = uptime.ElapsedMilliseconds;
            if (playing) posMs += now - since;
            since = now;
            var c = Current();
            if (c == null) return;
            while (live == null && c.DurationMs > 0 && posMs >= Current().DurationMs)
            {
                posMs -= Current().DurationMs;
                if (index + 1 < queue.Count) index++;
                else { index = 0; playing = false; posMs = 0; break; }
            }
        }

        public override Task<NowPlaying> NowPlaying()
        {
            lock (sync)
            {
                if (queue.Count == 0 && live == null) { queue = TracksOf(albums.Value[0]); index = 2; } // design 08: "Good Company", 2:14 of 5:28
                Advance();
                var c = Current();
                if (c == null) return Task.FromResult<NowPlaying>(null);
                var isLive = live != null;
                return Task.FromResult(new NowPlaying(c.Title, c.Subtitle, c.ImageUrl, playing, isLive ? 0 : posMs, isLive ? 0 : c.DurationMs,
                    T("demo.music.room"), "demo-room", 40, album: isLive ? null : c.Detail, trackUri: c.Uri, contextUri: c.ContextUri,
                    largeImageUrl: c.LargeImageUrl, shuffle: shuffled));
            }
        }

        public override Task Play(MusicItem item, string deviceId = null)
        {
            lock (sync)
            {
                Advance();
                live = null;
                switch (item.Kind)
                {
                    case MusicKind.Station:
                        live = item;
                        queue = new List<MusicItem>();
                        break;
                    case MusicKind.Track:
                        var c = Container(item.ContextUri);
                        var list = c != null ? TracksOf(c) : new List<MusicItem> { item };
                        queue = list;
                        index = Math.Max(0, list.FindIndex(t => t.Uri == item.Uri));
                        break;
                    case MusicKind.Artist:
                        queue = PageOf(item)?.TopTracks.ToList() ?? new List<MusicItem>();
                        index = 0;
                        break;
                    default:
                        var tracks = TracksOf(item);
                        queue = shuffled ? tracks.OrderBy(_ => random.Next()).ToList() : tracks;
                        index = 0;
                        break;
                }
                posMs = 0;
                playing = true;
            }
            return Task.CompletedTask;
        }

        public override Task Control(MusicControl action)
        {
            lock (sync)
            {
                Advance();
                switch (action)
                {
                    case MusicControl.Toggle: playing = !playing; break;
                    case MusicControl.Play: playing = true; break;
                    case MusicControl.Pause: playing = false; break;
                    case MusicControl.Next:
                        if (index + 1 < queue.Count) { index++; posMs = 0; }
                        break;
                    case MusicControl.Previous:
                        if (posMs > 3000 || index == 0) posMs = 0;
                        else { index--; posMs = 0; }
                        break;
                }
            }
            return Task.CompletedTask;
        }

        public override Task Seek(long positionMs)
        {
            lock (sync)
            {
                Advance();
                var d = Current()?.DurationMs ?? 0;
                posMs = Math.Max(0, Math.Min(positionMs, d > 0 ? d : positionMs));
            }
            return Task.CompletedTask;
        }

        public override Task<IReadOnlyList<MusicItem>> Queue()
        {
            lock (sync) return Done(live != null ? new List<MusicItem>() : queue.Skip(index + 1));
        }

        public override Task SetVolume(int percent) => Task.CompletedTask;

        public override Task<IReadOnlyList<MusicDevice>> Devices() =>
            Task.FromResult<IReadOnlyList<MusicDevice>>(new[] { new MusicDevice("demo-room", T("demo.music.room"), "speaker", true, 40) });

        public override Task Transfer(string deviceId) => Task.CompletedTask;
    }
}
