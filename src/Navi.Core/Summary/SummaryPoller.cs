using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Util;

namespace Navi.Core.Summary
{
    /// <summary>
    /// Asks the <see cref="ISummarySource"/>s of Start's live cards (Android's summary/SummaryPoller.kt;
    /// docs/navigation.md → Live data) while it is visible: when it is shown (every source older than 30 s), then each at
    /// its own rhythm (checked every 5 s, no request unless one is due). <see cref="Idle"/> without a key it rests: no tick,
    /// the pushes closed, until the next key or the next show. A source with pushes (<see cref="ISummarySource.Watch"/>:
    /// Zuhause) is asked again when it reports a change (at most every <see cref="PushMs"/>). [onResult] gets each answer
    /// on the main thread, only when it differs from the one before (a card is not laid out again for nothing); a failed
    /// request keeps what the page shows, null = nothing to show. [sourceShown] (Tizen): after the Spielen card put a
    /// console on the TV.
    /// Main thread.
    /// </summary>
    public sealed class SummaryPoller
    {
        sealed class Live
        {
            public readonly ISummarySource Source;
            public long At;
            public bool Loading;
            public long Due;
            public IDisposable Watch;
            /// <summary>A push arrived while a request was running or too soon after one: ask again (<see cref="Later"/>).</summary>
            public bool Again;
            public IDisposable Later;
            /// <summary>The source answered once since <see cref="SetKeys"/> (a summary, nothing, or a failure).</summary>
            public bool Answered;
            /// <summary>The answer the page shows ([Delivered] false: none yet).</summary>
            public bool Delivered;
            public DestinationSummary Shown;
            public Live(ISummarySource source) { Source = source; }
        }

        const long TickMs = 5_000L;
        const long ShowAgainMs = 30_000L;
        /// <summary>Pushed changes ask a summary at most this often (a dimmed light pushes several steps).</summary>
        public const long PushMs = 400L;

        readonly Action<string, DestinationSummary> onResult;
        readonly Action sourceShown;
        readonly List<KeyValuePair<string, Live>> live = new List<KeyValuePair<string, Live>>();
        bool visible;
        /// <summary>Idle: the tick stopped and the pushes are closed until the next key.</summary>
        bool resting;
        IDisposable tick;

        /// <summary>Makes a key's source (Android's poller takes it: the full-screen Start's, Fokus's Home); null = <see cref="Summaries.Source"/>.</summary>
        readonly Func<string, Action, ISummarySource> sources;

        public SummaryPoller(Action<string, DestinationSummary> onResult, Action sourceShown = null, Func<string, Action, ISummarySource> sources = null)
        {
            this.onResult = onResult;
            this.sourceShown = sourceShown;
            this.sources = sources ?? Summaries.Source;
        }

        Live Of(string key) => live.FirstOrDefault(kv => kv.Key == key).Value;

        /// <summary>Every source answered once since <see cref="SetKeys"/> (what Start waits for before it counts as loaded).</summary>
        public bool Answered => live.All(kv => kv.Value.Answered);

        /// <summary>After a source's first answer (and its result), main thread.</summary>
        public Action OnAnswer;

        /// <summary>The destinations to ask (Start's entries; empty for a style without live data).</summary>
        public void SetKeys(IEnumerable<string> keys)
        {
            Unwatch();
            foreach (var kv in live) CancelLater(kv.Value);
            live.Clear();
            foreach (var k in keys)
            {
                if (Of(k) != null) continue;
                var s = sources(k, sourceShown);
                if (s != null) live.Add(new KeyValuePair<string, Live>(k, new Live(s)));
            }
            if (visible && !resting) { Watch(); Refresh(force: true); }
        }

        public void OnShow()
        {
            visible = true;
            Wake();
        }

        public void OnHide()
        {
            visible = false;
            Idle.Cancel(this);
            Cancel(ref tick);
            Unwatch();
            foreach (var kv in live) CancelLater(kv.Value);
        }

        /// <summary>A control inside a card; [say] gets a message for the person. The real state is asked a moment later.</summary>
        public void Perform(string key, string actionId, Action<string> say)
        {
            var l = Of(key);
            if (l == null) return;
            l.Source.Perform(actionId, msg => { if (msg != null) say(msg); });
            // The real state a moment later (the optimistic one is shown already).
            MainTimer.After(700, () => { if (ReferenceEquals(Of(key), l)) Load(key, l); });
        }

        void Wake()
        {
            resting = false;
            Idle.Cancel(this);
            Watch();
            Refresh(onShow: true);
            Cancel(ref tick);
            tick = MainTimer.After(TickMs, Tick);
        }

        /// <summary>No key for a long time: nothing ticks, nothing is pushed (the TV may show Start all night).</summary>
        void Rest()
        {
            resting = true;
            Cancel(ref tick);
            Unwatch();
            foreach (var kv in live) CancelLater(kv.Value);
            Idle.OnWake(this, () => { if (visible) Wake(); });
        }

        /// <summary>Opens the pushes of the sources that have them (while visible).</summary>
        void Watch()
        {
            foreach (var kv in live.ToList())
            {
                var k = kv.Key;
                var l = kv.Value;
                if (l.Watch == null) l.Watch = l.Source.Watch(() => Pushed(k, l));
            }
        }

        void Unwatch()
        {
            foreach (var kv in live) { kv.Value.Watch?.Dispose(); kv.Value.Watch = null; }
        }

        static void CancelLater(Live l)
        {
            l.Later?.Dispose();
            l.Later = null;
            l.Again = false;
        }

        static void Cancel(ref IDisposable timer)
        {
            timer?.Dispose();
            timer = null;
        }

        /// <summary>A pushed change: the summary again (coalesced, at most every <see cref="PushMs"/>).</summary>
        void Pushed(string k, Live l)
        {
            if (!visible || resting || !ReferenceEquals(Of(k), l)) return;
            if (l.Loading) { l.Again = true; return; }
            long wait = PushMs - (Idle.Clock() - l.At);
            if (wait <= 0) { Load(k, l); return; }
            l.Again = true;
            if (l.Later != null) return;
            l.Later = MainTimer.After(wait, () =>
            {
                l.Later = null;
                if (l.Again && !l.Loading) { l.Again = false; Load(k, l); }
            });
        }

        void Tick()
        {
            tick = null;
            if (!visible) return;
            if (Idle.IsIdle()) { Rest(); return; }
            Refresh();
            tick = MainTimer.After(TickMs, Tick);
        }

        void Refresh(bool onShow = false, bool force = false)
        {
            if (!visible || live.Count == 0) return;
            long now = Idle.Clock();
            foreach (var kv in live.ToList())
            {
                var l = kv.Value;
                if (force || now >= l.Due || onShow && now - l.At > ShowAgainMs) Load(kv.Key, l);
            }
        }

        void Load(string k, Live l)
        {
            // Hidden meanwhile, or the source was replaced (SetKeys): nothing is asked any more.
            if (l.Loading || !visible || !ReferenceEquals(Of(k), l)) return;
            l.Loading = true;
            long now = Idle.Clock();
            l.At = now;
            l.Due = now + l.Source.RefreshMs;
            l.Source.Load((s, failed) =>
            {
                l.Loading = false;
                if (!ReferenceEquals(Of(k), l)) return;
                if (!failed && (!l.Delivered || !Equals(l.Shown, s))) { l.Delivered = true; l.Shown = s; onResult(k, s); }
                if (!l.Answered) { l.Answered = true; OnAnswer?.Invoke(); }
                if (l.Again && visible && !resting) { l.Again = false; Pushed(k, l); }
            });
        }
    }
}
