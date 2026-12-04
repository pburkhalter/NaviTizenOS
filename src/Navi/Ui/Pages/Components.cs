using System;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Pages
{
    /// <summary>
    /// A pill button (DESIGN.md, Android's TextButton): the primary action light and filled, secondary ones transparent
    /// (`surface`); 64 px high, the label at 32 px from the left (render.py `button`), width = label + 64, at least 160.
    /// [play] puts the design's ▷ before the label. [inverse]: a secondary pill on a dark picture (light text; ink on the
    /// light seam when focused).
    /// </summary>
    sealed class TextButton : FocusItem
    {
        /// <summary>The ▷ and the two spaces after it in the design's labels ("▷  Film ansehen").</summary>
        const float PlayRoom = 32f;
        public readonly bool Primary;
        readonly bool play;
        readonly uint idleInk, fill;
        readonly ImageView bg, icon, line;
        string lineIcon;
        readonly BaselineText text;
        string label = "";
        bool onDark;
        uint tint;

        /// <summary>[lineIcon]: one of Ansehen's line icons before the label instead of ▷ (the episodes' „✓ Gesehen“).</summary>
        public TextButton(Theme th, string label, bool primary, bool play = false, bool inverse = false, string lineIcon = null) : base(th, seam: true)
        {
            Primary = primary;
            this.play = play;
            idleInk = inverse && !primary ? th.Light : th.Ink;
            fill = primary ? th.Primary : inverse ? th.Inverse : th.Surface;
            Radius = th.ButtonHeight / 2;
            FairyX = 0.9f;
            FairyY = 0f;
            FairyScale = 0.42f;
            bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            if (play) { icon = AddOver(Basics.Picture("design_icon_play.png", 24, 32)); Basics.Tint(icon, idleInk); }
            if (lineIcon != null) { this.lineIcon = lineIcon; line = AddOver(LineIcons.Picture(lineIcon, LineIcons.Sheet, idleInk)); }
            text = AddOver(new BaselineText(th.Body, idleInk, 600));
            Label = label;
            Restyle();
        }

        public string Label
        {
            get => label;
            set { label = value ?? ""; Name = label; text.Set(label); } // Name: Android's contentDescription
        }

        /// <summary>Another line icon before the label (a toggle: ✓ Gesehen / Ungesehen).</summary>
        public string LineIcon
        {
            get => lineIcon;
            set { if (line == null || value == lineIcon) return; lineIcon = value; LineIcons.Set(line, value, LineIcons.Sheet); }
        }

        /// <summary>On a dark full-screen view (HDMI, player) an idle pill is drawn a little dimmer, so the focused one stands out.</summary>
        public bool OnDark
        {
            get => onDark;
            set { if (value == onDark) return; onDark = value; Restyle(); }
        }

        /// <summary>
        /// The shape's width for [l] (render.py: the label's estimated width + 64, at least 160; the label includes "▷  "),
        /// never narrower than the drawn label needs.
        /// </summary>
        public float WidthFor(string l = null)
        {
            l = l ?? label;
            bool room = play || line != null;
            float drawn = Basics.Measure(l, Th.Body, 600) + (room ? Th.Px(PlayRoom) : 0f);
            float design = Basics.DesignWidth(room ? "▷  " + l : l, Th.Body);
            return Math.Max(Th.Px(160), Math.Max(drawn, design) + Th.Px(64));
        }

        protected override void Sized()
        {
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            // Baseline as render.py: y + (height + 0.82 × size) / 2.
            float base_ = BoxY + (BoxH + Th.Body * 0.82f) / 2, x = BoxX + Th.Px(32);
            if (play)
            {
                // design_icon_play.png: the triangle's left end at (3, 16); Android's at (x + 1, baseline − 0.36 × size).
                icon.Position2D = new Position2D((int)Math.Round(x + Th.Px(1) - 3), (int)Math.Round(base_ - Th.Body * 0.36f - 16));
                x += Th.Px(PlayRoom);
            }
            else if (line != null)
            {
                // The icon's 24 px box from the label's start, centred on the text's middle (as ▷).
                LineIcons.Centre(line, LineIcons.Sheet, x + Th.Px(10f), base_ - Th.Body * 0.36f);
                x += Th.Px(PlayRoom);
            }
            text.Place(x, base_, BoxX + BoxW - x);
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            uint ink = Focused ? FocusedInk : idleInk;
            if (text.Color != ink) { text.Color = ink; if (icon != null) Basics.Tint(icon, ink); if (line != null) Basics.Tint(line, ink); }
            uint a = fill >> 24;
            // Fokus: the solid focus fill shows through (the primary's dark fill would cover it).
            uint want = Focused && SolidFocus ? 0u : onDark && !Focused ? (a * 3 / 4) << 24 | (fill & 0xFFFFFF) : fill;
            if (want != tint) { tint = want; Basics.Tint(bg, want); }
        }
    }

    /// <summary>
    /// A pill with a label (Android's ChoicePill): a tab (top right), a segment of the section switch (centre), a season;
    /// chosen = [chosenFill] (since the light seam the light fill marks the focus). Idle and not chosen it is just its label
    /// ([idleFill] 0). The label is centred, or at [inset] from the left like the design's tabs. Its weight follows the
    /// focus and the choice: two labels (400 and 600) swapped by visibility, so a focus change lays out no text (S3).
    /// </summary>
    sealed class ChoicePill : FocusItem
    {
        readonly uint chosenFill, idleFill;
        readonly float size, inset;
        readonly bool boldChosen;
        readonly ImageView bg;
        readonly BaselineText regular, bold;
        string label = "";
        bool chosen, light;
        uint tint;
        float fillRadius = -1;

        public ChoicePill(Theme th, string label, uint chosenFill, uint idleFill = 0, float size = -1f, float inset = -1f, bool boldChosen = true) : base(th, seam: true)
        {
            this.chosenFill = chosenFill;
            this.idleFill = idleFill;
            this.size = size > 0 ? size : th.Caption;
            this.inset = inset;
            this.boldChosen = boldChosen;
            FairyX = 0.92f;
            FairyY = 0f;
            FairyScale = 0.36f;
            bg = AddOver(Basics.Placed(new ImageView()));
            var align = inset < 0 ? HorizontalAlignment.Center : HorizontalAlignment.Begin;
            if (boldChosen) regular = AddOver(new BaselineText(this.size, th.Ink, 400, align));
            bold = AddOver(new BaselineText(this.size, th.Ink, 600, align));
            Label = label;
            Restyle();
        }

        public string Label
        {
            get => label;
            set { label = value ?? ""; Name = label; regular?.Set(label); bold.Set(label); }
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); }
        }

        /// <summary>Light text over a dark view (the music player's output); ink on the light seam when focused.</summary>
        public bool Light
        {
            get => light;
            set { if (value == light) return; light = value; Restyle(); }
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(bg, Basics.Fill(Radius)); }
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            // render.py: baseline at y + 31 of a 48 px pill (20 px text), i.e. the text's middle on the pill's middle.
            float base_ = BoxY + BoxH / 2 + size * 0.36f;
            foreach (var t in new[] { regular, bold })
            {
                if (t == null) continue;
                if (inset < 0) t.Place(BoxX + BoxW / 2, base_, BoxW);
                else t.Place(BoxX + inset, base_, BoxW - inset);
            }
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            uint c = Focused && SolidFocus ? 0u : chosen ? chosenFill : idleFill;
            if (c == 0) bg.Hide();
            else
            {
                bg.Show();
                if (c != tint) { tint = c; Basics.Tint(bg, c); }
            }
            bool heavy = Focused || chosen || !boldChosen;
            var shown = heavy || regular == null ? bold : regular;
            var hidden = shown == bold ? regular : bold;
            shown.Color = Focused ? FocusedInk : light ? Th.Light : Th.Ink;
            shown.Show();
            hidden?.Hide();
        }
    }

    /// <summary>
    /// "‹   Zurück" at the top left (render.py header, Android's BackButton): OK goes back like the remote's Back key. Its
    /// weight follows the focus (two labels swapped by visibility).
    /// </summary>
    sealed class BackButton : FocusItem, IBackItem
    {
        /// <summary>The text starts this far into the pill (the pill's left edge is left of the page margin by as much).</summary>
        public const float Inset = 18f;
        readonly string label;
        readonly BaselineText regular, bold;
        bool light;

        public BackButton(Theme th, string label) : base(th, seam: true)
        {
            this.label = "‹   " + label;
            Name = label;
            FairyX = 0.96f;
            FairyY = 0.05f;
            FairyScale = 0.36f;
            regular = AddOver(new BaselineText(th.Body, th.Ink, 400));
            bold = AddOver(new BaselineText(th.Body, th.Ink, 600));
            regular.Set(this.label);
            bold.Set(this.label);
            Restyle();
        }

        /// <summary>The label's size (its baseline sits 0.36 of it below the pill's middle).</summary>
        public float TextSize => Th.Body;

        /// <summary>Light text over a dark view ("‹ Jetzt läuft"); ink on the light seam when focused.</summary>
        public bool Light
        {
            get => light;
            set { if (value == light) return; light = value; Restyle(); }
        }

        /// <summary>The shape's width: the text and <see cref="Inset"/> on both sides.</summary>
        public float WidthFor() => Basics.Measure(label, Th.Body, 400) + 2 * Th.Px(Inset);

        protected override void Sized()
        {
            Radius = BoxH / 2;
            float base_ = BoxY + BoxH / 2 + Th.Body * 0.36f;
            regular.Place(BoxX + Th.Px(Inset), base_, BoxW - Th.Px(Inset));
            bold.Place(BoxX + Th.Px(Inset), base_, BoxW - Th.Px(Inset));
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            var shown = Focused ? bold : regular;
            var hidden = Focused ? regular : bold;
            shown.Color = Focused ? FocusedInk : light ? Th.Light : Th.Ink;
            shown.Show();
            hidden.Hide();
        }
    }

    /// <summary>
    /// The divider and the clock at the header's right end ("21:44", body size, right-aligned on the margin; Android's
    /// HeaderClock). It shows the time when told (<see cref="Update"/>, every minute from the shell's ticker: no timer of
    /// its own); the label changes only when the minute does.
    /// </summary>
    sealed class HeaderClock : View, ISized
    {
        readonly Theme th;
        readonly ImageView divider;
        readonly BaselineText text;

        public HeaderClock(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            // design_divider.png is the view's left 8 × 40 px with the design's line from (4, 9) to (4, 36), 2.5 px, round caps.
            divider = Basics.Picture("design_divider.png", 8, 40);
            Add(divider);
            text = new BaselineText(th.Body, th.Ink, 400, HorizontalAlignment.End);
            Add(text);
            Basics.Tint(divider, th.Ink);
        }

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            // The text ends at the view's right edge, its baseline 34 px below the top.
            text.Place(w, th.Px(34f), w - th.Px(12f));
        }

        /// <summary>Shows the time now ("HH:mm").</summary>
        public void Update()
        {
            var now = Clock.Now;
            text.Set(now.ToString("HH:mm"));
        }
    }
}
