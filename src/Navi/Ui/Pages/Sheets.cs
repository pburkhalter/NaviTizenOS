using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Pages
{
    /// <summary>
    /// A row of a sheet (d1; Android's SheetRow): 600 × 64, the line icon's centre 46 px in, the label (body, semibold) at
    /// 84, a muted hint (21 px) or a link's › at the right end; focused the light `primary` fill under its rim.
    /// </summary>
    sealed class SheetRow : FocusItem
    {
        readonly ImageView fill, icon, chevron;
        readonly BaselineText label, hint;
        readonly float hintSize;
        string iconName;

        public SheetRow(Theme th) : base(th)
        {
            Radius = th.Px(32f);
            hintSize = th.Px(21f);
            FairyX = 0.97f; FairyY = 0.1f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.Primary);
            fill.Hide();
            icon = AddOver(LineIcons.Picture("check", LineIcons.Sheet, th.Ink));
            iconName = "check";
            chevron = AddOver(LineIcons.Picture("chevron", LineIcons.Sheet, th.Ink));
            label = AddOver(new BaselineText(th.Body, th.Ink, 600));
            hint = AddOver(new BaselineText(hintSize, th.Muted, 400, HorizontalAlignment.End));
        }

        public SheetEntry Entry { get; private set; }

        public void Bind(SheetEntry e)
        {
            Entry = e;
            Relabel(e.Label);
            hint.Set(e.Hint ?? "");
            if (e.Icon != null && e.Icon != iconName) { iconName = e.Icon; LineIcons.Set(icon, e.Icon, LineIcons.Sheet); }
            if (e.Icon != null) icon.Show(); else icon.Hide();
            if (e.Link) chevron.Show(); else chevron.Hide();
            Arrange();
        }

        /// <summary>The label changed (an entry corrected when its answer came).</summary>
        public void Relabel(string text)
        {
            if (Entry != null) Entry.Label = text;
            Name = text;
            label.Set(text);
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0 || Entry == null) return;
            float cy = BoxY + BoxH / 2, base_ = cy + Th.Body * 0.36f;
            LineIcons.Centre(icon, LineIcons.Sheet, BoxX + Th.Px(46f), cy);
            LineIcons.Centre(chevron, LineIcons.Sheet, BoxX + BoxW - Th.Px(40f), cy);
            float end = BoxX + BoxW - Th.Px(32f);
            if (Entry.Link) end = BoxX + BoxW - Th.Px(64f);
            else if (!string.IsNullOrEmpty(Entry.Hint))
            {
                float hw = Basics.Measure(Entry.Hint, hintSize);
                hint.Place(end, cy + hintSize * 0.36f, hw + Th.Px(4f));
                end -= hw + Th.Px(24f);
            }
            float x = BoxX + Th.Px(84f);
            label.Place(x, base_, Math.Max(1f, end - x));
        }

        protected override void OnFocus(bool on)
        {
            if (on) fill.Show(); else fill.Hide();
        }
    }

    /// <summary>
    /// A light sheet over a page (owner 2026-11-29, draft d1; Android's Sheet, OptionsSheet and ConfirmSheet): the page
    /// dimmed except the item it belongs to, which stays lit (a dim around it and a rounded hole over it: nothing is drawn
    /// twice), the sheet beside it. Options: its title and a line about it, the actions, a hairline, the links (›); an
    /// entry runs after the sheet closed (the focus back on the card first). A confirmation: the question, a line about
    /// it and „Abbrechen“ · [confirm] at the bottom right, the focus on [confirm]. The focus stays inside (Up/Down; Left/
    /// Right between a confirmation's buttons); Back closes it. Its page's <see cref="StackScreen"/> owns one and builds it
    /// ahead (<see cref="Grow"/>: the frame, then a row a step), so a long OK only binds.
    /// </summary>
    sealed class OptionsSheet : Sheet
    {
        const float Pad = 24f, RowW = 600f, RowH = 64f, RowGap = 2f, Head = 56f + 20f;
        const float ConfirmW = 640f, ConfirmPad = 28f;
        /// <summary>A long text's sheet (E2's „Mehr lesen“; Android's TextSheet): 1040 wide, 36 in, up to fourteen lines.</summary>
        const float TextW = 1040f, TextPad = 36f;
        const int TextLines = 14;
        /// <summary>Rows the sheet keeps (d1: five actions and two links).</summary>
        const int Rows = 8;
        readonly Theme th;
        readonly View dimTop, dimBottom, dimLeft, dimRight;
        readonly ImageView hole, sheet;
        readonly View lineA, lineB;
        readonly BaselineText title, sub;
        readonly List<SheetRow> rows = new List<SheetRow>();
        TextButton yes, no, close;
        BaselineText textTitle, body;
        readonly FixedLayer box = new FixedLayer();
        IFocusItem opener;
        Action<IFocusItem> giveBack;
        System.Action confirmed;
        float holeRadius = -1;
        bool confirming;

        public OptionsSheet(Theme th)
        {
            this.th = th;
            View Dim()
            {
                var v = Basics.Box(1, 1);
                v.BackgroundColor = Colors.C(th.Dim);
                Add(v);
                return v;
            }
            dimTop = Dim(); dimBottom = Dim(); dimLeft = Dim(); dimRight = Dim();
            hole = Basics.Placed(new ImageView());
            Add(hole);
            Add(box);
            sheet = box.Put(Basics.NinePatch(Basics.Fill(th.PanelRadius)), 0, 0, 1, 1);
            Basics.Tint(sheet, th.Sheet);
            title = box.Text(th.Px(26f), th.Ink, 700, 0, 0, 1);
            sub = box.Text(th.Caption, th.Muted, 400, 0, 0, 1);
            View Line()
            {
                var v = box.Put(Basics.Box(1, 1), 0, 0, 1, 1);
                v.BackgroundColor = Colors.C(th.Divider);
                return v;
            }
            lineA = Line();
            lineB = Line();
            Hide();
        }

        public override bool IsOpen => Visibility;

        /// <summary>Built ahead (<see cref="StackScreen.BuildAhead"/>): a row a step, then the confirmation's buttons; false when all are there.</summary>
        public override bool Grow()
        {
            if (rows.Count < Rows)
            {
                var r = new SheetRow(th);
                box.Item(r, 0, 0, th.Px(RowW), th.Px(RowH));
                r.Hide();
                r.Ok = () => Pick(r);
                rows.Add(r);
                return true;
            }
            if (yes != null) return false;
            yes = box.Item(new TextButton(th, "", primary: true), 0, 0, th.Px(160f), th.ButtonHeight);
            no = box.Item(new TextButton(th, T("action.cancel"), primary: false), 0, 0, th.Px(160f), th.ButtonHeight);
            yes.Hide();
            no.Hide();
            yes.Ok = () => { var c = confirmed; Close(focus: true); c?.Invoke(); };
            no.Ok = () => Close(focus: true);
            return true;
        }

        /// <summary>The options of [lit] (d1): [heading] and [line] over [actions] and [links]; [back] puts the focus back when it closes.</summary>
        public override void Open(FocusItem lit, string heading, string line, IReadOnlyList<SheetEntry> actions, IReadOnlyList<SheetEntry> links,
            Action<IFocusItem> back)
        {
            while (rows.Count < actions.Count + links.Count) Grow();
            Begin(lit, back, confirm: false);
            float pad = th.Px(Pad), rw = th.Px(RowW), rh = th.Px(RowH), gap = th.Px(RowGap);
            float Block(int n) => n == 0 ? 0f : n * rh + (n - 1) * gap;
            // d1: the head (56) and 20 to the hairline, 10 to the rows; the links after 10, a hairline and 10 more.
            float h = pad + th.Px(Head) + 1 + th.Px(10f) + Block(actions.Count) + (links.Count == 0 ? 0f : th.Px(10f) + 1 + th.Px(10f) + Block(links.Count)) + pad;
            Place(lit, rw + 2 * pad, h);
            float x = pad, y = pad;
            Heading(heading, line, x + th.Px(28f), y + th.Px(24f), y + th.Px(54f), rw - th.Px(56f));
            y += th.Px(Head);
            Basics.Frame(lineA, x + th.Px(28f), y, rw - th.Px(56f), 1);
            lineA.Show();
            y += 1 + th.Px(10f);
            int i = 0;
            for (int k = 0; k < actions.Count; k++) { Place(rows[i++], actions[k], x, y); y += rh + (k < actions.Count - 1 ? gap : 0f); }
            if (links.Count > 0)
            {
                y += th.Px(10f);
                Basics.Frame(lineB, x + th.Px(28f), y, rw - th.Px(56f), 1);
                lineB.Show();
                y += 1 + th.Px(10f);
                foreach (var e in links) { Place(rows[i++], e, x, y); y += rh + gap; }
            }
            else lineB.Hide();
            for (int j = i; j < rows.Count; j++) rows[j].Hide();
            yes?.Hide();
            no?.Hide();
            Shown(rows[0]);
        }

        /// <summary>A confirmation beside [lit] (B3, a season's mark): [question], [line], „Abbrechen“ · [confirm]; [onConfirm] after it closed.</summary>
        public override void Confirm(FocusItem lit, string question, string line, string confirm, System.Action onConfirm, Action<IFocusItem> back)
        {
            while (Grow()) { }
            Begin(lit, back, confirm: true);
            confirmed = onConfirm;
            float pad = th.Px(ConfirmPad), w = th.Px(ConfirmW), h = pad + th.Px(90f) + th.ButtonHeight + pad;
            Place(lit, w, h);
            Heading(question, line, pad + th.Px(8f), pad + th.Px(30f), pad + th.Px(62f), w - 2 * pad);
            lineA.Hide();
            lineB.Hide();
            foreach (var r in rows) r.Hide();
            yes.Label = confirm;
            float yw = yes.WidthFor(), nw = no.WidthFor(), by = h - pad - th.ButtonHeight;
            box.Resize(yes, yw);
            box.Resize(no, nw);
            box.Move(yes, w - pad - yw, by);
            box.Move(no, w - pad - yw - th.Px(16f) - nw, by);
            yes.Show();
            no.Show();
            Shown(yes);
        }

        /// <summary>
        /// A long text over the page (E2's „Mehr lesen“: a biography): [heading], [text] in up to fourteen lines and „Zurück“,
        /// centred; [lit] (the button it was opened from) stays lit, Back closes it.
        /// </summary>
        public override void ShowText(FocusItem lit, string heading, string text, Action<IFocusItem> back)
        {
            if (close == null)
            {
                textTitle = box.Text(th.Px(30f), th.Ink, 700, 0, 0, 1);
                body = box.Text(th.Body, th.Ink, 400, 0, 0, 1, maxLines: TextLines);
                close = box.Item(new TextButton(th, T("common.back"), primary: true), 0, 0, th.Px(160f), th.ButtonHeight);
                close.Ok = () => Close(focus: true);
            }
            Begin(lit, back, confirm: true);
            float pad = th.Px(TextPad), w = th.Px(TextW), tw = w - 2 * pad;
            int lines = Math.Max(1, PageMetrics.Lines(text ?? "", s => Basics.Measure(s, th.Body), tw, TextLines).Count);
            float h = pad + th.Px(40f) + th.Px(24f) + lines * body.LineHeight + th.Px(24f) + th.ButtonHeight + pad;
            float x = (th.CanvasW * th.Scale - w) / 2, y = Math.Max(th.Px(120f), (Ui.H - h) / 2);
            box.Position2D = new Position2D((int)x, (int)y);
            Basics.Frame(sheet, 0, 0, w, h);
            title.Hide();
            sub.Hide();
            lineA.Hide();
            lineB.Hide();
            foreach (var r in rows) r.Hide();
            yes?.Hide();
            no?.Hide();
            textTitle.Set(heading ?? "");
            textTitle.Place(pad, pad + th.Px(30f), tw);
            body.Set(text ?? "");
            body.Place(pad, pad + th.Px(40f) + th.Px(24f) + th.Body, tw);
            float bw = close.WidthFor();
            box.Resize(close, bw);
            box.Move(close, w - pad - bw, h - pad - th.ButtonHeight);
            textTitle.Show();
            body.Show();
            close.Show();
            Shown(close);
        }

        void Begin(FocusItem lit, Action<IFocusItem> back, bool confirm)
        {
            title.Show();
            textTitle?.Hide();
            body?.Hide();
            close?.Hide();
            opener = lit;
            giveBack = back;
            confirming = confirm;
            confirmed = null;
            var r = ((IFocusArea)lit).FocusArea();
            Lit(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, lit.Radius);
        }

        void Heading(string heading, string line, float x, float titleBase, float lineBase, float w)
        {
            title.Set(heading ?? "");
            title.Place(x, titleBase, w);
            sub.Set(line ?? "");
            sub.Place(x, lineBase, w);
            if (string.IsNullOrEmpty(line)) sub.Hide(); else sub.Show();
        }

        void Shown(FocusItem first)
        {
            Show();
            RaiseToTop();
            Basics.FocusHost?.RequestFocus(first);
        }

        /// <summary>
        /// The sheet of [w] × [h] beside [lit], one card gap away (d1: right of it, its bottom on the item's bottom), else
        /// left of it, else on the content's side away from it; inside the margins, between 120 and the content's bottom.
        /// </summary>
        void Place(FocusItem lit, float w, float h)
        {
            var r = ((IFocusArea)lit).FocusArea();
            float m = th.Margin, right = th.CanvasW * th.Scale - m, gap = th.CardGap;
            float x = r.Right + gap + w <= right ? r.Right + gap
                : r.Left - gap - w >= m ? r.Left - gap - w
                : (r.Left + r.Right) / 2f > (m + right) / 2 ? m : right - w;
            float y = Math.Max(th.Px(120f), Math.Min(r.Bottom - h, th.Px(Basics.ContentBottom) - h));
            box.Position2D = new Position2D((int)x, (int)y);
            Basics.Frame(sheet, 0, 0, w, h);
        }

        void Place(SheetRow row, SheetEntry e, float x, float y)
        {
            row.Bind(e);
            box.Move(row, x, y);
            row.Show();
        }

        /// <summary>The label of the row showing [e] changes (an answer came while the sheet is open).</summary>
        public override void Relabel(SheetEntry e, string label)
        {
            if (!IsOpen) return;
            foreach (var r in rows) if (r.Entry == e && r.Visibility) r.Relabel(label);
        }

        /// <summary>The dim around [x], [y], [w] × [h] and the rounded hole over it (the shape's corner [radius]).</summary>
        void Lit(float x, float y, float w, float h, float radius)
        {
            int W = Ui.W, H = Ui.H;
            Basics.Frame(dimTop, 0, 0, W, Math.Max(0, y));
            Basics.Frame(dimBottom, 0, y + h, W, Math.Max(0, H - y - h));
            Basics.Frame(dimLeft, 0, y, Math.Max(0, x), h);
            Basics.Frame(dimRight, x + w, y, Math.Max(0, W - x - w), h);
            if (radius != holeRadius)
            {
                holeRadius = radius;
                float rr = radius;
                Shapes.Get(() => Shapes.Hole(rr), u =>
                {
                    if (!hole.HasBody() || holeRadius != rr) return;
                    var map = new PropertyMap();
                    map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.NPatch));
                    map.Add(ImageVisualProperty.URL, new PropertyValue(u));
                    hole.Image = map;
                    Basics.Tint(hole, th.Dim);
                });
            }
            Basics.Frame(hole, x, y, w, h);
        }

        void Pick(SheetRow r)
        {
            var e = r.Entry;
            Close(focus: true);
            e?.Run?.Invoke();
        }

        /// <summary>Closes it; [focus]: back to the item it was opened on.</summary>
        public override void Close(bool focus)
        {
            if (!Visibility) return;
            Hide();
            foreach (var r in rows) r.Hide();
            yes?.Hide();
            no?.Hide();
            close?.Hide();
            var o = opener;
            opener = null;
            var back = giveBack;
            giveBack = null;
            if (focus) back?.Invoke(o);
        }

        public override IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            if (!Owns(focused)) return null;
            if (confirming)
                return dir == FocusDir.Left && focused == yes ? no : dir == FocusDir.Right && focused == no ? yes : focused;
            if (dir != FocusDir.Up && dir != FocusDir.Down) return focused;
            int at = rows.IndexOf(focused as SheetRow);
            for (int i = at + (dir == FocusDir.Down ? 1 : -1); i >= 0 && i < rows.Count; i += dir == FocusDir.Down ? 1 : -1)
                if (rows[i].Visibility) return rows[i];
            return focused;
        }

        public override bool Owns(IFocusItem item) => item is SheetRow r && rows.Contains(r) || item != null && (item == yes || item == no || item == close);
    }
}
