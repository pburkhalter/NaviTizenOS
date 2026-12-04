using Navi.Core.Theming;
using Navi.Pages;

namespace Navi
{
    /// <summary>
    /// The one place that names the designs' kits (Android's theme/Designs.kt `kit`, docs/designs.md); the designs
    /// themselves (id, name, modes, the fairy's default) are Navi.Core's <see cref="Designs"/>. `clear` („Klar“) is
    /// <see cref="ClearKit"/>; `focus` („Fokus“) is Klar's kit drawn in Fokus's tokens until Fokus's own pages come to
    /// Tizen (as Android's FocusKit began). An unknown id is Klar's. Config `ui.design` names it, applied at a start.
    /// </summary>
    static class Kits
    {
        /// <summary>The kit of the design [theme] belongs to.</summary>
        public static DesignKit For(Theme theme)
        {
            switch (theme.Id)
            {
                case Designs.Focus: return new ClearKit(theme);
                default: return new ClearKit(theme);
            }
        }
    }
}
