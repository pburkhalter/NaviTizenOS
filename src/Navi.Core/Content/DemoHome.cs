using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// A made-up home for the preview (config <c>ui.demo</c>, like <see cref="DemoLibrary"/>): the design's rooms and
    /// devices (pages.json 18, 60, 10/47/48, 61, 62, 30, 56/69/71/73 and the renderings 06/07: Wohnzimmer with Deckenlicht,
    /// Stehlampe, Moodlight, Jalousien, Heizung, Fernseher and an unreachable Klimaanlage; Schlafzimmer, Küche and Bad &amp;
    /// Flur with 23 devices in all, 7 of them on; four scenes) and a weather (Start's Zuhause card takes it as the home's
    /// first, <see cref="HomeRepo.Weather()"/>). While no scenes are chosen, <see cref="SampleScenes"/> stand in for them
    /// (<see cref="HomeRepo.Choice()"/>). Changes apply to local state and are
    /// pushed like Home Assistant pushes them (on another thread, a moment later). Never on by default. The port of
    /// Android's content/DemoHome.kt.
    ///
    /// Speakers (owner 2026-11-29, Musik): three rooms and their group, the kitchen playing a guest's song; a link from
    /// <see cref="DemoMusic.ShareLink"/> plays there, nothing makes a sound.
    /// </summary>
    public sealed class DemoHome : HomeControlBase
    {
        public override string Id => "demo-home";
        public override string Name => "Demo";
        public override string Description => T("demo.home.description");

        public override PluginStatus Status() => new PluginStatus(true, T("demo.home.description"));

        sealed class Dev
        {
            public readonly string Id;
            public readonly DeviceKind Kind;
            public readonly Func<string> Name;
            public readonly string Room;
            public bool On;
            public int? Level;
            public double? Target;
            public readonly double? Current;
            public readonly Func<string> Detail;
            public readonly IReadOnlyCollection<HomeFeature> Controls;
            public readonly bool Available;
            public readonly Func<string> Display;

            public Dev(string id, DeviceKind kind, Func<string> name, string room, bool on, int? level = null, double? target = null,
                double? current = null, Func<string> detail = null, IReadOnlyCollection<HomeFeature> controls = null, bool available = true,
                Func<string> display = null)
            {
                Id = id; Kind = kind; Name = name; Room = room; On = on; Level = level; Target = target; Current = current; Detail = detail;
                Controls = controls ?? new HomeFeature[0]; Available = available; Display = display;
            }
        }

        static readonly HomeFeature[] Light = { HomeFeature.Toggle, HomeFeature.Level };
        static readonly HomeFeature[] Heating = { HomeFeature.Toggle, HomeFeature.Target };
        static readonly HomeFeature[] Toggle = { HomeFeature.Toggle };

        readonly List<Dev> deviceList = new List<Dev>
        {
            new Dev("light.living_room", DeviceKind.Light, () => T("demo.home.dev.ceiling"), "living", true, 75, detail: () => T("demo.home.warm_white"), controls: Light),
            new Dev("light.floor_lamp", DeviceKind.Light, () => T("demo.home.dev.floor_lamp"), "living", false, 0, detail: () => T("demo.home.warm_white"), controls: Light),
            new Dev("light.mood_light", DeviceKind.Light, () => T("demo.home.dev.moodlight"), "living", true, 40, detail: () => T("demo.home.purple"), controls: Light),
            new Dev("cover.jalousie_wohnzimmer", DeviceKind.Cover, () => T("demo.home.dev.blinds"), "living", true, 40, controls: new[] { HomeFeature.Toggle, HomeFeature.Level }),
            new Dev("climate.living_room", DeviceKind.Climate, () => T("demo.home.dev.heating"), "living", true, target: 21.0, current: 20.0,
                detail: () => T("demo.home.heat"), controls: Heating),
            new Dev("media_player.fernseher", DeviceKind.Media, () => T("demo.home.dev.tv"), "living", true, controls: Toggle),
            new Dev("climate.klimaanlage", DeviceKind.Climate, () => T("demo.home.dev.air_con"), "living", false, controls: Heating, available: false),
            new Dev("light.decke_schlafzimmer", DeviceKind.Light, () => T("demo.home.dev.ceiling"), "bedroom", false, 0, detail: () => T("demo.home.warm_white"), controls: Light),
            new Dev("light.nachttisch_schlafzimmer", DeviceKind.Light, () => T("demo.home.dev.bedside_left"), "bedroom", false, 0, detail: () => T("demo.home.warm_white"), controls: Light),
            new Dev("light.nachttisch_rechts", DeviceKind.Light, () => T("demo.home.dev.bedside_right"), "bedroom", false, 0, detail: () => T("demo.home.warm_white"), controls: Light),
            new Dev("cover.rollladen_schlafzimmer", DeviceKind.Cover, () => T("demo.home.dev.shutter"), "bedroom", false, 0, controls: new[] { HomeFeature.Toggle, HomeFeature.Level }),
            new Dev("climate.heizung_schlafzimmer", DeviceKind.Climate, () => T("demo.home.dev.heating"), "bedroom", false, target: 19.0, current: 19.0, controls: Heating),
            new Dev("fan.luftreiniger", DeviceKind.Fan, () => T("demo.home.dev.purifier"), "bedroom", false, controls: Toggle),
            new Dev("light.decke_kueche", DeviceKind.Light, () => T("demo.home.dev.worktop"), "kitchen", true, 80, detail: () => T("demo.home.neutral_white"), controls: Light),
            new Dev("light.esstisch", DeviceKind.Light, () => T("demo.home.dev.dining"), "kitchen", true, 60, detail: () => T("demo.home.warm_white"), controls: Light),
            new Dev("fan.dunstabzug", DeviceKind.Fan, () => T("demo.home.dev.hood"), "kitchen", false, controls: Toggle),
            new Dev("switch.kaffeemaschine", DeviceKind.Switch, () => T("demo.home.dev.coffee"), "kitchen", false, controls: Toggle),
            new Dev("sensor.spuelmaschine", DeviceKind.Other, () => T("demo.home.dev.dishwasher"), "kitchen", true, display: () => T("demo.home.minutes_left", 42)),
            new Dev("light.flur", DeviceKind.Light, () => T("demo.home.dev.hall"), "bath", false, 0, detail: () => T("demo.home.neutral_white"), controls: Light),
            new Dev("light.bad", DeviceKind.Light, () => T("demo.home.dev.bath"), "bath", false, 0, detail: () => T("demo.home.neutral_white"), controls: Light),
            new Dev("climate.heizung_bad", DeviceKind.Climate, () => T("demo.home.dev.bath_heating"), "bath", false, target: 22.0, current: 22.0, controls: Heating),
            new Dev("sensor.waschmaschine", DeviceKind.Other, () => T("demo.home.dev.washer"), "bath", false, display: () => T("demo.home.finished")),
            new Dev("switch.schlafmodus", DeviceKind.Switch, () => T("demo.home.dev.sleep"), "bath", false, controls: Toggle),
            new Dev("weather.forecast_home", DeviceKind.Weather, () => T("demo.home.dev.weather"), null, false),
            new Dev("binary_sensor.living_room_presence", DeviceKind.Sensor, () => T("demo.home.dev.presence"), null, true),
        };

        readonly Dictionary<string, Dev> devices;

        /// <summary>Scenes of the living room with what they set (56, 69, 71, 73).</summary>
        sealed class DemoScene
        {
            public readonly string Id;
            public readonly Func<string> Name;
            public readonly (string device, int level)[] Sets;
            public DemoScene(string id, Func<string> name, params (string, int)[] sets) { Id = id; Name = name; Sets = sets; }
        }

        static readonly DemoScene[] SceneList =
        {
            new DemoScene("scene.entspannen", () => T("demo.home.scene.relax"), ("light.living_room", 40), ("light.floor_lamp", 30)),
            new DemoScene("scene.filmabend", () => T("demo.home.scene.movie"),
                ("light.living_room", 25), ("light.floor_lamp", 15), ("light.mood_light", 30), ("cover.jalousie_wohnzimmer", 0)),
            new DemoScene("scene.guten_morgen", () => T("demo.home.scene.morning"), ("light.living_room", 80), ("light.floor_lamp", 0)),
            new DemoScene("scene.alles_aus", () => T("demo.home.scene.all_off"), ("light.living_room", 0), ("light.floor_lamp", 0)),
        };

        /// <summary>After the static arrays above: its devices use them.</summary>
        public static readonly DemoHome Instance = new DemoHome();

        /// <summary>The scene buttons the demo shows while none are chosen (Navi's defaults until 2026-11-27).</summary>
        public static IReadOnlyList<HomeScene> SampleScenes => new[]
        {
            new HomeScene { Label = "Moodlight", Icon = "palette", Action = "script.turn_on", Entity = "script.mood_light" },
            new HomeScene { Label = T("defaults.scene.cleaning"), Icon = "cleaning_services", Action = "script.turn_on", Entity = "script.cleaning_light" },
            new HomeScene { Label = T("defaults.scene.good_night"), Icon = "bedtime", Action = "input_boolean.turn_on", Entity = "input_boolean.night_mode", Confirm = true },
            new HomeScene { Label = T("defaults.scene.all_off"), Icon = "power_settings_new", Action = "script.turn_on", Entity = "script.all_off", Confirm = true },
        };

        readonly object sync = new object();
        readonly ConcurrentDictionary<Watcher, bool> watchers = new ConcurrentDictionary<Watcher, bool>();

        DemoHome()
        {
            devices = deviceList.ToDictionary(d => d.Id);
            speakerMap = speakerOrder.ToDictionary(x => x.Id);
        }

        // ---- speakers (owner 2026-11-29, Musik; Android 41910cd): three rooms and their group, the kitchen playing a guest's
        // song; a link from DemoMusic.ShareLink plays there, nothing makes a sound ----------------------------------------

        /// <summary>A made-up speaker: its media and volume; [Members] a group's speakers.</summary>
        sealed class Spk
        {
            public readonly string Id;
            public readonly Func<string> Name;
            public int Volume;
            public readonly IReadOnlyList<string> Members;
            public bool Playing;
            public string Title, Artist, Image;
            public long DurationMs, PosMs, At = Epoch();
            /// <summary>The speakers it plays with (leader first); empty = alone.</summary>
            public IReadOnlyList<string> Grouped = new string[0];

            public Spk(string id, Func<string> name, int volume, params string[] members) { Id = id; Name = name; Volume = volume; Members = members; }
        }

        readonly List<Spk> speakerOrder = new List<Spk>
        {
            new Spk("media_player.speaker_living", () => T("demo.home.speaker.living"), 35),
            new Spk("media_player.speaker_kitchen", () => T("demo.home.speaker.kitchen"), 40)
            {
                Playing = true, Title = "Sommerwind", Artist = "Jaro Weiss", Image = Data.Images.Art + "landscape", DurationMs = 212_000L, PosMs = 61_000L,
            },
            new Spk("media_player.speaker_bedroom", () => T("demo.home.speaker.bedroom"), 15),
            new Spk("media_player.speakers_all", () => T("demo.home.speaker.all"), 30,
                "media_player.speaker_living", "media_player.speaker_kitchen", "media_player.speaker_bedroom"),
        };

        readonly Dictionary<string, Spk> speakerMap;

        static long Epoch() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public override Task<IReadOnlyList<Speaker>> Speakers() =>
            Task.FromResult<IReadOnlyList<Speaker>>(speakerOrder.Select(s => new Speaker(s.Id, s.Name(), s.Members.Count > 0, s.Members)).ToList());

        EntityState SpeakerState(Spk s)
        {
            // A group shows what its first member plays (Home Assistant's media player groups do).
            var src = s.Members.Count > 0 && speakerMap.TryGetValue(s.Members[0], out var first) ? first : s;
            var media = new SpeakerMedia(src.Playing, src.Title, src.Artist, null, src.Image, src.PosMs, src.DurationMs, src.At,
                s.Members.Count == 0 ? s.Grouped : new string[0]);
            return new EntityState(s.Id, src.Playing ? T("common.on") : T("common.off"), active: src.Playing, available: true, name: s.Name(),
                level: s.Volume, controls: new[] { HomeFeature.Toggle, HomeFeature.Level }, kind: DeviceKind.Media, media: media);
        }

        /// <summary>Where [s] is now (the clock moves its position while it plays).</summary>
        static void Settle(Spk s)
        {
            var now = Epoch();
            if (s.Playing)
            {
                var p = s.PosMs + now - s.At;
                s.PosMs = s.DurationMs > 0 ? p % s.DurationMs : p;
            }
            s.At = now;
        }

        IEnumerable<string> SpeakerIds => speakerOrder.Select(s => s.Id);

        public override Task PlayLink(string speaker, string link)
        {
            lock (sync)
            {
                var d = DemoMusic.Describe(link);
                if (!speakerMap.TryGetValue(speaker, out var s) || d == null) return Task.CompletedTask;
                var targets = (s.Members.Count > 0 ? s.Members : new[] { s.Id }).Where(speakerMap.ContainsKey).Select(id => speakerMap[id]).ToList();
                foreach (var x in targets)
                {
                    x.Playing = true; x.Title = d.Value.title; x.Artist = d.Value.artist; x.Image = d.Value.image;
                    x.DurationMs = 245_000L; x.PosMs = 0L; x.At = Epoch();
                    if (targets.Count > 1) x.Grouped = targets.Select(t => t.Id).ToList();
                }
                Push(SpeakerIds);
            }
            return Task.CompletedTask;
        }

        public override Task SpeakerControl(string speaker, MusicControl action)
        {
            lock (sync)
            {
                if (!speakerMap.TryGetValue(speaker, out var s)) return Task.CompletedTask;
                var ids = s.Members.Count > 0 ? s.Members : s.Grouped.Count > 0 ? s.Grouped : new[] { s.Id };
                foreach (var id in ids)
                {
                    if (!speakerMap.TryGetValue(id, out var x)) continue;
                    Settle(x);
                    switch (action)
                    {
                        case MusicControl.Toggle: x.Playing = !x.Playing && x.Title != null; break;
                        case MusicControl.Play: x.Playing = x.Title != null; break;
                        case MusicControl.Pause: x.Playing = false; break;
                        default: x.PosMs = 0L; break;
                    }
                }
                Push(SpeakerIds);
            }
            return Task.CompletedTask;
        }

        public override Task Group(string leader, IReadOnlyList<string> members)
        {
            lock (sync)
            {
                if (!speakerMap.TryGetValue(leader, out var l)) return Task.CompletedTask;
                var all = (l.Grouped.Count > 0 ? l.Grouped : new[] { leader }).Concat(members).Distinct().ToList();
                foreach (var id in all)
                {
                    if (!speakerMap.TryGetValue(id, out var x)) continue;
                    x.Grouped = all;
                    if (x != l) { x.Playing = l.Playing; x.Title = l.Title; x.Artist = l.Artist; x.Image = l.Image; x.DurationMs = l.DurationMs; x.PosMs = l.PosMs; }
                }
                Push(SpeakerIds);
            }
            return Task.CompletedTask;
        }

        public override Task Ungroup(string speaker)
        {
            lock (sync)
            {
                if (!speakerMap.TryGetValue(speaker, out var s)) return Task.CompletedTask;
                var rest = s.Grouped.Where(id => id != speaker).ToList();
                foreach (var id in rest) if (speakerMap.TryGetValue(id, out var x)) x.Grouped = rest.Count > 1 ? (IReadOnlyList<string>)rest : new string[0];
                s.Grouped = new string[0];
                s.Playing = false;
                Push(SpeakerIds);
            }
            return Task.CompletedTask;
        }


        public override Task<IReadOnlyList<Room>> Rooms() => Task.FromResult<IReadOnlyList<Room>>(new[]
        {
            RoomOf("living", T("demo.home.room.living"), "light.living_room", "light.floor_lamp", "light.mood_light", "cover.jalousie_wohnzimmer",
                "climate.living_room", "media_player.fernseher", "climate.klimaanlage"),
            RoomOf("bedroom", T("demo.home.room.bedroom"), "light.decke_schlafzimmer", "light.nachttisch_schlafzimmer", "light.nachttisch_rechts",
                "cover.rollladen_schlafzimmer", "climate.heizung_schlafzimmer", "fan.luftreiniger"),
            RoomOf("kitchen", T("demo.home.room.kitchen"), "light.decke_kueche", "light.esstisch", "fan.dunstabzug", "switch.kaffeemaschine", "sensor.spuelmaschine"),
            RoomOf("bath", T("demo.home.room.bath"), "light.flur", "light.bad", "climate.heizung_bad", "sensor.waschmaschine", "switch.schlafmodus"),
        });

        Room RoomOf(string id, string name, params string[] ids) => new Room(id, name, ids, ids.ToDictionary(i => i, i => devices[i].Kind));

        public override Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids) =>
            Task.FromResult<IReadOnlyDictionary<string, EntityState>>(StatesNow(ids));

        Dictionary<string, EntityState> StatesNow(IEnumerable<string> ids)
        {
            lock (sync)
            {
                var o = new Dictionary<string, EntityState>();
                foreach (var id in ids)
                {
                    if (devices.TryGetValue(id, out var d)) o[id] = State(d);
                    else if (speakerMap.TryGetValue(id, out var x)) { Settle(x); o[id] = SpeakerState(x); }
                }
                return o;
            }
        }

        static EntityState State(Dev d)
        {
            var k = d.Kind;
            var climate = k == DeviceKind.Climate;
            string Pct(int v) => T("format.percent", v);
            string display;
            if (d.Display != null) display = d.Display();
            else
                switch (k)
                {
                    case DeviceKind.Weather: display = T("demo.home.weather_display"); break;
                    case DeviceKind.Sensor: display = T("demo.home.occupied"); break;
                    case DeviceKind.Climate: display = d.On ? HomeText.Temperature(d.Current ?? 0.0, "°C") : T("common.off"); break;
                    case DeviceKind.Cover: display = Pct(d.Level ?? 0); break;
                    default: display = !d.On ? T("common.off") : d.Level is int l ? Pct(l) : T("common.on"); break;
                }
            var weather = k == DeviceKind.Weather;
            return new EntityState(
                id: d.Id, display: display, active: d.On && !weather, available: d.Available,
                value: weather ? "12°" : null, icon: weather ? "partly_cloudy_day" : null,
                name: d.Name(), level: d.Level, target: d.Target, current: d.Current,
                min: climate ? 16.0 : (double?)null, max: climate ? 28.0 : (double?)null,
                step: climate ? 0.5 : (double?)null, unit: climate ? "°C" : null,
                detail: d.Detail != null && d.On ? d.Detail() : k == DeviceKind.Cover ? T("demo.home.position") : null,
                controls: d.Controls, kind: k, weather: weather ? WeatherCondition.PartlyCloudy : (WeatherCondition?)null,
                // The condition's words (Start's card; Android 70e48b7).
                weatherText: weather ? T("demo.home.weather_text") : null);
        }

        sealed class Watcher : IDisposable
        {
            readonly DemoHome home;
            public readonly ISet<string> Ids;
            public readonly Action<EntityState> OnChange;
            public Watcher(DemoHome home, IEnumerable<string> ids, Action<EntityState> onChange) { this.home = home; Ids = new HashSet<string>(ids); OnChange = onChange; }
            public void Dispose() => home.watchers.TryRemove(this, out _);
        }

        public override IDisposable Watch(IReadOnlyList<string> ids, Action<EntityState> onChange)
        {
            var w = new Watcher(this, ids, onChange);
            watchers[w] = true;
            // Like Home Assistant's subscription: the full states first, on another thread.
            var first = StatesNow(ids);
            Bg.Io.StartNew(() => { foreach (var s in first.Values) onChange(s); });
            return w;
        }

        /// <summary>Pushes [ids]' new states a moment later (a real home takes about as long).</summary>
        void Push(IEnumerable<string> ids)
        {
            var list = StatesNow(ids);
            Task.Delay(150).ContinueWith(_ =>
            {
                foreach (var s in list.Values)
                    foreach (var w in watchers.Keys)
                        if (w.Ids.Contains(s.Id)) w.OnChange(s);
            }, CancellationToken.None, TaskContinuationOptions.None, Bg.Io.Scheduler);
        }

        public override Task Turn(string id, bool on)
        {
            TurnNow(id, on);
            return Task.CompletedTask;
        }

        void TurnNow(string id, bool on)
        {
            lock (sync)
            {
                if (!devices.TryGetValue(id, out var d)) return;
                d.On = on;
                if (d.Kind == DeviceKind.Light)
                {
                    if (on && (d.Level ?? 0) == 0) d.Level = 60;
                    else if (!on) d.Level = 0;
                }
                else if (d.Kind == DeviceKind.Cover) d.Level = on ? 100 : 0;
                Push(new[] { id });
            }
        }

        public override Task SetLevel(string id, int percent)
        {
            lock (sync)
            {
                if (speakerMap.TryGetValue(id, out var x))
                {
                    x.Volume = Math.Max(0, Math.Min(100, percent));
                    foreach (var m in x.Members) if (speakerMap.TryGetValue(m, out var y)) y.Volume = x.Volume;
                    Push(new[] { id }.Concat(x.Members));
                    return Task.CompletedTask;
                }
                if (!devices.TryGetValue(id, out var d)) return Task.CompletedTask;
                d.Level = Math.Max(0, Math.Min(100, percent));
                d.On = percent > 0;
                Push(new[] { id });
            }
            return Task.CompletedTask;
        }

        public override Task SetTarget(string id, double value)
        {
            lock (sync)
            {
                if (!devices.TryGetValue(id, out var d)) return Task.CompletedTask;
                d.Target = value;
                Push(new[] { id });
            }
            return Task.CompletedTask;
        }

        public override bool CanActivate(string id) =>
            devices.TryGetValue(id, out var d) && d.Controls.Contains(HomeFeature.Toggle) || SceneList.Any(s => s.Id == id);

        public override Task Activate(string id)
        {
            ActivateNow(id);
            return Task.CompletedTask;
        }

        void ActivateNow(string id)
        {
            lock (sync)
            {
                var sc = SceneList.FirstOrDefault(s => s.Id == id);
                if (sc != null)
                {
                    foreach (var (dev, level) in sc.Sets)
                        if (devices.TryGetValue(dev, out var m)) { m.Level = level; m.On = level > 0; }
                    Push(sc.Sets.Select(s => s.device));
                    return;
                }
                if (!devices.TryGetValue(id, out var d)) return;
                TurnNow(id, !d.On);
            }
        }

        /// <summary>Any action: scenes and scripts of the default config only say they ran (nothing to set here).</summary>
        public override Task RunScene(string action, string target)
        {
            if (devices.ContainsKey(target) || SceneList.Any(s => s.Id == target)) ActivateNow(target);
            return Task.CompletedTask;
        }

        /// <summary>The living room's scenes, with their room and what they set (like Home Assistant's scenes).</summary>
        public override Task<IReadOnlyList<EntityInfo>> Scenes(string roomId = null) => Task.FromResult(SceneInfos());

        IReadOnlyList<EntityInfo> SceneInfos() =>
            SceneList.Select(s => new EntityInfo(s.Id, s.Name(), "living", s.Sets.Select(x => x.device).ToList(), DeviceKind.Scene)).ToList();

        /// <summary>Devices and scenes for the phone page's picker (Home Assistant lists its scenes there too).</summary>
        public override Task<IReadOnlyList<EntityInfo>> Entities() =>
            Task.FromResult<IReadOnlyList<EntityInfo>>(deviceList.Select(d => new EntityInfo(d.Id, d.Name(), kind: d.Kind)).Concat(SceneInfos()).ToList());

        public override string FallbackName(string id) =>
            devices.TryGetValue(id, out var d) ? d.Name() : SceneList.FirstOrDefault(s => s.Id == id)?.Name() ?? id;
    }
}
