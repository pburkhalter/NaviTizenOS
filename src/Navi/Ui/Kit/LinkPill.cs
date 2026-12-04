using System;
using Navi.Core.Theming;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// A word that leads somewhere (Android's full-screen Start MenuItem and Fokus's RowLink): its label in ink; focused a
    /// pill of the design's solid focus (`focus_solid`, else the ink) with the label dark on it; <see cref="Current"/> draws a
    /// thin line under the label while it is not focused (the area the shown content belongs to). Its views are made once;
    /// a focus change only tints them.
    /// </summary>
    sealed class LinkPill : FocusItem
    {
        readonly float textPx, inset;
        readonly int weight;
        readonly ImageView fill;
        readonly View line;
        readonly BaselineText text;
        bool current;

        /// <summary>[label] at [textPx] (design px) and [weight], [inset] design px from the pill's edges.</summary>
        public LinkPill(Theme th, string label, float textPx, int weight = 500, float inset = 12f) : base(th, bare: true)
        {
            this.textPx = th.Px(textPx);
            this.inset = th.Px(inset);
            this.weight = weight;
            FairyX = 0.9f;
            FairyY = 0f;
            FairyScale = 0.38f;
            Name = label;
            fill = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(fill, th.FocusSolid ?? th.Ink);
            fill.Hide();
            line = AddOver(new View { BackgroundColor = Colors.C(th.Ink) });
            Ui.TopLeftPlaced(line);
            line.Hide();
            text = AddOver(new BaselineText(this.textPx, th.Ink, weight));
            text.Set(label);
            Label = label;
        }

        public string Label { get; private set; }

        /// <summary>The pill's width for its label (px).</summary>
        public float WantedWidth => Basics.Measure(Label, textPx, weight) + 2 * inset;

        /// <summary>The area the shown content belongs to: a line under the label while it is not focused.</summary>
        public bool Current
        {
            get => current;
            set { if (value == current) return; current = value; Restyle(); }
        }

        float fillRadius = -1f;

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float t = Math.Max(1f, Th.Px(2f));
            Basics.Frame(line, BoxX + inset, BoxY + BoxH - t, Math.Max(1f, BoxW - 2 * inset), t);
            text.Place(BoxX + inset, BoxY + BoxH / 2 + textPx * 0.36f, Math.Max(1f, BoxW - inset));
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            if (Focused) fill.Show(); else fill.Hide();
            if (current && !Focused) line.Show(); else line.Hide();
            text.Color = Focused ? (Th.FocusSolid.HasValue ? Th.FocusInk : Th.Light) : Th.Ink;
        }
    }
}
