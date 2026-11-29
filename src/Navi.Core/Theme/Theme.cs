using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Navi.Core.Data;

namespace Navi.Core.Theming
{
    /// <summary>
    /// The design's tokens (Android's theme/Theme.kt, docs/design.md → Tokens): res/design/design.json parsed once
    /// (<see cref="Current"/>) into plain fields, so nothing is looked up or parsed while drawing. Lengths are px of the design's canvas
    /// (1920 × 1080), scaled once by `screenWidth / canvas_width` (exactly 1 on the TVs' 1920 × 1080 UI plane: the
    /// design's px take no × 2, that rule is the subpages' dp); colours `#rrggbb` or `#rrggbbaa` (alpha last, the design's
    /// order) become ARGB values. Missing tokens take the design's values. `tokens.colors` and `tokens.radii` are the
    /// design's own fills and corner radii.
    /// </summary>
    public sealed class Theme
    {
        /// <summary>The design's folder below res/: design.json, its art and the baked pages (tools/design_sync.py).</summary>
        public const string Dir = "design";

        /// <summary>Where a design file that cannot be read is noted (the app: its diagnostics); nothing by default.</summary>
        public static Action<string> Log { get; set; } = _ => { };

        static readonly object gate = new object();
        static string folder;
        static int initW = 1920;
        static Theme current;

        /// <summary>
        /// Where design.json is (res/design: the app's resource folder; the checks: the repo's) and the screen's width in px
        /// (1920: the TVs' UI plane). Once at start; again drops what was read.
        /// </summary>
        public static void Init(string designFolder, int screenWidth = 1920)
        {
            lock (gate)
            {
                folder = designFolder;
                initW = screenWidth;
                current = null;
            }
        }

        /// <summary>
        /// The design, parsed once (Tizen: on the plugins' worker at the start, so neither the first build nor the player
        /// parses on the UI thread). Any thread.
        /// </summary>
        public static Theme Current
        {
            get { lock (gate) return current ?? (current = new Theme(Read() ?? new Dictionary<string, object>(), initW)); }
        }

        static Dictionary<string, object> Read()
        {
            if (folder == null) return null;
            var f = Path.Combine(folder, "design.json");
            try { return Json.Parse(File.ReadAllText(f)) as Dictionary<string, object>; }
            catch (Exception e)
            {
                Log("design unreadable: " + e.Message);
                return null;
            }
        }

        readonly Dictionary<string, object> tokens, types, fills, radii;

        public float CanvasW { get; }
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

        /// <summary>Art name → res path (`design/lake.jpg`), in the file's order.</summary>
        public IReadOnlyDictionary<string, string> Art { get; }
        /// <summary>Art cycled for cards without their own picture (genres).</summary>
        public IReadOnlyList<string> TileArt { get; }
        /// <summary>Page key (or `page.section`) → art name of its background.</summary>
        public IReadOnlyDictionary<string, string> Pages { get; }
        /// <summary>Start entry (destination key) → its card image, cropped like render.py crops it (res path).</summary>
        public IReadOnlyDictionary<string, string> StartCards { get; }
        /// <summary>Start entry → the art of its card whole (an art name of <see cref="Art"/>): a live card's picture without live data.</summary>
        public IReadOnlyDictionary<string, string> StartArt { get; }

        public Theme(Dictionary<string, object> json, int screenW)
        {
            tokens = json.Obj("tokens") ?? new Dictionary<string, object>();
            types = tokens.Obj("type_scale") ?? new Dictionary<string, object>();
            fills = tokens.Obj("colors") ?? new Dictionary<string, object>();
            radii = tokens.Obj("radii") ?? new Dictionary<string, object>();

            CanvasW = (float)Number(tokens, "canvas_width", 1920);
            Scale = screenW / CanvasW;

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
        /// Tizen: the page background tools/design_sync.py baked for ThemeArt's key `theme:&lt;spec&gt;` (the
        /// gradient with the art at 24 %, 1280 × 720, stretched to the screen): spec = a name of <see cref="Art"/>, "plain",
        /// "dark" or "dark/&lt;art&gt;". The res path, or null for anything else (an item's own picture, `img:…`, is drawn at
        /// runtime as two layers) and without art.
        /// </summary>
        public string BakedPage(string spec)
        {
            if (spec == null || Art.Count == 0) return null;
            var art = spec.StartsWith("dark/", StringComparison.Ordinal) ? spec.Substring(5) : spec;
            return art == "plain" && spec == art || art == "dark" && spec == art || Art.ContainsKey(art)
                ? Dir + "/pages/" + spec + ".jpg" : null;
        }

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
