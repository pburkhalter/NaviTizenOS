using System.Collections.Generic;

namespace Navi.Core
{
    // Models of the music library (IMusicService.Albums …) and of the home's rooms (IHomeControl.Rooms), the port of
    // Android's core/Library.kt. UI-free: the pages decide how they look (docs/design.md → data).

    public enum MusicKind { Track, Album, Artist, Playlist, Station }

    /// <summary>What a music service offers beyond playback; the Music page shows a tab only when some service has it.</summary>
    public enum MusicFeature { Albums, Artists, Playlists, Stations, Queue, Seek, Shuffle }

    /// <summary>A transport control of <see cref="IMusicService.Control"/>; its id (<see cref="MusicControls.Id"/>) is its name in the API and on Start's card.</summary>
    public enum MusicControl { Toggle, Play, Pause, Next, Previous }

    public static class MusicControls
    {
        /// <summary>"toggle", "play", "pause", "next", "previous".</summary>
        public static string Id(this MusicControl c)
        {
            switch (c)
            {
                case MusicControl.Toggle: return "toggle";
                case MusicControl.Play: return "play";
                case MusicControl.Pause: return "pause";
                case MusicControl.Next: return "next";
                default: return "previous";
            }
        }

        /// <summary>The control called [id], or null.</summary>
        public static MusicControl? Of(string id)
        {
            switch (id)
            {
                case "toggle": return MusicControl.Toggle;
                case "play": return MusicControl.Play;
                case "pause": return MusicControl.Pause;
                case "next": return MusicControl.Next;
                case "previous": return MusicControl.Previous;
                default: return null;
            }
        }
    }

    public sealed class ArtistPage
    {
        public MusicItem Artist { get; }
        public IReadOnlyList<MusicItem> TopTracks { get; }
        public IReadOnlyList<MusicItem> Albums { get; }
        public IReadOnlyList<MusicItem> Related { get; }
        public ArtistPage(MusicItem artist, IReadOnlyList<MusicItem> topTracks = null, IReadOnlyList<MusicItem> albums = null,
            IReadOnlyList<MusicItem> related = null)
        { Artist = artist; TopTracks = topTracks ?? new MusicItem[0]; Albums = albums ?? new MusicItem[0]; Related = related ?? new MusicItem[0]; }
    }

    /// <summary>
    /// A room of the home (Home Assistant area) and its entities in the home's order; [Kinds] what each of them is, so a
    /// page can pick the room's lights before any state arrived.
    /// </summary>
    public sealed class Room
    {
        public string Id { get; }
        public string Name { get; }
        public IReadOnlyList<string> EntityIds { get; }
        public IReadOnlyDictionary<string, DeviceKind> Kinds { get; }

        public Room(string id, string name, IReadOnlyList<string> entityIds, IReadOnlyDictionary<string, DeviceKind> kinds = null)
        { Id = id; Name = name ?? ""; EntityIds = entityIds ?? new string[0]; Kinds = kinds ?? new Dictionary<string, DeviceKind>(); }

        public DeviceKind Kind(string entityId) => Kinds.TryGetValue(entityId, out var k) ? k : DeviceKind.Other;
    }

    /// <summary>
    /// What a device of the home is, mapped by the home plugin (Home Assistant: from the entity's domain): Navi picks its
    /// words, icon, value and control page by it and never parses ids.
    /// </summary>
    public enum DeviceKind { Light, Cover, Climate, Fan, Media, Switch, Sensor, Weather, Scene, Script, Button, Other }

    /// <summary>
    /// What an entity can do, so Navi picks its control: Toggle on/off, Level a 0..100 slider (brightness, position),
    /// Target a stepper (temperature), Activate a one-shot (scene, script, button).
    /// </summary>
    public enum HomeFeature { Toggle, Level, Target, Activate }

    /// <summary>
    /// The weather of a <see cref="DeviceKind.Weather"/> entity, plugin-neutral (owner 2026-11-28: Start's Zuhause card shows
    /// a picture per condition): the home plugin maps its own states to these; nothing else knows a service's words.
    /// </summary>
    public enum WeatherCondition { Clear, PartlyCloudy, Cloudy, Fog, Rain, Sleet, Snow, Thunder }

    public static class WeatherConditions
    {
        /// <summary>Every condition in order.</summary>
        public static readonly IReadOnlyList<WeatherCondition> All = new[]
        {
            WeatherCondition.Clear, WeatherCondition.PartlyCloudy, WeatherCondition.Cloudy, WeatherCondition.Fog,
            WeatherCondition.Rain, WeatherCondition.Sleet, WeatherCondition.Snow, WeatherCondition.Thunder,
        };

        /// <summary>"clear", "partly-cloudy", "cloudy", "fog", "rain", "sleet", "snow", "thunder" (the picture ids' second part).</summary>
        public static string Id(this WeatherCondition c)
        {
            switch (c)
            {
                case WeatherCondition.Clear: return "clear";
                case WeatherCondition.PartlyCloudy: return "partly-cloudy";
                case WeatherCondition.Cloudy: return "cloudy";
                case WeatherCondition.Fog: return "fog";
                case WeatherCondition.Rain: return "rain";
                case WeatherCondition.Sleet: return "sleet";
                case WeatherCondition.Snow: return "snow";
                default: return "thunder";
            }
        }
    }
}
