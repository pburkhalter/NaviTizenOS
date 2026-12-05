using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Content;
using Navi.Core.Navigation;
using static Navi.Core.Strings;

namespace Navi.Core.Api
{
    public sealed partial class ApiActions
    {
        // ---- home (HomeRepo: the pages' states and actions) ---------------------------------------------------------------

        /// <summary>
        /// Zuhause for other frontends and agents (Android's homeData, ebf7e69: the tiles are gone): Start's weather (config
        /// home.weather, else the home's first weather entity) and the favourites with their current state (the pages'
        /// pushed states, the rest asked), and the scenes.
        /// </summary>
        public async Task<object> HomeData()
        {
            var status = HomeRepo.Status();
            var scenes = HomeRepo.Choice().Scenes;
            string weather = HomeRepo.Weather();
            if (weather == null && status != null)
            {
                try { weather = (await HomeRepo.EntitiesBlocking().ConfigureAwait(false))?.FirstOrDefault(e => e.Kind == DeviceKind.Weather)?.Id; }
                catch (Exception e) { host.Log("home entities: " + PluginRegistry.Scrub(e.Message)); }
            }
            var favs = HomeRepo.Favorites();
            var ids = (weather != null ? new[] { weather } : new string[0]).Concat(favs).Distinct().ToList();
            var states = status == null ? new Dictionary<string, EntityState>()
                : await HomeRepo.StatesBlocking(ids).ConfigureAwait(false);
            // The names as the pages show them: the state's, else the home's own name for the entity (no cache of the pages here).
            var home = PluginRegistry.Home();
            Dictionary<string, object> Entity(string id)
            {
                states.TryGetValue(id, out var st);
                var label = !string.IsNullOrWhiteSpace(st?.Name) ? st.Name : home?.FallbackName(id) ?? id;
                return O(("entity", id), ("label", label), ("display", st?.Display ?? ""), ("active", st?.Active ?? false),
                    ("available", st?.Available ?? false), ("canActivate", HomeRepo.CanActivate(id)));
            }
            object weatherJson = null;
            if (weather != null)
            {
                var w = Entity(weather);
                if (states.TryGetValue(weather, out var ws) && ws?.Value != null) w["value"] = ws.Value;
                weatherJson = w;
            }
            bool ready = status?.Ready == true;
            var o = O(("ready", ready), ("weather", weatherJson),
                ("favorites", favs.Select(id => (object)Entity(id)).ToList()),
                ("scenes", scenes.Select(s => (object)O(("label", s.Label), ("icon", s.Icon))).ToList()));
            // Tizen: why it is not ready, for a frontend that shows it (the home's status).
            if (!ready && status != null) o["message"] = T("home.not_set_up", status.Text);
            return o;
        }

        /// <summary>Switches an entity like OK on its control: the pages show the change at once (<see cref="HomeRepo.ToggleBlocking"/>).</summary>
        public async Task<string> HomeActivate(string entity)
        {
            if (string.IsNullOrWhiteSpace(entity)) throw new ActionError("entity missing");
            if (HomeRepo.Status() == null) throw new ActionError("No home plugin active.");
            if (!await HomeRepo.ToggleBlocking(entity.Trim()).ConfigureAwait(false)) throw new ActionError(entity.Trim() + " cannot be switched.");
            return "ok";
        }

        /// <summary>A scene of Zuhause by its label (any case) or entity (config home.scenes).</summary>
        public async Task<string> HomeScene(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ActionError("name missing");
            if (HomeRepo.Status() == null) throw new ActionError("No home plugin active.");
            var q = name.Trim().ToLowerInvariant();
            var scenes = HomeRepo.Choice().Scenes;
            var scene = scenes.FirstOrDefault(s => s.Label.ToLowerInvariant() == q || s.Entity.ToLowerInvariant() == q)
                ?? throw new ActionError("No scene '" + name + "'. Scenes: " + string.Join(", ", scenes.Select(s => s.Label)));
            if (!await HomeRepo.RunBlocking(scene).ConfigureAwait(false)) throw new ActionError("No home plugin active.");
            return scene.Label + " triggered.";
        }

        /// <summary>Entity states as the Zuhause page shows them.</summary>
        public async Task<object> HomeState(string entities)
        {
            var ids = (entities ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Take(30).ToList();
            if (ids.Count == 0) throw new ActionError("entities missing");
            if (PluginRegistry.Home() == null) throw new ActionError("No home plugin active.");
            var o = new Dictionary<string, object>();
            foreach (var kv in await HomeRepo.StatesBlocking(ids).ConfigureAwait(false)) o[kv.Key] = kv.Value.Display;
            return o;
        }

        // ---- music (MusicRepo: the one rule over every ready service) ----------------------------------------------------

        static Dictionary<string, object> DeviceJson(MusicDevice d) => O(("id", d.Id), ("name", d.Name), ("type", d.Type), ("active", d.Active));

        static async Task<List<object>> DevicesOf(IMusicService m)
        {
            try { return (await m.Devices().ConfigureAwait(false)).Select(d => (object)DeviceJson(d)).ToList(); }
            catch { return new List<object>(); }
        }

        /// <summary>
        /// Music: now playing, shelves with covers and the Connect devices, of the service that plays (MusicRepo's rule over
        /// every ready service), else the first ready one.
        /// </summary>
        public async Task<object> MusicData(bool shelves)
        {
            var now = await MusicRepo.NowBlocking().ConfigureAwait(false);
            var m = MusicRepo.Service(now?.Service.Id);
            if (m == null)
            {
                var off = O(("ready", false));
                var toConnect = MusicRepo.ToConnect();
                if (toConnect != null) off["status"] = toConnect.Text;
                return off;
            }
            var o = O(("ready", true), ("service", m.Name));
            var n = now?.Np;
            if (n != null)
                o["nowPlaying"] = O(("title", n.Title), ("artist", n.Artist), ("image", n.ImageUrl ?? ""), ("playing", n.Playing), ("progressMs", n.ProgressMs),
                    ("durationMs", n.DurationMs), ("device", n.Device ?? ""), ("deviceId", n.DeviceId ?? ""));
            // A failure is said in the UI language (a frontend shows it), and the lists stay empty (Android's).
            void Failed(string what, Exception e)
            {
                host.Log("music " + what + ": " + PluginRegistry.Scrub(e.GetBaseException().Message));
                o["error"] = Net.Errors.Text(e);
            }
            if (shelves)
            {
                IReadOnlyList<MusicShelf> list;
                try { list = await m.Shelves().ConfigureAwait(false); }
                catch (Exception e) { Failed("shelves", e); list = new MusicShelf[0]; }
                o["shelves"] = list.Select(sh => (object)O(("title", sh.Title), ("items", sh.Items.Select(it => (object)O(("id", it.Id),
                    ("title", it.Title), ("subtitle", it.Subtitle), ("image", it.ImageUrl ?? ""), ("uri", it.Uri), ("context", it.ContextUri ?? ""))).ToList()))).ToList();
            }
            try { o["devices"] = (await m.Devices().ConfigureAwait(false)).Select(d => (object)DeviceJson(d)).ToList(); }
            catch (Exception e) { Failed("devices", e); o["devices"] = new List<object>(); }
            return o;
        }

        /// <summary>Only the Connect devices (cheap; for clients that wait for a device to appear).</summary>
        public async Task<object> MusicDevices()
        {
            var m = MusicRepo.Service();
            return O(("devices", m == null ? new List<object>() : await DevicesOf(m).ConfigureAwait(false)));
        }

        /// <summary>Plays an item; <c>service</c> (a music plugin's id) picks the service, else the one playing or the first ready.</summary>
        public async Task<string> MusicPlay(MusicArgs a)
        {
            var m = MusicRepo.Service(a.Service) ?? throw new ActionError("No music service active.");
            await m.Play(a.Item, a.Device).ConfigureAwait(false);
            return "Playing: " + (a.Item.Title.Length > 0 ? a.Item.Title : a.Item.Uri);
        }

        static readonly string[] MusicActions = { "toggle", "play", "pause", "next", "previous" };

        /// <summary>Controls the service that plays (<see cref="MusicRepo.Service"/>), or [service] (a music plugin's id) when given.</summary>
        public async Task<string> MusicControl(string action, string service = null)
        {
            var a = (action ?? "").Trim().ToLowerInvariant();
            if (!(MusicControls.Of(a) is Core.MusicControl c)) throw new ActionError("Unknown action '" + action + "'. Possible: " + string.Join(", ", MusicActions));
            var m = MusicRepo.Service(service) ?? throw new ActionError("No music service active.");
            await m.Control(c).ConfigureAwait(false);
            return "ok";
        }

        /// <summary>Moves playback to [device], on the service that plays or [service] when given.</summary>
        public async Task<string> MusicTransfer(string device, string service = null)
        {
            if (string.IsNullOrWhiteSpace(device)) throw new ActionError("device missing");
            var m = MusicRepo.Service(service) ?? throw new ActionError("No music service active.");
            await m.Transfer(device.Trim()).ConfigureAwait(false);
            return "ok";
        }

        static IMusicService Music => MusicRepo.Service() ?? throw new ActionError("No music service active.");

        /// <summary>Tool music_play: searches and plays the best match.</summary>
        public async Task<object> MusicPlayQuery(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) throw new ActionError("query missing");
            var m = Music;
            var hit = (await m.Search(query.Trim()).ConfigureAwait(false)).FirstOrDefault() ?? throw new ActionError("Nothing found.");
            await m.Play(hit, null).ConfigureAwait(false);
            return "Playing: " + hit.Title + (hit.Subtitle.Length > 0 ? " – " + hit.Subtitle : "");
        }

        public async Task<object> MusicNowPlaying()
        {
            var n = (await MusicRepo.NowBlocking().ConfigureAwait(false))?.Np;
            return n == null ? "Nothing." : n.Title + " – " + n.Artist + (n.Playing ? "" : " (paused)") + (!string.IsNullOrEmpty(n.Device) ? " on " + n.Device : "");
        }

        public async Task<object> MusicDevicesText()
        {
            var m = Music;
            var list = await m.Devices().ConfigureAwait(false);
            return list.Count == 0 ? "No devices. Spotify only reports devices where the app is open and signed in to this account."
                : string.Join("\n", list.Select(d => d.Name + " (" + d.Type + ")" + (d.Active ? " – active" : "")));
        }

        // ---- games (GamesRepo: the pages' data, the accounts asked at most every 5 minutes) -------------------------------

        /// <summary>
        /// Recently played on the account(s) of an external source (e.g. "ps5"; every account without [source]), newest first,
        /// with what runs now; a hint in the UI language for an account that is not connected.
        /// </summary>
        public async Task<object> GamesRecent(string source)
        {
            var src = string.IsNullOrWhiteSpace(source) ? null : source.Trim().ToLowerInvariant();
            var o = new Dictionary<string, object>();
            var list = new List<object>();
            foreach (var g in await GamesRepo.PlayedBlocking(src).ConfigureAwait(false))
            {
                // Shown by remote frontends: in the UI language.
                if (!g.Ready) { o["hint"] = T("games.not_connected", g.Name); continue; }
                if (g.Playing != null) list.Add(O(("name", g.Playing.Name), ("image", g.Playing.ImageUrl ?? ""), ("playing", true)));
                foreach (var t in g.Recent)
                    list.Add(O(("name", t.Name), ("image", t.ImageUrl ?? ""), ("lastPlayed", t.LastPlayed ?? 0), ("minutes", t.PlayMinutes ?? -1), ("playing", false)));
                if (g.Error != null) o["error"] = PluginRegistry.Scrub(g.Error);
            }
            o["titles"] = list;
            return o;
        }

        // ---- live TV (channels from a live TV plugin: Swisscom TV's app on the TV, the demo's with ui.demo; else a source) ---

        /// <summary>Why there are no channels here: its plugin is not ready (with its reason), or there is none.</summary>
        static ActionError NoLiveTv() => new ActionError(PluginRegistry.LiveTv() is ILiveTv lt
            ? "No live TV channels: " + lt.Name + " is not ready (" + lt.Status().Text + ")."
            : "No live TV channels on this TV: its live TV is a source (navi_tv_source with target \"live\", or navi_tv_live).");

        static ILiveTv LiveTv => LiveTvRepo.Plugin() ?? throw NoLiveTv();

        /// <summary>
        /// Live TV programme guide for remote frontends and agents: the channels shown in Navi with their broadcasts
        /// overlapping [from] … [from] + [hours] (epoch ms, UTC). Stable format, see docs/api.md.
        /// </summary>
        public async Task<object> TvGuide(long? from, int? hours)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long f = Math.Max(now - 24 * 3600_000L, Math.Min(now + 7 * 24 * 3600_000L, from ?? now));
            int h = Math.Max(1, Math.Min(6, hours ?? 3));
            long to = f + h * 3600_000L;
            var g = await LiveTvRepo.GuideBlocking(f, to).ConfigureAwait(false) ?? throw NoLiveTv();
            var outp = O(("from", f), ("to", to));
            // The channel watched last (frontends start their guide there); absent when unknown (Android 1f2ae65).
            var last = await LiveTvRepo.LastBlocking().ConfigureAwait(false);
            if (last != null) outp["last"] = last;
            outp["channels"] = g.Channels.Select(c =>
            {
                var o = O(("id", c.Id), ("number", c.Number), ("name", c.Name));
                // Only addresses a remote client can load.
                var logo = LiveTvRepo.Logo(c);
                if (logo != null && logo.StartsWith("http", StringComparison.Ordinal)) o["logo"] = logo;
                o["programs"] = (g.Guide.TryGetValue(c.Id, out var list) ? list : new TvProgram[0]).Select(p =>
                {
                    var po = O(("title", p.Title), ("start", p.Start), ("end", p.End));
                    if (p.Subtitle != null) po["subtitle"] = p.Subtitle;
                    if (p.Id != null) po["id"] = p.Id;
                    return (object)po;
                }).ToList();
                return (object)o;
            }).ToList();
            return outp;
        }

        static string Iso(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        /// <summary>Tool navi_tv_channels: number, name, id, now/next with ISO times.</summary>
        public async Task<object> TvChannels()
        {
            var lt = LiveTv;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var channels = await lt.Channels().ConfigureAwait(false);
            var nn = await lt.NowNext(channels.Select(c => c.Id).ToList()).ConfigureAwait(false);
            var last = await LiveTvRepo.LastBlocking().ConfigureAwait(false);
            return channels.Select(c =>
            {
                var o = O(("number", c.Number), ("name", c.Name), ("id", c.Id));
                if (c.Id == last) o["last"] = true;
                nn.TryGetValue(c.Id, out var n);
                var cur = n?.At(now);
                if (cur != null) o["now"] = O(("title", cur.Title), ("start", Iso(cur.Start)), ("end", Iso(cur.End)));
                if (n?.Next != null && n.Next != cur) o["next"] = O(("title", n.Next.Title), ("start", Iso(n.Next.Start)));
                return (object)o;
            }).ToList();
        }

        /// <summary>
        /// Tool navi_tv_channel: a name, a lineup number or "id:&lt;id&gt;" of the live TV plugin's lineup. Tizen: the channel
        /// opens in the operator's app (Wingo/blue TV: the running broadcast's page; a running app comes up as it was).
        /// </summary>
        public async Task<object> TvChannel(string channel)
        {
            var q = (channel ?? "").Trim();
            if (q.Length == 0) throw new ActionError("channel missing");
            var lt = LiveTv;
            var list = await lt.Channels().ConfigureAwait(false);
            var lq = q.ToLowerInvariant();
            var c = lq.StartsWith("id:", StringComparison.Ordinal) ? list.FirstOrDefault(x => x.Id == q.Substring(3))
                : list.FirstOrDefault(x => x.Name.ToLowerInvariant() == lq) ?? list.FirstOrDefault(x => int.TryParse(q, out var n) && x.Number == n)
                ?? list.FirstOrDefault(x => x.Name.ToLowerInvariant().Contains(lq));
            if (c == null) throw new ActionError("No channel '" + q + "'. Channels: " + string.Join(", ", list.Select(x => x.Number + " " + x.Name)));
            await lt.Play(c, null).ConfigureAwait(false);
            AfterSwitch();
            return "Playing " + c.Name + (c.Number > 0 ? " (" + c.Number + ")" : "") + ".";
        }

        /// <summary>
        /// Tool navi_tv_live: "live" (the default) opens the operator's TV app as it was — on a TV the only action (Android's
        /// guide, next, previous, recordings, home are the box's). Tizen without a live TV plugin: the TV goes to the first
        /// live source (the TV box: Anynet+ wakes it), like Ansehen's Live-TV tile.
        /// </summary>
        public async Task<object> TvLive(string action)
        {
            var a = string.IsNullOrWhiteSpace(action) ? "live" : action.Trim().ToLowerInvariant();
            if (a != "live") throw new ActionError("Only 'live' on this TV.");
            var lt = LiveTvRepo.Plugin();
            if (lt == null)
            {
                var src = PluginRegistry.Config.LiveSources().FirstOrDefault() ?? throw new ActionError("No live TV on this TV: no source of category live.");
                return await TvSource(src.Id).ConfigureAwait(false);
            }
            await lt.ResumeLive().ConfigureAwait(false);
            AfterSwitch();
            return "Live TV: live.";
        }
    }
}
