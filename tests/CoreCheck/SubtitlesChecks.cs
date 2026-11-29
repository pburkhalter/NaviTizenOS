using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Player;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// Android's SubtitlesTest, SubtitleControllerTest and MarksTest (player/Subtitles, SubtitleController, Marks), case by
/// case; then Marks with a fake view (the skip button and the next episode's countdown on the virtual clock).
/// </summary>
static class SubtitlesChecks
{
    const string Srt = "﻿1\r\n00:00:01,000 --> 00:00:03,500\r\n<i>Hallo</i>\r\n\r\n" +
        "2\r\n00:00:05,000 --> 00:00:07,000 X1:0\r\n{\\an8}Oben\r\n  zweite Zeile  \r\n\r\n" +
        "3\r\n01:02:03,04 --> 01:02:04,5\r\nSpät\r\n";

    const string Vtt = "WEBVTT\n\nNOTE a comment\nthat spans lines\n\nintro\n00:01.000 --> 00:02.000 align:start\nEins\n\n" +
        "00:00:00.500 --> 00:00:01.500\nNull\n\n00:03.000 --> 00:04.000\n<b></b>\n";

    const string Overlap = "00:00:01.000 --> 00:00:05.000\nA\n\n00:00:02.000 --> 00:00:03.000\nB\n";

    static void Run()
    {
        Parsing();
        Controller();
        MarksRules();
        MarksView();
        MarksSkipModes();
        StillCard();
    }

    static void Parsing()
    {
        // parsesSubRip
        {
            var c = Subtitles.Parse(Srt);
            Eq(3, c.Size, "srt: three cues");
            Eq("", c.TextAt(999), "srt: before the first");
            Eq("Hallo", c.TextAt(1_000), "srt: the first, markup dropped");
            Eq("Hallo", c.TextAt(3_499), "srt: until its end");
            Eq("", c.TextAt(3_500), "srt: gone at its end");
            Eq("Oben\nzweite Zeile", c.TextAt(6_000), "srt: two lines, trimmed");
            // Hours, and fractions with fewer digits (",04" = 40 ms, ",5" = 500 ms).
            Eq("", c.TextAt(3_723_039), "srt: hours, before");
            Eq("Spät", c.TextAt(3_723_040), "srt: hours and a short fraction");
            Eq("", c.TextAt(3_724_500), "srt: a one-digit fraction");
        }
        // parsesWebVttSkippingHeadersNotesAndEmptyCuesAndSortsByStart
        {
            var c = Subtitles.Parse(Vtt);
            Eq(2, c.Size, "vtt: header, note and empty cue skipped");
            Eq("Null", c.TextAt(600), "vtt: sorted by start");
            Eq("Eins", c.TextAt(1_600), "vtt: minutes:seconds");
            Eq("", c.TextAt(3_500), "vtt: the empty cue shows nothing");
        }
        // overlappingCuesShowTogether
        {
            var c = Subtitles.Parse(Overlap);
            Eq("A", c.TextAt(1_500), "overlap: the first alone");
            Eq("A\nB", c.TextAt(2_500), "overlap: both");
            Eq("A", c.TextAt(3_500), "overlap: the first again");
        }
        // nextChangeIsTheNextCueEdge
        {
            var c = Subtitles.Parse(Srt);
            Eq(1_000L, c.NextChange(0), "next change: the first start");
            Eq(3_500L, c.NextChange(1_000), "next change: its end");
            Eq(5_000L, c.NextChange(3_500), "next change: the next start");
            Eq(7_000L, c.NextChange(6_000), "next change: the end");
            Eq(3_724_500L, c.NextChange(3_723_040), "next change: the last end");
            Eq(long.MaxValue, c.NextChange(3_724_500), "next change: none after the last");
            var o = Subtitles.Parse(Overlap);
            Eq(3_000L, o.NextChange(2_500), "next change: the inner cue's end");
            Eq(5_000L, o.NextChange(3_000), "next change: the outer cue's end");
        }
        // garbageHoldsNoCues
        {
            Eq(0, Subtitles.Parse("").Size, "garbage: empty");
            Eq(0, Subtitles.Parse("not a subtitle\n\nat all").Size, "garbage: text");
        }
        // plainDropsMarkupAndBlankLines
        Eq("a b\nc", Subtitles.Plain("<font color=\"red\">a b</font>\n\n {\\i1}c "), "plain: markup and blank lines dropped");
    }

    /// <summary>Android's SubtitleControllerTest fixture: a playing session with two external subtitles and a fake fetch.</summary>
    sealed class SubsRig
    {
        public readonly Rig Rig;
        public readonly List<(string text, bool status)> Shown = new List<(string, bool)>();
        public readonly List<string> Fetched = new List<string>();
        public Cues Answer = Subtitles.Parse("00:00:01.000 --> 00:00:02.000\nEins\n\n00:00:04.000 --> 00:00:05.000\nZwei\n");
        public readonly SubtitleController Subs;

        public SubsRig()
        {
            var src = PlayerTest.Source(subs: new[] { new MediaTrack(3, "Deutsch"), new MediaTrack(4, "English") },
                subtitles: new Dictionary<int, string> { [3] = "http://server/3.srt", [4] = "http://server/4.vtt" });
            Rig = new Rig(src).Playing();
            Subs = new SubtitleController(Rig.Timers, () => Rig.Session, (t, s) => Shown.Add((t, s)), () => Shown.Add(("", false)),
                (url, h) => { Fetched.Add(url); return Answer; }, PlayerTest.Direct);
        }
    }

    static void Controller()
    {
        // fetchesOncePicksTheCueAndWaitsForTheNextEdge
        {
            var x = new SubsRig();
            x.Rig.Session.Subtitle = 3;
            x.Subs.ShowExternal(3);
            Eq("http://server/3.srt", string.Join(",", x.Fetched), "subs: fetched when picked");
            True(x.Shown.First().status, "subs: 'loading' first");
            x.Rig.Timers.Advance(0); // the fetch's answer is posted to the main thread
            Eq("", x.Shown.Last().text, "subs: nothing at 0");
            x.Rig.Engine.Pos = 1_010;
            x.Rig.Timers.Advance(1_010);
            Eq("Eins", x.Shown.Last().text, "subs: the cue at its edge");
            x.Rig.Engine.Pos = 2_010;
            x.Rig.Timers.Advance(1_000);
            Eq("", x.Shown.Last().text, "subs: cleared at its end");
            // Picked again later: from the cache.
            x.Subs.Hide();
            x.Subs.ShowExternal(3);
            Eq(1, x.Fetched.Count, "subs: from the cache");
        }
        // aFailedFetchTurnsTheSubtitleOffAndSaysSoForAWhile
        {
            var x = new SubsRig { Answer = null };
            x.Rig.Session.Subtitle = 4;
            x.Subs.ShowExternal(4);
            x.Rig.Timers.Advance(0);
            Eq(-1, x.Rig.Session.Subtitle, "subs failed: off");
            Eq(T("player.subtitles.failed"), x.Shown.Last().text, "subs failed: says so");
            True(x.Shown.Last().status, "subs failed: as a status");
            x.Rig.Timers.Advance(4_000);
            Eq("", x.Shown.Last().text, "subs failed: the note goes after 4 s");
        }
        // anAnswerForAnotherItemOrAfterTheEndIsDropped
        {
            var x = new SubsRig();
            x.Rig.Session.Subtitle = 3;
            x.Subs.Close();
            x.Subs.ShowExternal(3);
            x.Rig.Timers.Advance(0);
            True(x.Shown.All(s => s.text != "Eins"), "subs closed: the answer is dropped");
            x.Rig.Engine.Pos = 1_500;
            x.Subs.Tick();
            True(x.Shown.All(s => s.text != "Eins"), "subs closed: nothing shows");
        }
        // noTimerWhileThePositionStandsStill
        {
            var x = new SubsRig();
            x.Rig.Session.Subtitle = 3;
            x.Subs.ShowExternal(3);
            x.Rig.Timers.Advance(0);
            x.Rig.Session.Pause();
            x.Subs.Stop();
            x.Subs.Tick();
            int before = x.Shown.Count;
            x.Rig.Engine.Pos = 1_500;
            x.Rig.Timers.Advance(3_000);
            Eq(before, x.Shown.Count, "subs paused: no cue timer");
            x.Rig.Session.Resume();
            x.Subs.Tick();
            Eq("Eins", x.Shown.Last().text, "subs resumed: the cue");
        }
        // inBandCuesShowOnlyWithoutAnExternalSubtitle
        {
            var x = new SubsRig();
            x.Subs.OnTimedText("<i>Platform</i>");
            Eq("Platform", x.Shown.Last().text, "subs in-band: shown plain");
            x.Rig.Session.Subtitle = 3;
            x.Subs.ShowExternal(3);
            x.Rig.Timers.Advance(0);
            int before = x.Shown.Count;
            x.Subs.OnTimedText("ignored");
            Eq(before, x.Shown.Count, "subs in-band: ignored under an external one");
        }
        // Tizen: the delay and the speed time the cues (the menu's Verzögerung, Geschwindigkeit).
        {
            var x = new SubsRig();
            x.Rig.Session.Subtitle = 3;
            x.Subs.DelayMs = 500;
            x.Subs.ShowExternal(3);
            x.Rig.Timers.Advance(0);
            x.Rig.Engine.Pos = 1_200;
            x.Subs.Tick();
            Eq("", x.Shown.Last().text, "subs delay: half a second later");
            x.Rig.Engine.Pos = 1_500;
            x.Subs.Tick();
            Eq("Eins", x.Shown.Last().text, "subs delay: then the cue");
        }
    }

    static readonly MediaSegment Intro = new MediaSegment("Intro", 5_000, 20_000);
    static readonly MediaSegment Outro = new MediaSegment("Outro", 40_000, 52_000);
    static readonly MediaItem NextEpisode = new FakeItem("e2", "Zwei", MediaKind.Episode, "s1");

    static PlaybackSource Episode(IReadOnlyList<MediaSegment> segs, bool withNext = true, long durationMs = 52_000) =>
        new PlaybackSource("e1", "u", new Dictionary<string, string>(), PlayMethod.DirectPlay, 0, durationMs, "Eins", segments: segs,
            next: withNext ? NextEpisode : null);

    static void MarksRules()
    {
        // skipShowsDuringTheIntroUntilShortlyBeforeItsEnd
        {
            var segs = new[] { Intro, Outro };
            Eq(null, Marks.SegmentAt(segs, 4_999), "marks: before the intro");
            Eq(Intro, Marks.SegmentAt(segs, 5_000), "marks: the intro");
            Eq(Intro, Marks.SegmentAt(segs, 18_499), "marks: until 1.5 s before its end");
            Eq(null, Marks.SegmentAt(segs, 18_500), "marks: too late to skip");
            Eq(Outro, Marks.SegmentAt(segs, 45_000), "marks: the credits too (whether their pill shows: Marks.Skippable)");
        }
        // typesModesAndTheNextEpisodeDecideWhatMayBeSkipped
        {
            Eq("outro", Marks.TypeOf(new MediaSegment("Credits", 0, 1)), "marks: credits are the outro");
            Eq("preview", Marks.TypeOf(new MediaSegment("Preview", 0, 1)), "marks: preview");
            Eq(null, Marks.TypeOf(new MediaSegment("Commercial", 0, 1)), "marks: a commercial is no skippable part");
            var recap = new MediaSegment("Recap", 0, 4_000);
            var preview = new MediaSegment("Preview", 52_000, 60_000);
            var all = new[] { recap, Intro, Outro, preview };
            string Of(IEnumerable<MediaSegment> l) => string.Join(",", l.Select(x => x.Kind));
            // A film (no next episode): every part; with a next episode its card takes the credits' place.
            Eq(Of(all), Of(Marks.Skippable(Episode(all, withNext: false, durationMs: 60_000), _ => "ask", new long[0])), "marks: a film skips every part");
            Eq(Of(new[] { recap, Intro, preview }), Of(Marks.Skippable(Episode(all, durationMs: 60_000), _ => "ask", new long[0])), "marks: an episode's credits are the next episode's");
            // „Nie“ and Back leave them out.
            Eq(Of(new[] { Intro, Outro, preview }), Of(Marks.Skippable(Episode(all, withNext: false, durationMs: 60_000), t => t == "recap" ? "never" : "auto", new long[0])),
                "marks: never leaves a part out");
            Eq(Of(new[] { recap, Outro, preview }), Of(Marks.Skippable(Episode(all, withNext: false, durationMs: 60_000), _ => "ask", new[] { Intro.StartMs })),
                "marks: Back leaves a part out");
        }
        // nextEpisodeIsOfferedAtTheCreditsElseBeforeTheEnd
        {
            Eq(40_000L, Marks.NextOfferAt(Episode(new[] { Intro, Outro }), 52_000), "marks offer: at the credits");
            Eq(37_000L, Marks.NextOfferAt(Episode(new[] { Intro }), 52_000), "marks offer: 15 s before the end");
            Eq(10_000L, Marks.NextOfferAt(Episode(new MediaSegment[0]), 20_000), "marks offer: half the length at least");
            Eq(-1L, Marks.NextOfferAt(Episode(new[] { Outro }, withNext: false), 52_000), "marks offer: no next episode");
            Eq(-1L, Marks.NextOfferAt(Episode(new[] { Outro }), 0), "marks offer: length unknown");
        }
        // nextDueIsTheNearestEdge
        {
            var segs = new[] { Intro, Outro };
            Eq(5_000L, Marks.NextDue(segs, 40_000, 0), "marks due: the intro's start");
            Eq(18_500L, Marks.NextDue(segs, 40_000, 6_000), "marks due: the skip's end");
            Eq(40_000L, Marks.NextDue(segs, 40_000, 19_000), "marks due: the offer");
            // A film's credits are an edge of their own (their pill); an episode's are left out before (Marks.Skippable).
            Eq(40_000L, Marks.NextDue(segs, -1, 19_000), "marks due: the credits' own pill");
            Eq(long.MaxValue, Marks.NextDue(new[] { Intro }, -1, 19_000), "marks due: none");
        }
    }

    sealed class FakeMarksView : IMarksView
    {
        public string SkipText, Heading, BarLabel = "";
        public int Count;
        public float Passed;
        public long[] Bar = new long[0];
        public MediaItem Next;
        public void Skip(string text) => SkipText = text;
        public void SkipCount(int count, float passed) { Count = count; Passed = passed; }
        public void BarMarks(long[] pairs, int index, string label) { Bar = pairs; BarLabel = label; }
        void IMarksView.Next(MediaItem next, string heading) { Next = next; Heading = heading; }
        public void NextHeading(string heading) => Heading = heading;
    }

    /// <summary>
    /// G1 on the virtual clock: a film's credits pill counts 5 s down and skips by itself („Automatisch“); Back hides an
    /// intro's pill for good (this item); the bar names the stretch with the pill.
    /// </summary>
    static void MarksSkipModes()
    {
        var src = new PlaybackSource("m1", "http://server/m1", new Dictionary<string, string>(), PlayMethod.DirectPlay, 0, 52_000, "Film",
            segments: new[] { Intro, Outro });
        var rig = new Rig(src).Playing();
        var view = new FakeMarksView();
        int autos = 0;
        var marks = new Marks(view, rig.Timers, () => rig.Session, () => { }, t => t == "outro" ? "auto" : "ask", null, () => autos++);
        void PlayTo(long pos)
        {
            while (rig.Engine.Pos < pos)
            {
                var step = System.Math.Min(1000, pos - rig.Engine.Pos);
                rig.Engine.Pos += step;
                rig.Timers.Advance(step);
            }
        }
        marks.Update();
        Eq(4, view.Bar.Length, "marks skip: the bar's two stretches");
        PlayTo(5_050);
        Eq(T("player.skip_intro"), view.SkipText, "marks skip: the intro asks");
        Eq(0, view.Count, "marks skip: asking counts nothing");
        Eq(T("player.segment.intro"), view.BarLabel, "marks skip: the bar names the intro");
        marks.DismissSkip();
        True(!marks.SkipShown && view.SkipText == null, "marks skip: Back hides the pill");
        PlayTo(10_000);
        True(!marks.SkipShown, "marks skip: and it stays away for this part");
        PlayTo(40_050);
        Eq(T("player.skip_outro"), view.SkipText, "marks skip: a film's credits: Abspann überspringen");
        Eq(Marks.AutoS, view.Count, "marks skip: automatic counts 5 s");
        PlayTo(42_100);
        Eq(Marks.AutoS - 2, view.Count, "marks skip: counting down");
        True(view.Passed > 0.3f && view.Passed < 0.5f, "marks skip: the veil grows");
        rig.Session.Pause();
        marks.Pause();
        rig.Timers.Advance(5_000);
        Eq(0, autos, "marks skip: paused, it waits");
        rig.Session.Resume();
        marks.Resume();
        PlayTo(46_000);
        Eq(1, autos, "marks skip: then it skips by itself");
    }

    sealed class FakeStillView : IStillView
    {
        public string Message, LeftText;
        public bool Shown;
        public void Show(string message) { Message = message; Shown = true; }
        public void Left(string text) => LeftText = text;
        public void Hide() => Shown = false;
    }

    sealed class FakeStillHost : StillWatching.IHost
    {
        public int Shows, Pauses, Stops;
        public bool? Continued;
        public bool Playing = true;
        public void StillShows() => Shows++;
        public void StillPause() => Pauses++;
        public void StillContinue(bool ended) => Continued = ended;
        public void StillStop() => Stops++;
        public bool StillPlaying => Playing;
    }

    /// <summary>G2 on the virtual clock: the third quiet episode asks, a key starts the count anew, the minute pauses, two hours ask.</summary>
    static void StillCard()
    {
        var rig = new Rig(new PlaybackSource("e1", "u", new Dictionary<string, string>(), PlayMethod.DirectPlay, 0, 52_000, "Eins"));
        var view = new FakeStillView();
        var host = new FakeStillHost();
        var still = new StillWatching(view, rig.Timers, () => 3, host);
        still.Start();
        still.NewItem();
        True(!still.AtOffer("Zwei"), "still: the first quiet episode");
        still.NewItem();
        True(!still.AtOffer("Drei"), "still: the second");
        still.NewItem();
        True(still.AtOffer("Vier") && view.Shown && host.Shows == 1, "still: the third asks");
        Eq(T("player.still.episodes", 3, "Vier"), view.Message, "still: why");
        Eq(T("player.still.in", "1:00"), view.LeftText, "still: a minute");
        rig.Timers.Advance(15_000);
        Eq(T("player.still.in", "0:45"), view.LeftText, "still: Hält in 0:45 an");
        rig.Timers.Advance(45_000);
        Eq(1, host.Pauses, "still: then it pauses");
        Eq(null, view.LeftText, "still: the countdown goes");
        still.StreamEnded();
        still.Back();
        True(!view.Shown && host.Continued == true, "still: Back is Weiter, after the end: the next episode");
        // A key in an episode: the count starts anew.
        still.NewItem();
        still.Key();
        True(!still.AtOffer("Fünf"), "still: a key counts as someone there");
        // Two hours without a key ask too (films as well); Stopp ends.
        rig.Timers.Advance(StillWatching.IdleMs);
        True(view.Shown, "still: two hours without a key");
        Eq(T("player.still.hours"), view.Message, "still: worded");
        still.Answer(false);
        Eq(1, host.Stops, "still: Stopp ends playback");
        // Off: never asks.
        var off = new StillWatching(view, rig.Timers, () => 0, host);
        off.NewItem();
        True(!off.AtOffer("x") && !off.AtOffer("y") && !off.AtOffer("z") && !off.AtOffer("w"), "still: off never asks");
    }

    /// <summary>Marks on the virtual clock: one timer for the next mark, the countdown, Back on the card.</summary>
    static void MarksView()
    {
        var src = new PlaybackSource("e1", "http://server/e1", new Dictionary<string, string>(), PlayMethod.DirectPlay, 0, 52_000, "Eins",
            segments: new[] { Intro, Outro }, next: NextEpisode);
        var rig = new Rig(src).Playing();
        var view = new FakeMarksView();
        int nexts = 0;
        var marks = new Marks(view, rig.Timers, () => rig.Session, () => nexts++);
        // Plays on to [pos], a second at a time (only the marks' own timers show and hide).
        void PlayTo(long pos)
        {
            while (rig.Engine.Pos < pos)
            {
                var step = System.Math.Min(1000, pos - rig.Engine.Pos);
                rig.Engine.Pos += step;
                rig.Timers.Advance(step);
            }
        }
        void SeekTo(long pos)
        {
            rig.Session.Seek(pos);
            rig.Engine.Say(e => e.OnSeekComplete());
            marks.Update();
        }
        marks.Update();
        True(!marks.SkipShown && view.SkipText == null, "marks view: nothing at the start");
        PlayTo(5_050);
        True(marks.SkipShown, "marks view: the skip at the intro (its own timer)");
        Eq(T("player.skip_intro"), view.SkipText, "marks view: worded");
        Eq(20_000L, marks.Skip(), "marks view: skip goes to the intro's end");
        SeekTo(20_000);
        True(!marks.SkipShown && view.SkipText == null, "marks view: hidden after the skip");
        PlayTo(40_050);
        True(marks.NextShown && view.Next == NextEpisode, "marks view: the next episode at the credits");
        Eq(T("player.next.countdown", 10), view.Heading, "marks view: the countdown from 10");
        PlayTo(43_050);
        Eq(T("player.next.countdown", 7), view.Heading, "marks view: counts down every second");
        rig.Session.Pause();
        marks.Pause();
        rig.Timers.Advance(5_000);
        Eq(T("player.next.countdown", 7), view.Heading, "marks view: paused, the countdown waits");
        rig.Session.Resume();
        marks.Resume();
        marks.Update();
        PlayTo(44_050);
        Eq(T("player.next.countdown", 6), view.Heading, "marks view: resumed, it goes on");
        marks.DismissNext();
        True(!marks.NextShown && view.Next == null && marks.NextDismissed, "marks view: Back dismisses it");
        PlayTo(47_000);
        True(!marks.NextShown, "marks view: dismissed stays away");
        // Seeking back before the offer offers it again; at 0 it plays.
        SeekTo(30_000);
        True(!marks.NextDismissed, "marks view: offered again after seeking back");
        PlayTo(40_100);
        True(marks.NextShown, "marks view: the card again");
        PlayTo(50_300);
        Eq(1, nexts, "marks view: at 0 the next episode plays");
    }
}
