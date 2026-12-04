using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Settings;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// A choice (Android's ChoicePage of ui/pages/Settings.kt; design 49/50, 190–194; render.py `choice`): "‹ Zurück",
    /// the setting's name and its path, "&lt;Einstellung&gt; wählen", what the value means, one row per value — the chosen
    /// one with ✓, the focus its own rim. OK chooses and stays (Back returns). The apps of a page use the same view with a ✓
    /// per app that is on the page (OK adds or removes it). The music player shows its Audioausgabe here too.
    /// Tizen: its own file (Einstellungen and Musik use it); the rows come in steps (<see cref="ListSteps"/>: a TV has many
    /// apps).
    /// </summary>
    sealed class ChoicePage : StackPage
    {
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText hero, description;
        readonly ScrollList list = new ScrollList();
        readonly ListSteps steps;
        readonly int pad;
        readonly List<ListRow> pool = new List<ListRow>();
        SettingItem.Choice choice;
        SettingItem.Apps apps;

        public ChoicePage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", "");
            hero = Text(Th.DisplaySmall, Th.Ink, 700, M, Px(332f), Px(1400f));
            description = Text(Th.Body, Th.Muted, 400, M, Px(382f), Px(1400f));
            pad = Basics.RimPad(Th);
            Put(list, M - pad, Px(435f) - pad, Px(1000f) + 2 * pad, Px(Basics.ContentBottom - 435f) + 2 * pad);
            steps = new ListSteps(list);
        }

        public override string Art => Th.Pages.TryGetValue("settings", out var a) ? a : null;

        /// <summary>Rows built ahead (Tizen): a choice's options (two to five) take them from the pool.</summary>
        const int AheadRows = 6;

        public override bool GrowAhead()
        {
            if (pool.Count >= AheadRows) return false;
            Row(pool.Count);
            return true;
        }

        public override IFocusItem DefaultFocus() =>
            (IFocusItem)Rows().FirstOrDefault(r => r.Checked && choice != null) ?? (IFocusItem)Rows().FirstOrDefault() ?? backItem;

        IEnumerable<ListRow> Rows() => list.Items.OfType<ListRow>();

        ListRow Row(int i)
        {
            while (pool.Count <= i)
            {
                var r = new ListRow(Th, Th.Calm);
                r.SetSize((int)Px(1000f) + 2 * pad, (int)Px(80f) + 2 * pad);
                r.Ok = () => Picked(r);
                pool.Add(r);
            }
            return pool[i];
        }

        public void BindChoice(SettingItem.Choice c, string path)
        {
            choice = c;
            apps = null;
            head.title.Set(c.Label);
            head.subtitle.Set(path);
            hero.Set(T("settings.choose", c.Label));
            Describe();
            var now = c.Get();
            int chosen = 0;
            var entries = new List<Func<(View view, int slot)>>();
            for (int i = 0; i < c.Options.Count; i++)
            {
                int at = i;
                var (value, label) = c.Options[i];
                if (value == now) chosen = i;
                entries.Add(() =>
                {
                    var r = Row(at);
                    r.Title = label;
                    r.Payload = value;
                    r.Value = "";
                    r.Link = false;
                    r.Level = -1;
                    r.Faded = false;
                    r.Checked = value == c.Get();
                    return (r, (int)Px(100f));
                });
            }
            // The chosen row exists at once: it takes the focus.
            steps.Set(entries, atLeast: chosen + 1);
        }

        public void BindApps(SettingItem.Apps a, string path)
        {
            choice = null;
            apps = a;
            head.title.Set(a.Page == "watch" ? T("settings.apps.watch") : T("settings.apps.music"));
            head.subtitle.Set(path);
            hero.Set(T("settings.choose_apps"));
            description.Set(T("settings.apps.hint"));
            steps.Set(null);
            Apps.All(all =>
            {
                if (apps != a || !HasBody()) return;
                steps.Set(all.Select((e, i) => (Func<(View view, int slot)>)(() =>
                {
                    var r = Row(i);
                    r.Title = e.Label;
                    r.Payload = e;
                    r.Value = "";
                    r.Link = false;
                    r.Level = -1;
                    r.Faded = false;
                    r.Checked = a.IsOn(e.Id);
                    return (r, (int)Px(100f));
                })).ToList());
                if (IsShown && Unchosen()) RequestFocus(list.First());
            });
        }

        void Describe()
        {
            var c = choice;
            if (c == null) return;
            var d = c.Describe?.Invoke(c.Get());
            description.Set(string.IsNullOrEmpty(d) ? T("settings.choice_text") : d);
        }

        void Picked(ListRow r)
        {
            var c = choice;
            if (c != null)
            {
                if (!(r.Payload is string v)) return;
                if (v != c.Get()) c.Set(v);
                var now = c.Get();
                foreach (var x in Rows()) x.Checked = x.Payload as string == now;
                Describe();
                return;
            }
            if (apps == null || !(r.Payload is AppEntry e)) return;
            r.Checked = apps.Toggle(e.Id);
        }
    }
}
