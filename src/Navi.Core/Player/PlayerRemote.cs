using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Api;

namespace Navi.Core.Player
{
    /// <summary>
    /// The control API's hold on the player that plays (docs/api.md → player; Android's player/PlayerRemote.kt): its state
    /// as <c>GET /player</c> answers it and the commands of <c>POST /player</c>, each doing what the remote or the menu
    /// does (the same functions of the player screen: reports, the series' memory, a new stream where the server must
    /// make one). Main thread; the player screen (P23) is the <see cref="IHost"/>. Answers and errors are English (agents
    /// read them).
    /// </summary>
    public sealed class PlayerRemote
    {
        /// <summary>What the remote asks of the player screen.</summary>
        public interface IHost
        {
            /// <summary>The item that plays or loads.</summary>
            string ItemId { get; }
            /// <summary>"loading", "asking" (where to resume), "playing" or "error".</summary>
            string Phase { get; }
            /// <summary>A new stream is on its way (a track change, another quality): track changes wait for it.</summary>
            bool Switching { get; }
            PlaybackSession Session();
            IMenu Menu { get; }
            void Pause();
            void Resume();
            void Stop();
            void Next();
            void Previous();
            void Seek(long ms);
            void PickAudio(int index);
            void PickSubtitle(int index);
        }

        /// <summary>The player menu's choices the remote reads and sets (Android's PlayerMenu, P23's).</summary>
        public interface IMenu
        {
            float Speed { get; }
            /// <summary><see cref="Player.Quality.Original"/>, <see cref="Player.Quality.Auto"/> or a limit in bit/s.</summary>
            int Quality { get; }
            Fit Fit { get; }
            void ChooseFit(Fit fit);
            /// <summary>False when the platform refuses the speed.</summary>
            bool ChooseSpeed(float speed);
            void ChooseQuality(int quality);
        }

        readonly IHost host;

        public PlayerRemote(IHost host) { this.host = host; }

        // ---- state ------------------------------------------------------------------------------------------------------

        /// <summary><c>GET /player</c> ([brief]: <c>GET /state</c>'s part: item, position, paused).</summary>
        public Dictionary<string, object> State(bool brief = false)
        {
            var s = host.Session();
            var src = s?.Source;
            var o = new Dictionary<string, object>
            {
                ["active"] = true, ["state"] = host.Phase, ["itemId"] = src?.ItemId ?? host.ItemId, ["title"] = src?.Title,
                ["positionMs"] = s?.Position() ?? 0L, ["durationMs"] = s?.DurationMs ?? 0L, ["paused"] = s?.Paused ?? false,
            };
            if (brief) return o;
            bool episode = src?.Kind == MediaKind.Episode;
            o["series"] = episode && !string.IsNullOrEmpty(src.SeriesName) ? src.SeriesName : null;
            o["season"] = episode && src.SeasonNumber > 0 ? (object)src.SeasonNumber : null;
            o["episode"] = episode && src.EpisodeNumber > 0 ? (object)src.EpisodeNumber : null;
            o["method"] = src == null ? null : src.Method == PlayMethod.DirectPlay ? "direct" : src.Method == PlayMethod.DirectStream ? "remux" : "transcode";
            o["audio"] = s != null && s.Prepared ? AudioState(s) : Tracks(null, new List<object>());
            o["subtitle"] = s != null && s.Prepared ? SubtitleState(s) : Tracks(null, new List<object>());
            var m = host.Menu;
            o["speed"] = (double)(s?.Speed ?? m.Speed);
            o["quality"] = m.Quality == Player.Quality.Original ? "original" : m.Quality == Player.Quality.Auto ? "auto" : (object)(m.Quality / 1_000_000);
            o["fit"] = Fits.Id(m.Fit);
            return o;
        }

        static Dictionary<string, object> Tracks(int? current, List<object> list) =>
            new Dictionary<string, object> { ["current"] = current, ["tracks"] = list };

        static Dictionary<string, object> Track(int index, string language, string label) =>
            new Dictionary<string, object> { ["index"] = index, ["language"] = Langs.Short(language), ["label"] = label };

        static Dictionary<string, object> AudioState(PlaybackSession s)
        {
            var src = s.Source;
            var list = new List<object>();
            if (src.AudioTracks.Count > 0)
            {
                for (int n = 0; n < src.AudioTracks.Count; n++)
                {
                    var tr = src.AudioTracks[n];
                    list.Add(Track(tr.Index, tr.Language, PlayerText.Audio(tr, n + 1)));
                }
                return Tracks(s.Audio ?? src.AudioTracks.FirstOrDefault(t => t.IsDefault)?.Index, list);
            }
            for (int n = 0; n < s.LocalAudio.Length; n++)
            {
                var lang = s.Language(TrackKind.Audio, s.LocalAudio[n]);
                list.Add(Track(s.LocalAudio[n], lang, PlayerText.Local(lang, n + 1)));
            }
            var selected = s.SelectedAudio();
            return Tracks(selected >= 0 ? selected : (int?)null, list);
        }

        static Dictionary<string, object> SubtitleState(PlaybackSession s)
        {
            var src = s.Source;
            var list = new List<object>();
            if (src.SubtitleTracks.Count > 0)
            {
                for (int n = 0; n < src.SubtitleTracks.Count; n++)
                {
                    var tr = src.SubtitleTracks[n];
                    list.Add(Track(tr.Index, tr.Language, PlayerText.Subtitle(tr, n + 1)));
                }
            }
            else
            {
                int count = s.Count(TrackKind.Text);
                for (int i = 0; i < count; i++)
                {
                    var lang = s.Language(TrackKind.Text, i);
                    list.Add(Track(i, lang, PlayerText.Local(lang, i + 1)));
                }
            }
            return Tracks(s.Subtitle >= 0 ? s.Subtitle : (int?)null, list);
        }

        // ---- commands ---------------------------------------------------------------------------------------------------

        /// <summary>A command came: someone is there („Schaust du noch?“ counts anew, like a key).</summary>
        public Action Touched;

        /// <summary>Runs [c]; an <see cref="ApiError"/> says why it cannot (409: not now, 404: no such track). The answer is for the log/agent.</summary>
        public string Run(PlayerCommand c)
        {
            Touched?.Invoke();
            if (c is PlayerCommand.Act stop && stop.Action == PlayerAction.Stop) { host.Stop(); return "Playback stopped."; }
            var s = host.Session();
            if (c is PlayerCommand.SetFit fit) { host.Menu.ChooseFit(fit.Fit); return "Picture: " + Fits.Id(fit.Fit) + "."; }
            if (s == null || !s.Prepared) throw new ApiError(409, "The player is still loading.");
            bool playing = host.Phase == "playing";
            switch (c)
            {
                case PlayerCommand.Act act:
                    switch (act.Action)
                    {
                        case PlayerAction.Pause: NeedPlaying(playing); host.Pause(); return "Paused.";
                        case PlayerAction.Resume: NeedPlaying(playing); host.Resume(); return "Playing.";
                        case PlayerAction.Toggle:
                            NeedPlaying(playing);
                            if (s.Paused) host.Resume(); else host.Pause();
                            return s.Paused ? "Paused." : "Playing.";
                        case PlayerAction.Next:
                            if (s.Source.Next == null) throw new ApiError(409, "There is no next episode.");
                            host.Next();
                            return "Next episode.";
                        case PlayerAction.Previous:
                            if (string.IsNullOrEmpty(s.Source.SeriesId)) throw new ApiError(409, "This is no episode of a series.");
                            host.Previous();
                            return "The previous episode, if there is one.";
                        case PlayerAction.Forward:
                        case PlayerAction.Back:
                        {
                            NeedSeekable(s);
                            long d = act.Seconds * 1000L * (act.Action == PlayerAction.Forward ? 1 : -1);
                            host.Seek(Clamp(s.Position() + d, s.MaxSeek));
                            return "Seeked " + (d > 0 ? "forward" : "back") + " " + act.Seconds + " s.";
                        }
                        default: return "Playback stopped.";
                    }
                case PlayerCommand.SeekTo to:
                    NeedSeekable(s);
                    host.Seek(Clamp(to.Ms, s.MaxSeek));
                    return "Seeked to " + to.Ms + " ms.";
                case PlayerCommand.SeekPercent p:
                    NeedSeekable(s);
                    if (s.DurationMs <= 0) throw new ApiError(409, "The video's length is not known.");
                    host.Seek(Clamp((long)(s.DurationMs * p.Percent / 100.0), s.MaxSeek));
                    return "Seeked to " + p.Percent.ToString(System.Globalization.CultureInfo.InvariantCulture) + " %.";
                case PlayerCommand.Audio a:
                {
                    NeedIdle();
                    var i = AudioIndex(s, a.Track) ?? throw new ApiError(404, "No such audio track (see GET /player).");
                    host.PickAudio(i);
                    return "Audio track " + i + ".";
                }
                case PlayerCommand.Subtitle sub:
                {
                    NeedIdle();
                    int i = sub.Track == TrackArg.Off ? -1 : SubtitleIndex(s, sub.Track) ?? throw new ApiError(404, "No such subtitle track (see GET /player).");
                    host.PickSubtitle(i);
                    return i < 0 ? "Subtitles off." : "Subtitle track " + i + ".";
                }
                case PlayerCommand.Speed sp:
                    if (!host.Menu.ChooseSpeed(sp.Value)) throw new ApiError(409, "This speed is refused (the TV plays this stream only at 1×).");
                    return "Speed " + sp.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "×.";
                case PlayerCommand.SetQuality q:
                    NeedIdle();
                    host.Menu.ChooseQuality(q.Quality);
                    return "Quality set.";
                default: throw new ApiError(400, "Unknown player command.");
            }
        }

        static long Clamp(long v, long max) => Math.Min(Math.Max(v, 0L), max);

        void NeedPlaying(bool playing)
        {
            if (!playing)
                throw new ApiError(409, host.Phase == "asking" ? "The player asks where to resume (keys ok/left/right, or play with fromStart)." : "Nothing plays yet.");
        }

        void NeedSeekable(PlaybackSession s)
        {
            if (host.Phase != "playing") throw new ApiError(409, "Nothing plays yet.");
            if (!s.Seekable) throw new ApiError(409, "This stream cannot seek.");
        }

        void NeedIdle()
        {
            if (host.Switching) throw new ApiError(409, "A new stream is on its way; try again in a moment.");
        }

        static int? AudioIndex(PlaybackSession s, TrackArg arg) =>
            s.Source.AudioTracks.Count > 0 ? Pick(s.Source.AudioTracks, arg, subtitles: false) : Local(s, TrackKind.Audio, s.LocalAudio, arg);

        static int? SubtitleIndex(PlaybackSession s, TrackArg arg) =>
            s.Source.SubtitleTracks.Count > 0 ? Pick(s.Source.SubtitleTracks, arg, subtitles: true)
                : Local(s, TrackKind.Text, Enumerable.Range(0, s.Count(TrackKind.Text)).ToArray(), arg);

        /// <summary>A platform track of [kind] (a source without track lists) by its index or language.</summary>
        static int? Local(PlaybackSession s, TrackKind kind, int[] indices, TrackArg arg)
        {
            if (arg is TrackArg.Index i) return indices.Contains(i.Value) ? i.Value : (int?)null;
            if (arg is TrackArg.Language l)
                foreach (var k in indices) if (Langs.Same(s.Language(kind, k), l.Code)) return k;
            return null;
        }

        /// <summary>
        /// The server index of the track [arg] names among [tracks]: its index, or for a language the track the menu's
        /// defaults would take (audio: the default-flagged one, never a commentary; subtitles: text before picture, not
        /// forced, plain before SDH). Null when there is none.
        /// </summary>
        public static int? Pick(IReadOnlyList<MediaTrack> tracks, TrackArg arg, bool subtitles)
        {
            if (arg is TrackArg.Index i) return tracks.FirstOrDefault(t => t.Index == i.Value)?.Index;
            if (!(arg is TrackArg.Language l)) return null;
            var inLang = tracks.Where(t => Langs.Same(t.Language, l.Code)).ToList();
            if (subtitles) return (Player.Tracks.Best(inLang.Where(t => !t.Forced)) ?? Player.Tracks.Best(inLang))?.Index;
            var plain = inLang.Where(t => !Player.Tracks.IsCommentary(t)).ToList();
            return (plain.FirstOrDefault(t => t.IsDefault) ?? plain.FirstOrDefault() ?? inLang.FirstOrDefault())?.Index;
        }

        /// <summary>A track wish as a launch argument ("2", "de", "off") and back (the API's play → the player screen).</summary>
        public static string Extra(TrackArg t)
        {
            if (t is TrackArg.Index i) return i.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (t is TrackArg.Language l) return l.Code;
            return t == TrackArg.Off ? "off" : null;
        }

        public static TrackArg Wish(string extra)
        {
            if (string.IsNullOrEmpty(extra)) return null;
            if (extra == "off") return TrackArg.Off;
            if (extra.All(ch => ch >= '0' && ch <= '9'))
                return int.TryParse(extra, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
                    ? new TrackArg.Index(n) : null;
            return new TrackArg.Language(extra);
        }

        /// <summary>
        /// The tracks a first stream starts with when the API asked for [audio]/[subtitle]: the wished ones where [src] has
        /// them, else [baseChoice] (the person's defaults). Audio is a server index; subtitle off is −1.
        /// </summary>
        public static TrackChoice Wished(PlaybackSource src, TrackArg audio, TrackArg subtitle, TrackChoice baseChoice)
        {
            var a = (audio == null ? null : Pick(src.AudioTracks, audio, subtitles: false)) ?? baseChoice.Audio;
            int sub;
            if (subtitle == TrackArg.Off) sub = -1;
            else if (subtitle != null) sub = Pick(src.SubtitleTracks, subtitle, subtitles: true) ?? baseChoice.Subtitle;
            else sub = baseChoice.Subtitle;
            return new TrackChoice(a, sub);
        }
    }
}
