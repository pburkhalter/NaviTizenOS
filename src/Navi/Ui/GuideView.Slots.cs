using System;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    // The guide's slots: the views of the visible rows plus one screen ahead, filled in budgeted steps.
    partial class GuideView
    {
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
}
