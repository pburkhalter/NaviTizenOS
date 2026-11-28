using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Util;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi
{
    /// <summary>
    /// Drives Ansehen's Live-TV guide while it shows (Android's ui/GuideController.kt): the lineup and its logos (read at
    /// every <see cref="Start"/>, so a plugin that became ready meanwhile shows at once), the programme guide's window
    /// (from half an hour before now, more hours as the focus moves right, at most <see cref="Hours"/>), and a minute tick
    /// so the view follows the clock. The data comes from <see cref="LiveTvRepo"/> (asked at most every
    /// 5 minutes); an answer already shown is not handed on again. <see cref="Idle"/> without a key nothing is asked or
    /// redrawn; the next key resumes. UI thread; the views only draw.
    ///
    /// Tizen: the lineup is a call, so the last known one shows at once (<see cref="LiveTvRepo.ChannelsNow"/>) and a newer
    /// answer follows; logos are files of <see cref="ImageCache"/>. The sources of category live (the TV box on an input)
    /// lead the views as rows of their own (<see cref="Leading"/>; one block over the whole guide, „Live-TV über HDMI 4“):
    /// with the operator's app on the TV, the box stays one OK away (<see cref="SourceOf"/>: the page switches the TV).
    /// </summary>
    sealed class GuideController
    {
        /// <summary>What the views hear (Android's Listener; every member optional).</summary>
        public abstract class Listener
        {
            /// <summary>The lineup changed: the views are built for [list].</summary>
            public virtual void OnChannels(IReadOnlyList<TvChannel> list) { }
            /// <summary>Channel [id]'s logo as a local file (decoded by DALi at the view's size).</summary>
            public virtual void OnLogo(string id, string file) { }
            /// <summary>The guide's broadcasts from [from] to [to]; [max] the end it may reach.</summary>
            public virtual void OnGuide(long from, long to, long max, IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> programs) { }
            /// <summary>Every minute while shown (not while idle): the now line, the running broadcasts.</summary>
            public virtual void OnMinute() { }

            /// <summary>Tizen: the lineup could not be read and none is known: the view says so.</summary>
            public virtual void OnFailed() { }
        }

        /// <summary>The programme guide keeps at most this many hours from half an hour before now.</summary>
        public const long Hours = 6;

        readonly int logoW, logoH;
        readonly Listener listener;
        string channelsKey = "";
        long start, end;
        bool running;
        /// <summary>The answer the view shows (the cache hands the same one out until it runs out).</summary>
        object shown;
        IDisposable minute;

        public GuideController(int logoW, int logoH, Listener listener)
        {
            this.logoW = logoW;
            this.logoH = logoH;
            this.listener = listener;
        }

        /// <summary>The rows the views show: the live sources' (<see cref="Leading"/> of them), then the lineup.</summary>
        public IReadOnlyList<TvChannel> Channels { get; private set; } = new TvChannel[0];
        /// <summary>The operator's lineup as the repository gave it (what the guide asks for).</summary>
        IReadOnlyList<TvChannel> lineup = new TvChannel[0];
        /// <summary>The live sources leading <see cref="Channels"/>, by their row's id.</summary>
        readonly Dictionary<string, Console> sources = new Dictionary<string, Console>();

        /// <summary>How many rows the live sources take at the top (the views' first focus goes below them).</summary>
        public int Leading { get; private set; }

        /// <summary>The live source row [c] stands for, or null (a channel of the lineup).</summary>
        public Console SourceOf(TvChannel c) => c != null && sources.TryGetValue(c.Id, out var src) ? src : null;

        /// <summary>A live source's row id: never a channel id (they are the operator's numbers).</summary>
        const string SourcePrefix = "source:";

        /// <summary>
        /// The view shows: the lineup (logos when it changed), the guide's window, then the data. False while no lineup is
        /// known (none yet, or no live TV); one that comes later starts the rest.
        /// </summary>
        public bool Start()
        {
            running = true;
            bool known = Apply(LiveTvRepo.ChannelsNow());
            // The same lineup already ticking (the cache answered with it at once) needs nothing more.
            LiveTvRepo.Channels(list =>
            {
                if (!running) return;
                if (list == null) { if (lineup.Count == 0) listener.OnFailed(); return; }
                if (!(ReferenceEquals(list, lineup) && minute != null)) Apply(list);
            });
            return known;
        }

        /// <summary>
        /// Tizen: a page built ahead (Ansehen while hidden) asks once for the lineup and its data without the minute tick,
        /// so its views are filled in idle time before the first opening.
        /// </summary>
        public void Prefetch()
        {
            if (running) return;
            Apply(LiveTvRepo.ChannelsNow(), tick: false);
            LiveTvRepo.Channels(list => { if (!running && list != null && !ReferenceEquals(list, lineup)) Apply(list, tick: false); });
        }

        public void Stop()
        {
            running = false;
            minute?.Dispose();
            minute = null;
            Idle.Cancel(this);
        }

        /// <summary>The guide's focus reached [to]: the hours up to there (at most <see cref="Hours"/> from its start).</summary>
        public void More(long to)
        {
            if (to <= end) return;
            end = to;
            if (running) Ask();
        }

        bool Apply(IReadOnlyList<TvChannel> list, bool tick = true)
        {
            var live = list.Count > 0 ? GamesRepo.LiveSources() : new Console[0];
            var k = string.Join(",", list.Select(c => c.Number + ":" + c.Id + ":" + c.Name)) + "|" + string.Join(",", live.Select(c => c.Id + ":" + c.Short + ":" + c.Input));
            if (k != channelsKey)
            {
                channelsKey = k;
                lineup = list;
                sources.Clear();
                var rows = new List<TvChannel>(live.Count + list.Count);
                foreach (var src in live)
                {
                    var row = new TvChannel(SourcePrefix + src.Id, 0, src.Short);
                    sources[row.Id] = src;
                    rows.Add(row);
                }
                Leading = rows.Count;
                rows.AddRange(list);
                var shownRows = Channels = rows;
                shown = null;
                listener.OnChannels(rows);
                foreach (var c in list)
                {
                    var url = LiveTvRepo.Logo(c);
                    if (url == null) continue;
                    var id = c.Id;
                    ImageCache.Load(url, logoW, logoH, true, f => { if (f != null && ReferenceEquals(Channels, shownRows)) listener.OnLogo(id, f); });
                }
            }
            if (list.Count == 0) return false;
            // The guide starts half an hour before now; after a while away it starts over at the current time.
            long now = Clock.NowMs;
            if (start == 0 || now - start > 90 * 60_000L)
            {
                start = GuideView.FloorHalf(now) - 30 * 60_000L;
                end = now + 3 * GuideView.Hour;
                shown = null;
            }
            if (tick) Tick(); else Ask();
            return true;
        }

        void Tick()
        {
            minute?.Dispose();
            minute = null;
            if (!running) return;
            // Ten minutes without a key: resting (no redraw, no request) until the next key.
            if (Idle.IsIdle()) { Idle.OnWake(this, () => { if (running) Tick(); }); return; }
            listener.OnMinute();
            Ask();
            minute = MainTimer.After(60_000, Tick);
        }

        void Ask()
        {
            var list = lineup;
            var rows = Channels;
            if (list.Count == 0) return;
            long from = start, to = Math.Min(end, start + Hours * GuideView.Hour), max = from + Hours * GuideView.Hour;
            LiveTvRepo.Guide(list, from, to, g =>
            {
                if (!ReferenceEquals(Channels, rows)) return;
                // Failed before anything showed: the rows say there is no information instead of loading for good (the next
                // minute asks again; Android 4029bd8); a guide already shown stays.
                if (g == null)
                {
                    if (shown == null) listener.OnGuide(from, to, max, WithSources(new Dictionary<string, IReadOnlyList<TvProgram>>(), from, max));
                    return;
                }
                if (ReferenceEquals(g, shown)) return;
                shown = g;
                listener.OnGuide(from, to, max, WithSources(g, from, max));
            });
        }

        /// <summary>
        /// [data] with one made-up broadcast per live source row from [from] to [to] (its input: „Live-TV über HDMI 4“, and
        /// what OK does), so the row reads like a channel; the answer itself when there are none.
        /// </summary>
        IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> WithSources(IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> data, long from, long to)
        {
            if (sources.Count == 0) return data;
            var outp = new Dictionary<string, IReadOnlyList<TvProgram>>();
            foreach (var kv in data) outp[kv.Key] = kv.Value;
            foreach (var kv in sources)
            {
                var c = kv.Value;
                var title = c.Input.Length > 0 ? T("watch.live.source_row", c.Input) : T("watch.live.source_row_plain");
                outp[kv.Key] = new[] { new TvProgram(title, from, to, T("watch.live.source_row_ok"), GuideView.WholeRow) };
            }
            return outp;
        }
    }
}
