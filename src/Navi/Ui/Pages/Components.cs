using System;
using Navi.Core.Theming;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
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
            uint ink = Focused ? Th.Ink : idleInk;
            if (text.Color != ink) { text.Color = ink; if (icon != null) Basics.Tint(icon, ink); if (line != null) Basics.Tint(line, ink); }
            uint a = fill >> 24;
            uint want = onDark && !Focused ? (a * 3 / 4) << 24 | (fill & 0xFFFFFF) : fill;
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
            uint c = chosen ? chosenFill : idleFill;
            if (c == 0) bg.Hide();
            else
            {
                bg.Show();
                if (c != tint) { tint = c; Basics.Tint(bg, c); }
            }
            bool heavy = Focused || chosen || !boldChosen;
            var shown = heavy || regular == null ? bold : regular;
            var hidden = shown == bold ? regular : bold;
            shown.Color = light && !Focused ? Th.Light : Th.Ink;
            shown.Show();
            hidden?.Hide();
        }
    }

    /// <summary>
    /// "‹   Zurück" at the top left (render.py header, Android's BackButton): OK goes back like the remote's Back key. Its
    /// weight follows the focus (two labels swapped by visibility).
    /// </summary>
    sealed class BackButton : FocusItem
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
            shown.Color = light && !Focused ? Th.Light : Th.Ink;
            shown.Show();
            hidden.Hide();
        }
    }

    /// <summary>
    /// One of the header's tools (render.py header, Android's HeaderTool): search, settings, profile — the design's strokes
    /// (2.5 px, round caps, baked by design.py) in ink. A circle of 48 px is its focus shape.
    /// </summary>
    sealed class HeaderTool : FocusItem
    {
        public const int Search = 0, Settings = 1, Profile = 2;
        readonly ImageView icon;
        /// <summary>The profile tool with several profiles (I1, draft i1-profil-wechseln): the active one's initial in a circle.</summary>
        ImageView disc, ring;
        BaselineText letter;
        string initial = "";

        public HeaderTool(Theme th, int kind, string desc) : base(th, seam: true)
        {
            Name = desc;
            FairyX = 0.85f;
            FairyY = 0.1f;
            FairyScale = 0.34f;
            var file = kind == Search ? "design_tool_search.png" : kind == Settings ? "design_tool_settings.png" : "design_tool_profile.png";
            icon = AddOver(Basics.Picture(file, 48, 48));
            Basics.Tint(icon, th.Ink);
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            // The design's icon coordinates relative to the centre it is drawn around (the picture is 48 px, centred).
            icon.Position2D = new Position2D((int)Math.Round(BoxX + BoxW / 2 - 24), (int)Math.Round(BoxY + BoxH / 2 - 24));
            PlaceInitial();
        }

        /// <summary>The active profile's initial („" = the person glyph): a primary disc of 15 with an ink line and the letter.</summary>
        public string Initial
        {
            get => initial;
            set
            {
                value = value ?? "";
                if (value == initial) return;
                initial = value;
                if (value.Length > 0 && disc == null)
                {
                    float r = Th.Px(15f);
                    disc = AddOver(Basics.NinePatch(Basics.Fill(r)));
                    Basics.Tint(disc, Th.Primary);
                    // Shapes bakes the ring into the cache folder (an absolute path, not one of res/images).
                    ring = AddOver(Basics.Placed(new ImageView()));
                    Playback.Style.SetPatch(ring, Shapes.Ring(r, Th.Px(2.5f)));
                    Basics.Tint(ring, Th.Ink);
                    letter = AddOver(new BaselineText(Th.Caption, Th.Ink, 700, HorizontalAlignment.Center));
                }
                if (disc == null) return;
                letter.Set(value);
                if (value.Length > 0) { icon.Hide(); disc.Show(); ring.Show(); letter.Show(); }
                else { icon.Show(); disc.Hide(); ring.Hide(); letter.Hide(); }
                PlaceInitial();
            }
        }

        void PlaceInitial()
        {
            if (disc == null || BoxW <= 0) return;
            float r = Th.Px(15f), cx = BoxX + BoxW / 2, cy = BoxY + BoxH / 2;
            Basics.Frame(disc, cx - r, cy - r, 2 * r, 2 * r);
            Basics.Frame(ring, cx - r, cy - r, 2 * r, 2 * r);
            letter.Place(cx, cy + Th.Caption * 0.36f, 2 * r);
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

    /// <summary>
    /// A media card (DESIGN.md, Android's MediaCard): a picture with rounded corners, the design's darkening gradient
    /// (`tileShade`) and the title, optionally a second line and the progress (continue watching). Shapes: <see cref="Card"/>
    /// 16:10 with title, <see cref="Picture"/> a picture alone (episode image), <see cref="Round"/> a round picture with the
    /// title below (artists), <see cref="Plain"/> a calm surface with the title (no picture: "Filme", "Serien" on an empty
    /// page). [row]: a card of a library row, whose texts sit a little lower than a grid card's (render.py: 155/185 or 165
    /// of 200 instead of 151/182 or 167). Set <see cref="FocusItem.Radius"/> before the card is placed.
    /// </summary>
    sealed class MediaCard : FocusItem, IHasPictures
    {
        public const int Card = 0, Picture = 1, Round = 2, Plain = 3;
        /// <summary>Room under a round picture for its label (render.py: label baseline 35 px below the circle).</summary>
        public const float RoundLabel = 39f;
        readonly int shape;
        readonly bool row;
        readonly RoundImage picture;
        readonly ImageView shade, surface, track, bar;
        ImageView check, markDisc, markIcon;
        readonly BaselineText title, sub;
        string titleText = "", subText = "", image;
        float progress = -1f;
        bool hasSub, barRoom, watched, playMark;
        int shadeAsked;

        public MediaCard(Theme th, int shape = Card, bool row = false) : base(th)
        {
            this.shape = shape;
            this.row = row;
            FairyX = shape == Round ? 0.8f : 0.95f;
            FairyY = shape == Round ? 0.12f : 0.03f;
            if (shape != Plain) picture = AddUnder(new RoundImage());
            if (shape == Card) shade = AddOver(Basics.Placed(new ImageView()));
            if (shape == Plain) { surface = AddOver(Basics.Placed(new ImageView())); Basics.Tint(surface, th.Surface); }
            if (shape != Picture)
            {
                // render.py: an artist's label in the caption size, every other title in the body size.
                bool ink = shape == Round || shape == Plain;
                title = AddOver(new BaselineText(shape == Round ? th.Caption : th.Body, ink ? th.Ink : th.Light, 600,
                    shape == Round ? HorizontalAlignment.Center : HorizontalAlignment.Begin));
            }
            if (shape == Card)
            {
                sub = AddOver(new BaselineText(th.Caption, th.Light));
                track = AddOver(Basics.NinePatch(Basics.Bar(5)));
                bar = AddOver(Basics.NinePatch(Basics.Bar(5)));
                Basics.Tint(track, th.Calm);
                track.Hide();
                bar.Hide();
            }
        }

        public string Title
        {
            get => titleText;
            set { titleText = value ?? ""; Name = titleText; title?.Set(titleText); }
        }

        public string Subtitle
        {
            get => subText;
            set
            {
                subText = value ?? "";
                sub?.Set(subText);
                if (sub != null && hasSub != (subText.Length > 0)) { hasSub = subText.Length > 0; PlaceTexts(); }
            }
        }

        /// <summary>0..1, &lt; 0 = none.</summary>
        public float Progress
        {
            get => progress;
            set { if (value == progress) return; progress = value; PlaceProgress(); }
        }

        /// <summary>
        /// The texts stand higher, with room for a progress bar under them (the drafts' row of a1/a2 and „Ähnliche“: the
        /// title at the bottom − 58 and the second line at − 30, or the title alone at − 40), so a row's cards keep one line
        /// whether each has a bar or not.
        /// </summary>
        public bool BarRoom
        {
            get => barRoom;
            set { if (value == barRoom) return; barRoom = value; PlaceTexts(); }
        }

        /// <summary>The watched mark at the top right (owner 2026-11-29: a light disc with the tick; the drafts' check()).</summary>
        public bool Watched
        {
            get => watched;
            set
            {
                if (value == watched) return;
                watched = value;
                if (value && check == null) check = AddOver(Basics.Picture("design_disc_check_30.png", 30, 30));
                PlaceCheck();
            }
        }

        /// <summary>A dark disc with ▷ at the top left: an extra that plays (e6).</summary>
        public bool PlayMark
        {
            get => playMark;
            set
            {
                if (value == playMark) return;
                playMark = value;
                if (value && markDisc == null)
                {
                    markDisc = AddOver(Basics.NinePatch(Basics.Fill(Th.Px(18f))));
                    Basics.Tint(markDisc, Th.PanelDark);
                    markIcon = AddOver(LineIcons.Picture("play", LineIcons.Chip, Th.Light));
                }
                PlaceMark();
            }
        }

        /// <summary>The picture (a local file from ImageCache), null: the placeholder.</summary>
        public string Image
        {
            get => image;
            set { image = value; picture?.Set(value); }
        }

        public void DropPictures() => Image = null;

        /// <summary>The round picture's radius (half the circle).</summary>
        float CircleR => Math.Min(BoxW, BoxH - Th.Px(RoundLabel)) / 2;

        protected override (float x, float y, float w, float h, float r) RimShape =>
            shape == Round ? (BoxX + BoxW / 2 - CircleR, BoxY, 2 * CircleR, 2 * CircleR, CircleR) : base.RimShape;

        protected override void Sized()
        {
            if (shape == Round)
            {
                Radius = CircleR;
                Basics.Frame(picture, BoxX + BoxW / 2 - Radius, BoxY, 2 * Radius, 2 * Radius);
                picture.Shape((int)(2 * Radius), (int)(2 * Radius), Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
            }
            else if (picture != null)
            {
                Basics.Frame(picture, BoxX, BoxY, BoxW, BoxH);
                picture.Shape((int)BoxW, (int)BoxH, Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
            }
            if (shade != null)
            {
                Basics.Frame(shade, BoxX, BoxY, BoxW, BoxH);
                int sw = (int)BoxW, sh = (int)BoxH, ask = ++shadeAsked;
                float sr = Radius;
                // The shade of this size: known in this run at once, else from the disk (or baked) on a worker first.
                Shapes.Get(() => Basics.Vertical(sw, sh, sr, Th.ShadeTop, Th.ShadeBottom), u => { if (ask == shadeAsked && shade.HasBody()) shade.ResourceUrl = u; });
            }
            if (surface != null)
            {
                Basics.SetNinePatch(surface, Basics.Fill(Radius));
                Basics.Frame(surface, BoxX, BoxY, BoxW, BoxH);
            }
            PlaceTexts();
            PlaceProgress();
            PlaceCheck();
            PlaceMark();
        }

        /// <summary>The ▷ disc 34 px in from the top left corner, 18 px round (Android's playMark).</summary>
        void PlaceMark()
        {
            if (markDisc == null) return;
            if (!playMark || BoxW <= 0) { markDisc.Hide(); markIcon.Hide(); return; }
            float cx = BoxX + Th.Px(34f), cy = BoxY + Th.Px(34f), r = Th.Px(18f);
            Basics.Frame(markDisc, cx - r, cy - r, 2 * r, 2 * r);
            LineIcons.Centre(markIcon, LineIcons.Chip, cx + Th.Px(1f), cy);
            markDisc.Show();
            markIcon.Show();
        }

        /// <summary>The drafts' check(x + w − 30, y + 30, r 15).</summary>
        void PlaceCheck()
        {
            if (check == null) return;
            if (!watched || BoxW <= 0) { check.Hide(); return; }
            check.Position2D = new Position2D((int)Math.Round(BoxX + BoxW - Th.Px(30f) - 15), (int)Math.Round(BoxY + Th.Px(30f) - 15));
            check.Show();
        }

        void PlaceTexts()
        {
            if (title == null || BoxW <= 0) return;
            switch (shape)
            {
                case Plain:
                    title.Place(BoxX + Th.Px(24), BoxY + BoxH / 2 + title.TextSize * 0.36f, BoxW - Th.Px(48));
                    return;
                case Round:
                    title.Place(ViewW / 2f, BoxY + 2 * CircleR + Th.Px(RoundLabel - 4), ViewW - Th.Px(16));
                    return;
            }
            // render.py: a grid card's title at y + 167 (y + 151 with a second line at y + 182), a row card's at 165 (155
            // and 185); 20 px in, both ellipsized at w − 40.
            float x = BoxX + Th.Px(20), w = BoxW - Th.Px(40);
            if (barRoom)
            {
                float b = BoxY + BoxH;
                title.Place(x, b - Th.Px(hasSub ? 58f : 40f), w);
                if (hasSub) { sub.Place(x, b - Th.Px(30f), w); sub.Show(); } else sub.Hide();
                return;
            }
            if (!hasSub) title.Place(x, BoxY + BoxH * (row ? 165 : 167) / 200, w);
            else
            {
                title.Place(x, BoxY + BoxH * (row ? 155 : 151) / 200, w);
                sub.Place(x, BoxY + BoxH * (row ? 185 : 182) / 200, w);
            }
            if (hasSub) sub.Show(); else sub.Hide();
        }

        void PlaceProgress()
        {
            if (track == null || BoxW <= 0) return;
            if (progress < 0f) { track.Hide(); bar.Hide(); return; }
            float x = BoxX + Th.Px(20), w = BoxW - Th.Px(40), h = Th.Px(5), y = BoxY + BoxH - Th.Px(12) - h;
            Basics.Frame(track, x, y, w, h);
            track.Show();
            float bw = w * Math.Max(0f, Math.Min(1f, progress));
            if (bw < 1f) { bar.Hide(); return; }
            Basics.Frame(bar, x, y, Math.Max(h, bw), h);
            bar.Show();
        }
    }
}
