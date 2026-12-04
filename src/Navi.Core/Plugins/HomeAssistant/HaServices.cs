using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Plugins.HomeAssistant
{
    /// <summary>One Home Assistant action: <c>POST /api/services/&lt;domain&gt;/&lt;service&gt;</c> with [Data] (always with <c>entity_id</c>).</summary>
    internal sealed class ServiceCall
    {
        public readonly string Domain, Service;
        public readonly Dictionary<string, object> Data;

        public ServiceCall(string domain, string service, Dictionary<string, object> data) { Domain = domain; Service = service; Data = data; }

        public string Path => "/api/services/" + Domain + "/" + Service;

        public override string ToString() => Domain + "." + Service + " " + Json.Write(Data);
    }

    /// <summary>Which action switches, dims or sets an entity. Pure; null = the domain has no such action. Port of Android's HaServices.kt.</summary>
    internal static class HaServices
    {
        static readonly HashSet<string> OnOff = new HashSet<string> { "light", "switch", "input_boolean", "fan", "media_player", "group", "humidifier", "siren" };

        /// <summary>On/off. [attrs] (the current attributes) only matter for climate entities without turn_on/turn_off support.</summary>
        public static ServiceCall Turn(string id, bool on, Dictionary<string, object> attrs = null)
        {
            var domain = HaStates.Domain(id);
            if (OnOff.Contains(domain)) return Call(id, on ? "turn_on" : "turn_off");
            switch (domain)
            {
                case "cover": return Call(id, on ? "open_cover" : "close_cover");
                case "climate": return Climate(id, on, attrs);
                case "script": return Call(id, on ? "turn_on" : "turn_off");
                case "scene": return on ? Call(id, "turn_on") : null;
                case "button": case "input_button": return on ? Call(id, "press") : null;
                default: return null;
            }
        }

        /// <summary>
        /// A chosen scene's call (config `home.scenes`, which an API client may write): only a scene-like [entity] in its
        /// natural way, [action] "" or its service ("script.turn_on", "input_boolean.turn_on"). Null = no scene: a door's
        /// lock, an alarm or <c>homeassistant.restart</c> are never run as one (Android's HaServices.scene).
        /// </summary>
        public static ServiceCall Scene(string action, string entity)
        {
            action = action ?? "";
            entity = entity ?? "";
            int dot = entity.IndexOf('.');
            var domain = dot < 0 ? "" : entity.Substring(0, dot);
            if (!SceneServices.TryGetValue(domain, out var services) || !HaStates.ValidId(entity)) return null;
            string service;
            if (action.Length == 0) service = services[0];
            else
            {
                int a = action.IndexOf('.');
                if (a < 0 || action.Substring(0, a) != domain) return null;
                service = action.Substring(a + 1);
                if (Array.IndexOf(services, service) < 0) return null;
            }
            return Call(entity, service);
        }

        /// <summary>The domains a scene may activate and their services; the first is the natural one.</summary>
        static readonly Dictionary<string, string[]> SceneServices = new Dictionary<string, string[]>
        {
            ["scene"] = new[] { "turn_on" }, ["script"] = new[] { "turn_on" }, ["automation"] = new[] { "trigger" },
            ["button"] = new[] { "press" }, ["input_button"] = new[] { "press" },
            ["input_boolean"] = new[] { "toggle", "turn_on", "turn_off" }, ["light"] = new[] { "toggle", "turn_on", "turn_off" },
            ["switch"] = new[] { "toggle", "turn_on", "turn_off" },
        };

        /// <summary>A 0..100 level: brightness (0 = off), cover position (0 = closed), fan speed (0 = off), volume.</summary>
        public static ServiceCall Level(string id, int percent)
        {
            int p = Math.Max(0, Math.Min(100, percent));
            switch (HaStates.Domain(id))
            {
                case "light": return p == 0 ? Call(id, "turn_off") : With(Call(id, "turn_on"), "brightness_pct", p);
                case "cover": return With(Call(id, "set_cover_position"), "position", p);
                case "fan": return p == 0 ? Call(id, "turn_off") : With(Call(id, "set_percentage"), "percentage", p);
                case "media_player": return With(Call(id, "volume_set"), "volume_level", p / 100.0);
                default: return null;
            }
        }

        /// <summary>
        /// A speaker's actions (owner 2026-11-29; Android 5999e5b): a share link to play (Sonos plays open.spotify.com links
        /// through its own Spotify account; the queue is replaced), transport, joining and leaving a group.
        /// </summary>
        public static ServiceCall PlayLink(string id, string link)
        {
            var c = Call(id, "play_media");
            c.Data["media_content_id"] = link;
            c.Data["media_content_type"] = "music";
            c.Data["enqueue"] = "replace";
            return c;
        }

        public static ServiceCall Transport(string id, MusicControl action)
        {
            switch (action)
            {
                case MusicControl.Toggle: return Call(id, "media_play_pause");
                case MusicControl.Play: return Call(id, "media_play");
                case MusicControl.Pause: return Call(id, "media_pause");
                case MusicControl.Next: return Call(id, "media_next_track");
                default: return Call(id, "media_previous_track");
            }
        }

        public static ServiceCall Join(string leader, IReadOnlyList<string> members) =>
            With(Call(leader, "join"), "group_members", members.Cast<object>().ToList());

        public static ServiceCall Unjoin(string id) => Call(id, "unjoin");

        /// <summary>A target temperature.</summary>
        public static ServiceCall Target(string id, double value)
        {
            switch (HaStates.Domain(id))
            {
                case "climate": case "water_heater": return With(Call(id, "set_temperature"), "temperature", value);
                default: return null;
            }
        }

        /// <summary>
        /// climate.turn_on/turn_off need the entity's TURN_ON/TURN_OFF support (Home Assistant 2024.2+); without it the
        /// HVAC mode is set instead: off, or the first of heat_cool, heat, cool, auto the entity offers.
        /// </summary>
        static ServiceCall Climate(string id, bool on, Dictionary<string, object> attrs)
        {
            int sf = attrs?.Int("supported_features") ?? 0;
            int flag = on ? HaStates.ClimateTurnOn : HaStates.ClimateTurnOff;
            if (attrs == null || (sf & flag) != 0) return Call(id, on ? "turn_on" : "turn_off");
            var modes = HaStates.Modes(attrs);
            var mode = on ? new[] { "heat_cool", "heat", "cool", "auto" }.FirstOrDefault(modes.Contains) : modes.Contains("off") ? "off" : null;
            return mode == null ? Call(id, on ? "turn_on" : "turn_off") : With(Call(id, "set_hvac_mode"), "hvac_mode", mode);
        }

        static ServiceCall Call(string id, string service) =>
            new ServiceCall(HaStates.Domain(id), service, new Dictionary<string, object> { ["entity_id"] = id });

        static ServiceCall With(ServiceCall c, string key, object value) { c.Data[key] = value; return c; }
    }
}
