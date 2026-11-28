using System;
using System.Collections.Generic;
using static Navi.Core.Strings;

namespace Navi.Core.Player
{
    /// <summary>
    /// The subtitles over the video (Android's player/SubtitleController.kt). An external text subtitle is fetched only
    /// when picked (a server may need many seconds to extract it from the file: <see cref="Subtitles.Fetch"/> waits long),
    /// parsed once and kept per server index for the item (a track change keeps them), then timed from the playback
    /// position: one timer per cue edge, none while the position stands still. Meanwhile the subtitle line says so;
    /// playback never waits. The file's in-band text tracks are timed by the platform (<see cref="OnTimedText"/>). Main
    /// thread, apart from the fetch.
    /// </summary>
    public sealed class SubtitleController
    {
        const long StatusMs = 4000;

        readonly ITimers timers;
        /// <summary>The stream that plays now, or null between streams.</summary>
        readonly Func<PlaybackSession> session;
        /// <summary>Shows [text]; [status] = a note about the subtitles themselves ("Untertitel werden geladen …"), dimmer.</summary>
        readonly Action<string, bool> view;
        /// <summary>No subtitle is on (nothing shows until the view is called again).</summary>
        readonly Action off;
        readonly Func<string, IReadOnlyDictionary<string, string>, Cues> fetch;
        readonly Action<Action> worker;

        /// <summary>The external subtitle shown, or null.</summary>
        Cues cues;
        /// <summary>Fetched ones by server index (this item).</summary>
        readonly Dictionary<int, Cues> cache = new Dictionary<int, Cues>();
        /// <summary>Being fetched (server index).</summary>
        readonly HashSet<int> loading = new HashSet<int>();
        /// <summary>The platform's selected in-band text track, −1 = none.</summary>
        int shownText = -1;
        bool closed;

        /// <summary>
        /// The player menu's "Verzögerung" (ms; positive = later than the file says) and the playback speed: an external
        /// subtitle's cues are looked up at the position minus the delay, and the wait for the next edge is media time
        /// divided by the speed. In-band tracks are timed by the platform (no delay).
        /// </summary>
        public long DelayMs { get; set; }
        public float Speed { get; set; } = 1f;

        readonly Action cueRun, clearStatusRun;

        public SubtitleController(ITimers timers, Func<PlaybackSession> session, Action<string, bool> view, Action off,
            Func<string, IReadOnlyDictionary<string, string>, Cues> fetch = null, Action<Action> worker = null)
        {
            this.timers = timers; this.session = session; this.view = view; this.off = off;
            this.fetch = fetch ?? Subtitles.Fetch;
            this.worker = worker ?? (a => Bg.Flows.StartNew(a));
            cueRun = Tick;
            clearStatusRun = () => { if (cues == null && shownText < 0) off(); };
        }

        /// <summary>A new stream opens: nothing is shown; [keepCache] for a track change of the same item.</summary>
        public void Reset(bool keepCache)
        {
            shownText = -1;
            cues = null;
            if (!keepCache)
            {
                cache.Clear();
                loading.Clear();
            }
        }

        /// <summary>Clears the line and its timer (another item, an error).</summary>
        public void Blank()
        {
            off();
            timers.Cancel(cueRun);
        }

        /// <summary>The position stands still (paused, buffering): no timer until <see cref="Tick"/> is called again.</summary>
        public void Stop() => timers.Cancel(cueRun);

        /// <summary>Playback ends: nothing fetched later shows.</summary>
        public void Close()
        {
            closed = true;
            timers.Cancel(cueRun);
            timers.Cancel(clearStatusRun);
        }

        public bool IsLoading(int index) => loading.Contains(index);

        /// <summary>Turns off what shows (an in-band track or an external subtitle).</summary>
        public void Hide()
        {
            if (shownText >= 0) session()?.Deselect(TrackKind.Text);
            shownText = -1;
            cues = null;
            timers.Cancel(cueRun);
            timers.Cancel(clearStatusRun);
            off();
        }

        /// <summary>Shows the platform's in-band text track [index] (the source lists no tracks of its own).</summary>
        public void ShowInBand(int index)
        {
            if (session()?.Select(TrackKind.Text, index) == true) shownText = index;
        }

        /// <summary>Shows the external subtitle [key] of the stream: from the cache, or fetched now.</summary>
        public void ShowExternal(int key)
        {
            if (cache.TryGetValue(key, out var have)) { cues = have; Tick(); return; }
            var s = session();
            if (s == null || !s.Source.Subtitles.TryGetValue(key, out var url)) return;
            timers.Cancel(clearStatusRun);
            view(T("player.subtitles.loading"), true);
            if (!loading.Add(key)) return;
            var item = s.Source.ItemId;
            var headers = s.Source.Headers;
            worker(() =>
            {
                var c = fetch(url, headers);
                timers.Post(() =>
                {
                    loading.Remove(key);
                    var now = session();
                    if (closed || now == null || now.Source.ItemId != item) return;
                    if (c != null) cache[key] = c;
                    if (now.Subtitle != key || cues != null) return;
                    if (c != null)
                    {
                        cues = c;
                        Tick();
                    }
                    else
                    {
                        now.Subtitle = -1;
                        view(T("player.subtitles.failed"), true);
                        timers.PostDelayed(clearStatusRun, StatusMs);
                    }
                });
            });
        }

        /// <summary>Shows the cue at the current position and waits for the next change (one callback per cue edge).</summary>
        public void Tick()
        {
            timers.Cancel(cueRun);
            var c = cues;
            var s = session();
            if (c == null || s == null || !s.Prepared) return;
            var pos = s.Position() - DelayMs;
            view(c.TextAt(pos), false);
            // The position stands still: resume, the end of buffering and the seek's completion call again.
            if (!s.Moving) return;
            var next = c.NextChange(pos);
            if (next != long.MaxValue) timers.PostDelayed(cueRun, Math.Max(20L, (long)((next - pos) / Speed) + 10));
        }

        /// <summary>A cue of the file's in-band text track (external subtitles are timed by <see cref="Tick"/>).</summary>
        public void OnTimedText(string text)
        {
            if (cues == null) view(text == null ? "" : Subtitles.Plain(text), false);
        }
    }
}
