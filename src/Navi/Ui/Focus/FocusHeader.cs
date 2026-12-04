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
    /// the active one alone until the focus comes to them, the path then shrinks to its last part); at the right search,
    /// settings, profile (Klar's three tools, 50 apart) and the time over the date, the same room on both sides of the thin
    /// divider (Android 8de8f19, 20098e2).
    ///
    /// Tizen: every view is made here, once, when the kit decorates the window (a pool of <see cref="MaxParts"/> parts and
    /// dots, <see cref="MaxSections"/> sections): <see cref="Show"/> only binds texts (through the label budget), widths
    /// (Roboto's metrics, no layout) and visibility, so a key that changes the path makes no view.
    /// </summary>
    sealed class FocusHeader : FixedLayer
    {
        /// <summary>The header's height (design px).</summary>
        public const float Height = 120f;
        /// <summary>The tools' distance (Klar's header: about 50).</summary>
        const float ToolGap = 50f;
        /// <summary>The room on both sides of the divider.</summary>
        const float DividerGap = 22f;
        /// <summary>A dot between two parts: its room.</summary>
        const float DotW = 30f;
        /// <summary>The path's parts (Home and up to seven places) and the page's sections made ahead.</summary>
        const int MaxParts = 8, MaxSections = 8;

        readonly Theme th;
        public readonly HeaderTool Search, Settings, Profile;
        /// <summary>The page's looks (Android's ViewsTool, „Darstellung“), left of search; shown only while the page has some.</summary>
        public readonly ViewsTool Views;
        /// <summary>The bell (owner 2026-12-04): the first of the tools, left of the views tool when a page has one.</summary>
        public readonly BellTool Bell;
        float toolsFirst;
        System.Action looks;
        readonly FocusClock clock;
        readonly View divider;
        readonly List<Part> parts = new List<Part>();
        readonly List<ImageView> dots = new List<ImageView>();
        readonly List<Part> sections = new List<Part>();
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
            float r = th.Px(24f), cy = th.Px(72f);
            clock = Put(new FocusClock(th), 0f, th.Px(40f), th.Px(10f), th.Px(64f));
            divider = Put(new View { BackgroundColor = Colors.C((th.Muted & 0xFFFFFF) | 0x80000000u) }, 0f, th.Px(58f), th.Px(2f), th.Px(28f));
            Profile = Item(new HeaderTool(th, HeaderTool.Profile, T("profile")), 0f, cy - r, 2 * r, 2 * r);
            Settings = Item(new HeaderTool(th, HeaderTool.Settings, T("settings.title")), 0f, cy - r, 2 * r, 2 * r);
            Search = Item(new HeaderTool(th, HeaderTool.Search, T("topbar.search")), 0f, cy - r, 2 * r, 2 * r);
            Views = Item(new ViewsTool(th), 0f, cy - r, 2 * r, 2 * r);
            Views.Hide();
            Views.Ok = () => looks?.Invoke();
            Bell = Item(new BellTool(th), 0f, cy - r, 2 * r, 2 * r);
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
            clock.WidthChanged = PlaceTools;
            clock.Update();
        }

        Part NewPart(int index, bool section)
        {
            var p = Put(new Part(th), 0f, th.Px(46f), th.Px(100f), th.Px(52f));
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

        /// <summary>The clock's text width changed (today's date, once a day): the divider and the tools follow it.</summary>
        void PlaceTools(float w)
        {
            float right = th.CanvasW * th.Scale - th.Margin, gap = th.Px(DividerGap), r = th.Px(24f), cy = th.Px(72f);
            float divX = right - w - gap;
            Basics.Frame(clock, right - w, th.Px(40f), w, th.Px(64f));
            clock.Laid(w);
            divider.Position2D = new Position2D((int)divX, (int)th.Px(58f));
            float first = divX - gap - r;
            Move(Profile, first - r, cy - r);
            Move(Settings, first - th.Px(ToolGap) - r, cy - r);
            Move(Search, first - 2 * th.Px(ToolGap) - r, cy - r);
            Move(Views, first - 3 * th.Px(ToolGap) - r, cy - r);
            toolsFirst = first;
            PlaceBell();
        }

        /// <summary>The bell left of the last tool shown (the views tool only while the page has looks).</summary>
        void PlaceBell()
        {
            float r = th.Px(24f), tools = Views.Visibility ? 4 : 3;
            Move(Bell, toolsFirst - tools * th.Px(ToolGap) - r, th.Px(72f) - r);
        }

        /// <summary>The minute (the shell's ticker): the time, and the date when the day changed.</summary>
        public void Tick() => clock.Update();

        /// <summary>
        /// The path [home] + [path] (the last part is where the page is: bright; the others lead back: muted; [home] null:
        /// no path, a page that draws its own title there) and the page's [sections] (null: none). Binds the pool's texts
        /// and widths; no view is made.
        /// </summary>
        public void Show(Crumb home, IReadOnlyList<Crumb> path, Sections sections, System.Action views = null)
        {
            looks = views;
            if (Views.Visibility != (views != null)) { if (views != null) Views.Show(); else Views.Hide(); PlaceBell(); }
            this.home = home;
            crumbs = path;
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
        /// Places the parts for the focus: with sections the path shrinks to its last part unless the focus is on it, and
        /// the sections show only the active one unless the focus is on them (Android's arrange, without its 160 ms move).
        /// </summary>
        void Arrange()
        {
            bool inPath = false, inSections = false;
            for (int i = 0; i < partCount; i++) inPath |= parts[i].Focused;
            for (int i = 0; i < sectionCount; i++) inSections |= sections[i].Focused;
            bool compactPath = sectionCount > 0 && !inPath, compactSections = !inSections;
            float x = th.Margin - th.Px(Part.Inset), y = th.Px(46f);
            for (int i = 0; i < partCount; i++)
            {
                bool shown = !compactPath || i == partCount - 1;
                var p = parts[i];
                if (i > 0)
                {
                    var d = dots[i - 1];
                    if (shown && !compactPath) { d.Position2D = new Position2D((int)(x + th.Px(DotW / 2 - 3f)), (int)th.Px(72f - 3f)); d.Show(); x += th.Px(DotW); }
                    else d.Hide();
                }
                if (!shown) { p.Hide(); continue; }
                p.Show();
                Move(p, x, y);
                x += p.Wanted;
            }
            float total = 0f;
            for (int i = 0; i < sectionCount; i++) if (!compactSections || i == sectionIndex) total += sections[i].Wanted;
            x = (th.CanvasW * th.Scale - total) / 2;
            for (int i = 0; i < sectionCount; i++)
            {
                var s = sections[i];
                if (compactSections && i != sectionIndex) { s.Hide(); continue; }
                s.Show();
                Move(s, x, y);
                x += s.Wanted;
            }
        }

        /// <summary>The items the focus may move to: the shown parts, sections and tools (left to right).</summary>
        public void Focusables(List<IFocusItem> into)
        {
            if (!Visibility) return;
            for (int i = 0; i < partCount; i++) if (parts[i].Visibility) into.Add(parts[i]);
            for (int i = 0; i < sectionCount; i++) if (sections[i].Visibility) into.Add(sections[i]);
            into.Add(Bell);
            if (Views.Visibility) into.Add(Views);
            into.Add(Search);
            into.Add(Settings);
            into.Add(Profile);
        }

        /// <summary>The path's last part (where Up from a page's top row arrives), or null.</summary>
        public IFocusItem LastPart => partCount > 0 && Visibility ? parts[partCount - 1] : null;

        /// <summary>Whether [item] is one of the path's parts.</summary>
        public bool IsPart(IFocusItem item)
        {
            for (int i = 0; i < partCount; i++) if (parts[i] == item) return true;
            return false;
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

        /// <summary>
        /// One part of the path or of the sections: its name; the place shown bright, the others muted; focused it fills
        /// with the design's solid colour and its text turns dark (the design's focus for controls). Its views are made once.
        /// </summary>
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

        sealed class Part : FocusItem
        {
            /// <summary>The text's distance from the pill's edge (the pill reaches left of the margin by as much).</summary>
            public const float Inset = 16f;
            const float TextPx = 28f;
            readonly ImageView fill;
            readonly BaselineText text;
            bool here;
            string label = "";

            public Part(Theme th) : base(th, bare: true)
            {
                FairyX = 0.9f;
                FairyY = 0f;
                FairyScale = 0.36f;
                fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(26f))));
                Basics.Tint(fill, th.FocusSolid ?? th.Ink);
                fill.Hide();
                text = AddOver(new BaselineText(th.Px(TextPx), th.Muted, 500));
            }

            /// <summary>The pill's width for its label.</summary>
            public float Wanted { get; private set; }

            public void Bind(string l, bool here)
            {
                label = l ?? "";
                Name = label;
                this.here = here;
                text.Set(label);
                float w = Basics.Measure(label, Th.Px(TextPx), 500) + 2 * Th.Px(Inset);
                if (w != Wanted) { Wanted = w; SetSize((int)Math.Ceiling(w), (int)Th.Px(52f)); }
                Restyle();
            }

            protected override void Sized()
            {
                Radius = BoxH / 2;
                Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
                text.Place(BoxX + Th.Px(Inset), BoxY + BoxH / 2 + Th.Px(TextPx) * 0.36f, Math.Max(1f, BoxW - Th.Px(Inset)));
            }

            protected override void OnFocus(bool on) => Restyle();

            void Restyle()
            {
                if (Focused) fill.Show(); else fill.Hide();
                text.Color = Focused ? (Th.FocusSolid.HasValue ? Th.FocusInk : Th.Light) : here ? Th.Ink : Th.Muted;
            }
        }
    }

    /// <summary>The time (26 px) over the date (18 px, muted), right-aligned; told the minute by the shell's ticker.</summary>
    sealed class FocusClock : View, ISized
    {
        readonly Theme th;
        readonly BaselineText time, date;
        int day = -1;
        float width;

        /// <summary>The text's width changed (today's date, once a day): the header places its tools for it.</summary>
        public Action<float> WidthChanged;

        public FocusClock(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            time = new BaselineText(th.Px(26f), th.Ink, 400, HorizontalAlignment.End);
            date = new BaselineText(th.Px(18f), th.Muted, 400, HorizontalAlignment.End);
            Add(time);
            Add(date);
        }

        public void SetSize(int w, int h) => Size2D = new Size2D(w, h);

        /// <summary>The header gave it [w]: both lines end at its right edge.</summary>
        public void Laid(float w)
        {
            time.Place(w, th.Px(28f), w);
            date.Place(w, th.Px(54f), w);
        }

        /// <summary>Shows the time now; the date's text (and the tools' place) only when the day changed.</summary>
        public void Update()
        {
            var now = Clock.Now;
            time.Set(now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            if (now.DayOfYear == day) return;
            day = now.DayOfYear;
            // „Fr., 4. Dezember“: the pattern adds the abbreviation's dot, which some ICU versions already have.
            var d = Navi.Core.I18n.Format(Clock.NowMs, "format.weekday_day_month").Replace("..", ".");
            date.Set(d);
            // Klar's spacing (owner 2026-12-01): the same room on both sides of the divider, for today's text.
            float w = Math.Max(Basics.Measure("00:00", th.Px(26f)), Basics.Measure(d, th.Px(18f))) + th.Px(2f);
            if (w == width) return;
            width = w;
            WidthChanged?.Invoke(w);
        }
    }
}
