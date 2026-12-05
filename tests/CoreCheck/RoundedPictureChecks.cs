using Navi.Core.Api;
using Navi.Core.Theming;
using static Check;

/// <summary>
/// A picture with its corners baked in (perf round 2026-12-05, the app's RoundPictures): exactly the asked size, the
/// corners transparent and the middle opaque, the crop's side (alignX) kept, a picture more than twice too large
/// box-halved first, and a PNG the decoder reads back the same.
/// </summary>
static class RoundedPictureChecks
{
    /// <summary>A [w] × [h] picture: its left third red, its middle third green, its right third blue (opaque).</summary>
    static byte[] Thirds(int w, int h)
    {
        var b = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                b[o + (x < w / 3 ? 0 : x < 2 * w / 3 ? 1 : 2)] = 240;
                b[o + 3] = 255;
            }
        return b;
    }

    static byte Px(byte[] rgba, int w, int x, int y, int k) => rgba[(y * w + x) * 4 + k];

    public static void Run()
    {
        // A 900 × 300 picture into 200 × 200 with corners of 20: the middle (green) in the middle.
        var png = RoundedPicture.Draw(Thirds(900, 300), 900, 300, 200, 200, 20f, 0.5f);
        var back = Png.Rgba(png, out int w, out int h);
        True(back != null && w == 200 && h == 200, "rounded: a PNG of the asked size");
        True(Px(back, w, 0, 0, 3) == 0 && Px(back, w, 199, 0, 3) == 0 && Px(back, w, 0, 199, 3) == 0 && Px(back, w, 199, 199, 3) == 0, "rounded: corners transparent");
        True(Px(back, w, 100, 100, 3) == 255 && Px(back, w, 0, 100, 3) == 255 && Px(back, w, 100, 0, 3) == 255, "rounded: middle and edges' middles opaque");
        True(Px(back, w, 5, 6, 3) > 0 && Px(back, w, 5, 6, 3) < 255, "rounded: the corner's edge soft");
        True(Px(back, w, 100, 100, 1) > 200 && Px(back, w, 100, 100, 0) < 40, "rounded: centred crop shows the middle");
        // alignX 1: the right side (blue) stays; 0: the left (red).
        var right = Png.Rgba(RoundedPicture.Draw(Thirds(900, 300), 900, 300, 200, 200, 20f, 1f), out _, out _);
        var left = Png.Rgba(RoundedPicture.Draw(Thirds(900, 300), 900, 300, 200, 200, 20f, 0f), out _, out _);
        True(Px(right, 200, 100, 100, 2) > 200, "rounded: align 1 keeps the right side");
        True(Px(left, 200, 100, 100, 0) > 200, "rounded: align 0 keeps the left side");
        // Much larger: halved first, the result still the asked size; a radius larger than half the side is a circle.
        var big = Png.Rgba(RoundedPicture.Draw(Thirds(1600, 1600), 1600, 1600, 120, 120, 500f, 0.5f), out int bw, out int bh);
        True(bw == 120 && bh == 120, "rounded: a large picture to the asked size");
        True(Px(big, 120, 60, 1, 3) > 100 && Px(big, 120, 10, 10, 3) == 0, "rounded: radius past half the side is a circle");
        // No corners: every pixel opaque.
        var square = Png.Rgba(RoundedPicture.Draw(Thirds(30, 30), 30, 30, 30, 30, 0f, 0.5f), out _, out _);
        True(Px(square, 30, 0, 0, 3) == 255, "rounded: radius 0 keeps the corners");
        True(Refuses(() => RoundedPicture.Draw(new byte[3], 1, 1, 10, 10, 2f, 0.5f)), "rounded: no picture throws");
    }

    static bool Refuses(System.Action a)
    {
        try { a(); return false; }
        catch (System.ArgumentException) { return true; }
    }
}
