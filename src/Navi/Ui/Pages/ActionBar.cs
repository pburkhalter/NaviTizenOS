using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// One button of the <see cref="ActionBar"/> (owner 2026-11-29, K1, drafts c1/c2; Android's BarButton): a 64 px circle
    /// with its line icon, the primary light like the design's primary pill and always a pill with its whole label (owner's
    /// refinement: „▷ Weiterschauen S2 · F4“ reads wherever the focus is); focused a circle grows into a pill with its whole
    /// label (never cut) and the light seam. [On] shows a state the action turns off (saved: the bookmark filled; watched:
    /// an ink disc with a light tick). Its label is laid out when it changes and only shown while it is <see cref="Wide"/>,
    /// so a focus step lays out no text.
    /// </summary>
    sealed class BarButton : FocusItem
    {
        readonly ImageView fill, icon;
        ImageView disc;
        readonly BaselineText text;
        string label = "", iconName = "", shownIcon;
        bool primary, on, showLabel, quiet;
        uint tint;

        public BarButton(Theme th) : base(th, seam: true)
        {
            Radius = th.ButtonHeight / 2;
            FairyX = 0.5f; FairyY = 0f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Restyle();
            icon = AddOver(LineIcons.Picture("play", LineIcons.Bar, th.Ink));
            shownIcon = "play";
            text = AddOver(new BaselineText(th.Body, th.Ink, 600));
            text.Hide();
        }

        public string Label
        {
            get => label;
            set { label = value ?? ""; Name = label; text.Set(label); }
        }

        /// <summary>The line icon (Android's Glyphs: play, start, bookmark, check, down, up, trailer, shuffle).</summary>
        public string Icon
        {
            get => iconName;
            set { iconName = value ?? ""; ShowIcon(); }
        }

        public bool Primary
        {
            get => primary;
            set { if (value == primary) return; primary = value; Restyle(); ShowLabel(); }
        }

        /// <summary>Its label shows always (Musik's „≡ Album öffnen“; Android 96f3733), not only while focused.</summary>
        public bool ShowsLabel
        {
            get => showLabel;
            set { if (value == showLabel) return; showLabel = value; ShowLabel(); }
        }

        /// <summary>A quieter fill while not focused (the surface at 0x36; Android's BarButton.quiet, 96f3733).</summary>
        public bool Quiet
        {
            get => quiet;
            set { if (value == quiet) return; quiet = value; Restyle(); }
        }

        void Restyle()
        {
            uint want = primary ? Th.Primary : quiet && !Focused ? (Th.Surface & 0xFFFFFFu) | 0x36000000u : Th.Surface;
            if (want != tint) { tint = want; Basics.Tint(fill, want); }
        }

        /// <summary>Its label shows: the primary and a <see cref="ShowsLabel"/> button always, the others while focused.</summary>
        public bool Wide => showLabel || primary || Focused;

        void ShowLabel()
        {
            if (Wide) text.Show(); else text.Hide();
            // Fokus: the solid focus fill under a dark label and icon (the fill above it would cover it).
            if (!SolidFocus) return;
            Basics.Tint(fill, Focused ? 0u : primary ? Th.Primary : Th.Surface);
            uint ink = Focused ? FocusedInk : Th.Ink;
            text.Color = ink;
            Basics.Tint(icon, ink);
        }

        public bool On
        {
            get => on;
            set { if (value == on) return; on = value; ShowIcon(); }
        }

        /// <summary>The grown pill's width: the circle and the whole label (kompakt.py: 64 + label + 30).</summary>
        public float Full => Th.ButtonHeight + Basics.Measure(label, Th.Body, 600) + Th.Px(30f);

        void ShowIcon()
        {
            bool tick = on && iconName == "check";
            var want = on && iconName == "bookmark" ? "bookmark_filled" : iconName;
            if (tick)
            {
                if (disc == null) { disc = AddOver(Basics.Picture("design_disc_check_dark_30.png", 30, 30)); PlaceIcon(); }
                disc.Show();
                icon.Hide();
                return;
            }
            disc?.Hide();
            if (want.Length > 0 && want != shownIcon) { shownIcon = want; LineIcons.Set(icon, want, LineIcons.Bar); }
            icon.Show();
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            PlaceIcon();
            // kompakt.py: the label at x + 64 − 4, its baseline at the middle + 0.36 × size.
            float x = BoxX + Th.ButtonHeight - Th.Px(4f);
            text.Place(x, BoxY + BoxH / 2 + Th.Body * 0.36f, Math.Max(1f, BoxX + BoxW - x));
        }

        void PlaceIcon()
        {
            float cx = BoxX + Th.ButtonHeight / 2, cy = BoxY + BoxH / 2;
            LineIcons.Centre(icon, LineIcons.Bar, cx, cy);
            if (disc != null) disc.Position2D = new Position2D((int)Math.Round(cx - 15), (int)Math.Round(cy - 15));
        }

        protected override void OnFocus(bool focused)
        {
            ShowLabel();
            if (quiet) Restyle();
        }
    }

    /// <summary>
    /// The compact action bar of the details pages (owner 2026-11-29, K1; Android's ActionBar): row 1 the item's actions,
    /// „⌄ Mehr“ opens row 2 („⌃ Weniger“ closes it) when it has any; Left/Right step along a row, Up/Down between the rows
    /// and out (<see cref="Up"/>, <see cref="Down"/>, <see cref="Right"/>). The buttons are made once per page
    /// (<see cref="Set"/> reuses them); the primary always shows its label, a focused circle grows into its pill and the
    /// others move aside.
    /// </summary>
    sealed class ActionBar
    {
        public sealed class Action
        {
            public readonly string Icon, Label;
            public readonly bool Primary, On, Quiet, ShowLabel;
            public readonly System.Action Run;

            /// <summary>[quiet]: a quieter fill while not focused; [showLabel]: its label always (Musik's „≡ Album öffnen“, 96f3733).</summary>
            public Action(string icon, string label, System.Action run, bool primary = false, bool on = false, bool quiet = false, bool showLabel = false)
            {
                Icon = icon; Label = label; Run = run; Primary = primary; On = on; Quiet = quiet; ShowLabel = showLabel;
            }
        }

        readonly FixedLayer layer;
        readonly Theme th;
        readonly float x, y;
        readonly List<BarButton>[] rows = { new List<BarButton>(), new List<BarButton>() };
        readonly List<Action>[] actions = { new List<Action>(), new List<Action>() };
        /// <summary>The index each row was left at (the focus comes back there).</summary>
        readonly int[] current = { 0, 0 };

        public ActionBar(FixedLayer layer, Theme th, float x, float y)
        {
            this.layer = layer;
            this.th = th;
            this.x = x;
            this.y = y;
        }

        /// <summary>Row 2 shows.</summary>
        public bool Open { get; private set; }
        /// <summary>Row 2 opened or closed (the page moves what lies under the bar).</summary>
        public event System.Action<bool> OnOpen;
        /// <summary>Up from row 1, Down from the last row shown, Right past row 1's end: where the page sends the focus (true = done).</summary>
        public Func<bool> Up = () => false, Down = () => false, Right = () => false;

        /// <summary>The bar's lower edge (page px): row 1, or row 2 when it shows.</summary>
        public float Bottom => y + th.ButtonHeight + (Open ? th.Px(20f) + th.ButtonHeight : 0f);

        /// <summary>Row 1 [first] (plus „Mehr“ when [more] has any) and row 2 [more]; the focus stays where it was when it is in the bar.</summary>
        public void Set(IReadOnlyList<Action> first, IReadOnlyList<Action> more)
        {
            int focused = FocusedIndex();
            actions[0].Clear(); actions[0].AddRange(first);
            actions[1].Clear(); actions[1].AddRange(more);
            if (more.Count > 0) actions[0].Add(Toggle());
            else if (Open) { Open = false; OnOpen?.Invoke(false); }
            for (int r = 0; r < 2; r++)
            {
                while (rows[r].Count < actions[r].Count) rows[r].Add(Make(r));
                for (int i = 0; i < rows[r].Count; i++)
                {
                    var b = rows[r][i];
                    var a = i < actions[r].Count ? actions[r][i] : null;
                    if (a != null && (r == 0 || Open)) b.Show(); else b.Hide();
                    if (a != null) { b.Icon = a.Icon; b.Label = a.Label; b.Primary = a.Primary; b.On = a.On; b.Quiet = a.Quiet; b.ShowsLabel = a.ShowLabel; b.Payload = a; }
                }
                current[r] = Math.Max(0, Math.Min(current[r], actions[r].Count - 1));
            }
            Arrange();
            if (focused >= 0 && FocusedIndex() < 0) Focus();
        }

        int FocusedIndex()
        {
            for (int r = 0; r < 2; r++) for (int i = 0; i < rows[r].Count; i++) if (rows[r][i].Focused) return r * 100 + i;
            return -1;
        }

        Action Toggle() => new Action(Open ? "up" : "down", Open ? T("action.less") : T("action.more"), ToggleOpen);

        /// <summary>
        /// Tizen: the buttons made ahead (the page's constructor, built ahead in idle steps), [first] in row 1 and [more] in
        /// row 2, hidden; the first <see cref="Set"/> then only binds them (a first opening makes no views in its key's frame).
        /// </summary>
        public void Prepare(int first, int more)
        {
            while (rows[0].Count < first) rows[0].Add(Hidden(Make(0)));
            while (rows[1].Count < more) rows[1].Add(Hidden(Make(1)));
        }

        static BarButton Hidden(BarButton b)
        {
            b.Hide();
            return b;
        }

        /// <summary>Focuses row 1's current button (the primary at first).</summary>
        public bool Focus() => current[0] < rows[0].Count && rows[0][current[0]].Visibility && Basics.FocusShown(rows[0][current[0]]);

        /// <summary>Focuses the lowest row's current button (Up from under the bar).</summary>
        public bool FocusLast() => Open && actions[1].Count > 0 ? FocusRow(1) : Focus();

        /// <summary>The bar's first focus again (a new item): row 1's [first] button (Musik's ⏯ is the second).</summary>
        public void Reset(int first = 0) { current[0] = first; current[1] = 0; }

        /// <summary>Row 1's current button (the page's first focus), null before <see cref="Set"/> made one or with none.</summary>
        public BarButton Current => current[0] < rows[0].Count && current[0] < actions[0].Count ? rows[0][current[0]] : null;

        /// <summary>One of its buttons (Musik's hero: the focus was in the bar).</summary>
        public bool Owns(IFocusItem item) => item is BarButton b && (rows[0].Contains(b) || rows[1].Contains(b));

        /// <summary>Row 1's first button (the page's first focus), once <see cref="Set"/> made it.</summary>
        public BarButton First => rows[0].Count > 0 ? rows[0][0] : null;

        BarButton Make(int r)
        {
            var b = layer.Item(new BarButton(th), x, y + r * (th.ButtonHeight + th.Px(20f)), th.ButtonHeight, th.ButtonHeight);
            b.Ok = () => (b.Payload as Action)?.Run?.Invoke();
            b.FocusChanged += (_, has) => { if (has) current[r] = rows[r].IndexOf(b); Arrange(); };
            b.Keys = k =>
            {
                int i = rows[r].IndexOf(b);
                switch (k)
                {
                    case "Left": if (i > 0) Basics.FocusShown(rows[r][i - 1]); return true;
                    case "Right": if (i + 1 < actions[r].Count) { Basics.FocusShown(rows[r][i + 1]); return true; } return r == 0 && Right() || true;
                    case "Up": return r == 1 ? FocusRow(0) : Up();
                    case "Down": return r == 0 && Open ? FocusRow(1) : Down();
                    default: return false;
                }
            };
            return b;
        }

        bool FocusRow(int r) => actions[r].Count > 0 && Basics.FocusShown(rows[r][Math.Min(current[r], actions[r].Count - 1)]);

        /// <summary>Each row from the left: the primary and the focused button grown, the others as circles, 16 apart.</summary>
        void Arrange()
        {
            for (int r = 0; r < 2; r++)
            {
                float at = x;
                for (int i = 0; i < rows[r].Count && i < actions[r].Count; i++)
                {
                    var b = rows[r][i];
                    float w = b.Wide ? b.Full : th.ButtonHeight;
                    if (Math.Abs(b.ShapeW - w) > 0.5f) layer.Resize(b, w);
                    layer.Move(b, at, y + r * (th.ButtonHeight + th.Px(20f)));
                    at += w + th.Px(16f);
                }
            }
        }

        void ToggleOpen()
        {
            Open = !Open;
            int last = actions[0].Count - 1;
            var a = Toggle();
            actions[0][last] = a;
            var mehr = rows[0][last];
            mehr.Icon = a.Icon; mehr.Label = a.Label; mehr.Payload = a;
            for (int i = 0; i < rows[1].Count; i++) { if (Open && i < actions[1].Count) rows[1][i].Show(); else rows[1][i].Hide(); }
            Arrange();
            OnOpen?.Invoke(Open);
        }
    }
}
