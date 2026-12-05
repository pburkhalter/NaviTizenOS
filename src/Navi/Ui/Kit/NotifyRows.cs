using System;
using Navi.Core.Content;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// One row of the bell's list (drafts b3–b9; Android's NotifyRow, 1f2ae65): a picture at the left (a title's poster, or a
    /// service's sign on a calm square), two lines, and at the right the unread dot or the row's one action as a pill.
    /// Focused like the design's rows: a solid fill with dark text where the design fills solid (Fokus), else the light
    /// focus fill under the rim (Klar). Made once (the panel's pool, built ahead) and bound per entry: no view is made on
    /// a bind, a text only when it changed.
    /// </summary>
    sealed class NotifyRow : FocusItem, IHasPictures
    {
        public const float PosterW = 56f, PosterH = 84f, Sign = 56f;
        readonly uint? solid;
        readonly ImageView fill, signBg, sign, pillBg, dot;
        readonly RoundImage poster;
        readonly BaselineText title, line, pill;
        readonly float titleSize, lineSize, pillSize;
        string signFile, action = "";
        bool isSign, showDot;
        float pillW;

        public NotifyRow(Theme th) : base(th, bare: th.FocusSolid != null)
        {
            solid = th.FocusSolid;
            Radius = th.Px(14f);
            FairyX = 0.97f; FairyY = 0.1f; FairyScale = 0.4f;
            titleSize = th.Px(24f);
            lineSize = th.Px(20f);
            pillSize = th.Px(21f);
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, solid ?? th.FocusFill);
            fill.Hide();
            poster = AddUnder(new RoundImage());
            poster.Shape((int)th.Px(PosterW), (int)th.Px(PosterH), th.Px(8f), th.Thumb, th.Thumb);
            signBg = AddOver(Basics.NinePatch(Basics.Fill(th.Px(12f))));
            Basics.Tint(signBg, th.Calm);
            sign = AddOver(Basics.Picture("icon_info.png", (int)th.Px(30f), (int)th.Px(30f)));
            Basics.Tint(sign, th.Ink);
            signFile = "icon_info.png";
            title = AddOver(new BaselineText(titleSize, th.Ink, 600));
            line = AddOver(new BaselineText(lineSize, th.Muted, 400));
            pillBg = AddOver(Basics.NinePatch(Basics.Fill(th.Px(22f))));
            Basics.Tint(pillBg, th.Calm);
            pill = AddOver(new BaselineText(pillSize, th.Ink, 500));
            dot = AddOver(Basics.Picture("design_dot_22.png", (int)th.Px(12f), (int)th.Px(12f)));
            Basics.Tint(dot, th.On);
            Bound(false);
        }

        /// <summary>A requested title that is in the library now: its poster, „… ist verfügbar.“, who asked and when; [unread] its dot.</summary>
        public void Bind(NotifyEntry e, Func<string, string> names, bool unread)
        {
            Payload = e;
            isSign = false;
            showDot = unread;
            Texts(NotifyText.Title(e), NotifyText.Line(e, names), "");
            LoadPicture(e.Poster, (int)Th.Px(PosterW), (int)Th.Px(PosterH), f => poster.Set(f));
            Bound(true);
        }

        /// <summary>A service's problem: its sign, what is wrong since when, its one action as a pill.</summary>
        public void Bind(ServiceProblem p, string icon)
        {
            Payload = p;
            isSign = true;
            showDot = false;
            Request?.Cancel();
            Request = null;
            poster.Set(null);
            if (icon != signFile) { signFile = icon; sign.ResourceUrl = Basics.Img(icon); }
            Texts(NotifyText.Title(p), NotifyText.Line(p), NotifyText.Action(p));
            Bound(true);
        }

        void Texts(string t, string l, string a)
        {
            Name = t;
            title.Set(t);
            line.Set(l);
            if (a != action) { action = a; pill.Set(a); pillW = a.Length == 0 ? 0f : Basics.Measure(a, pillSize, 500) + Th.Px(30f); }
        }

        public void DropPictures()
        {
            Request?.Cancel();
            Request = null;
            poster.Set(null);
        }

        void Bound(bool shown)
        {
            if (isSign) { poster.Hide(); signBg.Show(); sign.Show(); }
            else { poster.Show(); signBg.Hide(); sign.Hide(); }
            if (pillW > 0) { pillBg.Show(); pill.Show(); } else { pillBg.Hide(); pill.Hide(); }
            if (showDot && pillW <= 0) dot.Show(); else dot.Hide();
            Arrange();
            if (!shown) return;
            Restyle();
        }

        protected override void Sized() => Arrange();

        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, left = BoxX + Th.Px(16f), right = BoxX + BoxW;
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float ph = Th.Px(PosterH), pw = Th.Px(PosterW), s = Th.Px(Sign);
            poster.Position2D = new Position2D((int)left, (int)(cy - ph / 2));
            Basics.Frame(signBg, left, cy - s / 2, s, s);
            float icon = Th.Px(30f);
            sign.Position2D = new Position2D((int)(left + s / 2 - icon / 2), (int)(cy - icon / 2));
            float x = left + (isSign ? s : pw) + Th.Px(20f);
            float end = pillW > 0 ? right - Th.Px(16f) - pillW - Th.Px(10f) : right - Th.Px(44f);
            title.Place(x, cy - Th.Px(6f), Math.Max(1f, end - x));
            line.Place(x, cy + Th.Px(26f), Math.Max(1f, end - x));
            if (pillW > 0)
            {
                float h = Th.Px(44f), pl = right - Th.Px(16f) - pillW;
                Basics.Frame(pillBg, pl, cy - h / 2, pillW, h);
                pill.Place(pl + Th.Px(15f), cy + pillSize * 0.36f, pillW);
            }
            float d = Th.Px(12f);
            dot.Position2D = new Position2D((int)(right - Th.Px(22f) - d / 2), (int)(cy - d / 2));
        }

        protected override void OnFocus(bool on)
        {
            if (on) fill.Show(); else fill.Hide();
            Restyle();
        }

        /// <summary>Fokus fills the focused row solid: its texts and sign turn to the focus ink, its pill to a faint dark.</summary>
        void Restyle()
        {
            if (solid == null) return;
            bool on = Focused;
            uint ink = on ? Th.FocusInk : Th.Ink;
            title.Color = ink;
            pill.Color = ink;
            line.Color = on ? (Th.FocusInk & 0xFFFFFFu) | 0xB0000000u : Th.Muted;
            Basics.Tint(sign, ink);
            uint calm = on ? 0x1A000000u : Th.Calm;
            Basics.Tint(signBg, calm);
            Basics.Tint(pillBg, calm);
        }
    }

    /// <summary>
    /// A pill of the bell's list (the filter „Meine · Alle“, „Alle löschen“; Android's NotifyButton): [Chosen] the chosen
    /// fill (the filter shown), [filled] a calm fill while idle; focused the design's seam (Klar's light one) or its solid
    /// fill (Fokus). [trash] draws a bin before the label.
    /// </summary>
    sealed class NotifyButton : FocusItem
    {
        readonly uint? solid;
        readonly bool trash, filled;
        readonly ImageView bg, bin;
        readonly BaselineText text;
        readonly float size, labelW;
        float fillRadius = -1;
        bool chosen;
        uint tint;

        public NotifyButton(Theme th, string label, bool trash = false, bool filled = false) : base(th, seam: true, bare: th.FocusSolid != null)
        {
            solid = th.FocusSolid;
            this.trash = trash;
            this.filled = filled;
            Name = label;
            FairyX = 0.92f; FairyY = 0f; FairyScale = 0.36f;
            size = th.Px(22f);
            labelW = Basics.Measure(label, size, 600);
            bg = AddOver(Basics.Placed(new ImageView()));
            if (trash) bin = AddOver(LineIcons.Picture("trash", LineIcons.Sheet, th.Ink));
            text = AddOver(new BaselineText(size, th.Ink, 600));
            text.Set(label);
            Restyle();
        }

        /// <summary>The shape's width for its label at height [h].</summary>
        public float WantedWidth(float h) => labelW + h * (trash ? 1.4f : 0.9f);

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); }
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(bg, Basics.Fill(Radius)); }
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float x = BoxX + BoxH * 0.45f, cy = BoxY + BoxH / 2;
            if (bin != null)
            {
                LineIcons.Centre(bin, LineIcons.Sheet, x + Th.Px(8f), cy);
                x += Th.Px(28f);
            }
            text.Place(x, cy + size * 0.36f, Math.Max(1f, BoxX + BoxW - x));
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            uint c = Focused && solid != null ? solid.Value : Focused ? 0u : chosen ? Th.Chosen : filled ? Th.Calm : 0u;
            if (c == 0) bg.Hide();
            else
            {
                bg.Show();
                if (c != tint) { tint = c; Basics.Tint(bg, c); }
            }
            uint ink = Focused && solid != null ? Th.FocusInk : Th.Ink;
            text.Color = ink;
            if (bin != null) Basics.Tint(bin, ink);
        }
    }
}
