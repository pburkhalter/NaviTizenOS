using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Data;
using static Navi.Core.Strings;

namespace Navi.Core.Player
{
    /// <summary>
    /// The streams of the demo library (<see cref="DemoLibrary"/>, config <c>ui.demo</c> without a ready media plugin; its
    /// Playback and Report land here) for the player in the Mac preview: public test clips served from the Mac, so
    /// streaming over HTTP with headers, seeking, tracks, resume and the next episode can be tried without a media server.
    /// Config <c>ui.demoMedia</c> = base URL of the files (default <c>http://127.0.0.1:8642/</c>, the Mac's loopback as the
    /// preview reaches it); a server with HTTP range requests (plain <c>python3 -m http.server</c> has none, and the
    /// platform player seeks with them; Android's <c>tools/demo_media/demo_media.py fetch</c> + <c>serve</c> is one) must serve:
    ///   movie.mp4 (H.264/AAC, a few minutes; a test card with a running clock shows whether seeks land: w3.org's
    ///   2010/05/video/movie_300.mp4), e1.mp4 and e2.mp4 (two short clips with audio: the Sintel and Big Buck Bunny
    ///   trailers), hd.mp4 (1080p, no sound), movie.de.srt and movie.en.vtt (subtitles for movie.mp4), movie-trickplay-0.jpg
    ///   and -1.jpg (the movie's scrubbing previews: 10 × 10 pictures of 320 × 240 a tile, every 2 s; Android's fetch makes them).
    /// Items: <c>demo:movie</c> (resumes at 1:35, intro 0:05–0:20, two audio tracks of which the second "needs a
    /// transcode", external SRT and WebVTT subtitles plus one the server would burn in), <c>demo:s1e1</c> →
    /// <c>demo:s1e2</c> (next episode), <c>demo:hd</c>, <c>demo:broken</c> (404), <c>demo:fallback</c> (direct play
    /// claims a sound track hd.mp4 lacks, like an E-AC3 track a file reader skips: the player falls back, the "remux" is
    /// the clip as it is). Any fallback plays as a server stream would (<see cref="PlaybackFallback"/>: Remux a direct
    /// stream, Transcode a transcode; same file). Any other id plays the movie. Positions are kept in memory like a server
    /// would.
    ///
    /// For the player's menu: the movie's tracks carry codec, channels and flags, it has five chapters with stills (the
    /// design's art), a file bit rate of 8 Mbit/s (a lower "Qualität" makes it a transcode, like a server) and its facts for
    /// Info; the episodes belong to the series <see cref="Series"/> (season 1: <c>demo:s1e1</c> … <c>demo:s1e3</c>), which
    /// <see cref="DemoLibrary.Episodes"/> answers from <see cref="Episodes"/> (Folgen, ⏮). The port of Android's
    /// player/DemoMedia.kt.
    /// </summary>
    public static class DemoMedia
    {
        /// <summary>The demo series of the player's episodes, and its one season.</summary>
        public const string Series = "demo:series";
        const string SeriesSeason = "demo:series:1";
        /// <summary>What the movie's file "has" (the quality menu's steps below it make it a transcode).</summary>
        const long MovieBitrate = 8_000_000L;
        /// <summary>The design's landscape, the art of the movie and the clips without their own.</summary>
        const string PageArt = "designs/clear/landscape.jpg";

        static readonly Dictionary<string, long> saved = new Dictionary<string, long> { ["demo:movie"] = 95_000L, ["demo:s1e1"] = 52_200L };

        sealed class Demo : MediaItem
        {
            readonly string id, title, art;
            readonly MediaKind kind;
            readonly int episodeNumber;
            public readonly string File;
            public readonly long DurationMs;
            public readonly float FrameRate;
            public readonly int Width, Height;

            public Demo(string id, string title, string file, long durationMs, float frameRate, int width, int height,
                MediaKind kind = MediaKind.Movie, int episodeNumber = 0, string art = null)
            {
                this.id = id; this.title = title; File = file; DurationMs = durationMs; FrameRate = frameRate; Width = width; Height = height;
                this.kind = kind; this.episodeNumber = episodeNumber; this.art = art ?? PageArt;
            }

            bool IsEpisode => kind == MediaKind.Episode;
            public override string Id => id;
            public override string Title => title;
            public override MediaKind Kind => kind;
            public override int EpisodeNumber => episodeNumber;
            public override string Subtitle => IsEpisode ? T("player.crumb.season_episode", SeasonNumber, EpisodeNumber) : "";
            public override string SeriesName => IsEpisode ? "Open Movies" : null;
            public override string SeriesId => IsEpisode ? Series : null;
            public override int SeasonNumber => IsEpisode ? 1 : 0;
            public override string Overview => null;
            public override float Progress => Math.Max(0f, Math.Min(1f, (float)Saved(id) / DurationMs));
            public override int RemainingMinutes => (int)((DurationMs - Saved(id)) / 60_000);
            public override int RuntimeMinutes => (int)((DurationMs + 59_999) / 60_000);
            public override bool Played => Saved(id) >= DurationMs - 10_000;
            public override string Image(ImageKind kind, int maxWidth) => Images.Asset + art;
        }

        /// <summary>The season's episodes in order (the demo library's Episodes for <see cref="Series"/>).</summary>
        public static IReadOnlyList<MediaItem> Episodes() =>
            Items().Where(d => d.Kind == MediaKind.Episode).OrderBy(d => d.EpisodeNumber).ToList<MediaItem>();

        static IReadOnlyList<MediaChapter> Chapters() =>
            new[] { ("landscape", 0L), ("lake", 60_000L), ("aurora", 120_000L), ("kitchen", 180_000L), ("bedroom", 240_000L) }
                .Select((c, i) => new MediaChapter(T("player.demo.chapter", i + 1), c.Item2, Images.Asset + "designs/clear/" + c.Item1 + ".jpg"))
                .ToList();

        static long Saved(string id)
        {
            lock (saved) return saved.TryGetValue(id, out var v) ? v : 0L;
        }

        static List<Demo> Items() => new List<Demo>
        {
            new Demo("demo:movie", T("player.demo.movie"), "movie.mp4", 300_100, 25f, 320, 240),
            new Demo("demo:s1e1", "Sintel", "e1.mp4", 52_200, 24f, 854, 480, MediaKind.Episode, 1, "designs/clear/aurora.jpg"),
            new Demo("demo:s1e2", "Big Buck Bunny", "e2.mp4", 33_000, 25f, 640, 360, MediaKind.Episode, 2, "designs/clear/lake.jpg"),
            new Demo("demo:s1e3", T("player.demo.movie"), "movie.mp4", 300_100, 25f, 320, 240, MediaKind.Episode, 3, "designs/clear/landscape.jpg"),
            new Demo("demo:hd", "Big Buck Bunny 1080p", "hd.mp4", 10_000, 30f, 1920, 1080),
            new Demo("demo:broken", T("player.demo.broken"), "missing.mp4", 60_000, 0f, 0, 0),
            new Demo("demo:fallback", T("player.demo.fallback"), "hd.mp4", 10_000, 30f, 1920, 1080),
        };

        /// <summary>See <see cref="IMediaLibrary.Playback"/>.</summary>
        public static PlaybackSource Playback(string itemId, PlaybackDevice device, long startMs, int? audioIndex, int? subtitleIndex,
            PlaybackFallback fallback)
        {
            var b = PluginRegistry.Config?.DemoMedia ?? "http://127.0.0.1:8642/";
            var all = Items();
            var item = all.FirstOrDefault(d => d.Id == itemId) ?? all.First(d => d.Id == "demo:movie");
            // Like a server: the caps decide (logged), the second audio track, the burned-in subtitle and a bit rate limit
            // below the file's "transcode".
            var movie = item.Id == "demo:movie";
            var limited = movie && device.MaxBitrate < MovieBitrate;
            var transcode = movie && (audioIndex == 2 || subtitleIndex == 5 || limited);
            var episode = item.Kind == MediaKind.Episode;
            // The file as it is claims a sound track the clip does not have (a file reader skipping E-AC3).
            var claimsSound = item.Id == "demo:fallback" && fallback == PlaybackFallback.None;
            PluginRegistry.Log("player: demo playback " + item.Id + " start=" + startMs + " audio=" + audioIndex + " sub=" + subtitleIndex +
                " fallback=" + fallback + " (h264=" + device.VideoCodecs.Contains("h264") + ")");
            var reasons = new List<TranscodeReason>();
            if (audioIndex == 2) reasons.Add(TranscodeReason.AudioCodec);
            if (subtitleIndex == 5) reasons.Add(TranscodeReason.Subtitle);
            if (limited) reasons.Add(TranscodeReason.Bitrate);
            return new PlaybackSource(
                itemId: item.Id,
                url: b + item.File,
                headers: new Dictionary<string, string> { ["Authorization"] = "MediaBrowser Token=\"navi-demo\"", ["X-Navi-Demo"] = "1" },
                method: transcode || fallback == PlaybackFallback.Transcode ? PlayMethod.Transcode
                    : fallback == PlaybackFallback.Remux ? PlayMethod.DirectStream : PlayMethod.DirectPlay,
                startMs: startMs >= 0 ? startMs : Saved(item.Id),
                durationMs: item.DurationMs,
                title: item.Title,
                subtitle: item.Subtitle,
                image: item.Image(ImageKind.Backdrop, 1920),
                sessionId: "demo-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                mediaSourceId: item.Id,
                audioTracks: movie ? new[]
                {
                    new MediaTrack(1, T("player.demo.audio_en"), "eng", isDefault: true, codec: "aac", channels: 2),
                    new MediaTrack(2, T("player.demo.audio_de"), "ger", codec: "eac3", channels: 6),
                } : claimsSound ? new[] { new MediaTrack(1, T("player.demo.audio_eac3"), "de", isDefault: true) } : new MediaTrack[0],
                subtitleTracks: movie ? new[]
                {
                    new MediaTrack(3, T("player.demo.sub_de"), "ger", codec: "subrip", external: true),
                    new MediaTrack(4, T("player.demo.sub_en"), "eng", codec: "webvtt", external: true, hearingImpaired: true),
                    new MediaTrack(5, T("player.demo.sub_forced"), "ger", codec: "pgssub", forced: true, picture: true),
                } : new MediaTrack[0],
                audioIndex: movie || claimsSound ? audioIndex ?? 1 : (int?)null,
                subtitleIndex: subtitleIndex >= 0 ? subtitleIndex : null,
                subtitles: movie ? new Dictionary<int, string> { [3] = b + "movie.de.srt", [4] = b + "movie.en.vtt" } : new Dictionary<int, string>(),
                segments: item.Id == "demo:movie" ? new[] { new MediaSegment("Intro", 5_000, 20_000), new MediaSegment("Outro", 285_000, 300_100) }
                    : item.Id == "demo:s1e1" ? new[] { new MediaSegment("Recap", 500, 5_000), new MediaSegment("Intro", 6_000, 14_000), new MediaSegment("Outro", 40_000, 52_200) }
                    : new MediaSegment[0],
                next: episode ? all.FirstOrDefault(d => d.Kind == MediaKind.Episode && d.EpisodeNumber == item.EpisodeNumber + 1) : null,
                frameRate: item.FrameRate,
                width: item.Width,
                height: item.Height,
                kind: item.Kind,
                seriesName: item.SeriesName,
                seasonNumber: item.SeasonNumber,
                episodeNumber: item.EpisodeNumber,
                chapters: movie ? Chapters() : new MediaChapter[0],
                // The movie's previews (Android's tools/demo_media: every 2 s, 10 × 10 a tile).
                trickplay: item.File == "movie.mp4" ? new Trickplay(320, 240, 10, 10, (int)(item.DurationMs / 2000), 2000, b + "movie-trickplay-{n}.jpg") : null,
                seriesId: episode ? Series : null,
                seasonId: episode ? SeriesSeason : null,
                facts: !movie ? null : new StreamFacts(
                    container: "mp4", bitrate: MovieBitrate, videoCodec: "h264", videoProfile: "High", videoBitDepth: 8,
                    videoRange: "SDR", sourceWidth: item.Width, sourceHeight: item.Height, sourceFrameRate: item.FrameRate,
                    outContainer: transcode ? "ts" : null,
                    outVideoCodec: transcode && (subtitleIndex == 5 || limited) ? "h264" : null,
                    outAudioCodec: transcode && audioIndex == 2 ? "ac3" : null, outAudioChannels: transcode && audioIndex == 2 ? 6 : 0,
                    outBitrate: limited ? device.MaxBitrate : 0L,
                    reasons: reasons));
        }

        /// <summary>See <see cref="IMediaLibrary.Report"/>.</summary>
        public static void Report(PlaybackReport report)
        {
            var s = report.Source;
            PluginRegistry.Log("player: demo report " + report.Event + " " + s.ItemId + " at " + report.PositionMs + " ms paused=" + report.Paused +
                " method=" + s.Method + " audio=" + report.AudioIndex + " sub=" + report.SubtitleIndex);
            if (report.Event == PlaybackEvent.Stop)
                lock (saved)
                {
                    // Like Jellyfin: near the end counts as watched (no resume point).
                    saved[s.ItemId] = report.PositionMs > s.DurationMs - 10_000 ? 0L : report.PositionMs;
                }
        }
    }
}
