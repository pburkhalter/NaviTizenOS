using System;
using System.Collections.Generic;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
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
    /// (views are kept by the page and reused); only whole rows show (one cut by an edge waits until the list has scrolled
    /// to show it whole: the design shows no cut rows).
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
        /// A child that belongs with the next one (a section heading, Android 10b3712): it shows only while the next one shows
        /// whole, and moving onto that one scrolls it in too. Null: every child on its own.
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
            Cut(scrollY);
        }

        /// <summary>Only whole children show at the scroll position [at]: one cut by an edge (and those after a cut at the bottom) wait.</summary>
        void Cut(int at)
        {
            int top = at, bottom = at + h;
            bool past = false;
            for (int i = 0; i < items.Count; i++)
            {
                var c = items[i];
                float ct = c.PositionY, cb = ct + c.SizeHeight;
                // A heading stays with its first row (Android 10b3712): cut with it, never alone at the bottom.
                if (KeepWithNext?.Invoke(c) == true && i + 1 < items.Count) cb = items[i + 1].PositionY + items[i + 1].SizeHeight;
                bool cutTop = ct < top && cb > top, cutBottom = ct < bottom && cb > bottom;
                if (cutBottom) past = true;
                bool whole = !past && !cutTop && cb > top && ct < bottom;
                c.Opacity = whole || cb <= top ? 1f : 0f;
            }
        }

        /// <summary>Scrolls so [v] lies inside the list (with its rim); the first and last rows scroll all the way.</summary>
        void Reveal(View v)
        {
            if (h <= 0) return;
            int max = Math.Max(0, Content() - h), target = scrollY;
            int top = (int)v.PositionY, bottom = top + (int)v.SizeHeight;
            int k = items.IndexOf(v);
            // A section's first row brings its heading in when both fit (Android 10b3712).
            if (k > 0 && KeepWithNext?.Invoke(items[k - 1]) == true && bottom + Pad - (int)items[k - 1].PositionY <= h) top = (int)items[k - 1].PositionY;
            if (top - Pad < target) target = top - Pad;
            if (bottom + Pad > target + h) target = bottom + Pad - h;
            if (k <= 1) target = 0;
            target = Math.Max(0, Math.Min(max, target));
            if (target == scrollY) return;
            scrollY = target;
            Cut(target);
            if (anim == null) anim = new Animation(180);
            else { anim.Stop(); anim.Clear(); }
            anim.AnimateTo(track, "PositionY", (float)-target, Basics.EaseOut);
            anim.Play();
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
