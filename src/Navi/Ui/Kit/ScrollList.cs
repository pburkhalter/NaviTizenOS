using System;
using System.Collections.Generic;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// One line of text in a list slot, on its baseline [Baseline] px below the slot's top (a section heading, a note;
    /// Android's SlotText). Not focusable.
    /// </summary>
    sealed class SlotText : View, ISized
    {
        readonly BaselineText text;
        readonly float inset;
        float baseline;

        public SlotText(float size, uint color, int weight, float baseline, float inset = 0f)
        {
            Ui.TopLeftPlaced(this);
            this.baseline = baseline;
            this.inset = inset;
            text = new BaselineText(size, color, weight);
            Add(text);
        }

        public string Text { get => text.Shown; set => text.Set(value); }

        public float Baseline
        {
            get => baseline;
            set { if (value == baseline) return; baseline = value; Place(); }
        }

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            Place();
        }

        void Place() => text.Place(inset, baseline, Math.Max(1f, SizeWidth - inset));
    }

    /// <summary>
    /// A short list of rows and headings that scrolls with the focus (settings categories, search results, accounts;
    /// Android's ScrollList): each child has its slot (the row's height plus the gap); the list scrolls only as far as
    /// the focused row needs (one animated track, no re-layout). Up/Down go to the previous/next focusable child in order,
    /// never geometrically; Left/Right leave the list by the screen's search. Children are given with <see cref="Set"/>
    /// (views are kept by the page and reused); a row cut by an edge fades out there (<see cref="EdgeFade"/>, owner
    /// 2026-12-05: the one fade of every overflowing surface, Android c1b9661; on Tizen the cut row fades as a whole).
    /// </summary>
    sealed class ScrollList : View, IFocusMover, ISized
    {
        readonly View track;
        readonly List<View> items = new List<View>();
        readonly List<int> slots = new List<int>();
        readonly HashSet<View> watched = new HashSet<View>();
        Animation anim;
        int scrollY, w, h;
        /// <summary>Room above the first slot for the focused row's rim.</summary>
        public int Pad { get; set; }

        /// <summary>
        /// A child that belongs with the next one (a section heading, Android 10b3712): it waits while the next one lies
        /// wholly below the bottom edge (no heading alone at the list's end), and moving onto that one scrolls it in too.
        /// Null: every child on its own.
        /// </summary>
        public Func<View, bool> KeepWithNext { get; set; }

        public ScrollList()
        {
            Ui.TopLeftPlaced(this);
            ClippingMode = ClippingModeType.ClipToBoundingBox;
            track = Basics.Placed(new View());
            Add(track);
        }

        public void SetSize(int w, int h)
        {
            this.w = w;
            this.h = h;
            Size2D = new Size2D(w, h);
            track.Size2D = new Size2D(w, Math.Max(h, Content()));
            Layout();
        }

        /// <summary>
        /// The children and their slot heights (px); keeps the scroll position when [keepScroll]. Children that stay are
        /// only put in their new order, never removed: a focused row keeps its focus.
        /// </summary>
        public void Set(IList<(View view, int slot)> list, bool keepScroll = false)
        {
            var next = new HashSet<View>();
            foreach (var (v, _) in list) next.Add(v);
            foreach (var v in items) if (!next.Contains(v)) track.Remove(v);
            items.Clear();
            slots.Clear();
            foreach (var (v, slot) in list)
            {
                if (v.GetParent() != track) { (v.GetParent() as View)?.Remove(v); Ui.TopLeftPlaced(v); track.Add(v); }
                items.Add(v);
                slots.Add(slot);
                if (v is FocusItem ci && watched.Add(v)) ci.FocusChanged += (item, has) => { if (has && items.Contains(item)) Reveal(item); };
            }
            if (!keepScroll) { anim?.Stop(); scrollY = 0; track.PositionY = 0; }
            track.Size2D = new Size2D(w, Math.Max(h, Content()));
            Layout();
        }

        int Content()
        {
            int s = 0;
            foreach (var x in slots) s += x;
            return s + 2 * Pad;
        }

        void Layout()
        {
            int y = Pad;
            for (int i = 0; i < items.Count; i++)
            {
                var c = items[i];
                c.Position2D = new Position2D(0, y);
                // A child without a size of its own takes the list's width and its slot (a heading); rows bring theirs.
                if (c is FocusItem ci) { if (ci.ViewW == 0) ci.SetSize(w, slots[i]); }
                else if (c is ISized s) { if (c.SizeWidth <= 0) s.SetSize(w, slots[i]); }
                y += slots[i];
            }
            scrollY = Math.Max(0, Math.Min(scrollY, Math.Max(0, Content() - h)));
            track.PositionY = -scrollY;
            Cut(scrollY, null);
        }

        /// <summary>
        /// The fade at the scroll position [at] (<see cref="EdgeFade"/>): a row cut by the bottom edge, or by the top one
        /// once scrolled, takes the fade's opacity as a whole; a heading whose first row lies wholly below the bottom edge
        /// waits with it (the line ends above the heading, Android's dispatchDraw). [a]: animated with the scroll.
        /// </summary>
        void Cut(int at, Animation a)
        {
            float bottom = at + h;
            for (int i = 0; i + 1 < items.Count; i++)
            {
                var c = items[i];
                if (c.PositionY < bottom && KeepWithNext?.Invoke(c) == true && items[i + 1].PositionY >= bottom) { bottom = c.PositionY; break; }
            }
            var th = Navi.Core.Theming.Theme.Current;
            float lt = th.Px(EdgeFade.Top), lb = th.Px(EdgeFade.Bottom);
            foreach (var c in items)
            {
                float pad = c is FocusItem fi ? fi.Pad : 0f, top = c.PositionY + pad, end = c.PositionY + c.SizeHeight - pad;
                float alpha = c.PositionY >= bottom ? 0f : end <= top ? 1f : EdgeFade.Alpha(top, end, at, bottom, at > 0, lt, lb);
                Basics.Fade(c, alpha, a);
            }
        }

        /// <summary>
        /// Scrolls so [v] lies inside the list (with its rim), with what only reads right above it (its section's heading,
        /// System's versions, a note) as far as all fit (Android d24b38f: rows the focus never reaches stayed hidden once
        /// scrolled away); the first rows scroll to the top, the last focusable one as far down as it stays whole (the
        /// notes after it show).
        /// </summary>
        void Reveal(View v)
        {
            if (h <= 0) return;
            int max = Math.Max(0, Content() - h), target = scrollY;
            int bottom = (int)v.PositionY + (int)v.SizeHeight;
            int k = items.IndexOf(v), i = k;
            while (i > 0 && !Takes(items[i - 1]) && bottom + Pad - (int)items[i - 1].PositionY <= h) i--;
            int top = (int)items[Math.Max(0, i)].PositionY;
            if (top - Pad < target) target = top - Pad;
            if (bottom + Pad > target + h) target = bottom + Pad - h;
            if (k <= 1) target = 0;
            else if (!FocusableAfter(k)) target = Math.Min(max, top - Pad);
            ScrollTo(Math.Max(0, Math.Min(max, target)));
        }

        /// <summary>Scrolls to [target] (animated, the fade with it).</summary>
        void ScrollTo(int target)
        {
            if (target == scrollY) return;
            scrollY = target;
            if (anim == null) anim = new Animation(180);
            else { anim.Stop(); anim.Clear(); }
            anim.AnimateTo(track, "PositionY", (float)-target, Basics.EaseOut);
            Cut(target, anim);
            anim.Play();
        }

        bool FocusableAfter(int k)
        {
            for (int j = k + 1; j < items.Count; j++) if (Takes(items[j])) return true;
            return false;
        }

        /// <summary>Up/Down: the previous/next focusable child in order (Up from the first leaves, Down from the last stays).</summary>
        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            int k = items.IndexOf(focused.View);
            if (k < 0 || dir == FocusDir.Left || dir == FocusDir.Right) return null;
            if (dir == FocusDir.Down)
            {
                for (int i = k + 1; i < items.Count; i++) if (Takes(items[i])) return (IFocusItem)items[i];
                return focused;
            }
            for (int i = k - 1; i >= 0; i--) if (Takes(items[i])) return (IFocusItem)items[i];
            // Tizen: what only reads above the first focusable row (System's versions: on Tizen its Navi section has no
            // row to focus) may not fit with it; Up scrolls the list to its top first, the next Up leaves.
            if (scrollY > 0) { ScrollTo(0); return focused; }
            return null;
        }

        public bool Owns(IFocusItem item) => items.Contains(item.View);

        static bool Takes(View v) => v is FocusItem ci && ci.CanFocus && ci.Visibility;

        /// <summary>The first focusable row.</summary>
        public FocusItem First()
        {
            foreach (var v in items) if (Takes(v)) return (FocusItem)v;
            return null;
        }

        public IReadOnlyList<View> Items => items;
    }
}
