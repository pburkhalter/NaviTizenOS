using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi.Pages
{
    /// <summary>
    /// The shown console in the scene (renderings 16-a1, 17-a2b): a soft haze of light behind it (radial gradients; the
    /// Switch's with a blue and a red tint like its controllers) and its product picture (`sources/&lt;id&gt;_shot.png`: the
    /// device with its floor shadow and reflection, made by Android's tools/consoleshot for exactly this stage, copied by
    /// tools/design_sync.py). A console without one shows its card art in the haze. Not focusable.
    ///
    /// Tizen (API 5 has no canvas): each haze is a picture of the stage's size, painted once with Android's gradients into
    /// the cache folder off the UI thread (<see cref="Shapes.Painted"/>, half size); every console's picture is a view of
    /// its own, loaded when the page is built ahead (<see cref="Warm"/>), so moving to a console only shows it (Android
    /// draws the warmed bitmaps once and keeps them in its image cache); <see cref="DropPictures"/> lets them go.
    /// </summary>
    sealed class ConsoleStage : View, IHasPictures, ISized
    {
        /// <summary>The stage on the canvas (design px): tools/consoleshot/stage.swift crops the pictures to exactly this.</summary>
        public const float X = 900f, Y = 90f, W = 1020f, H = 680f;
        /// <summary>A console's card art without a staged picture: 560 × 301 centred on the haze.</summary>
        const float CardX = 1100f, CardY = 250f, CardW = 560f, CardH = 301f;

        /// <summary>One radial haze: its centre and radii on the canvas (design px) and its stops.</summary>
        sealed class Haze
        {
            public readonly float Cx, Cy, Rx, Ry;
            public readonly uint[] Colors;
            public readonly float[] Stops;
            public Haze(float cx, float cy, float rx, float ry, uint[] colors, float[] stops) { Cx = cx; Cy = cy; Rx = rx; Ry = ry; Colors = colors; Stops = stops; }
        }

        // The renderings' CSS gradients (#rrggbbaa → 0xAARRGGBB), bottom layer first.
        static readonly Haze[] HazeCool =
        {
            new Haze(1380f, 400f, 560f, 380f, new[] { 0xE6FFFFFFu, 0xB3E9EEFFu, 0x40C9D4FFu, 0x00FFFFFFu }, new[] { 0f, 0.32f, 0.58f, 0.78f }),
        };
        static readonly Haze[] HazeSwitch =
        {
            new Haze(1720f, 430f, 280f, 240f, new[] { 0x33FF9AA3u, 0x00FF9AA3u }, new[] { 0f, 0.7f }),
            new Haze(1150f, 450f, 280f, 240f, new[] { 0x338FD3FFu, 0x008FD3FFu }, new[] { 0f, 0.7f }),
            new Haze(1430f, 440f, 640f, 400f, new[] { 0xE0FFFFFFu, 0xA6EEF0FFu, 0x40D9DCF0u, 0x00FFFFFFu }, new[] { 0f, 0.34f, 0.6f, 0.8f }),
        };

        /// <summary>A console's picture: its view (the staged shot at the stage's size, or the card art rounded) while it loads and after.</summary>
        sealed class Picture
        {
            public ImageView View;
            public ImageCache.Request Request;
        }

        readonly Theme th;
        /// <summary>The two hazes (made at first use: the cool one, the Switch's tinted one).</summary>
        readonly ImageView[] hazes = new ImageView[2];
        readonly Dictionary<string, Picture> pictures = new Dictionary<string, Picture>();
        string id;
        int haze = -1;

        public ConsoleStage(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
        }

        public void SetSize(int w, int h) => Size2D = new Size2D(w, h);

        public void Show(Console c)
        {
            if (c.Id == id) return;
            id = c.Id;
            ShowHaze(c.Id == "switch" ? 1 : 0);
            foreach (var kv in pictures) if (kv.Key != c.Id) kv.Value.View.Hide();
            PictureOf(c)?.View.Show();
        }

        /// <summary>No console to show.</summary>
        public void Clear()
        {
            id = null;
            ShowHaze(-1);
            foreach (var p in pictures.Values) p.View.Hide();
        }

        /// <summary>Memory: the pictures go (the hazes too); <see cref="Show"/> and <see cref="Warm"/> load them again.</summary>
        public void DropPictures()
        {
            id = null;
            haze = -1;
            foreach (var p in pictures.Values) { p.Request?.Cancel(); Remove(p.View); Ui.DisposeTree(p.View); }
            pictures.Clear();
            for (int i = 0; i < hazes.Length; i++)
            {
                if (hazes[i] == null) continue;
                Remove(hazes[i]);
                Ui.DisposeTree(hazes[i]);
                hazes[i] = null;
            }
        }

        /// <summary>
        /// Built ahead: every console's picture loaded at the stage's size (hidden but for the shown one), so the first move
        /// onto a console finds it decoded, and both hazes painted; [done] when the pictures are there.
        /// </summary>
        public void Warm(IReadOnlyList<Console> consoles, System.Action done)
        {
            for (int k = 0; k < hazes.Length; k++) HazeView(k);
            var views = consoles.Select(PictureOf).Where(p => p != null).Select(p => p.View).Where(v => !v.IsResourceReady()).ToList();
            int left = views.Count;
            if (left == 0) { done(); return; }
            foreach (var v in views)
            {
                EventHandler<ImageView.ResourceReadyEventArgs> ready = null;
                ready = (s, e) =>
                {
                    v.ResourceReady -= ready;
                    if (--left == 0) Ui.Safe("console pictures ready", done);
                };
                v.ResourceReady += ready;
            }
        }

        /// <summary>[c]'s picture (made and loaded at first use, hidden), or null when it has neither a staged shot nor card art.</summary>
        Picture PictureOf(Console c)
        {
            if (pictures.TryGetValue(c.Id, out var known)) return known;
            var shot = GamesRepo.ShotUrl(c.Id);
            var url = shot ?? GamesRepo.ArtUrl(c.Id);
            if (url == null) return null;
            var p = new Picture();
            int w, h;
            if (shot != null)
            {
                w = (int)th.Px(W);
                h = (int)th.Px(H);
                p.View = Basics.Placed(new ImageView());
                p.View.Size2D = new Size2D(w, h);
            }
            else
            {
                w = (int)th.Px(CardW);
                h = (int)th.Px(CardH);
                var card = Basics.Placed(new RoundImage());
                card.Position2D = new Position2D((int)th.Px(CardX - X), (int)th.Px(CardY - Y));
                card.Shape(w, h, th.PanelRadius, th.PlaceholderTop, th.PlaceholderBottom);
                p.View = card;
            }
            p.View.Hide();
            Add(p.View);
            pictures[c.Id] = p;
            var view = p.View;
            p.Request = ImageCache.Load(url, w, h, false, f =>
            {
                p.Request = null;
                if (f == null || !view.HasBody()) return;
                if (view is RoundImage rounded) rounded.Set(f); else view.ResourceUrl = f;
            });
            return p;
        }

        void ShowHaze(int k)
        {
            haze = k;
            for (int i = 0; i < hazes.Length; i++) if (hazes[i] != null) PlayPages.Shown(hazes[i], i == k);
            if (k >= 0) HazeView(k).Show();
        }

        /// <summary>Haze [k]'s view (made at first use, under the pictures, hidden unless it is the shown one); its picture is painted off the UI thread.</summary>
        ImageView HazeView(int k)
        {
            if (hazes[k] != null) return hazes[k];
            var v = hazes[k] = Basics.Placed(new ImageView());
            v.Size2D = new Size2D((int)th.Px(W), (int)th.Px(H));
            PlayPages.Shown(v, k == haze);
            Add(v);
            v.LowerToBottom();
            var layers = k == 1 ? HazeSwitch : HazeCool;
            var name = k == 1 ? "design_haze_switch" : "design_haze_cool";
            Task.Run(() => Shapes.Painted(name, (int)W, (int)H, 0f, (u, t) => HazeAt(layers, X + u * W, Y + t * H)))
                .ContinueWith(painted =>
                {
                    if (painted.IsFaulted) { Diag.Note("play: haze " + painted.Exception?.GetBaseException().Message); return; }
                    Ui.Post(() => { if (v.HasBody()) v.ResourceUrl = painted.Result; });
                });
            return v;
        }

        /// <summary>
        /// The hazes at canvas point ([x], [y]) drawn bottom first (src-over), as Android's stage draws them: each a radial
        /// gradient of radius rx stretched to ry vertically (its local matrix), its colours interpolated unpremultiplied
        /// (Skia's default) and clamped after the last stop. Unpremultiplied ARGB.
        /// </summary>
        static uint HazeAt(Haze[] layers, float x, float y)
        {
            float a = 0f, r = 0f, g = 0f, b = 0f; // premultiplied
            foreach (var h in layers)
            {
                float dx = (x - h.Cx) / h.Rx, dy = (y - h.Cy) / h.Ry;
                uint c = StopColor(h, (float)Math.Sqrt(dx * dx + dy * dy));
                float ca = (c >> 24) / 255f, keep = 1f - ca;
                r = ((c >> 16) & 255) * ca + r * keep;
                g = ((c >> 8) & 255) * ca + g * keep;
                b = (c & 255) * ca + b * keep;
                a = ca + a * keep;
            }
            if (a <= 0f) return 0;
            uint Ch(float v) => (uint)Math.Max(0, Math.Min(255, (int)Math.Round(v / a)));
            return (uint)Math.Round(a * 255) << 24 | Ch(r) << 16 | Ch(g) << 8 | Ch(b);
        }

        static uint StopColor(Haze h, float t)
        {
            var s = h.Stops;
            if (t <= s[0]) return h.Colors[0];
            for (int i = 0; i + 1 < s.Length; i++)
                if (t <= s[i + 1]) return Basics.Mix(h.Colors[i], h.Colors[i + 1], (t - s[i]) / Math.Max(s[i + 1] - s[i], 1e-6f));
            return h.Colors[h.Colors.Length - 1];
        }
    }

    /// <summary>
    /// A glyph of the page (the pad left of the console's name, in the panel), tinted with the ink (Android's Glyph: a
    /// vector drawable at the view's bounds). Tizen: the drawable is res/images/icon_&lt;name&gt;.png, whose viewport fills only
    /// the middle <see cref="IconFill"/> of the picture (tools/assets/specs/icons.py), so the picture is that much larger
    /// than the view and centred on it.
    /// </summary>
    sealed class Glyph : View, ISized
    {
        /// <summary>The share of an icon picture its drawable's viewport fills (icons.py: 86 %, centred).</summary>
        const float IconFill = 0.86f;
        readonly ImageView icon;

        public Glyph(Theme th, string name)
        {
            Ui.TopLeftPlaced(this);
            icon = Basics.Placed(new ImageView(Ui.Res(Ui.Icon(name))));
            Basics.Tint(icon, th.Ink);
            Add(icon);
        }

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            Place(icon, w / 2f, h / 2f, Math.Min(w, h));
        }

        /// <summary>Places icon picture [v] so its drawable fills a [size] px square centred on ([cx], [cy]) (Android's drawIcon).</summary>
        public static void Place(ImageView v, float cx, float cy, float size)
        {
            int s = (int)Math.Round(size / IconFill);
            v.Size2D = new Size2D(s, s);
            v.Position2D = new Position2D((int)Math.Round(cx - s / 2f), (int)Math.Round(cy - s / 2f));
        }
    }

    /// <summary>„● Bereit · HDMI 3“: a 12 px dot (`ready` while ready or online, else `inactive`) 12 px before the text (body_large).</summary>
    sealed class StateLine : View, ISized
    {
        readonly Theme th;
        readonly ImageView dot;
        readonly BaselineText text;
        uint color;

        public StateLine(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            dot = Basics.Picture("design_dot_22.png", (int)th.Px(12f), (int)th.Px(12f));
            Add(dot);
            text = new BaselineText(th.BodyLarge, th.Ink);
            Add(text);
            Bind("", false);
        }

        /// <summary>Distance from the view's top to the baseline, and the view's height.</summary>
        public float Ascent => Fonts.Ascent(th.BodyLarge);
        public int BoxHeight => text.BoxHeight;

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            text.Place(th.Px(24f), Ascent, w - th.Px(24f));
            // The rendering's dot sits 2 px above the baseline (its centre 8 px above it).
            float d = th.Px(12f);
            dot.Position2D = new Position2D((int)Math.Round(th.Px(6f) - d / 2), (int)Math.Round(Ascent - th.Px(8f) - d / 2));
        }

        public void Bind(string s, bool on)
        {
            uint c = on ? th.Ready : th.Inactive;
            if (c != color) { color = c; Basics.Tint(dot, c); }
            s = s ?? "";
            PlayPages.Shown(dot, s.Length > 0);
            text.Set(s);
        }
    }

    /// <summary>
    /// A console of the Spielen row (renderings 16): its glyph (26 px), name (body) and a 12 px state dot, 64 px tall,
    /// `calm`; the shown console's pill `chosen` with its name bold, the focused one the light seam. Its width comes from
    /// <see cref="WidthFor"/> (the bold name, so nothing moves when it is chosen). Tizen: the two weights are two labels
    /// swapped by visibility (no text work for a focus); the dot follows the shown one.
    /// </summary>
    sealed class ConsolePill : FocusItem
    {
        // The rendering's pill: 24 in, the 26 px glyph, 12 to the name, 14 to the dot (12 px), 30 to the end.
        const float PadL = 24f, IconSize = 26f, Gap = 12f, DotGap = 14f, DotSize = 12f, PadR = 30f;
        readonly ImageView fill, icon, dot;
        readonly BaselineText regular, bold;
        Console console;
        bool chosen;
        string iconName, label = "";
        float regularW, boldW, fillRadius = -1f;
        uint tint, dotColor;

        public ConsolePill(Theme th) : base(th, seam: true)
        {
            FairyX = 0.9f;
            FairyY = 0f;
            FairyScale = 0.4f;
            fill = AddOver(Basics.Placed(new ImageView()));
            icon = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(icon, th.Ink);
            regular = AddOver(new BaselineText(th.Body, th.Ink, 400));
            bold = AddOver(new BaselineText(th.Body, th.Ink, 600));
            dot = AddOver(Basics.Picture("design_dot_22.png", (int)th.Px(DotSize), (int)th.Px(DotSize)));
        }

        public Console Console
        {
            get => console;
            set
            {
                console = value;
                var n = value?.Name ?? "";
                if (n != label)
                {
                    label = n;
                    Name = n;
                    regular.Set(n);
                    bold.Set(n);
                    regularW = Basics.Measure(n, Th.Body, 400);
                    boldW = Basics.Measure(n, Th.Body, 600);
                }
                string ic;
                switch (value?.Id)
                {
                    case "ps5": ic = "console_tower"; break;
                    case "switch": ic = "console_handheld"; break;
                    case "xbox": ic = "console_box"; break;
                    default: ic = "sports_esports"; break;
                }
                if (ic != iconName) { iconName = ic; icon.ResourceUrl = Ui.Res(Ui.Icon(ic)); }
                uint c = value != null && PlayPages.Active(value) ? Th.Ready : Th.Inactive;
                if (c != dotColor) { dotColor = c; Basics.Tint(dot, c); }
                Restyle();
            }
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); }
        }

        public float WidthFor() => Th.Px(PadL + IconSize + Gap + DotGap + DotSize + PadR) + Basics.Measure(label, Th.Body, 600);

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float x = BoxX + Th.Px(PadL), cy = BoxY + BoxH / 2, tx = x + Th.Px(IconSize + Gap), base_ = cy + Th.Body * 0.36f;
            Glyph.Place(icon, x + Th.Px(IconSize) / 2, cy, Th.Px(IconSize));
            regular.Place(tx, base_, BoxX + BoxW - tx);
            bold.Place(tx, base_, BoxX + BoxW - tx);
            Restyle();
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            PlayPages.Shown(fill, !Focused);
            SolidInk(Th.Ink, icon, regular, bold);
            uint want = chosen ? Th.Chosen : Th.Calm;
            if (want != tint) { tint = want; Basics.Tint(fill, want); }
            bool heavy = Focused || chosen;
            PlayPages.Shown(bold, heavy);
            PlayPages.Shown(regular, !heavy);
            if (BoxW <= 0) return;
            float tx = BoxX + Th.Px(PadL + IconSize + Gap), d = Th.Px(DotSize);
            float cx = tx + (heavy ? boldW : regularW) + Th.Px(DotGap + DotSize / 2), cy = BoxY + BoxH / 2;
            int l = (int)Math.Round(cx - d / 2), t = (int)Math.Round(cy - d / 2);
            if (dot.PositionX != l || dot.PositionY != t) dot.Position2D = new Position2D(l, t);
        }
    }

    /// <summary>
    /// A game of „Zuletzt gespielt auf …“ (renderings 16): its picture 16:9 ([picH] high, the rim around it only), the title
    /// (body, 600) 36 px and „Gestern · 42 Std.“ (caption, muted) 66 px under it. Without a picture the design's
    /// placeholder gradient.
    /// </summary>
    sealed class GameCard : FocusItem, IHasPictures
    {
        /// <summary>Room under the picture for the title and the line under it (design px).</summary>
        public const float Caption = 76f;
        readonly float picH;
        readonly RoundImage picture;
        readonly BaselineText title, meta;

        public GameCard(Theme th, float picH) : base(th)
        {
            this.picH = picH;
            FairyX = 0.95f;
            FairyY = 0.04f;
            picture = AddUnder(new RoundImage());
            title = AddOver(new BaselineText(th.Body, th.Ink, 600));
            meta = AddOver(new BaselineText(th.Caption, th.Muted));
        }

        /// <summary>Shows [g] ([playing]: it runs now); its picture is loaded at the card's size.</summary>
        public void Bind(PlayedTitle g, bool playing)
        {
            Payload = g;
            Name = g?.Name ?? "";
            title.Set(g?.Name ?? "");
            meta.Set(g != null ? PlayPages.PlayedMeta(g, playing) : "");
            LoadPicture(g?.ImageUrl, (int)BoxW, (int)picH, f => picture.Set(f));
        }

        public void DropPictures() => picture.Set(null);

        /// <summary>The shape is the picture; the texts lie under it, inside the view.</summary>
        protected override void Sized()
        {
            BoxH = picH;
            Basics.Frame(picture, BoxX, BoxY, BoxW, picH);
            picture.Shape((int)BoxW, (int)picH, Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
            title.Place(BoxX, BoxY + picH + Th.Px(36f), BoxW);
            meta.Place(BoxX, BoxY + picH + Th.Px(66f), BoxW);
        }
    }

    /// <summary>A console card of the row (05): its colour, name and "Bereit · HDMI 1"; [tall] (29): with "Details ›".</summary>
    sealed class DeviceCard : FocusItem
    {
        readonly bool tall;
        readonly ImageView bg;
        readonly BaselineText name, state, link;
        Console console;
        uint tint;

        public DeviceCard(Theme th, bool tall = false) : base(th)
        {
            this.tall = tall;
            FairyX = 0.95f;
            FairyY = 0.04f;
            FairyScale = 0.5f;
            bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            name = AddOver(new BaselineText(th.Section, th.Light, 700));
            state = AddOver(new BaselineText(tall ? th.Body : th.Caption, th.Light));
            if (tall)
            {
                link = AddOver(new BaselineText(th.Caption, th.Light, 600));
                link.Set(T("action.details") + "  ›");
            }
            Recolor(th.ConsoleCard);
        }

        public Console Console
        {
            get => console;
            set
            {
                console = value;
                Name = value?.Name ?? "";
                name.Set(value?.Name ?? "");
                state.Set(value != null ? PlayPages.StateLine(value) : "");
                Recolor(value != null ? PlayPages.ConsoleColor(value) : Th.ConsoleCard);
            }
        }

        void Recolor(uint c)
        {
            if (c == tint) return;
            tint = c;
            Basics.Tint(bg, c);
        }

        protected override void Sized()
        {
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float w = BoxW - Th.Px(56f);
            if (tall)
            {
                // render.py source-grid: name at 80, state at 128, "Details ›" at 204 of 240, 28 px in.
                float x = BoxX + Th.Px(28f);
                name.Place(x, BoxY + Th.Px(80f), w);
                state.Place(x, BoxY + Th.Px(128f), w);
                link.Place(x, BoxY + Th.Px(204f), w);
            }
            else
            {
                // render.py library "device": name at 82, state at 126 of 200, 24 px in.
                float x = BoxX + Th.Px(24f);
                name.Place(x, BoxY + Th.Px(82f), w);
                state.Place(x, BoxY + Th.Px(126f), w);
            }
        }
    }
}
