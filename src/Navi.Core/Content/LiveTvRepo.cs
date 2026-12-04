using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core.Content
{
    /// <summary>The channel watched last and what runs there [Now] and [Next] (null: no guide, or nothing at that time).</summary>
    public sealed class LiveNow
    {
        public TvChannel Channel { get; }
        public TvProgram Now { get; }
        public TvProgram Next { get; }
        public LiveNow(TvChannel channel, TvProgram now, TvProgram next) { Channel = channel; Now = now; Next = next; }
    }

    /// <summary>
    /// Live TV for the pages (Android's content/LiveTvRepo.kt; docs/design.md → layers): Ansehen's Live-TV reads the
    /// operator's lineup, its logos and the programme guide here, never from the plugin. The <see cref="ILiveTv"/> capability is resolved whenever a page asks
    /// (<see cref="PluginRegistry.LiveTvReady"/>: Swisscom TV's app on the TV; without it Tizen's live TV is a source of
    /// category live), so a plugin that becomes ready later is used at once. UI-free; requests run on worker
    /// threads and answer on the main thread, cached for <see cref="EveryMs"/> for every page together
    /// (<see cref="AsyncCache"/>): what runs is asked at most that often. The views' rhythm and the idle rule live in the
    /// guide's controller (P15).
    ///
    /// Tizen: the lineup is a call, so <see cref="Channels(Action{IReadOnlyList{TvChannel}})"/> answers on the main thread and
    /// <see cref="ChannelsNow"/> gives the last known one (Android reads it from its config: a config change, such as the
    /// phone page's lineup, asks again here).
    /// </summary>
    public static class LiveTvRepo
    {
        const string Tag = "NaviLiveTv";
        /// <summary>What runs is asked at most this often (the public guide backend; the views tick every minute from it).</summary>
        public const long EveryMs = 5 * 60_000L;

        static readonly AsyncCache cache = new AsyncCache(Tag, EveryMs, 8);
        static ILiveTv source;
        /// <summary>The config's generation when the lineup was last asked.</summary>
        static long lineupGeneration = -1;

        /// <summary>The live TV plugin when it can be used now, or null. Cheap.</summary>
        public static ILiveTv Plugin() => PluginRegistry.LiveTvReady();

        /// <summary>The live TV that stands for app [pkg] (the operator's TV app: its tile resumes live TV), or null. Cheap.</summary>
        public static ILiveTv ForApp(string pkg)
        {
            var lt = Plugin();
            return lt != null && lt.AppPackage != null && lt.AppPackage == pkg ? lt : null;
        }

        /// <summary>The channels to show, in lineup order; [cb] on the main thread (null = failed or no live TV).</summary>
        public static void Channels(Action<IReadOnlyList<TvChannel>> cb)
        {
            var lt = Current();
            if (lt == null) { cb(null); return; }
            long gen = PluginRegistry.Config?.Generation ?? 0;
            bool changed = gen != lineupGeneration;
            lineupGeneration = gen;
            cache.Get(ChannelsKey, cb, () => lt.Channels(), force: changed);
        }

        /// <summary>The channels as last read (no network, main thread); empty before the first answer or without live TV.</summary>
        public static IReadOnlyList<TvChannel> ChannelsNow() =>
            Current() == null ? new TvChannel[0] : cache.Last<IReadOnlyList<TvChannel>>(ChannelsKey) ?? new TvChannel[0];

        const string ChannelsKey = "channels";

        /// <summary>
        /// The channel watched last (<see cref="ILiveTv.LastChannel"/>: Tizen's Swisscom TV plugin knows the one Navi handed
        /// over), else the lineup's first; [cb] on the main thread, null without channels. Asked anew each time (Android
        /// 1f2ae65: live TV leads with it — Start's slide, the guide's focus, the Apps page's stage).
        /// </summary>
        public static void Last(Action<TvChannel> cb)
        {
            var lt = Current();
            if (lt == null) { cb(null); return; }
            Channels(list =>
            {
                if (list == null || list.Count == 0) { cb(null); return; }
                Bg.Io.StartNew(async () =>
                {
                    var id = await LastId(lt).ConfigureAwait(false);
                    Bg.Post(() => cb(list.FirstOrDefault(c => c.Id == id) ?? list[0]));
                });
            });
        }

        /// <summary>
        /// The channel watched last (<see cref="Last"/>) with what runs there now and next (the guide around this hour,
        /// cached like the guide's); [cb] on the main thread, null without channels. The Apps page's stage and Start's Apps card.
        /// </summary>
        public static void LastNow(Action<LiveNow> cb) => Last(c =>
        {
            if (c == null) { cb(null); return; }
            long now = Util.Clock.NowMs;
            long hour = now - now % 3_600_000L;
            Guide(new[] { c }, hour - 3_600_000L, hour + 3 * 3_600_000L, g =>
            {
                IReadOnlyList<TvProgram> list = g != null && g.TryGetValue(c.Id, out var l) ? l : new TvProgram[0];
                var at = list.FirstOrDefault(p => now >= p.Start && now < p.End);
                cb(new LiveNow(c, at, list.FirstOrDefault(p => p.Start >= now)));
            });
        });

        /// <summary>For the API (a worker): the id of the channel watched last among the shown ones, null when unknown.</summary>
        public static async Task<string> LastBlocking()
        {
            var lt = Plugin();
            if (lt == null) return null;
            var id = await LastId(lt).ConfigureAwait(false);
            if (id == null) return null;
            var chans = await lt.Channels().ConfigureAwait(false);
            return chans.Any(c => c.Id == id) ? id : null;
        }

        static async Task<string> LastId(ILiveTv lt)
        {
            try { return await lt.LastChannel().ConfigureAwait(false); }
            catch (Exception e) { PluginRegistry.Log(Tag + ": last channel: " + e.Message); return null; }
        }

        /// <summary>The logo of [c] (an https URL), or null. Cheap.</summary>
        public static string Logo(TvChannel c) => Plugin()?.Logo(c);

        /// <summary>The broadcasts overlapping [from] … [to] (epoch ms) on [channels]; [cb] on the main thread (null = failed).</summary>
        public static void Guide(IReadOnlyList<TvChannel> channels, long from, long to, Action<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>> cb)
        {
            var lt = Current();
            if (lt == null) { cb(null); return; }
            var ids = channels.Select(c => c.Id).ToList();
            cache.Get("guide:" + from + ":" + to + ":" + Hash(ids), cb, async () =>
            {
                var t0 = Stopwatch.StartNew();
                var g = await lt.Guide(ids, from, to).ConfigureAwait(false);
                PluginRegistry.Log(Tag + ": guide " + (to - from) / 60_000 + " min in " + t0.ElapsedMilliseconds + " ms");
                return g;
            });
        }

        /// <summary>
        /// For the API (awaited off the main thread): the channels to show and their broadcasts overlapping [from] … [to]
        /// (the plugin keeps fetched hours itself, so this is not cached here); a guide that failed gives the channels
        /// without broadcasts. Null when no live TV can be used now (<see cref="Plugin"/>).
        /// </summary>
        public static async Task<(IReadOnlyList<TvChannel> Channels, IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> Guide)?> GuideBlocking(long from, long to)
        {
            var lt = Plugin();
            if (lt == null) return null;
            var chans = await lt.Channels().ConfigureAwait(false);
            IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> guide;
            try { guide = await lt.Guide(chans.Select(c => c.Id).ToList(), from, to).ConfigureAwait(false); }
            catch (Exception e) { PluginRegistry.Log(Tag + ": guide: " + e.Message); guide = new Dictionary<string, IReadOnlyList<TvProgram>>(); }
            return (chans, guide);
        }

        /// <summary>Memory is short: every answer goes.</summary>
        public static void Trim() => cache.Drop();

        /// <summary>The plugin in use; another one (demo switched, a plugin ready now) drops what was cached. Main thread.</summary>
        static ILiveTv Current()
        {
            var lt = Plugin();
            if (!ReferenceEquals(lt, source)) { source = lt; cache.Drop(); }
            return lt;
        }

        /// <summary>A short key for a list of channel ids (Android: the list's hashCode); one process only.</summary>
        static int Hash(IReadOnlyList<string> ids)
        {
            unchecked
            {
                int h = 1;
                foreach (var id in ids) h = h * 31 + (id ?? "").GetHashCode();
                return h;
            }
        }
    }
}
