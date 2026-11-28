using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using static Check;

/// <summary>Android's HomeBoardTest: "Alle Geräte" (07): what counts as on, and the columns by room, name and kind.</summary>
static class HomeBoardChecks
{
    static readonly HomeFeature[] Toggle = { HomeFeature.Toggle };

    static EntityState St(string id, DeviceKind kind, bool on, string name, bool available = true) =>
        new EntityState(id, "x", on, available, name: name, controls: Toggle, kind: kind);

    static readonly Dictionary<string, EntityState> States = new[]
    {
        St("light.decke", DeviceKind.Light, true, "Deckenlicht"),
        St("light.stehlampe", DeviceKind.Light, false, "Stehlampe"),
        St("cover.jalousie", DeviceKind.Cover, true, "Jalousien"),
        St("climate.heizung", DeviceKind.Climate, true, "Heizung"),
        St("climate.klima", DeviceKind.Climate, true, "Klimaanlage", available: false),
        St("light.esstisch", DeviceKind.Light, true, "Esstisch"),
        St("switch.kaffee", DeviceKind.Switch, false, "Kaffeemaschine"),
        St("light.arbeit", DeviceKind.Light, true, "Arbeitslicht"),
        St("light.bad", DeviceKind.Light, false, "Badlicht"),
    }.ToDictionary(s => s.Id);

    static Room R(string id, string name, params string[] ids) => new Room(id, name, ids, ids.ToDictionary(i => i, i => States[i].Kind));

    static readonly List<Room> Rooms = new List<Room>
    {
        R("living", "Wohnzimmer", "light.decke", "light.stehlampe", "cover.jalousie", "climate.heizung", "climate.klima"),
        R("kitchen", "Küche", "light.esstisch", "switch.kaffee", "light.arbeit"),
        R("bath", "Bad", "light.bad"),
    };

    static readonly IComparer<string> Collator = StringComparer(new CultureInfo("de"));

    static IComparer<string> StringComparer(CultureInfo c) => System.StringComparer.Create(c, false);

    static EntityState Lookup(string id) => States.TryGetValue(id, out var s) ? s : null;

    static readonly IReadOnlyList<HomeBoard.Device> Devices = HomeBoard.Devices(Rooms, Lookup, id => id);

    static IReadOnlyList<HomeBoard.Group> Groups(HomeBoard.Sort sort, bool onlyOn = false, int per = 8) =>
        HomeBoard.Groups(Devices, sort, onlyOn, per, k => k.ToString().ToUpperInvariant(), Collator);

    static string Ids(HomeBoard.Group g) => string.Join(",", g.Devices.Select(d => d.Id));
    static string Names(HomeBoard.Group g) => string.Join(",", g.Devices.Select(d => d.Name));

    static void Run()
    {
        // whatCountsAsOn
        True(HomeBoard.IsOn(States["light.decke"]), "board: a light that is on");
        Eq(false, HomeBoard.IsOn(States["light.stehlampe"]), "board: a light that is off");
        // A cover that is open is not "an", nor is a device that cannot be reached, nor one not known yet.
        Eq(false, HomeBoard.IsOn(States["cover.jalousie"]), "board: an open cover is not on");
        Eq(false, HomeBoard.IsOn(States["climate.klima"]), "board: unreachable is not on");
        Eq(false, HomeBoard.IsOn(null), "board: unknown is not on");
        True(HomeBoard.IsOn(States["climate.heizung"]), "board: heating that runs");

        // devicesKeepTheHomesOrderOnce
        var twice = Rooms.Concat(new[] { R("again", "Nochmals", "light.decke") }).ToList();
        var list = HomeBoard.Devices(twice, Lookup, id => id);
        Eq(9, list.Count, "board: each device once");
        Eq("Deckenlicht,Stehlampe,Jalousien", string.Join(",", list.Take(3).Select(d => d.Name)), "board: the home's order");
        // A device without a state yet: its room's kind and the home's name for it.
        var unknown = HomeBoard.Devices(new[] { new Room("r", "R", new[] { "fan.x" }, new Dictionary<string, DeviceKind> { ["fan.x"] = DeviceKind.Fan }) },
            _ => null, _ => "Fan X");
        Eq(DeviceKind.Fan, unknown.Single().Kind, "board: the room's kind before a state");
        Eq("Fan X", unknown.Single().Name, "board: the home's name before a state");
        Eq(false, unknown.Single().On, "board: not on before a state");

        // byRoomInTheHomesOrder
        var g = Groups(HomeBoard.Sort.Room);
        Eq("Wohnzimmer,Küche,Bad", string.Join(",", g.Select(x => x.Title)), "board: rooms in the home's order");
        Eq("light.decke,light.stehlampe,cover.jalousie,climate.heizung,climate.klima", Ids(g[0]), "board: a room's devices in order");

        // onlyOnDropsEmptyColumns
        g = Groups(HomeBoard.Sort.Room, onlyOn: true);
        Eq("Wohnzimmer,Küche", string.Join(",", g.Select(x => x.Title)), "board: only on drops empty rooms");
        Eq("light.decke,climate.heizung", Ids(g[0]), "board: only on, living room");
        Eq("light.esstisch,light.arbeit", Ids(g[1]), "board: only on, kitchen");

        // byNameInColumnsTitledByInitials
        g = Groups(HomeBoard.Sort.Name, per: 4);
        Eq("Arbeitslicht,Badlicht,Deckenlicht,Esstisch", Names(g[0]), "board: by name, first column");
        Eq("A – E", g[0].Title, "board: by name, initials");
        Eq("Heizung,Jalousien,Kaffeemaschine,Klimaanlage", Names(g[1]), "board: by name, second column");
        Eq("H – K", g[1].Title, "board: by name, second initials");
        Eq("S", g[2].Title, "board: one initial");
        Eq(3, g.Count, "board: three columns");

        // byKindLightsFirstThenByName
        g = Groups(HomeBoard.Sort.Kind);
        Eq("LIGHT,COVER,CLIMATE,SWITCH", string.Join(",", g.Select(x => x.Title)), "board: kinds, lights first");
        Eq("Arbeitslicht,Badlicht,Deckenlicht,Esstisch,Stehlampe", Names(g[0]), "board: lights by name");
        Eq("Heizung,Klimaanlage", Names(g[2]), "board: climate by name");
    }
}
