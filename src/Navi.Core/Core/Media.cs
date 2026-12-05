using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core
{
    // Models of the full media library and of native playback (IMediaLibrary.Items … IMediaLibrary.Report), the port of
    // Android's core/Media.kt. UI-free: the pages decide how they look (docs/design.md → data).

    public enum MediaKind { Movie, Series, Season, Episode, Collection, Other }

    /// <summary>A sort's natural order: names A–Z, the newest added or released first, the best rated first, the last watched first.</summary>
    public enum MediaSort { Name, Added, Released, Rating, Played }

    /// <summary>What a view shows of an item beyond its title, pictures and user data (<see cref="MediaQuery.Facts"/>: fewer = a smaller answer).</summary>
    public enum MediaFact
    {
        Overview,
        /// <summary><see cref="MediaItem.Genres"/>.</summary>
        Genres,
        /// <summary><see cref="MediaItem.AddedAt"/> ("Neu").</summary>
        Added,
        /// <summary><see cref="MediaItem.SeasonCount"/> of a series.</summary>
        Seasons,
        /// <summary>
        /// <see cref="MediaItem.LastPlayedAt"/> of a series too (its episodes' latest: a library may need a request more for
        /// it; the other kinds carry it anyway).
        /// </summary>
        LastPlayed,
    }

    /// <summary>
    /// A slice of the library: [Kind] Movie or Series; [Genre] a <see cref="Core.Genre.Id"/>; [Favorites] only the person's
    /// list; [Start]/[Limit] page through it. [Reversed] turns [Sort]'s natural order round (names Z–A, the oldest first …).
    /// Filters: [Unplayed] not (completely) watched, [Resumable] started and not finished (a series: one the person is
    /// watching), [Year] released in that year (0 = any). [NameLessThan]: only the titles whose sort name comes before it
    /// (lowercase); asked with limit 0, its total is the index of the first title from there in the name order (the A–Z
    /// jump). [Search]: only the titles that match this text (the server's own search; null = all). [Facts] what the view
    /// shows beyond the title; [Image] the picture it shows (null = any). Ansehen phase 2 (owner 2026-11-29): [Played] only
    /// what was watched („Nochmals ansehen“), [Studio] a <see cref="Core.Studio.Id"/>, [Uhd] 4K only, [Subtitles] only with
    /// subtitles, [AudioLanguage] a sound track in this language (ISO 639-2 as the library names it: "ger", "eng"),
    /// [AgeRatings] only these age ratings (null = any; the overview's „bis 12“). A value (Kotlin's data class): equal
    /// queries are equal keys of a cache; <see cref="With"/> is Kotlin's copy.
    /// </summary>
    public sealed class MediaQuery : IEquatable<MediaQuery>
    {
        static readonly MediaFact[] DefaultFacts = { MediaFact.Overview };

        public MediaKind Kind { get; }
        public MediaSort Sort { get; }
        public string Genre { get; }
        public bool Favorites { get; }
        public int Start { get; }
        public int Limit { get; }
        public bool Reversed { get; }
        public bool Unplayed { get; }
        public bool Resumable { get; }
        public int Year { get; }
        public string NameLessThan { get; }
        public string Search { get; }
        /// <summary>Sorted, without duplicates.</summary>
        public IReadOnlyCollection<MediaFact> Facts { get; }
        public ImageKind? Image { get; }
        public bool Played { get; }
        public string Studio { get; }
        public bool Uhd { get; }
        public bool Subtitles { get; }
        public string AudioLanguage { get; }
        /// <summary>Null = any.</summary>
        public IReadOnlyList<string> AgeRatings { get; }

        public MediaQuery(MediaKind kind, MediaSort sort = MediaSort.Name, string genre = null, bool favorites = false, int start = 0, int limit = 60,
            bool reversed = false, bool unplayed = false, bool resumable = false, int year = 0, string nameLessThan = null, string search = null,
            IEnumerable<MediaFact> facts = null, ImageKind? image = null, bool played = false, string studio = null, bool uhd = false,
            bool subtitles = false, string audioLanguage = null, IEnumerable<string> ageRatings = null)
        {
            Kind = kind; Sort = sort; Genre = genre; Favorites = favorites; Start = start; Limit = limit; Reversed = reversed; Unplayed = unplayed;
            Resumable = resumable; Year = year; NameLessThan = nameLessThan; Search = search;
            Facts = (facts ?? DefaultFacts).Distinct().OrderBy(f => f).ToArray();
            Image = image;
            Played = played; Studio = studio; Uhd = uhd; Subtitles = subtitles; AudioLanguage = audioLanguage;
            AgeRatings = ageRatings?.ToArray();
        }

        /// <summary>Marks a list argument of <see cref="With"/> as "keep the current value" (null sets it to any).</summary>
        public static readonly IReadOnlyList<string> KeepList = new[] { Keep };

        /// <summary>Marks a text argument of <see cref="With"/> as "keep the current value" (null sets it to none).</summary>
        public const string Keep = "\u0000keep";

        /// <summary>
        /// A copy with the given fields changed (Kotlin's copy): a value type left null keeps its value; the text fields keep
        /// theirs unless given (null = none). [image] changes only with [setImage].
        /// </summary>
        public MediaQuery With(MediaKind? kind = null, MediaSort? sort = null, string genre = Keep, bool? favorites = null, int? start = null,
            int? limit = null, bool? reversed = null, bool? unplayed = null, bool? resumable = null, int? year = null, string nameLessThan = Keep,
            string search = Keep, IEnumerable<MediaFact> facts = null, ImageKind? image = null, bool setImage = false, bool? played = null,
            string studio = Keep, bool? uhd = null, bool? subtitles = null, string audioLanguage = Keep, IReadOnlyList<string> ageRatings = null,
            bool setAgeRatings = false) =>
            new MediaQuery(kind ?? Kind, sort ?? Sort, genre == Keep ? Genre : genre, favorites ?? Favorites, start ?? Start, limit ?? Limit,
                reversed ?? Reversed, unplayed ?? Unplayed, resumable ?? Resumable, year ?? Year, nameLessThan == Keep ? NameLessThan : nameLessThan,
                search == Keep ? Search : search, facts ?? Facts, setImage ? image : Image, played ?? Played, studio == Keep ? Studio : studio,
                uhd ?? Uhd, subtitles ?? Subtitles, audioLanguage == Keep ? AudioLanguage : audioLanguage, setAgeRatings ? ageRatings : AgeRatings);

        public bool Equals(MediaQuery o) =>
            o != null && Kind == o.Kind && Sort == o.Sort && Genre == o.Genre && Favorites == o.Favorites && Start == o.Start && Limit == o.Limit &&
            Reversed == o.Reversed && Unplayed == o.Unplayed && Resumable == o.Resumable && Year == o.Year && NameLessThan == o.NameLessThan &&
            Search == o.Search && Image == o.Image && Facts.SequenceEqual(o.Facts) && Played == o.Played && Studio == o.Studio && Uhd == o.Uhd &&
            Subtitles == o.Subtitles && AudioLanguage == o.AudioLanguage &&
            (AgeRatings == null ? o.AgeRatings == null : o.AgeRatings != null && AgeRatings.SequenceEqual(o.AgeRatings));

        public override bool Equals(object obj) => Equals(obj as MediaQuery);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (int)Kind;
                h = h * 31 + (int)Sort;
                h = h * 31 + (Genre ?? "").GetHashCode();
                h = h * 31 + Start;
                h = h * 31 + Limit;
                h = h * 31 + Year;
                h = h * 31 + (Favorites ? 1 : 0) + (Reversed ? 2 : 0) + (Unplayed ? 4 : 0) + (Resumable ? 8 : 0);
                h = h * 31 + (NameLessThan ?? "").GetHashCode();
                h = h * 31 + (Search ?? "").GetHashCode();
                h = h * 31 + (Image.HasValue ? (int)Image.Value + 1 : 0);
                foreach (var f in Facts) h = h * 31 + (int)f;
                h = h * 31 + (Played ? 1 : 0) + (Uhd ? 2 : 0) + (Subtitles ? 4 : 0);
                h = h * 31 + (Studio ?? "").GetHashCode();
                h = h * 31 + (AudioLanguage ?? "").GetHashCode();
                if (AgeRatings != null) foreach (var a in AgeRatings) h = h * 31 + a.GetHashCode();
                return h;
            }
        }
    }

    /// <summary>[Total] the size of the whole slice (for paging and "42 Filme").</summary>
    public sealed class MediaPage
    {
        public IReadOnlyList<MediaItem> Items { get; }
        public int Total { get; }
        public MediaPage(IReadOnlyList<MediaItem> items, int total) { Items = items ?? new MediaItem[0]; Total = total; }
    }

    /// <summary>[Image] a representative image URL (a backdrop of one of its items), or null.</summary>
    public sealed class Genre
    {
        public string Id { get; }
        public string Name { get; }
        public string Image { get; }
        public Genre(string id, string name, string image = null) { Id = id; Name = name ?? ""; Image = image; }
    }

    /// <summary>
    /// What a details page shows (design 11, 12; the series' details c1): [Genres] names; [Similar] items like this one;
    /// [Seasons] of a series; [Upcoming] a series' next episode that has not aired yet (its <see cref="MediaItem.PremiereAt"/>),
    /// null = none known; [Trailers] the item's own trailers, playable by their id (none = no trailer button).
    /// </summary>
    public sealed class MediaDetails
    {
        public MediaItem Item { get; }
        public IReadOnlyList<string> Genres { get; }
        public IReadOnlyList<MediaItem> Similar { get; }
        public IReadOnlyList<Season> Seasons { get; }
        public MediaItem Upcoming { get; }
        public IReadOnlyList<MediaItem> Trailers { get; }
        /// <summary>Phase 2: the cast and crew in the library's order (E2), trailers on the web (E4: https), the extras (E6), the collection it is part of (E5).</summary>
        public IReadOnlyList<Person> People { get; }
        public IReadOnlyList<string> TrailerUrls { get; }
        public IReadOnlyList<MediaItem> Extras { get; }
        public CollectionRef Collection { get; }
        public MediaDetails(MediaItem item, IReadOnlyList<string> genres = null, IReadOnlyList<MediaItem> similar = null, IReadOnlyList<Season> seasons = null,
            MediaItem upcoming = null, IReadOnlyList<MediaItem> trailers = null, IReadOnlyList<Person> people = null,
            IReadOnlyList<string> trailerUrls = null, IReadOnlyList<MediaItem> extras = null, CollectionRef collection = null)
        {
            Item = item; Genres = genres ?? new string[0]; Similar = similar ?? new MediaItem[0]; Seasons = seasons ?? new Season[0];
            Upcoming = upcoming; Trailers = trailers ?? new MediaItem[0];
            People = people ?? new Person[0]; TrailerUrls = trailerUrls ?? new string[0]; Extras = extras ?? new MediaItem[0]; Collection = collection;
        }
    }

    /// <summary>What a person did on a title.</summary>
    public enum PersonKind { Actor, Director, Writer, Producer, GuestStar, Other }

    /// <summary>A person of a title's cast or crew: [Role] the character or job on it (null = none), [Image] a portrait URL.</summary>
    public sealed class Person
    {
        public string Id { get; }
        public string Name { get; }
        public string Role { get; }
        public PersonKind Kind { get; }
        public string Image { get; }
        public Person(string id, string name, string role, PersonKind kind, string image = null)
        { Id = id; Name = name ?? ""; Role = role; Kind = kind; Image = image; }
    }

    /// <summary>
    /// A person's page (E2): [Person] (its role is the one on the title it was opened from, if any), [Overview] the
    /// biography, [Born] ms since 1970 (0 = unknown), [BirthPlace], [Titles] the movies and series of the library they are
    /// in, the newest first, each with the role in [Roles] (item id → role, absent = none).
    /// </summary>
    public sealed class PersonDetails
    {
        public Person Person { get; }
        public string Overview { get; }
        public long Born { get; }
        public string BirthPlace { get; }
        public IReadOnlyList<MediaItem> Titles { get; }
        public IReadOnlyDictionary<string, string> Roles { get; }
        public PersonDetails(Person person, string overview, long born, string birthPlace, IReadOnlyList<MediaItem> titles,
            IReadOnlyDictionary<string, string> roles = null)
        {
            Person = person; Overview = overview; Born = born; BirthPlace = birthPlace; Titles = titles ?? new MediaItem[0];
            Roles = roles ?? new Dictionary<string, string>();
        }
    }

    /// <summary>A profile's account on the library (I1): its [Id], [Name] and picture ([Image], null = its initial).</summary>
    public sealed class LibraryAccount
    {
        public string Id { get; }
        public string Name { get; }
        public string Image { get; }

        public LibraryAccount(string id, string name, string image = null)
        {
            Id = id ?? ""; Name = name ?? ""; Image = image;
        }
    }

    /// <summary>
    /// Adding an account on the TV itself (the profile picker's „Profil hinzufügen“, owner 2026-12-05; Android's
    /// AccountLogin, 46dd7b4): a [Code] the person approves in another app of the library, signed in there with the account
    /// that is to come (Jellyfin: Quick Connect). An abstract class where Android has an interface (its nested exceptions).
    /// </summary>
    public abstract class AccountLogin
    {
        /// <summary>The code to show, large.</summary>
        public abstract string Code { get; }

        /// <summary>Where and how to approve it, in the library's words.</summary>
        public abstract string Hint { get; }

        /// <summary>
        /// One look (a worker): the account once approved — kept beside the others (<see cref="IMediaLibrary.Accounts"/>;
        /// an account the TV knows keeps its place with its login renewed, never twice), the active one unchanged — or null
        /// while it waits. Throws <see cref="Expired"/> when the code is no longer valid, anything else when the library
        /// did not answer.
        /// </summary>
        public abstract Task<LibraryAccount> Poll();

        /// <summary>The code expired (a new one: <see cref="IMediaLibrary.BeginAccountLogin"/> again).</summary>
        public sealed class Expired : Exception { public Expired() : base("expired") { } }

        /// <summary>The library cannot add an account this way now ([message]: why, in the UI language; Jellyfin: Quick Connect off).</summary>
        public sealed class Unavailable : Exception { public Unavailable(string message) : base(message) { } }
    }

    /// <summary>A studio or network (F5): its [Count] of titles of the kind asked and up to three stills of them ([Images]).</summary>
    public sealed class Studio
    {
        public string Id { get; }
        public string Name { get; }
        public int Count { get; }
        public IReadOnlyList<string> Images { get; }
        public Studio(string id, string name, int count, IReadOnlyList<string> images = null)
        { Id = id; Name = name ?? ""; Count = count; Images = images ?? new string[0]; }
    }

    /// <summary>The collection a movie is part of (E5): its [Name], the movie's place ([Index], 1-based) among its [Count] movies.</summary>
    public sealed class CollectionRef
    {
        public string Id { get; }
        public string Name { get; }
        public int Index { get; }
        public int Count { get; }
        public CollectionRef(string id, string name, int index, int count) { Id = id; Name = name ?? ""; Index = index; Count = count; }
    }

    /// <summary>
    /// [EpisodeCount] its episodes (0 = unknown), [UnplayedCount] those not watched yet (meaningful with [EpisodeCount]);
    /// [Image] a picture for its card (landscape when the library has one, about 640 px wide), null = none.
    /// </summary>
    public sealed class Season
    {
        public string Id { get; }
        public string SeriesId { get; }
        public int Number { get; }
        public string Title { get; }
        public int EpisodeCount { get; }
        public int UnplayedCount { get; }
        public string Image { get; }
        public Season(string id, string seriesId, int number, string title, int episodeCount = 0, int unplayedCount = 0, string image = null)
        {
            Id = id; SeriesId = seriesId; Number = number; Title = title ?? ""; EpisodeCount = episodeCount; UnplayedCount = unplayedCount;
            Image = image;
        }

        /// <summary>Every episode watched.</summary>
        public bool Played => EpisodeCount > 0 && UnplayedCount == 0;
    }

    /// <summary>Whether a series still gets new episodes (the library's own word for it).</summary>
    public enum SeriesStatus { Unknown, Continuing, Ended }

    // ---- native playback ------------------------------------------------------------------------------------------------

    /// <summary>
    /// What this TV plays (measured from the platform's codecs), so the server picks direct play, remux or transcode.
    /// Codec names as Jellyfin uses them: video "h264", "hevc", "vp9", "av1", "mpeg2video"; audio "aac", "mp3", "ac3",
    /// "eac3", "opus", "flac", "vorbis"; containers "mp4", "m4v", "mkv", "webm", "ts", "mov".
    /// </summary>
    public sealed class PlaybackDevice
    {
        public string Name { get; }
        public IReadOnlyCollection<string> VideoCodecs { get; }
        public IReadOnlyCollection<string> AudioCodecs { get; }
        public IReadOnlyCollection<string> Containers { get; }
        public int MaxWidth { get; }
        public int MaxHeight { get; }
        /// <summary>"hdr10", "hlg", "dovi" when the decoder and the display path support them.</summary>
        public IReadOnlyCollection<string> Hdr { get; }
        /// <summary>Bits per second the network and decoder handle comfortably.</summary>
        public int MaxBitrate { get; }
        /// <summary>Audio channels the output takes (2 = stereo; 6 = 5.1 passthrough or multichannel).</summary>
        public int MaxAudioChannels { get; }
        /// <summary>Limits per video codec (a hardware decoder each); empty = [MaxWidth]/[MaxHeight] for all of [VideoCodecs].</summary>
        public IReadOnlyList<VideoCodecCaps> Video { get; }

        // Tizen-only facts (docs/research/player-tizen.md), filled by DeviceCaps (P12) and read by the Jellyfin plugin
        // (P08); Android sets none of them, and their defaults keep Android's behaviour.

        /// <summary>Tizen-only: the audio codecs each container plays with (container → codecs); null = the plugin's own table.</summary>
        public IReadOnlyDictionary<string, string[]> ContainerAudio { get; }

        /// <summary>Tizen-only: the video codecs an HLS transcode may use; null = h264 (config <c>plugins.jellyfin.hlsVideoCodecs</c> still overrides).</summary>
        public IReadOnlyCollection<string> HlsVideoCodecs { get; }

        /// <summary>Tizen-only: the most streams (tracks) a file may carry for the player; 0 = no limit (Tizen below 6.5: 32).</summary>
        public int MaxStreams { get; }

        public PlaybackDevice(string name, IEnumerable<string> videoCodecs, IEnumerable<string> audioCodecs, IEnumerable<string> containers,
            int maxWidth, int maxHeight, IEnumerable<string> hdr = null, int maxBitrate = 60_000_000, int maxAudioChannels = 2,
            IReadOnlyList<VideoCodecCaps> video = null, IReadOnlyDictionary<string, string[]> containerAudio = null,
            IEnumerable<string> hlsVideoCodecs = null, int maxStreams = 0)
        {
            Name = name ?? ""; VideoCodecs = Set(videoCodecs); AudioCodecs = Set(audioCodecs); Containers = Set(containers);
            MaxWidth = maxWidth; MaxHeight = maxHeight; Hdr = Set(hdr); MaxBitrate = maxBitrate; MaxAudioChannels = maxAudioChannels;
            Video = video ?? new VideoCodecCaps[0];
            ContainerAudio = containerAudio;
            HlsVideoCodecs = hlsVideoCodecs == null ? null : Set(hlsVideoCodecs);
            MaxStreams = maxStreams;
        }

        internal static IReadOnlyCollection<string> Set(IEnumerable<string> s) => new HashSet<string>(s ?? Enumerable.Empty<string>());

        /// <summary>The same device asked to stay at or below [bps] (the player's "Qualität": the server transcodes what is above).</summary>
        public PlaybackDevice WithMaxBitrate(int bps) =>
            new PlaybackDevice(Name, VideoCodecs, AudioCodecs, Containers, MaxWidth, MaxHeight, Hdr, bps, MaxAudioChannels, Video,
                ContainerAudio, HlsVideoCodecs, MaxStreams);
    }

    /// <summary>
    /// One hardware video decoder: [Codec] as in <see cref="PlaybackDevice.VideoCodecs"/>; its largest picture; whether it
    /// decodes 10-bit ([TenBit]); the HDR types it handles; Jellyfin-style [Profiles] ("main", "main 10", "high") and the
    /// highest [Level] (codec units, e.g. 51 for H.264 5.1, 153 for HEVC 5.1; 0 = unknown).
    /// </summary>
    public sealed class VideoCodecCaps
    {
        public string Codec { get; }
        public int MaxWidth { get; }
        public int MaxHeight { get; }
        public bool TenBit { get; }
        public IReadOnlyCollection<string> Hdr { get; }
        public IReadOnlyCollection<string> Profiles { get; }
        public int Level { get; }

        public VideoCodecCaps(string codec, int maxWidth, int maxHeight, bool tenBit = false, IEnumerable<string> hdr = null,
            IEnumerable<string> profiles = null, int level = 0)
        {
            Codec = codec; MaxWidth = maxWidth; MaxHeight = maxHeight; TenBit = tenBit; Hdr = PlaybackDevice.Set(hdr);
            Profiles = PlaybackDevice.Set(profiles); Level = level;
        }
    }

    public enum PlayMethod { DirectPlay, DirectStream, Transcode }

    /// <summary>
    /// How much of the file a stream may keep (<see cref="IMediaLibrary.Playback"/>): the player's fallback when a stream
    /// the server chose does not play on the TV (a codec the file reader skips, a decoder that refuses, a stall). [None]:
    /// the device profile decides (direct play first). [Remux]: never the file as it is: the server streams it and copies
    /// what the profile takes (a remux, or a transcode of only what does not fit). [Transcode]: the server encodes video and
    /// audio, nothing copied (the last step).
    /// </summary>
    public enum PlaybackFallback { None, Remux, Transcode }

    /// <summary>
    /// An audio or subtitle track of the stream; [Index] the server's stream index, [Label] the server's own wording. The
    /// facts below let the player word and choose tracks itself (null/0/false = unknown): [Language] as the file names it
    /// (ISO 639, "ger", "en"); [Codec] in Jellyfin's names ("eac3", "dts", "subrip", "pgssub"); audio [Channels]; a
    /// subtitle's [Forced], [HearingImpaired] (SDH), [External] (a file beside the video) and [Picture] (PGS, DVD, DVB: the
    /// server burns it in, a new stream); [Title] the track's own name ("Kommentar") when it has one.
    /// </summary>
    public sealed class MediaTrack
    {
        public int Index { get; }
        public string Label { get; }
        public string Language { get; }
        public bool IsDefault { get; }
        public string Codec { get; }
        public int Channels { get; }
        public bool Forced { get; }
        public bool HearingImpaired { get; }
        public bool External { get; }
        public bool Picture { get; }
        public string Title { get; }

        public MediaTrack(int index, string label, string language = null, bool isDefault = false, string codec = null, int channels = 0,
            bool forced = false, bool hearingImpaired = false, bool external = false, bool picture = false, string title = null)
        {
            Index = index; Label = label ?? ""; Language = language; IsDefault = isDefault; Codec = codec; Channels = channels; Forced = forced;
            HearingImpaired = hearingImpaired; External = external; Picture = picture; Title = title;
        }
    }

    /// <summary>A part of the video the player can skip (intro, credits); times in ms.</summary>
    public sealed class MediaSegment
    {
        public string Kind { get; }
        public long StartMs { get; }
        public long EndMs { get; }
        public MediaSegment(string kind, long startMs, long endMs) { Kind = kind ?? ""; StartMs = startMs; EndMs = endMs; }
    }

    /// <summary>A chapter of the video ([Image] a still of it at about 400 px wide, null = none).</summary>
    public sealed class MediaChapter
    {
        public string Name { get; }
        public long StartMs { get; }
        public string Image { get; }
        public MediaChapter(string name, long startMs, string image = null) { Name = name ?? ""; StartMs = startMs; Image = image; }
    }

    /// <summary>Why the server converts a stream instead of sending the file (the player's Info words it).</summary>
    public enum TranscodeReason
    {
        Container, VideoCodec, VideoProfile, VideoResolution, VideoBitDepth, VideoRange, VideoFramerate,
        AudioCodec, AudioChannels, AudioProfile, Subtitle, Bitrate, Other,
    }

    /// <summary>
    /// What the file is made of and what the server makes of it, for the player's Info (Jellyfin's "playback info"); every
    /// field may be unknown (null/0). [Container], [Bitrate] (bit/s) and the video's codec, [VideoProfile], [VideoBitDepth]
    /// and [VideoRange] ("SDR", "HDR10", "HLG", "DOVIWithHDR10" …) describe the file; [OutContainer] the stream's when it is
    /// not the file ("ts" of an HLS stream), [OutVideoCodec]/[OutAudioCodec] what the server encodes to (null = copied),
    /// [OutAudioChannels] its channels, [OutBitrate] the bit rate it encodes at (0 = the file's) and [Reasons] why it is
    /// converted at all.
    /// </summary>
    public sealed class StreamFacts
    {
        public string Container { get; }
        public long Bitrate { get; }
        public string VideoCodec { get; }
        public string VideoProfile { get; }
        public int VideoBitDepth { get; }
        public string VideoRange { get; }
        public int SourceWidth { get; }
        public int SourceHeight { get; }
        public float SourceFrameRate { get; }
        public string OutContainer { get; }
        public string OutVideoCodec { get; }
        public string OutAudioCodec { get; }
        public int OutAudioChannels { get; }
        public long OutBitrate { get; }
        public IReadOnlyCollection<TranscodeReason> Reasons { get; }

        public StreamFacts(string container = null, long bitrate = 0, string videoCodec = null, string videoProfile = null, int videoBitDepth = 0,
            string videoRange = null, int sourceWidth = 0, int sourceHeight = 0, float sourceFrameRate = 0f, string outContainer = null,
            string outVideoCodec = null, string outAudioCodec = null, int outAudioChannels = 0, long outBitrate = 0,
            IEnumerable<TranscodeReason> reasons = null)
        {
            Container = container; Bitrate = bitrate; VideoCodec = videoCodec; VideoProfile = videoProfile; VideoBitDepth = videoBitDepth;
            VideoRange = videoRange; SourceWidth = sourceWidth; SourceHeight = sourceHeight; SourceFrameRate = sourceFrameRate;
            OutContainer = outContainer; OutVideoCodec = outVideoCodec; OutAudioCodec = outAudioCodec; OutAudioChannels = outAudioChannels;
            OutBitrate = outBitrate; Reasons = new HashSet<TranscodeReason>(reasons ?? Enumerable.Empty<TranscodeReason>());
        }
    }

    /// <summary>
    /// A resolved stream for Navi's player. [Url] plays with [Headers] (auth; the URL itself may carry the token: never
    /// log or show it); [Subtitles] external text tracks (WebVTT/SRT URLs by stream index; the server may need many
    /// seconds to extract one, so the player fetches it only when picked). [Next] the item to offer when it ends (next
    /// episode). The stream starts at 0; the player seeks to [StartMs]. A track index of -1 means off (subtitles).
    /// </summary>
    public sealed class PlaybackSource
    {
        public string ItemId { get; }
        public string Url { get; }
        public IReadOnlyDictionary<string, string> Headers { get; }
        public PlayMethod Method { get; }
        public long StartMs { get; }
        public long DurationMs { get; }
        public string Title { get; }
        public string Subtitle { get; }
        /// <summary>Backdrop for the pause screen; null = none.</summary>
        public string Image { get; }
        /// <summary>Server bookkeeping (<see cref="IMediaLibrary.Report"/> sends it back).</summary>
        public string SessionId { get; }
        public string MediaSourceId { get; }
        public IReadOnlyList<MediaTrack> AudioTracks { get; }
        public IReadOnlyList<MediaTrack> SubtitleTracks { get; }
        public int? AudioIndex { get; }
        public int? SubtitleIndex { get; }
        /// <summary>Stream index → URL of an external text subtitle (WebVTT or SRT).</summary>
        public IReadOnlyDictionary<int, string> Subtitles { get; }
        public IReadOnlyList<MediaSegment> Segments { get; }
        public MediaItem Next { get; }
        /// <summary>The video as it reaches the TV: frames per second (0 = unknown), size, HDR type ("hdr10", "hlg", "dovi"; null = SDR/unknown).</summary>
        public float FrameRate { get; }
        public int Width { get; }
        public int Height { get; }
        public string Hdr { get; }
        /// <summary>For the breadcrumb: movie or episode, and an episode's series and numbers.</summary>
        public MediaKind Kind { get; }
        public string SeriesName { get; }
        public int SeasonNumber { get; }
        public int EpisodeNumber { get; }
        /// <summary>The player's menu (docs/design.md → player): chapters (empty = none), an episode's series and season (Folgen).</summary>
        public IReadOnlyList<MediaChapter> Chapters { get; }
        public string SeriesId { get; }
        public string SeasonId { get; }
        /// <summary>What the file is and what the server makes of it (the player's Info); null = unknown.</summary>
        public StreamFacts Facts { get; }
        /// <summary>Previews while scrubbing (G3); null = none (the bar as before).</summary>
        public Trickplay Trickplay { get; }

        public PlaybackSource(string itemId, string url, IReadOnlyDictionary<string, string> headers, PlayMethod method, long startMs, long durationMs,
            string title, string subtitle = "", string image = null, string sessionId = "", string mediaSourceId = "",
            IReadOnlyList<MediaTrack> audioTracks = null, IReadOnlyList<MediaTrack> subtitleTracks = null, int? audioIndex = null,
            int? subtitleIndex = null, IReadOnlyDictionary<int, string> subtitles = null, IReadOnlyList<MediaSegment> segments = null,
            MediaItem next = null, float frameRate = 0f, int width = 0, int height = 0, string hdr = null, MediaKind kind = MediaKind.Other,
            string seriesName = null, int seasonNumber = 0, int episodeNumber = 0, IReadOnlyList<MediaChapter> chapters = null,
            string seriesId = null, string seasonId = null, StreamFacts facts = null, Trickplay trickplay = null)
        {
            ItemId = itemId ?? ""; Url = url ?? ""; Headers = headers ?? new Dictionary<string, string>(); Method = method; StartMs = startMs;
            DurationMs = durationMs; Title = title ?? ""; Subtitle = subtitle ?? ""; Image = image; SessionId = sessionId ?? "";
            MediaSourceId = mediaSourceId ?? ""; AudioTracks = audioTracks ?? new MediaTrack[0]; SubtitleTracks = subtitleTracks ?? new MediaTrack[0];
            AudioIndex = audioIndex; SubtitleIndex = subtitleIndex; Subtitles = subtitles ?? new Dictionary<int, string>();
            Segments = segments ?? new MediaSegment[0]; Next = next; FrameRate = frameRate; Width = width; Height = height; Hdr = hdr; Kind = kind;
            SeriesName = seriesName; SeasonNumber = seasonNumber; EpisodeNumber = episodeNumber; Chapters = chapters ?? new MediaChapter[0];
            SeriesId = seriesId; SeasonId = seasonId; Facts = facts; Trickplay = trickplay;
        }
    }

    /// <summary>
    /// Scrubbing previews (owner 2026-11-29, G3; Jellyfin's trickplay): [Count] pictures of [Width] × [Height] px, one every
    /// [IntervalMs], laid out [Columns] × [Rows] to a JPEG tile; tile n is at [TileUrl] with "{n}" replaced, fetched with the
    /// source's headers.
    /// </summary>
    public sealed class Trickplay
    {
        public int Width { get; }
        public int Height { get; }
        public int Columns { get; }
        public int Rows { get; }
        public int Count { get; }
        public long IntervalMs { get; }
        public string TileUrl { get; }

        public Trickplay(int width, int height, int columns, int rows, int count, long intervalMs, string tileUrl)
        {
            Width = width; Height = height; Columns = columns; Rows = rows; Count = count; IntervalMs = intervalMs; TileUrl = tileUrl ?? "";
        }

        /// <summary>Where tile [n] is.</summary>
        public string Url(int n) => TileUrl.Replace("{n}", n.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public enum PlaybackEvent { Start, Progress, Pause, Resume, Stop }

    /// <summary>
    /// [AudioIndex]/[SubtitleIndex] the tracks playing now (the player may switch them locally); null = as resolved.
    /// [Failed]: a Stop after a playback error (the server then leaves the play state alone).
    /// </summary>
    public sealed class PlaybackReport
    {
        public PlaybackEvent Event { get; }
        public PlaybackSource Source { get; }
        public long PositionMs { get; }
        public bool Paused { get; }
        public int? AudioIndex { get; }
        public int? SubtitleIndex { get; }
        public bool Failed { get; }

        public PlaybackReport(PlaybackEvent ev, PlaybackSource source, long positionMs, bool paused, int? audioIndex = null, int? subtitleIndex = null,
            bool failed = false)
        { Event = ev; Source = source; PositionMs = positionMs; Paused = paused; AudioIndex = audioIndex; SubtitleIndex = subtitleIndex; Failed = failed; }
    }
}
