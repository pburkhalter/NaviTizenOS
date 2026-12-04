using System;
using System.Collections.Generic;
using System.IO;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Theming;
using static Check;

/// <summary>
/// Fokus's colour field of an item (Android's ThemeArt.field, 1f2ae65's sizes): the bake's size, the picture's colours
/// where it was, blurred (no hard edge left), the veil darker at the edges than where the content sits, light mode's veil
/// lighter, and the gradient alone without a picture. The Tizen side's threads and cache are FocusField's (the preview).
/// </summary>
static class ColourFieldChecks
{
    static Theme Focus(string mode) => new Theme((Dictionary<string, object>)Json.Parse(File.ReadAllText(
        Path.Combine(ThemeDir, "focus", "design.json"))), 1920, Designs.Focus, mode);

    static string ThemeDir => Path.Combine(Repo, "src", "Navi", "res", "designs");

    /// <summary>A picture: its left half red, its right half blue ([w] × [h], RGBA).</summary>
    static byte[] Halves(int w, int h)
    {
        var b = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                if (x < w / 2) b[o] = 230; else b[o + 2] = 230;
                b[o + 3] = 255;
            }
        return b;
    }

    static (int r, int g, int b) At(byte[] rgba, int w, int x, int y)
    {
        int o = (y * w + x) * 4;
        return (rgba[o], rgba[o + 1], rgba[o + 2]);
    }

    public static void Run()
    {
        var dark = Focus(Designs.Dark);
        var png = ColourField.Bake(dark, Halves(640, 480), 640, 480);
        var px = Png.Rgba(png, out int w, out int h);
        Eq(ColourField.OutW + "x" + ColourField.OutH, w + "x" + h, "field: its size");
        Eq("80x45", ColourField.FieldW + "x" + ColourField.FieldH, "field: the picture at Android's 80 × 45");
        var left = At(px, w, w / 4, h / 2);
        var right = At(px, w, 3 * w / 4, h / 2);
        True(left.r > left.b, $"field: red where the picture was red ({left})");
        True(right.b > right.r, $"field: blue where it was blue ({right})");
        // Blurred: across the middle the colour runs over many pixels, no step between two neighbours.
        int maxStep = 0;
        for (int x = 1; x < w; x++) maxStep = Math.Max(maxStep, Math.Abs(At(px, w, x, h / 2).r - At(px, w, x - 1, h / 2).r));
        True(maxStep <= 4, $"field: soft, no hard edge (largest step {maxStep})");
        // The veil: lighter at its centre (upper left third) than in the corners.
        int Lum((int r, int g, int b) c) => c.r + c.g + c.b;
        int centre = Lum(At(px, w, (int)(w * 0.35f), (int)(h * 0.4f)));
        int corner = Lum(At(px, w, w - 1, h - 1));
        True(centre > corner, $"field: the veil darkens the edges ({centre} > {corner})");
        // Light mode's veil is lighter (Android 20098e2): the field shows as much as in dark mode.
        var (d0, _, d2) = ColourField.Veil(dark);
        var (l0, _, l2) = ColourField.Veil(Focus(Designs.Light));
        True(l0 < d0 && l2 < d2, "field: light mode's veil lighter");
        // Without a picture: the design's gradient and the veil, opaque.
        var plain = Png.Rgba(ColourField.Bake(dark, null, 0, 0), out int pw, out int ph);
        Eq(w + "x" + h, pw + "x" + ph, "field: without a picture the same size");
        var p = At(plain, pw, pw / 2, ph / 2);
        True(Math.Abs(p.r - p.b) < 12, $"field: without a picture the neutral gradient ({p})");
        Eq(255, (int)plain[3], "field: opaque");
        Cover();
    }

    static Theme Clear() => new Theme((Dictionary<string, object>)Json.Parse(File.ReadAllText(
        Path.Combine(ThemeDir, "clear", "design.json"))), 1920, Designs.Clear, "");

    /// <summary>
    /// Klar's cover field (Android's ThemeArt.COVER): the cover's colours over the upper half, the gradient alone at the
    /// bottom, soft; on the dark gradient darker than on the light one; without a cover the gradient.
    /// </summary>
    static void Cover()
    {
        var th = Clear();
        var png = ColourField.BakeCover(th, Halves(300, 300), 300, 300, dark: false);
        var px = Png.Rgba(png, out int w, out int h);
        Eq(ColourField.OutW + "x" + ColourField.OutH, w + "x" + h, "cover field: its size");
        var plain = Png.Rgba(ColourField.BakeCover(th, null, 0, 0, dark: false), out _, out _);
        var left = At(px, w, w / 8, h / 4);
        var right = At(px, w, w - w / 8, h / 4);
        True(left.r - left.b > right.r - right.b + 40, $"cover field: red at the left, blue at the right over the upper half ({left} / {right})");
        // At the bottom the field is gone: the gradient alone (within the dither).
        var bottom = At(px, w, w / 8, h - 1);
        var bare = At(plain, w, w / 8, h - 1);
        True(Math.Abs(bottom.r - bare.r) <= 3 && Math.Abs(bottom.b - bare.b) <= 3, $"cover field: the gradient at the bottom ({bottom} ~ {bare})");
        int maxStep = 0;
        for (int x = 1; x < w; x++) maxStep = Math.Max(maxStep, Math.Abs(At(px, w, x, h / 4).r - At(px, w, x - 1, h / 4).r));
        True(maxStep <= 4, $"cover field: soft, no hard edge (largest step {maxStep})");
        int Lum((int r, int g, int b) c) => c.r + c.g + c.b;
        var dark = Png.Rgba(ColourField.BakeCover(th, Halves(300, 300), 300, 300, dark: true), out _, out _);
        True(Lum(At(dark, w, w / 2, h / 2)) < Lum(At(px, w, w / 2, h / 2)), "cover field: the player's on the dark gradient is darker");
    }
}
