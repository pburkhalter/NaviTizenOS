using System;
using System.Collections.Generic;
using System.IO;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /*
     * Building blocks of the design (Android's ui/pages/Basics.kt, docs/design.md of NaviAndroidTV, design
     * `Navi/Design/design-system/render.py`). Geometry is the design's: positions are px of its 1920 × 1080 canvas, which
     * is the UI plane on both platforms (Theme.Scale is 1: the design's px take no × 2); texts sit on the design's baselines;
     * sizes and colours come only from Theme. On API 5 (no CornerRadius, no canvas) an element is a few retained views
     * made once: white 9-patches of tools/assets/specs/design.py tinted by the view's colour, pictures through an alpha
     * mask (Shapes, any size), labels with a fixed size whose text is set only when it changes. Everything sits on whole
     * pixels (DALi samples text textures and 9-patches bilinearly: a fractional position blurs them). Spike S3's budget
     * (docs/research/design-on-nui.md): no view is made and at most two labels are laid out in a key's frame.
     */

    /// <summary>Android's top-level helpers of Basics.kt and the design's pictures (design.py's files, Shapes' masks).</summary>
    static partial class Basics
    {
        public const float ContentBottom = PageMetrics.ContentBottom;

        public static int RimPad(Theme th) => PageMetrics.RimPad(th);
        public static int SeamPad(Theme th) => PageMetrics.SeamPad(th);
        public static float DesignWidth(string s, float size) => PageMetrics.DesignWidth(s, size);
        public static float RowsHeight(Theme th, float top) => PageMetrics.RowsHeight(th, top);

        /// <summary>
        /// Where a view asks for the focus (Android's requestFocus): the app (<c>App</c>, the one owner of the window's
        /// focus) sets it at its start. UI thread.
        /// </summary>
        public static IFocusHost FocusHost;

        /// <summary>Focuses [item] through <see cref="FocusHost"/>; false when there is none or it refused.</summary>
        public static bool RequestFocus(IFocusItem item) => item != null && FocusHost != null && FocusHost.RequestFocus(item);

        static AlphaFunction easeOut;

        /// <summary>
        /// The scrolls' curve (DALi's EaseOut), one native object for every animation (UI thread): AnimateTo copies it, so a
        /// row's or a list's scroll makes none per step.
        /// </summary>
        public static AlphaFunction EaseOut => easeOut ?? (easeOut = new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));

        /// <summary>The focus to [item] when it exists and shows (with all its parents).</summary>
        public static bool FocusShown(IFocusItem item) => item != null && item.View.HasBody() && Ui.VisibleChain(item.View) && RequestFocus(item);

        // ---- building ahead (Tizen: the Prebuilder's idle steps) -------------------------------------------------------

        /// <summary>The pools of the view being built ahead (<see cref="BuildingAhead"/>), else null.</summary>
        static List<IGrowable> ahead;

        /// <summary>
        /// Makes a view ahead of its first opening (<see cref="StackScreen.BuildAhead"/>): the recycling rows and grids
        /// made meanwhile wait with their pools (<see cref="Defer"/>), which [pools] then grow a cell per step
        /// (<see cref="IGrowable.Grow"/>). UI thread.
        /// </summary>
        public static T BuildingAhead<T>(Func<T> make, out List<IGrowable> pools, bool parts = false)
        {
            var was = ahead;
            bool wasParts = partsLater;
            ahead = pools = new List<IGrowable>();
            partsLater = parts;
            try { return make(); }
            finally { ahead = was; partsLater = wasParts; }
        }

        /// <summary>Whether <see cref="Ahead"/> defers a part (a page the Prebuilder builds), else runs it at once.</summary>
        static bool partsLater;

        /// <summary>
        /// Grows [g] of [pools] (the Prebuilder's grow step): what it makes defers into [pools] as during the build
        /// (recycling views, and with [parts] the parts it names, <see cref="Ahead"/>).
        /// </summary>
        public static bool GrowingAhead(List<IGrowable> pools, IGrowable g, bool parts = true)
        {
            var was = ahead;
            bool wasParts = partsLater;
            ahead = pools;
            partsLater = parts;
            try { return g.Grow(); }
            finally { ahead = was; partsLater = wasParts; }
        }

        /// <summary>A recycling view is made: true (and kept for its growing steps) when it is part of a view built ahead.</summary>
        public static bool Defer(IGrowable pool)
        {
            ahead?.Add(pool);
            return ahead != null;
        }

        /// <summary>
        /// A part of a page's build that may come a step later (perf round 2026-12-05: the Q60R built Spielen, Zuhause,
        /// Einstellungen and Apps in one idle step of 130–320 ms): while the Prebuilder builds the page, [part] waits for its
        /// own grow step (<see cref="AheadPart"/>), and runs at the latest when the page shows (<see cref="Prebuilder.Flush"/>);
        /// otherwise at once. A part must leave the page whole without it until then (its focus, its keys). UI thread.
        /// </summary>
        public static void Ahead(Action part)
        {
            if (ahead == null || !partsLater) { part(); return; }
            ahead.Add(new AheadPart(part));
        }

        // ---- texts -------------------------------------------------------------------------------------------------

        /// <summary>The design's weights (400, 600, 700) as the shipped faces (no static SemiBold: 600 is Bold, Fonts).</summary>
        public static Fonts.Face Weight(int w) => w >= 700 ? Fonts.Bold : w >= 600 ? Fonts.SemiBold : w >= 500 ? Fonts.Medium : Fonts.Regular;

        // Roboto's tables, read once (Tizen: on a worker at the start, Warm; the UI thread waits only when it needs one sooner).
        static readonly Lazy<FontMetrics> regular = Face("Roboto-Regular"), medium = Face("Roboto-Medium"), bold = Face("Roboto-Bold");

        static Lazy<FontMetrics> Face(string file) => new Lazy<FontMetrics>(() =>
        {
            try { return new FontMetrics(File.ReadAllBytes(Ui.Res("fonts/" + file + ".ttf"))); }
            catch (Exception e) { Diag.Note("pages: fonts " + e.Message); return null; }
        }, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

        static FontMetrics Metrics(int weight) => (weight >= 600 ? bold : weight >= 500 ? medium : regular).Value;

        /// <summary>
        /// Reads what the views read on their first use — Roboto's tables (three files, ≈ 0.5 MB), design.py's list of
        /// baked shapes — on a worker at the start, so the UI thread never waits for the disk there. Any thread.
        /// </summary>
        public static void Warm()
        {
            _ = regular.Value;
            _ = bold.Value;
            _ = medium.Value;
            _ = Baked;
        }

        /// <summary>Android's Paint.measureText: [s] at [size] px in the design's [weight] (Roboto's advances and kerning).</summary>
        public static float Measure(string s, float size, int weight = 400) =>
            Metrics(weight)?.Width(s, size) ?? DesignWidth(s, size);

        /// <summary>[s] cut to [width] with "…" (Android's fit).</summary>
        public static string Fit(string s, float size, int weight, float width) => PageMetrics.Fit(s, t => Measure(t, size, weight), width);

        // ---- pictures ----------------------------------------------------------------------------------------------

        public static string Img(string name) => Ui.Res("images/" + name);

        /// <summary>A view placed by its top-left corner (Android's layout), like every view.</summary>
        public static T Placed<T>(T v) where T : View
        {
            Ui.TopLeftPlaced(v);
            return v;
        }

        /// <summary>A plain view of [w] × [h].</summary>
        public static View Box(int w, int h)
        {
            var v = Placed(new View());
            v.Size2D = new Size2D(w, h);
            return v;
        }

        /// <summary>
        /// A 9-patch of design.py (a res/images file name). [borderOnly]: DALi skips the transparent centre, so a focus rim
        /// costs the GPU its border only.
        /// </summary>
        public static ImageView NinePatch(string file, bool borderOnly = false)
        {
            var v = Placed(new ImageView());
            SetNinePatch(v, file, borderOnly);
            return v;
        }

        /// <summary>Shows the 9-patch [file] in [v] (a shape whose radius came with its size).</summary>
        public static void SetNinePatch(ImageView v, string file, bool borderOnly = false)
        {
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.NPatch));
            map.Add(ImageVisualProperty.URL, new PropertyValue(Img(file)));
            if (borderOnly) map.Add(ImageVisualProperty.BorderOnly, new PropertyValue(true));
            v.Image = map;
        }

        /// <summary>Places [v] at [x], [y] with [w] × [h] in whole pixels (truncated like Android's layout).</summary>
        public static void Frame(View v, float x, float y, float w, float h)
        {
            v.Position2D = new Position2D((int)x, (int)y);
            v.Size2D = new Size2D(Math.Max(0, (int)w), Math.Max(0, (int)h));
        }

        /// <summary>A baked picture of design.py shown as it is (an icon; white ones are tinted, <see cref="Tint"/>).</summary>
        public static ImageView Picture(string file, int w, int h)
        {
            var v = Placed(new ImageView(Img(file)));
            v.Size2D = new Size2D(w, h);
            return v;
        }

        static int colorIndex = -2;

        /// <summary>
        /// Tints a white picture: DALi multiplies a view's visuals by its colour (its alpha is the view's opacity, so a
        /// tinted view is a leaf). Set only when it changes ([last] holds the current value).
        /// </summary>
        public static void Tint(View v, uint argb)
        {
            if (colorIndex == -2) colorIndex = v.GetPropertyIndex("color");
            using (var c = new Vector4(((argb >> 16) & 255) / 255f, ((argb >> 8) & 255) / 255f, (argb & 255) / 255f, (argb >> 24) / 255f))
            using (var pv = new PropertyValue(c))
                v.SetProperty(colorIndex, pv);
        }

        static readonly Lazy<Dictionary<string, int[]>> baked = new Lazy<Dictionary<string, int[]>>(() =>
        {
            var into = new Dictionary<string, int[]>();
            var found = new Dictionary<string, List<int>>();
            try
            {
                foreach (var f in Directory.GetFiles(Ui.Res("images"), "design_*"))
                {
                    var name = System.IO.Path.GetFileName(f);
                    // design_<kind>_<n><suffix>: the number after the last underscore.
                    int us = name.LastIndexOf('_'), dot = name.IndexOf('.', us);
                    if (us < 0 || dot < 0 || !int.TryParse(name.Substring(us + 1, dot - us - 1), out int k)) continue;
                    var key = name.Substring(0, us + 1) + "|" + name.Substring(dot);
                    if (!found.TryGetValue(key, out var l)) found[key] = l = new List<int>();
                    l.Add(k);
                }
            }
            catch (Exception e) { Diag.Note("pages: images " + e.Message); }
            foreach (var kv in found) { kv.Value.Sort(); into[kv.Key] = kv.Value.ToArray(); }
            return into;
        }, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>design.py's shapes by kind (read once: a directory listing).</summary>
        static Dictionary<string, int[]> Baked => baked.Value;

        /// <summary>
        /// design.py's file `&lt;prefix&gt;&lt;n&gt;&lt;suffix&gt;` for the size [n], or the nearest one it made (noted once: add the size to
        /// design.py's lists).
        /// </summary>
        static string Sized(string prefix, string suffix, float n)
        {
            int want = (int)Math.Round(n);
            if (!Baked.TryGetValue(prefix + "|" + suffix, out var sizes) || sizes.Length == 0) return prefix + want + suffix;
            int best = sizes[0];
            foreach (var s in sizes) if (Math.Abs(s - want) < Math.Abs(best - want)) best = s;
            if (best != want && missing.Add(prefix + want)) Diag.Note($"pages: no {prefix}{want}{suffix}, using {best} (add it to design.py)");
            return prefix + best + suffix;
        }

        static readonly HashSet<string> missing = new HashSet<string>();

        /// <summary>A white rounded rectangle of corner [radius] (tinted per use: surface, primary, calm, row, focus_fill …).</summary>
        public static string Fill(float radius) => Sized("design_fill_", ".9.png", radius);

        /// <summary>The focus rim's dark edge around a shape of corner [radius] (under the element's fills, over its pictures).</summary>
        public static string RimDark(float radius) => Sized("design_rimdark_", ".9.png", radius);

        /// <summary>The focus rim's light line (over everything).</summary>
        public static string RimLight(float radius) => Sized("design_rimlight_", ".9.png", radius);

        /// <summary>The „Lichtsaum“ of a control [height] px high (under the control's fill and label).</summary>
        public static string Seam(float height) => Sized("design_seam_", ".9.png", height);

        /// <summary>A white capsule [height] px high (progress tracks and bars, sliders).</summary>
        public static string Bar(float height) => Sized("design_bar_", ".9.png", height);

        /// <summary>The room design.py's rims leave around the shape (RIM_PAD): the rim views sit this far outside it.</summary>
        public const int RimRoom = 5;
        /// <summary>The room design.py's seams leave around the shape (SEAM_PAD).</summary>
        public const int SeamRoom = 32;

        /// <summary>
        /// The alpha mask of a picture loaded at exactly [w] × [h] with corners of [radius] (a circle at half the size):
        /// baked once per size into the cache folder (<see cref="Shapes.Mask"/>), so any cell size works.
        /// </summary>
        public static string Mask(int w, int h, float radius) => Shapes.Mask(w, h, radius);

        /// <summary>
        /// A rounded [w] × [h] picture of corner [radius] with Android's LinearGradient from the top-left corner ([from])
        /// to the bottom-right one ([to]) (the placeholder of a picture not there yet), baked once per size and colours.
        /// </summary>
        public static string Diagonal(int w, int h, float radius, uint from, uint to)
        {
            float w2 = (float)w * w, h2 = (float)h * h;
            return Shapes.Painted($"design_diag_{from:x8}_{to:x8}", w, h, radius, (u, v) => Mix(from, to, (u * w2 + v * h2) / (w2 + h2)));
        }

        /// <summary>A rounded [w] × [h] picture with a vertical gradient from [top] (at [from], a fraction of the height) to [bottom].</summary>
        public static string Vertical(int w, int h, float radius, uint top, uint bottom, float from = 0f) =>
            Shapes.Painted($"design_vert_{top:x8}_{bottom:x8}_{(int)(from * 100)}", w, h, radius, (u, v) => Mix(top, bottom, from >= 1f ? 1f : (v - from) / (1f - from)));

        /// <summary>A rounded [w] × [h] picture in one colour (a thumbnail without its picture).</summary>
        public static string Flat(int w, int h, float radius, uint argb) => Shapes.Painted($"design_flat_{argb:x8}", w, h, radius, (u, v) => argb);

        /// <summary>[a] → [b] at [t] (0..1, clamped), each channel and the alpha (Android's gradient interpolates unpremultiplied).</summary>
        public static uint Mix(uint a, uint b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            uint Ch(int sh) => (uint)Math.Round(((a >> sh) & 255) + ((((b >> sh) & 255) - (float)((a >> sh) & 255)) * t)) & 255;
            return Ch(24) << 24 | Ch(16) << 16 | Ch(8) << 8 | Ch(0);
        }

        // ---- recycling helpers -------------------------------------------------------------------------------------

        /// <summary>
        /// Focuses [r]'s current cell once it is <see cref="IRecycling.Ready"/>, as long as [still] holds: first over [tries]
        /// UI turns, then (cells bound in steps, a pool deferred while built ahead) every 40 ms for up to 2 s; then it
        /// asks anyway.
        /// </summary>
        internal static void FocusLater(IRecycling r, Func<bool> still, int tries = 12)
        {
            Ui.Post(() =>
            {
                if (!still()) return;
                if (r.Ready()) { r.FocusCurrent(); return; }
                if (tries > 0) { FocusLater(r, still, tries - 1); return; }
                waiting.Add((r, still, 50));
                if (waitTimer == null)
                {
                    waitTimer = new Timer(40);
                    waitTimer.Tick += Ui.Tick("focus later", WaitTick);
                }
                if (waiting.Count == 1) waitTimer.Start();
            });
        }

        static readonly List<(IRecycling r, Func<bool> still, int ticks)> waiting = new List<(IRecycling, Func<bool>, int)>();
        static Timer waitTimer;

        /// <summary>The views still waiting for their cells: each focuses once ready (or after its ticks), unless [still] went.</summary>
        static bool WaitTick()
        {
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                var (r, still, ticks) = waiting[i];
                if (!still()) { waiting.RemoveAt(i); continue; }
                if (r.Ready() || ticks <= 1) { waiting.RemoveAt(i); r.FocusCurrent(); continue; }
                waiting[i] = (r, still, ticks - 1);
            }
            return waiting.Count > 0;
        }

        /// <summary>
        /// Drops the pictures of every item under [v] (a view that left the pool for good, a spare, a trim); a view that shows
        /// again loads them anew (its recycling views bind the cells still without theirs, <see cref="RestoreUnder"/>).
        /// </summary>
        internal static void DropPicturesUnder(View v)
        {
            if (v is FocusItem ci) { ci.Request?.Cancel(); ci.Request = null; ci.PicturesDropped = true; }
            if (v is IHasPictures p) { p.DropPictures(); return; }
            for (uint i = 0; i < v.ChildCount; i++) DropPicturesUnder(v.GetChildAt(i));
        }

        /// <summary>
        /// Every recycling row and grid under [v] binds again the cells whose pictures were dropped and that still show their
        /// item (<see cref="IRecycling.RestorePictures"/>); cells bound anew since keep what they have.
        /// </summary>
        internal static void RestoreUnder(View v)
        {
            if (v is IRecycling r) { r.RestorePictures(); return; }
            for (uint i = 0; i < v.ChildCount; i++) RestoreUnder(v.GetChildAt(i));
        }

        /// <summary>The D-pad key [k] (DALi's name) as a direction, or null.</summary>
        public static FocusDir? Direction(string k)
        {
            switch (k)
            {
                case "Left": return FocusDir.Left;
                case "Right": return FocusDir.Right;
                case "Up": return FocusDir.Up;
                case "Down": return FocusDir.Down;
                default: return null;
            }
        }
    }

    /// <summary>
    /// Who owns the focus of the screen (Android's window focus): the app. The pages' components reach it through
    /// <see cref="Basics.FocusHost"/> (they know no page host: a cell, a panel, a card asks for the focus itself).
    /// </summary>
    interface IFocusHost
    {
        IFocusItem Focused { get; }

        /// <summary>Moves the focus to [item] (the old item loses it); false when [item] cannot take it now.</summary>
        bool RequestFocus(IFocusItem item);
    }

    /// <summary>
    /// A view that moves the focus among its own items by index, not geometrically (Android's ViewGroup.focusSearch
    /// overrides of RecyclingGrid, RecyclingRow, ScrollList). The screen asks the mover of the focused item first:
    /// another item = go there, the focused item itself = stay, null = leave by the screen's focus search, which then never
    /// lands on one of the mover's own items (<see cref="Owns"/>: they may be off screen).
    /// </summary>
    interface IFocusMover
    {
        IFocusItem Move(IFocusItem focused, FocusDir dir);
        bool Owns(IFocusItem item);
    }

    /// <summary>A recycling row or grid (<see cref="RecyclingRow{C}"/>, <see cref="RecyclingGrid{C}"/>): fixed cells rebound by index.</summary>
    interface IRecycling
    {
        int Count { get; }
        int FocusIndex { get; }

        /// <summary>The cell showing [index], if it exists now.</summary>
        FocusItem CellFor(int index);

        /// <summary>Focuses [index] (−1: the current one); before the cells exist the request waits for them.</summary>
        bool FocusCurrent(int index = -1);

        /// <summary>Binds the cells again (their data changed).</summary>
        void Rebind();

        /// <summary>
        /// Binds again, on the ticker, the cells whose pictures were dropped (<see cref="FocusItem.PicturesDropped"/>) and
        /// that were not bound since: their pictures come back, the others stay as they are.
        /// </summary>
        void RestorePictures();

        /// <summary>Makes the first item the current one and scrolls back to it, without the focus (StackPage.backToTop).</summary>
        void ToStart();

        /// <summary>Runs [action] once, the next time the count goes from 0 to more. A later call replaces one that has not run.</summary>
        void WhenFilled(Action action);

        /// <summary>The current cell can take the focus now (bound and shown).</summary>
        bool Ready();
    }

    /// <summary>A recycling view built ahead (<see cref="Basics.BuildingAhead"/>): its pool grows a cell per step.</summary>
    interface IGrowable
    {
        /// <summary>Makes one missing cell; false when none was missing (the pool is complete, or waits for its size).</summary>
        bool Grow();
    }

    /// <summary>A deferred part of a page's build (<see cref="Basics.Ahead"/>): one grow step, once.</summary>
    sealed class AheadPart : IGrowable
    {
        Action part;
        public AheadPart(Action part) { this.part = part; }
        public bool Pending => part != null;

        public bool Grow()
        {
            var p = part;
            if (p == null) return false;
            part = null;
            p();
            return true;
        }
    }

    /// <summary>An item that shows pictures of its own (dropped on a trim, loaded again when bound).</summary>
    interface IHasPictures
    {
        void DropPictures();
    }

    /// <summary>
    /// Text on its baseline (Android's BaselineText): one line ellipsized at the label's width by DALi, or up to [maxLines]
    /// lines wrapped like the design (render.py `wrapped`, measured with Roboto's advances, <see cref="Basics.Measure"/>)
    /// [LineHeight] apart. Its size is fixed (one line high, or the lines), so a text change never re-lays out its
    /// parent; setting the same text, colour or weight again costs nothing. <see cref="Changes"/> counts the label
    /// layouts that text changes caused (the S3 budget's measure). Tizen: a text change goes through
    /// <see cref="TextBudget"/> (at most two a frame, the rest a moment later).
    /// </summary>
    sealed class BaselineText : TextLabel
    {
        /// <summary>Text changes of every BaselineText (UI thread): a DALi text change lays out and rasterises the label.</summary>
        public static int Changes;

        public readonly float TextSize;
        public readonly int MaxLines;
        public readonly float LineHeight;
        string shown = "";
        /// <summary>The text DALi has (<see cref="Text"/> without a native call), and the one waiting for the budget (null: none).</summary>
        string applied = "", pending;
        uint color;
        bool colored;
        int weight = -1;
        int width = -1;

        public BaselineText(float size, uint color, int weight = 400, HorizontalAlignment align = HorizontalAlignment.Begin, int maxLines = 1, float lineHeight = -1)
        {
            TextSize = size;
            MaxLines = Math.Max(1, maxLines);
            LineHeight = lineHeight > 0 ? lineHeight : size * 1.35f;
            Ui.TopLeftPlaced(this);
            PixelSize = size;
            HorizontalAlignment = align;
            Ellipsis = true;
            if (MaxLines > 1)
            {
                MultiLine = true;
                LineSpacing = LineHeight - Fonts.LineHeight(size);
            }
            Color = color;
            Weight = weight;
        }

        /// <summary>The text shown (the lines joined by the wrap for a multi-line label).</summary>
        public string Shown => shown;

        /// <summary>Sets the text when it differs; true when it changed.</summary>
        public bool Set(string s)
        {
            s = s ?? "";
            if (s == shown) return false;
            shown = s;
            Apply();
            return true;
        }

        void Apply()
        {
            var t = MaxLines > 1 && shown.Length > 0 && width > 0
                ? string.Join("\n", PageMetrics.Wrap(shown, x => Basics.Measure(x, TextSize, weight), width, MaxLines))
                : shown;
            if (t == applied) { pending = null; return; }
            pending = t;
            if (TextBudget.Now(this)) Flush();
        }

        /// <summary>The waiting text into DALi (now, or on <see cref="TextBudget"/>'s tick); false when none waited.</summary>
        internal bool Flush()
        {
            var t = pending;
            pending = null;
            if (t == null || !HasBody()) return false;
            Text = t;
            applied = t;
            Changes++;
            return true;
        }

        public uint Color
        {
            get => color;
            set { if (value == color && colored) return; color = value; colored = true; TextColor = Colors.C(value); }
        }

        /// <summary>The design's weight (a change re-lays out the text like a text change).</summary>
        public int Weight
        {
            get => weight;
            set { if (value == weight) return; weight = value; Fonts.Apply(this, Basics.Weight(value)); }
        }

        /// <summary>Pixels from the top to the first baseline (DALi: FreeType's line ascender, Fonts.Ascent).</summary>
        public float Ascent => Fonts.Ascent(TextSize);

        /// <summary>The label's height for its lines.</summary>
        public int BoxHeight => (int)Math.Ceiling(Fonts.LineHeight(TextSize) + (MaxLines - 1) * LineHeight);

        /// <summary>
        /// Places it: [x] its left edge (right edge when right-aligned, centre when centred), [baseline] the first
        /// baseline, [w] where it ellipsizes or wraps. Whole pixels: the left edge truncated like Android's layout margins.
        /// </summary>
        public BaselineText Place(float x, float baseline, float w)
        {
            float left = HorizontalAlignment == HorizontalAlignment.End ? x - w : HorizontalAlignment == HorizontalAlignment.Center ? x - w / 2 : x;
            Position2D = new Position2D((int)left, (int)Fonts.Top(baseline, TextSize));
            Resize((int)w);
            return this;
        }

        /// <summary>Another width (the text is wrapped again for it).</summary>
        public void Resize(int w)
        {
            if (w == width) return;
            width = w;
            Size2D = new Size2D(Math.Max(1, w), BoxHeight);
            if (MaxLines > 1 && shown.Length > 0) Apply();
        }

        public int Width => width;
    }

    /// <summary>
    /// Tizen (spike S3's label budget): DALi lays out and rasterises a label on the UI thread when its text changes (3–6 ms
    /// on the Q60R), so the labels change at most <see cref="PerFrame"/> texts in a frame (20 ms, the fairy's fast
    /// frame); the others wait in order and follow on a ticker of their own, as many a tick. A key or an answer thus never
    /// pays for a whole view's texts in one frame (a settings category had 19, a series' episodes 34); a view coming in
    /// fades in over 200 ms meanwhile. The newest change takes free room first (what a key just did shows first). UI thread.
    /// </summary>
    static class TextBudget
    {
        public const int PerFrame = 2;
        const uint TickMs = 20;
        static readonly long Frame = System.Diagnostics.Stopwatch.Frequency * TickMs / 1000;
        static readonly Queue<BaselineText> waiting = new Queue<BaselineText>();
        static int left = PerFrame;
        static long refilled;
        // Kept in a field: a collected NUI timer never fires.
        static Timer timer;

        /// <summary>[t] may change its text now (true), or waits for a tick (false: its <see cref="BaselineText.Flush"/> follows).</summary>
        public static bool Now(BaselineText t)
        {
            Refill();
            if (left > 0) { left--; return true; }
            waiting.Enqueue(t);
            if (timer == null)
            {
                timer = new Timer(TickMs);
                // A label whose text fails is out of the queue already: the others go on (keepOnError).
                timer.Tick += Ui.Tick("texts", Tick, keepOnError: true);
            }
            if (!timer.IsRunning()) timer.Start();
            return false;
        }

        static void Refill()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now - refilled < Frame) return;
            refilled = now;
            left = PerFrame;
        }

        static bool Tick()
        {
            Refill();
            // A label queued twice, or set back meanwhile, has nothing waiting: it costs no room.
            while (left > 0 && waiting.Count > 0) if (waiting.Dequeue().Flush()) left--;
            return waiting.Count > 0;
        }
    }

    /// <summary>
    /// An action posted to the UI thread at most once until it ran (a grid that nears its end asks for its next page on
    /// every bind; the page comes after the binding, once).
    /// </summary>
    sealed class PostOnce
    {
        readonly Action action;
        bool posted;

        public PostOnce(Action action) { this.action = action; }

        public void Post()
        {
            if (posted) return;
            posted = true;
            Ui.Post(() => { posted = false; action(); });
        }
    }

    /// <summary>
    /// A page layer that places its children at absolute design positions (Android's FixedLayer): fixed sizes, a child's
    /// rebind never lays out its siblings.
    /// </summary>
    class FixedLayer : View
    {
        public FixedLayer()
        {
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D(Ui.W, Ui.H);
        }

        /// <summary>[v] at [x], [y], [w] × [h] (whole pixels, truncated like Android's layout params).</summary>
        public V Put<V>(V v, float x, float y, float w, float h) where V : View
        {
            Ui.TopLeftPlaced(v);
            v.Position2D = new Position2D((int)x, (int)y);
            if (v is FocusItem ci) ci.SetSize((int)w, (int)h);
            else if (v is ISized s) s.SetSize((int)w, (int)h);
            else v.Size2D = new Size2D((int)w, (int)h);
            Add(v);
            return v;
        }

        /// <summary>A focusable item whose shape is at [x], [y], [w] × [h] (its view is larger by the focus room).</summary>
        public V Item<V>(V v, float x, float y, float w, float h) where V : FocusItem => Put(v, x - v.Pad, y - v.Pad, w + 2 * v.Pad, h + 2 * v.Pad);

        /// <summary>A text whose first baseline is at [baseline]; [x] its left edge (right edge when right-aligned, centre when centred).</summary>
        public BaselineText Text(float size, uint color, int weight, float x, float baseline, float width, int maxLines = 1, string text = "",
            HorizontalAlignment align = HorizontalAlignment.Begin)
        {
            var t = new BaselineText(size, color, weight, align, maxLines);
            t.Set(text);
            t.Place(x, baseline, width);
            Add(t);
            return t;
        }

        /// <summary>Moves an item's shape to [x], [y] (same size).</summary>
        public void Move(FocusItem v, float x, float y)
        {
            int l = (int)(x - v.Pad), t = (int)(y - v.Pad);
            if (v.PositionX != l || v.PositionY != t) v.Position2D = new Position2D(l, t);
        }

        /// <summary>Changes an item's shape width (a button whose label changed).</summary>
        public void Resize(FocusItem v, float w) => v.SetSize((int)(w + 2 * v.Pad), v.ViewH);

        public void Show(bool on) { if (on) Show(); else Hide(); }
    }

    /// <summary>
    /// A <see cref="FixedLayer"/> taller than the screen that scrolls up and down as a whole (<see cref="To"/>; Android's
    /// ScrollLayer): Zuhause's Übersicht, whose favourites, scenes and rooms do not fit one screen. It lies in
    /// <see cref="Window"/>, the view its page adds: a scissor that ends at [clipBottom] (the next row peeks in as a sliver,
    /// its texts below the line) and, while scrolled, starts at [clipTop], so the page's title line stays clear; at the top
    /// it starts at 0 (a control's glow reaches above that line). The page says where to scroll for the focus; the
    /// screen's search and the fairy read the resting place (event-side positions).
    ///
    /// Content cut by either line fades there (<see cref="EdgeFade"/>, every design's one fade, Android c1b9661; [fade]
    /// false: a hard edge): each of its pieces cut by a line takes the fade's opacity as a whole, set with every scroll
    /// (animated with it) and on <see cref="Refade"/> after the page moved its pieces.
    /// </summary>
    sealed class ScrollLayer : FixedLayer
    {
        const int ScrollMs = 180;
        /// <summary>What the page adds instead of the layer.</summary>
        public readonly View Window;
        int clipTop;
        readonly int clipBottom;
        readonly bool fade;
        /// <summary>Where it rests (the end of a scroll under way), and whether the window starts at [clipTop] now.</summary>
        int target;
        bool framed;
        Animation anim;

        public ScrollLayer(float clipTop, float clipBottom, bool fade = true)
        {
            this.clipTop = (int)clipTop;
            this.clipBottom = (int)clipBottom;
            this.fade = fade;
            Window = Basics.Placed(new View { ClippingMode = ClippingModeType.ClipToBoundingBox });
            Window.Add(this);
            Frame(false);
        }

        /// <summary>
        /// The fade for the resting place (<see cref="EdgeFade"/>): every piece cut by the bottom line, or by the top line
        /// while scrolled, takes the opacity of the part that shows; the others are whole. [a] (a scroll under way): animated
        /// with it. Only opacities change.
        /// </summary>
        void Fade(Animation a)
        {
            if (!fade) return;
            float from = (target != 0 ? clipTop : 0) + target, to = clipBottom + target;
            Basics.FadeChildren(this, from, to, target != 0, a);
        }

        /// <summary>The fade again after the page moved, showed or hid pieces of the layer (no scroll).</summary>
        public void Refade() => Fade(null);

        /// <summary>The window from [clipTop] (scrolled) or 0 down to the bottom line; the layer in it where it rests on screen.</summary>
        void Frame(bool top)
        {
            framed = top;
            int y = top ? clipTop : 0;
            Window.Position2D = new Position2D(0, y);
            Window.Size2D = new Size2D(Ui.W, clipBottom - y);
            PositionY = -y - target;
            Fade(null);
        }

        /// <summary>
        /// Another top line while scrolled (Fokus's overview: lower under the focused title's name and line when they show);
        /// the window follows at once.
        /// </summary>
        public void ClipTop(float y)
        {
            if ((int)y == clipTop) return;
            clipTop = (int)y;
            if (anim != null) { anim.Stop(); anim.Clear(); }
            Frame(target != 0);
        }

        /// <summary>Scrolls to [y] (screen px): animated like the lists (180 ms), or at once.</summary>
        public void To(int y, bool animate)
        {
            // The same place: the pieces may have moved since (a row shown, data bound); their fade follows.
            if (y == target) { Fade(null); return; }
            target = y;
            if (anim != null) { anim.Stop(); anim.Clear(); }
            if (!animate) { Frame(y != 0); return; }
            // While it scrolls the window starts at the top line (the layer's place on screen stays); back at the top it
            // ends at 0 again when the scroll is done (Finished; also after a Stop, so only once nothing plays).
            if (!framed) { framed = true; Window.Position2D = new Position2D(0, clipTop); Window.Size2D = new Size2D(Ui.W, clipBottom - clipTop); PositionY = -clipTop; }
            if (anim == null)
            {
                anim = new Animation(ScrollMs);
                anim.Finished += (s, e) => Ui.Safe("scroll layer", () => { if (target == 0 && framed && anim.State != Animation.States.Playing) Frame(false); });
            }
            anim.AnimateTo(this, "PositionY", (float)(-clipTop - y), Basics.EaseOut);
            Fade(anim);
            anim.Play();
        }
    }

    static partial class Basics
    {
        /// <summary>
        /// The scroll fade (<see cref="EdgeFade"/>) on [parent]'s shown children for a window from [from] to [to] (the
        /// parent's coordinates): a child cut by an edge (the top one when [fadeTop]) takes the fade's opacity, every other
        /// one 1. A <see cref="FocusItem"/> counts by its shape (its rim's room left out). [a]: animated with a scroll
        /// (added before it plays). Only opacities that change are written.
        /// </summary>
        public static void FadeChildren(View parent, float from, float to, bool fadeTop, Animation a)
        {
            var th = Theme.Current;
            float lt = th.Px(EdgeFade.Top), lb = th.Px(EdgeFade.Bottom);
            uint n = parent.ChildCount;
            for (uint i = 0; i < n; i++)
            {
                var c = parent.GetChildAt(i);
                if (c == null || !c.Visibility) continue;
                float pad = c is FocusItem fi ? fi.Pad : 0f, top = c.PositionY + pad, bottom = c.PositionY + c.SizeHeight - pad;
                if (bottom <= top) continue;
                Fade(c, EdgeFade.Alpha(top, bottom, from, to, fadeTop, lt, lb), a);
            }
        }

        /// <summary>[v]'s opacity to [alpha] (the scroll fade): at once, or with [a] (a scroll under way); nothing when it is so.</summary>
        public static void Fade(View v, float alpha, Animation a)
        {
            if (Math.Abs(v.Opacity - alpha) < 0.01f) return;
            if (a == null) v.Opacity = alpha;
            else a.AnimateTo(v, "Opacity", alpha, EaseOut);
        }
    }

    /// <summary>A view that lays out its parts when <see cref="FixedLayer.Put"/> sizes it.</summary>
    interface ISized
    {
        void SetSize(int w, int h);
    }

    /// <summary>Shows or hides any view by a flag (Android's visibility = if (on) VISIBLE else GONE); nothing when it is so already.</summary>
    static class ViewShows
    {
        public static void Show(this View v, bool on)
        {
            if (v.Visibility == on) return;
            if (on) v.Show(); else v.Hide();
        }
    }
}
