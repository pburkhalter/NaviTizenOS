using System;
using System.Collections.Generic;
using System.Linq;
using static Navi.Core.Strings;

namespace Navi.Core.Player
{
    /// <summary>What <see cref="Marks"/> shows: the overlay's skip pill, the bar's stretches and the next-episode card (P23's player screen).</summary>
    public interface IMarksView
    {
        /// <summary>„⏭ Intro überspringen“ … with [text]; null hides it (and its countdown).</summary>
        void Skip(string text);

        /// <summary>„Automatisch“'s countdown in the pill: [count] seconds left (0: none), [passed] 0..1 of it under a veil.</summary>
        void SkipCount(int count, float passed);

        /// <summary>The bar's skippable stretches as start/end pairs (ms); [label] above the one at [index] (−1: none).</summary>
        void BarMarks(long[] pairs, int index, string label);

        /// <summary>The next episode's card for [next] (its title, line and picture are the view's) with [heading] ("Nächste Folge in 10 s"); null hides it.</summary>
        void Next(MediaItem next, string heading);

        /// <summary>The shown card's countdown.</summary>
        void NextHeading(string heading);
    }

    /// <summary>
    /// „⏭ Intro überspringen“ and the next episode, shown for the playback position (Android's player/Marks.kt): one timer
    /// for the next mark (no polling, none while the position stands still). Skippable (owner 2026-11-29, G1): intro,
    /// recap, outro (the end credits; only without a next episode, whose card takes their place) and preview, each as
    /// [mode] says — "ask" shows the pill (OK skips), "auto" counts 5 s down in it and skips by itself ([onAutoSkip]),
    /// "never" shows nothing; Back hides the pill for that segment. The next episode is offered at the credits (else 15 s
    /// before the end) with a countdown; at 0 [onNext] plays it, unless [askFirst] wants „Schaust du noch?“ there (G2).
    /// Main thread.
    /// </summary>
    public sealed class Marks
    {
        const long SkipTailMs = 1_500;
        const long NextBeforeEndMs = 15_000;
        const int NextCountdownS = 10;
        /// <summary>„Automatisch“ skips after this many seconds.</summary>
        public const int AutoS = 5;

        readonly IMarksView ui;
        readonly ITimers timers;
        /// <summary>The stream that plays now, or null between streams.</summary>
        readonly Func<PlaybackSession> session;
        readonly Action onNext;
        /// <summary>A type's mode: <see cref="Config.SkipModes"/> ("ask", "auto", "never").</summary>
        readonly Func<string, string> mode;
        /// <summary>At the next episode's offer: true when „Schaust du noch?“ shows instead (it asked).</summary>
        readonly Func<bool> askFirst;
        /// <summary>Skip the segment that counted down (seek to its end).</summary>
        readonly Action onAutoSkip;
        readonly Action markRun, countdownRun, skipRun;

        MediaSegment skipSeg;
        /// <summary>Segments Back hid (this item's; by start).</summary>
        readonly HashSet<long> dismissed = new HashSet<long>();
        int countdown, skipCount;
        /// <summary>The bar shows this stream's stretches (drawn once it began, not only from its first part on).</summary>
        bool barDrawn;

        /// <summary>The next episode's card shows.</summary>
        public bool NextShown { get; private set; }

        /// <summary>Back dismissed the next episode: it is not offered again (unless the position goes back before the offer).</summary>
        public bool NextDismissed { get; private set; }

        /// <summary>„Schaust du noch?“ took the next episode's place: no card, no countdown, until <see cref="ResumeNext"/>.</summary>
        public bool Held { get; private set; }

        /// <summary>The playback speed (the menu's Geschwindigkeit): the wait for the next mark is media time divided by it.</summary>
        public float Speed { get; set; } = 1f;

        public Marks(IMarksView ui, ITimers timers, Func<PlaybackSession> session, Action onNext, Func<string, string> mode = null,
            Func<bool> askFirst = null, Action onAutoSkip = null)
        {
            this.ui = ui; this.timers = timers; this.session = session; this.onNext = onNext;
            this.mode = mode ?? (_ => "ask");
            this.askFirst = askFirst ?? (() => false);
            this.onAutoSkip = onAutoSkip ?? (() => { });
            markRun = Update;
            countdownRun = CountdownTick;
            skipRun = SkipTick;
        }

        /// <summary>The skip pill shows: OK skips.</summary>
        public bool SkipShown => skipSeg != null;

        /// <summary>Shows or hides both for the current position; waits for the next mark.</summary>
        public void Update()
        {
            timers.Cancel(markRun);
            var s = session();
            if (s == null || !s.Prepared || !s.Begun) return;
            var src = s.Source;
            var pos = s.Position();
            if (!barDrawn) { barDrawn = true; MarksOnBar(s); }
            // The next episode's card has the corner: no pill beside it.
            var seg = NextShown ? null : SegmentAt(Shown(src), pos);
            if (!ReferenceEquals(seg, skipSeg)) ShowSkip(seg, s);
            var offer = NextOfferAt(src, s.DurationMs);
            if (offer > 0)
            {
                if (!NextShown && !NextDismissed && !Held && pos >= offer) { if (askFirst()) Held = true; else ShowNext(s); }
                else if (pos < offer - 2000) { if (NextShown) HideNext(); NextDismissed = false; Held = false; }
            }
            // As for the subtitles: no timer while the position stands still.
            if (!s.Moving) return;
            var due = NextDue(Shown(src), NextShown || Held ? -1 : offer, pos);
            if (due != long.MaxValue) timers.PostDelayed(markRun, Math.Max(100L, (long)((due - pos) / Speed) + 50));
        }

        IReadOnlyList<MediaSegment> Shown(PlaybackSource src) => Skippable(src, mode, dismissed);

        void ShowSkip(MediaSegment seg, PlaybackSession s)
        {
            skipSeg = seg;
            timers.Cancel(skipRun);
            ui.SkipCount(0, 0f);
            MarksOnBar(s);
            if (seg == null) { ui.Skip(null); return; }
            var type = TypeOf(seg) ?? "";
            ui.Skip(Label(type));
            if (mode(type) == "auto")
            {
                skipCount = AutoS;
                ui.SkipCount(skipCount, 0f);
                if (!s.Paused) timers.PostDelayed(skipRun, 1000);
            }
        }

        /// <summary>The bar's stretches; the one with the pill named above it.</summary>
        void MarksOnBar(PlaybackSession s)
        {
            var segs = s.Source.Segments.Where(g => TypeOf(g) != null).ToList();
            var pairs = new long[segs.Count * 2];
            for (int i = 0; i < segs.Count; i++) { pairs[2 * i] = segs[i].StartMs; pairs[2 * i + 1] = segs[i].EndMs; }
            int k = skipSeg == null ? -1 : segs.IndexOf(skipSeg);
            ui.BarMarks(pairs, k, k >= 0 ? Name(TypeOf(segs[k]) ?? "") : "");
        }

        /// <summary>The position stands still (buffering, paused) or the stream goes: no timer until <see cref="Update"/>.</summary>
        public void Cancel() => timers.Cancel(markRun);

        /// <summary>Paused: no timer, the countdowns stop.</summary>
        public void Pause()
        {
            timers.Cancel(markRun);
            timers.Cancel(countdownRun);
            timers.Cancel(skipRun);
        }

        /// <summary>Playing again: the countdowns go on.</summary>
        public void Resume()
        {
            if (NextShown) timers.PostDelayed(countdownRun, 1000);
            if (SkipShown && skipCount > 0) timers.PostDelayed(skipRun, 1000);
        }

        /// <summary>Another item or stream: nothing shows, the next episode may be offered again.</summary>
        public void Reset()
        {
            ui.Skip(null);
            ui.SkipCount(0, 0f);
            timers.Cancel(skipRun);
            skipSeg = null;
            skipCount = 0;
            dismissed.Clear();
            HideNext();
            NextDismissed = false;
            Held = false;
            barDrawn = false;
            ui.BarMarks(new long[0], -1, "");
            timers.Cancel(markRun);
        }

        /// <summary>Hides the pill and gives where the segment ends (to seek to), or null.</summary>
        public long? Skip()
        {
            var seg = skipSeg;
            if (seg == null) return null;
            skipSeg = null;
            skipCount = 0;
            timers.Cancel(skipRun);
            ui.Skip(null);
            var s = session();
            if (s != null) MarksOnBar(s);
            return seg.EndMs;
        }

        /// <summary>Back on the pill: it stays away for this segment, the picture goes on.</summary>
        public void DismissSkip()
        {
            var seg = skipSeg;
            if (seg == null) return;
            dismissed.Add(seg.StartMs);
            skipSeg = null;
            skipCount = 0;
            timers.Cancel(skipRun);
            ui.Skip(null);
            var s = session();
            if (s != null) MarksOnBar(s);
            Update();
        }

        /// <summary>„Weiter“ on „Schaust du noch?“: the next episode's card as usual.</summary>
        public void ResumeNext()
        {
            Held = false;
            Update();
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

        void SkipTick()
        {
            if (!SkipShown || session()?.Paused != false) return;
            skipCount--;
            if (skipCount <= 0) { onAutoSkip(); return; }
            ui.SkipCount(skipCount, (float)(AutoS - skipCount) / AutoS);
            timers.PostDelayed(skipRun, 1000);
        }

        /// <summary>A segment's skippable type (intro, recap, outro, preview; "credits" counts as the outro), null for the others.</summary>
        public static string TypeOf(MediaSegment s)
        {
            var k = (s.Kind ?? "").ToLowerInvariant();
            switch (k)
            {
                case "intro": case "recap": case "outro": case "preview": return k;
                case "credits": return "outro";
                default: return null;
            }
        }

        /// <summary>The segments a pill may show for: skippable, not „never“, not hidden by Back ([dismissed] starts), the credits only without a next episode.</summary>
        public static List<MediaSegment> Skippable(PlaybackSource src, Func<string, string> mode, ICollection<long> dismissed) =>
            src.Segments.Where(g =>
            {
                var type = TypeOf(g);
                return type != null && mode(type) != "never" && !dismissed.Contains(g.StartMs) && (type != "outro" || src.Next == null);
            }).ToList();

        /// <summary>„Abspann überspringen“.</summary>
        public static string Label(string type)
        {
            switch (type)
            {
                case "recap": return T("player.skip_recap");
                case "outro": return T("player.skip_outro");
                case "preview": return T("player.skip_preview");
                default: return T("player.skip_intro");
            }
        }

        /// <summary>„Abspann“ (the bar's name for the stretch).</summary>
        public static string Name(string type)
        {
            switch (type)
            {
                case "recap": return T("player.segment.recap");
                case "outro": return T("player.segment.outro");
                case "preview": return T("player.segment.preview");
                default: return T("player.segment.intro");
            }
        }

        /// <summary>The segment playing at [pos] (until 1.5 s before its end: a skip that late is pointless), or null.</summary>
        public static MediaSegment SegmentAt(IReadOnlyList<MediaSegment> segments, long pos) =>
            segments.FirstOrDefault(s => TypeOf(s) != null && pos >= s.StartMs && pos < s.EndMs - SkipTailMs);

        /// <summary>When the next episode is offered: at the credits, else 15 s before the end; −1 = no next episode.</summary>
        public static long NextOfferAt(PlaybackSource s, long durationMs)
        {
            if (s.Next == null || durationMs <= 0) return -1;
            var credits = s.Segments.FirstOrDefault(g => TypeOf(g) == "outro");
            return credits?.StartMs ?? Math.Max(durationMs / 2, durationMs - NextBeforeEndMs);
        }

        /// <summary>The next position after [pos] where what shows changes ([offer] ≤ 0: none for the next episode).</summary>
        public static long NextDue(IReadOnlyList<MediaSegment> segments, long offer, long pos)
        {
            long due = long.MaxValue;
            foreach (var sg in segments)
                if (TypeOf(sg) != null)
                {
                    if (sg.StartMs > pos) due = Math.Min(due, sg.StartMs);
                    if (sg.EndMs - SkipTailMs > pos) due = Math.Min(due, sg.EndMs - SkipTailMs);
                }
            if (offer > pos) due = Math.Min(due, offer);
            return due;
        }
    }
}
