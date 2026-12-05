using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Wizard
{
    /// <summary>
    /// The wizard's buttons (Android's WizButton, drafts e1–e16): a glass pill 32 dp high with an optional icon before the
    /// label ([trailing]: after it, „Weiter ›“). <see cref="Dim"/>: not available yet (faint, not focusable).
    /// </summary>
    sealed class WizButton : GlassCard, IFocusable
    {
        public const int HeightDp = 32;
        readonly TextLabel label;
        readonly ImageView icon;
        readonly bool trailing;
        readonly int iconSize = 11.Dp(), gap = 8.Dp(), padH = 16.Dp();
        bool dim;

        public WizButton(string text, string iconName = null, bool trailing = false)
        {
            this.trailing = trailing;
            GlowPad = 12.Dp();
            Radius = 16f.Dp();
            FairyAnchorX = 1f; FairyAnchorY = 0f; FairyScale = 0.45f;
            if (iconName != null) icon = Icon(Icons.Res(iconName), iconSize);
            label = Labels.Label(text, 12.5f, Fonts.Medium);
            Content.Add(label);
            Ui.Describe(this, text);
            Resize(NaturalWidth, MeasureHeight(0));
        }

        public string Text
        {
            get => label.Text;
            set
            {
                if (value == label.Text) return;
                label.Text = value ?? "";
                Ui.Describe(this, value);
                Resize(NaturalWidth, MeasureHeight(0));
            }
        }

        /// <summary>Not available yet: drawn faint and not focusable.</summary>
        public bool Dim
        {
            get => dim;
            set { if (value == dim) return; dim = value; Opacity = value ? 0.42f : 1f; }
        }

        public bool Focusable => !dim;

        /// <summary>The flat look (Fokus): dark label and icon on the white fill (Android's inkChanged).</summary>
        protected override void InkChanged(bool dark) => PillButton.Ink(dark, label, icon);

        public override int NaturalWidth => (icon != null ? iconSize + gap : 0) + (int)Math.Ceiling(Ui.NaturalWidth(label)) + 2 * padH + 2 * GlowPad;
        public override int MeasureHeight(int width) => HeightDp.Dp() + 2 * GlowPad;

        protected override void OnContentSize(int cw, int ch)
        {
            float tw = Ui.NaturalWidth(label);
            float total = tw + (icon != null ? iconSize + gap : 0);
            float x = cw / 2f - total / 2f;
            int ty = (int)Fonts.CenteredTop(ch / 2f, label.PixelSize);
            if (icon != null && !trailing) { Center(icon, x + iconSize / 2f, ch / 2f, iconSize); x += iconSize + gap; }
            label.Position2D = new Position2D((int)Math.Round(x), ty);
            if (icon != null && trailing) Center(icon, x + tw + gap + iconSize / 2f, ch / 2f, iconSize);
        }
    }

    /// <summary>
    /// A row of a step's panel (Android's RowCard, drafts e6, e8, e11, e16): icon, title and a line under it, a value at the
    /// right (in <see cref="TrailColor"/>), a chevron when it leads somewhere; <see cref="OnCycle"/> makes Left/Right change
    /// its value (drawn „‹ value ›“ while focused). [info]: a line of a list only (not focusable).
    /// </summary>
    sealed class RowCard : GlassCard, IFocusItem, IFocusable, IKeyItem
    {
        readonly int heightDp;
        readonly bool info;
        readonly ImageView icon, tint;
        readonly TextLabel title, subtitle, trail, chevron;
        string titleText = "", subText = "", trailText = "", iconName;
        uint trailColor = Colors.Text;
        bool hasChevron, faint, focusedNow;
        int width;

        public RowCard(int heightDp = 44, bool info = false)
        {
            this.heightDp = heightDp;
            this.info = info;
            GlowPad = 10.Dp();
            Radius = 12f.Dp();
            FocusScale = 1.015f;
            FairyAnchorX = 1f; FairyAnchorY = 0f; FairyScale = 0.4f;
            tint = new ImageView();
            Ui.TopLeftPlaced(tint);
            Content.Add(tint);
            float r = 12f.Dp();
            // The flat look (Fokus) has its own fill; the glass look a light tint over the glass.
            if (Flat) tint.Hide();
            else Shapes.Get(() => Shapes.Fill(r), f => { if (tint.HasBody()) { tint.ResourceUrl = f; Icons.Tint(tint, 0x14FFFFFF); } });
            icon = new ImageView();
            Ui.TopLeftPlaced(icon);
            icon.Hide();
            Content.Add(icon);
            // A low row (Fertig's list, draft e16) has its texts a size smaller.
            bool low = heightDp < 34;
            title = Labels.Label("", low ? 12f : 13f, Fonts.Medium);
            subtitle = Labels.Label("", low ? 9f : 9.5f, Fonts.Regular, Colors.TextDim);
            trail = Labels.Label("", low ? 11f : 12f, Fonts.Medium);
            chevron = Labels.Label("›", 12f, Fonts.Medium, Colors.TextDim);
            chevron.Hide();
            foreach (var l in new[] { title, subtitle, trail, chevron }) Content.Add(l);
        }

        public string Title { get => titleText; set { if (value == titleText) return; titleText = value ?? ""; Ui.Describe(this, titleText); Relayout(); } }
        public string Subtitle { get => subText; set { if (value == subText) return; subText = value ?? ""; Relayout(); } }
        public string Trail { get => trailText; set { if (value == trailText) return; trailText = value ?? ""; Relayout(); } }
        public uint TrailColor { get => trailColor; set { if (value == trailColor) return; trailColor = value; if (!inkDark) trail.TextColor = Colors.C(value); } }
        public bool Chevron { get => hasChevron; set { if (value == hasChevron) return; hasChevron = value; Relayout(); } }

        /// <summary>A row that stands back (a source that is hidden, a step that is not done).</summary>
        public bool Faint { get => faint; set { if (value == faint) return; faint = value; Opacity = value ? 0.55f : 1f; } }

        /// <summary>The icon (Android's drawable name, e.g. "tv"); null: none.</summary>
        public string IconName
        {
            get => iconName;
            set
            {
                if (value == iconName) return;
                iconName = value;
                if (value == null) icon.Hide();
                else { icon.ResourceUrl = Ui.Res(Icons.Res(value)); icon.Show(); }
                Relayout();
            }
        }

        /// <summary>Left/Right change the row's value (−1, +1).</summary>
        public Action<int> OnCycle;

        public bool Focusable => !info;
        public int VisibleHeight => heightDp.Dp();

        /// <summary>The flat look rounds its buttons fully; a row keeps its corners (Android's RowCard).</summary>
        protected override float FlatRadius(int ch) => 12f.Dp();

        /// <summary>The flat look's focus (Android's inkChanged): dark title, value, chevron and icon, a dark grey line.</summary>
        protected override void InkChanged(bool dark)
        {
            inkDark = dark;
            title.TextColor = Colors.C(dark ? FlatInk : Colors.Text);
            subtitle.TextColor = Colors.C(dark ? 0xFF3A3D44u : Colors.TextDim);
            trail.TextColor = Colors.C(dark ? FlatInk : trailColor);
            chevron.TextColor = Colors.C(dark ? FlatInk : Colors.TextDim);
            Icons.Tint(icon, dark ? FlatInk : Colors.Text);
        }

        bool inkDark;

        /// <summary>The visible card [w] px wide (the bounds add the glow pad around it).</summary>
        public void SetWidth(int w)
        {
            if (w == width) return;
            width = w;
            Resize(w + 2 * GlowPad, heightDp.Dp() + 2 * GlowPad);
        }

        void IFocusItem.SetFocused(bool on)
        {
            SetFocused(on);
            focusedNow = on;
            if (OnCycle != null) Relayout();
        }

        public bool HandleKey(string k)
        {
            if (OnCycle == null || (k != "Left" && k != "Right")) return false;
            OnCycle(k == "Left" ? -1 : 1);
            Sounds.Play("select");
            return true;
        }

        void Relayout() { if (width > 0) OnContentSize(ContentWidth, ContentHeight); }

        protected override void OnContentSize(int cw, int ch)
        {
            tint.Size2D = new Size2D(cw, ch);
            int pad = 13.Dp();
            int x = pad;
            if (iconName != null)
            {
                int s = 18.Dp();
                icon.Size2D = new Size2D(s, s);
                Center(icon, x + 9.Dp(), ch / 2f, s);
                x += 30.Dp();
            }
            int right = cw - pad;
            if (hasChevron)
            {
                chevron.Show();
                float w = Ui.NaturalWidth(chevron);
                chevron.Position2D = new Position2D((int)(right - w), (int)Fonts.CenteredTop(ch / 2f, chevron.PixelSize));
                right -= 18.Dp();
            }
            else chevron.Hide();
            var tr = trailText.Length == 0 ? "" : focusedNow && OnCycle != null ? "‹  " + trailText + "  ›" : trailText;
            if (trail.Text != tr) trail.Text = tr;
            if (tr.Length > 0)
            {
                float tw = Basics.Measure(tr, trail.PixelSize, 500);
                trail.Position2D = new Position2D((int)(right - tw), (int)Fonts.CenteredTop(ch / 2f, trail.PixelSize));
                trail.Size2D = new Size2D((int)Math.Ceiling(tw) + 4, (int)Fonts.LineHeight(trail.PixelSize));
                right -= (int)tw + 12.Dp();
            }
            int w2 = Math.Max(10, right - x);
            var t = Basics.Fit(titleText, title.PixelSize, 500, w2);
            if (title.Text != t) title.Text = t;
            title.Size2D = new Size2D(w2 + 4, (int)Fonts.LineHeight(title.PixelSize));
            if (subText.Length == 0)
            {
                subtitle.Hide();
                title.Position2D = new Position2D(x, (int)Fonts.CenteredTop(ch / 2f, title.PixelSize));
                return;
            }
            subtitle.Show();
            var st = Basics.Fit(subText, subtitle.PixelSize, 400, w2);
            if (subtitle.Text != st) subtitle.Text = st;
            subtitle.Size2D = new Size2D(w2 + 4, (int)Fonts.LineHeight(subtitle.PixelSize));
            // Android's baselines: the title 1 dp above the middle, the line 13 dp below it (a low row closer together).
            bool low = heightDp < 34;
            float mid = ch / 2f;
            title.Position2D = new Position2D(x, (int)Fonts.Top(mid - 1f.Dp(), title.PixelSize));
            subtitle.Position2D = new Position2D(x, (int)Fonts.Top(mid + (low ? 11 : 13).Dp(), subtitle.PixelSize));
        }
    }

    /// <summary>
    /// A round mark (Android's circles drawn by hand): a disc, a ring or a dashed ring of radius [r] px in a colour,
    /// a white 9-patch (Shapes) tinted by its view. The shape comes from memory at once or from a worker.
    /// </summary>
    sealed class Dot : ImageView
    {
        readonly float r;
        string want = "";

        public Dot(float r)
        {
            this.r = r;
            Ui.TopLeftPlaced(this);
            int s = (int)Math.Round(2 * r);
            Size2D = new Size2D(s, s);
        }

        int Size => (int)Math.Round(2 * r);

        /// <summary>A filled disc (an exact-size mask: a 9-patch smaller than its corners would not draw round).</summary>
        public void Disc(uint argb)
        {
            int s = Size;
            float rr = s / 2f;
            Set("disc", () => Shapes.Mask(s, s, rr), argb);
        }

        /// <summary>A ring [width] px wide just inside the edge.</summary>
        public void Ring(uint argb, float width)
        {
            int s = Size;
            float rr = s / 2f, w = width;
            Set("ring" + (int)(width * 10), () => Shapes.Painted("wizard_ring_" + (int)(w * 10), s, s, rr, (u, v) => RingAt(u, v, s, w, 0f)), argb);
        }

        /// <summary>A dashed ring (Android's DashPathEffect 3 dp on, 2.5 dp off, 1 dp wide): skipped or not needed.</summary>
        public void Dashed(uint argb)
        {
            int s = Size;
            float rr = s / 2f;
            Set("dashed", () => Shapes.Painted("wizard_dashring", s, s, rr, (u, v) => RingAt(u, v, s, 1f.Dp(), 5.5f.Dp())), argb);
        }

        /// <summary>White at ([u], [v]) of a ring [w] px wide inside an [s] px square; [period] &gt; 0: dashed (3 dp on).</summary>
        static uint RingAt(float u, float v, int s, float w, float period)
        {
            float dx = u * s - s / 2f, dy = v * s - s / 2f, rr = s / 2f;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            float a = Math.Max(0f, Math.Min(1f, w / 2f + 0.5f - Math.Abs(d - (rr - w / 2f))));
            if (a <= 0f) return 0;
            if (period > 0f)
            {
                float along = (float)((Math.Atan2(dy, dx) + Math.PI) * (rr - w / 2f));
                if (along % period >= 3f.Dp()) return 0;
            }
            return ((uint)(a * 255) << 24) | 0xFFFFFF;
        }

        void Set(string kind, Func<string> make, uint argb)
        {
            Icons.Tint(this, argb);
            if (want == kind) return;
            want = kind;
            Shapes.Get(make, f => { if (this.HasBody() && want == kind) ResourceUrl = f; });
        }
    }

    /// <summary>
    /// A line of a checklist or of Willkommen's list (Android's MarkRow, drafts e1, e5, e7, e14): a mark at the left — a
    /// number in a ring (<see cref="Number"/>), ✓ on green (<see cref="Done"/>), the accent ring (<see cref="Wait"/>), a
    /// faint ring (<see cref="Open"/>) —, the label, a hint at the right. Not focusable.
    /// </summary>
    sealed class MarkRow : View
    {
        public const int Open = 0, Wait = 1, Done = 2, Number = 3, HeightDp = 29;
        readonly uint accent, green;
        readonly Dot dot;
        readonly ImageView check;
        readonly TextLabel num, label, hint;
        int mark = -1, width;
        string text = "", hintText = "", number = "";

        public MarkRow(uint accent, uint green)
        {
            this.accent = accent;
            this.green = green;
            Ui.TopLeftPlaced(this);
            float r = 8.5f.Dp();
            dot = new Dot(r);
            dot.Position2D = new Position2D(1.Dp(), (HeightDp.Dp() - (int)Math.Round(2 * r)) / 2);
            Add(dot);
            int cs = (int)(r * 1.3f);
            check = new ImageView(Ui.Res(Icons.Res("check")));
            Ui.TopLeftPlaced(check);
            check.Size2D = new Size2D(cs, cs);
            check.Position2D = new Position2D((int)(r + 1.Dp() - cs / 2f), (HeightDp.Dp() - cs) / 2);
            Icons.Tint(check, 0xFF0E1A30);
            check.Hide();
            Add(check);
            num = Labels.Label("", 8f, Fonts.Medium, Colors.TextDim);
            num.HorizontalAlignment = HorizontalAlignment.Center;
            Add(num);
            label = Labels.Label("", 13f, Fonts.Regular);
            hint = Labels.Label("", 10.5f, Fonts.Regular, Colors.TextDim);
            Add(label);
            Add(hint);
            Mark = Open;
        }

        public int Mark
        {
            get => mark;
            set
            {
                if (value == mark) return;
                mark = value;
                check.Hide();
                num.Hide();
                switch (value)
                {
                    case Done: dot.Disc(green); check.Show(); break;
                    case Wait: dot.Ring(accent, 1.2f.Dp()); break;
                    case Number: dot.Ring(0x66FFFFFF, 1.2f.Dp()); num.Show(); break;
                    default: dot.Ring(0x55FFFFFF, 1.2f.Dp()); break;
                }
            }
        }

        public string NumberText { get => number; set { number = value ?? ""; num.Text = number; } }
        public string Text { get => text; set { if (value == text) return; text = value ?? ""; Relayout(); } }
        public string Hint { get => hintText; set { if (value == hintText) return; hintText = value ?? ""; Relayout(); } }

        public void SetWidth(int w)
        {
            if (w == width) return;
            width = w;
            Size2D = new Size2D(w, HeightDp.Dp());
            Relayout();
        }

        void Relayout()
        {
            if (width <= 0) return;
            int h = HeightDp.Dp();
            float r = 8.5f.Dp();
            int ns = (int)Math.Round(2 * r);
            num.Position2D = new Position2D(1.Dp(), (int)Fonts.CenteredTop(h / 2f, num.PixelSize));
            num.Size2D = new Size2D(ns, (int)Fonts.LineHeight(num.PixelSize));
            float hw = hintText.Length == 0 ? 0f : Basics.Measure(hintText, hint.PixelSize, 400);
            if (hint.Text != hintText) hint.Text = hintText;
            hint.Position2D = new Position2D((int)(width - hw), (int)Fonts.CenteredTop(h / 2f, hint.PixelSize));
            hint.Size2D = new Size2D((int)Math.Ceiling(hw) + 4, (int)Fonts.LineHeight(hint.PixelSize));
            int lw = (int)(width - 26.Dp() - (hw > 0 ? hw + 12.Dp() : 0));
            var t = Basics.Fit(text, label.PixelSize, 400, Math.Max(10, lw));
            if (label.Text != t) label.Text = t;
            label.Position2D = new Position2D(26.Dp(), (int)Fonts.CenteredTop(h / 2f, label.PixelSize));
            label.Size2D = new Size2D(Math.Max(10, lw) + 4, (int)Fonts.LineHeight(label.PixelSize));
        }
    }

    /// <summary>
    /// A step's live panel (the drafts' glass card at the right; Android's PanelFrame): a glass surface behind its content,
    /// not focusable, as tall as its content.
    /// </summary>
    sealed class PanelFrame : View
    {
        readonly Surface glass;
        /// <summary>The flat look's panel (Fokus: a GlassCard in Android, so its calm fill), null with glass.</summary>
        readonly ImageView flat;
        public readonly View Body;

        public PanelFrame()
        {
            Ui.TopLeftPlaced(this);
            if (GlassCard.Flat)
            {
                flat = Basics.NinePatch(Basics.Fill(14f.Dp()));
                Basics.Tint(flat, GlassCard.FlatIdle);
                Add(flat);
            }
            else
            {
                glass = new Surface(Surface.Kind.Glass, 14f.Dp()) { Sheen = true, Rim = true };
                Add(glass);
            }
            Body = new View();
            Ui.TopLeftPlaced(Body);
            Add(Body);
        }

        /// <summary>The panel at ([x], [y]) on the page, [w] × [h]; the glass samples the background there.</summary>
        public void Place(int x, int y, int w, int h)
        {
            Position2D = new Position2D(x, y);
            Size2D = new Size2D(w, h);
            if (flat != null) { Basics.Frame(flat, 0, 0, w, h); Glass.Moved(Body); return; }
            glass.Place(0, 0, w, h);
            glass.GlassMoved();
            Glass.Moved(Body);
        }
    }

    /// <summary>
    /// A vertical stack laid out by hand (Android's vertical LinearLayout): each entry places its view at ([x], [y]) in [w]
    /// and returns its height; hidden views take no room. The panels' and the left column's content.
    /// </summary>
    sealed class Column
    {
        readonly List<(View v, int top, Func<int, int, int, int> place)> items = new List<(View, int, Func<int, int, int, int>)>();
        public readonly View Root;

        public Column(View root) { Root = root; }

        /// <summary>[v] with [topPx] above it, placed by [place] (x, y, w → height).</summary>
        public T Add<T>(T v, int topPx, Func<int, int, int, int> place) where T : View
        {
            if (v.GetParent() == null) Root.Add(v);
            items.Add((v, topPx, place));
            return v;
        }

        /// <summary>A text of up to [lines] lines (Roboto at [weight]), as wide as the column.</summary>
        public TextLabel Text(TextLabel t, int topPx, Func<string> text, int weight, int lines = 8) =>
            Add(t, topPx, (x, y, w) =>
            {
                var s = text() ?? "";
                if (s.Length == 0) { if (t.Text.Length > 0) t.Text = ""; return 0; }
                return t.LineSpacing > 0 ? WizText.PlacePara(t, s, weight, x, y, w, lines) : Labels.PlaceWrapped(t, s, weight, x, y, w, lines);
            });

        /// <summary>A glass row as wide as the column (its glow pad outside), [topPx] above its visible card.</summary>
        public RowCard Row(RowCard r, int topPx) => Add(r, topPx, (x, y, w) =>
        {
            r.SetWidth(w);
            r.Place(x - r.GlowPad, y - r.GlowPad);
            return r.VisibleHeight;
        });

        public MarkRow Mark(MarkRow m, int topPx) => Add(m, topPx, (x, y, w) =>
        {
            m.SetWidth(w);
            m.Position2D = new Position2D(x, y);
            return MarkRow.HeightDp.Dp();
        });

        /// <summary>The views laid out from the top in [w]; the height they take.</summary>
        public int Arrange(int w)
        {
            int y = 0;
            foreach (var (v, top, place) in items)
            {
                if (!v.Visibility) continue;
                y += top;
                y += place(0, y, w);
            }
            Root.Size2D = new Size2D(w, Math.Max(1, y));
            return y;
        }
    }

    /// <summary>The wizard's small texts (Android's caption, para and badge).</summary>
    static class WizText
    {
        /// <summary>A section's quiet caption inside a panel („Welcher Fernseher steht hier?“).</summary>
        public static TextLabel Caption(string text = "") => Labels.Label(text, 11f, Fonts.Medium, Colors.TextDim);

        /// <summary>A paragraph (the step's text, a panel's note): Android's line spacing 1.3.</summary>
        public static TextLabel Para(float sizeSp = 13f, uint color = Colors.TextDim)
        {
            var t = Labels.Label("", sizeSp, Fonts.Regular, color);
            t.MultiLine = true;
            t.LineSpacing = (float)Math.Round(Fonts.LineHeight(t.PixelSize) * (Spacing - 1f));
            return t;
        }

        const float Spacing = 1.3f;

        /// <summary>
        /// [text] on the paragraph [t] at ([x], [y]) in lines of at most [w] px (Labels.PlaceWrapped's breaking), at most
        /// [max] lines, each 1.3 lines apart; returns its height.
        /// </summary>
        public static int PlacePara(TextLabel t, string text, int weight, int x, int y, int w, int max = 8)
        {
            float px = t.PixelSize;
            var lines = PageMetrics.Lines(text ?? "", s => Basics.Measure(s, px, weight), w, max);
            var shown = string.Join("\n", lines);
            if (t.Text != shown) t.Text = shown;
            float pitch = Fonts.LineHeight(px) + t.LineSpacing;
            int room = (int)Math.Max(8f, w * 0.02f), h = (int)Math.Ceiling(lines.Count * pitch);
            t.Position2D = new Position2D(x, y);
            t.Size2D = new Size2D(w + room, h);
            return h;
        }
    }
}
