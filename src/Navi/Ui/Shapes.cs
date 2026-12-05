using System;
using System.Collections.Generic;
using System.IO;
using Navi.Core.Api;

namespace Navi
{
    /// <summary>
    /// Rounded shapes as pictures, baked on the CPU and kept in the cache folder (API 5 has no CornerRadius): the focus
    /// glows (<see cref="Glow"/>) and the pieces of the glass's 9-patch form (<see cref="Surface"/> when the shader is
    /// off, <see cref="Glass.UseShader"/>): a filled rounded rectangle and a ring as white 9-patches (the view's colour
    /// tints them), a picture's alpha mask, a shade at the surface's size. One file per shape, made once (also across
    /// starts), named by what it shows; the developer server may hand them to tools/shot.py. Any thread.
    /// </summary>
    static class Shapes
    {
        /// <summary>Bumped when a drawing changes (the files stay in the cache folder across starts).</summary>
        const int Version = 1;
        static readonly Dictionary<string, string> made = new Dictionary<string, string>();
        static string dir;

        static string Dir
        {
            get
            {
                if (dir != null) return dir;
                var d = Path.Combine(Tizen.Applications.Application.Current.DirectoryInfo.Cache, "shapes");
                Directory.CreateDirectory(d);
                return dir = d;
            }
        }

        /// <summary>
        /// The shapes earlier runs made, known in memory from one listing of the cache folder (at the start, on a worker):
        /// a shape's first use in this run (the glass's fills and rims per radius, masks, glows) then asks no disk on the
        /// UI thread. Only a shape never made before is still baked where it is first asked.
        /// </summary>
        public static void Warm()
        {
            try
            {
                foreach (var path in Directory.GetFiles(Dir))
                {
                    var name = Path.GetFileName(path);
                    if (name.EndsWith(".tmp", StringComparison.Ordinal)) continue;
                    LocalServer.Files[Path.GetFullPath(path)] = true; // tools/shot.py draws it from the developer server
                    lock (made) if (!made.ContainsKey(name)) made[name] = path;
                }
            }
            catch (Exception e) { Diag.Note("shapes: " + e.Message); }
        }

        /// <summary>Set while <see cref="Get"/> asks without touching the disk: a shape not made in this run is then null.</summary>
        [ThreadStatic] static bool memoryOnly;

        /// <summary>
        /// The shape [make] names (one of the functions here, or a wrapper of one): to [use] at once when it was made in this
        /// run, else looked up on disk — and baked when missing — on a worker and handed to [use] on the UI thread. For the
        /// UI thread's binds (a picture's mask and placeholder at its first data): its first use in a process cost a disk
        /// check, its first use ever a bake of 10–50 ms on the Q60R.
        /// </summary>
        public static void Get(Func<string> make, Action<string> use)
        {
            string now;
            memoryOnly = true;
            try { now = make(); }
            finally { memoryOnly = false; }
            if (now != null) { use(now); return; }
            System.Threading.Tasks.Task.Run(() =>
            {
                string f = null;
                try { f = make(); }
                catch (Exception e) { Diag.Note("shapes: " + e.Message); }
                // Through the pictures' hand-out: a burst of first bakes (a page's placeholders and masks) spreads over frames.
                if (f != null) Ui.Post(() => Pictures.HandOut(() => use(f)));
            });
        }

        /// <summary>The file [name] (a 9-patch ends in .9.png), baked by [bake] when it does not exist yet.</summary>
        public static string File(string name, Func<byte[]> bake)
        {
            lock (made) if (made.TryGetValue(name, out var f)) return f;
            if (memoryOnly) return null;
            var path = Path.Combine(Dir, name);
            if (!System.IO.File.Exists(path))
            {
                var tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
                System.IO.File.WriteAllBytes(tmp, bake());
                try { if (System.IO.File.Exists(path)) System.IO.File.Delete(tmp); else System.IO.File.Move(tmp, path); }
                catch (IOException) { try { System.IO.File.Delete(tmp); } catch (IOException) { } }
            }
            LocalServer.Files[Path.GetFullPath(path)] = true; // tools/shot.py draws it from the developer server
            lock (made) made[name] = path;
            return path;
        }

        /// <summary>A white rounded rectangle of corner [radius] px as a 9-patch (the middle two pixels stretch).</summary>
        public static string Fill(float radius) =>
            File($"fill_{R(radius)}_v{Version}.9.png", () => NinePatch(radius, (d, _) => Cover(d)));

        /// <summary>
        /// Android's idle rim as a 9-patch: a 1 dp white line inside the edge, 2E at the top to 0F in the middle (the
        /// stretched rows) and 08 at the bottom (the shader runs the gradient over the whole height).
        /// </summary>
        public static string Rim(float radius) =>
            File($"rim_{R(radius)}_v{Version}.9.png", () => NinePatch(radius, (d, t) =>
                Band(d, 1f.Dp()) * (t < 0.5f ? Lerp(0.180f, 0.0588f, t * 2f) : Lerp(0.0588f, 0.0314f, t * 2f - 1f))));

        /// <summary>
        /// Android's sheen over a [w]×[h] surface of corner [radius]: white, 14 at the top, 05 at 45 %, none from 80 %
        /// (half size past 512 px).
        /// </summary>
        public static string Sheen(int w, int h, float radius)
        {
            float s = Math.Max(w, h) > 512 ? 0.5f : 1f;
            int mw = Math.Max(1, (int)(w * s)), mh = Math.Max(1, (int)(h * s));
            return File($"sheen_{mw}x{mh}_{R(radius * s)}_v{Version}.png", () => Raster(mw, mh, radius * s, (x, y, d) =>
            {
                float v = (y + 0.5f) / mh;
                float a = v < 0.45f ? Lerp(0.0784f, 0.0196f, v / 0.45f) : Lerp(0.0196f, 0f, (v - 0.45f) / 0.35f);
                return (0xFFFFFF, a * Cover(d));
            }));
        }

        /// <summary>A white line of [width] px just inside a rounded rectangle's edge, as a 9-patch.</summary>
        public static string Ring(float radius, float width) =>
            File($"ring_{R(radius)}_{R(width)}_v{Version}.9.png", () => NinePatch(radius, (d, _) => Band(d, width)));

        /// <summary>
        /// White outside a rounded rectangle of corner [radius], clear inside, as a 9-patch: tinted with a dim and laid over
        /// a card, it dims only the page around the card's corners (the options sheet's lit card).
        /// </summary>
        public static string Hole(float radius) =>
            File($"hole_{R(radius)}_v{Version}.9.png", () => NinePatch(radius, (d, _) => 1f - Cover(d)));

        /// <summary>A picture's alpha mask: white inside a [w]×[h] rounded rectangle (half size past 512 px; DALi scales it).</summary>
        public static string Mask(int w, int h, float radius)
        {
            float s = Math.Max(w, h) > 512 ? 0.5f : 1f;
            int mw = Math.Max(1, (int)(w * s)), mh = Math.Max(1, (int)(h * s));
            return File($"mask_{mw}x{mh}_{R(radius * s)}_v{Version}.png", () => Raster(mw, mh, radius * s, (x, y, d) => (0xFFFFFF, Cover(d))));
        }

        /// <summary>
        /// The width picture [file] (iw × ih) has decoded at height [h] when it is wider than [w] × [h], else [w] (the window
        /// of <see cref="Window"/> is then the whole picture).
        /// </summary>
        public static int WindowWidth(int iw, int ih, int w, int h) => iw <= 0 || ih <= 0 ? w : Math.Max(w, (int)Math.Round((double)h * iw / ih));

        /// <summary>
        /// Where the [w]-wide window into picture [file] decoded at height [h] starts (px from its left edge): [alignX] of the
        /// room (0 its left edge, 0.5 its middle, 1 its right edge).
        /// </summary>
        public static int WindowX(int fw, int w, float alignX) => (int)Math.Round((fw - w) * Clamp(alignX));

        /// <summary>
        /// The alpha mask that shows a [w] × [h] window of corner [radius] in picture [file] decoded at height [h] with its
        /// whole width (<see cref="WindowWidth"/>; Android 946da06: a narrow stage keeps the side its summary names, the
        /// console art its right): DALi decodes the picture whole, masks it with this and shows the window through
        /// ImageView.PixelArea, so the rounded corners are the window's. The picture's size comes from its header (read on
        /// the worker; in the UI thread's memory-only pass only when known). A picture not wider: the plain mask.
        /// </summary>
        public static string Window(string file, int w, int h, float radius, float alignX)
        {
            var (iw, ih) = memoryOnly ? ImageHeader.Cached(file) : ImageHeader.Size(file);
            if (memoryOnly && iw <= 0) return null;
            int fw = WindowWidth(iw, ih, w, h);
            if (fw <= w) return Mask(w, h, radius);
            float s = Math.Max(fw, h) > 512 ? 0.5f : 1f;
            int mw = Math.Max(1, (int)(fw * s)), mh = Math.Max(1, (int)(h * s));
            float x0 = WindowX(fw, w, alignX) * s, ww = w * s, rr = radius * s;
            return File($"window_{mw}x{mh}_{R(x0)}_{R(ww)}_{R(rr)}_v{Version}.png",
                () => Raster(mw, mh, 0f, (x, y, d) => (0xFFFFFF, Cover(Distance(x + 0.5f - x0, y + 0.5f, ww, mh, rr)))));
        }

        /// <summary>
        /// A [w]×[h] surface of corner [radius] painted by [argb] (from the fractions u, v of its width and height), half
        /// size past 512 px, kept as [name].
        /// </summary>
        public static string Painted(string name, int w, int h, float radius, Func<float, float, uint> argb)
        {
            float s = Math.Max(w, h) > 512 ? 0.5f : 1f;
            int mw = Math.Max(1, (int)(w * s)), mh = Math.Max(1, (int)(h * s));
            return File(PaintedName(name, w, h, radius), () => Raster(mw, mh, radius * s, (x, y, d) =>
            {
                uint c = argb((x + 0.5f) / mw, (y + 0.5f) / mh);
                return (c & 0xFFFFFF, (c >> 24) / 255f * Cover(d));
            }));
        }

        /// <summary>The file name <see cref="Painted"/> keeps a surface under.</summary>
        static string PaintedName(string name, int w, int h, float radius)
        {
            float s = Math.Max(w, h) > 512 ? 0.5f : 1f;
            int mw = Math.Max(1, (int)(w * s)), mh = Math.Max(1, (int)(h * s));
            return $"{name}_{mw}x{mh}_{R(radius * s)}_v{Version}.png";
        }

        /// <summary>The file of a <see cref="Painted"/> surface made in this run, or null (memory only: no disk, no baking).</summary>
        public static string PaintedMade(string name, int w, int h, float radius)
        {
            lock (made) return made.TryGetValue(PaintedName(name, w, h, radius), out var f) ? f : null;
        }

        static string R(float v) => ((int)Math.Round(v * 10)).ToString();
        static float Clamp(float v) => Math.Max(0f, Math.Min(1f, v));
        static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t);

        /// <summary>Coverage of a pixel whose centre lies [d] px from the edge (negative inside), as the shader has it.</summary>
        static float Cover(float d) => Clamp(0.5f - d);

        /// <summary>Coverage of a line of [width] px just inside the edge.</summary>
        static float Band(float d, float width) => Clamp(width / 2f + 0.5f - Math.Abs(d + width / 2f));

        /// <summary>The signed distance of ([px], [py]) to a [w]×[h] rounded rectangle of corner [r] (negative inside).</summary>
        static float Distance(float px, float py, float w, float h, float r)
        {
            r = Math.Min(r, Math.Min(w, h) / 2f);
            float qx = Math.Abs(px - w / 2f) - (w / 2f - r), qy = Math.Abs(py - h / 2f) - (h / 2f - r);
            float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f);
            return (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0f) - r;
        }

        /// <summary>
        /// A white 9-patch of corner [radius]: [alpha] of the edge distance and the row's place (0 top, 0.5 the stretched
        /// middle, 1 bottom) per pixel; the middle two pixels stretch.
        /// </summary>
        static byte[] NinePatch(float radius, Func<float, float, float> alpha)
        {
            int k = (int)Math.Ceiling(radius) + 1, size = 2 * k + 2, w = size + 2, stride = 1 + 4 * w;
            var raw = new byte[stride * w];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float t = y < k ? 0.5f * (y + 0.5f) / k : y >= k + 2 ? 0.5f + 0.5f * (y - k - 2 + 0.5f) / k : 0.5f;
                    float a = alpha(Distance(x + 0.5f, y + 0.5f, size, size, radius), t);
                    int o = (y + 1) * stride + 1 + 4 * (x + 1);
                    raw[o] = raw[o + 1] = raw[o + 2] = 255;
                    raw[o + 3] = (byte)(a * 255 + 0.5f);
                }
            for (int j = 1 + k; j < 1 + k + 2; j++) { raw[1 + 4 * j + 3] = 255; raw[j * stride + 1 + 3] = 255; } // the guides
            return Png.Rgba8(w, w, raw);
        }

        /// <summary>A [w]×[h] picture: per pixel a colour and an alpha from its position and edge distance.</summary>
        static byte[] Raster(int w, int h, float radius, Func<int, int, float, (uint rgb, float a)> pixel)
        {
            int stride = 1 + 4 * w;
            var raw = new byte[stride * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var (rgb, a) = pixel(x, y, Distance(x + 0.5f, y + 0.5f, w, h, radius));
                    int o = y * stride + 1 + 4 * x;
                    raw[o] = (byte)(rgb >> 16); raw[o + 1] = (byte)(rgb >> 8); raw[o + 2] = (byte)rgb;
                    raw[o + 3] = (byte)(Clamp(a) * 255 + 0.5f);
                }
            return Png.Rgba8(w, h, raw);
        }
    }
}
