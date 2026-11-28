using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Api;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// Frosted glass without a runtime blur (Android's Glass): the subpages lie on the design's static dark gradient, so a
    /// tiny pre-blurred copy of it (1/8 size, Android's 3 × box blur of radius 4; baked on the Mac by tools/assets, area
    /// "glass", into res/glass/) is stretched over the screen and sampled in screen coordinates inside each
    /// card. On API 5 that is one shader (<see cref="Surface"/>): it samples the copy at the card's place (its uArea,
    /// Android's BitmapShader matrix), cuts the rounded corners itself (no CornerRadius in API 5, and DALi's alpha masks
    /// work on the decoded picture, not on the shown part) and lays the veil, the sheen and the idle rim over it in one
    /// draw. Every glass card shares the one small texture; nothing runs per frame. Until the shader has passed its device
    /// check a TV draws the 9-patch form instead (<see cref="UseShader"/>: a translucent fill in the copy's mean colour).
    /// </summary>
    static class Glass
    {
        /// <summary>The blurred copy of the dark gradient (an RGB file; flat surfaces bind it too).</summary>
        public const string Copy = "glass/dark.png";

        // ---- the switch: the shader or the 9-patch form ------------------------------------------------------------

#if PREVIEW
        /// <summary>The Mac preview draws the shader (its look is compared with Android's there).</summary>
        public const bool ShaderByDefault = true;
#else
        /// <summary>
        /// A TV draws the 9-patch form until the shader has passed its device check: DALi reports no failed shader
        /// compile to the app (the cards would show no glass at all). Then this flips to true.
        /// </summary>
        public const bool ShaderByDefault = false;
#endif

        /// <summary>
        /// The glass shader (true) or the translucent 9-patch form (false) for every <see cref="Surface"/> of this
        /// process: config `debug.glassShader` (true/false; absent = <see cref="ShaderByDefault"/>), read at start.
        /// </summary>
        public static bool UseShader { get; private set; } = ShaderByDefault;

        /// <summary>Reads the switch from [dataDir]'s config.json: before the first surface (App.Start, on a worker).</summary>
        public static void Init(string dataDir)
        {
            var set = Config.PeekGlassShader(dataDir);
            UseShader = set ?? ShaderByDefault;
            Diag.Note("glass: " + (UseShader ? "shader" : "9-patches") + (set == null ? " (default)" : " (debug.glassShader)"));
            // The 9-patch form's copy, decoded on a worker before the first card needs its colour.
            if (!UseShader) Decode();
        }

        /// <summary>The 9-patch form's fill under the veil: the blurred copy's mean colour at this opacity (the sharp background shows a little).</summary>
        const float FallbackOpacity = 0.8f;
        /// <summary>The copy's pixels for the 9-patch form (UI thread; null until a worker decoded them).</summary>
        static byte[] copy;
        static int copyW, copyH;

        /// <summary>
        /// The 9-patch form paints a large surface (a settings panel) as a picture of the copy's part under it (its
        /// gradient would get lost in one mean colour): from this many pixels on.
        /// </summary>
        public const int FallbackPictureArea = 300_000;

        /// <summary>
        /// The copy decoded on a worker (Tizen: a PNG decode on the UI thread was a hitch); then the glass made before it
        /// takes its colour.
        /// </summary>
        static void Decode()
        {
            var file = Ui.Res(Copy);
            System.Threading.Tasks.Task.Run(() =>
            {
                byte[] px = null;
                int w = 0, h = 0;
                try { px = Png.Rgba(System.IO.File.ReadAllBytes(file), out w, out h); }
                catch (Exception e) { Diag.Note("glass: " + e.Message); }
                if (px == null) return;
                Ui.Post(() =>
                {
                    (copy, copyW, copyH) = (px, w, h);
                    for (int i = tracked.Count - 1; i >= 0; i--)
                    {
                        if (!tracked[i].TryGetTarget(out var s) || !s.HasBody()) { tracked.RemoveAt(i); continue; }
                        s.GlassMoved();
                    }
                });
            });
        }

        /// <summary>
        /// The 9-patch form's picture of a large glass surface at the screen rect [x], [y], [w]×[h]: the copy there
        /// (bilinear, like the GPU samples it) under [veil], its corners round; null without a copy. Painted on a worker
        /// the first time ([ready] gets it on the UI thread; null is returned meanwhile): half a million pixels were a
        /// long hitch of the UI thread.
        /// </summary>
        public static string FallbackPicture(float x, float y, int w, int h, float radius, uint veil, Action<string> ready)
        {
            if (copy == null) return null;
            var name = $"glass_{System.IO.Path.GetFileNameWithoutExtension(Copy)}_{(int)x}_{(int)y}_{veil:x8}";
            var made = Shapes.PaintedMade(name, w, h, radius);
            if (made != null) return made;
            byte[] px = copy;
            int cw = copyW, ch = copyH;
            System.Threading.Tasks.Task.Run(() =>
            {
                string f = null;
                try { f = Shapes.Painted(name, w, h, radius, (u, v) => GlassCard.Over(veil, Sample(px, cw, ch, (x + u * w) / Ui.ScreenW, (y + v * h) / Ui.ScreenH))); }
                catch (Exception e) { Diag.Note("glass: " + e.Message); }
                if (f != null) Ui.Post(() => ready(f));
            });
            return null;
        }

        /// <summary>The copy [px] ([cw]×[ch]) at the screen fractions [u], [v], bilinear (opaque RGB). Any thread.</summary>
        static uint Sample(byte[] copy, int copyW, int copyH, float u, float v)
        {
            float fx = Math.Max(0f, Math.Min(copyW - 1f, u * copyW - 0.5f)), fy = Math.Max(0f, Math.Min(copyH - 1f, v * copyH - 0.5f));
            int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(copyW - 1, x0 + 1), y1 = Math.Min(copyH - 1, y0 + 1);
            float tx = fx - x0, ty = fy - y0;
            uint c = 0xFF000000;
            for (int ch = 0; ch < 3; ch++)
            {
                float a = copy[(y0 * copyW + x0) * 4 + ch] * (1 - tx) + copy[(y0 * copyW + x1) * 4 + ch] * tx;
                float b = copy[(y1 * copyW + x0) * 4 + ch] * (1 - tx) + copy[(y1 * copyW + x1) * 4 + ch] * tx;
                c |= (uint)(a * (1 - ty) + b * ty + 0.5f) << (16 - 8 * ch);
            }
            return c;
        }

        /// <summary>The 9-patch form's glass colour over the screen rect [x], [y], [w]×[h]: the copy's mean there under [veil].</summary>
        public static uint FallbackColor(float x, float y, float w, float h, uint veil)
        {
            if (copy == null) return GlassCard.Over(veil, 0xCC283044);
            int x0 = Clamp((int)(x / Ui.ScreenW * copyW), copyW - 1), y0 = Clamp((int)(y / Ui.ScreenH * copyH), copyH - 1);
            int x1 = Math.Max(x0 + 1, Clamp((int)Math.Ceiling((x + w) / Ui.ScreenW * copyW), copyW)), y1 = Math.Max(y0 + 1, Clamp((int)Math.Ceiling((y + h) / Ui.ScreenH * copyH), copyH));
            long r = 0, g = 0, b = 0, n = 0;
            for (int yy = y0; yy < y1; yy++)
                for (int xx = x0; xx < x1; xx++)
                {
                    int o = (yy * copyW + xx) * 4;
                    r += copy[o]; g += copy[o + 1]; b += copy[o + 2]; n++;
                }
            uint mean = ((uint)(r / n) << 16) | ((uint)(g / n) << 8) | (uint)(b / n);
            return GlassCard.Over(veil, Colors.Alpha(mean, (int)(FallbackOpacity * 255)));
        }

        static int Clamp(int v, int max) => Math.Max(0, Math.Min(max, v));

        /// <summary>Every glass card below [v] samples the background where it rests now (its page or panel moved).</summary>
        public static void Moved(View v)
        {
            if (v is GlassCard g) { g.GlassMoved(); return; }
            for (uint i = 0; i < v.ChildCount; i++) Moved(v.GetChildAt(i));
        }

        /// <summary>The 9-patch form's glass surfaces: they take the copy's colour once it is decoded.</summary>
        static readonly List<WeakReference<Surface>> tracked = new List<WeakReference<Surface>>();

        internal static void Track(Surface s)
        {
            if (copy == null) tracked.Add(new WeakReference<Surface>(s));
        }

        static readonly uint[] veils = new uint[2];

        /// <summary>Shade and tint as one colour over the blurred background (the focused card's is lighter).</summary>
        public static uint Veil(bool focused)
        {
            int i = focused ? 1 : 0;
            if (veils[i] == 0) veils[i] = GlassCard.Over(focused ? Colors.GlassTintFocus : Colors.GlassTint, Colors.GlassShade);
            return veils[i];
        }

        // The shader (GLSL ES 1.00, DALi 1.4's custom visual shader): its own vertex shader passes the pixel position in
        // the quad at full precision (the default one hands out a mediump texture coordinate, half a pixel off on wide
        // cards). Uniforms besides DALi's uMvpMatrix, uSize, uColor are the surface's custom properties.
        internal const string VertexShader = @"
attribute mediump vec2 aPosition;
uniform highp mat4 uMvpMatrix;
uniform mediump vec3 uSize;
varying highp vec2 vPos;
void main()
{
  vPos = (aPosition + vec2(0.5)) * uSize.xy;
  gl_Position = uMvpMatrix * vec4(aPosition * uSize.xy, 0.0, 1.0);
}
";

        // navi:surface — uShape: corner radius (px), mode (0 glass, 1 flat), sheen (0/1), idle rim (0/1). uArea: the
        // surface's part of the blurred copy (glass). uVeil: a colour over the glass, the fill of a flat one (straight
        // alpha). uStroke: a line of x px inside the edge in the colour uStrokeC (0: none). A uniform nobody registered
        // reads 0 (off).
        internal const string FragmentShader = @"
#ifdef GL_FRAGMENT_PRECISION_HIGH
precision highp float;
varying highp vec2 vPos;
#else
precision mediump float;
varying mediump vec2 vPos;
#endif
uniform sampler2D sTexture;
uniform lowp vec4 uColor;
uniform mediump vec3 uSize;
uniform lowp float preMultipliedAlpha;
uniform vec4 uShape;
uniform vec4 uArea;
uniform vec4 uVeil;
uniform vec4 uStroke;
uniform vec4 uStrokeC;
vec4 over(vec4 top, vec4 bottom)
{
  float a = top.a + bottom.a * (1.0 - top.a);
  return vec4((top.rgb * top.a + bottom.rgb * bottom.a * (1.0 - top.a)) / max(a, 0.0001), a);
}
void main()
{
  vec2 size = uSize.xy;
  vec2 uv = vPos / size;
  float r = min(uShape.x, 0.5 * min(size.x, size.y));
  vec2 q = abs(vPos - 0.5 * size) - (0.5 * size - vec2(r));
  float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
  float cover = clamp(0.5 - d, 0.0, 1.0);
  vec4 c;
  if (uShape.y < 0.5) c = vec4(mix(texture2D(sTexture, uArea.xy + uv * uArea.zw).rgb, uVeil.rgb, uVeil.a), 1.0);
  else c = uVeil;
  if (uStroke.x > 0.0)
  {
    float hw = 0.5 * uStroke.x;
    c = over(vec4(uStrokeC.rgb, uStrokeC.a * clamp(hw + 0.5 - abs(d + hw), 0.0, 1.0)), c);
  }
  if (uShape.z > 0.5)
  {
    float sh = uv.y < 0.45 ? mix(0.0784, 0.0196, uv.y / 0.45) : mix(0.0196, 0.0, clamp((uv.y - 0.45) / 0.35, 0.0, 1.0));
    c = over(vec4(1.0, 1.0, 1.0, sh), c);
  }
  if (uShape.w > 0.5)
  {
    float ra = uv.y < 0.5 ? mix(0.180, 0.0588, uv.y * 2.0) : mix(0.0588, 0.0314, uv.y * 2.0 - 1.0);
    c = over(vec4(1.0, 1.0, 1.0, ra * clamp(1.5 - abs(d + 1.0), 0.0, 1.0)), c);
  }
  float a = c.a * cover * uColor.a;
  gl_FragColor = vec4(c.rgb * mix(1.0, a, preMultipliedAlpha), a);
}
";

        static PropertyMap shaderMap;

        /// <summary>The custom shader map of every surface (blending on: its corners are transparent).</summary>
        internal static PropertyMap ShaderMap
        {
            get
            {
                if (shaderMap != null) return shaderMap;
                var m = new PropertyMap();
                m.Add(Visual.ShaderProperty.VertexShader, new PropertyValue(VertexShader));
                m.Add(Visual.ShaderProperty.FragmentShader, new PropertyValue(FragmentShader));
                m.Add(Visual.ShaderProperty.ShaderHints, new PropertyValue(1)); // Shader.Hint.Value.OUTPUT_IS_TRANSPARENT
                return shaderMap = m;
            }
        }
    }

    /// <summary>
    /// One rounded rectangle: the glass (the blurred background behind it) or a flat colour, with an optional stroke,
    /// Android's sheen and its idle rim. Placed by its top-left corner. Two ways to draw it (<see cref="Glass.UseShader"/>,
    /// fixed per process): the shader — its uniforms are custom properties (RegisterProperty; on the TV each is a uniform
    /// of the same name), written only when they change — or the 9-patch form: white shapes from <see cref="Shapes"/>
    /// tinted by their view's colour, the glass as a translucent fill in the blurred copy's mean colour under the surface
    /// (no sample per pixel), the sheen as a picture of the surface.
    /// </summary>
    sealed class Surface : ImageView
    {
        public enum Kind { Glass = 0, Flat = 1 }

        readonly bool shader = Glass.UseShader;
        readonly int iShape = -1, iArea = -1, iVeil = -1;
        int iStroke = -1, iStrokeC = -1;
        readonly Kind kind;
        float radius;
        bool sheen, rim, focused;
        uint veil;
        string bound;
        /// <summary>Counts the pictures asked for (the 9-patch form's large surface, sheen): only the latest answer shows.</summary>
        int pictureAsk, sheenAsk;
        // The 9-patch form's parts (views below this one, covering it) and what they show.
        readonly ImageView fill, ring;
        ImageView line, sheenView, picture;
        float strokeWidth;

        public Surface(Kind kind, float radius)
        {
            this.kind = kind;
            this.radius = radius;
            Ui.TopLeftPlaced(this);
            if (!shader)
            {
                fill = Part(Shapes.Fill(radius));
                ring = Part(Shapes.Rim(radius));
                ring.Opacity = 0f;
                if (kind == Kind.Glass) { Glass.Track(this); Veil = Glass.Veil(false); }
                return;
            }
            using (var v = new PropertyValue(new Vector4(radius, (int)kind, 0f, 0f))) iShape = RegisterProperty("uShape", v);
            using (var v = new PropertyValue(new Vector4(0f, 0f, 1f, 1f))) iArea = RegisterProperty("uArea", v);
            using (var v = new PropertyValue(new Vector4(0f, 0f, 0f, 0f))) iVeil = RegisterProperty("uVeil", v);
            Bind(Glass.Copy);
            if (kind == Kind.Glass) Veil = Glass.Veil(false);
        }

        /// <summary>A part of the 9-patch form showing [file], as large as the surface.</summary>
        ImageView Part(string file)
        {
            var v = new ImageView(file);
            Ui.TopLeftPlaced(v);
            v.Size2D = new Size2D((int)SizeWidth, (int)SizeHeight);
            Add(v);
            return v;
        }

        public float Radius
        {
            get => radius;
            set
            {
                if (value == radius) return;
                radius = value;
                if (shader) { WriteShape(); return; }
                fill.ResourceUrl = Shapes.Fill(value);
                ring.ResourceUrl = Shapes.Rim(value);
                if (line != null) line.ResourceUrl = Shapes.Ring(value, strokeWidth);
                if (sheenView != null) Resheen();
            }
        }

        /// <summary>Android's reflection over the glass (top to bottom).</summary>
        public bool Sheen
        {
            get => sheen;
            set
            {
                if (value == sheen) return;
                sheen = value;
                if (shader) WriteShape();
                else
                {
                    if (value && sheenView == null) Resheen();
                    if (sheenView != null) sheenView.Opacity = value ? 1f : 0f;
                }
            }
        }

        /// <summary>Android's idle rim: a 1 dp edge that catches the light at the top.</summary>
        public bool Rim
        {
            get => rim;
            set
            {
                if (value == rim) return;
                rim = value;
                if (shader) WriteShape();
                else ring.Opacity = value ? 1f : 0f;
            }
        }

        /// <summary>Glass: the focused card's lighter tint.</summary>
        public bool Focused
        {
            get => focused;
            set { if (value != focused) { focused = value; if (kind == Kind.Glass) Veil = Glass.Veil(value); } }
        }

        /// <summary>The colour over the glass, or a flat surface's fill (ARGB, straight).</summary>
        public uint Veil
        {
            get => veil;
            set
            {
                if (!shader)
                {
                    veil = value;
                    if (kind == Kind.Glass) Recolour();
                    else Icons.Tint(fill, value);
                    return;
                }
                if (value == veil && bound != null) return;
                veil = value;
                using (var c = Colors.V4(value)) using (var v = new PropertyValue(c)) SetProperty(iVeil, v);
            }
        }

        void WriteShape()
        {
            using (var s = new Vector4(radius, (int)kind, sheen ? 1f : 0f, rim ? 1f : 0f))
            using (var v = new PropertyValue(s)) SetProperty(iShape, v);
        }

        /// <summary>A line of [width] px just inside the edge in [argb] (0 width: none).</summary>
        public void Stroke(float width, uint argb)
        {
            if (!shader)
            {
                strokeWidth = width;
                if (width <= 0) { if (line != null) Icons.Tint(line, 0); return; }
                if (line == null) line = Part(Shapes.Ring(radius, width));
                else line.ResourceUrl = Shapes.Ring(radius, width);
                Icons.Tint(line, argb);
                return;
            }
            using (var s = new Vector4(width, 0f, 0f, 0f)) using (var v = new PropertyValue(s)) Write(ref iStroke, "uStroke", v);
            using (var c = Colors.V4(argb)) using (var v = new PropertyValue(c)) Write(ref iStrokeC, "uStrokeC", v);
        }

        /// <summary>An optional uniform: registered on first use (until then the shader reads 0, off).</summary>
        void Write(ref int index, string name, PropertyValue v)
        {
            if (index < 0) index = RegisterProperty(name, v);
            else SetProperty(index, v);
        }

        /// <summary>Places the surface at [x], [y] in its parent with the size [w]×[h] (the glass follows).</summary>
        public void Place(float x, float y, float w, float h)
        {
            bool resized = w != SizeWidth || h != SizeHeight;
            Position = new Position(x, y, 0f);
            Size = new Size(w, h, 0f);
            if (!shader && resized)
            {
                foreach (var p in new[] { fill, ring, line, sheenView, picture }) if (p != null) p.Size2D = new Size2D((int)w, (int)h);
                if (sheenView != null) Resheen();
            }
            GlassMoved();
        }

        /// <summary>
        /// The glass samples the blurred copy where the surface rests on screen (its layout position, not its scale:
        /// Android's layoutPos). Call after it or a parent moved without an animation.
        /// </summary>
        public void GlassMoved()
        {
            if (kind != Kind.Glass) return;
            if (!shader) { Recolour(); return; }
            var (x, y) = Ui.TopLeft(this);
            using (var r = new Vector4(x / Ui.ScreenW, y / Ui.ScreenH, SizeWidth / Ui.ScreenW, SizeHeight / Ui.ScreenH))
            using (var v = new PropertyValue(r)) SetProperty(iArea, v);
        }

        /// <summary>
        /// The 9-patch form's glass: the copy's mean colour under the surface under the veil, or for a large surface a
        /// picture of the copy's part under it.
        /// </summary>
        void Recolour()
        {
            var (x, y) = Ui.TopLeft(this);
            int w = (int)SizeWidth, h = (int)SizeHeight;
            int ask = ++pictureAsk;
            // A large surface's picture is painted on a worker the first time: the mean colour stands in until it comes.
            var file = w * h >= Glass.FallbackPictureArea
                ? Glass.FallbackPicture(x, y, w, h, radius, veil, f => { if (HasBody() && ask == pictureAsk) ShowPicture(f); })
                : null;
            if (file == null)
            {
                Icons.Tint(fill, Glass.FallbackColor(x, y, w, h, veil));
                if (picture != null) picture.Opacity = 0f;
                return;
            }
            ShowPicture(file);
        }

        void ShowPicture(string file)
        {
            Icons.Tint(fill, 0);
            if (picture == null) { picture = Part(file); picture.LowerToBottom(); }
            else if (picture.ResourceUrl != file) picture.ResourceUrl = file;
            picture.Opacity = 1f;
        }

        /// <summary>The 9-patch form's sheen: a picture of the surface's size, known in this run at once, else made on a worker.</summary>
        void Resheen()
        {
            int w = (int)SizeWidth, h = (int)SizeHeight;
            if (sheenView == null) { sheenView = Part(""); sheenView.Opacity = sheen ? 1f : 0f; }
            if (w <= 0 || h <= 0) return;
            float r = radius;
            int ask = ++sheenAsk;
            Shapes.Get(() => Shapes.Sheen(w, h, r), f => { if (ask == sheenAsk && HasBody()) sheenView.ResourceUrl = f; });
        }

        /// <summary>The shader's texture: [file] (a res path), never in a shared atlas (the shader samples the whole texture, uArea).</summary>
        void Bind(string file)
        {
            bound = file;
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(Ui.Res(file)));
            map.Add(ImageVisualProperty.Atlasing, new PropertyValue(false));
            map.Add(Visual.Property.Shader, new PropertyValue(Glass.ShaderMap));
            Image = map;
        }
    }
}
