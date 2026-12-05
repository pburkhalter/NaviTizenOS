using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Settings;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Einstellungen in Fokus (Android's FocusSettings.kt / FocusSettingsPages.kt; docs/designs/fokus/einstellungen*.png):
    /// the <see cref="SettingsModel"/> as a split list the other way round — the rows at the left (the categories, then a
    /// category's rows under small headings), the focused one explained at the right in plain text (no panel, no action
    /// button: OK on the row does what Klar's panel action did). A choice opens <see cref="FocusChoicePage"/>, an order
    /// <see cref="FocusOrderPage"/>. Tizen: the model's host is <see cref="SettingsHost"/> like Klar's (the control API's
    /// state read off the UI thread when the page shows; a category whose values changed outside its rows is rebuilt).
    /// </summary>
    sealed class FocusSettingsScreen : StackScreen
    {
        readonly SettingsHost settings;
        readonly IReadOnlyList<SettingsCategory> categories;
        readonly FocusAreasPage first;

        public FocusSettingsScreen(IPageHost host, Theme th) : base(host, th)
        {
            settings = new SettingsHost(host) { OnChanged = SettingsChanged };
            categories = SettingsModel.Categories(settings);
            first = new FocusAreasPage(this, categories);
            Begin(first);
            Likely(() => new FocusCategoryPage(this), near: true);
            Likely(() => new FocusChoicePage(this), near: false);
            Likely(() => new FocusOrderPage(this), near: false);
        }

        public override string Key => "settings";

        /// <summary>Allgemein → „Assistent starten“: the wizard is built ahead while Einstellungen shows (as Klar's).</summary>
        public override IReadOnlyList<string> Opens => Navi.Pages.SettingsScreen.WizardOpens;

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

        void SettingsChanged()
        {
            if (Stack.Views.Count > 0 && Top is FocusCategoryPage p) p.Refresh();
        }

        /// <summary>One line about a category (Klar's wording: the TV's own texts for Allgemein, Ansehen and System).</summary>
        internal static string CategoryText(string id)
        {
            switch (id)
            {
                case "general": return T("settings.text.general_tv");
                case "look": return T("settings.text.look");
                case "sounds": return T("settings.text.sounds");
                case "watch": return T("settings.text.watch_tv");
                case "music": return T("settings.text.music");
                case "apps": return T("settings.apps.page");
                case "sources": return T("settings.text.sources");
                case "home": return T("settings.text.home");
                case "services": return T("settings.text.services");
                default: return T("settings.text.system_tv");
            }
        }
    }

    /// <summary>The categories: one row each, the focused one explained (its sections and one line about it).</summary>
    sealed class FocusAreasPage : FocusSplitPage
    {
        readonly List<FRow> rows;
        readonly Dictionary<string, string> sections = new Dictionary<string, string>();

        public FocusAreasPage(IStackHost host, IReadOnlyList<SettingsCategory> categories) : base(host)
        {
            rows = categories.Select(c => new FRow(Th) { Title = c.Label, Link = true, Payload = c }).ToList();
            List.Set(rows.Select(RowLayout).ToList());
            foreach (var r in rows)
            {
                var row = r;
                r.Ok = () => Open((SettingsCategory)row.Payload);
                r.FocusChanged += (v, has) => { if (has) Explain(row); };
            }
            // The first category's explanation (its headings from the settings model, the split page's right side) in a step
            // of its own when built ahead (Basics.Ahead).
            Basics.Ahead(() => { if (ShownRow == null) Explain(rows[0]); });
        }

        public override string Crumb => T("settings.title");

        public override IFocusItem DefaultFocus() => rows.FirstOrDefault(r => r == ShownRow) ?? rows[0];

        public override void OnShown()
        {
            sections.Clear();
            if (ShownRow is FRow r) Explain(r);
        }

        void Explain(FRow r)
        {
            ShownRow = r;
            var c = (SettingsCategory)r.Payload;
            if (!sections.TryGetValue(c.Id, out var meta)) sections[c.Id] = meta = string.Join(" · ", c.Headings().Take(4));
            ExplainText(c.Label, meta, FocusSettingsScreen.CategoryText(c.Id));
            ShowOptions(null, "");
        }

        /// <summary>Opens [c]'s rows; Back returns here with [c] focused.</summary>
        public void Open(SettingsCategory c)
        {
            var r = rows.FirstOrDefault(x => x.Payload == c);
            if (r != null)
            {
                Explain(r);
                if (IsShown) RequestFocus(r);
            }
            var page = Host.Page(() => new FocusCategoryPage(Host));
            page.Bind(c);
            Host.Push(page);
        }
    }

    /// <summary>
    /// A category: its rows under their headings; the focused row explained at the right (a choice with its values). The
    /// behaviour is Klar's category: toggles switch in place, volumes move with Left/Right, removable entries take OK
    /// twice, a choice, the apps of a page and an order open their own page. Tizen: rows beyond the first screen are made
    /// in steps (<see cref="ListSteps"/>), notes come and go like the model's actions, and a section of notes alone lists
    /// them as rows that only read (Klar's rule).
    /// </summary>
    sealed class FocusCategoryPage : FocusSplitPage
    {
        SettingsCategory category;
        IReadOnlyList<SettingItem> items = new SettingItem[0];
        readonly List<FRow> rowPool = new List<FRow>();
        readonly List<SlotText> headPool = new List<SlotText>();

        sealed class Bound
        {
            public readonly SettingItem Item;
            public readonly string Section, Note;
            public Bound(SettingItem item, string section, string note) { Item = item; Section = section; Note = note; }
        }

        readonly Dictionary<FRow, Bound> bound = new Dictionary<FRow, Bound>();
        readonly HashSet<SettingItem> planned = new HashSet<SettingItem>();
        FRow armed;

        /// <summary>Rows and headings built ahead: a category's first screen takes them from the pools.</summary>
        const int AheadRows = 14, AheadHeads = 8;

        public FocusCategoryPage(IStackHost host) : base(host) { }

        public override string Crumb => category?.Label;

        public override bool GrowAhead()
        {
            if (rowPool.Count < AheadRows) { rowPool.Add(NewRow()); return true; }
            if (headPool.Count < AheadHeads) { headPool.Add(NewHeading()); return true; }
            return false;
        }

        public override IFocusItem DefaultFocus() =>
            ShownRow != null && ShownRow.HasBody() && ShownRow.IsShown && ShownRow.CanFocus && List.Owns(ShownRow) ? ShownRow
                : (IFocusItem)List.First();

        public void Bind(SettingsCategory c)
        {
            if (category != c) ShownRow = null;
            category = c;
            Rebuild();
        }

        public override void OnShown()
        {
            if (category != null && bound.Count > 0) Rebuild(keep: true);
        }

        public override void OnHidden() => Disarm();

        /// <summary>Values shown changed outside the rows (the API's reading, the services' check).</summary>
        public void Refresh()
        {
            if (category != null && IsShown) Rebuild(keep: true);
        }

        void Rebuild(bool keep = false)
        {
            var c = category;
            if (c == null) return;
            int focusAt = ShownRow is FRow sr && bound.TryGetValue(sr, out var sb) ? IndexOf(items, sb.Item) : -1;
            items = c.Items();
            bound.Clear();
            planned.Clear();
            armed = null;
            var entries = new List<Func<(View view, int slot)>>();
            int rows = 0, heads = 0, atLeast = 0, sectionRows = 0, beforeAt = 0;
            string section = "", note = "";
            var sectionNotes = new List<(SettingItem.Note note, int index)>();
            FRow target = null, before = null;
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
            if (gone) target = before ?? List.First() as FRow;
            var firstRow = target ?? List.First() as FRow;
            ShownRow = firstRow;
            if (firstRow != null) Explain(firstRow);
            else { ExplainText(c.Label, "", FocusSettingsScreen.CategoryText(c.Id)); ShowOptions(null, ""); }
            if (keep && target != null && IsShown) RequestFocus(target);
        }

        static int IndexOf(IReadOnlyList<SettingItem> list, SettingItem item)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == item) return i;
            return -1;
        }

        FRow RowAt(int i)
        {
            while (rowPool.Count <= i) rowPool.Add(NewRow());
            return rowPool[i];
        }

        SlotText HeadAt(int i)
        {
            while (headPool.Count <= i) headPool.Add(NewHeading());
            return headPool[i];
        }

        FRow NewRow()
        {
            var r = new FRow(Th);
            r.Ok = () => Activate(r);
            r.FocusChanged += (v, has) =>
            {
                if (has) Explain(r);
                else if (armed == r) Disarm();
            };
            r.Keys = k => Slide(r, k);
            return r;
        }

        void BindRow(FRow r, SettingItem item)
        {
            r.Faded = false;
            r.Level = -1;
            r.Toggle = null;
            r.Checked = false;
            r.CanFocus = true;
            switch (item)
            {
                case SettingItem.Choice ch: r.Title = ch.Label; r.Value = ch.Current(); r.Link = false; break;
                case SettingItem.Toggle t: r.Title = t.Label; r.Value = ""; r.Toggle = t.Get(); r.Link = false; break;
                case SettingItem.Slider s: r.Title = s.Label; r.Value = T("format.percent", s.Get()); r.Level = s.Get(); r.Link = false; break;
                case SettingItem.Action a: r.Title = a.Label; r.Value = a.Value; r.Link = a.Run != null && a.Chevron; break;
                case SettingItem.Removable rm: r.Title = rm.Label; r.Value = rm.Sub; r.Link = false; break;
                case SettingItem.Info i: r.Title = i.Label; r.Value = i.Stacked ? "" : i.Value.Replace("​", ""); r.Link = i.Stacked; r.CanFocus = i.Stacked; break;
                case SettingItem.Apps ap: r.Title = T("settings.apps_row"); r.Value = ""; r.Link = true; CountApps(r, ap); break;
                case SettingItem.Order o: r.Title = o.Label; r.Value = OrderValue(o); r.Link = true; break;
                case SettingItem.Note n: r.Title = n.Text; r.Value = ""; r.Link = false; break;
            }
        }

        void CountApps(FRow r, SettingItem.Apps item) => Apps.ForChoice(item.Page, all =>
        {
            int n = all.Count(e => item.IsOn(e.id));
            if (r.HasBody() && bound.TryGetValue(r, out var b) && b.Item == item) r.Value = n == 1 ? T("settings.n_apps_one", n) : T("settings.n_apps", n);
        });

        static string OnOff(bool on) => on ? T("common.on") : T("common.off");

        static string OrderValue(SettingItem.Order o)
        {
            var l = o.Get();
            return T("settings.order.value", l.Count(x => x.Value), l.Count);
        }

        static string Or(string s, string fallback) => string.IsNullOrEmpty(s) ? fallback : s;

        /// <summary>The right side explains [r]: its label, its value, its second line or its section's note; a choice's values.</summary>
        void Explain(FRow r)
        {
            ShownRow = r;
            if (!bound.TryGetValue(r, out var b)) return;
            var note = b.Note;
            IReadOnlyList<(string, string, string)> options = null;
            string current = "";
            bool compact = false;
            switch (b.Item)
            {
                case SettingItem.Choice ch:
                {
                    compact = ch.Label == T("settings.start_style.label");
                    var description = ch.Describe?.Invoke(ch.Get());
                    ExplainText(ch.Label, compact ? "" : ch.Current(), Or(description, Or(note, T("settings.choice_text"))));
                    options = ch.Options.Select(o => (o.Value, o.Label, compact ? "" : ch.Describe?.Invoke(o.Value) ?? "")).ToList();
                    current = ch.Get();
                    break;
                }
                case SettingItem.Toggle t: ExplainText(t.Label, OnOff(t.Get()), Or(t.Subtitle(), note)); break;
                case SettingItem.Slider s: ExplainText(s.Label, T("format.percent", s.Get()), T("settings.slider_text")); break;
                case SettingItem.Action a: ExplainText(a.Label, a.Value, Or(a.Sub, note)); break;
                case SettingItem.Removable rm: ExplainText(rm.Label, armed == r ? T("settings.remove_confirm") : rm.Sub, note); break;
                case SettingItem.Info i: ExplainTechnical(i.Label, i.Value); break;
                case SettingItem.Apps _: ExplainText(T("settings.apps_row"), r.Value, note); break;
                case SettingItem.Order o: ExplainText(o.Label, OrderValue(o), o.Text); break;
                case SettingItem.Note n: ExplainText(Or(b.Section, category?.Label ?? ""), "", n.Text); break;
            }
            // A long list of values (languages, players) stays on its own page: only a few are listed here.
            ShowOptions(options != null && options.Count >= 2 && options.Count <= 6 ? options : null, current, compact);
        }

        /// <summary>OK on a row.</summary>
        void Activate(FRow r)
        {
            if (!bound.TryGetValue(r, out var b)) return;
            var label = category?.Label ?? "";
            var path = string.IsNullOrEmpty(b.Section) ? label : T("path", label, b.Section);
            switch (b.Item)
            {
                case SettingItem.Choice ch:
                {
                    var page = Host.Page(() => new FocusChoicePage(Host));
                    page.BindChoice(ch, path);
                    Host.Push(page);
                    break;
                }
                case SettingItem.Toggle t:
                    t.Set(!t.Get());
                    r.Toggle = t.Get();
                    if (!RefreshVisible()) Explain(r);
                    break;
                case SettingItem.Action a:
                    a.Run?.Invoke();
                    if (HasBody()) RefreshVisible();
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
                case SettingItem.Info i when i.Stacked:
                    break;
                case SettingItem.Apps ap:
                {
                    var page = Host.Page(() => new FocusChoicePage(Host));
                    page.BindApps(ap, path);
                    Host.Push(page);
                    break;
                }
                case SettingItem.Order o:
                {
                    var page = Host.Page(() => new FocusOrderPage(Host));
                    page.BindOrder(o);
                    Host.Push(page);
                    break;
                }
            }
        }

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

        /// <summary>Left/Right on a volume change it in its steps.</summary>
        bool Slide(FRow r, string k)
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

    /// <summary>
    /// A choice in Fokus (Klar's ChoicePage, in rows): the values at the left, the chosen one with ✓; at the right the
    /// setting and what the chosen value means. OK chooses and stays (Back returns). The apps of a page the same way, a ✓
    /// per app that is on the page (OK adds or removes it). Tizen: the rows come in steps (a TV has many apps).
    /// </summary>
    sealed class FocusChoicePage : FocusSplitPage
    {
        const int AheadRows = 6;
        readonly List<FRow> pool = new List<FRow>();
        SettingItem.Choice choice;
        SettingItem.Apps apps;
        string label = "";

        public FocusChoicePage(IStackHost host) : base(host) { }

        public override string Crumb => label;

        public override bool GrowAhead()
        {
            if (pool.Count >= AheadRows) return false;
            Row(pool.Count);
            return true;
        }

        public override IFocusItem DefaultFocus() =>
            (IFocusItem)Rows().FirstOrDefault(r => r.Checked && choice != null) ?? Rows().FirstOrDefault();

        IEnumerable<FRow> Rows() => List.Items.OfType<FRow>();

        FRow Row(int i)
        {
            while (pool.Count <= i)
            {
                var r = new FRow(Th);
                r.Ok = () => Picked(r);
                pool.Add(r);
            }
            return pool[i];
        }

        (View view, int slot) Bind(int i, string title, object payload, bool on)
        {
            var r = Row(i);
            r.Title = title;
            r.Payload = payload;
            r.Value = "";
            r.Link = false;
            r.Level = -1;
            r.Toggle = null;
            r.Faded = false;
            r.Checked = on;
            return RowLayout(r);
        }

        public void BindChoice(SettingItem.Choice c, string path)
        {
            choice = c;
            apps = null;
            label = c.Label;
            Describe(path);
            ShowOptions(null, "");
            var now = c.Get();
            int chosen = 0;
            var entries = new List<Func<(View view, int slot)>>();
            for (int i = 0; i < c.Options.Count; i++)
            {
                int at = i;
                var (value, l) = c.Options[i];
                if (value == now) chosen = i;
                entries.Add(() => Bind(at, l, value, value == c.Get()));
            }
            Steps.Set(entries, atLeast: chosen + 1);
        }

        public void BindApps(SettingItem.Apps a, string path)
        {
            choice = null;
            apps = a;
            label = SettingsModel.AppsTitle(a.Page);
            ExplainText(T("settings.choose_apps"), path, SettingsModel.AppsHint(a.Page));
            ShowOptions(null, "");
            Steps.Set(null);
            Apps.ForChoice(a.Page, all =>
            {
                if (apps != a || !HasBody()) return;
                Steps.Set(all.Select((e, i) => (Func<(View view, int slot)>)(() => Bind(i, e.label, e.id, a.IsOn(e.id)))).ToList());
                if (IsShown && Unchosen()) RequestFocus(List.First());
            });
        }

        void Describe(string path = "")
        {
            var c = choice;
            if (c == null) return;
            ExplainText(T("settings.choose", c.Label), string.IsNullOrEmpty(path) ? c.Current() : path,
                c.Describe?.Invoke(c.Get()) is string d && d.Length > 0 ? d : T("settings.choice_text"));
        }

        void Picked(FRow r)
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
            if (apps == null || !(r.Payload is string id)) return;
            r.Checked = apps.Toggle(id);
        }
    }

    /// <summary>
    /// A list to switch on and off and put in order (Klar's OrderPage, in Fokus's rows): „1   Weiterschauen · An“ with its
    /// grip ⇅. OK on a row switches it; Right reaches its grip, OK there lifts the row (white), Up/Down move it, OK puts it
    /// down, Back puts it back where it was. At the right what it is, how many show and how to move one; „Standard
    /// wiederherstellen“ as a button under it. Every change is kept at once.
    /// </summary>
    sealed class FocusOrderPage : FocusSplitPage
    {
        SettingItem.Order item;
        List<KeyValuePair<string, bool>> rows = new List<KeyValuePair<string, bool>>();
        readonly List<FRow> views = new List<FRow>();
        int lifted = -1;
        List<KeyValuePair<string, bool>> before = new List<KeyValuePair<string, bool>>();
        readonly FButton reset;

        public FocusOrderPage(IStackHost host) : base(host)
        {
            reset = Item(new FButton(Th, T("settings.order.reset")), M + Px(864f), Px(560f), Px(380f), Px(56f));
            reset.Ok = () =>
            {
                var o = item;
                if (o == null) return;
                o.Set(null);
                rows = o.Get();
                lifted = -1;
                Show();
            };
        }

        public override string Crumb => item?.Label;

        /// <summary>The rows a list to order usually has (Für dich's five), made ahead.</summary>
        public override bool GrowAhead()
        {
            if (views.Count >= 6) return false;
            NewRow();
            return true;
        }

        public override IFocusItem DefaultFocus() => views.Take(rows.Count).FirstOrDefault();

        FRow NewRow()
        {
            var r = new FRow(Th) { Grip = true };
            r.Ok = () => Clicked(r);
            r.Keys = k => Key(r, k);
            views.Add(r);
            return r;
        }

        public void BindOrder(SettingItem.Order o)
        {
            item = o;
            lifted = -1;
            rows = o.Get();
            while (views.Count < rows.Count) NewRow();
            Steps.Set(views.Take(rows.Count).Select(v => (Func<(View view, int slot)>)(() => RowLayout(v))).ToList(), atLeast: rows.Count);
            Show();
        }

        void Show()
        {
            var o = item;
            if (o == null) return;
            for (int i = 0; i < rows.Count; i++)
            {
                var (name, hint) = o.Names(rows[i].Key);
                var v = views[i];
                v.Title = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "   " + (string.IsNullOrEmpty(hint) ? name : name + " · " + hint);
                v.Value = rows[i].Value ? T("common.on") : T("common.off");
                v.Faded = !rows[i].Value;
                v.Lifted = lifted == i;
            }
            ExplainText(o.Title, T("settings.for_you.meta", rows.Count, rows.Count(x => x.Value), o.What), o.Text);
            ShowOptions(null, "");
        }

        void Clicked(FRow r)
        {
            var o = item;
            if (o == null) return;
            int i = views.IndexOf(r);
            if (i < 0 || i >= rows.Count) return;
            if (lifted == i) { lifted = -1; r.GripFocus = false; o.Set(rows); }
            else if (r.GripFocus) { lifted = i; before = rows.ToList(); }
            else { rows[i] = new KeyValuePair<string, bool>(rows[i].Key, !rows[i].Value); o.Set(rows); }
            Show();
        }

        bool Key(FRow r, string k)
        {
            int i = views.IndexOf(r);
            if (lifted == i)
            {
                int to = k == "Up" ? i - 1 : k == "Down" ? i + 1 : int.MinValue;
                if (to == int.MinValue) return k == "Left" || k == "Right";
                if (to < 0 || to >= rows.Count) return true;
                var x = rows[i]; rows[i] = rows[to]; rows[to] = x;
                lifted = to;
                r.GripFocus = false;
                Show();
                views[to].GripFocus = true;
                RequestFocus(views[to]);
                return true;
            }
            if (k == "Right" && !r.GripFocus) { r.GripFocus = true; return true; }
            if (k == "Left" && r.GripFocus) { r.GripFocus = false; return true; }
            return false;
        }

        /// <summary>Back while a row is lifted: the order before it, the row where it was.</summary>
        public override bool Dismiss()
        {
            if (lifted < 0) return false;
            var id = rows[lifted].Key;
            int at = before.FindIndex(x => x.Key == id);
            rows = before;
            lifted = -1;
            foreach (var v in views) v.GripFocus = false;
            Show();
            if (at >= 0 && at < views.Count) RequestFocus(views[at]);
            return true;
        }
    }
}
