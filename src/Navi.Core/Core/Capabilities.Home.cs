using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core
{
    // ---- home -------------------------------------------------------------------------------------------------------

    /// <summary>A smart home (Home Assistant, …): status tiles and actions.</summary>
    public interface IHomeControl : IPlugin
    {
        Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids);

        /// <summary>Whether <see cref="Activate"/> does something for this entity. Cheap.</summary>
        bool CanActivate(string id);

        /// <summary>The natural OK action (toggle a light, run a script).</summary>
        Task Activate(string id);

        /// <summary>
        /// Runs a scene the owner chose (config <c>home.scenes[]</c>, kept as given there): [action] is the plugin's own
        /// word for how, opaque to Navi (Home Assistant: a service such as "script.turn_on"); "" = the natural
        /// <see cref="Activate"/> of [target]. [target] may be "" when the action needs none. Refuses what
        /// <see cref="SceneProblem"/> refuses.
        /// </summary>
        Task RunScene(string action, string target);

        /// <summary>
        /// Why [action] on [target] is no scene (English, agents read it), null = it is (Android's sceneProblem). A scene
        /// only activates a scene-like entity its natural way, so a chosen scene (an API client may write
        /// <c>home.scenes</c>) cannot unlock a door or restart the home. The plugin's one rule: <see cref="RunScene"/> and
        /// the config check both ask it.
        /// </summary>
        string SceneProblem(string action, string target);

        /// <summary>Entities for the settings picker.</summary>
        Task<IReadOnlyList<EntityInfo>> Entities();

        /// <summary>
        /// A readable name for [id] while its state is not known (a scene's member before it was asked, or one the home no
        /// longer has); Navi never reads the id's format itself. Cheap, no network.
        /// </summary>
        string FallbackName(string id);

        // ---- rooms and controls (docs/design.md → data; defaults = "not offered") ----

        /// <summary>The home's rooms (Home Assistant areas) with their entities, in the home's order.</summary>
        Task<IReadOnlyList<Room>> Rooms();

        /// <summary>
        /// Switches [id] on or off (light, switch, fan, cover open/close, climate on/off). The default
        /// (<see cref="HomeControlBase.DefaultTurn"/>) asks the state and runs <see cref="Activate"/> (a toggle) only when
        /// it differs from [on]; nothing happens while the state is unknown. Homes with real on and off actions override it.
        /// </summary>
        Task Turn(string id, bool on);

        /// <summary>Sets a 0..100 level: light brightness, cover position (0 = closed), fan speed, volume.</summary>
        Task SetLevel(string id, int percent);

        /// <summary>Sets a target value: the temperature of a climate entity.</summary>
        Task SetTarget(string id, double value);

        /// <summary>Scenes and scripts to offer as "Szenen" (of [roomId] when given and the home knows it, else all).</summary>
        Task<IReadOnlyList<EntityInfo>> Scenes(string roomId = null);

        /// <summary>
        /// Pushes every change of [ids] to [onChange] (any thread) while the returned handle is open (Home Assistant: one
        /// WebSocket subscription). Null = no push; Navi then polls <see cref="States"/> while a page shows them.
        /// [onChange] runs on the plugin's socket thread: it must return quickly and must not call the plugin's network
        /// methods (post to the main thread, <see cref="Bg.Post"/>).
        /// </summary>
        IDisposable Watch(IReadOnlyList<string> ids, Action<EntityState> onChange);

        // ---- speakers (owner 2026-11-29: Musik's Audioausgabe and Gäste; Android f542272; defaults = "none") ----

        /// <summary>
        /// The home's speakers a music service can play on (Home Assistant: the Sonos players, named as their device: the
        /// name Spotify shows), and the groups of them the home has. Their states come through <see cref="Watch"/>
        /// (<see cref="EntityState.Media"/>, <see cref="EntityState.Level"/> the volume).
        /// </summary>
        Task<IReadOnlyList<Speaker>> Speakers();

        /// <summary>
        /// Plays a music service's share link (<see cref="IMusicService.ShareLink"/>: open.spotify.com/…) on [speaker]; a
        /// group's members are joined first (its first one leads).
        /// </summary>
        Task PlayLink(string speaker, string link);

        /// <summary>Play, pause, toggle, next, previous on [speaker].</summary>
        Task SpeakerControl(string speaker, MusicControl action);

        /// <summary>[members] play together with [leader] (their own music stops).</summary>
        Task Group(string leader, IReadOnlyList<string> members);

        /// <summary>[speaker] leaves its group and plays alone.</summary>
        Task Ungroup(string speaker);
    }

    /// <summary>
    /// A speaker of the home (<see cref="IHomeControl.Speakers"/>): [Name] as the music service names it (Sonos: its room);
    /// a [Group] of [Members] (the home's own group of speakers) plays on all of them.
    /// </summary>
    public sealed class Speaker
    {
        public string Id { get; }
        public string Name { get; }
        public bool Group { get; }
        public IReadOnlyList<string> Members { get; }

        public Speaker(string id, string name, bool group = false, IReadOnlyList<string> members = null)
        { Id = id ?? ""; Name = name ?? ""; Group = group; Members = members ?? new string[0]; }
    }

    /// <summary>
    /// What a speaker plays (<see cref="EntityState.Media"/>): [Playing] or not, the track's words and picture (an address
    /// Navi loads as it is; null = none), the position at [At] (ms since 1970; 0 unknown), the speakers it plays together
    /// with ([Grouped], its group's leader first; empty = alone). A value (Android's data class): Equals compares every field.
    /// </summary>
    public sealed class SpeakerMedia : IEquatable<SpeakerMedia>
    {
        public bool Playing { get; }
        public string Title { get; }
        public string Artist { get; }
        public string Album { get; }
        public string Image { get; }
        public long PositionMs { get; }
        public long DurationMs { get; }
        public long At { get; }
        public IReadOnlyList<string> Grouped { get; }

        public SpeakerMedia(bool playing, string title = null, string artist = null, string album = null, string image = null,
            long positionMs = 0L, long durationMs = 0L, long at = 0L, IReadOnlyList<string> grouped = null)
        {
            Playing = playing; Title = title; Artist = artist; Album = album; Image = image;
            PositionMs = positionMs; DurationMs = durationMs; At = at; Grouped = grouped ?? new string[0];
        }

        public bool Equals(SpeakerMedia o) =>
            o != null && Playing == o.Playing && Title == o.Title && Artist == o.Artist && Album == o.Album && Image == o.Image &&
            PositionMs == o.PositionMs && DurationMs == o.DurationMs && At == o.At && Grouped.SequenceEqual(o.Grouped);

        public override bool Equals(object obj) => Equals(obj as SpeakerMedia);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Playing ? 1 : 0;
                h = h * 31 + (Title ?? "").GetHashCode();
                h = h * 31 + (Artist ?? "").GetHashCode();
                h = h * 31 + PositionMs.GetHashCode();
                h = h * 31 + At.GetHashCode();
                return h;
            }
        }
    }

    /// <summary>
    /// [Display] the state as shown on a tile ("3 an", "12 °C · Bewölkt"); [Value] its short main value when the display
    /// says more (the temperature of a weather entity); [Icon] a Material Symbols name that shows the state (weather
    /// condition), null = the tile's own icon. A value: an optimistic change is a <see cref="With"/> copy, and a state equal
    /// to the one shown need not be pushed again (Equals compares every field).
    /// </summary>
    public sealed class EntityState : IEquatable<EntityState>
    {
        static readonly IReadOnlyCollection<HomeFeature> NoControls = new HomeFeature[0];

        public string Id { get; }
        public string Display { get; }
        public bool Active { get; }
        public bool Available { get; }
        public string Value { get; }
        public string Icon { get; }
        /// <summary>The entity's own name without its room in front ("Deckenlicht", not "Wohnzimmer Deckenlicht"); null = unknown.</summary>
        public string Name { get; }
        /// <summary>0..100 level when the entity has one: light brightness, cover position, fan speed, volume.</summary>
        public int? Level { get; }
        /// <summary>Climate: target and current temperature, the target's range and step, its unit ("°C").</summary>
        public double? Target { get; }
        public double? Current { get; }
        public double? Min { get; }
        public double? Max { get; }
        public double? Step { get; }
        public string Unit { get; }
        /// <summary>One short extra line ("Warmweiß", "Heizen", "Position"); null = none.</summary>
        public string Detail { get; }
        /// <summary>What the entity can do (which control page fits).</summary>
        public IReadOnlyCollection<HomeFeature> Controls { get; }
        /// <summary>What it is (the words and icons Navi uses for it).</summary>
        public DeviceKind Kind { get; }
        /// <summary>A weather entity's condition (Start's Zuhause card picks its picture by it); null = none or unknown.</summary>
        public WeatherCondition? Weather { get; }
        /// <summary>The service itself says it is night (Home Assistant's clear-night); Navi's own sun decides otherwise.</summary>
        public bool WeatherNight { get; }
        /// <summary>A weather entity's condition in words, in the UI language („Bewölkt“, without the temperature); null = none (Android 8a414c0).</summary>
        public string WeatherText { get; }
        /// <summary>A speaker's media (owner 2026-11-29: the Musik page's speakers; Android f542272): what it plays; null = no speaker or nothing known.</summary>
        public SpeakerMedia Media { get; }

        public EntityState(string id, string display, bool active, bool available, string value = null, string icon = null, string name = null,
            int? level = null, double? target = null, double? current = null, double? min = null, double? max = null, double? step = null,
            string unit = null, string detail = null, IEnumerable<HomeFeature> controls = null, DeviceKind kind = DeviceKind.Other,
            WeatherCondition? weather = null, bool weatherNight = false, string weatherText = null, SpeakerMedia media = null)
        {
            Id = id; Display = display ?? ""; Active = active; Available = available; Value = value; Icon = icon; Name = name;
            Level = level; Target = target; Current = current; Min = min; Max = max; Step = step; Unit = unit; Detail = detail;
            Controls = controls == null ? NoControls : new HashSet<HomeFeature>(controls).OrderBy(c => c).ToArray();
            Kind = kind; Weather = weather; WeatherNight = weatherNight; WeatherText = weatherText; Media = media;
        }

        /// <summary>
        /// A copy with the given fields changed (Kotlin's copy); a field left null keeps its value. The nullable ones
        /// (value, level …) can only be changed to another value here, not back to null.
        /// </summary>
        public EntityState With(string display = null, bool? active = null, bool? available = null, string value = null, string icon = null,
            string name = null, int? level = null, double? target = null, double? current = null, string detail = null,
            IEnumerable<HomeFeature> controls = null, DeviceKind? kind = null, SpeakerMedia media = null) =>
            new EntityState(Id, display ?? Display, active ?? Active, available ?? Available, value ?? Value, icon ?? Icon, name ?? Name,
                level ?? Level, target ?? Target, current ?? Current, Min, Max, Step, Unit, detail ?? Detail, controls ?? Controls, kind ?? Kind,
                Weather, WeatherNight, WeatherText, media ?? Media);

        public bool Equals(EntityState o) =>
            o != null && Id == o.Id && Display == o.Display && Active == o.Active && Available == o.Available && Value == o.Value &&
            Icon == o.Icon && Name == o.Name && Level == o.Level && Target == o.Target && Current == o.Current && Min == o.Min &&
            Max == o.Max && Step == o.Step && Unit == o.Unit && Detail == o.Detail && Kind == o.Kind && Weather == o.Weather &&
            WeatherNight == o.WeatherNight && WeatherText == o.WeatherText && Controls.SequenceEqual(o.Controls) && Equals(Media, o.Media);

        public override bool Equals(object obj) => Equals(obj as EntityState);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (Id ?? "").GetHashCode();
                h = h * 31 + Display.GetHashCode();
                h = h * 31 + (Active ? 1 : 0) + (Available ? 2 : 0);
                h = h * 31 + (Level ?? -1);
                h = h * 31 + (Target ?? 0).GetHashCode();
                h = h * 31 + (int)Kind;
                return h;
            }
        }
    }

    /// <summary>
    /// An entity for pickers and scene lists. [RoomId] its room (null = home-wide or unknown); [Members] the entities a
    /// scene sets (empty = unknown, e.g. a script); [Kind] what it is.
    /// </summary>
    public sealed class EntityInfo
    {
        public string Id { get; }
        public string Name { get; }
        public string RoomId { get; }
        public IReadOnlyList<string> Members { get; }
        public DeviceKind Kind { get; }

        public EntityInfo(string id, string name, string roomId = null, IReadOnlyList<string> members = null, DeviceKind kind = DeviceKind.Other)
        { Id = id; Name = name ?? ""; RoomId = roomId; Members = members ?? new string[0]; Kind = kind; }
    }

    /// <summary>Android's defaults of <see cref="IHomeControl"/>.</summary>
    public abstract class HomeControlBase : PluginBase, IHomeControl
    {
        public abstract Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids);
        public abstract bool CanActivate(string id);
        public abstract Task Activate(string id);
        public abstract Task RunScene(string action, string target);
        public virtual string SceneProblem(string action, string target) => null;
        public abstract Task<IReadOnlyList<EntityInfo>> Entities();
        public virtual string FallbackName(string id) => id;
        public virtual Task<IReadOnlyList<Room>> Rooms() => Task.FromResult<IReadOnlyList<Room>>(new Room[0]);
        public virtual Task Turn(string id, bool on) => DefaultTurn(this, id, on);
        public virtual Task SetLevel(string id, int percent) => Task.CompletedTask;
        public virtual Task SetTarget(string id, double value) => Task.CompletedTask;
        public virtual Task<IReadOnlyList<EntityInfo>> Scenes(string roomId = null) => Task.FromResult<IReadOnlyList<EntityInfo>>(new EntityInfo[0]);
        public virtual IDisposable Watch(IReadOnlyList<string> ids, Action<EntityState> onChange) => null;
        public virtual Task<IReadOnlyList<Speaker>> Speakers() => Task.FromResult<IReadOnlyList<Speaker>>(new Speaker[0]);
        public virtual Task PlayLink(string speaker, string link) => Task.CompletedTask;
        public virtual Task SpeakerControl(string speaker, MusicControl action) => Task.CompletedTask;
        public virtual Task Group(string leader, IReadOnlyList<string> members) => Task.CompletedTask;
        public virtual Task Ungroup(string speaker) => Task.CompletedTask;

        /// <summary>Android's default of <see cref="IHomeControl.Turn"/>: a toggle only when the known state differs.</summary>
        public static async Task DefaultTurn(IHomeControl home, string id, bool on)
        {
            if (!home.CanActivate(id)) return;
            var states = await home.States(new[] { id }).ConfigureAwait(false);
            if (!states.TryGetValue(id, out var st) || st == null) return;
            if (st.Active != on) await home.Activate(id).ConfigureAwait(false);
        }
    }
}
