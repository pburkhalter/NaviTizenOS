using System;
using System.Collections.Generic;
using System.IO;
using Navi.Core.Navigation;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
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
    static class Basics
    {
        public const float ContentBottom = PageMetrics.ContentBottom;

        public static int RimPad(Theme th) => PageMetrics.RimPad(th);
        public static int SeamPad(Theme th) => PageMetrics.SeamPad(th);
        public static float DesignWidth(string s, float size) => PageMetrics.DesignWidth(s, size);
        public static float RowsHeight(Theme th, float top, float cellH, float pitch) => PageMetrics.RowsHeight(th, top, cellH, pitch);

        /// <summary>
        /// Where a view asks for the focus (Android's requestFocus): the app (<c>App</c>, the one owner of the window's
        /// focus) sets it at its start. UI thread.
        /// </summary>
        public static IFocusHost FocusHost;

        /// <summary>Focuses [item] through <see cref="FocusHost"/>; false when there is none or it refused.</summary>
        public static bool RequestFocus(IFocusItem item) => item != null && FocusHost != null && FocusHost.RequestFocus(item);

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
        public static T BuildingAhead<T>(Func<T> make, out List<IGrowable> pools)
        {
            var was = ahead;
            ahead = pools = new List<IGrowable>();
            try { return make(); }
            finally { ahead = was; }
        }

        /// <summary>A recycling view is made: true (and kept for its growing steps) when it is part of a view built ahead.</summary>
        public static bool Defer(IGrowable pool)
        {
            ahead?.Add(pool);
            return ahead != null;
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
        /// again loads them anew (its recycling views rebind, <see cref="RebindUnder"/>).
        /// </summary>
        internal static void DropPicturesUnder(View v)
        {
            if (v is FocusItem ci) { ci.Request?.Cancel(); ci.Request = null; }
            if (v is IHasPictures p) { p.DropPictures(); return; }
            for (uint i = 0; i < v.ChildCount; i++) DropPicturesUnder(v.GetChildAt(i));
        }

        /// <summary>Rebinds every recycling row and grid under [v] (their cells load their pictures again).</summary>
        internal static void RebindUnder(View v)
        {
            if (v is IRecycling r) { r.Rebind(); return; }
            for (uint i = 0; i < v.ChildCount; i++) RebindUnder(v.GetChildAt(i));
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

        /// <summary>Binds the cells again (their data, or their pictures after a drop).</summary>
        void Rebind();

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
    /// </summary>
    sealed class ScrollLayer : FixedLayer
    {
        const int ScrollMs = 180;
        /// <summary>What the page adds instead of the layer.</summary>
        public readonly View Window;
        readonly int clipTop, clipBottom;
        /// <summary>Where it rests (the end of a scroll under way), and whether the window starts at [clipTop] now.</summary>
        int target;
        bool framed;
        Animation anim;

        public ScrollLayer(float clipTop, float clipBottom)
        {
            this.clipTop = (int)clipTop;
            this.clipBottom = (int)clipBottom;
            Window = Basics.Placed(new View { ClippingMode = ClippingModeType.ClipToBoundingBox });
            Window.Add(this);
            Frame(false);
        }

        /// <summary>The window from [clipTop] (scrolled) or 0 down to the bottom line; the layer in it where it rests on screen.</summary>
        void Frame(bool top)
        {
            framed = top;
            int y = top ? clipTop : 0;
            Window.Position2D = new Position2D(0, y);
            Window.Size2D = new Size2D(Ui.W, clipBottom - y);
            PositionY = -y - target;
        }

        /// <summary>Scrolls to [y] (screen px): animated like the lists (180 ms), or at once.</summary>
        public void To(int y, bool animate)
        {
            if (y == target) return;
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
            anim.AnimateTo(this, "PositionY", (float)(-clipTop - y), new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            anim.Play();
        }
    }

    /// <summary>A view that lays out its parts when <see cref="FixedLayer.Put"/> sizes it.</summary>
    interface ISized
    {
        void SetSize(int w, int h);
    }

    /// <summary>
    /// Base of every focusable element of the design (Android's FocusItem): its shape inside the view, the room around it for
    /// the focus. Cards, pictures and rows show the focus as the element's own rim (DESIGN.md: a 4 px light rim with a dark
    /// outer edge around exactly what OK activates; like the SVG, the dark edge lies over the pictures and under the fills,
    /// so a filled shape shows only its outer half, the light line over everything): two BorderOnly 9-patches made at the
    /// first focus. Controls (<see cref="seam"/>: buttons, pills, tabs, „‹ Zurück“, the header's tools) show the
    /// „Lichtsaum“ instead (owner 2026-11-25): design.py's seam (shadow, glow, light fill, 2 px line) under the content, the
    /// control raised above its neighbours like Android's translationZ. Subclasses add their pictures with
    /// <see cref="AddUnder"/> and everything else with <see cref="AddOver"/>. The focus search sees only the shape
    /// (<see cref="ShapeRect"/>).
    /// </summary>
    abstract class FocusItem : View, IFocusItem, IFocusable, IFocusArea, IKeyItem
    {
        protected readonly Theme Th;
        readonly bool seam;
        /// <summary>Room around the shape for the rim or the seam (px).</summary>
        public readonly int Pad;
        public float Radius;
        public Action Ok { get; set; }
        /// <summary>
        /// OK held for a moment (owner 2026-11-29: a media card's options, a season's „gesehen“): the shell waits for the key
        /// to go up and runs <see cref="Ok"/> for a short press, this for a long one (App's long OK); null = OK at once.
        /// </summary>
        public Action LongOk { get; set; }
        /// <summary>What the item shows (an item, a genre, a device); the page's own.</summary>
        public object Payload;
        /// <summary>The picture being loaded for <see cref="Payload"/> (<see cref="LoadPicture"/>).</summary>
        internal ImageCache.Request Request;
        /// <summary>Where the fairy sits: a point of the shape (fractions) and her scale there.</summary>
        public float FairyX = 0.94f, FairyY = 0.04f, FairyScale = 0.5f;
        /// <summary>Android's isFocusable: an info row or a cover picture only reads.</summary>
        public bool CanFocus = true;
        public bool Focused { get; private set; }
        public View View => this;
        /// <summary>The focus came or went (a recycling view's index, a page's explanation): Android's OnFocusChangeListener.</summary>
        public event Action<FocusItem, bool> FocusChanged;
        /// <summary>
        /// Keys pressed on it before the focus moves (DALi names; Android's keys(v) {…} of StackPage.kt: explicit focus
        /// paths where geometry would guess); true = handled. An item with keys of its own (the slider) answers them itself.
        /// </summary>
        public Func<string, bool> Keys;

        /// <summary>The shape inside the view (px): Pad, Pad and the view's size less the room.</summary>
        protected float BoxX, BoxY, BoxW, BoxH;
        public int ViewW { get; private set; }
        public int ViewH { get; private set; }
        ImageView seamView, rimDark, rimLight;
        int under;

        protected FocusItem(Theme th, bool seam = false)
        {
            Th = th;
            this.seam = seam;
            Pad = seam ? Basics.SeamPad(th) : Basics.RimPad(th);
            Radius = th.CardRadius;
            Ui.TopLeftPlaced(this);
        }

        public float ShapeW => BoxW;

        /// <summary>The view's size with its room (Android's layout); the parts are laid out for it (<see cref="Sized"/>).</summary>
        public void SetSize(int w, int h)
        {
            if (w == ViewW && h == ViewH) return;
            ViewW = w;
            ViewH = h;
            Size2D = new Size2D(w, h);
            BoxX = Pad;
            BoxY = Pad;
            BoxW = Math.Max(0, w - 2 * Pad);
            BoxH = Math.Max(0, h - 2 * Pad);
            Sized();
            PlaceLook();
        }

        /// <summary>The shape got its size: lay the parts out.</summary>
        protected virtual void Sized() { }

        /// <summary>Adds a picture (under the rim's dark edge).</summary>
        protected T AddUnder<T>(T v) where T : View
        {
            Ui.TopLeftPlaced(v);
            Add(v);
            int at = under + (seamView != null ? 1 : 0);
            if (v.SiblingOrder != at) v.SiblingOrder = at;
            under++;
            return v;
        }

        /// <summary>Adds a fill, shade, text or icon (over the rim's dark edge, under its light line).</summary>
        protected T AddOver<T>(T v) where T : View
        {
            Ui.TopLeftPlaced(v);
            Add(v);
            rimLight?.RaiseToTop();
            return v;
        }

        /// <summary>The rim's shape in view coordinates and its corner radius (the slider rims its strip, a round card its circle).</summary>
        protected virtual (float x, float y, float w, float h, float r) RimShape => (BoxX, BoxY, BoxW, BoxH, Radius);

        void MakeLook()
        {
            if (seam)
            {
                seamView = Basics.NinePatch(Basics.Seam(BoxH));
                Add(seamView);
                seamView.LowerToBottom();
            }
            else
            {
                var r = RimShape.r;
                rimDark = Basics.NinePatch(Basics.RimDark(r), borderOnly: true);
                Add(rimDark);
                rimDark.SiblingOrder = under;
                rimLight = Basics.NinePatch(Basics.RimLight(r), borderOnly: true);
                Add(rimLight);
            }
            PlaceLook();
        }

        void PlaceLook()
        {
            if (seamView != null)
            {
                seamView.Position2D = new Position2D((int)BoxX - Basics.SeamRoom, (int)BoxY - Basics.SeamRoom);
                seamView.Size2D = new Size2D((int)BoxW + 2 * Basics.SeamRoom, (int)BoxH + 2 * Basics.SeamRoom);
            }
            if (rimDark != null)
            {
                var (x, y, w, h, _) = RimShape;
                var p = new Position2D((int)x - Basics.RimRoom, (int)y - Basics.RimRoom);
                var s = new Size2D((int)w + 2 * Basics.RimRoom, (int)h + 2 * Basics.RimRoom);
                rimDark.Position2D = p;
                rimDark.Size2D = s;
                rimLight.Position2D = p;
                rimLight.Size2D = s;
            }
        }

        /// <summary>The rim's shape moved (the slider's strip, a round card's circle): its views follow.</summary>
        protected void RimMoved() => PlaceLook();

        public virtual void SetFocused(bool on)
        {
            if (on == Focused) return;
            Focused = on;
            if (on && seamView == null && rimDark == null) MakeLook();
            if (seamView != null) { if (on) seamView.Show(); else seamView.Hide(); }
            if (rimDark != null) { if (on) { rimDark.Show(); rimLight.Show(); } else { rimDark.Hide(); rimLight.Hide(); } }
            if (seam && on) RaiseToTop();
            OnFocus(on);
            FocusChanged?.Invoke(this, on);
        }

        /// <summary>The element's own look for the focus (a label's weight or colour, a fill).</summary>
        protected virtual void OnFocus(bool on) { }

        /// <summary>The rim while focused, unless the element marks a part of itself instead (an order row's handle): false hides it.</summary>
        protected void ShowRim(bool on)
        {
            if (rimDark == null) return;
            if (on && Focused) { rimDark.Show(); rimLight.Show(); } else { rimDark.Hide(); rimLight.Hide(); }
        }

        /// <summary>OK: the select sound and the action.</summary>
        public void Click()
        {
            Sounds.Play("select");
            Ok?.Invoke();
        }

        /// <summary>The shape on screen (the focus search's rectangle: the same for rim and seam).</summary>
        public FocusRect ShapeRect()
        {
            var (x, y) = Ui.TopLeft(this);
            return FocusRect.Of(x + BoxX, y + BoxY, BoxW, BoxH);
        }

        // The shell's focus search (Host/Screen.cs) sees the shape and leaves out what reads only.
        FocusRect IFocusArea.FocusArea() => ShapeRect();
        bool IFocusable.Focusable => CanFocus;
        bool IKeyItem.HandleKey(string k) => Keys != null && Keys(k);

        /// <summary>Fairy anchor on screen (resting layout position): x, y, scale.</summary>
        public virtual (float x, float y, float scale) Anchor()
        {
            var (x, y) = Ui.TopLeft(this);
            return (x + BoxX + BoxW * FairyX, y + BoxY + BoxH * FairyY, FairyScale);
        }

        /// <summary>Shown with every parent (Android's isShown).</summary>
        public bool IsShown => Ui.VisibleChain(this);

        /// <summary>
        /// Loads [url] (cropped to [w] × [h]) for what the item shows now (<see cref="Payload"/>) and hands the local file
        /// to [set]; the previous request is dropped first, so a recycled cell never waits for, or fetches, the picture of
        /// an item that scrolled away. [set] gets null at once (no old picture under a new title).
        /// </summary>
        internal void LoadPicture(string url, int w, int h, Action<string> set)
        {
            Request?.Cancel();
            Request = null;
            set(null);
            if (url == null) return;
            var p = Payload;
            Request = ImageCache.Load(url, w, h, false, f => { if (ReferenceEquals(Payload, p) && HasBody()) { Request = null; set(f); } });
        }
    }

    /// <summary>
    /// A picture with the design's rounded corners at exactly its size (Android's RoundImage): decoded at w × h (ScaleToFill
    /// crops the centre) through an alpha mask of that size, or the design's placeholder (a gradient, already rounded)
    /// while there is none. A file is set only when it changes.
    /// </summary>
    sealed class RoundImage : ImageView
    {
        int w, h;
        float radius;
        uint phFrom, phTo;
        string file, shown;
        /// <summary>Counts what was asked to show: only the latest answer of <see cref="Shapes.Get"/> sets the picture.</summary>
        int asked;
        /// <summary>The picture set on the view (not the placeholder), and the one DALi reported ready (<see cref="OnReady"/>).</summary>
        string showing, readyFile;
        Action onReady;

        public RoundImage() { Ui.TopLeftPlaced(this); }

        /// <summary>
        /// Once its picture is decoded and shown (DALi's ResourceReady, a failed load too; Start waits for it before the
        /// fairy comes). Only the views that ask listen: a grid's cells do not.
        /// </summary>
        public Action OnReady
        {
            set
            {
                if (onReady == null) ResourceReady += (s, e) => Ui.Safe("picture ready", Decoded);
                onReady = value;
            }
        }

        /// <summary>Its picture is decoded and shown, or it has none (the placeholder needs no wait). With <see cref="OnReady"/> only.</summary>
        public bool Ready => file == null || readyFile == file;

        void Decoded()
        {
            if (showing == null || readyFile == showing) return;
            readyFile = showing;
            onReady?.Invoke();
        }

        /// <summary>The picture's size, corners and placeholder colours (Android's placeholder gradient top-left → bottom-right).</summary>
        public void Shape(int w, int h, float radius, uint placeholderFrom, uint placeholderTo)
        {
            if (w == this.w && h == this.h && radius == this.radius && phFrom == placeholderFrom && phTo == placeholderTo) return;
            this.w = w;
            this.h = h;
            this.radius = radius;
            phFrom = placeholderFrom;
            phTo = placeholderTo;
            Size2D = new Size2D(Math.Max(1, w), Math.Max(1, h));
            shown = null;
            Apply();
        }

        /// <summary>A local file (null: the placeholder).</summary>
        public void Set(string localFile)
        {
            file = localFile;
            Apply();
        }

        /// <summary>
        /// The placeholder or the picture through its mask. Tizen: the mask and the placeholder are shapes of this size
        /// (<see cref="Shapes"/>): known in this run at once, else from the disk (or baked) on a worker first.
        /// </summary>
        void Apply()
        {
            if (w <= 0 || h <= 0) return;
            var key = file ?? "";
            if (key == shown) return;
            shown = key;
            int pw = w, ph = h, ask = ++asked;
            float r = radius;
            uint from = phFrom, to = phTo;
            var f = file;
            if (f == null) Shapes.Get(() => from == to ? Basics.Flat(pw, ph, r, from) : Basics.Diagonal(pw, ph, r, from, to), url => Show(ask, url, null));
            else Shapes.Get(() => Basics.Mask(pw, ph, r), mask => Show(ask, f, mask));
        }

        /// <summary>[url] (through [mask] when it is a picture), unless another picture or size came meanwhile.</summary>
        void Show(int ask, string url, string mask)
        {
            if (ask != asked || !HasBody()) return;
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(url));
            if (mask != null)
            {
                map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(w));
                map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(h));
                map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
                map.Add(ImageVisualProperty.AlphaMaskURL, new PropertyValue(mask));
                // DALi masks the decoded picture on its loader thread; the mask is scaled to the picture (half-size masks).
                map.Add(ImageVisualProperty.CropToMask, new PropertyValue(false));
            }
            showing = mask != null ? url : null;
            Image = map;
            // A texture DALi had already may be ready before a signal comes.
            if (onReady != null && IsResourceReady()) Decoded();
        }
    }
}
