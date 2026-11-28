using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Theming;
using static Check;

/// <summary>
/// The design's tokens (Android's ThemeTest, case by case: the colours and radii, defaults, art names, scaling; its
/// rowsHeight and roomArt cases test the pages' helpers and go with ComponentChecks and RoomArtChecks), and Tizen's side:
/// res/design as tools/design_sync.py writes it, parsed once, and a baked page for every key ThemeArt serves from the
/// design's art.
/// </summary>
static class ThemeChecks
{
    const string DesignJson = @"{
        ""tokens"": { ""margin"": 112, ""ink"": ""#1b2848"", ""canvas_width"": 1920,
                    ""colors"": { ""calm"": ""#ffffff55"", ""panel_dark"": ""#101d39cc"" }, ""radii"": { ""row"": 16 } },
        ""art"": { ""landscape"": ""design/landscape.jpg"", ""kitchen"": ""design/kitchen.jpg"",
                 ""bedroom"": ""design/bedroom.jpg"" },
        ""tile_art"": [ ""landscape"" ], ""pages"": { ""home"": ""living-room"" } }";

    static Dictionary<string, object> Design() => O(DesignJson);

    static void Near(float want, float got, string what) => True(System.Math.Abs(want - got) < 0.001f, $"{what}: want {want}, got {got}");

    public static void Run()
    {
        ColorsAndRadiiAreParsedWithDefaults();
        ArtNamesResolveThroughTheTheme();
        TheTrackFollowsInk();
        LengthsScaleWithTheScreen();
        TileArtUrlCyclesTheTileArt();
        ColoursAndOddValues();
        BundledDesign();
        Registry();
    }

    // colorsAndRadiiAreParsedWithDefaults
    static void ColorsAndRadiiAreParsedWithDefaults()
    {
        var th = new Theme(Design(), 1920);
        Eq(0x55FFFFFFu, th.Calm, "theme: calm from the file");
        Eq(0xCC101D39u, th.PanelDark, "theme: panel_dark from the file");
        // Not in the file: the design's value.
        Eq(0x99FFFFFFu, th.FocusFill, "theme: focus_fill's default");
        Near(16f, th.RowRadius, "theme: row radius");
        Near(175f, th.ArtistRadius, "theme: artist radius's default");
    }

    // artNamesResolveThroughTheTheme
    static void ArtNamesResolveThroughTheTheme()
    {
        var j = Design();
        j["tile_art"] = new List<object> { "landscape", "kitchen" };
        var th = new Theme(j, 1920);
        Eq("design/kitchen.jpg", th.ArtPath("kitchen"), "art: a name");
        Eq("kitchen", th.ArtName("tile/3"), "art: tile/3 cycles the tile art");
        Eq("design/landscape.jpg", th.ArtPath("tile/4"), "art: tile/4");
        Eq(null, th.ArtPath("aurora"), "art: a name the theme lacks");
        var bare = new Theme(O(@"{ ""tokens"": {} }"), 1920);
        Eq(null, bare.ArtPath("tile/0"), "art: no tile art without art");
        Eq(null, bare.ArtName("landscape"), "art: no art");
    }

    // theTrackFollowsInk
    static void TheTrackFollowsInk()
    {
        var j = Design();
        j["tokens"] = O(@"{ ""ink"": ""#000000"" }");
        // Ink at 40 % unless set.
        Eq(0x66000000u, new Theme(j, 1920).Track, "track: follows ink");
    }

    // lengthsScaleWithTheScreen
    static void LengthsScaleWithTheScreen()
    {
        var th = new Theme(Design(), 1280);
        Near(16f * 1280 / 1920, th.RowRadius, "scale: a radius");
        Near(112f * 1280 / 1920, th.Margin, "scale: the margin");
    }

    // tileArtUrlCyclesTheTileArt
    static void TileArtUrlCyclesTheTileArt()
    {
        var th = new Theme(Design(), 1920);
        Eq("asset:design/landscape.jpg", th.TileArtUrl(3), "tile art: cycles");
        Eq(null, new Theme(O("{}"), 1920).TileArtUrl(0), "tile art: none without tile art");
    }

    // Tizen: parseColor's edges as Android's (anything but #rrggbb / #rrggbbaa → the default), numbers as text (optDouble).
    static void ColoursAndOddValues()
    {
        Eq(0xFF1B2848u, Theme.ParseColor("#1b2848", 0), "colour: #rrggbb is opaque");
        Eq(0x801B2848u, Theme.ParseColor("#1b284880", 0), "colour: alpha last");
        Eq(7u, Theme.ParseColor("#1b28", 7), "colour: a short value → default");
        Eq(7u, Theme.ParseColor("1b2848", 7), "colour: without # → default");
        Eq(7u, Theme.ParseColor("#1b2848zz", 7), "colour: bad alpha → default");
        Eq(7u, Theme.ParseColor(null, 7), "colour: none → default");
        var th = new Theme(O(@"{ ""tokens"": { ""margin"": ""150"", ""type_scale"": { ""body"": 30 } }, ""tile_art"": [ ""a"" ], ""art"": { ""a"": ""p.jpg"" } }"), 1920);
        Near(150f, th.Margin, "tokens: a number as text");
        Near(30f, th.Body, "tokens: the type scale");
        Eq("a", th.ArtName("tile/-1"), "art: a negative tile index stays in the cycle");
        Eq(null, th.ArtName("tile/x"), "art: tile/ without a number");
    }

    static string DesignDir => Path.Combine(Repo, "src/Navi/res/design");

    /// <summary>res/design as tools/design_sync.py writes it: Android's files and a baked page for every static key.</summary>
    static void BundledDesign()
    {
        var design = new Theme((Dictionary<string, object>)Json.Parse(File.ReadAllText(Path.Combine(DesignDir, "design.json"))), 1920);
        Eq(0xFF1B2848u, design.Ink, "bundled: the ink");
        Eq(0x55FFFFFFu, design.Calm, "bundled: calm");
        Near(28f, design.PanelRadius, "bundled: the panel radius");
        True(design.Art.Count >= 7, "bundled: the design names its art");
        foreach (var p in design.Art.Values.Concat(design.StartCards.Values))
            True(File.Exists(Path.Combine(Repo, "src/Navi/res", p)), "bundled: " + p + " is there");
        foreach (var a in design.Pages.Values) True(design.Art.ContainsKey(a), "bundled: page art " + a + " is an art");
        // Every background ThemeArt serves from the design's own art is baked; an item's picture is not.
        var specs = design.Art.Keys.Concat(new[] { "plain", "dark" }).Concat(design.Art.Keys.Select(a => "dark/" + a)).ToList();
        foreach (var s in specs)
        {
            var path = design.BakedPage(s);
            True(path != null && File.Exists(Path.Combine(Repo, "src/Navi/res", path)), "baked: " + s);
        }
        Eq("design/pages/dark/lake.jpg", design.BakedPage("dark/lake"), "baked: the dark art's path");
        Eq(null, design.BakedPage("img:https://example.invalid/a.jpg"), "baked: an item's picture is not");
        Eq(null, design.BakedPage("dark/img:asset:x.jpg"), "baked: nor on the dark gradient");
        Eq(null, design.BakedPage("dark/plain"), "baked: no plain on the dark gradient");
        Eq(null, design.BakedPage("nowhere"), "baked: an unknown art");
        // Only the files of the tool: nothing in res/design the design does not name (stale pages would ship).
        var named = new HashSet<string>(design.Art.Values.Concat(design.StartCards.Values).Concat(specs.Select(design.BakedPage))
            .Select(p => p.Substring("design/".Length)));
        named.Add("design.json");
        var files = Directory.GetFiles(DesignDir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(DesignDir, f))
            .Where(f => !Path.GetFileName(f).StartsWith(".")).ToList();
        Eq("", string.Join(",", files.Where(f => !named.Contains(f)).OrderBy(f => f)), "bundled: no stray files");
    }

    static void Registry()
    {
        var log = new List<string>();
        Theme.Log = log.Add;
        Theme.Init(DesignDir);
        var th = Theme.Current;
        True(Theme.Current == th, "tokens: parsed once");
        Near(112f, th.Margin, "tokens: the margin");
        Eq("design/lake.jpg", th.ArtPath("lake"), "tokens: art names resolve");
        Eq(0, log.Count, "tokens: the bundled file reads");
        Theme.Log = _ => { };
    }
}
