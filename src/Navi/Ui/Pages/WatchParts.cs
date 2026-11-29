using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi
{
    /// <summary>
    /// Ansehen's line icons (owner 2026-11-29, the approved drafts' ansehen.py ICONS; Android's Glyphs PLAY … RING): white
    /// pictures of design.py (design_line_&lt;icon&gt;_&lt;px&gt;) tinted by their place, the icon's px box centred in the
    /// picture with <see cref="Room"/> around it. The sizes design.py bakes: 25 (the details' action bar), 24 (the sheets'
    /// rows, a button's icon), 22 (the meta line), 17 (a chip on a picture).
    /// </summary>
    static class LineIcons
    {
        public const int Room = 4;
        public const int Bar = 25, Sheet = 24, Meta = 22, Chip = 17;
        /// <summary>The collection pill's › (e5; design.py bakes only the chevron at this size).</summary>
        public const int Pill = 20;

        public static ImageView Picture(string icon, int px, uint color)
        {
            var v = Basics.Picture(File(icon, px), px + 2 * Room, px + 2 * Room);
            Basics.Tint(v, color);
            return v;
        }

        public static string File(string icon, int px) => $"design_line_{icon}_{px}.png";

        /// <summary>Shows [icon] in [v] (a picture made by <see cref="Picture"/> at the same [px]).</summary>
        public static void Set(ImageView v, string icon, int px) => v.ResourceUrl = Basics.Img(File(icon, px));

        /// <summary>Puts [v] (an icon of [px]) with its centre at [cx], [cy].</summary>
        public static void Centre(View v, int px, float cx, float cy) =>
            v.Position2D = new Position2D((int)Math.Round(cx - px / 2f - Room), (int)Math.Round(cy - px / 2f - Room));
    }

    /// <summary>
    /// One button of the <see cref="ActionBar"/> (owner 2026-11-29, K1, drafts c1/c2; Android's BarButton): a 64 px circle
    /// with its line icon, the primary light like the design's primary pill and always a pill with its whole label (owner's
    /// refinement: „▷ Weiterschauen S2 · F4“ reads wherever the focus is); focused a circle grows into a pill with its whole
    /// label (never cut) and the light seam. [On] shows a state the action turns off (saved: the bookmark filled; watched:
    /// an ink disc with a light tick). Its label is laid out when it changes and only shown while it is <see cref="Wide"/>,
    /// so a focus step lays out no text.
    /// </summary>
    sealed class BarButton : FocusItem
    {
        readonly ImageView fill, icon;
        ImageView disc;
        readonly BaselineText text;
        string label = "", iconName = "", shownIcon;
        bool primary, on;

        public BarButton(Theme th) : base(th, seam: true)
        {
            Radius = th.ButtonHeight / 2;
            FairyX = 0.5f; FairyY = 0f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.Surface);
            icon = AddOver(LineIcons.Picture("play", LineIcons.Bar, th.Ink));
            shownIcon = "play";
            text = AddOver(new BaselineText(th.Body, th.Ink, 600));
            text.Hide();
        }

        public string Label
        {
            get => label;
            set { label = value ?? ""; Name = label; text.Set(label); }
        }

        /// <summary>The line icon (Android's Glyphs: play, start, bookmark, check, down, up, trailer, shuffle).</summary>
        public string Icon
        {
            get => iconName;
            set { iconName = value ?? ""; ShowIcon(); }
        }

        public bool Primary
        {
            get => primary;
            set { if (value == primary) return; primary = value; Basics.Tint(fill, value ? Th.Primary : Th.Surface); ShowLabel(); }
        }

        /// <summary>Its label shows: the primary always, the others while focused.</summary>
        public bool Wide => primary || Focused;

        void ShowLabel() { if (Wide) text.Show(); else text.Hide(); }

        public bool On
        {
            get => on;
            set { if (value == on) return; on = value; ShowIcon(); }
        }

        /// <summary>The grown pill's width: the circle and the whole label (kompakt.py: 64 + label + 30).</summary>
        public float Full => Th.ButtonHeight + Basics.Measure(label, Th.Body, 600) + Th.Px(30f);

        void ShowIcon()
        {
            bool tick = on && iconName == "check";
            var want = on && iconName == "bookmark" ? "bookmark_filled" : iconName;
            if (tick)
            {
                if (disc == null) { disc = AddOver(Basics.Picture("design_disc_check_dark_30.png", 30, 30)); PlaceIcon(); }
                disc.Show();
                icon.Hide();
                return;
            }
            disc?.Hide();
            if (want.Length > 0 && want != shownIcon) { shownIcon = want; LineIcons.Set(icon, want, LineIcons.Bar); }
            icon.Show();
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            PlaceIcon();
            // kompakt.py: the label at x + 64 − 4, its baseline at the middle + 0.36 × size.
            float x = BoxX + Th.ButtonHeight - Th.Px(4f);
            text.Place(x, BoxY + BoxH / 2 + Th.Body * 0.36f, Math.Max(1f, BoxX + BoxW - x));
        }

        void PlaceIcon()
        {
            float cx = BoxX + Th.ButtonHeight / 2, cy = BoxY + BoxH / 2;
            LineIcons.Centre(icon, LineIcons.Bar, cx, cy);
            if (disc != null) disc.Position2D = new Position2D((int)Math.Round(cx - 15), (int)Math.Round(cy - 15));
        }

        protected override void OnFocus(bool focused) => ShowLabel();
    }

    /// <summary>
    /// The compact action bar of the details pages (owner 2026-11-29, K1; Android's ActionBar): row 1 the item's actions,
    /// „⌄ Mehr“ opens row 2 („⌃ Weniger“ closes it) when it has any; Left/Right step along a row, Up/Down between the rows
    /// and out (<see cref="Up"/>, <see cref="Down"/>, <see cref="Right"/>). The buttons are made once per page
    /// (<see cref="Set"/> reuses them); the primary always shows its label, a focused circle grows into its pill and the
    /// others move aside.
    /// </summary>
    sealed class ActionBar
    {
        public sealed class Action
        {
            public readonly string Icon, Label;
            public readonly bool Primary, On;
            public readonly System.Action Run;

            public Action(string icon, string label, System.Action run, bool primary = false, bool on = false)
            {
                Icon = icon; Label = label; Run = run; Primary = primary; On = on;
            }
        }

        readonly FixedLayer layer;
        readonly Theme th;
        readonly float x, y;
        readonly List<BarButton>[] rows = { new List<BarButton>(), new List<BarButton>() };
        readonly List<Action>[] actions = { new List<Action>(), new List<Action>() };
        /// <summary>The index each row was left at (the focus comes back there).</summary>
        readonly int[] current = { 0, 0 };

        public ActionBar(FixedLayer layer, Theme th, float x, float y)
        {
            this.layer = layer;
            this.th = th;
            this.x = x;
            this.y = y;
        }

        /// <summary>Row 2 shows.</summary>
        public bool Open { get; private set; }
        /// <summary>Row 2 opened or closed (the page moves what lies under the bar).</summary>
        public event System.Action<bool> OnOpen;
        /// <summary>Up from row 1, Down from the last row shown, Right past row 1's end: where the page sends the focus (true = done).</summary>
        public Func<bool> Up = () => false, Down = () => false, Right = () => false;

        /// <summary>The bar's lower edge (page px): row 1, or row 2 when it shows.</summary>
        public float Bottom => y + th.ButtonHeight + (Open ? th.Px(20f) + th.ButtonHeight : 0f);

        /// <summary>Row 1 [first] (plus „Mehr“ when [more] has any) and row 2 [more]; the focus stays where it was when it is in the bar.</summary>
        public void Set(IReadOnlyList<Action> first, IReadOnlyList<Action> more)
        {
            int focused = FocusedIndex();
            actions[0].Clear(); actions[0].AddRange(first);
            actions[1].Clear(); actions[1].AddRange(more);
            if (more.Count > 0) actions[0].Add(Toggle());
            else if (Open) { Open = false; OnOpen?.Invoke(false); }
            for (int r = 0; r < 2; r++)
            {
                while (rows[r].Count < actions[r].Count) rows[r].Add(Make(r));
                for (int i = 0; i < rows[r].Count; i++)
                {
                    var b = rows[r][i];
                    var a = i < actions[r].Count ? actions[r][i] : null;
                    if (a != null && (r == 0 || Open)) b.Show(); else b.Hide();
                    if (a != null) { b.Icon = a.Icon; b.Label = a.Label; b.Primary = a.Primary; b.On = a.On; b.Payload = a; }
                }
                current[r] = Math.Max(0, Math.Min(current[r], actions[r].Count - 1));
            }
            Arrange();
            if (focused >= 0 && FocusedIndex() < 0) Focus();
        }

        int FocusedIndex()
        {
            for (int r = 0; r < 2; r++) for (int i = 0; i < rows[r].Count; i++) if (rows[r][i].Focused) return r * 100 + i;
            return -1;
        }

        Action Toggle() => new Action(Open ? "up" : "down", Open ? T("action.less") : T("action.more"), ToggleOpen);

        /// <summary>
        /// Tizen: the buttons made ahead (the page's constructor, built ahead in idle steps), [first] in row 1 and [more] in
        /// row 2, hidden; the first <see cref="Set"/> then only binds them (a first opening makes no views in its key's frame).
        /// </summary>
        public void Prepare(int first, int more)
        {
            while (rows[0].Count < first) rows[0].Add(Hidden(Make(0)));
            while (rows[1].Count < more) rows[1].Add(Hidden(Make(1)));
        }

        static BarButton Hidden(BarButton b)
        {
            b.Hide();
            return b;
        }

        /// <summary>Focuses row 1's current button (the primary at first).</summary>
        public bool Focus() => current[0] < rows[0].Count && rows[0][current[0]].Visibility && Basics.FocusShown(rows[0][current[0]]);

        /// <summary>Focuses the lowest row's current button (Up from under the bar).</summary>
        public bool FocusLast() => Open && actions[1].Count > 0 ? FocusRow(1) : Focus();

        /// <summary>The bar's first focus again (a new item).</summary>
        public void Reset() { current[0] = 0; current[1] = 0; }

        /// <summary>Row 1's first button (the page's first focus), once <see cref="Set"/> made it.</summary>
        public BarButton First => rows[0].Count > 0 ? rows[0][0] : null;

        BarButton Make(int r)
        {
            var b = layer.Item(new BarButton(th), x, y + r * (th.ButtonHeight + th.Px(20f)), th.ButtonHeight, th.ButtonHeight);
            b.Ok = () => (b.Payload as Action)?.Run?.Invoke();
            b.FocusChanged += (_, has) => { if (has) current[r] = rows[r].IndexOf(b); Arrange(); };
            b.Keys = k =>
            {
                int i = rows[r].IndexOf(b);
                switch (k)
                {
                    case "Left": if (i > 0) Basics.FocusShown(rows[r][i - 1]); return true;
                    case "Right": if (i + 1 < actions[r].Count) { Basics.FocusShown(rows[r][i + 1]); return true; } return r == 0 && Right() || true;
                    case "Up": return r == 1 ? FocusRow(0) : Up();
                    case "Down": return r == 0 && Open ? FocusRow(1) : Down();
                    default: return false;
                }
            };
            return b;
        }

        bool FocusRow(int r) => actions[r].Count > 0 && Basics.FocusShown(rows[r][Math.Min(current[r], actions[r].Count - 1)]);

        /// <summary>Each row from the left: the primary and the focused button grown, the others as circles, 16 apart.</summary>
        void Arrange()
        {
            for (int r = 0; r < 2; r++)
            {
                float at = x;
                for (int i = 0; i < rows[r].Count && i < actions[r].Count; i++)
                {
                    var b = rows[r][i];
                    float w = b.Wide ? b.Full : th.ButtonHeight;
                    if (Math.Abs(b.ShapeW - w) > 0.5f) layer.Resize(b, w);
                    layer.Move(b, at, y + r * (th.ButtonHeight + th.Px(20f)));
                    at += w + th.Px(16f);
                }
            }
        }

        void ToggleOpen()
        {
            Open = !Open;
            int last = actions[0].Count - 1;
            var a = Toggle();
            actions[0][last] = a;
            var mehr = rows[0][last];
            mehr.Icon = a.Icon; mehr.Label = a.Label; mehr.Payload = a;
            for (int i = 0; i < rows[1].Count; i++) { if (Open && i < actions[1].Count) rows[1][i].Show(); else rows[1][i].Hide(); }
            Arrange();
            OnOpen?.Invoke(Open);
        }
    }

    /// <summary>
    /// A season's pill (owner 2026-11-29, draft b; Android's SeasonPill): „Staffel 2“ and, muted after it, „2 ungesehen“,
    /// or the dark ✓ disc when every episode is watched; chosen with the `chosen` fill, else calm. Its width follows its
    /// texts (<see cref="WidthFor"/>, at least 155). The texts are laid out when bound; the focus shows the seam and the bold
    /// name (two labels swapped by visibility).
    /// </summary>
    sealed class SeasonPill : FocusItem
    {
        readonly ImageView fill, check;
        readonly BaselineText label, bold, count;
        readonly float size;
        string text = "", countText = "";
        bool chosen, played;
        uint tint;

        public SeasonPill(Theme th) : base(th, seam: true)
        {
            size = th.Px(21f);
            FairyX = 0.92f; FairyY = 0f; FairyScale = 0.36f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(26f))));
            label = AddOver(new BaselineText(size, th.Ink, 400));
            bold = AddOver(new BaselineText(size, th.Ink, 600));
            count = AddOver(new BaselineText(size, th.Muted, 400));
            check = AddOver(Basics.Picture("design_disc_check_dark_22.png", 22, 22));
            check.Hide();
            Restyle();
        }

        /// <summary>Shows [s]: its name, and its unwatched episodes or the ✓.</summary>
        public void Bind(Season s)
        {
            text = s.Title.Length > 0 ? s.Title : T("media.season", s.Number);
            played = s.Played;
            countText = s.EpisodeCount > 0 && !played ? T("media.unplayed", s.UnplayedCount) : "";
            Name = string.Join(" · ", new[] { text, countText }).TrimEnd(' ', '·');
            label.Set(text);
            bold.Set(text);
            count.Set(countText);
            Arrange();
        }

        /// <summary>The shape's width (b: 26 in, the name, 14 and the count or 12 and the ✓, 26 out; at least 155).</summary>
        public float WidthFor() => Math.Max(Th.Px(155f), Th.Px(26f) + Basics.Measure(text, size, 600)
            + (played ? Th.Px(12f + 22f) : countText.Length > 0 ? Th.Px(14f) + Basics.Measure(countText, size) : 0f) + Th.Px(26f));

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); Arrange(); }
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float x = BoxX + Th.Px(26f), base_ = BoxY + BoxH / 2 + size * 0.36f;
            float lw = Basics.Measure(text, size, chosen || Focused ? 600 : 400);
            label.Place(x, base_, Basics.Measure(text, size) + Th.Px(4f));
            bold.Place(x, base_, Basics.Measure(text, size, 600) + Th.Px(4f));
            if (played)
            {
                check.Position2D = new Position2D((int)Math.Round(x + lw + Th.Px(12f)), (int)Math.Round(BoxY + BoxH / 2 - 11));
                check.Show();
                count.Hide();
            }
            else
            {
                check.Hide();
                count.Place(x + lw + Th.Px(14f), base_, Math.Max(1f, BoxX + BoxW - x - lw - Th.Px(14f)));
                if (countText.Length > 0) count.Show(); else count.Hide();
            }
        }

        protected override void OnFocus(bool on)
        {
            Restyle();
            Arrange();
        }

        void Restyle()
        {
            uint c = chosen ? Th.Chosen : Th.Calm;
            if (c != tint) { tint = c; Basics.Tint(fill, c); }
            if (chosen || Focused) { bold.Show(); label.Hide(); } else { label.Show(); bold.Hide(); }
        }
    }

    /// <summary>
    /// A row of pills of their own widths (the seasons, draft b; Android's PillRow), [gap] apart, that scrolls sideways
    /// when they do not fit: all pills exist (a series has a few seasons), Left/Right move by index and the row scrolls so
    /// the focused one shows. The view has the seam's room around the pills.
    /// </summary>
    sealed class PillStrip : View, ISized, IFocusMover
    {
        readonly Theme th;
        readonly float cellH, gap;
        readonly Func<SeasonPill> make;
        readonly Action<SeasonPill, int> bind;
        readonly View track;
        readonly List<SeasonPill> cells = new List<SeasonPill>();
        readonly List<float> xs = new List<float>(), ws = new List<float>();
        int pad, width;
        float scroll;

        public PillStrip(Theme th, float cellH, float gap, Func<SeasonPill> make, Action<SeasonPill, int> bind)
        {
            this.th = th;
            this.cellH = cellH;
            this.gap = gap;
            this.make = make;
            this.bind = bind;
            Ui.TopLeftPlaced(this);
            ClippingMode = ClippingModeType.ClipToBoundingBox;
            track = Basics.Placed(new View());
            Add(track);
        }

        public int Count { get; private set; }
        public int FocusIndex { get; private set; }

        public void SetSize(int w, int h)
        {
            width = w;
            Size2D = new Size2D(w, h);
            track.Size2D = new Size2D(w, h);
        }

        /// <summary>[n] pills, bound now; [keepFocus]: the focus index stays when it still exists.</summary>
        public void SetCount(int n, bool keepFocus = true)
        {
            Count = n;
            if (!keepFocus) FocusIndex = 0;
            FocusIndex = Math.Max(0, Math.Min(FocusIndex, n - 1));
            while (cells.Count < n)
            {
                var c = make();
                if (pad == 0) pad = c.Pad;
                c.FocusChanged += (cell, has) =>
                {
                    if (!has) return;
                    FocusIndex = Math.Max(0, cells.IndexOf((SeasonPill)cell));
                    Reveal(FocusIndex);
                };
                cells.Add(c);
                track.Add(c);
            }
            Rebind();
        }

        public void Rebind()
        {
            xs.Clear(); ws.Clear();
            float x = pad;
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                if (i >= Count) { c.Hide(); continue; }
                bind(c, i);
                float w = c.WidthFor();
                xs.Add(x); ws.Add(w);
                c.Position2D = new Position2D((int)(x - pad), 0);
                c.SetSize((int)w + 2 * pad, (int)cellH + 2 * pad);
                c.Show();
                x += w + gap;
            }
            Reveal(FocusIndex, animate: false);
        }

        public SeasonPill CellFor(int i) => i >= 0 && i < Count ? cells[i] : null;

        public bool FocusCurrent(int index = -1)
        {
            if (index >= 0) FocusIndex = Math.Min(index, Count - 1);
            var c = CellFor(FocusIndex);
            return c != null && Basics.FocusShown(c);
        }

        /// <summary>The track scrolls so pill [i] lies inside the view (its seam's room too).</summary>
        void Reveal(int i, bool animate = true)
        {
            if (i < 0 || i >= xs.Count) return;
            float left = xs[i] - pad, right = xs[i] + ws[i] + pad;
            float s = scroll;
            if (right - s > width) s = right - width;
            if (left - s < 0) s = left;
            s = Math.Max(0f, s);
            if (s == scroll) return;
            scroll = s;
            track.PositionX = -s;
        }

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            if (!Owns(focused) || dir != FocusDir.Left && dir != FocusDir.Right) return null;
            int i = cells.IndexOf((SeasonPill)focused) + (dir == FocusDir.Right ? 1 : -1);
            return i >= 0 && i < Count ? cells[i] : focused;
        }

        public bool Owns(IFocusItem item) => item is SeasonPill p && cells.Contains(p);
    }

    /// <summary>One entry of a sheet (d1): its line icon (null = none), label, a hint at the right („ab 39:10“), a link's ›.</summary>
    sealed class SheetEntry
    {
        public readonly string Icon, Hint;
        public string Label;
        public readonly bool Link;
        public readonly System.Action Run;

        public SheetEntry(string icon, string label, System.Action run, string hint = null, bool link = false)
        {
            Icon = icon; Label = label; Run = run; Hint = hint; Link = link;
        }
    }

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
    sealed class OptionsSheet : FixedLayer, IFocusMover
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

        public bool IsOpen => Visibility;

        /// <summary>Built ahead (<see cref="StackScreen.BuildAhead"/>): a row a step, then the confirmation's buttons; false when all are there.</summary>
        public bool Grow()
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
        public void Open(FocusItem lit, string heading, string line, IReadOnlyList<SheetEntry> actions, IReadOnlyList<SheetEntry> links,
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
        public void Confirm(FocusItem lit, string question, string line, string confirm, System.Action onConfirm, Action<IFocusItem> back)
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
        public void ShowText(FocusItem lit, string heading, string text, Action<IFocusItem> back)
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
        public void Relabel(SheetEntry e, string label)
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
        public void Close(bool focus)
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

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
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

        public bool Owns(IFocusItem item) => item is SheetRow r && rows.Contains(r) || item != null && (item == yes || item == no || item == close);
    }
}
