using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.HomeAssistant
{
    /// <summary>An entity's state as Home Assistant keeps it: the state string and its attributes (mutable, diffs apply to it).</summary>
    internal sealed class RawState
    {
        public string State;
        public readonly Dictionary<string, object> Attrs;

        public RawState(string state, Dictionary<string, object> attrs) { State = state ?? ""; Attrs = attrs ?? new Dictionary<string, object>(); }

        /// <summary>From a full state object (REST <c>/api/states/&lt;id&gt;</c>).</summary>
        public static RawState Of(Dictionary<string, object> full) =>
            new RawState(full.StrOrNull("state") ?? "", full.Obj("attributes") ?? new Dictionary<string, object>());
    }

    /// <summary>
    /// Home Assistant state → Navi's <see cref="EntityState"/>: tile text, level, climate values, a short detail and the
    /// controls that fit (by domain and <c>supported_features</c>). Pure, no I/O. Port of Android's HaStates.kt.
    /// </summary>
    internal static class HaStates
    {
        static readonly HashSet<string> Active = new HashSet<string> { "on", "heat", "cool", "heat_cool", "auto", "dry", "fan_only", "playing" };

        /// <summary>Domains whose state is a timestamp or "unknown" by nature (one-shots): only "unavailable" means unavailable.</summary>
        static readonly HashSet<string> OneShot = new HashSet<string> { "scene", "script", "button", "input_button" };

        // supported_features bits (homeassistant/components/<domain>/const.py)
        const int CoverOpen = 1;
        const int CoverClose = 2;
        const int CoverSetPosition = 4;
        const int FanSetSpeed = 1;
        const int ClimateTargetTemperature = 1;
        public const int ClimateTurnOff = 128;
        public const int ClimateTurnOn = 256;
        const int MediaVolumeSet = 4;
        const int MediaTurnOn = 128;
        const int MediaTurnOff = 256;

        /// <summary>"light.x" → "light" (Kotlin's substringBefore('.'): the whole id without a dot).</summary>
        public static string Domain(string id) { int i = id.IndexOf('.'); return i < 0 ? id : id.Substring(0, i); }

        /// <summary>"light.x" → "x" (Kotlin's substringAfter('.'): the whole id without a dot).</summary>
        public static string ObjectId(string id) { int i = id.IndexOf('.'); return i < 0 ? id : id.Substring(i + 1); }

        /// <summary>A number at [key] like org.json's optDouble (numeric strings too); null when missing, JSON null or not a number.</summary>
        public static double? Number(Dictionary<string, object> a, string key)
        {
            if (a == null || !a.TryGetValue(key, out var v) || v == null) return null;
            if (v is double d) return double.IsNaN(d) ? (double?)null : d;
            return v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) && !double.IsNaN(p) ? (double?)p : null;
        }

        /// <summary>Kotlin's roundToInt: ties towards positive infinity (Math.Round would round them to even).</summary>
        static int RoundToInt(double x) => (int)Math.Floor(x + 0.5);

        static int Coerce(int v) => Math.Max(0, Math.Min(100, v));

        /// <summary>
        /// Maps [raw] of [id]. [membersOn]: how many members of a light group are on (null = not a group); [unit] the
        /// home's temperature unit; [area] the name of the entity's room, cut from the front of its name
        /// ("Wohnzimmer Deckenlicht" → "Deckenlicht"); [baseUrl] the home's address (a speaker's picture, <see cref="Media"/>).
        /// </summary>
        public static EntityState Map(string id, RawState raw, int? membersOn = null, string unit = "°C", string area = null, string baseUrl = "")
        {
            var domain = Domain(id);
            var state = raw.State;
            var a = raw.Attrs;
            bool available = OneShot.Contains(domain) ? state != "unavailable" : state != "unavailable" && state != "unknown";
            var controls = Controls(domain, a);
            bool climate = domain == "climate";
            double? temp = domain == "weather" ? Number(a, "temperature") : climate ? Number(a, "current_temperature") : null;
            var friendly = a.StrOrNull("friendly_name");
            bool active;
            if (domain == "binary_sensor") active = false;
            else if (domain == "cover") active = state == "open" || state == "opening";
            else active = Active.Contains(state);
            return new EntityState(
                id,
                Display(domain, state, a, membersOn, unit, available),
                active: available && active,
                available: available,
                value: temp == null ? null : temp.Value.ToString("0", I18n.Locale) + "°",
                icon: domain == "weather" ? WeatherIcon(state) : null,
                name: friendly == null ? null : area != null ? StripPrefix(friendly, area) : friendly,
                level: available ? Level(domain, state, a, controls) : null,
                target: climate ? Number(a, "temperature") : null,
                current: climate ? Number(a, "current_temperature") : null,
                min: climate ? Number(a, "min_temp") : null,
                max: climate ? Number(a, "max_temp") : null,
                step: climate ? Number(a, "target_temp_step") ?? (unit == "°F" ? 1.0 : 0.5) : (double?)null,
                unit: climate ? unit : null,
                detail: available ? Detail(domain, state, a, controls) : null,
                controls: controls,
                kind: Kind(id),
                weather: domain == "weather" && available ? Condition(state) : (WeatherCondition?)null,
                weatherNight: domain == "weather" && state == "clear-night",
                weatherText: domain == "weather" && available ? Weather(state) : null,
                media: domain == "media_player" && available ? Media(state, a, baseUrl) : null);
        }

        /// <summary>
        /// A media player's media (owner 2026-11-29: the Musik page's speakers; Android 5999e5b): its track, the picture
        /// (Home Assistant's proxy address with its own access token, made absolute with [baseUrl]), the position, the
        /// speakers it plays with (<c>group_members</c>: Sonos, the leader first).
        /// </summary>
        public static SpeakerMedia Media(string state, Dictionary<string, object> a, string baseUrl)
        {
            var pic = a.StrOrNull("entity_picture");
            if (pic != null && pic.StartsWith("/", StringComparison.Ordinal)) pic = (baseUrl ?? "") + pic;
            if (pic != null && !pic.StartsWith("http", StringComparison.Ordinal)) pic = null;
            var grouped = a.Arr("group_members").Strings();
            var at = a.StrOrNull("media_position_updated_at");
            return new SpeakerMedia(
                playing: state == "playing",
                title: a.StrOrNull("media_title"),
                artist: a.StrOrNull("media_artist"),
                album: a.StrOrNull("media_album_name"),
                image: pic,
                positionMs: (long)((Number(a, "media_position") ?? 0.0) * 1000),
                durationMs: (long)((Number(a, "media_duration") ?? 0.0) * 1000),
                at: at != null && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.ToUnixTimeMilliseconds() : 0L,
                grouped: grouped.Count > 1 ? grouped : new List<string>());
        }

        /// <summary>The integrations of the speakers: Sonos (Spotify through its own account) and Home Assistant's groups.</summary>
        public const string SonosPlatform = "sonos";
        public const string GroupPlatform = "group";

        /// <summary>
        /// The speakers of [players] (the registries' media players, in room order): the Sonos ones named as their device,
        /// then the groups (their states in [raws]) whose members are all Sonos, named as the group. Anything else (a TV, a
        /// voice satellite, the HomePod) is none.
        /// </summary>
        public static List<Speaker> Speakers(IReadOnlyList<HaRegistry.Player> players, IReadOnlyDictionary<string, RawState> raws, Func<string, string> fallback)
        {
            var sonos = players.Where(p => p.Platform == SonosPlatform).ToList();
            var ids = new HashSet<string>(sonos.Select(p => p.Id));
            var outp = sonos.Select(p => new Speaker(p.Id, p.Device ?? fallback(p.Id))).ToList();
            foreach (var g in players.Where(p => p.Platform == GroupPlatform))
            {
                if (!raws.TryGetValue(g.Id, out var raw)) continue;
                var members = PlayerMembers(g.Id, raw);
                if (members.Count < 2 || !members.All(ids.Contains)) continue;
                outp.Add(new Speaker(g.Id, raw.Attrs.StrOrNull("friendly_name") ?? fallback(g.Id), group: true, members: members));
            }
            return outp;
        }

        /// <summary>A media player group's speakers (its <c>entity_id</c> attribute).</summary>
        public static List<string> PlayerMembers(string id, RawState raw)
        {
            if (raw == null || !id.StartsWith("media_player.", StringComparison.Ordinal)) return new List<string>();
            return raw.Attrs.Arr("entity_id").Strings().Where(m => m != id).ToList();
        }

        /// <summary>What the entity [id] is, by its domain (Navi never parses entity ids).</summary>
        public static DeviceKind Kind(string id)
        {
            switch (Domain(id))
            {
                case "light": return DeviceKind.Light;
                case "cover": return DeviceKind.Cover;
                case "climate": case "water_heater": return DeviceKind.Climate;
                case "fan": return DeviceKind.Fan;
                case "media_player": return DeviceKind.Media;
                case "switch": case "input_boolean": case "group": case "humidifier": case "siren": return DeviceKind.Switch;
                case "sensor": case "binary_sensor": return DeviceKind.Sensor;
                case "weather": return DeviceKind.Weather;
                case "scene": return DeviceKind.Scene;
                case "script": return DeviceKind.Script;
                case "button": case "input_button": return DeviceKind.Button;
                default: return DeviceKind.Other;
            }
        }

        /// <summary>The members of a light group (its <c>entity_id</c> attribute), else empty.</summary>
        public static List<string> GroupMembers(string id, RawState raw)
        {
            if (raw == null || !id.StartsWith("light.", StringComparison.Ordinal)) return new List<string>();
            return raw.Attrs.Arr("entity_id").Strings().Where(m => m != id).ToList();
        }

        /// <summary>
        /// What a scene sets: its <c>entity_id</c> attribute (scenes of Home Assistant itself list it; integration scenes
        /// such as Hue's do not). Empty for anything else (a script's steps are not in its state).
        /// </summary>
        public static List<string> SceneMembers(string id, RawState raw)
        {
            if (raw == null || !id.StartsWith("scene.", StringComparison.Ordinal)) return new List<string>();
            return raw.Attrs.Arr("entity_id").Strings();
        }

        /// <summary>Light groups that are on: how many members are on ("3 an"), counted in [raws]; null otherwise.</summary>
        public static int? MembersOn(string id, RawState raw, IReadOnlyDictionary<string, RawState> raws)
        {
            if (raw.State != "on") return null;
            var members = GroupMembers(id, raw);
            if (members.Count == 0) return null;
            return members.Count(m => raws.TryGetValue(m, out var r) && r.State == "on");
        }

        public static List<HomeFeature> Controls(string domain, Dictionary<string, object> a)
        {
            int sf = a.Int("supported_features");
            var outp = new List<HomeFeature>(4);
            switch (domain)
            {
                case "light":
                    outp.Add(HomeFeature.Toggle);
                    if (Dimmable(a)) outp.Add(HomeFeature.Level);
                    break;
                case "switch": case "input_boolean": case "group":
                    outp.Add(HomeFeature.Toggle);
                    break;
                // Fans: older integrations do not set TURN_ON/TURN_OFF, but on/off always works through fan.turn_on/off.
                case "fan":
                    outp.Add(HomeFeature.Toggle);
                    if ((sf & FanSetSpeed) != 0) outp.Add(HomeFeature.Level);
                    break;
                case "cover":
                    if ((sf & (CoverOpen | CoverClose)) != 0) outp.Add(HomeFeature.Toggle);
                    if ((sf & CoverSetPosition) != 0) outp.Add(HomeFeature.Level);
                    break;
                case "climate":
                    if ((sf & (ClimateTurnOn | ClimateTurnOff)) != 0 || Modes(a).Contains("off")) outp.Add(HomeFeature.Toggle);
                    if ((sf & ClimateTargetTemperature) != 0) outp.Add(HomeFeature.Target);
                    break;
                case "media_player":
                    if ((sf & (MediaTurnOn | MediaTurnOff)) != 0) outp.Add(HomeFeature.Toggle);
                    if ((sf & MediaVolumeSet) != 0) outp.Add(HomeFeature.Level);
                    break;
                case "scene": case "script": case "button": case "input_button":
                    outp.Add(HomeFeature.Activate);
                    break;
            }
            return outp;
        }

        public static List<string> Modes(Dictionary<string, object> a) => a?.Arr("hvac_modes").Strings() ?? new List<string>();

        /// <summary>A light that can dim: any colour mode other than on/off (the attribute is there whether on or off).</summary>
        static bool Dimmable(Dictionary<string, object> a)
        {
            if (!(a.TryGetValue("supported_color_modes", out var v) && v is List<object> list)) return a.Has("brightness");
            return list.Strings().Any(m => m != "onoff" && m != "unknown");
        }

        static int? Level(string domain, string state, Dictionary<string, object> a, List<HomeFeature> controls)
        {
            if (!controls.Contains(HomeFeature.Level)) return null;
            switch (domain)
            {
                case "light": return state != "on" ? 0 : Number(a, "brightness") is double b ? Pct(b) : (int?)null;
                case "cover": return Number(a, "current_position") is double p ? Coerce(RoundToInt(p)) : (int?)null;
                case "fan": return state != "on" ? 0 : Number(a, "percentage") is double f ? Coerce(RoundToInt(f)) : (int?)null;
                case "media_player": return Number(a, "volume_level") is double v ? Coerce(RoundToInt(v * 100)) : (int?)null;
                default: return null;
            }
        }

        /// <summary>brightness 0..255 → percent, rounded like Home Assistant's brightness_pct.</summary>
        static int Pct(double brightness) => Coerce(RoundToInt(brightness * 100 / 255));

        static string Detail(string domain, string state, Dictionary<string, object> a, List<HomeFeature> controls)
        {
            switch (domain)
            {
                case "light":
                    if (state != "on") return null;
                    switch (a.StrOrNull("color_mode"))
                    {
                        case "color_temp":
                            var k = Kelvin(a);
                            if (k == null) return null;
                            return k < 3500 ? T("homeassistant.detail.warm_white") : k < 5000 ? T("homeassistant.detail.neutral_white") : T("homeassistant.detail.cool_white");
                        case "hs": case "xy": case "rgb": case "rgbw": case "rgbww":
                            return T("homeassistant.detail.colour");
                        default:
                            return null;
                    }
                case "cover": return controls.Contains(HomeFeature.Level) ? T("homeassistant.detail.position") : null;
                case "climate": return Hvac(state);
                case "media_player": return state == "playing" || state == "paused" ? a.StrOrNull("media_title") : null;
                default: return null;
            }
        }

        /// <summary>Colour temperature in Kelvin (older Home Assistant reports mireds only).</summary>
        static double? Kelvin(Dictionary<string, object> a)
        {
            var k = Number(a, "color_temp_kelvin");
            if (k != null) return k;
            var mired = Number(a, "color_temp");
            return mired > 0 ? 1_000_000 / mired : null;
        }

        static string Hvac(string mode)
        {
            switch (mode)
            {
                case "heat": return T("homeassistant.hvac.heat");
                case "cool": return T("homeassistant.hvac.cool");
                case "heat_cool": return T("homeassistant.hvac.heat_cool");
                case "auto": return T("homeassistant.hvac.auto");
                case "dry": return T("homeassistant.hvac.dry");
                case "fan_only": return T("homeassistant.hvac.fan_only");
                case "off": return T("homeassistant.hvac.off");
                default: return null;
            }
        }

        static string Display(string domain, string state, Dictionary<string, object> a, int? membersOn, string unit, bool available)
        {
            if (!available) return T("homeassistant.state.unavailable");
            var on = T("homeassistant.state.on");
            var off = T("homeassistant.state.off");
            switch (domain)
            {
                case "light":
                    if (state != "on") return off;
                    if (membersOn != null && membersOn > 0) return T("homeassistant.state.members_on", membersOn.Value);
                    return Number(a, "brightness") is double b ? T("format.percent", Pct(b)) : on;
                case "switch": case "input_boolean": case "group":
                    return state == "on" ? on : off;
                case "fan":
                    if (state != "on") return off;
                    return Number(a, "percentage") is double f ? T("format.percent", RoundToInt(f)) : on;
                case "cover":
                    if (Number(a, "current_position") is double p) return T("format.percent", RoundToInt(p));
                    switch (state)
                    {
                        case "open": return T("homeassistant.state.open");
                        case "closed": return T("homeassistant.state.closed");
                        case "opening": return T("homeassistant.state.opening");
                        case "closing": return T("homeassistant.state.closing");
                        default: return state;
                    }
                case "climate":
                {
                    var temp = Number(a, "current_temperature");
                    var text = temp == null ? "" : temp.Value.ToString("0.0", I18n.Locale) + " " + unit;
                    if (state == "off") return string.Join(" · ", new[] { text, off }.Where(x => x.Length > 0));
                    return text.Length > 0 ? text : Hvac(state) ?? state;
                }
                case "weather":
                {
                    var temp = Number(a, "temperature");
                    var u = a.StrOrNull("temperature_unit") ?? "°C";
                    return string.Join(" · ", new[] { temp == null ? "" : temp.Value.ToString("0", I18n.Locale) + " " + u, Weather(state) }.Where(x => x.Length > 0));
                }
                case "binary_sensor":
                    return state == "on" ? T("homeassistant.state.occupied") : T("homeassistant.state.clear");
                case "sensor":
                    return (state + " " + (a.StrOrNull("unit_of_measurement") ?? "")).Trim();
                case "media_player":
                    switch (state)
                    {
                        case "playing": return T("homeassistant.state.playing");
                        case "paused": return T("homeassistant.state.paused");
                        case "off": case "standby": return off;
                        default: return on;
                    }
                case "script":
                    return state == "on" ? T("homeassistant.state.running") : "";
                case "scene": case "button": case "input_button":
                    return "";
                default:
                    return state;
            }
        }

        /// <summary>A Material Symbols name for a weather condition (Navi has these icons).</summary>
        static string WeatherIcon(string c)
        {
            switch (c)
            {
                case "sunny": return "sunny";
                case "clear-night": return "clear_night";
                case "partlycloudy": return "partly_cloudy_day";
                case "cloudy": return "cloud";
                case "rainy": case "pouring": return "rainy";
                case "snowy": case "snowy-rainy": case "hail": return "weather_snowy";
                case "fog": return "foggy";
                case "lightning": case "lightning-rainy": return "thunderstorm";
                case "windy": case "windy-variant": return "air";
                default: return null;
            }
        }

        /// <summary>
        /// Home Assistant's weather state as Navi's neutral condition (Start's Zuhause card picks its picture by it); the
        /// night of clear-night is <see cref="EntityState.WeatherNight"/>. Anything else (exceptional, a new state) is cloudy.
        /// </summary>
        public static WeatherCondition Condition(string c)
        {
            switch (c)
            {
                case "sunny": case "clear-night": return WeatherCondition.Clear;
                case "partlycloudy": case "windy": return WeatherCondition.PartlyCloudy;
                case "fog": return WeatherCondition.Fog;
                case "rainy": case "pouring": return WeatherCondition.Rain;
                case "snowy-rainy": case "hail": return WeatherCondition.Sleet;
                case "snowy": return WeatherCondition.Snow;
                case "lightning": case "lightning-rainy": return WeatherCondition.Thunder;
                default: return WeatherCondition.Cloudy;
            }
        }

        static string Weather(string c)
        {
            switch (c)
            {
                case "sunny": return T("homeassistant.weather.sunny");
                case "clear-night": return T("homeassistant.weather.clear_night");
                case "partlycloudy": return T("homeassistant.weather.partly_cloudy");
                case "cloudy": return T("homeassistant.weather.cloudy");
                case "rainy": return T("homeassistant.weather.rainy");
                case "pouring": return T("homeassistant.weather.pouring");
                case "snowy": return T("homeassistant.weather.snowy");
                case "snowy-rainy": return T("homeassistant.weather.snowy_rainy");
                case "fog": return T("homeassistant.weather.fog");
                case "hail": return T("homeassistant.weather.hail");
                case "lightning": case "lightning-rainy": return T("homeassistant.weather.lightning");
                case "windy": case "windy-variant": return T("homeassistant.weather.windy");
                default: return c;
            }
        }

        const string Separators = " :-_|·";

        /// <summary>
        /// [name] without the room name in front, like Home Assistant's area cards ("Wohnzimmer Deckenlicht",
        /// "Wohnzimmer: Deckenlicht" → "Deckenlicht"); unchanged when nothing would remain.
        /// </summary>
        public static string StripPrefix(string name, string prefix)
        {
            if (prefix.Length == 0 || name.Length <= prefix.Length || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return name;
            if (Separators.IndexOf(name[prefix.Length]) < 0) return name;
            var rest = name.Substring(prefix.Length).TrimStart(Separators.ToCharArray());
            if (rest.Length == 0) return name;
            return char.IsLower(rest[0]) ? char.ToUpperInvariant(rest[0]) + rest.Substring(1) : rest;
        }

        /// <summary>Home Assistant's valid_entity_id (core.py); one malformed id would make it refuse a whole subscription.</summary>
        static readonly Regex EntityId = new Regex(@"^(?!.+__)(?!_)[0-9a-z_]+(?<!_)\.(?!_)[0-9a-z_]+(?<!_)\z", RegexOptions.CultureInvariant);

        public static bool ValidId(string id) => id != null && EntityId.IsMatch(id);

        /// <summary>Whether Navi would show [a] and [b] the same (no need to push [b]).</summary>
        public static bool Same(EntityState a, EntityState b) => Equals(a, b);
    }
}
