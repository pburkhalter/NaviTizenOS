using System;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// Fokus's one control shape (Android's ui/kit/PillButtons.kt FButton; docs/designs.md → Fokus → Focus): a pill with an
    /// optional leading sign and its label. Idle a calm fill (<see cref="Theme.Calm"/>; <c>flat</c>: none) with the label in
    /// ink; focused (or <see cref="Emphasized"/>) the design's solid fill (`focus_solid`, white in both modes) with dark text
    /// (`focus_ink`): no glow, no rim, no scale. Pictures keep their rim (<see cref="MediaCard"/>). The pill draws its focus
    /// itself (<see cref="FocusItem"/>'s bare look: no room around the shape). Its views are made once; a focus change only
    /// tints them (no text layout, no view made in a key's frame).
    ///
    /// In a design without a solid focus (Klar) the focused fill is the ink and the label light, so the piece stays
    /// readable anywhere; Klar's own controls are <c>TextButton</c> and friends.
    /// </summary>
    class FButton : FocusItem
    {
        /// <summary>The label's size and weight (Android: 24 px, 500).</summary>
        const float TextPx = 24f;
        const int TextWeight = 500;
        readonly bool centred, flat;
        readonly ImageView fill;
        /// <summary>The sign (a white icon of res/images, tinted), placed by <see cref="PlaceSign"/>; hidden without one.</summary>
        protected readonly ImageView Sign;
        readonly BaselineText text;
        string label = "", icon;
        bool on, emphasized;
        float fillRadius = -1f;
        uint fillTint = 1, inkTint = 1, signTint = 1;

        /// <summary>
        /// A pill with [label] and the sign [icon] (an icon name: res/images/icon_&lt;name&gt;.png; null: none); [centred] puts
        /// the label (with a sign: sign and label as one group) in the middle; [flat]: no fill until focused (a quiet link, „Konsole öffnen ›“).
        /// </summary>
        public FButton(Theme th, string label, string icon = null, bool centred = false, bool flat = false) : base(th, bare: true)
        {
            this.centred = centred;
            this.flat = flat;
            FairyX = 0.9f;
            FairyY = 0f;
            FairyScale = 0.42f;
            fill = AddOver(Basics.Placed(new ImageView()));
            Sign = AddOver(Basics.Placed(new ImageView()));
            Sign.Hide();
            text = AddOver(new BaselineText(th.Px(TextPx), th.Ink, TextWeight));
            Label = label;
            Icon = icon;
            Restyle();
        }

        public string Label
        {
            get => label;
            set
            {
                label = value ?? "";
                Name = label;
                text.Set(label);
                if (Grouped) { PlaceSign(); PlaceText(); }
            }
        }

        /// <summary>
        /// A centred pill with a sign centres the sign (0.42 of the height) and its label (0.58 of the height after the
        /// sign's start) as one group, never further left than the left layout (Android 50e0134; owner 2026-12-05: „nicht
        /// mittig, wie bei Meine Anfragen“): the request title's action and „▶ Trailer“, the details' „▶ Abspielen“, the
        /// Home card's action.
        /// </summary>
        bool Grouped => centred && HasSign;

        float GroupLeft => Math.Max(BoxX + BoxH * 0.42f, BoxX + (BoxW - BoxH * 0.58f - Basics.Measure(label, Th.Px(TextPx), TextWeight)) / 2);

        /// <summary>The sign's icon name (res/images/icon_&lt;name&gt;.png), or null for none.</summary>
        public string Icon
        {
            get => icon;
            set
            {
                if (value == icon) return;
                icon = value;
                // Without a sign a centred label goes back to the middle.
                if (string.IsNullOrEmpty(value)) { Sign.Hide(); PlaceText(); return; }
                Sign.ResourceUrl = Ui.Res(Ui.Icon(value));
                Sign.Show();
                PlaceSign();
                PlaceText();
            }
        }

        bool HasSign => !string.IsNullOrEmpty(icon);

        /// <summary>The sign in the design's accent (a favourite that is on, a playing speaker).</summary>
        public bool On
        {
            get => on;
            set { if (value == on) return; on = value; Restyle(); }
        }

        /// <summary>Drawn as focused without the focus (the chosen entry of a group whose focus is elsewhere).</summary>
        public bool Emphasized
        {
            get => emphasized;
            set { if (value == emphasized) return; emphasized = value; Restyle(); }
        }

        /// <summary>The width this pill wants for its label (and sign) at its height [h] (px).</summary>
        public float WantedWidth(float h) => Basics.Measure(label, Th.Px(TextPx), TextWeight) + h * (HasSign ? 1.5f : 1f);

        /// <summary>The fill's corner radius: a pill (half the height); a key of Fokus's keyboard rounds less.</summary>
        protected virtual float FillRadius => BoxH / 2;

        protected override void Sized()
        {
            Radius = FillRadius;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            PlaceSign();
            PlaceText();
        }

        /// <summary>The sign at the pill's left (0.42 of its height, centred on its middle); <see cref="FRound"/> centres it.</summary>
        protected virtual void PlaceSign()
        {
            if (BoxH <= 0) return;
            int size = (int)(BoxH * 0.42f);
            Basics.Frame(Sign, Grouped ? GroupLeft : BoxX + BoxH * 0.42f, BoxY + BoxH / 2 - size / 2f, size, size);
        }

        void PlaceText()
        {
            if (BoxH <= 0) return;
            float size = Th.Px(TextPx), base_ = BoxY + BoxH / 2 + size * 0.36f;
            bool middle = centred && !HasSign;
            float x = middle ? BoxX + BoxW / 2 : Grouped ? GroupLeft + BoxH * 0.58f : BoxX + BoxH * (HasSign ? 1.0f : 0.5f);
            if (middle)
            {
                if (text.HorizontalAlignment != HorizontalAlignment.Center) text.HorizontalAlignment = HorizontalAlignment.Center;
                text.Place(x, base_, Math.Max(1f, BoxW - BoxH * 0.8f));
            }
            else
            {
                if (text.HorizontalAlignment != HorizontalAlignment.Begin) text.HorizontalAlignment = HorizontalAlignment.Begin;
                text.Place(x, base_, Math.Max(1f, BoxX + BoxW - BoxH * 0.4f - x));
            }
        }

        protected override void OnFocus(bool focused) => Restyle();

        void Restyle()
        {
            bool lit = Focused || emphasized;
            uint solid = Th.FocusSolid ?? Th.Ink;
            uint litInk = Th.FocusSolid.HasValue ? Th.FocusInk : Th.Light;
            uint f = lit ? solid : flat ? 0u : Th.Calm;
            if (f != fillTint) { fillTint = f; if (f >> 24 == 0) fill.Hide(); else { fill.Show(); Basics.Tint(fill, f); } }
            uint ink = lit ? litInk : Th.Ink;
            if (ink != inkTint) { inkTint = ink; text.Color = ink; }
            uint s = lit ? litInk : on ? Th.On : Th.Ink;
            if (s != signTint) { signTint = s; Basics.Tint(Sign, s); }
        }
    }

    /// <summary>A round control with its sign alone (⏮ ⏯ ⏭, ☆ …; Android's FRound): the same fills as <see cref="FButton"/>.</summary>
    sealed class FRound : FButton
    {
        public FRound(Theme th, string icon, string desc) : base(th, "", icon)
        {
            Name = desc;
            FairyX = 0.85f;
            FairyScale = 0.36f;
        }

        protected override void PlaceSign()
        {
            if (BoxH <= 0) return;
            int size = (int)(BoxH * 0.42f);
            Basics.Frame(Sign, BoxX + BoxW / 2 - size / 2f, BoxY + BoxH / 2 - size / 2f, size, size);
        }
    }
}
