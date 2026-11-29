using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Jellyfin
{
    /// <summary>
    /// Native playback against Jellyfin's PlaybackInfo API (Android's JfPlayback.kt, docs/plugins.md → Jellyfin). Pure:
    /// builds the DeviceProfile and the request bodies, reads the answer into a <see cref="PlaybackSource"/>;
    /// <see cref="JellyfinPlugin"/> does the HTTP.
    ///
    /// The decision is the server's (its StreamBuilder evaluates the profile per file): direct play when the TV decodes
    /// container, codecs, resolution and HDR as they are; else an HLS stream (MPEG-TS segments) that only remuxes when the
    /// codecs fit, or transcodes what does not. Tizen's three device facts (docs/research/player-tizen.md §3) come in
    /// through <see cref="PlaybackDevice"/>'s optional members: <see cref="PlaybackDevice.ContainerAudio"/> replaces the
    /// container table below, <see cref="PlaybackDevice.HlsVideoCodecs"/> the HLS default, <see cref="PlaybackDevice.MaxStreams"/>
    /// adds a container condition; a device without them gets Android's profile.
    /// </summary>
    internal static class JfPlayback
    {
        static HashSet<string> Set(params string[] s) => new HashSet<string>(s);

        /// <summary>Video codecs a container can carry (Jellyfin names); the direct play profiles intersect them with the device's.</summary>
        static readonly Dictionary<string, HashSet<string>> containerVideo = new Dictionary<string, HashSet<string>>
        {
            ["mp4"] = Set("h264", "hevc", "av1", "vp9", "mpeg4", "mpeg2video"),
            ["m4v"] = Set("h264", "hevc", "mpeg4"),
            ["mov"] = Set("h264", "hevc", "mpeg4", "mpeg2video"),
            ["webm"] = Set("vp8", "vp9", "av1"),
            ["ts"] = Set("h264", "hevc", "mpeg2video", "vc1"),
        };

        /// <summary>
        /// Audio the Android box's readers take out of a container (Jellyfin names). Matroska: Android 12's MatroskaExtractor
        /// knows A_AAC, A_MPEG/L2+L3, A_FLAC, A_OPUS, A_VORBIS and A_PCM only — no AC3, E-AC3, DTS or TrueHD, so such an MKV
        /// played as it is starves the player. The server then remuxes it into HLS (MPEG-TS) and copies the sound. A TV
        /// names its own (<see cref="PlaybackDevice.ContainerAudio"/>: Tizen's MKV takes AC3/E-AC3).
        /// </summary>
        static readonly Dictionary<string, HashSet<string>> containerAudio = new Dictionary<string, HashSet<string>>
        {
            ["mkv"] = Set("aac", "mp3", "mp2", "flac", "opus", "vorbis", "pcm_s16le", "pcm_s24le"),
            ["mp4"] = Set("aac", "mp3", "ac3", "eac3", "flac", "opus", "alac"),
            ["m4v"] = Set("aac", "mp3", "ac3", "eac3"),
            ["mov"] = Set("aac", "mp3", "ac3", "eac3", "alac", "pcm_s16le"),
            ["webm"] = Set("vorbis", "opus"),
            ["ts"] = Set("aac", "mp3", "mp2", "ac3", "eac3", "dts"),
        };

        /// <summary>How Jellyfin names a container in MediaSource.Container (ffprobe's names are kept for older scans).</summary>
        static readonly Dictionary<string, string> containerAliases = new Dictionary<string, string>
        {
            ["mkv"] = "mkv,matroska",
            ["ts"] = "ts,mpegts,m2ts",
            ["mp4"] = "mp4",
            ["mov"] = "mov",
        };

        /// <summary>
        /// Audio the HLS (MPEG-TS) stream may carry; the server copies these and encodes to the first. AC3 first when the
        /// output takes 5.1: DTS, the usual reason to transcode in a home library, stays 5.1 then.
        /// </summary>
        static List<string> HlsAudio(PlaybackDevice d) =>
            (d.MaxAudioChannels > 2 && d.AudioCodecs.Contains("ac3") ? new[] { "ac3", "eac3", "aac", "mp3" } : new[] { "aac", "ac3", "eac3", "mp3" })
                .Where(c => c == "aac" || d.AudioCodecs.Contains(c)).ToList();

        /// <summary>
        /// Video codecs for the HLS stream when the device names none (<see cref="PlaybackDevice.HlsVideoCodecs"/>): only
        /// H.264 (stock Android's MPEG-TS parser has no HEVC); <c>plugins.jellyfin.hlsVideoCodecs</c> ("h264,hevc")
        /// overrides both.
        /// </summary>
        public static readonly IReadOnlyList<string> HlsVideoDefault = new[] { "h264" };

        /// <summary>
        /// The HLS video codecs of [d]: its own (Tizen: h264 and hevc in TS), H.264 first — the server encodes to the first —,
        /// else <see cref="HlsVideoDefault"/>.
        /// </summary>
        public static IReadOnlyList<string> HlsVideoOf(PlaybackDevice d) => d.HlsVideoCodecs == null || d.HlsVideoCodecs.Count == 0 ? HlsVideoDefault
            : d.HlsVideoCodecs.OrderBy(c => c == "h264" ? 0 : 1).ThenBy(c => c, StringComparer.Ordinal).ToList();

        static readonly HashSet<string> textSubtitles = Set("srt", "subrip", "ass", "ssa", "vtt", "webvtt", "mov_text", "ttml", "text", "smi", "sami");
        static readonly string[] imageSubtitles = { "pgssub", "pgs", "dvdsub", "vobsub", "dvbsub", "xsub" };

        /// <summary>HDR flavours a decoder/display pair plays; Dolby Vision files with an HDR10/HLG/SDR base layer play as that.</summary>
        public static string VideoRanges(IReadOnlyCollection<string> hdr, string codec)
        {
            if (codec == "h264") return "SDR";
            var r = new List<string> { "SDR" };
            // HDR10+ carries HDR10's static metadata: it plays as HDR10 where the dynamic part is not understood.
            bool hdr10 = hdr.Contains("hdr10") || hdr.Contains("hdr10plus");
            if (hdr10) r.AddRange(new[] { "HDR10", "HDR10Plus" });
            if (hdr.Contains("hlg")) r.Add("HLG");
            if (codec == "hevc" || codec == "av1")
            {
                r.Add("DOVIWithSDR");
                if (hdr10) r.AddRange(new[] { "DOVIWithHDR10", "DOVIWithHDR10Plus" });
                if (hdr.Contains("hlg")) r.Add("DOVIWithHLG");
                if (hdr.Contains("dovi")) r.AddRange(new[] { "DOVI", "DOVIWithEL", "DOVIWithELHDR10Plus" });
            }
            return string.Join("|", r);
        }

        /// <summary>Codecs whose Jellyfin level numbers match the platform's (H.264 51 = 5.1, HEVC 153 = 5.1 × 30).</summary>
        static readonly HashSet<string> levelCodecs = Set("h264", "hevc");

        static IEnumerable<string> Sorted(IEnumerable<string> s) => s.OrderBy(x => x, StringComparer.Ordinal);

        /// <summary>
        /// The limits of one video codec: its decoder's entry in <see cref="PlaybackDevice.Video"/> (size, 10-bit, HDR,
        /// profiles, level), else the device-wide size, bit depth by codec and the device's HDR.
        /// </summary>
        static List<object> CodecConditions(PlaybackDevice d, string c)
        {
            var k = d.Video.FirstOrDefault(v => v.Codec == c);
            // Per-codec HDR only when the measurement names any (else the device's), and only what the display shows.
            bool perCodecHdr = d.Video.Any(v => v.Hdr.Count > 0);
            IReadOnlyCollection<string> hdr = k != null && perCodecHdr ? k.Hdr.Where(d.Hdr.Contains).ToList() : d.Hdr;
            var cond = new List<object>
            {
                Condition("LessThanEqual", "Width", k != null && k.MaxWidth > 0 ? k.MaxWidth : d.MaxWidth),
                Condition("LessThanEqual", "Height", k != null && k.MaxHeight > 0 ? k.MaxHeight : d.MaxHeight),
                Condition("LessThanEqual", "VideoBitDepth", k != null ? (k.TenBit ? 10 : 8) : c == "h264" || c == "mpeg2video" || c == "vp8" ? 8 : 10),
            };
            if (c == "h264" || c == "hevc" || c == "av1" || c == "vp9") cond.Add(Condition("EqualsAny", "VideoRangeType", VideoRanges(hdr, c)));
            if (k != null && k.Profiles.Count > 0) cond.Add(Condition("EqualsAny", "VideoProfile", string.Join("|", Sorted(k.Profiles))));
            if (k != null && k.Level > 0 && levelCodecs.Contains(c)) cond.Add(Condition("LessThanEqual", "VideoLevel", k.Level));
            return cond;
        }

        /// <summary>
        /// The DeviceProfile for [d]: direct play profiles per container (its codecs ∩ the device's), one HLS transcoding
        /// profile with [hlsVideo] (null: <see cref="HlsVideoOf"/>), codec limits (resolution, bit depth, HDR, profile,
        /// level; per decoder when <see cref="PlaybackDevice.Video"/> names them), subtitles (text as external SRT, images
        /// burnt in) and, for a TV that plays only so many streams in a file, that limit.
        /// </summary>
        public static Dictionary<string, object> DeviceProfile(PlaybackDevice d, IReadOnlyList<string> hlsVideo = null)
        {
            var audioTable = d.ContainerAudio?.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value)) ?? containerAudio;
            var direct = new List<object>();
            foreach (var c in Sorted(d.Containers))
            {
                var v = containerVideo.TryGetValue(c, out var cv) ? d.VideoCodecs.Where(cv.Contains) : d.VideoCodecs;
                var a = audioTable.TryGetValue(c, out var ca) ? d.AudioCodecs.Where(ca.Contains) : d.AudioCodecs;
                if (!v.Any() || !a.Any()) continue;
                direct.Add(new Dictionary<string, object>
                {
                    ["Container"] = containerAliases.TryGetValue(c, out var alias) ? alias : c, ["Type"] = "Video",
                    ["VideoCodec"] = string.Join(",", Sorted(v)), ["AudioCodec"] = string.Join(",", Sorted(a)),
                });
            }
            var video = (hlsVideo ?? HlsVideoOf(d)).Where(d.VideoCodecs.Contains).ToList();
            if (video.Count == 0) video.Add("h264");
            var transcoding = new List<object>
            {
                new Dictionary<string, object>
                {
                    ["Container"] = "ts", ["Type"] = "Video", ["Protocol"] = "hls", ["Context"] = "Streaming",
                    ["VideoCodec"] = string.Join(",", video), ["AudioCodec"] = string.Join(",", HlsAudio(d)),
                    ["MaxAudioChannels"] = d.MaxAudioChannels.ToString(CultureInfo.InvariantCulture),
                    ["MinSegments"] = 1, ["BreakOnNonKeyFrames"] = true, ["CopyTimestamps"] = false,
                    ["EnableSubtitlesInManifest"] = false, ["TranscodeSeekInfo"] = "Auto",
                    ["Conditions"] = new List<object>(),
                },
            };
            var codecs = new List<object>();
            foreach (var c in Sorted(d.VideoCodecs))
                codecs.Add(new Dictionary<string, object> { ["Type"] = "Video", ["Codec"] = c, ["Conditions"] = CodecConditions(d, c) });
            // ASS/SSA as themselves: Jellyfin's StreamBuilder never converts them (it burns them in instead), while its
            // subtitle endpoint does hand them out as SRT, which is what Source links (the player drops the styling).
            var subs = new List<object>();
            foreach (var f in new[] { "srt", "ass", "ssa" }) subs.Add(new Dictionary<string, object> { ["Format"] = f, ["Method"] = "External" });
            foreach (var f in imageSubtitles) subs.Add(new Dictionary<string, object> { ["Format"] = f, ["Method"] = "Encode" });
            // Tizen below 6.5 fails on a file with more streams (jellyfin-web sends the same condition): the server remuxes it.
            var containers = new List<object>();
            if (d.MaxStreams > 0)
                containers.Add(new Dictionary<string, object>
                {
                    ["Type"] = "Video", ["Conditions"] = new List<object> { Condition("LessThanEqual", "NumStreams", d.MaxStreams) },
                });
            return new Dictionary<string, object>
            {
                ["Name"] = d.Name,
                ["MaxStreamingBitrate"] = d.MaxBitrate,
                ["MaxStaticBitrate"] = d.MaxBitrate,
                ["MusicStreamingTranscodingBitrate"] = 384_000,
                ["DirectPlayProfiles"] = direct,
                ["TranscodingProfiles"] = transcoding,
                ["ContainerProfiles"] = containers,
                ["CodecProfiles"] = codecs,
                ["SubtitleProfiles"] = subs,
            };
        }

        /// <summary>IsRequired=false: a stream that does not state the property (no bit depth known) passes.</summary>
        static Dictionary<string, object> Condition(string type, string property, object value) => new Dictionary<string, object>
        {
            ["Condition"] = type, ["Property"] = property, ["Value"] = Convert.ToString(value, CultureInfo.InvariantCulture), ["IsRequired"] = false,
        };

        /// <summary>
        /// The PlaybackInfoDto; [subtitleIndex] -1 = none, null = the server's choice from the person's preferences.
        /// [fallback] after a stream that did not play, as Jellyfin's own clients ask again: Remux turns off direct play and
        /// the static direct stream (the server sends HLS and copies what the transcoding profile takes), Transcode also every
        /// stream copy (the server encodes video and audio).
        /// </summary>
        public static Dictionary<string, object> PlaybackInfoBody(string userId, PlaybackDevice d, Dictionary<string, object> profile, long startTicks,
            int? audioIndex, int? subtitleIndex, PlaybackFallback fallback = PlaybackFallback.None)
        {
            bool direct = fallback == PlaybackFallback.None;
            bool copy = fallback != PlaybackFallback.Transcode;
            var b = new Dictionary<string, object>
            {
                ["UserId"] = userId,
                ["DeviceProfile"] = profile,
                ["MaxStreamingBitrate"] = d.MaxBitrate,
                ["MaxAudioChannels"] = d.MaxAudioChannels,
                ["StartTimeTicks"] = startTicks,
            };
            if (audioIndex != null) b["AudioStreamIndex"] = audioIndex.Value;
            if (subtitleIndex != null) b["SubtitleStreamIndex"] = subtitleIndex.Value;
            b["EnableDirectPlay"] = direct;
            b["EnableDirectStream"] = direct;
            b["EnableTranscoding"] = true;
            b["AllowVideoStreamCopy"] = copy;
            b["AllowAudioStreamCopy"] = copy;
            b["AutoOpenLiveStream"] = true;
            b["AlwaysBurnInSubtitleWhenTranscoding"] = false;
            return b;
        }

        /// <summary>
        /// Transcode reasons that only change the container: the server then copies every stream (a remux). Tizen: more
        /// streams than <see cref="PlaybackDevice.MaxStreams"/> is one (HLS carries one video and one audio track).
        /// </summary>
        static readonly HashSet<string> remuxReasons = Set("ContainerNotSupported", "StreamCountExceedsLimit");

        /// <summary>
        /// Direct play → direct stream → the server's HLS URL (remux or transcode); null when the source offers none. After a
        /// [fallback] only the HLS URL (the file as it is did not play), and for Transcode it says "copy nothing" itself where
        /// the server's URL does not (the HLS controller decides copy or encode from the URL alone). [tokenInUrl]: the HLS
        /// URL keeps the server's ApiKey, and (Tizen: the TV's player sends no headers) the static URL carries [token] as
        /// <c>ApiKey</c>; otherwise no URL has a token.
        /// </summary>
        public static (PlayMethod Method, string Url)? Choose(Dictionary<string, object> src, string itemId, string baseUrl, string deviceId,
            string playSessionId, bool tokenInUrl, PlaybackFallback fallback = PlaybackFallback.None, string token = null)
        {
            var msId = src.Str("Id");
            string Static() => new JfApi.Q(baseUrl + "/Videos/" + itemId + "/stream").P("static", true).P("mediaSourceId", msId)
                .P("playSessionId", string.IsNullOrEmpty(playSessionId) ? null : playSessionId).P("deviceId", deviceId).P("tag", src.StrOrNull("ETag"))
                .P("ApiKey", tokenInUrl && !string.IsNullOrEmpty(token) ? token : null).ToString();
            var transcoding = src.StrOrNull("TranscodingUrl");
            bool direct = fallback == PlaybackFallback.None;
            if (direct && src.Bool("SupportsDirectPlay")) return (PlayMethod.DirectPlay, Static());
            if (direct && src.Bool("SupportsDirectStream")) return (PlayMethod.DirectStream, Static());
            if (transcoding == null) return null;
            var reasons = TranscodeReasons(transcoding);
            var method = reasons.Count > 0 && reasons.All(remuxReasons.Contains) ? PlayMethod.DirectStream : PlayMethod.Transcode;
            var url = transcoding.StartsWith("http", StringComparison.Ordinal) ? transcoding : baseUrl + transcoding;
            if (fallback == PlaybackFallback.Transcode)
                foreach (var k in new[] { "allowVideoStreamCopy", "allowAudioStreamCopy" })
                    if (Query(url, k) == null) url += (url.IndexOf('?') >= 0 ? "&" : "?") + k + "=false";
            return (method, tokenInUrl ? url : WithoutToken(url));
        }

        /// <summary>The reasons the server names in an HLS URL ("ContainerNotSupported", "AudioCodecNotSupported"); empty = none.</summary>
        public static List<string> TranscodeReasons(string url) => List(Query(url, "TranscodeReasons"));

        static List<string> List(string commas) => commas == null ? new List<string>()
            : commas.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        /// <summary>Without the token (it goes as a header where the player sends one), so it never sits in a URL or a log.</summary>
        public static string WithoutToken(string url)
        {
            int q = url.IndexOf('?');
            if (q < 0) return url;
            var kept = url.Substring(q + 1).Split('&').Where(p =>
            {
                var k = p.Split('=')[0];
                return !k.Equals("api_key", StringComparison.OrdinalIgnoreCase) && !k.Equals("ApiKey", StringComparison.OrdinalIgnoreCase);
            }).ToList();
            return url.Substring(0, q) + (kept.Count == 0 ? "" : "?" + string.Join("&", kept));
        }

        static string Query(string url, string name)
        {
            int q = url.IndexOf('?');
            if (q < 0) return null;
            foreach (var p in url.Substring(q + 1).Split('&'))
            {
                int eq = p.IndexOf('=');
                var k = eq < 0 ? p : p.Substring(0, eq);
                if (k.Equals(name, StringComparison.OrdinalIgnoreCase)) return JfApi.Dec(eq < 0 ? p : p.Substring(eq + 1));
            }
            return null;
        }

        /// <summary>org.json's has: the key is there (its value may be null).</summary>
        static bool Has(Dictionary<string, object> o, string k) => o != null && o.ContainsKey(k);

        /// <summary>org.json's isNull: the key is missing or JSON null.</summary>
        static bool IsNull(Dictionary<string, object> o, string k) => o == null || !o.TryGetValue(k, out var v) || v == null;

        static Dictionary<string, object> FirstSource(Dictionary<string, object> info) => info.Arr("MediaSources").Objects().FirstOrDefault();

        static List<Dictionary<string, object>> Streams(Dictionary<string, object> src, string type) =>
            src.Arr("MediaStreams").Objects().Where(s => s.Str("Type") == type).ToList();

        /// <summary>
        /// A text track that says the same as the server's default subtitle when that one is a picture (PGS, DVD), which would
        /// be burnt in: same language, same "forced", deliverable as SRT. Null when the default is text, none, or has no such
        /// twin; then the person's choice stands as the server made it.
        /// </summary>
        public static int? TextAlternative(Dictionary<string, object> info)
        {
            var src = FirstSource(info);
            if (src == null || IsNull(src, "DefaultSubtitleStreamIndex")) return null;
            int def = src.Int("DefaultSubtitleStreamIndex", -1);
            if (def < 0) return null;
            var subs = Streams(src, "Subtitle");
            var pic = subs.FirstOrDefault(s => s.Int("Index") == def);
            if (pic == null || IsText(pic)) return null;
            var lang = pic.StrOrNull("Language");
            if (lang == null) return null;
            var twin = subs.Where(s => IsText(s) && string.Equals(s.StrOrNull("Language"), lang, StringComparison.OrdinalIgnoreCase)
                    && s.Bool("IsForced") == pic.Bool("IsForced") && (s.Bool("IsExternal") || s.Bool("SupportsExternalStream", true)))
                .OrderByDescending(s => s.Bool("IsDefault") == pic.Bool("IsDefault")).FirstOrDefault();
            return twin?.Int("Index");
        }

        static bool IsText(Dictionary<string, object> s) =>
            Has(s, "IsTextSubtitleStream") ? s.Bool("IsTextSubtitleStream") : textSubtitles.Contains(s.Str("Codec").ToLowerInvariant());

        static string Lower(string s) => s?.ToLowerInvariant();

        static MediaTrack Track(Dictionary<string, object> s)
        {
            int index = s.Int("Index");
            var label = s.StrOrNull("DisplayTitle") ?? s.StrOrNull("Title") ?? s.StrOrNull("Language") ?? T("jellyfin.track", index);
            bool sub = s.Str("Type") == "Subtitle";
            return new MediaTrack(index, label, s.StrOrNull("Language"), s.Bool("IsDefault"),
                codec: Lower(s.StrOrNull("Codec")), channels: s.Int("Channels"), forced: s.Bool("IsForced"),
                hearingImpaired: s.Bool("IsHearingImpaired"), external: s.Bool("IsExternal"),
                picture: sub && !IsText(s), title: s.StrOrNull("Title"));
        }

        /// <summary>Jellyfin's TranscodeReasons in the player's words (<see cref="TranscodeReason"/>).</summary>
        static readonly Dictionary<string, TranscodeReason> reasonNames = new Dictionary<string, TranscodeReason>
        {
            ["ContainerNotSupported"] = TranscodeReason.Container, ["StreamCountExceedsLimit"] = TranscodeReason.Container,
            ["VideoCodecNotSupported"] = TranscodeReason.VideoCodec, ["VideoCodecTagNotSupported"] = TranscodeReason.VideoCodec,
            ["VideoProfileNotSupported"] = TranscodeReason.VideoProfile, ["VideoLevelNotSupported"] = TranscodeReason.VideoProfile,
            ["RefFramesNotSupported"] = TranscodeReason.VideoProfile, ["AnamorphicVideoNotSupported"] = TranscodeReason.VideoProfile,
            ["InterlacedVideoNotSupported"] = TranscodeReason.VideoProfile, ["VideoRotationNotSupported"] = TranscodeReason.VideoProfile,
            ["VideoResolutionNotSupported"] = TranscodeReason.VideoResolution,
            ["VideoBitDepthNotSupported"] = TranscodeReason.VideoBitDepth,
            ["VideoRangeTypeNotSupported"] = TranscodeReason.VideoRange,
            ["VideoFramerateNotSupported"] = TranscodeReason.VideoFramerate,
            ["AudioCodecNotSupported"] = TranscodeReason.AudioCodec, ["AudioIsExternal"] = TranscodeReason.AudioCodec,
            ["SecondaryAudioNotSupported"] = TranscodeReason.AudioCodec,
            ["AudioChannelsNotSupported"] = TranscodeReason.AudioChannels,
            ["AudioProfileNotSupported"] = TranscodeReason.AudioProfile, ["AudioSampleRateNotSupported"] = TranscodeReason.AudioProfile,
            ["AudioBitDepthNotSupported"] = TranscodeReason.AudioProfile,
            ["SubtitleCodecNotSupported"] = TranscodeReason.Subtitle,
            ["ContainerBitrateExceedsLimit"] = TranscodeReason.Bitrate, ["VideoBitrateNotSupported"] = TranscodeReason.Bitrate,
            ["AudioBitrateNotSupported"] = TranscodeReason.Bitrate,
        };

        static readonly string[] frameRateKeys = { "ReferenceFrameRate", "AverageFrameRate", "RealFrameRate" };

        /// <summary>The first of the video's frame rates that is a plausible one; 0 = unknown.</summary>
        static float FrameRate(Dictionary<string, object> video) =>
            frameRateKeys.Select(k => (float)video.Num(k)).FirstOrDefault(f => f > 0f && f < 200f);

        static long? LongOf(string s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (long?)v : null;
        static int? IntOf(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (int?)v : null;

        /// <summary>
        /// The file and what the server makes of it (<see cref="StreamFacts"/>, the player's Info): the source's container,
        /// bit rate and video; for a server stream its container and, from the URL, what it encodes (video unless
        /// <see cref="VideoCopied"/>; audio when [audio]'s codec is not among the URL's <c>AudioCodec</c> or stream copy is
        /// off) and at which bit rate.
        /// </summary>
        public static StreamFacts Facts(Dictionary<string, object> src, Dictionary<string, object> video, Dictionary<string, object> audio, PlayMethod method, string url)
        {
            bool hls = method != PlayMethod.DirectPlay && url.Contains(".m3u8");
            var reasons = List(Query(url, "TranscodeReasons"));
            var videoOut = video != null && !VideoCopied(video, method, url) ? Lower(Query(url, "VideoCodec")?.Split(',')[0]) : null;
            var allowed = List(Query(url, "AudioCodec")).Select(c => c.ToLowerInvariant()).ToList();
            var audioCodec = audio?.Str("Codec").ToLowerInvariant();
            bool audioCopy = !string.Equals(Query(url, "allowAudioStreamCopy"), "false", StringComparison.OrdinalIgnoreCase);
            var audioOut = hls && audio != null && allowed.Count > 0 && (!audioCopy || !allowed.Contains(audioCodec)) ? allowed[0] : null;
            int channels = audio?.Int("Channels") ?? 0;
            var maxChannels = IntOf(Query(url, "TranscodingMaxAudioChannels")) ?? IntOf(Query(url, "MaxAudioChannels"));
            bool encodes = videoOut != null || audioOut != null;
            long outRate = !encodes ? 0L : (LongOf(Query(url, "VideoBitrate")) ?? 0L) + (LongOf(Query(url, "AudioBitrate")) ?? 0L);
            return new StreamFacts(
                container: src.StrOrNull("Container")?.Split(',')[0].ToLowerInvariant(),
                bitrate: src.Long("Bitrate"),
                videoCodec: Lower(video?.StrOrNull("Codec")),
                videoProfile: video?.StrOrNull("Profile"),
                videoBitDepth: video?.Int("BitDepth") ?? 0,
                videoRange: video?.StrOrNull("VideoRangeType"),
                sourceWidth: video?.Int("Width") ?? 0,
                sourceHeight: video?.Int("Height") ?? 0,
                sourceFrameRate: video != null ? FrameRate(video) : 0f,
                outContainer: hls ? Lower(src.StrOrNull("TranscodingContainer")) ?? "ts" : null,
                outVideoCodec: videoOut,
                outAudioCodec: audioOut,
                outAudioChannels: audioOut == null ? 0 : maxChannels != null && channels > 0 ? Math.Min(channels, maxChannels.Value) : channels,
                outBitrate: outRate,
                reasons: reasons.Select(r => reasonNames.TryGetValue(r, out var n) ? n : TranscodeReason.Other).Distinct());
        }

        /// <summary>Reasons that make the server encode the video (a picture subtitle is burnt into it); others leave it copied.</summary>
        static readonly HashSet<string> videoReasons = Set(
            "VideoCodecNotSupported", "VideoProfileNotSupported", "VideoLevelNotSupported", "VideoResolutionNotSupported",
            "VideoBitDepthNotSupported", "VideoFramerateNotSupported", "RefFramesNotSupported", "AnamorphicVideoNotSupported",
            "InterlacedVideoNotSupported", "VideoBitrateNotSupported", "VideoRangeTypeNotSupported", "VideoCodecTagNotSupported",
            "VideoRotationNotSupported", "SubtitleCodecNotSupported", "ContainerBitrateExceedsLimit", "UnknownVideoStreamInfo");

        /// <summary>
        /// The HDR of a source's VideoRangeType as the TV shows it: Dolby Vision as "dovi" when [deviceHdr] has it, else its
        /// base layer (HDR10, HLG, none for SDR).
        /// </summary>
        public static string HdrOf(string rangeType, IReadOnlyCollection<string> deviceHdr)
        {
            bool dovi = deviceHdr.Contains("dovi");
            switch (rangeType)
            {
                case "HDR10": return "hdr10";
                case "HDR10Plus": return deviceHdr.Contains("hdr10plus") ? "hdr10plus" : "hdr10";
                case "HLG": return "hlg";
                case "DOVI": case "DOVIWithEL": case "DOVIWithELHDR10Plus": case "DOVIInvalid": return dovi ? "dovi" : null;
                case "DOVIWithHDR10": case "DOVIWithHDR10Plus": return dovi ? "dovi" : "hdr10";
                case "DOVIWithHLG": return dovi ? "dovi" : "hlg";
                case "DOVIWithSDR": return dovi ? "dovi" : null;
                default: return null;
            }
        }

        /// <summary>Size, frames per second and HDR of the video as it reaches the TV (the source's, or the encoder's target).</summary>
        public sealed class VideoOut
        {
            public int Width { get; }
            public int Height { get; }
            public float FrameRate { get; }
            public string Hdr { get; }
            public VideoOut(int width, int height, float frameRate, string hdr) { Width = width; Height = height; FrameRate = frameRate; Hdr = hdr; }
        }

        /// <summary>Whether the server passes [video] through as it is (direct play, remux, or a transcode of the audio only).</summary>
        public static bool VideoCopied(Dictionary<string, object> video, PlayMethod method, string url)
        {
            if (method != PlayMethod.Transcode) return true;
            var reasons = TranscodeReasons(url);
            var targets = Query(url, "VideoCodec")?.Split(',').Select(c => c.Trim().ToLowerInvariant()).ToList();
            return !reasons.Any(videoReasons.Contains) && (targets == null || targets.Contains(video.Str("Codec").ToLowerInvariant()));
        }

        public static VideoOut VideoOutOf(Dictionary<string, object> video, PlayMethod method, string url, IReadOnlyCollection<string> deviceHdr)
        {
            if (video == null) return new VideoOut(0, 0, 0f, null);
            int w = video.Int("Width"), h = video.Int("Height");
            float fps = FrameRate(video);
            if (VideoCopied(video, method, url)) return new VideoOut(w, h, fps, HdrOf(video.StrOrNull("VideoRangeType"), deviceHdr));
            // Encoded: scaled into the limits the server put into the URL, frame rate capped, tone-mapped to SDR.
            int ow = w, oh = h;
            if (IntOf(Query(url, "MaxWidth")) is int mw && ow > mw && ow > 0) { oh = oh * mw / ow; ow = mw; }
            if (IntOf(Query(url, "MaxHeight")) is int mh && oh > mh && oh > 0) { ow = ow * mh / oh; oh = mh; }
            float? cap = float.TryParse(Query(url, "MaxFramerate"), NumberStyles.Float, CultureInfo.InvariantCulture, out var c) ? (float?)c : null;
            return new VideoOut(ow & ~1, oh & ~1, cap != null && cap > 0 && (fps == 0f || cap < fps) ? cap.Value : fps, null);
        }

        /// <summary>
        /// The <see cref="PlaybackSource"/> for Navi's player from PlaybackInfo's answer [info].
        ///
        /// Conventions for the player: it always seeks to <see cref="PlaybackSource.StartMs"/> (Jellyfin's HLS playlists cover
        /// the whole file). In direct play the file has all audio tracks and <see cref="PlaybackSource.AudioIndex"/> is the
        /// stream index to select; an HLS stream already carries only that one. <see cref="PlaybackSource.Subtitles"/> holds
        /// an SRT URL for every text track (the player shows it itself, no new stream; fetched with
        /// <see cref="PlaybackSource.Headers"/>, never with a token in the URL). The first request for an embedded track
        /// makes the server read the whole file once (≈ 30 s for a 1080p MKV on the owner's NAS; then every text track of
        /// that file answers in milliseconds), so the player fetches one only when it is picked, with a long timeout. A track
        /// missing there (a picture subtitle) needs a new <c>Playback(…, subtitleIndex)</c> from the current position, the
        /// server then burns it in. Subtitles off = -1. [token]: see <see cref="Choose"/>.
        /// </summary>
        public static PlaybackSource Source(Dictionary<string, object> info, JfItem item, string baseUrl, string deviceId, IReadOnlyDictionary<string, string> headers,
            long startMs, int? audioIndex, int? subtitleIndex, IReadOnlyList<MediaSegment> segments, MediaItem next, bool tokenInUrl,
            IReadOnlyCollection<string> deviceHdr = null, PlaybackFallback fallback = PlaybackFallback.None, string token = null)
        {
            deviceHdr = deviceHdr ?? new string[0];
            if (info.StrOrNull("ErrorCode") != null) return null;
            var src = FirstSource(info);
            if (src == null) return null;
            var session = info.Str("PlaySessionId");
            var chosen = Choose(src, item.Id, baseUrl, deviceId, session, tokenInUrl, fallback, token);
            if (chosen == null) return null;
            var (method, url) = chosen.Value;
            var msId = src.Str("Id");
            var audio = Streams(src, "Audio");
            var subs = Streams(src, "Subtitle");
            var external = new Dictionary<int, string>();
            foreach (var s in subs)
                if (IsText(s) && (s.Bool("IsExternal") || s.Bool("SupportsExternalStream", true)))
                {
                    int i = s.Int("Index");
                    external[i] = $"{baseUrl}/Videos/{item.Id}/{JfApi.Enc(msId)}/Subtitles/{i}/Stream.srt";
                }
            int? chosenAudio = audioIndex;
            if (chosenAudio == null)
            {
                int a = src.Int("DefaultAudioStreamIndex", audio.Count > 0 ? audio[0].Int("Index") : -1);
                chosenAudio = a >= 0 ? (int?)a : null;
            }
            int chosenSub = Math.Max(-1, subtitleIndex ?? (IsNull(src, "DefaultSubtitleStreamIndex") ? -1 : src.Int("DefaultSubtitleStreamIndex", -1)));
            long runTicks = src.Long("RunTimeTicks");
            if (runTicks <= 0) runTicks = item.RunTicks;
            var videoStream = src.Arr("MediaStreams").Objects().FirstOrDefault(s => s.Str("Type") == "Video");
            var v = VideoOutOf(videoStream, method, url, deviceHdr);
            bool episode = item.Kind == MediaKind.Episode;
            return new PlaybackSource(
                itemId: item.Id,
                url: url,
                headers: headers,
                method: method,
                startMs: startMs,
                durationMs: runTicks / JfItem.TicksPerMs,
                // An episode under its own name; the player builds "Serie · S1 · E2" from the fields below.
                title: episode ? item.Name : item.Title,
                subtitle: episode ? item.SeriesName ?? "" : item.Subtitle,
                image: item.Image(ImageKind.Backdrop, 1920),
                sessionId: session,
                mediaSourceId: msId,
                audioTracks: audio.Select(Track).ToList(),
                subtitleTracks: subs.Select(Track).ToList(),
                audioIndex: chosenAudio,
                subtitleIndex: chosenSub,
                subtitles: external,
                segments: segments,
                next: next,
                frameRate: v.FrameRate,
                width: v.Width,
                height: v.Height,
                hdr: v.Hdr,
                kind: item.Kind,
                seriesName: item.SeriesName,
                seasonNumber: item.SeasonNumber,
                episodeNumber: item.EpisodeNumber,
                chapters: item.Chapters,
                seriesId: item.SeriesId,
                seasonId: item.SeasonId,
                facts: Facts(src, videoStream, audio.FirstOrDefault(s => s.Int("Index") == chosenAudio), method, url),
                trickplay: Trickplay(item.TrickplaySets, item.Id, msId, baseUrl));
        }

        /// <summary>The previews' width Navi shows (G3: 320 px on the canvas); a set at least this wide is taken.</summary>
        public const int TrickplayWidth = 320;

        /// <summary>
        /// The scrubbing previews (G3) of media source [msId]: the narrowest set at least <see cref="TrickplayWidth"/> wide
        /// (else the widest), tiles at <c>/Videos/{id}/Trickplay/{width}/{n}.jpg?mediaSourceId=…</c>; null when the server
        /// made none.
        /// </summary>
        public static Trickplay Trickplay(Dictionary<string, object> o, string itemId, string msId, string baseUrl)
        {
            if (o == null) return null;
            var sets = o.Obj(msId ?? "") ?? o.Keys.Select(k => o.Obj(k)).FirstOrDefault(x => x != null);
            if (sets == null) return null;
            var all = new List<(int w, Dictionary<string, object> t)>();
            foreach (var k in sets.Keys)
                if (int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) && sets.Obj(k) is Dictionary<string, object> t) all.Add((w, t));
            if (all.Count == 0) return null;
            var wide = all.Where(x => x.w >= TrickplayWidth).OrderBy(x => x.w).ToList();
            var (sw, set) = wide.Count > 0 ? wide[0] : all.OrderByDescending(x => x.w).First();
            int count = set.Int("ThumbnailCount"), cols = set.Int("TileWidth"), rows = set.Int("TileHeight");
            long interval = set.Long("Interval");
            if (count <= 0 || cols <= 0 || rows <= 0 || interval <= 0) return null;
            return new Trickplay(set.Int("Width", sw), set.Int("Height"), cols, rows, count, interval,
                $"{baseUrl}/Videos/{itemId}/Trickplay/{sw.ToString(CultureInfo.InvariantCulture)}/{{n}}.jpg?mediaSourceId={JfApi.Enc(msId ?? "")}");
        }

        /// <summary>The sessions endpoint and body for [r]: Playing (start), Playing/Progress, Playing/Stopped.</summary>
        public static (string Path, Dictionary<string, object> Body) Report(PlaybackReport r)
        {
            var s = r.Source;
            var body = new Dictionary<string, object>
            {
                ["ItemId"] = s.ItemId,
                ["MediaSourceId"] = s.MediaSourceId,
                ["PlaySessionId"] = s.SessionId,
                ["PositionTicks"] = Math.Max(0, r.PositionMs) * JfItem.TicksPerMs,
            };
            if (r.Event == PlaybackEvent.Stop)
            {
                body["Failed"] = r.Failed;
                return ("/Sessions/Playing/Stopped", body);
            }
            body["IsPaused"] = r.Event == PlaybackEvent.Pause || r.Event != PlaybackEvent.Resume && r.Paused;
            body["IsMuted"] = false;
            body["CanSeek"] = true;
            body["PlayMethod"] = s.Method == PlayMethod.DirectPlay ? "DirectPlay" : s.Method == PlayMethod.DirectStream ? "DirectStream" : "Transcode";
            body["RepeatMode"] = "RepeatNone";
            body["PlaybackOrder"] = "Default";
            // The tracks playing now when the player switched them locally (a reported -1 = subtitles off), else as resolved.
            if ((r.AudioIndex ?? s.AudioIndex) is int audio) body["AudioStreamIndex"] = audio;
            body["SubtitleStreamIndex"] = r.SubtitleIndex ?? s.SubtitleIndex ?? -1;
            return (r.Event == PlaybackEvent.Start ? "/Sessions/Playing" : "/Sessions/Playing/Progress", body);
        }
    }
}
