using System;
using Navi.Core.Api;

namespace Navi.Core.Theming
{
    /// <summary>
    /// Fokus's background of an item (Android's ThemeArt.field of 1f2ae65; docs/designs.md → Fokus): the item's picture as
    /// a colour field — cropped to the screen's shape at 1/<see cref="Div"/> of the screen (80 × 45: Android decodes it at
    /// 1/8 of its third-of-the-screen bake), blurred there with three box passes of radius <see cref="Blur"/> (owner
    /// 2026-12-01: „sanfte Farbübergänge, nicht verpixelt“), laid at 230/255 over the design's gradient (top → bottom,
    /// diagonal) and darkened towards the edges by a radial veil of the design's bottom colour (lighter in light mode,
    /// Android 20098e2). The result is <see cref="OutW"/> × <see cref="OutH"/> px — a sixth of the screen, where Android
    /// bakes a third: DALi stretches it with linear filtering and the field has no detail left that this loses —,
    /// ordered-dithered against banding, as a PNG. Pure pixel work for a worker thread (CoreCheck runs it).
    /// </summary>
    public static class ColourField
    {
        /// <summary>The picture is reduced to 1/Div of a 1920 × 1080 screen (Android: 1/8 of a third → 80 × 45).</summary>
        public const int Div = 24;
        public const int FieldW = 1920 / Div, FieldH = 1080 / Div;
        /// <summary>The box blur's radius at <see cref="FieldW"/> (Android: FIELD_BLUR 9, three passes).</summary>
        public const int Blur = 9;
        /// <summary>The baked picture's size: four times the field (smooth for the veil's gradient, 230 KB as a texture).</summary>
        public const int OutW = 4 * FieldW, OutH = 4 * FieldH;
        /// <summary>The field's opacity over the gradient (Android: 230).</summary>
        const float FieldAlpha = 230f / 255f;

        /// <summary>
        /// The field of an RGBA picture [rgba] ([w] × [h], 4 bytes a pixel, premultiplied or straight: the pictures are opaque)
        /// for [th]: a PNG of <see cref="OutW"/> × <see cref="OutH"/>; without a picture (null) the gradient and the veil alone.
        /// </summary>
        public static byte[] Bake(Theme th, byte[] rgba, int w, int h)
        {
            float[] field = rgba != null && w > 0 && h > 0 ? Blurred(Crop(rgba, w, h)) : null;
            return Compose(th, field);
        }

        /// <summary>[rgba] cropped to the screen's shape (centred, like Android's cover crop) and averaged down to FieldW × FieldH (RGB floats).</summary>
        public static float[] Crop(byte[] rgba, int w, int h) => Average(rgba, w, h, FieldW, FieldH, crop: true);

        /// <summary>
        /// [rgba] averaged down to [tw] × [th] (RGB floats): [crop] the largest centred part of [tw]:[th]'s shape, else the whole
        /// picture squeezed (Android's setTargetSize without a crop).
        /// </summary>
        static float[] Average(byte[] rgba, int w, int h, int tw, int th, bool crop)
        {
            float sx = w / (float)tw, sy = h / (float)th;
            if (crop) sx = sy = Math.Min(sx, sy);
            float cw = tw * sx, ch = th * sy, x0 = (w - cw) / 2f, y0 = (h - ch) / 2f;
            var outp = new float[tw * th * 3];
            for (int fy = 0; fy < th; fy++)
            {
                int ya = (int)(y0 + fy * sy), yb = Math.Max(ya + 1, Math.Min(h, (int)(y0 + (fy + 1) * sy)));
                for (int fx = 0; fx < tw; fx++)
                {
                    int xa = (int)(x0 + fx * sx), xb = Math.Max(xa + 1, Math.Min(w, (int)(x0 + (fx + 1) * sx)));
                    float r = 0, g = 0, b = 0;
                    int n = 0;
                    for (int y = Math.Max(0, ya); y < Math.Min(h, yb); y++)
                        for (int x = Math.Max(0, xa); x < Math.Min(w, xb); x++)
                        {
                            int o = (y * w + x) * 4;
                            r += rgba[o]; g += rgba[o + 1]; b += rgba[o + 2];
                            n++;
                        }
                    int p = (fy * tw + fx) * 3;
                    if (n > 0) { outp[p] = r / n; outp[p + 1] = g / n; outp[p + 2] = b / n; }
                }
            }
            return outp;
        }

        /// <summary>Three box passes of radius <see cref="Blur"/> each way, the edges clamped (≈ a Gaussian).</summary>
        public static float[] Blurred(float[] f) => Blurred(f, FieldW, FieldH, Blur, 3);

        /// <summary>[passes] box passes of radius [r] each way over a [w] × [h] RGB float picture, the edges clamped.</summary>
        static float[] Blurred(float[] f, int w, int h, int r, int passes)
        {
            var tmp = new float[f.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                Box(f, tmp, w, h, 1, w, r);
                Box(tmp, f, h, w, w, 1, r);
            }
            return f;
        }

        /// <summary>A running box mean of radius [r] along [len] pixels [step] apart, for each of [lines] lines [lineStep] apart.</summary>
        static void Box(float[] src, float[] dst, int len, int lines, int step, int lineStep, int r)
        {
            float div = 2 * r + 1;
            for (int l = 0; l < lines; l++)
            {
                int start = l * lineStep;
                for (int c = 0; c < 3; c++)
                {
                    float sum = 0;
                    for (int i = -r; i <= r; i++) sum += src[(start + Clamp(i, len) * step) * 3 + c];
                    for (int i = 0; i < len; i++)
                    {
                        dst[(start + i * step) * 3 + c] = sum / div;
                        sum += src[(start + Clamp(i + r + 1, len) * step) * 3 + c] - src[(start + Clamp(i - r, len) * step) * 3 + c];
                    }
                }
            }
        }

        static int Clamp(int i, int len) => i < 0 ? 0 : i >= len ? len - 1 : i;

        // ---- Musik's cover field (Android's ThemeArt.COVER: Klar's Für dich and player) -------------------------------------

        /// <summary>The cover is decoded at CoverPx² (no lettering survives; Android's COVER_PX).</summary>
        public const int CoverPx = 24;
        /// <summary>The field's opacity over the upper half (Android's COVER_ALPHA), on the dark gradient (COVER_DARK_ALPHA) and its veil there.</summary>
        const float CoverAlpha = 0.5f, CoverDarkAlpha = 0.45f, CoverDarkVeil = 0.35f;

        /// <summary>
        /// Klar's cover field (Android's ThemeArt.COVER, owner 2026-11-29: Musik's Für dich and the player): the design's
        /// gradient ([dark]: the dark one, the player's), the cover [rgba] ([w] × [h]) squeezed to <see cref="CoverPx"/>²,
        /// softened there (two box passes of radius 2) and stretched over the canvas at 50 % (dark 45 %) over the upper
        /// half, back to the gradient at the bottom; on the dark gradient a veil of its top colour at 35 % over all. Without
        /// a picture (null) the gradient alone. A PNG of <see cref="OutW"/> × <see cref="OutH"/> (the field has no detail a
        /// larger bake would keep), dithered. Pure pixels for a worker thread (CoreCheck runs it).
        /// </summary>
        public static byte[] BakeCover(Theme th, byte[] rgba, int w, int h, bool dark)
        {
            float[] small = rgba != null && w > 0 && h > 0 ? Blurred(Average(rgba, w, h, CoverPx, CoverPx, crop: false), CoverPx, CoverPx, 2, 2) : null;
            uint top = dark ? th.DarkTop : th.Top, bottom = dark ? th.DarkBottom : th.Bottom;
            float alpha = dark ? CoverDarkAlpha : CoverAlpha, veil = dark ? CoverDarkVeil : 0f;
            int ow = OutW, oh = OutH, stride = 1 + 4 * ow;
            var raw = new byte[stride * oh];
            float tr = (top >> 16) & 255, tg = (top >> 8) & 255, tb = top & 255;
            float br = (bottom >> 16) & 255, bg = (bottom >> 8) & 255, bb = bottom & 255;
            float vr = (th.DarkTop >> 16) & 255, vg = (th.DarkTop >> 8) & 255, vb = th.DarkTop & 255;
            for (int y = 0; y < oh; y++)
            {
                int row = y * stride;
                raw[row] = 0; // filter: none
                float v = (y + 0.5f) / oh;
                // The field at its alpha over the upper half, fading back to the gradient at the bottom.
                float a = v <= 0.5f ? alpha : alpha * (1f - v) / 0.5f;
                for (int x = 0; x < ow; x++)
                {
                    float u = (x + 0.5f) / ow;
                    float t = (u + v) / 2f;
                    float r = tr + (br - tr) * t, g = tg + (bg - tg) * t, b = tb + (bb - tb) * t;
                    if (small != null)
                    {
                        float fx = u * CoverPx - 0.5f, fy = v * CoverPx - 0.5f;
                        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
                        float dx = fx - x0, dy = fy - y0;
                        int xa = Clamp(x0, CoverPx), xb = Clamp(x0 + 1, CoverPx), ya = Clamp(y0, CoverPx), yb = Clamp(y0 + 1, CoverPx);
                        for (int c = 0; c < 3; c++)
                        {
                            float p00 = small[(ya * CoverPx + xa) * 3 + c], p10 = small[(ya * CoverPx + xb) * 3 + c];
                            float p01 = small[(yb * CoverPx + xa) * 3 + c], p11 = small[(yb * CoverPx + xb) * 3 + c];
                            float p = (p00 * (1 - dx) + p10 * dx) * (1 - dy) + (p01 * (1 - dx) + p11 * dx) * dy;
                            if (c == 0) r += (p - r) * a; else if (c == 1) g += (p - g) * a; else b += (p - b) * a;
                        }
                    }
                    if (veil > 0) { r += (vr - r) * veil; g += (vg - g) * veil; b += (vb - b) * veil; }
                    float dither = (Bayer[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f - 0.5f;
                    int o = row + 1 + 4 * x;
                    raw[o] = Byte(r + dither); raw[o + 1] = Byte(g + dither); raw[o + 2] = Byte(b + dither); raw[o + 3] = 255;
                }
            }
            return Png.Rgba8(ow, oh, raw);
        }

        /// <summary>The veil's alphas at its centre, at 55 % and at its rim (Android: dark 8C/CC/F2, light 52/8C/CC).</summary>
        public static (float a0, float a1, float a2) Veil(Theme th) => th.Mode == Designs.Light
            ? (0x52 / 255f, 0x8C / 255f, 0xCC / 255f)
            : (0x8C / 255f, 0xCC / 255f, 0xF2 / 255f);

        /// <summary>The gradient, the field over it and the veil, dithered, as a PNG.</summary>
        static byte[] Compose(Theme th, float[] field)
        {
            int w = OutW, h = OutH, stride = 1 + 4 * w;
            var raw = new byte[stride * h];
            var (a0, a1, a2) = Veil(th);
            float tr = (th.Top >> 16) & 255, tg = (th.Top >> 8) & 255, tb = th.Top & 255;
            float br = (th.Bottom >> 16) & 255, bg = (th.Bottom >> 8) & 255, bb = th.Bottom & 255;
            float cx = w * 0.35f, cy = h * 0.4f, radius = w * 0.85f;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                raw[row] = 0; // filter: none
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    // The design's gradient from the top left to the bottom right corner in the canvas's own units.
                    float t = (u + v) / 2f;
                    float r = tr + (br - tr) * t, g = tg + (bg - tg) * t, b = tb + (bb - tb) * t;
                    if (field != null)
                    {
                        // The field stretched from its FieldW × FieldH (80 × 45; bilinear, pixel centres).
                        float fx = u * FieldW - 0.5f, fy = v * FieldH - 0.5f;
                        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
                        float dx = fx - x0, dy = fy - y0;
                        int xa = Clamp(x0, FieldW), xb = Clamp(x0 + 1, FieldW), ya = Clamp(y0, FieldH), yb = Clamp(y0 + 1, FieldH);
                        for (int c = 0; c < 3; c++)
                        {
                            float p00 = field[(ya * FieldW + xa) * 3 + c], p10 = field[(ya * FieldW + xb) * 3 + c];
                            float p01 = field[(yb * FieldW + xa) * 3 + c], p11 = field[(yb * FieldW + xb) * 3 + c];
                            float p = (p00 * (1 - dx) + p10 * dx) * (1 - dy) + (p01 * (1 - dx) + p11 * dx) * dy;
                            if (c == 0) r += (p - r) * FieldAlpha; else if (c == 1) g += (p - g) * FieldAlpha; else b += (p - b) * FieldAlpha;
                        }
                    }
                    // The veil: lighter where the content sits (upper left third), the bottom colour at the edges.
                    float d = (float)Math.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) / radius;
                    float a = d <= 0.55f ? a0 + (a1 - a0) * d / 0.55f : d >= 1f ? a2 : a1 + (a2 - a1) * (d - 0.55f) / 0.45f;
                    r += (br - r) * a; g += (bg - g) * a; b += (bb - b) * a;
                    // Ordered dither (4 × 4 Bayer) against bands in the dark gradient after the stretch.
                    float dither = (Bayer[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f - 0.5f;
                    int o = row + 1 + 4 * x;
                    raw[o] = Byte(r + dither); raw[o + 1] = Byte(g + dither); raw[o + 2] = Byte(b + dither); raw[o + 3] = 255;
                }
            }
            return Png.Rgba8(w, h, raw);
        }

        static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        static byte Byte(float v) => (byte)(v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f));
    }
}
