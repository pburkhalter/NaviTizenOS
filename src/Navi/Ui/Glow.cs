using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Api;

namespace Navi
{
    /// <summary>
    /// Soft "neon" focus glow around a rounded card with its crisp rim (Android's Glow and GlassCard's focus border),
    /// baked once per (radius, spread, colour) on a worker with a real blur into a 9-patch PNG (<see cref="Shapes"/>), then
    /// drawn by DALi's n-patch visual. No runtime blur, and the slices fit inside the card's glow padding. Cards on screen
    /// bake theirs ahead of their first focus (<see cref="Prewarm"/>), so a focus step only shows a picture; a focus that
    /// comes before the bake finished gets its glow when it is there (<see cref="Get"/>), never a bake on the UI thread.
    /// Like Android (d6086e8) the glows the pages asked for are remembered (<see cref="Remember"/>, data/glows.json
    /// when Navi goes behind another app) and baked on a worker at the next start (<see cref="Warm"/>): the files stay in
    /// the cache folder across starts (<see cref="Shapes.Warm"/> finds them), the list brings them back where the cache
    /// was emptied (an update, the TV short of storage).
    /// </summary>
    static class Glow
    {
        /// <summary>Bumped when the drawing changes (the files stay in the cache folder across starts).</summary>
        const int Version = 1;
        /// <summary>Guarded by itself: the keys baked (this run) and the keys a worker bakes now.</summary>
        static readonly HashSet<string> baked = new HashSet<string>();
        static readonly HashSet<string> pending = new HashSet<string>();

        /// <summary>Edge of one corner slice: radius + spread.</summary>
        static int Slice(float radius, int spread) => (int)radius + spread;

        static string Key(float radius, int spread, uint color) => $"glow_{(int)radius}_{spread}_{color:x8}_v{Version}";

        /// <summary>The baked glow's file (baked now, on the calling thread, when nobody did yet).</summary>
        public static string File(float radius, int spread, uint color)
        {
            var key = Key(radius, spread, color);
            var path = Shapes.File(key + ".9.png", () => Bake(radius, spread, color));
            if (path != null) lock (baked) baked.Add(key); // (null: asked from memory only, Shapes.Get)
            return path;
        }

        /// <summary>
        /// The glow's file to [use]: at once when it is baked (this run or an earlier one), else baked on a worker first
        /// ([use] on the UI thread). The focus asks this: a bake there cost the UI thread 10–40 ms on the Q60R.
        /// </summary>
        public static void Get(float radius, int spread, uint color, Action<string> use)
        {
            Used(radius, spread, color);
            Shapes.Get(() => File(radius, spread, color), use);
        }

        /// <summary>Bakes the glow for a card shown now on a worker, before its first focus needs it.</summary>
        public static void Prewarm(float radius, int spread, uint color)
        {
            Used(radius, spread, color);
            var key = Key(radius, spread, color);
            lock (baked) { if (baked.Contains(key) || !pending.Add(key)) return; }
            Task.Run(() =>
            {
                try { File(radius, spread, color); }
                catch (Exception e) { Diag.Note("glow: " + e.Message); }
                finally { lock (baked) pending.Remove(key); }
            });
        }

        // ---- the glows the pages used (Android's Glow.remember / warm) --------------------------------------------------

        /// <summary>At most this many glows are kept (the pages use about a dozen).</summary>
        const int MaxKept = 48;
        const string FileName = "glows.json";
        /// <summary>The glows asked for in this run: radius, spread, colour (guarded by itself).</summary>
        static readonly List<(float radius, int spread, uint color)> used = new List<(float, int, uint)>();

        static void Used(float radius, int spread, uint color)
        {
            lock (used) if (used.Count < MaxKept && !used.Contains((radius, spread, color))) used.Add((radius, spread, color));
        }

        /// <summary>
        /// Navi goes behind another app: the glows the pages asked for in this run are kept in [dataDir]/glows.json
        /// (written on a worker), for <see cref="Warm"/> at the next start.
        /// </summary>
        public static void Remember(string dataDir)
        {
            List<(float radius, int spread, uint color)> specs;
            lock (used) specs = used.ToList();
            if (specs.Count == 0) return;
            Task.Run(() =>
            {
                var f = System.IO.Path.Combine(dataDir, FileName);
                try
                {
                    var all = specs.Select(s => (object)new List<object> { (double)s.radius, s.spread, (double)s.color }).ToList();
                    System.IO.File.WriteAllText(f, Navi.Core.Json.Write(all));
                }
                catch (Exception e) { Diag.Note("glow: not kept: " + e.Message); }
            });
        }

        /// <summary>
        /// At the start, on a worker (after <see cref="Shapes.Warm"/>): the glows the pages asked for last time, baked
        /// where their files are missing, so a cold start's first focus finds its glow.
        /// </summary>
        public static void Warm(string dataDir)
        {
            var list = Read(System.IO.Path.Combine(dataDir, FileName));
            int made = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (var o in list)
            {
                if (!(o is List<object> a) || a.Count < 3) continue;
                try
                {
                    float radius = Convert.ToSingle(a[0], System.Globalization.CultureInfo.InvariantCulture);
                    int spread = Convert.ToInt32(a[1], System.Globalization.CultureInfo.InvariantCulture);
                    uint color = Convert.ToUInt32(a[2], System.Globalization.CultureInfo.InvariantCulture);
                    Used(radius, spread, color);
                    File(radius, spread, color);
                    made++;
                }
                catch (Exception e) { Diag.Note("glow: " + e.Message); }
            }
            Diag.Note($"glow: {made} glows ready ahead in {watch.ElapsedMilliseconds} ms");
        }

        /// <summary>The kept glows' list (empty when there is none, or a file of before 2026-11-28, which kept one per theme).</summary>
        static List<object> Read(string file)
        {
            try { return System.IO.File.Exists(file) ? Navi.Core.Json.Parse(System.IO.File.ReadAllText(file)) as List<object> ?? new List<object>() : new List<object>(); }
            catch (Exception) { return new List<object>(); }
        }

        /// <summary>
        /// Like the owner's button template: brightest right at the rim, fading evenly outwards and into the glass. A wide
        /// soft layer and a tight hot layer, both centred on the card edge (no separate inner band), and the crisp rim
        /// (1.6 dp, white; for a warm glow its colour) inside the edge. Android's BlurMaskFilter radius b is a Gaussian of
        /// sigma 0.57735 b + 0.5 (Skia). Returns the 9-patch PNG: 1 px guides mark the middle two pixels as stretchable.
        /// </summary>
        internal static byte[] Bake(float radius, int spread, uint color)
        {
            int k = Slice(radius, spread), size = 2 * k + 2;
            var soft = Band(size, spread, radius, spread * 0.30f / 2f, 0f);
            Blur(soft, size, 0.57735f * spread * 0.42f + 0.5f);
            var hot = Band(size, spread, radius, spread * 0.10f / 2f, 0f);
            Blur(hot, size, 0.57735f * spread * 0.14f + 0.5f);
            float bw = 1.6f.Dp();
            var rim = Band(size, spread, radius, bw / 2f, -bw / 2f);
            uint rimColor = color == Colors.Glow ? Colors.FocusBorder : Colors.Alpha(color, 0xF0);
            float gr = ((color >> 16) & 255) / 255f, gg = ((color >> 8) & 255) / 255f, gb = (color & 255) / 255f;
            float rr = ((rimColor >> 16) & 255) / 255f, rg = ((rimColor >> 8) & 255) / 255f, rb = (rimColor & 255) / 255f, ra = (rimColor >> 24) / 255f;
            int w = size + 2, stride = 1 + 4 * w;
            var raw = new byte[stride * w];
            for (int y = 0; y < size; y++)
            {
                int row = (y + 1) * stride + 1 + 4;
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    float g1 = soft[i] * 150f / 255f, g2 = hot[i] * 230f / 255f;
                    float ga = g1 + g2 * (1f - g1);
                    float ta = rim[i] * ra;
                    float a = ta + ga * (1f - ta);
                    if (a <= 0f) continue;
                    float cr = (rr * ta + gr * ga * (1f - ta)) / a, cg = (rg * ta + gg * ga * (1f - ta)) / a, cb = (rb * ta + gb * ga * (1f - ta)) / a;
                    int o = row + 4 * x;
                    raw[o] = Byte(cr); raw[o + 1] = Byte(cg); raw[o + 2] = Byte(cb); raw[o + 3] = Byte(a);
                }
            }
            // The guides: the middle two columns and rows stretch (black, opaque), the rest is fixed.
            for (int j = 1 + k; j < 1 + k + 2; j++)
            {
                int top = 1 + 4 * j;
                raw[top + 3] = 255;
                int left = j * stride + 1;
                raw[left + 3] = 255;
            }
            return Png.Rgba8(w, w, raw);
        }

        static byte Byte(float v) => (byte)Math.Max(0, Math.Min(255, (int)(v * 255f + 0.5f)));

        /// <summary>
        /// Coverage (4 × 4 samples per pixel) of a band of half-width [hw] around the rounded rectangle [pad]…size − [pad]
        /// with corner [radius], its centre [offset] px from the edge (negative: inside).
        /// </summary>
        static float[] Band(int size, int pad, float radius, float hw, float offset)
        {
            var a = new float[size * size];
            float half = (size - 2 * pad) / 2f, c = size / 2f, r = Math.Min(radius, half);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int hit = 0;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                        {
                            float px = x + (sx + 0.5f) / 4f, py = y + (sy + 0.5f) / 4f;
                            float qx = Math.Abs(px - c) - (half - r), qy = Math.Abs(py - c) - (half - r);
                            float d = (float)Math.Sqrt(Math.Max(qx, 0f) * Math.Max(qx, 0f) + Math.Max(qy, 0f) * Math.Max(qy, 0f))
                                + Math.Min(Math.Max(qx, qy), 0f) - r;
                            if (Math.Abs(d - offset) <= hw) hit++;
                        }
                    a[y * size + x] = hit / 16f;
                }
            return a;
        }

        /// <summary>A separable Gaussian blur of [sigma] px over the square map [a] (nothing beyond its edges).</summary>
        static void Blur(float[] a, int size, float sigma)
        {
            int r = (int)Math.Ceiling(3 * sigma);
            var k = new float[2 * r + 1];
            float sum = 0;
            for (int i = -r; i <= r; i++) sum += k[i + r] = (float)Math.Exp(-(i * i) / (2 * sigma * sigma));
            for (int i = 0; i < k.Length; i++) k[i] /= sum;
            var tmp = new float[a.Length];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float s = 0;
                    for (int i = -r; i <= r; i++) { int xx = x + i; if (xx >= 0 && xx < size) s += a[y * size + xx] * k[i + r]; }
                    tmp[y * size + x] = s;
                }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float s = 0;
                    for (int i = -r; i <= r; i++) { int yy = y + i; if (yy >= 0 && yy < size) s += tmp[yy * size + x] * k[i + r]; }
                    a[y * size + x] = s;
                }
        }
    }
}
