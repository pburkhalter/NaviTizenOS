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
    /// Kinds of cells (an overview's looks: cards, posters, rows): a grid made with <see cref="MakeOf"/> keeps the cells of
    /// a kind it no longer shows hidden on its track (<see cref="Reshape"/> with a kind) and takes them back when that kind
    /// returns; another shape of the same kind sizes its cells anew instead of making them. A page grows a kind's cells
    /// ahead (<see cref="GrowKind"/>, one per idle step), so a change of look in the key's frame only binds.
    ///
    /// The scroll fade (<see cref="EdgeFade"/>, Android c1b9661): a row cut by the grid's bottom edge, or by its top edge
    /// once scrolled, fades there, each of its cells as a whole (<see cref="Fade"/>, animated with the scroll); the grid
    /// takes the whole height it is given (a page gives it the content's bottom line, <see cref="Basics.RowsHeight"/>), so a
    /// row that does not fit peeks in faded.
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
        /// <summary>The kind of the cells in the pool (null: one kind, <see cref="make"/>'s).</summary>
        object kind;
        /// <summary>Cells of each kind outside the pool: hidden on the track, taken back first.</summary>
        readonly Dictionary<object, List<C>> spares = new Dictionary<object, List<C>>();

        /// <summary>Makes a cell of a kind (for <see cref="Reshape"/>'s kinds and <see cref="GrowKind"/>); null: only <see cref="make"/>.</summary>
        public Func<object, C> MakeOf { get; set; }

        /// <summary>The kind of the cells shown; set before the first cell is made (with <see cref="MakeOf"/>).</summary>
        public object Kind { get => kind; set { if (cells.Count == 0) kind = value; } }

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

        public void RestorePictures()
        {
            bool any = false;
            for (int k = 0; k < cells.Count; k++) if (bound[k] && cells[k].PicturesDropped) { stale[k] = true; any = true; }
            if (any) StartBinder();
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
        /// With [newKind] (a grid with <see cref="MakeOf"/>): the cells shown wait hidden for their kind's return, the
        /// cells of [newKind] kept or grown ahead (<see cref="GrowKind"/>) come back, and the same kind keeps its cells at
        /// the new size; only cells still missing are made.
        /// </summary>
        public void Reshape(int columns, float cellW, float cellH, float pitchY, float gapX = -1f, bool remake = false, object newKind = null)
        {
            if (gapX < 0) gapX = this.gapX;
            bool kinds = newKind != null && MakeOf != null;
            if (kinds) remake = !Equals(newKind, kind);
            if (!remake && SameShape(columns, cellW, cellH, pitchY))
            {
                // Only the gaps (an overview's A–Z bar switched, Android bd6c6ca): the same cells move, bound as they are.
                if (gapX != this.gapX) { this.gapX = gapX; PlaceCells(); }
                return;
            }
            Columns = columns;
            CellW = cellW;
            CellH = cellH;
            this.gapX = gapX;
            this.pitchY = pitchY;
            StopScroll();
            if (kinds)
            {
                // Kept for the kind's return (or its next shape): hidden and out of the focus until the pool takes them.
                foreach (var c in cells) { c.Request?.Cancel(); c.Hide(); c.CanFocus = false; }
                if (kind != null) Spare(kind).InsertRange(0, cells);
                else foreach (var c in cells) { track.Remove(c); Ui.DisposeTree(c); }
                kind = newKind;
            }
            else foreach (var c in cells) { c.Request?.Cancel(); track.Remove(c); Ui.DisposeTree(c); }
            cells.Clear();
            slot.Clear();
            rowOf.Clear();
            bound.Clear();
            stale.Clear();
            pinRow = FocusIndex / columns;
            top = 0;
            if (h > 0) Fill();
        }

        /// <summary>The same columns, cells and rows (the gaps aside): a <see cref="Reshape"/> to it only moves the cells.</summary>
        public bool SameShape(int columns, float cellW, float cellH, float pitchY) =>
            columns == Columns && cellW == CellW && cellH == CellH && pitchY == this.pitchY;

        /// <summary>Every pool row's cells at their place for the current gaps (no bind, no view made).</summary>
        void PlaceCells()
        {
            for (int g = 0; g < Groups; g++)
            {
                int r = rowOf[g];
                if (r < 0) continue;
                for (int k = 0; k < Columns; k++) cells[g * Columns + k].PositionX = (int)(k * (CellW + gapX));
            }
        }

        /// <summary>
        /// Built ahead: makes one missing cell of the pool, false when none was missing (then the pool is laid out): a view
        /// built in the Prebuilder's idle steps (S3: about one card per 25 ms step) calls it until false, so showing the grid
        /// makes none. Without a size yet it waits for its first data.
        /// </summary>
        public bool Grow()
        {
            if (!deferred || h == 0) return false;
            if (cells.Count >= (ShownRows + 2) * Columns)
            {
                Complete();
                // The cell the focus lands on first (the first item): its rim now, not in the opening key's frame.
                if (cells.Count > 0) cells[0].PrepareLook();
                return false;
            }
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
            C c;
            var kept = kind != null && spares.TryGetValue(kind, out var list) && list.Count > 0 ? list : null;
            if (kept != null) { c = kept[0]; kept.RemoveAt(0); }
            else c = Made(kind);
            int k = cells.Count;
            if (k == 0) pad = c.Pad; // the rim's room decides how many rows fit
            int cw = (int)CellW + 2 * c.Pad, ch = (int)CellH + 2 * c.Pad;
            // A kept cell at another size: its picture was decoded for the old one (the page's bind loads it again).
            if (kept != null && (c.ViewW != cw || c.ViewH != ch)) c.Payload = null;
            c.SetSize(cw, ch);
            c.Hide();
            cells.Add(c);
            bound.Add(false);
            stale.Add(false);
            slot[c] = k;
            if (k % Columns == Columns - 1) rowOf.Add(-1);
        }

        /// <summary>A new cell of kind [k] (hidden, on the track) whose focus the grid follows.</summary>
        C Made(object k)
        {
            var c = k != null && MakeOf != null ? MakeOf(k) : make();
            c.FocusChanged += (item, has) =>
            {
                if (!has) return;
                int i = IndexOf((C)item);
                if (i >= 0) { FocusIndex = i; OnFocusIndex?.Invoke(i); }
            };
            c.Hide();
            track.Add(c);
            return c;
        }

        List<C> Spare(object k)
        {
            if (!spares.TryGetValue(k, out var list)) spares[k] = list = new List<C>();
            return list;
        }

        /// <summary>
        /// The cells <see cref="Fill"/> makes at a height of [height] for [columns] cells of height [cellH] a row, rows
        /// [pitch] apart: the rows on screen and two spare ones (what <see cref="GrowKind"/> should make for another kind).
        /// </summary>
        public int PoolFor(int columns, float cellH, float pitch, int height)
        {
            int full = Math.Max(1, (int)((height - peek - 2 * pad - cellH + 1) / pitch) + 1);
            int shown = Math.Max(full + 1, (int)Math.Ceiling((height - pad) / pitch));
            return (shown + 2) * columns;
        }

        /// <summary>
        /// One more cell of kind [k] at [cellW] × [cellH], made ahead (a page's idle step while it shows) and kept hidden
        /// for a <see cref="Reshape"/> to that kind; false when [count] wait already or [k] is the kind shown with its
        /// cells. The kind shown without cells yet (a grid hidden at height 0: Fokus's overview by genre, whose genre row or
        /// filter shows the grid in that kind) grows its spares too, which its first <see cref="Fill"/> takes.
        /// </summary>
        public bool GrowKind(object k, int count, float cellW, float cellH)
        {
            if (MakeOf == null || k == null || Equals(k, kind) && cells.Count > 0 || !this.HasBody()) return false;
            var list = Spare(k);
            if (list.Count >= count) return false;
            var c = Made(k);
            c.CanFocus = false;
            c.SetSize((int)cellW + 2 * c.Pad, (int)cellH + 2 * c.Pad);
            list.Add(c);
            return true;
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
            if (!revealing) Fade(null);
        }

        /// <summary>A scroll is placing its rows: its fade comes with its animation.</summary>
        bool revealing;

        /// <summary>
        /// The fade at the resting scroll (<see cref="EdgeFade"/>): each placed row's cells take the opacity of the part of
        /// their shape that shows between the grid's edges (the top edge only once scrolled); [a] (a scroll under way):
        /// animated with it. Only opacities change.
        /// </summary>
        void Fade(Animation a)
        {
            if (h <= 0 || cells.Count == 0) return;
            var th = Navi.Core.Theming.Theme.Current;
            float lt = th.Px(Navi.Core.Theming.EdgeFade.Top), lb = th.Px(Navi.Core.Theming.EdgeFade.Bottom), s = top * pitchY;
            for (int g = 0; g < Groups; g++)
            {
                int r = rowOf[g];
                if (r < 0) continue;
                float y = r * pitchY - s + pad;
                float alpha = Navi.Core.Theming.EdgeFade.Alpha(y, y + CellH, 0f, h, s > 0, lt, lb);
                for (int k = 0; k < Columns; k++) Basics.Fade(cells[g * Columns + k], alpha, a);
            }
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
            c.PicturesDropped = false; // bound anew: the page's bind asks for its pictures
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
            revealing = true;
            try { Rebuild(old, t, now: true); }
            finally { revealing = false; }
            for (int g = 0; g < Groups; g++)
                for (int k = 0; k < Columns && rowOf[g] >= 0; k++)
                {
                    int i = rowOf[g] * Columns + k;
                    cells[g * Columns + k].CanFocus = i < Count && bound[g * Columns + k] && rowOf[g] >= top && rowOf[g] < top + FullRows;
                }
            float to = -(int)(t * pitchY);
            StopScroll();
            if (!animate || track.PositionY == to) { track.PositionY = to; Fade(null); return; }
            if (scroll == null) scroll = new Animation(ScrollMs);
            scroll.AnimateTo(track, "PositionY", to, Basics.EaseOut);
            Fade(scroll);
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
