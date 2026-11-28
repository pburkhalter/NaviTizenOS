using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;

namespace Navi.Core.Player
{
    /// <summary>
    /// One stream in Navi's player: the platform player's states and the reports to the library (Android's
    /// player/PlaybackSession.kt). Opened (<see cref="Open"/>) it prepares; prepared, the player starts it at once or after
    /// the resume question (<see cref="Begin"/>); then it plays, pauses, seeks, buffers, ends or fails, until it is
    /// <see cref="Release"/>d. A new stream (track change, next episode, another item) is a new session. Main thread.
    ///
    /// Reports (<see cref="Send"/>, in order on a worker): START, PROGRESS every 10 s (paused: every 4 min, so the server
    /// keeps the session; Jellyfin ends one after 5 min without a report), PAUSE/RESUME, STOP once (also for a server
    /// stream that never started, so the server ends its remux or transcode; after an error marked failed).
    ///
    /// Fallback (like Jellyfin's own clients): a stream that does not play as the server sent it — the platform's reader
    /// left out a track the source lists, it stands still (<see cref="Watch"/>), or the player fails with something a
    /// server stream can fix — asks for one that keeps less of the file (<see cref="IListener.OnFallback"/>,
    /// <see cref="FallbackAfter"/>); the last step fails.
    /// </summary>
    public sealed class PlaybackSession : IEngineEvents
    {
        /// <summary>What the session tells the player screen (main thread).</summary>
        public interface IListener
        {
            /// <summary>Ready: start at once or ask where to resume (<see cref="Begin"/>).</summary>
            void OnPrepared(PlaybackSession s);
            void OnFirstFrame();
            /// <summary>Buffering started or ended (<see cref="Buffering"/>): the position stands still meanwhile.</summary>
            void OnBuffering(bool on);
            /// <summary>Something the spinner shows may have changed.</summary>
            void OnChanged();
            void OnSeekComplete();
            /// <summary>Played to the end.</summary>
            void OnCompleted();
            /// <summary>It cannot play; [code] the raw detail ("ConnectionFailed", "HTTP 404") or "".</summary>
            void OnFailed(Failure failure, string code);
            /// <summary>
            /// It does not play as the server sent it, but a stream that keeps less of the file may: ask the library for
            /// [to] from here. [failure] is what shows should none come; [why] says what failed (for the log). Nothing
            /// else follows from this session.
            /// </summary>
            void OnFallback(PlaybackFallback to, Failure failure, string why);
            /// <summary>The platform stopped it for something else (Tizen): the session counts it as paused; the screen stops and reports.</summary>
            void OnInterrupted();
            void OnVideoSize(int width, int height);
            void OnTimedText(string text);
        }

        /// <summary>Why a stream does not play (the player words it). [Stalled]: it stood still too long (<see cref="Watch"/>).</summary>
        public enum Failure { Network, Format, Unknown, Open, Denied, Missing, Server, Stalled }

        public const long ProgressMs = 10_000;
        public const long PausedProgressMs = 4 * 60_000;
        public const long ResumeMinMs = 5_000;
        public const long ResumeEndMs = 10_000;
        public const long ProbeAfterMs = 2500;
        public const long ProbeAgainMs = 3000;
        public const int ProbeMax = 6;
        /// <summary>The stall watch's look (one position read; never while paused).</summary>
        public const long WatchMs = 5000;
        /// <summary>Less than this between two looks is standing still (playing moves <see cref="WatchMs"/>).</summary>
        public const long MovedMs = 1000;
        public const long StallMs = 15_000;
        public const long StallTranscodeMs = 45_000;
        public const long PrepareMs = 30_000;

        public PlaybackSource Source { get; }
        readonly IEngine engine;
        /// <summary>Where playback starts (ms): the resume point, the position of a track change, or 0.</summary>
        public long StartAt { get; }
        readonly ITimers timers;
        /// <summary>Hands a report to the library (the caller queues it in order: <see cref="Reports"/>).</summary>
        readonly Action<PlaybackReport> report;
        readonly IListener listener;
        /// <summary>How this stream was asked for: where its own fallback goes on from.</summary>
        public PlaybackFallback Fallback { get; }
        /// <summary>Blocking: the HTTP status of the stream while it does not prepare (<see cref="StreamProbe.Status"/>).</summary>
        readonly Func<string, IReadOnlyDictionary<string, string>, int> probe;
        /// <summary>Where the probe runs.</summary>
        readonly Action<Action> worker;

        public bool Prepared { get; private set; }
        /// <summary>Started (<see cref="Begin"/>): playing or paused, no longer preparing or asking.</summary>
        public bool Begun { get; private set; }
        public bool Paused { get; private set; }
        public bool Buffering { get; private set; }
        public bool FirstFrame { get; private set; }
        public bool HasVideo { get; private set; } = true;
        public bool Seekable { get; private set; } = true;
        /// <summary>Played to the end: the platform's position is no longer reliable.</summary>
        public bool Completed { get; private set; }
        public bool Released { get; private set; }
        /// <summary>START was reported (and no STOP since).</summary>
        public bool Started { get; private set; }
        public long DurationMs { get; private set; }
        /// <summary>The platform's audio tracks (its per-kind indices), in the file's order.</summary>
        public int[] LocalAudio { get; private set; } = new int[0];

        /// <summary>The audio track playing now: a server index of the source, null where it lists none (for the reports).</summary>
        public int? Audio { get; set; }
        /// <summary>The subtitle shown now: a server index, or a platform text track when the source lists none; −1 = off.</summary>
        public int Subtitle { get; set; }

        /// <summary>The playback speed (the menu's Geschwindigkeit); set through <see cref="SetSpeed"/>.</summary>
        public float Speed { get; private set; } = 1f;
        /// <summary>The platform's player runs at a speed other than 1× (going back to 1× needs a call too).</summary>
        bool spedUp;

        /// <summary>
        /// STOP is due: once it started, and for a server stream (remux, transcode) from the moment it is opened, so Back
        /// while it loads or at the resume question still ends the server's job. A whole file has no job there.
        /// </summary>
        bool stopDue;
        long lastPos;
        /// <summary>A seek in flight (−1 = none): shown as the position until it completes.</summary>
        long seekTarget = -1;
        /// <summary>Status probes made while it prepares.</summary>
        int probes;
        /// <summary>
        /// Its STOP was asked for while it plays on (a track change is pending: the server ends this stream's job, so its
        /// buffer may run dry). An error then is held: the new stream replaces it, or <see cref="RestartReports"/> tells it.
        /// </summary>
        bool retiring;
        Failure? heldFailure;
        string heldCode = "";
        /// <summary>It asked for a fallback or failed (<see cref="CannotPlay"/>): nothing more comes from it.</summary>
        bool gaveUp;
        /// <summary>The stall watch: the position at its last look, and how long it has not moved since.</summary>
        long watchPos;
        long stillMs;
        /// <summary>
        /// How long it may stand still before it counts as stalled. A whole file on the LAN refills in a second or two; the
        /// slowest honest wait is the NAS's disk spinning up (≈ 8 s) plus a seek, so 15 s. A transcode first has to encode
        /// from the new position (a seek restarts the server's encoder; seconds on the NAS), so it gets three times that.
        /// </summary>
        readonly long stallLimit;
        /// <summary>Preparing: the platform retries an HTTP error itself for a while; the probe tells definite failures sooner.</summary>
        readonly long prepareLimit;

        readonly Action progressRun, probeRun, watchRun;

        public PlaybackSession(PlaybackSource source, IEngine engine, long startAt, ITimers timers, Action<PlaybackReport> report, IListener listener,
            PlaybackFallback fallback = PlaybackFallback.None, Func<string, IReadOnlyDictionary<string, string>, int> probe = null,
            Action<Action> worker = null)
        {
            Source = source; this.engine = engine; StartAt = startAt; this.timers = timers; this.report = report; this.listener = listener;
            Fallback = fallback;
            this.probe = probe ?? StreamProbe.Status;
            this.worker = worker ?? (a => Bg.Flows.StartNew(a));
            DurationMs = source.DurationMs;
            Audio = source.AudioIndex;
            Subtitle = source.SubtitleIndex is int si && si >= 0 ? si : -1;
            stopDue = source.Method != PlayMethod.DirectPlay;
            lastPos = startAt;
            watchPos = startAt;
            stallLimit = source.Method == PlayMethod.Transcode ? StallTranscodeMs : StallMs;
            prepareLimit = Math.Max(stallLimit, PrepareMs);
            progressRun = ProgressTick;
            probeRun = Probe;
            watchRun = Watch;
            engine.Events = this;
        }

        /// <summary>A seek is in flight.</summary>
        public bool Seeking => seekTarget >= 0;

        /// <summary>The position moves: started and neither paused, buffering nor seeking (timers wait for it otherwise).</summary>
        public bool Moving => Begun && !Paused && !Buffering && seekTarget < 0;

        /// <summary>Asking where to resume makes sense: the saved position is neither at the very start nor at the end.</summary>
        public bool Resumable => StartAt >= ResumeMinMs && (DurationMs <= 0 || StartAt < DurationMs - ResumeEndMs);

        public bool CanResume => Prepared && Paused && Begun;

        /// <summary>The furthest a seek goes: a second before the end.</summary>
        public long MaxSeek => DurationMs > 0 ? Math.Max(0L, DurationMs - 1000) : long.MaxValue;

        /// <summary>The position as last known, without asking the platform (for a stream that failed or is gone).</summary>
        public long LastPosition => seekTarget >= 0 ? seekTarget : lastPos;

        /// <summary>The position now (ms): a seek's target while it runs, the last one after the end.</summary>
        public long Position()
        {
            if (seekTarget >= 0) return seekTarget;
            if (Prepared && !Completed && heldFailure == null)
            {
                try { lastPos = engine.Position; }
                catch (InvalidOperationException) { /* keep the last one */ }
            }
            return lastPos;
        }

        // ---- states ----------------------------------------------------------------------------------------------------

        /// <summary>Opens the stream and starts preparing it; false when it cannot open.</summary>
        public bool Open()
        {
            timers.Cancel(probeRun);
            timers.PostDelayed(probeRun, ProbeAfterMs);
            WatchFrom(StartAt);
            try
            {
                engine.Open(Source.Url);
                engine.Prepare();
            }
            catch (Exception e)
            {
                Log("cannot open stream: " + e.GetType().Name);
                CannotPlay(Failure.Format, "", "the platform refused the stream (" + e.GetType().Name + ")");
                return false;
            }
            return true;
        }

        public void OnPrepared()
        {
            if (Released) return;
            Prepared = true;
            timers.Cancel(probeRun);
            // Until it begins the person may be deciding (the resume question): Begin watches again.
            timers.Cancel(watchRun);
            long d;
            try { d = engine.Duration; } catch (InvalidOperationException) { d = 0; }
            if (d > 0) DurationMs = d;
            int audio = Count(TrackKind.Audio), video = Count(TrackKind.Video), text = Count(TrackKind.Text);
            LocalAudio = Enumerable.Range(0, audio).ToArray();
            HasVideo = audio + video + text == 0 || video > 0;
            Log("prepared " + DurationMs + " ms, tracks audio " + TrackLangs(TrackKind.Audio, audio) + ", video " + video + ", text " + TrackLangs(TrackKind.Text, text));
            var why = MissingTrack(video > 0);
            if (why != null)
            {
                if (FallbackAfter(Fallback, Source.Method, Failure.Format) != null) { CannotPlay(Failure.Format, "", why); return; }
                // The last step: the platform may play it all the same; the watch tells a stall.
                Log(why + ": playing it anyway");
            }
            listener.OnPrepared(this);
        }

        string TrackLangs(TrackKind k, int n) => n + (n == 0 ? "" : " (" + string.Join(",", Enumerable.Range(0, n).Select(i => Language(k, i) ?? "?")) + ")");

        /// <summary>
        /// What the platform's reader left out of a file the server sent as it is: an audio track the source lists
        /// (Android 12's MatroskaExtractor skips E-AC3; on Tizen an audio codec the TV refuses), or the video. Only where
        /// the reader lists the file's other main track: an HLS stream's main tracks may be none to the platform, and an
        /// HLS transcode may carry its audio as a track of its own.
        /// </summary>
        string MissingTrack(bool video)
        {
            bool audio = LocalAudio.Length > 0;
            if (Source.AudioTracks.Count > 0 && video && !audio) return "no audio track (the source lists " + Source.AudioTracks.Count + ")";
            if (Source.Method != PlayMethod.Transcode && Source.Width > 0 && audio && !video) return "no video track";
            return null;
        }

        /// <summary>Starts playback at [at] (after the resume question, or at once); false when not prepared.</summary>
        public bool Begin(long at)
        {
            if (!Prepared) return false;
            Begun = true;
            if (at > 0)
            {
                try
                {
                    engine.SeekTo(at);
                    seekTarget = at;
                }
                catch (NotSupportedException) { NotSeekable(); at = 0; }
                catch (InvalidOperationException) { at = 0; }
            }
            lastPos = at;
            engine.Start();
            Paused = false;
            ApplySpeed();
            Started = true;
            stopDue = true;
            Send(PlaybackEvent.Start, at);
            timers.Cancel(progressRun);
            timers.PostDelayed(progressRun, ProgressMs);
            WatchFrom(at);
            return true;
        }

        /// <summary>False when there is nothing to pause.</summary>
        public bool Pause()
        {
            if (!Prepared || Paused || !Begun) return false;
            try { engine.Pause(); }
            catch (InvalidOperationException) { return false; }
            Paused = true;
            lastPos = Position();
            // After its STOP (a track change pending) a report would register the stopped session on the server again.
            if (Started) Send(PlaybackEvent.Pause, lastPos);
            timers.Cancel(progressRun);
            if (Started) timers.PostDelayed(progressRun, ProgressEvery());
            // Paused by the person (or the platform): standing still is no stall, and nothing polls meanwhile.
            timers.Cancel(watchRun);
            return true;
        }

        /// <summary>False when there is nothing to resume.</summary>
        public bool Resume()
        {
            if (!CanResume) return false;
            try { engine.Start(); }
            catch (InvalidOperationException) { return false; }
            Paused = false;
            ApplySpeed();
            if (Started) Send(PlaybackEvent.Resume, Position());
            timers.Cancel(progressRun);
            if (Started) timers.PostDelayed(progressRun, ProgressEvery());
            if (!retiring) WatchFrom(Position());
            return true;
        }

        /// <summary>
        /// Plays at [v] (pitch kept). Playing, it applies at once and answers false when the platform refuses it; before
        /// the start or paused it is kept for <see cref="Begin"/>/<see cref="Resume"/> (the platform would start a paused
        /// player). A refused speed falls back to 1×; a platform that never plays another speed (Tizen) is remembered in
        /// <see cref="Speeds.Supported"/>.
        /// </summary>
        public bool SetSpeed(float v)
        {
            var was = Speed;
            Speed = v;
            if (!Begun || Paused) return true;
            if (ApplySpeed()) return true;
            Speed = was;
            ApplySpeed();
            return false;
        }

        /// <summary>The kept <see cref="Speed"/> on the platform's player while it plays; false (and 1× again) when refused.</summary>
        bool ApplySpeed()
        {
            if (Speed == 1f && !spedUp) return true;
            try
            {
                engine.SetSpeed(Speed);
                spedUp = Speed != 1f;
                return true;
            }
            catch (Exception e)
            {
                Log("speed " + Speed + " refused: " + e.GetType().Name + " " + e.Message);
                if (e is NotSupportedException) Speeds.Refuse();
                Speed = 1f;
                return false;
            }
        }

        /// <summary>Seeks to [to] (kept inside the stream); false when it cannot seek now.</summary>
        public bool Seek(long to)
        {
            if (!Prepared) return false;
            var target = Math.Min(Math.Max(to, 0L), MaxSeek);
            try { engine.SeekTo(target); }
            catch (InvalidOperationException) { return false; }
            catch (NotSupportedException) { NotSeekable(); return false; }
            seekTarget = target;
            lastPos = target;
            // The person's seek gets the whole limit to land (paused or retiring, nothing watches).
            if (Begun && !Paused && !retiring) WatchFrom(target);
            return true;
        }

        /// <summary>The platform says the stream cannot seek (Android: MEDIA_INFO_NOT_SEEKABLE; Tizen: a seek refused).</summary>
        void NotSeekable()
        {
            if (!Seekable) return;
            Seekable = false;
            listener.OnChanged();
        }

        /// <summary>How the picture fills the screen (Tizen's display mode); false when the platform needs a new stream for it.</summary>
        public bool SetFit(Fit fit)
        {
            if (Released) return false;
            try { engine.SetFit(fit); return true; }
            catch (Exception e) { Log("fit " + fit + ": " + e.GetType().Name); return false; }
        }

        public void OnFirstFrame()
        {
            if (Released) return;
            FirstFrame = true;
            listener.OnFirstFrame();
            listener.OnChanged();
        }

        public void OnBuffering(bool on)
        {
            if (Released) return;
            Buffering = on;
            listener.OnBuffering(on);
            listener.OnChanged();
        }

        /// <summary>
        /// The platform could not decode the picture (no decoder came up, or it failed): it goes on with the sound alone
        /// under the poster and still says it plays. A stream the server converts may play (the fallback), else the error
        /// shows. The old stream of a track change goes anyway.
        /// </summary>
        public void OnVideoNotPlaying(string code)
        {
            if (Released) return;
            if (!retiring) { CannotPlay(Failure.Format, code ?? "", "video not playing"); return; }
            listener.OnChanged();
        }

        public void OnSeekComplete()
        {
            if (Released) return;
            seekTarget = -1;
            listener.OnSeekComplete();
        }

        public void OnCompleted()
        {
            if (Released) return;
            Completed = true;
            lastPos = DurationMs;
            timers.Cancel(watchRun);
            listener.OnCompleted();
        }

        public void OnError(EngineError kind, string code)
        {
            if (Released) return;
            code = code ?? "";
            Log("player error " + kind + " " + code + " at " + lastPos + " ms");
            Failure failure;
            switch (kind)
            {
                case EngineError.Network: failure = Failure.Network; break;
                case EngineError.Format: failure = Failure.Format; break;
                case EngineError.Open: failure = Failure.Open; break;
                case EngineError.Denied: failure = Failure.Denied; break;
                case EngineError.Missing: failure = Failure.Missing; break;
                case EngineError.Died: failure = Failure.Unknown; break;
                default: failure = Prepared ? Failure.Unknown : Failure.Open; break;
            }
            if (retiring)
            {
                // The old stream of a pending track change: no error view while the new one is on its way.
                if (heldFailure == null) { heldFailure = failure; heldCode = code; }
                return;
            }
            CannotPlay(failure, code, "player error " + kind + (code.Length > 0 ? " " + code : ""));
        }

        /// <summary>
        /// The platform stopped it for something else (Tizen's PlaybackInterrupted, the app sent away): counted as a pause
        /// (PAUSE reported, nothing watches), so the screen can stop and report as for the person's own Back.
        /// </summary>
        public void OnInterrupted()
        {
            if (Released) return;
            Log("interrupted by the platform at " + LastPosition + " ms");
            if (Prepared && Begun && !Paused)
            {
                Paused = true;
                lastPos = Position();
                if (Started) Send(PlaybackEvent.Pause, lastPos);
                timers.Cancel(progressRun);
                if (Started) timers.PostDelayed(progressRun, ProgressEvery());
            }
            timers.Cancel(watchRun);
            listener.OnInterrupted();
        }

        public void OnVideoSize(int width, int height)
        {
            if (Released || width <= 0 || height <= 0) return;
            listener.OnVideoSize(width, height);
        }

        public void OnTimedText(string text)
        {
            if (!Released) listener.OnTimedText(text);
        }

        /// <summary>Frees the decoders (the platform's release runs on a worker); no event and no report follows.</summary>
        public void Release()
        {
            if (Released) return;
            Released = true;
            Prepared = false;
            timers.Cancel(progressRun);
            timers.Cancel(probeRun);
            timers.Cancel(watchRun);
            engine.Release();
        }

        // ---- stall watch and fallback ----------------------------------------------------------------------------------

        /// <summary>Watches from [pos] with the whole limit ahead (opened, begun, resumed, reports restarted).</summary>
        void WatchFrom(long pos)
        {
            watchPos = pos;
            stillMs = 0;
            timers.Cancel(watchRun);
            if (!gaveUp) timers.PostDelayed(watchRun, WatchMs);
        }

        /// <summary>
        /// Every <see cref="WatchMs"/> while it prepares or plays, never while the person decides or pauses: a stream that
        /// stands still for its stall limit (preparing: the prepare limit) is stalled — buffering without end, a seek that
        /// never lands, a reader that stops.
        /// </summary>
        void Watch()
        {
            if (Released || Completed || retiring || gaveUp || (Prepared && (!Begun || Paused))) return;
            var pos = Prepared ? Position() : watchPos;
            if (Prepared && !Buffering && seekTarget < 0 && Math.Abs(pos - watchPos) >= MovedMs)
            {
                watchPos = pos;
                stillMs = 0;
            }
            else stillMs += WatchMs;
            if (stillMs < (Prepared ? stallLimit : prepareLimit)) { timers.PostDelayed(watchRun, WatchMs); return; }
            var what = !Prepared ? "not prepared" : Buffering ? "buffering" : seekTarget >= 0 ? "seeking" : "no progress";
            Log("stalled: " + what + " for " + stillMs / 1000 + " s at " + pos + " ms (" + Source.Method + ")");
            CannotPlay(Failure.Stalled, "", what + " for " + stillMs / 1000 + " s");
        }

        /// <summary>
        /// It cannot play as it is: the next step when one may help (<see cref="FallbackAfter"/>; the player asks the
        /// library again), else the error. Once: nothing more comes from this session.
        /// </summary>
        void CannotPlay(Failure failure, string code, string why)
        {
            if (gaveUp || Released) return;
            gaveUp = true;
            timers.Cancel(watchRun);
            timers.Cancel(probeRun);
            var next = FallbackAfter(Fallback, Source.Method, failure);
            if (next != null) listener.OnFallback(next.Value, failure, why);
            else listener.OnFailed(failure, code);
        }

        // ---- tracks ----------------------------------------------------------------------------------------------------

        /// <summary>The platform's tracks of [kind] (0 when it cannot say).</summary>
        public int Count(TrackKind kind)
        {
            try { return Math.Max(0, engine.Count(kind)); }
            catch (Exception) { return 0; }
        }

        /// <summary>The platform's track [index] of [kind]'s language, or null.</summary>
        public string Language(TrackKind kind, int index)
        {
            try { return engine.Language(kind, index); }
            catch (Exception) { return null; }
        }

        /// <summary>The platform's selected audio track, −1 = unknown.</summary>
        public int SelectedAudio()
        {
            try { return engine.Selected(TrackKind.Audio); }
            catch (Exception) { return -1; }
        }

        /// <summary>Selects the platform's track [index] of [kind]; false when it refuses (then a new stream does it).</summary>
        public bool Select(TrackKind kind, int index)
        {
            try { engine.Select(kind, index); return true; }
            catch (Exception e) { Log("select " + kind + " " + index + ": " + e.Message); return false; }
        }

        /// <summary>Turns the platform's track of [kind] off where it can (an in-band text track).</summary>
        public void Deselect(TrackKind kind)
        {
            try { engine.Select(kind, -1); }
            catch (Exception) { /* already off */ }
        }

        // ---- reports ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// STOP for this stream, once. One that never started reports where it would have started, so the saved resume
        /// point stays as it was (the server stores the position of a STOP). [failed]: after an error, at the last known
        /// position (the platform has none then).
        /// </summary>
        public void Stop(bool failed = false)
        {
            retiring = true;
            // Its server job ends now (a track change pending): its buffer may run dry, which is no stall of its own.
            timers.Cancel(watchRun);
            if (!stopDue) return;
            stopDue = false;
            var at = !Started ? StartAt : failed ? LastPosition : Position();
            Started = false;
            timers.Cancel(progressRun);
            Send(PlaybackEvent.Stop, at, failed);
        }

        /// <summary>
        /// A track change failed: this stream plays on, its reports start again (its STOP was sent). False when it failed
        /// meanwhile: its error is told now (<see cref="IListener.OnFailed"/>).
        /// </summary>
        public bool RestartReports()
        {
            if (!Prepared || Released) return true;
            retiring = false;
            if (heldFailure is Failure held) { listener.OnFailed(held, heldCode); return false; }
            Started = true;
            stopDue = true;
            Send(PlaybackEvent.Start, Position());
            timers.Cancel(progressRun);
            timers.PostDelayed(progressRun, ProgressEvery());
            if (Begun && !Paused) WatchFrom(Position());
            return true;
        }

        void Send(PlaybackEvent ev, long pos, bool failed = false)
        {
            // The tracks playing now (switched in the player or not); null where the source lists none.
            var a = Source.AudioTracks.Count == 0 ? null : Audio;
            int? sub = Source.SubtitleTracks.Count == 0 ? (int?)null : Subtitle;
            report(new PlaybackReport(ev, Source, pos, Paused, a, sub, failed));
        }

        void ProgressTick()
        {
            if (!Started) return;
            Send(PlaybackEvent.Progress, Position());
            timers.PostDelayed(progressRun, ProgressEvery());
        }

        /// <summary>PROGRESS while playing every 10 s; paused, only to keep the server's session.</summary>
        long ProgressEvery() => Paused ? PausedProgressMs : ProgressMs;

        // ---- probe -----------------------------------------------------------------------------------------------------

        /// <summary>
        /// Still not prepared: the platform retries an HTTP error for a while before it reports one. A status-only request
        /// (one byte, the body is never read) tells a missing file, a refused token or an unreachable server at once. Only
        /// a definite answer fails: a slow one (the server's disk spinning up, ≈ 8 s) or a busy server is asked again while
        /// the platform keeps preparing; any other answer leaves it to the platform.
        /// </summary>
        void Probe()
        {
            if (Prepared || Released || gaveUp) return;
            int n = ++probes;
            var url = Source.Url;
            var headers = Source.Headers;
            worker(() =>
            {
                var code = probe(url, headers);
                timers.Post(() =>
                {
                    if (Prepared || Released || gaveUp) return;
                    Log("stream not prepared yet (probe " + n + "), status " + code);
                    // None of these is fixed by another stream of the same server (FallbackAfter): the error shows.
                    switch (code)
                    {
                        case 401: case 403: CannotPlay(Failure.Denied, "HTTP " + code, "HTTP " + code); break;
                        case 404: case 410: CannotPlay(Failure.Missing, "HTTP " + code, "HTTP " + code); break;
                        case StreamProbe.Unreachable: CannotPlay(Failure.Server, "", "unreachable"); break;
                        case StreamProbe.NoAnswer: case 408: case 429: case 503: case 504:
                            if (n < ProbeMax) timers.PostDelayed(probeRun, ProbeAgainMs);
                            break;
                        default:
                            if (code >= 400) CannotPlay(Failure.Server, "HTTP " + code, "HTTP " + code);
                            break;
                    }
                });
            });
        }

        static void Log(string text) => PluginRegistry.Log("player: " + text);

        /// <summary>
        /// The next step after a stream asked for as [asked] and sent as [method] failed with [failure]; null = none, the
        /// error shows. Like Jellyfin's own clients: only for what a server stream can fix (a format or decoder the TV does
        /// not take, a stall), never a refused token, a missing file or a server that does not answer; a whole file whose
        /// connection broke plays no better as a server stream, while a server stream's network error is mostly its job
        /// failing (the next PlaybackInfo tells whether the server is there). A transcode the server chose itself is final,
        /// as is the last step.
        /// </summary>
        public static PlaybackFallback? FallbackAfter(PlaybackFallback asked, PlayMethod method, Failure failure)
        {
            bool fixable;
            switch (failure)
            {
                case Failure.Format: case Failure.Open: case Failure.Unknown: case Failure.Stalled: fixable = true; break;
                case Failure.Network: fixable = method != PlayMethod.DirectPlay; break;
                default: fixable = false; break;
            }
            if (!fixable) return null;
            switch (asked)
            {
                case PlaybackFallback.None: return method == PlayMethod.Transcode ? (PlaybackFallback?)null : PlaybackFallback.Remux;
                case PlaybackFallback.Remux: return PlaybackFallback.Transcode;
                default: return null;
            }
        }
    }

    /// <summary>The status-only request of <see cref="PlaybackSession"/>'s probe.</summary>
    public static class StreamProbe
    {
        const int ConnectMs = 4000;
        const int ReadMs = 8000;
        /// <summary>A definite network failure (unknown host, connection refused, no route).</summary>
        public const int Unreachable = -1;
        /// <summary>A timeout or anything inconclusive.</summary>
        public const int NoAnswer = -2;

        /// <summary>
        /// Its own client: the answer's headers are all it reads (Http's would read a whole file a server sends without
        /// the range). Redirects are followed; TLS is validated as usual (the library's address).
        /// </summary>
        static readonly HttpClient client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, UseCookies = false })
        { Timeout = Timeout.InfiniteTimeSpan };

        /// <summary>Blocking. The HTTP status of [url] for one byte; the body is not read. Never logs the URL.</summary>
        public static int Status(string url, IReadOnlyDictionary<string, string> headers)
        {
            if (url == null || !url.StartsWith("http", StringComparison.Ordinal)) return 200;
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                using (var cts = new CancellationTokenSource(ConnectMs + ReadMs))
                {
                    if (headers != null) foreach (var kv in headers) req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                    req.Headers.TryAddWithoutValidation("Range", "bytes=0-0");
                    using (var r = client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).GetAwaiter().GetResult())
                        return (int)r.StatusCode;
                }
            }
            catch (Exception e) when (Refused(e)) { return Unreachable; }
            catch (Exception e)
            {
                PluginRegistry.Log("player: probe: " + e.GetType().Name);
                return NoAnswer;
            }
        }

        /// <summary>Unknown host, connection refused, no route: a socket error the server's address alone explains.</summary>
        static bool Refused(Exception e)
        {
            for (var x = e; x != null; x = x.InnerException)
                if (x is SocketException s)
                    return s.SocketErrorCode == SocketError.HostNotFound || s.SocketErrorCode == SocketError.NoData ||
                        s.SocketErrorCode == SocketError.ConnectionRefused || s.SocketErrorCode == SocketError.HostUnreachable ||
                        s.SocketErrorCode == SocketError.NetworkUnreachable;
            return false;
        }
    }
}
