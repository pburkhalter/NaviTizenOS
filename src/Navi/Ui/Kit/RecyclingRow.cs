using System;
using System.Collections.Generic;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// One row of cards that scrolls sideways when it has more than fit (a library row with more than five cards; Android's
    /// RecyclingRow): fixed cells of [cellW] × [cellH], [gap] apart; only the cells on screen plus a spare on each side
    /// exist. The focus moves by index and the row scrolls only when the focused card would leave it (one animated track:
    /// no layout of the cards). A card that a scroll makes visible unbound is bound at once (counted in
    /// <see cref="ForcedTexts"/>); new data, a <see cref="Rebind"/> and the spares on the row's own 40 ms ticker, the
    /// current card at once (S3's budget, as <see cref="RecyclingGrid{C}"/>; built ahead its pool grows a card per
    /// <see cref="Grow"/> step). Cards
    /// outside the visible window are not focusable, so the screen's search from outside (Up/Down) never lands on one off
    /// screen. The view is as wide as the content plus the rim's room on both sides, so the focus rim stays inside it.
    /// </summary>
    sealed class RecyclingRow<C> : View, IRecycling, IFocusMover, ISized, IGrowable where C : FocusItem
    {
        const int ScrollMs = 180, TickMs = 40;
        readonly float cellW, cellH, gap;
        readonly Func<C> make;
        readonly Action<C, int> bind;
        readonly View track;
        public int Count { get; private set; }
        public int FocusIndex { get; private set; }
        /// <summary>The focused index changed.</summary>
        public Action<int> OnFocusIndex { get; set; }

        readonly List<C> cells = new List<C>();
        /// <summary>Per cell: the index it shows (−1 none) and whether it is bound to it.</summary>
        readonly Dictionary<C, int> indexOf = new Dictionary<C, int>();
        readonly HashSet<C> bound = new HashSet<C>();
        /// <summary>Bound but due again (<see cref="Rebind"/>): it shows what it showed until the ticker binds it.</summary>
        readonly HashSet<C> stale = new HashSet<C>();
        /// <summary>Built ahead: the pool is made a card per <see cref="Grow"/> step (the rest at once when data comes first).</summary>
        bool deferred;
        /// <summary>The first visible card (scroll position in cards).</summary>
        int first, scrollFrom;
        int pad, w, h;
        Animation scroll;
        Timer binder;
        Action filled;

        /// <summary>Texts changed in key frames (cards bound at once) and on the ticker (spares).</summary>
        public int ForcedTexts, DeferredTexts;

        public RecyclingRow(float cellW, float cellH, float gap, Func<C> make, Action<C, int> bind)
        {
            this.cellW = cellW;
            this.cellH = cellH;
            this.gap = gap;
            this.make = make;
            this.bind = bind;
            Ui.TopLeftPlaced(this);
            ClippingMode = ClippingModeType.ClipToBoundingBox;
            track = Basics.Placed(new View());
            Add(track);
            deferred = Basics.Defer(this);
        }

        float Pitch => cellW + gap;

        /// <summary>
        /// Room above the cards inside the row (px, Android's inset): a card that rises out of the row (the Apps page's
        /// arranging) stays inside its clip. The view's height includes it.
        /// </summary>
        public int TopRoom
        {
            get => (int)track.PositionY;
            set => track.PositionY = value;
        }

        /// <summary>Cards that fit completely.</summary>
        int Visible => Math.Max(1, (int)((w - 2 * pad + gap) / Pitch));

        /// <summary>
        /// Spare cards after the visible ones (default one; set before the row is sized): a row whose cards draw beyond its
        /// edge (Fokus's episodes, one still wide with the next ones reading on to the right) keeps them bound.
        /// </summary>
        public int Ahead { get; set; } = 1;

        /// <summary>The pool: the visible cards, a spare before them and <see cref="Ahead"/> after them.</summary>
        int PoolSize => Visible + 1 + Math.Max(1, Ahead);

        public void SetSize(int w, int h)
        {
            if (w == this.w && h == this.h) return;
            this.w = w;
            this.h = h;
            Size2D = new Size2D(w, h);
            Fill();
        }

        /// <summary>The pool for the width: cards made where missing (the visible ones and a spare on each side), then placed and bound.</summary>
        void Fill()
        {
            if (w == 0 || deferred) return;
            if (cells.Count == 0) NewCell();
            while (cells.Count < PoolSize) NewCell();
            track.Size2D = new Size2D(w, h);
            first = ClampFirst(first);
            track.PositionX = -(int)(first * Pitch);
            Rebuild(first, first, now: false);
            if (focusPending) { focusPending = false; if (Ui.VisibleChain(this)) FocusCurrent(); }
        }

        /// <summary>
        /// Built ahead: makes one missing card of the pool, false when none was missing (then the pool is laid out); without
        /// a width yet it waits for its first data.
        /// </summary>
        public bool Grow()
        {
            if (!deferred || w == 0) return false;
            if (cells.Count >= PoolSize) { Complete(); return false; }
            NewCell();
            return true;
        }

        /// <summary>Built ahead and data to show: the rest of the pool now.</summary>
        void Need()
        {
            if (deferred && Count > 0) Complete();
        }

        void Complete()
        {
            if (!deferred) return;
            deferred = false;
            Fill();
        }

        void NewCell()
        {
            var c = make();
            if (cells.Count == 0) pad = c.Pad;
            c.FocusChanged += (item, has) =>
            {
                if (has && indexOf.TryGetValue((C)item, out int i) && i >= 0) { FocusIndex = i; OnFocusIndex?.Invoke(i); }
            };
            c.SetSize((int)cellW + 2 * c.Pad, (int)cellH + 2 * c.Pad);
            c.Hide();
            c.CanFocus = false;
            cells.Add(c);
            indexOf[c] = -1;
            track.Add(c);
        }

        /// <summary>New data: [n] items (the focus index stays when it still exists).</summary>
        public void SetCount(int n, bool keepFocus = true)
        {
            int was = Count;
            Count = n;
            if (!keepFocus) { FocusIndex = 0; first = 0; }
            FocusIndex = Math.Max(0, Math.Min(FocusIndex, Math.Max(0, n - 1)));
            Need();
            if (was == 0 && n > 0 && filled != null) { var a = filled; filled = null; a(); }
            if (w == 0 || cells.Count == 0) return;
            first = ClampFirst(first);
            StopScroll();
            track.PositionX = -(int)(first * Pitch);
            foreach (var c in cells) { indexOf[c] = -1; bound.Remove(c); stale.Remove(c); }
            Rebuild(first, first, now: false);
        }

        public void WhenFilled(Action action) => filled = action;

        /// <summary>Binds the cells again (their data changed, pictures dropped): on the ticker, the visible ones first; until then each shows what it showed.</summary>
        public void Rebind()
        {
            Need();
            stale.UnionWith(bound);
            StartBinder();
        }

        public void RestorePictures()
        {
            bool any = false;
            foreach (var c in bound) if (c.PicturesDropped && stale.Add(c)) any = true;
            if (any) StartBinder();
        }

        public FocusItem CellFor(int index) => Cell(index);

        C Cell(int index)
        {
            if (index < 0 || index >= Count) return null;
            foreach (var c in cells) if (indexOf[c] == index && bound.Contains(c)) return c;
            return null;
        }

        public bool Ready() => Count > 0 && Cell(FocusIndex) != null;

        public void ToStart()
        {
            FocusIndex = 0;
            if (Count > 0 && w > 0 && cells.Count > 0) Reveal(0, animate: true);
        }

        /// <summary>Focuses [index] (scrolled into view at once); before the row has its cells the request waits for them.</summary>
        public bool FocusCurrent(int index = -1)
        {
            if (Count == 0) return false;
            FocusIndex = Math.Max(0, Math.Min(Count - 1, index < 0 ? FocusIndex : index));
            if (!Ui.VisibleChain(this)) return false;
            Need();
            if (cells.Count == 0 || w == 0) { focusPending = true; return true; }
            Reveal(FocusIndex, animate: false);
            BindCurrent();
            var c = Cell(FocusIndex);
            if (c == null) return false;
            c.CanFocus = true;
            return Basics.RequestFocus(c);
        }

        bool focusPending;

        int ClampFirst(int f) => Math.Max(0, Math.Min(f, Math.Max(0, Count - Visible)));

        /// <summary>
        /// Cells for the cards visible from [to] (first), those still on screen from [from] (while scrolling) and the spares;
        /// [now] (a scroll): the visible ones unbound are bound now, else only the current card; the others on the ticker.
        /// </summary>
        void Rebuild(int from, int to, bool now)
        {
            int vis = Visible, lo = Math.Min(from, to), hi = Math.Max(from, to) + vis - 1;
            var wanted = new List<int>(cells.Count);
            for (int i = to; i < to + vis; i++) wanted.Add(i);
            for (int i = lo; i <= hi; i++) if ((i < to || i >= to + vis) && !wanted.Contains(i)) wanted.Add(i);
            if (to - 1 >= 0 && !wanted.Contains(to - 1)) wanted.Add(to - 1);
            for (int a = 0; a < Math.Max(1, Ahead); a++) if (!wanted.Contains(to + vis + a)) wanted.Add(to + vis + a);
            wanted.RemoveAll(i => i < 0 || i >= Count);
            if (wanted.Count > cells.Count) wanted.RemoveRange(cells.Count, wanted.Count - cells.Count);
            var shown = new HashSet<int>();
            var free = new List<C>();
            foreach (var c in cells)
            {
                int i = indexOf[c];
                if (i >= 0 && wanted.Contains(i) && shown.Add(i)) continue;
                free.Add(c);
            }
            foreach (int i in wanted)
            {
                if (shown.Contains(i) || free.Count == 0) continue;
                var c = free[0];
                free.RemoveAt(0);
                indexOf[c] = i;
                bound.Remove(c);
                stale.Remove(c);
                c.Position2D = new Position2D((int)(i * Pitch), 0);
                c.Hide();
            }
            foreach (var c in free) { indexOf[c] = -1; bound.Remove(c); stale.Remove(c); c.Hide(); }
            if (now) BindVisible(); else BindCurrent();
            Reachable();
            StartBinder();
        }

        /// <summary>Cards in the visible window that are not bound yet: now (a scroll shows them).</summary>
        void BindVisible()
        {
            int vis = Visible;
            foreach (var c in cells)
            {
                int i = indexOf[c];
                if (i < first || i >= first + vis || bound.Contains(c)) continue;
                int t0 = BaselineText.Changes;
                BindCell(c, i);
                ForcedTexts += BaselineText.Changes - t0;
            }
        }

        /// <summary>The current card, when it has a cell and is not bound: now (it takes the focus).</summary>
        void BindCurrent()
        {
            foreach (var c in cells)
            {
                if (indexOf[c] != FocusIndex || bound.Contains(c) || Count == 0) continue;
                int t0 = BaselineText.Changes;
                BindCell(c, FocusIndex);
                ForcedTexts += BaselineText.Changes - t0;
            }
        }

        /// <summary>Only bound cards in the visible window take the focus from outside.</summary>
        void Reachable()
        {
            int vis = Visible;
            foreach (var c in cells)
            {
                int i = indexOf[c];
                c.CanFocus = i >= first && i < first + vis && i < Count && bound.Contains(c);
            }
        }

        /// <summary>The page's bind for one cell under the guard: a cell whose data fails stays as it was, the others go on.</summary>
        void Bind(C c, int i)
        {
            c.PicturesDropped = false; // bound anew: the page's bind asks for its pictures
            try { bind(c, i); }
            catch (Exception e) { Ui.Fail(Navi.Core.Util.UiGuard.Name(bind), e); }
        }

        void BindCell(C c, int i)
        {
            if (i < Count) { Bind(c, i); c.Show(); App.Live?.DescriptionChanged(c); } else c.Hide(); // a focused cell's new label: the API's state
            bound.Add(c);
            stale.Remove(c);
            c.CanFocus = i >= first && i < first + Visible && i < Count;
        }

        void StartBinder()
        {
            bool any = false;
            foreach (var c in cells) if (indexOf[c] >= 0 && (!bound.Contains(c) || stale.Contains(c))) { any = true; break; }
            if (!any) return;
            if (binder == null)
            {
                binder = new Timer(TickMs);
                binder.Tick += Ui.Tick(bind, Tick);
            }
            if (!binder.IsRunning()) binder.Start();
        }

        bool Scrolling => scroll != null && scroll.State == Animation.States.Playing;

        /// <summary>
        /// One due card per tick: the visible ones first (unbound before stale, left to right), then the spare in the last
        /// scroll's direction; also while the row scrolls (as the grid's).
        /// </summary>
        bool Tick()
        {
            if (!this.HasBody()) return false; // the view left for good (a spare dropped, a view popped)
            C best = null;
            int bestCost = int.MaxValue, vis = Visible;
            foreach (var c in cells)
            {
                int i = indexOf[c];
                if (i < 0 || bound.Contains(c) && !stale.Contains(c)) continue;
                bool visible = i >= first && i < first + vis;
                int away = visible ? 0 : i >= first + vis ? (i - first - vis + 1) * (lastDir > 0 ? 1 : 2) : (first - i) * (lastDir < 0 ? 1 : 2);
                int cost = ((away * 2 + (bound.Contains(c) ? 1 : 0)) * 64) + (visible ? i - first : 0);
                if (cost < bestCost) { best = c; bestCost = cost; }
            }
            if (best == null) return false;
            int t0 = BaselineText.Changes;
            BindCell(best, indexOf[best]);
            DeferredTexts += BaselineText.Changes - t0;
            return true;
        }

        int lastDir = 1;

        void StopScroll()
        {
            if (scroll != null) { scroll.Stop(); scroll.Clear(); }
        }

        /// <summary>Scrolls so card [i] is completely visible (only as far as needed).</summary>
        void Reveal(int i, bool animate)
        {
            int f = ClampFirst(i < first ? i : i > first + Visible - 1 ? i - Visible + 1 : first);
            bool moving = Scrolling;
            if (f == first && !moving) return;
            if (f != first) lastDir = f > first ? 1 : -1;
            int old = moving ? Math.Min(first, scrollFrom) : first;
            scrollFrom = old;
            first = f;
            Rebuild(old, f, now: true);
            float to = -(int)(f * Pitch);
            StopScroll();
            if (!animate || track.PositionX == to) { track.PositionX = to; return; }
            if (scroll == null) scroll = new Animation(ScrollMs);
            scroll.AnimateTo(track, "PositionX", to, Basics.EaseOut);
            scroll.Play();
        }

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            int i = focused is C c && c.GetParent() == track && indexOf.TryGetValue(c, out int k) ? k : -1;
            if (i < 0) return null;
            int target = dir == FocusDir.Left ? (i > 0 ? i - 1 : -1) : dir == FocusDir.Right ? (i + 1 < Count ? i + 1 : -2) : -1;
            if (target == -2) return focused; // the last card: stay
            if (target < 0) return null;
            Reveal(target, animate: true);
            var t = Cell(target);
            if (t == null) return focused;
            t.CanFocus = true;
            return t;
        }

        public bool Owns(IFocusItem item) => item is C c && c.GetParent() == track;
    }
}
