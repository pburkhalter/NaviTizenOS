using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// A compact glass pill with icon and label (the subpages' buttons: the wizard's, the pairing prompt's, the setup
    /// flows' choices). [icon]: a res path (<see cref="Icons"/>) or null.
    /// </summary>
    sealed class PillButton : GlassCard
    {
        readonly int heightDp, iconSize, gap, padH;
        readonly TextLabel label;
        readonly ImageView icon;
        int minWidthDp;

        public PillButton(string text, string icon, int heightDp, float sizeSp)
        {
            this.heightDp = heightDp;
            Radius = (heightDp * 0.24f).Dp();
            FairyAnchorX = 0.5f;
            FairyAnchorY = -1.0f;
            FairyScale = 1f;
            iconSize = ((int)Math.Min(24f, heightDp * 0.42f)).Dp();
            gap = 16.Dp();
            padH = 34.Dp();
            if (icon != null) this.icon = Icon(icon, iconSize);
            label = Labels.Label(text, sizeSp, Fonts.Medium);
            Content.Add(label);
            Resize(NaturalWidth, MeasureHeight(0));
        }

        /// <summary>The flat look (Fokus): dark label and icon on the white fill.</summary>
        protected override void InkChanged(bool dark) => Ink(dark, label, icon);

        /// <summary>The flat look's ink on [label] and [icon] (white, or dark on the focused fill).</summary>
        internal static void Ink(bool dark, TextLabel label, ImageView icon)
        {
            uint c = dark ? FlatInk : Colors.Text;
            label.TextColor = Colors.C(c);
            if (icon != null) Navi.Kit.Basics.Tint(icon, c);
        }

        public string Text
        {
            get => label.Text;
            set { if (value == label.Text) return; label.Text = value ?? ""; Resize(NaturalWidth, MeasureHeight(0)); }
        }

        public int MinWidthDp
        {
            get => minWidthDp;
            set { minWidthDp = value; Resize(NaturalWidth, MeasureHeight(0)); }
        }

        float TextWidth => Ui.NaturalWidth(label);

        public override int NaturalWidth
        {
            get
            {
                int inner = (icon != null ? iconSize + gap : 0) + (int)TextWidth + 2 * padH;
                return Math.Max(inner, minWidthDp.Dp()) + 2 * GlowPad;
            }
        }

        public override int MeasureHeight(int width) => heightDp.Dp() + 2 * GlowPad;

        protected override void OnContentSize(int cw, int ch)
        {
            float textW = TextWidth;
            float total = (icon != null ? iconSize + gap : 0) + textW;
            float x = cw / 2f - total / 2f;
            if (icon != null)
            {
                Center(icon, x + iconSize / 2f, ch / 2f, iconSize);
                x += iconSize + gap;
            }
            label.Position2D = new Position2D((int)Math.Round(x), (int)Fonts.CenteredTop(ch / 2f, label.PixelSize));
        }
    }

    /// <summary>Small glass chip with a leading icon (the subpages' "‹ Zurück").</summary>
    sealed class ChipButton : GlassCard
    {
        readonly int heightDp, iconSize, gap = 6.Dp(), padH = 16.Dp();
        readonly TextLabel label;
        readonly ImageView icon;

        public ChipButton(string text, string icon, float sizeSp, int heightDp)
        {
            this.heightDp = heightDp;
            GlowPad = 10.Dp();
            Radius = (heightDp / 2f).Dp();
            FocusScale = 1.08f;
            FairyAnchorX = 1.0f;
            FairyAnchorY = 0.0f;
            FairyScale = 0.42f;
            iconSize = ((int)(heightDp * 0.42f)).Dp();
            this.icon = Icon(icon, iconSize);
            label = Labels.Label(text, sizeSp, Fonts.Medium);
            Content.Add(label);
            Resize(NaturalWidth, MeasureHeight(0));
        }

        protected override void InkChanged(bool dark) => PillButton.Ink(dark, label, icon);

        public override int NaturalWidth => iconSize + gap + (int)Ui.NaturalWidth(label) + 2 * padH + 2 * GlowPad;
        public override int MeasureHeight(int width) => heightDp.Dp() + 2 * GlowPad;

        protected override void OnContentSize(int cw, int ch)
        {
            float total = iconSize + gap + Ui.NaturalWidth(label);
            float x = cw / 2f - total / 2f;
            Center(icon, x + iconSize / 2f, ch / 2f, iconSize);
            x += iconSize + gap;
            label.Position2D = new Position2D((int)Math.Round(x), (int)Fonts.CenteredTop(ch / 2f, label.PixelSize));
        }
    }
}
