using System;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// A state's chip (owner 2026-11-29, H2, s2; Android's MediaCard.drawChip and ChipPainter): a 34 px capsule with a line
    /// icon (17 px) and its label (18 px, semibold); a state dark (`panelDark`, light text), an action light (`primary`, ink)
    /// with a › after the label („+ Anfragen ›“). Its parts are made once; <see cref="Bind"/> changes only what differs.
    /// Placed by its top left (<see cref="At"/>) or its right end (<see cref="EndAt"/>).
    /// </summary>
    sealed class StateChip : View
    {
        const float H = 34f, TextPx = 18f;
        readonly Theme th;
        readonly ImageView fill, icon;
        readonly BaselineText label, chevron;
        string iconName = "", text = "";
        bool action, bound;

        public StateChip(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            fill = Basics.NinePatch(Basics.Fill(th.Px(H / 2)));
            Add(fill);
            icon = LineIcons.Picture("check", LineIcons.Chip, th.Light);
            iconName = "check";
            Add(icon);
            label = new BaselineText(th.Px(TextPx), th.Light, 600);
            Add(label);
            chevron = new BaselineText(th.Px(TextPx), th.Ink, 600);
            chevron.Set("›");
            Add(chevron);
            chevron.Hide();
            Hide();
        }

        /// <summary>Its width now (px).</summary>
        public float Width { get; private set; }

        /// <summary>Shows [icon] and [text] as a state, or as an action ([action]: light with ›); [text] "" hides it.</summary>
        public void Bind(string icon, string text, bool action)
        {
            if (string.IsNullOrEmpty(text)) { Hide(); return; }
            if (bound && icon == iconName && text == this.text && action == this.action) { Show(); return; }
            bound = true;
            this.text = text;
            this.action = action;
            if (icon != iconName) { iconName = icon; LineIcons.Set(this.icon, icon, LineIcons.Chip); }
            uint ink = action ? th.Ink : th.Light;
            Basics.Tint(fill, action ? th.Primary : th.PanelDark);
            Basics.Tint(this.icon, ink);
            label.Color = ink;
            label.Set(text);
            float h = th.Px(H), tw = Basics.Measure(text, th.Px(TextPx), 600), tail = action ? th.Px(18f) : 0f;
            Width = th.Px(28f + 22f) + tw + tail;
            Size2D = new Size2D((int)Math.Ceiling(Width), (int)h);
            Basics.Frame(fill, 0, 0, Width, h);
            // Android: the icon's 17 px box from x 12, the label from 36.
            LineIcons.Centre(this.icon, LineIcons.Chip, th.Px(12f) + LineIcons.Chip / 2f, h / 2);
            float base_ = h / 2 + th.Px(TextPx) * 0.36f, x = th.Px(14f + 22f);
            label.Place(x, base_, tw + th.Px(4f));
            if (action) { chevron.Place(x + tw + th.Px(6f), base_, th.Px(14f)); chevron.Show(); } else chevron.Hide();
            Show();
        }

        /// <summary>Its top left at [x], [y] (px in its parent).</summary>
        public void At(float x, float y) => Position2D = new Position2D((int)x, (int)y);

        /// <summary>Its right end at [right], centred on [cy].</summary>
        public void EndAt(float right, float cy) => At(right - Width, cy - th.Px(H) / 2);
    }
}
