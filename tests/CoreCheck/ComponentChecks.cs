using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Theming;
using static Check;

/// <summary>
/// The design's component arithmetic (P11): Android's CoverSizeTest and ThemeTest's rowsHeight case, case by case
/// (PageMetrics, CoverSize); Tizen's side: the focus rooms, the design's width estimate, its ellipsis and word wrap, the
/// Roboto widths that replace Paint.measureText (FontMetrics on the shipped fonts), and a picture of design.py for every
/// radius and control height the shipped design and the components use.
/// </summary>
static class ComponentChecks
{
    static Theme Design(string tokens = @"{ ""margin"": 112, ""card_gap"": 24, ""canvas_width"": 1920 }") =>
        new Theme(O(@"{ ""tokens"": " + tokens + " }"), 1920);

    static void Near(float want, float got, string what, float eps = 0.001f) => True(Math.Abs(want - got) <= eps, $"{what}: want {want}, got {got}");

    public static void Run()
    {
        FiveIsTheDesignsGrid();
        OtherColumnsKeepTheAspectAndTheContentWidth();
        GridsReachTheContentBottomWhereTheNextRowFades();
        RowsHeightReachesTheContentBottom();
        OneScrollFade();
        Rooms();
        DesignWidth();
        FitAndWrap();
        RobotoWidths();
        BakedPictures();
    }

    static readonly float ContentW = 1920f - 2 * 112f;

    // CoverSizeTest.fiveIsTheDesignsGrid
    static void FiveIsTheDesignsGrid()
    {
        var th = Design();
        // render.py "grid": five 320 × 200 cards, 24 px apart, across the 1696 px content.
        Near(320f, CoverSize.CellWidth(ContentW, th.CardGap, 5), "five a row: width");
        Near(200f, CoverSize.CellHeight(ContentW, th.CardGap, 5, 200f), "five a row: height");
    }

    // CoverSizeTest.otherColumnsKeepTheAspectAndTheContentWidth
    static void OtherColumnsKeepTheAspectAndTheContentWidth()
    {
        var th = Design();
        foreach (var cols in new[] { 4, 6 })
        {
            float w = CoverSize.CellWidth(ContentW, th.CardGap, cols), h = CoverSize.CellHeight(ContentW, th.CardGap, cols, 200f);
            Near(ContentW, cols * w + (cols - 1) * th.CardGap, $"{cols} a row fill the content", 0.01f);
            Near(1.6f, w / h, $"{cols} a row keep 16:10", 0.0001f);
        }
        Near(406f, CoverSize.CellWidth(ContentW, th.CardGap, 4), "four a row: 406");
    }

    // CoverSizeTest.gridsReachTheContentBottomWhereTheNextRowFades (Android c1b9661)
    static void GridsReachTheContentBottomWhereTheNextRowFades()
    {
        var th = Design();
        // The view starts a rim above the first row and ends on the line, whatever its rows (a row cut there fades).
        Near(PageMetrics.ContentBottom - 350f + PageMetrics.RimPad(th), PageMetrics.RowsHeight(th, 350f), "a grid down to the content's bottom line");
    }

    // ThemeTest.rowsHeightReachesTheContentBottom
    static void RowsHeightReachesTheContentBottom()
    {
        var th = Design(@"{ ""margin"": 112, ""ink"": ""#1b2848"", ""canvas_width"": 1920 }");
        int pad = PageMetrics.RimPad(th);
        // From a rim above the first row's shape down to the content's bottom line, where a cut row fades.
        Near(th.Px(PageMetrics.ContentBottom) - 350f + pad, PageMetrics.RowsHeight(th, 350f), "cards from 350");
        Near(th.Px(PageMetrics.ContentBottom) - 332f + pad, PageMetrics.RowsHeight(th, 332f), "list rows from 332");
    }

    // The one scroll fade (Android c1b9661's EdgeFade; Tizen fades a cut piece as a whole by the mean of Android's gradient).
    static void OneScrollFade()
    {
        float lt = EdgeFade.Top, lb = EdgeFade.Bottom;
        Near(28f, lt, "fade: 28 px at the top");
        Near(38f, lb, "fade: 38 px at the bottom");
        // A surface showing 0 … 1000.
        Near(1f, EdgeFade.Alpha(100f, 400f, 0f, 1000f, true, lt, lb), "fade: a whole row stays opaque");
        // A thin piece (a settings row, 70 px): Android's gradient, its mean over what shows.
        Near(0.25f, EdgeFade.Alpha(981f, 1051f, 0f, 1000f, false, lt, lb), "fade: a 19 px sliver of a row: a quarter");
        Near(1f - 38f / 120f, EdgeFade.Alpha(940f, 1010f, 0f, 1000f, false, lt, lb), "fade: a row 60 px in: the gradient's mean over it");
        True(EdgeFade.Alpha(990f, 1060f, 0f, 1000f, false, lt, lb) < EdgeFade.Alpha(940f, 1010f, 0f, 1000f, false, lt, lb), "fade: less showing, fainter");
        // A tall piece fades over a longer gradient (half its height, at most three times the edge's): a poster row
        // (318 px) peeking in 112 px shows at about half.
        Near(114f, EdgeFade.Length(38f, 318f), "fade: a poster row's gradient: 3 × 38");
        Near(38f, EdgeFade.Length(38f, 70f), "fade: a row's gradient: the edge's own");
        Near(112f / 228f, EdgeFade.Alpha(888f, 1206f, 0f, 1000f, false, lt, lb), "fade: a poster row 112 px in");
        True(EdgeFade.Alpha(100f, 1020f, 0f, 1000f, false, lt, lb) > 0.9f, "fade: a block nearly whole stays nearly opaque");
        // The top edge only once scrolled.
        Near(1f, EdgeFade.Alpha(-30f, 20f, 0f, 1000f, false, lt, lb), "fade: no top fade at the top");
        Near(20f / 56f, EdgeFade.Alpha(-30f, 20f, 0f, 1000f, true, lt, lb), "fade: scrolled, a row cut by the top fades over 28 px");
        Near(1f, EdgeFade.Alpha(1000f, 1100f, 0f, 1000f, false, lt, lb), "fade: starting on the edge is no cut");
        Near(1f, EdgeFade.Alpha(100f, 1000f, 0f, 1000f, false, lt, lb), "fade: ending on the edge is whole");
    }

    /// <summary>The rooms design.py bakes its rims and seams with (RIM_PAD 5, SEAM_PAD 32) are the design's at scale 1.</summary>
    static void Rooms()
    {
        var th = Design();
        Eq(5, PageMetrics.RimPad(th), "rim pad: ceil((4 + 4) / 2 + 1)");
        Eq(32, PageMetrics.SeamPad(th), "seam pad: ceil(26 + 5 + 1)");
        Near(1026f, PageMetrics.ContentBottom, "content bottom above the overscan band");
    }

    /// <summary>render.py's estimate: "▷  Film ansehen" makes the button 270 px wide like the reference (112 → 380).</summary>
    static void DesignWidth()
    {
        Near(8.57f * 24f, PageMetrics.DesignWidth("▷  Film ansehen", 24f), "▷  Film ansehen", 0.01f);
        Near(0.98f * 20f + 0.33f * 20f, PageMetrics.DesignWidth("m.", 20f), "wide and narrow letters", 0.001f);
        Near(20f, PageMetrics.DesignWidth("中", 20f), "CJK full width");
        Near(0f, PageMetrics.DesignWidth(null, 20f), "nothing");
    }

    /// <summary>Android's ellipsize END and the design's wrap, with a fixed-advance measure (10 px a character).</summary>
    static void FitAndWrap()
    {
        Func<string, float> m = s => s.Length * 10f;
        Eq("Echoes", PageMetrics.Fit("Echoes", m, 60f), "fits exactly");
        Eq("Ech…", PageMetrics.Fit("Echoes", m, 45f), "cut before the ellipsis");
        Eq("Echoes", PageMetrics.Fit("Echoes", m, 0f), "no width yet: as it is");
        Eq("…", PageMetrics.Fit("Echoes", m, 5f), "nothing fits but the ellipsis");
        var two = PageMetrics.Wrap("Eine Reise durch Zeit und Erinnerung", m, 120f, 2);
        Eq(2, two.Count, "two lines at most");
        Eq("Eine Reise", two[0], "first line: whole words");
        Eq("durch Zeit …", two[1], "the rest joins the last line, ellipsized");
        var one = PageMetrics.Wrap("Eine Reise", m, 60f, 1);
        Eq(1, one.Count, "one line");
        Eq("Eine …", one[0], "one line ellipsized");
        Eq(0, PageMetrics.Wrap("", m, 100f, 3).Count, "no text, no lines");

        // A TextView's break without the design's limit (the setup panel's error, 2026-11-27: Tizen 8 cut it to one line).
        var all = PageMetrics.Lines("Eine Reise durch Zeit und Erinnerung", m, 120f);
        Eq("Eine Reise|durch Zeit|und|Erinnerung", string.Join("|", all), "every line, whole words");
        Eq("https://19|2.168.1.13|1:8770", string.Join("|", PageMetrics.Lines("https://192.168.1.131:8770", m, 100f)), "an address by characters");
        Eq("Ab|cdefghijkl|mn", string.Join("|", PageMetrics.Lines("Ab cdefghijklmn", m, 100f)), "a long word starts a line of its own");
        Eq("Eins|Zwei", string.Join("|", PageMetrics.Lines("Eins\nZwei", m, 0f)), "no width yet: only the breaks");
        Eq("Eins||Drei", string.Join("|", PageMetrics.Lines("Eins\n\nDrei", m, 100f)), "an empty line stays");
        Eq("Eine Reise|durch Zeit …", string.Join("|", PageMetrics.Lines("Eine Reise durch Zeit und Erinnerung", m, 120f, 2)), "at most two, the last ellipsized");
        Eq(1, PageMetrics.Lines("", m, 100f).Count, "no text: one empty line");
        Eq("😀|😀", string.Join("|", PageMetrics.Lines("😀😀", m, 25f)), "a surrogate pair stays whole");
    }

    static FontMetrics Font(string file) => new FontMetrics(File.ReadAllBytes(Path.Combine(Repo, "src/Navi/res/fonts", file)));

    /// <summary>
    /// The shipped Roboto: metrics as Fonts.cs assumes (2048 units, 1900 / −500), kerning applied like HarfBuzz ("AV" is
    /// tighter than its letters), widths as spike S3 measured them in the preview (± 1 px: static instead of variable
    /// font), Bold wider than Regular, unknown characters counted as .notdef.
    /// </summary>
    static void RobotoWidths()
    {
        var regular = Font("Roboto-Regular.ttf");
        var bold = Font("Roboto-Bold.ttf");
        Eq(2048, regular.Upm, "units per em");
        Eq(1900, regular.Ascender, "hhea ascender");
        Eq(-500, regular.Descender, "hhea descender");
        True(regular.Width("AV", 100f) < regular.Width("A", 100f) + regular.Width("V", 100f) - 1f, "kerning: AV");
        foreach (var (size, want) in new[] { (20f, 155f), (24f, 186f), (30f, 232f), (56f, 432f) })
            Near(want, regular.Width("Hamburgefonstiv", size), $"Hamburgefonstiv at {size} px", 1.5f);
        True(bold.Width("Wähle einen Film.", 24f) > regular.Width("Wähle einen Film.", 24f), "bold is wider");
        Near(0f, regular.Width("", 24f), "empty");
        Near(regular.Width("a", 24f) * 2, regular.Width("a\na", 24f), "line breaks count nothing");
        True(regular.Width("", 24f) > 0f, ".notdef has an advance");
        // The ‹ of „‹   Zurück“ and the › of a row exist (no .notdef box).
        True(Math.Abs(regular.Width("‹", 24f) - regular.Width("", 24f)) > 0.01f, "‹ is in the font");
    }

    /// <summary>
    /// design.py's pictures for everything the components ask for (Basics.Fill/RimDark/RimLight/Seam/Bar fall back to the
    /// nearest size and note it): every radius of the shipped design plus the components' own, the controls' heights.
    /// </summary>
    static void BakedPictures()
    {
        var images = Path.Combine(Repo, "src/Navi/res/images");
        var theme = new Theme(O(File.ReadAllText(Path.Combine(Repo, "src/Navi/res/designs/clear/design.json"))), 1920);
        var radii = new HashSet<int> { (int)theme.CardRadius, (int)theme.RowRadius, (int)theme.StatusRadius, (int)theme.CoverRadius,
            (int)theme.StartRadius, (int)theme.PanelRadius, (int)theme.ArtistRadius, (int)theme.KeyRadius, (int)theme.FieldRadius,
            (int)theme.ThumbRadius, 34, 80 };
        foreach (var r in radii)
        {
            True(File.Exists(Path.Combine(images, $"design_rimdark_{r}.9.png")), $"rim dark edge {r}");
            True(File.Exists(Path.Combine(images, $"design_rimlight_{r}.9.png")), $"rim light line {r}");
            True(File.Exists(Path.Combine(images, $"design_fill_{r}.9.png")), $"fill {r}");
        }
        foreach (var h in new[] { 40, 44, 48, 52, (int)theme.ButtonHeight })
        {
            True(File.Exists(Path.Combine(images, $"design_seam_{h}.9.png")), $"seam {h}");
            True(File.Exists(Path.Combine(images, $"design_fill_{h / 2}.9.png")), $"pill fill {h / 2}");
        }
        foreach (var h in new[] { 5, 6, 8, 12 }) True(File.Exists(Path.Combine(images, $"design_bar_{h}.9.png")), $"bar {h}");
        foreach (var f in new[] { "design_icon_play.png", "design_icon_check.png", "design_icon_backspace.png", "design_tool_search.png",
            "design_tool_settings.png", "design_tool_profile.png", "design_divider.png", "design_knob_24.png", "design_dot_22.png" })
            True(File.Exists(Path.Combine(images, f)), f);
        // A seam is made at its control's height (never stretched up or down): its image is that height + 2 × 32 + guides.
        var seam = File.ReadAllBytes(Path.Combine(images, "design_seam_64.9.png"));
        int pw = (seam[16] << 24) | (seam[17] << 16) | (seam[18] << 8) | seam[19], ph = (seam[20] << 24) | (seam[21] << 16) | (seam[22] << 8) | seam[23];
        Eq(64 + 2 * 32 + 2, ph, "seam 64: its height");
        Eq(64 + 2 + 2 * 32 + 2, pw, "seam 64: its width (the 2 stretched columns)");
    }
}
