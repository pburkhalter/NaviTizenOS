using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Plugins.HomeAssistant;
using static Check;

/// <summary>Android's HaServicesTest: which action switches, dims or sets an entity.</summary>
static class HaServicesChecks
{
    static void Call(ServiceCall c, string path, string body, string what)
    {
        if (c == null) { Fail(what + ": no call"); return; }
        Eq(path, c.Path, what + ": path");
        // Compare as parsed JSON (key order does not matter), exactly as it goes over the wire.
        Eq(Canon(O(body)), Canon(O(Json.Write(c.Data))), what + ": body");
    }

    static string Canon(Dictionary<string, object> o) =>
        string.Join(",", o.Keys.OrderBy(k => k, System.StringComparer.Ordinal).Select(k => k + "=" + Json.Write(o[k])));

    static void Run()
    {
        ASceneRunsOnlyASceneLikeEntityItsNaturalWay();
        TurnByDomain();
        ClimateTurnUsesHvacModesWithoutTurnOnSupport();
        LevelByDomain();
        Target();
    }

    /// <summary>Android's aSceneRunsOnlyASceneLikeEntityItsNaturalWay (security review 2026-11-28).</summary>
    static void ASceneRunsOnlyASceneLikeEntityItsNaturalWay()
    {
        Call(HaServices.Scene("", "script.mood_light"), "/api/services/script/turn_on", @"{""entity_id"":""script.mood_light""}", "HA scene script");
        Call(HaServices.Scene("", "scene.abend"), "/api/services/scene/turn_on", @"{""entity_id"":""scene.abend""}", "HA scene scene");
        Call(HaServices.Scene("", "automation.gute_nacht"), "/api/services/automation/trigger", @"{""entity_id"":""automation.gute_nacht""}", "HA scene automation");
        Call(HaServices.Scene("", "input_button.klingel"), "/api/services/input_button/press", @"{""entity_id"":""input_button.klingel""}", "HA scene input_button");
        Call(HaServices.Scene("", "light.a"), "/api/services/light/toggle", @"{""entity_id"":""light.a""}", "HA scene light");
        Call(HaServices.Scene("input_boolean.turn_on", "input_boolean.night_mode"), "/api/services/input_boolean/turn_on",
            @"{""entity_id"":""input_boolean.night_mode""}", "HA scene input_boolean on");
        Call(HaServices.Scene("script.turn_on", "script.a"), "/api/services/script/turn_on", @"{""entity_id"":""script.a""}", "HA scene script's service");
        Call(HaServices.Scene("switch.turn_off", "switch.a"), "/api/services/switch/turn_off", @"{""entity_id"":""switch.a""}", "HA scene switch off");
        // Never through a scene: other domains, other services, a service of another domain, no entity.
        foreach (var (a, e) in new[]
        {
            ("", "lock.haustuer"), ("lock.unlock", "lock.haustuer"), ("", "cover.garage"), ("", "alarm_control_panel.home"),
            ("homeassistant.restart", ""), ("homeassistant.restart", "script.a"), ("shell_command.wipe", "script.a"),
            ("script.turn_off", "script.a"), ("light.turn_on", "switch.a"), ("scene.turn_on", "scene."),
        })
            True(HaServices.Scene(a, e) == null, "HA scene refused: '" + a + "' on '" + e + "'");
    }

    static void TurnByDomain()
    {
        Call(HaServices.Turn("light.a", true), "/api/services/light/turn_on", @"{""entity_id"":""light.a""}", "HA turn light on");
        Call(HaServices.Turn("switch.a", false), "/api/services/switch/turn_off", @"{""entity_id"":""switch.a""}", "HA turn switch off");
        Call(HaServices.Turn("fan.a", true), "/api/services/fan/turn_on", @"{""entity_id"":""fan.a""}", "HA turn fan on");
        Call(HaServices.Turn("media_player.tv", false), "/api/services/media_player/turn_off", @"{""entity_id"":""media_player.tv""}", "HA turn media off");
        Call(HaServices.Turn("cover.a", true), "/api/services/cover/open_cover", @"{""entity_id"":""cover.a""}", "HA turn cover open");
        Call(HaServices.Turn("cover.a", false), "/api/services/cover/close_cover", @"{""entity_id"":""cover.a""}", "HA turn cover close");
        Call(HaServices.Turn("script.a", false), "/api/services/script/turn_off", @"{""entity_id"":""script.a""}", "HA turn script off");
        Call(HaServices.Turn("scene.a", true), "/api/services/scene/turn_on", @"{""entity_id"":""scene.a""}", "HA turn scene on");
        Call(HaServices.Turn("button.a", true), "/api/services/button/press", @"{""entity_id"":""button.a""}", "HA turn button");
        True(HaServices.Turn("scene.a", false) == null, "HA turn scene off: none");
        True(HaServices.Turn("sensor.a", true) == null, "HA turn sensor: none");
    }

    static void ClimateTurnUsesHvacModesWithoutTurnOnSupport()
    {
        var full = O(@"{""supported_features"":385,""hvac_modes"":[""off"",""heat""]}");
        Call(HaServices.Turn("climate.a", true, full), "/api/services/climate/turn_on", @"{""entity_id"":""climate.a""}", "HA climate on with support");
        Call(HaServices.Turn("climate.a", false, full), "/api/services/climate/turn_off", @"{""entity_id"":""climate.a""}", "HA climate off with support");
        var old = O(@"{""supported_features"":1,""hvac_modes"":[""off"",""cool"",""heat""]}");
        Call(HaServices.Turn("climate.a", true, old), "/api/services/climate/set_hvac_mode", @"{""entity_id"":""climate.a"",""hvac_mode"":""heat""}", "HA climate on by mode");
        Call(HaServices.Turn("climate.a", false, old), "/api/services/climate/set_hvac_mode", @"{""entity_id"":""climate.a"",""hvac_mode"":""off""}", "HA climate off by mode");
        Call(HaServices.Turn("climate.a", true, null), "/api/services/climate/turn_on", @"{""entity_id"":""climate.a""}", "HA climate on unknown");
    }

    static void LevelByDomain()
    {
        Call(HaServices.Level("light.a", 55), "/api/services/light/turn_on", @"{""entity_id"":""light.a"",""brightness_pct"":55}", "HA level light");
        Call(HaServices.Level("light.a", 0), "/api/services/light/turn_off", @"{""entity_id"":""light.a""}", "HA level light 0");
        Call(HaServices.Level("light.a", 150), "/api/services/light/turn_on", @"{""entity_id"":""light.a"",""brightness_pct"":100}", "HA level light capped");
        Call(HaServices.Level("cover.a", 30), "/api/services/cover/set_cover_position", @"{""entity_id"":""cover.a"",""position"":30}", "HA level cover");
        Call(HaServices.Level("cover.a", -5), "/api/services/cover/set_cover_position", @"{""entity_id"":""cover.a"",""position"":0}", "HA level cover floor");
        Call(HaServices.Level("fan.a", 40), "/api/services/fan/set_percentage", @"{""entity_id"":""fan.a"",""percentage"":40}", "HA level fan");
        Call(HaServices.Level("fan.a", 0), "/api/services/fan/turn_off", @"{""entity_id"":""fan.a""}", "HA level fan 0");
        Call(HaServices.Level("media_player.tv", 25), "/api/services/media_player/volume_set", @"{""entity_id"":""media_player.tv"",""volume_level"":0.25}", "HA level volume");
        True(HaServices.Level("switch.a", 50) == null, "HA level switch: none");
    }

    static void Target()
    {
        Call(HaServices.Target("climate.a", 21.5), "/api/services/climate/set_temperature", @"{""entity_id"":""climate.a"",""temperature"":21.5}", "HA target climate");
        True(HaServices.Target("light.a", 21.5) == null, "HA target light: none");
    }
}
