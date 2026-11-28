using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Player;
using static Check;

/// <summary>
/// Android's PlayerMenuTest (player/PlayerPrefs, PlayerText and the menu's speed rules on a session; German texts, the
/// owner's), case by case; then Tizen's: the series memory's file, the Info of a TV's own output.
/// </summary>
static class PlayerMenuChecks
{
    static MediaTrack Track(int i, string lang, string codec = null, int channels = 0, bool isDefault = false, bool forced = false, bool sdh = false,
        bool external = false, bool picture = false, string title = null) =>
        new MediaTrack(i, "label " + i, lang, isDefault, codec, channels, forced, sdh, external, picture, title);

    static PlaybackSource Src(IReadOnlyList<MediaTrack> audio = null, IReadOnlyList<MediaTrack> subs = null, int? audioIndex = -999,
        int? subtitleIndex = -1, PlayMethod method = PlayMethod.DirectPlay, IReadOnlyDictionary<int, string> external = null, StreamFacts facts = null,
        int width = 0, int height = 0, string hdr = null)
    {
        audio = audio ?? new MediaTrack[0];
        subs = subs ?? new MediaTrack[0];
        return new PlaybackSource("i", "http://s/v", new Dictionary<string, string>(), method, 0, 600_000, "Film", audioTracks: audio, subtitleTracks: subs,
            audioIndex: audioIndex == -999 ? audio.FirstOrDefault(t => t.IsDefault)?.Index : audioIndex, subtitleIndex: subtitleIndex,
            subtitles: external ?? subs.Where(t => !t.Picture).ToDictionary(t => t.Index, t => "u" + t.Index), facts: facts, width: width, height: height, hdr: hdr);
    }

    static readonly MediaTrack Ger = Track(1, "ger", "ac3", 6, isDefault: true);
    static readonly MediaTrack Eng = Track(2, "eng", "aac", 2);
    static readonly MediaTrack EngComment = Track(3, "eng", "aac", 2, title: "Commentary");
    static readonly MediaTrack SubGer = Track(10, "ger", "subrip");
    static readonly MediaTrack SubGerPgs = Track(11, "ger", "pgssub", picture: true, isDefault: true);
    static readonly MediaTrack SubEngForced = Track(12, "eng", "subrip", forced: true);
    static readonly MediaTrack SubGerForced = Track(13, "ger", "subrip", forced: true);
    static readonly MediaTrack SubEng = Track(14, "eng", "subrip");

    static void Run() => PlayerTest.German(() =>
    {
        Labels();
        Starting();
        Memory();
        Speed();
        Info();
    });

    static void Labels()
    {
        // languages
        Eq("deu", Langs.Norm("ger"), "langs: 639-2/B → T");
        Eq("deu", Langs.Norm("de"), "langs: 639-1 → 639-2/T");
        Eq("deu", Langs.Norm("de-CH"), "langs: a region dropped");
        Eq("fra", Langs.Norm("fre"), "langs: fre");
        Eq(null, Langs.Norm("und"), "langs: und = none");
        Eq(null, Langs.Norm(""), "langs: empty = none");
        True(Langs.Same("eng", "en"), "langs: eng = en");
        True(!Langs.Same(null, null), "langs: two unknowns are not the same");
        Eq("Deutsch", Langs.Name("ger", "de"), "langs: Deutsch");
        Eq("Englisch", Langs.Name("eng", "de"), "langs: Englisch");
        Eq("Französisch", Langs.Name("fr", "de"), "langs: Französisch");
        Eq(null, Langs.Name("qqq", "de"), "langs: unknown code");
        Eq("Swiss German", Langs.Name("gsw", "en"), "langs: a three-letter code in English");
        Eq("Rätoromanisch", Langs.Name("roh", "de"), "langs: Romansh");
        // trackLabels
        Eq("Deutsch · E-AC3 · 5.1", PlayerText.Audio(Track(1, "ger", "eac3", 6), 1), "label: audio with facts");
        Eq("Englisch · AAC · Stereo · Kommentar", PlayerText.Audio(Track(2, "eng", "aac", 2, title: "Director's Commentary"), 2), "label: commentary");
        Eq("Spur 3 · DTS · 7.1", PlayerText.Audio(Track(3, null, "dts", 8), 3), "label: no language");
        // A library without facts keeps its own wording.
        Eq("label 4", PlayerText.Audio(Track(4, "ger"), 4), "label: the library's own");
        Eq("Englisch · Erzwungen · Extern", PlayerText.Subtitle(Track(5, "eng", "subrip", forced: true, external: true), 1), "label: forced, external");
        Eq("Deutsch · SDH", PlayerText.Subtitle(Track(6, "ger", "subrip", sdh: true), 2), "label: SDH");
        Eq("Deutsch · Bilduntertitel", PlayerText.Subtitle(Track(7, "ger", "pgssub", picture: true), 3), "label: picture subtitle");
        Eq("Spur 2", PlayerText.Local("und", 2), "label: a platform track without language");
        Eq("Italienisch", PlayerText.Local("it", 1), "label: a platform track's language");
        // speedDelayQualityPicture
        Eq("0.5,0.75,1,1.25,1.5,2", string.Join(",", Speeds.All.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))), "speeds");
        Eq("Normal", PlayerText.Speed(1f), "speed: normal");
        Eq("0,5×", PlayerText.Speed(0.5f), "speed: 0,5×");
        Eq("1,25×", PlayerText.Speed(1.25f), "speed: 1,25×");
        Eq("2×", PlayerText.Speed(2f), "speed: 2×");
        Eq("0 s", PlayerText.Delay(0), "delay: none");
        Eq("+0,25 s", PlayerText.Delay(250), "delay: +0,25 s");
        Eq("−1,5 s", PlayerText.Delay(-1500), "delay: −1,5 s");
        Eq("+2 s", PlayerText.Delay(2000), "delay: +2 s");
        Eq("Höchstens 10 Mbit/s", PlayerText.QualityText(10_000_000), "quality: a limit");
        Eq("Original (Direktwiedergabe)", PlayerText.QualityText(Quality.Original), "quality: original");
        Eq("Füllen", PlayerText.FitText(Fit.Fill), "fit: Füllen");
        Eq("Gross", PlayerText.SubtitleSize("large"), "subtitle size: Gross");
        Eq("Halbtransparent", PlayerText.SubtitleBackground("box"), "subtitle background: Halbtransparent");
        Eq("fill", Fits.Id(Fit.Fill), "fit: the API's name");
        Eq(Fit.Contain, Fits.Of("fit"), "fit: Android's FIT");
        Eq(null, Fits.Of("zoom"), "fit: unknown");
        // qualityAsksTheServerForALimit
        // Only the steps below the file's bit rate change anything.
        Eq(string.Join(",", new[] { Quality.Original, Quality.Auto, 10_000_000, 6_000_000, 4_000_000, 2_000_000 }), string.Join(",", Quality.Options(12_000_000)),
            "quality: steps below the file");
        Eq(2 + Quality.Steps.Count, Quality.Options(0).Count, "quality: all steps when unknown");
        Eq(Quality.Unlimited, Quality.MaxBitrate(Quality.Original, 60_000_000), "quality: original = unlimited");
        Eq(60_000_000, Quality.MaxBitrate(Quality.Auto, 60_000_000), "quality: auto = the TV's");
        Eq(6_000_000, Quality.MaxBitrate(6_000_000, 60_000_000), "quality: a step");
        // pictureSizes
        string S(Fit f, int vw, int vh) { var p = Fits.Size(f, vw, vh, 1920, 1080); return Fits.Width(p) + "x" + Fits.Height(p); }
        Eq("1920x800", S(Fit.Contain, 1920, 800), "picture: fit wide");
        Eq("1440x1080", S(Fit.Contain, 640, 480), "picture: fit 4:3");
        Eq("1920x1440", S(Fit.Fill, 640, 480), "picture: fill 4:3");
        Eq("2592x1080", S(Fit.Fill, 1920, 800), "picture: fill wide");
        Eq("1920x1080", S(Fit.Stretch, 640, 480), "picture: stretch");
        // previousEpisode (Android's PlayerMenu.Episodes, in Core here)
        var l = new List<MediaItem> { new FakeItem("a", "A"), new FakeItem("b", "B"), new FakeItem("c", "C") };
        Eq("b", Episodes.Before(l, "c")?.Id, "episodes: the one before");
        Eq(null, Episodes.Before(l, "a"), "episodes: none before the first");
        Eq(null, Episodes.Before(l, "z"), "episodes: not in the list");
    }

    static void Starting()
    {
        // audioByLanguage
        {
            var s = Src(audio: new[] { Ger, EngComment, Eng });
            Eq(1, Tracks.Choose(s, new TrackPrefs(), null, "de").Audio, "audio: the server's");
            // English preferred: the English track, never the commentary.
            Eq(2, Tracks.Choose(s, new TrackPrefs(audioLanguage: "en"), null, "de").Audio, "audio: English, not the commentary");
            // A language the file lacks: the server's choice.
            Eq(1, Tracks.Choose(s, new TrackPrefs(audioLanguage: "fr"), null, "de").Audio, "audio: a language the file lacks");
            // The series remembers English (only with perSeries).
            var memo = new SeriesChoice("eng", null);
            Eq(2, Tracks.Choose(s, new TrackPrefs(), memo, "de").Audio, "audio: the series remembers English");
            Eq(1, Tracks.Choose(s, new TrackPrefs(perSeries: false), memo, "de").Audio, "audio: not without perSeries");
        }
        // subtitleModes
        {
            var s = Src(audio: new[] { Ger, Eng }, subs: new[] { SubGerPgs, SubGer, SubEngForced, SubGerForced, SubEng }, subtitleIndex: 11);
            Eq(11, Tracks.Choose(s, new TrackPrefs(subtitleMode: "default"), null, "de").Subtitle, "subs default: the server's");
            Eq(-1, Tracks.Choose(s, new TrackPrefs(subtitleMode: "off"), null, "de").Subtitle, "subs off");
            // Always: the subtitle language (Navi's when empty), text before picture, not a forced one.
            Eq(10, Tracks.Choose(s, new TrackPrefs(subtitleMode: "always"), null, "de").Subtitle, "subs always: Navi's language, text");
            Eq(14, Tracks.Choose(s, new TrackPrefs(subtitleMode: "always", subtitleLanguage: "en"), null, "de").Subtitle, "subs always: English");
            Eq(11, Tracks.Choose(s, new TrackPrefs(subtitleMode: "always", subtitleLanguage: "ja"), null, "de").Subtitle, "subs always: none in Japanese");
            // Forced only: a forced track in the audio's language (German audio → the German forced one).
            Eq(13, Tracks.Choose(s, new TrackPrefs(subtitleMode: "forced"), null, "fr").Subtitle, "subs forced: the audio's language");
            var english = Tracks.Choose(s, new TrackPrefs(audioLanguage: "en", subtitleMode: "forced"), null, "fr");
            Eq(2, english.Audio, "subs forced: English audio");
            Eq(12, english.Subtitle, "subs forced: English forced");
            Eq(-1, Tracks.Choose(Src(audio: new[] { Ger }, subs: new[] { SubGer, SubEng }), new TrackPrefs(subtitleMode: "forced"), null, "fr").Subtitle,
                "subs forced: none");
        }
        // seriesRemembersSubtitles
        {
            var s = Src(audio: new[] { Ger, Eng }, subs: new[] { SubGer, SubEng }, subtitleIndex: 10);
            Eq(-1, Tracks.Choose(s, new TrackPrefs(), new SeriesChoice("deu", null, subtitleOff: true), "de").Subtitle, "series: subtitles off");
            Eq(14, Tracks.Choose(s, new TrackPrefs(), new SeriesChoice(null, "eng"), "de").Subtitle, "series: English subtitles");
            // Remembered forced, the file has none: the mode decides.
            Eq(10, Tracks.Choose(s, new TrackPrefs(), new SeriesChoice(null, "eng", forced: true), "de").Subtitle, "series: forced missing, the mode");
            var r = Tracks.Remember(s, 2, 14);
            Eq("eng", r.Audio, "series remember: audio");
            Eq("eng", r.Subtitle, "series remember: subtitle");
            True(!r.SubtitleOff, "series remember: on");
            True(Tracks.Remember(s, 1, -1).SubtitleOff, "series remember: off");
        }
        // whenTheChoiceNeedsANewStream
        {
            var subs = new[] { SubGer, SubGerPgs };
            var direct = Src(audio: new[] { Ger, Eng }, subs: subs);
            True(!Tracks.NeedsNewStream(direct, new TrackChoice(2, -1)), "new stream: direct play switches audio itself");
            True(!Tracks.NeedsNewStream(direct, new TrackChoice(1, 10)), "new stream: a text subtitle is Navi's");
            True(Tracks.NeedsNewStream(direct, new TrackChoice(1, 11)), "new stream: a picture subtitle is burnt in");
            var hls = Src(audio: new[] { Ger, Eng }, subs: subs, method: PlayMethod.DirectStream, facts: new StreamFacts(outContainer: "ts"));
            True(Tracks.NeedsNewStream(hls, new TrackChoice(2, -1)), "new stream: HLS carries one audio");
            True(!Tracks.NeedsNewStream(hls, new TrackChoice(1, 10)), "new stream: HLS with a text subtitle");
            var staticStream = Src(audio: new[] { Ger, Eng }, method: PlayMethod.DirectStream, facts: new StreamFacts());
            True(!Tracks.NeedsNewStream(staticStream, new TrackChoice(2, -1)), "new stream: a static stream has every track");
            // A burnt-in subtitle goes away only with a new stream.
            var burned = Src(audio: new[] { Ger }, subs: subs, subtitleIndex: 11, method: PlayMethod.Transcode);
            True(Tracks.NeedsNewStream(burned, new TrackChoice(1, 10)), "new stream: away from a burnt-in one");
            True(!Tracks.NeedsNewStream(burned, new TrackChoice(1, 11)), "new stream: the burnt-in one stays");
        }
    }

    static void Memory()
    {
        // seriesMemoryKeepsTheLatest
        {
            string stored = null;
            var m = new SeriesMemory(() => stored, v => stored = v);
            m.Put("s1", new SeriesChoice("eng", "deu", forced: true));
            var again = new SeriesMemory(() => stored, v => stored = v);
            var c = again.Get("s1");
            Eq("eng", c?.Audio, "memory: audio");
            Eq("deu", c?.Subtitle, "memory: subtitle");
            True(c?.Forced == true, "memory: forced");
            Eq(null, again.Get("other"), "memory: another series");
            Eq(null, again.Get(null), "memory: no series");
            for (int i = 0; i <= SeriesMemory.Max; i++) again.Put("x" + i, new SeriesChoice("deu", null, subtitleOff: true));
            Eq(null, again.Get("s1"), "memory: the oldest goes");
            Eq(null, again.Get("x0"), "memory: the next oldest too");
            True(again.Get("x" + SeriesMemory.Max)?.SubtitleOff == true, "memory: the newest stays");
            Eq(SeriesMemory.Max, ((Dictionary<string, object>)Json.Parse(stored)).Count, "memory: at most 100");
        }
        // Tizen: the app's file (navi_player.json, written off the main thread), read by the next process.
        {
            var dir = Path.Combine(Check.Dir, "player");
            Directory.CreateDirectory(dir);
            var m = SeriesMemory.ForApp(dir);
            m.Put("s9", new SeriesChoice("fra", null, subtitleOff: true));
            var file = Path.Combine(dir, "navi_player.json");
            for (int i = 0; i < 100 && !File.Exists(file); i++) System.Threading.Thread.Sleep(20);
            System.Threading.Thread.Sleep(50);
            var later = SeriesMemory.ForApp(dir).Get("s9");
            Eq("fra", later?.Audio, "memory file: read back");
            True(later?.SubtitleOff == true, "memory file: subtitles off");
            True(File.ReadAllText(file).StartsWith("{\"series\":{"), "memory file: Android's key");
        }
    }

    static void Speed()
    {
        // speedWhilePlaying
        {
            var rig = new Rig().Playing();
            True(rig.Session.SetSpeed(1.5f), "speed: set while playing");
            Eq("1.5", string.Join(",", rig.Engine.Speeds.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))), "speed: on the platform");
            Eq(1.5f, rig.Session.Speed, "speed: kept");
            // Back to normal needs a call too.
            True(rig.Session.SetSpeed(1f), "speed: normal again");
            Eq("1.5,1", string.Join(",", rig.Engine.Speeds.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))), "speed: 1× on the platform");
        }
        // speedPausedOrBeforeTheStartWaits
        {
            var rig = new Rig();
            rig.Session.Open();
            rig.Engine.Say(e => e.OnPrepared());
            // Kept until it plays: the platform would start a paused player.
            True(rig.Session.SetSpeed(2f), "speed before the start: kept");
            Eq(0, rig.Engine.Speeds.Count, "speed before the start: not yet on the platform");
            rig.Session.Begin(0);
            Eq("2", string.Join(",", rig.Engine.Speeds), "speed: applied at the start");
            rig.Session.Pause();
            True(rig.Session.SetSpeed(0.5f), "speed paused: kept");
            Eq("2", string.Join(",", rig.Engine.Speeds), "speed paused: not on the platform");
            True(!rig.Engine.Playing, "speed paused: still paused");
            rig.Session.Resume();
            Eq("2,0.5", string.Join(",", rig.Engine.Speeds.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))), "speed: applied at the resume");
        }
        // refusedSpeedKeepsTheOld
        {
            Speeds.Reset();
            var rig = new Rig().Playing();
            rig.Engine.RefuseSpeed = true;
            True(!rig.Session.SetSpeed(2f), "speed refused: false");
            Eq(1f, rig.Session.Speed, "speed refused: 1×");
            Eq(0, rig.Engine.Speeds.Count, "speed refused: nothing on the platform");
            // Refused at the start of a stream (kept from the stream before): 1× again, nothing else changes.
            var next = new Rig();
            next.Engine.RefuseSpeed = true;
            next.Session.SetSpeed(1.5f);
            next.Playing();
            Eq(1f, next.Session.Speed, "speed refused at the start: 1×");
            True(next.Engine.Playing, "speed refused at the start: plays");
            Speeds.Reset();
        }
    }

    static void Info()
    {
        // infoOfATranscode
        {
            var dts = Track(1, "ger", "dts", 6, isDefault: true);
            var facts = new StreamFacts(container: "mkv", bitrate: 6_300_000, videoCodec: "hevc", videoProfile: "Main 10", videoBitDepth: 10,
                videoRange: "DOVIWithEL", sourceWidth: 1920, sourceHeight: 1080, sourceFrameRate: 23.976f, outContainer: "ts",
                outVideoCodec: "h264", outAudioCodec: "aac", outAudioChannels: 2, outBitrate: 8_000_000,
                reasons: new[] { TranscodeReason.VideoRange, TranscodeReason.AudioCodec });
            var s = Src(audio: new[] { dts }, subs: new[] { SubGer }, method: PlayMethod.Transcode, facts: facts, width: 1920, height: 1080);
            var rows = PlayerText.Info(s, 1, 10, 1.5f, 10_000_000, 1920, 1080,
                new OutputFacts(3840, 2160, 50f, new[] { "HDR10", "HLG" }, new[] { "ac3", "eac3" }, 6)).ToDictionary(p => p.Key, p => p.Value);
            Eq("Umwandlung durch den Server", Get(rows, "Wiedergabe"), "info: method");
            Eq("HDR-Format, Tonformat", Get(rows, "Grund"), "info: reasons");
            Eq("MKV → TS (HLS)", Get(rows, "Container"), "info: container");
            Eq("HEVC Main 10 · 1920×1080 · 10 Bit · Dolby Vision · 23,976 fps → H.264 · 1920×1080 · SDR", Get(rows, "Video"), "info: video");
            Eq("Deutsch · DTS · 5.1 → AAC Stereo", Get(rows, "Ton"), "info: audio");
            Eq("Deutsch", Get(rows, "Untertitel"), "info: subtitle");
            Eq("6,3 Mbit/s → 8,0 Mbit/s", Get(rows, "Bitrate"), "info: bit rate");
            Eq("Höchstens 10 Mbit/s", Get(rows, "Qualität"), "info: quality");
            Eq("1,5×", Get(rows, "Geschwindigkeit"), "info: speed");
            Eq("3840×2160 · 50 Hz · HDR10, HLG", Get(rows, "Ausgabe der Box"), "info: the box's output");
            Eq("AC3, E-AC3 · 5.1", Get(rows, "Ton-Durchleitung"), "info: passthrough");
            var plain = PlayerText.Info(Src(audio: new[] { Ger }), 1, -1, 1f, Quality.Auto, 0, 0, null).ToDictionary(p => p.Key, p => p.Value);
            Eq("Direktwiedergabe", Get(plain, "Wiedergabe"), "info plain: method");
            Eq("Aus", Get(plain, "Untertitel"), "info plain: subtitles off");
            True(!plain.ContainsKey("Grund") && !plain.ContainsKey("Geschwindigkeit"), "info plain: no reason, no speed");
        }
        // Tizen: the TV is its own output (DeviceCaps.Output): its screen, and its own sound settings.
        {
            var rows = PlayerText.Info(Src(audio: new[] { Ger }), 1, -1, 1f, Quality.Auto, 3840, 2160,
                DeviceCaps.Output(new DeviceFacts(platform: "5.0", panelWidth: 3840, panelHeight: 2160))).ToDictionary(p => p.Key, p => p.Value);
            Eq("3840×2160 · HDR10, HDR10+, HLG", Get(rows, "Bildschirm"), "info tv: the screen, no refresh rate");
            True(!rows.ContainsKey("Ausgabe der Box"), "info tv: no box");
            Eq("Sache des Fernsehers (seine Tonausgabe)", Get(rows, "Ton-Durchleitung"), "info tv: passthrough is the TV's");
            Eq("3840×2160", Get(rows, "Dekodiert"), "info tv: decoded");
        }
    }

    static string Get(Dictionary<string, string> rows, string k) => rows.TryGetValue(k, out var v) ? v : "(none: " + string.Join(", ", rows.Keys) + ")";
}
