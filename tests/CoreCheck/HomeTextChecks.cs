using Navi.Core;
using Navi.Core.Content;
using static Check;

/// <summary>Android's HomeTextTest: how devices read, from EntityState's fields (the checks' texts are English).</summary>
static class HomeTextChecks
{
    static readonly HomeFeature[] Dimmable = { HomeFeature.Toggle, HomeFeature.Level };

    static EntityState Light(bool on, int? level, bool available = true, string name = "Deckenlicht") =>
        new EntityState("light.a", "x", on, available, name: name, level: level, controls: Dimmable, kind: DeviceKind.Light);

    static void Run()
    {
        // values
        Eq("…", HomeText.Value(null), "home text: unknown");
        Eq("–", HomeText.Value(Light(true, 75, available: false)), "home text: unavailable");
        Eq("75%", HomeText.Value(Light(true, 75)), "home text: a level");
        Eq("Off", HomeText.Value(Light(false, 0)), "home text: a light that is off");
        var cover = new EntityState("cover.a", "x", false, true, level: 0, controls: Dimmable, kind: DeviceKind.Cover);
        Eq("0%", HomeText.Value(cover), "home text: a closed cover");
        var heating = new EntityState("climate.a", "x", true, true, target: 21.5, current: 20.0, unit: "°C",
            controls: new[] { HomeFeature.Toggle, HomeFeature.Target }, kind: DeviceKind.Climate);
        Eq("21.5 °C", HomeText.Value(heating), "home text: the target");
        Eq("Off", HomeText.Value(heating.With(active: false)), "home text: heating off");
        var sensor = new EntityState("sensor.a", "12 °C · Cloudy", true, true, kind: DeviceKind.Sensor);
        Eq("12 °C · Cloudy", HomeText.Value(sensor), "home text: a sensor's display");

        // temperaturesWithoutNeedlessDecimals
        Eq("21 °C", HomeText.Temperature(21.0, null), "home text: whole");
        Eq("21 °C", HomeText.Temperature(21.02, "°C"), "home text: nearly whole");
        Eq("21.5 °C", HomeText.Temperature(21.5, "°C"), "home text: a half");
        Eq("70 °F", HomeText.Temperature(70.0, "°F"), "home text: another unit");

        // stateWords
        Eq("", HomeText.StateWord(null), "home text: no state word");
        Eq("Not reachable", HomeText.StateWord(Light(true, 50, available: false)), "home text: not reachable");
        Eq("On", HomeText.StateWord(Light(true, 50)), "home text: on");
        var blind = new EntityState("cover.a", "x", true, true, level: 40, controls: Dimmable, kind: DeviceKind.Cover);
        Eq("Position", HomeText.StateWord(blind), "home text: a position");
        Eq("Closed", HomeText.StateWord(new EntityState("cover.a", "x", true, true, level: 0, controls: Dimmable, kind: DeviceKind.Cover)), "home text: closed");
        var climate = new EntityState("climate.a", "x", true, true, controls: new[] { HomeFeature.Toggle, HomeFeature.Target }, kind: DeviceKind.Climate);
        Eq("Target temperature", HomeText.StateWord(climate), "home text: the target's word");
        Eq("Off", HomeText.StateWord(climate.With(active: false)), "home text: climate off");

        // namesWithoutTheirKind
        Eq("Deckenlicht", HomeText.Name(Light(true, 10), DeviceKind.Light), "home text: its own name");
        Eq(null, HomeText.Name(Light(true, 10, name: "light"), DeviceKind.Light), "home text: only its kind");
        Eq(null, HomeText.Name(Light(true, 10, name: " "), DeviceKind.Light), "home text: a blank name");
        Eq(null, HomeText.Name(null, DeviceKind.Light), "home text: no state");
    }
}
