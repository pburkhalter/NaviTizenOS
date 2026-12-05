using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Pages
{
    /// <summary>
    /// Rows of a details page under its head (owner 2026-11-29, drafts e5/e6: Extras, Besetzung, Ähnliche Filme; Android's
    /// Shelves.kt), from a first title, each <see cref="Row.Pitch"/> (300) above the next, in a <see cref="ScrollLayer"/>
    /// that follows the focus like Für dich (a5/a6): in a lower row it shows that row and up to two above it from y 190, and
    /// [onScrolled] lets the page hide its head. Each row is a title, its content (a recycling row) 28 below the title,
    /// optionally a link at the title's right („Alle ansehen ›“).
    /// </summary>
    sealed class Shelves
    {
        public const float Pitch = 300f;
        /// <summary>A row's content lies this far under its title's baseline.</summary>
        public const float ContentGap = 28f;
        /// <summary>Scrolled (a5/a6): the first row shown has its title here.</summary>
        public const float ScrolledTitle = 190f;
        /// <summary>Scrolled, nothing draws above this line (under the header's „‹ Zurück“ and tools).</summary>
        public const float Clip = 120f;

        public sealed class Row
        {
            public readonly BaselineText Title;
            /// <summary>A recycling row (its cells take the focus).</summary>
            public readonly View Content;
            public readonly FocusItem Link;
            public readonly float RowPitch;
            internal float Top = float.NaN;

            public Row(BaselineText title, View content, FocusItem link = null, float pitch = Pitch)
            {
                Title = title; Content = content; Link = link; RowPitch = pitch;
            }

            public IRecycling Cells => (IRecycling)Content;
            internal bool Owns(IFocusItem f) => f != null && (((IFocusMover)Content).Owns(f) || f == Link);
        }

        readonly ScrollLayer layer;
        readonly Theme th;
        readonly Func<IFocusItem> focused;
        readonly Action<bool> onScrolled;

        /// <summary>[focused]: the focus now (the page's host).</summary>
        public Shelves(ScrollLayer layer, Theme th, Func<IFocusItem> focused, Action<bool> onScrolled)
        {
            this.layer = layer;
            this.th = th;
            this.focused = focused;
            this.onScrolled = onScrolled;
        }

        /// <summary>The rows placed now, in order.</summary>
        public List<Row> Shown { get; private set; } = new List<Row>();
        public bool Scrolled { get; private set; }

        /// <summary>Places [rows] from [firstTitle] (design px); a row moves only when its place changed. Hidden rows go.</summary>
        public void Place(IReadOnlyList<Row> all, IReadOnlyList<Row> rows, float firstTitle)
        {
            Shown = rows.ToList();
            float y = firstTitle;
            int pad = Basics.RimPad(th);
            foreach (var r in all)
            {
                int k = Shown.IndexOf(r);
                bool v = k >= 0;
                if (r.Title.Visibility != v)
                {
                    foreach (var view in new View[] { r.Title, r.Content, r.Link }) { if (view == null) continue; if (v) view.Show(); else view.Hide(); }
                }
                if (!v) continue;
                float at = y;
                y += r.RowPitch;
                if (at == r.Top) continue;
                r.Top = at;
                r.Title.Place(th.Margin, th.Px(at), r.Title.Width);
                r.Content.Position2D = new Position2D((int)r.Content.PositionX, (int)(th.Px(at + ContentGap) - pad));
                if (r.Link != null) layer.Move(r.Link, r.Link.PositionX + r.Link.Pad, th.Px(at - 27f));
            }
            if (!HasFocus()) Scroll(0);
            layer.Refade();
        }

        /// <summary>The row [f] (a cell of its content, or its link) belongs to, or null.</summary>
        public Row RowOf(IFocusItem f) => Shown.FirstOrDefault(r => r.Owns(f));

        /// <summary>The layer follows the focus [f]: above the rows or in the first one it rests at the top.</summary>
        public void Follow(IFocusItem f)
        {
            if (f == null || !Mine(f)) return;
            var row = RowOf(f);
            int k = row == null ? 0 : Shown.IndexOf(row);
            if (k <= 0) { Scroll(0); return; }
            Scroll((int)th.Px(Shown[Math.Max(0, k - 2)].Top - ScrolledTitle));
        }

        /// <summary>Up from [r]: the row above (true), false for the first row (the page decides).</summary>
        public bool Up(Row r)
        {
            int k = Shown.IndexOf(r);
            return k > 0 && Shown[k - 1].Cells.FocusCurrent();
        }

        /// <summary>Down from [r]: the row below; the last row keeps the focus.</summary>
        public bool Down(Row r)
        {
            int k = Shown.IndexOf(r);
            return k + 1 >= Shown.Count || Shown[k + 1].Cells.FocusCurrent();
        }

        /// <summary>Back to the top (Back from a lower row, a new item).</summary>
        public void Top()
        {
            foreach (var r in Shown) r.Cells.ToStart();
            Scroll(0);
        }

        void Scroll(int y)
        {
            layer.To(y, Ui.VisibleChain(layer));
            bool now = y > 0;
            if (now == Scrolled) return;
            Scrolled = now;
            onScrolled(now);
        }

        bool HasFocus() => focused() is IFocusItem f && Mine(f);

        bool Mine(IFocusItem f)
        {
            for (var v = f.View; v != null; v = v.GetParent() as View) if (v == layer) return true;
            return false;
        }
    }
}
