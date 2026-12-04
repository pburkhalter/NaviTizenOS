using Navi.Core.Theming;
using Navi.Focus;
using Navi.Pages;

namespace Navi
{
    /// <summary>
    /// The one place that names the designs' kits (Android's theme/Designs.kt `kit`, docs/designs.md); the designs
    /// themselves (id, name, modes, the fairy's default) are Navi.Core's <see cref="Designs"/>. `clear` („Klar“) is
    /// <see cref="ClearKit"/>; `focus` („Fokus“) is <see cref="FocusKit"/> over a Klar kit of Fokus's tokens for the pages
    /// it does not have yet (Android's <c>FocusKit by ClearKit(theme)</c>: handed in here, so no design names another's
    /// classes). An unknown id is Klar's. Config `ui.design` names it, applied at a start.
    /// </summary>
    static class Kits
    {
        /// <summary>The kit of the design [theme] belongs to.</summary>
        public static DesignKit For(Theme theme)
        {
            switch (theme.Id)
            {
                case Designs.Focus: return new FocusKit(theme, new ClearKit(theme));
                default: return new ClearKit(theme);
            }
        }
    }
}
