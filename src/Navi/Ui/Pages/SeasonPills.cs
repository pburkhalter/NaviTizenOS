using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Pages
{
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
            uint c = Focused && SolidFocus ? 0u : chosen ? Th.Chosen : Th.Calm;
            if (c != tint) { tint = c; Basics.Tint(fill, c); }
            if (SolidFocus) { uint ink = Focused ? FocusedInk : Th.Ink; label.Color = ink; bold.Color = ink; count.Color = Focused ? FocusedInk : Th.Muted; }
            if (chosen || Focused) { bold.Show(); label.Hide(); } else { label.Show(); bold.Hide(); }
        }
    }

    /// <summary>
    /// A row of pills of their own widths (the seasons, draft b; Android's PillRow), [gap] apart, that scrolls sideways
    /// when they do not fit: all pills exist (a series has a few seasons), Left/Right move by index and the row scrolls so
    /// the focused one shows. The view has the seam's room around the pills. Built ahead with its page, it makes
    /// <see cref="Ahead"/> pills hidden a step each (<see cref="IGrowable"/>), so the seasons' answer only binds them (made
    /// then, three seasons were 21 views and 9 labels in one frame after the episodes' opening).
    /// </summary>
    sealed class PillStrip : View, ISized, IFocusMover, IGrowable
    {
        /// <summary>The pills made ahead: most series have a few seasons; more are made when their answer comes.</summary>
        const int Ahead = 4;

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
            Basics.Defer(this);
        }

        /// <summary>One pill made ahead, hidden (the Prebuilder's grow step).</summary>
        public bool Grow()
        {
            if (cells.Count >= Ahead) return false;
            MakeCell().Hide();
            return true;
        }

        SeasonPill MakeCell()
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
            return c;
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
            while (cells.Count < n) MakeCell();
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
}
