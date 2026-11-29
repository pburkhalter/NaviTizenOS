using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// A line of facts with chips and icons (owner 2026-11-29, drafts c1/c2: „2023– · ab 12 · 3 Staffeln · [Fortlaufend] ·
    /// Drama“, „📅 Nächste Folge: 14. Jan. (S4 · F1)   ★ 7.8“; Android's MetaLine, kompakt.py inline()): texts in the
    /// line's colour, a light chip with 10 px on either side, an icon with its label in ink (the rating bold), a gap. Its
    /// parts are views of the page made once and placed when it is set (a set lays out only the texts that changed).
    /// </summary>
    sealed class MetaLine
    {
        /// <summary>A part: plain text, a chip, an icon with its label, or a gap of [Gap] px.</summary>
        public sealed class Part
        {
            public string Text, Icon;
            public bool Chip, Bold;
            public float Gap;

            public static Part Of(string text) => new Part { Text = text };
            public static Part ChipOf(string label) => new Part { Text = label, Chip = true };
            public static Part IconOf(string icon, string label, bool bold = false) => new Part { Icon = icon, Text = label, Bold = bold };
            public static Part GapOf(float px) => new Part { Gap = px };
        }

        const float ChipH = 34f, ChipPad = 14f, ChipMargin = 10f, IconRoom = 28f;
        readonly FixedLayer layer;
        readonly Theme th;
        readonly float x, baseline, width, size;
        readonly uint color;
        readonly List<BaselineText> texts = new List<BaselineText>(), chipTexts = new List<BaselineText>();
        readonly List<ImageView> icons = new List<ImageView>(), chips = new List<ImageView>();
        readonly List<string> iconNames = new List<string>();

        public MetaLine(FixedLayer layer, Theme th, float x, float baseline, float width, float size, uint color)
        {
            this.layer = layer;
            this.th = th;
            this.x = x;
            this.baseline = baseline;
            this.width = width;
            this.size = size;
            this.color = color;
        }

        /// <summary>
        /// Tizen: [texts] labels, [icons] icons and [chips] chips made ahead (hidden), so the first <see cref="Set"/> only
        /// binds them (a first opening makes no views in its key's frame).
        /// </summary>
        public void Prepare(int texts, int icons, int chips)
        {
            for (int i = this.texts.Count; i < texts; i++) Label(i, size, color, 400).Hide();
            for (int i = this.icons.Count; i < icons; i++) { Add(this.icons, LineIcons.Picture("star_filled", LineIcons.Meta, th.Ink)).Hide(); iconNames.Add("star_filled"); }
            for (int i = this.chips.Count; i < chips; i++) Add(this.chips, Basics.NinePatch(Basics.Fill(th.Px(ChipH / 2)))).Hide();
            for (int i = chipTexts.Count; i < chips; i++) ChipText(i).Hide();
        }

        /// <summary>Shows [parts] from the line's start; its last text is cut at the line's width.</summary>
        public void Set(IReadOnlyList<Part> parts)
        {
            int t = 0, ic = 0, ch = 0;
            float at = x, right = x + width;
            foreach (var p in parts)
            {
                if (p.Gap > 0) { at += p.Gap; continue; }
                if (string.IsNullOrEmpty(p.Text) && p.Icon == null) continue;
                if (p.Chip)
                {
                    float cw = th.Px(2 * ChipPad) + Basics.Measure(p.Text, th.Caption, 600), cx = at + th.Px(ChipMargin);
                    float top = baseline - size * 0.36f - th.Px(ChipH / 2);
                    var fill = ch < chips.Count ? chips[ch] : Add(chips, Basics.NinePatch(Basics.Fill(th.Px(ChipH / 2))));
                    ch++;
                    Basics.Tint(fill, th.ChipLight);
                    Basics.Frame(fill, cx, top, cw, th.Px(ChipH));
                    fill.Show();
                    var label = ChipText(ch - 1);
                    label.Show();
                    label.Set(p.Text);
                    label.Place(cx + th.Px(ChipPad), top + th.Px(ChipH / 2) + th.Caption * 0.36f, cw);
                    at = cx + cw + th.Px(ChipMargin);
                    continue;
                }
                uint c = color;
                if (p.Icon != null)
                {
                    c = th.Ink;
                    int px = LineIcons.Meta;
                    var v = ic < icons.Count ? icons[ic] : Add(icons, LineIcons.Picture(p.Icon, px, c));
                    if (ic >= iconNames.Count) iconNames.Add(p.Icon);
                    else if (iconNames[ic] != p.Icon) { iconNames[ic] = p.Icon; LineIcons.Set(v, p.Icon, px); }
                    LineIcons.Centre(v, px, at + th.Px(11f), baseline - size * 0.36f);
                    v.Show();
                    ic++;
                    at += th.Px(IconRoom);
                }
                if (!string.IsNullOrEmpty(p.Text))
                {
                    int weight = p.Bold ? 700 : 400;
                    var label = Label(t++, size, c, weight);
                    label.Set(p.Text);
                    float w = Basics.Measure(p.Text, size, weight);
                    label.Place(at, baseline, Math.Max(1f, Math.Min(w + th.Px(4f), right - at)));
                    at += w;
                }
            }
            for (; t < texts.Count; t++) texts[t].Hide();
            for (; ic < icons.Count; ic++) icons[ic].Hide();
            for (int c = ch; c < chipTexts.Count; c++) chipTexts[c].Hide();
            for (; ch < chips.Count; ch++) chips[ch].Hide();
        }

        /// <summary>A chip's label (caption, bold, ink), made once per chip.</summary>
        BaselineText ChipText(int i)
        {
            while (chipTexts.Count <= i)
            {
                var l = new BaselineText(th.Caption, th.Ink, 600);
                layer.Add(l);
                chipTexts.Add(l);
            }
            return chipTexts[i];
        }

        BaselineText Label(int i, float sz, uint c, int weight)
        {
            BaselineText l;
            if (i < texts.Count) l = texts[i];
            else { l = new BaselineText(sz, c, weight); layer.Add(l); texts.Add(l); }
            l.Color = c;
            l.Weight = weight;
            l.Show();
            return l;
        }

        /// <summary>A picture made for the line: kept in [into] and put into the page's layer.</summary>
        ImageView Add(List<ImageView> into, ImageView v)
        {
            into.Add(v);
            layer.Add(v);
            return v;
        }
    }

    /// <summary>
    /// A movie's details (11, 81 …; owner 2026-11-29, c2, e5, e6, e2): "Filmdetails", the title (in the library's case, like
    /// 81 …), „2025 · ab 12 · 2 Std. 36 Min. · Drama · ★ 7.4“, the overview, the compact action bar (▷ Abspielen /
    /// Weiterschauen / Erneut abspielen · Von vorne beginnen · Merken · Als gesehen markieren · ⌄ Mehr: Trailer), the pill
    /// „Teil der Sammlung „…“ · Film 2 von 3 ›“ when it is part of one, then the rows Extras, Besetzung and Ähnliche Filme
    /// (those it has), 300 px apart; in a lower row the page scrolls like Für dich (<see cref="Shelves"/>). The focus starts
    /// on ▷ (one OK plays it). Tizen: a trailer only on the web (YouTube) gets no button (no verified way to hand a URL to
    /// the TV's YouTube app on API 5).
    /// </summary>
    sealed class DetailsPage : StackPage
    {
        /// <summary>The rows' first title (render.py 707); 30 lower under the collection's pill (e5).</summary>
        const float FirstRow = 707f, PillShift = 30f;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly ScrollLayer body;
        readonly Shelves shelves;
        readonly BaselineText heroTitle, heroText, place;
        readonly MetaLine meta;
        readonly ActionBar bar;
        readonly CollectionPill collectionPill;
        readonly ChoicePill seeAll;
        readonly Shelves.Row extrasRow, castRow, similarRow;
        readonly List<Shelves.Row> rows;
        readonly RecyclingRow<MediaCard> extrasCards, similarCards;
        readonly RecyclingRow<PersonCell> castCells;
        IReadOnlyList<MediaItem> similar = new MediaItem[0], extras = new MediaItem[0];
        IReadOnlyList<Person> people = new Person[0];
        IReadOnlyList<MediaItem> trailers = new MediaItem[0];
        IReadOnlyList<string> webTrailers = new string[0];
        IReadOnlyList<string> genres = new string[0];
        CollectionRef collection;
        MediaItem item;
        int req;
        string itemArt;
        /// <summary><see cref="MediaRepo.Changes"/> when the details were asked (back from playback: "Weiterschauen" again).</summary>
        int askedChanges;

        public DetailsPage(IStackHost host) : base(host)
        {
            backItem = Back();
            head = Heading(T("details.title"), T("details.subtitle"), subBase: 215f);
            body = new ScrollLayer(Px(Shelves.Clip), Ui.H);
            Add(body.Window);
            shelves = new Shelves(body, Th, () => Act.Focused, Scrolled);
            heroTitle = body.Text(Th.Hero, Th.Ink, 700, M, Px(347f), ContentW);
            meta = new MetaLine(body, Th, M, Px(391f), ContentW, Th.BodyLarge, Th.Muted);
            heroText = body.Text(Th.BodyLarge, Th.Ink, 400, M, Px(443f), ContentW);
            bar = new ActionBar(body, Th, M, Px(490f));
            // Tizen: made ahead with the page (the four actions, „Mehr“, the trailer; ★ and its rating).
            bar.Prepare(5, 1);
            meta.Prepare(2, 1, 0);
            collectionPill = body.Item(new CollectionPill(Th), M, Px(590f), Px(400f), Th.ButtonHeight);
            collectionPill.Hide();
            collectionPill.Ok = () => { var c = collection; if (c != null) CollectionPage.Open(Host, c.Id, c.Name); };
            collectionPill.Keys = k => k == "Up" && bar.FocusLast() || k == "Down" && FirstRowFocus();
            place = Text(Th.Body, Th.Muted, 400, M + backItem.WidthFor() - 2 * Px(BackButton.Inset) + Px(24f), Px(80f), ContentW * 0.6f);
            place.Hide();
            seeAll = new ChoicePill(Th, T("see_all") + "  ›", 0, inset: Px(16f));
            float sw = Basics.Measure(seeAll.Label, Th.Caption) + Px(32f);
            body.Item(seeAll, Right + Px(16f) - sw, Px(680f), sw, Px(40f));
            seeAll.Ok = () =>
            {
                var p = Host.Page(() => new OverviewPage(Host));
                p.ShowAll(item?.Kind ?? MediaKind.Movie);
                Host.Push(p);
            };
            // e6: the extras play from the start; their cards carry the ▷ disc and the running time.
            extrasCards = WatchPages.MediaRow(this, body, () => extras, c => { if (c.Payload is MediaItem it) Act.PlayMedia(it.Id, c, 0); },
                line: i => MediaText.Runtime(i.RuntimeMinutes), setup: c => c.PlayMark = true, keys: k => RowKey(extrasRow, k));
            extrasRow = new Shelves.Row(body.Text(Th.Section, Th.Ink, 700, M, Px(FirstRow), ContentW * 0.7f), extrasCards);
            castCells = People.CastRow(this, body, () => people, 735f, c => c.Keys = k => RowKey(castRow, k),
                p => People.OpenPerson(Host, p, item?.Title ?? ""), () => People.OpenCast(Host, people, item?.Title ?? ""));
            // The portraits are taller than the cards (240 + 100).
            castRow = new Shelves.Row(body.Text(Th.Section, Th.Ink, 700, M, Px(FirstRow), ContentW * 0.7f, text: T("cast.title")), castCells,
                pitch: PersonCell.Height + 100f);
            similarCards = WatchPages.MediaRow(this, body, () => similar, c => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); },
                barRoom: true, options: c => { if (c.Payload is MediaItem it) WatchPages.Options(Host, c, it, WatchPages.Context.None, Reload); },
                keys: k => RowKey(similarRow, k));
            similarRow = new Shelves.Row(body.Text(Th.Section, Th.Ink, 700, M, Px(FirstRow), ContentW * 0.7f, text: T("details.similar")),
                similarCards, seeAll);
            rows = new List<Shelves.Row> { extrasRow, castRow, similarRow };
            seeAll.Keys = k => k == "Down" && similarCards.FocusCurrent();
            bar.Down = () => collectionPill.Visibility && RequestFocus(collectionPill) || FirstRowFocus();
            shelves.Place(rows, new Shelves.Row[0], FirstRow);
        }

        public override string Art => itemArt;

        public override IFocusItem DefaultFocus() => (IFocusItem)bar.First ?? backItem;

        /// <summary>Back from playback or a mark elsewhere: the details again (the resume point, "Weiterschauen", ✓).</summary>
        public override void OnShown()
        {
            if (item != null && askedChanges != MediaRepo.Changes) Details(item);
        }

        /// <summary>The rows follow the focus (a lower row scrolls the page like Für dich).</summary>
        public override void FocusMoved(IFocusItem f) => shelves.Follow(f);

        /// <summary>Back from a lower row goes up to the bar first.</summary>
        public override bool Dismiss()
        {
            if (!shelves.Scrolled) return false;
            shelves.Top();
            bar.Focus();
            return true;
        }

        public void Bind(MediaItem it)
        {
            item = it;
            heroTitle.Set(it.Title);
            genres = new string[0];
            trailers = new MediaItem[0];
            webTrailers = new string[0];
            collection = null;
            heroText.Set(it.Overview ?? "");
            bar.Reset();
            Facts(it);
            similar = new MediaItem[0];
            extras = new MediaItem[0];
            people = new Person[0];
            collectionPill.Hide();
            shelves.Place(rows, new Shelves.Row[0], FirstRow);
            similarCards.SetCount(0, keepFocus: false);
            extrasCards.SetCount(0, keepFocus: false);
            castCells.SetCount(0, keepFocus: false);
            itemArt = PageKit.ArtOf(Th, it.Image(ImageKind.Backdrop, 1280));
            Details(it);
        }

        /// <summary>The details again after a change made here (a mark, „Merken“).</summary>
        void Reload() { if (item != null) Details(item); }

        void Details(MediaItem it)
        {
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Details(it.Id, d =>
            {
                if (r != req || d == null || !HasBody()) return;
                item = d.Item;
                genres = d.Genres;
                trailers = d.Trailers;
                webTrailers = d.TrailerUrls;
                if (!string.IsNullOrEmpty(d.Item.Overview)) heroText.Set(d.Item.Overview);
                Facts(d.Item);
                collection = d.Collection;
                if (d.Collection != null)
                {
                    collectionPill.Bind(T("collection.part_of", d.Collection.Name, d.Collection.Index, d.Collection.Count));
                    body.Resize(collectionPill, collectionPill.WidthFor());
                    collectionPill.Show();
                }
                else collectionPill.Hide();
                bool same = similar.Select(s => s.Id).SequenceEqual(d.Similar.Select(s => s.Id));
                similar = d.Similar;
                extras = d.Extras;
                people = d.People;
                extrasRow.Title.Set(T("details.extras", d.Extras.Count));
                similarCards.SetCount(similar.Count, keepFocus: same);
                similarCards.Rebind();
                extrasCards.SetCount(extras.Count);
                extrasCards.Rebind();
                castCells.SetCount(People.CastCount(people));
                castCells.Rebind();
                shelves.Place(rows, rows.Where(x => x.Cells.Count > 0).ToList(), d.Collection != null ? FirstRow + PillShift : FirstRow);
            });
        }

        /// <summary>The meta line and the bar for [movie]'s state (c2); „Mehr“: the library's own trailer (E4).</summary>
        void Facts(MediaItem movie)
        {
            var line = MediaText.MovieLine(movie, genres);
            bool rated = movie.Rating > 0f;
            var parts = new List<MetaLine.Part> { MetaLine.Part.Of(rated && line.Length > 0 ? line + " · " : line) };
            if (rated) parts.Add(MetaLine.Part.IconOf("star_filled", MediaText.Rating(movie.Rating), bold: true));
            meta.Set(parts);
            bool started = WatchPages.Started(movie) && !movie.Played;
            bar.Set(new[]
            {
                new ActionBar.Action("play", movie.Played ? T("action.replay") : started ? T("action.resume") : T("action.play"),
                    () => Act.PlayMedia(movie.Id, bar.First, movie.Played ? 0 : Playback.PlayerScreen.Resume), primary: true),
                new ActionBar.Action("start", T("action.from_start_long"), () => Act.PlayMedia(movie.Id, bar.First, 0)),
                new ActionBar.Action("bookmark", movie.Favorite ? T("action.unsave") : T("action.save"), () => ToggleFavorite(movie), on: movie.Favorite),
                new ActionBar.Action("check", movie.Played ? T("action.mark_unplayed") : T("action.mark_played"), () => TogglePlayed(movie), on: movie.Played),
            }, WatchPages.TrailerActions(Host, bar, trailers, webTrailers));
        }

        void ToggleFavorite(MediaItem it) => MediaRepo.SetFavorite(it.Id, !it.Favorite, ok => Done(ok));

        void TogglePlayed(MediaItem it) => MediaRepo.SetPlayed(it.Id, !it.Played, ok => Done(ok));

        void Done(bool ok)
        {
            if (ok) { if (HasBody()) Reload(); }
            else Act.Say(T("action.failed"), 4);
        }

        /// <summary>The first row's current card (Down from the bar or the collection's pill).</summary>
        bool FirstRowFocus() => shelves.Shown.Count > 0 && shelves.Shown[0].Cells.FocusCurrent();

        /// <summary>Up and Down between the rows; Up from the first row to the collection's pill or the bar; „Alle ansehen“ when above.</summary>
        bool RowKey(Shelves.Row r, string k)
        {
            if (k == "Down") return shelves.Down(r);
            if (k != "Up") return false;
            if (r == similarRow && seeAll.Visibility && Act.Focused is IFocusItem f && Ui.TopLeft(f.View).x + f.View.SizeWidth > Ui.TopLeft(seeAll).x)
                return RequestFocus(seeAll);
            return shelves.Up(r) || collectionPill.Visibility && RequestFocus(collectionPill) || bar.FocusLast();
        }

        /// <summary>Scrolled: the head gives way to the title beside „‹ Zurück“.</summary>
        void Scrolled(bool on)
        {
            place.Set(on ? "·   " + T("path", T("details.title"), item?.Title ?? "") : "");
            if (on) { head.title.Hide(); head.subtitle.Hide(); place.Show(); }
            else { head.title.Show(); head.subtitle.Show(); place.Hide(); }
        }
    }

    /// <summary>
    /// A series' details (owner 2026-11-29, E1, drafts c1/c1-mehr): "Seriendetails", the title, „2023– · ab 12 · 3 Staffeln ·
    /// [Fortlaufend] · Drama · Science-Fiction“, the badges („📅 Nächste Folge: 14. Jan. (S4 · F1)   ★ 7.8“), the overview,
    /// the compact action bar (▷ Weiterschauen S2 · F4 / Abspielen / Erneut abspielen · Von vorne beginnen · Merken · Als
    /// gesehen markieren · ⌄ Mehr: Trailer, Zufällige Folge), the „Weiterschauen“ card at the right, a hairline and the
    /// tabs: Staffeln (OK: the season's episodes; a long OK marks it after a question) · Folgen (from the next one) ·
    /// Besetzung (the round portraits, e2) · Extras (they play, e6) · Ähnlich. Tabs without content are left out. Built
    /// ahead with Ansehen; data only through <see cref="MediaRepo"/>.
    /// </summary>
    sealed class SeriesDetailsPage : StackPage
    {
        const int Seasons = 0, Episodes = 1, Similar = 2, Cast = 3, Extras = 4;
        /// <summary>c1: the bar's top, the Weiterschauen card (its bottom on the bar's line), the hairline, the tabs, the cards.</summary>
        const float BarY = 540f, CardW = 480f, CardH = 300f, LineY = 640f, TabsY = 672f, RowY = 748f;
        readonly BackButton backItem;
        readonly BaselineText heroTitle, overview;
        readonly MetaLine meta, badges;
        readonly ActionBar bar;
        readonly MediaCard next;
        readonly View nextChip;
        readonly ImageView chipFill, chipIcon;
        readonly BaselineText chipText;
        /// <summary>What lies under the bar (the hairline, the tabs, their row): moved down while „Mehr“ shows row 2.</summary>
        readonly FixedLayer lower = new FixedLayer();
        readonly ChoicePill[] tabPills = new ChoicePill[5];
        readonly View tabCapsule;
        List<int> tabKeys = new List<int>();
        int tab = Seasons;
        readonly RecyclingRow<MediaCard> row;
        /// <summary>The Besetzung tab's portraits (e2), in place of [row] while it is chosen.</summary>
        readonly RecyclingRow<PersonCell> cast;
        MediaItem series, nextUp;
        MediaDetails details;
        IReadOnlyList<MediaItem> episodes = new MediaItem[0];
        int req;
        string itemArt;
        int askedChanges;

        public SeriesDetailsPage(IStackHost host) : base(host)
        {
            backItem = Back();
            Heading(T("series_details.title"), T("series_details.subtitle"), subBase: 215f);
            // c1: the Weiterschauen card is 480 wide at the right; the texts end 40 before it.
            float textW = ContentW - Px(CardW + 40f);
            heroTitle = Text(Th.Hero, Th.Ink, 700, M, Px(330f), textW);
            meta = new MetaLine(this, Th, M, Px(374f), textW, Th.BodyLarge, Th.Muted);
            badges = new MetaLine(this, Th, M, Px(423f), textW, Px(22f), Th.Ink);
            overview = Text(Th.BodyLarge, Th.Ink, 400, M, Px(472f), Px(1120f), maxLines: 2);
            bar = new ActionBar(this, Th, M, Px(BarY));
            // Tizen: made ahead with the page (the four actions, „Mehr“, the trailer and a random episode; the lines' parts).
            bar.Prepare(5, 2);
            meta.Prepare(2, 0, 1);
            badges.Prepare(2, 2, 0);
            float cy = Px(BarY) + Th.ButtonHeight - Px(CardH);
            next = Item(new MediaCard(Th) { BarRoom = true }, Right - Px(CardW), cy, Px(CardW), Px(CardH));
            next.Hide();
            next.Ok = () => { if (nextUp != null) Act.PlayMedia(nextUp.Id, next, Playback.PlayerScreen.Resume); };
            next.LongOk = () => { if (nextUp != null) WatchPages.Options(Host, next, nextUp, WatchPages.Context.None, Reload); };
            next.Keys = k => k == "Left" && bar.Focus() || k == "Down" && FocusTab();
            // „▷ Weiterschauen“: a dark chip on the card's picture (kompakt.py chip(dark)).
            nextChip = Put(Basics.Box(1, 1), Right - Px(CardW) + Px(16f), cy + Px(16f), 1, 1);
            chipFill = Basics.NinePatch(Basics.Fill(Px(17f)));
            Basics.Tint(chipFill, Th.PanelDark);
            nextChip.Add(chipFill);
            chipIcon = LineIcons.Picture("play", LineIcons.Chip, Th.Light);
            nextChip.Add(chipIcon);
            chipText = new BaselineText(Th.Caption, Th.Light, 600);
            nextChip.Add(chipText);
            BindChip(T("action.resume"));
            nextChip.Hide();
            Add(lower);
            // c1: the hairline 36 under the bar (ink at 20 %), the tabs 32 under it, the cards 28 under the tabs.
            var line = lower.Put(Basics.Box(1, 1), M, Px(LineY), ContentW, 1);
            line.BackgroundColor = Colors.C(Th.Divider);
            tabCapsule = lower.Put(Basics.NinePatch(Basics.Fill(Px(24f))), M, Px(TabsY), 1, Px(48f));
            Basics.Tint(tabCapsule, Th.Calm);
            for (int i = 0; i < tabPills.Length; i++)
            {
                var p = lower.Item(new ChoicePill(Th, "", Th.Primary, inset: Px(20f)), M, Px(TabsY), Px(100f), Px(48f));
                p.Keys = k => k == "Up" && bar.FocusLast() || k == "Down" && ShownRow() is IRecycling r && r.Count > 0 && r.FocusCurrent();
                tabPills[i] = p;
            }
            float w = (ContentW - 4 * Th.CardGap) / 5;
            int pad = Basics.RimPad(Th);
            row = new RecyclingRow<MediaCard>(w, Px(200f), Th.CardGap, () =>
            {
                var c = new MediaCard(Th, row: true) { BarRoom = true };
                c.Ok = () => Clicked(c);
                c.LongOk = () => LongPressed(c);
                c.Keys = k => k == "Up" && FocusTab();
                return c;
            }, (c, i) => BindCard(c, i, (int)w));
            lower.Put(row, M - pad, Px(RowY) - pad, ContentW + 2 * pad, Px(200f) + 2 * pad);
            cast = People.CastRow(this, lower, () => details?.People ?? (IReadOnlyList<Person>)new Person[0], RowY, c => c.Keys = k => k == "Up" && FocusTab(),
                p => People.OpenPerson(Host, p, series?.Title ?? ""),
                () => People.OpenCast(Host, details?.People ?? (IReadOnlyList<Person>)new Person[0], series?.Title ?? ""));
            cast.Hide();
            bar.Down = FocusTab;
            bar.Right = () => next.Visibility && RequestFocus(next);
            bar.OnOpen += open => lower.PositionY = open ? (int)(Th.ButtonHeight + Px(20f)) : 0;
            SetTabs(new List<int> { Seasons });
        }

        public override string Art => itemArt;

        public override IFocusItem DefaultFocus() => (IFocusItem)bar.First ?? backItem;

        /// <summary>Down from the header's tools: the Weiterschauen card under them, else the bar.</summary>
        public override IFocusItem HeaderDown() => next.Visibility ? next : (IFocusItem)bar.First;

        /// <summary>Back from the tab's cards goes to the chosen tab first.</summary>
        protected override IFocusItem Chooser() => ChosenTab();

        /// <summary>Back from playback or a mark elsewhere: the details again (progress, ✓, the next episode).</summary>
        public override void OnShown()
        {
            if (series != null && askedChanges != MediaRepo.Changes) Reload();
        }

        /// <summary>Shows the series of [item] (a series, or an episode of it: its series' details).</summary>
        public void Bind(MediaItem item)
        {
            series = item;
            details = null;
            nextUp = null;
            episodes = new MediaItem[0];
            tab = Seasons;
            heroTitle.Set(item.SeriesName ?? item.Title);
            meta.Set(new MetaLine.Part[0]);
            badges.Set(new MetaLine.Part[0]);
            overview.Set(item.Kind == MediaKind.Series ? item.Overview ?? "" : "");
            next.Hide();
            nextChip.Hide();
            bar.Reset();
            SetTabs(new List<int> { Seasons });
            row.SetCount(0, keepFocus: false);
            cast.SetCount(0, keepFocus: false);
            cast.Hide();
            row.Show();
            itemArt = PageKit.ArtOf(Th, item.Image(ImageKind.Backdrop, 1280));
            Actions();
            Reload();
        }

        string SeriesId => series == null ? null : series.SeriesId ?? series.Id;

        /// <summary>Asks the series' details and its next episode (both cached, usually built ahead from Für dich).</summary>
        void Reload()
        {
            var sid = SeriesId;
            if (sid == null) return;
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Details(sid, d =>
            {
                if (r != req || d == null || !HasBody()) return;
                details = d;
                series = d.Item;
                heroTitle.Set(d.Item.Title);
                overview.Set(d.Item.Overview ?? "");
                Facts(d);
                var shown = new List<int>();
                if (d.Seasons.Count > 0) shown.Add(Seasons);
                if (d.Seasons.Any(s => s.EpisodeCount > 0)) shown.Add(Episodes);
                if (d.People.Count > 0) shown.Add(Cast);
                if (d.Extras.Count > 0) shown.Add(Extras);
                if (d.Similar.Count > 0) shown.Add(Similar);
                SetTabs(shown.Count > 0 ? shown : new List<int> { Seasons });
                Actions();
                ShowRow();
                itemArt = PageKit.ArtOf(Th, d.Item.Image(ImageKind.Backdrop, 1280));
                Host.ArtChanged(this);
            });
            MediaRepo.NextUp(sid, n =>
            {
                if (r != req || !HasBody()) return;
                nextUp = n;
                ShowNext();
                Actions();
                if (tab == Episodes) LoadEpisodes();
            });
        }

        /// <summary>The meta line and the badges (c1).</summary>
        void Facts(MediaDetails d)
        {
            var i = d.Item;
            var first = MediaText.Join(MediaText.Years(i), MediaText.AgeOf(i.AgeRating), MediaText.Seasons(d.Seasons.Count > 0 ? d.Seasons.Count : i.SeasonCount));
            var status = i.Status == SeriesStatus.Continuing ? T("series.continuing") : i.Status == SeriesStatus.Ended ? T("series.ended") : "";
            var genres = string.Join(" · ", d.Genres.Take(3));
            var parts = new List<MetaLine.Part> { MetaLine.Part.Of(status.Length > 0 && first.Length > 0 ? first + " ·" : first) };
            if (status.Length > 0) parts.Add(MetaLine.Part.ChipOf(status));
            if (genres.Length > 0) parts.Add(MetaLine.Part.Of(status.Length > 0 || first.Length > 0 ? "· " + genres : genres));
            meta.Set(parts);
            var b = new List<MetaLine.Part>();
            var u = d.Upcoming;
            if (u != null && u.PremiereAt > 0)
            {
                var code = MediaText.EpisodeCode(u);
                b.Add(MetaLine.Part.IconOf("calendar", code.Length == 0 ? T("series.next_episode_day", MediaText.Day(u.PremiereAt))
                    : T("series.next_episode", MediaText.Day(u.PremiereAt), code)));
            }
            if (i.Rating > 0f)
            {
                if (b.Count > 0) b.Add(MetaLine.Part.GapOf(Px(28f)));
                b.Add(MetaLine.Part.IconOf("star_filled", MediaText.Rating(i.Rating), bold: true));
            }
            badges.Set(b);
        }

        /// <summary>The bar for the series' state: what ▷ does, its list and watched state; „Mehr“ with the trailer and a random episode.</summary>
        void Actions()
        {
            var s = series;
            if (s == null) return;
            var d = details;
            var seasons = d?.Seasons ?? (IReadOnlyList<Season>)new Season[0];
            int watched = seasons.Sum(x => Math.Max(0, x.EpisodeCount - x.UnplayedCount));
            var n = nextUp;
            bool continuing = n != null && (watched > 0 || n.Progress >= 0.01f);
            string label = n == null && watched > 0 ? T("action.replay")
                : continuing && n.SeasonNumber > 0 && n.EpisodeNumber > 0 ? T("action.resume_episode", n.SeasonNumber, n.EpisodeNumber)
                : continuing ? T("action.resume")
                : T("action.play");
            bool played = d?.Item.Played ?? s.Played;
            bool saved = d?.Item.Favorite ?? s.Favorite;
            var more = new List<ActionBar.Action>();
            more.AddRange(WatchPages.TrailerActions(Host, bar, d?.Trailers ?? (IReadOnlyList<MediaItem>)new MediaItem[0], d?.TrailerUrls ?? (IReadOnlyList<string>)new string[0]));
            if (seasons.Any(x => x.EpisodeCount > 0)) more.Add(new ActionBar.Action("shuffle", T("action.shuffle"), PlayRandom));
            bar.Set(new[]
            {
                new ActionBar.Action("play", label, PlayNext, primary: true),
                new ActionBar.Action("start", T("action.from_start_long"), PlayFirst),
                new ActionBar.Action("bookmark", saved ? T("action.unsave") : T("action.save"),
                    () => Change((id, cb) => MediaRepo.SetFavorite(id, !saved, cb)), on: saved),
                new ActionBar.Action("check", played ? T("action.mark_unplayed") : T("action.mark_played"),
                    () => Change((id, cb) => MediaRepo.SetPlayed(id, !played, cb)), on: played),
            }, more);
        }

        /// <summary>[block] changes the series (its id given), then the page asks again; a failure the fairy says.</summary>
        void Change(Action<string, Action<bool>> block)
        {
            var sid = SeriesId;
            if (sid == null) return;
            block(sid, ok => { if (ok) { if (HasBody()) Reload(); } else Act.Say(T("action.failed"), 4); });
        }

        /// <summary>▷: the next episode where it stopped; none next (all watched): the first from the start.</summary>
        void PlayNext()
        {
            var n = nextUp;
            if (n == null) { PlayFirst(); return; }
            Act.PlayMedia(n.Id, bar.First, Playback.PlayerScreen.Resume);
        }

        /// <summary>„Von vorne beginnen“: the series' first episode from the start.</summary>
        void PlayFirst() => WithEpisodes(all => { var f = all.FirstOrDefault(); if (f != null) Act.PlayMedia(f.Id, bar.First, 0); });

        /// <summary>„Zufällige Folge“: any episode, from the start.</summary>
        void PlayRandom() => WithEpisodes(all => { if (all.Count > 0) Act.PlayMedia(all[new Random().Next(all.Count)].Id, bar.First, 0); });

        void WithEpisodes(Action<IReadOnlyList<MediaItem>> then)
        {
            var sid = SeriesId;
            if (sid == null) return;
            MediaRepo.Episodes(sid, null, all => { if (IsShown && all != null) then(all); });
        }

        /// <summary>The Weiterschauen card (c1): the next episode's still, „S2 · F4 · Die verlorene Stadt“, „noch 12 Min.“, its bar.</summary>
        void ShowNext()
        {
            var n = nextUp;
            if (n == null) { next.Hide(); nextChip.Hide(); return; }
            next.Payload = n;
            next.Title = MediaText.EpisodeLine(n);
            var left = MediaText.Left(n);
            next.Subtitle = left.Length > 0 ? left : MediaText.Runtime(n.RuntimeMinutes);
            next.Progress = WatchPages.Started(n) ? n.Progress : -1f;
            int w = (int)Px(CardW), h = (int)Px(CardH);
            next.LoadPicture(n.Image(ImageKind.Backdrop, w), w, h, f => next.Image = f);
            next.Show();
            nextChip.Show();
        }

        void BindChip(string label)
        {
            chipText.Set(label);
            float cw = Px(14f + 22f + 14f) + Basics.Measure(label, Th.Caption, 600), chH = Px(34f);
            Basics.Frame(chipFill, 0, 0, cw, chH);
            LineIcons.Centre(chipIcon, LineIcons.Chip, Px(14f + 8f), chH / 2);
            chipText.Place(Px(14f + 22f), chH / 2 + Th.Caption * 0.36f, cw);
            nextChip.Size2D = new Size2D((int)cw, (int)chH);
        }

        // ---- tabs and their row --------------------------------------------------------------------------------------

        /// <summary>The tabs [shown], left on the content edge in their capsule (the library's tabs); laid out only when they change.</summary>
        void SetTabs(List<int> shown)
        {
            if (shown.SequenceEqual(tabKeys)) return;
            bool focused = tabPills.Any(p => p.Focused);
            tabKeys = shown;
            if (!shown.Contains(tab)) tab = shown[0];
            float x = M;
            for (int i = 0; i < tabPills.Length; i++)
            {
                var p = tabPills[i];
                if (i >= shown.Count) { p.Hide(); continue; }
                int k = shown[i];
                p.Label = Label(k);
                p.Chosen = k == tab;
                p.Ok = () => Choose(k);
                // The library's tab widths (render.py: 13 px a letter and 40).
                float w = Px(p.Label.Length * 13 + 40);
                lower.Resize(p, w);
                lower.Move(p, x, Px(TabsY));
                p.Show();
                x += w;
            }
            Basics.Frame(tabCapsule, M, Px(TabsY), x - M, Px(48f));
            if (focused) RequestFocus(ChosenTab());
        }

        static string Label(int k) =>
            k == Episodes ? T("series.tab.episodes") : k == Cast ? T("series.tab.cast") : k == Extras ? T("series.tab.extras")
            : k == Similar ? T("series.tab.similar") : T("series.tab.seasons");

        /// <summary>The row the chosen tab shows: the portraits for Besetzung, else the cards.</summary>
        IRecycling ShownRow() => tab == Cast ? (IRecycling)cast : row;

        ChoicePill ChosenTab()
        {
            int i = tabKeys.IndexOf(tab);
            return i >= 0 ? tabPills[i] : null;
        }

        bool FocusTab() => ChosenTab() is ChoicePill p && RequestFocus(p);

        void Choose(int k)
        {
            if (k == tab) return;
            tab = k;
            for (int i = 0; i < tabKeys.Count; i++) tabPills[i].Chosen = tabKeys[i] == k;
            row.SetCount(0, keepFocus: false);
            if (k == Episodes) LoadEpisodes(); else ShowRow();
        }

        /// <summary>The Folgen tab: the episodes from the next one on (all watched: from the first), up to a row's worth.</summary>
        void LoadEpisodes()
        {
            var sid = SeriesId;
            if (sid == null) return;
            int r = req;
            MediaRepo.Episodes(sid, null, all =>
            {
                if (r != req || all == null || !HasBody()) return;
                int from = 0;
                if (nextUp != null) for (int i = 0; i < all.Count; i++) if (all[i].Id == nextUp.Id) { from = i; break; }
                episodes = all.Skip(from).Take(MediaRepo.Row).ToList();
                if (tab == Episodes) ShowRow();
            });
        }

        void ShowRow()
        {
            bool castShows = tab == Cast;
            if (cast.Visibility != castShows) { if (castShows) { cast.Show(); row.Hide(); } else { cast.Hide(); row.Show(); } }
            if (castShows)
            {
                cast.SetCount(People.CastCount(details?.People ?? (IReadOnlyList<Person>)new Person[0]));
                cast.Rebind();
                return;
            }
            int n = tab == Seasons ? details?.Seasons.Count ?? 0 : tab == Episodes ? episodes.Count
                : tab == Extras ? details?.Extras.Count ?? 0 : details?.Similar.Count ?? 0;
            row.SetCount(n);
            row.Rebind();
        }

        void BindCard(MediaCard c, int i, int w)
        {
            c.Watched = false;
            c.Progress = -1f;
            c.Subtitle = "";
            c.PlayMark = false;
            int h = (int)Px(200f);
            if (tab == Seasons)
            {
                var s = details != null && i < details.Seasons.Count ? details.Seasons[i] : null;
                c.Payload = s;
                if (s == null) return;
                c.Title = s.Title.Length > 0 ? s.Title : T("media.season", s.Number);
                c.Subtitle = MediaText.SeasonLine(s.EpisodeCount, s.UnplayedCount);
                c.Watched = s.Played;
                int seen = s.EpisodeCount - s.UnplayedCount;
                c.Progress = s.EpisodeCount > 0 && seen >= 1 && seen < s.EpisodeCount ? (float)seen / s.EpisodeCount : -1f;
                c.LoadPicture(s.Image ?? series?.Image(ImageKind.Card, w), w, h, f => c.Image = f);
                return;
            }
            var list = tab == Episodes ? episodes : tab == Extras ? details?.Extras ?? (IReadOnlyList<MediaItem>)new MediaItem[0]
                : details?.Similar ?? (IReadOnlyList<MediaItem>)new MediaItem[0];
            var item = i < list.Count ? list[i] : null;
            c.Payload = item;
            c.PlayMark = tab == Extras;
            if (item == null) return;
            bool episode = tab == Episodes;
            c.Title = episode || tab == Extras ? item.Name : item.Title;
            if (episode)
            {
                var left = MediaText.Left(item);
                c.Subtitle = MediaText.Join(MediaText.EpisodeCode(item), left.Length > 0 ? left : MediaText.Runtime(item.RuntimeMinutes));
            }
            else if (tab == Extras) c.Subtitle = MediaText.Runtime(item.RuntimeMinutes);
            c.Watched = item.Played;
            c.Progress = episode && WatchPages.Started(item) && !item.Played ? item.Progress : -1f;
            c.LoadPicture(item.Image(ImageKind.Card, w), w, h, f => c.Image = f);
        }

        /// <summary>A season opens its episodes (12); an episode plays; a similar series opens its details.</summary>
        void Clicked(MediaCard c)
        {
            switch (c.Payload)
            {
                case Season s: if (series != null) WatchPages.Episodes(Host, series, seasonNumber: s.Number); break;
                case MediaItem it:
                    if (tab == Episodes) Act.PlayMedia(it.Id, c);
                    else if (tab == Extras) Act.PlayMedia(it.Id, c, 0);
                    else WatchPages.OpenItem(Host, it);
                    break;
            }
        }

        /// <summary>A season's long OK marks it (after a question); an episode's or a series' its options.</summary>
        void LongPressed(MediaCard c)
        {
            switch (c.Payload)
            {
                case Season s: WatchPages.ConfirmSeason(Host, c, s, series?.Title ?? "", Reload); break;
                case MediaItem it: if (tab != Extras) WatchPages.Options(Host, c, it, WatchPages.Context.None, Reload); break;
            }
        }
    }
}
