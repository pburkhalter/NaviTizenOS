using System;
using System.IO.Compression;
using Navi.Core.Api;

namespace Navi.Core.Theming
{
    /// <summary>
    /// A picture's display file with its rounded corners baked in (perf round 2026-12-05; the app's RoundPictures runs it on
    /// its workers): a decoded picture cropped to fill w × h at its side (box-halved while it is more than twice too large,
    /// then bilinear: DALi's BOX_THEN_LINEAR), the pixels outside the rounded rectangle transparent with the shapes' edge
    /// coverage, written as a PNG (the Sub filter, deflate at its fastest: a photo, not a drawing). Pure: any thread.
    /// </summary>
    public static class RoundedPicture
    {
        /// <summary>[px] ([pw] × [ph], RGBA 8888, straight alpha) as a [w] × [h] PNG with corners of [radius], keeping the side [align] of a wider picture.</summary>
        public static byte[] Draw(byte[] px, int pw, int ph, int w, int h, float radius, float align) => Encode(Rows(px, pw, ph, w, h, radius, align), w, h);

        /// <summary>The same as PNG rows (a filter byte, then RGBA per pixel), before the encoding.</summary>
        public static byte[] Rows(byte[] px, int pw, int ph, int w, int h, float radius, float align)
        {
            if (w <= 0 || h <= 0 || pw <= 0 || ph <= 0 || px == null || px.Length < pw * ph * 4) throw new ArgumentException("no picture");
            while (pw >= 2 * w && ph >= 2 * h && pw >= 4 && ph >= 4) (px, pw, ph) = Halve(px, pw, ph);
            double s = Math.Max((double)w / pw, (double)h / ph);
            double cw = w / s, ch = h / s;
            double x0 = (pw - cw) * Math.Max(0f, Math.Min(1f, align)), y0 = (ph - ch) / 2;
            int stride = 1 + 4 * w, last = pw > 1 ? 1 : 0;
            var rows = new byte[stride * h];
            var xi = new int[w];
            var xf = new int[w];
            for (int x = 0; x < w; x++)
            {
                double sx = Math.Max(0, Math.Min(pw - 1, x0 + (x + 0.5) / s - 0.5));
                xi[x] = Math.Min((int)sx, Math.Max(0, pw - 2));
                xf[x] = (int)((sx - xi[x]) * 256);
            }
            for (int y = 0; y < h; y++)
            {
                double sy = Math.Max(0, Math.Min(ph - 1, y0 + (y + 0.5) / s - 0.5));
                int yi = Math.Min((int)sy, Math.Max(0, ph - 2)), fy = (int)((sy - yi) * 256);
                int r0 = yi * pw * 4, r1 = Math.Min(yi + 1, ph - 1) * pw * 4;
                int o = y * stride + 1;
                for (int x = 0; x < w; x++)
                {
                    int a = r0 + xi[x] * 4, b = a + last * 4, c = r1 + xi[x] * 4, d = c + last * 4, fx = xf[x];
                    for (int k = 0; k < 4; k++)
                    {
                        int top = px[a + k] * (256 - fx) + px[b + k] * fx;
                        int bottom = px[c + k] * (256 - fx) + px[d + k] * fx;
                        rows[o + k] = (byte)((top * (256 - fy) + bottom * fy + 32768) >> 16);
                    }
                    o += 4;
                }
            }
            Corners(rows, w, h, radius);
            return rows;
        }

        /// <summary>[px] at half its size, each pixel the mean of four.</summary>
        static (byte[], int, int) Halve(byte[] px, int pw, int ph)
        {
            int w = pw / 2, h = ph / 2;
            var o = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int r0 = 2 * y * pw * 4, r1 = r0 + pw * 4, t = y * w * 4;
                for (int x = 0; x < w; x++)
                {
                    int a = r0 + 8 * x, c = r1 + 8 * x;
                    for (int i = 0; i < 4; i++) o[t + i] = (byte)((px[a + i] + px[a + 4 + i] + px[c + i] + px[c + 4 + i] + 2) >> 2);
                    t += 4;
                }
            }
            return (o, w, h);
        }

        /// <summary>The alpha of the pixels near the corners times the rounded rectangle's coverage (the app's shapes' rule).</summary>
        static void Corners(byte[] rows, int w, int h, float radius)
        {
            float r = Math.Min(radius, Math.Min(w, h) / 2f);
            if (r <= 0f) return;
            int band = (int)Math.Ceiling(r) + 1, stride = 1 + 4 * w;
            for (int y = 0; y < h; y++)
            {
                if (y >= band && y < h - band) continue;
                for (int x = 0; x < w; x++)
                {
                    if (x >= band && x < w - band) { x = w - band - 1; continue; }
                    float cover = Math.Max(0f, Math.Min(1f, 0.5f - Distance(x + 0.5f, y + 0.5f, w, h, r)));
                    if (cover >= 1f) continue;
                    int o = y * stride + 1 + 4 * x + 3;
                    rows[o] = (byte)(rows[o] * cover + 0.5f);
                }
            }
        }

        /// <summary>The signed distance of ([px], [py]) to a [w]×[h] rounded rectangle of corner [r] (negative inside).</summary>
        public static float Distance(float px, float py, float w, float h, float r)
        {
            r = Math.Min(r, Math.Min(w, h) / 2f);
            float qx = Math.Abs(px - w / 2f) - (w / 2f - r), qy = Math.Abs(py - h / 2f) - (h / 2f - r);
            float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f);
            return (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0f) - r;
        }

        /// <summary>Rows (filter byte 0) as a PNG: the Sub filter (right to left, each byte still sees its left neighbour), deflate at its fastest.</summary>
        static byte[] Encode(byte[] rows, int w, int h)
        {
            int stride = 1 + 4 * w;
            for (int y = 0; y < h; y++)
            {
                int o = y * stride;
                rows[o] = 1;
                for (int i = stride - 1; i > 4; i--) rows[o + i] = (byte)(rows[o + i] - rows[o + i - 4]);
            }
            return Png.Rgba8(w, h, rows, CompressionLevel.Fastest);
        }
    }
}
