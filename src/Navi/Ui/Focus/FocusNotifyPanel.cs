using Navi.Core.Theming;
using Navi.Kit;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's bell list (drafts b3–b6; Android's FocusNotifyPanel, 1f2ae65): the dark sheet straight under the header line,
    /// its right edge on the content edge, over the page dimmed far (the header stays bright above it); rows fill white with
    /// dark text when focused (<see cref="NotifyRow"/> with the design's `focus_solid`). Light mode: the sheet in the light
    /// page's grey (`top`) instead of the white `sheet`, so the white selection stands out on it as on the pages (Android
    /// 275136f: „Selektion bleibt hell“; on Android's white sheet the focused row vanished).
    /// </summary>
    sealed class FocusNotifyPanel : NotifyPanel
    {
        public FocusNotifyPanel(Theme th) : base(th) { }

        protected override float SheetTop => Th.Px(112f);
        protected override uint Veil => Th.Dim;
        protected override float SheetWidth => Th.Px(700f);
        protected override float SheetRadius => Th.Px(20f);
        protected override uint SheetFill => Th.Mode == Designs.Light ? Th.Top : Th.Sheet;
    }
}
