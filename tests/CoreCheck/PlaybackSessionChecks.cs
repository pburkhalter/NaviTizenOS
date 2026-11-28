using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Player;
using static Check;
using F = Navi.Core.Player.PlaybackSession.Failure;

/// <summary>
/// Android's PlaybackSessionTest, TrackChangeTest and FallbackTest (player/PlaybackSession on a fake engine and a
/// virtual clock: states, reports and their timing, the probe, track changes, the fallback ladder), case by case; then
/// Tizen's cases (per-kind tracks, a stream that cannot seek, a refused speed for good, the platform's interruption,
/// the picture fit).
/// </summary>
static class PlaybackSessionChecks
{
    static readonly (TrackKind, string) Video = (TrackKind.Video, "und"), Sound = (TrackKind.Audio, "ger"), Text = (TrackKind.Text, "ger");

    /// <summary>The episode of the box: MKV, H.264, two E-AC3 5.1 tracks the server lists.</summary>
    static readonly MediaTrack[] Eac3 = { new MediaTrack(1, "Deutsch · E-AC3 5.1", "ger", true), new MediaTrack(2, "English · E-AC3 5.1", "eng") };

    static string Last(Rig r) => r.Listener.Calls.LastOrDefault();

    static void Run()
    {
        Session();
        Probe();
        TrackChange();
        Fallback();
        Tizen();
    }

    static void Session()
    {
        // opensPreparesAndAsksTheActivity
        {
            var r = new Rig();
            True(r.Session.Open(), "session open: true");
            True(r.Engine.Opened, "session open: engine opened");
            Eq(1, r.Engine.Prepares, "session open: prepares once");
            True(!r.Session.Prepared, "session open: not prepared yet");
            r.Engine.Dur = 123_000;
            r.Engine.TrackList = new List<(TrackKind, string)> { Video, (TrackKind.Audio, "de"), (TrackKind.Audio, "en") };
            r.Engine.Say(e => e.OnPrepared());
            True(r.Session.Prepared, "session prepared");
            Eq("prepared", string.Join(",", r.Listener.Calls), "session prepared: told once");
            Eq(123_000L, r.Session.DurationMs, "session prepared: the platform's length");
            // Tizen's tracks are per kind: the audio tracks are 0 and 1 (Android: 1 and 2 in the whole list).
            Eq("0,1", string.Join(",", r.Session.LocalAudio), "session prepared: the audio tracks");
            True(r.Session.HasVideo, "session prepared: video");
            True(!r.Session.Begun, "session prepared: not begun");
            Eq(0, r.Reports.Count, "session prepared: no report");
        }
        // audioOnlyFileHasNoVideo
        {
            var r = new Rig();
            r.Session.Open();
            r.Engine.TrackList = new List<(TrackKind, string)> { (TrackKind.Audio, "de") };
            r.Engine.Say(e => e.OnPrepared());
            True(!r.Session.HasVideo, "session audio only: no video");
        }
        // beginStartsReportsAndProgressEveryTenSeconds
        {
            var r = new Rig().Playing();
            True(r.Engine.Playing, "session begin: plays");
            True(r.Session.Begun && r.Session.Started && r.Session.Moving, "session begin: begun, started, moving");
            Eq("START 0", string.Join("|", r.Events()), "session begin: START");
            r.Engine.Pos = 9_000;
            r.Timers.Advance(9_999);
            Eq(1, r.Reports.Count, "session progress: not before 10 s");
            r.Engine.Pos = 10_000;
            r.Timers.Advance(1);
            Eq("START 0|PROGRESS 10000", string.Join("|", r.Events()), "session progress: at 10 s");
            r.Engine.Pos = 20_000;
            r.Timers.Advance(10_000);
            Eq("PROGRESS 20000", r.Events().Last(), "session progress: every 10 s");
        }
        // beginAtResumePointSeeksAndShowsTheTargetUntilTheSeekCompletes
        {
            var r = new Rig(startAt: 95_000);
            r.Session.Open();
            r.Engine.Say(e => e.OnPrepared());
            r.Engine.Pos = 0;
            r.Session.Begin(95_000);
            Eq("95000", string.Join(",", r.Engine.Seeks), "session resume: seeks");
            r.Engine.Pos = 3; // the platform still reports the old position
            True(r.Session.Seeking && !r.Session.Moving, "session resume: seeking, not moving");
            Eq(95_000L, r.Session.Position(), "session resume: the target as position");
            Eq("START 95000", string.Join("|", r.Events()), "session resume: START at the target");
            r.Engine.Pos = 95_040;
            r.Engine.Say(e => e.OnSeekComplete());
            True(!r.Session.Seeking, "session resume: landed");
            Eq(95_040L, r.Session.Position(), "session resume: the platform's position again");
            Eq("seekComplete", Last(r), "session resume: told");
        }
        // resumeIsAskedOnlyBetweenStartAndEnd
        {
            True(new Rig(startAt: 95_000).Session.Resumable, "session resumable: in the middle");
            True(!new Rig(startAt: 4_000).Session.Resumable, "session resumable: not at the start");
            True(!new Rig(startAt: 595_000).Session.Resumable, "session resumable: not 10 s before the end");
            True(new Rig(PlayerTest.Source(durationMs: 0), startAt: 95_000).Session.Resumable, "session resumable: length unknown");
        }
        // pauseAndResumeReportAndKeepTheSessionAliveWhilePaused
        {
            var r = new Rig().Playing();
            r.Engine.Pos = 4_000;
            True(r.Session.Pause(), "session pause: true");
            True(!r.Engine.Playing && r.Session.Paused && !r.Session.Moving, "session pause: paused");
            True(!r.Session.Pause(), "session pause: already paused");
            Eq("PAUSE 4000 paused", r.Events().Last(), "session pause: PAUSE");
            // Paused: no PROGRESS after 10 s, one after 4 min (Jellyfin ends a session after 5 min without one).
            r.Timers.Advance(10_000);
            Eq(2, r.Reports.Count, "session pause: no PROGRESS after 10 s");
            r.Timers.Advance(PlaybackSession.PausedProgressMs - 10_000);
            Eq("PROGRESS 4000 paused", r.Events().Last(), "session pause: PROGRESS after 4 min");
            True(r.Session.CanResume, "session pause: can resume");
            True(r.Session.Resume(), "session resume: true");
            True(r.Engine.Playing, "session resume: plays");
            Eq("RESUME 4000", r.Events().Last(), "session resume: RESUME");
            r.Timers.Advance(PlaybackSession.ProgressMs);
            Eq("PROGRESS 4000", r.Events().Last(), "session resume: PROGRESS every 10 s again");
        }
        // pauseTheEngineRefusesChangesNothing
        {
            var r = new Rig().Playing();
            r.Engine.FailPause = true;
            True(!r.Session.Pause(), "session refused pause: false");
            True(!r.Session.Paused, "session refused pause: not paused");
            Eq(1, r.Reports.Count, "session refused pause: no report");
        }
        // nothingPausesBeforeItBegan
        {
            var r = new Rig();
            r.Session.Open();
            r.Engine.Say(e => e.OnPrepared());
            True(!r.Session.Pause() && !r.Session.Resume(), "session before begin: no pause, no resume");
            Eq(0, r.Reports.Count, "session before begin: no report");
        }
        // seekStaysInsideTheStream
        {
            var r = new Rig().Playing();
            True(r.Session.Seek(-5_000), "session seek before 0");
            Eq(0L, r.Engine.Seeks.Last(), "session seek: at least 0");
            True(r.Session.Seek(10_000_000), "session seek past the end");
            Eq(599_000L, r.Engine.Seeks.Last(), "session seek: a second before the end");
            Eq(599_000L, r.Session.Position(), "session seek: the target as position");
        }
        // bufferingStopsTheClockAndTellsTheActivity (Tizen: NOT_SEEKABLE is a seek the platform refuses, see Tizen())
        {
            var r = new Rig().Playing();
            r.Listener.Calls.Clear();
            r.Engine.Say(e => e.OnBuffering(true));
            True(r.Session.Buffering && !r.Session.Moving, "session buffering: stands still");
            r.Engine.Say(e => e.OnBuffering(false));
            True(!r.Session.Buffering, "session buffering: over");
            r.Engine.Say(e => e.OnFirstFrame());
            True(r.Session.FirstFrame, "session first frame");
            r.Engine.NoSeek = true;
            True(!r.Session.Seek(1_000), "session not seekable: seek false");
            True(!r.Session.Seekable, "session not seekable");
            Eq("buffering true,changed,buffering false,changed,firstFrame,changed,changed", string.Join(",", r.Listener.Calls), "session events: told in order");
        }
        // completionKeepsTheEndAsPosition
        {
            var r = new Rig().Playing();
            r.Engine.Pos = 1_234; // a platform may report an old position after the end
            r.Engine.Say(e => e.OnCompleted());
            True(r.Session.Completed, "session completed");
            Eq(600_000L, r.Session.Position(), "session completed: the end as position");
            Eq("completed", Last(r), "session completed: told");
            r.Session.Stop();
            Eq("STOP 600000", r.Events().Last(), "session completed: STOP at the end");
        }
        // stopIsSentOnceAtThePosition
        {
            var r = new Rig().Playing();
            r.Engine.Pos = 42_000;
            r.Session.Stop();
            r.Session.Stop();
            Eq("START 0|STOP 42000", string.Join("|", r.Events()), "session stop: once");
            True(!r.Session.Started, "session stop: not started");
            // No PROGRESS after a STOP.
            r.Timers.Advance(60_000);
            Eq(2, r.Reports.Count, "session stop: no PROGRESS after it");
        }
        // directPlayThatNeverStartedHasNoStop
        {
            var r = new Rig(startAt: 30_000);
            r.Session.Open();
            r.Session.Stop();
            Eq(0, r.Reports.Count, "session direct play never started: no STOP");
        }
        // serverStreamThatNeverStartedStopsAtItsStart
        {
            // The server's transcode runs from the first request: Back while it loads still ends it, and the resume
            // point stays where it was.
            var r = new Rig(PlayerTest.Source(PlayMethod.Transcode), startAt: 30_000);
            r.Session.Open();
            r.Session.Stop();
            Eq("STOP 30000", string.Join("|", r.Events()), "session transcode never started: STOP at its start");
        }
        // errorsAreWordedByKind (Tizen: the engine names the kind; Android's what/extra map to the same failures)
        {
            F? FailureFor(EngineError kind, bool prepared)
            {
                // The server's own transcode: no fallback step, every error shows (FallbackTest has the steps).
                var r = new Rig(PlayerTest.Source(PlayMethod.Transcode));
                r.Session.Open();
                if (prepared) r.Engine.Say(e => e.OnPrepared());
                r.Engine.Say(e => e.OnError(kind, "x"));
                return r.Listener.Failure;
            }
            Eq(F.Network, FailureFor(EngineError.Network, true), "session error: network");
            Eq(F.Format, FailureFor(EngineError.Format, false), "session error: format before prepared");
            Eq(F.Format, FailureFor(EngineError.Format, true), "session error: format");
            Eq(F.Open, FailureFor(EngineError.Unknown, false), "session error: unknown before prepared = open");
            Eq(F.Unknown, FailureFor(EngineError.Unknown, true), "session error: unknown after prepared");
            Eq(F.Unknown, FailureFor(EngineError.Died, false), "session error: the player service died");
            Eq(F.Open, FailureFor(EngineError.Open, true), "session error: open (Tizen InvalidUri)");
            Eq(F.Denied, FailureFor(EngineError.Denied, true), "session error: denied (Tizen DrmNotPermitted)");
            Eq(F.Missing, FailureFor(EngineError.Missing, false), "session error: missing (Tizen NoSuchFile)");
        }
        // failedStopUsesTheLastKnownPositionAndIsMarked
        {
            var r = new Rig().Playing();
            r.Engine.Pos = 7_000;
            r.Session.Position();
            r.Engine.Say(e => e.OnError(EngineError.Network, "ConnectionFailed"));
            Eq("ConnectionFailed", r.Listener.Code, "session failed: the platform's code");
            r.Engine.Pos = 0; // what a player in its error state might say
            r.Session.Stop(failed: true);
            Eq("STOP 7000 failed", r.Events().Last(), "session failed: STOP at the last position, marked");
        }
        // openThatThePlatformRefusesFails
        {
            var r = new Rig(PlayerTest.Source(PlayMethod.Transcode));
            r.Engine.FailOpen = true;
            True(!r.Session.Open(), "session refused open: false");
            Eq(F.Format, r.Listener.Failure, "session refused open: format");
            Eq(0, r.Engine.Prepares, "session refused open: no prepare");
            // The file as it is: the server may stream it instead.
            var file = new Rig();
            file.Engine.FailOpen = true;
            True(!file.Session.Open(), "session refused file: false");
            Eq("fallback Remux", string.Join(",", file.Listener.Calls), "session refused file: remux");
            Eq(0, file.Timers.Pending(), "session refused file: no timer left");
        }
        // reportsCarryTheTracksThatPlay
        {
            var r = new Rig(PlayerTest.Source(audio: new[] { new MediaTrack(1, "Deutsch"), new MediaTrack(2, "English") },
                subs: new[] { new MediaTrack(3, "Deutsch") }, subtitleIndex: 3)).Playing();
            Eq(1, r.Reports.Last().AudioIndex, "session report: audio");
            Eq(3, r.Reports.Last().SubtitleIndex, "session report: subtitle");
            r.Session.Audio = 2;
            r.Session.Subtitle = -1;
            r.Session.Stop();
            Eq(2, r.Reports.Last().AudioIndex, "session report: the audio switched in the player");
            Eq(-1, r.Reports.Last().SubtitleIndex, "session report: subtitle off");
            // A source without tracks of its own: nothing to report.
            var plain = new Rig().Playing();
            True(plain.Reports.Last().AudioIndex == null && plain.Reports.Last().SubtitleIndex == null, "session report: no tracks, none reported");
        }
        // aFailedTrackChangeStartsTheReportsAgain
        {
            var r = new Rig().Playing();
            r.Engine.Pos = 50_000;
            r.Session.Stop();
            r.Session.RestartReports();
            Eq("START 0|STOP 50000|START 50000", string.Join("|", r.Events()), "session restart reports");
            r.Timers.Advance(PlaybackSession.ProgressMs);
            Eq(PlaybackEvent.Progress, r.Reports.Last().Event, "session restart reports: PROGRESS again");
        }
        // releaseEndsEventsTimersAndReports
        {
            var r = new Rig().Playing();
            r.Session.Release();
            True(r.Engine.Released && r.Session.Released && !r.Session.Prepared, "session release: released");
            Eq(0, r.Timers.Pending(), "session release: no timer");
            r.Timers.Advance(60_000);
            Eq(1, r.Reports.Count, "session release: no report");
            r.Listener.Calls.Clear();
            // A stale callback of the platform (queued before the release) goes nowhere.
            r.Session.OnCompleted();
            r.Session.OnError(EngineError.Network, "");
            Eq(0, r.Listener.Calls.Count, "session release: stale events go nowhere");
            True(!r.Session.Seek(1_000), "session release: no seek");
        }
        // videoSizeIsPassedOnOnlyWhenKnown
        {
            var r = new Rig().Playing();
            r.Listener.Calls.Clear();
            r.Engine.Say(e => e.OnVideoSize(0, 0));
            r.Engine.Say(e => e.OnVideoSize(1920, 800));
            Eq("video 1920x800", string.Join(",", r.Listener.Calls), "session video size: only when known");
        }
    }

    static void Probe()
    {
        // noProbeWhenItPreparesInTime
        {
            var r = new Rig(probeStatus: 404);
            r.Session.Open();
            r.Timers.Advance(2_000);
            r.Engine.Say(e => e.OnPrepared());
            r.Timers.Advance(60_000);
            Eq(0, r.Probes, "probe: none when it prepares in time");
            Eq(null, r.Listener.Failure, "probe: no failure");
        }
        // aMissingFileFailsAtOnce
        {
            var r = new Rig(probeStatus: 404);
            r.Session.Open();
            r.Timers.Advance(PlaybackSession.ProbeAfterMs);
            Eq(1, r.Probes, "probe: after 2.5 s");
            Eq(F.Missing, r.Listener.Failure, "probe 404: missing");
            Eq("HTTP 404", r.Listener.Code, "probe 404: code");
        }
        // aRefusedTokenAndAnUnreachableServerFail
        {
            var denied = new Rig(probeStatus: 401);
            denied.Session.Open();
            denied.Timers.Advance(PlaybackSession.ProbeAfterMs);
            Eq(F.Denied, denied.Listener.Failure, "probe 401: denied");
            var gone = new Rig(probeStatus: StreamProbe.Unreachable);
            gone.Session.Open();
            gone.Timers.Advance(PlaybackSession.ProbeAfterMs);
            Eq(F.Server, gone.Listener.Failure, "probe unreachable: server");
            Eq("", gone.Listener.Code, "probe unreachable: no code");
        }
        // aSlowServerIsAskedAgainAFewTimes
        {
            var r = new Rig(probeStatus: StreamProbe.NoAnswer);
            r.Session.Open();
            r.Timers.Advance(PlaybackSession.ProbeAfterMs + 60_000);
            Eq(PlaybackSession.ProbeMax, r.Probes, "probe no answer: asked again, at most six times");
            Eq(null, r.Listener.Failure, "probe no answer: no failure from the probe");
        }
        // aHealthyAnswerLeavesItToThePlatform
        {
            var r = new Rig(probeStatus: 206);
            r.Session.Open();
            r.Timers.Advance(60_000);
            Eq(1, r.Probes, "probe 206: once");
            Eq(null, r.Listener.Failure, "probe 206: left to the platform");
        }
    }

    static void TrackChange()
    {
        // anErrorOfTheRetiringStreamIsHeldWhileTheNewOneComes
        {
            var r = new Rig(PlayerTest.Source(PlayMethod.Transcode)).Playing();
            r.Engine.Pos = 30_000;
            r.Session.Stop(); // the track change asks the library for a new stream
            r.Engine.Say(e => e.OnError(EngineError.Network, "")); // the server ended the old transcode
            Eq(null, r.Listener.Failure, "track change: the old stream's error is held");
            True(!r.Listener.Calls.Any(c => c.StartsWith("failed")), "track change: no error view");
            r.Engine.Pos = 0; // what the player says in its error state
            Eq(30_000L, r.Session.Position(), "track change: the last position");
        }
        // aHeldErrorIsToldWhenTheTrackChangeFails
        {
            var r = new Rig(PlayerTest.Source(PlayMethod.Transcode)).Playing();
            r.Session.Stop();
            r.Engine.Say(e => e.OnError(EngineError.Network, ""));
            True(!r.Session.RestartReports(), "track change failed: the held error");
            Eq(F.Network, r.Listener.Failure, "track change failed: told now");
            Eq("START 0|STOP 0", string.Join("|", r.Events()), "track change failed: no START for a stream that is gone");
        }
        // noPauseOrResumeReportsForAStoppedStream
        {
            // Jellyfin would register the stopped session again.
            var r = new Rig(PlayerTest.Source(PlayMethod.Transcode)).Playing();
            r.Session.Stop();
            True(r.Session.Pause() && r.Session.Resume(), "track change: pause and resume still work");
            Eq("START 0|STOP 0", string.Join("|", r.Events()), "track change: no PAUSE/RESUME after the STOP");
            r.Timers.Advance(PlaybackSession.PausedProgressMs);
            Eq(2, r.Reports.Count, "track change: no PROGRESS");
            // The change failed: the stream plays on and reports again.
            True(r.Session.RestartReports(), "track change failed: reports again");
            True(r.Session.Pause(), "track change failed: pause");
            Eq("START 0|STOP 0|START 0|PAUSE 0 paused", string.Join("|", r.Events()), "track change failed: PAUSE reported");
        }
    }

    static Rig Prepared(Rig r, params (TrackKind, string)[] tracks)
    {
        r.Session.Open();
        r.Engine.TrackList = tracks.ToList();
        r.Engine.Say(e => e.OnPrepared());
        return r;
    }

    static void Fallback()
    {
        // aFileWhoseSoundTheReaderSkipsFallsBackBeforeItStarts
        {
            // Android 12's MatroskaExtractor drops A_EAC3 (Tizen: an audio codec the TV refuses): the platform lists the
            // video and a subtitle, no audio.
            var r = Prepared(new Rig(PlayerTest.Source(audio: Eac3, width: 1920), startAt: 1_234_000), Video, Text);
            Eq("fallback Remux", string.Join(",", r.Listener.Calls), "fallback no audio: remux");
            Eq(F.Format, r.Listener.FallbackFailure, "fallback no audio: format");
            True(r.Listener.Why.StartsWith("no audio track"), "fallback no audio: why");
            True(!r.Session.Begun && !r.Engine.Playing, "fallback no audio: never started");
            Eq(0, r.Timers.Pending(), "fallback no audio: no probe, no watch, no progress");
            // A whole file that never started has no STOP (no job on the server); the resume point stays.
            r.Session.Stop(failed: true);
            Eq(0, r.Reports.Count, "fallback no audio: no STOP");
            Eq(1_234_000L, r.Session.LastPosition, "fallback no audio: the resume point stays");
        }
        // theSameAtTheLastStepPlaysAnyway
        {
            var r = Prepared(new Rig(PlayerTest.Source(PlayMethod.Transcode, audio: Eac3, width: 1920), fallback: PlaybackFallback.Transcode), Video);
            Eq("prepared", string.Join(",", r.Listener.Calls), "fallback last step: plays anyway");
        }
        // aServerStreamThatListsNoTracksIsNoMissingTrack
        {
            // HLS: the platform lists none of the main tracks (or only a subtitle or metadata one).
            Eq("prepared", string.Join(",", Prepared(new Rig(PlayerTest.Source(PlayMethod.DirectStream, audio: Eac3, width: 1920))).Listener.Calls),
                "fallback HLS without tracks: plays");
            Eq("prepared", string.Join(",", Prepared(new Rig(PlayerTest.Source(PlayMethod.Transcode, audio: Eac3, width: 1920)), Text).Listener.Calls),
                "fallback transcode with a text track only: plays");
            // An audio rendition of an HLS transcode without the video in the track list is not a missing video.
            Eq("prepared", string.Join(",", Prepared(new Rig(PlayerTest.Source(PlayMethod.Transcode, audio: Eac3, width: 1920)), Sound).Listener.Calls),
                "fallback transcode with audio only: plays");
            // A file whose sound and picture are both there plays; so does one the server lists no tracks for.
            Eq("prepared", string.Join(",", Prepared(new Rig(PlayerTest.Source(audio: Eac3, width: 1920)), Video, Sound, Text).Listener.Calls),
                "fallback all tracks: plays");
            Eq("prepared", string.Join(",", Prepared(new Rig(PlayerTest.Source(width: 1920)), Video).Listener.Calls), "fallback no listed tracks: plays");
        }
        // aFileWhosePictureTheReaderSkipsFallsBack
        {
            var r = Prepared(new Rig(PlayerTest.Source(audio: Eac3, width: 1920)), Sound);
            Eq("fallback Remux", string.Join(",", r.Listener.Calls), "fallback no video: remux");
            Eq("no video track", r.Listener.Why, "fallback no video: why");
            // Music without a picture (the server states no video) is no missing video.
            Eq("prepared", string.Join(",", Prepared(new Rig(PlayerTest.Source(audio: Eac3)), Sound).Listener.Calls), "fallback music: plays");
        }
        // aPictureThePlatformCannotDecodeFallsBack (Android's 805, 7d31630)
        {
            // The emulator, the next episode: "Failed to create video/avc decoder", NuPlayer plays the sound alone and says
            // so (805); Tizen: VideoCodecNotSupported while the sound plays.
            var r = new Rig(PlayerTest.Source(audio: Eac3, width: 1920)).Playing();
            r.Engine.Say(e => e.OnVideoNotPlaying("805"));
            Eq("fallback Remux", Last(r), "fallback picture not decoded: remux");
            Eq(F.Format, r.Listener.FallbackFailure, "fallback picture not decoded: format");
            Eq("video not playing", r.Listener.Why, "fallback picture not decoded: why");
            // The remux does not decode either: a transcode.
            var remux = new Rig(PlayerTest.Source(PlayMethod.DirectStream, width: 1920), fallback: PlaybackFallback.Remux).Playing();
            remux.Engine.Say(e => e.OnVideoNotPlaying("805"));
            Eq("fallback Transcode", Last(remux), "fallback picture not decoded in the remux: transcode");
            // At the last step the error shows.
            var last = new Rig(PlayerTest.Source(PlayMethod.Transcode, width: 1920), fallback: PlaybackFallback.Transcode).Playing();
            last.Engine.Say(e => e.OnVideoNotPlaying("805"));
            Eq("failed Format", Last(last), "fallback picture not decoded at the last step: the error");
            Eq("805", last.Listener.Code, "fallback picture not decoded: the code");
            // The old stream of a track change goes anyway: no answer from it.
            var retiring = new Rig(PlayerTest.Source(audio: Eac3, width: 1920)).Playing();
            retiring.Session.Stop();
            retiring.Engine.Say(e => e.OnVideoNotPlaying("805"));
            True(!retiring.Listener.Gave(), "fallback picture not decoded while retiring: nothing");
        }
        // endlessBufferingAfterTheResumeSeekFallsBackAfterFifteenSeconds
        {
            var r = new Rig(PlayerTest.Source(audio: Eac3, width: 1920), startAt: 95_000).Playing(95_000);
            r.Engine.Pos = 95_000;
            r.Engine.Say(e => e.OnBuffering(true)); // "buffer low, pausing..."
            r.Timers.Advance(PlaybackSession.StallMs - 1);
            True(!r.Listener.Gave(), "fallback buffering: not before 15 s");
            r.Timers.Advance(1);
            Eq("fallback Remux", Last(r), "fallback buffering: remux after 15 s");
            Eq(F.Stalled, r.Listener.FallbackFailure, "fallback buffering: stalled");
            Eq("buffering for 15 s", r.Listener.Why, "fallback buffering: why");
            // The screen's closeSession: STOP marked failed at the position, so Jellyfin keeps the play state as it was.
            r.Session.Stop(failed: true);
            Eq("START 95000|PROGRESS 95000|STOP 95000 failed", string.Join("|", r.Events()), "fallback buffering: reports");
            r.Timers.Advance(10 * 60_000);
            Eq(1, r.Listener.Calls.Count(c => c.StartsWith("fallback")), "fallback buffering: once");
        }
        // aPositionThatStandsStillWithoutBufferingIsAStallToo
        {
            var r = new Rig().Playing();
            r.Timers.Advance(PlaybackSession.StallMs);
            Eq("fallback Remux", Last(r), "fallback no progress: remux");
            Eq("no progress for 15 s", r.Listener.Why, "fallback no progress: why");
        }
        // playingNeverStallsAndShortBufferingIsFine
        {
            var r = new Rig().Playing();
            for (int i = 1; i <= 60; i++) { r.Engine.Pos += 1_000; r.Timers.Advance(1_000); }
            // Ten seconds of buffering (the NAS's disk waking), then it plays on.
            r.Engine.Say(e => e.OnBuffering(true));
            r.Timers.Advance(10_000);
            r.Engine.Say(e => e.OnBuffering(false));
            for (int i = 1; i <= 30; i++) { r.Engine.Pos += 1_000; r.Timers.Advance(1_000); }
            True(!r.Listener.Gave(), "fallback: playing and short buffering never stall");
        }
        // thePersonsPauseNeverCounts
        {
            var r = new Rig().Playing();
            r.Engine.Pos = 3_000;
            r.Timers.Advance(5_000);
            True(r.Session.Pause(), "fallback pause: paused");
            r.Timers.Advance(30 * 60_000);
            True(!r.Listener.Gave(), "fallback pause: never counts");
            // Resumed, the limit starts again from there.
            True(r.Session.Resume(), "fallback pause: resumed");
            r.Timers.Advance(PlaybackSession.StallMs - 1);
            True(!r.Listener.Calls.Any(c => c.StartsWith("fallback")), "fallback pause: the whole limit after the resume");
            r.Timers.Advance(1);
            Eq("fallback Remux", Last(r), "fallback pause: then a stall");
        }
        // theResumeQuestionNeverCounts
        {
            var r = new Rig(startAt: 95_000);
            r.Session.Open();
            r.Engine.Say(e => e.OnPrepared());
            r.Timers.Advance(10 * 60_000); // the person thinks about "Fortsetzen ab …"
            Eq("prepared", string.Join(",", r.Listener.Calls), "fallback resume question: never counts");
        }
        // aSeekGetsTheWholeLimit
        {
            var r = new Rig().Playing();
            r.Engine.Pos = 5_000;
            r.Timers.Advance(12_000);
            r.Session.Seek(200_000); // lands slowly
            r.Timers.Advance(PlaybackSession.StallMs - 1);
            True(!r.Listener.Calls.Any(c => c.StartsWith("fallback")), "fallback seek: the whole limit");
            r.Timers.Advance(1);
            Eq("seeking for 15 s", r.Listener.Why, "fallback seek: why");
        }
        // aTranscodeGetsLongerAndThenTheErrorShows
        {
            // The server's encoder restarts at the resume point: seconds of buffering are normal there.
            var r = new Rig(PlayerTest.Source(PlayMethod.Transcode), startAt: 95_000).Playing(95_000);
            r.Engine.Pos = 95_000;
            r.Engine.Say(e => e.OnBuffering(true));
            r.Timers.Advance(PlaybackSession.StallMs);
            True(!r.Listener.Gave(), "fallback transcode: longer than 15 s");
            r.Timers.Advance(PlaybackSession.StallTranscodeMs - PlaybackSession.StallMs);
            // The server's own transcode is final: the error view instead of an endless spinner.
            Eq("failed Stalled", Last(r), "fallback transcode: the error after 45 s");
            True(!r.Listener.Calls.Any(c => c.StartsWith("fallback")), "fallback transcode: no step");
        }
        // theRemuxStepFallsBackToATranscodeAndThatOneFails
        {
            var remux = new Rig(PlayerTest.Source(PlayMethod.DirectStream), fallback: PlaybackFallback.Remux).Playing();
            remux.Engine.Say(e => e.OnError(EngineError.Format, ""));
            Eq("fallback Transcode", Last(remux), "fallback remux error: transcode");
            // A remux's network error is mostly the server's job failing: one more step.
            var io = new Rig(PlayerTest.Source(PlayMethod.Transcode), fallback: PlaybackFallback.Remux).Playing();
            io.Engine.Say(e => e.OnError(EngineError.Network, ""));
            Eq("fallback Transcode", Last(io), "fallback remux network error: transcode");
            // The second failure as a transcode: the error view, with its reason and code.
            var last = new Rig(PlayerTest.Source(PlayMethod.Transcode), fallback: PlaybackFallback.Transcode).Playing();
            last.Engine.Say(e => e.OnError(EngineError.Format, "NotSupportedFile"));
            Eq("failed Format", Last(last), "fallback transcode error: the error");
            Eq("NotSupportedFile", last.Listener.Code, "fallback transcode error: the code");
            var stalled = new Rig(PlayerTest.Source(PlayMethod.Transcode), fallback: PlaybackFallback.Transcode).Playing();
            stalled.Timers.Advance(PlaybackSession.StallTranscodeMs);
            Eq("failed Stalled", Last(stalled), "fallback transcode stall: the error");
        }
        // aDirectPlayErrorFallsBackOnlyWhereAServerStreamHelps
        {
            var format = new Rig().Playing();
            format.Engine.Say(e => e.OnError(EngineError.Format, ""));
            Eq("fallback Remux", Last(format), "fallback direct format: remux");
            var died = new Rig().Playing();
            died.Engine.Say(e => e.OnError(EngineError.Died, ""));
            Eq("fallback Remux", Last(died), "fallback direct died: remux");
            // The connection to a whole file broke: a remux reads the same file over the same network.
            var io = new Rig().Playing();
            io.Engine.Say(e => e.OnError(EngineError.Network, ""));
            Eq("failed Network", Last(io), "fallback direct network: the error");
            // A missing file or a refused token is the same for every stream.
            var missing = new Rig(probeStatus: 404);
            missing.Session.Open();
            missing.Timers.Advance(PlaybackSession.ProbeAfterMs);
            Eq("failed Missing", Last(missing), "fallback missing: the error");
            var drm = new Rig().Playing();
            drm.Engine.Say(e => e.OnError(EngineError.Denied, "DrmNotPermitted"));
            Eq("failed Denied", Last(drm), "fallback denied: the error");
        }
        // onlyOneAnswerPerStream
        {
            var r = new Rig().Playing();
            r.Engine.Say(e => e.OnError(EngineError.Format, ""));
            r.Engine.Say(e => e.OnError(EngineError.Network, ""));
            r.Timers.Advance(60_000);
            Eq("fallback Remux", string.Join(",", r.Listener.Calls.Where(c => c.StartsWith("fallback") || c.StartsWith("failed"))), "fallback: one answer per stream");
        }
        // aStreamThatNeverPreparesIsAStall
        {
            // The server answers the probe but never sends the stream (no definite error to tell).
            var r = new Rig(probeStatus: 206);
            r.Session.Open();
            r.Timers.Advance(PlaybackSession.PrepareMs - 1);
            True(!r.Listener.Calls.Any(c => c.StartsWith("fallback")), "fallback never prepared: not before 30 s");
            r.Timers.Advance(1);
            Eq("fallback Remux", Last(r), "fallback never prepared: remux");
            Eq("not prepared for 30 s", r.Listener.Why, "fallback never prepared: why");
            // A server stream's STOP for the job it never started.
            var hls = new Rig(PlayerTest.Source(PlayMethod.DirectStream), startAt: 60_000, probeStatus: 206, fallback: PlaybackFallback.Remux);
            hls.Session.Open();
            hls.Timers.Advance(PlaybackSession.PrepareMs);
            Eq("fallback Transcode", Last(hls), "fallback never prepared remux: transcode");
            hls.Session.Stop(failed: true);
            Eq("STOP 60000 failed", string.Join("|", hls.Events()), "fallback never prepared remux: STOP for the job");
        }
        // aPendingTrackChangeAndTheEndNeverStall
        {
            var change = new Rig(PlayerTest.Source(PlayMethod.Transcode)).Playing();
            change.Session.Stop(); // the server ends this stream's job; its buffer runs dry
            change.Engine.Say(e => e.OnBuffering(true));
            change.Timers.Advance(10 * 60_000);
            True(!change.Listener.Gave(), "fallback: a pending track change never stalls");
            var end = new Rig().Playing();
            end.Engine.Say(e => e.OnCompleted());
            end.Timers.Advance(10 * 60_000);
            True(!end.Listener.Gave(), "fallback: the end never stalls");
        }
        // theSteps
        {
            var fixable = F.Format;
            Eq(PlaybackFallback.Remux, PlaybackSession.FallbackAfter(PlaybackFallback.None, PlayMethod.DirectPlay, fixable), "steps: direct play → remux");
            Eq(PlaybackFallback.Remux, PlaybackSession.FallbackAfter(PlaybackFallback.None, PlayMethod.DirectStream, fixable), "steps: direct stream → remux");
            Eq(null, PlaybackSession.FallbackAfter(PlaybackFallback.None, PlayMethod.Transcode, fixable), "steps: the server's transcode is final");
            Eq(PlaybackFallback.Transcode, PlaybackSession.FallbackAfter(PlaybackFallback.Remux, PlayMethod.DirectStream, fixable), "steps: remux → transcode");
            Eq(PlaybackFallback.Transcode, PlaybackSession.FallbackAfter(PlaybackFallback.Remux, PlayMethod.Transcode, fixable), "steps: remux as transcode → transcode");
            Eq(null, PlaybackSession.FallbackAfter(PlaybackFallback.Transcode, PlayMethod.Transcode, fixable), "steps: the last step");
            foreach (var never in new[] { F.Denied, F.Missing, F.Server })
            {
                Eq(null, PlaybackSession.FallbackAfter(PlaybackFallback.None, PlayMethod.DirectPlay, never), "steps: never for " + never);
                Eq(null, PlaybackSession.FallbackAfter(PlaybackFallback.Remux, PlayMethod.DirectStream, never), "steps: never for " + never + " (remux)");
            }
            Eq(null, PlaybackSession.FallbackAfter(PlaybackFallback.None, PlayMethod.DirectPlay, F.Network), "steps: a whole file's network error");
            Eq(PlaybackFallback.Remux, PlaybackSession.FallbackAfter(PlaybackFallback.None, PlayMethod.DirectStream, F.Network), "steps: a server stream's network error");
        }
    }

    /// <summary>Tizen's own cases: what the platform refuses as exceptions (docs/research/player-tizen.md §4).</summary>
    static void Tizen()
    {
        // A resume point in a stream that cannot seek: it starts from 0 and says so.
        {
            var r = new Rig(startAt: 95_000);
            r.Session.Open();
            r.Engine.Say(e => e.OnPrepared());
            r.Engine.NoSeek = true;
            True(r.Session.Begin(95_000), "tizen not seekable: begins");
            True(!r.Session.Seekable && !r.Session.Seeking, "tizen not seekable: no seek in flight");
            Eq("START 0", string.Join("|", r.Events()), "tizen not seekable: START where it really starts");
        }
        // A TV that plays no other speed: 1× stays, and the menu leaves Geschwindigkeit out from now on.
        {
            Speeds.Reset();
            var r = new Rig().Playing();
            r.Engine.NoSpeed = true;
            True(!r.Session.SetSpeed(1.5f), "tizen speed: refused");
            Eq(1f, r.Session.Speed, "tizen speed: 1× again");
            True(!Speeds.Supported, "tizen speed: not offered any more");
            Speeds.Reset();
            // A stream's own refusal (passed-through sound on Android) keeps the menu's speeds.
            var pass = new Rig().Playing();
            pass.Engine.RefuseSpeed = true;
            True(!pass.Session.SetSpeed(2f), "tizen speed: refused by the stream");
            True(Speeds.Supported, "tizen speed: still offered");
        }
        // The platform takes the player away (another app, a resource conflict): a pause, then the screen decides.
        {
            var r = new Rig().Playing();
            r.Engine.Pos = 12_000;
            r.Engine.Say(e => e.OnInterrupted());
            True(r.Session.Paused, "tizen interrupted: paused");
            Eq("interrupted", Last(r), "tizen interrupted: told");
            Eq("PAUSE 12000 paused", r.Events().Last(), "tizen interrupted: PAUSE reported");
            r.Timers.Advance(30 * 60_000);
            True(!r.Listener.Gave(), "tizen interrupted: no stall while it waits");
            r.Session.Stop();
            Eq("STOP 12000 paused", r.Events().Last(), "tizen interrupted: STOP at the position");
        }
        // Tracks per kind: a switch in the player, refused → false (the screen restreams); a text track off.
        {
            var r = new Rig().Playing();
            True(r.Session.Select(TrackKind.Audio, 1), "tizen select: audio 1");
            r.Session.Deselect(TrackKind.Text);
            Eq("Audio 1,Text -1", string.Join(",", r.Engine.Picks), "tizen select: what the platform was asked");
            r.Engine.RefuseSelect = true;
            True(!r.Session.Select(TrackKind.Audio, 0), "tizen select refused: false");
        }
        // Bild: a property of the platform, or a new stream when it refuses.
        {
            var r = new Rig().Playing();
            True(r.Session.SetFit(Fit.Fill), "tizen fit: set");
            Eq(Fit.Fill, r.Engine.Fits.Last(), "tizen fit: on the platform");
            r.Engine.RefuseFit = true;
            True(!r.Session.SetFit(Fit.Stretch), "tizen fit refused: false");
        }
    }
}
