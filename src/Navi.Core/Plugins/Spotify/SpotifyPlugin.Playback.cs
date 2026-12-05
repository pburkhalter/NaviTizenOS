using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Plugins.Spotify.SpotifyJson;
using static Navi.Core.Plugins.Spotify.SpotifyPaging;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Spotify
{
    public sealed partial class SpotifyPlugin
    {
        // ---- playback ---------------------------------------------------------------------------------------------

        /// <summary>The album or playlist playing, from the last <see cref="NowPlaying"/>; the queue's tracks continue in it.</summary>
        volatile string lastContext;

        public override async Task<NowPlaying> NowPlaying()
        {
            var p = await Api("GET", "/me/player").ConfigureAwait(false);
            if (p == null) return null;
            var ctx = p.Obj("context").StrOrNull("uri");
            lastContext = OffsetContext(ctx);
            var tr = p.Obj("item");
            if (tr == null) return null;
            var dev = p.Obj("device");
            var covers = tr.Obj("album").Arr("images");
            return new NowPlaying(tr.Str("name"), SpotifyJson.Artists(tr), Images(covers), p.Bool("is_playing"), p.Long("progress_ms"), tr.Long("duration_ms"),
                dev.StrOrNull("name"), dev.StrOrNull("id"), dev.IntOrNull("volume_percent"),
                album: tr.Obj("album").StrOrNull("name"), trackUri: tr.StrOrNull("uri"), contextUri: ctx,
                largeImageUrl: LargeImage(covers), shuffle: p.BoolOrNull("shuffle_state"));
        }

        /// <summary>The next tracks (Spotify sends up to about 20, the person's own queue first).</summary>
        public override async Task<IReadOnlyList<MusicItem>> Queue()
        {
            Dictionary<string, object> o;
            try { o = await Api("GET", "/me/player/queue").ConfigureAwait(false); }
            catch (SpotifyException e) when (Absent(e)) { o = null; }
            if (o == null) return new MusicItem[0];
            var ctx = lastContext;
            return o.Arr("queue").Objects().Where(x => x.Str("type", "track") == "track").Select(x => Track(x, ctx)).ToList();
        }

        public override Task Seek(long positionMs) => Api("PUT", "/me/player/seek?position_ms=" + Math.Max(0, positionMs));

        /// <summary>On the active device (as play/pause); <see cref="NowPlaying"/> tells the state afterwards.</summary>
        public override Task Shuffle(bool on) => Api("PUT", "/me/player/shuffle?state=" + (on ? "true" : "false"));

        // ---- counts -----------------------------------------------------------------------------------------------

        /// <summary>The library's sizes by kind, from the <c>total</c> of every page Navi reads anyway (albums, artists, playlists).</summary>
        readonly ConcurrentDictionary<MusicKind, (int n, long at)> totals = new ConcurrentDictionary<MusicKind, (int, long)>();

        void NoteTotal(MusicKind kind, Dictionary<string, object> page)
        {
            if (page != null && page.Has("total")) totals[kind] = (page.Int("total"), clock());
        }

        /// <summary>
        /// "42 Alben": the total of the last page read (no request), else one request for a single entry. Artists count
        /// the list <see cref="Artists"/> shows: the followed ones, or the most played when there are none (or no
        /// permission). -1 when Spotify does not tell (an error is not worth an exception for a number).
        /// </summary>
        public override async Task<int> Count(MusicKind kind)
        {
            if (kind != MusicKind.Album && kind != MusicKind.Artist && kind != MusicKind.Playlist) return -1;
            FollowAccount();
            if (totals.TryGetValue(kind, out var known) && clock() - known.at < CountTtlMs) return known.n;
            try
            {
                switch (kind)
                {
                    case MusicKind.Album: NoteTotal(kind, await Api("GET", "/me/albums?limit=1&market=from_token").ConfigureAwait(false)); break;
                    case MusicKind.Playlist: NoteTotal(kind, await Api("GET", "/me/playlists?limit=1").ConfigureAwait(false)); break;
                    default:
                        await Token().ConfigureAwait(false); // a renewal tells the granted scopes
                        Dictionary<string, object> followed = null;
                        if (FollowGranted())
                            try { followed = (await Api("GET", "/me/following?type=artist&limit=1").ConfigureAwait(false)).Obj("artists"); }
                            catch (SpotifyException e) when (Absent(e)) { }
                        if (followed != null && followed.Int("total") > 0) NoteTotal(kind, followed);
                        else NoteTotal(kind, await Api("GET", "/me/top/artists?limit=1&time_range=medium_term").ConfigureAwait(false));
                        break;
                }
                return totals.TryGetValue(kind, out var now) ? now.n : -1;
            }
            catch (IOException e)
            {
                Host.Log("spotify count " + kind + ": " + e.Message);
                return -1;
            }
        }

        public override async Task<IReadOnlyList<MusicDevice>> Devices()
        {
            var a = (await Api("GET", "/me/player/devices").ConfigureAwait(false)).Arr("devices");
            // A device without an id (JSON null: a restricted one) cannot be played on or moved to.
            return a.Objects().Where(d => d.StrOrNull("id") != null)
                .Select(d => new MusicDevice(d.Str("id"), d.Str("name"), d.Str("type"), d.Bool("is_active"), d.IntOrNull("volume_percent"))).ToList();
        }

        // ---- where a play without a device goes (Tizen's routing, see the class) ----------------------------------

        /// <summary>The Q60R's Spotify app: <see cref="TvApp"/> until the UI found this TV's.</summary>
        public const string DefaultTvApp = "rJeHak5zRg.Spotify";

        /// <summary>
        /// This TV's Spotify app (its AppControl id; Android: the package com.spotify.tv.android): setting <c>tvApp</c>, which
        /// the UI writes once it found the installed app by its name (Apps.FollowSpotify), so the background service's plays
        /// (API, MCP) start the same app; <see cref="DefaultTvApp"/> while unset. Setting it saves only a change.
        /// </summary>
        public override string TvAppName => "Spotify";

        public override string TvApp
        {
            get { var v = Host == null ? "" : S("tvApp"); return v.Length > 0 ? v : DefaultTvApp; }
            set
            {
                var want = string.IsNullOrEmpty(value) ? null : value;
                if (Host.Setting(Id, "tvApp") as string != want) Host.SetSetting(Id, "tvApp", want);
            }
        }

        /// <summary>
        /// The name this TV's Spotify app registers under, null when unknown (Android's boxName: the box's device name). By
        /// default the TV's own name from its device API (device.name of http://127.0.0.1:8001/api/v2/, which Samsung
        /// prefixes with "[TV] "; <see cref="SameName"/> ignores that); the checks replace it.
        /// </summary>
        public Func<Task<string>> TvName { get; set; }

        volatile string deviceApiName;

        async Task<string> DeviceApiName()
        {
            if (deviceApiName != null) return deviceApiName;
            try
            {
                var r = await Http.Get("http://127.0.0.1:8001/api/v2/", null, 3000).ConfigureAwait(false);
                if (!r.Ok) return null;
                // The answer may carry control characters, which JSON forbids (as SamsungTvPlugin.DeviceIp knows).
                var clean = new StringBuilder();
                foreach (char c in r.Text()) if (c >= 0x20) clean.Append(c);
                return deviceApiName = Json.Parse(clean.ToString()).Obj("device").StrOrNull("name");
            }
            catch (Exception e) when (e is IOException || e is FormatException) { return null; }
        }

        /// <summary>"[TV] Samsung Q60 Series (65)" and "Samsung Q60 Series (65)" are the same name (any case).</summary>
        static bool SameName(string a, string b)
        {
            string Plain(string s) => (s.StartsWith("[TV]") ? s.Substring(4) : s).Trim();
            return a != null && b != null && string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A Swisscom TV box in the account registers as "TV-Box 1" (its Android device name): never this TV's app.</summary>
        static bool LooksLikeBox(MusicDevice d) => d.Name.StartsWith("TV-Box", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// This TV's own Spotify app among [list] (Android's box()): the remembered id; else the TV device with this TV's
        /// name (<see cref="TvName"/>) or the remembered one (the app registers under it, with a new id after a sign-in, an
        /// update or a new account); else, after the app was started, a TV device that was not in [before]. Never a TV box's
        /// app. Remembered when found by anything but the id.
        /// </summary>
        async Task<MusicDevice> Tv(IReadOnlyList<MusicDevice> list, ISet<string> before = null)
        {
            var tvId = S("tvDevice");
            if (tvId.Length > 0 && list.FirstOrDefault(d => d.Id == tvId) is MusicDevice known) return known;
            var candidates = list.Where(d => d.Type.Equals("TV", StringComparison.OrdinalIgnoreCase) && !LooksLikeBox(d)).ToList();
            if (candidates.Count == 0) return null;
            string own = null;
            try { own = TvName != null ? await TvName().ConfigureAwait(false) : null; }
            catch (Exception e) { Host.Log("spotify tv name: " + e.Message); }
            var names = new[] { own, S("tvDeviceName") }.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            var d0 = candidates.FirstOrDefault(d => names.Any(n => SameName(d.Name, n)))
                ?? (before != null ? candidates.FirstOrDefault(d => !before.Contains(d.Id)) : null);
            if (d0 == null) return null;
            Host.Log("spotify: tv device " + d0.Name + "/" + d0.Type);
            Host.EditSettings(Id, st => { st["tvDevice"] = d0.Id; st["tvDeviceName"] = d0.Name; });
            return d0;
        }

        /// <summary>
        /// The device to play on (see the class): this TV's Spotify app, else that app started until it registers (at most
        /// 12 s).
        /// </summary>
        async Task<string> Target()
        {
            var list = await Devices().ConfigureAwait(false);
            var tv = await Tv(list).ConfigureAwait(false);
            if (tv != null) return tv.Id;
            // Not registered (the app does not run, or is signed out): start it; a signed-in app registers within seconds.
            Host.Log("spotify devices before start: " + string.Join(", ", list.Select(d => d.Name + "/" + d.Type)));
            var before = new HashSet<string>(list.Select(d => d.Id));
            Host.LaunchInBackground(TvApp, 0);
            long until = clock() + 12_000;
            while (clock() < until)
            {
                await sleep(800).ConfigureAwait(false);
                list = await Devices().ConfigureAwait(false);
                var fresh = await Tv(list, before).ConfigureAwait(false);
                if (fresh != null)
                {
                    Host.ReturnToNavi();
                    await sleep(600).ConfigureAwait(false); // let it settle before playback starts
                    return fresh.Id;
                }
            }
            Host.Log("spotify: the TV's app did not register: " + string.Join(", ", list.Select(d => d.Name + "/" + d.Type)));
            // Most likely signed out: the app stays in front with its own sign-in, and nothing plays on another device
            // behind the owner's back (the Music page's device choice can pick one).
            throw new IOException(T("spotify.error.tv_app_silent"));
        }

        /// <summary>
        /// A track with an album or playlist as context starts there (playback continues in it); when the context does not
        /// hold the track (a track the person queued), the track plays alone. Albums, playlists and artists play as a whole.
        /// Without [deviceId] see <see cref="Target"/>.
        /// </summary>
        public override async Task Play(MusicItem item, string deviceId = null)
        {
            if (string.IsNullOrEmpty(deviceId)) deviceId = await Target().ConfigureAwait(false);
            var path = "/me/player/play?device_id=" + OAuth.Enc(deviceId);
            var ctx = OffsetContext(item.ContextUri);
            bool single = item.Uri.StartsWith("spotify:track:") || item.Uri.StartsWith("spotify:episode:");
            var alone = new Dictionary<string, object> { ["uris"] = new List<object> { item.Uri } };
            if (single && ctx != null)
            {
                try
                {
                    await Api("PUT", path, new Dictionary<string, object>
                    {
                        ["context_uri"] = ctx, ["offset"] = new Dictionary<string, object> { ["uri"] = item.Uri },
                    }).ConfigureAwait(false);
                }
                catch (SpotifyException e) when (e.Code == 400 || e.Code == 404) { await Api("PUT", path, alone).ConfigureAwait(false); }
            }
            else if (single) await Api("PUT", path, alone).ConfigureAwait(false);
            else await Api("PUT", path, new Dictionary<string, object> { ["context_uri"] = item.Uri }).ConfigureAwait(false);
        }

        public override async Task Control(MusicControl action)
        {
            switch (action)
            {
                case MusicControl.Toggle:
                    await Control((await NowPlaying().ConfigureAwait(false))?.Playing == true ? MusicControl.Pause : MusicControl.Play).ConfigureAwait(false);
                    break;
                case MusicControl.Play: await Api("PUT", "/me/player/play").ConfigureAwait(false); break;
                case MusicControl.Pause: await Api("PUT", "/me/player/pause").ConfigureAwait(false); break;
                case MusicControl.Next: await Api("POST", "/me/player/next").ConfigureAwait(false); break;
                case MusicControl.Previous: await Api("POST", "/me/player/previous").ConfigureAwait(false); break;
            }
        }

        public override Task SetVolume(int percent) => Api("PUT", "/me/player/volume?volume_percent=" + Math.Max(0, Math.Min(100, percent)));

        public override Task Transfer(string deviceId) =>
            Api("PUT", "/me/player", new Dictionary<string, object> { ["device_ids"] = new List<object> { deviceId }, ["play"] = true });

        /// <summary>Android's tools without music_web_player (no Web Playback SDK on the TV, S1). Tizen's MCP has its own music tools today.</summary>
        public override IReadOnlyList<Tool> Tools() => new[]
        {
            new Tool("music_play", "Plays music from Spotify: searches for the term (track, album, playlist, artist) and plays the best match on this TV.",
                new[] { new ToolParam("query", "Search term") }, async a =>
                {
                    var hit = (await Search(a.Str("query")).ConfigureAwait(false)).FirstOrDefault() ?? throw new ToolError("Nothing found.");
                    await Play(hit).ConfigureAwait(false);
                    return (object)("Playing: " + hit.Title + (hit.Subtitle.Length > 0 ? " – " + hit.Subtitle : ""));
                }),
            new Tool("music_control", "Controls Spotify playback.",
                new[] { new ToolParam("action", "Action", options: Enum.GetValues(typeof(MusicControl)).Cast<MusicControl>().Select(c => c.Id()).ToList()) },
                async a =>
                {
                    var c = MusicControls.Of(a.Str("action")) ?? throw new ToolError("Unknown action '" + a.Str("action") + "'.");
                    await Control(c).ConfigureAwait(false);
                    return (object)"ok";
                }),
            new Tool("music_devices", "Lists the Spotify Connect devices of the signed-in account (name, type, active).", null, async _ =>
            {
                var list = await Devices().ConfigureAwait(false);
                return list.Count == 0 ? "No devices. Spotify only reports devices where the app is open and signed in to this account."
                    : (object)string.Join("\n", list.Select(d => d.Name + " (" + d.Type + ")" + (d.Active ? " – active" : "")));
            }),
            new Tool("music_now_playing", "What is playing on Spotify right now?", null, async _ =>
            {
                var np = await NowPlaying().ConfigureAwait(false);
                return np == null ? "Nothing." : (object)(np.Title + " – " + np.Artist + (np.Playing ? "" : " (paused)") + " on " + np.Device);
            }),
        };
    }
}
