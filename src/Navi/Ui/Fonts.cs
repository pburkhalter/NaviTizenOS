using System;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// Android's fonts: Roboto, shipped in res/fonts (googlefonts/roboto-3-classic v3.016, the Android build's static
    /// Regular, Medium and Bold; OFL-1.1, res/fonts/OFL.txt) and added to DALi's font client once at start, so texts
    /// measure like the Android app instead of in the TV's own font. Android draws the variable Roboto, so its 600
    /// (semibold) exists there; the release has no static SemiBold, so <see cref="SemiBold"/> is Bold here (what DALi's
    /// fontconfig would pick for 600 anyway, and what the preview then measures).
    /// </summary>
    static class Fonts
    {
        public const string Family = "Roboto";

        /// <summary>A weight as DALi names it in a label's FontStyle ("weight": "medium"); the map is made once.</summary>
        public sealed class Face
        {
            public readonly string Weight;
            PropertyMap style;

            internal Face(string weight) { Weight = weight; }

            internal PropertyMap Style
            {
                get
                {
                    if (style != null) return style;
                    var m = new PropertyMap();
                    m.Add("weight", new PropertyValue(Weight));
                    return style = m;
                }
            }
        }

        public static readonly Face Regular = new Face("regular");
        public static readonly Face Medium = new Face("medium");
        public static readonly Face SemiBold = new Face("bold");
        public static readonly Face Bold = new Face("bold");

        /// <summary>Whether DALi took res/fonts (false: the TV's font draws every label).</summary>
        public static bool Loaded { get; private set; }

        /// <summary>Adds res/fonts to DALi's font client: before the first label (App.Start).</summary>
        public static void Init()
        {
            try
            {
                Loaded = FontClient.Instance.AddCustomFontDirectory(Ui.Res("fonts"));
                Diag.Note("fonts: " + (Loaded ? "Roboto from res/fonts" : "res/fonts not taken, the TV's font"));
            }
            catch (Exception e) { Diag.Note("fonts: " + e.Message); }
        }

        /// <summary>Sets Roboto in [face] on [t] (the family once, the style map shared: DALi copies it).</summary>
        public static void Apply(TextLabel t, Face face)
        {
            t.FontFamily = Family;
            t.FontStyle = face.Style;
        }

        // Roboto's hhea (all shipped weights): 2048 units per em, ascender 1900, descender −500, and DALi puts a label's
        // first baseline at its top + the line's ascender. The scaled metrics are rounded differently by the TV's FreeType
        // than spike S3's formula assumed (the Q60R, 2026-11-27: a 24 px line is 29 px, not 28 — labels sized by the
        // formula were one pixel short and DALi showed „…“ instead of their text). So the line height is measured once
        // per size from DALi itself (a label's natural height), and the formula only stands in when that fails.

        static readonly System.Collections.Generic.Dictionary<int, float> measured = new System.Collections.Generic.Dictionary<int, float>();

        static float FormulaAscent(float px) => (float)Math.Round(1900f / 2048f * px, MidpointRounding.AwayFromZero);

        /// <summary>Pixels from the baseline to a line's bottom at [px].</summary>
        public static float Descent(float px) => (float)Math.Round(500f / 2048f * px, MidpointRounding.AwayFromZero);

        /// <summary>A single line's height at [px] as DALi lays it out (measured once per size, UI thread).</summary>
        public static float LineHeight(float px)
        {
            int key = (int)Math.Round(px * 100);
            if (measured.TryGetValue(key, out var h)) return h;
            h = FormulaAscent(px) + Descent(px);
            try
            {
                using (var t = new TextLabel("Hg") { PixelSize = px, MultiLine = false })
                {
                    Apply(t, Regular);
                    var n = t.NaturalSize2D;
                    if (n != null && n.Height > 0) h = n.Height;
                }
            }
            catch (Exception e) { Diag.Note("fonts: line height " + px + " px not measured: " + e.Message); }
            measured[key] = h;
            if (measured.Count <= 3 || h != FormulaAscent(px) + Descent(px)) Diag.Note("fonts: line " + px + " px = " + h + " px");
            return h;
        }

        /// <summary>Pixels from a line's top to its baseline at [px] (the measured line less the descent).</summary>
        public static float Ascent(float px) => LineHeight(px) - Descent(px);

        /// <summary>
        /// The top of a single-line label whose baseline is at [baseline] (Android's drawText y), in whole pixels: S3's
        /// formula round(baseline) − A(px) (a fractional position blurs DALi's text texture).
        /// </summary>
        public static float Top(float baseline, float px) => (float)Math.Round(baseline, MidpointRounding.AwayFromZero) - Ascent(px);

        /// <summary>The top of a single-line label centred on [cy] like Android's cy − (ascent + descent) / 2 baseline.</summary>
        public static float CenteredTop(float cy, float px) => Top(cy + (Ascent(px) - Descent(px)) / 2f, px);
    }

    /// <summary>
    /// Android's label(): a single-line text in Roboto at [sizeSp] (× 2 = PixelSize), ellipsized at its width, placed by
    /// its top-left corner.
    /// </summary>
    static class Labels
    {
        public static TextLabel Label(string text, float sizeSp, Fonts.Face face = null, uint color = Colors.Text)
        {
            var t = new TextLabel(text ?? "")
            {
                PixelSize = sizeSp.Sp(),
                TextColor = Colors.C(color),
                MultiLine = false,
                Ellipsis = true,
            };
            Ui.TopLeftPlaced(t);
            Fonts.Apply(t, face ?? Fonts.Regular);
            return t;
        }

        /// <summary>
        /// [text] on the multi-line label [t] (Roboto at [weight]) at ([x], [y]) in lines of at most [w] px, at most [max]
        /// (the last one ellipsized); returns its height. Navi breaks the lines itself (<see cref="PageMetrics.Lines"/>)
        /// and hands DALi the text with them: DALi's GetHeightForWidth answered one line for a long text on Tizen 8 (the
        /// Frame, 2026-11-27: a setup error ended in „…“ after a short hint on the same label). The label is a little
        /// wider than [w] ([centered]: on both sides), so DALi, whose advances may round differently, never breaks one of
        /// the lines again.
        /// </summary>
        public static int PlaceWrapped(TextLabel t, string text, int weight, int x, int y, int w, int max = int.MaxValue, bool centered = false)
        {
            float px = t.PixelSize;
            var lines = PageMetrics.Lines(text ?? "", s => Basics.Measure(s, px, weight), w, max);
            var shown = string.Join("\n", lines);
            if (t.Text != shown) t.Text = shown;
            int room = (int)Math.Max(8f, w * 0.02f), h = (int)(lines.Count * Fonts.LineHeight(px));
            t.Position2D = new Position2D(centered ? x - room / 2 : x, y);
            t.Size2D = new Size2D(w + room, h);
            return h;
        }
    }
}
