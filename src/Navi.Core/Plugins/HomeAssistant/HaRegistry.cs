using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Navi.Core.Plugins.HomeAssistant
{
    /// <summary>
    /// The home's rooms from Home Assistant's registries (areas, floors, devices, entities), parsed once into small maps.
    /// An entity belongs to its own area, else to its device's area. Left out: hidden entities and those with an entity
    /// category (config, diagnostic); disabled ones are not listed by <c>config/entity_registry/list_for_display</c> at
    /// all. Port of Android's HaRegistry.kt.
    /// </summary>
    internal sealed class HaRegistry
    {
        /// <summary>Rooms in the home's order, each with its devices (<see cref="RoomDomains"/>); scenes and scripts come from <see cref="Scenes"/>.</summary>
        public IReadOnlyList<Room> Rooms { get; }
        readonly Dictionary<string, string> areaOf;
        readonly Dictionary<string, string> areaNames;
        /// <summary>Scenes and scripts with their room (null = the whole home), in the rooms' order.</summary>
        public IReadOnlyList<(string Id, string Room)> Scenes { get; }
        /// <summary>When it was loaded (ms of the caller's clock).</summary>
        public long LoadedAt { get; }
        /// <summary>The media players: entity → its integration (<c>sonos</c>, <c>group</c> …) and its device's name, in the home's room order.</summary>
        public IReadOnlyList<Player> Players { get; }

        /// <summary>A media player as the registries know it: [Platform] its integration, [Device] its device's name (null: none).</summary>
        public sealed class Player
        {
            public readonly string Id, Platform, Device;
            public Player(string id, string platform, string device) { Id = id; Platform = platform; Device = device; }
        }

        HaRegistry(IReadOnlyList<Room> rooms, Dictionary<string, string> areaOf, Dictionary<string, string> areaNames,
            IReadOnlyList<(string, string)> scenes, long loadedAt, IReadOnlyList<Player> players = null)
        {
            Rooms = rooms; this.areaOf = areaOf; this.areaNames = areaNames; Scenes = scenes; LoadedAt = loadedAt;
            Players = players ?? new Player[0];
        }

        public string Area(string entityId) => areaOf.TryGetValue(entityId, out var a) ? a : null;

        /// <summary>The name of the room of [entityId], null when it has none.</summary>
        public string AreaName(string entityId) => Area(entityId) is string a && areaNames.TryGetValue(a, out var n) ? n : null;

        public bool HasRoom(string roomId) => roomId != null && areaNames.ContainsKey(roomId);

        /// <summary>The scenes and scripts to offer: with a known [roomId] the room's, then those without a room; else all.</summary>
        public List<string> ScenesFor(string roomId)
        {
            if (!HasRoom(roomId)) return Scenes.Select(s => s.Id).ToList();
            return Scenes.Where(s => s.Room == roomId).Select(s => s.Id).Concat(Scenes.Where(s => s.Room == null).Select(s => s.Id)).ToList();
        }

        /// <summary>
        /// <see cref="ScenesFor"/> as <see cref="EntityInfo"/> with their states [raws]: <c>RoomId</c> = the scene's room
        /// (null = the whole home), <c>Members</c> = what a scene sets (<see cref="HaStates.SceneMembers"/>); in a room,
        /// names lose the room in front ("Stube Entspannen" → "Entspannen"). Unavailable ones and those without a state are
        /// left out.
        /// </summary>
        public List<EntityInfo> SceneInfos(string roomId, IReadOnlyDictionary<string, RawState> raws)
        {
            bool inRoom = HasRoom(roomId);
            var outp = new List<EntityInfo>();
            foreach (var id in ScenesFor(roomId))
            {
                if (!raws.TryGetValue(id, out var raw) || raw.State == "unavailable") continue;
                var name = raw.Attrs.StrOrNull("friendly_name") ?? id;
                var area = AreaName(id);
                outp.Add(new EntityInfo(id, inRoom && area != null ? HaStates.StripPrefix(name, area) : name, Area(id), HaStates.SceneMembers(id, raw), HaStates.Kind(id)));
            }
            return outp;
        }

        /// <summary>What a room lists, in this order (lights first, like the room pages).</summary>
        public static readonly IReadOnlyList<string> RoomDomains = new[] { "light", "cover", "climate", "fan", "media_player", "switch", "input_boolean" };
        static readonly HashSet<string> SceneDomains = new HashSet<string> { "scene", "script" };

        sealed class Device
        {
            public readonly string Area, Name;
            public Device(string area, string name) { Area = area; Name = name; }
        }

        /// <summary>
        /// [areas] <c>config/area_registry/list</c>, [floors] <c>config/floor_registry/list</c> (null on Home Assistant
        /// before floors), [devices] <c>config/device_registry/list</c>, [display] the result of
        /// <c>config/entity_registry/list_for_display</c> (<c>{"entity_categories", "entities": [{"ei", "ai", "di", "en",
        /// "np", "hb", "ec", …}]}</c>).
        ///
        /// Room order: floors in Home Assistant's floor order, each with its areas in the area order (both can be reordered
        /// by the owner), then areas without a floor. Rooms without devices or scenes are left out. Entities: by
        /// <see cref="RoomDomains"/>, then by name.
        /// </summary>
        public static HaRegistry Parse(List<object> areas, List<object> floors, List<object> devices, Dictionary<string, object> display, long loadedAt = 0)
        {
            var names = new Dictionary<string, string>();
            var areaOrder = new List<string>();
            var floorOf = new Dictionary<string, string>();
            areas.ForEachObject(a =>
            {
                var id = a.StrOrNull("area_id");
                if (id == null) return;
                if (!names.ContainsKey(id)) areaOrder.Add(id);
                names[id] = a.StrOrNull("name") ?? id;
                var floor = a.StrOrNull("floor_id");
                if (floor != null) floorOf[id] = floor;
            });
            var floorRank = new Dictionary<string, int>();
            if (floors != null)
                for (int i = 0; i < floors.Count; i++)
                    if (floors[i] is Dictionary<string, object> f && f.StrOrNull("floor_id") is string fid) floorRank[fid] = i;
            // Stable sort: areas keep their registry order within a floor; unknown floors and no floor go last.
            var order = areaOrder.OrderBy(id => floorOf.TryGetValue(id, out var f) && floorRank.TryGetValue(f, out var r) ? r : int.MaxValue).ToList();

            var devs = new Dictionary<string, Device>();
            devices.ForEachObject(d =>
            {
                var id = d.StrOrNull("id");
                if (id == null) return;
                devs[id] = new Device(d.StrOrNull("area_id"), d.StrOrNull("name_by_user") ?? d.StrOrNull("name") ?? "");
            });

            // Media players for the speakers (hidden ones too: a Sonos may be hidden from the dashboards, not from Navi).
            var players = new List<(Player Player, string Area)>();

            var areaOf = new Dictionary<string, string>();
            var members = new Dictionary<string, List<(string Id, string Name)>>();  // area → (entity, sort name)
            var scenes = new List<(string Id, string Room, string Name)>();
            display.Arr("entities").ForEachObject(e =>
            {
                var id = e.StrOrNull("ei");
                if (id == null) return;
                bool categorised = e.TryGetValue("ec", out var ec) && ec != null;
                if (id.StartsWith("media_player.", System.StringComparison.Ordinal) && !categorised)
                {
                    Device pd = null;
                    if (e.StrOrNull("di") is string pdi) devs.TryGetValue(pdi, out pd);
                    var devName = string.IsNullOrEmpty(pd?.Name) ? null : pd.Name;
                    players.Add((new Player(id, e.StrOrNull("pl") ?? "", devName), e.StrOrNull("ai") ?? pd?.Area));
                }
                if (e.Bool("hb", false) || categorised) return;
                var domain = HaStates.Domain(id);
                bool scene = SceneDomains.Contains(domain);
                if (!RoomDomains.Contains(domain) && !scene) return;
                Device dev = null;
                if (e.StrOrNull("di") is string di) devs.TryGetValue(di, out dev);
                var area = e.StrOrNull("ai") ?? dev?.Area;
                if (area != null && !names.ContainsKey(area)) area = null;
                var name = SortName(id, e, dev?.Name ?? "", area == null ? null : names[area]);
                if (area != null) areaOf[id] = area;
                if (scene) scenes.Add((id, area, name));
                else if (area != null)
                {
                    if (!members.TryGetValue(area, out var list)) members[area] = list = new List<(string, string)>();
                    list.Add((id, name));
                }
            });

            // Android's Collator at SECONDARY strength: accents count, case does not.
            var compare = I18n.Locale.CompareInfo;
            var byName = Comparer<string>.Create((a, b) => compare.Compare(a, b, CompareOptions.IgnoreCase));
            var rank = new Dictionary<string, int>();
            for (int i = 0; i < RoomDomains.Count; i++) rank[RoomDomains[i]] = i;
            var sceneRooms = new HashSet<string>(scenes.Where(s => s.Room != null).Select(s => s.Room));
            var rooms = order.Where(id => members.ContainsKey(id) || sceneRooms.Contains(id)).Select(id =>
            {
                var ids = (members.TryGetValue(id, out var list) ? list : new List<(string Id, string Name)>())
                    .OrderBy(m => rank.TryGetValue(HaStates.Domain(m.Id), out var r) ? r : rank.Count)
                    .ThenBy(m => m.Name, byName)
                    .Select(m => m.Id).ToList();
                return new Room(id, names[id], ids, ids.ToDictionary(x => x, HaStates.Kind));
            }).ToList();
            var roomRank = new Dictionary<string, int>();
            for (int i = 0; i < order.Count; i++) roomRank[order[i]] = i;
            var sortedScenes = scenes
                .OrderBy(s => s.Room != null && roomRank.TryGetValue(s.Room, out var r) ? r : int.MaxValue)
                .ThenBy(s => s.Name, byName)
                .Select(s => (s.Id, s.Room)).ToList();
            var sortedPlayers = players
                .OrderBy(p => p.Area != null && roomRank.TryGetValue(p.Area, out var r) ? r : int.MaxValue)
                .Select(p => p.Player).ToList();
            return new HaRegistry(rooms, areaOf, names, sortedScenes, loadedAt, sortedPlayers);
        }

        /// <summary>
        /// The name an entity shows in its room, for sorting: Home Assistant composes <c>friendly_name</c> from the next
        /// name part (<c>np</c>: the device's or the area's name) and the entity's own name (<c>en</c>, empty for a device's
        /// main entity); before 2025 <c>hn</c> (has_entity_name) meant the device's name comes first.
        /// </summary>
        static string SortName(string id, Dictionary<string, object> e, string device, string area)
        {
            var own = e.StrOrNull("en") ?? "";
            var np = e.StrOrNull("np");
            var full = np == "device" || (np == null && e.Bool("hn", false))
                ? string.Join(" ", new[] { device, own }.Where(x => x.Length > 0))
                : own;
            if (full.Length == 0) full = device;
            if (full.Length == 0) full = HaStates.ObjectId(id).Replace('_', ' ');
            return area != null ? HaStates.StripPrefix(full, area) : full;
        }
    }
}
