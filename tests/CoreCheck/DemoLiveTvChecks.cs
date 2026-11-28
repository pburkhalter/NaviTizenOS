using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Util;
using static Check;

/// <summary>Android's DemoLiveTvTest: the demo live TV's tiles and list show what its guide shows (they once showed each channel's name twice instead).</summary>
static class DemoLiveTvChecks
{
    static async Task RunAsync()
    {
        var tv = DemoLiveTv.Instance;
        var ids = (await tv.Channels()).Select(c => c.Id).ToList();

        // nowAndNextComeFromTheGuide
        var now = Clock.NowMs;
        var nn = await tv.NowNext(ids);
        Eq(string.Join(",", ids), string.Join(",", nn.Keys.OrderBy(k => ids.IndexOf(k))), "demo tv: now/next for every channel");
        var guide = await tv.Guide(ids, now - 30 * 60_000L, now + 6 * 3600_000L);
        foreach (var id in ids)
        {
            var p = nn[id].Now;
            if (p == null) { Fail(id + ": nothing runs now"); continue; }
            True(p.Start <= now && now < p.End, id + ": now runs now");
            var next = nn[id].Next;
            Eq(p.End, next?.Start, id + ": next follows now");
            var shown = guide[id].First(x => x.Start <= now && now < x.End);
            Eq(shown.Title, p.Title, id + ": the guide shows the same broadcast");
            Eq(shown.Start, p.Start, id + ": at the same time");
        }

        // anyWindowShowsTheSameBroadcasts
        var a = await tv.Guide(ids, now - 2 * 3600_000L, now + 3600_000L);
        var b = await tv.Guide(ids, now - 17 * 60_000L, now + 3600_000L);
        foreach (var id in ids)
        {
            var inA = a[id].Select(x => (x.Title, x.Start)).ToList();
            True(b[id].All(x => inA.Contains((x.Title, x.Start))), id + ": a window shows the same broadcasts");
            True(b[id].All(x => x.End > now - 17 * 60_000L && x.Start < now + 3600_000L), id + ": overlapping the window");
        }
    }
}
