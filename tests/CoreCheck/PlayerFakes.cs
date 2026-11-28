using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Player;

// Android's app/src/test/…/player/Fakes.kt: a virtual clock, the platform player as a check drives it, a listener that
// records what a session tells the player screen, and a session on fakes.

/// <summary>A virtual clock: posted runs happen when <see cref="Advance"/> passes their time, in order.</summary>
sealed class FakeTimers : ITimers
{
    sealed class Due
    {
        public long At, Seq;
        public Action Run;
    }

    readonly List<Due> tasks = new List<Due>();
    long seq;

    public long Now { get; private set; }

    public void Post(Action r) => PostDelayed(r, 0);

    public void PostDelayed(Action r, long ms) => tasks.Add(new Due { At = Now + ms, Seq = seq++, Run = r });

    public void Cancel(Action r) => tasks.RemoveAll(t => t.Run == r);

    public int Pending(Action r = null) => tasks.Count(t => r == null || t.Run == r);

    /// <summary>Runs everything due within [ms] from now.</summary>
    public void Advance(long ms)
    {
        var end = Now + ms;
        while (true)
        {
            var next = tasks.Where(t => t.At <= end).OrderBy(t => t.At).ThenBy(t => t.Seq).FirstOrDefault();
            if (next == null) break;
            tasks.Remove(next);
            Now = next.At;
            next.Run();
        }
        Now = end;
    }
}

/// <summary>The platform player as a check drives it: calls are recorded, events are sent by the check.</summary>
sealed class FakeEngine : IEngine
{
    public IEngineEvents Events { get; set; }
    public bool Opened, Playing, Released, FailOpen, FailPause;
    public int Prepares;
    public readonly List<long> Seeks = new List<long>();
    /// <summary>Track selections ("Audio 1", "Text -1"), in order.</summary>
    public readonly List<string> Picks = new List<string>();
    public long Pos, Dur;
    /// <summary>The file's tracks as the platform sees them (kind, language), in its order.</summary>
    public List<(TrackKind kind, string language)> TrackList = new List<(TrackKind, string)>();
    /// <summary>Speeds the platform was given, in order; [RefuseSpeed] answers like passed-through sound, [NoSpeed] like a TV that plays no other rate.</summary>
    public readonly List<float> Speeds = new List<float>();
    public bool RefuseSpeed, NoSpeed, NoSeek, RefuseSelect, RefuseFit;
    public readonly List<Fit> Fits = new List<Fit>();

    public void Open(string url)
    {
        if (FailOpen) throw new IOException("refused");
        Opened = true;
    }

    public void Prepare() => Prepares++;
    public void Start() => Playing = true;

    public void Pause()
    {
        if (FailPause) throw new InvalidOperationException("not now");
        Playing = false;
    }

    public void SeekTo(long ms)
    {
        if (NoSeek) throw new NotSupportedException("not seekable");
        Seeks.Add(ms);
        Pos = ms;
    }

    public long Position => Pos;
    public long Duration => Dur;
    public int Count(TrackKind kind) => TrackList.Count(t => t.kind == kind);
    public string Language(TrackKind kind, int index) => TrackList.Where(t => t.kind == kind).ElementAt(index).language;
    public int Selected(TrackKind kind) => -1;

    public void Select(TrackKind kind, int index)
    {
        if (RefuseSelect) throw new InvalidOperationException("not now");
        Picks.Add(kind + " " + index);
    }

    public void SetSpeed(float speed)
    {
        if (NoSpeed) throw new NotSupportedException("streaming");
        if (RefuseSpeed && speed != 1f) throw new InvalidOperationException("passthrough");
        Speeds.Add(speed);
        Playing = true;
    }

    public void SetFit(Fit fit)
    {
        if (RefuseFit) throw new InvalidOperationException("idle only");
        Fits.Add(fit);
    }

    public void Release()
    {
        Released = true;
        Events = null;
    }

    /// <summary>What the platform would say (nothing once released, like the real engine).</summary>
    public void Say(Action<IEngineEvents> e) { var ev = Events; if (ev != null) e(ev); }
}

/// <summary>Records what a session tells the player screen.</summary>
sealed class RecordingListener : PlaybackSession.IListener
{
    public readonly List<string> Calls = new List<string>();
    public PlaybackSession.Failure? Failure;
    public string Code = "";
    /// <summary>The step asked for, what failed and why (<see cref="OnFallback"/>); [Failure] stays for <see cref="OnFailed"/>.</summary>
    public PlaybackFallback? Fallback;
    public PlaybackSession.Failure? FallbackFailure;
    public string Why = "";

    public void OnPrepared(PlaybackSession s) => Calls.Add("prepared");
    public void OnFirstFrame() => Calls.Add("firstFrame");
    public void OnBuffering(bool on) => Calls.Add("buffering " + (on ? "true" : "false"));
    public void OnChanged() => Calls.Add("changed");
    public void OnSeekComplete() => Calls.Add("seekComplete");
    public void OnCompleted() => Calls.Add("completed");

    public void OnFailed(PlaybackSession.Failure failure, string code)
    {
        Calls.Add("failed " + failure);
        Failure = failure;
        Code = code;
    }

    public void OnFallback(PlaybackFallback to, PlaybackSession.Failure failure, string why)
    {
        Calls.Add("fallback " + to);
        Fallback = to;
        FallbackFailure = failure;
        Why = why;
    }

    public void OnInterrupted() => Calls.Add("interrupted");
    public void OnVideoSize(int width, int height) => Calls.Add("video " + width + "x" + height);
    public void OnTimedText(string text) => Calls.Add("text " + text);

    public bool Gave() => Calls.Any(c => c.StartsWith("fallback") || c.StartsWith("failed"));
}

static class PlayerTest
{
    /// <summary>Runs work at once (Android's direct executor).</summary>
    public static readonly Action<Action> Direct = a => a();

    public static PlaybackSource Source(PlayMethod method = PlayMethod.DirectPlay, long durationMs = 600_000, IReadOnlyList<MediaTrack> audio = null,
        IReadOnlyList<MediaTrack> subs = null, int? subtitleIndex = null, IReadOnlyDictionary<int, string> subtitles = null,
        /* the video's width as the server states it (0 = no video stream known) */ int width = 0) =>
        new PlaybackSource("item1", "http://server/stream", new Dictionary<string, string> { ["Authorization"] = "x" }, method, 0, durationMs, "Film",
            audioTracks: audio, subtitleTracks: subs, audioIndex: audio?.FirstOrDefault()?.Index, subtitleIndex: subtitleIndex, subtitles: subtitles,
            width: width, height: width > 0 ? width * 9 / 16 : 0);

    /// <summary>German texts (the owner's) for [body], English again afterwards (as the runner set them).</summary>
    public static void German(Action body)
    {
        var res = Path.Combine(Check.Repo, "src/Navi/res/i18n");
        var was = Strings.Translate;
        I18n.Load(res, "de", null);
        Strings.Translate = (k, a) => Strings.Format(I18n.Get(k), a);
        try { body(); }
        finally
        {
            Strings.Translate = was;
            I18n.Load(res, "en", null);
        }
    }
}

/// <summary>A session on fakes; [Reports] collects what it sends.</summary>
sealed class Rig
{
    public readonly PlaybackSource Src;
    public readonly FakeEngine Engine = new FakeEngine();
    public readonly FakeTimers Timers = new FakeTimers();
    public readonly List<PlaybackReport> Reports = new List<PlaybackReport>();
    public readonly RecordingListener Listener = new RecordingListener();
    public int Probes;
    public readonly PlaybackSession Session;

    public Rig(PlaybackSource src = null, long startAt = 0, int probeStatus = 200, PlaybackFallback fallback = PlaybackFallback.None)
    {
        Src = src ?? PlayerTest.Source();
        Engine.Dur = Src.DurationMs;
        Session = new PlaybackSession(Src, Engine, startAt, Timers, Reports.Add, Listener, fallback, (u, h) => { Probes++; return probeStatus; },
            PlayerTest.Direct);
    }

    public List<string> Events() =>
        Reports.Select(r => r.Event.ToString().ToUpperInvariant() + " " + r.PositionMs + (r.Paused ? " paused" : "") + (r.Failed ? " failed" : "")).ToList();

    /// <summary>Opened, prepared and started at [at].</summary>
    public Rig Playing(long at = 0)
    {
        Session.Open();
        Engine.Say(e => e.OnPrepared());
        Session.Begin(at);
        if (at > 0) Engine.Say(e => e.OnSeekComplete());
        return this;
    }
}
