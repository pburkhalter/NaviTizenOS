using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's one header line (Android's ui/focus/FocusHeader.kt; docs/designs.md → Fokus): at the left the path from Home
    /// to what shows („Home · Serien · Nordlicht“, <see cref="Screen.Crumbs"/>), every part a place to go back to (Left/Right
    /// walk it, OK goes there, no menus); in the middle a page's sections while it has some (<see cref="Screen.Sections"/>:
    /// whole — the current one in ink with its line, the others muted — and the path shrunk to its last part, unless the
    /// path has the focus: then the path stands whole and the sections fold to „‹ Filme ›“; Android a327713, owner
    /// 2026-12-05: „nur kollapsen …, wenn wir links das Menü fokussieren, damit es nie Platzprobleme gibt“); at the right search,
    /// settings, profile (Klar's three tools, 50 apart) and the time over the date, the same room on both sides of the thin
    /// divider (Android 8de8f19, 20098e2). A path wider than its room (up to the tools, or to the sections while they show)
    /// keeps Home and its last parts with „…“ between them, and its last part ellipsized when even that is too wide
    /// (Android draws the whole path; on Tizen Musik's „Lautsprecher gruppieren“ under a long album ran into the tools).
    ///
    /// Tizen: every view is made here, once, when the kit decorates the window (a pool of <see cref="MaxParts"/> parts and
    /// dots, <see cref="MaxSections"/> sections): <see cref="Show"/> only binds texts (through the label budget), widths
    /// (Roboto's metrics, no layout) and visibility, so a key that changes the path makes no view.
    /// </summary>
    sealed class FocusHeader : FixedLayer
    {
        /// <summary>The header's height (design px).</summary>
        public const float Height = 120f;
        /// <summary>A dot between two parts: its room.</summary>
        const float DotW = 30f;
        /// <summary>The path's parts (Home and up to seven places) and the page's sections made ahead.</summary>
        const int MaxParts = 8, MaxSections = 8;
        /// <summary>The room the path keeps from the tools and from the sections.</summary>
        const float PathGap = 40f;

        readonly Theme th;
        public readonly HeaderTool Search, Settings, Profile;
        /// <summary>The page's looks (Android's ViewsTool, „Darstellung“), left of search; shown only while the page has some.</summary>
        public readonly ViewsTool Views;
        /// <summary>The bell (owner 2026-12-04): the first of the tools, left of the views tool when a page has one.</summary>
        public readonly BellTool Bell;
        System.Action looks;
        /// <summary>The clock, the divider and the tools (Navi.Kit's, the same as the full-screen Start's).</summary>
        readonly ToolRow tools;
        readonly List<Part> parts = new List<Part>();
        readonly List<ImageView> dots = new List<ImageView>();
        readonly List<Part> sections = new List<Part>();
        /// <summary>„…“ for the parts left out of a path too wide for its room.</summary>
        readonly BaselineText more;
        float moreW;
        /// <summary>The path's parts and the sections shown now (a prefix of the pools).</summary>
        int partCount, sectionCount, sectionIndex = -1;
        IReadOnlyList<Crumb> crumbs = new Crumb[0];
        IReadOnlyList<Section> entries = new Section[0];
        /// <summary>Where Down from the header goes (the page's choice), else null: the nearest item below.</summary>
        public Func<IFocusItem> Down = () => null;
        /// <summary>Puts the focus on an item of the header (the kit asks the shell).</summary>
        public Func<IFocusItem, bool> Focus = _ => false;

        public FocusHeader(Theme th)
        {
            this.th = th;
            Size2D = new Size2D(Ui.W, (int)th.Px(Height));
            Views = new ViewsTool(th);
            tools = new ToolRow(th, this, th.CanvasW * th.Scale - th.Margin, extra: Views);
            Profile = tools.Profile;
            Settings = tools.Settings;
            Search = tools.Search;
            Bell = tools.Bell;
            Views.Ok = () => looks?.Invoke();
            foreach (var t in new FocusItem[] { Search, Settings, Profile, Views, Bell }) DownKey(t);
            for (int i = 0; i < MaxParts; i++)
            {
                if (i > 0)
                {
                    // The muted dot between two parts (design_dot: a white disc, tinted).
                    var d = Put(Basics.Picture("design_dot_22.png", (int)th.Px(6f), (int)th.Px(6f)), 0f, th.Px(72f - 3f), th.Px(6f), th.Px(6f));
                    Basics.Tint(d, th.Muted);
                    d.Hide();
                    dots.Add(d);
                }
                parts.Add(NewPart(i, section: false));
            }
            for (int i = 0; i < MaxSections; i++) sections.Add(NewPart(i, section: true));
            more = Text(th.Px(28f), th.Muted, 500, 0f, th.Px(72f) + th.Px(28f) * 0.36f, th.Px(40f), text: "…");
            moreW = Basics.Measure("…", th.Px(28f), 500);
            more.Hide();
            tools.Moved = Arrange;
        }

        Part NewPart(int index, bool section)
        {
            var p = Put(new Part(th, centred: section), 0f, th.Px(46f), th.Px(100f), th.Px(52f));
            p.Hide();
            p.Ok = () =>
            {
                if (section) { if (index < entries.Count) entries[index].Go(p); }
                else if (index == 0) home?.Go();
                else if (index - 1 < crumbs.Count) crumbs[index - 1].Go();
            };
            p.FocusChanged += (_, __) => Arrange();
            DownKey(p);
            return p;
        }

        Crumb home;

        void DownKey(FocusItem item) =>
            item.Keys = k => k == "Down" && Down() is IFocusItem d && Focus(d);

        /// <summary>The minute (the shell's ticker): the time, and the date when the day changed.</summary>
        public void Tick() => tools.Tick();

        /// <summary>The profile tool: the active profile's initial while there are several (I1), else the person glyph.</summary>
        public void ProfileInitial() => tools.ProfileInitial();

        /// <summary>
        /// The path [home] + [path] (the last part is where the page is: bright; the others lead back: muted; [home] null:
        /// no path, a page that draws its own title there) and the page's [sections] (null: none). Binds the pool's texts
        /// and widths; no view is made.
        /// </summary>
        public void Show(Crumb home, IReadOnlyList<Crumb> path, Sections sections, System.Action views = null)
        {
            looks = views;
            tools.ShowExtra(views != null);
            this.home = home;
            crumbs = Distinct(path);
            path = crumbs;
            partCount = home == null ? 0 : Math.Min(MaxParts, 1 + path.Count);
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (i >= partCount) { p.Hide(); if (i > 0) dots[i - 1].Hide(); continue; }
                p.Bind(i == 0 ? home.Label : path[i - 1].Label, here: i == partCount - 1);
            }
            entries = (IReadOnlyList<Section>)sections?.Entries ?? new Section[0];
            sectionCount = Math.Min(MaxSections, entries.Count);
            sectionIndex = sections?.Active ?? -1;
            for (int i = 0; i < this.sections.Count; i++)
            {
                var s = this.sections[i];
                if (i >= sectionCount) { s.Hide(); continue; }
                s.Bind(entries[i].Label, here: i == sectionIndex);
            }
            Arrange();
        }

        /// <summary>
        /// [path] without a part named like the next one (Musik's player under its album: „Flussabwärts · Flussabwärts“);
        /// the later one stays, as it leads back to the nearer view.
        /// </summary>
        static IReadOnlyList<Crumb> Distinct(IReadOnlyList<Crumb> path)
        {
            if (path == null) return new Crumb[0];
            bool twice = false;
            for (int i = 1; i < path.Count; i++) twice |= path[i].Label == path[i - 1].Label;
            if (!twice) return path;
            var kept = new List<Crumb>(path.Count);
            for (int i = 0; i < path.Count; i++) if (i + 1 >= path.Count || path[i].Label != path[i + 1].Label) kept.Add(path[i]);
            return kept;
        }

        /// <summary>
        /// Places the parts for the focus: with sections the path shrinks to its last part unless the focus is on it, and
        /// the sections stand whole (the current one chosen) unless the path has the focus, then only the current one with
        /// its ‹ › (Android's arrange, without its 160 ms move: the views only move and show, none is made).
        /// A path wider than its room leaves out the parts after Home („…“ in their place) and, still too wide, ellipsizes
        /// its last part.
        /// </summary>
        void Arrange()
        {
            if (parts.Count == 0) return;
            bool inPath = false;
            for (int i = 0; i < partCount; i++) inPath |= parts[i].Focused;
            bool compactPath = sectionCount > 0 && !inPath, compactSections = inPath;
            float y = th.Px(46f);
            float total = 0f;
            for (int i = 0; i < sectionCount; i++) if (!compactSections || i == sectionIndex) total += sections[i].Wanted;
            float x = (th.CanvasW * th.Scale - total) / 2;
            float limit = tools.Left - th.Px(PathGap);
            if (total > 0f) limit = Math.Min(limit, x - th.Px(PathGap / 2));
            for (int i = 0; i < sectionCount; i++)
            {
                var s = sections[i];
                if (compactSections && i != sectionIndex) { s.Hide(); continue; }
                s.Hint = compactSections;
                s.Chosen = !compactSections && i == sectionIndex;
                s.Show();
                Move(s, x, y);
                x += s.Wanted;
            }
            // The parts shown: all, or the last alone; too wide, Home, „…“ and as many of the last ones as fit.
            float start = th.Margin - th.Px(Part.Inset), dot = th.Px(DotW);
            int first = compactPath ? Math.Max(0, partCount - 1) : 0, from = first + 1;
            int lastIndex = partCount - 1;
            for (int i = 0; i < lastIndex; i++) parts[i].Clamp(float.MaxValue);
            float width = start;
            for (int i = first; i < partCount; i++) width += parts[i].Full + (i > first ? dot : 0f);
            bool gap = false;
            float ellipsis = moreW + 2 * th.Px(Part.Inset) + dot;
            if (!compactPath && width > limit && partCount > 2)
            {
                // Home · … · then the last parts, from the end, while they fit.
                gap = true;
                float w = start + parts[0].Wanted + dot + ellipsis + parts[lastIndex].Full;
                from = lastIndex;
                while (from - 1 > 0 && w + parts[from - 1].Wanted + dot <= limit) { from--; w += parts[from].Wanted + dot; }
            }
            if (partCount > 0)
            {
                // The last part gets the room left (ellipsized when even Home · … · it is too wide).
                float before = start;
                if (!compactPath && lastIndex > 0)
                {
                    before += parts[0].Wanted + dot + (gap ? ellipsis : 0f);
                    for (int i = gap ? from : 1; i < lastIndex; i++) before += parts[i].Wanted + dot;
                }
                parts[lastIndex].Clamp(Math.Max(th.Px(120f), limit - before));
            }
            x = start;
            int d = 0;
            for (int i = 0; i < partCount; i++)
            {
                bool shown = compactPath ? i == lastIndex : !gap || i == 0 || i >= from;
                var p = parts[i];
                if (!shown) { p.Hide(); continue; }
                if (i > first)
                {
                    PlaceDot(d++, x);
                    x += dot;
                }
                p.Hint = compactPath;
                p.Show();
                Move(p, x, y);
                x += p.Wanted;
                if (gap && i == 0)
                {
                    PlaceDot(d++, x);
                    x += dot;
                    more.Position2D = new Position2D((int)(x + th.Px(Part.Inset)), (int)more.PositionY);
                    x += moreW + 2 * th.Px(Part.Inset);
                }
            }
            if (gap) more.Show(); else more.Hide();
            for (; d < dots.Count; d++) dots[d].Hide();
        }

        void PlaceDot(int index, float x)
        {
            var d = dots[index];
            d.Position2D = new Position2D((int)(x + th.Px(DotW / 2 - 3f)), (int)th.Px(72f - 3f));
            d.Show();
        }

        /// <summary>The items the focus may move to: the shown parts, sections and tools (left to right).</summary>
        public void Focusables(List<IFocusItem> into)
        {
            if (!Visibility) return;
            for (int i = 0; i < partCount; i++) if (parts[i].Visibility) into.Add(parts[i]);
            for (int i = 0; i < sectionCount; i++) if (sections[i].Visibility) into.Add(sections[i]);
            tools.Focusables(into);
        }

        /// <summary>The path's last part (where Up from a page's top row arrives), or null.</summary>
        public IFocusItem LastPart => partCount > 0 && Visibility ? parts[partCount - 1] : null;

        /// <summary>Whether [item] is one of the path's parts.</summary>
        public bool IsPart(IFocusItem item)
        {
            for (int i = 0; i < partCount; i++) if (parts[i] == item) return true;
            return false;
        }

        /// <summary>Whether [item] is one of the header's items (a part, a section or a tool).</summary>
        public bool Owns(IFocusItem item)
        {
            if (item == null) return false;
            for (int i = 0; i < partCount; i++) if (parts[i] == item) return true;
            for (int i = 0; i < sectionCount; i++) if (sections[i] == item) return true;
            return item == Bell || item == Views || item == Search || item == Settings || item == Profile;
        }

        /// <summary>One of the sections holds the focus.</summary>
        public bool SectionHasFocus
        {
            get
            {
                for (int i = 0; i < sectionCount; i++) if (sections[i].Focused) return true;
                return false;
            }
        }

        /// <summary>The active section's part while it shows, else null.</summary>
        public IFocusItem SectionPart => sectionIndex >= 0 && sectionIndex < sectionCount && sections[sectionIndex].Visibility && Visibility
            ? sections[sectionIndex] : null;

        /// <summary>The views tool (Android's ViewsTool): four squares, focused a solid disc with them dark (like the path's parts).</summary>
        public sealed class ViewsTool : FocusItem
        {
            readonly ImageView fill, sign;

            public ViewsTool(Theme th) : base(th, bare: true)
            {
                Name = T("view.panel");
                FairyX = 0.85f;
                FairyY = 0.1f;
                FairyScale = 0.34f;
                fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(24f))));
                Basics.Tint(fill, th.FocusSolid ?? th.Ink);
                fill.Hide();
                sign = AddOver(Basics.Placed(new ImageView(Ui.Res(Ui.Icon("apps")))));
                Basics.Tint(sign, th.Ink);
            }

            protected override void Sized()
            {
                Radius = BoxH / 2;
                Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
                float s = (float)Math.Round(BoxW * 0.54f);
                Basics.Frame(sign, BoxX + (BoxW - s) / 2, BoxY + (BoxH - s) / 2, s, s);
            }

            protected override void OnFocus(bool on)
            {
                if (on) fill.Show(); else fill.Hide();
                Basics.Tint(sign, on ? Th.FocusInk : Th.Ink);
            }
        }

        /// <summary>
        /// One part of the path or of the sections: its name; the place shown bright, the others muted; focused it fills
        /// with the design's solid colour and its text turns dark (the design's focus for controls); the current section
        /// among the whole row has a 3 px line under its text while not focused (<see cref="Chosen"/>, Fokus's chosen tab
        /// like <see cref="TextTab"/>). Collapsed (the path
        /// shrunk to its last part, the sections to the active one) it shows Android's small › after its name, a section
        /// also ‹ before it (<see cref="Hint"/>). Its views are made once.
        /// </summary>
        sealed class Part : FocusItem
        {
            /// <summary>The text's distance from the pill's edge (the pill reaches left of the margin by as much).</summary>
            public const float Inset = 16f;
            const float TextPx = 28f;
            /// <summary>
            /// Android's drawChevron: the › 8 px after the label (the ‹ 8 px before it), 4 wide; the baked pictures'
            /// size and the tip in them (design.py CARET_TIP).
            /// </summary>
            const float CaretGap = 8f, CaretW = 4f;
            const int CaretPicW = 8, CaretPicH = 12, CaretTipX = 6, CaretTipY = 6;
            readonly ImageView fill;
            readonly BaselineText text;
            /// <summary>The › after the label and, for a section, the ‹ before it (muted, shown while <see cref="Hint"/>).</summary>
            readonly ImageView after, before;
            /// <summary>The chosen section's line under its text.</summary>
            readonly View line;
            bool here, hint, chosen;
            string label = "";
            float labelW;

            public Part(Theme th, bool centred) : base(th, bare: true)
            {
                FairyX = 0.9f;
                FairyY = 0f;
                FairyScale = 0.36f;
                fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(26f))));
                Basics.Tint(fill, th.FocusSolid ?? th.Ink);
                fill.Hide();
                text = AddOver(new BaselineText(th.Px(TextPx), th.Muted, 500));
                line = AddOver(Basics.Box(1, 1));
                line.BackgroundColor = Colors.C(th.Ink);
                line.Hide();
                after = AddOver(Caret(th, "right"));
                if (centred) before = AddOver(Caret(th, "left"));
            }

            static ImageView Caret(Theme th, string side)
            {
                var v = Basics.Picture($"design_caret_{side}.png", (int)th.Px(CaretPicW), (int)th.Px(CaretPicH));
                Basics.Tint(v, th.Muted);
                v.Hide();
                return v;
            }

            /// <summary>
            /// Collapsed (Android's hint): the › after the label (and a section's ‹ before it) show; the pill keeps its
            /// width (they sit in its inset).
            /// </summary>
            public bool Hint
            {
                set
                {
                    if (value == hint) return;
                    hint = value;
                    PlaceCarets();
                }
            }

            /// <summary>The current section while the sections stand whole: its line under the text (not while focused).</summary>
            public bool Chosen
            {
                set
                {
                    if (value == chosen) return;
                    chosen = value;
                    Restyle();
                }
            }

            void PlaceLine()
            {
                if (BoxH <= 0) return;
                Basics.Frame(line, BoxX + Th.Px(Inset), BoxY + BoxH - Th.Px(4f), Math.Max(1f, labelW), Th.Px(3f));
            }

            void PlaceCarets()
            {
                if (!hint || BoxH <= 0) { after.Hide(); before?.Hide(); return; }
                float cy = BoxY + BoxH / 2, tipX = Th.Px(CaretTipX), tipY = Th.Px(CaretTipY);
                // › : its tip CaretW past the line's start, CaretGap after the label; ‹ : CaretW before the line's start.
                float tip = BoxX + Th.Px(Inset) + labelW + Th.Px(CaretGap) + Th.Px(CaretW);
                after.Position2D = new Position2D((int)Math.Round(tip - tipX), (int)Math.Round(cy - tipY));
                after.Show();
                if (before == null) return;
                float left = BoxX + Th.Px(Inset) - Th.Px(CaretGap) - Th.Px(CaretW);
                before.Position2D = new Position2D((int)Math.Round(left - (Th.Px(CaretPicW) - tipX)), (int)Math.Round(cy - tipY));
                before.Show();
            }

            /// <summary>The pill's width for its label.</summary>
            public float Wanted { get; private set; }

            public void Bind(string l, bool here)
            {
                label = l ?? "";
                Name = label;
                this.here = here;
                full = Basics.Measure(label, Th.Px(TextPx), 500) + 2 * Th.Px(Inset);
                clamp = -1f;
                Clamp(float.MaxValue);
                Restyle();
            }

            float full, clamp = -1f;

            /// <summary>The pill's width for its whole label.</summary>
            public float Full => full;

            /// <summary>At most [max] wide: the label ellipsized (Roboto's widths) when it is wider.</summary>
            public void Clamp(float max)
            {
                if (max == clamp) return;
                clamp = max;
                float w = full;
                string shown = label;
                if (full > max)
                {
                    shown = Basics.Fit(label, Th.Px(TextPx), 500, max - 2 * Th.Px(Inset));
                    w = Basics.Measure(shown, Th.Px(TextPx), 500) + 2 * Th.Px(Inset);
                }
                text.Set(shown);
                labelW = w - 2 * Th.Px(Inset);
                if (w != Wanted) { Wanted = w; SetSize((int)Math.Ceiling(w), (int)Th.Px(52f)); }
                PlaceCarets();
                PlaceLine();
            }

            protected override void Sized()
            {
                Radius = BoxH / 2;
                Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
                text.Place(BoxX + Th.Px(Inset), BoxY + BoxH / 2 + Th.Px(TextPx) * 0.36f, Math.Max(1f, BoxW - Th.Px(Inset)));
                PlaceCarets();
                PlaceLine();
            }

            protected override void OnFocus(bool on) => Restyle();

            void Restyle()
            {
                if (Focused) fill.Show(); else fill.Hide();
                if (chosen && !Focused) line.Show(); else line.Hide();
                text.Color = Focused ? (Th.FocusSolid.HasValue ? Th.FocusInk : Th.Light) : here ? Th.Ink : Th.Muted;
            }
        }
    }
}
