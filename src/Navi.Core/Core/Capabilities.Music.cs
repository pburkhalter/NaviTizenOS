using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core
{
    // ---- music --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A music service (Spotify today; others later): shelves to browse on the Music page and playback on an output
    /// device (the service's own app on the TV or the box, speakers …).
    /// </summary>
    public interface IMusicService : IPlugin
    {
        /// <summary>
        /// The account the service is signed in with (any stable id; "" = none or unknown). Navi's cached lists belong to
        /// it: another account drops them. Cheap, no network.
        /// </summary>
        string AccountId { get; }

        /// <summary>The Music page opened: get the playback device ready without showing anything.</summary>
        Task WarmUp();

        /// <summary>
        /// Tizen: the name this TV's own app of the service goes by („Spotify“), by which Navi finds the installed app and
        /// hands its id to <see cref="TvApp"/>; null = the service has no app on the TV.
        /// </summary>
        string TvAppName { get; }

        /// <summary>
        /// Tizen: the id of this TV's app of the service (<see cref="TvAppName"/>), which the plugin starts for a play on the
        /// TV; kept in the plugin's config, so a set saves (a worker, never the UI thread).
        /// </summary>
        string TvApp { get; set; }

        /// <summary>Rows for the Music page: recently played, own playlists, top tracks …</summary>
        Task<IReadOnlyList<MusicShelf>> Shelves();

        /// <summary>What is playing now (on any device of the account), or null.</summary>
        Task<NowPlaying> NowPlaying();

        /// <summary>Plays [item] on [deviceId], or on the preferred device when null.</summary>
        Task Play(MusicItem item, string deviceId = null);

        Task Control(MusicControl action);

        Task SetVolume(int percent);

        Task<IReadOnlyList<MusicDevice>> Devices();

        /// <summary>Moves playback to [deviceId].</summary>
        Task Transfer(string deviceId);

        Task<IReadOnlyList<MusicItem>> Search(string query);

        /// <summary>Recently played tracks, newest first (Start's live card when nothing plays).</summary>
        Task<IReadOnlyList<MusicItem>> RecentlyPlayed(int limit = 1);

        // ---- library (docs/design.md → data; defaults = "not offered", the Music page hides what Features lacks) ----

        /// <summary>Cheap.</summary>
        IReadOnlyCollection<MusicFeature> Features { get; }

        /// <summary>Saved albums, newest first; <see cref="MusicItem.Kind"/> Album.</summary>
        Task<IReadOnlyList<MusicItem>> Albums(int start = 0, int limit = 50);

        /// <summary>Followed artists; kind Artist.</summary>
        Task<IReadOnlyList<MusicItem>> Artists(int start = 0, int limit = 50);

        /// <summary>Own and followed playlists; kind Playlist.</summary>
        Task<IReadOnlyList<MusicItem>> Playlists(int start = 0, int limit = 50);

        /// <summary>Live stations ("Radio"); kind Station.</summary>
        Task<IReadOnlyList<MusicItem>> Stations();

        /// <summary>The tracks of an album or playlist, in order (each with <see cref="MusicItem.ContextUri"/> = the container's uri).</summary>
        Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container);

        /// <summary>One page of <see cref="Tracks(MusicItem)"/> for long playlists; the default slices the full list.</summary>
        Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container, int start, int limit);

        /// <summary>When the login runs out (epoch ms), if it does (Spotify: 6 months); Navi reminds ahead of time. Cheap.</summary>
        long? LoginExpires();

        /// <summary>An artist's page: top tracks, albums, related artists; null when unknown.</summary>
        Task<ArtistPage> Artist(MusicItem artist);

        /// <summary>What plays after the current track.</summary>
        Task<IReadOnlyList<MusicItem>> Queue();

        Task Seek(long positionMs);

        /// <summary>Shuffle on or off (<see cref="MusicFeature.Shuffle"/>); <see cref="Core.NowPlaying.Shuffle"/> tells the state.</summary>
        Task Shuffle(bool on);

        /// <summary>How many items of [kind] (Album, Artist, Playlist) the library has, for "42 Alben" and grid sizes; -1 = unknown.</summary>
        Task<int> Count(MusicKind kind);

        // ---- Für dich (owner 2026-11-29, Musik variant A; Android f542272) ----

        /// <summary>
        /// What was listened to lately as its containers, newest first, each once: albums, playlists, artists
        /// (<see cref="MusicItem.Kind"/>; Musik's „Zuletzt gehört“).
        /// </summary>
        Task<IReadOnlyList<MusicItem>> RecentContexts(int limit = 20);

        /// <summary>The person's most listened artists (Musik's „Deine Top-Künstler“).</summary>
        Task<IReadOnlyList<MusicItem>> TopArtists(int limit = 20);

        /// <summary>What played last, to continue when nothing plays (Musik's hero); null = nothing known.</summary>
        Task<LastPlayed> LastPlayed();

        /// <summary>
        /// Continues [last] where it stopped (its context from its track and position), on [deviceId] like <see cref="Play"/>.
        /// The default plays its track (<see cref="MusicServiceBase.DefaultResume"/>).
        /// </summary>
        Task Resume(LastPlayed last, string deviceId = null);

        /// <summary>
        /// A link another player understands for [uri] (a speaker's own app: Spotify's open.spotify.com/…), null when there
        /// is none. Cheap, no network.
        /// </summary>
        string ShareLink(string uri);
    }

    /// <summary>
    /// What played last (<see cref="IMusicService.LastPlayed"/>): its [Context] (album, playlist, artist), the [Track],
    /// when ([PlayedAt], ms since 1970), and where it stopped ([PositionMs], 0 = unknown).
    /// </summary>
    public sealed class LastPlayed
    {
        public MusicItem Context { get; }
        public MusicItem Track { get; }
        public long PlayedAt { get; }
        public long PositionMs { get; }

        public LastPlayed(MusicItem context, MusicItem track, long playedAt, long positionMs = 0L)
        { Context = context; Track = track; PlayedAt = playedAt; PositionMs = positionMs; }
    }

    /// <summary>[Uri] what to play; [ContextUri] the playlist/album it came from (playback continues there).</summary>
    public sealed class MusicItem
    {
        public string Id { get; }
        public string Title { get; }
        public string Subtitle { get; }
        /// <summary>Null = none.</summary>
        public string ImageUrl { get; }
        public string Uri { get; }
        public string ContextUri { get; }
        public MusicKind Kind { get; }
        /// <summary>A track's length, 0 = unknown.</summary>
        public long DurationMs { get; }
        /// <summary>One extra line (album of a track, "12 Titel", genre); null = none.</summary>
        public string Detail { get; }
        /// <summary>The (first) artist of a track or album, to open the artist page directly; null = unknown.</summary>
        public string ArtistUri { get; }
        /// <summary>A large image (≈ 640 px) for headers and the player; null = only <see cref="ImageUrl"/>.</summary>
        public string LargeImageUrl { get; }
        /// <summary>An album/playlist whose tracks the service will not list (someone else's playlist): it plays as a whole.</summary>
        public bool TracksHidden { get; }

        public MusicItem(string id, string title, string subtitle, string imageUrl, string uri, string contextUri = null,
            MusicKind kind = MusicKind.Track, long durationMs = 0, string detail = null, string artistUri = null, string largeImageUrl = null,
            bool tracksHidden = false)
        {
            Id = id ?? ""; Title = title ?? ""; Subtitle = subtitle ?? ""; ImageUrl = imageUrl; Uri = uri ?? ""; ContextUri = contextUri;
            Kind = kind; DurationMs = durationMs; Detail = detail; ArtistUri = artistUri; LargeImageUrl = largeImageUrl; TracksHidden = tracksHidden;
        }
    }

    public sealed class MusicShelf
    {
        public string Title { get; }
        public IReadOnlyList<MusicItem> Items { get; }
        public MusicShelf(string title, IReadOnlyList<MusicItem> items) { Title = title ?? ""; Items = items ?? new MusicItem[0]; }
    }

    public sealed class MusicDevice
    {
        public string Id { get; }
        public string Name { get; }
        public string Type { get; }
        public bool Active { get; }
        /// <summary>0–100, null = unknown.</summary>
        public int? Volume { get; }
        public MusicDevice(string id, string name, string type, bool active, int? volume) { Id = id ?? ""; Name = name ?? ""; Type = type ?? ""; Active = active; Volume = volume; }
    }

    public sealed class NowPlaying
    {
        public string Title { get; }
        public string Artist { get; }
        public string ImageUrl { get; }
        public bool Playing { get; }
        public long ProgressMs { get; }
        public long DurationMs { get; }
        /// <summary>The device's name and id; null = unknown.</summary>
        public string Device { get; }
        public string DeviceId { get; }
        public int? Volume { get; }
        /// <summary>The album of the track, when the service knows it.</summary>
        public string Album { get; }
        /// <summary>The track and the album/playlist it plays from.</summary>
        public string TrackUri { get; }
        public string ContextUri { get; }
        /// <summary>A large cover (≈ 640 px) for the full-screen player; null = only <see cref="ImageUrl"/>.</summary>
        public string LargeImageUrl { get; }
        /// <summary>Null = unknown.</summary>
        public bool? Shuffle { get; }

        public NowPlaying(string title, string artist, string imageUrl, bool playing, long progressMs, long durationMs, string device, string deviceId,
            int? volume, string album = null, string trackUri = null, string contextUri = null, string largeImageUrl = null, bool? shuffle = null)
        {
            Title = title ?? ""; Artist = artist ?? ""; ImageUrl = imageUrl; Playing = playing; ProgressMs = progressMs; DurationMs = durationMs;
            Device = device; DeviceId = deviceId; Volume = volume; Album = album; TrackUri = trackUri; ContextUri = contextUri;
            LargeImageUrl = largeImageUrl; Shuffle = shuffle;
        }
    }

    /// <summary>Android's defaults of <see cref="IMusicService"/>.</summary>
    public abstract class MusicServiceBase : PluginBase, IMusicService
    {
        static readonly IReadOnlyList<MusicItem> NoItems = new MusicItem[0];
        static readonly IReadOnlyCollection<MusicFeature> NoFeatures = new MusicFeature[0];

        public virtual string AccountId => "";
        public virtual Task WarmUp() => Task.CompletedTask;
        public virtual string TvAppName => null;
        public virtual string TvApp { get => ""; set { } }
        public abstract Task<IReadOnlyList<MusicShelf>> Shelves();
        public abstract Task<NowPlaying> NowPlaying();
        public abstract Task Play(MusicItem item, string deviceId = null);
        public abstract Task Control(MusicControl action);
        public abstract Task SetVolume(int percent);
        public abstract Task<IReadOnlyList<MusicDevice>> Devices();
        public abstract Task Transfer(string deviceId);
        public virtual Task<IReadOnlyList<MusicItem>> Search(string query) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> RecentlyPlayed(int limit = 1) => Task.FromResult(NoItems);
        public virtual IReadOnlyCollection<MusicFeature> Features => NoFeatures;
        public virtual Task<IReadOnlyList<MusicItem>> Albums(int start = 0, int limit = 50) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Artists(int start = 0, int limit = 50) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Playlists(int start = 0, int limit = 50) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Stations() => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container, int start, int limit) => DefaultTracks(this, container, start, limit);
        public virtual long? LoginExpires() => null;
        public virtual Task<ArtistPage> Artist(MusicItem artist) => Task.FromResult<ArtistPage>(null);
        public virtual Task<IReadOnlyList<MusicItem>> Queue() => Task.FromResult(NoItems);
        public virtual Task Seek(long positionMs) => Task.CompletedTask;
        public virtual Task Shuffle(bool on) => Task.CompletedTask;
        public virtual Task<int> Count(MusicKind kind) => Task.FromResult(-1);
        public virtual Task<IReadOnlyList<MusicItem>> RecentContexts(int limit = 20) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> TopArtists(int limit = 20) => Task.FromResult(NoItems);
        public virtual Task<LastPlayed> LastPlayed() => Task.FromResult<LastPlayed>(null);
        public virtual Task Resume(LastPlayed last, string deviceId = null) => DefaultResume(this, last, deviceId);
        public virtual string ShareLink(string uri) => null;

        /// <summary>Android's default of <see cref="IMusicService.Resume"/>: [last]'s track on [deviceId].</summary>
        public static Task DefaultResume(IMusicService music, LastPlayed last, string deviceId) => music.Play(last.Track, deviceId);

        /// <summary>Android's default of the paged <see cref="IMusicService.Tracks(MusicItem, int, int)"/>: a slice of the full list.</summary>
        public static async Task<IReadOnlyList<MusicItem>> DefaultTracks(IMusicService music, MusicItem container, int start, int limit) =>
            (await music.Tracks(container).ConfigureAwait(false)).Skip(start).Take(limit).ToList();
    }

    // ---- games ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A game platform account (PlayStation Network, Nintendo …): recently played titles for the Play page and, where
    /// the platform offers it, what is being played right now.
    /// </summary>
    public interface IGameService : IPlugin
    {
        /// <summary>External sources (config <c>sources[].id</c>, e.g. "ps5", "switch") this account belongs to. Cheap.</summary>
        IReadOnlyList<string> SourceIds { get; }

        Task<IReadOnlyList<PlayedTitle>> Recent(int limit = 12);

        /// <summary>Null = the platform does not tell.</summary>
        Task<GamePresence> Presence();

        /// <summary>When the login runs out (epoch ms), if it does; Navi reminds ahead of time. Cheap.</summary>
        long? LoginExpires();
    }

    /// <summary>[LastPlayed] epoch ms and [PlayMinutes]: null = unknown.</summary>
    public sealed class PlayedTitle
    {
        public string Id { get; }
        public string Name { get; }
        public string ImageUrl { get; }
        public long? LastPlayed { get; }
        public long? PlayMinutes { get; }
        public PlayedTitle(string id, string name, string imageUrl, long? lastPlayed, long? playMinutes)
        { Id = id ?? ""; Name = name ?? ""; ImageUrl = imageUrl; LastPlayed = lastPlayed; PlayMinutes = playMinutes; }
    }

    public sealed class GamePresence
    {
        public bool Online { get; }
        /// <summary>What runs now; null = nothing.</summary>
        public PlayedTitle Playing { get; }
        /// <summary>The console's name ("PS5"); null = unknown.</summary>
        public string Device { get; }
        public GamePresence(bool online, PlayedTitle playing, string device) { Online = online; Playing = playing; Device = device; }
    }

    /// <summary>Android's defaults of <see cref="IGameService"/>.</summary>
    public abstract class GameServiceBase : PluginBase, IGameService
    {
        public abstract IReadOnlyList<string> SourceIds { get; }
        public abstract Task<IReadOnlyList<PlayedTitle>> Recent(int limit = 12);
        public virtual Task<GamePresence> Presence() => Task.FromResult<GamePresence>(null);
        public virtual long? LoginExpires() => null;
    }
}
