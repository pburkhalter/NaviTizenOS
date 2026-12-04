using Navi.Core.Theming;
using Navi.Pages;

namespace Navi
{
    /// <summary>
    /// The designs Navi offers (Android's theme/Designs.kt, docs/designs.md), the one place that names their kits:
    /// <see cref="Clear"/> („Klar“, <see cref="ClearKit"/>) and <see cref="Focus"/> („Fokus“: Klar's kit until Fokus's own
    /// pages come to Tizen). An unknown id is Klar. Config `ui.design` picks one on Android (Einstellungen → Aussehen,
    /// applied after a restart); Tizen reads no such key yet, so the app asks for <see cref="Default"/>.
    /// </summary>
    static class Designs
    {
        public const string Clear = "clear";
        public const string Focus = "focus";
        /// <summary>The design the app builds (until the config names one).</summary>
        public const string Default = Clear;

        /// <summary>The kit of design [id] with the tokens [theme]; Klar for an unknown id.</summary>
        public static DesignKit Kit(string id, Theme theme)
        {
            switch (id)
            {
                // Fokus (Android's ui/focus, FocusKit) has no pages of its own on Tizen yet: Klar's stand in.
                case Focus: return new ClearKit(theme);
                default: return new ClearKit(theme);
            }
        }
    }
}
