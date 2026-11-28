using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Content
{
    /// <summary>
    /// Zuhause's "Alle Geräte" (07) as data (Android's content/HomeBoard.kt): every device of the home's rooms in columns,
    /// grouped and sorted three ways (by room, by name, by kind), optionally only those that are on. Pure (no texts of its
    /// own: the page hands in the titles), so the rules are checked on the Mac.
    /// </summary>
    public static class HomeBoard
    {
        public enum Sort { Room, Name, Kind }

        /// <summary>A device on the board: its room (name and the home's order) and whether it counts as "an" when grouped.</summary>
        public sealed class Device
        {
            public string Id { get; }
            public string Name { get; }
            public string Room { get; }
            public int RoomIndex { get; }
            public DeviceKind Kind { get; }
            public bool On { get; }
            public Device(string id, string name, string room, int roomIndex, DeviceKind kind, bool on)
            { Id = id; Name = name ?? ""; Room = room ?? ""; RoomIndex = roomIndex; Kind = kind; On = on; }
        }

        /// <summary>One column: its heading ("Wohnzimmer", "Licht", "A – F") and its devices in order.</summary>
        public sealed class Group
        {
            public string Title { get; }
            public IReadOnlyList<Device> Devices { get; }
            public Group(string title, IReadOnlyList<Device> devices) { Title = title ?? ""; Devices = devices; }
        }

        /// <summary>Kinds in the order "Nach Typ" shows them (lights first, like the rooms).</summary>
        static readonly DeviceKind[] KindOrder = { DeviceKind.Light, DeviceKind.Cover, DeviceKind.Climate, DeviceKind.Fan, DeviceKind.Media, DeviceKind.Switch };

        /// <summary>Kinds that are never "an": a cover is open or closed, a sensor only reads, scenes only run.</summary>
        static readonly HashSet<DeviceKind> NeverOn = new HashSet<DeviceKind>
            { DeviceKind.Cover, DeviceKind.Sensor, DeviceKind.Weather, DeviceKind.Scene, DeviceKind.Script, DeviceKind.Button };

        /// <summary>Whether a device counts as "an" (07's "4 an", 06's "3 von 7 an"): reachable, active, and of a kind that can be on.</summary>
        public static bool IsOn(EntityState s) => s != null && s.Available && s.Active && !NeverOn.Contains(s.Kind);

        /// <summary>The board's devices: the rooms' entities in the home's order, named and judged by [state] (null = not known yet).</summary>
        public static IReadOnlyList<Device> Devices(IReadOnlyList<Room> rooms, Func<string, EntityState> state, Func<string, string> name)
        {
            var seen = new HashSet<string>();
            var output = new List<Device>();
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                foreach (var id in r.EntityIds)
                {
                    if (!seen.Add(id)) continue;
                    var s = state(id);
                    var n = s != null && !string.IsNullOrWhiteSpace(s.Name) ? s.Name : name(id);
                    output.Add(new Device(id, n, r.Name, i, s?.Kind ?? r.Kind(id), IsOn(s)));
                }
            }
            return output;
        }

        /// <summary>
        /// The columns: by room (the home's order, each room's devices in its order), by name (alphabetical, cut into
        /// columns of [perColumn], titled by their initials: "A – F"), or by kind (<see cref="KindOrder"/>, then the rest;
        /// names alphabetical within a kind). [onlyOn]: only devices that are on; empty columns are left out.
        /// </summary>
        public static IReadOnlyList<Group> Groups(IReadOnlyList<Device> devices, Sort sort, bool onlyOn, int perColumn,
            Func<DeviceKind, string> kindTitle, IComparer<string> collator)
        {
            var list = onlyOn ? devices.Where(d => d.On).ToList() : devices.ToList();
            // A stable sort, like Kotlin's sortedWith.
            List<Device> ByName(IEnumerable<Device> ds) => ds.OrderBy(d => d.Name, collator).ToList();
            switch (sort)
            {
                case Sort.Room:
                    return list.GroupBy(d => d.RoomIndex).OrderBy(g => g.Key).Select(g => new Group(g.First().Room, g.ToList())).ToList();
                case Sort.Kind:
                    return list.GroupBy(d => d.Kind)
                        .OrderBy(g => { int i = Array.IndexOf(KindOrder, g.Key); return i < 0 ? KindOrder.Length + (int)g.Key : i; })
                        .Select(g => new Group(kindTitle(g.Key), ByName(g))).ToList();
                default:
                    var sorted = ByName(list);
                    int per = Math.Max(1, perColumn);
                    var groups = new List<Group>();
                    for (int i = 0; i < sorted.Count; i += per)
                    {
                        var ds = sorted.Skip(i).Take(per).ToList();
                        string a = Initial(ds[0].Name), b = Initial(ds[ds.Count - 1].Name);
                        groups.Add(new Group(a == b ? a : a + " – " + b, ds));
                    }
                    return groups;
            }
        }

        static string Initial(string name)
        {
            var t = (name ?? "").Trim();
            return t.Length == 0 ? "#" : char.ToUpperInvariant(t[0]).ToString();
        }
    }
}
