using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /*
     * Zuhause's favourites and "Alle Geräte" in the design (Android's ui/pages/HomeViews.kt; approved renderings
     * 06, 07, 08; docs/design.md of NaviAndroidTV → Zuhause favourites): the favourite tile, the device row, the icon pills
     * of the title line and the column board. Same rules as Basics.cs: fixed sizes, texts on the design's baselines,
     * everything measured when it is bound, every view made when the element is. Android's IconSet (a tinted copy of each
     * vector per view) has no counterpart: the icons are white pictures (res/images/icon_home_*.png) tinted by their view.
     */

    /// <summary>Android's top-level helpers of HomeViews.kt.</summary>
    static class HomeViews
    {
        /// <summary>The Zuhause line icon of a device kind (res/images/icon_home_*.png, the renderings' icons).</summary>
        public static string HomeIcon(DeviceKind kind)
        {
            switch (kind)
            {
                case DeviceKind.Light: return "home_light";
                case DeviceKind.Cover: return "home_cover";
                case DeviceKind.Climate: return "home_climate";
                case DeviceKind.Fan: return "home_fan";
                case DeviceKind.Media: return "home_media";
                case DeviceKind.Switch: return "home_switch";
                case DeviceKind.Scene: case DeviceKind.Script: case DeviceKind.Button: return "home_scene";
                default: return "home_device";
            }
        }

        /// <summary>
        /// The icon disc's colour (06/07): the warm `on` for a device that is on, `heat` for a heating that heats, else the ink
        /// faintly ([idle]: a tile's 8 %, a row's 6 %; an unreachable device less).
        /// </summary>
        public static uint DiscFill(Theme th, EntityState s, uint idle)
        {
            if (s != null && !s.Available) return InkAlpha(th, 0x0A);
            if (!HomeBoard.IsOn(s)) return InkAlpha(th, idle);
            return s.Kind == DeviceKind.Climate ? th.Heat : th.On;
        }

        public static uint InkAlpha(Theme th, uint alpha) => (th.Ink & 0xFFFFFF) | (alpha << 24);

        /// <summary>A white icon picture drawn at [size] px (<see cref="Icons.Box"/>) tinted [color] (its file set with <see cref="SetIcon"/>).</summary>
        internal static ImageView Icon(float size, uint color)
        {
            var v = Basics.Placed(new ImageView());
            int box = Icons.Box(size);
            v.Size2D = new Size2D(box, box);
            Basics.Tint(v, color);
            return v;
        }

        /// <summary>Shows icon [name] in [v] when it is not the one shown ([shown] holds that name).</summary>
        internal static void SetIcon(ImageView v, ref string shown, string name)
        {
            name = name ?? "";
            if (name == shown) return;
            shown = name;
            if (name.Length > 0) v.ResourceUrl = Ui.Res(Ui.Icon(name));
        }

        /// <summary>Places an icon drawn at [size] px (<see cref="Icon"/>) centred on [cx], [cy] (whole pixels, Android's drawIcon).</summary>
        internal static void CenterAt(View v, float cx, float cy, float size)
        {
            int box = Icons.Box(size), l = (int)Math.Round(cx - box / 2f), t = (int)Math.Round(cy - box / 2f);
            if (v.PositionX != l || v.PositionY != t) v.Position2D = new Position2D(l, t);
        }
    }

    /// <summary>
    /// A favourite (06; Android's FavoriteTile): `lit` while it is on, else `calm`, radius `card`; the icon disc (48 px, 22 px
    /// in), the live value right-aligned (40 px; bold ink, regular muted while off), the name (24, 600) at 122, its room and
    /// state (caption, muted) at 152 and, for a device with a level, a 6 px bar 16 px above the bottom. A scene shows
    /// "▶ Starten" (a primary pill) in place of the value. On the edit page a <see cref="Picked"/> tile is `primary` (it moves
    /// with the arrows) with ‹ › at its sides.
    /// </summary>
    sealed class FavoriteTile : FocusItem
    {
        readonly ImageView fill, left, right, disc, icon, pill, play, track, bar;
        readonly BaselineText value, name, line, start;
        readonly float startW;
        string iconName, shownIcon = "", nameS = "", lineS = "", shortS = "", valueS = "";
        uint discColor;
        bool lit, scene, strong = true, picked, bound;
        int level = -1;

        public FavoriteTile(Theme th) : base(th)
        {
            Radius = th.CardRadius;
            FairyX = 0.95f; FairyY = 0.04f; FairyScale = 0.45f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.Calm);
            left = AddOver(Basics.Picture("design_icon_carry_left.png", 12, 24));
            right = AddOver(Basics.Picture("design_icon_carry_right.png", 12, 24));
            Basics.Tint(left, th.Ink);
            Basics.Tint(right, th.Ink);
            left.Hide();
            right.Hide();
            disc = AddOver(Basics.NinePatch(Basics.Fill(th.Px(24f))));
            icon = AddOver(HomeViews.Icon(th.Px(26f), th.Ink));
            pill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(24f))));
            Basics.Tint(pill, th.Primary);
            play = AddOver(HomeViews.Icon(th.Px(18f), th.Ink));
            string playIcon = "";
            HomeViews.SetIcon(play, ref playIcon, "home_play");
            start = AddOver(new BaselineText(th.Caption, th.Ink, 600));
            start.Set(T("home.start"));
            startW = Basics.Measure(start.Shown, th.Caption, 600);
            pill.Hide(); play.Hide(); start.Hide();
            value = AddOver(new BaselineText(th.Px(40f), th.Ink, 700, HorizontalAlignment.End));
            name = AddOver(new BaselineText(th.Body, th.Ink, 600));
            line = AddOver(new BaselineText(th.Caption, th.Muted));
            track = AddOver(Basics.NinePatch(Basics.Bar(6)));
            bar = AddOver(Basics.NinePatch(Basics.Bar(6)));
            Basics.Tint(track, HomeViews.InkAlpha(th, 0x22));
            Basics.Tint(bar, th.Ink);
            track.Hide();
            bar.Hide();
        }

        /// <summary>Carried on the edit page: `primary` with ‹ › at its sides.</summary>
        public bool Picked
        {
            get => picked;
            set
            {
                if (value == picked) return;
                picked = value;
                if (value) { left.Show(); right.Show(); } else { left.Hide(); right.Hide(); }
                Restyle();
            }
        }

        /// <summary>
        /// What the tile shows; nothing changes when nothing differs. [shortLine]: the line without its detail, shown when
        /// [lineText] does not fit (a cut "Warmw…" reads worse than none). [lvl] 0..100 shows the bar, −1 none.
        /// </summary>
        public void Bind(string iconName, uint disc, bool lit, string name, string lineText, string shortLine, string value, bool strong, int lvl, bool scene)
        {
            name = name ?? ""; lineText = lineText ?? ""; shortLine = shortLine ?? ""; value = value ?? "";
            if (bound && iconName == this.iconName && disc == discColor && lit == this.lit && name == nameS && lineText == lineS &&
                shortLine == shortS && value == valueS && strong == this.strong && lvl == level && scene == this.scene) return;
            bound = true;
            this.iconName = iconName; discColor = disc; this.lit = lit; nameS = name; lineS = lineText; shortS = shortLine; valueS = value;
            this.strong = strong; level = lvl; this.scene = scene;
            Name = scene ? name + ", " + start.Shown : string.Join(", ", new[] { name, value, lineText }.Where(x => x.Length > 0));
            Basics.Tint(this.disc, disc);
            HomeViews.SetIcon(icon, ref shownIcon, iconName);
            if (iconName.Length > 0) icon.Show(); else icon.Hide();
            this.name.Set(name);
            if (scene) { pill.Show(); play.Show(); start.Show(); this.value.Hide(); }
            else
            {
                pill.Hide(); play.Hide(); start.Hide();
                this.value.Weight = strong ? 700 : 400;
                this.value.Color = strong ? Th.Ink : Th.Muted;
                this.value.Set(value);
                this.value.Show();
            }
            Restyle();
            ShowLine();
            PlaceLevel();
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float p = Th.Px(22f), d = Th.Px(24f), cx = BoxX + p + d, cy = BoxY + p + d;
            Basics.Frame(disc, cx - d, cy - d, 2 * d, 2 * d);
            HomeViews.CenterAt(icon, cx, cy, Th.Px(26f));
            // render.py 06: a 120 × 48 primary pill at the value's place, ▶ (18 px) and "Starten" centred in it.
            float pr = BoxX + BoxW - p, pl = pr - Th.Px(120f), pt = BoxY + p, my = pt + Th.Px(24f), iw = Th.Px(18f);
            Basics.Frame(pill, pl, pt, Th.Px(120f), Th.Px(48f));
            float x0 = (pl + pr) / 2 - (iw + Th.Px(8f) + startW) / 2;
            HomeViews.CenterAt(play, x0 + iw / 2, my, iw);
            start.Place(x0 + iw + Th.Px(8f), my + Th.Caption * 0.36f, startW + Th.Px(4f));
            value.Place(pr, BoxY + Th.Px(62f), BoxW - 2 * p - 2 * d - Th.Px(12f));
            float tw = BoxW - 2 * p;
            name.Place(BoxX + p, BoxY + Th.Px(122f), tw);
            line.Place(BoxX + p, BoxY + Th.Px(152f), tw);
            // ‹ › 8 px inside the sides, their tips at 95 px (design_icon_carry_*: the tip at (3, 12), mirrored for ›).
            float ay = BoxY + Th.Px(95f);
            left.Position2D = new Position2D((int)Math.Round(BoxX + Th.Px(8f)) - 3, (int)Math.Round(ay) - 12);
            right.Position2D = new Position2D((int)Math.Round(BoxX + BoxW - Th.Px(8f)) - 9, (int)Math.Round(ay) - 12);
            ShowLine();
            PlaceLevel();
        }

        /// <summary>The line when it fits the tile's width, else the short one.</summary>
        void ShowLine()
        {
            if (BoxW <= 0) return;
            float tw = BoxW - 2 * Th.Px(22f);
            line.Set(Basics.Measure(lineS, Th.Caption) <= tw ? lineS : shortS);
        }

        void PlaceLevel()
        {
            if (BoxW <= 0) return;
            if (level < 0) { track.Hide(); bar.Hide(); return; }
            float p = Th.Px(22f), tw = BoxW - 2 * p, h = Th.Px(6f), top = BoxY + BoxH - Th.Px(16f) - h;
            Basics.Frame(track, BoxX + p, top, tw, h);
            track.Show();
            float bw = tw * level / 100f;
            if (level > 0 && bw >= 1f) { Basics.Frame(bar, BoxX + p, top, Math.Max(h, bw), h); bar.Show(); } else bar.Hide();
        }

        void Restyle() => Basics.Tint(fill, picked ? Th.Primary : lit ? Th.Lit : Th.Calm);
    }

    /// <summary>
    /// A device of "Alle Geräte" (07; Android's DeviceRow): 66 px, radius `row`; `row` fill, `lit` while it is on, the light
    /// `primary` white when focused (under the rim), `veil` and 55 % opacity while it is unreachable. The icon disc (44 px,
    /// 11 px in), the name (24, 600) 69 px in, ★ (18 px) after it for a favourite, the value right-aligned 20 px from the
    /// end (bold ink, or regular muted while off).
    /// </summary>
    sealed class DeviceRow : FocusItem
    {
        readonly ImageView fill, disc, icon, star;
        readonly BaselineText name, value;
        string iconName, shownIcon = "", nameS = "", valueS = "";
        uint discColor;
        bool lit, offline, strong = true, starred, bound;
        float valueW, alpha = 1f;

        public DeviceRow(Theme th) : base(th)
        {
            Radius = th.RowRadius;
            FairyX = 0.97f; FairyY = 0.08f; FairyScale = 0.38f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.RowFill);
            disc = AddOver(Basics.NinePatch(Basics.Fill(th.Px(22f))));
            icon = AddOver(HomeViews.Icon(th.Px(24f), th.Ink));
            name = AddOver(new BaselineText(th.Body, th.Ink, 600));
            star = AddOver(HomeViews.Icon(th.Px(18f), th.Ink));
            string starIcon = "";
            HomeViews.SetIcon(star, ref starIcon, "home_star");
            star.Hide();
            value = AddOver(new BaselineText(th.Body, th.Ink, 700, HorizontalAlignment.End));
        }

        public void Bind(string iconName, uint disc, bool lit, bool offline, string name, string value, bool strong, bool star)
        {
            name = name ?? ""; value = value ?? "";
            float a = offline ? 0.55f : 1f;
            if (a != alpha) { alpha = a; Opacity = a; }
            if (bound && iconName == this.iconName && disc == discColor && lit == this.lit && offline == this.offline && name == nameS &&
                value == valueS && strong == this.strong && star == starred) return;
            bound = true;
            this.iconName = iconName; discColor = disc; this.lit = lit; this.offline = offline; nameS = name; valueS = value;
            this.strong = strong; starred = star;
            valueW = Basics.Measure(value, Th.Body, strong ? 700 : 400);
            Name = name + ", " + value;
            Basics.Tint(this.disc, disc);
            HomeViews.SetIcon(icon, ref shownIcon, iconName);
            this.value.Weight = strong ? 700 : 400;
            this.value.Color = strong ? Th.Ink : Th.Muted;
            this.value.Set(value);
            if (star) this.star.Show(); else this.star.Hide();
            Restyle();
            Arrange();
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float d = Th.Px(22f), cx = BoxX + Th.Px(11f) + d, cy = BoxY + BoxH / 2;
            Basics.Frame(disc, cx - d, cy - d, 2 * d, 2 * d);
            HomeViews.CenterAt(icon, cx, cy, Th.Px(24f));
            Arrange();
        }

        /// <summary>The value at the right end, the name cut before it and the ★ right after the name's cut text.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, base_ = cy + Th.Body * 0.36f, vx = BoxX + BoxW - Th.Px(20f), x = BoxX + Th.Px(69f);
            value.Place(vx, base_, valueW + Th.Px(4f));
            float starW = starred ? Th.Px(18f + 16f) : 0f, room = Math.Max(1f, vx - valueW - Th.Px(16f) - starW - x);
            var cut = Basics.Fit(nameS, Th.Body, 600, room);
            name.Set(cut);
            name.Place(x, base_, room);
            if (starred) HomeViews.CenterAt(star, x + Basics.Measure(cut, Th.Body, 600) + Th.Px(16f + 9f), cy, Th.Px(18f));
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle() => Basics.Tint(fill, Focused ? Th.Light : offline ? Th.Veil : lit ? Th.Lit : Th.RowFill);
    }

    /// <summary>
    /// A pill with an icon before its label (Android's IconPill): the title line's "⇅ Nach Raum" and "Nur
    /// eingeschaltete" (07: 48 px, caption, `calm`; <see cref="On"/> = `primary` and bold), "Entfernen" on the edit page, and
    /// the control pages' "☆ Zu Favoriten" (08: 64 px, body, bold, `surface`). Its width comes from <see cref="WidthFor"/>
    /// (the bold label, so switching <see cref="On"/> moves nothing). The weight follows the focus by two labels swapped by
    /// visibility (S3: a focus change lays out no text); a [bold] pill has the bold one only.
    /// </summary>
    sealed class IconPill : FocusItem
    {
        readonly float size, iconSize, padL, gap, padR;
        readonly uint idle;
        readonly bool bold;
        readonly ImageView bg, icon;
        readonly BaselineText regular, heavy;
        string label = "", iconName = "", shownIcon = "";
        bool on;
        uint tint;
        float fillRadius = -1;

        public IconPill(Theme th, string label, string icon, float size, float iconSize, float padL, float gap, float padR, uint idle, bool bold = false)
            : base(th, seam: true)
        {
            this.size = size;
            this.iconSize = iconSize;
            this.padL = padL;
            this.gap = gap;
            this.padR = padR;
            this.idle = idle;
            this.bold = bold;
            FairyX = 0.9f; FairyY = 0f; FairyScale = 0.4f;
            bg = AddOver(Basics.Placed(new ImageView()));
            this.icon = AddOver(HomeViews.Icon(iconSize, th.Ink));
            if (!bold) regular = AddOver(new BaselineText(size, th.Ink, 400));
            heavy = AddOver(new BaselineText(size, th.Ink, 600));
            Label = label;
            Icon = icon;
            Restyle();
        }

        public string Label
        {
            get => label;
            set { label = value ?? ""; Name = label; regular?.Set(label); heavy.Set(label); }
        }

        /// <summary>The icon's name (res/images/icon_&lt;name&gt;.png).</summary>
        public string Icon
        {
            get => iconName;
            set { iconName = value ?? ""; HomeViews.SetIcon(icon, ref shownIcon, iconName); }
        }

        public bool On
        {
            get => on;
            set { if (value == on) return; on = value; Restyle(); }
        }

        /// <summary>The shape's width for [l] (the bold label: switching <see cref="On"/> or the focus moves nothing).</summary>
        public float WidthFor(string l = null) => padL + iconSize + gap + Basics.Measure(l ?? label, size, 600) + padR;

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(bg, Basics.Fill(Radius)); }
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float cy = BoxY + BoxH / 2, x = BoxX + padL + iconSize + gap;
            HomeViews.CenterAt(icon, BoxX + padL + iconSize / 2, cy, iconSize);
            regular?.Place(x, cy + size * 0.36f, Math.Max(1f, BoxX + BoxW - x));
            heavy.Place(x, cy + size * 0.36f, Math.Max(1f, BoxX + BoxW - x));
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            uint fill = Focused && SolidFocus ? 0u : on ? Th.Primary : idle;
            SolidInk(Th.Ink, icon, regular, heavy);
            if (fill >> 24 == 0) bg.Hide();
            else
            {
                bg.Show();
                if (fill != tint) { tint = fill; Basics.Tint(bg, fill); }
            }
            bool b = on || bold || Focused;
            var shown = b || regular == null ? heavy : regular;
            var hidden = shown == heavy ? regular : heavy;
            shown.Show();
            hidden?.Hide();
        }
    }

    /// <summary>
    /// "Alle Geräte"'s columns (07; Android's DeviceBoard): four columns of <see cref="Rows"/> rows from y 338 (66 px, 76
    /// apart), the heading (section, bold) at 310 with "N an" / "alles aus" (caption, muted) at the column's right end. More
    /// groups than four: the window of columns moves by one when the focus leaves the fourth (or the first) to the side; a
    /// group longer than <see cref="Rows"/> scrolls by whole rows with the focus. Keys inside are explicit
    /// (<see cref="IFocusMover"/>): Up/Down in the column, Left/Right to the same row of the next column, Up from the first
    /// row to [up].
    ///
    /// Tizen (S3's label budget: at most two label layouts in a key's frame): the rows are fixed views that change places
    /// instead of all being bound anew. A column that scrolls by one moves its rows by one slot and binds only the row that
    /// came in (two texts); when the window moves, the columns change places and the column that came in binds the focused
    /// row at once (two texts), its heading and its other rows one per 40 ms tick of the board's own ticker (hidden until
    /// bound; a row the focus reaches first is bound then). Measured in the preview: two texts or fewer in every key's frame.
    /// New groups (sort, filter, the first data, „Alle Geräte“ shown) bind the row the focus takes at once and every other
    /// row and heading on the ticker too (32 rows were 64 texts in the key's frame); a refresh of the same board binds in
    /// place (a text that did not change is not set again).
    /// </summary>
    sealed class DeviceBoard : FixedLayer, IFocusMover
    {
        /// <summary>Rows a column shows (07: 338 + 8 × 76 ends above the hint line at 1000).</summary>
        public const int Rows = 8;
        const int Columns = 4, TickMs = 40;

        sealed class Column
        {
            public BaselineText Title, Count;
            /// <summary>The row views in slot order (they change places when the column scrolls).</summary>
            public readonly List<DeviceRow> Rows = new List<DeviceRow>(DeviceBoard.Rows);
            /// <summary>The group it shows (−1 none) and its first row.</summary>
            public int Group = -1, Top;
            /// <summary>Its heading waits for the ticker (the column came in with the window; hidden until bound).</summary>
            public bool HeadPending;
        }

        readonly Theme th;
        readonly Action<DeviceRow, HomeBoard.Device> bindRow;
        readonly Func<HomeBoard.Group, int> countOn;
        readonly Func<IFocusItem, IFocusItem> up;
        readonly Action<string> onOpen;
        /// <summary>Row views made so far (<see cref="Grow"/>).</summary>
        int made;
        /// <summary>The columns in slot order (they change places when the window moves).</summary>
        readonly List<Column> cols = new List<Column>(Columns);
        /// <summary>Rows waiting for the ticker (hidden until bound).</summary>
        readonly HashSet<DeviceRow> pending = new HashSet<DeviceRow>();
        readonly float colW;
        IReadOnlyList<HomeBoard.Group> groups = new HomeBoard.Group[0];
        /// <summary>The group the first column shows.</summary>
        int first;
        Timer binder;
        /// <summary>Texts set in key frames (scrolls, window moves) and on the ticker (S3's measure).</summary>
        public int ForcedTexts, DeferredTexts;

        public DeviceBoard(Theme th, Action<DeviceRow, HomeBoard.Device> bindRow, Func<HomeBoard.Group, int> countOn,
            Func<IFocusItem, IFocusItem> up, Action<string> onOpen)
        {
            this.th = th;
            this.bindRow = bindRow;
            this.countOn = countOn;
            this.up = up;
            this.onOpen = onOpen;
            colW = (th.CanvasW * th.Scale - 2 * th.Margin - 3 * th.CardGap) / 4;
            for (int c = 0; c < Columns; c++)
            {
                float x = X(c);
                cols.Add(new Column
                {
                    Title = Text(th.Section, th.Ink, 700, x, th.Px(310f), colW - th.Px(120f)),
                    Count = Text(th.Caption, th.Muted, 400, x + colW, th.Px(310f), th.Px(160f), align: HorizontalAlignment.End),
                });
            }
        }

        /// <summary>
        /// Tizen: one more row view, column by column, false when all are made — the rows come in the Prebuilder's steps
        /// (<see cref="HomePage.GrowAhead"/>; the 32 rows were most of Zuhause's 280–365 ms build on the Q60R, and Übersicht
        /// never shows them); whatever binds or focuses rows first makes the rest (<see cref="Complete"/>).
        /// </summary>
        public bool Grow()
        {
            if (made >= Columns * Rows) return false;
            int c = made / Rows, r = made % Rows;
            var row = new DeviceRow(th);
            row.Ok = () => { if (row.Payload is string id) onOpen(id); };
            cols[c].Rows.Add(Item(row, X(c), RowY(r), colW, th.Px(66f)));
            made++;
            return true;
        }

        void Complete()
        {
            while (Grow()) { }
        }

        float X(int slot) => th.Margin + slot * (colW + th.CardGap);

        float RowY(int slot) => th.Px(338f + slot * 76f);

        public IReadOnlyList<HomeBoard.Group> Groups => groups;

        /// <summary>New columns; [keep]: the window and the columns' scroll stay where they are (clamped), and the focused place.</summary>
        public void SetGroups(IReadOnlyList<HomeBoard.Group> g, bool keep)
        {
            Complete();
            var f = Focused();
            groups = g;
            if (!keep)
            {
                // New columns: the first one's top row (the view's first focus) now, the rest a row a tick.
                first = 0;
                for (int c = 0; c < Columns; c++) Defer(cols[c], c);
                FocusRow(cols[0], 0);
                StartBinder();
            }
            else
            {
                first = Math.Max(0, Math.Min(first, Math.Max(0, g.Count - Columns)));
                for (int c = 0; c < Columns; c++) BindColumn(cols[c], first + c);
            }
            if (f == null) return;
            var to = FocusRow(cols[f.Value.c], f.Value.r) ?? FirstRow();
            if (to != null && Ui.VisibleChain(this)) Basics.RequestFocus(to);
        }

        /// <summary>A device changed: its row where it shows, and its column's count.</summary>
        public void Changed(string id)
        {
            Complete();
            foreach (var col in cols)
            {
                if (col.Group < 0 || col.Group >= groups.Count) continue;
                var g = groups[col.Group];
                int i = IndexOf(g, id);
                if (i < 0) continue;
                BindCount(col, g);
                int r = i - col.Top;
                if (r >= 0 && r < Rows && !pending.Contains(col.Rows[r])) bindRow(col.Rows[r], g.Devices[i]);
            }
        }

        static int IndexOf(HomeBoard.Group g, string id)
        {
            for (int i = 0; i < g.Devices.Count; i++) if (g.Devices[i].Id == id) return i;
            return -1;
        }

        /// <summary>The first column's first row (the view's first focus), if there is one.</summary>
        public FocusItem FirstRow()
        {
            Complete();
            var r = cols[0].Rows[0];
            return r.Visibility ? r : null;
        }

        void BindColumn(Column col, int gi)
        {
            var g = gi >= 0 && gi < groups.Count ? groups[gi] : null;
            col.Group = g == null ? -1 : gi;
            ShowHead(col);
            col.Title.Set(g?.Title ?? "");
            col.Top = Math.Max(0, Math.Min(col.Top, Math.Max(0, (g?.Devices.Count ?? 0) - Rows)));
            if (g == null) col.Count.Set(""); else BindCount(col, g);
            for (int r = 0; r < Rows; r++) BindAt(col, r);
        }

        /// <summary>Row slot [r] of [col]: its device (or nothing: hidden).</summary>
        void BindAt(Column col, int r)
        {
            var row = col.Rows[r];
            pending.Remove(row);
            var g = col.Group >= 0 && col.Group < groups.Count ? groups[col.Group] : null;
            int i = col.Top + r;
            var d = g != null && i < g.Devices.Count ? g.Devices[i] : null;
            row.Payload = d?.Id;
            if (d != null) { bindRow(row, d); row.Show(); } else row.Hide();
        }

        void ShowHead(Column col)
        {
            if (!col.HeadPending) return;
            col.HeadPending = false;
            col.Title.Show();
            col.Count.Show();
        }

        void BindCount(Column col, HomeBoard.Group g)
        {
            int n = countOn(g);
            col.Count.Set(n == 0 ? T("home.col_all_off") : T("home.state.n_on", n));
        }

        /// <summary>The focused row as (column slot, row slot), or null.</summary>
        (int c, int r)? Focused()
        {
            for (int c = 0; c < Columns; c++)
                for (int r = 0; r < Rows; r++)
                    if (cols[c].Rows[r].Focused) return (c, r);
            return null;
        }

        /// <summary>Row [r] of [col] (or its last one), bound now when it waited; null when the column shows nothing.</summary>
        DeviceRow FocusRow(Column col, int r)
        {
            if (col.Group < 0 || col.Group >= groups.Count) return null;
            int n = Math.Min(Rows, groups[col.Group].Devices.Count - col.Top);
            if (n <= 0) return null;
            int k = Math.Max(0, Math.Min(r, n - 1));
            if (pending.Contains(col.Rows[k])) BindAt(col, k);
            return col.Rows[k];
        }

        /// <summary>The column scrolls by one row ([d] +1: the next device comes in at the bottom): the rows change places, one is bound.</summary>
        void Scroll(Column col, int slot, int d)
        {
            col.Top += d;
            DeviceRow moved;
            if (d > 0) { moved = col.Rows[0]; col.Rows.RemoveAt(0); col.Rows.Add(moved); }
            else { moved = col.Rows[Rows - 1]; col.Rows.RemoveAt(Rows - 1); col.Rows.Insert(0, moved); }
            for (int r = 0; r < Rows; r++) Move(col.Rows[r], X(slot), RowY(r));
            BindAt(col, d > 0 ? Rows - 1 : 0);
        }

        /// <summary>
        /// The window moves by one group ([d] +1: the next group comes in at the right): the columns change places, every
        /// column starts at its top (Android), the one that came in binds row [r] now (two texts), its heading and the other
        /// rows on the ticker.
        /// </summary>
        void Shift(int d, int r)
        {
            first += d;
            Column came;
            if (d > 0) { came = cols[0]; cols.RemoveAt(0); cols.Add(came); }
            else { came = cols[Columns - 1]; cols.RemoveAt(Columns - 1); cols.Insert(0, came); }
            for (int c = 0; c < Columns; c++)
            {
                var col = cols[c];
                float x = X(c);
                col.Title.Place(x, th.Px(310f), colW - th.Px(120f));
                col.Count.Place(x + colW, th.Px(310f), th.Px(160f));
                for (int k = 0; k < Rows; k++) Move(col.Rows[k], x, RowY(k));
                if (col != came && col.Top != 0) { col.Top = 0; BindColumn(col, first + c); }
            }
            Defer(came, first + (d > 0 ? Columns - 1 : 0));
            FocusRow(came, r);
            StartBinder();
        }

        /// <summary>[col] shows group [gi] from its top: its heading and rows hidden until the ticker binds them.</summary>
        void Defer(Column col, int gi)
        {
            var g = gi >= 0 && gi < groups.Count ? groups[gi] : null;
            col.Group = g == null ? -1 : gi;
            col.Top = 0;
            col.HeadPending = true;
            col.Title.Hide();
            col.Count.Hide();
            for (int k = 0; k < Rows; k++)
            {
                var row = col.Rows[k];
                if (g != null && k < g.Devices.Count) { pending.Add(row); row.Hide(); }
                else { pending.Remove(row); row.Payload = null; row.Hide(); }
            }
        }

        void StartBinder()
        {
            if (pending.Count == 0 && !cols.Any(c => c.HeadPending)) return;
            if (binder == null)
            {
                binder = new Timer(TickMs);
                binder.Tick += Ui.Tick("device board", Tick);
            }
            if (!binder.IsRunning()) binder.Start();
        }

        /// <summary>One waiting heading, else one waiting row (the leftmost column's top first); false when none waits.</summary>
        bool Tick()
        {
            if (!HasBody()) return false;
            foreach (var col in cols)
            {
                if (!col.HeadPending) continue;
                int t0 = BaselineText.Changes;
                var g = col.Group >= 0 && col.Group < groups.Count ? groups[col.Group] : null;
                col.Title.Set(g?.Title ?? "");
                if (g == null) col.Count.Set(""); else BindCount(col, g);
                ShowHead(col);
                DeferredTexts += BaselineText.Changes - t0;
                return true;
            }
            for (int c = 0; c < Columns; c++)
                for (int r = 0; r < Rows; r++)
                {
                    if (!pending.Contains(cols[c].Rows[r])) continue;
                    int t0 = BaselineText.Changes;
                    BindAt(cols[c], r);
                    DeferredTexts += BaselineText.Changes - t0;
                    return true;
                }
            pending.Clear();
            return false;
        }

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            int t0 = BaselineText.Changes;
            var to = MoveIn(focused, dir);
            int n = BaselineText.Changes - t0;
            if (n > 0)
            {
                ForcedTexts += n;
                Diag.Note($"home board {dir}: {n} texts in the key's frame (forced {ForcedTexts}, deferred {DeferredTexts})");
            }
            return to;
        }

        IFocusItem MoveIn(IFocusItem focused, FocusDir dir)
        {
            var at = Focused();
            if (at == null || !(focused is DeviceRow)) return null;
            int c = at.Value.c, r = at.Value.r;
            var col = cols[c];
            int size = col.Group >= 0 && col.Group < groups.Count ? groups[col.Group].Devices.Count : 0;
            switch (dir)
            {
                case FocusDir.Up:
                    if (r > 0) return FocusRow(col, r - 1) ?? focused;
                    if (col.Top > 0) { Scroll(col, c, -1); return col.Rows[0]; }
                    return up(col.Rows[r]) ?? focused;
                case FocusDir.Down:
                    if (col.Top + r + 1 < size)
                    {
                        if (r + 1 < Rows) return FocusRow(col, r + 1) ?? focused;
                        Scroll(col, c, 1);
                        return col.Rows[Rows - 1];
                    }
                    return focused;
                default:
                    int d = dir == FocusDir.Left ? -1 : 1;
                    int t = c + d;
                    if (t >= 0 && t < Columns && cols[t].Group >= 0) return FocusRow(cols[t], r) ?? focused;
                    // The window moves by one column where there are more groups to that side; at the ends nothing happens.
                    int next = first + d;
                    if ((t < 0 || t >= Columns) && next >= 0 && next + Columns <= groups.Count)
                    {
                        Shift(d, r);
                        return FocusRow(cols[c], r) ?? focused;
                    }
                    return focused;
            }
        }

        public bool Owns(IFocusItem item) => item is DeviceRow row && row.GetParent() == this;
    }
}
