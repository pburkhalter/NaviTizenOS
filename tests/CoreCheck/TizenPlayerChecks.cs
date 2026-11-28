using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Player;
using static Check;

/// <summary>
/// The player screen's Tizen rules (P23): the platform player's errors in the engine's terms, and the server's audio
/// tracks matched to the ones the TV's player lists (docs/research/player-tizen.md §9).
/// </summary>
static class TizenPlayerChecks
{
    static MediaTrack Audio(int i, string codec) => new MediaTrack(i, "a" + i, "deu", false, codec, 6);

    static PlaybackSource Src(params MediaTrack[] audio) =>
        new PlaybackSource("i", "http://s/v", null, PlayMethod.DirectPlay, 0, 600_000, "Film", audioTracks: audio, audioIndex: audio[0].Index);

    static void Run()
    {
        Errors();
        LocalAudio();
    }

    static void Errors()
    {
        Eq(EngineError.Network, TizenPlayer.Error(TizenPlayer.ConnectionFailed), "error: ConnectionFailed → network");
        Eq(EngineError.Format, TizenPlayer.Error(TizenPlayer.NotSupportedFile), "error: NotSupportedFile → format");
        Eq(EngineError.Format, TizenPlayer.Error(TizenPlayer.AudioCodecNotSupported), "error: AudioCodecNotSupported → format (fallback ladder)");
        Eq(EngineError.Format, TizenPlayer.Error(TizenPlayer.VideoCodecNotSupported), "error: VideoCodecNotSupported → format");
        Eq(EngineError.Format, TizenPlayer.Error(-26472440), "error: the Q60R's AV1/DV 5 code → format");
        Eq(EngineError.Open, TizenPlayer.Error(TizenPlayer.InvalidUri), "error: InvalidUri → open");
        Eq(EngineError.Denied, TizenPlayer.Error(TizenPlayer.DrmNotPermitted), "error: DrmNotPermitted → denied");
        Eq(EngineError.Missing, TizenPlayer.Error(TizenPlayer.NoSuchFile), "error: NoSuchFile → missing");
        Eq(EngineError.Died, TizenPlayer.Error(TizenPlayer.ServiceDisconnected), "error: ServiceDisconnected → died");
        Eq(null, TizenPlayer.Error(TizenPlayer.SubtitleNotSupported), "error: a subtitle it cannot show does not end playback");
        Eq(null, TizenPlayer.Error(TizenPlayer.SeekFailed), "error: a failed seek does not end playback");
        Eq(EngineError.Unknown, TizenPlayer.Error(-38), "error: InternalError → unknown");
    }

    static void LocalAudio()
    {
        var unlisted = TizenPlayer.UnlistedAudio;
        var all = Src(Audio(1, "ac3"), Audio(2, "dts"), Audio(3, "eac3"), Audio(4, "truehd"), Audio(5, "aac"));
        Eq(0, Tracks.LocalAudio(all, 1, 3, unlisted), "local audio: AC3 is the TV's first");
        Eq(1, Tracks.LocalAudio(all, 3, 3, unlisted), "local audio: E-AC3 after the left-out DTS");
        Eq(2, Tracks.LocalAudio(all, 5, 3, unlisted), "local audio: AAC after the left-out TrueHD");
        Eq(-1, Tracks.LocalAudio(all, 2, 3, unlisted), "local audio: DTS is not in the TV's list");
        Eq(-1, Tracks.LocalAudio(all, 3, 4, unlisted), "local audio: another count cannot be told");
        Eq(-1, Tracks.LocalAudio(all, 3, 3), "local audio: without the left-out codecs only the same count maps (Android)");
        Eq(4, Tracks.LocalAudio(all, 5, 5), "local audio: the same count is the file's order");
        Eq(-1, Tracks.LocalAudio(all, null, 5), "local audio: no server track");
        var flac = Src(Audio(1, "flac"), Audio(2, "opus"), Audio(3, "DTS"), Audio(4, "aac"));
        Eq(2, Tracks.LocalAudio(flac, 4, 3, unlisted), "local audio: FLAC and Opus are listed, DTS in capitals is not");
        Eq(-1, Tracks.LocalAudio(flac, 4, 0, unlisted), "local audio: a player without audio tracks");
        True(!TizenPlayer.SwitchesAudio, "tizen: an audio pick is a new stream");
        True(!TizenPlayer.PlaysSpeeds, "tizen: Geschwindigkeit is left out");
    }
}
