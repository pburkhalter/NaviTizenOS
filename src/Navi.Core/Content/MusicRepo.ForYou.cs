using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core.Content
{
    /// <summary>
    /// Musik's „Für dich“ (owner 2026-11-29, Musik variant A; Android's MusicRepo, 41910cd): what was listened to as its
    /// containers, the top artists, what played last and its resume, share links for a speaker, and the volume of the
    /// device a service plays on.
    /// </summary>
    public static partial class MusicRepo
    {
        /// <summary>Cards a Für dich row asks for.</summary>
        const int ForYouRow = 20;

        /// <summary>What was listened to as its albums, playlists and artists (each once), of every service in scope; null: not read.</summary>
        public static void Recent(Action<IReadOnlyList<MusicEntry>> cb)
        {
            var svcs = Scope();
            cache.Get<IReadOnlyList<MusicEntry>>("recent:" + Ids(svcs), cb, async () =>
            {
                var all = new List<MusicEntry>();
                foreach (var s in svcs) all.AddRange((await s.RecentContexts(ForYouRow).ConfigureAwait(false)).Select(i => Entry(s, i)));
                return all;
            });
        }

        /// <summary>The most listened artists of every service in scope; null: not read.</summary>
        public static void TopArtists(Action<IReadOnlyList<MusicEntry>> cb)
        {
            var svcs = Scope();
            cache.Get<IReadOnlyList<MusicEntry>>("top:" + Ids(svcs), cb, async () =>
            {
                var all = new List<MusicEntry>();
                foreach (var s in svcs) all.AddRange((await s.TopArtists(ForYouRow).ConfigureAwait(false)).Select(i => Entry(s, i)));
                return all;
            });
        }

        /// <summary>What played last and on which service.</summary>
        public sealed class Last
        {
            public MusicSource Service { get; }
            public LastPlayed Played { get; }
            public Last(MusicSource service, LastPlayed played) { Service = service; Played = played; }
        }

        /// <summary>What played last on the first service in scope that knows it (the hero when nothing plays); null: nothing.</summary>
        public static void LastPlayed(Action<Last> cb)
        {
            var svcs = Scope();
            cache.Get<Last>("last:" + Ids(svcs), cb, async () =>
            {
                foreach (var s in svcs)
                    if (await s.LastPlayed().ConfigureAwait(false) is LastPlayed l) return new Last(SourceOf(s), l);
                return null;
            });
        }

        /// <summary>Continues [last] on [src] where it stopped; [cb] gets an error text or null.</summary>
        public static void Resume(MusicSource src, LastPlayed last, Action<string> cb = null) =>
            Perform(err => { DropRecent(); cb?.Invoke(err); }, () => src.Plugin.Resume(last));

        /// <summary>
        /// The link a speaker's own player plays for [uri] on [src] (Spotify: open.spotify.com/…; owner 2026-11-29: what
        /// plays goes to a Sonos); null when the service has none. Cheap, no network.
        /// </summary>
        public static string ShareLink(MusicSource src, string uri) => uri == null ? null : src.Plugin.ShareLink(uri);

        /// <summary>Forgets Für dich's rows (after playback they change). Main thread.</summary>
        public static void DropRecent() => cache.Drop(k => k.StartsWith("last:", StringComparison.Ordinal) || k.StartsWith("recent:", StringComparison.Ordinal));

        /// <summary>The volume of the device [s] plays on (Musik's volume step); [cb] gets an error text or null.</summary>
        public static void SetVolume(MusicSource s, int percent, Action<string> cb = null) => Perform(cb, () => s.Plugin.SetVolume(percent));
    }
}
