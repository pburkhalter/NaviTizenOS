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
    /// A list to switch on and off and put in order (owner 2026-11-29, draft a7: Für dich's rows; Android's OrderPage of
    /// ui/pages/Settings.kt): the panel says what it is, how many show, how to move one and offers „Standard
    /// wiederherstellen“; each row is its number, its name (a muted hint after it), „An“ / „Aus“ and the ⇅ handle. OK on a
    /// row switches it; Right reaches its handle, OK there lifts the row, Up/Down move it, OK puts it down, Back puts it
    /// back where it was. Every change is kept at once.
    /// </summary>
    sealed class OrderPage : SettingsSplitPage
    {
        SettingItem.Order item;
        List<KeyValuePair<string, bool>> rows = new List<KeyValuePair<string, bool>>();
        readonly List<OrderRow> views = new List<OrderRow>();
        readonly SlotText title;
        /// <summary>The row being moved (its index now) and the order before it was lifted.</summary>
        int lifted = -1;
        List<KeyValuePair<string, bool>> before = new List<KeyValuePair<string, bool>>();

        public OrderPage(IStackHost host) : base(host)
        {
            LongText = true;
            title = new SlotText(Th.Section, Th.Ink, 700, 0f, Pad);
        }

        public override IFocusItem DefaultFocus() => (IFocusItem)views.Take(rows.Count).FirstOrDefault() ?? BackItem;

        public void BindOrder(SettingItem.Order o, string category, string text)
        {
            item = o;
            Head.title.Set(category);
            Head.subtitle.Set(text);
            lifted = -1;
            rows = o.Get();
            while (views.Count < rows.Count)
            {
                var r = new OrderRow(Th);
                r.Ok = () => Clicked(r);
                r.Keys = k => Key(r, k);
                r.SetSize((int)(Right - ListX) + 2 * r.Pad, (int)Px(82f) + 2 * r.Pad);
                views.Add(r);
            }
            var entries = new List<Func<(View view, int slot)>> { () => HeadingView(o.Label, true, title) };
            foreach (var r in views.Take(rows.Count)) entries.Add(() => (r, (int)Px(100f)));
            Steps.Set(entries, atLeast: entries.Count);
            ShowRows();
            PanelNow();
        }

        /// <summary>Rows and panel for [rows].</summary>
        void ShowRows()
        {
            var o = item;
            if (o == null) return;
            for (int i = 0; i < rows.Count; i++)
            {
                var (name, hint) = o.Names(rows[i].Key);
                views[i].Bind(i + 1, name, hint, rows[i].Value, lifted == i);
            }
            Panel(o.Title, o.Meta?.Invoke(rows.Count, rows.Count(x => x.Value)) ?? T("settings.for_you.meta", rows.Count, rows.Count(x => x.Value), o.What), o.Text, T("settings.order.reset"), () =>
            {
                o.Set(null);
                rows = o.Get();
                lifted = -1;
                ShowRows();
            });
        }

        void Clicked(OrderRow r)
        {
            var o = item;
            int i = views.IndexOf(r);
            if (o == null || i < 0 || i >= rows.Count) return;
            if (lifted == i) { lifted = -1; o.Set(rows); }
            else if (r.OnHandle) { lifted = i; before = rows.ToList(); }
            else
            {
                rows = rows.ToList();
                rows[i] = new KeyValuePair<string, bool>(rows[i].Key, !rows[i].Value);
                o.Set(rows);
            }
            ShowRows();
        }

        /// <summary>Right/Left between the row and its handle; Up/Down move a lifted row.</summary>
        bool Key(OrderRow r, string k)
        {
            int i = views.IndexOf(r);
            if (lifted == i)
            {
                int to = k == "Up" ? i - 1 : k == "Down" ? i + 1 : -2;
                if (to == -2) return k == "Left" || k == "Right";
                if (to < 0 || to >= rows.Count) return true;
                rows = rows.ToList();
                var x = rows[i];
                rows[i] = rows[to];
                rows[to] = x;
                lifted = to;
                ShowRows();
                views[to].OnHandle = true;
                RequestFocus(views[to]);
                return true;
            }
            if (k == "Right") { r.OnHandle = true; return true; }
            if (k == "Left" && r.OnHandle) { r.OnHandle = false; return true; }
            return false;
        }

        /// <summary>Back while a row is lifted puts it back where it was.</summary>
        public override bool Dismiss()
        {
            if (lifted < 0) return false;
            var id = rows[lifted].Key;
            int at = before.FindIndex(x => x.Key == id);
            rows = before;
            lifted = -1;
            ShowRows();
            if (at >= 0) RequestFocus(views[at]);
            return true;
        }
    }

    /// <summary>
    /// One row of an <see cref="OrderPage"/> (a7; Android's OrderRow): the number on an ink disc (faint when off), the name
    /// (and a hint), „An“/„Aus“ and the ⇅ handle; focused it is the rows' light fill with the rim, or, on its handle
    /// (<see cref="OnHandle"/>), the handle has the rim; lifted it is the primary fill with the rim and a soft shadow.
    /// </summary>
    sealed class OrderRow : FocusItem
    {
        readonly ImageView shadow, fill, disc, handleRimDark, handle, icon, handleRimLight;
        readonly BaselineText num, label, hint, state;
        string name = "", hintS = "";
        int n;
        bool on = true, lifted, onHandle;

        public OrderRow(Theme th) : base(th)
        {
            Radius = th.RowRadius;
            FairyX = 0.97f; FairyY = 0.06f; FairyScale = 0.4f;
            shadow = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(shadow, Colors.Alpha(th.Ink, 0x1F));
            shadow.Hide();
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            disc = AddOver(Basics.NinePatch(Basics.Fill(th.Px(17f))));
            Basics.Tint(disc, th.Ink);
            num = AddOver(new BaselineText(th.Caption, th.Light, 700, HorizontalAlignment.Center));
            label = AddOver(new BaselineText(th.BodyLarge, th.Ink, 600));
            hint = AddOver(new BaselineText(th.Px(21f), th.Muted, 400));
            state = AddOver(new BaselineText(th.Px(22f), th.Ink, 600, HorizontalAlignment.End));
            handleRimDark = AddOver(Basics.NinePatch(Basics.RimDark(th.Px(26f)), borderOnly: true));
            handle = AddOver(Basics.NinePatch(Basics.Fill(th.Px(26f))));
            icon = AddOver(LineIcons.Picture("updown", LineIcons.Sheet, th.Ink));
            handleRimLight = AddOver(Basics.NinePatch(Basics.RimLight(th.Px(26f)), borderOnly: true));
            handleRimDark.Hide();
            handleRimLight.Hide();
            Apply();
        }

        /// <summary>The focus is on the row's ⇅ handle (Right from the row), not the row itself.</summary>
        public bool OnHandle
        {
            get => onHandle;
            set { if (value == onHandle) return; onHandle = value; Apply(); }
        }

        public void Bind(int n, string name, string hint, bool on, bool lifted)
        {
            this.n = n; this.name = name ?? ""; hintS = hint ?? ""; this.on = on; this.lifted = lifted;
            Name = this.name;
            if (!lifted && !Focused) onHandle = false;
            num.Set(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
            state.Set(on ? T("common.on") : T("common.off"));
            Apply();
            Arrange();
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Basics.Frame(shadow, BoxX + Th.Px(6f), BoxY + Th.Px(10f), BoxW, BoxH);
            float cy = BoxY + BoxH / 2, dr = Th.Px(17f), hx = BoxX + BoxW - Th.Px(60f), hr = Th.Px(26f);
            Basics.Frame(disc, BoxX + Th.Px(40f) - dr, cy - dr, 2 * dr, 2 * dr);
            Basics.Frame(handle, hx - hr, cy - hr, 2 * hr, 2 * hr);
            int room = Basics.RimRoom;
            foreach (var v in new[] { handleRimDark, handleRimLight }) Basics.Frame(v, hx - hr - room, cy - hr - room, 2 * hr + 2 * room, 2 * hr + 2 * room);
            LineIcons.Centre(icon, LineIcons.Sheet, hx, cy);
            Arrange();
        }

        /// <summary>The texts' places (a name's width moves its hint).</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, base_ = cy + Th.BodyLarge * 0.36f;
            num.Place(BoxX + Th.Px(40f), cy + Th.Caption * 0.36f, Th.Px(34f));
            float x = BoxX + Th.Px(76f), stateRight = BoxX + BoxW - Th.Px(120f);
            float nameW = Basics.Measure(name, Th.BodyLarge, on ? 600 : 400);
            label.Place(x, base_, Math.Min(nameW + Th.Px(4f), stateRight - Th.Px(110f) - x));
            label.Set(name);
            float hx = x + nameW + Th.Px(16f);
            hint.Place(hx, base_, Math.Max(0f, stateRight - Th.Px(110f) - hx));
            hint.Set(hintS);
            state.Place(stateRight, base_, Th.Px(100f));
        }

        protected override void OnFocus(bool focused)
        {
            if (!focused && !lifted) onHandle = false;
            Apply();
        }

        /// <summary>Fills, colours and the rim for the row's state (on, focused, on its handle, lifted).</summary>
        void Apply()
        {
            bool atHandle = Focused && onHandle && !lifted;
            Basics.Tint(fill, lifted ? Th.Primary : Focused ? Th.FocusFill : on ? Th.RowFill : Th.Veil);
            if (lifted) shadow.Show(); else shadow.Hide();
            disc.Opacity = (on ? 0xE6 : 0x40) / 255f;
            num.Color = on ? Th.Light : Th.Ink;
            label.Color = on ? Th.Ink : Th.Muted;
            label.Weight = on ? 600 : 400;
            state.Color = on ? Th.Ink : Th.Muted;
            state.Weight = on ? 600 : 400;
            Basics.Tint(handle, lifted || atHandle ? Th.Light : Colors.Alpha(Th.Light, 0x80));
            if (atHandle) { handleRimDark.Show(); handleRimLight.Show(); } else { handleRimDark.Hide(); handleRimLight.Hide(); }
            ShowRim(!atHandle);
        }
    }
}
