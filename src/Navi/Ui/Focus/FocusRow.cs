using System;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's list row (Android's FRow of ui/focus/FocusSplitPage.kt): the title at the left, the value muted at the right
    /// (a switch for a toggle, a bar for a volume, › for a link, ✓ for the chosen value, ⇅ for an order's grip); idle no
    /// fill, focused the design's solid fill (`focus_solid`) with dark text (`focus_ink`). Tizen: every part is a view made
    /// once (the bare look of <see cref="FocusItem"/>: the row draws its focus itself); a focus change only tints and shows,
    /// a value change sets one label and places the parts (Roboto's metrics, no text layout of the title).
    /// </summary>
    sealed class FRow : FocusItem
    {
        /// <summary>The muted text on a focused (white) row (Android's DARK_MUTED).</summary>
        const uint DarkMuted = 0xFF3A3D44;
        const float TitlePx = 24f, ValuePx = 21f, ChevronPx = 26f;

        readonly ImageView fill, track, knob, barTrack, bar, check, disc, grip;
        readonly BaselineText title, value, chevron;
        string titleS = "", valueS = "";
        bool link, faded, isChecked, hasGrip, gripFocus, lifted;
        bool? toggle;
        int level = -1;
        uint inkNow = 1, mutedNow = 1;

        public FRow(Theme th) : base(th, bare: true)
        {
            Radius = th.Px(10f);
            FairyX = 0.985f; FairyY = 0.06f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.FocusSolid ?? th.Ink);
            fill.Hide();
            title = AddOver(new BaselineText(th.Px(TitlePx), th.Ink, 400));
            value = AddOver(new BaselineText(th.Px(ValuePx), th.Muted, 400, HorizontalAlignment.End));
            chevron = AddOver(new BaselineText(th.Px(ChevronPx), th.Muted, 400, HorizontalAlignment.End));
            chevron.Set("›");
            chevron.Hide();
            track = AddOver(Basics.NinePatch(Basics.Fill(th.Px(14f))));
            knob = AddOver(Basics.Picture("design_dot_22.png", 22, 22));
            track.Hide(); knob.Hide();
            barTrack = AddOver(Basics.NinePatch(Basics.Bar(6)));
            bar = AddOver(Basics.NinePatch(Basics.Bar(6)));
            Basics.Tint(barTrack, th.Track);
            barTrack.Hide(); bar.Hide();
            check = AddOver(Basics.Picture("design_icon_check.png", 32, 32));
            check.Hide();
            disc = AddOver(Basics.NinePatch(Basics.Fill(th.Px(24f))));
            Basics.Tint(disc, th.Ink);
            disc.Hide();
            grip = AddOver(LineIcons.Picture("updown", LineIcons.Sheet, th.Ink));
            grip.Hide();
            Recolor();
        }

        public string Title
        {
            get => titleS;
            set { value = value ?? ""; if (value == titleS) return; titleS = value; Name = value; title.Set(value); }
        }

        public string Value
        {
            get => valueS;
            set { value = value ?? ""; if (value == valueS) return; valueS = value; this.value.Set(value); Arrange(); }
        }

        /// <summary>A link: › at the right.</summary>
        public bool Link { get => link; set { if (value == link) return; link = value; Arrange(); } }

        /// <summary>A toggle's state (a switch at the right); null: no switch.</summary>
        public bool? Toggle { get => toggle; set { if (value == toggle) return; toggle = value; Arrange(); } }

        /// <summary>A volume 0..100 (a bar at the right); &lt; 0: none.</summary>
        public int Level { get => level; set { if (value == level) return; level = value; Arrange(); } }

        /// <summary>Half transparent (an entry removed, a row switched off).</summary>
        public bool Faded { get => faded; set { if (value == faded) return; faded = value; title.Opacity = value ? 0.5f : 1f; } }

        /// <summary>The chosen value of a choice, an app on the page: ✓ at the right.</summary>
        public bool Checked { get => isChecked; set { if (value == isChecked) return; isChecked = value; Arrange(); } }

        /// <summary>An order's row: its grip ⇅ at the right.</summary>
        public bool Grip { get => hasGrip; set { if (value == hasGrip) return; hasGrip = value; Arrange(); } }

        /// <summary>The focus is on the row's grip (Right from the row), not the row itself.</summary>
        public bool GripFocus { get => gripFocus; set { if (value == gripFocus) return; gripFocus = value; Recolor(); } }

        /// <summary>The row moves with Up/Down (white while lifted).</summary>
        public bool Lifted { get => lifted; set { if (value == lifted) return; lifted = value; Recolor(); } }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        protected override void OnFocus(bool on)
        {
            if (!on && !lifted) gripFocus = false;
            Recolor();
        }

        /// <summary>Dark text on the white fill (the row focused, not on its grip; or lifted), else the page's ink.</summary>
        void Recolor()
        {
            bool dark = Focused && !gripFocus || lifted;
            if (dark) fill.Show(); else fill.Hide();
            uint ink = dark ? Th.FocusInk : Th.Ink, muted = dark ? DarkMuted : Th.Muted;
            if (ink != inkNow)
            {
                inkNow = ink;
                title.Color = ink;
                Basics.Tint(knob, ink);
                Basics.Tint(bar, ink);
                Basics.Tint(check, ink);
            }
            if (muted != mutedNow) { mutedNow = muted; value.Color = muted; chevron.Color = muted; }
            bool discOn = gripFocus && !lifted;
            if (discOn) disc.Show(); else disc.Hide();
            Basics.Tint(grip, dark || gripFocus ? Th.FocusInk : Th.Ink);
            if (toggle.HasValue) Basics.Tint(track, toggle.Value ? Th.On : Colors.Alpha(Th.Ink, 0x33));
        }

        /// <summary>The parts from the right: ›, ⇅, ✓, the switch, the bar, the value; the title takes what is left.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, right = BoxX + BoxW - Th.Px(20f);
            float vBase = cy + Th.Px(ValuePx) * 0.36f;
            if (link) { chevron.Place(right, cy + Th.Px(ChevronPx) * 0.36f, Th.Px(30f)); chevron.Show(); right -= Th.Px(30f); }
            else chevron.Hide();
            if (hasGrip)
            {
                float gx = right - Th.Px(18f), r = Th.Px(24f);
                Basics.Frame(disc, gx - r, cy - r, 2 * r, 2 * r);
                LineIcons.Centre(grip, LineIcons.Sheet, gx, cy);
                grip.Show();
                right -= Th.Px(60f);
            }
            else { grip.Hide(); disc.Hide(); }
            if (isChecked)
            {
                float s = Th.Px(28f);
                Basics.Frame(check, right - Th.Px(14f) - s / 2, cy - s / 2, s, s);
                check.Show();
                right -= Th.Px(44f);
            }
            else check.Hide();
            if (toggle.HasValue)
            {
                float w = Th.Px(50f), h = Th.Px(28f), k = h - Th.Px(6f);
                Basics.Frame(track, right - w, cy - h / 2, w, h);
                Basics.Frame(knob, toggle.Value ? right - h / 2 - k / 2 : right - w + h / 2 - k / 2, cy - k / 2, k, k);
                track.Show(); knob.Show();
                right -= w + Th.Px(20f);
            }
            else { track.Hide(); knob.Hide(); }
            if (level >= 0)
            {
                float w = Th.Px(200f), h = Th.Px(6f);
                Basics.Frame(barTrack, right - w, cy - h / 2, w, h);
                Basics.Frame(bar, right - w, cy - h / 2, Math.Max(h, w * Math.Min(100, level) / 100f), h);
                barTrack.Show(); bar.Show();
                right -= w + Th.Px(20f);
            }
            else { barTrack.Hide(); bar.Hide(); }
            float x = BoxX + Th.Px(20f);
            if (valueS.Length > 0 && right > x)
            {
                float vw = Math.Min(Basics.Measure(valueS, Th.Px(ValuePx)) + Th.Px(2f), (right - x) * 0.66f);
                value.Place(right, vBase, vw);
                value.Show();
                right -= vw + Th.Px(24f);
            }
            else value.Hide();
            title.Place(x, cy + Th.Px(TitlePx) * 0.36f, Math.Max(1f, right - x));
            Recolor();
        }
    }
}
