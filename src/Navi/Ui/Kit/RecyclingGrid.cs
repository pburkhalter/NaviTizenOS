using System;
using System.Collections.Generic;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// A grid for long lists (all movies, episodes …; Android's RecyclingGrid, docs/design.md → Efficiency 2): fixed cells
    /// of [cellW] × [cellH] in [columns] columns, [gapX] apart, rows [pitchY] apart. Only the rows on screen plus two spare
    /// rows exist (one above, one below; Android keeps one below: spike S3 measured 14 texts in a key's frame with one);
    /// scrolling hands a pool row that left the picture to the row now needed. A scroll moves one track (one animation, no
    /// re-layout of the cells).
    ///
    /// Binding is where Tizen differs (S3's label budget): a row that a scroll makes visible unbound is bound at once (its
    /// texts land in the key's frame, counted in <see cref="ForcedTexts"/>); everything else is bound later, one cell per
    /// tick of the grid's own 40 ms ticker (not Ui.Later, which waits for the fairy's calm: up to 1.2 s a cell while she
    /// does her tricks): new data (<see cref="SetCount"/>: the current cell at once, it takes the focus; the others shown
    /// as they are bound, the visible rows first) and a <see cref="Rebind"/> (the cells keep showing what they show until
    /// each is bound again), then the spare rows, the one in the scroll's direction first. A data answer or the first
    /// opening of a view thus never binds a screen of cells in one frame (an overview's 14 posters: 40–80 texts).
    ///
    /// Built ahead (<see cref="Basics.BuildingAhead"/>: a view made in the Prebuilder's idle steps) the pool waits: one cell
    /// per <see cref="Grow"/> step, the rest at once when data comes first.
    ///
    /// Focus: the D-pad moves by index (<see cref="Move"/>, never geometrically into a row that is not on screen); the grid
    /// scrolls only when the focused row would leave the visible rows. Leaving the grid (Up from the first row, Left from
    /// the first column, Right from the last, Down from the last row stays) is the screen's search. <see cref="FocusIndex"/>
    /// survives everything, so Back restores the same item (<see cref="FocusCurrent"/>).
    /// </summary>
    sealed class RecyclingGrid<C> : View, IRecycling, IFocusMover, ISized, IGrowable where C : FocusItem
    {
        const int ScrollMs = 180, TickMs = 40;
        readonly Func<C> make;
        readonly Action<C, int> bind;
        readonly View track;
        public int Columns { get; private set; }
        public float CellW { get; private set; }
        public float CellH { get; private set; }
        float gapX, pitchY;
        int peek;
        public int Count { get; private set; }
        public int FocusIndex { get; private set; }
        /// <summary>The focused index changed (the episodes page shows the focused episode).</summary>
        public Action<int> OnFocusIndex { get; set; }

        readonly List<C> cells = new List<C>();
        /// <summary>Per pool row (a group of [Columns] cells): the data row it shows (−1 none), how many of its cells are bound.</summary>
        readonly List<int> rowOf = new List<int>();
        /// <summary>Per cell: bound to the index its pool row shows; bound but due again (<see cref="Rebind"/>).</summary>
        readonly List<bool> bound = new List<bool>(), stale = new List<bool>();
        /// <summary>Built ahead: the pool is made a cell per <see cref="Grow"/> step (the rest at once when data comes first).</summary>
        bool deferred;
        readonly Dictionary<C, int> slot = new Dictionary<C, int>();
        /// <summary>The first visible row (scroll position in rows).</summary>
        int top;
        /// <summary>After a <see cref="Reshape"/>: the row to keep in view once the new size is known; −1 when the person scrolled since.</summary>
        int pinRow = -1;
        int pad, w, h;
        Animation scroll;
        /// <summary>The top row before the scroll under way (its rows are still on screen until it ends).</summary>
        int scrollFrom;
        Timer binder;
        Action filled;

        /// <summary>Texts changed in key frames (rows bound at once) and on the ticker (spare rows); rows bound each way.</summary>
        public int ForcedTexts, DeferredTexts, ForcedRows, DeferredRows;

        public RecyclingGrid(int columns, float cellW, float cellH, float gapX, float pitchY, Func<C> make, Action<C, int> bind)
        {
            Columns = columns;
            CellW = cellW;
            CellH = cellH;
            this.gapX = gapX;
            this.pitchY = pitchY;
            this.make = make;
            this.bind = bind;
            Ui.TopLeftPlaced(this);
            // The cells' focus rim draws into the pad around them; the grid clips at its own bounds (pad included): a scissor.
            ClippingMode = ClippingModeType.ClipToBoundingBox;
            track = Basics.Placed(new View());
            Add(track);
            deferred = Basics.Defer(this);
        }

        /// <summary>
        /// Px at the grid's bottom where rows are seen but never focused: the overview grids reach the screen's edge like
        /// the design's views (the next row peeks in under the content's bottom); the focus scrolls such a row up first.
        /// </summary>
        public int Peek
        {
            get => peek;
            set { if (value == peek) return; peek = value; if (h > 0) Fill(); }
        }

        int Rows => (Count + Columns - 1) / Columns;
        int Groups => cells.Count / Columns;

        /// <summary>
        /// Rows that fit completely. The view's height is whole pixels while rows may not be (253.75 px cards): the height
        /// cut to an int must not lose the last row (one pixel of slack).
        /// </summary>
        int FullRows => Math.Max(1, (int)((h - peek - 2 * pad - CellH + 1) / pitchY) + 1);

        /// <summary>Rows on screen: the full ones, the one partly under them, and those in the peek band.</summary>
        int ShownRows => Math.Max(FullRows + 1, (int)Math.Ceiling((h - pad) / pitchY));

        public void SetSize(int w, int h)
        {
            if (w == this.w && h == this.h) return;
            this.w = w;
            this.h = h;
            Size2D = new Size2D(w, h);
            if (h > 0) Fill();
        }

        /// <summary>New data: [n] items; keeps the focus index when it still exists, else the last one.</summary>
        public void SetCount(int n, bool keepFocus = true)
        {
            int was = Count;
            Count = n;
            pinRow = -1;
            if (!keepFocus) FocusIndex = 0;
            FocusIndex = Math.Max(0, Math.Min(FocusIndex, Math.Max(0, n - 1)));
            Need();
            if (was == 0 && n > 0 && filled != null) { var a = filled; filled = null; a(); }
            if (h == 0 || cells.Count == 0) return;
            top = ClampTop(top);
            StopScroll();
            track.PositionY = -(int)(top * pitchY);
            for (int g = 0; g < rowOf.Count; g++) rowOf[g] = -1; // everything is bound anew for the new data
            Rebuild(top, top, now: false);
        }

        public void WhenFilled(Action action) => filled = action;

        /// <summary>
        /// Binds the cells again (data for their indexes arrived, pictures dropped): on the ticker, the rows on screen first;
        /// until then each cell shows what it showed.
        /// </summary>
        public void Rebind()
        {
            Need();
            for (int k = 0; k < cells.Count; k++) if (bound[k]) stale[k] = true;
            StartBinder();
        }

        public FocusItem CellFor(int index) => Cell(index);

        C Cell(int index)
        {
            if (index < 0 || index >= Count) return null;
            int r = index / Columns;
            for (int g = 0; g < Groups; g++)
                if (rowOf[g] == r && bound[g * Columns + index % Columns]) return cells[g * Columns + index % Columns];
            return null;
        }

        public bool Ready() => Count > 0 && Cell(FocusIndex) != null;

        /// <summary>
        /// Focuses [index] (scrolled into view at once): restoring the focus after Back, the first item on entry. Before the
        /// grid has its cells the request waits for them.
        /// </summary>
        public bool FocusCurrent(int index = -1)
        {
            if (Count == 0) return false;
            FocusIndex = Math.Max(0, Math.Min(Count - 1, index < 0 ? FocusIndex : index));
            if (!Ui.VisibleChain(this)) return false;
            Need();
            if (cells.Count == 0 || h == 0) { focusPending = true; return true; }
            Reveal(FocusIndex / Columns, animate: false);
            BindCurrent();
            var c = Cell(FocusIndex);
            return c != null && Basics.RequestFocus(c);
        }

        bool focusPending;

        /// <summary>
        /// Makes [index] the current item without the focus (the A–Z bar jumped there; the focus comes with
        /// <see cref="FocusCurrent"/>): its row scrolls to the top, as far as the grid scrolls.
        /// </summary>
        public void MoveTo(int index)
        {
            if (Count == 0) return;
            FocusIndex = Math.Max(0, Math.Min(Count - 1, index));
            Need();
            if (h == 0 || cells.Count == 0) return;
            Reveal(FocusIndex / Columns, animate: true, atTop: true);
        }

        public void ToStart() => MoveTo(0);

        /// <summary>
        /// Another shape: [columns] cells of [cellW] × [cellH] a row, [gapX] apart, rows [pitchY] apart (an overview's view
        /// or size changed). The cells are made anew for it ([remake]: even for the same shape, another kind of cell) and
        /// bound again; the focused item stays the current one and in view. The caller sizes the grid for its rows.
        /// </summary>
        public void Reshape(int columns, float cellW, float cellH, float pitchY, float gapX = -1f, bool remake = false)
        {
            if (gapX < 0) gapX = this.gapX;
            if (!remake && columns == Columns && cellW == CellW && cellH == CellH && pitchY == this.pitchY && gapX == this.gapX) return;
            Columns = columns;
            CellW = cellW;
            CellH = cellH;
            this.gapX = gapX;
            this.pitchY = pitchY;
            StopScroll();
            foreach (var c in cells) { c.Request?.Cancel(); track.Remove(c); Ui.DisposeTree(c); }
            cells.Clear();
            slot.Clear();
            rowOf.Clear();
            bound.Clear();
            stale.Clear();
            pinRow = FocusIndex / columns;
            top = 0;
            if (h > 0) Fill();
        }

        /// <summary>
        /// Built ahead: makes one missing cell of the pool, false when none was missing (then the pool is laid out): a view
        /// built in the Prebuilder's idle steps (S3: about one card per 25 ms step) calls it until false, so showing the grid
        /// makes none. Without a size yet it waits for its first data.
        /// </summary>
        public bool Grow()
        {
            if (!deferred || h == 0) return false;
            if (cells.Count >= (ShownRows + 2) * Columns) { Complete(); return false; }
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
            if (h > 0) Fill();
        }

        void NewCell()
        {
            var c = make();
            int k = cells.Count;
            if (k == 0) pad = c.Pad; // the rim's room decides how many rows fit
            c.FocusChanged += (item, has) =>
            {
                if (!has) return;
                int i = IndexOf((C)item);
                if (i >= 0) { FocusIndex = i; OnFocusIndex?.Invoke(i); }
            };
            c.SetSize((int)CellW + 2 * c.Pad, (int)CellH + 2 * c.Pad);
            c.Hide();
            cells.Add(c);
            bound.Add(false);
            stale.Add(false);
            slot[c] = k;
            track.Add(c);
            if (k % Columns == Columns - 1) rowOf.Add(-1);
        }

        /// <summary>The pool for the height and shape: cells made where missing, then the rows placed and bound.</summary>
        void Fill()
        {
            if (deferred) return;
            if (cells.Count == 0) NewCell();
            int need = (ShownRows + 2) * Columns;
            while (cells.Count < need) NewCell();
            track.Size2D = new Size2D(w, h);
            top = ClampTop(pinRow >= 0 ? Math.Max(0, pinRow - FullRows + 1) : top);
            track.PositionY = -(int)(top * pitchY);
            Rebuild(top, top, now: false);
            if (focusPending) { focusPending = false; if (Ui.VisibleChain(this)) FocusCurrent(); }
        }

        int IndexOf(C c)
        {
            if (!slot.TryGetValue(c, out int k)) return -1;
            int r = rowOf[k / Columns];
            return r < 0 ? -1 : r * Columns + k % Columns;
        }

        int ClampTop(int t) => Math.Max(0, Math.Min(t, Math.Max(0, Rows - FullRows)));

        /// <summary>
        /// Gives pool rows to the rows shown from the top row [to] (first), to those still on screen from [from] (while
        /// scrolling there) and to the spare rows above and below; pool rows of other rows are reused. [now] (a scroll):
        /// rows visible at [to] that are not bound are bound now; else only the current cell; the others on the ticker.
        /// </summary>
        void Rebuild(int from, int to, bool now)
        {
            int n = ShownRows, lo = Math.Min(from, to), hi = Math.Max(from, to) + n - 1, groups = Groups;
            var wanted = new List<int>(groups);
            for (int r = to; r < to + n; r++) wanted.Add(r);
            for (int r = lo; r <= hi; r++) if ((r < to || r >= to + n) && !wanted.Contains(r)) wanted.Add(r);
            if (to - 1 >= 0 && !wanted.Contains(to - 1)) wanted.Add(to - 1);
            if (!wanted.Contains(to + n)) wanted.Add(to + n);
            if (wanted.Count > groups) wanted.RemoveRange(groups, wanted.Count - groups);
            var free = new List<int>();
            var shown = new HashSet<int>();
            for (int g = 0; g < groups; g++)
            {
                if (rowOf[g] >= 0 && wanted.Contains(rowOf[g]) && shown.Add(rowOf[g])) continue;
                free.Add(g);
            }
            foreach (int r in wanted)
            {
                if (shown.Contains(r) || free.Count == 0) continue;
                int g = free[0];
                free.RemoveAt(0);
                rowOf[g] = r;
                for (int k = 0; k < Columns; k++)
                {
                    var c = cells[g * Columns + k];
                    bound[g * Columns + k] = stale[g * Columns + k] = false;
                    c.CanFocus = false;
                    c.Position2D = new Position2D((int)(k * (CellW + gapX)), (int)(r * pitchY));
                    c.Hide();
                }
            }
            // Pool rows left over (short lists) show nothing.
            foreach (int g in free)
            {
                rowOf[g] = -1;
                for (int k = 0; k < Columns; k++) { bound[g * Columns + k] = stale[g * Columns + k] = false; cells[g * Columns + k].Hide(); }
            }
            if (now) BindVisible(); else BindCurrent();
            StartBinder();
        }

        /// <summary>Rows inside the visible window that are not bound yet: now (a scroll shows them; they would show empty).</summary>
        void BindVisible()
        {
            int n = ShownRows;
            for (int g = 0; g < Groups; g++)
            {
                int r = rowOf[g];
                if (r < 0 || r < top || r >= top + n) continue;
                int t0 = BaselineText.Changes;
                bool any = false;
                for (int k = 0; k < Columns; k++) if (!bound[g * Columns + k]) { BindCell(g, k); any = true; }
                if (!any) continue;
                ForcedTexts += BaselineText.Changes - t0;
                ForcedRows++;
            }
        }

        /// <summary>The current item's cell, when its row is placed and it is not bound: now (it takes the focus).</summary>
        void BindCurrent()
        {
            if (Count == 0) return;
            int r = FocusIndex / Columns, k = FocusIndex % Columns;
            for (int g = 0; g < Groups; g++)
            {
                if (rowOf[g] != r || bound[g * Columns + k]) continue;
                int t0 = BaselineText.Changes;
                BindCell(g, k);
                ForcedTexts += BaselineText.Changes - t0;
            }
        }

        /// <summary>The page's bind for one cell under the guard: a cell whose data fails stays as it was, the others go on.</summary>
        void Bind(C c, int i)
        {
            try { bind(c, i); }
            catch (Exception e) { Ui.Fail(Navi.Core.Util.UiGuard.Name(bind), e); }
        }

        void BindCell(int g, int k)
        {
            var c = cells[g * Columns + k];
            int i = rowOf[g] * Columns + k;
            if (i < Count && rowOf[g] >= 0) { Bind(c, i); c.Show(); App.Live?.DescriptionChanged(c); } else c.Hide(); // a focused cell's new label: the API's state
            bound[g * Columns + k] = true;
            stale[g * Columns + k] = false;
            // Only rows on screen take the focus from outside (the screen's search sees no spare row).
            c.CanFocus = i < Count && rowOf[g] >= top && rowOf[g] < top + FullRows;
        }

        /// <summary>Cells due (unbound or stale), one per 40 ms tick, also while a scroll animation runs (whatever the fairy does).</summary>
        void StartBinder()
        {
            bool any = false;
            for (int k = 0; k < cells.Count && !any; k++) any = rowOf[k / Columns] >= 0 && (!bound[k] || stale[k]);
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
        /// One due cell: the rows on screen first (an unbound cell before a stale one, in reading order), then the spare row
        /// nearest to the window, the one in the last scroll's direction first; also while the scroll animation runs (DALi
        /// animates on its update thread): under the remote's auto-repeat (a key every 250 ms) a row of five is bound
        /// before the next key needs it (waiting for the animation's end left 6–8 texts per key).
        /// </summary>
        bool Tick()
        {
            if (!this.HasBody()) return false; // the view left for good (a spare dropped, a view popped)
            int best = -1, bestCost = int.MaxValue, n = ShownRows;
            for (int k = 0; k < cells.Count; k++)
            {
                int r = rowOf[k / Columns];
                if (r < 0 || bound[k] && !stale[k]) continue;
                bool visible = r >= top && r < top + n;
                int rows = visible ? 0 : r >= top + n ? (r - top - n + 1) * (lastDir > 0 ? 1 : 2) : (top - r) * (lastDir < 0 ? 1 : 2);
                int cost = ((rows * 2 + (bound[k] ? 1 : 0)) * 64 + (visible ? r - top : 0)) * 64 + k % Columns;
                if (cost < bestCost) { best = k; bestCost = cost; }
            }
            if (best < 0) return false;
            int t0 = BaselineText.Changes;
            BindCell(best / Columns, best % Columns);
            DeferredTexts += BaselineText.Changes - t0;
            int g = best / Columns;
            bool rowDone = true;
            for (int k = 0; k < Columns && rowDone; k++) rowDone = bound[g * Columns + k] && !stale[g * Columns + k];
            if (rowDone) DeferredRows++;
            return true;
        }

        /// <summary>The last scroll's direction (+1 down, −1 up): its spare row is bound first.</summary>
        int lastDir = 1;

        void StopScroll()
        {
            if (scroll != null) { scroll.Stop(); scroll.Clear(); }
        }

        /// <summary>Scrolls so [row] is completely visible (only as far as needed; [atTop]: as the first row).</summary>
        void Reveal(int row, bool animate, bool atTop = false)
        {
            pinRow = -1;
            int t = ClampTop(atTop || row < top ? row : row > top + FullRows - 1 ? row - FullRows + 1 : top);
            bool moving = Scrolling;
            if (t == top && !moving) return;
            if (t != top) lastDir = t > top ? 1 : -1;
            // Keep the rows still on screen while a previous scroll is under way.
            int old = moving ? Math.Min(top, scrollFrom) : top;
            scrollFrom = old;
            top = t;
            Rebuild(old, t, now: true);
            for (int g = 0; g < Groups; g++)
                for (int k = 0; k < Columns && rowOf[g] >= 0; k++)
                {
                    int i = rowOf[g] * Columns + k;
                    cells[g * Columns + k].CanFocus = i < Count && bound[g * Columns + k] && rowOf[g] >= top && rowOf[g] < top + FullRows;
                }
            float to = -(int)(t * pitchY);
            StopScroll();
            if (!animate || track.PositionY == to) { track.PositionY = to; return; }
            if (scroll == null) scroll = new Animation(ScrollMs);
            scroll.AnimateTo(track, "PositionY", to, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            scroll.Play();
        }

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            int i = focused is C c && c.GetParent() == track ? IndexOf(c) : -1;
            if (i < 0) return null;
            int col = i % Columns, row = i / Columns, target;
            switch (dir)
            {
                case FocusDir.Left: target = col > 0 ? i - 1 : -1; break;
                case FocusDir.Right: target = col < Columns - 1 && i + 1 < Count ? i + 1 : -1; break;
                case FocusDir.Up: target = row > 0 ? i - Columns : -1; break;
                default: target = row < Rows - 1 ? Math.Min(i + Columns, Count - 1) : -2; break;
            }
            if (target == -2) return focused; // the last row: stay
            if (target < 0) return null; // leaving the grid: the screen's search, never into one of these cells
            Reveal(target / Columns, animate: true);
            return Cell(target) ?? focused;
        }

        public bool Owns(IFocusItem item) => item is C c && c.GetParent() == track;
    }
}
