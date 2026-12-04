using System;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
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
        /// <summary>A square cover with its title and second line below it, in ink (Musik's Für dich, owner 2026-11-29; Android a8030a7).</summary>
        public const int Square = 4;
        /// <summary>Room under a square cover for its two lines.</summary>
        public const float SquareLabel = 76f;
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
        bool hasSub, barRoom, watched, playMark, quiet;
        int shadeAsked;
        /// <summary>A state's chip at the top left (requests, H2; made with the card when it may show one).</summary>
        readonly StateChip chip;
        string chipText = "", chipIcon = "play";
        bool chipAction;

        /// <summary>[chip]: the card may show a state's chip (<see cref="Chip"/>): its views are made with the card.</summary>
        public MediaCard(Theme th, int shape = Card, bool row = false, bool chip = false) : base(th)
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
                bool ink = shape == Round || shape == Plain || shape == Square;
                title = AddOver(new BaselineText(shape == Round ? th.Caption : th.Body, ink ? th.Ink : th.Light, 600,
                    shape == Round ? HorizontalAlignment.Center : HorizontalAlignment.Begin));
            }
            if (shape == Square) sub = AddOver(new BaselineText(th.Caption, th.Muted));
            if (shape == Card)
            {
                sub = AddOver(new BaselineText(th.Caption, th.Light));
                track = AddOver(Basics.NinePatch(Basics.Bar(5)));
                bar = AddOver(Basics.NinePatch(Basics.Bar(5)));
                Basics.Tint(track, th.Calm);
                track.Hide();
                bar.Hide();
            }
            if (chip) this.chip = AddOver(new StateChip(th));
        }

        /// <summary>
        /// A state's chip at the top left (owner 2026-11-29, H2, s2/c1; Android's MediaCard.chip): its label ("" = none), its
        /// line icon (<see cref="ChipIcon"/>) and an action's light look (<see cref="ChipAction"/>: „+ Anfragen ›“). Only on a
        /// card made with a chip.
        /// </summary>
        public string Chip
        {
            get => chipText;
            set { value = value ?? ""; if (value == chipText) return; chipText = value; ShowChip(); }
        }

        public string ChipIcon
        {
            get => chipIcon;
            set { value = value ?? "play"; if (value == chipIcon) return; chipIcon = value; ShowChip(); }
        }

        public bool ChipAction
        {
            get => chipAction;
            set { if (value == chipAction) return; chipAction = value; ShowChip(); }
        }

        /// <summary>The second line and an action's chip show only while focused (s2's posters: the states stay).</summary>
        public bool QuietWhenUnfocused
        {
            get => quiet;
            set { if (value == quiet) return; quiet = value; PlaceTexts(); ShowChip(); }
        }

        void ShowChip()
        {
            if (chip == null) return;
            if (chipText.Length == 0 || quiet && chipAction && !Focused || BoxW <= 0) { chip.Hide(); return; }
            chip.Bind(chipIcon, chipText, chipAction);
            chip.At(BoxX + Th.Px(16f), BoxY + Th.Px(16f));
        }

        protected override void OnFocus(bool on)
        {
            if (!quiet) return;
            PlaceTexts();
            ShowChip();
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
            shape == Round ? (BoxX + BoxW / 2 - CircleR, BoxY, 2 * CircleR, 2 * CircleR, CircleR)
            : shape == Square ? (BoxX, BoxY, BoxW, BoxW, Radius) : base.RimShape;

        /// <summary>
        /// A square cover's corners (Musik's Für dich: an artist among the covers is round, Android's c.radius per bind):
        /// the picture's mask and the rim follow.
        /// </summary>
        public void SetCorner(float r)
        {
            if (shape != Square || r == Radius) return;
            Radius = r;
            if (BoxW > 0) picture.Shape((int)BoxW, (int)BoxW, Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
            RimRadiusChanged();
        }

        protected override void Sized()
        {
            if (shape == Round)
            {
                Radius = CircleR;
                Basics.Frame(picture, BoxX + BoxW / 2 - Radius, BoxY, 2 * Radius, 2 * Radius);
                picture.Shape((int)(2 * Radius), (int)(2 * Radius), Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
            }
            else if (shape == Square)
            {
                Basics.Frame(picture, BoxX, BoxY, BoxW, BoxW);
                picture.Shape((int)BoxW, (int)BoxW, Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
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
            ShowChip();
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
                case Square:
                    // Musik's Für dich (variant A): the title 34 below the cover, its second line 28 under it, in ink.
                    title.Place(BoxX, BoxY + BoxW + Th.Px(34f), BoxW);
                    sub.Place(BoxX, BoxY + BoxW + Th.Px(62f), BoxW);
                    if (hasSub) sub.Show(); else sub.Hide();
                    return;
            }
            // render.py: a grid card's title at y + 167 (y + 151 with a second line at y + 182), a row card's at 165 (155
            // and 185); 20 px in, both ellipsized at w − 40.
            float x = BoxX + Th.Px(20), w = BoxW - Th.Px(40);
            // Quiet (s2's posters): the second line only while focused.
            bool two = hasSub && (!quiet || Focused);
            if (barRoom)
            {
                float b = BoxY + BoxH;
                title.Place(x, b - Th.Px(two ? 58f : 40f), w);
                if (two) { sub.Place(x, b - Th.Px(30f), w); sub.Show(); } else sub.Hide();
                return;
            }
            if (!two) title.Place(x, BoxY + BoxH * (row ? 165 : 167) / 200, w);
            else
            {
                title.Place(x, BoxY + BoxH * (row ? 155 : 151) / 200, w);
                sub.Place(x, BoxY + BoxH * (row ? 185 : 182) / 200, w);
            }
            if (two) sub.Show(); else sub.Hide();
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
