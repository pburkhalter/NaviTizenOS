using System;
using System.Threading;

namespace Navi.Core.Player
{
    /// <summary>
    /// One request for a stream (<see cref="IMediaLibrary.Playback"/>), resolved on a worker of its own
    /// (<see cref="Bg.Flows"/>: never queued behind picture loads on <see cref="Bg.Io"/>), or with
    /// <see cref="Start"/><c>(ordered: true)</c> behind the pending reports (a new stream of the same item: the library
    /// gets the old stream's STOP first). Android's player/Resolution.kt. Main thread only, apart from the worker's result.
    /// </summary>
    public sealed class Resolution
    {
        public IMediaLibrary Lib { get; }
        public string ItemId { get; }
        public long StartMs { get; }
        public int? AudioIndex { get; }
        public int? SubtitleIndex { get; }
        /// <summary>After a stream of the item that did not play (<see cref="PlaybackSession.FallbackAfter"/>); kept by its track changes.</summary>
        public PlaybackFallback Fallback { get; }
        /// <summary>The player menu's "Qualität" (<see cref="Player.Quality"/>): the bit rate limit asked of the server; Auto = the TV's own.</summary>
        public int Quality { get; }

        public bool Done { get; private set; }
        public PlaybackSource Source { get; private set; }
        public Exception Error { get; private set; }
        Action<Resolution> listener;

        public Resolution(IMediaLibrary lib, string itemId, long startMs, int? audioIndex = null, int? subtitleIndex = null,
            PlaybackFallback fallback = PlaybackFallback.None, int quality = Player.Quality.Auto)
        {
            Lib = lib; ItemId = itemId; StartMs = startMs; AudioIndex = audioIndex; SubtitleIndex = subtitleIndex; Fallback = fallback; Quality = quality;
        }

        /// <summary>The tracks were asked for (a track change, the menu's defaults applied): no default choice follows.</summary>
        public bool Explicit => AudioIndex != null || SubtitleIndex != null;

        /// <summary>Asks the library on a worker (or behind the reports with [ordered]); the answer comes on the main thread (<see cref="Observe"/>).</summary>
        public Resolution Start(bool ordered = false)
        {
            void Work()
            {
                PlaybackSource s = null;
                Exception e = null;
                try
                {
                    var tv = DeviceCaps.Current;
                    var device = Quality == Player.Quality.Auto ? tv : tv.WithMaxBitrate(Player.Quality.MaxBitrate(Quality, tv.MaxBitrate));
                    s = Lib.Playback(ItemId, device, StartMs, AudioIndex, SubtitleIndex, Fallback).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    PluginRegistry.Log("player: playback(" + ItemId + ") failed: " + ex.GetType().Name + " " + ex.Message);
                    e = ex;
                }
                Bg.Post(() =>
                {
                    Source = s;
                    Error = e;
                    Done = true;
                    listener?.Invoke(this);
                    listener = null;
                });
            }
            if (ordered) Reports.Execute(Work);
            else Bg.Flows.StartNew(Work);
            return this;
        }

        /// <summary>[l] runs on the main thread once the result is there (at once when it already is).</summary>
        public void Observe(Action<Resolution> l)
        {
            if (Done) l(this);
            else listener = l;
        }

        public void Cancel() => listener = null;
    }

    /// <summary>
    /// Runs reports one after the other on a thread of their own, so START, PROGRESS, PAUSE and STOP reach the server in
    /// order, even across players (the STOP of one episode before the START of the next), and never wait behind picture
    /// loads on <see cref="Bg.Io"/> (a STOP ends the server's transcode and stores the resume point). The ordered
    /// resolutions of a track change queue here too. The thread ends after a minute without work; one failed report never
    /// ends it.
    /// </summary>
    public static class Reports
    {
        static readonly SerialWorker worker = new SerialWorker("navi-reports", 60_000, ThreadPriority.BelowNormal);

        public static void Execute(Action r) => worker.Submit(r);

        /// <summary>[report] to [lib], in order (the session's report function: <c>r => Reports.Send(lib, r)</c>).</summary>
        public static void Send(IMediaLibrary lib, PlaybackReport report) => Execute(() => lib.Report(report).GetAwaiter().GetResult());
    }
}
