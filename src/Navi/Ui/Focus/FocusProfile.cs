using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// „Wer sieht gerade fern?“ in Fokus (Android's FocusProfile.kt; owner 2026-12-01: „minimal, ganz ohne Konten unten,
    /// Profile stehen im Mittelpunkt“; docs/designs/fokus/profil.png, profil_pin.png): Klar's picker without its accounts
    /// row, under Fokus's header with the path „Home · Profil“ (Klar shows it full screen). The choice, the PIN panel and
    /// the switch of the library's account are Klar's (the picker's view, handed the design's tokens).
    /// </summary>
    sealed class FocusProfilesScreen : StackScreen
    {
        readonly Navi.Pages.ProfilePickerPage picker;

        public FocusProfilesScreen(IPageHost host, Theme th) : base(host, th)
        {
            picker = new Navi.Pages.ProfilePickerPage(this, accountsRow: false);
            Begin(picker);
        }

        public override string Key => "profile";

        public override IReadOnlyList<Crumb> Crumbs() => new[] { new Crumb(T("profile"), () => { }) };

        /// <summary>The remote's digits type the PIN while it is asked.</summary>
        public override bool OnKey(string key) => picker.PinKey(key);
    }
}
