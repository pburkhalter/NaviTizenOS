using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// ⏮ ⏯ ⏭ of the player (Android's PlayerButton): light glyphs like the design's (design.py's `design_player_*`, tinted),
    /// a round focus shape: the veil's disc under the glyph with the rim.
    /// </summary>
    sealed class PlayerButton : FocusItem
    {
        public const int Previous = 0, Pause = 1, Play = 2, Next = 3;
        readonly ImageView focusFill, glyph;
        int kind;

        public PlayerButton(Theme th, int kind) : base(th)
        {
            this.kind = kind;
            FairyX = 0.82f;
            FairyY = 0.12f;
            FairyScale = 0.38f;
            focusFill = AddOver(Basics.Placed(new ImageView()));
            focusFill.Hide();
            glyph = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(glyph, th.Light);
            ShowKind();
        }

        public int Kind
        {
            get => kind;
            set { if (value == kind) return; kind = value; ShowKind(); }
        }

        void ShowKind()
        {
            Name = kind == Previous ? T("music.previous") : kind == Next ? T("music.next") : T("music.play_pause");
            var file = kind == Previous ? "previous" : kind == Next ? "next" : kind == Play ? "play" : "pause";
            glyph.ResourceUrl = Basics.Img("design_player_" + file + ".png");
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.SetNinePatch(focusFill, Basics.Fill(Radius));
            Basics.Tint(focusFill, Th.Veil);
            Basics.Frame(focusFill, BoxX, BoxY, BoxW, BoxH);
            // The glyph's square is the button's shape (design.py draws it around the centre).
            Basics.Frame(glyph, BoxX, BoxY, BoxW, BoxH);
        }

        protected override void OnFocus(bool on)
        {
            if (on) focusFill.Show(); else focusFill.Hide();
        }
    }

    /// <summary>
    /// The player's volume (owner 2026-11-29, variant A, vol-a-player-gruppe; Android's VolumeButton, ac4d42a, 96f3733): a
    /// round 🔈 at the end of ⏮ ⏯ ⏭ that grows into „🔈 ↑ 35 % ↓“ on the veil with the rim when focused; Up/Down ask
    /// <see cref="OnStep"/>. Its view is as wide as the grown pill (nothing lays out on a focus step: the veil and the rim
    /// change their width, the value's label only shows).
    /// </summary>
    sealed class VolumeButton : FocusItem
    {
        readonly ImageView veil, icon;
        readonly BaselineText text;
        readonly float round;
        readonly int iconSize;
        int value = -1;
        float grown;
        public Action<bool> OnStep;

        public VolumeButton(Theme th) : base(th)
        {
            round = th.Px(76f);
            iconSize = (int)th.Px(30f);
            FairyX = 0.5f; FairyY = 0.1f; FairyScale = 0.38f;
            veil = AddOver(Basics.NinePatch(Basics.Fill(round / 2)));
            Basics.Tint(veil, th.Veil);
            veil.Hide();
            icon = AddOver(LineIcons.Picture("speaker", iconSize, th.Light));
            text = AddOver(new BaselineText(th.Px(24f), th.Light, 600));
            text.Hide();
            Value = 0;
            Keys = k =>
            {
                if (k != "Up" && k != "Down") return false;
                OnStep?.Invoke(k == "Up");
                return true;
            };
        }

        static string LabelOf(int v) => "↑  " + T("format.percent", v) + "  ↓";

        /// <summary>The view's width: the grown pill with the widest value („100 %“).</summary>
        public float Full => round + Basics.Measure(LabelOf(100), Th.Px(24f), 600) + Th.Px(26f);

        public int Value
        {
            get => value;
            set
            {
                if (value == this.value) return;
                this.value = value;
                var l = LabelOf(value);
                text.Set(l);
                grown = round + Basics.Measure(l, Th.Px(24f), 600) + Th.Px(26f);
                Name = T("music.volume") + " " + T("format.percent", value);
                Shape();
            }
        }

        /// <summary>The round button, or the grown pill while focused.</summary>
        protected override (float x, float y, float w, float h, float r) RimShape => (BoxX, BoxY, Focused ? grown : round, round, round / 2);

        protected override void Sized()
        {
            Radius = round / 2;
            LineIcons.Centre(icon, iconSize, BoxX + round / 2, BoxY + BoxH / 2);
            text.Place(BoxX + round - Th.Px(6f), BoxY + BoxH / 2 + Th.Px(24f) * 0.36f, Math.Max(1f, BoxW - round));
            Shape();
        }

        void Shape()
        {
            if (BoxW <= 0) return;
            Basics.Frame(veil, BoxX, BoxY, Focused ? grown : round, round);
            RimMoved();
        }

        protected override void OnFocus(bool on)
        {
            if (on) { veil.Show(); text.Show(); } else { veil.Hide(); text.Hide(); }
            Shape();
        }
    }

    /// <summary>
    /// The player's progress (Android's PlayerSeek; render.py: 750 × 8 at y 674, the track `calm`, the elapsed time below
    /// on the left, the length on the right). Focusable when the service can seek: Left/Right jump −10 / +30 s; the focus is
    /// a knob with the rim on the bar's end.
    /// </summary>
    sealed class PlayerSeek : FocusItem, IKeyItem
    {
        public Action<long> OnSeek;
        readonly ImageView track, bar, knob;
        readonly BaselineText left, right;
        long duration, posMs;
        bool seekable;
        string leftText = "", rightText = "";
        /// <summary>The bar's height in design px (Klar 8; Fokus's thin line).</summary>
        readonly float thick;

        /// <summary>
        /// The progress in Klar's dark player (light times and bar, 8 px); a design passes its own [ink] (times, bar and
        /// knob) and the bar's [thickness] in design px (Fokus: its ink, a thin line).
        /// </summary>
        public PlayerSeek(Theme th, uint? ink = null, float thickness = 8f) : base(th)
        {
            CanFocus = false;
            Name = T("music.position");
            thick = thickness;
            uint lit = ink ?? th.Light;
            // The track and bar under the rim's dark edge (Android draws the knob's rim over them), the knob over it.
            track = AddUnder(Basics.NinePatch(Basics.Bar(thickness)));
            bar = AddUnder(Basics.NinePatch(Basics.Bar(thickness)));
            Basics.Tint(track, th.Calm);
            Basics.Tint(bar, lit);
            bar.Hide();
            knob = AddOver(Basics.NinePatch(Basics.Fill(13)));
            Basics.Tint(knob, lit);
            knob.Hide();
            left = AddOver(new BaselineText(th.Caption, lit));
            right = AddOver(new BaselineText(th.Caption, lit, 400, HorizontalAlignment.End));
        }

        public long Duration
        {
            get => duration;
            set { if (value == duration) return; duration = value; Place(); }
        }

        public bool Seekable
        {
            get => seekable;
            set { seekable = value; CanFocus = value; }
        }

        /// <summary>Shows [ms] (the bar, the knob and the times change only when they differ).</summary>
        public void SetPosition(long ms)
        {
            var l = TimeText.Duration(ms);
            var r = duration > 0 ? TimeText.Duration(duration) : "";
            if (ms == posMs && l == leftText && r == rightText) return;
            posMs = ms;
            leftText = l;
            rightText = r;
            left.Set(l);
            right.Set(r);
            Place();
        }

        float Fraction => duration > 0 ? Math.Max(0f, Math.Min(1f, posMs / (float)duration)) : 0f;

        /// <summary>render.py: the bar 8 px high at y 674 (10 below the shape's top), the times' baseline at 725.</summary>
        float BarY => BoxY + Th.Px(10f);

        protected override void Sized()
        {
            float h = Th.Px(thick), y = BarY;
            Basics.Frame(track, BoxX, y, BoxW, h);
            left.Place(BoxX, y + Th.Px(51f), BoxW / 2);
            right.Place(BoxX + BoxW, y + Th.Px(51f), BoxW / 2);
            Place();
        }

        void Place()
        {
            if (BoxW <= 0) return;
            float h = Th.Px(thick), y = BarY, bw = BoxW * Fraction;
            if (bw >= 1f)
            {
                Basics.Frame(bar, BoxX, y, Math.Max(h, bw), h);
                if (!bar.Visibility) bar.Show();
            }
            else if (bar.Visibility) bar.Hide();
            var (kx, ky, kw, kh, _) = RimShape;
            knob.Position2D = new Position2D((int)kx, (int)ky);
            knob.Size2D = new Size2D((int)kw, (int)kh);
            RimMoved();
        }

        /// <summary>The focus: a knob of 26 px on the bar's end, the rim around it.</summary>
        protected override (float x, float y, float w, float h, float r) RimShape
        {
            get
            {
                float k = Th.Px(13f), cx = BoxX + BoxW * Fraction, cy = BarY + Th.Px(thick / 2);
                return ((float)Math.Round(cx - k), (float)Math.Round(cy - k), 2 * k, 2 * k, k);
            }
        }

        protected override void OnFocus(bool on)
        {
            if (on) knob.Show(); else knob.Hide();
        }

        /// <summary>Left/Right seek when the service can; the page's own keys for it come first.</summary>
        public bool HandleKey(string k)
        {
            if (Keys != null && Keys(k)) return true;
            long d = k == "Left" ? -10_000L : k == "Right" ? 30_000L : 0L;
            if (d == 0 || !seekable) return false;
            OnSeek?.Invoke(d);
            return true;
        }

        /// <summary>The fairy sits on the knob.</summary>
        public override (float x, float y, float scale) Anchor()
        {
            var (x, y) = Ui.TopLeft(this);
            return (x + BoxX + BoxW * Fraction + Th.Px(10f), y + BoxY, 0.36f);
        }
    }

    /// <summary>
    /// "Als Nächstes" (44; Android's QueuePanel): a dark panel at the right with the next tracks; Right from ⏭ opens it,
    /// Left or Back closes it, and so does leaving it by any key.
    /// </summary>
    sealed class QueuePanel : FocusItem
    {
        /// <summary>The most tracks it lists (the player asks for eight).</summary>
        const int Max = 8;
        public bool Available;
        public System.Action OnOpen;
        readonly ImageView bg;
        readonly BaselineText head;
        readonly BaselineText[] lines = new BaselineText[Max];
        IReadOnlyList<string> items = new string[0];

        public QueuePanel(Theme th) : base(th)
        {
            Radius = th.StatusRadius;
            Name = T("music.up_next");
            FairyX = 0.9f;
            FairyY = 0.02f;
            FairyScale = 0.36f;
            bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(bg, th.PanelDark);
            head = AddOver(new BaselineText(th.Caption, th.Light, 600));
            head.Set(T("music.up_next"));
            for (int i = 0; i < Max; i++) lines[i] = AddOver(new BaselineText(th.Caption, th.Light));
            FocusChanged += (item, has) => { if (!has && Visibility) Hide(); };
        }

        /// <summary>The next tracks' titles ("02 · Wege" …).</summary>
        public IReadOnlyList<string> Items
        {
            get => items;
            set
            {
                if (value.SequenceEqual(items)) return;
                items = value;
                for (int i = 0; i < Max; i++)
                    lines[i].Set(i < value.Count ? (i < 8 ? "0" + (i + 2) : (i + 2).ToString()) + " · " + value[i] : "");
            }
        }

        protected override void Sized()
        {
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float x = BoxX + Th.Px(24f), w = BoxW - Th.Px(48f);
            head.Place(x, BoxY + Th.Px(52f), w);
            for (int i = 0; i < Max; i++)
            {
                float y = BoxY + Th.Px(110f) + i * Th.Px(48f);
                lines[i].Place(x, y, w);
                // Only lines inside the panel (Android stops drawing 20 px above its bottom).
                if (y > BoxY + BoxH - Th.Px(20f)) lines[i].Hide(); else lines[i].Show();
            }
        }

        public bool Open()
        {
            if (!Available) return false;
            Show();
            OnOpen?.Invoke();
            return Basics.RequestFocus(this);
        }

        /// <summary>Closes it and puts the focus on [back] (null: nowhere new); false when it was closed.</summary>
        public bool Close(IFocusItem back)
        {
            if (!Visibility) return false;
            if (back != null) Basics.RequestFocus(back);
            Hide();
            return true;
        }
    }
}
