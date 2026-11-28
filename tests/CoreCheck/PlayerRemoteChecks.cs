using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Player;
using static Check;

/// <summary>
/// Android's PlayerRemoteTest (the control API's track choices in the player: by index or language, and at the start),
/// case by case; then the state and the commands against a fake player screen (P28's routes call them).
/// </summary>
static class PlayerRemoteChecks
{
    static MediaTrack Track(int i, string lang, bool isDefault = false, bool forced = false, bool sdh = false, bool picture = false, string title = null) =>
        new MediaTrack(i, "label " + i, lang, isDefault, null, 0, forced, sdh, false, picture, title);

    static readonly MediaTrack[] Audio = { Track(1, "ger"), Track(2, "eng", isDefault: true), Track(3, "eng", title: "Director's commentary") };
    static readonly MediaTrack[] Subs = { Track(4, "ger", forced: true), Track(5, "ger", picture: true), Track(6, "ger"), Track(7, "eng", sdh: true) };

    static PlaybackSource Src() => new PlaybackSource("i", "http://s/v", new Dictionary<string, string>(), PlayMethod.DirectPlay, 0, 600_000, "Film",
        audioTracks: Audio, subtitleTracks: Subs, audioIndex: 2, subtitleIndex: -1);

    static void Run()
    {
        // byIndex
        Eq(3, PlayerRemote.Pick(Audio, new TrackArg.Index(3), subtitles: false), "pick: audio by index");
        Eq(null, PlayerRemote.Pick(Audio, new TrackArg.Index(9), subtitles: false), "pick: no such index");
        Eq(5, PlayerRemote.Pick(Subs, new TrackArg.Index(5), subtitles: true), "pick: subtitle by index");
        // byLanguage
        // 639-1 asked, 639-2/B in the file; the default-flagged one, never the commentary.
        Eq(1, PlayerRemote.Pick(Audio, new TrackArg.Language("de"), subtitles: false), "pick: German audio");
        Eq(2, PlayerRemote.Pick(Audio, new TrackArg.Language("en"), subtitles: false), "pick: English, the default one");
        Eq(null, PlayerRemote.Pick(Audio, new TrackArg.Language("fr"), subtitles: false), "pick: no French");
        // Subtitles: a full text track before the forced one and the picture one.
        Eq(6, PlayerRemote.Pick(Subs, new TrackArg.Language("de"), subtitles: true), "pick: German text subtitle");
        // Only SDH in English: that one.
        Eq(7, PlayerRemote.Pick(Subs, new TrackArg.Language("en"), subtitles: true), "pick: English SDH");
        Eq(null, PlayerRemote.Pick(Subs, TrackArg.Off, subtitles: true), "pick: off is no track");
        // commentaryOnlyWhenNothingElse
        Eq(3, PlayerRemote.Pick(new[] { Track(3, "eng", title: "Commentary") }, new TrackArg.Language("en"), subtitles: false), "pick: the commentary when alone");
        // wishesAtTheStart
        {
            var baseChoice = new TrackChoice(2, -1);
            var w = PlayerRemote.Wished(Src(), new TrackArg.Language("de"), new TrackArg.Language("de"), baseChoice);
            Eq(1, w.Audio, "wished: German audio");
            Eq(6, w.Subtitle, "wished: German subtitles");
            // What the item does not have keeps the person's defaults.
            var missing = PlayerRemote.Wished(Src(), new TrackArg.Language("fr"), new TrackArg.Index(99), baseChoice);
            Eq(2, missing.Audio, "wished: no French, the default audio");
            Eq(-1, missing.Subtitle, "wished: no such subtitle, the default");
            Eq(-1, PlayerRemote.Wished(Src(), null, TrackArg.Off, new TrackChoice(2, 6)).Subtitle, "wished: subtitles off");
        }
        // extras
        foreach (var t in new[] { new TrackArg.Index(2), new TrackArg.Language("de"), TrackArg.Off })
            Eq(t, PlayerRemote.Wish(PlayerRemote.Extra(t)), "extra and back: " + t);
        Eq(null, PlayerRemote.Wish(null), "wish: none");
        Eq(null, PlayerRemote.Extra(null), "extra: none");
        // shortLanguage
        Eq("de", Langs.Short("ger"), "short: ger");
        Eq("de", Langs.Short("de-CH"), "short: de-CH");
        Eq("en", Langs.Short("eng"), "short: eng");
        Eq(null, Langs.Short("und"), "short: und");

        StateAndCommands();
    }

    sealed class Menu : PlayerRemote.IMenu
    {
        public float Speed { get; set; } = 1f;
        public int Quality { get; set; }
        public Fit Fit { get; set; }
        public bool RefuseSpeed;
        public void ChooseFit(Fit fit) => Fit = fit;
        public bool ChooseSpeed(float speed) { if (RefuseSpeed) return false; Speed = speed; return true; }
        public void ChooseQuality(int quality) => Quality = quality;
    }

    sealed class Screen : PlayerRemote.IHost
    {
        public PlaybackSession Current;
        public readonly List<string> Did = new List<string>();
        public string ItemId => "i";
        public string Phase { get; set; } = "playing";
        public bool Switching { get; set; }
        public PlaybackSession Session() => Current;
        public readonly Menu M = new Menu();
        public PlayerRemote.IMenu Menu => M;
        public void Pause() { Current.Pause(); Did.Add("pause"); }
        public void Resume() { Current.Resume(); Did.Add("resume"); }
        public void Stop() => Did.Add("stop");
        public void Next() => Did.Add("next");
        public void Previous() => Did.Add("previous");
        public void Seek(long ms) => Did.Add("seek " + ms);
        public void PickAudio(int index) => Did.Add("audio " + index);
        public void PickSubtitle(int index) => Did.Add("subtitle " + index);
    }

    static void Refused(Action a, int status, string what)
    {
        try { a(); Fail(what + ": no error"); }
        catch (ApiError e) { Eq(status, e.Status, what); }
    }

    static void StateAndCommands()
    {
        var episode = new PlaybackSource("e1", "http://s/e1", new Dictionary<string, string>(), PlayMethod.Transcode, 0, 600_000, "Folge",
            audioTracks: Audio, subtitleTracks: Subs, audioIndex: 2, subtitleIndex: 6, kind: MediaKind.Episode, seriesName: "Serie", seasonNumber: 1,
            episodeNumber: 3, seriesId: "s1", next: new FakeItem("e2", "Zwei", MediaKind.Episode, "s1"));
        var rig = new Rig(episode);
        var screen = new Screen { Current = rig.Session, Phase = "loading" };
        var remote = new PlayerRemote(screen);
        rig.Session.Open();
        var loading = remote.State();
        Eq("loading", loading["state"], "remote state: loading");
        Eq(0, ((List<object>)((Dictionary<string, object>)loading["audio"])["tracks"]).Count, "remote state: no tracks before prepared");
        Refused(() => remote.Run(new PlayerCommand.Act(PlayerAction.Pause)), 409, "remote: still loading");
        rig.Engine.Say(e => e.OnPrepared());
        Refused(() => remote.Run(new PlayerCommand.Act(PlayerAction.Pause)), 409, "remote: nothing plays yet");
        rig.Session.Begin(0);
        screen.Phase = "playing";
        rig.Engine.Pos = 61_000;
        var st = Json.Parse(Json.Write(remote.State()));
        Eq("e1", st.Str("itemId"), "remote state: item");
        Eq(61_000L, st.Long("positionMs"), "remote state: position");
        Eq("Serie", st.Str("series"), "remote state: series");
        Eq(3, st.Int("episode"), "remote state: episode");
        Eq("transcode", st.Str("method"), "remote state: method");
        Eq(2, st.Obj("audio").Int("current"), "remote state: audio now");
        Eq("en", st.Obj("audio").Arr("tracks").Objects()[1].Str("language"), "remote state: two-letter languages");
        Eq(6, st.Obj("subtitle").Int("current"), "remote state: subtitle now");
        Eq("auto", st.Str("quality"), "remote state: quality");
        Eq("fit", st.Str("fit"), "remote state: picture");
        var brief = remote.State(brief: true);
        True(brief.Count == 7 && !brief.ContainsKey("audio"), "remote state brief: item, position, paused only");
        Eq("Paused.", remote.Run(new PlayerCommand.Act(PlayerAction.Toggle)), "remote toggle: paused");
        Eq("Playing.", remote.Run(new PlayerCommand.Act(PlayerAction.Toggle)), "remote toggle: playing");
        remote.Run(new PlayerCommand.Act(PlayerAction.Forward, 30));
        remote.Run(new PlayerCommand.SeekPercent(200));
        Eq("seek 91000,seek 599000", string.Join(",", screen.Did.Where(d => d.StartsWith("seek"))), "remote seek: kept inside the stream");
        Eq("Audio track 1.", remote.Run(new PlayerCommand.Audio(new TrackArg.Language("de"))), "remote audio: by language");
        Refused(() => remote.Run(new PlayerCommand.Audio(new TrackArg.Language("fr"))), 404, "remote audio: no such track");
        Eq("Subtitles off.", remote.Run(new PlayerCommand.Subtitle(TrackArg.Off)), "remote subtitle: off");
        screen.Switching = true;
        Refused(() => remote.Run(new PlayerCommand.Subtitle(new TrackArg.Index(6))), 409, "remote subtitle: a new stream on its way");
        screen.Switching = false;
        remote.Run(new PlayerCommand.SetQuality(4_000_000));
        Eq(4, Json.Parse(Json.Write(remote.State())).Int("quality"), "remote quality: in Mbit/s");
        Eq("Picture: stretch.", remote.Run(new PlayerCommand.SetFit(Fit.Stretch)), "remote fit");
        screen.M.RefuseSpeed = true;
        Refused(() => remote.Run(new PlayerCommand.Speed(1.5f)), 409, "remote speed: refused");
        Eq("Next episode.", remote.Run(new PlayerCommand.Act(PlayerAction.Next)), "remote next");
        Eq("Playback stopped.", remote.Run(new PlayerCommand.Act(PlayerAction.Stop)), "remote stop");
        Eq("audio 1,subtitle -1,next,stop", string.Join(",", screen.Did.Where(d => !d.StartsWith("seek") && d != "pause" && d != "resume")),
            "remote: the screen's own functions");
        // A source without track lists: the platform's tracks by kind.
        var plain = new Rig();
        plain.Engine.TrackList = new List<(TrackKind, string)> { (TrackKind.Video, null), (TrackKind.Audio, "ger"), (TrackKind.Audio, "fre"), (TrackKind.Text, "eng") };
        plain.Playing();
        var local = new PlayerRemote(new Screen { Current = plain.Session });
        var ls = Json.Parse(Json.Write(local.State()));
        Eq("0:de|1:fr", string.Join("|", ls.Obj("audio").Arr("tracks").Objects().Select(o => o.Int("index") + ":" + o.Str("language"))),
            "remote local: the platform's audio tracks");
        Eq("0:en", string.Join("|", ls.Obj("subtitle").Arr("tracks").Objects().Select(o => o.Int("index") + ":" + o.Str("language"))),
            "remote local: the platform's text tracks");
        Eq("Audio track 1.", local.Run(new PlayerCommand.Audio(new TrackArg.Language("fr"))), "remote local: French is the platform's track 1");
        Eq("Subtitle track 0.", local.Run(new PlayerCommand.Subtitle(new TrackArg.Language("en"))), "remote local: the platform's text track");
    }
}
