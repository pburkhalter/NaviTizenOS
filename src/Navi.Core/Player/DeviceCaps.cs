using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Navi.Core.Player
{
    /// <summary>
    /// What one TV is, as P23's DeviceProbe reads it once per process: the TV's own device API
    /// (<c>http://127.0.0.1:8001/api/v2/</c>: <c>device.model</c> "19_…_UHD", <c>modelName</c>, <c>resolution</c>) and
    /// the platform version (<c>http://tizen.org/feature/platform.version</c>). docs/research/player-tizen.md §3.
    /// </summary>
    public sealed class DeviceFacts
    {
        public string Model { get; }
        public string ModelName { get; }
        /// <summary>The platform version ("5.0"); "" = unknown.</summary>
        public string Platform { get; }
        /// <summary>The panel; 0 = unknown.</summary>
        public int PanelWidth { get; }
        public int PanelHeight { get; }
        /// <summary>The model year: from <see cref="Model"/> ("19_…"), else from <see cref="Platform"/>; 0 = unknown.</summary>
        public int Year { get; }

        public DeviceFacts(string model = "", string modelName = "", string platform = "", int panelWidth = 0, int panelHeight = 0, int year = 0)
        {
            Model = model ?? ""; ModelName = modelName ?? ""; Platform = platform ?? ""; PanelWidth = panelWidth; PanelHeight = panelHeight;
            Year = year > 0 ? year : YearOf(Model, Platform);
        }

        /// <summary>
        /// What Navi assumes until the probe has read the TV: the living room's Q60R (2019, UHD), so the tables answer as
        /// the port's earlier fixed device did. A probe that fails hands in <see cref="Parse"/>'s answer without the TV
        /// API, which is the weakest TV (2019, at 1920×1080).
        /// </summary>
        public static readonly DeviceFacts Assumed = new DeviceFacts(platform: "5.0", panelWidth: 3840, panelHeight: 2160, year: 2019);

        /// <summary>
        /// The facts from the TV API's answer [apiV2Json] (null or unreadable = none: control characters, which the TV
        /// sends and JSON forbids, are dropped) and [platformVersion].
        /// </summary>
        public static DeviceFacts Parse(string apiV2Json, string platformVersion)
        {
            Dictionary<string, object> d = null;
            if (!string.IsNullOrEmpty(apiV2Json))
            {
                var clean = new StringBuilder(apiV2Json.Length);
                foreach (char c in apiV2Json) if (c >= 0x20) clean.Append(c);
                try { d = Json.Parse(clean.ToString()).Obj("device"); }
                catch (FormatException) { d = null; }
            }
            var model = d.Str("model");
            int w = 0, h = 0;
            var res = d.Str("resolution").Split('x', 'X', '*');
            if (res.Length == 2 && int.TryParse(res[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rw) &&
                int.TryParse(res[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rh) && rw > 0 && rh > 0)
            { w = rw; h = rh; }
            else if (model.EndsWith("_UHD", StringComparison.OrdinalIgnoreCase)) { w = 3840; h = 2160; }
            else if (model.EndsWith("_FHD", StringComparison.OrdinalIgnoreCase)) { w = 1920; h = 1080; }
            return new DeviceFacts(model, d.Str("modelName"), (platformVersion ?? "").Trim(), w, h);
        }

        /// <summary>Samsung's model code starts with the year ("19_MUSEL_UHD"); else the platform's year (an OS upgrade from 2023 on breaks that, so only as a fallback).</summary>
        static int YearOf(string model, string platform)
        {
            if (model.Length >= 3 && char.IsDigit(model[0]) && char.IsDigit(model[1]) && model[2] == '_') return 2000 + (model[0] - '0') * 10 + (model[1] - '0');
            switch (platform)
            {
                case "2.3": return 2015;
                case "2.4": return 2016;
                case "3.0": return 2017;
                case "4.0": return 2018;
                case "5.0": return 2019;
                case "5.5": return 2020;
                case "6.0": return 2021;
                case "6.5": return 2022;
                case "7.0": return 2023;
                case "8.0": return 2024;
                case "9.0": return 2025;
                default: return 0;
            }
        }

        /// <summary>The platform version as a number (5.5), 0 = unknown.</summary>
        public double PlatformNumber =>
            double.TryParse(Platform, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    /// <summary>One generation's decoders as Samsung documents them (docs/research/player-tizen.md §2–3), as data.</summary>
    public sealed class TvCodecs
    {
        /// <summary>"2019-uhd", "2023-fhd" …</summary>
        public string Id { get; }
        public IReadOnlyList<VideoCodecCaps> Video { get; }
        public IReadOnlyCollection<string> Audio { get; }
        public IReadOnlyCollection<string> Containers { get; }
        public IReadOnlyCollection<string> HlsVideo { get; }
        public IReadOnlyCollection<string> Hdr { get; }
        public IReadOnlyDictionary<string, string[]> ContainerAudio { get; }
        public int MaxBitrate { get; }
        /// <summary>The most streams in a file; 0 = no limit.</summary>
        public int MaxStreams { get; }

        public TvCodecs(string id, IReadOnlyList<VideoCodecCaps> video, IReadOnlyCollection<string> audio, IReadOnlyCollection<string> containers,
            IReadOnlyCollection<string> hlsVideo, IReadOnlyCollection<string> hdr, IReadOnlyDictionary<string, string[]> containerAudio, int maxBitrate,
            int maxStreams)
        {
            Id = id; Video = video; Audio = audio; Containers = containers; HlsVideo = hlsVideo; Hdr = hdr; ContainerAudio = containerAudio;
            MaxBitrate = maxBitrate; MaxStreams = maxStreams;
        }
    }

    /// <summary>
    /// What this TV plays (Android's player/DeviceCaps.kt, whose decoders come from MediaCodecList). A TV offers no codec
    /// probe (no MediaCodec on Samsung TVs, and API 5's codec names know no HEVC, VP9, AV1, AC3 or E-AC3), so the decoders
    /// are Samsung's spec tables per model year, capped for an FHD panel, chosen from the <see cref="DeviceFacts"/> P23's
    /// probe reads; the media server uses the answer to choose direct play, remux or transcode. The open device checks of
    /// docs/research/player-tizen.md §7 (vp9 in MKV, FLAC, the FHD Frame's 4K and HDR) change table entries here.
    /// </summary>
    public static class DeviceCaps
    {
        /// <summary>The audio the TV decodes in a video: no DTS (no 2019 or 2023 TV), no TrueHD, no FLAC in video (jellyfin-web: plays with a delay).</summary>
        static readonly string[] Audio = { "aac", "mp3", "mp2", "ac3", "eac3", "opus", "vorbis", "pcm_s16le", "pcm_s24le" };

        static readonly string[] Containers = { "mp4", "m4v", "mov", "mkv", "ts", "webm" };

        /// <summary>What each container plays with on Tizen: MKV takes AC3/E-AC3, Opus only in MKV/WebM, PCM in MKV/MP4/TS.</summary>
        static readonly IReadOnlyDictionary<string, string[]> ContainerAudio = new Dictionary<string, string[]>
        {
            ["mkv"] = new[] { "aac", "mp3", "mp2", "ac3", "eac3", "opus", "vorbis", "pcm_s16le", "pcm_s24le" },
            ["mp4"] = new[] { "aac", "mp3", "ac3", "eac3", "pcm_s16le", "pcm_s24le" },
            ["m4v"] = new[] { "aac", "mp3", "ac3", "eac3" },
            ["mov"] = new[] { "aac", "mp3", "ac3", "eac3", "pcm_s16le" },
            ["webm"] = new[] { "vorbis", "opus" },
            ["ts"] = new[] { "aac", "mp3", "mp2", "ac3", "eac3", "pcm_s16le", "pcm_s24le" },
        };

        /// <summary>HLS from the server: MPEG-TS with H.264 or HEVC (jellyfin-web's Tizen choice).</summary>
        static readonly string[] HlsVideo = { "h264", "hevc" };

        /// <summary>The HDR types every Tizen TV takes (jellyfin-web; never Dolby Vision: its HDR10/HLG base layer plays).</summary>
        static readonly string[] Hdr = { "hdr10", "hdr10plus", "hlg" };

        /// <summary>What an HDR type is called in the Info.</summary>
        static readonly Dictionary<string, string> HdrNames = new Dictionary<string, string> { ["hdr10"] = "HDR10", ["hdr10plus"] = "HDR10+", ["hlg"] = "HLG" };

        /// <summary>Navi's own limit ("Automatisch"): the decoders take 80 Mbit/s, the TV's network may not; an FHD panel 40.</summary>
        const int MaxBitrate = 60_000_000, FhdBitrate = 40_000_000;

        /// <summary>Tizen below 6.5 fails files of more than 32 streams (jellyfin-web).</summary>
        const int OldStreamLimit = 32;

        sealed class Built
        {
            public DeviceFacts Facts;
            public TvCodecs Codecs;
            public PlaybackDevice Device;
            public string Summary;
        }

        static volatile Built current;

        /// <summary>
        /// The generation's table for [f]: the 2019 UHD base (also for older and unknown TVs), AV1 from 2020, HEVC level
        /// 5.2 from 2023, no stream limit from Tizen 6.5, then every codec capped at 1920×1080 and 40 Mbit/s on an FHD or
        /// unknown panel.
        /// </summary>
        public static TvCodecs For(DeviceFacts f)
        {
            int year = f.Year > 0 ? f.Year : 2019;
            bool fhd = f.PanelWidth <= 1920 || f.PanelHeight <= 1080;
            int w = fhd ? 1920 : 3840, h = fhd ? 1080 : 2160;
            var video = new List<VideoCodecCaps>
            {
                new VideoCodecCaps("h264", w, h, profiles: new[] { "high", "main", "baseline", "constrained baseline" }, level: 51),
                new VideoCodecCaps("hevc", w, h, tenBit: true, hdr: Hdr, profiles: new[] { "main", "main 10" }, level: year >= 2023 ? 156 : 153),
                new VideoCodecCaps("vp9", w, h, tenBit: true, hdr: Hdr, profiles: new[] { "profile 0", "profile 2" }),
            };
            if (year >= 2020) video.Add(new VideoCodecCaps("av1", w, h, tenBit: true, hdr: Hdr, profiles: new[] { "main" }));
            // MPEG-2 and VC-1 at 1080p only (MPEG-4 ASP is left to the server: "New Samsung TV don't support XviD/DivX").
            video.Add(new VideoCodecCaps("mpeg2video", 1920, 1080));
            video.Add(new VideoCodecCaps("vc1", 1920, 1080));
            var platform = f.PlatformNumber;
            bool limit = platform > 0 ? platform < 6.5 : year < 2022;
            var id = (year >= 2023 ? "2023" : year >= 2020 ? "2020" : "2019") + (fhd ? "-fhd" : "-uhd");
            return new TvCodecs(id, video, Audio, Containers, HlsVideo, Hdr, ContainerAudio, fhd ? FhdBitrate : MaxBitrate, limit ? OldStreamLimit : 0);
        }

        /// <summary>The device for [f] (pure; <see cref="Use"/> keeps one per process).</summary>
        public static PlaybackDevice Build(DeviceFacts f) => Make(f).Device;

        static Built Make(DeviceFacts f)
        {
            var t = For(f);
            var main = t.Video.Where(v => v.Codec == "h264" || v.Codec == "hevc" || v.Codec == "vp9" || v.Codec == "av1").ToList();
            var biggest = main.OrderByDescending(v => (long)v.MaxWidth * v.MaxHeight).FirstOrDefault();
            var device = new PlaybackDevice(
                "Navi (Samsung " + (f.ModelName.Length > 0 ? f.ModelName : "TV") + ")",
                t.Video.Select(v => v.Codec), t.Audio, t.Containers,
                biggest?.MaxWidth ?? 1920, biggest?.MaxHeight ?? 1080,
                hdr: t.Hdr, maxBitrate: t.MaxBitrate, maxAudioChannels: 6, video: t.Video, containerAudio: t.ContainerAudio,
                hlsVideoCodecs: t.HlsVideo, maxStreams: t.MaxStreams);
            var summary = "table " + t.Id + " (" + (f.Model.Length > 0 ? f.Model : "model ?") + ", platform " + (f.Platform.Length > 0 ? f.Platform : "?") +
                ", panel " + (f.PanelWidth > 0 ? f.PanelWidth + "x" + f.PanelHeight : "?") + "); video " +
                string.Join("; ", t.Video.Select(v => v.Codec + " " + v.MaxWidth + "x" + v.MaxHeight + (v.Level > 0 ? " level " + v.Level : "") +
                    (v.TenBit ? " 10-bit" : "") + (v.Hdr.Count > 0 ? " " + string.Join("/", v.Hdr) : "") +
                    (v.Profiles.Count > 0 ? " [" + string.Join(", ", v.Profiles) + "]" : ""))) +
                "; audio " + string.Join(",", t.Audio) + ", 6 ch; containers " + string.Join(",", t.Containers) + "; HLS " + string.Join(",", t.HlsVideo) +
                "; " + (t.MaxBitrate / 1_000_000) + " Mbit/s; streams " + (t.MaxStreams > 0 ? "≤ " + t.MaxStreams : "any");
            return new Built { Facts = f, Codecs = t, Device = device, Summary = summary };
        }

        /// <summary>Keeps the device for [f] for the process (the probe's answer, once); logs <see cref="Summary"/>.</summary>
        public static PlaybackDevice Use(DeviceFacts f)
        {
            var b = Make(f ?? DeviceFacts.Assumed);
            current = b;
            PluginRegistry.Log("player: device caps: " + b.Summary);
            return b.Device;
        }

        static Built Now() => current ?? (current = Make(DeviceFacts.Assumed));

        /// <summary>What this TV plays: the probe's answer (<see cref="Use"/>), until then <see cref="DeviceFacts.Assumed"/>'s.</summary>
        public static PlaybackDevice Current => Now().Device;

        /// <summary>The facts <see cref="Current"/> is built from.</summary>
        public static DeviceFacts Facts => Now().Facts;

        /// <summary>One line for <c>/diag</c> and the log (Android's "device caps:" line).</summary>
        public static string Summary => Now().Summary;

        /// <summary>
        /// The screen's output for the player's Info: the panel and the HDR types it takes; no refresh rate (no API reads
        /// the display mode) and no passthrough list (the TV decodes the sound itself: <see cref="OutputFacts.Tv"/>).
        /// </summary>
        public static OutputFacts Output(DeviceFacts f) =>
            new OutputFacts(f.PanelWidth, f.PanelHeight, 0f, Hdr.Select(x => HdrNames[x]).ToList(), new string[0], 6, tv: true);

        /// <summary><see cref="Output"/> of the facts in use.</summary>
        public static OutputFacts OutputNow => Output(Facts);
    }
}
