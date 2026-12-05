using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// Base of the subpages' buttons (Android's GlassCard): frosted glass with a soft top reflection and a faint rim (one
    /// <see cref="Surface"/>); on focus a bright rim with a soft blue-white "neon" glow inside and outside
    /// (<see cref="Glow"/>, baked once) and a small scale-up.
    ///
    /// Like Android, the view's bounds include <see cref="GlowPad"/> around the visible card. It is placed by its top-left
    /// corner (Position = Android's left/top) and scales around its centre. Subclasses put their views into
    /// <see cref="Content"/>, whose origin is the visible card's top-left corner (Android's content rect), and lay them
    /// out in <see cref="OnContentSize"/>.
    /// </summary>
    class GlassCard : View, IFocusItem
    {
        float radius = 16f.Dp();
        int glowPad = 18.Dp();
        public float FocusScale = 1.04f;
        public Action Ok { get; set; }
        /// <summary>Fairy anchor relative to the visible card: fraction of width/height, and the fairy's scale there.</summary>
        public float FairyAnchorX = 1f, FairyAnchorY = 0f, FairyScale = 0.55f;
        public bool Focused { get; private set; }
        public View View => this;

        /// <summary>The visible card's views (origin at its top-left corner, Android's content rect).</summary>
        protected readonly View Content;
        /// <summary>The glass (null in the <see cref="Flat"/> look).</summary>
        readonly Surface glass;
        ImageView glow;
        string glowFile;
        Animation focusAnim;
        int w, h;

        /// <summary>
        /// The flat look (a design without glass: Fokus, set once by its kit before any page is built; Android's
        /// GlassCard.flat): a calm fill, focused white with dark text (<see cref="InkChanged"/>), pill-shaped; no glass,
        /// glow, rim or scale.
        /// </summary>
        public static bool Flat;
        /// <summary>The flat look's label on the white fill.</summary>
        public const uint FlatInk = 0xFF0B0C0E;
        /// <summary>The flat look's idle fill (also the wizard's panels) and its focused fill.</summary>
        public const uint FlatIdle = 0x24FFFFFF, FlatFocus = 0xFFF2F3F5;
        /// <summary>The flat look's fill (a 9-patch of the pill's radius), null in the glass look.</summary>
        readonly ImageView flatFill;
        float flatRadius = -1f;

        public GlassCard()
        {
            Ui.TopLeftPlaced(this);
            if (Flat)
            {
                flatFill = new ImageView();
                Ui.TopLeftPlaced(flatFill);
                Add(flatFill);
                Navi.Kit.Basics.Tint(flatFill, FlatIdle);
            }
            else
            {
                glass = new Surface(Surface.Kind.Glass, radius) { Sheen = true, Rim = true };
                Add(glass);
            }
            Content = new View();
            Ui.TopLeftPlaced(Content);
            Add(Content);
        }

        /// <summary>The flat look's focus: the label's ink changes (dark on the white fill); the subclasses' views follow here.</summary>
        protected virtual void InkChanged(bool dark) { }

        /// <summary>The flat look's corner radius for a card [ch] high: a pill; a row or a panel keeps its corners (Android's onSizeChanged).</summary>
        protected virtual float FlatRadius(int ch) => ch / 2f;

        public float Radius
        {
            get => radius;
            set { radius = value; if (glass != null) glass.Radius = value; glowFile = null; }
        }

        public int GlowPad
        {
            get => glowPad;
            set { if (value == glowPad) return; glowPad = value; glowFile = null; if (w > 0) Resize(w, h); }
        }

        /// <summary>The visible card's size (without the glow pad).</summary>
        public int ContentWidth => Math.Max(0, w - 2 * glowPad);
        public int ContentHeight => Math.Max(0, h - 2 * glowPad);

        /// <summary>Bounds including the glow pad: the card's own height for a given width.</summary>
        public virtual int MeasureHeight(int width) => h;

        /// <summary>The natural width (bounds incl. the glow pad).</summary>
        public virtual int NaturalWidth => w;

        /// <summary>Sets the bounds (glow pad included) and lays the card out.</summary>
        public void Resize(int width, int height)
        {
            w = width;
            h = height;
            Size2D = new Size2D(w, h);
            Content.Position2D = new Position2D(glowPad, glowPad);
            Content.Size2D = new Size2D(ContentWidth, ContentHeight);
            if (flatFill != null)
            {
                float r = FlatRadius(ContentHeight);
                if (r != flatRadius) { flatRadius = r; Navi.Kit.Basics.SetNinePatch(flatFill, Navi.Kit.Basics.Fill(r)); }
                flatFill.Position2D = new Position2D(glowPad, glowPad);
                flatFill.Size2D = new Size2D(ContentWidth, ContentHeight);
                OnContentSize(ContentWidth, ContentHeight);
                return;
            }
            glass.Place(glowPad, glowPad, ContentWidth, ContentHeight);
            // The glow's view exists before the first focus (no view is made per key), above the content, empty until then.
            if (glow == null) { glow = new ImageView { Opacity = 0f }; Ui.TopLeftPlaced(glow); Add(glow); }
            PlaceGlow();
            OnContentSize(ContentWidth, ContentHeight);
            // After the subclass (it may set the radius there): the glow is baked before the first focus needs it.
            Glow.Prewarm(radius, Spread, Colors.Glow);
        }

        /// <summary>Lay out the content views for the visible card [cw]×[ch].</summary>
        protected virtual void OnContentSize(int cw, int ch) { }

        int Spread => glowPad - 2.Dp();

        /// <summary>Places the card by its bounds' top-left corner and samples the glass there.</summary>
        public void Place(int x, int y)
        {
            Position2D = new Position2D(x, y);
            GlassMoved();
        }

        /// <summary>
        /// The card moved on screen without a relayout (its page was placed): the glass samples the background at the new
        /// place.
        /// </summary>
        public void GlassMoved() => glass?.GlassMoved();

        public void SetFocused(bool on)
        {
            if (on == Focused) return;
            Focused = on;
            if (flatFill != null)
            {
                Navi.Kit.Basics.Tint(flatFill, on ? FlatFocus : FlatIdle);
                InkChanged(on);
                return;
            }
            // The idle rim gives way to the focus rim; the focused glass is a little lighter.
            glass.Rim = !on;
            glass.Focused = on;
            if (on) ShowGlow();
            else if (glow != null) glow.Opacity = 0f;
            ScaleTo(on ? FocusScale : 1f, on ? 180 : 140, on);
        }

        void ScaleTo(float s, int ms, bool overshoot)
        {
            // One animation per card, restarted: two animations on one property make the longer one win.
            if (focusAnim == null) focusAnim = new Animation(ms);
            else { focusAnim.Stop(); focusAnim.Clear(); }
            focusAnim.Duration = ms;
            focusAnim.AnimateTo(this, "Scale", new Vector3(s, s, 1f),
                new AlphaFunction(overshoot ? AlphaFunction.BuiltinFunctions.EaseOutBack : AlphaFunction.BuiltinFunctions.EaseOut));
            focusAnim.Play();
        }

        void ShowGlow()
        {
            if (glow == null) return; // not laid out yet
            if (glowFile == null)
            {
                // Baked ahead (Prewarm, Glow.Warm) it comes at once; else when its worker bake is done (no bake here).
                glowFile = "";
                float r = radius;
                int sp = Spread;
                Glow.Get(r, sp, Colors.Glow, f => { if (glow.HasBody() && glowFile == "" && r == radius && sp == Spread) { glowFile = f; glow.ResourceUrl = f; } });
            }
            glow.Opacity = 1f;
        }

        void PlaceGlow()
        {
            int s = Spread;
            glow.Position2D = new Position2D(glowPad - s, glowPad - s);
            glow.Size2D = new Size2D(ContentWidth + 2 * s, ContentHeight + 2 * s);
        }

        /// <summary>OK went down: a short press (Android shrinks on key down and springs back on key up).</summary>
        void Press()
        {
            if (flatFill != null) return; // the flat look does not scale
            if (focusAnim == null) focusAnim = new Animation(240);
            else { focusAnim.Stop(); focusAnim.Clear(); }
            float s = Focused ? FocusScale : 1f;
            focusAnim.Duration = 240;
            focusAnim.AnimateTo(this, "Scale", new Vector3(FocusScale * 0.95f, FocusScale * 0.95f, 1f), 0, 80, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            focusAnim.AnimateTo(this, "Scale", new Vector3(s, s, 1f), 80, 240, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOutBack));
            focusAnim.Play();
        }

        /// <summary>OK: the select sound and the card's action.</summary>
        public void Click()
        {
            Sounds.Play("select");
            Press();
            Ok?.Invoke();
        }

        /// <summary>Fairy anchor on screen (resting layout position): x, y, scale.</summary>
        public virtual (float x, float y, float scale) Anchor()
        {
            var (x, y) = Ui.TopLeft(this);
            return (x + glowPad + ContentWidth * FairyAnchorX, y + glowPad + ContentHeight * FairyAnchorY, FairyScale);
        }

        /// <summary>An icon (res path, white) of [size] px centred on ([cx], [cy]) in the content.</summary>
        protected ImageView Icon(string res, int size)
        {
            var v = new ImageView(Ui.Res(res));
            Ui.TopLeftPlaced(v);
            v.Size2D = new Size2D(size, size);
            Content.Add(v);
            return v;
        }

        protected static void Center(View v, float cx, float cy, int size) => v.Position2D = new Position2D((int)(cx - size / 2f), (int)(cy - size / 2f));

        /// <summary>[top] composited over [bottom] (both non-premultiplied ARGB), as one colour.</summary>
        public static uint Over(uint top, uint bottom)
        {
            float ta = (top >> 24) / 255f, ba = (bottom >> 24) / 255f;
            float a = ta + ba * (1 - ta);
            if (a <= 0f) return 0;
            uint Ch(int sh) => (uint)Math.Max(0, Math.Min(255, (int)((((top >> sh) & 255) * ta + ((bottom >> sh) & 255) * ba * (1 - ta)) / a)));
            return ((uint)(a * 255) << 24) | (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
        }
    }
}
