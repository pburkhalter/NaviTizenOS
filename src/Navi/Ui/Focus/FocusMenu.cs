using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's list of further ways (Android's ui/focus Menu in FocusWatchDetails.kt: the details' „…“, the overviews' and
    /// the episodes' „Darstellung“): rows on a dark panel, a hairline between groups (an <see cref="Entry"/> without a
    /// label); focused a row fills solid with dark text. Up/Down stay inside, OK runs the row and closes the list, Back
    /// closes it (the page's Dismiss); a row with a <see cref="Entry.Step"/> is a choice („Sortierung ‹ Name ›“): Left/Right
    /// and OK step its value and the list stays open.
    ///
    /// Tizen: its rows and hairlines are made once with the page (built ahead), so opening it only binds texts and places
    /// (no view in the key's frame); it keeps the focus inside as an <see cref="IFocusMover"/>.
    /// </summary>
    sealed class FocusMenu : FixedLayer, IFocusMover
    {
        const float RowH = 58f, Inset = 12f, LineRoom = 17f, Radius = 18f;

        /// <summary>
        /// A row: OK runs [run] and closes the list; with [step] the row is a choice: Left/Right and OK step its value (−1/+1),
        /// [step] answers the new value's name, the list stays open. A label null: a hairline between groups.
        /// </summary>
        public sealed class Entry
        {
            public readonly string Label;
            public readonly Func<int, string> Step;
            public readonly Action Run;
            public string Hint;

            public Entry(string label, string hint = "", Func<int, string> step = null, Action run = null)
            {
                Label = label;
                Hint = hint ?? "";
                Step = step;
                Run = run;
            }

            /// <summary>A hairline between two groups of rows.</summary>
            public static Entry Line() => new Entry(null);
        }

        readonly Theme th;
        readonly ImageView panel;
        readonly List<Row> rows = new List<Row>();
        readonly List<View> lines = new List<View>();
        int shownRows;
        Action onClose;

        /// <summary>A list of at most [maxRows] rows and [maxLines] hairlines (made now, hidden).</summary>
        public FocusMenu(Theme th, int maxRows, int maxLines)
        {
            this.th = th;
            // Light mode: the light page's grey (`top`), so the white selection stands out (Android 275136f: „Selektion
            // bleibt hell“) as on the settings rows.
            bool light = th.Mode == Designs.Light;
            panel = Basics.NinePatch(Basics.Fill(th.Px(Radius)));
            Basics.Tint(panel, light ? th.Top : th.Sheet);
            Add(panel);
            for (int i = 0; i < maxRows; i++)
            {
                var r = new Row(th, this);
                r.Hide();
                rows.Add(r);
                Add(r);
            }
            for (int i = 0; i < maxLines; i++)
            {
                var l = Basics.Box(1, 1);
                l.BackgroundColor = Colors.C(th.Divider);
                l.Hide();
                lines.Add(l);
                Add(l);
            }
            Hide();
        }

        /// <summary>Open now.</summary>
        public bool IsOpen => Visibility;

        /// <summary>
        /// Binds [entries] at [width] (design px) and answers the list's height (px); the caller places it (<see cref="Show"/>
        /// at its place) and puts the focus on <see cref="FocusFirst"/>. [close] runs when a row's action closes it.
        /// </summary>
        public float Bind(IReadOnlyList<Entry> entries, float width, Action close)
        {
            onClose = close;
            float w = th.Px(width), y = th.Px(Inset), rowW = w - 2 * th.Px(Inset);
            int r = 0, l = 0;
            foreach (var e in entries)
            {
                if (e.Label == null)
                {
                    if (l < lines.Count)
                    {
                        var line = lines[l++];
                        line.Position2D = new Position2D((int)th.Px(24f), (int)(y + th.Px(8f)));
                        line.Size2D = new Size2D((int)(w - th.Px(48f)), Math.Max(1, (int)th.Px(1f)));
                        line.Show();
                    }
                    y += th.Px(LineRoom);
                    continue;
                }
                if (r >= rows.Count) break;
                var row = rows[r++];
                row.Bind(e);
                Ui.TopLeftPlaced(row);
                row.Position2D = new Position2D((int)th.Px(Inset), (int)y);
                row.SetSize((int)rowW, (int)th.Px(RowH));
                row.Show();
                y += th.Px(RowH);
            }
            shownRows = r;
            for (; r < rows.Count; r++) { rows[r].Hide(); rows[r].Payload = null; }
            for (; l < lines.Count; l++) lines[l].Hide();
            float h = y + th.Px(Inset);
            panel.Position2D = new Position2D(0, 0);
            panel.Size2D = new Size2D((int)w, (int)h);
            Size2D = new Size2D((int)w, (int)h);
            return h;
        }

        /// <summary>The first row (the list's first focus).</summary>
        public FocusItem First => shownRows > 0 ? rows[0] : null;

        /// <summary>The row bound to [e] (a list bound again keeps the focus on its entry), null when it shows none.</summary>
        public FocusItem RowOf(Entry e)
        {
            for (int i = 0; i < shownRows; i++) if (ReferenceEquals(rows[i].Entry, e)) return rows[i];
            return null;
        }

        public void Close()
        {
            Hide();
            onClose = null;
        }

        /// <summary>OK on a row: a choice steps, an action closes the list first and runs.</summary>
        void Choose(Row r)
        {
            var e = r.Entry;
            if (e == null) return;
            if (e.Step != null) { e.Hint = e.Step(1); r.Rebind(); return; }
            var close = onClose;
            close?.Invoke();
            e.Run?.Invoke();
        }

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            if (!(focused is Row r) || !Owns(r)) return null;
            int i = rows.IndexOf(r);
            switch (dir)
            {
                case FocusDir.Up: return i > 0 ? rows[i - 1] : (IFocusItem)r;
                case FocusDir.Down: return i + 1 < shownRows ? rows[i + 1] : (IFocusItem)r;
                default:
                    if (r.Entry?.Step != null) { r.Entry.Hint = r.Entry.Step(dir == FocusDir.Left ? -1 : 1); r.Rebind(); }
                    return r;
            }
        }

        public bool Owns(IFocusItem item) => item is Row r && rows.Contains(r);

        /// <summary>One row: its label at the left, its value (a choice: „‹ value ›“) at the right; focused a solid fill.</summary>
        sealed class Row : FocusItem
        {
            readonly FocusMenu menu;
            readonly ImageView fill;
            readonly BaselineText label, hint;
            readonly uint focusInk;

            public Entry Entry => Payload as Entry;

            public Row(Theme th, FocusMenu menu) : base(th, bare: true)
            {
                this.menu = menu;
                FairyX = 0.94f;
                FairyY = 0.1f;
                FairyScale = 0.4f;
                fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(12f))));
                Basics.Tint(fill, th.FocusSolid ?? th.Ink);
                fill.Hide();
                focusInk = th.FocusSolid.HasValue ? th.FocusInk : th.Light;
                label = AddOver(new BaselineText(th.Px(23f), th.Ink, 400));
                hint = AddOver(new BaselineText(th.Px(20f), th.Muted, 400, HorizontalAlignment.End));
                Ok = () => menu.Choose(this);
            }

            public void Bind(Entry e)
            {
                Payload = e;
                Name = e.Label;
                label.Set(e.Label);
                Rebind();
            }

            /// <summary>The value again (a choice stepped).</summary>
            public void Rebind()
            {
                var e = Entry;
                if (e == null) return;
                hint.Set(e.Step != null ? "‹  " + e.Hint + "  ›" : e.Hint ?? "");
                if (BoxW > 0) Sized();
                Tint();
            }

            protected override void Sized()
            {
                Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
                float base_ = BoxY + BoxH / 2 + Th.Px(23f) * 0.36f;
                bool alone = Entry == null || Entry.Step == null && string.IsNullOrEmpty(Entry.Hint);
                label.Place(BoxX + Th.Px(20f), base_, alone ? BoxW - Th.Px(40f) : BoxW * 0.62f);
                hint.Place(BoxX + BoxW - Th.Px(20f), BoxY + BoxH / 2 + Th.Px(20f) * 0.36f, BoxW * 0.5f);
            }

            protected override void OnFocus(bool on)
            {
                if (on) fill.Show(); else fill.Hide();
                Tint();
            }

            void Tint()
            {
                label.Color = Focused ? focusInk : Th.Ink;
                hint.Color = Focused ? focusInk : Entry?.Step != null ? Th.Ink : Th.Muted;
            }
        }
    }
}
