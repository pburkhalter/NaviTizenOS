using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Navi.Core;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static JfTest;

/// <summary>
/// Android's JfPlaybackTest and JfPlayerMenuTest: the DeviceProfile, the PlaybackInfo body, the ladder direct play →
/// remux → transcode, the stream's facts for the player's menu and Info, the session reports; then Tizen's three device
/// facts (container audio, HLS codecs, the stream limit).
/// </summary>
static class JfPlaybackChecks
{
    static readonly Dictionary<string, object> profile = Rt(JfPlayback.DeviceProfile(BoxDevice));

    static Dictionary<string, object> Direct(Dictionary<string, object> p, string container) =>
        p.Objs("DirectPlayProfiles").Single(o => o.Str("Container") == container);

    static Dictionary<string, object> Codec(Dictionary<string, object> p, string c) => p.Objs("CodecProfiles").Single(o => o.Str("Codec") == c);

    static Dictionary<string, object> Cond(Dictionary<string, object> o, string property) => o.Objs("Conditions").Single(c => c.Str("Property") == property);

    static PlaybackSource Src(string info, JfItem item, int? audio = null, int? sub = null, PlaybackFallback fallback = PlaybackFallback.None,
        IReadOnlyCollection<string> hdr = null) =>
        JfPlayback.Source(FixtureJson(info), item, BASE, DEVICE, new Dictionary<string, string>(), 0, audio, sub, new MediaSegment[0], null, false, hdr, fallback);

    /// <summary>The Android box as its player measures it: one hardware decoder per codec, 5.1 out over HDMI.</summary>
    static readonly PlaybackDevice measured = new PlaybackDevice("Navi (box)",
        new[] { "h264", "hevc", "vp9" }, new[] { "aac", "mp3", "ac3", "eac3" }, new[] { "mkv", "mp4", "ts" },
        3840, 2160, hdr: new[] { "hdr10" }, maxAudioChannels: 6,
        video: new[]
        {
            new VideoCodecCaps("h264", 1920, 1088, tenBit: false, profiles: new[] { "high", "main", "baseline" }, level: 42),
            new VideoCodecCaps("hevc", 3840, 2160, tenBit: true, hdr: new[] { "hdr10", "hlg" }, profiles: new[] { "main", "main 10" }, level: 153),
            new VideoCodecCaps("vp9", 3840, 2160, tenBit: false),
        });

    static void Run()
    {
        // directPlayProfilesIntersectContainerAndBox
        {
            var mkv = Direct(profile, "mkv,matroska");
            Eq("Video", mkv.Str("Type"), "jfplay direct: type");
            Eq("h264,hevc,mpeg2video,vp9", mkv.Str("VideoCodec"), "jfplay direct mkv: video");
            // The box's MKV reader has no AC3/E-AC3: those MKVs are remuxed into HLS (the TS reader takes them).
            Eq("aac,flac,mp3,opus,vorbis", mkv.Str("AudioCodec"), "jfplay direct mkv: audio");
            var ts = Direct(profile, "ts,mpegts,m2ts");
            True(ts.Str("AudioCodec").Split(',').Contains("ac3") && ts.Str("AudioCodec").Split(',').Contains("eac3"), "jfplay direct ts: dolby");
            var webm = Direct(profile, "webm");
            Eq("vp9", webm.Str("VideoCodec"), "jfplay direct webm: video");
            Eq("opus,vorbis", webm.Str("AudioCodec"), "jfplay direct webm: audio");
            var mp4 = Direct(profile, "mp4");
            Eq("h264,hevc,mpeg2video,vp9", mp4.Str("VideoCodec"), "jfplay direct mp4: video");
            True(!mp4.Str("AudioCodec").Contains("vorbis"), "jfplay direct mp4: no vorbis");
            Eq("h264,hevc,mpeg2video", ts.Str("VideoCodec"), "jfplay direct ts: video");
            Eq(6, profile.Arr("DirectPlayProfiles").Count, "jfplay direct: six containers");
        }
        // hlsTranscodingProfile
        {
            var t = profile.Objs("TranscodingProfiles").Single();
            Eq("ts", t.Str("Container"), "jfplay hls: container");
            Eq("hls", t.Str("Protocol"), "jfplay hls: protocol");
            Eq("Video", t.Str("Type"), "jfplay hls: type");
            Eq("Streaming", t.Str("Context"), "jfplay hls: context");
            Eq("h264", t.Str("VideoCodec"), "jfplay hls: video");
            Eq("aac,ac3,eac3,mp3", t.Str("AudioCodec"), "jfplay hls: audio");
            Eq("2", t.Str("MaxAudioChannels"), "jfplay hls: channels");
            True(t.Bool("BreakOnNonKeyFrames"), "jfplay hls: break on non-key frames");
            // Opened by plugins.jellyfin.hlsVideoCodecs.
            Eq("h264,hevc", Rt(JfPlayback.DeviceProfile(BoxDevice, new[] { "h264", "hevc" })).Objs("TranscodingProfiles")[0].Str("VideoCodec"), "jfplay hls: hevc opened");
            // A codec the box lacks never goes into the stream.
            Eq("h264", Rt(JfPlayback.DeviceProfile(BoxDevice, new[] { "av1", "h264" })).Objs("TranscodingProfiles")[0].Str("VideoCodec"), "jfplay hls: no av1");
        }
        // codecLimits
        {
            var hevc = Codec(profile, "hevc");
            Eq("Video", hevc.Str("Type"), "jfplay limits: type");
            Eq("3840", Cond(hevc, "Width").Str("Value"), "jfplay limits: width");
            Eq("LessThanEqual", Cond(hevc, "Width").Str("Condition"), "jfplay limits: at most");
            Eq("2160", Cond(hevc, "Height").Str("Value"), "jfplay limits: height");
            Eq("10", Cond(hevc, "VideoBitDepth").Str("Value"), "jfplay limits: 10-bit");
            True(!Cond(hevc, "Width").Bool("IsRequired", true), "jfplay limits: not required");
            var ranges = Cond(hevc, "VideoRangeType");
            Eq("EqualsAny", ranges.Str("Condition"), "jfplay limits: ranges any");
            var r = ranges.Str("Value").Split('|');
            True(new[] { "SDR", "HDR10", "HDR10Plus", "HLG", "DOVIWithHDR10", "DOVIWithHLG", "DOVIWithSDR" }.All(r.Contains), "jfplay limits: ranges");
            // No Dolby Vision decoder: profile 5 (no fallback layer) and dual-layer files go to the server.
            True(!r.Contains("DOVI") && !r.Contains("DOVIWithEL"), "jfplay limits: no Dolby Vision");
            var h264 = Codec(profile, "h264");
            Eq("8", Cond(h264, "VideoBitDepth").Str("Value"), "jfplay limits: h264 8-bit");
            Eq("SDR", Cond(h264, "VideoRangeType").Str("Value"), "jfplay limits: h264 SDR");
        }
        // sdrBoxGetsSdrOnly
        {
            var sdr = new PlaybackDevice("SDR", new[] { "h264", "hevc" }, new[] { "aac" }, new[] { "mkv" }, 1920, 1080);
            var p = Rt(JfPlayback.DeviceProfile(sdr));
            var hevc = Codec(p, "hevc");
            Eq("SDR|DOVIWithSDR", Cond(hevc, "VideoRangeType").Str("Value"), "jfplay sdr: ranges");
            Eq("1920", Cond(hevc, "Width").Str("Value"), "jfplay sdr: width");
            Eq(1, p.Arr("DirectPlayProfiles").Count, "jfplay sdr: one container");
        }
        // subtitlesExternalSrtOrBurnIn
        {
            var subs = profile.Objs("SubtitleProfiles");
            Eq("srt", subs[0].Str("Format"), "jfplay subs: srt first");
            Eq("External", subs[0].Str("Method"), "jfplay subs: external");
            Eq("Encode", subs.Single(s => s.Str("Format") == "pgssub").Str("Method"), "jfplay subs: pgs burnt in");
            Eq("Encode", subs.Single(s => s.Str("Format") == "dvdsub").Str("Method"), "jfplay subs: dvd burnt in");
            Eq(60_000_000, profile.Int("MaxStaticBitrate"), "jfplay: static bit rate");
            Eq(60_000_000, profile.Int("MaxStreamingBitrate"), "jfplay: streaming bit rate");
        }
        // playbackInfoBody
        {
            var b = Rt(JfPlayback.PlaybackInfoBody(USER, BoxDevice, profile, 23_400_000_000L, 2, -1));
            Eq(USER, b.Str("UserId"), "jfplay body: user");
            Eq(23_400_000_000L, b.Long("StartTimeTicks"), "jfplay body: start");
            Eq(2, b.Int("AudioStreamIndex"), "jfplay body: audio");
            Eq(-1, b.Int("SubtitleStreamIndex"), "jfplay body: subtitles off");
            Eq(2, b.Int("MaxAudioChannels"), "jfplay body: channels");
            Eq(60_000_000, b.Int("MaxStreamingBitrate"), "jfplay body: bit rate");
            True(b.Bool("EnableDirectPlay"), "jfplay body: direct play");
            True(b.Bool("EnableTranscoding"), "jfplay body: transcoding");
            True(b.ContainsKey("DeviceProfile"), "jfplay body: profile");
            var server = Rt(JfPlayback.PlaybackInfoBody(USER, BoxDevice, profile, 0, null, null));
            True(!server.ContainsKey("AudioStreamIndex") && !server.ContainsKey("SubtitleStreamIndex"), "jfplay body: the server's tracks");
        }
        // aFallbackTurnsOffDirectPlayThenEveryCopy
        {
            var switches = new[] { "EnableDirectPlay", "EnableDirectStream", "AllowVideoStreamCopy", "AllowAudioStreamCopy" };
            var normal = Rt(JfPlayback.PlaybackInfoBody(USER, BoxDevice, profile, 0, 1, -1));
            foreach (var k in switches.Append("EnableTranscoding")) True(normal.Bool(k), "jfplay ladder normal: " + k);
            // First a server stream that copies what fits (a remux into HLS) …
            var remux = Rt(JfPlayback.PlaybackInfoBody(USER, BoxDevice, profile, 23_400_000_000L, 1, 3, PlaybackFallback.Remux));
            True(!remux.Bool("EnableDirectPlay", true) && !remux.Bool("EnableDirectStream", true), "jfplay ladder remux: no direct");
            True(remux.Bool("AllowVideoStreamCopy") && remux.Bool("AllowAudioStreamCopy") && remux.Bool("EnableTranscoding"), "jfplay ladder remux: copies");
            // … at the same place, with the same tracks and profile.
            Eq(23_400_000_000L, remux.Long("StartTimeTicks"), "jfplay ladder remux: place");
            Eq(1, remux.Int("AudioStreamIndex"), "jfplay ladder remux: audio");
            Eq(3, remux.Int("SubtitleStreamIndex"), "jfplay ladder remux: subtitle");
            Eq(Navi.Core.Json.Write(profile), Navi.Core.Json.Write(remux["DeviceProfile"]), "jfplay ladder remux: profile");
            // … then everything encoded.
            var encode = Rt(JfPlayback.PlaybackInfoBody(USER, BoxDevice, profile, 0, 1, 3, PlaybackFallback.Transcode));
            foreach (var k in switches) True(!encode.Bool(k, true), "jfplay ladder transcode: no " + k);
            True(encode.Bool("EnableTranscoding"), "jfplay ladder transcode: transcoding");
        }
        // aFallbackTakesOnlyTheServersStream: a server that still offers the file after EnableDirectPlay=false is not believed.
        {
            var info = FixtureJson("playbackinfo_directplay.json");
            var ms = info.Objs("MediaSources")[0];
            ms["TranscodingUrl"] = "/videos/a0000000000000000000000000000001/master.m3u8?MediaSourceId=a0000000000000000000000000000001" +
                "&VideoCodec=h264&AudioCodec=ac3,eac3&ApiKey=not-a-real-token";
            var movie = Item("items_movies.json", 0);
            PlaybackSource Play(PlaybackFallback f) =>
                JfPlayback.Source(info, movie, BASE, DEVICE, new Dictionary<string, string>(), 0, null, null, new MediaSegment[0], null, false, fallback: f);
            Eq(PlayMethod.DirectPlay, Play(PlaybackFallback.None).Method, "jfplay fallback: direct first");
            var remux = Play(PlaybackFallback.Remux);
            // No reason named: Navi cannot tell a copy from an encode, so it counts as a transcode.
            Eq(PlayMethod.Transcode, remux.Method, "jfplay fallback: a transcode");
            True(remux.Url.StartsWith(BASE + "/videos/a0000000000000000000000000000001/master.m3u8?", System.StringComparison.Ordinal), "jfplay fallback: the server's URL");
            True(!remux.Url.Contains("StreamCopy"), "jfplay fallback: copies as the server says");
            True(!remux.Url.Contains("ApiKey"), "jfplay fallback: no token");
            // The last step says "copy nothing" itself; a server that said it already keeps its URL.
            True(Play(PlaybackFallback.Transcode).Url.EndsWith("&AudioCodec=ac3,eac3&allowVideoStreamCopy=false&allowAudioStreamCopy=false", System.StringComparison.Ordinal),
                "jfplay fallback: copy nothing");
            ms["TranscodingUrl"] = ms.Str("TranscodingUrl") + "&allowVideoStreamCopy=false&allowAudioStreamCopy=false";
            Eq(1, Regex.Matches(Play(PlaybackFallback.Transcode).Url, "allowVideoStreamCopy").Count, "jfplay fallback: said once");
            // Without a server stream there is nothing to fall back to.
            ms.Remove("TranscodingUrl");
            Eq(null, Play(PlaybackFallback.Remux), "jfplay fallback: nothing to fall back to");
            Eq(PlayMethod.DirectPlay, Play(PlaybackFallback.None).Method, "jfplay fallback: still direct without one");
        }
        // aRemuxStaysARemuxAfterAFallback
        {
            var s = Src("playbackinfo_remux.json", Item("items_movies.json", 1), fallback: PlaybackFallback.Remux);
            Eq(PlayMethod.DirectStream, s.Method, "jfplay remux after fallback: remux");
            Eq("ContainerNotSupported", Join(JfPlayback.TranscodeReasons(s.Url)), "jfplay remux: reason");
            Eq("VideoRangeTypeNotSupported,AudioCodecNotSupported,SubtitleCodecNotSupported",
                Join(JfPlayback.TranscodeReasons(FixtureJson("playbackinfo_transcode.json").Objs("MediaSources")[0].Str("TranscodingUrl"))), "jfplay transcode: reasons");
            Eq(0, JfPlayback.TranscodeReasons("http://h/master.m3u8?VideoCodec=h264").Count, "jfplay: no reasons");
        }
        // directPlay
        {
            var movie = Item("items_movies.json", 0);
            var headers = new Dictionary<string, string> { ["Authorization"] = "MediaBrowser Token=\"x\"" };
            var segs = new[] { new MediaSegment("intro", 0, 1000) };
            var s = JfPlayback.Source(FixtureJson("playbackinfo_directplay.json"), movie, BASE, DEVICE, headers, 1_000L, null, null, segs, null, tokenInUrl: false);
            Eq(PlayMethod.DirectPlay, s.Method, "jfplay direct: method");
            var r = new Req("GET", s.Url);
            Eq("/Videos/a0000000000000000000000000000001/stream", r.Path, "jfplay direct: path");
            Eq("true", r.Param("static"), "jfplay direct: static");
            Eq("a0000000000000000000000000000001", r.Param("mediaSourceId"), "jfplay direct: media source");
            Eq("9f8e7d6c5b4a39281706f5e4d3c2b1a0", r.Param("playSessionId"), "jfplay direct: session");
            Eq(DEVICE, r.Param("deviceId"), "jfplay direct: device");
            Eq("5f2c0a9e1b7d4c3a8e6f0b1d2c3a4e5f", r.Param("tag"), "jfplay direct: tag");
            Eq(headers, s.Headers, "jfplay direct: headers");
            Eq(1_000L, s.StartMs, "jfplay direct: start");
            Eq(9_360_000L, s.DurationMs, "jfplay direct: duration");
            Eq("Das Leuchtfeuer", s.Title, "jfplay direct: title");
            Eq("9f8e7d6c5b4a39281706f5e4d3c2b1a0", s.SessionId, "jfplay direct: session id");
            Eq("a0000000000000000000000000000001", s.MediaSourceId, "jfplay direct: media source id");
            Eq("1,2", Join(s.AudioTracks.Select(t => t.Index)), "jfplay direct: audio tracks");
            Eq("Deutsch - Dolby Digital - 5.1 - Standard", s.AudioTracks[0].Label, "jfplay direct: audio label");
            Eq("ger", s.AudioTracks[0].Language, "jfplay direct: audio language");
            True(s.AudioTracks[0].IsDefault, "jfplay direct: audio default");
            Eq(1, s.AudioIndex, "jfplay direct: audio chosen");
            Eq(-1, s.SubtitleIndex, "jfplay direct: subtitles off");
            Eq("3,4,5", Join(s.SubtitleTracks.Select(t => t.Index)), "jfplay direct: subtitle tracks");
            // Text tracks (embedded and external) as SRT without a token; the picture track only by burn-in.
            Eq("3,5", Join(s.Subtitles.Keys.OrderBy(k => k)), "jfplay direct: text subtitles");
            Eq($"{BASE}/Videos/a0000000000000000000000000000001/a0000000000000000000000000000001/Subtitles/3/Stream.srt", s.Subtitles[3], "jfplay direct: SRT URL");
            True(!s.Subtitles.Values.Any(u => u.Contains("ApiKey")), "jfplay direct: no token in subtitles");
            Eq(segs, s.Segments, "jfplay direct: segments");
            True(s.Image != null, "jfplay direct: image");
        }
        // transcodeUsesTheServersHlsUrlWithoutToken
        {
            var ep = Item("episodes.json", 1);
            var next = Item("episodes.json", 2);
            var info = FixtureJson("playbackinfo_transcode.json");
            var s = JfPlayback.Source(info, ep, BASE, DEVICE, new Dictionary<string, string>(), 734_400L, null, 2, new MediaSegment[0], next, tokenInUrl: false);
            Eq(PlayMethod.Transcode, s.Method, "jfplay hls: transcode");
            True(s.Url.StartsWith(BASE + "/videos/d0000000000000000000000000000102/master.m3u8?DeviceId=", System.StringComparison.Ordinal), "jfplay hls: URL");
            True(!s.Url.Contains("ApiKey") && !s.Url.Contains("not-a-real-token"), "jfplay hls: no token");
            True(s.Url.Contains("&PlaySessionId=55aa66bb77cc88dd99ee00ff11223344&SubtitleStreamIndex=2&"), "jfplay hls: the rest kept in order");
            Eq(2, s.SubtitleIndex, "jfplay hls: subtitle");
            Eq(0, s.Subtitles.Count, "jfplay hls: no text subtitles");
            Eq("Nebelhorn", s.Title, "jfplay hls: episode title");
            Eq("Hafenstadt", s.Subtitle, "jfplay hls: series");
            Eq(next, s.Next, "jfplay hls: next");
            Eq(3_060_000L, s.DurationMs, "jfplay hls: duration");
            // The escape hatch keeps the server's URL as it is.
            var kept = JfPlayback.Source(info, ep, BASE, DEVICE, new Dictionary<string, string>(), 0, null, null, new MediaSegment[0], null, tokenInUrl: true);
            True(kept.Url.Contains("ApiKey=not-a-real-token"), "jfplay hls: token kept when asked");
            // Server default subtitle (forced track 2) when the person chose none.
            Eq(2, kept.SubtitleIndex, "jfplay hls: server default subtitle");
        }
        // containerOnlyIsARemux
        {
            var s = Src("playbackinfo_remux.json", Item("items_movies.json", 1));
            Eq(PlayMethod.DirectStream, s.Method, "jfplay container only: remux");
            True(!s.Url.Contains("api_key"), "jfplay container only: no token");
            True(s.Url.EndsWith("&TranscodeReasons=ContainerNotSupported", System.StringComparison.Ordinal), "jfplay container only: reason last");
        }
        // directStreamWithoutDirectPlay
        {
            var info = FixtureJson("playbackinfo_directplay.json");
            info.Objs("MediaSources")[0]["SupportsDirectPlay"] = false;
            var s = JfPlayback.Source(info, Item("items_movies.json", 0), BASE, DEVICE, new Dictionary<string, string>(), 0, null, null, new MediaSegment[0], null, false);
            Eq(PlayMethod.DirectStream, s.Method, "jfplay direct stream: method");
            True(s.Url.Contains("/stream?static=true"), "jfplay direct stream: the file");
        }
        // noCompatibleStream
        {
            Eq(null, Src("playbackinfo_error.json", Item("items_movies.json", 0)), "jfplay: no compatible stream");
            var none = FixtureJson("playbackinfo_directplay.json");
            var ms = none.Objs("MediaSources")[0];
            ms["SupportsDirectPlay"] = false;
            ms["SupportsDirectStream"] = false;
            Eq(null, JfPlayback.Source(none, Item("items_movies.json", 0), BASE, DEVICE, new Dictionary<string, string>(), 0, null, null, new MediaSegment[0], null, false),
                "jfplay: nothing offered");
        }
        // withoutToken
        Eq("http://h/a?b=1&c=2", JfPlayback.WithoutToken("http://h/a?b=1&ApiKey=x&c=2"), "jfplay without token: middle");
        Eq("http://h/a?b=1", JfPlayback.WithoutToken("http://h/a?b=1&api_key=x"), "jfplay without token: last");
        Eq("http://h/a", JfPlayback.WithoutToken("http://h/a?API_KEY=x"), "jfplay without token: only");
        Eq("http://h/a", JfPlayback.WithoutToken("http://h/a"), "jfplay without token: none");
        // reports
        {
            var src = Src("playbackinfo_directplay.json", Item("items_movies.json", 0), 2, 3);
            var (startPath, start0) = JfPlayback.Report(new PlaybackReport(PlaybackEvent.Start, src, 1_500L, paused: false));
            var start = Rt(start0);
            Eq("/Sessions/Playing", startPath, "jfplay report start: path");
            Eq("a0000000000000000000000000000001", start.Str("ItemId"), "jfplay report: item");
            Eq("a0000000000000000000000000000001", start.Str("MediaSourceId"), "jfplay report: media source");
            Eq("9f8e7d6c5b4a39281706f5e4d3c2b1a0", start.Str("PlaySessionId"), "jfplay report: session");
            Eq(15_000_000L, start.Long("PositionTicks"), "jfplay report: position");
            Eq("DirectPlay", start.Str("PlayMethod"), "jfplay report: method");
            Eq(2, start.Int("AudioStreamIndex"), "jfplay report: audio");
            Eq(3, start.Int("SubtitleStreamIndex"), "jfplay report: subtitle");
            True(!start.Bool("IsPaused", true), "jfplay report: playing");
            True(start.Bool("CanSeek"), "jfplay report: can seek");
            var (pausePath, pause) = JfPlayback.Report(new PlaybackReport(PlaybackEvent.Pause, src, 60_000L, paused: false));
            Eq("/Sessions/Playing/Progress", pausePath, "jfplay report pause: path");
            True((bool)pause["IsPaused"], "jfplay report pause: paused");
            True((bool)JfPlayback.Report(new PlaybackReport(PlaybackEvent.Progress, src, 70_000L, paused: true)).Body["IsPaused"], "jfplay report progress: paused");
            True(!(bool)JfPlayback.Report(new PlaybackReport(PlaybackEvent.Resume, src, 70_000L, paused: true)).Body["IsPaused"], "jfplay report resume: playing");
            var (stopPath, stop0) = JfPlayback.Report(new PlaybackReport(PlaybackEvent.Stop, src, 9_000_000L, paused: false));
            var stop = Rt(stop0);
            Eq("/Sessions/Playing/Stopped", stopPath, "jfplay report stop: path");
            Eq(90_000_000_000L, stop.Long("PositionTicks"), "jfplay report stop: position");
            True(!stop.Bool("Failed", true), "jfplay report stop: not failed");
            True(!stop.ContainsKey("PlayMethod") && !stop.ContainsKey("AudioStreamIndex"), "jfplay report stop: short");
            // A stop after a playback error tells the server to leave the play state alone.
            True((bool)JfPlayback.Report(new PlaybackReport(PlaybackEvent.Stop, src, 0L, paused: false, failed: true)).Body["Failed"], "jfplay report: failed");
        }
        // reportsTheTracksThePlayerSwitchedTo
        {
            var src = Src("playbackinfo_directplay.json", Item("items_movies.json", 0));
            // As resolved: the server's default audio, no subtitles.
            var resolved = Rt(JfPlayback.Report(new PlaybackReport(PlaybackEvent.Progress, src, 10_000L, false)).Body);
            Eq(1, resolved.Int("AudioStreamIndex"), "jfplay switched: resolved audio");
            Eq(-1, resolved.Int("SubtitleStreamIndex"), "jfplay switched: resolved no subtitles");
            // Switched locally in the direct-played file: English audio, the German SRT.
            var switched = Rt(JfPlayback.Report(new PlaybackReport(PlaybackEvent.Progress, src, 20_000L, false, audioIndex: 2, subtitleIndex: 3)).Body);
            Eq(2, switched.Int("AudioStreamIndex"), "jfplay switched: audio");
            Eq(3, switched.Int("SubtitleStreamIndex"), "jfplay switched: subtitle");
            // Subtitles switched off again.
            var withSub = Src("playbackinfo_directplay.json", Item("items_movies.json", 0), null, 3);
            var off = Rt(JfPlayback.Report(new PlaybackReport(PlaybackEvent.Pause, withSub, 30_000L, true, subtitleIndex: -1)).Body);
            Eq(-1, off.Int("SubtitleStreamIndex"), "jfplay switched: off");
            Eq(1, off.Int("AudioStreamIndex"), "jfplay switched: audio as resolved");
            var (stopPath, stop) = JfPlayback.Report(new PlaybackReport(PlaybackEvent.Stop, src, 40_000L, false, audioIndex: 2, subtitleIndex: 3));
            Eq("/Sessions/Playing/Stopped", stopPath, "jfplay switched: stop");
            True(!stop.ContainsKey("SubtitleStreamIndex"), "jfplay switched: stop without tracks");
        }
        // perCodecLimitsFromTheDecoders
        {
            var p = Rt(JfPlayback.DeviceProfile(measured));
            var h264 = Codec(p, "h264");
            Eq("1920", Cond(h264, "Width").Str("Value"), "jfplay decoders h264: width");
            Eq("1088", Cond(h264, "Height").Str("Value"), "jfplay decoders h264: height");
            Eq("8", Cond(h264, "VideoBitDepth").Str("Value"), "jfplay decoders h264: 8-bit");
            Eq("baseline|high|main", Cond(h264, "VideoProfile").Str("Value"), "jfplay decoders h264: profiles");
            Eq("EqualsAny", Cond(h264, "VideoProfile").Str("Condition"), "jfplay decoders h264: any profile");
            Eq("42", Cond(h264, "VideoLevel").Str("Value"), "jfplay decoders h264: level");
            var hevc = Codec(p, "hevc");
            Eq("3840", Cond(hevc, "Width").Str("Value"), "jfplay decoders hevc: width");
            Eq("10", Cond(hevc, "VideoBitDepth").Str("Value"), "jfplay decoders hevc: 10-bit");
            Eq("main|main 10", Cond(hevc, "VideoProfile").Str("Value"), "jfplay decoders hevc: profiles");
            Eq("153", Cond(hevc, "VideoLevel").Str("Value"), "jfplay decoders hevc: level");
            // The decoder knows HLG, the display does not: HDR10 only.
            var ranges = Cond(hevc, "VideoRangeType").Str("Value").Split('|');
            True(ranges.Contains("HDR10") && !ranges.Contains("HLG"), "jfplay decoders hevc: the display's HDR");
            // VP9: 8-bit decoder, no HDR named for it, no level condition (Jellyfin's VP9 levels are not the platform's).
            var vp9 = Codec(p, "vp9");
            Eq("8", Cond(vp9, "VideoBitDepth").Str("Value"), "jfplay decoders vp9: 8-bit");
            Eq("SDR", Cond(vp9, "VideoRangeType").Str("Value"), "jfplay decoders vp9: SDR");
            True(!vp9.Objs("Conditions").Any(c => c.Str("Property") == "VideoLevel"), "jfplay decoders vp9: no level");
            // Without measurements per codec: the device-wide limits as before.
            True(hevc.Arr("Conditions").Count > 0, "jfplay decoders: conditions");
            True(!profile.Objs("CodecProfiles").Any(o => o.Objs("Conditions").Any(c => c.Str("Property") == "VideoProfile")), "jfplay: no profiles without decoders");
        }
        // fiveOneOutputTranscodesAudioToAc3
        {
            var t = Rt(JfPlayback.DeviceProfile(measured)).Objs("TranscodingProfiles")[0];
            Eq("ac3,eac3,aac,mp3", t.Str("AudioCodec"), "jfplay 5.1: AC3 first");
            Eq("6", t.Str("MaxAudioChannels"), "jfplay 5.1: channels");
            // Stereo out: AAC first, as before.
            Eq("aac,ac3,eac3,mp3", profile.Objs("TranscodingProfiles")[0].Str("AudioCodec"), "jfplay stereo: AAC first");
        }
        // assAndSsaGoOutAsTextNotBurntIn
        Eq("srt,ass,ssa", Join(profile.Objs("SubtitleProfiles").Where(s => s.Str("Method") == "External").Select(s => s.Str("Format"))), "jfplay: ASS and SSA as text");
        // hdrAsItReachesTheBox
        {
            var hdr10 = new[] { "hdr10" };
            Eq("hdr10", JfPlayback.HdrOf("HDR10", hdr10), "jfplay hdr: HDR10");
            Eq("hdr10", JfPlayback.HdrOf("HDR10Plus", hdr10), "jfplay hdr: HDR10+ as HDR10");
            Eq("hdr10plus", JfPlayback.HdrOf("HDR10Plus", new[] { "hdr10", "hdr10plus" }), "jfplay hdr: HDR10+");
            Eq("hlg", JfPlayback.HdrOf("HLG", new string[0]), "jfplay hdr: HLG");
            // Dolby Vision without a DV decoder plays its base layer.
            Eq("hdr10", JfPlayback.HdrOf("DOVIWithHDR10Plus", hdr10), "jfplay hdr: DV base layer");
            Eq("dovi", JfPlayback.HdrOf("DOVIWithHDR10", new[] { "hdr10", "dovi" }), "jfplay hdr: DV");
            Eq(null, JfPlayback.HdrOf("DOVIWithSDR", hdr10), "jfplay hdr: DV on SDR");
            Eq(null, JfPlayback.HdrOf("SDR", hdr10), "jfplay hdr: SDR");
            Eq(null, JfPlayback.HdrOf(null, hdr10), "jfplay hdr: unknown");
        }
        // streamFactsOfADirectPlay
        {
            var s = Src("playbackinfo_directplay.json", Item("items_movies.json", 0), hdr: new[] { "hdr10" });
            Eq(3840, s.Width, "jfplay facts direct: width");
            Eq(2160, s.Height, "jfplay facts direct: height");
            Near(23.976025, s.FrameRate, 0.0001, "jfplay facts direct: frame rate");
            Eq("hdr10", s.Hdr, "jfplay facts direct: hdr");
            Eq(MediaKind.Movie, s.Kind, "jfplay facts direct: kind");
            Eq("Das Leuchtfeuer", s.Title, "jfplay facts direct: title");
            Eq("2021", s.Subtitle, "jfplay facts direct: year");
            Eq(null, s.SeriesName, "jfplay facts direct: no series");
        }
        // streamFactsOfAnEncodedVideo: Dolby Vision + burn-in, encoded to H.264 SDR, scaled into MaxWidth, the frame rate capped.
        {
            var info = FixtureJson("playbackinfo_transcode.json");
            var ms = info.Objs("MediaSources")[0];
            ms.Objs("MediaStreams")[0]["RealFrameRate"] = 50.0;
            ms["TranscodingUrl"] = ms.Str("TranscodingUrl") + "&MaxWidth=1280";
            var s = JfPlayback.Source(info, Item("episodes.json", 1), BASE, DEVICE, new Dictionary<string, string>(), 0, null, null, new MediaSegment[0], null, false,
                new[] { "hdr10" });
            Eq(1280, s.Width, "jfplay facts encoded: width");
            Eq(720, s.Height, "jfplay facts encoded: height");
            Near(23.976025, s.FrameRate, 0.0001, "jfplay facts encoded: frame rate capped");
            Eq(null, s.Hdr, "jfplay facts encoded: SDR");
            Eq(MediaKind.Episode, s.Kind, "jfplay facts encoded: kind");
            Eq("Hafenstadt", s.SeriesName, "jfplay facts encoded: series");
            Eq(1, s.SeasonNumber, "jfplay facts encoded: season");
            Eq(2, s.EpisodeNumber, "jfplay facts encoded: episode");
        }
        // audioOnlyTranscodeKeepsTheVideo
        {
            var info = FixtureJson("playbackinfo_remux.json");
            var ms = info.Objs("MediaSources")[0];
            ms["TranscodingUrl"] = ms.Str("TranscodingUrl").Replace("TranscodeReasons=ContainerNotSupported", "TranscodeReasons=AudioCodecNotSupported");
            var s = JfPlayback.Source(info, Item("items_movies.json", 1), BASE, DEVICE, new Dictionary<string, string>(), 0, null, null, new MediaSegment[0], null, false);
            Eq(PlayMethod.Transcode, s.Method, "jfplay audio only: transcode");
            True(JfPlayback.VideoCopied(ms.Objs("MediaStreams")[0], s.Method, s.Url), "jfplay audio only: video copied");
            Eq(1280, s.Width, "jfplay audio only: width");
            Eq(720, s.Height, "jfplay audio only: height");
        }
        // textTwinOfAPictureDefault
        {
            var info = FixtureJson("playbackinfo_directplay.json");
            var ms = info.Objs("MediaSources")[0];
            // Default = the English PGS (4); the German SRT (3) is no twin.
            ms["DefaultSubtitleStreamIndex"] = 4.0;
            Eq(null, JfPlayback.TextAlternative(info), "jfplay twin: none in another language");
            // An English SRT is.
            ms.Objs("MediaStreams")[3]["Language"] = "eng";
            Eq(3, JfPlayback.TextAlternative(info), "jfplay twin: same language");
            // A forced picture subtitle needs a forced text twin.
            ms.Objs("MediaStreams")[4]["IsForced"] = true;
            Eq(null, JfPlayback.TextAlternative(info), "jfplay twin: forced needs forced");
            // A text default needs no twin; none at all neither.
            ms["DefaultSubtitleStreamIndex"] = 3.0;
            Eq(null, JfPlayback.TextAlternative(info), "jfplay twin: text default");
            ms["DefaultSubtitleStreamIndex"] = -1.0;
            Eq(null, JfPlayback.TextAlternative(info), "jfplay twin: no default");
        }

        // ---- JfPlayerMenuTest: what the player's menu reads from a resolved stream ----

        // trackFacts
        {
            var s = Src("playbackinfo_directplay.json", Item("items_movies.json", 0));
            var de = s.AudioTracks[0];
            Eq("ac3", de.Codec, "jfmenu tracks: codec");
            Eq(6, de.Channels, "jfmenu tracks: channels");
            Eq("ger", de.Language, "jfmenu tracks: language");
            Eq(2, s.AudioTracks[1].Channels, "jfmenu tracks: stereo");
            MediaTrack srt = s.SubtitleTracks[0], pgs = s.SubtitleTracks[1], ext = s.SubtitleTracks[2];
            True(!srt.Picture && !srt.External, "jfmenu tracks: embedded text");
            Eq("subrip", srt.Codec, "jfmenu tracks: srt codec");
            True(pgs.Picture, "jfmenu tracks: picture");
            Eq("pgssub", pgs.Codec, "jfmenu tracks: pgs codec lowercase");
            True(ext.External && !ext.Picture, "jfmenu tracks: external text");
            // A forced picture track of the transcode fixture.
            var tr = Src("playbackinfo_transcode.json", Item("episodes.json", 1));
            True(tr.SubtitleTracks.Single().Forced && tr.SubtitleTracks.Single().Picture, "jfmenu tracks: forced picture");
        }
        // factsOfADirectPlay
        {
            var f = Src("playbackinfo_directplay.json", Item("items_movies.json", 0)).Facts;
            Eq("mkv", f.Container, "jfmenu facts direct: container");
            Eq(12_000_000L, f.Bitrate, "jfmenu facts direct: bit rate");
            Eq("hevc", f.VideoCodec, "jfmenu facts direct: video");
            Eq("Main 10", f.VideoProfile, "jfmenu facts direct: profile");
            Eq(10, f.VideoBitDepth, "jfmenu facts direct: bit depth");
            Eq("HDR10", f.VideoRange, "jfmenu facts direct: range");
            Eq(3840, f.SourceWidth, "jfmenu facts direct: width");
            Near(23.976025, f.SourceFrameRate, 0.001, "jfmenu facts direct: frame rate");
            Eq(null, f.OutContainer, "jfmenu facts direct: no out container");
            Eq(null, f.OutVideoCodec, "jfmenu facts direct: video copied");
            Eq(null, f.OutAudioCodec, "jfmenu facts direct: audio copied");
            Eq(0L, f.OutBitrate, "jfmenu facts direct: no out bit rate");
            Eq(0, f.Reasons.Count, "jfmenu facts direct: no reasons");
        }
        // factsOfATranscode
        {
            var s = Src("playbackinfo_transcode.json", Item("episodes.json", 1), null, 2);
            var f = s.Facts;
            Eq(PlayMethod.Transcode, s.Method, "jfmenu facts transcode: method");
            Eq("ts", f.OutContainer, "jfmenu facts transcode: container");
            // The video is encoded (Dolby Vision with EL, a burnt-in subtitle); DTS is not among the stream's audio: AAC.
            Eq("h264", f.OutVideoCodec, "jfmenu facts transcode: video");
            Eq("aac", f.OutAudioCodec, "jfmenu facts transcode: audio");
            Eq(2, f.OutAudioChannels, "jfmenu facts transcode: channels");
            Eq(59_616_000L + 384_000L, f.OutBitrate, "jfmenu facts transcode: bit rate");
            Eq(Join(new[] { TranscodeReason.VideoRange, TranscodeReason.AudioCodec, TranscodeReason.Subtitle }.OrderBy(x => x)),
                Join(f.Reasons.OrderBy(x => x)), "jfmenu facts transcode: reasons");
        }
        // factsOfARemux
        {
            var s = Src("playbackinfo_remux.json", Item("items_movies.json", 1));
            Eq(PlayMethod.DirectStream, s.Method, "jfmenu facts remux: method");
            Eq(TranscodeReason.Container, s.Facts.Reasons.Single(), "jfmenu facts remux: container");
            Eq(null, s.Facts.OutVideoCodec, "jfmenu facts remux: video copied");
            Eq(0L, s.Facts.OutBitrate, "jfmenu facts remux: no bit rate");
        }
        // chaptersSeriesAndSeason
        {
            var o = FixtureJson("episodes.json").Objs("Items")[1];
            o["Chapters"] = new List<object>
            {
                new Dictionary<string, object> { ["StartPositionTicks"] = 0.0, ["Name"] = "Anfang", ["ImageTag"] = "abc" },
                new Dictionary<string, object> { ["StartPositionTicks"] = 6_000_000_000.0 },
            };
            var ep = JfItem.From(o, BASE);
            Eq(2, ep.Chapters.Count, "jfmenu chapters: count");
            Eq("Anfang", ep.Chapters[0].Name, "jfmenu chapters: name");
            Eq($"{BASE}/Items/{ep.Id}/Images/Chapter/0?maxWidth=400&quality=80&tag=abc", ep.Chapters[0].Image, "jfmenu chapters: still");
            Eq(600_000L, ep.Chapters[1].StartMs, "jfmenu chapters: start");
            Eq(null, ep.Chapters[1].Image, "jfmenu chapters: no still");
            var s = Src("playbackinfo_transcode.json", ep);
            Eq(2, s.Chapters.Count, "jfmenu chapters: in the stream");
            Eq(ep.SeriesId, s.SeriesId, "jfmenu: series");
            Eq(ep.SeasonId, s.SeasonId, "jfmenu: season");
            // Card lists never ask for chapters.
            Eq(0, Item("items_movies.json", 0).Chapters.Count, "jfmenu chapters: none on cards");
        }
        // deviceWithALowerBitrate
        {
            var d = BoxDevice.WithMaxBitrate(4_000_000);
            Eq(4_000_000, d.MaxBitrate, "jfmenu quality: bit rate");
            True(new HashSet<string>(d.VideoCodecs).SetEquals(BoxDevice.VideoCodecs), "jfmenu quality: same codecs");
            Eq(4_000_000, Rt(JfPlayback.DeviceProfile(d)).Int("MaxStreamingBitrate"), "jfmenu quality: profile");
            Eq(4_000_000, Rt(JfPlayback.PlaybackInfoBody(USER, d, JfPlayback.DeviceProfile(d), 0, null, null)).Int("MaxStreamingBitrate"), "jfmenu quality: body");
        }

        // ---- Tizen: the TV's own facts (docs/research/player-tizen.md §3) ----

        // theTvsContainerAudioReplacesTheBoxTable: Tizen's MKV takes AC3/E-AC3 (the E-AC3 MKV that the box remuxes plays as
        // it is), Opus only in MKV/WebM, no FLAC in a video container, no DTS anywhere.
        {
            var p = Rt(JfPlayback.DeviceProfile(Q60R));
            Eq("aac,ac3,eac3,mp2,mp3,opus,pcm_s16le,pcm_s24le,vorbis", Direct(p, "mkv,matroska").Str("AudioCodec"), "jfplay tizen mkv: audio");
            Eq("aac,ac3,eac3,mp3,pcm_s16le,pcm_s24le", Direct(p, "mp4").Str("AudioCodec"), "jfplay tizen mp4: no opus");
            True(p.Objs("DirectPlayProfiles").All(o => !o.Str("AudioCodec").Contains("flac") && !o.Str("AudioCodec").Contains("dts")), "jfplay tizen: no flac, no dts");
            Eq("h264,hevc,mpeg2video,vc1,vp9", Direct(p, "mkv,matroska").Str("VideoCodec"), "jfplay tizen mkv: video");
            // The decoders' levels and profiles, HDR10/HDR10+/HLG for HEVC, never Dolby Vision.
            var hevc = Codec(p, "hevc");
            Eq("153", Cond(hevc, "VideoLevel").Str("Value"), "jfplay tizen hevc: level");
            var ranges = Cond(hevc, "VideoRangeType").Str("Value").Split('|');
            True(ranges.Contains("HDR10Plus") && ranges.Contains("HLG") && ranges.Contains("DOVIWithHDR10") && !ranges.Contains("DOVI"), "jfplay tizen hevc: ranges");
            Eq("1920", Cond(Codec(p, "vc1"), "Width").Str("Value"), "jfplay tizen vc1: 1080p");
        }
        // theTvsHlsCodecsH264First: the server encodes to the first; HEVC is only copied.
        {
            var t = Rt(JfPlayback.DeviceProfile(Q60R)).Objs("TranscodingProfiles")[0];
            Eq("h264,hevc", t.Str("VideoCodec"), "jfplay tizen hls: h264 and hevc");
            Eq("ac3,eac3,aac,mp3", t.Str("AudioCodec"), "jfplay tizen hls: 5.1 Dolby");
            var hevcFirst = new PlaybackDevice("x", new[] { "h264", "hevc" }, new[] { "aac" }, new[] { "ts" }, 1920, 1080, hlsVideoCodecs: new[] { "hevc", "h264" });
            Eq("h264,hevc", Join(JfPlayback.HlsVideoOf(hevcFirst)), "jfplay tizen hls: h264 first");
            Eq("h264", Join(JfPlayback.HlsVideoOf(BoxDevice)), "jfplay tizen hls: Android's default");
        }
        // aTvBelowTizen65TakesAtMost32Streams: the container condition jellyfin-web sends; none without a limit.
        {
            var c = Rt(JfPlayback.DeviceProfile(Q60R)).Objs("ContainerProfiles").Single();
            Eq("Video", c.Str("Type"), "jfplay tizen streams: video");
            var n = Cond(c, "NumStreams");
            Eq("LessThanEqual", n.Str("Condition"), "jfplay tizen streams: at most");
            Eq("32", n.Str("Value"), "jfplay tizen streams: 32");
            True(!n.Bool("IsRequired", true), "jfplay tizen streams: not required");
            Eq(0, profile.Arr("ContainerProfiles").Count, "jfplay: no stream limit on the box");
            Eq(32, Q60R.WithMaxBitrate(8_000_000).MaxStreams, "jfplay tizen: the quality keeps the limit");
            // The server's answer to a file with more (measured on 12.4.0): a remux into HLS, worded as the container.
            var info = FixtureJson("playbackinfo_remux.json");
            var ms = info.Objs("MediaSources")[0];
            ms["TranscodingUrl"] = ms.Str("TranscodingUrl").Replace("TranscodeReasons=ContainerNotSupported", "TranscodeReasons=StreamCountExceedsLimit");
            var s = JfPlayback.Source(info, Item("items_movies.json", 1), BASE, DEVICE, new Dictionary<string, string>(), 0, null, null, new MediaSegment[0], null, false);
            Eq(PlayMethod.DirectStream, s.Method, "jfplay tizen streams: a remux");
            Eq(TranscodeReason.Container, s.Facts.Reasons.Single(), "jfplay tizen streams: the container's reason");
            ms["TranscodingUrl"] = ms.Str("TranscodingUrl").Replace("TranscodeReasons=StreamCountExceedsLimit", "TranscodeReasons=StreamCountExceedsLimit,AudioCodecNotSupported");
            Eq(PlayMethod.Transcode, JfPlayback.Source(info, Item("items_movies.json", 1), BASE, DEVICE, new Dictionary<string, string>(), 0, null, null,
                new MediaSegment[0], null, false).Method, "jfplay tizen streams: with another reason a transcode");
        }
        // theFilesUrlCarriesTheTokenOnlyWhenAsked: the static URL with tokenInUrl and a token; never without either.
        {
            var info = FixtureJson("playbackinfo_directplay.json");
            var ms = info.Objs("MediaSources")[0];
            var with = JfPlayback.Choose(ms, "a0000000000000000000000000000001", BASE, DEVICE, "s1", tokenInUrl: true, token: TOKEN).Value;
            True(with.Url.EndsWith("&ApiKey=" + TOKEN, System.StringComparison.Ordinal), "jfplay tizen: token in the file's URL");
            True(!JfPlayback.Choose(ms, "a0000000000000000000000000000001", BASE, DEVICE, "s1", tokenInUrl: false, token: TOKEN).Value.Url.Contains("ApiKey"),
                "jfplay tizen: no token when not asked");
            True(!JfPlayback.Choose(ms, "a0000000000000000000000000000001", BASE, DEVICE, "s1", tokenInUrl: true).Value.Url.Contains("ApiKey"),
                "jfplay tizen: no token without one");
        }
            // trickplayTakesTheNarrowestSetFromTheShownWidth (G3)
        {
            Dictionary<string, object> Set(int w) => new Dictionary<string, object>
            {
                ["Width"] = (double)w, ["Height"] = (double)(w * 9 / 16), ["TileWidth"] = 10.0, ["TileHeight"] = 10.0,
                ["ThumbnailCount"] = 312.0, ["Interval"] = 10_000.0,
            };
            var o = new Dictionary<string, object> { ["ms1"] = new Dictionary<string, object> { ["240"] = Set(240), ["320"] = Set(320), ["640"] = Set(640) } };
            var t = JfPlayback.Trickplay(o, "it1", "ms1", BASE);
            Eq(320, t?.Width ?? 0, "jfplay trickplay: the narrowest set from 320");
            Eq(180, t?.Height ?? 0, "jfplay trickplay: its height");
            Eq(10, t?.Columns ?? 0, "jfplay trickplay: columns");
            Eq(312, t?.Count ?? 0, "jfplay trickplay: count");
            Eq(10_000L, t?.IntervalMs ?? 0, "jfplay trickplay: interval");
            Eq(BASE + "/Videos/it1/Trickplay/320/3.jpg?mediaSourceId=ms1", t?.Url(3), "jfplay trickplay: a tile's address");
            // Only narrower sets: the widest of them; another media source's key: its first set; none or broken: null.
            var narrow = new Dictionary<string, object> { ["ms1"] = new Dictionary<string, object> { ["120"] = Set(120), ["240"] = Set(240) } };
            Eq(240, JfPlayback.Trickplay(narrow, "it1", "ms1", BASE)?.Width ?? 0, "jfplay trickplay: the widest when all are narrower");
            True(JfPlayback.Trickplay(o, "it1", "other", BASE) != null, "jfplay trickplay: another media source's key");
            Eq(null, JfPlayback.Trickplay(null, "it1", "ms1", BASE), "jfplay trickplay: none");
            var broken = Set(320);
            broken["Interval"] = 0.0;
            Eq(null, JfPlayback.Trickplay(new Dictionary<string, object> { ["ms1"] = new Dictionary<string, object> { ["320"] = broken } }, "it1", "ms1", BASE),
                "jfplay trickplay: broken");
        }
    }
}
