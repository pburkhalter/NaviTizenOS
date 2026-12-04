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
    /// <summary>
    /// What the API can do on a Samsung TV, shared by REST and the MCP tools (the port of Android's api/Actions.kt where
    /// the feature exists here). Data and actions of the pages' areas (home, music, games, live TV, the media library) go
    /// through the same <c>Content/</c> repositories as the pages (their blocking variants, awaited on the API's threads),
    /// so the service shares their caches and rules, and the demo with ui.demo; plugin status and setup, TV keys and
    /// sources use <see cref="PluginRegistry"/>, the TV's power and volume <see cref="TvControl"/>. Messages and errors are English (agents and scripts read them); fields a frontend shows (plugin status,
    /// tile states, hints) and the library's and play's 404s are in the UI language. All calls run on the API's connection
    /// threads, never on a UI thread.
    ///
    /// What needs the screen goes to the UI app, another process (<see cref="IApiHost"/>): a page, Start, playback while
    /// Navi is not in front raise it (AppControl, no answer: Android's startActivity); keys, the player and playback while
    /// Navi is in front are requests the UI answers (<see cref="IApiHost.Ask"/>: Android's main-thread calls).
    /// </summary>
    public sealed partial class ApiActions
    {
        readonly IApiHost host;
        public ApiActions(IApiHost host) { this.host = host; }

        /// <summary>
        /// Where navigate can go: every destination of the navigation model (pages and Ansehen's sections such as "series",
        /// Android's docs/navigation.md) and the subpage "phone" (the QR code for the phone page); plus <c>setup:&lt;plugin&gt;</c>.
        /// Android's "share" (the APK for another box) has no counterpart on a TV.
        /// </summary>
        public static readonly IReadOnlyList<string> Screens = Nav.Keys.Concat(new[] { Routes.Phone }).ToList();

        /// <summary>The settings' categories (navigate with screen settings), in the model's order.</summary>
        public static IReadOnlyList<string> Categories => Settings.SettingsModel.Ids;

        /// <summary>At most this many clients (paired or minted).</summary>
        public const int MaxClients = 50;

        /// <summary>Between two keys of <c>POST /keys</c>: the page settles like after a real press.</summary>
        const int KeyGapMs = 200;
        /// <summary>
        /// After the key "menu": how long the next keys wait for Start in front (Android 2 s; a TV's cold start of Navi takes
        /// up to 2 s, measured on the Q60R).
        /// </summary>
        const int FrontWaitMs = 4000;
        /// <summary><c>GET /state</c> waits at most this long for the player's live state, else it answers ui.json's.</summary>
        const int StateWaitMs = 1500;

        /// <summary>The UI's refusal of a key while another app has the screen (409).</summary>
        public const string NotInFront = "Navi is not in front (another app has the screen): keys go only to Navi.";
        /// <summary>The UI's refusal of a player command while none plays (409).</summary>
        public const string NoVideo = "No video plays in Navi's player.";
        /// <summary>
        /// Tizen: no other speed than 1× (docs/research/player-tizen.md § 9: the TV accepts a rate, nobody sees or hears it
        /// faster); the menu offers no Geschwindigkeit either.
        /// </summary>
        public const string NoSpeed = "Samsung TVs play Navi's videos only at normal speed (1×).";

        static Dictionary<string, object> O(params (string k, object v)[] kv)
        {
            var d = new Dictionary<string, object>();
            foreach (var (k, v) in kv) d[k] = v;
            return d;
        }

        static Dictionary<string, string> A(params (string k, string v)[] kv)
        {
            var d = new Dictionary<string, string>();
            foreach (var (k, v) in kv) if (v != null) d[k] = v;
            return d;
        }

        // ---- Navi ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// <c>GET /state</c>: what Navi shows (ui.json; the player live from the UI while one plays), the TV (at most 5 s old,
        /// waited for at most 1.5 s) and every plugin's status.
        /// </summary>
        public async Task<object> State()
        {
            var tv = TvControl.State(maxAgeMs: 5000, waitMs: 1500);
            var ui = host.UiState();
            var player = await PlayerBrief(ui).ConfigureAwait(false);
            var plugins = new Dictionary<string, object>();
            foreach (var p in PluginRegistry.All)
            {
                var st = p.Status();
                plugins[p.Id] = O(("name", p.Name), ("ready", st.Ready), ("status", st.Text));
            }
            object Shown(string v) => ui.Running && v.Length > 0 ? v : null;
            return O(("visible", ui.Visible), ("running", ui.Running), ("screen", Shown(ui.Screen)),
                ("focused", ui.Visible && ui.Focused.Length > 0 ? (object)ui.Focused : null), ("player", player),
                ("tv", TvJson(await tv.ConfigureAwait(false))), ("version", host.Version), ("platform", "tizen"), ("plugins", plugins));
        }

        /// <summary>The player's short state: live from the UI while ui.json says one plays, else what ui.json holds.</summary>
        async Task<object> PlayerBrief(UiState ui)
        {
            if (!ui.Running || ui.Player == null) return O(("active", false));
            try
            {
                var r = await host.Ask("player", A(("brief", "true")), StateWaitMs).ConfigureAwait(false);
                if (r != null && r.Ok && r.Data != null) return Json.Parse(r.Data);
            }
            catch (ApiError) { }
            return ui.Player;
        }

        /// <summary>
        /// <c>POST /navigate</c> (docs/api.md → Navigation): a screen (with a view of the pages or a settings category), a
        /// library item's details page, Back like the remote, or Start like the Menu key on the Android box.
        /// </summary>
        public async Task<string> Navigate(NavigateArgs a)
        {
            if (a.Back) { await Keys(new[] { new RemoteKey("back", "XF86Back") }).ConfigureAwait(false); return "Back."; }
            if (a.Home) { MenuKey(); return "Navi shows Start."; }
            if (a.ItemId != null)
            {
                if (a.Screen == Routes.Omni) return (await Omni(new OmniArgs(null, null, a.ItemId, false)).ConfigureAwait(false)).Str("message");
                var lib = ReadyLibrary();
                var item = (await Details(lib, a.ItemId).ConfigureAwait(false))?.Item ?? throw new ApiError(404, T("api.play.unknown_item"));
                return OpenItem(item);
            }
            return Open(a.Screen ?? Nav.Start, view: a.View, category: a.Category);
        }

        /// <summary>
        /// Brings Navi to the front on [screen] (it starts when it does not run) with a [view] of the page, a settings
        /// [category] or a library [item]'s details. 400 for a screen that is none or not available on this TV.
        /// </summary>
        public string Open(string screen, string view = null, string category = null, string item = null)
        {
            var s = (screen ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) s = Nav.Start;
            bool setup = Routes.Parse(s) is Routes.Route.Setup r && PluginRegistry.Get(r.PluginId)?.HasSetup == true;
            if (!Screens.Contains(s) && !setup) throw new ActionError("Unknown screen '" + screen + "'. Possible: " + string.Join(", ", Screens) + ", setup:<plugin>");
            var d = Nav.Get(s);
            if (d != null && !Nav.Available(d, PluginRegistry.Config)) throw new ActionError("'" + s + "' is not available on this TV (no plugin for it, or hidden).");
            host.Ui("open", A(("screen", s), ("view", view), ("category", category), ("item", item)));
            return "Navi shows '" + s + "'.";
        }

        /// <summary>Ansehen with [item]'s details page (a movie's details, a series' or an episode's series' episodes).</summary>
        string OpenItem(MediaItem item)
        {
            Open(Nav.Watch, item: item.Id);
            return "Navi shows the details of '" + item.Title + "'.";
        }

        /// <summary>
        /// Navi to Start with nothing selected, like the Menu key on the Android box (the player, if any, ends; also from
        /// the setup wizard, as Android's API does).
        /// </summary>
        void MenuKey() => host.Ui("home", null);

        /// <summary>
        /// The fairy's bubble on the TV. Only while Navi is in front: Samsung TVs have no overlays over other apps. With
        /// [front] Navi is opened first; otherwise the answer says it is not in front (409) and nothing is shown.
        /// </summary>
        public string FairySay(string text, int seconds, bool front)
        {
            var t = (text ?? "").Trim();
            if (t.Length == 0) throw new ActionError("text missing");
            if (t.Length > 200) t = t.Substring(0, 200);
            seconds = Math.Max(ApiArgs.MinSaySeconds, Math.Min(ApiArgs.MaxSaySeconds, seconds));
            var args = new Dictionary<string, string> { ["text"] = t, ["seconds"] = seconds.ToString(CultureInfo.InvariantCulture) };
            var ui = host.UiState();
            if (ui.Visible)
            {
                if (!host.Notify("say", args)) host.Ui("say", args);
                return "Navi says: " + t;
            }
            if (!front)
                throw new ActionError("Navi is not in front on the TV (" + (ui.Running ? "another app or input is shown" : "Navi is not running") +
                    "); the message was not shown. Send \"front\": true to open Navi first.", 409);
            host.Ui("say", args);
            return "Navi was opened and says: " + t;
        }

        // ---- apps -----------------------------------------------------------------------------------------------------

        /// <summary>The Apps page's lists (<see cref="AppsRepo.ListsOf"/>) over the TV's apps.</summary>
        async Task<(AppsRepo.Lists lists, IReadOnlyList<AppInfo> all)> AppLists()
        {
            var all = await host.Apps().ConfigureAwait(false);
            return (AppsRepo.ListsOf(all.Select(a => new AppItem(a.Id, a.Label)).ToList()), all);
        }

        /// <summary>
        /// The TV's apps: the Apps page's first, in its order (`page`: true), then its hidden ones (`hidden`: true), then any
        /// other (Android 1f2ae65).
        /// </summary>
        public async Task<object> ListApps()
        {
            var (lists, all) = await AppLists().ConfigureAwait(false);
            var seen = new HashSet<string>();
            var outp = new List<object>();
            foreach (var a in lists.Shown) if (seen.Add(a.Id)) outp.Add(O(("package", a.Id), ("label", a.Label), ("page", true)));
            foreach (var a in lists.Hidden) if (seen.Add(a.Id)) outp.Add(O(("package", a.Id), ("label", a.Label), ("page", false), ("hidden", true)));
            foreach (var a in all) if (seen.Add(a.Id)) outp.Add(O(("package", a.Id), ("label", a.Label), ("page", false)));
            return outp;
        }

        /// <summary>By app id, exact label or a part of the label (case-insensitive); the Apps page's names first („Live-TV“).</summary>
        public async Task<string> LaunchApp(string query)
        {
            var q = (query ?? "").Trim().ToLowerInvariant();
            if (q.Length == 0) throw new ActionError("app missing");
            var (lists, installed) = await AppLists().ConfigureAwait(false);
            var all = lists.Shown.Concat(lists.Hidden).Concat(installed.Select(a => new AppItem(a.Id, a.Label))).ToList();
            var hit = all.FirstOrDefault(a => a.Id.ToLowerInvariant() == q) ?? all.FirstOrDefault(a => a.Label.ToLowerInvariant() == q)
                ?? all.FirstOrDefault(a => a.Label.ToLowerInvariant().Contains(q));
            if (hit == null) throw new ActionError("No app '" + query + "' found.");
            host.Launch(hit.Id);
            AppsRepo.Launched(hit.Id);
            return hit.Label + " started.";
        }

        // ---- TV inputs and keys -----------------------------------------------------------------------------------------

        /// <summary>
        /// "box" (the first live source: Tizen's live TV; <see cref="TvRouting.BoxNames"/>), an external source, HDMI1…HDMI4
        /// or TV, through this TV's routing. Android's order and texts: the box's names, a source's id, name or short name,
        /// a part of a source's name (3 letters or more: a voice assistant says "PlayStation" for "PlayStation 5"), an
        /// input; anything else is a 400 that lists what there is. [target] is non-empty (<see cref="ApiArgs.TvSource"/>).
        /// </summary>
        public async Task<string> TvSource(string target)
        {
            var t = (target ?? "").Trim();
            if (t.Length == 0) throw new ActionError("target missing");
            var lt = t.ToLowerInvariant();
            var sources = PluginRegistry.Config.Sources();
            string route, name;
            ExternalSource src = null;
            if (TvRouting.BoxNames.Contains(lt))
            {
                var box = PluginRegistry.Config.LiveSources().FirstOrDefault() ?? throw new ActionError(T("sources.box_unknown"), 409);
                route = box.Id;
                name = box.Name;
            }
            else if ((src = sources.FirstOrDefault(s => s.Id == lt || s.Name.ToLowerInvariant() == lt || s.Short.ToLowerInvariant() == lt)
                ?? (lt.Length >= 3 ? sources.FirstOrDefault(s => s.Name.ToLowerInvariant().Contains(lt)) : null)) != null)
            { route = src.Id; name = src.Name; }
            else if (TvRouting.IsInput(lt)) { route = lt; name = lt.Replace(" ", "").ToUpperInvariant(); }
            else throw new ActionError("No source '" + t + "'. Possible: box, " + string.Join(", ", sources.Where(s => s.Enabled).Select(s => s.Id)) + ", HDMI1-4, TV");
            try { await PluginRegistry.Router().Show(route).ConfigureAwait(false); }
            // A source whose input is not known yet (woken first): its hint, a 400 like Android's ("<name>: <hint>"), not a 502.
            catch (IOException e) when (src != null && src.Source.Length == 0) { throw new ActionError(e.Message); }
            AfterSwitch();
            return "The TV shows " + name + ".";
        }

        /// <summary>Navi in front covers the new input: it steps aside (lowers its window) without coming to the front.</summary>
        void AfterSwitch()
        {
            try { if (host.UiState().Visible) host.Notify("input", new Dictionary<string, string>()); } catch { }
        }

        /// <summary>The TV's own keys, checked by <see cref="ApiArgs.TvKeyList"/> (REST and the tv_key tool).</summary>
        public async Task<string> TvKeys(IReadOnlyList<string> keys)
        {
            var list = ApiArgs.TvKeyList(keys).ToArray();
            var tv = PluginRegistry.Tv() ?? throw new ActionError("No TV plugin active.");
            if (!tv.Status().Ready) throw new ActionError(tv.Name + ": " + tv.Status().Text);
            await tv.Keys(list).ConfigureAwait(false);
            return "Keys sent: " + string.Join(", ", list);
        }

        public async Task<string> TvInput(string input)
        {
            var i = (input ?? "").Replace(" ", "").ToUpperInvariant();
            var src = PluginRegistry.Sources().FirstOrDefault() ?? throw new ActionError("No TV plugin active.");
            if (!src.Sources().Any(s => s.Id == i)) throw new ActionError("Input: " + string.Join(", ", src.Sources().Select(s => s.Id)));
            await src.Activate(i).ConfigureAwait(false);
            AfterSwitch();
            return "TV switched to " + i + ".";
        }

        public async Task<object> TvState()
        {
            var src = PluginRegistry.Sources().FirstOrDefault() ?? throw new ActionError("No TV plugin active.");
            return O(("input", await src.Current().ConfigureAwait(false)));
        }

        /// <summary>
        /// <c>GET /tv/state</c>: the TV's power, input, volume and mute through the TV plugin (<see cref="TvControl"/>), an
        /// answer at most [maxAgeMs] old (0 = ask the TV now).
        /// </summary>
        public async Task<object> TvState(long maxAgeMs) => TvJson(await TvControl.State(maxAgeMs, waitMs: 9000).ConfigureAwait(false));

        public Task<string> TvPower(bool on) => Tv(() => TvControl.Power(on));

        public Task<string> TvVolume(VolumeArgs v) => Tv(() => v.Level != null ? TvControl.SetVolume(v.Level.Value)
            : v.Step != null ? TvControl.StepVolume(v.Step.Value) : TvControl.SetMuted(v.Muted == true));

        static Dictionary<string, object> TvJson(TvState s) => O(("power", s.Power), ("input", s.Input), ("volume", s.Volume), ("muted", s.Muted));

        /// <summary>What the TV plugin cannot do (none paired, a call it lacks) is 409; a TV that refused or did not answer 502.</summary>
        static async Task<string> Tv(Func<Task<string>> call)
        {
            try { return await call().ConfigureAwait(false); }
            catch (TvControl.Unavailable e) { throw new ApiError(409, e.Message); }
        }

        // ---- media and the player (docs/api.md → Playback, Player) ------------------------------------------------------

        /// <summary>
        /// <c>POST /play</c>: finds what to play (a search's first hit, an item, the first "Weiterschauen" item, a series'
        /// next-up episode; a series found by search or id plays its next-up episode) and plays it in Navi's player, at the
        /// saved position without the resume question unless [PlayArgs.FromStart]. Navi in front takes it at once (its
        /// answer comes back); otherwise Navi is raised with it (it starts when it does not run). What is not found is a 404
        /// in the UI language (a voice assistant may say it). Answers <c>{ok, title, itemId, message}</c>.
        /// </summary>
        public async Task<object> Play(PlayArgs a)
        {
            var lib = ReadyLibrary();
            MediaItem item;
            switch (a.Target)
            {
                case PlayTarget.Query q:
                    item = (await lib.Search(q.Text).ConfigureAwait(false)).FirstOrDefault() ?? throw new ApiError(404, T("api.play.not_found", q.Text));
                    break;
                case PlayTarget.Item i:
                    item = (await Details(lib, i.Id).ConfigureAwait(false))?.Item ?? throw new ApiError(404, T("api.play.unknown_item"));
                    break;
                case PlayTarget.SeriesNext sn:
                {
                    var hits = (await lib.Search(sn.Series, 10).ConfigureAwait(false)).Where(x => x.Kind == MediaKind.Series).ToList();
                    item = hits.FirstOrDefault(x => string.Equals(x.Title, sn.Series, StringComparison.OrdinalIgnoreCase)) ?? hits.FirstOrDefault()
                        ?? throw new ApiError(404, T("api.play.no_series", sn.Series));
                    break;
                }
                default:
                    item = (await lib.ContinueWatching(1).ConfigureAwait(false)).FirstOrDefault() ?? throw new ApiError(404, T("api.play.no_continue"));
                    break;
            }
            // A series does not play itself: its next-up episode does.
            if (item.Kind == MediaKind.Series) item = await lib.NextUp(item.Id).ConfigureAwait(false) ?? throw new ApiError(404, T("api.play.no_next", item.Title));
            var title = TitleOf(item);
            // Tizen: no library app takes an item (the Jellyfin app of a Samsung TV reads no launch argument), so "details"
            // are Navi's own page, and a library that does not stream to Navi plays nowhere.
            if (!a.AutoPlay) return O(("ok", true), ("title", title), ("itemId", item.Id), ("message", OpenItem(item)));
            if (!lib.CanStream) throw new ApiError(409, lib.Name + " does not stream to Navi's player on this TV.");
            var args = A(("item", item.Id), ("start", a.FromStart ? "0" : null),
                ("audio", Player.PlayerRemote.Extra(a.Audio)), ("subtitle", Player.PlayerRemote.Extra(a.Subtitle)));
            var reply = host.UiState().Visible ? await host.Ask("play", args).ConfigureAwait(false) : null;
            if (reply != null) reply.MessageOrThrow();
            else host.Ui("play", args);
            return O(("ok", true), ("title", title), ("itemId", item.Id), ("message", "Playing '" + title + "'."));
        }

        /// <summary>[id]'s details; null for an unknown one (a library refuses an id that is not one of its own: Jellyfin's 32 hex digits).</summary>
        static async Task<MediaDetails> Details(IMediaLibrary lib, string id)
        {
            try { return await lib.Details(id).ConfigureAwait(false); }
            catch (ArgumentException) { return null; }
        }

        /// <summary>"Slow Horses S2E3 · Name" for an episode, else the title.</summary>
        static string TitleOf(MediaItem i)
        {
            var series = i.SeriesName;
            if (i.Kind != MediaKind.Episode || string.IsNullOrEmpty(series)) return i.Title;
            var num = i.SeasonNumber > 0 && i.EpisodeNumber > 0 ? " S" + i.SeasonNumber + "E" + i.EpisodeNumber : "";
            return series + num + " · " + i.Name;
        }

        /// <summary><c>GET /player</c>: the player's state (<see cref="Player.PlayerRemote.State"/>), or <c>{"active":false}</c> when none plays.</summary>
        public async Task<object> PlayerState()
        {
            var r = host.UiState().Running ? await host.Ask("player", null).ConfigureAwait(false) : null;
            return r?.DataOrThrow() ?? O(("active", false));
        }

        /// <summary>
        /// <c>POST /player</c> [body] (checked by <see cref="ApiArgs.Player"/>, run by the player's
        /// <see cref="Player.PlayerRemote"/> in the UI): 409 when no player plays (or it cannot now), 404 for a track it
        /// does not have. Tizen: a speed but 1× is 409 (<see cref="NoSpeed"/>).
        /// </summary>
        public async Task<string> PlayerControl(Dictionary<string, object> body)
        {
            var c = ApiArgs.Player(body);
            if (c is PlayerCommand.Speed sp && sp.Value != 1f)
            {
                if (!(await PlayerState().ConfigureAwait(false)).Bool("active")) throw new ApiError(409, NoVideo);
                throw new ApiError(409, NoSpeed);
            }
            var r = host.UiState().Running ? await host.Ask("player", A(("body", Json.Write(body)))).ConfigureAwait(false) : null;
            return (r ?? throw new ApiError(409, NoVideo)).MessageOrThrow();
        }

        // ---- keys (docs/api.md → Keys) ----------------------------------------------------------------------------------

        /// <summary>
        /// <c>POST /keys</c>: each key pressed and released in Navi like the remote (focus moves, Back, the player's keys),
        /// <see cref="KeyGapMs"/> apart; "menu" is Navi's Start like the Menu key on the Android box (a Samsung remote has
        /// none for Navi), the next keys wait until Start is in front. Keys reach only Navi's own window (the UI feeds them
        /// to its pages or its player, never to another app); 409 while Navi is not in front (the keys before were pressed).
        /// </summary>
        public async Task<string> Keys(IReadOnlyList<RemoteKey> keys)
        {
            foreach (var k in keys)
            {
                if (k.Key == ApiArgs.Menu) { MenuKey(); await AwaitFront().ConfigureAwait(false); continue; }
                var r = await host.Ask("key", A(("key", k.Key))).ConfigureAwait(false) ?? throw new ApiError(409, NotInFront);
                r.MessageOrThrow();
                await Task.Delay(KeyGapMs).ConfigureAwait(false);
            }
            return "Keys: " + string.Join(", ", keys.Select(k => k.Name));
        }

        /// <summary>After the key "menu": until Navi's Start is in front without the player (at most <see cref="FrontWaitMs"/>), so the next keys reach it.</summary>
        async Task AwaitFront()
        {
            var until = DateTime.UtcNow.AddMilliseconds(FrontWaitMs);
            while (DateTime.UtcNow < until)
            {
                var ui = host.UiState();
                if (ui.Visible && ui.Screen == Nav.Start && ui.Player == null) return;
                await Task.Delay(50).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// <c>PUT /music</c>: [upload] becomes the own background music (Start's, instead of „Waldlicht“), named [name] (the
        /// header x-name, URL-encoded; "music" without one), as the phone page stores it.
        /// </summary>
        public string SaveMusic(string upload, string name)
        {
            if (!MusicFile.IsAudio(upload)) throw new ActionError("Not an audio file (MP3, M4A/AAC, Ogg, FLAC or WAV).");
            MusicFile.Save(host.DataDir, upload, name ?? "music");
            return "Music saved.";
        }

        // ---- the weather pictures of Start's Zuhause card (owner 2026-11-28; Data.WeatherArt) ---------------------------------

        /// <summary><c>GET /weather</c>: every picture id and those with an own picture.</summary>
        public object WeatherPictures() => new Dictionary<string, object>
        {
            ["ok"] = true,
            ["ids"] = Data.WeatherArt.Ids.Cast<object>().ToList(),
            ["own"] = Data.WeatherArt.Ids.Where(Data.WeatherArt.Own(host.DataDir).ContainsKey).Cast<object>().ToList(),
        };

        /// <summary><c>PUT /weather/&lt;id&gt;</c>: [upload] (a JPEG or PNG, the request's body on disk) becomes the own picture of [id].</summary>
        public string SaveWeather(string id, string upload)
        {
            if (!Data.WeatherArt.IsId(id)) throw UnknownWeather(id);
            if (new FileInfo(upload).Length > Data.WeatherArt.MaxBytes || !Data.WeatherArt.IsPicture(upload))
                throw new ActionError("Not a JPEG or PNG picture (at most 10 MB).");
            var size = Data.WeatherArt.SizeProblem(upload);
            if (size != null) throw new ActionError(size);
            Data.WeatherArt.Save(host.DataDir, id, upload);
            WeatherChanged();
            return "Own weather picture " + id + " saved.";
        }

        /// <summary><c>DELETE /weather[/&lt;id&gt;]</c>: the own picture of [id], or every own one with null (the defaults again).</summary>
        public string RemoveWeather(string id)
        {
            if (id != null && !Data.WeatherArt.IsId(id)) throw UnknownWeather(id);
            Data.WeatherArt.Remove(host.DataDir, id);
            WeatherChanged();
            return id == null ? "Default weather pictures in use." : "Weather picture " + id + " is the default again.";
        }

        /// <summary>The UI reads the own weather pictures again (MessagePort, never raised; not running: Start reads them when it shows).</summary>
        public void WeatherChanged()
        {
            try { host.Notify("weather", new Dictionary<string, string>()); } catch (Exception e) { host.Log("weather: UI not told: " + e.Message); }
        }

        // ---- profiles (I1) ------------------------------------------------------------------------------------------------

        /// <summary>
        /// <c>GET /profiles</c>: the profiles (id, name: the library's user name, displayName: the person's name in Navi,
        /// active, pin, guest) and whether Navi asks at a start.
        /// </summary>
        public async Task<object> Profiles()
        {
            IReadOnlyList<Content.Profiles.Profile> list;
            try { list = await Content.Profiles.Read().ConfigureAwait(false); }
            catch (Exception e) { throw new ApiError(503, PluginRegistry.Scrub(e.GetBaseException().Message)); }
            var active = Content.Profiles.Active();
            return O(("ask", PluginRegistry.Config?.ProfilesAsk ?? true), ("profiles", list.Select(p => (object)O(("id", p.Id), ("name", p.Account.Name),
                ("displayName", p.Name), ("active", p.Id == active), ("pin", p.Pin), ("guest", p.Guest))).ToList()));
        }

        /// <summary>
        /// <c>POST /profiles/active</c> (admin token: it passes the PIN): [id]'s account becomes the library's. Tizen: the UI
        /// switches it when it runs (its pages ask anew), else this process does.
        /// </summary>
        public async Task<string> UseProfile(string id)
        {
            var lib = MediaRepo.Library() ?? throw new ApiError(409, "No media library is set up.");
            var p = (await Content.Profiles.Read().ConfigureAwait(false)).FirstOrDefault(x => x.Id == id) ?? throw new ApiError(404, "No such profile.");
            if (lib.Account != id)
            {
                var r = host.UiState().Running ? await host.Ask("profile", A(("id", id)), DictationWaitMs).ConfigureAwait(false) : null;
                if (r != null) r.MessageOrThrow();
                else if (!await lib.SwitchAccount(id).ConfigureAwait(false)) throw new ApiError(409, NoLogin);
            }
            return "Profile '" + p.Name + "' is active.";
        }

        /// <summary>The UI's and the service's answer when the TV has no login for a profile.</summary>
        public const string NoLogin = "The profile has no login on this TV.";

        /// <summary>
        /// The phone page's search field sent [text] (H1): Suche on the TV takes it when it waits for words (MessagePort, the
        /// UI's answer); false when the UI does not run, does not answer or nobody waits.
        /// </summary>
        public async Task<bool> Dictated(string text)
        {
            try
            {
                var r = host.UiState().Running ? await host.Ask("dictation", A(("text", text)), DictationWaitMs).ConfigureAwait(false) : null;
                return r != null && r.Ok;
            }
            catch (Exception e) { host.Log("dictation: " + e.Message); return false; }
        }

        const int DictationWaitMs = 3000;

        static ActionError UnknownWeather(string id) => new ActionError("Unknown weather picture '" + id + "'. Ids: " + string.Join(", ", Data.WeatherArt.Ids));

        // ---- the library for agents (docs/api.md → Library): read only, through MediaRepo (the pages' cache, the demo) ----

        /// <summary>The media library in use when it is set up; 409 otherwise.</summary>
        static IMediaLibrary ReadyLibrary()
        {
            var lib = MediaRepo.Library() ?? throw new ApiError(409, "No media library is set up.");
            if (!lib.Status().Ready) throw new ApiError(409, lib.Name + ": " + lib.Status().Text);
            return lib;
        }

        /// <summary>
        /// <c>GET /library</c>: a page of titles by the agent's filters (<see cref="LibraryArgs.MediaQuery"/>); a genre by its
        /// id or name, found in the genre list (404 in the UI language when there is none of that name).
        /// </summary>
        public async Task<object> Library(LibraryArgs a)
        {
            ReadyLibrary();
            Genre genre = null;
            if (a.Genre != null)
                genre = ApiArgs.GenreOf(a.Genre, await GenreList(a.Kind).ConfigureAwait(false)) ?? throw new ApiError(404, T("api.library.no_genre", a.Genre));
            var page = await MediaRepo.PageBlocking(a.MediaQuery(genre?.Id)).ConfigureAwait(false) ?? throw NoAnswer();
            return LibraryJson.Page(page);
        }

        /// <summary><c>GET /library/genres</c>: [kind]'s genres; null = those of movies and series, each name once.</summary>
        public async Task<object> LibraryGenres(MediaKind? kind)
        {
            ReadyLibrary();
            return LibraryJson.Genres(await GenreList(kind).ConfigureAwait(false));
        }

        /// <summary>The pages' own genre lists (one per kind, so the cache serves both).</summary>
        static async Task<IReadOnlyList<Genre>> GenreList(MediaKind? kind)
        {
            async Task<IReadOnlyList<Genre>> Of(MediaKind k) => await MediaRepo.GenresBlocking(k).ConfigureAwait(false) ?? throw NoAnswer();
            if (kind != null) return await Of(kind.Value).ConfigureAwait(false);
            return ApiArgs.GenreUnion(await Of(MediaKind.Movie).ConfigureAwait(false), await Of(MediaKind.Series).ConfigureAwait(false));
        }

        /// <summary><c>GET /library/continue</c>: the "Weiterschauen" list, up to [limit] items.</summary>
        public async Task<object> ContinueWatching(int limit)
        {
            ReadyLibrary();
            return LibraryJson.ContinueList(await MediaRepo.ContinueBlocking(limit).ConfigureAwait(false) ?? throw NoAnswer());
        }

        /// <summary><c>GET /library/item/&lt;id&gt;</c>: an item's details; a series with its seasons and next-up episode. 404 when unknown.</summary>
        public async Task<object> LibraryItem(string id)
        {
            ReadyLibrary();
            MediaDetails d;
            // A library refuses an id that is not one of its own before it asks (Jellyfin: 32 hex digits).
            try { d = await MediaRepo.DetailsBlocking(id).ConfigureAwait(false); }
            catch (ArgumentException) { d = null; }
            if (d == null) throw new ApiError(404, T("api.play.unknown_item"));
            var next = d.Item.Kind == MediaKind.Series ? await MediaRepo.NextUpBlocking(d.Item.Id).ConfigureAwait(false) : null;
            return LibraryJson.Details(d, next);
        }

        /// <summary>
        /// <c>POST /library/item/&lt;id&gt;/played</c>: marks the item watched or not (a series or a season: all its episodes)
        /// on the server, as the pages' „Als gesehen markieren“ does; the pages show it at their next look. 404 when unknown.
        /// </summary>
        public async Task<object> SetPlayed(string id, bool played)
        {
            var item = await KnownItem(id).ConfigureAwait(false);
            await MediaRepo.ChangeBlocking(lib => lib.SetPlayed(item.Id, played)).ConfigureAwait(false);
            return LibraryJson.Changed(item, "played", played);
        }

        /// <summary><c>POST /library/item/&lt;id&gt;/favorite</c>: puts the item on the person's list („Merken“) or takes it off. 404 when unknown.</summary>
        public async Task<object> SetFavorite(string id, bool favorite)
        {
            var item = await KnownItem(id).ConfigureAwait(false);
            await MediaRepo.ChangeBlocking(lib => lib.SetFavorite(item.Id, favorite)).ConfigureAwait(false);
            return LibraryJson.Changed(item, "favorite", favorite);
        }

        /// <summary>The library's item [id] (its details; a season's too, as its series' seasons name it); 404 when unknown.</summary>
        async Task<MediaItem> KnownItem(string id)
        {
            ReadyLibrary();
            MediaDetails d;
            try { d = await MediaRepo.DetailsBlocking(id).ConfigureAwait(false); }
            catch (ArgumentException) { d = null; }
            return d?.Item ?? throw new ApiError(404, T("api.play.unknown_item"));
        }

        static IOException NoAnswer() => new IOException("The media library did not answer.");

        // ---- clients (admin token only, docs/api.md → Authentication) ---------------------------------------------------

        /// <summary>The paired clients (the TV's list under Einstellungen → Dienste &amp; Zugänge): id, name, created (epoch ms).</summary>
        public object Clients() => ApiStore.Clients().Select(c => (object)O(("id", c.Id), ("name", c.Name), ("created", c.Created))).ToList();

        /// <summary>A paired client without the TV's prompt: <c>{ok, id, name, token}</c> (the token is shown this once).</summary>
        public object MintClient(string name)
        {
            if (ApiStore.Clients().Count >= MaxClients) throw new ApiError(409, "Too many clients (" + MaxClients + "); remove one first.");
            var (id, token) = ApiStore.Mint(name);
            host.Log("api: client '" + ApiStore.CleanName(name) + "' minted with the admin token");
            return O(("ok", true), ("id", id), ("name", name), ("token", token));
        }

        public string RemoveClient(string id)
        {
            if (ApiStore.Clients().All(c => c.Id != id)) throw new ApiError(404, "unknown client");
            ApiStore.RemoveClient(id);
            if (ApiStore.Clients().Any(c => c.Id == id)) throw new IOException("the client list could not be written");
            return "Client " + id + " removed.";
        }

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

        // ---- setup (the phone page's steps, for agents) ------------------------------------------------------------------

        public object SetupList()
        {
            var list = new List<object>();
            foreach (var p in PluginRegistry.All)
            {
                IReadOnlyList<PhoneStep> steps;
                try { steps = p.PhoneSteps(); } catch { continue; }
                if (steps.Count == 0) continue;
                var st = p.Status();
                list.Add(O(("plugin", p.Id), ("name", p.Name), ("ready", st.Ready), ("status", st.Text),
                    ("steps", steps.Select(s => (object)s.ToJson()).ToList())));
            }
            return list;
        }

        /// <summary>
        /// One phone-page input for agents (navi_setup_input, <c>POST /setup/input</c>; [a] checked by
        /// <see cref="ApiArgs.SetupInput"/>). Only keys the plugin offers (400), and a secret field, an address field and a
        /// protected key only with the admin token (403; security review 2026-11-28: a paired client could otherwise replace a
        /// token, or move one to a host it controls); the phone page (its PIN session) sets them through
        /// <see cref="WebSetup"/>. Android's Actions.setupInput and Access.setupInputRefusal, their texts.
        /// </summary>
        public async Task<string> SetupInput(SetupInputArgs a, Principal who)
        {
            var p = PluginRegistry.Get(a.Plugin) ?? throw new ActionError("Unknown service '" + a.Plugin + "'.");
            var (offered, guarded) = PluginRegistry.SetupKeys(p);
            var refusal = Access.SetupInputRefusal(who == Principal.Admin, p.Id, a.Key, offered, guarded);
            if (refusal != null) throw refusal;
            var key = a.Key;
            var err = await PluginRegistry.ApplyInput(p, key, a.Value).ConfigureAwait(false);
            if (err != null) throw new ActionError(err);
            return p.Name + ": saved (" + p.Status().Text + ").";
        }

        // ---- config and secrets ----------------------------------------------------------------------------------------

        public object ConfigGet() => PluginRegistry.Config.Snapshot();

        /// <summary>
        /// A config patch over the API: never a protected key (<see cref="ApiStore.ProtectedKey"/>: 403), never one
        /// <see cref="Core.ConfigPatch.Problem"/> refuses (400); then merged and written at once.
        /// </summary>
        public object ConfigPatch(Dictionary<string, object> patch)
        {
            var key = ApiStore.ProtectedKey(patch, PluginRegistry.ProtectedKeys);
            if (key != null) throw new ApiError(403, key + " can only be changed on the TV or the phone setup page");
            var problem = Core.ConfigPatch.Problem(patch, (action, entity) => PluginRegistry.Home()?.SceneProblem(action, entity));
            if (problem != null) throw new ApiError(400, problem);
            PluginRegistry.Config.Patch(patch);
            host.Log("config patched over the API: " + string.Join(", ", patch.Keys));
            return PluginRegistry.Config.Snapshot();
        }

        /// <summary>
        /// <c>PUT /api/v1/secrets/&lt;name&gt;</c> (admin token only; [name] one <see cref="PluginRegistry.SecretAllowed"/>
        /// takes): "api" is the admin token itself (kept as its SHA-256), "&lt;plugin&gt;.&lt;name&gt;" a secret a plugin
        /// declares; an empty value removes it.
        /// </summary>
        public string SetSecret(string name, string value)
        {
            var v = (value ?? "").Trim();
            if (name == ApiStore.AdminSecret) ApiStore.SetAdmin(v.Length > 0 ? v : null);
            else PluginRegistry.SecretStore.Set(name, v.Length > 0 ? v : null);
            host.Log("api: secret '" + name + "' " + (v.Length == 0 ? "removed" : "set") + " with the admin token");
            return "secret '" + name + "' " + (v.Length == 0 ? "removed" : "set");
        }
    }
}
