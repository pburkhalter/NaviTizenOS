using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static Navi.Core.Strings;

namespace Navi.Core.Player
{
    /// <summary>
    /// The output as the Info shows it: the display mode, its HDR types, the sound passed through untouched (Android's
    /// box). [Tv]: the screen is the TV itself (Tizen): it decodes the sound and forwards it by its own sound settings,
    /// which no app reads, so the Info names that instead of a passthrough list.
    /// </summary>
    public sealed class OutputFacts
    {
        public int Width { get; }
        public int Height { get; }
        public float RefreshRate { get; }
        public IReadOnlyList<string> Hdr { get; }
        public IReadOnlyCollection<string> Passthrough { get; }
        public int Channels { get; }
        public bool Tv { get; }

        public OutputFacts(int width, int height, float refreshRate, IReadOnlyList<string> hdr, IReadOnlyCollection<string> passthrough, int channels,
            bool tv = false)
        {
            Width = width; Height = height; RefreshRate = refreshRate; Hdr = hdr ?? new string[0]; Passthrough = passthrough ?? new string[0];
            Channels = channels; Tv = tv;
        }
    }

    /// <summary>The player menu's wording (tracks, choices, the Info), Android's player/PlayerText.kt: pure, so the rules are CoreCheck cases.</summary>
    public static class PlayerText
    {
        static readonly Dictionary<string, string> Codecs = new Dictionary<string, string>
        {
            ["ac3"] = "AC3", ["eac3"] = "E-AC3", ["truehd"] = "TrueHD", ["dts"] = "DTS", ["dca"] = "DTS", ["aac"] = "AAC", ["mp3"] = "MP3",
            ["mp2"] = "MP2", ["flac"] = "FLAC", ["opus"] = "Opus", ["vorbis"] = "Vorbis", ["alac"] = "ALAC", ["ac4"] = "AC-4",
            ["h264"] = "H.264", ["hevc"] = "HEVC", ["av1"] = "AV1", ["vp9"] = "VP9", ["vp8"] = "VP8", ["mpeg2video"] = "MPEG-2",
            ["mpeg4"] = "MPEG-4", ["vc1"] = "VC-1", ["subrip"] = "SRT", ["srt"] = "SRT", ["ass"] = "ASS", ["ssa"] = "SSA",
            ["webvtt"] = "WebVTT", ["vtt"] = "WebVTT", ["mov_text"] = "MOV-Text", ["pgssub"] = "PGS", ["dvdsub"] = "DVD",
            ["dvbsub"] = "DVB", ["ts"] = "TS", ["mkv"] = "MKV", ["mp4"] = "MP4", ["m4v"] = "M4V", ["mov"] = "MOV", ["webm"] = "WebM",
        };

        static CultureInfo Locale => I18n.Locale;

        /// <summary>"E-AC3" for "eac3"; PCM in any flavour as "PCM"; an unknown codec in capitals; null for none.</summary>
        public static string Codec(string c)
        {
            var k = c?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(k)) return null;
            return Codecs.TryGetValue(k, out var n) ? n : k.StartsWith("pcm", StringComparison.Ordinal) ? "PCM" : k.ToUpperInvariant();
        }

        /// <summary>"Mono", "Stereo", "5.1", "7.1", else "n Kanäle"; null when unknown.</summary>
        public static string Channels(int n)
        {
            if (n <= 0) return null;
            if (n == 1) return T("player.track.mono");
            if (n == 2) return T("player.track.stereo");
            if (n == 6) return "5.1";
            if (n == 8) return "7.1";
            return T("player.track.channels", n);
        }

        /// <summary>The language's name, or "Spur [n]" when the track does not say.</summary>
        static string Language(MediaTrack tr, int n) => Local(tr.Language, n);

        /// <summary>A platform track (a library without track lists): its language's name, else "Spur [n]".</summary>
        public static string Local(string language, int n) => Langs.Name(language, I18n.Language) ?? T("player.track", n);

        /// <summary>The subtitle delay: "0 s", "+0,25 s", "−1,5 s" (later / earlier than the file says).</summary>
        public static string Delay(long ms)
        {
            if (ms == 0) return T("player.subs.delay.none");
            var v = (Math.Abs(ms) / 1000.0).ToString(ms % 1000 == 0 ? "F0" : ms % 500 == 0 ? "F1" : "F2", Locale);
            return T("player.subs.delay.value", (ms > 0 ? "+" : "−") + v);
        }

        /// <summary>
        /// An audio track: "Deutsch · E-AC3 · 5.1", "· Kommentar" for a commentary or description. Without facts (a library
        /// that gives only its own wording) the library's <see cref="MediaTrack.Label"/>. [n] counts from 1.
        /// </summary>
        public static string Audio(MediaTrack tr, int n)
        {
            if (tr.Codec == null && tr.Channels == 0) return tr.Label.Length > 0 ? tr.Label : Language(tr, n);
            var parts = new List<string> { Language(tr, n) };
            if (Codec(tr.Codec) is string c) parts.Add(c);
            if (Channels(tr.Channels) is string ch) parts.Add(ch);
            if (Tracks.IsCommentary(tr)) parts.Add(T("player.track.commentary"));
            return string.Join(" · ", parts);
        }

        /// <summary>A subtitle track: "Englisch · Erzwungen · SDH · Extern", picture tracks "· Bilduntertitel".</summary>
        public static string Subtitle(MediaTrack tr, int n)
        {
            if (tr.Codec == null && !tr.Forced && !tr.HearingImpaired && !tr.External && !tr.Picture) return tr.Label.Length > 0 ? tr.Label : Language(tr, n);
            var parts = new List<string> { Language(tr, n) };
            if (tr.Forced) parts.Add(T("player.track.forced"));
            if (tr.HearingImpaired) parts.Add(T("player.track.sdh"));
            if (tr.External) parts.Add(T("player.track.external"));
            if (tr.Picture) parts.Add(T("player.track.picture"));
            return string.Join(" · ", parts);
        }

        /// <summary>"Normal" for 1, else "1,25×" in Navi's language.</summary>
        public static string Speed(float s)
        {
            if (s == 1f) return T("player.speed.normal");
            var v = s.ToString(s % 1f == 0f ? "F0" : s * 100 % 10 == 0f ? "F1" : "F2", Locale);
            return T("player.speed.value", v);
        }

        public static string QualityText(int q) =>
            q == Quality.Original ? T("player.quality.original") : q <= Quality.Auto ? T("player.quality.auto") : T("player.quality.mbit", q / 1_000_000);

        /// <summary>The values of the subtitles' look (<see cref="SubtitleStyle"/>); also the settings' choices.</summary>
        public static string SubtitleSize(string v) =>
            v == "small" ? T("player.subs.size.small") : v == "large" ? T("player.subs.size.large") : T("player.subs.size.medium");

        public static string SubtitleBackground(string v) =>
            v == "shadow" ? T("player.subs.background.shadow") : v == "box" ? T("player.subs.background.box") : T("player.subs.background.none");

        public static string SubtitlePosition(string v) => v == "raised" ? T("player.subs.position.raised") : T("player.subs.position.bottom");

        public static string FitText(Fit f) => f == Fit.Fill ? T("player.fit.fill") : f == Fit.Stretch ? T("player.fit.stretch") : T("player.fit.fit");

        /// <summary>"12,4 Mbit/s".</summary>
        public static string Mbit(long bps) => T("player.info.mbit", (bps / 1_000_000.0).ToString("F1", Locale));

        /// <summary>The video's HDR as people know it: "HDR10", "HDR10+", "HLG", "Dolby Vision"; null for SDR or unknown.</summary>
        public static string Range(string r)
        {
            if (r == null || Is(r, "SDR") || Is(r, "Unknown")) return null;
            if (r.StartsWith("DOVI", StringComparison.OrdinalIgnoreCase)) return "Dolby Vision";
            if (Is(r, "HDR10Plus")) return "HDR10+";
            if (Is(r, "hdr10")) return "HDR10";
            if (Is(r, "hlg")) return "HLG";
            return r;
        }

        static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public static string Reason(TranscodeReason r)
        {
            switch (r)
            {
                case TranscodeReason.Container: return T("player.info.reason.container");
                case TranscodeReason.VideoCodec: return T("player.info.reason.video_codec");
                case TranscodeReason.VideoProfile: return T("player.info.reason.video_profile");
                case TranscodeReason.VideoResolution: return T("player.info.reason.video_resolution");
                case TranscodeReason.VideoBitDepth: return T("player.info.reason.video_bit_depth");
                case TranscodeReason.VideoRange: return T("player.info.reason.video_range");
                case TranscodeReason.VideoFramerate: return T("player.info.reason.video_framerate");
                case TranscodeReason.AudioCodec: return T("player.info.reason.audio_codec");
                case TranscodeReason.AudioChannels: return T("player.info.reason.audio_channels");
                case TranscodeReason.AudioProfile: return T("player.info.reason.audio_profile");
                case TranscodeReason.Subtitle: return T("player.info.reason.subtitle");
                case TranscodeReason.Bitrate: return T("player.info.reason.bitrate");
                default: return T("player.info.reason.other");
            }
        }

        static string Fps(float f) => T("player.info.fps", f.ToString(f % 1f == 0f ? "F0" : "F3", Locale));

        static KeyValuePair<string, string> Row(string label, string value) => new KeyValuePair<string, string>(label, value);

        /// <summary>
        /// The Info's rows (label, value) for [src] playing [audioIndex]/[subtitleIndex] at [speedNow] with the quality
        /// choice [qualityNow]; [videoW]/[videoH] what the decoder reports (0 = not yet); [output] the screen's output (null =
        /// unknown).
        /// </summary>
        public static List<KeyValuePair<string, string>> Info(PlaybackSource src, int? audioIndex, int subtitleIndex, float speedNow, int qualityNow,
            int videoW, int videoH, OutputFacts output)
        {
            var f = src.Facts;
            var rows = new List<KeyValuePair<string, string>>();
            string method;
            switch (src.Method)
            {
                case PlayMethod.DirectPlay: method = T("player.info.direct"); break;
                case PlayMethod.DirectStream: method = f?.OutContainer != null ? T("player.info.remux") : T("player.info.direct_stream"); break;
                default: method = T("player.info.transcode"); break;
            }
            rows.Add(Row(T("player.info.method"), method));
            if (src.Method != PlayMethod.DirectPlay && f != null && f.Reasons.Count > 0)
                rows.Add(Row(T("player.info.reason"), string.Join(", ", f.Reasons.OrderBy(r => r).Select(Reason))));
            if (f?.Container != null)
            {
                var c = Codec(f.Container);
                rows.Add(Row(T("player.info.container"), f.OutContainer != null ? c + " → " + Codec(f.OutContainer) + " (HLS)" : c));
            }
            // Video: the file's, and what the TV gets when the server encodes it.
            var video = new List<string>();
            if (Codec(f?.VideoCodec) is string vc) video.Add(f?.VideoProfile != null ? vc + " " + f.VideoProfile : vc);
            int w = f != null && f.SourceWidth > 0 ? f.SourceWidth : src.Width;
            int h = f != null && f.SourceHeight > 0 ? f.SourceHeight : src.Height;
            if (w > 0 && h > 0) video.Add(w + "×" + h);
            if ((f?.VideoBitDepth ?? 0) > 8) video.Add(T("player.info.bits", f.VideoBitDepth));
            if ((Range(f?.VideoRange) ?? Range(src.Hdr)) is string range) video.Add(range);
            float rate = f != null && f.SourceFrameRate > 0f ? f.SourceFrameRate : src.FrameRate;
            if (rate > 0f) video.Add(Fps(rate));
            if (f?.OutVideoCodec != null)
            {
                var o = new List<string> { Codec(f.OutVideoCodec) };
                if (src.Width > 0 && src.Height > 0) o.Add(src.Width + "×" + src.Height);
                o.Add(Range(src.Hdr) ?? "SDR");
                video.Add("→ " + string.Join(" · ", o));
            }
            if (video.Count > 0) rows.Add(Row(T("player.info.video"), string.Join(" · ", video).Replace(" · →", " →")));
            // Audio: the track that plays, and what the server makes of it.
            var a = src.AudioTracks.FirstOrDefault(t => t.Index == audioIndex);
            if (a != null)
            {
                var parts = new List<string> { Audio(a, IndexOf(src.AudioTracks, a) + 1) };
                if (f?.OutAudioCodec != null)
                    parts.Add("→ " + string.Join(" ", new[] { Codec(f.OutAudioCodec), Channels(f.OutAudioChannels) }.Where(x => x != null)));
                rows.Add(Row(T("player.info.audio"), string.Join(" ", parts)));
            }
            var sub = src.SubtitleTracks.FirstOrDefault(t => t.Index == subtitleIndex);
            rows.Add(Row(T("player.info.subtitles"), sub != null ? Subtitle(sub, IndexOf(src.SubtitleTracks, sub) + 1) : T("player.tracks.off")));
            if (f != null && f.Bitrate > 0) rows.Add(Row(T("player.info.bitrate"), Mbit(f.Bitrate) + (f.OutBitrate > 0 ? " → " + Mbit(f.OutBitrate) : "")));
            if (qualityNow != Quality.Auto) rows.Add(Row(T("player.menu.quality"), QualityText(qualityNow)));
            if (speedNow != 1f) rows.Add(Row(T("player.menu.speed"), Speed(speedNow)));
            if (videoW > 0 && videoH > 0) rows.Add(Row(T("player.info.decoded"), videoW + "×" + videoH));
            if (output != null)
            {
                var o = new List<string>();
                if (output.Width > 0 && output.Height > 0) o.Add(output.Width + "×" + output.Height);
                if (output.RefreshRate > 0f)
                    o.Add(T("player.info.hz", output.RefreshRate.ToString(output.RefreshRate % 1f < 0.01f ? "F0" : "F2", Locale)));
                o.Add(output.Hdr.Count > 0 ? string.Join(", ", output.Hdr) : "SDR");
                // A TV is its own output: its screen, and its sound settings decide what reaches a soundbar.
                rows.Add(Row(output.Tv ? T("player.info.output_tv") : T("player.info.output"), string.Join(" · ", o)));
                string pass;
                if (output.Tv) pass = T("player.info.passthrough_tv");
                else if (output.Passthrough.Count == 0) pass = T("player.info.passthrough_none");
                else pass = string.Join(", ", output.Passthrough.Select(Codec).Where(x => x != null).Distinct()) +
                    (Channels(output.Channels) is string ch ? " · " + ch : "");
                rows.Add(Row(T("player.info.passthrough"), pass));
            }
            return rows;
        }

        static int IndexOf(IReadOnlyList<MediaTrack> list, MediaTrack t)
        {
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], t)) return i;
            return -1;
        }
    }
}
