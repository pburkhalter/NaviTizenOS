using System;
using System.Text;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Navi.Core;

namespace Navi
{
    /// <summary>
    /// The live scene graph as JSON (GET /scene): per view its type, position (by its pivot, or "tl": by its top-left
    /// corner), size, pivot, scale, rotation, opacity, tint, background (colour or gradient map), image (mask, fit, pixel
    /// area, "blend":"add" when its renderer adds its colour: the fairy on a dark sky), the glass shader's surfaces ("surf":
    /// their uniforms, Ui/Glass.cs), text (size, colour, weight, alignment, lines, line spacing). tools/shot.py redraws it on the Mac with the same images — the TV itself cannot take a
    /// screenshot (no capture API in this firmware's DALi, no framebuffer access with the secure sdb protocol). Views marked
    /// <see cref="Secret"/> (the phone page's PIN, setup and pairing codes, a link with a PIN, its QR code) and everything in
    /// them are exported without their texts and pictures.
    /// </summary>
    static class Scene
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<View, object> secret =
            new System.Runtime.CompilerServices.ConditionalWeakTable<View, object>();

        /// <summary>[v] (and what it holds) shows a secret: /scene gives its texts as dots and no picture. UI thread.</summary>
        public static void Secret(View v)
        {
            if (v != null && !secret.TryGetValue(v, out _)) secret.Add(v, true);
        }

        public static string Export(System.Collections.Generic.IEnumerable<View> roots)
        {
            var sb = new StringBuilder("{\"w\":1920,\"h\":1080,\"kids\":[");
            bool first = true;
            foreach (var r in roots) { if (r == null || !r.Visibility) continue; if (!first) sb.Append(','); first = false; Node(sb, r); }
            return sb.Append("]}").ToString();
        }

        static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        static string F4(float v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>DALi's weight names (FontStyle "weight") as CSS numbers.</summary>
        static int Weight(string w)
        {
            switch ((w ?? "").ToLowerInvariant())
            {
                case "medium": return 500;
                case "semibold": case "demibold": return 600;
                case "bold": return 700;
                default: return 400;
            }
        }

        static int colorIndex = -2;

        /// <summary>The view's own colour when it tints its picture (white images tinted per use): "tint":[r,g,b].</summary>
        static void Tint(StringBuilder sb, View v)
        {
            if (colorIndex == -2) colorIndex = v.GetPropertyIndex("color");
            if (colorIndex < 0) return;
            using (var pv = v.GetProperty(colorIndex))
            using (var c = new Vector4())
            {
                if (pv == null || !pv.Get(c) || c.X > 0.999f && c.Y > 0.999f && c.Z > 0.999f) return;
                sb.Append(",\"tint\":[").Append(F(c.X)).Append(',').Append(F(c.Y)).Append(',').Append(F(c.Z)).Append(']');
            }
        }

        /// <summary>A gradient background visual: "grad":{"s":[x,y],"e":[x,y],"stops":[[offset,r,g,b,a]…]} (bounding box units).</summary>
        static void Gradient(StringBuilder sb, View v)
        {
            try
            {
                var map = v.Background;
                int type = -1;
                if (map == null || map.Find(Visual.Property.Type)?.Get(out type) != true || type != (int)Visual.Type.Gradient) return;
                var s = new Vector2(-0.5f, 0f);
                var e = new Vector2(0.5f, 0f);
                map.Find(GradientVisualProperty.StartPosition)?.Get(s);
                map.Find(GradientVisualProperty.EndPosition)?.Get(e);
                var offsets = new PropertyArray();
                var colors = new PropertyArray();
                map.Find(GradientVisualProperty.StopOffset)?.Get(offsets);
                map.Find(GradientVisualProperty.StopColor)?.Get(colors);
                sb.Append(",\"grad\":{\"s\":[").Append(F(s.X)).Append(',').Append(F(s.Y)).Append("],\"e\":[").Append(F(e.X)).Append(',').Append(F(e.Y)).Append("],\"stops\":[");
                for (uint i = 0; i < colors.Count(); i++)
                {
                    float o = colors.Count() > 1 ? i / (float)(colors.Count() - 1) : 0f;
                    if (i < offsets.Count()) offsets.GetElementAt(i).Get(out o);
                    var c = new Vector4();
                    colors.GetElementAt(i).Get(c);
                    if (i > 0) sb.Append(',');
                    sb.Append('[').Append(F(o)).Append(',').Append(F(c.X)).Append(',').Append(F(c.Y)).Append(',').Append(F(c.Z)).Append(',').Append(F(c.W)).Append(']');
                }
                sb.Append("]}");
            }
            catch { }
        }

        static readonly string[] SurfaceUniforms = { "uShape", "uArea", "uVeil", "uShade", "uShadeA", "uShadeC", "uStroke", "uStrokeC" };

        /// <summary>A glass shader surface (Ui/Glass.cs): its registered uniforms as "surf":{"uShape":[…],…}.</summary>
        static void Uniforms(StringBuilder sb, View v)
        {
            if (v.GetPropertyIndex("uShape") < 0) return;
            sb.Append(",\"surf\":{");
            bool first = true;
            foreach (var name in SurfaceUniforms)
            {
                int i = v.GetPropertyIndex(name);
                if (i < 0) continue;
                using (var pv = v.GetProperty(i))
                using (var c = new Vector4())
                {
                    if (pv == null || !pv.Get(c)) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append('"').Append(name).Append("\":[").Append(F(c.X)).Append(',').Append(F(c.Y)).Append(',').Append(F(c.Z)).Append(',').Append(F(c.W)).Append(']');
                }
            }
            sb.Append('}');
        }

        /// <summary>A picture whose renderer adds its colour to what is behind it (destination factor ONE): "blend":"add".</summary>
        static void Blend(StringBuilder sb, ImageView v)
        {
            try
            {
                if (v.RendererCount == 0) return;
                using (var r = v.GetRendererAt(0)) if (r.BlendFactorDestRgb == 1) sb.Append(",\"blend\":\"add\"");
            }
            catch { }
        }

        static void Node(StringBuilder sb, View v, bool hidden = false)
        {
            hidden = hidden || secret.TryGetValue(v, out _);
            string type = v is ImageView ? "img" : v is TextLabel ? "text" : "view";
            sb.Append("{\"t\":\"").Append(type).Append('"');
            sb.Append(",\"x\":").Append(F(v.PositionX)).Append(",\"y\":").Append(F(v.PositionY));
            sb.Append(",\"w\":").Append(F(v.SizeWidth)).Append(",\"h\":").Append(F(v.SizeHeight));
            var p = v.PivotPoint;
            sb.Append(",\"px\":").Append(F(p.X)).Append(",\"py\":").Append(F(p.Y));
            if (!v.PositionUsesPivotPoint) sb.Append(",\"tl\":true"); // placed by its top-left corner, scaled around the pivot
            var s = v.Scale;
            // Four decimals: a card's focus scale of 1.015 as 1.02 moved a 1632 px hero's edges by 4 px.
            sb.Append(",\"sx\":").Append(F4(s.X)).Append(",\"sy\":").Append(F4(s.Y));
            sb.Append(",\"a\":").Append(F(v.Opacity));
            if (v.ClippingMode != ClippingModeType.Disabled) sb.Append(",\"clip\":true");
            try
            {
                var axis = new Vector3(0, 0, 1);
                var ang = new Radian(0);
                if (v.Orientation.GetAxisAngle(axis, ang) && Math.Abs(ang.Value) > 0.0001f)
                    sb.Append(",\"rot\":").Append(F(ang.Value * 180f / (float)Math.PI * (axis.Z < 0 ? -1 : 1)));
            }
            catch { }
            var bg = v.BackgroundColor;
            if (bg != null && bg.A > 0) sb.Append(",\"bg\":[").Append(F(bg.R)).Append(',').Append(F(bg.G)).Append(',').Append(F(bg.B)).Append(',').Append(F(bg.A)).Append(']');
            else Gradient(sb, v);
            Tint(sb, v);
            Uniforms(sb, v);
            if (v is ImageView iv)
            {
                string url = iv.ResourceUrl;
                string mask = null;
                if (string.IsNullOrEmpty(url))
                {
                    try
                    {
                        var map = iv.Image;
                        map.Find(ImageVisualProperty.URL)?.Get(out url);
                        string m = null;
                        if (map.Find(ImageVisualProperty.AlphaMaskURL)?.Get(out m) == true) mask = m;
                        int fit = -1;
                        if (map.Find(ImageVisualProperty.FittingMode)?.Get(out fit) == true && fit == (int)FittingModeType.ScaleToFill) sb.Append(",\"fit\":\"cover\"");
                        // The size DALi decodes the file at (a large own weather picture costs only the card's size).
                        int dw = 0, dh = 0;
                        if (map.Find(ImageVisualProperty.DesiredWidth)?.Get(out dw) == true && map.Find(ImageVisualProperty.DesiredHeight)?.Get(out dh) == true)
                            sb.Append(",\"decode\":[").Append(dw).Append(',').Append(dh).Append(']');
                    }
                    catch { }
                }
                try
                {
                    var pa = iv.PixelArea;
                    if (pa != null && (pa.X != 0 || pa.Y != 0 || pa.Z != 1 || pa.W != 1))
                        sb.Append(",\"pa\":[").Append(F(pa.X)).Append(',').Append(F(pa.Y)).Append(',').Append(F(pa.Z)).Append(',').Append(F(pa.W)).Append(']');
                }
                catch { }
                sb.Append(",\"url\":").Append(Json.Quote(hidden ? "" : url ?? ""));
                Blend(sb, iv);
                if (mask != null) sb.Append(",\"mask\":").Append(Json.Quote(mask));
            }
            if (v is TextLabel tl)
            {
                var c = tl.TextColor;
                var text = hidden ? new string('•', Math.Min(8, (tl.Text ?? "").Length)) : tl.Text;
                sb.Append(",\"text\":").Append(Json.Quote(text)).Append(",\"size\":").Append(F(tl.PixelSize));
                sb.Append(",\"color\":[").Append(F(c.R)).Append(',').Append(F(c.G)).Append(',').Append(F(c.B)).Append(',').Append(F(c.A)).Append(']');
                string w = "";
                try { tl.FontStyle?.Find(0, "weight")?.Get(out w); } catch { }
                if (w == "bold") sb.Append(",\"bold\":true");
                int weight = Weight(w);
                if (weight != 400) sb.Append(",\"weight\":").Append(weight);
                sb.Append(",\"align\":\"").Append(tl.HorizontalAlignment.ToString()).Append('"');
                sb.Append(",\"valign\":\"").Append(tl.VerticalAlignment.ToString()).Append('"');
                if (tl.MultiLine) sb.Append(",\"multi\":true");
                if (tl.LineSpacing != 0) sb.Append(",\"ls\":").Append(F(tl.LineSpacing));
            }
            uint n = v.ChildCount;
            if (n > 0)
            {
                sb.Append(",\"kids\":[");
                for (uint i = 0; i < n; i++)
                {
                    if (i > 0) sb.Append(',');
                    var child = v.GetChildAt(i);
                    if (child != null && child.Visibility) Node(sb, child, hidden); else sb.Append("null");
                }
                sb.Append(']');
            }
            sb.Append('}');
        }
    }
}
