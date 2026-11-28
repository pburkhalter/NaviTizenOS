using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Navigation;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// Programme guide like a classic TV guide, in Navi's look (Android's ui/GuideView.kt): channels as rows (logo and
    /// number in a fixed column on the left), a time ruler with half-hour ticks on top, broadcasts as translucent blocks as
    /// wide as they last, the running ones lighter with their progress, and a "now" line across all rows.
    ///
    /// Performance (Tizen's LiveGuide, the Q60R): only the visible rows plus one screen ahead exist (<see cref="slots"/>,
    /// a ring buffer by row index); a row that comes into range takes over the slot of one that left (its views get new
    /// texts, no new views). Slots are filled in calm frames (<see cref="Ui.Later"/>, one cell or block per step); only a
    /// visible row a key reached before it was ready is filled at once. Scrolling moves the tracks (four positions) and
    /// jumps like Android's (its full redraw cost the box's GPU ≈ 15 ms; the fairy's flight carries the motion); the focus
    /// (the lighter fill, the rim, the row's channel cell) is one small layer placed on the focused block.
    /// A key that does not scroll writes only that layer's positions. Focus is a block index; the fairy sits on it.
    ///
    /// Keys: Up/Down change the channel row and keep the time position, Left/Right go to the previous/next broadcast, OK
    /// on a running (or past, or unknown) broadcast plays the channel (<see cref="OnPlay"/>), on a later one asks
    /// <see cref="OnLater"/>.
    /// </summary>
    sealed class GuideView : View, IFocusItem, IKeyItem, IFocusArea
    {
        /// <summary>Visible time span (minutes).</summary>
        public const int SpanMin = 120;
        const long Min = 60_000L;
        public const long Hour = 3_600_000L;
        /// <summary>Holes in a channel's data at least this long get an empty block.</summary>
        const long MinGap = 10 * Min;
        /// <summary>
        /// The id of a made-up broadcast that stands for a whole row (Tizen: a live source's, „Live-TV über HDMI 4“): no
        /// times, no progress.
        /// </summary>
        public const string WholeRow = "navi:whole-row";

        /// <summary>A drawn block: a broadcast, or the whole row when the channel has no guide data.</summary>
        sealed class Block
        {
            public readonly TvProgram Program;
            public readonly long Start, End;
            public readonly string Title, Line2;
            public Block(TvProgram program, long start, long end, string title, string line2) { Program = program; Start = start; End = end; Title = title; Line2 = line2; }
        }

        sealed class Row
        {
            public readonly TvChannel Channel;
            public List<Block> Blocks;
            public Row(TvChannel channel, List<Block> blocks) { Channel = channel; Blocks = blocks; }
        }

        /// <summary>A block's views: its fill and progress in the fill layer, its texts in the text layer (track coordinates).</summary>
        sealed class BlockView
        {
            public Surface Fill;
            public View Bar;
            public TextLabel Title, Line2;
            public Block Data;
            public float L, R;
            /// <summary>The fill: 0 later, 1 running, 2 past or without programme; -2 not drawn yet.</summary>
            public int State = -2;
            public bool Past;
            public int BarW = -1;
            public bool Shown;
            /// <summary>The texts' left edge and width bucket (they stick to the visible left edge); bucket -1 = hidden.</summary>
            public int TextX = int.MinValue, Bucket = -2;
            public bool TwoLines;
            public string TitleText, Line2Text;
        }

        /// <summary>A row's views, reused for whichever row comes into range.</summary>
        sealed class Slot
        {
            public int Row = -1, Version = -1, Next = -1;
            public View Cell, Fills, Texts;
            public Surface CellFill;
            public TextLabel Number, Name;
            public ImageView Logo;
            public string LogoFile, NumberText, NameText;
            public readonly List<BlockView> Blocks = new List<BlockView>();
        }

        public Action<TvChannel> OnPlay;
        public Action<TvChannel, TvProgram> OnLater;
        /// <summary>The focus moved inside the guide (sound, fairy).</summary>
        public Action OnMoved;
        /// <summary>The focus is near the end of the loaded hours: load up to this time (epoch ms).</summary>
        public Action<long> OnNeedMore;
        /// <summary>Text of a row without guide data ("no programme information" / "loading").</summary>
        public string EmptyText = "";

        public Action Ok { get; set; }
        public View View => this;
        /// <summary>"SRF 1 · Tagesschau" (Android's contentDescription: the API's state names the focused block).</summary>
        public string Description { get; private set; } = "guide";

        readonly GuidePalette palette;
        List<Row> rows = new List<Row>();
        /// <summary>Logos by channel id: the local file and its pixel size (fitted into the cell's box).</summary>
        readonly Dictionary<string, (string file, int w, int h)> logos = new Dictionary<string, (string, int, int)>();

        /// <summary>First time of the guide (left limit), loaded end and the most the guide may load.</summary>
        long windowStart, loadedEnd, maxEnd;

        // Focus and scroll position.
        int focusRow, focusIdx, topRow;
        long focusTime, visFrom;
        bool focused;

        // Layout (px).
        readonly int edge, colW = 132.Dp(), colGap = 12.Dp(), rulerH = 30.Dp(), rowH = 50.Dp(), pitch = 58.Dp(), glowPad;
        readonly float radius = 10f.Dp(), gapHalf = 2f.Dp();
        readonly float titlePx, linePx, rulerPx, numPx, namePx;
        int w, h, visibleRows = 1;
        float cLeft, cRight, rowsTop, rowsBottom;
        double pxPerMs;
        const long SpanMs = SpanMin * Min;

        // Views: the ruler, the channel column and the broadcasts in clipped areas, each moved by its track; the focus.
        readonly View rulerClip, rulerTrack, columnClip, columnTrack, gridClip, fillTrack, textTrack, nowTrack, nowLine;
        readonly Surface nowDot;
        readonly View ring;
        readonly Surface ringCell, ringFill, ringRim, ringOuter;
        readonly List<(View tick, TextLabel label)> ticks = new List<(View, TextLabel)>();
        long ticksFor = -1;

        Slot[] slots = new Slot[0];
        bool[] used = new bool[0];
        readonly List<Slot> dirty = new List<Slot>();
        bool scheduled;
        int version;

        public GuideView(GuidePalette palette)
        {
            this.palette = palette;
            edge = palette.Edge;
            glowPad = palette.FocusRoom;
            titlePx = namePx = palette.TitleSize;
            linePx = rulerPx = numPx = palette.LineSize;
            Ui.TopLeftPlaced(this);
            Ok = Activate;

            rulerClip = Clip();
            rulerTrack = Track(rulerClip);
            nowDot = new Surface(Surface.Kind.Flat, 3.5f.Dp()) { Veil = palette.Now, Opacity = 0f };
            rulerTrack.Add(nowDot);
            columnClip = Clip();
            columnTrack = Track(columnClip);
            gridClip = Clip();
            fillTrack = Track(gridClip);
            nowTrack = new View();
            Ui.TopLeftPlaced(nowTrack);
            nowLine = new View { BackgroundColor = Colors.C(palette.NowLine), Opacity = 0f };
            Ui.TopLeftPlaced(nowLine);
            nowTrack.Add(nowLine);
            // The now line between the blocks and their titles (a dark line over dark titles cuts them).
            gridClip.Add(nowTrack);
            textTrack = Track(gridClip);

            ring = new View { Opacity = 0f };
            Ui.TopLeftPlaced(ring);
            ringCell = new Surface(Surface.Kind.Flat, radius) { Veil = palette.CellFocus };
            ring.Add(ringCell);
            if (palette.FocusOuter != 0)
            {
                // The dark outer edge around the rim, centred on the block's edge like the cards'.
                ringOuter = new Surface(Surface.Kind.Flat, radius) { Veil = 0 };
                ringOuter.Stroke(FocusWidth + 4f, palette.FocusOuter);
                ring.Add(ringOuter);
            }
            ringFill = new Surface(Surface.Kind.Flat, radius) { Veil = palette.BlockFocus };
            ring.Add(ringFill);
            ringRim = new Surface(Surface.Kind.Flat, radius) { Veil = 0 };
            ringRim.Stroke(FocusWidth, palette.FocusRim);
            ring.Add(ringRim);
            Add(ring);
        }

        float FocusWidth => palette.FocusWidth;

        View Clip()
        {
            var v = new View { ClippingMode = ClippingModeType.ClipToBoundingBox };
            Ui.TopLeftPlaced(v);
            Add(v);
            return v;
        }

        static View Track(View clip)
        {
            var v = new View();
            Ui.TopLeftPlaced(v);
            clip.Add(v);
            return v;
        }

        static void Place(View v, float x, float y, float w, float h)
        {
            v.Position = new Position(x, y, 0f);
            v.Size = new Size(Math.Max(0f, w), Math.Max(0f, h), 0f);
        }

        // ---- size ----------------------------------------------------------------------------------------------------

        /// <summary>The guide's size (the page's content area): layout, the slots for the rows that fit, a fresh fill.</summary>
        public void Resize(int width, int height)
        {
            if (width == w && height == h) return;
            w = width;
            h = height;
            Size2D = new Size2D(w, h);
            cLeft = edge + colW + colGap;
            cRight = w - edge;
            rowsTop = rulerH + 6.Dp();
            rowsBottom = h;
            pxPerMs = (cRight - cLeft) / (double)SpanMs;
            visibleRows = Math.Max(1, (int)Math.Floor((rowsBottom - rowsTop - glowPad) / pitch));
            // Only whole rows: the content (and the now line) ends with the last row that fits (none shows cut at the bottom).
            rowsBottom = Math.Min(rowsBottom, rowsTop + visibleRows * pitch - (pitch - rowH));
            Place(rulerClip, cLeft, 0, cRight - cLeft, rowsTop);
            Place(columnClip, 0, rowsTop - glowPad, cLeft, rowsBottom - rowsTop + glowPad);
            Place(gridClip, cLeft, rowsTop - 2.Dp(), cRight - cLeft, rowsBottom - rowsTop + 2.Dp());
            nowLine.Size = new Size(2.Dp(), rowsBottom - rowsTop + 2.Dp(), 0f);
            // The visible rows (the last one may be cut) and as many ahead.
            int count = 2 * (visibleRows + 1);
            if (slots.Length != count)
            {
                foreach (var s in slots) DropSlot(s);
                dirty.Clear();
                slots = new Slot[count];
                for (int i = 0; i < count; i++) slots[i] = new Slot();
                used = new bool[count];
            }
            ticksFor = -1;
            // The rows on screen show the old geometry until they are filled again: at once.
            Refill(urgent: true);
        }

        void DropSlot(Slot s)
        {
            if (s.Cell == null) return;
            foreach (var v in new[] { s.Cell, s.Fills, s.Texts }) { (v.GetParent() as View)?.Remove(v); Ui.DisposeTree(v); }
        }

        // ---- data ----------------------------------------------------------------------------------------------------

        /// <summary>
        /// The channels (rows). Keeps the focused channel when it is still there; else the focus starts on row [first]
        /// (Tizen: the first channel below the live sources' rows).
        /// </summary>
        public void SetChannels(IReadOnlyList<TvChannel> list, int first = 0)
        {
            var keep = focusRow < rows.Count ? rows[focusRow].Channel.Id : null;
            var old = new Dictionary<string, List<Block>>();
            foreach (var r in rows) old[r.Channel.Id] = r.Blocks;
            rows = new List<Row>(list.Count);
            foreach (var c in list) rows.Add(new Row(c, old.TryGetValue(c.Id, out var b) ? b : new List<Block>()));
            int kept = rows.FindIndex(r => r.Channel.Id == keep);
            focusRow = kept >= 0 ? kept : Math.Max(0, Math.Min(first, rows.Count - 1));
            RebuildEmpty();
            ClampFocus();
            Refill();
        }

        /// <summary>Channel [id]'s logo, a local file (it takes the name's place in the cell).</summary>
        public void SetLogo(string id, string file)
        {
            var (lw, lh) = ImageHeader.Size(file);
            if (lw <= 0 || lh <= 0) return;
            logos[id] = (file, lw, lh);
            foreach (var s in slots) if (s.Row >= 0 && s.Row < rows.Count && s.Next >= 0 && rows[s.Row].Channel.Id == id) FillCell(s, rows[s.Row]);
        }

        /// <summary>
        /// The hours [start] … [end] (loaded so far, at most [max]) with the broadcasts per channel id. A new [start]
        /// (Ansehen opened again later) moves the focus back to what runs now on the focused channel.
        /// </summary>
        public void SetGuide(long start, long end, long max, IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> programs)
        {
            bool restart = start != windowStart;
            windowStart = start;
            loadedEnd = end;
            maxEnd = max;
            foreach (var row in rows)
            {
                var list = new List<TvProgram>();
                if (programs.TryGetValue(row.Channel.Id, out var ps))
                    foreach (var p in ps) if (p.End > start && p.Start < max) list.Add(p);
                if (list.Count == 0) { row.Blocks = new List<Block>(); continue; }
                var blocks = new List<Block>(list.Count);
                foreach (var p in list)
                {
                    var time = p.Id == WholeRow ? "" : TimeText.Clock(p.Start) + "–" + TimeText.Clock(p.End);
                    var line2 = string.IsNullOrEmpty(p.Subtitle) ? time : time.Length == 0 ? p.Subtitle : time + " · " + p.Subtitle;
                    blocks.Add(new Block(p, p.Start, p.End, p.Title, line2));
                }
                row.Blocks = WithGaps(blocks, start, Math.Max(end, list[list.Count - 1].End));
            }
            RebuildEmpty();
            if (restart)
            {
                long now = Clock.NowMs;
                focusTime = now;
                visFrom = Math.Max(FloorHalf(now), start);
                ticksFor = -1;
            }
            ClampFocus();
            PickInRow(focusRow);
            UpdateDescription();
            // The rows on screen at once (a new start moves every block; new hours add blocks where the focus goes; blocks
            // that stay cost nothing), the others in calm frames.
            Refill(urgent: true);
        }

        /// <summary>Rows without any broadcast get one block over the whole window (OK plays the channel).</summary>
        void RebuildEmpty()
        {
            long end = maxEnd > windowStart ? maxEnd : windowStart + 6 * Hour;
            foreach (var row in rows)
                if (!row.Blocks.Exists(b => b.Program != null))
                    row.Blocks = new List<Block> { new Block(null, windowStart, end, EmptyText, "") };
        }

        /// <summary>
        /// The broadcasts with an empty block (no programme information) in every hole of at least <see cref="MinGap"/>
        /// between [from] and [to], so a row is continuous: Up/Down always find a block at the kept time and never jump ahead.
        /// </summary>
        List<Block> WithGaps(List<Block> list, long from, long to)
        {
            var outp = new List<Block>(list.Count + 2);
            long t = from;
            foreach (var b in list)
            {
                if (b.Start - t >= MinGap) outp.Add(new Block(null, t, b.Start, EmptyText, ""));
                outp.Add(b);
                t = Math.Max(t, b.End);
            }
            if (to - t >= MinGap) outp.Add(new Block(null, t, to, EmptyText, ""));
            return outp;
        }

        /// <summary>Called every minute: the now line and the running highlight follow the clock.</summary>
        public void Tick()
        {
            long now = Clock.NowMs;
            bool known = windowStart > 0;
            float nx = (float)((now - windowStart) * pxPerMs);
            nowLine.Opacity = nowDot.Opacity = known ? 1f : 0f;
            if (known)
            {
                nowLine.PositionX = nx - 1.Dp();
                nowDot.Place(nx - 3.5f.Dp(), rulerH + 1.Dp() - 3.5f.Dp(), 7f.Dp(), 7f.Dp());
            }
            foreach (var s in slots)
                if (s.Row >= 0 && s.Row < rows.Count)
                    for (int i = 0; i < s.Blocks.Count; i++) if (s.Blocks[i].Data != null) UpdateBlock(s.Blocks[i], now);
        }

        /// <summary>The half hour at or before [t] (local time; all Swiss offsets are whole hours).</summary>
        public static long FloorHalf(long t) => t - (((t % (30 * Min)) + 30 * Min) % (30 * Min));

        // ---- focus and scrolling ---------------------------------------------------------------------------------------

        void ClampFocus()
        {
            focusRow = Math.Max(0, Math.Min(focusRow, rows.Count - 1));
            int n = focusRow < rows.Count ? rows[focusRow].Blocks.Count : 0;
            focusIdx = Math.Max(0, Math.Min(focusIdx, n - 1));
        }

        /// <summary>
        /// In row [r]: the block at the focus time, else the nearest one (rows are continuous, see <see cref="WithGaps"/>, so
        /// that is a small hole away; the time position stays and the view does not jump).
        /// </summary>
        void PickInRow(int r)
        {
            if (r < 0 || r >= rows.Count) return;
            var blocks = rows[r].Blocks;
            int i = blocks.FindIndex(b => b.Start <= focusTime && focusTime < b.End);
            if (i < 0)
            {
                long best = long.MaxValue;
                for (int j = 0; j < blocks.Count; j++)
                {
                    long d = focusTime < blocks[j].Start ? blocks[j].Start - focusTime : focusTime - blocks[j].End;
                    if (d < best) { best = d; i = j; }
                }
            }
            focusRow = r;
            focusIdx = Math.Max(0, i);
        }

        Block Focus => focusRow < rows.Count && focusIdx < rows[focusRow].Blocks.Count ? rows[focusRow].Blocks[focusIdx] : null;

        void UpdateDescription()
        {
            if (focusRow >= rows.Count) return;
            var p = Focus?.Program;
            var d = rows[focusRow].Channel.Name + (p != null ? " · " + p.Title : "");
            Description = d;
            Ui.Describe(this, d); // also when the data came without a key
        }

        bool MoveRow(int d)
        {
            int n = focusRow + d;
            if (n < 0 || n >= rows.Count) return false;
            PickInRow(n);
            Moved(rowChange: true);
            return true;
        }

        bool MoveBlock(int d)
        {
            if (focusRow >= rows.Count) return false;
            var blocks = rows[focusRow].Blocks;
            int n = focusIdx + d;
            if (n < 0 || n >= blocks.Count)
            {
                // Past the loaded hours: load more (the focus moves on once they are there).
                if (d > 0 && loadedEnd < maxEnd) OnNeedMore?.Invoke(Math.Min(maxEnd, loadedEnd + 3 * Hour));
                return false;
            }
            focusIdx = n;
            // The time position for Up/Down: the block's visible start (a long block may start left of the view).
            var b = blocks[n];
            focusTime = Math.Max(Math.Max(b.Start, windowStart), b.Start < visFrom && b.End > visFrom ? visFrom : 0L);
            if (d > 0 && b.End > loadedEnd - Hour && loadedEnd < maxEnd) OnNeedMore?.Invoke(Math.Min(maxEnd, loadedEnd + 3 * Hour));
            Moved();
            return true;
        }

        void Moved(bool rowChange = false)
        {
            UpdateDescription();
            EnsureVisible(rowChange); // scrolls only when the block is not in view
            PlaceRing();
            OnMoved?.Invoke();
        }

        /// <summary>
        /// Scrolls so the focused block's start and its row are in view: in half-hour steps with half an hour of context,
        /// and by pages of rows with one row of context. Scrolling jumps (see the class).
        /// </summary>
        void EnsureVisible(bool rowChange = false)
        {
            var b = Focus;
            if (b == null) return;
            long vf = visFrom;
            if (b.Start >= vf + SpanMs - 25 * Min) vf = FloorHalf(b.Start) - 30 * Min;
            if (b.End <= vf + 10 * Min || b.Start < vf && b.End <= vf + 30 * Min) vf = FloorHalf(Math.Max(b.Start, windowStart));
            // Up/Down never move the time by more than the visible width (a hole in a channel's data must not jump ahead).
            if (rowChange) vf = Math.Max(visFrom - SpanMs, Math.Min(visFrom + SpanMs, vf));
            vf = Math.Max(windowStart, Math.Min(vf, Math.Max(windowStart, loadedEnd - SpanMs)));
            int top = topRow;
            if (focusRow < top) top = Math.Max(0, focusRow - visibleRows + 2);
            if (focusRow >= top + visibleRows) top = focusRow - 1;
            top = Math.Max(0, Math.Min(top, Math.Max(0, rows.Count - visibleRows)));
            if (vf == visFrom && top == topRow) return;
            bool down = top != topRow, across = vf != visFrom;
            visFrom = vf;
            topRow = top;
            Scroll();
            if (down) { Assign(urgent: true); GlassMoved(); }
            if (across) StickAll();
        }

        /// <summary>The tracks to the scroll position (no animation).</summary>
        void Scroll()
        {
            float gx = (float)(-(visFrom - windowStart) * pxPerMs);
            rulerTrack.PositionX = gx;
            nowTrack.PositionX = gx;
            fillTrack.Position = new Position(gx, 2.Dp() - topRow * pitch, 0f);
            textTrack.Position = new Position(gx, 2.Dp() - topRow * pitch, 0f);
            columnTrack.PositionY = glowPad - topRow * pitch;
        }

        public bool HandleKey(string k)
        {
            switch (k)
            {
                case "Up": return MoveRow(-1); // at the top: the tab bar takes the focus
                case "Down": MoveRow(1); return true;
                case "Left": MoveBlock(-1); return true;
                case "Right": MoveBlock(1); return true;
                default: return false;
            }
        }

        /// <summary>OK: a running, past or unknown broadcast plays the channel; a later one is announced.</summary>
        public void Activate()
        {
            if (focusRow >= rows.Count) return;
            var b = Focus;
            if (b == null) return;
            var p = b.Program;
            if (p == null || p.Start <= Clock.NowMs) OnPlay?.Invoke(rows[focusRow].Channel);
            else OnLater?.Invoke(rows[focusRow].Channel, p);
        }

        public void SetFocused(bool on)
        {
            if (on == focused) return;
            focused = on;
            ring.Opacity = on ? 1f : 0f;
        }

        /// <summary>The focused block (at its resting scroll position) on screen: the focus search out of the guide (Up → tab bar).</summary>
        public FocusRect FocusArea()
        {
            var (x, y) = Ui.TopLeft(this);
            if (FocusRectIn(out float l, out float t, out float r, out float b)) return FocusRect.Of(x + l, y + t, r - l, b - t);
            return FocusRect.Of(x, y, SizeWidth, SizeHeight);
        }

        public (float x, float y, float scale) Anchor()
        {
            var (x, y) = Ui.TopLeft(this);
            if (!FocusRectIn(out float l, out float t, out float r, out float _)) { l = cLeft; t = rowsTop; r = cLeft + 80.Dp(); }
            return (x + r - 8f.Dp(), y + t + 2f.Dp(), 0.42f);
        }

        /// <summary>The focused block's rect in the guide, cut to the visible content; false when none.</summary>
        bool FocusRectIn(out float l, out float t, out float r, out float b)
        {
            l = t = r = b = 0f;
            var f = Focus;
            if (f == null || pxPerMs <= 0) return false;
            t = rowsTop + (focusRow - topRow) * pitch;
            b = t + rowH;
            l = Math.Max(X(f.Start) + gapHalf, cLeft + 1f);
            r = Math.Min(X(f.End) - gapHalf, cRight - 1f);
            return r > l;
        }

        /// <summary>[t] in the guide's coordinates at the scroll position.</summary>
        float X(long t) => (float)(cLeft + (t - visFrom) * pxPerMs);

        /// <summary>
        /// The focus layer on the focused row and block: the row's channel cell a little lighter, the visible part of the
        /// block with a lighter fill and the rim (shown only while the guide has the focus).
        /// </summary>
        void PlaceRing()
        {
            if (!FocusRectIn(out float l, out float t, out float r, out float b))
            {
                ringFill.Opacity = 0f;
                ringRim.Opacity = 0f;
                if (ringOuter != null) ringOuter.Opacity = 0f;
                ringCell.Opacity = rows.Count > 0 ? 1f : 0f;
                ringCell.Place(edge, rowsTop + (focusRow - topRow) * pitch, colW, rowH);
                return;
            }
            ringCell.Opacity = 1f;
            ringCell.Place(edge, t, colW, rowH);
            ringFill.Opacity = 1f;
            ringFill.Place(l, t, r - l, b - t);
            // The rim centred on the block's edge like the cards' (and its dark edge around it).
            float hw = FocusWidth / 2f;
            ringRim.Opacity = 1f;
            ringRim.Radius = radius + hw;
            ringRim.Place(l - hw, t - hw, r - l + 2 * hw, b - t + 2 * hw);
            if (ringOuter != null)
            {
                float ow = (FocusWidth + 4f) / 2f + hw;
                ringOuter.Opacity = 1f;
                ringOuter.Radius = radius + ow;
                ringOuter.Place(l - ow, t - ow, r - l + 2 * ow, b - t + 2 * ow);
            }
        }

        // ---- slots (visible rows plus one screen ahead) -------------------------------------------------------------

        /// <summary>
        /// New data or size: every slot is filled again (in calm frames; with [urgent] the rows on screen at once), the
        /// scroll, ruler, clock and focus follow.
        /// </summary>
        void Refill(bool urgent = false)
        {
            if (w <= 0) return;
            version++;
            ClampFocus();
            EnsureVisible();
            Scroll();
            Assign(urgent);
            if (windowStart > 0 && ticksFor != windowStart) BuildRuler();
            StickAll();
            Tick();
            PlaceRing();
        }

        /// <summary>
        /// Marks the slots of the rows in range for filling: with [urgent] (a key reached them, the geometry changed) the
        /// visible ones at once while the guide is on screen, the others in calm frames.
        /// </summary>
        void Assign(bool urgent)
        {
            int n = rows.Count, count = slots.Length;
            if (count == 0) return;
            urgent = urgent && Ui.VisibleChain(this);
            Array.Clear(used, 0, count);
            // Visible rows plus one screen around them: most of the next page down and two rows up.
            int start = Math.Max(0, Math.Min(topRow - 2, n - count));
            int front = 0;
            for (int r = start; r < Math.Min(n, start + count); r++)
            {
                var s = slots[r % count];
                used[r % count] = true;
                bool visible = r >= topRow && r <= topRow + visibleRows;
                if (s.Row == r && s.Version == version)
                {
                    // Assigned earlier as a row ahead and still waiting for a calm frame: now it is on screen.
                    if (visible && urgent && dirty.Remove(s)) Fill(s, int.MaxValue);
                    continue;
                }
                s.Row = r;
                s.Version = version;
                s.Next = -1;
                dirty.Remove(s);
                // A visible row the person scrolled to that is not ready: at once. Everything else in calm frames, the
                // visible rows first (new data, the first build while Ansehen is prebuilt).
                if (visible && urgent) Fill(s, int.MaxValue);
                else if (visible) dirty.Insert(front++, s);
                else dirty.Add(s);
            }
            for (int i = 0; i < count; i++)
            {
                if (used[i]) continue;
                var s = slots[i];
                dirty.Remove(s);
                s.Row = -1;
                if (s.Cell != null) { s.Cell.Hide(); s.Fills.Hide(); s.Texts.Hide(); }
            }
            FillLater();
        }

        /// <summary>
        /// The guide shows (its section was chosen): rows on screen still waiting for a calm frame (new hours or a new size
        /// while it was hidden) are filled at once.
        /// </summary>
        public void Shown() => Assign(urgent: true);

        /// <summary>Label layouts (a text or a width that changes, new views) a calm step may cost: about one new block.</summary>
        const int StepBudget = 2;

        /// <summary>
        /// The waiting slots in calm frames, <see cref="StepBudget"/> label layouts per frame (DALi lays the new texts out
        /// after the step, which the step cannot time; what keeps its texts costs nothing, so new hours or a new minute fill a
        /// row in one step). Each step queues the next behind the other calm work (Ui.Later runs one job at a time: a whole
        /// guide would hold back a list or another page for seconds).
        /// </summary>
        void FillLater()
        {
            if (dirty.Count == 0 || scheduled) return;
            scheduled = true;
            Ui.Later(() =>
            {
                scheduled = false;
                if (!HasBody()) { dirty.Clear(); return false; } // the page went
                if (dirty.Count > 0 && Fill(dirty[0], StepBudget)) dirty.RemoveAt(0);
                FillLater();
                return false;
            });
        }

        /// <summary>
        /// Fills a slot (the cell, then its blocks) until [budget] label layouts are spent; true when the slot is complete.
        /// </summary>
        bool Fill(Slot s, int budget)
        {
            if (s.Row < 0 || s.Row >= rows.Count) return true;
            var row = rows[s.Row];
            if (s.Next < 0)
            {
                budget -= FillCell(s, row);
                s.Next = 0;
                if (budget <= 0 && row.Blocks.Count > 0) return false;
            }
            long now = Clock.NowMs;
            while (s.Next < row.Blocks.Count)
            {
                budget -= FillBlock(s, s.Next, row.Blocks[s.Next], now);
                s.Next++;
                if (budget <= 0 && s.Next < row.Blocks.Count) return false;
            }
            for (int i = row.Blocks.Count; i < s.Blocks.Count; i++) HideBlock(s.Blocks[i]);
            return true;
        }

        /// <summary>The channel cell of [row] in slot [s]; returns the label layouts it cost.</summary>
        int FillCell(Slot s, Row row)
        {
            int cost = 0;
            if (s.Cell == null) { NewSlot(s); cost += 2; }
            s.Cell.Show();
            s.Fills.Show();
            s.Texts.Show();
            float y = s.Row * pitch;
            s.Cell.PositionY = y;
            s.Fills.PositionY = y;
            s.Texts.PositionY = y;
            var c = row.Channel;
            var num = c.Number > 0 ? c.Number.ToString() : "";
            if (num != s.NumberText) { s.NumberText = num; s.Number.Text = num; cost++; }
            float bx = 36f.Dp(), bw = colW - 10f.Dp() - bx, bh = rowH - 16f.Dp();
            if (logos.TryGetValue(c.Id, out var logo))
            {
                if (s.LogoFile != logo.file) { s.LogoFile = logo.file; s.Logo.ResourceUrl = logo.file; cost++; }
                float sc = Math.Min(bw / logo.w, bh / logo.h), lw = logo.w * sc, lh = logo.h * sc;
                s.Logo.Position = new Position(bx + (bw - lw) / 2, (rowH - lh) / 2, 0f);
                s.Logo.Size = new Size(lw, lh, 0f);
                s.Logo.Show();
                s.Name.Hide();
            }
            else
            {
                s.Logo.Hide();
                if (c.Name != s.NameText) { s.NameText = c.Name; s.Name.Text = c.Name; cost++; }
                s.Name.Show();
            }
            return cost;
        }

        void NewSlot(Slot s)
        {
            s.Cell = new View();
            Ui.TopLeftPlaced(s.Cell);
            s.Cell.Position2D = new Position2D(edge, 0);
            s.CellFill = new Surface(Surface.Kind.Flat, radius) { Veil = palette.Cell };
            s.Cell.Add(s.CellFill);
            s.CellFill.Place(0, 0, colW, rowH);
            s.Number = Labels.Label("", 13f, Fonts.SemiBold, palette.TextDim);
            s.Number.PixelSize = numPx;
            s.Number.Position2D = new Position2D(10.Dp(), (int)Fonts.CenteredTop(rowH / 2f, numPx));
            s.Number.Size2D = new Size2D(26.Dp(), (int)Fonts.LineHeight(numPx));
            s.Cell.Add(s.Number);
            s.Name = Labels.Label("", 13f, Fonts.Medium, palette.Text);
            s.Name.PixelSize = namePx;
            s.Name.Position2D = new Position2D(36.Dp(), (int)Fonts.CenteredTop(rowH / 2f, namePx));
            s.Name.Size2D = new Size2D(colW - 46.Dp(), (int)Fonts.LineHeight(namePx));
            s.Cell.Add(s.Name);
            s.Logo = new ImageView();
            Ui.TopLeftPlaced(s.Logo);
            s.Logo.Hide();
            s.Cell.Add(s.Logo);
            columnTrack.Add(s.Cell);
            s.Fills = new View();
            Ui.TopLeftPlaced(s.Fills);
            fillTrack.Add(s.Fills);
            s.Texts = new View();
            Ui.TopLeftPlaced(s.Texts);
            textTrack.Add(s.Texts);
        }

        /// <summary>
        /// Block [i] of slot [s] shows [b]; only what differs from what it showed is written (a refresh with the same
        /// broadcasts moves nothing). Returns the label layouts it cost.
        /// </summary>
        int FillBlock(Slot s, int i, Block b, long now)
        {
            int cost = 0;
            if (s.Blocks.Count <= i) { s.Blocks.Add(NewBlock(s)); cost++; }
            var bv = s.Blocks[i];
            float l = (float)((b.Start - windowStart) * pxPerMs) + gapHalf, r = (float)((b.End - windowStart) * pxPerMs) - gapHalf;
            if (r - l < 2f) { HideBlock(bv); return cost; }
            bv.Data = b;
            if (!bv.Shown)
            {
                bv.Shown = true;
                bv.State = -2;
                bv.Fill.Show();
            }
            if (l != bv.L || r != bv.R || bv.State == -2)
            {
                bv.L = l;
                bv.R = r;
                bv.Fill.Place(l, 0, r - l, rowH);
                bv.BarW = -1;
                bv.TextX = int.MinValue;
            }
            if (b.Title != bv.TitleText) { bv.TitleText = b.Title; bv.Title.Text = b.Title; cost++; }
            if (b.Line2 != bv.Line2Text) { bv.Line2Text = b.Line2; bv.Line2.Text = b.Line2; cost++; }
            bool two = b.Line2.Length > 0;
            if (two != bv.TwoLines || bv.Bucket == -2)
            {
                bv.TwoLines = two;
                bv.Title.PositionY = two ? Fonts.Top(21f.Dp(), titlePx) : Fonts.CenteredTop(rowH / 2f, titlePx);
                bv.Line2.PositionY = Fonts.Top(38f.Dp(), linePx);
                bv.Bucket = -3; // the texts' width and lines are set again
            }
            UpdateBlock(bv, now);
            if (Stick(bv)) cost++;
            return cost;
        }

        BlockView NewBlock(Slot s)
        {
            var bv = new BlockView
            {
                Fill = new Surface(Surface.Kind.Flat, radius) { Veil = palette.Block },
                Bar = new View { BackgroundColor = Colors.C(palette.Progress) },
            };
            Ui.TopLeftPlaced(bv.Bar);
            bv.Bar.Hide();
            s.Fills.Add(bv.Fill);
            s.Fills.Add(bv.Bar);
            bv.Title = Labels.Label("", 14f, Fonts.SemiBold, palette.Text);
            bv.Title.PixelSize = titlePx;
            bv.Line2 = Labels.Label("", 11.5f, Fonts.Regular, palette.TextDim);
            bv.Line2.PixelSize = linePx;
            s.Texts.Add(bv.Title);
            s.Texts.Add(bv.Line2);
            return bv;
        }

        static void HideBlock(BlockView bv)
        {
            bv.Data = null;
            bv.Shown = false;
            bv.Fill.Hide();
            bv.Bar.Hide();
            bv.Title.Hide();
            bv.Line2.Hide();
            bv.Bucket = -2;
            bv.State = -2;
        }

        /// <summary>
        /// Running (lighter, its progress), past or without programme (calmer, a past title faint) or later; changes
        /// properties only when something differs.
        /// </summary>
        void UpdateBlock(BlockView bv, long now)
        {
            var b = bv.Data;
            if (b == null || !bv.Shown) return;
            bool fresh = bv.State == -2;
            bool running = b.Program != null && b.Start <= now && now < b.End;
            bool past = b.Program != null && b.End <= now;
            int state = running ? 1 : past || b.Program == null ? 2 : 0;
            if (state != bv.State)
            {
                bv.State = state;
                bv.Fill.Veil = state == 1 ? palette.BlockRunning : state == 2 ? palette.BlockPast : palette.Block;
            }
            if (fresh || past != bv.Past)
            {
                bv.Past = past;
                bv.Title.TextColor = Colors.C(past ? palette.TextFaint : palette.Text);
            }
            int barW = -1;
            if (running && b.Program.Id != WholeRow)
            {
                float px = Math.Max(bv.L, Math.Min(bv.R, (float)((now - windowStart) * pxPerMs)));
                barW = (int)Math.Max(0f, px - 1f.Dp() - (bv.L + 4f.Dp()));
            }
            if (barW == bv.BarW) return;
            bv.BarW = barW;
            if (barW <= 0) { bv.Bar.Hide(); return; }
            bv.Bar.Position = new Position(bv.L + 4f.Dp(), rowH - 3f.Dp(), 0f);
            bv.Bar.Size = new Size(barW, 1.5f.Dp(), 0f);
            bv.Bar.Show();
        }

        /// <summary>
        /// Text sticks to the visible left edge, so a long broadcast keeps its title in view; its width in 8 dp steps
        /// (Android's ellipsis buckets). Changes the labels only when the place or the step changed; true when their width
        /// changed (a label layout).
        /// </summary>
        bool Stick(BlockView bv)
        {
            if (bv.Data == null || !bv.Shown) return false;
            float visLeft = (float)((visFrom - windowStart) * pxPerMs);
            int tx = (int)Math.Round(Math.Max(bv.L, visLeft) + 10f.Dp());
            float avail = bv.R - tx - 8f.Dp();
            int bucket = avail < 18f.Dp() ? -1 : (int)(avail / 8f.Dp());
            bool sized = false;
            if (bucket != bv.Bucket)
            {
                bv.Bucket = bucket;
                if (bucket < 0) { bv.Title.Hide(); bv.Line2.Hide(); }
                else
                {
                    int tw = (int)(bucket * 8f.Dp());
                    bv.Title.Size2D = new Size2D(tw, (int)Fonts.LineHeight(titlePx));
                    bv.Line2.Size2D = new Size2D(tw, (int)Fonts.LineHeight(linePx));
                    bv.Title.Show();
                    if (bv.TwoLines) bv.Line2.Show(); else bv.Line2.Hide();
                    sized = true;
                }
            }
            if (tx != bv.TextX)
            {
                bv.TextX = tx;
                bv.Title.PositionX = tx;
                bv.Line2.PositionX = tx;
            }
            return sized;
        }

        void StickAll()
        {
            foreach (var s in slots)
                if (s.Row >= 0)
                    foreach (var bv in s.Blocks) if (bv.Data != null) Stick(bv);
        }

        /// <summary>The channel cells' glass samples the background where they rest now (a vertical scroll, the page moved).</summary>
        public void GlassMoved()
        {
            foreach (var s in slots) if (s.CellFill != null && s.Row >= 0) s.CellFill.GlassMoved();
        }

        /// <summary>Half-hour ticks with their times over the guide's hours, one per calm frame (a small pool).</summary>
        void BuildRuler()
        {
            ticksFor = windowStart;
            long gen = windowStart;
            int i = 0, n = (int)(GuideController.Hours * 2) + 1;
            foreach (var t in ticks) { t.tick.Hide(); t.label.Hide(); }
            Ui.Later(() =>
            {
                if (gen != ticksFor || !HasBody()) return false;
                if (ticks.Count <= i)
                {
                    var tk = new View { BackgroundColor = Colors.C(palette.Tick) };
                    Ui.TopLeftPlaced(tk);
                    var lb = Labels.Label("", 12.5f, Fonts.Medium, palette.TextDim);
                    lb.PixelSize = rulerPx;
                    rulerTrack.Add(tk);
                    rulerTrack.Add(lb);
                    ticks.Add((tk, lb));
                }
                long t = windowStart + i * 30 * Min;
                float x = (float)((t - windowStart) * pxPerMs);
                var (tick, label) = ticks[i];
                tick.Position = new Position(x, rulerH - 7f.Dp(), 0f);
                tick.Size = new Size(1f.Dp(), 7f.Dp(), 0f);
                label.Text = TimeText.Clock(t);
                label.Position = new Position((float)Math.Round(x + 6f.Dp()), Fonts.Top(rulerH - 10f.Dp(), rulerPx), 0f);
                tick.Show();
                label.Show();
                return ++i < n;
            });
        }
    }

    /// <summary>
    /// The guide's colours and type scale (the design's, <see cref="WatchPages.GuidePalette"/>): channel cells, blocks
    /// (running, past, focused), the now line and its dot, the ruler's ticks, three text colours, the focus rim and its
    /// dark outer edge (0: none); [edge] the guide's left/right edge, [titleSize] (titles, channel names) and [lineSize]
    /// (times, the ruler, numbers) in px, [focusRoom] the room the focus needs around a row (px).
    /// </summary>
    sealed class GuidePalette
    {
        public readonly uint Cell, CellFocus, Block, BlockRunning, BlockPast, BlockFocus, Progress, Now, NowLine, Tick, Text, TextDim, TextFaint,
            FocusRim, FocusOuter;
        public readonly float FocusWidth, TitleSize, LineSize;
        public readonly int Edge, FocusRoom;

        public GuidePalette(uint cell, uint cellFocus, uint block, uint blockRunning, uint blockPast, uint blockFocus, uint progress,
            uint now, uint nowLine, uint tick, uint text, uint textDim, uint textFaint, uint focusRim, float focusWidth, uint focusOuter,
            int edge, float titleSize, float lineSize, int focusRoom)
        {
            Cell = cell; CellFocus = cellFocus; Block = block; BlockRunning = blockRunning; BlockPast = blockPast; BlockFocus = blockFocus;
            Progress = progress; Now = now; NowLine = nowLine; Tick = tick; Text = text; TextDim = textDim; TextFaint = textFaint;
            FocusRim = focusRim; FocusWidth = focusWidth; FocusOuter = focusOuter; Edge = edge; TitleSize = titleSize; LineSize = lineSize;
            FocusRoom = focusRoom;
        }
    }
}
