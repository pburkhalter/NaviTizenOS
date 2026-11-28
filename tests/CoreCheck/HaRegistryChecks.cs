using System.Linq;
using Navi.Core;
using Navi.Core.Plugins.HomeAssistant;
using static Check;
using static HaFixtures;

/// <summary>Android's HaRegistryTest: rooms, their devices and scenes from the four registry lists.</summary>
static class HaRegistryChecks
{
    static HaRegistry Parse(bool withFloors = true) => HaRegistry.Parse(
        Array("areas.json"), withFloors ? Array("floors.json") : null, Array("devices.json"), Obj("entities_display.json"), loadedAt: 42);

    static void Run()
    {
        RoomsFollowFloorsThenAreaOrder();
        RoomsTellTheKindOfEveryEntity();
        WithoutFloorsTheAreaOrderStays();
        EntitiesByDomainThenName();
        EntityAreaWinsOverDeviceAreaAndHiddenOrUnknownAreasAreLeftOut();
        RoomWithOnlyScenesIsListedWithoutDevices();
        ScenesInRoomOrderThenHomeWide();
        ScenesForARoomComeFirstThenHomeWide();
        SceneInfosCarryRoomAndMembers();
        AllScenesKeepFullNamesAndLeaveOutUnavailable();
        AreaNamesForEntities();
    }

    static void RoomsFollowFloorsThenAreaOrder()
    {
        // Floors: upper before ground; areas keep the registry order inside a floor (Stube before Küche, not by
        // name); Büro has no floor and comes last; Estrich has nothing to show and is left out.
        Seq(new[] { "bedroom", "lounge", "kitchen", "office" }, Parse().Rooms.Select(r => r.Id), "HA rooms: floor then area order");
        Seq(new[] { "Schlafzimmer", "Stube", "Küche", "Büro" }, Parse().Rooms.Select(r => r.Name), "HA rooms: names");
    }

    static void RoomsTellTheKindOfEveryEntity()
    {
        var lounge = Parse().Rooms.First(r => r.Id == "lounge");
        Set(lounge.EntityIds, lounge.Kinds.Keys, "HA room kinds: one per entity");
        Eq(DeviceKind.Light, lounge.Kind("light.stube_alle"), "HA room kind light");
        Eq(DeviceKind.Cover, lounge.Kind("cover.stube_jalousie"), "HA room kind cover");
        Eq(DeviceKind.Climate, lounge.Kind("climate.stube_thermostat"), "HA room kind climate");
        Eq(DeviceKind.Media, lounge.Kind("media_player.fernseher"), "HA room kind media");
        Eq(DeviceKind.Other, lounge.Kind("light.not_in_this_room"), "HA room kind of a stranger");
    }

    static void WithoutFloorsTheAreaOrderStays() =>
        Seq(new[] { "lounge", "kitchen", "bedroom", "office" }, Parse(withFloors: false).Rooms.Select(r => r.Id), "HA rooms without floors");

    static void EntitiesByDomainThenName()
    {
        var lounge = Parse().Rooms.First(r => r.Id == "lounge");
        // Lights by their name in the room ("Alle Lichter", "Deckenlicht" from the device "Stube Deckenlicht",
        // "Leselampe" from the device's user name), then cover, climate, media player. The thermostat's config
        // switch (entity category) and its sensor (no room domain) are left out.
        Seq(new[] { "light.stube_alle", "light.stube_deckenlicht", "light.leselampe", "cover.stube_jalousie", "climate.stube_thermostat", "media_player.fernseher" },
            lounge.EntityIds, "HA room entities by domain then name");
    }

    static void EntityAreaWinsOverDeviceAreaAndHiddenOrUnknownAreasAreLeftOut()
    {
        var r = Parse();
        // The plug's device has no area, the entity has its own.
        Seq(new[] { "fan.ventilator", "switch.steckdose" }, r.Rooms.First(x => x.Id == "bedroom").EntityIds, "HA entity area wins");
        // Hidden coffee machine left out.
        Seq(new[] { "light.kuchenlicht" }, r.Rooms.First(x => x.Id == "kitchen").EntityIds, "HA hidden entity left out");
        // Area "ghost" does not exist; no area at all.
        True(r.Area("light.geister") == null, "HA unknown area: none");
        True(r.Area("input_boolean.gaestemodus") == null, "HA no area: none");
        True(r.Rooms.All(x => !x.EntityIds.Contains("light.geister") && !x.EntityIds.Contains("input_boolean.gaestemodus")), "HA roomless entities in no room");
    }

    static void RoomWithOnlyScenesIsListedWithoutDevices() =>
        Eq(0, Parse().Rooms.First(r => r.Id == "office").EntityIds.Count, "HA room with only scenes");

    static void ScenesInRoomOrderThenHomeWide()
    {
        var r = Parse();
        Seq(new[] { "scene.stube_entspannen=lounge", "scene.stube_filmabend=lounge", "scene.buero_konzentriert=office", "scene.alles_aus=", "script.guten_morgen=" },
            r.Scenes.Select(s => s.Id + "=" + s.Room), "HA scenes in room order then home-wide");
        True(r.Scenes.All(s => s.Id != "scene.versteckt"), "HA hidden scene left out");
    }

    static void ScenesForARoomComeFirstThenHomeWide()
    {
        var r = Parse();
        Seq(new[] { "scene.stube_entspannen", "scene.stube_filmabend", "scene.alles_aus", "script.guten_morgen" }, r.ScenesFor("lounge"), "HA scenes for a room");
        // No room, an unknown room, a room without scenes: all, in the rooms' order / only the home-wide ones.
        Seq(r.Scenes.Select(s => s.Id), r.ScenesFor(null), "HA scenes for no room");
        Seq(r.Scenes.Select(s => s.Id), r.ScenesFor("ghost"), "HA scenes for an unknown room");
        Seq(new[] { "scene.alles_aus", "script.guten_morgen" }, r.ScenesFor("bedroom"), "HA scenes for a room without scenes");
    }

    static void SceneInfosCarryRoomAndMembers()
    {
        var infos = Parse().SceneInfos("lounge", States());
        Seq(new[] { "scene.stube_entspannen", "scene.stube_filmabend", "scene.alles_aus", "script.guten_morgen" }, infos.Select(i => i.Id), "HA scene infos: ids");
        // In the room the room's name goes: "Stube Entspannen" → "Entspannen".
        Seq(new[] { "Entspannen", "Filmabend", "Alles aus", "Guten Morgen" }, infos.Select(i => i.Name), "HA scene infos: names");
        Seq(new[] { "lounge", "lounge", null, null }, infos.Select(i => i.RoomId), "HA scene infos: rooms");
        // A Hue scene does not list what it sets; Home Assistant's scenes do; scripts never.
        Eq(0, infos[0].Members.Count, "HA scene infos: Hue scene has no members");
        Seq(new[] { "light.stube_deckenlicht", "cover.stube_jalousie" }, infos[1].Members, "HA scene infos: members");
        Seq(new[] { "light.stube_deckenlicht" }, infos[2].Members, "HA scene infos: home-wide members");
        Eq(0, infos[3].Members.Count, "HA scene infos: script has no members");
        Seq(new[] { DeviceKind.Scene, DeviceKind.Scene, DeviceKind.Scene, DeviceKind.Script }, infos.Select(i => i.Kind), "HA scene infos: kinds");
    }

    static void AllScenesKeepFullNamesAndLeaveOutUnavailable()
    {
        var infos = Parse().SceneInfos(null, States());
        // The office scene is unavailable; without a room context names stay whole.
        Seq(new[] { "scene.stube_entspannen", "scene.stube_filmabend", "scene.alles_aus", "script.guten_morgen" }, infos.Select(i => i.Id), "HA all scenes: ids");
        Eq("Stube Entspannen", infos[0].Name, "HA all scenes: whole name");
        Eq("lounge", infos[0].RoomId, "HA all scenes: room");
        // Without a state (not delivered) a scene is left out too.
        var one = States().Where(kv => kv.Key == "scene.alles_aus").ToDictionary(kv => kv.Key, kv => kv.Value);
        Seq(new[] { "scene.alles_aus" }, Parse().SceneInfos("lounge", one).Select(i => i.Id), "HA scenes without a state left out");
    }

    static void AreaNamesForEntities()
    {
        var r = Parse();
        Eq("Stube", r.AreaName("light.stube_deckenlicht"), "HA area name of a device's entity");
        Eq("Stube", r.AreaName("scene.stube_entspannen"), "HA area name of a scene");
        True(r.AreaName("scene.alles_aus") == null, "HA area name of a home-wide scene");
        True(r.HasRoom("attic"), "HA has an empty room");
        True(!r.HasRoom("ghost"), "HA has no unknown room");
        Eq(42L, r.LoadedAt, "HA registry loadedAt");
    }
}
