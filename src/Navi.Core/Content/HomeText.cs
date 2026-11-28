using System;
using System.Linq;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// How the home's devices read (Android's content/HomeText.kt; docs/design.md → home): the kind of a device ("Licht",
    /// "Jalousien", "Heizung"), its main value ("75 %", "21 °C", "Aus") and its short state line, made from
    /// <see cref="EntityState"/>'s fields (not from its tile text), so an optimistic change shows the same words the pushed
    /// state will. The kind is the plugin's (<see cref="DeviceKind"/>); nothing here reads entity ids. UI-free: the pages
    /// and the search use it.
    /// </summary>
    public static class HomeText
    {
        public static string KindLabel(DeviceKind k)
        {
            switch (k)
            {
                case DeviceKind.Light: return T("home.kind.light");
                case DeviceKind.Cover: return T("home.kind.cover");
                case DeviceKind.Climate: return T("home.kind.climate");
                case DeviceKind.Fan: return T("home.kind.fan");
                case DeviceKind.Media: return T("home.kind.media");
                case DeviceKind.Switch: return T("home.kind.switch");
                default: return T("home.kind.other");
            }
        }

        public static string OnOff(bool on) => on ? T("common.on") : T("common.off");

        /// <summary>A temperature as the design writes it: "21 °C", "21,5 °C" (no decimals when whole).</summary>
        public static string Temperature(double v, string unit)
        {
            var s = Math.Abs(v - Math.Round(v)) < 0.05 ? ((long)Math.Round(v)).ToString(I18n.Locale) : v.ToString("0.0", I18n.Locale);
            return s + " " + (unit ?? "°C");
        }

        /// <summary>The big value of a device: "75 %", "21 °C", "An", "Aus"; "–" while it is unavailable.</summary>
        public static string Value(EntityState s)
        {
            if (s == null) return "…";
            if (!s.Available) return "–";
            if (s.Kind == DeviceKind.Climate)
            {
                if (!s.Active && s.Controls.Contains(HomeFeature.Toggle)) return T("common.off");
                if (s.Target != null) return Temperature(s.Target.Value, s.Unit);
                return s.Current != null ? Temperature(s.Current.Value, s.Unit) : s.Display;
            }
            if (s.Controls.Contains(HomeFeature.Level) && s.Level != null)
                return s.Kind == DeviceKind.Cover || s.Active ? T("format.percent", s.Level.Value) : T("common.off");
            if (s.Controls.Contains(HomeFeature.Toggle)) return OnOff(s.Active);
            return s.Display;
        }

        /// <summary>The state word after a device's name: "An", "Position", "Solltemperatur", "Geschlossen".</summary>
        public static string StateWord(EntityState s)
        {
            if (s == null) return "";
            if (!s.Available) return T("home.state.unavailable");
            switch (s.Kind)
            {
                case DeviceKind.Climate:
                    return s.Active || !s.Controls.Contains(HomeFeature.Toggle) ? T("home.state.target") : T("common.off");
                case DeviceKind.Cover:
                    if (s.Controls.Contains(HomeFeature.Level)) return (s.Level ?? 0) == 0 ? T("home.state.closed") : T("home.state.position");
                    return s.Active ? T("home.state.open") : T("home.state.closed");
                case DeviceKind.Media:
                    return s.Active && s.Detail != null ? s.Detail : OnOff(s.Active);
                default:
                    return s.Controls.Contains(HomeFeature.Toggle) || s.Controls.Contains(HomeFeature.Level) ? OnOff(s.Active) : s.Display;
            }
        }

        /// <summary>The device's name without its kind ("Deckenlicht"), or null when it is only called by its kind.</summary>
        public static string Name(EntityState s, DeviceKind kind) =>
            s != null && !string.IsNullOrWhiteSpace(s.Name) && !string.Equals(s.Name, KindLabel(kind), StringComparison.OrdinalIgnoreCase) ? s.Name : null;
    }
}
