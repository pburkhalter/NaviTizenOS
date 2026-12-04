using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Theming;
using static Check;

/// <summary>
/// The design's tokens (Android's ThemeTest, case by case: the colours and radii, defaults, art names, scaling, a mode
/// laid over the tokens, the designs' fallbacks; its rowsHeight and roomArt cases test the pages' helpers and go with
/// ComponentChecks and RoomArtChecks), Android's ConfigTest.designAndItsFairy, and Tizen's side: res/designs as
/// tools/design_sync.py writes it, parsed once, and a baked page for every key ThemeArt serves from a design's art, in
/// every mode.
/// </summary>
static class ThemeChecks
{
    const string DesignJson = @"{
        ""tokens"": { ""margin"": 112, ""ink"": ""#1b2848"", ""canvas_width"": 1920,
                    ""colors"": { ""calm"": ""#ffffff55"", ""panel_dark"": ""#101d39cc"" }, ""radii"": { ""row"": 16 } },
        ""art"": { ""landscape"": ""designs/clear/landscape.jpg"", ""kitchen"": ""designs/clear/kitchen.jpg"",
                 ""bedroom"": ""designs/clear/bedroom.jpg"" },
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
        AModeIsLaidOverTheTokensGroupByGroup();
        DesignsFallBackToKlarAndTheirFirstMode();
        DesignAndItsFairy();
        BundledDesign();
        BundledFocus();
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
        // Tizen: Klar's tokens have no solid focus (its light seam), Fokus's steps follow ink and light.
        Eq(null, th.FocusSolid, "theme: no solid focus without focus_solid");
        Eq(th.Ink, th.FocusInk, "theme: focus ink follows ink");
        Eq(0u, th.GlassLine, "theme: no glass line");
        Eq(th.Ink, th.StepDisc, "theme: a step's disc in ink");
        Eq(th.Light, th.StepNumber, "theme: a step's number in light");
        Eq(Designs.Clear, th.Id, "theme: Klar by default");
        Eq("", th.Mode, "theme: one look");
    }

    // artNamesResolveThroughTheTheme
    static void ArtNamesResolveThroughTheTheme()
    {
        var j = Design();
        j["tile_art"] = new List<object> { "landscape", "kitchen" };
        var th = new Theme(j, 1920);
        Eq("designs/clear/kitchen.jpg", th.ArtPath("kitchen"), "art: a name");
        Eq("kitchen", th.ArtName("tile/3"), "art: tile/3 cycles the tile art");
        Eq("designs/clear/landscape.jpg", th.ArtPath("tile/4"), "art: tile/4");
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
        Eq("asset:designs/clear/landscape.jpg", th.TileArtUrl(3), "tile art: cycles");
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

    // aModeIsLaidOverTheTokensGroupByGroup
    static void AModeIsLaidOverTheTokensGroupByGroup()
    {
        var json = O(@"{ ""tokens"": { ""margin"": 96, ""ink"": ""#111111"", ""colors"": { ""calm"": ""#ffffff12"", ""row"": ""#ffffff0a"" } },
                         ""modes"": { ""light"": { ""ink"": ""#16181d"", ""colors"": { ""calm"": ""#0000000a"" } } } }");
        var light = new Theme(json, 1920, Designs.Focus, Designs.Light);
        Eq(0xFF16181Du, light.Ink, "mode: its ink");
        Eq(0x0A000000u, light.Calm, "mode: its calm");
        // Kept from `tokens`: the group's other keys and the lengths.
        Eq(0x0AFFFFFFu, light.RowFill, "mode: the group's other keys stay");
        Near(96f, light.Margin, "mode: the lengths stay");
        // A mode the file does not have: the tokens alone.
        Eq(0xFF111111u, new Theme(json, 1920, Designs.Focus, Designs.Dark).Ink, "mode: a mode the file lacks");
        // Tizen: Overlay copies (the file's tokens stay as they were), a mode's object replaces a value that is none.
        Eq("#ffffff12", json.Obj("tokens").Obj("colors").Str("calm"), "overlay: the tokens stay");
        var o = Theme.Overlay(O(@"{ ""a"": 1, ""g"": 2 }"), O(@"{ ""g"": { ""x"": 1 } }"));
        Eq("x", string.Join(",", o.Obj("g").Keys), "overlay: an object replaces a plain value");
        Eq(null, Theme.Overlay(O("{}"), null).Obj("g"), "overlay: no mode, the tokens");
    }

    // designsFallBackToKlarAndTheirFirstMode
    static void DesignsFallBackToKlarAndTheirFirstMode()
    {
        Eq(Designs.Clear, Designs.ById("navi").Id, "designs: an unknown id is Klar");
        Eq(Designs.Clear, Designs.ById(null).Id, "designs: none is Klar");
        var focus = Designs.ById(Designs.Focus);
        Eq(Designs.Dark, Designs.Mode(focus, ""), "designs: Fokus is dark by default");
        Eq(Designs.Light, Designs.Mode(focus, Designs.Light), "designs: Fokus light");
        Eq("", Designs.Mode(Designs.ById(Designs.Clear), Designs.Light), "designs: Klar has one look");
        // Tizen: which design draws colour fields and which has the fairy.
        True(focus.ColourField && !Designs.ById(Designs.Clear).ColourField, "designs: Fokus's pages are colour fields");
        True(Designs.ById(Designs.Clear).FairyByDefault && !focus.FairyByDefault, "designs: the fairy is Klar's");
    }

    static string NewDir(string name)
    {
        var d = Path.Combine(Check.Dir, "theme-" + name);
        if (Directory.Exists(d)) Directory.Delete(d, true);
        Directory.CreateDirectory(d);
        return d;
    }

    // ConfigTest.designAndItsFairy, and the switch that hands the fairy back to the new design's default.
    static void DesignAndItsFairy()
    {
        var c = Config.Load(NewDir("design"));
        Eq("clear", c.Design, "config: Klar by default");
        Eq("", c.DesignMode, "config: Klar has no mode");
        c.Patch(O(@"{ ""ui"": { ""design"": ""navi"" } }"));
        Eq("clear", c.Design, "config: an unknown design reads as Klar");
        // Fokus: dark unless light is chosen, the fairy off unless switched on.
        c.Patch(O(@"{ ""ui"": { ""design"": ""focus"", ""designMode"": ""sepia"" }, ""fairy"": { ""enabled"": null } }"));
        Eq("dark", c.DesignMode, "config: Fokus dark for an unknown mode");
        True(!c.FairyByDefault, "config: Fokus's fairy is off by default");
        True(!c.FairyEnabled, "config: a fresh Fokus has no fairy (no fairy.enabled in the defaults)");
        c.DesignMode = "light";
        Eq("light", c.DesignMode, "config: Fokus light");
        // Choosing another design removes the fairy's own setting (the new design's default applies); the same keeps it.
        c.Patch(O(@"{ ""fairy"": { ""enabled"": true } }"));
        c.Design = "focus";
        True(c.Obj("fairy").ContainsKey("enabled"), "config: the same design keeps the fairy's setting");
        c.Design = "clear";
        True(!c.Obj("fairy").ContainsKey("enabled"), "config: another design drops the fairy's setting");
        True(c.FairyByDefault, "config: Klar's fairy is on by default");
        True(c.FairyEnabled, "config: Klar's fairy is on while fairy.enabled is unset");
        c.Design = "sepia";
        Eq("clear", c.Obj("ui").Str("design"), "config: an unknown design is stored as Klar");
        Eq("fullscreen", Config.StartFullscreen, "config: the full-screen Start style's name");
    }

    static string DesignsDir => Path.Combine(Repo, "src/Navi/res/designs");

    static Theme Bundled(string id, string mode = "") =>
        new Theme((Dictionary<string, object>)Json.Parse(File.ReadAllText(Path.Combine(DesignsDir, id, "design.json"))), 1920, id, mode);

    /// <summary>Every background ThemeArt serves from [design]'s own art is baked; an item's picture is not. The paths named.</summary>
    static IEnumerable<string> Baked(Theme design)
    {
        var specs = design.Art.Keys.Concat(new[] { "plain", "dark" }).Concat(design.Art.Keys.Select(a => "dark/" + a)).ToList();
        foreach (var s in specs)
        {
            var path = design.BakedPage(s);
            True(path != null && File.Exists(Path.Combine(Repo, "src/Navi/res", path)), $"baked {design.Id} {design.Mode}: {s}");
        }
        Eq(null, design.BakedPage("img:https://example.invalid/a.jpg"), "baked: an item's picture is not");
        Eq(null, design.BakedPage("dark/img:asset:x.jpg"), "baked: nor on the dark gradient");
        Eq(null, design.BakedPage("dark/plain"), "baked: no plain on the dark gradient");
        Eq(null, design.BakedPage("nowhere"), "baked: an unknown art");
        return specs.Select(design.BakedPage);
    }

    /// <summary>res/designs/clear as tools/design_sync.py writes it: Android's files and a baked page for every static key.</summary>
    static void BundledDesign()
    {
        var design = Bundled(Designs.Clear);
        Eq(0xFF1B2848u, design.Ink, "bundled: the ink");
        Eq(0x55FFFFFFu, design.Calm, "bundled: calm");
        Near(28f, design.PanelRadius, "bundled: the panel radius");
        True(design.Art.Count >= 7, "bundled: the design names its art");
        foreach (var p in design.Art.Values.Concat(design.StartCards.Values))
            True(File.Exists(Path.Combine(Repo, "src/Navi/res", p)), "bundled: " + p + " is there");
        foreach (var a in design.Pages.Values) True(design.Art.ContainsKey(a), "bundled: page art " + a + " is an art");
        var baked = Baked(design).ToList();
        Eq("designs/clear/pages/dark/lake.jpg", design.BakedPage("dark/lake"), "baked: the dark art's path");
        Eq("designs/clear/pages/dark.jpg", design.BakedPage("dark"), "baked: the dark gradient");
        Eq("designs/clear/pages/", design.PagesDir, "baked: Klar's pages");
        // Only the files of the tool: nothing in res/designs/clear the design does not name (stale pages would ship).
        var named = new HashSet<string>(design.Art.Values.Concat(design.StartCards.Values).Concat(baked)
            .Select(p => p.Substring("designs/clear/".Length)));
        named.Add("design.json");
        var dir = Path.Combine(DesignsDir, Designs.Clear);
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f))
            .Where(f => !Path.GetFileName(f).StartsWith(".")).ToList();
        Eq("", string.Join(",", files.Where(f => !named.Contains(f)).OrderBy(f => f)), "bundled: no stray files");
    }

    /// <summary>res/designs/focus: its tokens per mode, Klar's art by name, a colour field per art and mode.</summary>
    static void BundledFocus()
    {
        var dark = Bundled(Designs.Focus, Designs.Dark);
        var light = Bundled(Designs.Focus, Designs.Light);
        Eq(0xFFF2F3F5u, dark.Ink, "focus: dark's ink");
        Eq(0xFF16181Du, light.Ink, "focus: light's ink");
        Eq(0xFFF2F3F5u, dark.FocusSolid, "focus: dark fills its focus solid");
        Near(96f, light.Margin, "focus: the margin of the tokens in both modes");
        Near(10f, dark.RowRadius, "focus: its radii");
        // The look (Android 1f2ae65): Fokus's colour fields, minimal player, centred HDMI view; Klar's the other words.
        True(dark.FieldBackground && light.FieldBackground && dark.MinimalPlayer && dark.CentredHdmi, "focus: its look");
        var clear = Bundled(Designs.Clear, "");
        True(!clear.FieldBackground && !clear.MinimalPlayer && !clear.CentredHdmi, "clear: its look");
        True(!new Theme(Design(), 1920).FieldBackground, "theme: no look token is Klar's");
        foreach (var p in dark.Art.Values)
            True(p.StartsWith("designs/clear/") && File.Exists(Path.Combine(Repo, "src/Navi/res", p)), "focus: Klar's picture " + p);
        var named = new HashSet<string>(Baked(dark).Concat(Baked(light)).Select(p => p.Substring("designs/focus/".Length)));
        // One gradient per mode: `dark` is `plain`, `dark/<art>` the art's field.
        Eq("designs/focus/pages/dark/plain.jpg", dark.BakedPage("dark"), "focus: dark is plain");
        Eq("designs/focus/pages/light/lake.jpg", light.BakedPage("dark/lake"), "focus: dark/<art> is the art's field");
        Eq("designs/focus/pages/light/", light.PagesDir, "focus: a folder per mode");
        named.Add("design.json");
        var dir = Path.Combine(DesignsDir, Designs.Focus);
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f))
            .Where(f => !Path.GetFileName(f).StartsWith(".")).ToList();
        Eq("", string.Join(",", files.Where(f => !named.Contains(f)).OrderBy(f => f)), "focus: no stray files");
        Eq(2, Directory.GetDirectories(DesignsDir).Length, "bundled: the two designs");
    }

    static void Registry()
    {
        var log = new List<string>();
        Theme.Log = log.Add;
        Theme.Init(DesignsDir);
        var th = Theme.Current;
        True(Theme.Current == th, "tokens: parsed once");
        Eq(Designs.Clear, th.Id, "tokens: Klar without a config");
        Near(112f, th.Margin, "tokens: the margin");
        Eq("designs/clear/lake.jpg", th.ArtPath("lake"), "tokens: art names resolve");
        True(Theme.Get("clear") == th, "tokens: Get finds the parsed design");
        var focus = Theme.Get(Designs.Focus);
        Eq(Designs.Dark, focus.Mode, "tokens: Fokus's first mode");
        True(Theme.Get("focus", "sepia") == focus, "tokens: a mode the design lacks is its first");
        Eq(Designs.Light, Theme.Get("focus", "light").Mode, "tokens: Fokus light");
        Eq(0, log.Count, "tokens: the bundled files read");

        // The configured design: asked at the first Current, kept from then on; before the config is there, Klar for now.
        var cfg = Config.Load(NewDir("current"));
        cfg.Patch(O(@"{ ""ui"": { ""design"": ""focus"", ""designMode"": ""light"" } }"));
        Config given = null;
        Theme.Init(DesignsDir, settings: () => given);
        Eq(Designs.Clear, Theme.Current.Id, "tokens: Klar until the config is loaded");
        given = cfg;
        var cur = Theme.Current;
        Eq("focus/light", cur.Id + "/" + cur.Mode, "tokens: the configured design and mode");
        cfg.Design = "clear";
        True(Theme.Current == cur, "tokens: a change applies at the next start");
        Theme.Init(DesignsDir);
        Theme.Log = _ => { };
    }
}
