using System;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Player;
using Tizen.Multimedia;
using TPlayer = Tizen.Multimedia.Player;

namespace Navi.Playback
{
    /// <summary>
    /// The platform player behind a <see cref="PlaybackSession"/> on a Samsung TV (Android's MediaPlayerEngine):
    /// Tizen.Multimedia.Player on the TV's video plane (<c>Display(Window)</c>; the window shows it through its transparent
    /// background — never Window.SetTransparency(true), which made the Q60R pause Navi and take the decoder away). Its
    /// events arrive on the player's own threads and are posted to the main thread (<see cref="ITimers.Post"/>); nothing
    /// is reported after <see cref="Release"/>. What the TV does differently (docs/research/player-tizen.md §9,
    /// <see cref="TizenPlayer"/>): no headers (the token is in the URL), no first-frame event (the first move of the
    /// position after Start stands in), no audio switch while playing and no other speed (refused: the screen restreams
    /// for another track, the menu leaves the speed out), the picture's fit is the display mode, an in-band text track's
    /// cue comes with its duration (the engine clears it then).
    /// </summary>
    sealed class TizenEngine : IEngine
    {
        /// <summary>How long a new stream waits for the previous player's release before it prepares anyway.</summary>
        const long ReleaseWaitMs = 3000;
        /// <summary>The first-frame look: the position read this often after Start until it moved.</summary>
        const long FirstFrameMs = 100;

        readonly TPlayer p = new TPlayer();
        readonly ITimers timers;
        readonly Action firstFrameRun, cueEndRun;
        IEngineEvents events;
        bool released, prepared, started, firstFrame, buffering, textOn;
        int startPos = -1;
        Fit fit = Fit.Contain;

        public TizenEngine(ITimers timers)
        {
            this.timers = timers;
            firstFrameRun = FirstFrameLook;
            cueEndRun = () => events?.OnTimedText(null);
            p.ErrorOccurred += OnError;
            p.PlaybackCompleted += OnCompleted;
            p.PlaybackInterrupted += OnInterrupted;
            p.BufferingProgressChanged += OnBuffering;
            p.VideoStreamChanged += OnVideoStream;
            p.SubtitleUpdated += OnSubtitle;
        }

        public IEngineEvents Events { set => events = value; }

        /// <summary>The stream on the window's video plane, letterboxed until the menu's "Bild" says otherwise.</summary>
        public void Open(string url)
        {
            p.Display = new Display(Tizen.NUI.Window.Instance);
            p.DisplaySettings.Mode = Mode(fit);
            p.SetSource(new MediaUriSource(url));
        }

        /// <summary>
        /// Prepares once the releases queued before it are done (one video player at a time; bounded, off the main thread);
        /// <see cref="IEngineEvents.OnPrepared"/> or <see cref="IEngineEvents.OnError"/> follows.
        /// </summary>
        public void Prepare()
        {
            if (!Releases.Busy) { PrepareNow(); return; }
            var t0 = Environment.TickCount;
            Bg.Flows.StartNew(() =>
            {
                bool done = Releases.Await(ReleaseWaitMs);
                timers.Post(() =>
                {
                    if (released) return;
                    Diag.Note("player: " + (done ? "prepare after the previous release" : "previous player still not released: preparing anyway") +
                        " (" + (Environment.TickCount - t0) + " ms)");
                    PrepareNow();
                });
            });
        }

        void PrepareNow()
        {
            Task task;
            try { task = p.PrepareAsync(); }
            catch (Exception e) { Fail(e); return; }
            task.ContinueWith(t => timers.Post(() =>
            {
                if (released) return;
                if (t.IsFaulted || t.IsCanceled) { Fail(t.Exception?.GetBaseException()); return; }
                prepared = true;
                events?.OnPrepared();
                VideoSize();
            }), TaskScheduler.Default);
        }

        /// <summary>A prepare that failed: the exception's kind (Tizen's FileFormatException, CodecNotSupportedException …) says which.</summary>
        void Fail(Exception e)
        {
            if (released) return;
            var name = e?.GetType().Name ?? "";
            var text = e?.Message ?? "";
            EngineError kind = name.Contains("FileFormat") || name.Contains("CodecNotSupported") || name == "NotSupportedException" ||
                text.Contains(TizenPlayer.UnknownFormat.ToString()) ? EngineError.Format
                : name == "UnauthorizedAccessException" ? EngineError.Denied : EngineError.Unknown;
            Diag.Note("player: prepare failed: " + name);
            events?.OnError(kind, name);
        }

        public void Start()
        {
            p.Start();
            if (started) return;
            started = true;
            try { startPos = p.GetPlayPosition(); } catch (InvalidOperationException) { startPos = 0; }
            timers.PostDelayed(firstFrameRun, FirstFrameMs);
        }

        /// <summary>No first-frame event on Tizen: the first move of the position after Start (measured 40–1220 ms) stands in.</summary>
        void FirstFrameLook()
        {
            if (released || firstFrame) return;
            int pos;
            try { pos = p.GetPlayPosition(); } catch (InvalidOperationException) { pos = startPos; }
            if (pos == startPos || p.State != PlayerState.Playing) { timers.PostDelayed(firstFrameRun, FirstFrameMs); return; }
            firstFrame = true;
            events?.OnFirstFrame();
        }

        public void Pause() => p.Pause();

        /// <summary>To the key frame next to [ms] (Tizen's accurate seek made no difference, ≈ 2–3 s either way).</summary>
        public void SeekTo(long ms)
        {
            var state = p.State;
            if (state != PlayerState.Ready && state != PlayerState.Playing && state != PlayerState.Paused)
                throw new InvalidOperationException("seek in " + state);
            Task task;
            // Tizen refuses a seek of content that cannot seek with InvalidOperationException in a state that has one.
            try { task = p.SetPlayPositionAsync((int)Math.Min(int.MaxValue, Math.Max(0, ms)), false); }
            catch (InvalidOperationException e) { throw new NotSupportedException(e.Message, e); }
            task.ContinueWith(t => timers.Post(() => { if (!released) events?.OnSeekComplete(); }), TaskScheduler.Default);
        }

        public long Position => p.GetPlayPosition();

        public long Duration => p.StreamInfo.GetDuration();

        /// <summary>Tizen lists audio and text tracks; the video is one stream when the stream info names a picture.</summary>
        public int Count(TrackKind kind)
        {
            switch (kind)
            {
                case TrackKind.Audio: return p.AudioTrackInfo.GetCount();
                case TrackKind.Text: return p.SubtitleTrackInfo.GetCount();
                default:
                    try
                    {
                        var v = p.StreamInfo.GetVideoProperties();
                        return v.Size.Width > 0 || !string.IsNullOrEmpty(p.StreamInfo.GetVideoCodec()) ? 1 : 0;
                    }
                    // Without the stream info a picture is assumed (a missing one would make the session fall back).
                    catch (Exception) { return 1; }
            }
        }

        public string Language(TrackKind kind, int index) =>
            kind == TrackKind.Audio ? p.AudioTrackInfo.GetLanguageCode(index) : kind == TrackKind.Text ? p.SubtitleTrackInfo.GetLanguageCode(index) : null;

        public int Selected(TrackKind kind)
        {
            if (kind == TrackKind.Audio) return p.AudioTrackInfo.Selected;
            if (kind == TrackKind.Text) return textOn ? p.SubtitleTrackInfo.Selected : -1;
            return -1;
        }

        /// <summary>
        /// Audio before the start only (a switch while playing went silent between two E-AC3 tracks: refused, so the screen
        /// asks for a new stream). Text: Tizen has no "off", so the engine stops passing the track's cues on.
        /// </summary>
        public void Select(TrackKind kind, int index)
        {
            if (kind == TrackKind.Audio)
            {
                if (started && !TizenPlayer.SwitchesAudio) throw new NotSupportedException("no audio switch while playing on this TV");
                p.AudioTrackInfo.Selected = index;
                return;
            }
            if (kind != TrackKind.Text) throw new NotSupportedException("track kind " + kind);
            if (index < 0)
            {
                textOn = false;
                timers.Cancel(cueEndRun);
                events?.OnTimedText(null);
                return;
            }
            p.SubtitleTrackInfo.Selected = index;
            textOn = true;
        }

        /// <summary>Refused: the TV plays another rate without its sound and without a visibly faster picture (§9).</summary>
        public void SetSpeed(float speed) => throw new NotSupportedException("this TV plays streams only at 1×");

        public void SetFit(Fit f)
        {
            fit = f;
            if (p.Display != null) p.DisplaySettings.Mode = Mode(f);
        }

        static PlayerDisplayMode Mode(Fit f) =>
            f == Fit.Fill ? PlayerDisplayMode.CroppedFull : f == Fit.Stretch ? PlayerDisplayMode.FullScreen : PlayerDisplayMode.LetterBox;

        /// <summary>No event after this; the player is stopped, unprepared and disposed on the serial release thread.</summary>
        public void Release()
        {
            if (released) return;
            released = true;
            events = null;
            timers.Cancel(firstFrameRun);
            timers.Cancel(cueEndRun);
            p.ErrorOccurred -= OnError;
            p.PlaybackCompleted -= OnCompleted;
            p.PlaybackInterrupted -= OnInterrupted;
            p.BufferingProgressChanged -= OnBuffering;
            p.VideoStreamChanged -= OnVideoStream;
            p.SubtitleUpdated -= OnSubtitle;
            var player = p;
            Releases.Release(() =>
            {
                try { if (player.State == PlayerState.Playing || player.State == PlayerState.Paused) player.Stop(); } catch (Exception) { }
                try { if (player.State != PlayerState.Idle) player.Unprepare(); } catch (Exception) { }
                player.Dispose();
            });
        }

        void VideoSize()
        {
            try
            {
                var v = p.StreamInfo.GetVideoProperties();
                if (v.Size.Width > 0 && v.Size.Height > 0) events?.OnVideoSize(v.Size.Width, v.Size.Height);
            }
            catch (Exception) { /* the stream info may be missing; VideoStreamChanged tells it later */ }
        }

        // ---- the player's threads → the main thread ------------------------------------------------------------------

        void OnError(object o, PlayerErrorOccurredEventArgs e)
        {
            int code = (int)e.Error;
            var name = e.Error.ToString();
            timers.Post(() =>
            {
                if (released) return;
                var kind = TizenPlayer.Error(code);
                if (kind == null)
                {
                    // A subtitle it cannot show, a seek that did not land: playback goes on.
                    if (code == TizenPlayer.SeekFailed) events?.OnSeekComplete();
                    return;
                }
                // The picture cannot be decoded while the sound plays on (Android's 805): the session decides.
                if (code == TizenPlayer.VideoCodecNotSupported && started) { events?.OnVideoNotPlaying(name); return; }
                events?.OnError(kind.Value, name);
            });
        }

        void OnCompleted(object o, EventArgs e) => timers.Post(() => { if (!released) events?.OnCompleted(); });

        void OnInterrupted(object o, PlaybackInterruptedEventArgs e) => timers.Post(() => { if (!released) events?.OnInterrupted(); });

        /// <summary>Below 100 % it buffers (a run of ≈ 100 events from 0 to 100 around seeks); only the edges are told.</summary>
        void OnBuffering(object o, BufferingProgressChangedEventArgs e)
        {
            bool on = e.Percent < 100;
            timers.Post(() =>
            {
                if (released || !prepared || on == buffering) return;
                buffering = on;
                events?.OnBuffering(on);
            });
        }

        void OnVideoStream(object o, VideoStreamChangedEventArgs e)
        {
            int w = e.Size.Width, h = e.Size.Height;
            timers.Post(() => { if (!released && w > 0 && h > 0) events?.OnVideoSize(w, h); });
        }

        /// <summary>An in-band text track's cue with its duration: shown, and cleared when it ends (an empty one at a seek clears at once).</summary>
        void OnSubtitle(object o, SubtitleUpdatedEventArgs e)
        {
            var text = e.Text;
            long ms = e.Duration;
            timers.Post(() =>
            {
                if (released || !textOn) return;
                timers.Cancel(cueEndRun);
                events?.OnTimedText(string.IsNullOrEmpty(text) ? null : text);
                if (!string.IsNullOrEmpty(text) && ms > 0) timers.PostDelayed(cueEndRun, ms);
            });
        }
    }
}
