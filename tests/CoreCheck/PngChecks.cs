using System.IO;
using System.Linq;
using Navi.Core.Api;
using static Check;

/// <summary>The PNG reader the subpages' glass in its 9-patch form uses (its written RGBA, the baked RGB copy with Paeth rows).</summary>
static class PngChecks
{
    static void Run()
    {
        // RGBA written by Png.Rgba8 (filter 0 rows) reads back unchanged.
        int w = 3, h = 2;
        var px = Enumerable.Range(0, w * h * 4).Select(i => (byte)(i * 37 % 256)).ToArray();
        var rows = new byte[(1 + 4 * w) * h];
        for (int y = 0; y < h; y++) System.Array.Copy(px, y * w * 4, rows, y * (1 + 4 * w) + 1, w * 4);
        var back = Png.Rgba(Png.Rgba8(w, h, rows), out int bw, out int bh);
        Eq(3, bw, "png: width");
        Eq(2, bh, "png: height");
        True(back != null && back.SequenceEqual(px), "png: RGBA round trip");
        // The dark gradient's blurred copy (RGB, Paeth rows, tools/assets area glass): 1/8 of its 1280×720, opaque.
        var copy = Png.Rgba(File.ReadAllBytes(Path.Combine(Check.Repo, "src/Navi/res/glass/dark.png")), out int cw, out int ch);
        Eq(160, cw, "png: glass copy width");
        Eq(90, ch, "png: glass copy height");
        True(copy != null && Enumerable.Range(0, cw * ch).All(i => copy[i * 4 + 3] == 255), "png: an RGB copy reads opaque");
        Eq(null, Png.Rgba(new byte[] { 1, 2, 3 }, out _, out _), "png: not a PNG");
    }
}
