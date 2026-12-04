using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core.Plugins.Spotify
{
    /// <summary>One page of an offset-paged list: the parsed items, how many entries the page had and the list's total.</summary>
    internal sealed class Page
    {
        public readonly IReadOnlyList<MusicItem> Items;
        public readonly int Raw, Total;
        public Page(IReadOnlyList<MusicItem> items, int raw, int total) { Items = items; Raw = raw; Total = total; }
    }

    /// <summary>The Web API's offset paging, out of the plugin (Android's SpotifyPaging.kt).</summary>
    internal static class SpotifyPaging
    {
        /// <summary>[limit] items from [start] in pages of at most [max] (each call of [fetch] gets offset and count).</summary>
        public static async Task<IReadOnlyList<MusicItem>> Paged(int start, int limit, int max, Func<int, int, Task<Page>> fetch)
        {
            var outp = new List<MusicItem>();
            int offset = Math.Max(0, start), want = Math.Max(1, limit);
            while (outp.Count < want)
            {
                int n = Math.Min(max, want - outp.Count);
                var p = await fetch(offset, n).ConfigureAwait(false);
                outp.AddRange(p.Items);
                offset += p.Raw;
                if (p.Raw < n || offset >= p.Total) break;
            }
            return outp.Count > want ? outp.Take(want).ToList() : outp;
        }

        /// <summary>A list answer's <c>items</c> (empty for none or a 204).</summary>
        public static List<object> Items(Dictionary<string, object> o) => o.Arr("items");
    }
}
