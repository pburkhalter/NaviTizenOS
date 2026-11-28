using System.Collections.Generic;

namespace Navi.Core.Player
{
    /// <summary>
    /// What Tizen's platform player (Tizen.Multimedia.Player) reports and does, in the engine's terms (pure, so the rules
    /// are CoreCheck cases; P23's TizenEngine applies them). Measured on the Q60R on 2026-11-27
    /// (docs/research/player-tizen.md §9).
    /// </summary>
    public static class TizenPlayer
    {
        // Tizen.Multimedia.PlayerError's values (API 5).
        public const int NoSuchFile = -2, InvalidUri = -26476508, NotSupportedFile = -26476509, ConnectionFailed = -26476506,
            DrmNotPermitted = -26476501, ServiceDisconnected = -26476499, AudioCodecNotSupported = -26476498,
            VideoCodecNotSupported = -26476497, SubtitleNotSupported = -26476496, SeekFailed = -26476511;

        /// <summary>Not in PlayerError: the Q60R's answer to an AV1 or Dolby Vision 5 file in prepare (a format it does not decode).</summary>
        public const int UnknownFormat = -26472440;

        /// <summary>
        /// The audio codecs the TV's player leaves out of its track list (it does not decode them: no DTS since 2019,
        /// no TrueHD), as the server names them; the other tracks keep the file's order (<see cref="Tracks.LocalAudio"/>).
        /// </summary>
        public static readonly IReadOnlyCollection<string> UnlistedAudio = new HashSet<string> { "dts", "dca", "truehd", "mlp" };

        /// <summary>
        /// Switching the audio track of a playing file: off. Between two E-AC3 tracks the sound went silent (§9), so every
        /// pick in the menu is a new stream that selects its track before it starts (Android switches in the player).
        /// </summary>
        public const bool SwitchesAudio = false;

        /// <summary>
        /// Another speed: off. SetPlaybackRate is accepted on a direct-play stream, but the owner saw no faster picture
        /// and heard a silent step (§9), so the menu leaves Geschwindigkeit out.
        /// </summary>
        public const bool PlaysSpeeds = false;

        /// <summary>
        /// The engine's error for PlayerError [code], or null for one that does not end playback (a subtitle the player
        /// cannot show, a seek that did not land: playback goes on). Unknown codes count as "it cannot play".
        /// </summary>
        public static EngineError? Error(int code)
        {
            switch (code)
            {
                case ConnectionFailed: return EngineError.Network;
                case NotSupportedFile:
                case VideoCodecNotSupported:
                case AudioCodecNotSupported:
                case UnknownFormat:
                    return EngineError.Format;
                case InvalidUri: return EngineError.Open;
                case DrmNotPermitted: return EngineError.Denied;
                case NoSuchFile: return EngineError.Missing;
                case ServiceDisconnected: return EngineError.Died;
                case SubtitleNotSupported:
                case SeekFailed:
                    return null;
                default: return EngineError.Unknown;
            }
        }
    }
}
