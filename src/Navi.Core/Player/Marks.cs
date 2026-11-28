using System;
using System.Collections.Generic;
using System.Linq;
using static Navi.Core.Strings;

namespace Navi.Core.Player
{
    /// <summary>What <see cref="Marks"/> shows: the overlay's skip button and next-episode card (P23's player screen).</summary>
    public interface IMarksView
    {
        /// <summary>"Intro überspringen" / "Rückblick überspringen" with [text]; null hides it.</summary>
        void Skip(string text);

        /// <summary>The next episode's card for [next] (its title, line and picture are the view's) with [heading] ("Nächste Folge in 10 s"); null hides it.</summary>
        void Next(MediaItem next, string heading);

        /// <summary>The shown card's countdown.</summary>
        void NextHeading(string heading);
    }

    /// <summary>
    /// "Intro überspringen" and the next episode, shown for the playback position (Android's player/Marks.kt): one timer
    /// for the next mark (no polling, none while the position stands still). The next episode is offered at the credits
    /// (else 15 s before the end) with a countdown; at 0 [onNext] plays it. Main thread.
    /// </summary>
    public sealed class Marks
    {
        const long SkipTailMs = 1_500;
        const long NextBeforeEndMs = 15_000;
        const int NextCountdownS = 10;

        readonly IMarksView ui;
        readonly ITimers timers;
        /// <summary>The stream that plays now, or null between streams.</summary>
        readonly Func<PlaybackSession> session;
        readonly Action onNext;
        readonly Action markRun, countdownRun;

        MediaSegment skipSeg;
        int countdown;

        /// <summary>The next episode's card shows.</summary>
        public bool NextShown { get; private set; }

        /// <summary>Back dismissed the next episode: it is not offered again (unless the position goes back before the offer).</summary>
        public bool NextDismissed { get; private set; }

        /// <summary>The playback speed (the menu's Geschwindigkeit): the wait for the next mark is media time divided by it.</summary>
        public float Speed { get; set; } = 1f;

        public Marks(IMarksView ui, ITimers timers, Func<PlaybackSession> session, Action onNext)
        {
            this.ui = ui; this.timers = timers; this.session = session; this.onNext = onNext;
            markRun = Update;
            countdownRun = CountdownTick;
        }

        /// <summary>"Intro überspringen" shows: OK skips.</summary>
        public bool SkipShown => skipSeg != null;

        /// <summary>Shows or hides both for the current position; waits for the next mark.</summary>
        public void Update()
        {
            timers.Cancel(markRun);
            var s = session();
            if (s == null || !s.Prepared || !s.Begun) return;
            var src = s.Source;
            var pos = s.Position();
            var seg = SegmentAt(src.Segments, pos);
            if (!ReferenceEquals(seg, skipSeg))
            {
                skipSeg = seg;
                ui.Skip(seg == null ? null : string.Equals(seg.Kind, "recap", StringComparison.OrdinalIgnoreCase) ? T("player.skip_recap") : T("player.skip_intro"));
            }
            var offer = NextOfferAt(src, s.DurationMs);
            if (offer > 0)
            {
                if (!NextShown && !NextDismissed && pos >= offer) ShowNext(s);
                else if (pos < offer - 2000) { if (NextShown) HideNext(); NextDismissed = false; }
            }
            // As for the subtitles: no timer while the position stands still.
            if (!s.Moving) return;
            var due = NextDue(src.Segments, NextShown ? -1 : offer, pos);
            if (due != long.MaxValue) timers.PostDelayed(markRun, Math.Max(100L, (long)((due - pos) / Speed) + 50));
        }

        /// <summary>The position stands still (buffering, paused) or the stream goes: no timer until <see cref="Update"/>.</summary>
        public void Cancel() => timers.Cancel(markRun);

        /// <summary>Paused: no timer, the countdown stops.</summary>
        public void Pause()
        {
            timers.Cancel(markRun);
            timers.Cancel(countdownRun);
        }

        /// <summary>Playing again: the countdown goes on.</summary>
        public void Resume()
        {
            if (NextShown) timers.PostDelayed(countdownRun, 1000);
        }

        /// <summary>Another item or stream: nothing shows, the next episode may be offered again.</summary>
        public void Reset()
        {
            ui.Skip(null);
            skipSeg = null;
            HideNext();
            NextDismissed = false;
            timers.Cancel(markRun);
        }

        /// <summary>Hides "Intro überspringen" and gives where the segment ends (to seek to), or null.</summary>
        public long? Skip()
        {
            var seg = skipSeg;
            if (seg == null) return null;
            skipSeg = null;
            ui.Skip(null);
            return seg.EndMs;
        }

        /// <summary>Back on the next episode: it stays away.</summary>
        public void DismissNext()
        {
            NextDismissed = true;
            HideNext();
        }

        void ShowNext(PlaybackSession s)
        {
            var n = s.Source.Next;
            if (n == null) return;
            NextShown = true;
            countdown = NextCountdownS;
            ui.Next(n, T("player.next.countdown", countdown));
            timers.Cancel(countdownRun);
            if (!s.Paused) timers.PostDelayed(countdownRun, 1000);
        }

        void HideNext()
        {
            NextShown = false;
            timers.Cancel(countdownRun);
            ui.Next(null, null);
        }

        void CountdownTick()
        {
            if (!NextShown || session()?.Paused != false) return;
            countdown--;
            if (countdown <= 0) { onNext(); return; }
            ui.NextHeading(T("player.next.countdown", countdown));
            timers.PostDelayed(countdownRun, 1000);
        }

        static bool Skippable(MediaSegment s) =>
            string.Equals(s.Kind, "intro", StringComparison.OrdinalIgnoreCase) || string.Equals(s.Kind, "recap", StringComparison.OrdinalIgnoreCase);

        /// <summary>The intro or recap playing at [pos] (until 1.5 s before its end: a skip that late is pointless), or null.</summary>
        public static MediaSegment SegmentAt(IReadOnlyList<MediaSegment> segments, long pos) =>
            segments.FirstOrDefault(s => Skippable(s) && pos >= s.StartMs && pos < s.EndMs - SkipTailMs);

        /// <summary>When the next episode is offered: at the credits, else 15 s before the end; −1 = no next episode.</summary>
        public static long NextOfferAt(PlaybackSource s, long durationMs)
        {
            if (s.Next == null || durationMs <= 0) return -1;
            var credits = s.Segments.FirstOrDefault(g =>
                string.Equals(g.Kind, "outro", StringComparison.OrdinalIgnoreCase) || string.Equals(g.Kind, "credits", StringComparison.OrdinalIgnoreCase));
            return credits?.StartMs ?? Math.Max(durationMs / 2, durationMs - NextBeforeEndMs);
        }

        /// <summary>The next position after [pos] where what shows changes ([offer] ≤ 0: none for the next episode).</summary>
        public static long NextDue(IReadOnlyList<MediaSegment> segments, long offer, long pos)
        {
            long due = long.MaxValue;
            foreach (var sg in segments)
                if (Skippable(sg))
                {
                    if (sg.StartMs > pos) due = Math.Min(due, sg.StartMs);
                    if (sg.EndMs - SkipTailMs > pos) due = Math.Min(due, sg.EndMs - SkipTailMs);
                }
            if (offer > pos) due = Math.Min(due, offer);
            return due;
        }
    }
}
