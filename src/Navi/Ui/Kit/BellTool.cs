using System;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Kit
{
    /// <summary>
    /// The bell in the header's tools (owner 2026-12-04, drafts b1/b2/b7/b8; Android's BellTool, 1f2ae65): the design's
    /// line bell (2.5 px, design.py's <c>design_line_bell_24</c>) in ink in a 48 px circle, the focus shape like the other
    /// tools (Klar's seam; Fokus fills the circle solid and draws the bell dark). [Dot]: something is unread for the active
    /// profile (the design's `on` colour; on the focused or open disc it keeps a ring of that disc, b2). [Open]: its list
    /// shows (the bell on the chosen disc, b3).
    /// </summary>
    sealed class BellTool : FocusItem
    {
        readonly uint? solid;
        readonly ImageView disc, icon, ring, dot;
        bool dotOn, open;

        public BellTool(Theme th) : base(th, seam: true, bare: th.FocusSolid != null)
        {
            solid = th.FocusSolid;
            Name = T("notify.title");
            FairyX = 0.85f;
            FairyY = 0.1f;
            FairyScale = 0.34f;
            disc = AddOver(Basics.NinePatch(Basics.Fill(th.Px(24f))));
            disc.Hide();
            icon = AddOver(LineIcons.Picture("bell", LineIcons.Sheet, th.Ink));
            ring = AddOver(Basics.Picture("design_dot_22.png", (int)th.Px(16f), (int)th.Px(16f)));
            dot = AddOver(Basics.Picture("design_dot_22.png", (int)th.Px(11f), (int)th.Px(11f)));
            Basics.Tint(dot, th.On);
            ring.Hide();
            dot.Hide();
        }

        /// <summary>Something is unread for the active profile.</summary>
        public bool Dot
        {
            get => dotOn;
            set { if (value == dotOn) return; dotOn = value; Restyle(); }
        }

        /// <summary>Its list shows (the bell drawn „open“).</summary>
        public bool Open
        {
            get => open;
            set { if (value == open) return; open = value; Restyle(); }
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.Frame(disc, BoxX, BoxY, BoxW, BoxH);
            float cx = BoxX + BoxW / 2, cy = BoxY + BoxH / 2;
            LineIcons.Centre(icon, LineIcons.Sheet, cx, cy);
            float x = cx + Th.Px(9f), y = cy - Th.Px(10f), r = Th.Px(8f), d = Th.Px(5.5f);
            ring.Position2D = new Position2D((int)Math.Round(x - r), (int)Math.Round(y - r));
            dot.Position2D = new Position2D((int)Math.Round(x - d), (int)Math.Round(y - d));
            Restyle();
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            bool solidOn = Focused && solid != null;
            if (solidOn || (open && !Focused))
            {
                disc.Show();
                Basics.Tint(disc, solidOn ? solid.Value : Th.Chosen);
            }
            else disc.Hide();
            Basics.Tint(icon, solidOn ? Th.FocusInk : Th.Ink);
            if (!dotOn) { dot.Hide(); ring.Hide(); return; }
            dot.Show();
            // On the white disc (and the open one) the dot keeps a ring of it (b2): Klar's seam is light too.
            if (Focused || open)
            {
                ring.Show();
                Basics.Tint(ring, Focused ? solid ?? Th.Light : Th.Chosen);
            }
            else ring.Hide();
        }
    }
}
