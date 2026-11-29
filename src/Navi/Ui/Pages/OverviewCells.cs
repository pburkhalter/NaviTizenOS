using System;
using System.Globalization;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
{
    /*
     * The pieces of the overview views (Android's ui/pages/OverviewCells.kt; docs/design.md of NaviAndroidTV → Overview
     * views; design renderings 01–05): the toolbar's pills, the poster and list cells, the compact view's info line and
     * A–Z bar, the „Darstellung“ panel's tiles, rows and chips. Android draws each with paths and paints; here each is a
     * few retained views made once (design.py's glyphs, fills and bars tinted per use, labels with fixed sizes whose texts
     * are set only when they change, two labels swapped by visibility where a weight follows the focus or a choice; S3's
     * budget, Basics.cs).
     */

    /// <summary>
    /// The design's line icons (Android's Glyphs: 24-unit outlines, 2 units wide, round ends), baked by design.py at the
    /// sizes the cells draw them (`design_glyph_&lt;name&gt;_&lt;size&gt;.png`, white, <see cref="Room"/> px of room around the
    /// icon's box) and tinted per use.
    /// </summary>
    static class Glyphs
    {
        public const int Wide = 0, Poster = 1, List = 2, Compact = 3, Sort = 4, Filter = 5, Star = 6, Check = 7;
        static readonly string[] Names = { "wide", "poster", "list", "compact", "sort", "filter", "star", "check" };
        /// <summary>design.py's GLYPH_ROOM: the picture is the icon's size + 2 × this.</summary>
        public const int Room = 2;

        /// <summary>The icon of a view (in the order of <see cref="LibraryLook"/>).</summary>
        public static int Of(LibraryLook look) => (int)look;

        /// <summary>[kind] at [size] px in [color] (Android's Glyphs.add with Glyphs.paint).</summary>
        public static ImageView Picture(int kind, int size, uint color)
        {
            var v = Basics.Picture($"design_glyph_{Names[kind]}_{size}.png", size + 2 * Room, size + 2 * Room);
            Basics.Tint(v, color);
            return v;
        }

        /// <summary>Puts [v] so its icon's box has its top left at [x], [y] (Android: the path's box at x, y).</summary>
        public static void Place(View v, float x, float y) =>
            v.Position2D = new Position2D((int)Math.Round(x) - Room, (int)Math.Round(y) - Room);
    }

    /// <summary>
    /// A pill of the overview's toolbar (design 01, Android's ToolPill): a view's segment ([segment]: its icon centred, the
    /// light fill when <see cref="Chosen"/>; the group's calm pill lies under the four), or the sort and filter pill (the
    /// calm pill, its icon, <see cref="Label"/> and an optional bold <see cref="Value"/> after " · ": „Filter · Ungesehen“).
    /// </summary>
    sealed class ToolPill : FocusItem
    {
        public const string Sep = " · ";
        readonly bool segment;
        readonly int iconSize;
        readonly ImageView fill, icon;
        readonly BaselineText text, bold;
        string label = "", value = "";
        bool chosen;
        float fillRadius = -1;

        public ToolPill(Theme th, int icon, bool segment) : base(th, seam: true)
        {
            this.segment = segment;
            iconSize = (int)th.Px(segment ? 24f : 22f);
            FairyX = 0.9f; FairyY = 0f; FairyScale = 0.34f;
            fill = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(fill, segment ? th.Primary : th.Calm);
            this.icon = AddOver(Glyphs.Picture(icon, iconSize, th.Ink));
            if (!segment)
            {
                text = AddOver(new BaselineText(th.Caption, th.Ink, 400));
                bold = AddOver(new BaselineText(th.Caption, th.Ink, 600));
            }
            Restyle();
        }

        public string Label
        {
            get => label;
            set { value = value ?? ""; if (value == label) return; label = value; Name = value; Texts(); }
        }

        public string Value
        {
            get => value;
            set { var v = value ?? ""; if (v == this.value) return; this.value = v; Texts(); }
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); }
        }

        /// <summary>The pill's width (design: 18 in, the icon, 10, the text, 22 out).</summary>
        public float WidthFor() => Th.Px(18f + 22f + 10f + 22f) + Basics.Measure(label, Th.Caption) +
            (value.Length == 0 ? 0f : Basics.Measure(Sep, Th.Caption) + Basics.Measure(value, Th.Caption, 600));

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float x = segment ? BoxX + BoxW / 2 - iconSize / 2f : BoxX + Th.Px(18f);
            Glyphs.Place(icon, x, BoxY + BoxH / 2 - iconSize / 2f);
            Texts();
        }

        /// <summary>The label (with " · " when a value follows) and the bold value after it, on the pill's middle.</summary>
        void Texts()
        {
            if (segment || BoxW <= 0) return;
            float base_ = BoxY + BoxH / 2 + Th.Caption * 0.36f, x = BoxX + Th.Px(18f + 22f + 10f);
            var shown = value.Length == 0 ? label : label + Sep;
            text.Set(shown);
            text.Place(x, base_, Basics.Measure(shown, Th.Caption) + Th.Px(4f));
            bold.Set(value);
            bold.Place(x + Basics.Measure(label, Th.Caption) + Basics.Measure(Sep, Th.Caption), base_, Basics.Measure(value, Th.Caption, 600) + Th.Px(4f));
        }

        void Restyle()
        {
            if (!segment || chosen) fill.Show(); else fill.Hide();
        }
    }

    /// <summary>
    /// A poster (design 02; [compact]: 04; Android's PosterCard): the 2:3 picture with rounded corners (the focus rim around
    /// it alone), a badge at its top right (episodes left, „Neu“, ✓ watched; compact: a dot for new), the progress along its
    /// bottom over a soft band, and under it the title and the line ("2021 · 3 Staffeln"; not in compact). Without a
    /// picture the design's placeholder with the title. Tizen: the title on the placeholder is written a UI turn after the
    /// picture went (a cached picture comes back at once while the cell is bound: no text change for it).
    /// </summary>
    sealed class PosterCard : FocusItem, IHasPictures
    {
        /// <summary>What a poster or a list row says about a title's state (design 02–04; Android's Mark).</summary>
        public enum Mark { None, Watched, New, Count }

        /// <summary>The badge of [item] at [now]: watched ✓, „Neu“, a started series' episodes left, or none (Android's markOf).</summary>
        public static Mark MarkOf(MediaItem item, long now)
        {
            if (item.Played) return Mark.Watched;
            if (LibraryView.IsNew(item, now)) return Mark.New;
            if (item.Kind == MediaKind.Series && LibraryView.Started(item)) return Mark.Count;
            return Mark.None;
        }

        readonly bool compact;
        readonly RoundImage picture;
        readonly ImageView band, track, bar, badge, checkBadge, ring, dot;
        readonly BaselineText onPicture, titleText, lineText, newText, countText;
        string title = "", line = "", count = "", image;
        float progress = -1f, pictureH;
        Mark mark = Mark.None;
        bool titleLater;
        readonly Action showTitle;

        public PosterCard(Theme th, bool compact) : base(th)
        {
            this.compact = compact;
            Radius = compact ? th.Px(16f) : th.CardRadius;
            FairyX = 0.92f; FairyY = 0.02f; FairyScale = compact ? 0.4f : 0.46f;
            showTitle = ShowTitle;
            picture = AddUnder(new RoundImage());
            onPicture = AddOver(new BaselineText(th.Body, th.Light, 600, HorizontalAlignment.Center));
            onPicture.Hide();
            band = AddOver(Basics.NinePatch(compact ? "design_band_16_56.9.png" : "design_band_22_56.9.png"));
            track = AddOver(Basics.NinePatch(Basics.Bar(6)));
            bar = AddOver(Basics.NinePatch(Basics.Bar(6)));
            Basics.Tint(track, th.Calm);
            Basics.Tint(bar, th.Light);
            band.Hide(); track.Hide(); bar.Hide();
            if (compact)
            {
                ring = AddOver(Basics.Picture("design_dot_22.png", 21, 21));
                dot = AddOver(Basics.Picture("design_dot_22.png", 16, 16));
                Basics.Tint(ring, Colors.Alpha(th.Ink, 0xB3));
                Basics.Tint(dot, th.Primary);
                ring.Hide(); dot.Hide();
            }
            else
            {
                checkBadge = AddOver(Basics.Picture("design_badge_check.png", 34, 34));
                badge = AddOver(Basics.NinePatch(Basics.Fill(17)));
                Basics.Tint(badge, th.Primary);
                newText = AddOver(new BaselineText(th.Caption, th.Ink, 700, HorizontalAlignment.Center));
                newText.Set(T("badge.new"));
                countText = AddOver(new BaselineText(th.Caption, th.Ink, 700, HorizontalAlignment.Center));
                checkBadge.Hide(); badge.Hide(); newText.Hide(); countText.Hide();
                titleText = AddOver(new BaselineText(th.Body, th.Ink, 600));
                lineText = AddOver(new BaselineText(th.Caption, th.Muted, 400));
            }
        }

        /// <summary>The picture (a local file from ImageCache), null: the placeholder with the title on it.</summary>
        public string Image
        {
            get => image;
            set { image = value; picture.Set(value); OnPicture(); }
        }

        /// <summary>Its picture goes (a trim, a spare): no title is written for it (the next bind loads the picture again).</summary>
        public void DropPictures()
        {
            image = null;
            picture.Set(null);
            onPicture.Hide();
        }

        /// <summary>Shows [item] (null: not loaded yet) at [now] (for „Neu“).</summary>
        public void Bind(MediaItem item, long now)
        {
            var t = item == null ? "" : item.SeriesName ?? item.Title;
            var l = item == null ? "" : MediaText.PosterLine(item);
            var m = item == null ? Mark.None : MarkOf(item, now);
            var p = item != null && LibraryView.Started(item) ? item.Progress : -1f;
            var c = m == Mark.Count ? item.UnplayedCount.ToString(CultureInfo.InvariantCulture) : "";
            if (t == title && l == line && m == mark && p == progress && c == count) return;
            bool marked = m != mark || c != count;
            title = t; line = l; mark = m; progress = p; count = c;
            Name = t;
            OnPicture();
            titleText?.Set(t);
            lineText?.Set(l);
            if (marked) PlaceMark();
            PlaceProgress();
        }

        /// <summary>The rim goes around the picture only (the lines under it stay as they are).</summary>
        protected override (float x, float y, float w, float h, float r) RimShape => (BoxX, BoxY, BoxW, pictureH, Radius);

        protected override void Sized()
        {
            pictureH = BoxW * 1.5f;
            Basics.Frame(picture, BoxX, BoxY, BoxW, pictureH);
            picture.Shape((int)BoxW, (int)pictureH, Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
            float bottom = BoxY + pictureH;
            onPicture.Place(BoxX + BoxW / 2, BoxY + pictureH / 2 + Th.Body * 0.36f, BoxW - Th.Px(24f));
            if (!compact)
            {
                titleText.Place(BoxX, bottom + Th.Px(36f), BoxW);
                lineText.Place(BoxX, bottom + Th.Px(66f), BoxW);
            }
            RimMoved();
            PlaceMark();
            PlaceProgress();
        }

        /// <summary>The title on the placeholder: hidden at once when a picture shows, written a turn later when none does.</summary>
        void OnPicture()
        {
            if (image != null || title.Length == 0) { onPicture.Hide(); return; }
            if (titleLater) return;
            titleLater = true;
            Ui.Post(showTitle);
        }

        void ShowTitle()
        {
            titleLater = false;
            if (!HasBody() || image != null || title.Length == 0) { if (HasBody()) onPicture.Hide(); return; }
            onPicture.Set(title);
            onPicture.Show();
        }

        /// <summary>Top right, 12 px in (design: 34 px pills and the ✓ disc; compact: a 16 px dot in a ring, 18 px in).</summary>
        void PlaceMark()
        {
            if (BoxW <= 0) return;
            float right = BoxX + BoxW, top = BoxY;
            if (compact)
            {
                if (mark != Mark.New) { ring.Hide(); dot.Hide(); return; }
                float cx = right - Th.Px(18f), cy = top + Th.Px(18f);
                Basics.Frame(ring, (float)Math.Round(cx - 10.5f), (float)Math.Round(cy - 10.5f), 21, 21);
                Basics.Frame(dot, (float)Math.Round(cx - 8f), (float)Math.Round(cy - 8f), 16, 16);
                ring.Show(); dot.Show();
                return;
            }
            float s = Th.Px(34f), y = top + Th.Px(12f), r = right - Th.Px(12f);
            if (mark == Mark.Watched)
            {
                checkBadge.Position2D = new Position2D((int)Math.Round(r - s), (int)Math.Round(y));
                checkBadge.Show();
            }
            else checkBadge.Hide();
            if (mark == Mark.New || mark == Mark.Count)
            {
                var label = mark == Mark.New ? newText : countText;
                var other = mark == Mark.New ? countText : newText;
                if (mark == Mark.Count) countText.Set(count);
                float w = Math.Max(s, Basics.Measure(label.Shown, Th.Caption, 700) + Th.Px(20f));
                Basics.Frame(badge, r - w, y, w, s);
                label.Place(r - w / 2, y + s / 2 + Th.Caption * 0.36f, w);
                badge.Show(); label.Show(); other.Hide();
            }
            else { badge.Hide(); newText.Hide(); countText.Hide(); }
        }

        /// <summary>12 px in along the picture's bottom, 6 high, over the band (its rounded top corners lie in its clear part).</summary>
        void PlaceProgress()
        {
            if (BoxW <= 0) return;
            if (progress < 0f) { band.Hide(); track.Hide(); bar.Hide(); return; }
            float bottom = BoxY + pictureH, band56 = Th.Px(56f);
            Basics.Frame(band, BoxX, bottom - band56, BoxW, band56);
            float l = BoxX + Th.Px(12f), w = BoxW - Th.Px(24f), h = Th.Px(6f), y = bottom - Th.Px(12f) - h;
            Basics.Frame(track, l, y, w, h);
            float bw = w * Math.Max(0f, Math.Min(1f, progress));
            if (bw >= 1f) { Basics.Frame(bar, l, y, Math.Max(h, bw), h); bar.Show(); } else bar.Hide();
            band.Show(); track.Show();
        }
    }

    /// <summary>
    /// A row of the list view (design 03, Android's TitleRow): the thumbnail, the title, genre, year, length, ★ rating, the
    /// state (progress and „noch 47 min“, „Neu“, ✓ Gesehen) and ★ for a favourite, in the design's columns (from the row's
    /// left: 588, 848, 968, 1158, 1288); the row's calm fill, focused the light one with the rim.
    /// </summary>
    sealed class TitleRow : FocusItem, IHasPictures
    {
        /// <summary>The design's columns, from the row's left edge (render: 700, 960, 1080, 1270, 1400 − the 112 px margin).</summary>
        const float Genre = 588f, Year = 848f, Length = 968f, Rating = 1158f, Status = 1288f;
        readonly ImageView fill, star, favStar, tick, track, bar, newPill;
        readonly RoundImage thumb;
        readonly BaselineText title, genre, year, length, rating, status, newText;
        MediaItem item;
        string image;
        bool started;
        PosterCard.Mark mark = PosterCard.Mark.None;

        public TitleRow(Theme th) : base(th)
        {
            Radius = th.RowRadius;
            FairyX = 0.985f; FairyY = 0.06f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.RowFill);
            thumb = AddOver(new RoundImage());
            title = AddOver(new BaselineText(th.Body, th.Ink, 600));
            genre = AddOver(new BaselineText(th.Body, th.Muted, 400));
            year = AddOver(new BaselineText(th.Body, th.Muted, 400));
            length = AddOver(new BaselineText(th.Body, th.Muted, 400));
            star = AddOver(Glyphs.Picture(Glyphs.Star, (int)th.Px(20f), th.Muted));
            rating = AddOver(new BaselineText(th.Body, th.Muted, 400));
            track = AddOver(Basics.NinePatch(Basics.Bar(6)));
            bar = AddOver(Basics.NinePatch(Basics.Bar(6)));
            Basics.Tint(track, Colors.Alpha(th.Ink, 0x26));
            Basics.Tint(bar, th.Ink);
            status = AddOver(new BaselineText(th.Caption, th.Muted, 400));
            tick = AddOver(Glyphs.Picture(Glyphs.Check, (int)th.Px(22f), th.Muted));
            newPill = AddOver(Basics.NinePatch(Basics.Fill(17)));
            Basics.Tint(newPill, th.Primary);
            newText = AddOver(new BaselineText(th.Caption, th.Ink, 600));
            newText.Set(T("badge.new"));
            favStar = AddOver(Glyphs.Picture(Glyphs.Star, (int)th.Px(24f), th.Ink));
            Arrange();
        }

        /// <summary>The thumbnail's picture (a local file; null: the `thumb` placeholder).</summary>
        public string Image
        {
            get => image;
            set { image = value; thumb.Set(value); }
        }

        public void DropPictures() => Image = null;

        /// <summary>Shows [it] (null: not loaded yet) at [now] (for „Neu“).</summary>
        public void Bind(MediaItem it, long now)
        {
            item = it;
            Name = it?.Title ?? "";
            title.Set(it == null ? "" : it.SeriesName ?? it.Title);
            genre.Set(it == null || it.Genres.Count == 0 ? "" : it.Genres[0]);
            year.Set(it != null && it.Year > 0 ? it.Year.ToString(CultureInfo.InvariantCulture) : "");
            length.Set(it == null ? "" : MediaText.Length(it));
            rating.Set(it == null ? "" : MediaText.Rating(it.Rating));
            started = it != null && LibraryView.Started(it);
            mark = it == null ? PosterCard.Mark.None : PosterCard.MarkOf(it, now);
            status.Set(started ? MediaText.Remaining(it) : mark == PosterCard.Mark.Watched ? T("status.watched") : "");
            Arrange();
        }

        /// <summary>The thumbnail: 104 × 58 in a 68 px row (5 px in), the same aspect in the other sizes.</summary>
        public static float ThumbW(float rowH, Theme th) => (rowH - th.Px(10f)) * 104f / 58f;

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float h = BoxH - Th.Px(10f), w = ThumbW(BoxH, Th);
            Basics.Frame(thumb, BoxX + Th.Px(5f), BoxY + Th.Px(5f), w, h);
            thumb.Shape((int)w, (int)h, Th.Px(11f), Th.Thumb, Th.Thumb);
            Arrange();
        }

        /// <summary>The texts on the row's line and the state's pieces (the icons sit on the text's line like the design's).</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float X(float v) => BoxX + Th.Px(v);
            float cy = BoxY + BoxH / 2, base_ = cy + Th.Body * 0.36f, sb = cy + Th.Caption * 0.4f;
            float titleX = BoxX + Th.Px(5f) + ThumbW(BoxH, Th) + Th.Px(23f);
            bool shown = item != null;
            foreach (var t in new[] { title, genre, year, length, rating, status }) if (shown) t.Show(); else t.Hide();
            if (!shown) { star.Hide(); favStar.Hide(); tick.Hide(); track.Hide(); bar.Hide(); newPill.Hide(); newText.Hide(); return; }
            title.Place(titleX, base_, X(Genre) - titleX - Th.Px(24f));
            genre.Place(X(Genre), base_, Th.Px(Year - Genre - 24f));
            year.Place(X(Year), base_, Th.Px(Length - Year - 8f));
            length.Place(X(Length), base_, Th.Px(Rating - Length - 8f));
            bool rated = rating.Shown.Length > 0;
            if (rated)
            {
                Glyphs.Place(star, X(Rating), cy - Th.Px(9f));
                star.Show();
                rating.Place(X(Rating + 28f), base_, Th.Px(Status - Rating - 36f));
            }
            else star.Hide();
            // The state: progress and what is left, „Neu“, or ✓ Gesehen.
            if (started)
            {
                float y = cy - Th.Px(3f), w = Th.Px(160f), h = Th.Px(6f);
                Basics.Frame(track, X(Status), y, w, h);
                float bw = w * Math.Max(0f, Math.Min(1f, item.Progress));
                if (bw >= 1f) { Basics.Frame(bar, X(Status), y, Math.Max(h, bw), h); bar.Show(); } else bar.Hide();
                track.Show();
                status.Place(X(Status + 176f), sb, BoxX + BoxW - X(Status + 176f) - Th.Px(60f));
            }
            else { track.Hide(); bar.Hide(); }
            if (!started && mark == PosterCard.Mark.New)
            {
                float pw = Basics.Measure(newText.Shown, Th.Caption, 600) + Th.Px(32f), ph = Th.Px(34f);
                Basics.Frame(newPill, X(Status), cy - ph / 2, pw, ph);
                newText.Place(X(Status) + Th.Px(16f), cy + Th.Caption * 0.36f, pw - Th.Px(16f));
                newPill.Show(); newText.Show();
            }
            else { newPill.Hide(); newText.Hide(); }
            if (!started && mark == PosterCard.Mark.Watched)
            {
                Glyphs.Place(tick, X(Status), cy - Th.Px(9f));
                tick.Show();
                status.Place(X(Status + 30f), sb, BoxX + BoxW - X(Status + 30f) - Th.Px(60f));
            }
            else tick.Hide();
            if (item.Favorite) { Glyphs.Place(favStar, BoxX + BoxW - Th.Px(26f + 24f), cy - Th.Px(12f)); favStar.Show(); } else favStar.Hide();
        }

        protected override void OnFocus(bool on) => Basics.Tint(fill, on ? Th.FocusFill : Th.RowFill);
    }

    /// <summary>
    /// The compact view's line above the grid (design 04, Android's InfoLine): the focused title (section size, bold) and,
    /// 22 px after it, its facts in the body size, muted, with the rating's ★ ("2021 · 1 h 52 min · Abenteuer · ★ 7,4 ·
    /// noch 1 h 18 min"). Its baseline lies <see cref="BaselineY"/> below its top. Tizen: three labels (the title, the facts
    /// before the ★, the rating with what follows); the page shows a focused title a tick after the key (S3's budget).
    /// </summary>
    sealed class InfoLine : View, ISized
    {
        readonly Theme th;
        readonly BaselineText title, before, after;
        readonly ImageView star;
        /// <summary>The item shown (the same again costs nothing).</summary>
        MediaItem shown;
        bool any;
        int width;

        public InfoLine(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            title = new BaselineText(th.Section, th.Ink, 700);
            before = new BaselineText(th.Body, th.Muted, 400);
            after = new BaselineText(th.Body, th.Muted, 400);
            star = Glyphs.Picture(Glyphs.Star, (int)th.Px(18f), th.Muted);
            Add(title); Add(before); Add(star); Add(after);
            Show(null, 0);
        }

        /// <summary>The baseline below the view's top (the page puts the view's top this far above it).</summary>
        public float BaselineY => th.Px(40f);

        /// <summary>Below the baseline: the view ends this far under it.</summary>
        public float Descent => Fonts.Descent(th.Section);

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            if (w == width) return;
            width = w;
            if (shown != null) Show(shown, Clock.NowMs, force: true);
        }

        /// <summary>Shows [item]'s facts (null: nothing).</summary>
        public void Show(MediaItem item, long now, bool force = false)
        {
            if (item == shown && !force && any) return;
            shown = item;
            any = true;
            if (item == null) { title.Hide(); before.Hide(); after.Hide(); star.Hide(); return; }
            string state = LibraryView.Started(item) ? MediaText.Remaining(item)
                : item.Played ? T("status.watched")
                : LibraryView.IsNew(item, now) ? T("badge.new") : "";
            var head = MediaText.Join(item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "", MediaText.Length(item),
                item.Genres.Count > 0 ? item.Genres[0] : "");
            var rating = MediaText.Rating(item.Rating);
            var b = rating.Length == 0 ? MediaText.Join(head, state) : head.Length == 0 ? "" : head + ToolPill.Sep;
            var a = rating.Length == 0 ? "" : state.Length == 0 ? rating : rating + ToolPill.Sep + state;
            // The parts' places for this text and width (Android's place(): measured, not asked of DALi).
            float base_ = BaselineY;
            var fitted = Basics.Fit(item.SeriesName ?? item.Title, th.Section, 700, Math.Max(1, width) * 0.45f);
            title.Set(fitted);
            float titleW = Basics.Measure(fitted, th.Section, 700);
            title.Place(0, base_, titleW + th.Px(4f));
            float beforeX = titleW + th.Px(22f);
            before.Set(b);
            float beforeW = Basics.Measure(b, th.Body);
            before.Place(beforeX, base_, beforeW + th.Px(4f));
            title.Show(); before.Show();
            if (a.Length == 0) { star.Hide(); after.Hide(); return; }
            float ratingX = beforeX + beforeW + th.Px(24f);
            // The star (18 px) on the line like the design's (vertical-align −1 px), 6 px before the number.
            Glyphs.Place(star, ratingX - th.Px(24f), base_ - th.Px(17f));
            after.Set(a);
            after.Place(ratingX, base_, Math.Max(1f, width - ratingX));
            star.Show(); after.Show();
        }
    }

    /// <summary>
    /// The compact view's A–Z bar at the right edge (design 04, Android's LetterBar): '#' and A–Z on a calm pill, the
    /// current letter on a light circle (it follows the focused title; Up/Down here move it, <see cref="OnMove"/> jumps the
    /// grid); the focus rim goes around the whole bar. Tizen: the 27 letters are one multi-line label set once; the current
    /// one is a bold label on its circle over it (one text change when it moves).
    /// </summary>
    sealed class LetterBar : FocusItem
    {
        int current;
        /// <summary>Up/Down moved the letter to the position given.</summary>
        public Action<int> OnMove;
        readonly ImageView calm, circle;
        readonly TextLabel letters;
        readonly BaselineText bold;
        float circleRadius = -1;

        public LetterBar(Theme th) : base(th)
        {
            Name = T("letters");
            FairyX = 0.2f; FairyY = 0f; FairyScale = 0.36f;
            calm = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(calm, th.Calm);
            circle = AddOver(Basics.NinePatch(Basics.Fill(th.Px(20f))));
            Basics.Tint(circle, th.Primary);
            letters = AddOver(Basics.Placed(new TextLabel()));
            letters.PixelSize = th.Caption;
            letters.MultiLine = true;
            letters.HorizontalAlignment = HorizontalAlignment.Center;
            letters.TextColor = Colors.C(th.Ink);
            Fonts.Apply(letters, Basics.Weight(500));
            letters.Text = string.Join("\n", Array.ConvertAll(Letters.All, c => c.ToString()));
            BaselineText.Changes++;
            bold = AddOver(new BaselineText(th.Caption, th.Ink, 700, HorizontalAlignment.Center));
            bold.Set(Letters.All[0].ToString());
            Keys = Step;
        }

        /// <summary>The highlighted letter's position in <see cref="Letters.All"/>.</summary>
        public int Current
        {
            get => current;
            set { if (value == current) return; current = value; PlaceCurrent(); }
        }

        /// <summary>Up/Down move the letter; Up from '#' leaves the bar (the toolbar above), Down at 'Z' stays.</summary>
        bool Step(string k)
        {
            int to = k == "Up" ? current - 1 : k == "Down" ? current + 1 : int.MinValue;
            if (to == int.MinValue || to < 0) return false;
            if (to < Letters.All.Length) { Current = to; OnMove?.Invoke(to); }
            return true;
        }

        float Pitch => (BoxH - Th.Px(28f)) / Letters.All.Length;

        protected override void Sized()
        {
            Radius = BoxW / 2;
            Basics.SetNinePatch(calm, Basics.Fill(Radius));
            Basics.Frame(calm, BoxX, BoxY, BoxW, BoxH);
            // One line per letter, [Pitch] apart, the first baseline at the first letter's centre + 0.36 × size.
            float size = Th.Caption, pitch = Pitch;
            letters.LineSpacing = pitch - Fonts.LineHeight(size);
            float firstBase = BoxY + Th.Px(14f) + pitch * 0.5f + size * 0.36f;
            letters.Position2D = new Position2D((int)BoxX, (int)Fonts.Top(firstBase, size));
            letters.Size2D = new Size2D((int)BoxW, (int)Math.Ceiling(Fonts.LineHeight(size) + (Letters.All.Length - 1) * pitch));
            PlaceCurrent();
        }

        void PlaceCurrent()
        {
            if (BoxH <= 0) return;
            float cx = BoxX + BoxW / 2, cy = BoxY + Th.Px(14f) + Pitch * (current + 0.5f), r = Th.Px(20f);
            if (r != circleRadius) circleRadius = r;
            Basics.Frame(circle, (float)Math.Round(cx - r), (float)Math.Round(cy - r), 2 * r, 2 * r);
            bold.Set(Letters.All[current].ToString());
            bold.Place(cx, cy + Th.Caption * 0.36f, BoxW);
        }
    }

    /// <summary>A view's tile in the „Darstellung“ panel (design 05, Android's PanelTile): its icon (30 px) over its name, light when chosen.</summary>
    sealed class PanelTile : FocusItem
    {
        readonly ImageView fill, icon;
        readonly BaselineText regular, bold;
        bool chosen;

        public PanelTile(Theme th, int icon, string label) : base(th)
        {
            Radius = th.RowRadius;
            Name = label;
            FairyX = 0.9f; FairyY = 0.05f; FairyScale = 0.36f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            this.icon = AddOver(Glyphs.Picture(icon, (int)th.Px(30f), th.Ink));
            regular = AddOver(new BaselineText(th.Caption, th.Ink, 400, HorizontalAlignment.Center));
            bold = AddOver(new BaselineText(th.Caption, th.Ink, 600, HorizontalAlignment.Center));
            regular.Set(label);
            bold.Set(label);
            Restyle();
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float size = Th.Px(30f);
            Glyphs.Place(icon, BoxX + BoxW / 2 - size / 2, BoxY + Th.Px(14.5f));
            regular.Place(BoxX + BoxW / 2, BoxY + Th.Px(73f), BoxW);
            bold.Place(BoxX + BoxW / 2, BoxY + Th.Px(73f), BoxW);
        }

        void Restyle()
        {
            Basics.Tint(fill, chosen ? Th.Primary : Th.Calm);
            if (chosen) { bold.Show(); regular.Hide(); } else { regular.Show(); bold.Hide(); }
        }
    }

    /// <summary>
    /// A row of the panel's choices (design 05, Android's PanelRow: the sorts; also the genre and year lists): the label
    /// (22 px; bold when chosen or focused), the chosen one with <see cref="Value"/> (muted) and ✓ at its right end; calm,
    /// focused light with the rim.
    /// </summary>
    sealed class PanelRow : FocusItem
    {
        readonly ImageView fill, tick;
        readonly BaselineText regular, bold, valueText;
        readonly float size;
        string label = "", value = "", link;
        bool chosen;
        ImageView linkIcon;
        BaselineText linkValue;

        public PanelRow(Theme th) : base(th)
        {
            Radius = th.RowRadius;
            size = th.Px(22f);
            FairyX = 0.97f; FairyY = 0.05f; FairyScale = 0.36f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.RowFill);
            regular = AddOver(new BaselineText(size, th.Ink, 400));
            bold = AddOver(new BaselineText(size, th.Ink, 600));
            valueText = AddOver(new BaselineText(size, th.Muted, 400, HorizontalAlignment.End));
            tick = AddOver(Glyphs.Picture(Glyphs.Check, (int)th.Px(26f), th.Ink));
            Arrange();
        }

        public string Label
        {
            get => label;
            set { value = value ?? ""; if (value == label) return; label = value; Name = value; regular.Set(value); bold.Set(value); }
        }

        public string Value
        {
            get => value;
            set { var v = value ?? ""; if (v == this.value) return; this.value = v; valueText.Set(v); Arrange(); }
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Arrange(); }
        }

        /// <summary>
        /// A row that leads somewhere (F1's „Tonsprache  Deutsch ›“, „Ansicht · Poster … ⌃“): this line icon at the right
        /// ("chevron", "up", "down") and the <see cref="Value"/> bold in ink before it; null = a choice row.
        /// </summary>
        public string Link
        {
            get => link;
            set
            {
                if (value == link) return;
                link = value;
                if (link != null && linkIcon == null)
                {
                    linkIcon = AddOver(LineIcons.Picture(link, LineIcons.Pill, Th.Ink));
                    linkValue = AddOver(new BaselineText(size, Th.Ink, 600, HorizontalAlignment.End));
                }
                else if (link != null) LineIcons.Set(linkIcon, link, LineIcons.Pill);
                Arrange();
            }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, base_ = cy + size * 0.36f, right = BoxX + BoxW - Th.Px(22f);
            if (link != null)
            {
                tick.Hide();
                valueText.Hide();
                LineIcons.Centre(linkIcon, LineIcons.Pill, right - Th.Px(10f), cy);
                linkIcon.Show();
                right -= Th.Px(20f + 12f);
                if (value.Length > 0)
                {
                    var v = Basics.Fit(value, size, 600, (BoxW - Th.Px(44f)) * 0.55f);
                    float vw = Basics.Measure(v, size, 600);
                    linkValue.Set(v);
                    linkValue.Place(right, base_, vw + Th.Px(4f));
                    linkValue.Show();
                    right -= vw + Th.Px(16f);
                }
                else linkValue.Hide();
            }
            else if (chosen)
            {
                Glyphs.Place(tick, BoxX + BoxW - Th.Px(22f + 26f), cy - Th.Px(13f));
                tick.Show();
                right -= Th.Px(26f + 14f);
                if (value.Length > 0)
                {
                    float vw = Basics.Measure(value, size);
                    valueText.Place(right, base_, vw + Th.Px(4f));
                    valueText.Show();
                    right -= vw + Th.Px(16f);
                }
                else valueText.Hide();
            }
            else { tick.Hide(); valueText.Hide(); }
            if (link == null) { linkIcon?.Hide(); linkValue?.Hide(); }
            float x = BoxX + Th.Px(22f);
            regular.Place(x, base_, right - x);
            bold.Place(x, base_, right - x);
            Restyle();
        }

        protected override void OnFocus(bool on)
        {
            Basics.Tint(fill, on ? Th.FocusFill : Th.RowFill);
            Restyle();
        }

        void Restyle()
        {
            if (chosen || Focused) { bold.Show(); regular.Hide(); } else { regular.Show(); bold.Hide(); }
        }
    }

    /// <summary>
    /// A filter chip of the panel (design 05, Android's Chip; the name Chip is the legacy Controls.cs's until P30):
    /// „Ungesehen“ (light with ✓ when <see cref="On"/>, else calm) or a choice that opens a list ([link]: „Genre: **Alle** ›“).
    /// </summary>
    sealed class PanelChip : FocusItem
    {
        readonly string prefix;
        readonly bool link;
        readonly ImageView fill, tick;
        readonly BaselineText regular, bold, prefixText, chevron;
        string label = "";
        bool on;
        float fillRadius = -1;

        public PanelChip(Theme th, string prefix = "", bool link = false) : base(th, seam: true)
        {
            this.prefix = prefix;
            this.link = link;
            FairyX = 0.9f; FairyY = 0f; FairyScale = 0.34f;
            fill = AddOver(Basics.Placed(new ImageView()));
            if (link)
            {
                prefixText = AddOver(new BaselineText(th.Caption, th.Ink, 400));
                prefixText.Set(prefix);
                bold = AddOver(new BaselineText(th.Caption, th.Ink, 600));
                chevron = AddOver(new BaselineText(th.Body, th.Ink, 400));
                chevron.Set("›");
            }
            else
            {
                tick = AddOver(Glyphs.Picture(Glyphs.Check, (int)th.Px(20f), th.Ink));
                regular = AddOver(new BaselineText(th.Caption, th.Ink, 400));
                bold = AddOver(new BaselineText(th.Caption, th.Ink, 600));
            }
            Restyle();
        }

        public string Label
        {
            get => label;
            set
            {
                value = value ?? "";
                if (value == label) return;
                label = value;
                Name = prefix.Length == 0 ? value : prefix + " " + value;
                regular?.Set(value);
                bold.Set(value);
                Arrange();
            }
        }

        public bool On
        {
            get => on;
            set { if (value == on) return; on = value; Restyle(); }
        }

        /// <summary>The chip's width (design: 20 in, ✓ 20 + 8 when on, the text, 20 out; a link: „Genre: Alle ›“, 16 out).</summary>
        public float WidthFor() => link
            ? Th.Px(20f + 16f + 6f) + Basics.Measure(prefix + " ", Th.Caption) + Basics.Measure(label, Th.Caption, 600) + Basics.Measure("›", Th.Body)
            : Th.Px(40f) + (on ? Th.Px(28f) : 0f) + Basics.Measure(label, Th.Caption, on ? 600 : 400);

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, base_ = cy + Th.Caption * 0.36f, x = BoxX + Th.Px(20f);
            if (link)
            {
                prefixText.Place(x, base_, Basics.Measure(prefix, Th.Caption) + Th.Px(4f));
                x += Basics.Measure(prefix, Th.Caption) + Basics.Measure(" ", Th.Caption);
                float lw = Basics.Measure(label, Th.Caption, 600);
                bold.Place(x, base_, lw + Th.Px(4f));
                chevron.Place(x + lw + Th.Px(6f), cy + Th.Body * 0.34f, Th.Px(16f));
                return;
            }
            Glyphs.Place(tick, x, cy - Th.Px(10f));
            if (on) x += Th.Px(28f);
            regular.Place(x, base_, BoxX + BoxW - x);
            bold.Place(x, base_, BoxX + BoxW - x);
        }

        void Restyle()
        {
            Basics.Tint(fill, on ? Th.Primary : Th.Calm);
            if (link) return;
            if (on) { tick.Show(); bold.Show(); regular.Hide(); } else { tick.Hide(); regular.Show(); bold.Hide(); }
            Arrange();
        }
    }
}
