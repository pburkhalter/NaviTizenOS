using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using static Check;

/// <summary>Android's McpToolsTest, case by case: Navi's own tools, their schemas and the parser behind them.</summary>
static class McpToolsChecks
{
    static readonly List<ToolSpec> Tools = McpTools.Base(new[] { "start", "watch", "series", "home", "settings", "phone" },
        new[] { "general", "look" });

    static ToolSpec Tool(string name) => Tools.First(t => t.Name == name);

    static Dictionary<string, object> Props(string name) => Tool(name).Schema.Obj("properties");

    static string Strings(List<object> a) => string.Join(",", a.Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)));

    static void Run()
    {
        TheContract();
        SchemasAreWellFormed();
        ArgumentsMatchTheParser();
        EnumsFollowThePlayer();
        LibraryToolsSayWhatTheParserTakes();
    }

    static void TheContract()
    {
        var names = Tools.Select(t => t.Name).ToList();
        Eq(names.Count, names.Distinct().Count(), "tool names are unique");
        foreach (var n in new[] { "navi_get_state", "navi_open_screen", "navi_play_media", "navi_player_state", "navi_player_control",
            "navi_keys", "navi_tv_power", "navi_tv_volume", "navi_tv_state", "navi_tv_source", "navi_launch_app", "navi_list_apps",
            "navi_fairy_say", "navi_home_scene", "navi_tv_guide", "navi_setup_list", "navi_setup_input",
            "navi_library_search", "navi_library_genres", "navi_continue_watching", "navi_item_details", "navi_set_played",
            "navi_set_favorite", "navi_request_media", "navi_my_requests", "navi_speakers", "navi_speaker", "navi_omni" })
            True(names.Contains(n), n + " is offered");
        foreach (var t in Tools) True(t.Name.StartsWith("navi_", StringComparison.Ordinal), t.Name + " starts with navi_");
    }

    static void SchemasAreWellFormed()
    {
        foreach (var t in Tools)
        {
            var s = t.Schema;
            Eq("object", s.Str("type"), t.Name + ": type object");
            Eq(false, s["additionalProperties"], t.Name + ": additionalProperties false");
            True(t.Description.Length > 20, t.Name + " says what it does");
            var p = s.Obj("properties");
            foreach (var r in s.Arr("required").Strings()) True(p.ContainsKey(r), t.Name + ": required " + r + " is a property");
            foreach (var kv in p)
            {
                var o = kv.Value as Dictionary<string, object>;
                True(o.Str("description").Length > 0, t.Name + "." + kv.Key + " has a description");
                True(o.ContainsKey("type") || o.ContainsKey("anyOf"), t.Name + "." + kv.Key + " has a type");
            }
        }
    }

    static void ArgumentsMatchTheParser()
    {
        // Every argument a schema names is one ApiArgs takes (it refuses unknown ones).
        var samples = new Dictionary<string, Action<Dictionary<string, object>>>
        {
            ["navi_play_media"] = o => { o["query"] = "x"; ApiArgs.Play(o); },
            ["navi_player_control"] = o => ApiArgs.Player(o),
            ["navi_omni"] = o => ApiArgs.Omni(o),
            ["navi_open_screen"] = o => ApiArgs.Navigate(o, new[] { "general" }),
            ["navi_tv_volume"] = o => ApiArgs.Volume(o),
            ["navi_library_search"] = o => ApiArgs.Library(o),
            ["navi_library_genres"] = o => ApiArgs.LibraryKind(o),
            ["navi_continue_watching"] = o => ApiArgs.ContinueLimit(o),
            ["navi_item_details"] = o => ApiArgs.LibraryItem(o),
            ["navi_set_played"] = o => ApiArgs.ItemFlag(o, "played"),
            ["navi_set_favorite"] = o => ApiArgs.ItemFlag(o, "favorite"),
            ["navi_request_media"] = o => ApiArgs.Request(o),
            ["navi_speaker"] = o => ApiArgs.Speaker(o),
        };
        foreach (var kv in samples)
            foreach (var k in Props(kv.Key).Keys)
            {
                try { kv.Value(new Dictionary<string, object> { [k] = null }); Pass(); }
                catch (ApiError e) { True(!e.Message.Contains("unknown argument"), kv.Key + ": '" + k + "' is known to the parser (" + e.Message + ")"); }
            }
    }

    static void EnumsFollowThePlayer()
    {
        var pc = Props("navi_player_control");
        Eq("pause,resume,toggle,stop,next,previous,forward,back", Strings(pc.Obj("action").Arr("enum")), "player actions");
        Eq("fit,fill,stretch", Strings(pc.Obj("fit").Arr("enum")), "player fits");
        Eq(6, pc.Obj("speed").Arr("enum").Count, "player speeds");
        var quality = pc.Obj("quality").Arr("anyOf");
        Eq("original,auto", Strings(quality[0].Arr("enum")), "player quality words");
        Eq("40,20,10,6,4,2", Strings(quality[1].Arr("enum")), "player quality steps");
        Eq(string.Join(",", ApiArgs.Keys.Select(k => k.Key)), Strings(Props("navi_keys").Obj("keys").Obj("items").Arr("enum")), "keys enum");
        Eq("general,look", Strings(Props("navi_open_screen").Obj("category").Arr("enum")), "settings categories");
        Eq("on", Strings(Tool("navi_tv_power").Schema.Arr("required")), "tv power needs on");
        Eq(string.Join(",", ApiArgs.SpeakerActions), Strings(Props("navi_speaker").Obj("action").Arr("enum")), "speaker actions");
        Eq("speaker,action", Strings(Tool("navi_speaker").Schema.Arr("required")), "a speaker action needs the speaker and the action");
    }

    static void LibraryToolsSayWhatTheParserTakes()
    {
        var ls = Props("navi_library_search");
        Eq("kind,query,genre,unplayed,resumable,sort,reversed,year,limit", string.Join(",", ls.Keys), "library search arguments");
        Eq("movie,series", Strings(ls.Obj("kind").Arr("enum")), "library kinds");
        Eq("name,added,released,rating,played", Strings(ls.Obj("sort").Arr("enum")), "library sorts");
        Eq((long)ApiArgs.LibraryMax, ls.Obj("limit")["maximum"], "library limit maximum");
        Eq(1L, ls.Obj("limit")["minimum"], "library limit minimum");
        Eq(0, Tool("navi_library_search").Schema.Arr("required").Count, "library search needs nothing");
        Eq("movie,series", Strings(Props("navi_library_genres").Obj("kind").Arr("enum")), "genres kinds");
        Eq((long)ApiArgs.LibraryMax, Props("navi_continue_watching").Obj("limit")["maximum"], "continue limit maximum");
        Eq("itemId", Strings(Tool("navi_item_details").Schema.Arr("required")), "item details needs itemId");
        // Every value the schema offers, the parser takes.
        foreach (var k in ApiArgs.Kinds)
            foreach (var s in ApiArgs.Sorts)
            {
                ApiArgs.Library(new Dictionary<string, object> { ["kind"] = k, ["sort"] = s, ["limit"] = (double)ApiArgs.LibraryMax });
                Pass();
            }
    }
}
