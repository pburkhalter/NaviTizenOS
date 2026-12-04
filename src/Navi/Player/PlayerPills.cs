using System;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Playback
{
    /// <summary>
    /// A pill of the design (`button()` in render.py): 64 px high, 32 px padding, primary = light fill with ink text,
    /// secondary = "#ffffff33" with light text; focus = 4 px light rim with a dark outer edge, inside the view's bounds
    /// (4 px pad on every side). [Ring] shows the rim without real focus (the one action OK triggers while the video
    /// plays). As a list row (<see cref="Checked"/> not null) it is transparent with a check mark for the selected entry.
    /// On the dark video the rim's dark edge disappears and its light line vanishes in the light primary fill, so an idle
    /// pill is drawn a little dimmer (as TextButton.OnDark): the focused one stands out.
    /// </summary>
    sealed class Pill : View, IPlayerItem
    {
        readonly Style st;
        readonly bool primary;
        readonly float pad, h;
        readonly Rim rim;
        readonly ImageView fill, check;
        readonly BaselineText label;
        string text;
        bool ring, focused;
        bool? @checked;
        uint tint, inkTint;
        float fixedWidth;

        public Action OnClick;
        /// <summary>The view's size (the shape and its pad).</summary>
        public int ViewW { get; private set; }
        public int ViewH { get; private set; }

        ImageView icon;

        /// <summary>[iconName]: a line icon before the label (the still card's „▷ Weiter“).</summary>
        public Pill(Style st, string text, bool primary, string iconName = null) : this(st, text, primary)
        {
            if (iconName == null) return;
            icon = LineIcons.Picture(iconName, LineIcons.Sheet, primary ? st.Ink : st.Light);
            Add(icon);
            Lay();
        }

        public Pill(Style st, string text, bool primary)
        {
            this.st = st;
            this.primary = primary;
            Ui.TopLeftPlaced(this);
            pad = st.Px(st.FocusWidth);
            h = st.Px(st.ButtonHeight);
            rim = new Rim(this, h / 2);
            fill = Basics.NinePatch(Basics.Fill(h / 2));
            Add(fill);
            check = Basics.Picture("design_icon_check.png", 32, 32);
            Basics.Tint(check, st.Light);
            check.Hide();
            Add(check);
            label = new BaselineText(st.Px(st.Body), primary ? st.Ink : st.Light, 600);
            Add(label);
            rim.AddLight(this);
            this.text = text ?? "";
            label.Set(this.text);
            Lay();
        }

        public View View => this;

        public string Label
        {
            get => text;
            set { value = value ?? ""; if (value == text) return; text = value; label.Set(text); Lay(); }
        }

        public bool Ring
        {
            get => ring;
            set { if (value == ring) return; ring = value; Restyle(); }
        }

        /// <summary>Row mode: null = a button; true/false = a selectable row with (or without) its check mark.</summary>
        public bool? Checked
        {
            get => @checked;
            set { if (value == @checked) return; @checked = value; Lay(); }
        }

        /// <summary>Fixed width in canvas px (rows); 0 = as wide as the text.</summary>
        public float FixedWidth
        {
            get => fixedWidth;
            set { if (value == fixedWidth) return; fixedWidth = value; Lay(); }
        }

        float CheckSpace => @checked != null ? st.Px(40f) : 0f;

        void Lay()
        {
            float w = fixedWidth > 0 ? st.Px(fixedWidth) : Math.Max(st.Px(160f), Basics.Measure(text, st.Px(st.Body), 600) + st.Px(64f) + CheckSpace
                + (icon != null ? st.Px(36f) : 0f));
            ViewW = (int)(w + 2 * pad);
            ViewH = (int)(h + 2 * pad);
            Size2D = new Size2D(ViewW, ViewH);
            float l = pad, t = pad, r = ViewW - pad, b = ViewH - pad;
            Basics.Frame(fill, l, t, r - l, b - t);
            rim.Place(l, t, r - l, b - t);
            // Android: baseline = the shape's centre − (ascent + descent) / 2.
            float baseline = (t + b) / 2 + (Fonts.Ascent(st.Px(st.Body)) - Fonts.Descent(st.Px(st.Body))) / 2;
            float x = l + st.Px(@checked != null || icon != null ? 64f : 32f);
            label.Place(x, baseline, r - st.Px(24f) - x);
            if (icon != null) LineIcons.Centre(icon, LineIcons.Sheet, l + st.Px(40f), (t + b) / 2);
            // The ✓ (Android draws "✓" at left + 26 on the baseline): the design's check mark, its strokes' middle there.
            check.Position2D = new Position2D((int)(l + st.Px(18f)), (int)(baseline - st.Px(24f)));
            Restyle();
        }

        void Restyle()
        {
            bool focus = focused || ring;
            if (st.Minimal) { RestyleMinimal(focus); return; }
            rim.Show(focus);
            uint c = primary ? st.Primary : @checked != null ? (focus ? 0x29FFFFFFu : 0u) : Style.Secondary;
            if (c == 0) fill.Hide();
            else
            {
                fill.Show();
                uint want = focus ? c : ((c >> 24) * 3 / 4) << 24 | (c & 0xFFFFFF);
                if (want != tint) { tint = want; Basics.Tint(fill, want); }
            }
            if (@checked == true) check.Show(); else check.Hide();
        }

        /// <summary>The minimal player (Android's drawMinimal): calm when idle, white with dark text when focused (or taken by OK), no rim.</summary>
        void RestyleMinimal(bool focus)
        {
            uint c = focus ? Style.Lit : @checked != null ? 0u : Style.Secondary;
            if (c == 0) fill.Hide();
            else
            {
                fill.Show();
                if (c != tint) { tint = c; Basics.Tint(fill, c); }
            }
            uint ink = focus ? Style.LitInk : st.Light;
            if (ink != inkTint)
            {
                inkTint = ink;
                label.Color = ink;
                Basics.Tint(check, ink);
                if (icon != null) Basics.Tint(icon, ink);
            }
            if (@checked == true) check.Show(); else check.Hide();
        }

        public void Focus(bool on)
        {
            if (on == focused) return;
            focused = on;
            Restyle();
        }

        public bool Key(string k) => false;

        public void Click() => OnClick?.Invoke();
    }

    /// <summary>
    /// „⏭ Abspann überspringen“ (owner 2026-11-29, G1, drafts g1-ueberspringen and g1-automatisch; Android's SkipPill): the
    /// light pill with the skip glyph; counting down (<see cref="Count"/> &gt; 0, „Automatisch“) the passed part of the pill
    /// lies under a darker veil (0..1, in whole seconds) and the seconds left stand at its right end. The ring shows that
    /// OK takes it.
    /// </summary>
    sealed class SkipPill : View
    {
        readonly Style st;
        readonly float pad, h;
        readonly Rim rim;
        readonly ImageView fill, veil, glyph;
        readonly View veilClip;
        readonly BaselineText label, digits;
        string text = "";
        bool ring;
        int count;
        float passed;
        public int ViewW { get; private set; }
        public int ViewH { get; private set; }

        public SkipPill(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            pad = st.Px(st.FocusWidth);
            h = st.Px(st.ButtonHeight);
            rim = new Rim(this, h / 2);
            fill = Style.Fill(h / 2, st.Primary);
            Add(fill);
            // The veil: a whole pill's shape cut at the passed part (its left end keeps the round edge).
            veilClip = Basics.Placed(new View { ClippingMode = ClippingModeType.ClipToBoundingBox });
            veil = Style.Fill(h / 2, 0x2E101D39);
            veilClip.Add(veil);
            Add(veilClip);
            glyph = LineIcons.Picture("skip", LineIcons.Sheet, st.Ink);
            Add(glyph);
            label = new BaselineText(st.Px(st.Body), st.Ink, 600);
            digits = new BaselineText(st.Px(st.Body), st.Ink, 600, HorizontalAlignment.Center);
            Add(label);
            Add(digits);
            rim.AddLight(this);
            Lay();
        }

        public string Label
        {
            get => text;
            set { value = value ?? ""; if (value == text) return; text = value; Name = value; label.Set(text); Lay(); }
        }

        public bool Ring
        {
            get => ring;
            set { if (value == ring) return; ring = value; rim.Show(value); }
        }

        /// <summary>The countdown: [n] seconds left (0: none), [part] of it passed (0..1).</summary>
        public void Count(int n, float part)
        {
            bool wide = (n > 0) != (count > 0);
            count = n;
            passed = Math.Max(0f, Math.Min(1f, part));
            if (wide) Lay(); else Veil();
        }

        public int Seconds => count;

        void Lay()
        {
            float w = st.Px(64f + 32f) + Basics.Measure(text, st.Px(st.Body), 600) + (count > 0 ? st.Px(56f) : 0f);
            ViewW = (int)(w + 2 * pad);
            ViewH = (int)(h + 2 * pad);
            Size2D = new Size2D(ViewW, ViewH);
            float l = pad, t = pad, r = ViewW - pad, b = ViewH - pad;
            Basics.Frame(fill, l, t, r - l, b - t);
            rim.Place(l, t, r - l, b - t);
            veilClip.Position2D = new Position2D((int)l, (int)t);
            Basics.Frame(veil, 0, 0, r - l, b - t);
            LineIcons.Centre(glyph, LineIcons.Sheet, l + st.Px(36f), (t + b) / 2);
            float baseline = (t + b) / 2 + (Fonts.Ascent(st.Px(st.Body)) - Fonts.Descent(st.Px(st.Body))) / 2;
            label.Place(l + st.Px(64f), baseline, r - l);
            digits.Place(r - st.Px(36f), baseline, st.Px(48f));
            Veil();
        }

        /// <summary>The seconds and the veil over the passed part.</summary>
        void Veil()
        {
            if (count <= 0) { digits.Hide(); veilClip.Hide(); return; }
            digits.Set(count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            digits.Show();
            int w = (int)((ViewW - 2 * pad) * passed);
            if (w <= 0) { veilClip.Hide(); return; }
            veilClip.Size2D = new Size2D(w, (int)h);
            veilClip.Show();
        }
    }
}
