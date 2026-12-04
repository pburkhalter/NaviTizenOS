using System;
using System.Collections.Generic;
using Navi.Core.Content;
using Navi.Core.Util;

namespace Navi
{
    /// <summary>
    /// The start's warm-up, with the fairy on or off (Android's host/StartWarmup.kt, 1f2ae65): Start is loaded
    /// (<see cref="Screen.Loading"/>: every card's first answer and pictures, drawn), then the pages are built ahead
    /// (<see cref="Prebuilder"/>: every page at once), then — only while the fairy waits for it — <see cref="CalmWatch"/>
    /// sees half a second without a slow frame; at most <see cref="MaxMs"/>. Until Start is loaded nothing is built ahead
    /// (<see cref="Busy"/>: on the box a page's build competed with Start's cards, and with the fairy off the first key
    /// landed in it — owner 2026-12-04, „Startbildschirm stockt beim ersten Navigieren im Fokus-Skin“). The fairy stays out
    /// of the picture meanwhile (owner 2026-11-28: „Navi fliegt immer noch rein und dann lägt's“); [onDone] lets her in.
    /// `/diag` notes `warmup: Start ready after …`, then `warmup: calm after …` (the fairy waiting) or `warmup: pages built
    /// after …` (she is off), `warmup: not calm after …` (the 20 s limit) or `warmup: Start left after …`. UI thread.
    /// </summary>
    sealed class StartWarmup
    {
        /// <summary>The fairy comes after this at the latest (owner 2026-11-28: only once the start is calm).</summary>
        const long MaxMs = 20_000;

        enum Phase { None, Start, Pages, Calm }

        readonly Func<Prebuilder> prebuilder;
        /// <summary>The pages built ahead once Start is loaded.</summary>
        readonly Func<IReadOnlyList<string>> pages;
        /// <summary>The warm-up ended: `calm`, `timeout`, `built` (no one waits for calm) or `left` (another page shows).</summary>
        readonly Action<string> onDone;
        Phase phase;
        /// <summary>Since when it runs (<see cref="Idle.Clock"/> ms); 0 = it does not run.</summary>
        long since;
        /// <summary>The fairy waits for calm: the pages come in a hurry, then <see cref="CalmWatch"/> decides.</summary>
        bool fairyWaits;
        /// <summary>When Start was loaded and when the pages were built, in ms since it began (−1: not yet).</summary>
        long startReadyMs = -1, pagesBuiltMs = -1;
        CalmWatch calm;
        IDisposable fallback;
        /// <summary>Navi is in front: a calm moment behind another app says nothing.</summary>
        bool visible = true;

        public StartWarmup(Func<Prebuilder> prebuilder, Func<IReadOnlyList<string>> pages, Action<string> onDone)
        {
            this.prebuilder = prebuilder;
            this.pages = pages;
            this.onDone = onDone;
        }

        public bool Running => since != 0;

        /// <summary>Nothing new is built ahead: Start still loads its cards, or calm is measured.</summary>
        public bool Busy => phase == Phase.Start || phase == Phase.Calm;

        /// <summary>The fairy waits for the pages: short pauses between their steps (<see cref="Prebuilder.IHost.Hurry"/>).</summary>
        public bool Hurry => phase == Phase.Pages && fairyWaits;

        /// <summary>/perf: what it waits for (empty: nothing).</summary>
        public string Waiting => phase == Phase.None ? "" : phase.ToString().ToLowerInvariant();

        /// <summary>
        /// Begins when [start] still loads (a cold start, or a return while its cards reload); [fairyWaits]: she is held until
        /// calm. False when it runs already or Start is loaded.
        /// </summary>
        public bool Begin(Screen start, bool fairyWaits)
        {
            if (Running || !start.Loading(StartLoaded)) return false;
            since = Math.Max(1L, Idle.Clock());
            phase = Phase.Start;
            this.fairyWaits = fairyWaits;
            startReadyMs = pagesBuiltMs = -1;
            fallback?.Dispose();
            fallback = MainTimer.After(MaxMs, () => Finish("timeout"));
            return true;
        }

        /// <summary>Navi came to the front again: a calm wait starts over (measured now).</summary>
        public void Resumed()
        {
            visible = true;
            if (phase == Phase.Calm) Calm();
        }

        public void Stopped()
        {
            visible = false;
            calm?.Cancel();
        }

        /// <summary>Another page shows: nobody waits for Start any more (the pages built ahead go on in the prebuilder's pace).</summary>
        public void Left() => Finish("left");

        long Elapsed() => Idle.Clock() - since;

        void Calm() => (calm ??= new CalmWatch()).Wait(() => Finish("calm"));

        /// <summary>Start is loaded: every page is built ahead now (the timers' later adds find them queued or built).</summary>
        void StartLoaded()
        {
            if (phase != Phase.Start) return;
            startReadyMs = Elapsed();
            Diag.Note($"warmup: Start ready after {startReadyMs} ms");
            phase = Phase.Pages;
            var p = prebuilder();
            p.Add(pages());
            if (p.PagesDone) PagesBuilt();
        }

        /// <summary>The last page built ahead is done (<see cref="Prebuilder.OnPagesDone"/>).</summary>
        public void PagesBuilt()
        {
            if (phase != Phase.Pages) return;
            pagesBuiltMs = Elapsed();
            if (!fairyWaits) { Finish("built"); return; }
            phase = Phase.Calm;
            if (visible) Calm();
        }

        void Finish(string why)
        {
            if (!Running) return;
            long ms = Elapsed();
            since = 0;
            phase = Phase.None;
            calm?.Cancel();
            fallback?.Dispose();
            fallback = null;
            string times = $"start {(startReadyMs < 0 ? "-" : startReadyMs.ToString())}, prebuild {(pagesBuiltMs < 0 ? "-" : pagesBuiltMs.ToString())}";
            Diag.Note(why == "calm" ? $"warmup: calm after {ms} ms ({times})"
                : why == "built" ? $"warmup: pages built after {ms} ms ({times})"
                : why == "timeout" ? $"warmup: not calm after {ms} ms ({times}), going on"
                : $"warmup: Start left after {ms} ms");
            onDone(why);
        }
    }
}
