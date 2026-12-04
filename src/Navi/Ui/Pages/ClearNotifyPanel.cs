using Navi.Core.Theming;
using Navi.Kit;

namespace Navi.Pages
{
    /// <summary>
    /// Klar's bell list (draft b9; Android's ClearNotifyPanel, 1f2ae65): a light sheet under the bell over Klar's calm scrim;
    /// the focused row with the rim, the filter and „Alle löschen“ with the light seam.
    /// </summary>
    sealed class ClearNotifyPanel : NotifyPanel
    {
        public ClearNotifyPanel(Theme th) : base(th) { }

        protected override float SheetTop => Th.Px(110f);
        protected override uint Veil => Th.Scrim;
        protected override float SheetWidth => Th.Px(720f);
        protected override float SheetRadius => Th.Px(28f);
    }
}
