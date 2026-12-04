using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Plugins.HomeAssistant;
using static Check;

/// <summary>Android's HaSpeakersTest (5999e5b): the Musik page's speakers — Sonos players and groups of them, their media, the actions.</summary>
static class HaSpeakersChecks
{
    static string Device(string id, string name, string area) =>
        "{\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"area_id\":\"" + area + "\",\"name_by_user\":null}";

    static string Entity(string id, string platform, string device = null, bool hidden = false) =>
        "{\"ei\":\"" + id + "\",\"pl\":\"" + platform + "\"" + (device != null ? ",\"di\":\"" + device + "\"" : "") + (hidden ? ",\"hb\":true" : "") + "}";

    static List<object> A(string json) => (List<object>)Json.Parse(json);

    static HaRegistry Registry() => HaRegistry.Parse(
        A("[{\"area_id\":\"living\",\"name\":\"Wohnzimmer\"},{\"area_id\":\"office\",\"name\":\"Büro\"}]"),
        null,
        A("[" + string.Join(",", Device("d1", "Lautsprecher Büro", "office"), Device("d2", "Lautsprecher Wohnzimmer", "living"),
            Device("d3", "HomePod Küche", "living"), Device("d4", "Echo Dot Küche", "living"), Device("d5", "Fernseher", "living")) + "]"),
        O("{\"entities\":[" + string.Join(",",
            Entity("media_player.lautsprecher_buro", "sonos", "d1"),
            Entity("media_player.lautsprecher_wohnzimmer", "sonos", "d2", hidden: true),
            Entity("media_player.homepod_kuche", "apple_tv", "d3"),
            Entity("media_player.echo_kuche", "esphome", "d4"),
            Entity("media_player.fernseher", "samsungtv", "d5"),
            Entity("media_player.wohnung", "group"),
            Entity("media_player.halb", "group")) + "]}"));

    static RawState Raw(string state, string attrs) => new RawState(state, O(attrs));

    static void Run()
    {
        SonosAndTheirGroupsAreTheSpeakers();
        APlayersMediaWithItsPictureAndGroup();
        TheSpeakersActions();
    }

    static void SonosAndTheirGroupsAreTheSpeakers()
    {
        var raws = new Dictionary<string, RawState>
        {
            ["media_player.wohnung"] = Raw("idle",
                "{\"friendly_name\":\"Wohnung\",\"entity_id\":[\"media_player.lautsprecher_wohnzimmer\",\"media_player.lautsprecher_buro\"]}"),
            // A group with a TV in it plays no Spotify link: none.
            ["media_player.halb"] = Raw("idle", "{\"friendly_name\":\"Halb\",\"entity_id\":[\"media_player.lautsprecher_buro\",\"media_player.fernseher\"]}"),
        };
        var list = HaStates.Speakers(Registry().Players, raws, id => id);
        // The room order (Wohnzimmer before Büro), the device's name (a hidden entity too); HomePod, Echo and TV are none.
        Eq("Lautsprecher Wohnzimmer|Lautsprecher Büro|Wohnung", string.Join("|", list.Select(s => s.Name)), "HA speakers: names in room order");
        var g = list.Last();
        True(g.Group, "HA speakers: the group is one");
        Eq("media_player.lautsprecher_wohnzimmer,media_player.lautsprecher_buro", string.Join(",", g.Members), "HA speakers: group members");
        True(!list.First().Group, "HA speakers: a Sonos is no group");
    }

    static void APlayersMediaWithItsPictureAndGroup()
    {
        var m = HaStates.Media("playing", O("{\"media_title\":\"Lichtung\",\"media_artist\":\"Lena Merten\",\"media_album_name\":\"Waldlicht\"," +
            "\"entity_picture\":\"/api/media_player_proxy/media_player.x?token=abc\",\"media_position\":134.5,\"media_duration\":245," +
            "\"media_position_updated_at\":\"2026-11-29T10:00:00+00:00\",\"group_members\":[\"media_player.a\",\"media_player.b\"]}"), "http://ha.test:8123");
        True(m.Playing, "HA media: playing");
        Eq("Lichtung", m.Title, "HA media: title");
        Eq("http://ha.test:8123/api/media_player_proxy/media_player.x?token=abc", m.Image, "HA media: picture made absolute");
        Eq(134_500L, m.PositionMs, "HA media: position");
        Eq(245_000L, m.DurationMs, "HA media: duration");
        Eq(DateTimeOffset.Parse("2026-11-29T10:00:00Z").ToUnixTimeMilliseconds(), m.At, "HA media: position's time");
        Eq("media_player.a,media_player.b", string.Join(",", m.Grouped), "HA media: grouped");
        // Alone: no group; a picture that is no address: none.
        var alone = HaStates.Media("idle", O("{\"group_members\":[\"media_player.a\"],\"entity_picture\":\"x\"}"), "");
        True(!alone.Playing, "HA media alone: not playing");
        Eq(0, alone.Grouped.Count, "HA media alone: no group");
        Eq(null, alone.Image, "HA media alone: no picture");
        // Map carries it on a media player only, while available.
        var st = HaStates.Map("media_player.x", Raw("paused", "{\"media_title\":\"Lichtung\"}"));
        Eq("Lichtung", st.Media?.Title, "HA map: a player's media");
        Eq(null, HaStates.Map("media_player.x", Raw("unavailable", "{}")).Media, "HA map: an unavailable player has none");
        Eq(null, HaStates.Map("light.x", Raw("on", "{}")).Media, "HA map: a light has none");
    }

    static void TheSpeakersActions()
    {
        var p = HaServices.PlayLink("media_player.lautsprecher_buro", "https://open.spotify.com/album/abc");
        Eq("/api/services/media_player/play_media", p.Path, "HA play link: path");
        Eq("https://open.spotify.com/album/abc", p.Data["media_content_id"], "HA play link: the link");
        Eq("music", p.Data["media_content_type"], "HA play link: type");
        Eq("replace", p.Data["enqueue"], "HA play link: replaces the queue");
        Eq("/api/services/media_player/media_play_pause", HaServices.Transport("media_player.x", MusicControl.Toggle).Path, "HA transport toggle");
        Eq("/api/services/media_player/media_next_track", HaServices.Transport("media_player.x", MusicControl.Next).Path, "HA transport next");
        var j = HaServices.Join("media_player.a", new[] { "media_player.b" });
        Eq("/api/services/media_player/join", j.Path, "HA join: path");
        Eq("[\"media_player.b\"]", Json.Write(j.Data["group_members"]), "HA join: members");
        Eq("/api/services/media_player/unjoin", HaServices.Unjoin("media_player.b").Path, "HA unjoin: path");
    }
}
