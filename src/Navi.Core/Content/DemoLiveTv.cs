using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// Made-up live TV for the preview (config <c>ui.demo</c>, with <see cref="DemoLibrary"/>): a few invented channels and
    /// a programme guide that repeats every day, so Ansehen's Live-TV section can be reviewed without the box. Playing a
    /// channel only says which one would start. The port of Android's content/DemoLiveTv.kt.
    /// </summary>
    public sealed class DemoLiveTv : LiveTvBase
    {
        public static readonly DemoLiveTv Instance = new DemoLiveTv();

        DemoLiveTv() { }

        public override string Id => "demo-tv";
        public override string Name => T("demo.tv.name");
        public override string Description => T("demo.tv.name");

        public override PluginStatus Status() => new PluginStatus(true, T("common.ready"));

        static readonly IReadOnlyList<TvChannel> Lineup = new[] { "Navi Eins", "Bergsicht", "Seeblick", "Nordlicht TV", "Kino Plus", "Doku",
            "Sport 24", "Kinderland", "Musik Live", "Wetter" }.Select((n, i) => new TvChannel("demo" + (i + 1), i + 1, n)).ToList();

        static readonly string[] Titles = { "Tagesrückblick", "Berge im Winter", "Die Seeuferstrasse", "Kochen am Abend", "Sternstunden",
            "Unterwegs im Tal", "Spätfilm: Echoes", "Nachrichten", "Quiz am Vorabend", "Musik der Nacht", "Wildes Hochmoor",
            "Das Wetter", "Talk am See", "Abenteuer Nordlicht" };

        public override Task<IReadOnlyList<TvChannel>> Channels() => Task.FromResult(Lineup);

        public override string Logo(TvChannel channel) => null;

        /// <summary>No box in the preview: the message says what would start (the page shows a failed start's text).</summary>
        public override Task Play(TvChannel channel)
        {
            last = channel.Id;
            return Task.FromException(new NotSupportedException(T("demo.tv.play", channel.Name)));
        }

        /// <summary>The channel asked for last (in memory: the preview's Live-TV and Apps stage follow it).</summary>
        volatile string last;

        public override Task<string> LastChannel() => Task.FromResult(last);

        /// <summary>A made-up app (nothing is installed): the Apps page shows its tile as the live TV app's, with the guide's stage.</summary>
        public override string AppPackage => App;

        /// <summary>The demo's live TV app (no app of that id exists).</summary>
        public const string App = "navi.demo.livetv";

        /// <summary>No operator app in the preview: the message says what would come back (the page shows it).</summary>
        public override Task ResumeLive()
        {
            var c = Lineup.FirstOrDefault(x => x.Id == last) ?? Lineup[0];
            return Task.FromException(new NotSupportedException(T("demo.tv.play", c.Name)));
        }

        /// <summary>What runs now and next: from the same made-up guide (tiles and list show what the guide shows).</summary>
        public override async Task<IReadOnlyDictionary<string, NowNext>> NowNext(IReadOnlyList<string> ids)
        {
            var now = Clock.NowMs;
            var guide = await Guide(ids, now - 2 * Hour, now + 3 * Hour).ConfigureAwait(false);
            var o = new Dictionary<string, NowNext>();
            foreach (var kv in guide)
            {
                var list = kv.Value;
                var i = IndexOf(list, p => now >= p.Start && now < p.End);
                o[kv.Key] = new NowNext(At(list, i), At(list, i + 1));
            }
            return o;
        }

        static TvProgram At(IReadOnlyList<TvProgram> list, int i) => i >= 0 && i < list.Count ? list[i] : null;

        static int IndexOf<T>(IReadOnlyList<T> list, Func<T, bool> f)
        {
            for (int i = 0; i < list.Count; i++) if (f(list[i])) return i;
            return -1;
        }

        /// <summary>
        /// Broadcasts of 30 … 120 minutes, a different rhythm per channel, in a cycle that runs from a fixed start: every
        /// window (the guide's hours, now and next) shows the same broadcasts at the same times.
        /// </summary>
        public override Task<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>> Guide(IReadOnlyList<string> ids, long from, long to)
        {
            var o = new Dictionary<string, IReadOnlyList<TvProgram>>();
            foreach (var id in ids)
            {
                var c = Math.Max(0, IndexOf(Lineup, ch => ch.Id == id));
                var list = new List<TvProgram>();
                long anchor = -(c % 3) * HalfHour / 3;
                var t = anchor + FloorDiv(from - anchor, Cycle) * Cycle;
                var k = c * 5;
                while (t < to)
                {
                    var len = HalfHour * (1 + (k * 7 + c) % 4);
                    if (t + len > from) list.Add(new TvProgram(Titles[k % Titles.Length], t, t + len));
                    t += len;
                    k++;
                }
                o[id] = list;
            }
            return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>>(o);
        }

        static long FloorDiv(long a, long b) => a / b - (a % b != 0 && (a < 0) != (b < 0) ? 1 : 0);

        const long HalfHour = 30 * 60_000L;
        const long Hour = 2 * HalfHour;
        /// <summary>28 broadcasts (lengths repeat every 4, titles every 14) take 70 half hours; then they start over.</summary>
        const long Cycle = 70 * HalfHour;
    }
}
