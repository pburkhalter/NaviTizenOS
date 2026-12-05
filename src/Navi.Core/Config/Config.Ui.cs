using System.Collections.Generic;
using System.Linq;

namespace Navi.Core
{
    // The look, the language, Start's entries, the wizard and the place (Android: the accessors at
    // the top of data/Config.kt). Each key's default and validation live here.
    public sealed partial class Config
    {
        public const double DefaultLat = 47.37, DefaultLon = 8.54; // Zurich, like the Android default

        /// <summary>UI language override (`ui.language`: "en", "de" …; "" = the system language). Takes effect at the next start.</summary>
        public string Language { get => Str("ui", "language"); set => Put("ui", "language", value ?? ""); }

        /// <summary>
        /// Destinations switched off (`ui.navHide`, keys like "play"; Einstellungen → Allgemein → Bereiche writes it through
        /// <see cref="Navigation.Nav.WithHidden"/>); Start and Einstellungen cannot be hidden. Applies at once.
        /// </summary>
        public List<string> NavHidden
        {
            get => StringList("ui", "navHide");
            set => Put("ui", "navHide", (value ?? new List<string>()).Select(x => (object)x).ToList());
        }

        /// <summary>
        /// Start's looks (`ui.startStyle`): the design's tall art cards, live cards, or recently used content on full-screen
        /// artwork („Vollbild“, Android d9e6c57: the shared SpotlightStart).
        /// </summary>
        public const string StartDesign = "design", StartCards = "cards", StartFullscreen = "fullscreen";

        /// <summary>
        /// The design (`ui.design`, Android's docs/designs.md): an id of <see cref="Theming.Designs"/> (Klar by default and
        /// for an unknown id). Applies at the next start (<see cref="Theming.Theme.Current"/> is parsed once). Switching it
        /// hands the fairy back to the new design's default: `fairy.enabled` goes (<see cref="FairyByDefault"/>). The old
        /// keys `ui.theme`, `ui.themeTokens` and `ui.nav` stay ignored.
        /// </summary>
        public string Design
        {
            get => Theming.Designs.ById(Str("ui", "design")).Id;
            set
            {
                var id = Theming.Designs.ById(value).Id;
                var switching = id != Design;
                Change(r =>
                {
                    if (switching) Section(r, "fairy").Remove("enabled");
                    Section(r, "ui")["design"] = id;
                });
            }
        }

        /// <summary>The design's brightness (`ui.designMode`: dark/light where the design has both; "" = its first). Next start.</summary>
        public string DesignMode
        {
            get => Theming.Designs.Mode(Theming.Designs.ById(Design), Str("ui", "designMode"));
            set => Put("ui", "designMode", value ?? "");
        }

        /// <summary>
        /// Whether the fairy is on while `fairy.enabled` is unset: the configured design's default (Android's fairyEnabled
        /// getter, <see cref="Theming.Designs.Design.FairyByDefault"/>: Klar on, Fokus off).
        /// </summary>
        public bool FairyByDefault => Theming.Designs.ById(Design).FairyByDefault;

        /// <summary>
        /// How Start shows its entries (`ui.startStyle`): <see cref="StartCards"/> (the default since 2026-11-27, owner) or
        /// <see cref="StartDesign"/> or <see cref="StartFullscreen"/>; Start reads any other value as the art cards. Applies at once.
        /// </summary>
        public string StartStyle
        {
            get { var v = Str("ui", "startStyle", StartCards); return v.Length == 0 ? StartCards : v; }
            set => Put("ui", "startStyle", value ?? "");
        }

        /// <summary>
        /// Demo content for every area whose plugin is not ready (`ui.demo`, API/developer, never on by default; while it is
        /// on, Einstellungen → Allgemein → Einrichtung shows „Beispielinhalte“ to switch it off, Android d5f0b20).
        /// </summary>
        public bool Demo { get => Bool("ui", "demo", false); set => Put("ui", "demo", value); }

        /// <summary>
        /// The demo media server (`ui.demoMedia`, ending in "/"; developer only). Default: Android's tools/demo_media on
        /// the Mac, reached on loopback by the preview (Android's emulator reaches its host as 10.0.2.2).
        /// </summary>
        public string DemoMedia
        {
            get
            {
                var v = Str("ui", "demoMedia");
                if (v.Length == 0) v = "http://127.0.0.1:8642/";
                return v.EndsWith("/") ? v : v + "/";
            }
        }

        /// <summary>Entries on Start, in order (`start`): watch, music, play, home.</summary>
        public List<string> StartPages
        {
            get
            {
                var l = StringList(null, "start");
                return l.Count > 0 ? l : StartDefault.ToList();
            }
        }

        /// <summary>The setup wizard was finished once (`setup.done`); until then it opens on Start. Written, not announced.</summary>
        public bool SetupDone { get => Bool("setup", "done", false); set => Put("setup", "done", value, notify: false); }

        /// <summary>
        /// The wizard's step to go on with after Navi restarted for another language (`setup.resume`, Android's): read and
        /// cleared when the wizard opens; "" = from the first step.
        /// </summary>
        public string SetupResume { get => Str("setup", "resume"); set => Put("setup", "resume", value ?? "", notify: false); }

        /// <summary>Where the TV stands (`location`: lat/lon for the sun's phases, default Zurich; `name` for Zuhause's card, "" = none).</summary>
        public double LocationLat => Double("location", "lat", DefaultLat);
        public double LocationLon => Double("location", "lon", DefaultLon);
        public string LocationName => Str("location", "name");
    }
}
