using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Player;
using Navi.Core.Plugins.Jellyfin;
using static Check;

/// <summary>
/// Tizen's DeviceCaps (docs/research/player-tizen.md §3): the TV API's facts, the table per model year and panel, the
/// device the library resolves with (and Jellyfin's profile from it), the screen's output for the Info. Android measures
/// its decoders instead (no JVM test there).
/// </summary>
static class DeviceCapsChecks
{
    /// <summary>The shape of the TV API's answer (made-up values; which fields the Q60R and the Frame send: device check 1 / F1).</summary>
    static string Api(string model, string modelName, string resolution) =>
        "{\"device\":{\"FrameTVSupport\":\"false\",\"OS\":\"Tizen\",\"ip\":\"10.0.0.2\",\"model\":\"" + model + "\",\"modelName\":\"" + modelName +
        "\",\"name\":\"[TV] Samsung\",\r\n\"resolution\":\"" + resolution + "\",\"type\":\"Samsung SmartTV\"},\"type\":\"Samsung SmartTV\"}";

    static VideoCodecCaps Codec(PlaybackDevice d, string c) => d.Video.FirstOrDefault(v => v.Codec == c);

    static void Run()
    {
        Facts();
        Tables();
        Profile();
    }

    static void Facts()
    {
        var q60 = DeviceFacts.Parse(Api("19_MUSEL_UHD", "QE65Q60RATXZG", "3840x2160"), "5.0");
        Eq(2019, q60.Year, "facts: the year from the model code");
        Eq("QE65Q60RATXZG", q60.ModelName, "facts: model name");
        Eq(3840, q60.PanelWidth, "facts: panel width (control characters dropped)");
        Eq(2160, q60.PanelHeight, "facts: panel height");
        var frame = DeviceFacts.Parse(Api("23_PONTUSM_FHD", "QE32LS03CBUXXN", ""), "7.0");
        Eq(2023, frame.Year, "facts: the Frame's year");
        Eq(1920, frame.PanelWidth, "facts: no resolution, the model's panel class");
        // An OS upgrade from 2023 on: the model code wins over the platform's year.
        Eq(2023, DeviceFacts.Parse(Api("23_X_UHD", "", "3840x2160"), "8.0").Year, "facts: the model's year over the platform's");
        // The probe failed: the platform alone.
        var bare = DeviceFacts.Parse(null, "5.5");
        Eq(2020, bare.Year, "facts: the platform's year");
        Eq(0, bare.PanelWidth, "facts: panel unknown");
        Eq(0, DeviceFacts.Parse("not json", "").Year, "facts: nothing known");
    }

    static void Tables()
    {
        // The Q60R: 2019 UHD, Legacy.Device's answer (the port's fixed device until now).
        var q60 = DeviceCaps.For(DeviceFacts.Parse(Api("19_MUSEL_UHD", "QE65Q60RATXZG", "3840x2160"), "5.0"));
        Eq("2019-uhd", q60.Id, "table: the Q60R");
        Eq("h264,hevc,vp9,mpeg2video,vc1", string.Join(",", q60.Video.Select(v => v.Codec)), "table 2019: no AV1");
        Eq(153, q60.Video.Single(v => v.Codec == "hevc").Level, "table 2019: HEVC level 5.1");
        Eq(32, q60.MaxStreams, "table 2019: at most 32 streams");
        Eq(60_000_000, q60.MaxBitrate, "table 2019: 60 Mbit/s");
        True(!q60.Audio.Contains("dts") && !q60.Audio.Contains("truehd") && !q60.Audio.Contains("flac"), "table: no DTS, TrueHD, FLAC in video");
        True(q60.ContainerAudio["mkv"].Contains("eac3"), "table: MKV takes E-AC3");
        Eq("vorbis,opus", string.Join(",", q60.ContainerAudio["webm"]), "table: WebM takes Vorbis and Opus");
        // The Frame: 2023, FHD panel: every codec capped at 1080p and 40 Mbit/s until device check F2.
        var frame = DeviceCaps.For(DeviceFacts.Parse(Api("23_PONTUSM_FHD", "QE32LS03CBUXXN", "1920x1080"), "7.0"));
        Eq("2023-fhd", frame.Id, "table: the Frame");
        True(frame.Video.All(v => v.MaxWidth <= 1920 && v.MaxHeight <= 1080), "table fhd: every codec at 1080p");
        Eq(40_000_000, frame.MaxBitrate, "table fhd: 40 Mbit/s");
        True(frame.Video.Any(v => v.Codec == "av1"), "table 2023: AV1");
        Eq(156, frame.Video.Single(v => v.Codec == "hevc").Level, "table 2023: HEVC level 5.2");
        Eq(0, frame.MaxStreams, "table 2023: no stream limit");
        // 2022 (Tizen 6.5): no stream limit; 2021 (6.0): still 32; an unknown TV: the 2019 table at 1080p.
        Eq(0, DeviceCaps.For(new DeviceFacts(platform: "6.5", panelWidth: 3840, panelHeight: 2160)).MaxStreams, "table: Tizen 6.5 has no limit");
        Eq(32, DeviceCaps.For(new DeviceFacts(platform: "6.0", panelWidth: 3840, panelHeight: 2160)).MaxStreams, "table: Tizen 6.0 has the limit");
        Eq("2019-fhd", DeviceCaps.For(DeviceFacts.Parse(null, "")).Id, "table: an unknown TV is the weakest");

        // The device the library resolves with.
        var d = DeviceCaps.Build(DeviceFacts.Parse(Api("19_MUSEL_UHD", "QE65Q60RATXZG", "3840x2160"), "5.0"));
        Eq("Navi (Samsung QE65Q60RATXZG)", d.Name, "device: named after the model");
        Eq(3840, d.MaxWidth, "device: 4K");
        Eq(6, d.MaxAudioChannels, "device: 5.1 (the TV decodes Dolby)");
        Eq("h264,hevc", string.Join(",", d.HlsVideoCodecs.OrderBy(x => x)), "device: HLS in H.264 or HEVC");
        Eq(32, d.MaxStreams, "device: the stream limit");
        True(Codec(d, "hevc").TenBit && Codec(d, "hevc").Hdr.Contains("hdr10plus"), "device: HEVC 10-bit with HDR");
        Eq(0, Codec(d, "h264").Hdr.Count, "device: no HDR in H.264");
        True(d.Hdr.Contains("hdr10") && d.Hdr.Contains("hlg") && !d.Hdr.Contains("dovi"), "device: HDR10/HLG, never Dolby Vision");
        // Until the probe has read the TV: the Q60R's table (what the pages passed before, Legacy.Device).
        var assumed = DeviceCaps.Build(DeviceFacts.Assumed);
        Eq("2019-uhd", DeviceCaps.For(DeviceFacts.Assumed).Id, "assumed: the Q60R's table");
        Eq(3840, assumed.MaxWidth, "assumed: 4K");
        // Use keeps the probe's answer for the process; Qualität lowers only the bit rate.
        DeviceCaps.Use(DeviceFacts.Parse(Api("23_PONTUSM_FHD", "QE32LS03CBUXXN", "1920x1080"), "7.0"));
        Eq("Navi (Samsung QE32LS03CBUXXN)", DeviceCaps.Current.Name, "use: the probe's device");
        True(DeviceCaps.Summary.StartsWith("table 2023-fhd (23_PONTUSM_FHD, platform 7.0, panel 1920x1080); video h264 1920x1080 level 51"), "use: the summary line");
        Eq(1920, DeviceCaps.OutputNow.Width, "use: the output's panel");
        True(DeviceCaps.OutputNow.Tv && DeviceCaps.OutputNow.RefreshRate == 0f, "output: the TV's own, no refresh rate");
        Eq("HDR10,HDR10+,HLG", string.Join(",", DeviceCaps.OutputNow.Hdr), "output: the HDR types");
        Eq(4_000_000, DeviceCaps.Current.WithMaxBitrate(Quality.MaxBitrate(4_000_000, DeviceCaps.Current.MaxBitrate)).MaxBitrate, "use: quality step");
        DeviceCaps.Use(DeviceFacts.Assumed);
    }

    /// <summary>Jellyfin's profile from the Q60R's device: Tizen's three facts reach it (P08's JfPlayback).</summary>
    static void Profile()
    {
        var p = Json.Parse(Json.Write(JfPlayback.DeviceProfile(DeviceCaps.Build(DeviceFacts.Assumed))));
        var mkv = p.Arr("DirectPlayProfiles").Objects().Single(o => o.Str("Container").StartsWith("mkv"));
        True(mkv.Str("AudioCodec").Split(',').Contains("eac3"), "profile: MKV plays E-AC3 directly");
        True(!mkv.Str("AudioCodec").Split(',').Contains("dts"), "profile: no DTS");
        True(p.Arr("ContainerProfiles").Objects().Any(o => o.Arr("Conditions").Objects().Any(c => c.Str("Property") == "NumStreams" && c.Str("Value") == "32")),
            "profile: at most 32 streams");
        var hls = p.Arr("TranscodingProfiles").Objects().First(o => o.Str("Type") == "Video");
        True(hls.Str("VideoCodec").Split(',').Contains("hevc"), "profile: HLS may carry HEVC");
        // The same profile as P08's fixed 2019 table (JfTest.Q60R, Legacy.Device until now): the pages' answers stay.
        var fixedOne = Json.Parse(Json.Write(JfPlayback.DeviceProfile(JfTest.Q60R)));
        foreach (var key in new[] { "DirectPlayProfiles", "TranscodingProfiles", "ContainerProfiles", "CodecProfiles", "SubtitleProfiles" })
            Eq(Json.Write(fixedOne.Arr(key)), Json.Write(p.Arr(key)), "profile: " + key + " as the fixed table's");
    }
}
