using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Navi.Core.Player
{
    // The platform player behind a PlaybackSession (Android's player/Engine.kt): the calls and events in platform terms,
    // so the session's transitions are checked with a fake (tests/CoreCheck/PlayerFakes.cs) and Tizen's engine (P23,
    // Tizen.Multimedia.Player) implements them; the serial release thread and the main-thread timers.

    /// <summary>A kind of track as the platform lists them: per kind, in the file's order (index 0 … count − 1).</summary>
    public enum TrackKind { Audio, Video, Text }

    /// <summary>
    /// What the platform reports when it cannot play (the session words it and decides the fallback step;
    /// docs/research/player-tizen.md §4 has Tizen's mapping).
    /// </summary>
    public enum EngineError
    {
        /// <summary>The connection broke or timed out (Android: MEDIA_ERROR_IO, TIMED_OUT; Tizen: ConnectionFailed).</summary>
        Network,
        /// <summary>
        /// It cannot read or decode the stream (Android: MALFORMED, UNSUPPORTED; Tizen: NotSupportedFile,
        /// VideoCodecNotSupported, AudioCodecNotSupported).
        /// </summary>
        Format,
        /// <summary>The address does not open (Tizen: InvalidUri).</summary>
        Open,
        /// <summary>The platform refuses it (Tizen: DrmNotPermitted).</summary>
        Denied,
        /// <summary>There is nothing at the address (Tizen: NoSuchFile).</summary>
        Missing,
        /// <summary>The platform's player service went away (Android: MEDIA_ERROR_SERVER_DIED; Tizen: ServiceDisconnected).</summary>
        Died,
        /// <summary>Anything else (before the stream prepared: it did not open; after: it failed on the way).</summary>
        Unknown,
    }

    /// <summary>
    /// The calls a <see cref="PlaybackSession"/> makes on the platform player, one per stream, main thread. Refusals are
    /// exceptions the session turns into its own answers: <see cref="InvalidOperationException"/> = not in this state
    /// (Android's IllegalStateException), <see cref="NotSupportedException"/> = the platform never does it (a stream that
    /// cannot seek, a speed the TV refuses: the menu hides it). Tizen has no header API: the token travels in the URL.
    /// </summary>
    public interface IEngine
    {
        /// <summary>What the player reports, on the main thread (the engine posts its own threads' events there); nothing after <see cref="Release"/>.</summary>
        IEngineEvents Events { set; }

        /// <summary>Sets the stream (throws when the platform refuses it).</summary>
        void Open(string url);

        /// <summary>Starts preparing; <see cref="IEngineEvents.OnPrepared"/> or <see cref="IEngineEvents.OnError"/> follows.</summary>
        void Prepare();

        void Start();

        void Pause();

        /// <summary>To [ms]; <see cref="IEngineEvents.OnSeekComplete"/> follows. NotSupportedException: the stream cannot seek.</summary>
        void SeekTo(long ms);

        /// <summary>The position (ms); InvalidOperationException in a state without one.</summary>
        long Position { get; }

        long Duration { get; }

        /// <summary>The tracks of [kind] the platform sees (0 when it lists none).</summary>
        int Count(TrackKind kind);

        /// <summary>Track [index] of [kind]'s language as the file names it, or null.</summary>
        string Language(TrackKind kind, int index);

        /// <summary>The selected track of [kind], −1 = none or unknown.</summary>
        int Selected(TrackKind kind);

        /// <summary>Selects track [index] of [kind]; −1 turns a text track off. Throws when the platform refuses it now (the session restreams).</summary>
        void Select(TrackKind kind, int index);

        /// <summary>
        /// Plays at [speed] (pitch kept), only while playing. NotSupportedException: the platform plays no other speed
        /// (Tizen refuses rates for streams); other exceptions: this stream refuses it (passed-through sound).
        /// </summary>
        void SetSpeed(float speed);

        /// <summary>How the picture fills the screen (Tizen: the display mode). Throws when it needs a new prepare (the activity restreams from the position).</summary>
        void SetFit(Fit fit);

        /// <summary>Detaches the events; the decoders are freed off the main thread (<see cref="Releases"/>).</summary>
        void Release();
    }

    /// <summary>What the platform player reports (main thread).</summary>
    public interface IEngineEvents
    {
        void OnPrepared();

        /// <summary>It cannot play: [kind], and [code] the platform's own detail for the error view ("ConnectionFailed", "1/-1004"), or "".</summary>
        void OnError(EngineError kind, string code);

        /// <summary>Buffering started or ended: the position stands still meanwhile.</summary>
        void OnBuffering(bool on);

        /// <summary>The first picture shows (Tizen: the first position move after Start).</summary>
        void OnFirstFrame();

        /// <summary>
        /// It goes on with the sound but cannot decode the picture (Android's MEDIA_INFO_VIDEO_NOT_PLAYING, 805; Tizen: a
        /// VideoCodecNotSupported while the sound plays); [code] the platform's detail.
        /// </summary>
        void OnVideoNotPlaying(string code);

        void OnSeekComplete();

        /// <summary>Played to the end.</summary>
        void OnCompleted();

        /// <summary>The platform stopped it for something else (Tizen's PlaybackInterrupted: another player took the decoder).</summary>
        void OnInterrupted();

        void OnVideoSize(int width, int height);

        /// <summary>An in-band text track's cue (null or "" = none).</summary>
        void OnTimedText(string text);
    }

    /// <summary>
    /// Frees players one after the other on a thread of their own (it ends after half a minute without work). A TV, like
    /// the box, plays one video at a time: a new stream prepares only once the releases queued before it are done (the
    /// engine's Prepare waits, bounded and off the main thread, with <see cref="Await"/>), or it could fail for lack of a
    /// decoder.
    /// </summary>
    public static class Releases
    {
        static readonly SerialWorker worker = new SerialWorker("navi-release", 30_000, ThreadPriority.Normal);
        /// <summary>The last release queued; the thread is serial, so it finishes after all earlier ones.</summary>
        static volatile Task last;

        /// <summary>Queues [free] (the platform player's release; an exception is logged).</summary>
        public static void Release(Action free) => last = worker.Submit(free);

        /// <summary>A release is queued or running.</summary>
        public static bool Busy => last?.IsCompleted == false;

        /// <summary>Blocking (never on the main thread): waits up to [ms] for every release queued so far; false on timeout.</summary>
        public static bool Await(long ms)
        {
            var t = last;
            if (t == null) return true;
            try { return t.Wait(TimeSpan.FromMilliseconds(ms)); }
            catch (Exception) { return true; }
        }
    }

    /// <summary>Main-thread timers: <see cref="PostTimers"/> in the apps, a virtual clock in the checks.</summary>
    public interface ITimers
    {
        /// <summary>Runs [a] on the main thread, later (callable from any thread).</summary>
        void Post(Action a);

        void PostDelayed(Action a, long ms);

        /// <summary>Drops every pending run of [a] (the same delegate).</summary>
        void Cancel(Action a);
    }

    /// <summary>
    /// <see cref="ITimers"/> on the process's main thread (<see cref="Bg.Post"/>: Ui.Post in the UI app): a pool timer per
    /// pending run that posts it unless it was cancelled meanwhile (Android's Handler). Thread-safe.
    /// </summary>
    public sealed class PostTimers : ITimers
    {
        sealed class Pending { public Timer Timer; }

        readonly Dictionary<Action, List<Pending>> pending = new Dictionary<Action, List<Pending>>();

        public void Post(Action a) => PostDelayed(a, 0);

        public void PostDelayed(Action a, long ms)
        {
            var p = new Pending();
            lock (pending)
            {
                if (!pending.TryGetValue(a, out var list)) pending[a] = list = new List<Pending>();
                list.Add(p);
                if (ms > 0) p.Timer = new Timer(_ => Bg.Post(() => Run(a, p)), null, ms, Timeout.Infinite);
            }
            if (ms <= 0) Bg.Post(() => Run(a, p));
        }

        public void Cancel(Action a)
        {
            lock (pending)
            {
                if (!pending.TryGetValue(a, out var list)) return;
                foreach (var p in list) p.Timer?.Dispose();
                pending.Remove(a);
            }
        }

        void Run(Action a, Pending p)
        {
            lock (pending)
            {
                if (!pending.TryGetValue(a, out var list) || !list.Remove(p)) return;
                if (list.Count == 0) pending.Remove(a);
                p.Timer?.Dispose();
            }
            a();
        }
    }

    /// <summary>
    /// One background thread that runs its work in order and ends after [idleMs] without work, starting again with the
    /// next (Java's single-thread pool with a core timeout): <see cref="Releases"/> and <see cref="Reports"/>. An exception
    /// in one piece of work is logged and the thread goes on.
    /// </summary>
    sealed class SerialWorker
    {
        readonly string name;
        readonly int idleMs;
        readonly ThreadPriority priority;
        readonly Queue<(Action work, TaskCompletionSource<bool> done)> queue = new Queue<(Action, TaskCompletionSource<bool>)>();
        bool running;

        public SerialWorker(string name, int idleMs, ThreadPriority priority) { this.name = name; this.idleMs = idleMs; this.priority = priority; }

        /// <summary>Queues [work]; the task completes once it ran (failed or not).</summary>
        public Task Submit(Action work)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (queue)
            {
                queue.Enqueue((work, done));
                if (running) { Monitor.Pulse(queue); return done.Task; }
                running = true;
            }
            new Thread(Loop) { IsBackground = true, Name = name, Priority = priority }.Start();
            return done.Task;
        }

        void Loop()
        {
            while (true)
            {
                (Action work, TaskCompletionSource<bool> done) next;
                lock (queue)
                {
                    while (queue.Count == 0)
                        if (!Monitor.Wait(queue, idleMs) && queue.Count == 0) { running = false; return; }
                    next = queue.Dequeue();
                }
                try { next.work(); }
                catch (Exception e) { PluginRegistry.Log(name + ": " + e.GetBaseException().Message); }
                next.done.TrySetResult(true);
            }
        }
    }
}
