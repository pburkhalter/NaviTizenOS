using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Navigation;
using Navi.Core.Settings;
using Navi.Core.Theming;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// Profil in the design (Android's ui/pages/Profile.kt; design 51, render.py `choice`; the header's profile
    /// tool opens it): Navi has no viewer profiles, so the page lists its accounts (<see cref="SettingsModel.Accounts"/>, the
    /// same as Dienste &amp; Zugänge) with their state in a few words; a ready one carries the ✓ (and when its login runs
    /// out). OK sets one up by the same rule as Einstellungen (its guided setup, else the phone page at its section). The
    /// last row opens the phone page for all of them. Tizen: this TV's plugins.
    /// </summary>
    sealed class ProfileScreen : StackScreen
    {
        public ProfileScreen(IPageHost host, Theme th) : base(host, th) { Begin(new ProfilePage(this)); }

        public override string Key => "profile";
    }

    sealed class ProfilePage : StackPage
    {
        readonly BackButton backItem;
        readonly ScrollList list = new ScrollList();
        readonly ListSteps steps;
        readonly int pad;
        readonly List<ListRow> rows = new List<ListRow>();
        readonly ListRow phone;

        public ProfilePage(IStackHost host) : base(host)
        {
            backItem = Back();
            Heading(T("profile"), T("profile.subtitle"));
            Text(Th.DisplaySmall, Th.Ink, 700, M, Px(332f), Px(1400f), text: T("profile.hero"));
            Text(Th.Body, Th.Muted, 400, M, Px(382f), Px(1400f), text: T("profile.text"));
            pad = Basics.RimPad(Th);
            Put(list, M - pad, Px(435f) - pad, Px(1000f) + 2 * pad, Px(Basics.ContentBottom - 435f) + 2 * pad);
            steps = new ListSteps(list);
            phone = Row();
            phone.Title = T("phone.title");
            phone.Link = true;
            phone.Ok = () => Act.Open(Routes.Phone);
        }

        public override string Art => Th.Pages.TryGetValue("profile", out var a) || Th.Pages.TryGetValue("settings", out a) ? a : null;

        public override IFocusItem DefaultFocus() => (IFocusItem)list.First() ?? backItem;

        /// <summary>Built ahead (Tizen): a row per service, so the first showing only binds them.</summary>
        public override bool GrowAhead()
        {
            if (rows.Count >= PluginRegistry.All.Count) return false;
            rows.Add(Row());
            return true;
        }

        /// <summary>The statuses are read each time the page shows (a setup may just have finished).</summary>
        public override void OnShown()
        {
            var accounts = SettingsModel.Accounts();
            var entries = accounts.Select((a, i) => (Func<(View view, int slot)>)(() =>
            {
                while (rows.Count <= i) rows.Add(Row());
                Bind(rows[i], a);
                return (rows[i], (int)Px(100f));
            })).ToList();
            entries.Add(() => (phone, (int)Px(100f)));
            steps.Set(entries, keepScroll: true);
        }

        ListRow Row()
        {
            var r = new ListRow(Th, Th.Calm);
            r.SetSize((int)Px(1000f) + 2 * pad, (int)Px(80f) + 2 * pad);
            return r;
        }

        /// <summary>
        /// render.py `choice`: the chosen entry's ✓ — here: the account is set up; the value is its state in a few words
        /// (when its login runs out, „Nicht eingerichtet“ …; the whole text is in Einstellungen → Dienste &amp; Zugänge). OK
        /// only where there is something to set up (the rule of Dienste &amp; Zugänge).
        /// </summary>
        void Bind(ListRow r, SettingsModel.Account a)
        {
            r.Payload = a.Id;
            r.Title = a.Name;
            r.Checked = a.Ready;
            r.Value = a.Short;
            r.Link = !a.Ready && a.Route != null;
            var route = a.Route;
            r.Ok = route != null ? () => Act.Open(route) : (Action)null;
        }
    }
}
