using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Navi.Core.Data;

namespace Navi.Core.Theming
{
    /// <summary>
    /// The current design's tokens (Android's theme/Theme.kt, docs/design.md → Tokens, docs/designs.md): design [id]'s
    /// res/designs/&lt;id&gt;/design.json (<see cref="Designs"/>), its `modes.&lt;mode&gt;` laid over `tokens` (a design with
    /// dark and light, <see cref="Overlay"/>), parsed once (<see cref="Current"/>, <see cref="Get"/>) into plain fields, so
    /// nothing is looked up or parsed while drawing. Lengths are px of the design's canvas
    /// (1920 × 1080), scaled once by `screenWidth / canvas_width` (exactly 1 on the TVs' 1920 × 1080 UI plane: the
    /// design's px take no × 2, that rule is the subpages' dp); colours `#rrggbb` or `#rrggbbaa` (alpha last, the design's
    /// order) become ARGB values. Missing tokens take the design's values. `tokens.colors` and `tokens.radii` are the
    /// design's own fills and corner radii.
    /// </summary>
    public sealed class Theme
    {
        /// <summary>
        /// The designs' folder below res/: &lt;id&gt;/design.json, the design's own pictures and its baked pages
        /// (tools/design_sync.py; Android's assets/designs).
        /// </summary>
        public const string Dir = "designs";

        /// <summary>Where a design file that cannot be read is noted (the app: its diagnostics); nothing by default.</summary>
        public static Action<string> Log { get; set; } = _ => { };

        static readonly object gate = new object();
        static string folder;
        static int initW = 1920;
        static Func<Config> config;
        static Theme current;
        static readonly Dictionary<string, Theme> parsed = new Dictionary<string, Theme>();

        /// <summary>
        /// Where the designs are (res/designs: the app's resource folder; the checks: the repo's), the screen's width in px
        /// (1920: the TVs' UI plane) and the config that names the design (`ui.design`, `ui.designMode`; asked at the first
        /// <see cref="Current"/>: the plugins' config once loaded; none or null = Klar). Once at start; again drops what was read.
        /// </summary>
        public static void Init(string designsFolder, int screenWidth = 1920, Func<Config> settings = null)
        {
            lock (gate)
            {
                folder = designsFolder;
                initW = screenWidth;
                config = settings;
                current = null;
                parsed.Clear();
            }
        }

        /// <summary>
        /// The configured design in its mode (Android's Theme.get), parsed once per process: a change of `ui.design` applies
        /// at the next start (Tizen: read on the plugins' worker at the start, so neither the first build nor the player
        /// parses on the UI thread). Any thread.
        /// </summary>
        public static Theme Current
        {
            get
            {
                lock (gate)
                {
                    if (current != null) return current;
                    Config cfg = null;
                    try { cfg = config?.Invoke(); }
                    catch (Exception e) { Log("design: config " + e.Message); }
                    var th = Get(cfg?.Design, cfg?.DesignMode);
                    // Before the config is loaded: Klar for now, the configured design once it is (kept from then on).
                    if (cfg != null || config == null) current = th;
                    return th;
                }
            }
        }

        /// <summary>
        /// Design [id] in [mode] (<see cref="Designs.ById"/>, <see cref="Designs.Mode"/>: an unknown id is Klar, a mode the
        /// design lacks its first), parsed once per process; Android's spotlight reads Fokus's dark this way. Any thread.
        /// </summary>
        public static Theme Get(string id, string mode = null)
        {
            var d = Designs.ById(id);
            var m = Designs.Mode(d, mode);
            lock (gate)
            {
                var key = d.Id + "/" + m;
                if (!parsed.TryGetValue(key, out var th))
                    parsed[key] = th = new Theme(Read(d.Id) ?? new Dictionary<string, object>(), initW, d.Id, m);
                return th;
            }
        }

        static Dictionary<string, object> Read(string id)
        {
            if (folder == null) return null;
            var f = Path.Combine(folder, id, "design.json");
            try { return Json.Parse(File.ReadAllText(f)) as Dictionary<string, object>; }
            catch (Exception e)
            {
                Log("design " + id + " unreadable: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// [b] with [mode]'s tokens laid over it (Android's Theme.overlay): an object of both (`colors`, `radii`,
        /// `type_scale`) is merged key by key, anything else replaced. A copy; [b] stays as it is.
        /// </summary>
        public static Dictionary<string, object> Overlay(Dictionary<string, object> b, Dictionary<string, object> mode)
        {
            if (mode == null) return b;
            var o = (Dictionary<string, object>)Json.Parse(Json.Write(b));
            foreach (var kv in mode)
            {
                if (kv.Value is Dictionary<string, object> v && o.TryGetValue(kv.Key, out var cur) && cur is Dictionary<string, object> group)
                    foreach (var g in v) group[g.Key] = g.Value;
                else o[kv.Key] = kv.Value;
            }
            return o;
        }

        readonly Dictionary<string, object> tokens, types, fills, radii;

        /// <summary>The design's id (<see cref="Designs"/>) and its mode ("" for a design with one look).</summary>
        public string Id { get; }
        public string Mode { get; }
        public Designs.Design Design { get; }

        public float CanvasW { get; }

        // The look (`tokens.look`, Android's Theme of 1f2ae65): where shared code draws differently per design.
        /// <summary>`background` = `field` (Fokus: every background is a colour field of the page's or item's picture); `art`: Klar's gradient with the art.</summary>
        public bool FieldBackground { get; }
        /// <summary>`player` = `minimal` (Fokus: neutral panels, white focus fills, the title at the top); `glass`: Klar's.</summary>
        public bool MinimalPlayer { get; }
        /// <summary>`hdmi` = `centre` (Fokus: the HDMI view centred, the path leads back); `margin`: Klar's.</summary>
        public bool CentredHdmi { get; }
        /// <summary>Design px → screen px.</summary>
        public float Scale { get; }

        public float Margin { get; }
        public float CardGap { get; }
        public float CardRadius { get; }
        public float ButtonHeight { get; }
        public float FocusWidth { get; }

        public uint Ink { get; }
        public uint Muted { get; }
        public uint Light { get; }
        public uint Primary { get; }
        public uint Surface { get; }
        public uint Top { get; }
        public uint Bottom { get; }
        public uint DarkTop { get; }
        public uint DarkBottom { get; }
        public uint FocusColor { get; }
        public uint FocusOuter { get; }

        // Type scale (px): the design's nine roles.
        public float Caption { get; }
        public float Body { get; }
        public float BodyLarge { get; }
        public float Section { get; }
        public float Symbol { get; }
        public float DisplaySmall { get; }
        public float Title { get; }
        public float Hero { get; }
        public float Metric { get; }

        // Fills (`tokens.colors`).
        /// <summary>Calm fill: list and choice rows, keys, seasons, guide cells, loading cards, a track on dark views.</summary>
        public uint Calm { get; }
        /// <summary>A focused row's or key's fill (under the rim), the search field, a running broadcast.</summary>
        public uint FocusFill { get; }
        /// <summary>The chosen segment of a switch, the chosen tab or season, a device card.</summary>
        public uint Chosen { get; }
        /// <summary>
        /// The focus look of controls, „Lichtsaum“ (owner 2026-11-25, variant B): the fill under a focused control's label,
        /// the soft light around it and the faint shadow below it.
        /// </summary>
        public uint FocusLift { get; }
        public uint FocusGlow { get; }
        public uint FocusShadow { get; }
        /// <summary>
        /// A design whose focused controls fill solid (Fokus: white with dark text, Android's docs/designs.md → Focus): the
        /// fill and the text on it; null = Klar's light seam with the text in ink.
        /// </summary>
        public uint? FocusSolid { get; }
        public uint FocusInk { get; }
        /// <summary>A glass panel's hairline edge (Fokus's cards); transparent where the design has none.</summary>
        public uint GlassLine { get; }
        /// <summary>A split view's info panel.</summary>
        public uint Panel { get; }
        /// <summary>A split list's row (calmer than <see cref="Calm"/>).</summary>
        public uint RowFill { get; }
        /// <summary>A secondary pill on a dark picture, a past broadcast.</summary>
        public uint Inverse { get; }
        /// <summary>The focus veil on dark views and over texts (the player's buttons, the guide's focused block).</summary>
        public uint Veil { get; }
        /// <summary>A track on the light pages (sliders, volumes): ink at 40 %, following `ink` unless set itself.</summary>
        public uint Track { get; }
        /// <summary>The dark panel over the music player (the queue).</summary>
        public uint PanelDark { get; }
        /// <summary>The media cards' darkening gradient (render.py `tileShade`), top and bottom.</summary>
        public uint ShadeTop { get; }
        public uint ShadeBottom { get; }
        /// <summary>A picture not there (yet): the design's card gradient, top left and bottom right.</summary>
        public uint PlaceholderTop { get; }
        public uint PlaceholderBottom { get; }
        /// <summary>A list row's thumbnail without its picture.</summary>
        public uint Thumb { get; }
        /// <summary>Start's veil over its cards' art.</summary>
        public uint StartVeil { get; }
        /// <summary>The console hero's colour and a console card's without one of its own.</summary>
        public uint Console { get; }
        public uint ConsoleCard { get; }
        /// <summary>A panel lifted over a page (an overview's „Darstellung“): its gradient, top left and bottom right.</summary>
        public uint SheetTop { get; }
        public uint SheetBottom { get; }
        /// <summary>The veil over the page under such a panel.</summary>
        public uint Scrim { get; }
        /// <summary>Zuhause: the icon disc of a device that is on (the owner's warm yellow), a heating that heats, the card of either.</summary>
        public uint On { get; }
        /// <summary>Spielen: a console's state dot, ready or online (green), else off or unknown (grey).</summary>
        public uint Ready { get; }
        public uint Inactive { get; }
        public uint Heat { get; }
        public uint Lit { get; }
        /// <summary>Ansehen's options and confirmations (owner 2026-11-29, draft d1): the light sheet, the page dimmed under it, its hairlines.</summary>
        public uint Sheet { get; }
        public uint Dim { get; }
        public uint Divider { get; }
        /// <summary>A chip on the page („Fortlaufend“, c1): a light veil with ink text.</summary>
        public uint ChipLight { get; }
        /// <summary>A numbered step's disc and its number (Gäste's three steps): ink with light text unless the design says otherwise.</summary>
        public uint StepDisc { get; }
        public uint StepNumber { get; }

        // Corner radii (`tokens.radii`, px).
        /// <summary>List, choice and search rows.</summary>
        public float RowRadius { get; }
        /// <summary>The status view's cards, the queue panel.</summary>
        public float StatusRadius { get; }
        /// <summary>Device cards, covers, the episode picture.</summary>
        public float CoverRadius { get; }
        /// <summary>Start's cards, room cards.</summary>
        public float StartRadius { get; }
        /// <summary>Split panels, the album and player covers, the console hero.</summary>
        public float PanelRadius { get; }
        /// <summary>The artist's round picture (half its 350 px).</summary>
        public float ArtistRadius { get; }
        /// <summary>The search keyboard's keys, the search field, a row's thumbnail.</summary>
        public float KeyRadius { get; }
        public float FieldRadius { get; }
        public float ThumbRadius { get; }

        /// <summary>Art name → res path (`designs/clear/lake.jpg`), in the file's order.</summary>
        public IReadOnlyDictionary<string, string> Art { get; }
        /// <summary>Art cycled for cards without their own picture (genres).</summary>
        public IReadOnlyList<string> TileArt { get; }
        /// <summary>Page key (or `page.section`) → art name of its background.</summary>
        public IReadOnlyDictionary<string, string> Pages { get; }
        /// <summary>Start entry (destination key) → its card image, cropped like render.py crops it (res path).</summary>
        public IReadOnlyDictionary<string, string> StartCards { get; }
        /// <summary>Start entry → the art of its card whole (an art name of <see cref="Art"/>): a live card's picture without live data.</summary>
        public IReadOnlyDictionary<string, string> StartArt { get; }

        public Theme(Dictionary<string, object> json, int screenW, string id = Designs.Clear, string mode = "")
        {
            Id = id ?? Designs.Clear;
            Mode = mode ?? "";
            Design = Designs.ById(Id);
            tokens = Overlay(json.Obj("tokens") ?? new Dictionary<string, object>(), json.Obj("modes")?.Obj(Mode));
            types = tokens.Obj("type_scale") ?? new Dictionary<string, object>();
            fills = tokens.Obj("colors") ?? new Dictionary<string, object>();
            radii = tokens.Obj("radii") ?? new Dictionary<string, object>();

            CanvasW = (float)Number(tokens, "canvas_width", 1920);
            Scale = screenW / CanvasW;

            // The look (`tokens.look`, Android 1f2ae65): words, a missing or unknown one is Klar's.
            var look = tokens.Obj("look") ?? new Dictionary<string, object>();
            FieldBackground = look.Str("background") == "field";
            MinimalPlayer = look.Str("player") == "minimal";
            CentredHdmi = look.Str("hdmi") == "centre";

            Margin = Px("margin", 112f);
            CardGap = Px("card_gap", 24f);
            CardRadius = Px("card_radius", 22f);
            ButtonHeight = Px("button_height", 64f);
            FocusWidth = Px("focus_width", 4f);

            Ink = Color("ink", 0xFF1B2848);
            Muted = Color("muted", 0xFF263653);
            Light = Color("light", 0xFFFFFFFF);
            Primary = Color("primary", 0xFFF8F9FF);
            Surface = Color("surface", 0x66FFFFFF);
            Top = Color("top", 0xFFD6D9EC);
            Bottom = Color("bottom", 0xFFA8B2CE);
            DarkTop = Color("dark_top", 0xFF101D39);
            DarkBottom = Color("dark_bottom", 0xFF344764);
            FocusColor = Color("focus_color", 0xFFFFFFFF);
            FocusOuter = Color("focus_outer", 0xFF1B2848);

            Caption = Type("caption", 20f);
            Body = Type("body", 24f);
            BodyLarge = Type("body_large", 26f);
            Section = Type("section", 30f);
            Symbol = Type("symbol", 32f);
            DisplaySmall = Type("display_small", 42f);
            Title = Type("title", 56f);
            Hero = Type("hero", 64f);
            Metric = Type("metric", 80f);

            Calm = Fill("calm", 0x55FFFFFF);
            FocusFill = Fill("focus_fill", 0x99FFFFFF);
            Chosen = Fill("chosen", 0x88FFFFFF);
            FocusLift = Fill("focus_lift", 0xC4FFFFFF);
            FocusGlow = Fill("focus_glow", 0xFFFFFFFF);
            FocusShadow = Fill("focus_shadow", 0xFF1B2848);
            FocusSolid = fills.ContainsKey("focus_solid") ? Fill("focus_solid", 0) : (uint?)null;
            FocusInk = Fill("focus_ink", Ink);
            GlassLine = Fill("glass_line", 0);
            Panel = Fill("panel", 0x44FFFFFF);
            RowFill = Fill("row", 0x3DFFFFFF);
            Inverse = Fill("inverse", 0x33FFFFFF);
            Veil = Fill("veil", 0x26FFFFFF);
            Track = Fill("track", (Ink & 0xFFFFFF) | 0x66000000);
            PanelDark = Fill("panel_dark", 0xCC101D39);
            ShadeTop = Fill("shade_top", 0x0D0A1427);
            ShadeBottom = Fill("shade_bottom", 0xD10A1427);
            PlaceholderTop = Fill("placeholder_top", 0xFF7899BD);
            PlaceholderBottom = Fill("placeholder_bottom", 0xFF202D4C);
            Thumb = Fill("thumb", 0x33202D4C);
            StartVeil = Fill("start_veil", 0x5517213B);
            Console = Fill("console", 0xFF172849);
            ConsoleCard = Fill("console_card", 0xFF152C56);
            SheetTop = Fill("sheet_top", 0xFFE1E4F1);
            SheetBottom = Fill("sheet_bottom", 0xFFC6CDE1);
            Scrim = Fill("scrim", 0x2E1B2848);
            On = Fill("on", 0xFFF6C56B);
            Ready = Fill("ready", 0xFF2FAE66);
            Inactive = Fill("inactive", 0xFF8A93AD);
            Heat = Fill("heat", 0xFFF3A56B);
            Lit = Fill("lit", 0xD0FFFFFF);
            Sheet = Fill("sheet", 0xFFE3E6F2);
            Dim = Fill("dim", 0x80101D39);
            Divider = Fill("divider", 0x331B2848);
            ChipLight = Fill("chip_light", 0xAAFFFFFF);
            StepDisc = Fill("step_disc", Ink);
            StepNumber = Fill("step_number", Light);

            RowRadius = Radius("row", 16f);
            StatusRadius = Radius("status", 20f);
            CoverRadius = Radius("cover", 24f);
            StartRadius = Radius("start", 26f);
            PanelRadius = Radius("panel", 28f);
            ArtistRadius = Radius("artist", 175f);
            KeyRadius = Radius("key", 14f);
            FieldRadius = Radius("field", 18f);
            ThumbRadius = Radius("thumb", 12f);

            Art = TextMap(json.Obj("art"));
            var tiles = new List<string>();
            if (json.TryGetValue("tile_art", out var t) && t is List<object> l)
                foreach (var x in l) tiles.Add(x == null ? "" : Convert.ToString(x, CultureInfo.InvariantCulture));
            TileArt = tiles;
            Pages = TextMap(json.Obj("pages"));
            StartCards = TextMap(json.Obj("start_cards"));
            StartArt = TextMap(json.Obj("start_art"));
        }

        /// <summary>The <see cref="TileArt"/> picture for the [i]-th card without its own (an `asset:` name), or null without tile art.</summary>
        public string TileArtUrl(int i) =>
            TileArt.Count > 0 && Art.TryGetValue(TileArt[i % TileArt.Count], out var p) ? Images.Asset + p : null;

        /// <summary>
        /// A Start entry's art name whole (<see cref="StartArt"/>); Filme and Serien (owner 2026-11-29, Android 123ef79: the
        /// design has no cards of their own) take their page's background art when the design has one (Serien:
        /// `watch.series`), else Ansehen's. Null when there is none.
        /// </summary>
        public string StartArtOf(string key)
        {
            if (StartArt.TryGetValue(key, out var a)) return a;
            if (key != "movies" && key != "series") return null;
            return Pages.TryGetValue("watch." + key, out a) || StartArt.TryGetValue("watch", out a) ? a : null;
        }

        /// <summary>
        /// A Start entry's card picture (a res path, <see cref="StartCards"/>); Filme and Serien: their page's art whole when the
        /// design has one (Serien), else Ansehen's card. Null when there is none.
        /// </summary>
        public string StartCardOf(string key)
        {
            if (StartCards.TryGetValue(key, out var c)) return c;
            if (key != "movies" && key != "series") return null;
            if (Pages.TryGetValue("watch." + key, out var page) && Art.TryGetValue(page, out c)) return c;
            return StartCards.TryGetValue("watch", out c) ? c : null;
        }

        /// <summary>
        /// The art name an `art:` reference stands for: a name of <see cref="Art"/> itself, or `tile/&lt;i&gt;`
        /// the i-th of <see cref="TileArt"/>; null when the design has no such art.
        /// </summary>
        public string ArtName(string reference)
        {
            if (reference.StartsWith(Images.ArtTile, StringComparison.Ordinal))
                return int.TryParse(reference.Substring(Images.ArtTile.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i)
                    && TileArt.Count > 0 ? TileArt[((i % TileArt.Count) + TileArt.Count) % TileArt.Count] : null;
            return Art.ContainsKey(reference) ? reference : null;
        }

        /// <summary>The res path of an `art:` reference (<see cref="ArtName"/>), or null.</summary>
        public string ArtPath(string reference) => ArtName(reference) is string n && Art.TryGetValue(n, out var p) ? p : null;

        /// <summary>
        /// Tizen: the page background tools/design_sync.py baked for ThemeArt's key `theme:&lt;spec&gt;` of this design and
        /// mode (1280 × 720, stretched to the screen): spec = a name of <see cref="Art"/>, "plain", "dark" or
        /// "dark/&lt;art&gt;". Klar: the gradient with the art at 24 % (`dark` the dark gradient). A colour-field design
        /// (<see cref="Designs.Design.ColourField"/>, Fokus) has one gradient per mode, so `dark` is its `plain` and
        /// `dark/&lt;art&gt;` its `&lt;art&gt;` (Android's ThemeArt.field ignores the dark prefix). The res path, or null for
        /// anything else (an item's own picture, `img:…`, is drawn at runtime as two layers) and without art.
        /// </summary>
        public string BakedPage(string spec)
        {
            if (spec == null || Art.Count == 0) return null;
            var art = spec.StartsWith("dark/", StringComparison.Ordinal) ? spec.Substring(5) : spec;
            if (!(art == "plain" && spec == art || art == "dark" && spec == art || Art.ContainsKey(art))) return null;
            return PagesDir + (Design.ColourField ? art == "dark" ? "plain" : art : spec) + ".jpg";
        }

        /// <summary>
        /// The res folder of this design's baked pages, ending in "/": res/designs/&lt;id&gt;/pages/, a design with modes
        /// one folder per mode (`pages/dark/`). Its `plain.jpg` is there for every design (ThemeArt's fallback).
        /// </summary>
        public string PagesDir => Dir + "/" + Id + "/pages/" + (Mode.Length > 0 ? Mode + "/" : "");

        /// <summary>A design length in screen px.</summary>
        public float Px(float v) => v * Scale;

        float Px(string key, float def) => (float)Number(tokens, key, def) * Scale;

        float Type(string key, float def) => (float)Number(types, key, def) * Scale;

        uint Color(string key, uint def) => ParseColor(Text(tokens, key, ""), def);

        uint Fill(string key, uint def) => ParseColor(Text(fills, key, ""), def);

        float Radius(string key, float def) => (float)Number(radii, key, def) * Scale;

        /// <summary>`#rrggbb` or `#rrggbbaa` (alpha last) → ARGB; anything else → [def].</summary>
        public static uint ParseColor(string s, uint def)
        {
            if (s == null || !s.StartsWith("#", StringComparison.Ordinal)) return def;
            if (s.Length != 7 && s.Length != 9) return def;
            if (!uint.TryParse(s.Substring(1, 6), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb)) return def;
            if (s.Length == 7) return 0xFF000000 | rgb;
            return byte.TryParse(s.Substring(7, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var a)
                ? (uint)a << 24 | rgb : def;
        }

        /// <summary>org.json's optString: a number or boolean as its text, a missing key or JSON null → [def].</summary>
        static string Text(Dictionary<string, object> o, string key, string def) =>
            o.TryGetValue(key, out var v) && v != null && !(v is Dictionary<string, object>) && !(v is List<object>)
                ? v is bool b ? (b ? "true" : "false") : Convert.ToString(v, CultureInfo.InvariantCulture) : def;

        /// <summary>org.json's optDouble: a number, or a text that is one; else [def].</summary>
        static double Number(Dictionary<string, object> o, string key, double def)
        {
            if (!o.TryGetValue(key, out var v) || v == null) return def;
            if (v is double d) return d;
            return v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : def;
        }

        static IReadOnlyDictionary<string, string> TextMap(Dictionary<string, object> o)
        {
            var m = new Dictionary<string, string>();
            if (o == null) return m;
            foreach (var kv in o)
            {
                var s = Text(o, kv.Key, "");
                if (s.Length > 0) m[kv.Key] = s;
            }
            return m;
        }
    }
}
