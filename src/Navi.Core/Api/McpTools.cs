using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Api
{
    /// <summary>A tool's name, what it is for (models read it) and its JSON Schema (<c>inputSchema</c>).</summary>
    public sealed class ToolSpec
    {
        public string Name { get; }
        public string Description { get; }
        public Dictionary<string, object> Schema { get; }
        public ToolSpec(string name, string description, Dictionary<string, object> schema) { Name = name; Description = description; Schema = schema; }
    }

    /// <summary>
    /// Navi's own MCP tools (docs/api.md → MCP): names, descriptions and argument schemas (the port of Android's
    /// api/McpTools.kt; pure: ApiCheck's McpToolsChecks). <see cref="Mcp"/> binds each to its action; the arguments are
    /// checked by <see cref="ApiArgs"/> like the REST bodies, so the schemas say what those accept. Every tool is also
    /// <c>POST /api/v1/tools/&lt;name&gt;</c>. The descriptions say what a Samsung TV does; a tool without an action on
    /// the TV yet is not offered (<see cref="Mcp"/>).
    /// </summary>
    public static class McpTools
    {
        /// <summary>
        /// [screens]: navigate's destinations and subpages; [categories]: the settings' category ids (passed in: they change
        /// with the TV).
        /// </summary>
        public static List<ToolSpec> Base(IReadOnlyList<string> screens, IReadOnlyList<string> categories) => new List<ToolSpec>
        {
            new ToolSpec("navi_get_state", "State of Navi on this Samsung TV: whether it is in front, the visible screen, the " +
                "focus, the video player (short: item, position, paused), the TV (power, input, volume, mute; null = unknown), " +
                "every plugin's status and who serves each capability.", Obj()),
            // Omni (Android 96f3733): a title on its own foreground page.
            new ToolSpec("navi_omni", "Bring a specific movie, series or music item to the foreground on the TV. Use for 'show me' " +
                "requests; play=true opens the matching player and starts playback. For a query supply kind. A library itemId may be " +
                "supplied instead.",
                Obj(new[]
                {
                    P("kind", Str("Catalogue to search", ApiArgs.OmniKinds)),
                    P("query", Str("Title, optionally with artist for music")),
                    P("itemId", Str("A known movie, series or episode ID")),
                    P("play", Bool("Start playing immediately; defaults to showing the item in Omni")),
                })),
            new ToolSpec("navi_open_screen", "Brings Navi to the front on the TV and opens a screen: a destination or a subpage (" +
                string.Join(", ", screens) + ", setup:<plugin>; phone = the QR code for the phone setup page). Optional: view (home: " +
                "overview|all; movies/series: poster|wide|list|compact, opens the library's 'Alle' overview in that view), category " +
                "(settings), or instead itemId (the item's details page; with screen omni its foreground presentation), back (like " +
                "the remote's Back) or home (Start, like the Menu key of Navi's Android box).",
                Obj(new[]
                {
                    P("screen", Str("Destination or subpage; omni with itemId", screens.Concat(new[] { Navigation.Routes.Omni }).ToList())),
                    P("view", Str("A view of the screen ", ApiArgs.Views.Values.SelectMany(v => v).Distinct().ToList())),
                    P("category", Str("Settings category (with screen settings)", categories)),
                    P("itemId", Str("A library item ID. Alone it opens details; use screen=omni for the foreground presentation")),
                    P("back", Bool("One step back, like the remote's Back (alone)")),
                    P("home", Bool("Start with nothing selected, like the Menu key (alone)")),
                })),
            new ToolSpec("navi_list_apps", "Lists the apps installed on the TV (package = Tizen app id, label; page: on the Apps page, in its order; hidden: hidden there).", Obj()),
            new ToolSpec("navi_launch_app", "Starts an app on the TV, e.g. Netflix, YouTube, Spotify, Prime Video, Disney+.",
                Obj(new[] { P("app", Str("App name, part of it, or app id")) }, "app")),
            new ToolSpec("navi_play_media", "Plays from the media library in Navi's own player. Give exactly one of: query (search, the " +
                "first hit), itemId, continue=true (the first 'Weiterschauen' item) or series with next=true (that series' next-up " +
                "episode). It resumes at the saved position unless fromStart is true. Optional audio and subtitle choose the tracks. " +
                "Answers title and itemId; an error when nothing matches. To choose first, use navi_library_search, " +
                "navi_continue_watching or navi_item_details and play the itemId they answer.",
                Obj(new[]
                {
                    P("query", Str("Title to search, e.g. 'Dune'")),
                    P("itemId", Str("A library item's id (from navi_library_search, navi_continue_watching or navi_item_details)")),
                    P("continue", Bool("true: the first item of 'Weiterschauen'")),
                    P("series", Str("A series' name, with next=true")),
                    P("next", Bool("true: the series' next-up episode")),
                    P("fromStart", Bool("Start at the beginning instead of the saved position")),
                    P("audio", TrackSchema("Audio: a track index or a language code (de, en …)")),
                    P("subtitle", TrackSchema("Subtitles: a track index, a language code or 'off'")),
                })),
            // The library, read only (nothing changes on the TV): for wishes before anything plays.
            new ToolSpec("navi_library_search", "Searches and lists the media library (movies and series); it shows nothing on " +
                "the TV. Every argument is optional; without kind it lists movies and series together. Examples: 'something " +
                "funny we have not seen' = genre Komödie, unplayed true; 'the series we watched yesterday' = kind series, " +
                "sort played (the last watched first, see lastPlayed); 'are there new episodes of X?' = kind series, query X " +
                "(see unplayedEpisodes). Answers total (all matches) and up to limit items: itemId (for navi_play_media and " +
                "navi_item_details), kind, title, year, genres, rating (0-10), runtimeMinutes, a short overview, played, " +
                "progressPercent (how far watched; null = not started), unplayedEpisodes (a series: episodes not watched yet), " +
                "lastPlayed (ISO date and time; null = never, a series: not in the last weeks).",
                Obj(new[]
                {
                    P("kind", Str("movie or series; leave it out for both", ApiArgs.Kinds)),
                    P("query", Str("Words of the title, e.g. 'Dune'")),
                    P("genre", Str("A genre's name or id from navi_library_genres, e.g. 'Komödie' (an unknown one is an error)")),
                    P("unplayed", Bool("true: only what was not watched yet (a series: with episodes not watched)")),
                    P("resumable", Bool("true: only what was started and not finished (a series: being watched); needs kind")),
                    P("sort", Str("name: A-Z (default); added: newest in the library first; released: newest first; rating: " +
                        "best first; played: last watched first (needs kind)", ApiArgs.Sorts)),
                    P("reversed", Bool("true: the sort the other way round (Z-A, oldest first, worst first)")),
                    P("year", Int("Only titles released in this year", ApiArgs.MinYear, ApiArgs.MaxYear)),
                    P("limit", Int("How many items (1-" + ApiArgs.LibraryMax + ", default " + ApiArgs.LibraryDefault + ")", 1, ApiArgs.LibraryMax)),
                })),
            new ToolSpec("navi_library_genres", "The genres of the media library as the server names them (German), for the genre " +
                "of navi_library_search. Answers genres: id and name. Without kind: the genres of movies and series together.",
                Obj(new[] { P("kind", Str("movie or series; leave it out for both", ApiArgs.Kinds)) })),
            new ToolSpec("navi_continue_watching", "The 'Weiterschauen' list: what was started and not finished, the last watched " +
                "first; it shows nothing on the TV. Per item: itemId (play it with navi_play_media itemId), kind (movie or " +
                "episode), title (an episode's own title), series, season and episode (an episode; null for a movie), " +
                "progressPercent, lastPlayed (ISO date and time).",
                Obj(new[] { P("limit", Int("How many items (1-" + ApiArgs.LibraryMax + ", default " + ApiArgs.LibraryDefault + ")", 1, ApiArgs.LibraryMax)) })),
            new ToolSpec("navi_item_details", "Details of one library item by its itemId (from navi_library_search or " +
                "navi_continue_watching); it shows nothing on the TV (navi_open_screen with itemId does). Answers kind, title, " +
                "year, genres, rating (0-10), ageRating (as the library has it, e.g. CH-12, TV-MA), runtimeMinutes, the whole " +
                "overview, played, favorite (on the list), progressPercent, remainingMinutes (started only); a series also " +
                "unplayedEpisodes, status (continuing, ended), endYear, its seasons (number, episodeCount, unplayed, played), " +
                "nextUp (the episode navi_play_media plays for it: itemId, season, episode, title) and upcoming (its next " +
                "episode not aired yet, with its date). Every item: cast (up to 10: name, role, kind actor/director/writer/" +
                "producer/guest_star/other), collection (name, part, of; null when none), extras (how many) and trailer (local, web " +
                "or null).",
                Obj(new[] { P("itemId", Str("The item's id")) }, "itemId")),
            // Changes on the media server, as Navi's own „Als gesehen markieren“ and „Merken“ (nothing shows on the TV).
            new ToolSpec("navi_set_played", "Marks a library item as watched (played true) or not watched (false) on the media " +
                "server: a movie, an episode, a season (id from navi_item_details) or a whole series with all its episodes. " +
                "Answers itemId, title and played.",
                Obj(new[]
                {
                    P("itemId", Str("The item's id (from navi_library_search, navi_continue_watching or navi_item_details)")),
                    P("played", Bool("true: watched, false: not watched")),
                }, "itemId", "played")),
            new ToolSpec("navi_set_favorite", "Puts a movie or series on the household's list ('Merken', favorite true) or takes it " +
                "off (false). Answers itemId, title and favorite.",
                Obj(new[] { P("itemId", Str("The item's id")), P("favorite", Bool("true: on the list, false: off it")) }, "itemId", "favorite")),
            // H2: requests through the request service (Seerr), as the active profile; titles the library lacks too.
            new ToolSpec("navi_request_media", "Requests a film or series the library does not have (yet) through the request " +
                "service (Seerr), as the active profile; the server fetches it into the library. Give query (the title's " +
                "name: the best hit is asked for) or tmdbId with kind. A series: seasons (numbers) or leave it out for every " +
                "missing season. Answers message (in the TV's language, to say), title (kind, tmdbId, title, year, status). " +
                "Errors: nothing found, already in the library or requested, no request service set up.",
                Obj(new[]
                {
                    P("query", Str("The film's or series' name, e.g. 'Dune'")),
                    P("kind", Str("movie or series (needed with tmdbId; with query it narrows the search)", ApiArgs.Kinds)),
                    P("tmdbId", Int("The title's TMDB number (from navi_my_requests)", 1, int.MaxValue)),
                    P("seasons", new Dictionary<string, object>
                    {
                        ["type"] = "array", ["items"] = new Dictionary<string, object> { ["type"] = "integer", ["minimum"] = 1L },
                        ["description"] = "A series' seasons to request; leave it out for every missing one",
                    }),
                    P("is4k", Bool("true: the 4K version (only when the server offers it)")),
                })),
            new ToolSpec("navi_my_requests", "The active profile's requests and reported problems at the request service (Seerr), " +
                "the newest first: requests (title with kind, tmdbId, title, year, status, itemId when in the library; seasons, " +
                "is4k, state pending/approved/declined/failed/completed, running, progressPercent and minutesLeft while it " +
                "downloads, requestedAt, availableAt) and issues (title, kind video/audio/subtitles/other, season, episode, open, " +
                "createdAt). It shows nothing on the TV.", Obj()),
            // The bell (owner 2026-12-04): requested titles now in the library and problems of configured services.
            new ToolSpec("navi_notifications", "The bell's list for a profile (the active one unless profile is given): problems " +
                "of configured services (id, kind unreachable/login, service, area, text to say, since, action retry/setup) and " +
                "requested titles that became available (requestId, kind, tmdbId, title, seasons, text to say in the TV's " +
                "language, itemId in the library, requestedBy, mine, at, read), the newest first; unread counts what the bell's " +
                "dot stands for. action clear removes the profile's titles (problems stay until the service is back). It shows " +
                "nothing on the TV.",
                Obj(new[]
                {
                    P("profile", Str("A profile's id from navi_profiles; leave it out for the active one")),
                    P("action", Str("list (default) or clear", new[] { "list", "clear" })),
                })),
            new ToolSpec("navi_profiles", "The household's profiles (each person's own account on the media library): id, name, " +
                "active, pin (Navi asks a PIN on the TV), guest; and ask (Navi asks 'who is watching' after switching on).", Obj()),
            new ToolSpec("navi_switch_profile", "Makes a profile (its id from navi_profiles) the active one: continue watching, the " +
                "list and recommendations are then that person's. Admin token only (it passes the profile's PIN).",
                Obj(new[] { P("id", Str("The profile's id")) }, "id")),
            new ToolSpec("navi_player_state", "What Navi's video player plays now: active (false = no player), itemId, title, " +
                "series/season/episode, positionMs, durationMs, paused, method (direct, remux, transcode), audio and " +
                "subtitle tracks (index, language, label) with the current index, speed, quality, fit.", Obj()),
            new ToolSpec("navi_player_control", "Controls Navi's video player (error when none plays). Give exactly one of: " +
                "action (pause, resume, toggle, stop, next/previous episode, forward/back by seconds: default 30/10), " +
                "seekMs, seekPercent, audio (track index or language code), subtitle (index, language code or off), " +
                "speed (Samsung TVs: only 1), quality (original, auto or a limit in Mbit/s) or fit (fit, fill, stretch).",
                Obj(new[]
                {
                    P("action", Str("What to do", PlayerActions.All)),
                    P("seconds", Int("With forward/back: how far (1-3600)", 1, 3600)),
                    P("seekMs", Int("Seek to this position (ms)", 0, null)),
                    P("seekPercent", Num("Seek to this share of the video (0-100)", 0.0, 100.0)),
                    P("audio", TrackSchema("Audio track: index (from navi_player_state) or language code")),
                    P("subtitle", TrackSchema("Subtitles: index, language code or 'off'")),
                    P("speed", new Dictionary<string, object>
                    {
                        ["type"] = "number", ["description"] = "Playback speed (Samsung TVs play only 1)", ["enum"] = ApiArgs.Speeds.Select(s => (object)(double)s).ToList(),
                    }),
                    P("quality", new Dictionary<string, object>
                    {
                        ["description"] = "Bit rate limit: original, auto or Mbit/s",
                        ["anyOf"] = new List<object>
                        {
                            new Dictionary<string, object> { ["type"] = "string", ["enum"] = new List<object> { "original", "auto" } },
                            new Dictionary<string, object> { ["type"] = "integer", ["enum"] = ApiArgs.QualityMbit.Cast<object>().ToList() },
                        },
                    }),
                    P("fit", Str("How the picture fills the screen", ApiArgs.Fits)),
                })),
            new ToolSpec("navi_keys", "Presses keys of the remote in Navi (its pages or its player) while Navi is in front " +
                "(error otherwise): up, down, left, right, ok, back, play_pause …; 'menu' goes to Start like the Menu key.",
                Obj(new[]
                {
                    P("keys", new Dictionary<string, object>
                    {
                        ["type"] = "array", ["description"] = "Keys in order", ["minItems"] = 1, ["maxItems"] = ApiArgs.MaxKeys,
                        ["items"] = Str("A key", ApiArgs.Keys.Select(k => k.Key).ToList()),
                    }),
                }, "keys")),
            new ToolSpec("navi_tv_source", "Brings a source onto the TV: 'box' or 'live' (the TV box: the first source of category live), an external " +
                "source (console, player; id from config.sources) or HDMI1-4 / TV.",
                Obj(new[] { P("target", Str("box, an external source (e.g. ps5, switch) or HDMI1-4")) }, "target")),
            new ToolSpec("navi_tv_power", "Switches this TV on or to standby.", Obj(new[] { P("on", Bool("true: on, false: standby")) }, "on")),
            new ToolSpec("navi_tv_volume", "The TV's volume: give exactly one of level (0-100), step (e.g. 2 or -2) or mute (true/false).",
                Obj(new[]
                {
                    P("level", Int("Volume 0-100", 0, 100)),
                    P("step", Int("Steps up (positive) or down (negative), -20 to 20", -20, 20)),
                    P("mute", Bool("true: mute, false: unmute")),
                })),
            new ToolSpec("navi_tv_state", "The TV's power, input, volume and mute as its local API tells (null = unknown).", Obj()),
            new ToolSpec("navi_fairy_say", "Lets the fairy Navi show a short message on the TV (shown as given, so write it in the " +
                "household's language). Samsung TVs have no overlays: the message shows only while Navi is in front; front=true " +
                "opens Navi first.",
                Obj(new[]
                {
                    P("text", Str("Message, short")), P("seconds", Int("How long (1-60, default 6)", 1, 60)),
                    P("front", Bool("true: open Navi first when another app or input is shown (default false)")),
                }, "text")),
            new ToolSpec("navi_tv_guide", "Live TV programme guide (the channels shown in Navi: Swisscom ids, Wingo's or blue TV's guide on a TV): per channel the " +
                "broadcasts in a window with their ids, times in epoch ms (UTC). Use navi_tv_channel to switch.",
                Obj(new[] { P("from", Int("Start, epoch ms (default: now)", 0, null)), P("hours", Int("Length in hours, 1-6 (default 3)", 1, 6)) })),
            new ToolSpec("navi_home_scene", "Triggers a scene of the Home page, by its label as shown on the TV (e.g. Moodlight) or its entity id.",
                Obj(new[] { P("name", Str("Scene label or entity id")) }, "name")),
            new ToolSpec("navi_speakers", "The home's speakers music can play on (Sonos through Home Assistant, and the home's groups of " +
                "them): id, name, available, playing, title, artist, volume, who plays together.", Obj()),
            new ToolSpec("navi_speaker", "Controls a speaker of the home (id from navi_speakers): 'send' plays what plays now in Navi's music " +
                "(its album or playlist; or uri) there and pauses Navi, play/pause/toggle/next/previous, volume (0-100), group (members " +
                "play with it), ungroup.",
                Obj(new[]
                {
                    P("speaker", Str("Speaker id from navi_speakers")),
                    P("action", Str("What to do", ApiArgs.SpeakerActions)),
                    P("volume", Int("Volume 0-100 (action volume)", 0, 100)),
                    P("members", new Dictionary<string, object>
                    {
                        ["type"] = "array", ["description"] = "Speaker ids that join it (action group)", ["items"] = Str("A speaker id"),
                    }),
                    P("uri", Str("A music service uri to send instead of what plays (action send)")),
                }, "speaker", "action")),
            // Setup for agents: the same steps as the phone setup page (needs a paired token like every MCP call).
            new ToolSpec("navi_setup_list", "Setup of the services (Spotify, PlayStation, Nintendo, Jellyfin, Home Assistant, the Navi " +
                "box …): status and steps per service — texts, links to open (give them to the person, e.g. logins), values to copy, " +
                "input fields (key) for navi_setup_input. Texts are in the TV's UI language.", Obj()),
            new ToolSpec("navi_setup_input", "Sets a setup value (e.g. spotify/clientId, psn/npsso, nintendo/link, jellyfin/url). Answer: ok or an error message.",
                Obj(new[] { P("plugin", Str("Service id from navi_setup_list")), P("key", Str("Field (key) from navi_setup_list")), P("value", Str("Value")) },
                    "plugin", "key", "value")),
        };

        // ---- schema pieces ----------------------------------------------------------------------------------------------

        static KeyValuePair<string, Dictionary<string, object>> P(string name, Dictionary<string, object> schema) =>
            new KeyValuePair<string, Dictionary<string, object>>(name, schema);

        public static Dictionary<string, object> Obj(IEnumerable<KeyValuePair<string, Dictionary<string, object>>> props = null, params string[] required)
        {
            var p = new Dictionary<string, object>();
            foreach (var kv in props ?? Enumerable.Empty<KeyValuePair<string, Dictionary<string, object>>>()) p[kv.Key] = kv.Value;
            return new Dictionary<string, object>
            {
                ["type"] = "object", ["properties"] = p, ["required"] = required.Cast<object>().ToList(),
                // Unknown arguments are refused (ApiArgs): say so.
                ["additionalProperties"] = false,
            };
        }

        public static Dictionary<string, object> Str(string description, IReadOnlyList<string> enumValues = null)
        {
            var o = new Dictionary<string, object> { ["type"] = "string", ["description"] = description };
            if (enumValues != null) o["enum"] = enumValues.Cast<object>().ToList();
            return o;
        }

        static Dictionary<string, object> Bool(string description) => new Dictionary<string, object> { ["type"] = "boolean", ["description"] = description };

        static Dictionary<string, object> Int(string description, long? min, long? max)
        {
            var o = new Dictionary<string, object> { ["type"] = "integer", ["description"] = description };
            if (min != null) o["minimum"] = min.Value;
            if (max != null) o["maximum"] = max.Value;
            return o;
        }

        static Dictionary<string, object> Num(string description, double min, double max) =>
            new Dictionary<string, object> { ["type"] = "number", ["description"] = description, ["minimum"] = min, ["maximum"] = max };

        static Dictionary<string, object> TrackSchema(string description) => new Dictionary<string, object>
        {
            ["description"] = description,
            ["anyOf"] = new List<object>
            {
                new Dictionary<string, object> { ["type"] = "integer", ["minimum"] = 0 },
                new Dictionary<string, object> { ["type"] = "string" },
            },
        };
    }
}
