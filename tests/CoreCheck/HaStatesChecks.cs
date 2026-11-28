using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Plugins.HomeAssistant;
using static Check;
using static HaFixtures;
using static Navi.Core.HomeFeature;

/// <summary>Android's HaStatesTest: Home Assistant states → tile text, level, climate values, detail, controls and kind.</summary>
static class HaStatesChecks
{
    static Dictionary<string, RawState> raws;

    static EntityState Map(string id, string area = null)
    {
        var raw = raws[id];
        return HaStates.Map(id, raw, HaStates.MembersOn(id, raw, raws), "°C", area);
    }

    static void Controls(IEnumerable<HomeFeature> want, EntityState s, string what) => Set(want, s.Controls, what + ": controls");

    static void Run()
    {
        raws = States();
        DimmableLightOnWithColourTemperature();
        DimmableLightOffHasLevelZero();
        OnOffLightHasNoLevel();
        ColourLight();
        LightGroupCountsMembersOn();
        CoverWithPosition();
        CoverWithoutPosition();
        Climate();
        ClimateStepDefaultsByUnit();
        UnavailableClimateKeepsItsControlsButNoValues();
        Fan();
        MediaPlayer();
        ScenesAndScriptsAreAvailableAlthoughUnknown();
        SceneMembersOnlyForScenes();
        Weather();
        WeatherConditions();
        SwitchOff();
        StripPrefix();
        ValidIds();
        KindsFromTheDomain();
        AnOptimisticCopyKeepsEverythingElse();
        SameIgnoresNothingTheLauncherShows();
        JsonNullAttributesCountAsMissing();
    }

    static void DimmableLightOnWithColourTemperature()
    {
        var s = Map("light.stube_deckenlicht", area: "Stube");
        Eq("Deckenlicht", s.Name, "HA light: the room's name cut off");
        Eq(75, s.Level, "HA light: level 191/255");
        Eq("75%", s.Display, "HA light: display");
        Eq("Warm white", s.Detail, "HA light: detail");
        Controls(new[] { Toggle, Level }, s, "HA light");
        True(s.Active, "HA light: active");
        True(s.Available, "HA light: available");
        True(s.Target == null, "HA light: no target");
    }

    static void DimmableLightOffHasLevelZero()
    {
        var s = Map("light.leselampe");
        Eq("Leselampe", s.Name, "HA light off: name");
        Eq(0, s.Level, "HA light off: level 0");
        Eq("off", s.Display, "HA light off: display");
        True(s.Detail == null, "HA light off: no detail");
        Controls(new[] { Toggle, Level }, s, "HA light off");
        True(!s.Active, "HA light off: not active");
    }

    static void OnOffLightHasNoLevel()
    {
        var s = Map("light.nachtlicht");
        Controls(new[] { Toggle }, s, "HA on/off light");
        True(s.Level == null, "HA on/off light: no level");
        Eq("on", s.Display, "HA on/off light: display");
    }

    static void ColourLight()
    {
        Eq("Colour", Map("light.farbband").Detail, "HA colour light: detail");
        Eq(100, Map("light.farbband").Level, "HA colour light: level");
    }

    static void LightGroupCountsMembersOn()
    {
        var s = Map("light.stube_alle");
        Eq("1 on", s.Display, "HA light group: the ceiling light is on, the reading lamp off");
        Eq(75, s.Level, "HA light group: level");
        Seq(new[] { "light.stube_deckenlicht", "light.leselampe" }, HaStates.GroupMembers("light.stube_alle", raws["light.stube_alle"]), "HA light group: members");
    }

    static void CoverWithPosition()
    {
        var s = Map("cover.stube_jalousie", area: "Stube");
        Eq("Jalousie", s.Name, "HA cover: name");
        Eq(40, s.Level, "HA cover: level");
        Eq("40%", s.Display, "HA cover: display");
        Eq("Position", s.Detail, "HA cover: detail");
        Controls(new[] { Toggle, Level }, s, "HA cover");
        True(s.Active, "HA cover: open is active");
    }

    static void CoverWithoutPosition()
    {
        var s = Map("cover.garagentor");
        Eq("closed", s.Display, "HA cover without position: display");
        Controls(new[] { Toggle }, s, "HA cover without position");
        True(s.Level == null, "HA cover without position: no level");
        True(s.Detail == null, "HA cover without position: no detail");
        True(!s.Active, "HA cover without position: closed is not active");
    }

    static void Climate()
    {
        var s = Map("climate.stube_thermostat");
        Eq(21.0, s.Target, "HA climate: target");
        Eq(20.4, s.Current, "HA climate: current");
        Eq(5.0, s.Min, "HA climate: min");
        Eq(25.0, s.Max, "HA climate: max");
        Eq(0.5, s.Step, "HA climate: step");
        Eq("°C", s.Unit, "HA climate: unit");
        Eq("Heat", s.Detail, "HA climate: detail");
        Eq("20.4 °C", s.Display, "HA climate: display");
        Eq("20°", s.Value, "HA climate: value");
        Controls(new[] { Toggle, Target }, s, "HA climate");
        True(s.Active, "HA climate: active");
        True(s.Level == null, "HA climate: no level");
    }

    static void ClimateStepDefaultsByUnit()
    {
        var raw = new RawState("heat", O(@"{""temperature"":70,""supported_features"":1}"));
        Eq(1.0, HaStates.Map("climate.x", raw, unit: "°F").Step, "HA climate step °F");
        Eq(0.5, HaStates.Map("climate.x", raw, unit: "°C").Step, "HA climate step °C");
        Controls(new[] { Target }, HaStates.Map("climate.x", raw), "HA climate without modes");
    }

    static void UnavailableClimateKeepsItsControlsButNoValues()
    {
        var s = Map("climate.klimaanlage");
        True(!s.Available, "HA unavailable climate: not available");
        True(!s.Active, "HA unavailable climate: not active");
        Eq("not connected", s.Display, "HA unavailable climate: display");
        True(s.Target == null, "HA unavailable climate: no target");
        True(s.Detail == null, "HA unavailable climate: no detail");
        Controls(new[] { Toggle, Target }, s, "HA unavailable climate");
    }

    static void Fan()
    {
        var s = Map("fan.ventilator");
        Eq(66, s.Level, "HA fan: level");
        Eq("66%", s.Display, "HA fan: display");
        Controls(new[] { Toggle, Level }, s, "HA fan");
    }

    static void MediaPlayer()
    {
        var s = Map("media_player.fernseher");
        Eq(25, s.Level, "HA media: volume");
        Eq("playing", s.Display, "HA media: display");
        Eq("Abendnachrichten", s.Detail, "HA media: title");
        Controls(new[] { Toggle, Level }, s, "HA media");
        True(s.Active, "HA media: active");
    }

    static void ScenesAndScriptsAreAvailableAlthoughUnknown()
    {
        var scene = Map("scene.alles_aus");
        True(scene.Available, "HA scene: available although unknown");
        Eq("", scene.Display, "HA scene: display");
        Controls(new[] { Activate }, scene, "HA scene");
        var script = Map("script.guten_morgen");
        True(script.Available, "HA script: available");
        Controls(new[] { Activate }, script, "HA script");
        // A scene's entity_id attribute lists what it sets; it is no light group.
        True(HaStates.MembersOn("scene.alles_aus", raws["scene.alles_aus"], raws) == null, "HA scene is no light group");
    }

    static void SceneMembersOnlyForScenes()
    {
        Seq(new[] { "light.stube_deckenlicht", "cover.stube_jalousie" }, HaStates.SceneMembers("scene.stube_filmabend", raws["scene.stube_filmabend"]), "HA scene members");
        Eq(0, HaStates.SceneMembers("scene.stube_entspannen", raws["scene.stube_entspannen"]).Count, "HA Hue scene: no members");
        // A light group's entity_id lists members, but it is no scene; scripts carry no steps.
        Eq(0, HaStates.SceneMembers("light.stube_alle", raws["light.stube_alle"]).Count, "HA light group: no scene members");
        Eq(0, HaStates.SceneMembers("script.guten_morgen", raws["script.guten_morgen"]).Count, "HA script: no scene members");
        Eq(0, HaStates.SceneMembers("scene.missing", null).Count, "HA missing scene: no members");
    }

    static void Weather()
    {
        var s = Map("weather.zuhause");
        Eq("12 °C · " + Strings.T("homeassistant.weather.partly_cloudy"), s.Display, "HA weather: display");
        Eq("12°", s.Value, "HA weather: value");
        Eq("partly_cloudy_day", s.Icon, "HA weather: icon");
        Eq(WeatherCondition.PartlyCloudy, s.Weather, "HA weather: condition");
        Eq(Strings.T("homeassistant.weather.partly_cloudy"), s.WeatherText, "HA weather: the condition on its own, for Start's card");
        Eq(false, s.WeatherNight, "HA weather: not the service's night");
        Eq(0, s.Controls.Count, "HA weather: no controls");
    }

    /// <summary>Android's weatherConditions: every Home Assistant state as Navi's neutral condition; clear-night is night.</summary>
    static void WeatherConditions()
    {
        var all = new Dictionary<string, WeatherCondition>
        {
            ["sunny"] = WeatherCondition.Clear, ["clear-night"] = WeatherCondition.Clear,
            ["partlycloudy"] = WeatherCondition.PartlyCloudy, ["windy"] = WeatherCondition.PartlyCloudy,
            ["cloudy"] = WeatherCondition.Cloudy, ["windy-variant"] = WeatherCondition.Cloudy, ["exceptional"] = WeatherCondition.Cloudy,
            ["fog"] = WeatherCondition.Fog, ["rainy"] = WeatherCondition.Rain, ["pouring"] = WeatherCondition.Rain,
            ["snowy-rainy"] = WeatherCondition.Sleet, ["hail"] = WeatherCondition.Sleet, ["snowy"] = WeatherCondition.Snow,
            ["lightning"] = WeatherCondition.Thunder, ["lightning-rainy"] = WeatherCondition.Thunder, ["tornado"] = WeatherCondition.Cloudy,
        };
        foreach (var kv in all) Eq(kv.Value, HaStates.Condition(kv.Key), "HA condition " + kv.Key);
        var night = HaStates.Map("weather.x", new RawState("clear-night", new Dictionary<string, object> { ["temperature"] = 4.2 }));
        Eq(WeatherCondition.Clear, night.Weather, "HA clear-night: clear");
        Eq(true, night.WeatherNight, "HA clear-night: the service's night");
        // Unavailable: no condition (the card shows Zuhause's own art).
        Eq(null, HaStates.Map("weather.x", new RawState("unavailable", null)).Weather, "HA weather unavailable: no condition");
        Eq(null, HaStates.Map("weather.x", new RawState("unavailable", null)).WeatherText, "HA weather unavailable: no condition's words");
        Eq(null, HaStates.Map("light.x", new RawState("on", null)).WeatherText, "HA light: no condition's words");
        Eq(null, Map("light.stube_deckenlicht").Weather, "HA light: no condition");
    }

    static void SwitchOff()
    {
        var s = Map("switch.steckdose");
        Eq("off", s.Display, "HA switch: display");
        Controls(new[] { Toggle }, s, "HA switch");
        True(!s.Active, "HA switch: not active");
    }

    static void StripPrefix()
    {
        Eq("Deckenlicht", HaStates.StripPrefix("Stube Deckenlicht", "Stube"), "HA strip: space");
        Eq("Deckenlicht", HaStates.StripPrefix("Stube: Deckenlicht", "Stube"), "HA strip: colon");
        Eq("Deckenlicht", HaStates.StripPrefix("stube deckenlicht", "Stube"), "HA strip: any case, capitalised");
        Eq("Stubenlicht", HaStates.StripPrefix("Stubenlicht", "Stube"), "HA strip: no word boundary");
        Eq("Stube", HaStates.StripPrefix("Stube", "Stube"), "HA strip: nothing would remain");
        Eq("Stube ", HaStates.StripPrefix("Stube ", "Stube"), "HA strip: only a separator would remain");
    }

    static void ValidIds()
    {
        True(HaStates.ValidId("light.stube_deckenlicht"), "HA valid id");
        True(HaStates.ValidId("sensor.temp_2"), "HA valid id with digit");
        True(!HaStates.ValidId("light"), "HA invalid id: no object id");
        True(!HaStates.ValidId("Light.Stube"), "HA invalid id: upper case");
        True(!HaStates.ValidId("light.stube__licht"), "HA invalid id: double underscore");
        True(!HaStates.ValidId("light._stube"), "HA invalid id: leading underscore");
        True(!HaStates.ValidId("light.stube_"), "HA invalid id: trailing underscore");
        True(!HaStates.ValidId("light.stube licht"), "HA invalid id: space");
        True(!HaStates.ValidId("light.stube\n"), "HA invalid id: a line break at the end (Tizen: .NET's $)");
    }

    static void KindsFromTheDomain()
    {
        // Every state carries its kind; Navi never reads the domain from the id.
        var expected = new Dictionary<string, DeviceKind>
        {
            ["light.stube_deckenlicht"] = DeviceKind.Light, ["cover.stube_jalousie"] = DeviceKind.Cover,
            ["climate.stube_thermostat"] = DeviceKind.Climate, ["fan.ventilator"] = DeviceKind.Fan,
            ["media_player.fernseher"] = DeviceKind.Media, ["switch.steckdose"] = DeviceKind.Switch,
            ["weather.zuhause"] = DeviceKind.Weather, ["scene.alles_aus"] = DeviceKind.Scene,
            ["script.guten_morgen"] = DeviceKind.Script,
        };
        foreach (var kv in expected) Eq(kv.Value, Map(kv.Key).Kind, "HA kind of " + kv.Key);
        Eq(DeviceKind.Switch, HaStates.Kind("input_boolean.night_mode"), "HA kind input_boolean");
        Eq(DeviceKind.Switch, HaStates.Kind("group.lights"), "HA kind group");
        Eq(DeviceKind.Sensor, HaStates.Kind("binary_sensor.presence"), "HA kind binary_sensor");
        Eq(DeviceKind.Sensor, HaStates.Kind("sensor.temperature"), "HA kind sensor");
        Eq(DeviceKind.Button, HaStates.Kind("input_button.ring"), "HA kind input_button");
        Eq(DeviceKind.Climate, HaStates.Kind("water_heater.boiler"), "HA kind water_heater");
        Eq(DeviceKind.Other, HaStates.Kind("vacuum.robi"), "HA kind vacuum");
        Eq(DeviceKind.Other, HaStates.Kind("nodomain"), "HA kind without domain");
    }

    static void AnOptimisticCopyKeepsEverythingElse()
    {
        var a = Map("light.stube_deckenlicht", area: "Stube");
        var b = a.With(active: false, level: 0);
        Eq(a.With(active: b.Active, level: b.Level), b, "HA optimistic copy");
        Eq(a.Name, b.Name, "HA optimistic copy: name");
        Eq(a.Kind, b.Kind, "HA optimistic copy: kind");
        Set(a.Controls, b.Controls, "HA optimistic copy: controls");
        True(!HaStates.Same(a, b), "HA optimistic copy differs");
    }

    static void SameIgnoresNothingTheLauncherShows()
    {
        var a = Map("light.stube_deckenlicht");
        True(HaStates.Same(a, Map("light.stube_deckenlicht")), "HA same: equal maps");
        True(!HaStates.Same(null, a), "HA same: nothing shown yet");
        True(!HaStates.Same(a, Map("light.stube_deckenlicht", area: "Stube")), "HA same: the name differs");
    }

    static void JsonNullAttributesCountAsMissing()
    {
        // Diffs carry JSON nulls ("brightness": null when a light goes off).
        var raw = new RawState("on", O(@"{""brightness"":null,""supported_color_modes"":[""brightness""],""friendly_name"":null}"));
        var s = HaStates.Map("light.x", raw);
        True(s.Level == null, "HA JSON null: no level");
        True(s.Name == null, "HA JSON null: no name");
        Eq("on", s.Display, "HA JSON null: display");
    }
}
