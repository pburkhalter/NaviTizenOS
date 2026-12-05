using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Settings;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Einstellungen in the design (Android's ui/pages/Settings.kt; Android's docs/design.md → Einstellungen; design 17
    /// areas, 31–35 a category, 49/50/190–194 choice pages): the <see cref="SettingsModel"/>, drawn as the
    /// design's split list. The first view lists the categories ("Bereiche") with the focused one explained in the panel on
    /// the left; a category is a list of its rows ("Bildmodus · Standard") under its section headings, the panel explaining
    /// the focused row and offering its action; a choice opens the choice page (selected ✓ vs. focus), the apps of a page a
    /// list to tick (<see cref="ChoicePage"/>). Toggles switch in place, volumes move with Left/Right on their row,
    /// removable entries take OK twice.
    ///
    /// Tizen: the model's host is <see cref="SettingsHost"/>; the control API's state is read off the UI thread when the
    /// page shows, and a category whose values changed outside its rows (that reading, „Dienste prüfen“) is built again.
    /// </summary>
    sealed class SettingsScreen : StackScreen
    {
        readonly SettingsHost settings;
        readonly IReadOnlyList<SettingsCategory> categories;
        readonly AreasPage first;

        // Back from a subpage (the wizard, the phone page, a plugin's setup) returns to the category it was opened from.
        public SettingsScreen(IPageHost host, Theme th) : base(host, th)
        {
            settings = new SettingsHost(host) { OnChanged = SettingsChanged };
            categories = SettingsModel.Categories(settings);
            first = new AreasPage(this, categories);
            Begin(first);
            Likely(() => new CategoryPage(this), near: true);
            Likely(() => new ChoicePage(this), near: false);
        }

        public override string Key => "settings";

        /// <summary>Allgemein → „Assistent starten“: the wizard is built ahead while Einstellungen shows.</summary>
        public override IReadOnlyList<string> Opens => WizardOpens;
        public static readonly IReadOnlyList<string> WizardOpens = new[] { Navi.Core.Navigation.Routes.Wizard };

        public override void OnShow()
        {
            settings.ReadApi();
            base.OnShow();
        }

        /// <summary>Opens the category [section] (a <see cref="SettingsCategory.Id"/>).</summary>
        public override void ShowSection(string section)
        {
            var c = categories.FirstOrDefault(x => x.Id == section);
            if (c == null) return;
            PopToFirst();
            first.Open(c);
        }

        /// <summary>Values the rows show changed outside them (Tizen: the API's reading, the services' check): the shown category follows.</summary>
        void SettingsChanged()
        {
            if (Stack.Views.Count > 0 && Top is CategoryPage p) p.Refresh();
        }
    }

    /// <summary>Geometry of the design's split list (render.py `split-list`), shared by the settings' views.</summary>
    abstract class SettingsSplitPage : StackPage
    {
        /// <summary>The list's top: the first heading's slot starts here (its baseline at 302, the first row at 332).</summary>
        public const float ListTop = 262f;
        /// <summary>Tizen: the panel's lower half follows the focus one tick later (S3: two label layouts in a key's frame).</summary>
        const uint PanelTickMs = 40;

        protected readonly BackButton BackItem;
        protected readonly (BaselineText title, BaselineText subtitle) Head;
        protected readonly BaselineText Hero, Meta;
        readonly BaselineText desc2, desc4, desc6;
        /// <summary>The panel's text runs to six lines and its action sits at the panel's foot (a7: the order page).</summary>
        protected bool LongText;
        protected readonly TextButton Action;
        protected readonly float ListX;
        protected readonly ScrollList List = new ScrollList();
        protected readonly ListSteps Steps;
        protected readonly int Pad;
        /// <summary>The row the panel explains (the focused one, or the last one before the focus went to the panel's action).</summary>
        protected FocusItem ShownRow;
        readonly float textX;
        float shift;
        Timer panelTimer;
        (string text, string actionLabel, System.Action onAction) pendingPanel = ("", "", null);

        protected SettingsSplitPage(IStackHost host) : base(host)
        {
            BackItem = this.Back();
            Head = Heading("", "");
            Put(new PanelSurface(Th.Panel, Th.PanelRadius), M, Px(278f), Px(570f), Px(540f));
            textX = M + Px(36f);
            Hero = Text(Th.DisplaySmall, Th.Ink, 700, textX, Px(350f), Px(498f), maxLines: 2);
            Meta = Text(Th.Body, Th.Muted, 400, textX, Px(398f), Px(498f));
            desc2 = Text(Th.Body, Th.Ink, 400, textX, Px(453f), Px(498f), maxLines: 2);
            desc4 = Text(Th.Body, Th.Ink, 400, textX, Px(453f), Px(498f), maxLines: 4);
            desc6 = Text(Th.Body, Th.Ink, 400, textX, Px(453f), Px(498f), maxLines: 6);
            Action = new TextButton(Th, "", primary: true);
            ListX = M + Px(646f);
            Pad = Basics.RimPad(Th);
            Item(Action, textX, Px(520f), Px(160f), Th.ButtonHeight);
            Action.Hide();
            Put(List, ListX - Pad, Px(ListTop) - Pad, Right - ListX + 2 * Pad, Px(Basics.ContentBottom - ListTop) + 2 * Pad);
            Steps = new ListSteps(List);
            // From the panel's action Right goes back to the row it explains (geometry would pick the nearest row); Up stays
            // (the geometry found a row of the list a few px higher and switched the explained row, V6).
            Action.Keys = k => k == "Up" ||
                k == "Right" && (ShownRow != null && ShownRow.HasBody() && ShownRow.IsShown ? RequestFocus(ShownRow) : RequestFocus(List.First()));
        }

        public override string Art => Th.Pages.TryGetValue("settings", out var a) ? a : null;

        /// <summary>
        /// The panel: [label] (hero), [value] (muted), [text] (up to two lines with an action, four without), the action.
        /// Tizen: the hero and the value now, the text and the action on the next tick (the latest call wins under the
        /// remote's auto-repeat).
        /// </summary>
        protected void Panel(string label, string value, string text, string actionLabel, System.Action onAction)
        {
            // A long name wraps to a second line in its size (render.py's word wrap; the type scale stays), and the panel's
            // lines and action below move down by one line.
            Hero.Set(label);
            float sh = label.IndexOf(' ') >= 0 && Basics.Measure(label, Th.DisplaySmall, 700) > Px(498f) ? Hero.LineHeight : 0f;
            if (sh != shift)
            {
                shift = sh;
                Meta.Place(textX, Px(398f) + sh, Px(498f));
                desc2.Place(textX, Px(453f) + sh, Px(498f));
                desc4.Place(textX, Px(453f) + sh, Px(498f));
                desc6.Place(textX, Px(453f) + sh, Px(498f));
            }
            Meta.Set(value);
            pendingPanel = (text ?? "", actionLabel ?? "", onAction);
            if (panelTimer == null)
            {
                panelTimer = new Timer(PanelTickMs);
                panelTimer.Tick += Ui.Tick("settings panel", () => { if (HasBody()) Lower(); return false; });
            }
            panelTimer.Stop();
            panelTimer.Start();
        }

        /// <summary>The panel's text and action (Android's second half of panel()).</summary>
        void Lower()
        {
            var (text, actionLabel, onAction) = pendingPanel;
            bool withAction = actionLabel.Length > 0 && onAction != null, long_ = LongText;
            desc2.Set(withAction && !long_ ? text : "");
            desc4.Set(withAction || long_ ? "" : text);
            desc6.Set(long_ ? text : "");
            if (!withAction)
            {
                // The focus on the action that goes: back to the row it explained.
                if (Action.Focused) RequestFocus(ShownRow ?? List.First());
                Action.Hide();
                return;
            }
            Action.Label = actionLabel;
            Action.Ok = onAction;
            Resize(Action, Action.WidthFor());
            Move(Action, textX, long_ ? Px(744f) : Px(520f) + shift);
            Action.Show();
        }

        /// <summary>The panel as it is now, without waiting for the tick (a view shown or bound anew).</summary>
        protected void PanelNow()
        {
            if (panelTimer == null || !panelTimer.IsRunning()) return;
            panelTimer.Stop();
            Lower();
        }

        /// <summary>A section heading in the list: [first] sits on the design's row title line (302), the others 32 px below a row.</summary>
        protected (View view, int slot) HeadingView(string text, bool first, SlotText reuse = null)
        {
            var v = reuse ?? new SlotText(Th.Section, Th.Ink, 700, 0f, Pad);
            v.Baseline = Px(first ? 40f : 50f) + Pad;
            v.Text = text;
            return (v, (int)Px(first ? 70f : 80f));
        }

        /// <summary>A list row of the split list: 82 px in a slot of 100.</summary>
        protected (View view, int slot) RowLayout(ListRow r)
        {
            r.SetSize((int)(Right - ListX) + 2 * r.Pad, (int)Px(82f) + 2 * r.Pad);
            return (r, (int)Px(100f));
        }

        /// <summary>One line about a category (the areas' panel and the category's subtitle).</summary>
        public static string CategoryText(string id)
        {
            switch (id)
            {
                // Tizen: no TV-box rows in Allgemein, no Android rows in System (their own wording).
                case "general": return T("settings.text.general_tv");
                case "look": return T("settings.text.look");
                case "sounds": return T("settings.text.sounds");
                case "watch": return T("settings.text.watch_tv"); // no player choice on the TV (Android's names it)
                case "music": return T("settings.text.music");
                case "apps": return T("settings.apps.page");
                case "sources": return T("settings.text.sources");
                case "home": return T("settings.text.home");
                case "services": return T("settings.text.services");
                default: return T("settings.text.system_tv");
            }
        }
    }

    /// <summary>The areas (17): the categories as rows, the focused one explained in the panel ("Anzeige öffnen").</summary>
    sealed class AreasPage : SettingsSplitPage
    {
        readonly List<ListRow> rows;
        /// <summary>The section headings per category ("Sprache · Bedienung · Einrichtung"), made when the page is shown.</summary>
        readonly Dictionary<string, string> sections = new Dictionary<string, string>();

        public AreasPage(IStackHost host, IReadOnlyList<SettingsCategory> categories) : base(host)
        {
            Head.title.Set(T("settings.title"));
            Head.subtitle.Set(T("settings.subtitle"));
            rows = categories.Select(c => new ListRow(Th) { Title = c.Label, Link = true, Payload = c }).ToList();
            var views = new List<(View, int)> { HeadingView(T("settings.areas"), true) };
            views.AddRange(rows.Select(RowLayout));
            List.Set(views);
            foreach (var r in rows)
            {
                var row = r;
                r.Ok = () => Open((SettingsCategory)row.Payload);
                r.FocusChanged += (v, has) => { if (has) Explain(row); };
            }
            // The first category's explanation (its headings from the settings model) in a step of its own when built ahead.
            Basics.Ahead(() =>
            {
                if (ShownRow == null) Explain(rows[0]);
                PanelNow();
            });
        }

        public override IFocusItem DefaultFocus() => rows.FirstOrDefault(r => r == ShownRow) ?? rows[0];

        public override void OnShown()
        {
            sections.Clear();
            if (ShownRow is ListRow r) Explain(r);
            PanelNow();
        }

        void Explain(ListRow r)
        {
            ShownRow = r;
            var c = (SettingsCategory)r.Payload;
            if (!sections.TryGetValue(c.Id, out var meta)) sections[c.Id] = meta = string.Join(" · ", c.Headings().Take(3));
            Panel(c.Label, meta, CategoryText(c.Id), T("settings.open_area", c.Label), () => Open(c));
        }

        /// <summary>Opens [c]'s rows; Back returns here with [c] explained.</summary>
        public void Open(SettingsCategory c)
        {
            var r = rows.FirstOrDefault(x => x.Payload == c);
            if (r != null)
            {
                Explain(r);
                if (IsShown) RequestFocus(r);
            }
            var page = Host.Page(() => new CategoryPage(Host));
            page.Bind(c);
            Host.Push(page);
        }
    }

    /// <summary>
    /// A category (31–35): its rows under its section headings ("Anzeigesprache · Deutsch ›"); the panel explains the focused
    /// row with its action (Ändern, Einschalten, Öffnen, Entfernen …). Rows are kept in a pool and rebound per category.
    /// Tizen: rows beyond the list's first screen are made and bound in steps (<see cref="ListSteps"/>); the model's notes
    /// come and go like its actions (<see cref="SettingItem.Note.Visible"/>: the restart note after a language change), and
    /// a section with notes but no rows lists them as rows that only read (the licences: Tizen always ships Roboto's).
    /// </summary>
    sealed class CategoryPage : SettingsSplitPage
    {
        SettingsCategory category;
        IReadOnlyList<SettingItem> items = new SettingItem[0];
        readonly List<ListRow> rowPool = new List<ListRow>();
        readonly List<SlotText> headPool = new List<SlotText>();

        /// <summary>Each row's item, its section's heading and note.</summary>
        sealed class Bound
        {
            public readonly SettingItem Item;
            public readonly string Section, Note;
            public Bound(SettingItem item, string section, string note) { Item = item; Section = section; Note = note; }
        }

        readonly Dictionary<ListRow, Bound> bound = new Dictionary<ListRow, Bound>();
        /// <summary>The actions and notes the list was built with (Tizen: rows made in steps are not all bound yet).</summary>
        readonly HashSet<SettingItem> planned = new HashSet<SettingItem>();
        ListRow armed;

        /// <summary>Rows and headings built ahead (Tizen): a category's first screen takes them from the pools.</summary>
        const int AheadRows = 8, AheadHeads = 3;

        public CategoryPage(IStackHost host) : base(host) { }

        public override bool GrowAhead()
        {
            if (rowPool.Count < AheadRows) { rowPool.Add(NewRow()); return true; }
            if (headPool.Count < AheadHeads) { HeadAt(headPool.Count); return true; }
            return false;
        }

        public override IFocusItem DefaultFocus() =>
            ShownRow != null && ShownRow.HasBody() && ShownRow.IsShown && ShownRow.CanFocus && List.Owns(ShownRow) ? ShownRow
                : (IFocusItem)List.First() ?? BackItem;

        public void Bind(SettingsCategory c)
        {
            if (category != c) ShownRow = null;
            category = c;
            Head.title.Set(c.Label);
            Head.subtitle.Set(CategoryText(c.Id));
            Rebuild();
            PanelNow();
        }

        /// <summary>Shown again (back from a choice): values and rows that come and go follow what changed.</summary>
        public override void OnShown()
        {
            if (category != null && bound.Count > 0) Rebuild(keep: true);
            PanelNow();
        }

        public override void OnHidden() => Disarm();

        /// <summary>Tizen: values shown changed outside the rows (the API's reading, the services' check); hidden, it follows when shown.</summary>
        public void Refresh()
        {
            if (category != null && IsShown) Rebuild(keep: true);
        }

        void Rebuild(bool keep = false)
        {
            var c = category;
            if (c == null) return;
            int focusAt = ShownRow is ListRow sr && bound.TryGetValue(sr, out var sb) ? IndexOf(items, sb.Item) : -1;
            items = c.Items();
            bound.Clear();
            planned.Clear();
            armed = null;
            var entries = new List<Func<(View view, int slot)>>();
            int rows = 0, heads = 0, atLeast = 0, sectionRows = 0;
            string section = "", note = "";
            var sectionNotes = new List<(SettingItem.Note note, int index)>();
            // The focused row's place, or (it went: a row shown only sometimes, „Standardbilder verwenden“) the row before it.
            ListRow target = null, before = null;
            int beforeAt = 0;
            void Row(SettingItem item, int i, Bound b)
            {
                int ri = rows++;
                sectionRows++;
                bool isTarget = i == focusAt, isBefore = i < focusAt;
                entries.Add(() =>
                {
                    var r = RowAt(ri);
                    bound[r] = b;
                    BindRow(r, b.Item);
                    if (isTarget) target = r;
                    else if (isBefore) before = r;
                    return RowLayout(r);
                });
                if (isTarget) atLeast = entries.Count;
                else if (isBefore) beforeAt = entries.Count;
            }
            // A section of notes alone (the licences under Open Source, „keine Quellen“) shows them as rows that only read,
            // so the focus reaches them and the panel shows them whole (Android's categoryEntries, d7f199f).
            void CloseSection()
            {
                if (sectionRows == 0) foreach (var (n, at) in sectionNotes) Row(n, at, new Bound(n, section, ""));
                sectionRows = 0;
                sectionNotes.Clear();
            }
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                switch (item)
                {
                    case SettingItem.Heading h:
                    {
                        CloseSection();
                        int hi = heads++;
                        bool firstHeading = entries.Count == 0;
                        section = h.Text;
                        note = "";
                        entries.Add(() => HeadingView(h.Text, firstHeading, HeadAt(hi)));
                        break;
                    }
                    case SettingItem.Note n:
                        if (!n.Visible()) break;
                        planned.Add(n);
                        sectionNotes.Add((n, i));
                        note = note.Length == 0 ? n.Text : note + " " + n.Text;
                        break;
                    default:
                        if (item is SettingItem.Action a && !a.Visible()) break;
                        if (item is SettingItem.Action) planned.Add(item);
                        Row(item, i, new Bound(item, section, note));
                        break;
                }
            }
            CloseSection();
            bool gone = keep && focusAt >= 0 && atLeast == 0;
            Steps.Set(entries, keepScroll: keep, atLeast: gone ? beforeAt : atLeast);
            if (gone) target = before ?? List.First() as ListRow;
            var firstRow = target ?? List.First() as ListRow;
            ShownRow = firstRow;
            if (firstRow != null) Explain(firstRow);
            else Panel(c.Label, "", CategoryText(c.Id), "", null);
            if (keep && target != null && IsShown) RequestFocus(target);
        }

        static int IndexOf(IReadOnlyList<SettingItem> list, SettingItem item)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == item) return i;
            return -1;
        }

        ListRow RowAt(int i)
        {
            while (rowPool.Count <= i) rowPool.Add(NewRow());
            return rowPool[i];
        }

        SlotText HeadAt(int i)
        {
            while (headPool.Count <= i) headPool.Add(new SlotText(Th.Section, Th.Ink, 700, 0f, Pad));
            return headPool[i];
        }

        ListRow NewRow()
        {
            var r = new ListRow(Th);
            r.Ok = () => Activate(r);
            r.FocusChanged += (v, has) =>
            {
                if (has) Explain(r);
                else if (armed == r) Disarm();
            };
            r.Keys = k => Slide(r, k);
            return r;
        }

        void BindRow(ListRow r, SettingItem item)
        {
            r.Faded = false;
            r.Level = -1;
            r.Checked = false;
            r.CanFocus = true;
            switch (item)
            {
                case SettingItem.Choice ch: r.Title = ch.Label; r.Value = ch.Current(); r.Link = true; break;
                case SettingItem.Toggle t: r.Title = t.Label; r.Value = OnOff(t.Get()); r.Link = false; break;
                case SettingItem.Slider s: r.Title = s.Label; r.Value = T("format.percent", s.Get()); r.Level = s.Get(); r.Link = false; break;
                case SettingItem.Action a: r.Title = a.Label; r.Value = a.Value; r.Link = a.Run != null && a.Chevron; break;
                case SettingItem.Removable rm: r.Title = rm.Label; r.Value = rm.Sub; r.Link = false; break;
                case SettingItem.Info i: r.Title = i.Label; r.Value = i.Value.Replace("​", ""); r.Link = false; r.CanFocus = i.Stacked; break;
                case SettingItem.Apps ap: r.Title = T("settings.apps_row"); r.Value = ""; r.Link = true; CountApps(r, ap); break;
                case SettingItem.Order o: r.Title = o.Label; r.Value = OrderValue(o); r.Link = true; break;
                case SettingItem.Note n: r.Title = n.Text; r.Value = ""; r.Link = false; break;
            }
        }

        void CountApps(ListRow r, SettingItem.Apps item) => Apps.ForChoice(item.Page, all =>
        {
            int n = all.Count(e => item.IsOn(e.id));
            if (bound.TryGetValue(r, out var b) && b.Item == item) r.Value = n == 1 ? T("settings.n_apps_one", n) : T("settings.n_apps", n);
        });

        static string OnOff(bool on) => on ? T("common.on") : T("common.off");

        /// <summary>„3 von 4 sichtbar“.</summary>
        static string OrderValue(SettingItem.Order o)
        {
            var l = o.Get();
            return T("settings.order.value", l.Count(x => x.Value), l.Count);
        }

        static string Or(string s, string fallback) => string.IsNullOrEmpty(s) ? fallback : s;

        /// <summary>The panel explains [r]: its label, its value, its second line or its section's note, and its action.</summary>
        void Explain(ListRow r)
        {
            ShownRow = r;
            if (!bound.TryGetValue(r, out var b)) return;
            var note = b.Note;
            switch (b.Item)
            {
                case SettingItem.Choice ch:
                    Panel(ch.Label, ch.Current(), Or(ch.Describe?.Invoke(ch.Get()), Or(note, T("settings.choice_text"))), T("settings.change"),
                        () => Activate(r));
                    break;
                case SettingItem.Toggle t:
                    Panel(t.Label, OnOff(t.Get()), Or(t.Subtitle(), note), t.Get() ? T("home.turn_off") : T("home.turn_on"), () => Activate(r));
                    break;
                case SettingItem.Slider s:
                    Panel(s.Label, T("format.percent", s.Get()), T("settings.slider_text"), "", null);
                    break;
                case SettingItem.Action a:
                    Panel(a.Label, a.Value, Or(a.Sub, note), a.Run != null ? T("settings.open") : "", a.Run != null ? () => Activate(r) : (System.Action)null);
                    break;
                case SettingItem.Removable rm:
                    Panel(rm.Label, rm.Sub, note, armed == r ? T("settings.remove_confirm") : r.Faded ? "" : T("settings.remove"), () => Activate(r));
                    break;
                case SettingItem.Info i:
                    Panel(i.Label, "", i.Value, "", null);
                    break;
                case SettingItem.Apps _:
                    Panel(T("settings.apps_row"), r.Value, note, T("settings.choose_apps"), () => Activate(r));
                    break;
                case SettingItem.Order o:
                    Panel(o.Label, OrderValue(o), o.Text, T("settings.open"), () => Activate(r));
                    break;
                case SettingItem.Note n:
                    Panel(b.Section, "", n.Text, "", null);
                    break;
            }
        }

        /// <summary>OK on a row (or the panel's action for it).</summary>
        void Activate(ListRow r)
        {
            if (!bound.TryGetValue(r, out var b)) return;
            // "Ansehen · Untertitel", or the category alone for rows without a heading (Fee; Android's pathOf).
            var label = category?.Label ?? "";
            var path = string.IsNullOrEmpty(b.Section) ? label : T("path", label, b.Section);
            switch (b.Item)
            {
                case SettingItem.Choice ch:
                {
                    var page = Host.Page(() => new ChoicePage(Host));
                    page.BindChoice(ch, path);
                    Host.Push(page);
                    break;
                }
                case SettingItem.Toggle t:
                    t.Set(!t.Get());
                    r.Value = OnOff(t.Get());
                    // Tizen: a rebuild explains the row it focuses itself.
                    if (!RefreshVisible()) Explain(r);
                    break;
                case SettingItem.Action a:
                    a.Run?.Invoke();
                    break;
                case SettingItem.Removable rm:
                    if (r.Faded) return;
                    if (armed != r)
                    {
                        Disarm();
                        armed = r;
                        r.Value = T("settings.remove_confirm");
                    }
                    else
                    {
                        rm.Remove();
                        armed = null;
                        r.Faded = true;
                        r.Value = T("common.removed");
                    }
                    Explain(r);
                    break;
                case SettingItem.Apps ap:
                {
                    var page = Host.Page(() => new ChoicePage(Host));
                    page.BindApps(ap, path);
                    Host.Push(page);
                    break;
                }
                case SettingItem.Order o:
                {
                    var page = Host.Page(() => new OrderPage(Host));
                    page.BindOrder(o, label, CategoryText(category?.Id ?? ""));
                    Host.Push(page);
                    break;
                }
            }
        }

        /// <summary>Leaving an armed entry cancels the removal.</summary>
        void Disarm()
        {
            var r = armed;
            if (r == null) return;
            armed = null;
            if (bound.TryGetValue(r, out var b) && b.Item is SettingItem.Removable rm && !r.Faded) r.Value = rm.Sub;
        }

        /// <summary>A toggle may show or hide a row or a note: rebuilt when that happens (true then).</summary>
        bool RefreshVisible()
        {
            foreach (var it in items)
            {
                bool shown;
                if (it is SettingItem.Action a) shown = a.Visible();
                else if (it is SettingItem.Note n) shown = n.Visible();
                else continue;
                if (shown != planned.Contains(it)) { Rebuild(keep: true); return true; }
            }
            return false;
        }

        /// <summary>Left/Right on a volume change it in its steps (the row stays focused at 0 and 100).</summary>
        bool Slide(ListRow r, string k)
        {
            if (!bound.TryGetValue(r, out var b) || !(b.Item is SettingItem.Slider s)) return false;
            int d = k == "Left" ? -s.Step : k == "Right" ? s.Step : 0;
            if (d == 0) return false;
            int v = Math.Max(0, Math.Min(100, s.Get() + d));
            if (v != s.Get()) s.Set(v);
            r.Level = s.Get();
            r.Value = T("format.percent", s.Get());
            Explain(r);
            return true;
        }
    }
}
