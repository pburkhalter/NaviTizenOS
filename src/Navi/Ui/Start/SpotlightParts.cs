using System;
using System.Collections.Generic;
using Navi.Core.Summary;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Start
{
    // The full-screen Start's pieces (Android's ui/start/SpotlightParts.kt; SpotlightStart): the page dots, the words over the
    // picture and the picture itself. The menu's entries are the kit's LinkPill. Every view is made with the page; a slide
    // only binds texts, pictures and visibility.

    /// <summary>The page dots (Android's Dots): one per slide, the shown one bright; none for a single slide.</summary>
    sealed class SpotlightDots : View
    {
        const int Max = 10;
        readonly Theme th;
        readonly List<ImageView> dots = new List<ImageView>();
        int total = -1, active = -2;
        static readonly uint Bright = 0xFFF6F8FA, Dim = 0x80C0C9D1;

        public SpotlightDots(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            int d = (int)Math.Round(th.Px(9f));
            for (int i = 0; i < Max; i++)
            {
                var v = Basics.Picture("design_dot_22.png", d, d);
                v.Hide();
                Add(v);
                dots.Add(v);
            }
        }

        /// <summary>[count] dots across [width], centred on [cy]; [selected] bright (−1: none).</summary>
        public void Show(int count, int selected, float width, float cy)
        {
            if (total == count && active == selected) return;
            total = count;
            active = selected;
            int n = count < 2 ? 0 : Math.Min(Max, count);
            float pitch = th.Px(21f), d = th.Px(9f), x = (width - (n - 1) * pitch) / 2f;
            for (int i = 0; i < dots.Count; i++)
            {
                var v = dots[i];
                if (i >= n) { v.Hide(); continue; }
                Basics.Frame(v, x + i * pitch - d / 2, cy - d / 2, d, d);
                Basics.Tint(v, i == selected ? Bright : Dim);
                v.Show();
            }
            Ui.Describe(this, selected >= 0 && count > 0 ? T("start.fullscreen.pages", selected + 1, count) : "");
        }
    }

    /// <summary>
    /// The words over the picture (Android's Caption): what it is (Film, Serie, Live-TV with a warm dot), the title large,
    /// one line of detail, and above it the progress of what was started. Placed from the bottom: the detail's baseline 257
    /// above the screen's bottom (34 higher with the progress).
    /// </summary>
    sealed class SpotlightCaption : View
    {
        readonly Theme th;
        readonly BaselineText kind, title, detail;
        readonly ImageView track, bar, live;
        const float TitlePx = 116f, KindPx = 25f, DetailPx = 29f;

        public SpotlightCaption(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D(Ui.W, Ui.H);
            kind = Add(new BaselineText(th.Px(KindPx), 0xFFDCE2EA, 500));
            title = Add(new BaselineText(th.Px(TitlePx), 0xFFF6F8FA, 700));
            detail = Add(new BaselineText(th.Px(DetailPx), 0xFFD5DCE6));
            track = Add(Basics.NinePatch(Basics.Bar(4)));
            bar = Add(Basics.NinePatch(Basics.Bar(4)));
            Basics.Tint(track, 0x55FFFFFF);
            Basics.Tint(bar, 0xFFF6F8FA);
            int d = (int)Math.Round(th.Px(10f));
            live = Add(Basics.Picture("design_dot_22.png", d, d));
            Basics.Tint(live, 0xFFFFC181);
            track.Hide();
            bar.Hide();
            live.Hide();
        }

        new T Add<T>(T v) where T : View
        {
            base.Add(v);
            return v;
        }

        public void Bind(DestinationSummary item)
        {
            if (item == null) return;
            float x = th.Px(96f), h = Ui.H, maxW = Math.Min(Ui.W - 2 * x, th.Px(1060f));
            bool progress = item.Progress >= 0f && item.Progress <= 1f && item.ImageShape != ArtShape.Square;
            float b = h - th.Px(257f);
            if (progress)
            {
                float y = b - th.Px(5f), w = th.Px(360f), bh = th.Px(4f);
                Basics.Frame(track, x, y, w, bh);
                track.Show();
                float bw = w * item.Progress;
                if (bw >= 1f) { Basics.Frame(bar, x, y, Math.Max(bh, bw), bh); bar.Show(); } else bar.Hide();
                b -= th.Px(34f);
            }
            else { track.Hide(); bar.Hide(); }
            detail.Set(Basics.Fit(item.Detail, th.Px(DetailPx), 400, maxW));
            detail.Place(x, b, maxW);
            float titleY = b - th.Px(string.IsNullOrWhiteSpace(item.Detail) ? 28f : 64f);
            title.Set(Basics.Fit(item.Title, th.Px(TitlePx), 700, maxW));
            title.Place(x, titleY, maxW);
            float kindY = titleY - th.Px(119f);
            bool isLive = item.Actions.Count > 0 && item.Actions[0].Id.StartsWith(SpotlightSummaries.Channel, StringComparison.Ordinal);
            if (isLive)
            {
                float d = th.Px(10f);
                Basics.Frame(live, x, kindY - th.Px(8f) - d / 2, d, d);
                live.Show();
            }
            else live.Hide();
            kind.Set(item.Status);
            kind.Place(x + (isLive ? th.Px(21f) : 0f), kindY, maxW);
        }
    }

    /// <summary>
    /// The full-screen picture (Android's Wallpaper): the content's picture cropped to the screen under three shades (the
    /// top, the bottom, the left where the words stand), an album's cover large at the right over a soft copy of itself.
    /// Tizen (API 5 has no blur): the soft copy is the picture decoded tiny and stretched over the screen (DALi's box
    /// decode, the GPU's linear filter), the shades one small baked picture stretched (<see cref="Shapes.Painted"/>).
    /// </summary>
    sealed class SpotlightWallpaper : View
    {
        /// <summary>An album's backdrop: decoded this small (≈ Android's 1/8 of 1840, box-blurred), stretched over the screen.</summary>
        const int SoftW = 48, SoftH = 27;
        /// <summary>The shades' picture (stretched; gradients only).</summary>
        const int ShadeW = 192, ShadeH = 108;
        readonly Theme th;
        readonly ImageView backdrop, shade;
        readonly RoundImage square;
        ImageCache.Request wallReq, coverReq;
        string imageKey, shown;
        bool? shadeAlbum;
        int asked;

        /// <summary>Its picture came (or failed, or there is none): the page checks whether it is loaded.</summary>
        public Action OnPicture;

        public SpotlightWallpaper(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D(Ui.W, Ui.H);
            BackgroundColor = Colors.C(0xFF0B0D12);
            backdrop = Basics.Placed(new ImageView());
            backdrop.Size2D = new Size2D(Ui.W, Ui.H);
            backdrop.ResourceReady += (s, e) => Ui.Safe("spotlight picture", Ready);
            Add(backdrop);
            shade = Basics.Placed(new ImageView());
            shade.Size2D = new Size2D(Ui.W, Ui.H);
            Add(shade);
            square = new RoundImage();
            int size = (int)Math.Round(th.Px(500f));
            Add(square);
            Basics.Frame(square, Ui.W - th.Px(174f) - size, (Ui.H - size) / 2f - th.Px(40f), size, size);
            square.Shape(size, size, th.Px(12f), 0xFF171D28, 0xFF171D28);
            square.Hide();
            Shade(false);
        }

        /// <summary>The picture asked for is shown (or failed), or there is none.</summary>
        public bool Loaded => wallReq == null && (shown == null || readyFor == shown);
        string readyFor;

        void Ready()
        {
            readyFor = shown;
            OnPicture?.Invoke();
        }

        /// <summary>The three shades in one picture: an album's left one a little darker.</summary>
        void Shade(bool album)
        {
            if (shadeAlbum == album) return;
            shadeAlbum = album;
            uint left = album ? 0xEE090D17u : 0xD9080B11u;
            Shapes.Get(() => Shapes.Painted("spot_shade_" + (album ? "album" : "wide"), ShadeW, ShadeH, 0f, (u, v) =>
            {
                uint c = 0;
                c = Over(c, Basics.Mix(0xCC090D13, 0x00090D13, v / 0.34f));
                c = Over(c, Basics.Mix(0xF7080B10, 0x00080B10, (1f - v) / 0.60f));
                c = Over(c, Basics.Mix(left, 0x00090D17, u / 0.80f));
                return c;
            }), u => { if (shade.HasBody() && shadeAlbum == album) shade.ResourceUrl = u; });
        }

        /// <summary>[top] over [under] (straight alpha, as Android's paints are drawn one over the other).</summary>
        static uint Over(uint under, uint top)
        {
            float ta = (top >> 24) / 255f, ua = (under >> 24) / 255f, a = ta + ua * (1 - ta);
            if (a <= 0f) return 0;
            uint Ch(int sh) => (uint)Math.Round((((top >> sh) & 255) * ta + ((under >> sh) & 255) * ua * (1 - ta)) / a) & 255;
            return ((uint)Math.Round(a * 255) << 24) | (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
        }

        /// <summary>Nothing is fetched or shown any more (the page's pictures go behind another app).</summary>
        public void Clear()
        {
            wallReq?.Cancel();
            coverReq?.Cancel();
            wallReq = coverReq = null;
            imageKey = null;
            shown = readyFor = null;
            asked++;
            backdrop.ResourceUrl = "";
            square.Set(null);
        }

        public void Bind(DestinationSummary summary)
        {
            var next = (summary?.Image ?? "") + "|" + (summary?.ImageShape ?? ArtShape.Wide);
            if (next == imageKey) return;
            Clear();
            imageKey = next;
            bool album = summary?.ImageShape == ArtShape.Square;
            Shade(album);
            var url = summary?.Image;
            if (album && url != null) square.Show(); else square.Hide();
            if (url == null) { OnPicture?.Invoke(); return; }
            // An album's backdrop (and an app's banner, wave 5a): a soft colour field anyway; a wide picture at the screen's size.
            bool soft = album;
            int ask = asked;
            int w = soft ? 480 : Math.Min(1920, Ui.W), h = soft ? 270 : Math.Min(1080, Ui.H);
            wallReq = ImageCache.Load(url, w, h, false, f =>
            {
                if (ask != asked || !backdrop.HasBody()) return;
                wallReq = null;
                if (f == null) { OnPicture?.Invoke(); return; }
                shown = f;
                Picture(backdrop, f, soft ? SoftW : Ui.W, soft ? SoftH : Ui.H);
                if (backdrop.IsResourceReady()) Ready();
            });
            if (album)
            {
                int size = (int)Math.Round(th.Px(500f));
                coverReq = ImageCache.Load(url, size, size, false, f =>
                {
                    if (ask != asked || !square.HasBody()) return;
                    coverReq = null;
                    square.Set(f);
                });
            }
        }

        /// <summary>[file] decoded at [dw] × [dh] (cropped to fill), stretched over the view's size by the GPU.</summary>
        static void Picture(ImageView v, string file, int dw, int dh)
        {
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(file));
            map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(dw));
            map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(dh));
            map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
            v.Image = map;
        }
    }
}
