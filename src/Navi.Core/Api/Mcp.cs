using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Content;

namespace Navi.Core.Api
{
    /// <summary>
    /// Model Context Protocol over Streamable HTTP (POST /mcp, JSON answers, no SSE), the port of Android's api/Mcp.kt.
    /// Exposes Navi as tools, e.g. for Home Assistant's "Model Context Protocol" client integration or any MCP client;
    /// every tool is also <c>POST /api/v1/tools/&lt;name&gt;</c>. Navi's own tools come from <see cref="McpTools"/> (each with
    /// its action here; one without is not offered); the plugins add theirs (<see cref="IPlugin.Tools"/>).
    ///
    /// Tizen: what nothing serves is not offered (channels without a live TV plugin, a plugin's tools while it is not
    /// ready), and the direct plugins get stand-ins for the tools Android's plugins offer (home_state, music_*, tv_*,
    /// navi_tv_channel/channels/live; navi_tv_live also puts the TV on a live source); a ready plugin's tool of the same
    /// name wins.
    /// </summary>
    public sealed class Mcp
    {
        public static readonly string[] Versions = { "2024-11-05", "2025-03-26", "2025-06-18" };
        /// <summary>The most messages one POST may carry (Android's MAX_BATCH).</summary>
        public const int MaxBatch = 20;
        readonly ApiActions a;
        readonly string version;

        /// <summary>A tool with what runs it and whether it is offered now.</summary>
        sealed class Bound
        {
            public readonly ToolSpec Spec;
            public readonly Func<Dictionary<string, object>, Task<object>> Run;
            public readonly Func<bool> Available;

            public Bound(ToolSpec spec, Func<Dictionary<string, object>, Task<object>> run, Func<bool> available = null)
            { Spec = spec; Run = run; Available = available ?? (() => true); }
        }

        readonly List<Bound> own;
        readonly List<Bound> standIns;
        /// <summary>The tool that runs now was called with the admin token (else: a paired client; unset = not the admin).</summary>
        readonly System.Threading.AsyncLocal<bool> byAdmin = new System.Threading.AsyncLocal<bool>();
        Principal Caller => byAdmin.Value ? Principal.Admin : Principal.Client;

        public Mcp(ApiActions actions, string version)
        {
            a = actions;
            this.version = version;
            var runners = Runners();
            own = McpTools.Base(ApiActions.Screens, ApiActions.Categories)
                .Where(s => runners.ContainsKey(s.Name))
                .Select(s => new Bound(s, runners[s.Name].run, runners[s.Name].available)).ToList();
            standIns = StandIns();
        }

        static Task<object> Done(object o) => Task.FromResult(o);

        static Func<bool> Live => () => PluginRegistry.LiveTvReady() != null;

        /// <summary>Tizen: live TV at all, a ready live TV plugin or a source of category live (the TV box).</summary>
        static Func<bool> LiveOrSource => () => PluginRegistry.LiveTvReady() != null || PluginRegistry.Config?.LiveSources().Count > 0;

        /// <summary>
        /// What each of <see cref="McpTools.Base"/> runs (the arguments checked by <see cref="ApiArgs"/> like the REST bodies)
        /// and when it is offered.
        /// </summary>
        Dictionary<string, (Func<Dictionary<string, object>, Task<object>> run, Func<bool> available)> Runners() =>
            new Dictionary<string, (Func<Dictionary<string, object>, Task<object>>, Func<bool>)>
            {
                ["navi_get_state"] = (async _ => await a.State(), null),
                ["navi_omni"] = (async x => await a.Omni(ApiArgs.Omni(x)), null),
                ["navi_open_screen"] = (async x => await a.Navigate(ApiArgs.Navigate(x, ApiActions.Categories)), null),
                ["navi_list_apps"] = (async _ => await a.ListApps(), null),
                ["navi_launch_app"] = (async x => await a.LaunchApp(ApiArgs.Launch(x)), null),
                ["navi_play_media"] = (async x => await a.Play(ApiArgs.Play(x)), null),
                ["navi_library_search"] = (async x => await a.Library(ApiArgs.Library(x)), null),
                ["navi_library_genres"] = (async x => await a.LibraryGenres(ApiArgs.LibraryKind(x)), null),
                ["navi_continue_watching"] = (async x => await a.ContinueWatching(ApiArgs.ContinueLimit(x)), null),
                ["navi_item_details"] = (async x => await a.LibraryItem(ApiArgs.LibraryItem(x)), null),
                ["navi_set_played"] = (async x => { var (id, v) = ApiArgs.ItemFlag(x, "played"); return await a.SetPlayed(id, v); }, null),
                ["navi_set_favorite"] = (async x => { var (id, v) = ApiArgs.ItemFlag(x, "favorite"); return await a.SetFavorite(id, v); }, null),
                ["navi_request_media"] = (async x => await a.RequestMedia(ApiArgs.Request(x)), null),
                ["navi_my_requests"] = (async _ => await a.Requests(), null),
                ["navi_notifications"] = (async x => await a.Notifications(ApiArgs.Notifications(x, mcp: true)), null),
                ["navi_profiles"] = (async _ => await a.Profiles(), null),
                ["navi_switch_profile"] = (async x =>
                {
                    if (Caller != Principal.Admin) throw new ApiError(403, ApiRouter.ProfilesAdminOnly);
                    return await a.UseProfile(ApiArgs.ProfileId(x));
                }, null),
                ["navi_player_state"] = (async _ => await a.PlayerState(), null),
                ["navi_player_control"] = (async x => await a.PlayerControl(x), null),
                ["navi_keys"] = (async x => await a.Keys(ApiArgs.RemoteKeys(x)), null),
                ["navi_tv_source"] = (async x => await a.TvSource(ApiArgs.TvSource(x)), null),
                ["navi_tv_power"] = (async x => await a.TvPower(ApiArgs.Power(x)), null),
                ["navi_tv_volume"] = (async x => await a.TvVolume(ApiArgs.Volume(x)), null),
                ["navi_tv_state"] = (async _ => await a.TvState(maxAgeMs: 0), null),
                ["navi_fairy_say"] = (x => { var f = ApiArgs.FairySay(x); return Done(a.FairySay(f.Text, f.Seconds, f.Front)); }, null),
                // Always offered (Android's): without a live TV plugin it says so.
                ["navi_tv_guide"] = (async x => { var g = ApiArgs.Guide(x); return await a.TvGuide(g.From, g.Hours); }, null),
                ["navi_home_scene"] = (async x => await a.HomeScene(ApiArgs.HomeScene(x)), null),
                ["navi_speakers"] = (async _ => await a.MusicSpeakers(), null),
                ["navi_speaker"] = (async x => await a.MusicSpeaker(ApiArgs.Speaker(x)), null),
                ["navi_setup_list"] = (_ => Done(a.SetupList()), null),
                ["navi_setup_input"] = (async x => await a.SetupInput(ApiArgs.SetupInput(x), Caller), null),
            };

        /// <summary>The stand-ins of Android's plugin tools (text arguments, like a plugin's), each offered while its capability is served.</summary>
        List<Bound> StandIns()
        {
            Func<bool> home = () => PluginRegistry.Home()?.Status().Ready == true, music = MusicRepo.Ready,
                inputs = () => PluginRegistry.Sources().Count > 0, tv = () => PluginRegistry.Tv() != null;
            Bound B(Tool t, Func<bool> available) => new Bound(new ToolSpec(t.Name, t.Description, Schema(t)), t.Run, available);
            ToolParam P(string name, string description, bool required = true, params string[] options) =>
                new ToolParam(name, description, required, options.Length > 0 ? options : null);
            return new List<Bound>
            {
                B(new Tool("navi_tv_channel", "Opens a live TV channel in Swisscom's TV app on this TV (Wingo TV or blue TV): the page of the " +
                    "broadcast running now, where the person presses play; an app that runs already comes up as it was. The channel's name " +
                    "(e.g. 'SRF 1'), its number in the lineup (e.g. '2') or 'id:<Swisscom id>'.",
                    new[] { P("channel", "Channel name, number or id:<n>") }, async x => await a.TvChannel(x.Str("channel"))), Live),
                B(new Tool("navi_tv_channels", "The live TV channels shown in Navi (number, name, Swisscom id) with what is on now and next " +
                    "when the programme guide is available; the channel watched last has last=true.", null, async _ => await a.TvChannels()), Live),
                B(new Tool("navi_tv_live", "Live TV: 'live' (default) opens Swisscom's TV app (Wingo TV or blue TV) as it was; without it, the TV " +
                    "goes to the TV box's input (a source of category live). Only 'live' on a TV.",
                    new[] { P("action", "What to open", false, "live") }, async x => await a.TvLive(x.Str("action"))), LiveOrSource),
                B(new Tool("home_state", "State of Home Assistant entities (e.g. light.living_room), as the Home page shows it.",
                    new[] { P("entities", "Comma-separated entity ids") }, async x => await a.HomeState(x.Str("entities"))), home),
                B(new Tool("music_play", "Plays music from Spotify: searches for the term (track, album, playlist, artist) and plays the best match.",
                    new[] { P("query", "Search term") }, async x => await a.MusicPlayQuery(x.Str("query"))), music),
                B(new Tool("music_control", "Controls Spotify playback.",
                    new[] { P("action", "Action", true, "toggle", "play", "pause", "next", "previous") }, async x => await a.MusicControl(x.Str("action"))), music),
                B(new Tool("music_devices", "Lists the Spotify Connect devices of the signed-in account (name, type, active).", null,
                    async _ => await a.MusicDevicesText()), music),
                B(new Tool("music_now_playing", "What is playing on Spotify right now?", null, async _ => await a.MusicNowPlaying()), music),
                B(new Tool("tv_input", "Switches this Samsung TV directly to an input (HDMI1–HDMI4 or TV).",
                    new[] { P("input", "Input", true, "HDMI1", "HDMI2", "HDMI3", "HDMI4", "TV") }, async x => await a.TvInput(x.Str("input"))), inputs),
                B(new Tool("tv_state", "The current input of this Samsung TV.", null, async _ => await a.TvState()), inputs),
                B(new Tool("tv_key", "Sends a key to this Samsung TV: KEY_VOLUP, KEY_VOLDOWN, KEY_MUTE, KEY_POWER …",
                    new[] { P("key", "Samsung key code") }, async x =>
                    {
                        var k = x.Str("key").Trim().ToUpperInvariant();
                        if (!k.StartsWith("KEY_", StringComparison.Ordinal)) throw new ActionError("Key codes start with KEY_");
                        await a.TvKeys(ApiArgs.TvKeyList(new[] { k }));
                        return "Key " + k + " sent.";
                    }), tv),
            };
        }

        static bool Offered(Bound b)
        {
            try { return b.Available(); } catch { return false; }
        }

        /// <summary>Navi's tools, the ready plugins' tools, then the stand-ins whose names are still free; each name once.</summary>
        List<Bound> Tools()
        {
            var list = own.Where(Offered).ToList();
            var names = new HashSet<string>(list.Select(b => b.Spec.Name));
            foreach (var p in PluginRegistry.All)
            {
                IReadOnlyList<Tool> tools;
                try { if (!p.Status().Ready) continue; tools = p.Tools(); } catch { continue; }
                foreach (var t in tools) if (names.Add(t.Name)) list.Add(new Bound(new ToolSpec(t.Name, t.Description, Schema(t)), t.Run));
            }
            foreach (var b in standIns) if (!names.Contains(b.Spec.Name) && Offered(b) && names.Add(b.Spec.Name)) list.Add(b);
            return list;
        }

        /// <summary>A plugin tool's schema: its parameters are texts (some with a choice of values).</summary>
        static Dictionary<string, object> Schema(Tool t)
        {
            var props = new Dictionary<string, object>();
            foreach (var p in t.Params)
            {
                var o = new Dictionary<string, object> { ["type"] = "string", ["description"] = p.Description };
                if (p.Options != null) o["enum"] = p.Options.Cast<object>().ToList();
                props[p.Name] = o;
            }
            return new Dictionary<string, object>
            {
                ["type"] = "object", ["properties"] = props, ["required"] = t.Params.Where(p => p.Required).Select(p => (object)p.Name).ToList(),
            };
        }

        /// <summary>A refusal's own words (the caller's mistake), else the cause without secrets.</summary>
        static string Message(Exception e) =>
            e is ApiError || e is ActionError || e is ToolError ? e.Message : PluginRegistry.Scrub(e.GetBaseException().Message);

        /// <summary>Runs a tool by name (REST: POST /api/v1/tools/&lt;name&gt;, always 200): {ok, result} or {ok:false, error}.</summary>
        public async Task<Dictionary<string, object>> CallTool(string name, Dictionary<string, object> args, Principal who = Principal.Client)
        {
            byAdmin.Value = who == Principal.Admin;
            var t = Tools().FirstOrDefault(x => x.Spec.Name == name);
            if (t == null) return new Dictionary<string, object> { ["ok"] = false, ["error"] = "unknown tool " + name };
            try
            {
                var outp = await t.Run(args ?? new Dictionary<string, object>()).ConfigureAwait(false);
                return new Dictionary<string, object> { ["ok"] = true, ["result"] = outp };
            }
            catch (Exception e) { return new Dictionary<string, object> { ["ok"] = false, ["error"] = Message(e) }; }
        }

        /// <summary>One POST /mcp body (a message or a batch) of [who]; null = only notifications (answer 202).</summary>
        public async Task<object> Handle(string text, Principal who = Principal.Client)
        {
            byAdmin.Value = who == Principal.Admin;
            object msg;
            try { msg = Json.Parse(text); }
            catch (FormatException e) { return Error(null, -32700, "parse error: " + e.Message); }
            if (msg is List<object> batch)
            {
                if (batch.Count > MaxBatch) return Error(null, -32600, "batch too large");
                var outp = new List<object>();
                foreach (var m in batch) { var r = await HandleOne(m as Dictionary<string, object>).ConfigureAwait(false); if (r != null) outp.Add(r); }
                return outp.Count == 0 ? null : outp;
            }
            return await HandleOne(msg as Dictionary<string, object>).ConfigureAwait(false);
        }

        async Task<object> HandleOne(Dictionary<string, object> msg)
        {
            if (msg == null) return Error(null, -32600, "invalid request");
            // A notification has no id member (e.g. notifications/initialized); an "id": null is a request, answered with id
            // null (Android's Mcp.kt).
            if (!msg.TryGetValue("id", out var id)) return null;
            var method = msg.Str("method");
            var ps = msg.Obj("params") ?? new Dictionary<string, object>();
            try
            {
                object result;
                switch (method)
                {
                    case "initialize":
                    {
                        var requested = ps.Str("protocolVersion");
                        result = new Dictionary<string, object>
                        {
                            ["protocolVersion"] = Versions.Contains(requested) ? requested : Versions.Last(),
                            ["capabilities"] = new Dictionary<string, object> { ["tools"] = new Dictionary<string, object> { ["listChanged"] = false } },
                            ["serverInfo"] = new Dictionary<string, object> { ["name"] = "navi-tizen", ["version"] = version },
                            ["instructions"] = "Controls Navi on a Samsung TV: screens, keys, apps, the TV (inputs, power, volume), the fairy's " +
                                "messages, the media library (search, genres, continue watching, details) and Navi's video player, home, music " +
                                "and live TV (live TV only on the TV the TV box hangs on).",
                        };
                        break;
                    }
                    case "ping": result = new Dictionary<string, object>(); break;
                    case "tools/list":
                        result = new Dictionary<string, object>
                        {
                            ["tools"] = Tools().Select(t => (object)new Dictionary<string, object>
                                { ["name"] = t.Spec.Name, ["description"] = t.Spec.Description, ["inputSchema"] = t.Spec.Schema }).ToList(),
                        };
                        break;
                    case "tools/call":
                    {
                        var name = ps.Str("name");
                        var tool = Tools().FirstOrDefault(t => t.Spec.Name == name);
                        if (tool == null) return Error(id, -32602, "unknown tool " + name);
                        var args = ps.Obj("arguments") ?? new Dictionary<string, object>();
                        string txt;
                        bool isError = false;
                        try
                        {
                            var outp = await tool.Run(args).ConfigureAwait(false);
                            txt = outp is string s ? s : Json.Write(outp);
                        }
                        catch (Exception e)
                        {
                            isError = true;
                            txt = Message(e);
                        }
                        result = new Dictionary<string, object>
                        {
                            ["content"] = new List<object> { new Dictionary<string, object> { ["type"] = "text", ["text"] = txt } }, ["isError"] = isError,
                        };
                        break;
                    }
                    default: return Error(id, -32601, "method not found: " + method);
                }
                return new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
            }
            catch (Exception e) { return Error(id, -32603, PluginRegistry.Scrub(e.GetBaseException().Message)); }
        }

        static Dictionary<string, object> Error(object id, int code, string message) => new Dictionary<string, object>
        {
            ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new Dictionary<string, object> { ["code"] = code, ["message"] = message },
        };
    }
}
