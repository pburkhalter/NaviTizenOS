using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// „Wer sieht gerade fern?“ in Fokus (Android's FocusProfile.kt; owner 2026-12-01: „minimal, ganz ohne Konten unten,
    /// Profile stehen im Mittelpunkt“; docs/designs/fokus/profil.png, profil_pin.png): Klar's picker without its accounts
    /// row, under Fokus's header with the path „Home · Profil“ (Klar shows it full screen). The choice, the PIN panel and
    /// the switch of the library's account are Klar's (the picker's view, handed the design's tokens); „Profil hinzufügen“
    /// opens its sheet in Fokus's type and pills (<see cref="AddLook"/>, Android 46dd7b4).
    /// </summary>
    sealed class FocusProfilesScreen : StackScreen
    {
        readonly Navi.Pages.ProfilePickerPage picker;

        public FocusProfilesScreen(IPageHost host, Theme th) : base(host, th)
        {
            picker = new Navi.Pages.ProfilePickerPage(this, accountsRow: false, addLook: () => AddLook(th));
            Begin(picker);
        }

        public override string Key => "profile";

        public override IReadOnlyList<Crumb> Crumbs() => new[] { new Crumb(T("profile"), () => { }) };

        /// <summary>The remote's digits type the PIN while it is asked.</summary>
        public override bool OnKey(string key) => picker.PinKey(key);

        /// <summary>Fokus's „Profil hinzufügen“ (Android's focusProfileAdd): the guests sheet's sizes, its centred pills (<see cref="FButton"/>).</summary>
        static ProfileAddSheet.Look AddLook(Theme th)
        {
            float h = th.Px(52f);
            return new ProfileAddSheet.Look
            {
                Title = th.Px(38f), Head = th.Px(26f), Body = th.Px(22f), Caption = th.Px(20f), Code = th.Px(80f), TitleY = 70f, ButtonH = h,
                Button = (label, primary) =>
                {
                    var b = new FButton(th, label, centred: true);
                    return (b, b.WantedWidth(h));
                },
            };
        }
    }
}
