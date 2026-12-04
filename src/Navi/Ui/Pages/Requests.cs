using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Pages
{
    /// <summary>
    /// A row of Meine Anfragen (s3; Android's RequestRow): the poster at the left, the title and its line, at the right the
    /// state with its icon and under it a hint or the download's bar (with the time left); focused the light fill with the
    /// rim. Its parts are made once; a bind lays out only what changed.
    /// </summary>
    sealed class RequestRow : FocusItem, IHasPictures
    {
        readonly ImageView fill, icon, track, bar;
        readonly RoundImage poster;
        readonly BaselineText title, line, state, hint, chevron;
        string titleS = "", lineS = "", image, iconName = "check";
        RequestText.State st;

        public RequestRow(Theme th) : base(th)
        {
            Radius = th.RowRadius;
            FairyX = 0.985f; FairyY = 0.06f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.RowFill);
            poster = AddOver(new RoundImage());
            title = AddOver(new BaselineText(th.BodyLarge, th.Ink, 700));
            line = AddOver(new BaselineText(th.Caption, th.Muted));
            state = AddOver(new BaselineText(th.Body, th.Ink, 600, HorizontalAlignment.End));
            chevron = AddOver(new BaselineText(th.Body, th.Ink, 600, HorizontalAlignment.End));
            chevron.Set("›");
            chevron.Hide();
            hint = AddOver(new BaselineText(th.Caption, th.Muted, 400, HorizontalAlignment.End));
            icon = AddOver(LineIcons.Picture("check", LineIcons.Sheet, th.Ink));
            track = AddOver(Basics.NinePatch(Basics.Bar(5)));
            bar = AddOver(Basics.NinePatch(Basics.Bar(5)));
            Basics.Tint(track, th.Track);
            Basics.Tint(bar, th.Ink);
            track.Hide();
            bar.Hide();
        }

        public string Title
        {
            get => titleS;
            set { value = value ?? ""; if (value == titleS) return; titleS = value; Name = value; title.Set(value); }
        }

        public string Line
        {
            get => lineS;
            set { value = value ?? ""; if (value == lineS) return; lineS = value; line.Set(value); }
        }

        public RequestText.State State
        {
            get => st;
            set { st = value; Arrange(); }
        }

        public string Image
        {
            get => image;
            set { image = value; poster.Set(value); }
        }

        public void DropPictures() => Image = null;

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            // s3: the poster 4 px in, 2:3.
            float i = Th.Px(4f), ph = BoxH - 2 * i;
            Basics.Frame(poster, BoxX + i, BoxY + i, ph * 2 / 3, ph);
            poster.Shape((int)(ph * 2 / 3), (int)ph, Th.ThumbRadius, Th.Thumb, Th.Thumb);
            Arrange();
        }

        /// <summary>s3: the texts 26 after the poster; the state's baseline 37 and the hint's (or the bar's) 66 from the top.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float i = Th.Px(4f), ph = BoxH - 2 * i, x = BoxX + i + ph * 2 / 3 + Th.Px(26f), end = BoxX + BoxW - Th.Px(28f);
            float top = BoxY, b1 = top + Th.Px(37f), b2 = top + Th.Px(66f);
            var s = st;
            if (s != null)
            {
                float textEnd = end;
                if (s.Link) { chevron.Place(end, b1, Th.Px(30f)); chevron.Show(); textEnd -= Th.Px(34f); } else chevron.Hide();
                float sw = Basics.Measure(s.Text, Th.Body, 600);
                state.Set(s.Text);
                state.Place(textEnd, b1, sw + Th.Px(4f));
                state.Show();
                if (s.Icon != iconName) { iconName = s.Icon; LineIcons.Set(icon, s.Icon, LineIcons.Sheet); }
                LineIcons.Centre(icon, LineIcons.Sheet, textEnd - sw - Th.Px(12f) - LineIcons.Sheet / 2f, b1 - Th.Body * 0.36f);
                icon.Show();
                float rightW;
                if (s.Progress >= 0f)
                {
                    float w = Th.Px(472f), h = Th.Px(5f);
                    Basics.Frame(track, end - w, b2 - h, w, h);
                    track.Show();
                    float bw = w * Math.Max(0f, Math.Min(1f, s.Progress));
                    if (bw >= 1f) { Basics.Frame(bar, end - w, b2 - h, Math.Max(h, bw), h); bar.Show(); } else bar.Hide();
                    hint.Hide();
                    rightW = Math.Max(sw + Th.Px(70f), Th.Px(500f));
                }
                else
                {
                    track.Hide();
                    bar.Hide();
                    float hw = Basics.Measure(s.Hint, Th.Caption);
                    hint.Set(s.Hint);
                    hint.Place(end, b2, hw + Th.Px(4f));
                    hint.Show();
                    rightW = Math.Max(sw + Th.Px(70f), hw);
                }
                end -= rightW + Th.Px(24f);
            }
            else { state.Hide(); chevron.Hide(); icon.Hide(); hint.Hide(); track.Hide(); bar.Hide(); }
            title.Place(x, b1, Math.Max(1f, end - x));
            line.Place(x, b2, Math.Max(1f, end - x));
        }

        protected override void OnFocus(bool on) => Basics.Tint(fill, on ? Th.FocusFill : Th.RowFill);
    }

    /// <summary>The field of Entdecken (s2; Android's RequestField): the light field with ⌕ and the query (or the hint); OK opens the keyboard.</summary>
    sealed class RequestField : FocusItem
    {
        readonly ImageView bg, icon;
        readonly BaselineText text, hint;
        string query = "";

        public RequestField(Theme th) : base(th)
        {
            Radius = th.FieldRadius;
            FairyX = 0.97f; FairyY = 0.1f; FairyScale = 0.4f;
            bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(bg, th.FocusFill);
            icon = AddOver(LineIcons.Picture("search", LineIcons.Sheet, th.Ink));
            text = AddOver(new BaselineText(th.BodyLarge, th.Ink, 600));
            hint = AddOver(new BaselineText(th.BodyLarge, th.Muted));
            hint.Set(T("requests.search.hint"));
            Name = hint.Shown;
        }

        public string Query
        {
            get => query;
            set
            {
                value = value ?? "";
                if (value == query) return;
                query = value;
                Name = value.Length > 0 ? value : hint.Shown;
                text.Set(value);
                if (value.Length > 0) { text.Show(); hint.Hide(); } else { text.Hide(); hint.Show(); }
            }
        }

        protected override void Sized()
        {
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float cy = BoxY + BoxH / 2;
            LineIcons.Centre(icon, LineIcons.Sheet, BoxX + Th.Px(26f) + LineIcons.Sheet / 2f, cy);
            float x = BoxX + Th.Px(72f), base_ = cy + Th.BodyLarge * 0.36f;
            text.Place(x, base_, BoxW - Th.Px(100f));
            hint.Place(x, base_, BoxW - Th.Px(100f));
            if (query.Length > 0) { text.Show(); hint.Hide(); } else { text.Hide(); hint.Show(); }
        }
    }

    /// <summary>
    /// Ansehen → Anfragen (owner 2026-11-29, H2, drafts s2/s3; Android's RequestsSection), the section's content under the
    /// title line: Entdecken (the field, search hits, trending, popular films, popular series, upcoming titles and genres)
    /// and Meine Anfragen (filter pills and the list of the person's requests and problems). Data only through
    /// <see cref="RequestsRepo"/>; asked when the section shows, Meine Anfragen again each time it opens. Skin-neutral in
    /// its logic; drawn in Klar's parts (a design with its own header passes [inlineSearch] false: no field, the rows from
    /// the top, Android's Fokus). Tizen: built ahead with the library (<see cref="Grow"/>: its rows of Meine Anfragen a
    /// step), its rows' cards in their pools.
    /// </summary>
    sealed class RequestsSection : FixedLayer
    {
        public const int Discover = 0, Mine = 1;
        /// <summary>The tab the section opens with next (<see cref="RequestPages.OpenMine"/>: a request's „Meine Anfragen ›“); main thread.</summary>
        public static int NextTab = -1;
        const int All = 0, Running = 1, Available = 2, Problems = 3;
        /// <summary>The search field and the row headings (s2: the field at 266, the first heading 403, rows 496 apart).</summary>
        const float FieldY = 266f, Row1Title = 403f, Pitch = 496f, ScrollTitle = 300f, DiscoverTitle = 238f, FocusClip = 206f;
        const int RowMax = 20;
        /// <summary>The linked row title's height (its text on the plain titles' baseline) and the room it wants above it focused.</summary>
        const float LinkH = 48f, LinkRoom = 24f;
        /// <summary>s3: the filters at 250, the list from 330, rows 105 high and 118 apart.</summary>
        const float FilterY = 250f, ListY = 330f, RowH = 105f, RowPitch = 118f;
        /// <summary>Meine Anfragen's rows made ahead (a screen's worth and one).</summary>
        const int RowsAhead = 7;

        readonly StackPage page;
        readonly IStackHost host;
        readonly Theme th;
        readonly bool inlineSearch;
        readonly float m, right, contentW;
        int tab = Discover;

        /// <summary>Up from the section's top (the field, the filters): the page's tabs.</summary>
        public Func<bool> OnUp = () => false;
        /// <summary>A title has the focus (a design that shows the focused title's backdrop).</summary>
        public Action<RequestTitle> OnTitleFocus;

        // ---- Entdecken (s2) ----
        readonly ScrollLayer discover;
        readonly RequestField field;
        readonly BaselineText scope, message, genreTitle;
        readonly float cardW, cardH, genreW, genreH;
        readonly int pad;

        sealed class Row
        {
            public readonly string TitleKey;
            public readonly IReadOnlyList<RequestPages.Feed> Feeds;
            public IReadOnlyList<RequestTitle> Items = new RequestTitle[0];
            public float Top;
            public BaselineText Title, Count;
            /// <summary>The title that opens the whole row („Im Trend ›“; owner 2026-12-04: the title, not „Alle ansehen“).</summary>
            public HeadingLink Link;
            public RecyclingRow<MediaCard> Cards;
            public Row(string titleKey, params RequestPages.Feed[] feeds) { TitleKey = titleKey; Feeds = feeds; }
        }

        readonly Row hits;
        readonly List<Row> rowsToLoad, allRows;
        List<Row> shownRows = new List<Row>();
        List<List<RequestGenre>> genreGroups = new List<List<RequestGenre>>();
        float genreTop;
        readonly RecyclingRow<MediaCard> genres;
        string query = "";

        // ---- Meine Anfragen (s3) ----
        readonly FixedLayer mine = new FixedLayer();
        readonly List<ChoicePill> filters = new List<ChoicePill>();
        int filter = All;
        readonly ScrollList list = new ScrollList();
        readonly ListSteps steps;
        readonly List<RequestRow> rows = new List<RequestRow>();
        RequestsRepo.Mine data;
        readonly BaselineText emptyHero, emptyText;

        int req;
        int askedChanges = -1;

        public RequestsSection(StackPage page, bool inlineSearch = true)
        {
            this.page = page;
            host = page.Host;
            th = host.Th;
            this.inlineSearch = inlineSearch;
            m = th.Margin;
            right = th.CanvasW * th.Scale - th.Margin;
            contentW = right - m;
            pad = Basics.RimPad(th);
            discover = new ScrollLayer(Px(inlineSearch ? Shelves.Clip : FocusClip), inlineSearch ? Ui.H : Px(Basics.ContentBottom));
            Add(discover.Window);
            Add(mine);
            field = discover.Item(new RequestField(th), m, Px(FieldY), Px(920f), Px(72f));
            scope = discover.Text(th.Body, th.Muted, 400, m + Px(952f), Px(FieldY + 46f), Px(500f), text: T("requests.search.scope"));
            if (!inlineSearch) { field.Hide(); scope.Hide(); }
            field.Ok = OpenSearch;
            field.Keys = k => k == "Up" && OnUp() || k == "Down" && (shownRows.FirstOrDefault() is Row r ? FocusHeadingOrCards(r) : genres.FocusCurrent());
            cardW = CoverSize.CellWidth(contentW, th.CardGap, 6);
            cardH = cardW * 1.5f;
            genreW = CoverSize.CellWidth(contentW, th.CardGap, 4);
            genreH = genreW * 9 / 16;
            hits = MakeRow(new Row(""));
            rowsToLoad = new List<Row>
            {
                MakeRow(new Row("requests.trending", new RequestPages.Feed(DiscoverList.Trending))),
                MakeRow(new Row("requests.popular_movies", new RequestPages.Feed(DiscoverList.PopularMovies))),
                MakeRow(new Row("requests.popular_series", new RequestPages.Feed(DiscoverList.PopularSeries))),
                MakeRow(new Row("requests.upcoming", new RequestPages.Feed(DiscoverList.UpcomingMovies), new RequestPages.Feed(DiscoverList.UpcomingSeries))),
            };
            allRows = new List<Row> { hits };
            allRows.AddRange(rowsToLoad);
            genreTitle = discover.Text(th.Section, th.Ink, 700, m, 0, contentW, text: T("tab.genres"));
            genreTitle.Hide();
            genres = RequestPages.GenreRow(th, genreW, genreH, i => i < genreGroups.Count ? genreGroups[i] : null, OpenGenres,
                k => k == "Up" && (shownRows.LastOrDefault() is Row r ? r.Cards.FocusCurrent() : inlineSearch ? Basics.FocusShown(field) : OnUp()) || k == "Down");
            discover.Put(genres, m - pad, 0, contentW + 2 * pad, genreH + 2 * pad);
            genres.Hide();
            message = discover.Text(th.Body, th.Muted, 400, m, Px(inlineSearch ? FieldY + 150f : DiscoverTitle + 25f), contentW, maxLines: 2);

            // s3: four pills from the margin, 52 high; the list from 330, rows 105 high, 118 apart.
            var labels = FilterLabels();
            float x = m;
            for (int i = 0; i < labels.Length; i++)
            {
                int at = i;
                var p = new ChoicePill(th, labels[i], th.Primary, th.Calm, inset: Px(20f)) { Chosen = i == filter };
                float w = Basics.Measure(labels[i] + "  00", th.Caption, 600) + Px(44f);
                mine.Item(p, x, Px(FilterY), w, Px(52f));
                p.Ok = () => Choose(at);
                p.Keys = k => k == "Up" && OnUp() || k == "Down" && list.First() is FocusItem f && Basics.FocusShown(f);
                filters.Add(p);
                x += w + Px(16f);
            }
            list.Pad = pad;
            mine.Put(list, m - pad, Px(ListY) - pad, contentW + 2 * pad, Px(Basics.ContentBottom - ListY) + 2 * pad);
            steps = new ListSteps(list);
            emptyHero = mine.Text(th.DisplaySmall, th.Ink, 700, m, Px(ListY + 80f), contentW);
            emptyText = mine.Text(th.Body, th.Muted, 400, m, Px(ListY + 130f), contentW, maxLines: 2);
            ShowTab(Discover);
        }

        float Px(float v) => th.Px(v);

        static string[] FilterLabels() =>
            new[] { T("requests.filter.all"), T("requests.filter.running"), T("requests.filter.available"), T("requests.filter.problems") };

        IPageHost Act => host.Main;

        /// <summary>0 Entdecken, 1 Meine Anfragen.</summary>
        public int Tab => tab;

        /// <summary>Built ahead (the library's idle steps): a row of Meine Anfragen a step; false when they are there.</summary>
        public bool Grow()
        {
            if (rows.Count >= RowsAhead) return false;
            var r = NewRow();
            r.Hide();
            mine.Add(r);
            return true;
        }

        Row MakeRow(Row r)
        {
            r.Title = discover.Text(th.Section, th.Ink, 700, m, 0, contentW * 0.7f);
            r.Count = discover.Text(th.Caption, th.Muted, 400, right, 0, Px(400f), align: HorizontalAlignment.End);
            r.Title.Hide();
            r.Count.Hide();
            r.Cards = new RecyclingRow<MediaCard>(cardW, cardH, th.CardGap, () =>
            {
                var c = new MediaCard(th, row: true, chip: true);
                c.Ok = () => { if (c.Payload is RequestTitle t) RequestPages.OpenRequestTitle(host, t); };
                c.Keys = k => k == "Up" && (FocusLink(r) || Up(r)) || k == "Down" && Down(r);
                return c;
            }, (c, i) => { if (i < r.Items.Count) RequestPages.BindPoster(c, r.Items[i], cardW, cardH); else c.Payload = null; });
            r.Cards.OnFocusIndex = i => { if (i < r.Items.Count) OnTitleFocus?.Invoke(r.Items[i]); };
            discover.Put(r.Cards, m - pad, 0, contentW + 2 * pad, cardH + 2 * pad);
            r.Cards.Hide();
            if (r.Feeds.Count > 0)
            {
                r.Link = new HeadingLink(th, T(r.TitleKey) + "  ›");
                discover.Item(r.Link, m - Px(HeadingLink.Inset), 0, r.Link.WantedWidth, Px(LinkH));
                r.Link.Ok = () => RequestPages.OpenBrowse(host, T(r.TitleKey), r.Feeds);
                r.Link.Keys = k => k == "Up" && Up(r) || k == "Down" && r.Cards.FocusCurrent() || k == "Left" || k == "Right";
                r.Link.Hide();
            }
            return r;
        }

        /// <summary>Shows Entdecken or Meine Anfragen (its data is asked by <see cref="Load"/>).</summary>
        public void ShowTab(int k)
        {
            tab = k;
            discover.Window.Show(k == Discover);
            mine.Show(k == Mine);
        }

        /// <summary>The data of the shown tab (cached answers at once); [force] asks Meine Anfragen anew.</summary>
        public void Load(bool force = false)
        {
            req++;
            askedChanges = RequestsRepo.Changes;
            if (tab == Discover) LoadDiscover(); else LoadMine(force);
        }

        /// <summary>Shown again: what a request changed meanwhile is asked anew.</summary>
        public void Refresh()
        {
            if (askedChanges != RequestsRepo.Changes) Load(force: true);
        }

        /// <summary>The first focus: the field (Entdecken), the first row of the list, else the chosen filter.</summary>
        public IFocusItem First()
        {
            if (tab == Mine) return (IFocusItem)list.First() ?? filters[filter];
            if (inlineSearch) return field;
            var r = shownRows.FirstOrDefault()?.Cards;
            return r?.CellFor(r.FocusIndex);
        }

        /// <summary>Puts the focus on <see cref="First"/> (Entdecken without its field: the first row's current card).</summary>
        public bool FocusFirst()
        {
            if (tab == Discover && !inlineSearch) return shownRows.FirstOrDefault()?.Cards.FocusCurrent() == true;
            return First() is IFocusItem f && Basics.FocusShown(f);
        }

        /// <summary>Back from the scrolled content returns to the chooser with Entdecken at the top.</summary>
        public bool BackToTop()
        {
            if (tab != Discover || scrolledTo == 0) return false;
            foreach (var r in shownRows) r.Cards.ToStart();
            genres.ToStart();
            ScrollTo(0, false);
            return true;
        }

        /// <summary>Whether [item] is one of the section's.</summary>
        public bool Owns(IFocusItem item)
        {
            for (var v = item?.View; v != null; v = v.GetParent() as View) if (v == this) return true;
            return false;
        }

        // ---- Entdecken -------------------------------------------------------------------------------------------------

        void LoadDiscover()
        {
            int r = req;
            int waiting = rowsToLoad.Count;
            string failed = null;
            foreach (var row in rowsToLoad)
            {
                var rw = row;
                RequestPages.LoadFeeds(rw.Feeds, 1, pages =>
                {
                    if (r != req || !HasBody()) return;
                    if (pages.Values.All(p => p == null)) failed = RequestsRepo.LastError;
                    rw.Items = RequestPages.Interleave(pages, RowMax);
                    PlaceRows();
                    if (--waiting == 0) message.Set(shownRows.Count == 0 ? failed ?? T("requests.discover.empty") : "");
                });
            }
            var byKind = new Dictionary<MediaKind, IReadOnlyList<RequestGenre>>();
            foreach (var kind in new[] { MediaKind.Movie, MediaKind.Series })
            {
                var k = kind;
                RequestsRepo.Genres(k, offered =>
                {
                    if (r != req || !HasBody()) return;
                    byKind[k] = offered ?? new RequestGenre[0];
                    if (byKind.Count < 2) return;
                    genreGroups = byKind[MediaKind.Movie].Concat(byKind[MediaKind.Series]).GroupBy(g => g.Id).Select(g => g.ToList()).ToList();
                    PlaceRows();
                });
            }
            if (!string.IsNullOrWhiteSpace(query)) RequestsRepo.Search(query, found =>
            {
                if (r != req || !HasBody()) return;
                hits.Items = found ?? new RequestTitle[0];
                PlaceRows();
            });
        }

        void OpenGenres(List<RequestGenre> group) =>
            RequestPages.OpenBrowse(host, T("watch.tab.requests"), RequestPages.GenreFeeds(group), genreGroups, group);

        /// <summary>The rows with titles in their slots (a row moves only when its slot changed), then the genres.</summary>
        void PlaceRows()
        {
            hits.Title.Set(query.Length == 0 ? "" : T("requests.hits", query));
            hits.Count.Set(query.Length == 0 ? "" : hits.Items.Count == 1 ? T("requests.count_one") : T("requests.count", hits.Items.Count));
            shownRows = allRows.Where(x => x.Items.Count > 0).ToList();
            float y = inlineSearch ? Row1Title : DiscoverTitle;
            foreach (var r in allRows)
            {
                bool on = shownRows.Contains(r), linked = r.Link != null;
                r.Title.Show(on && !linked);
                r.Count.Show(on && r == hits);
                r.Link?.Show(on);
                r.Cards.Show(on);
                if (!on)
                {
                    if (r.Cards.Count > 0) r.Cards.SetCount(0, keepFocus: false);
                    continue;
                }
                if (r != hits) r.Title.Set(T(r.TitleKey));
                r.Top = y;
                r.Title.Place(m, Px(y), contentW * 0.7f);
                r.Count.Place(right, Px(y), Px(400f));
                // The linked title's text on the plain titles' baseline.
                if (linked) discover.Move(r.Link, m - Px(HeadingLink.Inset), Px(y) - r.Link.BaselineIn(Px(LinkH)));
                r.Cards.Position2D = new Position2D((int)r.Cards.PositionX, (int)(Px(y + 30f) - pad));
                int count = Math.Min(r.Items.Count, RowMax);
                if (r.Cards.Count != count) r.Cards.SetCount(count);
                r.Cards.Rebind();
                y += Pitch;
            }
            genreTop = y;
            bool g = genreGroups.Count > 0;
            genreTitle.Show(g);
            genres.Show(g);
            genreTitle.Place(m, Px(y), contentW);
            genres.Position2D = new Position2D((int)genres.PositionX, (int)(Px(y + 30f) - pad));
            if (genres.Count != genreGroups.Count) genres.SetCount(genreGroups.Count);
            genres.Rebind();
            Follow(Act.Focused);
        }

        bool FocusLink(Row r) => r.Link != null && r.Link.Visibility && Basics.FocusShown(r.Link);

        /// <summary>Down enters the linked title first, or the cards when the row has none.</summary>
        bool FocusHeadingOrCards(Row r) => FocusLink(r) || r.Cards.FocusCurrent();

        bool Up(Row r)
        {
            int k = shownRows.IndexOf(r);
            return k > 0 ? shownRows[k - 1].Cards.FocusCurrent() : inlineSearch ? Basics.FocusShown(field) : OnUp();
        }

        bool Down(Row r)
        {
            int k = shownRows.IndexOf(r);
            if (k + 1 < shownRows.Count) return FocusHeadingOrCards(shownRows[k + 1]);
            return genres.Visibility && genres.Count > 0 && genres.FocusCurrent() || k >= 0;
        }

        int scrolledTo;

        /// <summary>Entdecken scrolled down (true) or back to the top: the page's head gives way like Für dich's (a5/a6).</summary>
        public Action<bool> OnScrolled;

        void ScrollTo(int y, bool animate)
        {
            bool was = scrolledTo > 0;
            scrolledTo = y;
            discover.To(y, animate);
            if (was != y > 0) OnScrolled?.Invoke(y > 0);
        }

        /// <summary>Entdecken back at its top at once (the section left).</summary>
        public void Rest()
        {
            if (scrolledTo != 0) ScrollTo(0, false);
        }

        /// <summary>Focused rows scroll to a line with room for their heading, whole posters and the focus's rim (Android's follow).</summary>
        public void Follow(IFocusItem v)
        {
            if (v == null || tab != Discover || !Owns(v)) return;
            float top;
            if (genres.Owns(v)) top = genreTop;
            else top = shownRows.Skip(1).FirstOrDefault(r => r.Cards.Owns(v) || v == r.Link)?.Top ?? 0f;
            // A focused linked title needs its pill's room above the baseline, or the clip cuts it.
            float preferred = (inlineSearch ? ScrollTitle : FocusClip + 20f) + (v is HeadingLink ? LinkRoom : 0f);
            float focusedH = genres.Owns(v) ? genreH : cardH;
            float required = inlineSearch || top == 0f ? 0f : top + 30f + (focusedH + pad) / th.Scale - (Basics.ContentBottom - 36f);
            ScrollTo((int)Px(Math.Max(0f, Math.Max(top - preferred, required))), Ui.VisibleChain(this));
        }

        /// <summary>OK on the field: Suche's keyboard for the request service alone; Back brings its query here.</summary>
        void OpenSearch()
        {
            var p = host.Page(() => new SearchPage(host));
            p.ForRequests(query, q =>
            {
                if (q == query || !HasBody()) return;
                query = q;
                field.Query = q;
                hits.Items = new RequestTitle[0];
                Load();
            });
            host.Push(p);
        }

        // ---- Meine Anfragen --------------------------------------------------------------------------------------------

        void LoadMine(bool force)
        {
            int r = req;
            var last = RequestsRepo.LastMine();
            if (last != null) BindMine(last);
            RequestsRepo.MineOf(mineNow =>
            {
                if (r != req || !HasBody()) return;
                if (mineNow == null)
                {
                    if (data == null) { emptyHero.Set(T("error.hero")); emptyText.Set(RequestsRepo.LastError ?? ""); }
                    return;
                }
                BindMine(mineNow);
            }, force);
        }

        void BindMine(RequestsRepo.Mine mineNow)
        {
            data = mineNow;
            var counts = new[]
            {
                mineNow.Requests.Count + mineNow.Issues.Count,
                mineNow.Requests.Count(RequestsRepo.Running),
                mineNow.Requests.Count(x => x.Title.Status == Availability.Available && !RequestsRepo.Failed(x)),
                mineNow.Issues.Count(x => x.Open) + mineNow.Requests.Count(RequestsRepo.Failed),
            };
            var labels = FilterLabels();
            for (int i = 0; i < filters.Count; i++) filters[i].Label = labels[i] + "  " + counts[i];
            BindList();
        }

        void Choose(int i)
        {
            if (i == filter) return;
            filter = i;
            for (int j = 0; j < filters.Count; j++) filters[j].Chosen = j == i;
            BindList();
        }

        RequestRow NewRow()
        {
            var rw = new RequestRow(th);
            rw.SetSize((int)(contentW + 2 * pad), (int)(Px(RowH) + 2 * pad));
            rw.Ok = () => { if (RequestText.TitleOf(rw.Payload) is RequestTitle t) RequestPages.OpenRequestTitle(host, t); };
            rw.FocusChanged += (_, has) => { if (has && RequestText.TitleOf(rw.Payload) is RequestTitle t) OnTitleFocus?.Invoke(t); };
            rw.Keys = k => k == "Up" && list.First() == rw && Basics.FocusShown(filters[filter]);
            rows.Add(rw);
            return rw;
        }

        /// <summary>The entries of the chosen filter: requests and problems by time, downloads first.</summary>
        void BindList()
        {
            var d = data;
            if (d == null) return;
            IEnumerable<object> chosen;
            switch (filter)
            {
                case Running: chosen = d.Requests.Where(RequestsRepo.Running); break;
                case Available: chosen = d.Requests.Where(x => x.Title.Status == Availability.Available && !RequestsRepo.Failed(x)); break;
                case Problems: chosen = d.Issues.Where(x => x.Open).Cast<object>().Concat(d.Requests.Where(RequestsRepo.Failed)); break;
                default: chosen = d.Requests.Cast<object>().Concat(d.Issues); break;
            }
            var entries = chosen.OrderByDescending(e => e is MediaRequest q && q.Progress >= 0f)
                .ThenByDescending(e => e is MediaRequest q ? q.RequestedAt : ((MediaIssue)e).CreatedAt).ToList();
            emptyHero.Set(entries.Count == 0 ? T(filter == All ? "requests.mine.empty" : "requests.mine.none") : "");
            emptyText.Set(entries.Count == 0 && filter == All ? T("requests.mine.empty_text") : "");
            var f = Act.Focused;
            bool focused = f != null && list.Owns(f);
            int slot = (int)Px(RowPitch);
            steps.Set(entries.Select((e, i) => (Func<(View view, int slot)>)(() =>
            {
                var rw = i < rows.Count ? rows[i] : NewRow();
                rw.Show();
                if (e is MediaRequest q) { rw.Title = q.Title.Title; rw.Line = RequestText.Line(q); rw.State = RequestText.StateOf(q); }
                else if (e is MediaIssue iss) { rw.Title = iss.Title.Title; rw.Line = RequestText.IssueLine(iss); rw.State = RequestText.IssueStateOf(iss); }
                rw.Payload = e;
                var t = RequestText.TitleOf(e);
                if (rw.Focused && t != null) OnTitleFocus?.Invoke(t);
                rw.LoadPicture(t?.Poster, (int)Px(70f), (int)Px(97f), file => rw.Image = file);
                return (rw, slot);
            })).ToList(), keepScroll: true);
            if (focused && !list.Owns(Act.Focused)) Basics.FocusShown((IFocusItem)list.First() ?? filters[filter]);
        }

        /// <summary>The list's pictures come back (it is no recycling view).</summary>
        public void ReloadPictures()
        {
            foreach (var rw in rows)
                if (RequestText.TitleOf(rw.Payload) is RequestTitle t && rw.Visibility) rw.LoadPicture(t.Poster, (int)Px(70f), (int)Px(97f), file => rw.Image = file);
        }
    }

    /// <summary>
    /// Full lists reached from a row of Entdecken („Alle ansehen ›“), and a genre's titles under the genre strip (Android's
    /// RequestBrowsePage, c318f4a/96f3733): six posters a row, more pages as the focus nears the end.
    /// </summary>
    sealed class RequestBrowsePage : StackPage
    {
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly LoadingBlock loading;
        readonly StatusBlock status;
        readonly float cardW, cardH, genreW, genreH, genreTop;
        readonly int pad;
        readonly BaselineText genreLabel, genreResults;
        List<List<RequestGenre>> genreGroups = new List<List<RequestGenre>>();
        readonly RecyclingRow<MediaCard> genres;
        readonly List<RequestTitle> items = new List<RequestTitle>();
        readonly HashSet<string> seen = new HashSet<string>();
        readonly RecyclingGrid<MediaCard> grid;
        readonly PostOnce next;
        IReadOnlyList<RequestPages.Feed> activeFeeds = new RequestPages.Feed[0];
        int nextPage = 1, request;
        bool querying;

        public RequestBrowsePage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", "");
            cardW = CoverSize.CellWidth(ContentW, Th.CardGap, 6);
            cardH = cardW * 1.5f;
            pad = Basics.RimPad(Th);
            genreW = CoverSize.CellWidth(ContentW, Th.CardGap, 4);
            genreH = genreW * 9 / 16;
            genreTop = Px(290f);
            genreLabel = Text(Th.Section, Th.Ink, 700, M, genreTop - Px(18f), ContentW, text: T("tab.genres"));
            genreResults = Text(Th.Section, Th.Ink, 700, M, genreTop + genreH + Px(50f), ContentW);
            genres = RequestPages.GenreRow(Th, genreW, genreH, i => i < genreGroups.Count ? genreGroups[i] : null, ChooseGenre,
                k => k == "Down" && grid.Count > 0 && grid.FocusCurrent());
            Put(genres, M - pad, genreTop - pad, ContentW + 2 * pad, genreH + 2 * pad);
            grid = new RecyclingGrid<MediaCard>(6, cardW, cardH, Th.CardGap, cardH + Px(20f), () =>
            {
                var c = new MediaCard(Th, row: true, chip: true);
                c.Ok = () => { if (c.Payload is RequestTitle t) RequestPages.OpenRequestTitle(Host, t); };
                c.Keys = k => k == "Up" && grid.FocusIndex < grid.Columns && genres.Visibility && genres.FocusCurrent();
                return c;
            }, (c, i) => { if (i < items.Count) RequestPages.BindPoster(c, items[i], cardW, cardH); else c.Payload = null; });
            Put(grid, M - pad, Px(252f) - pad, ContentW + 2 * pad, Px(Basics.ContentBottom - 252f) + 2 * pad);
            grid.OnFocusIndex = i => { if (i >= items.Count - 6) next.Post(); };
            next = new PostOnce(LoadNext);
            loading = new LoadingBlock(Th);
            Add(loading);
            status = new StatusBlock(Th);
            Add(status);
            loading.Hide();
            status.Hide();
        }

        public override string Art => WatchPages.PageArt(Th, "watch");

        protected override IRecycling Content => genreGroups.Count == 0 && grid.Visibility ? grid : null;

        public override IFocusItem DefaultFocus()
        {
            if (status.Visibility) return status.Primary;
            if (genreGroups.Count > 0) return genres.CellFor(genres.FocusIndex) ?? (IFocusItem)backItem;
            return grid.CellFor(grid.FocusIndex) ?? (IFocusItem)backItem;
        }

        public override void OnShown()
        {
            if (genreGroups.Count > 0 && (Act.Focused == null || Act.Focused == backItem)) genres.FocusCurrent();
        }

        public void Bind(string title, IReadOnlyList<RequestPages.Feed> feeds, List<List<RequestGenre>> groups = null, List<RequestGenre> genre = null)
        {
            groups = groups ?? new List<List<RequestGenre>>();
            head.title.Set(title);
            head.subtitle.Set(groups.Count == 0 ? T("watch.tab.requests") : T("requests.genres.subtitle"));
            genreGroups = groups;
            bool g = groups.Count > 0;
            genres.Show(g);
            genreLabel.Show(g);
            genreResults.Show(g);
            genres.SetCount(groups.Count, keepFocus: false);
            genres.Rebind();
            float cardsTop = g ? genreTop + genreH + Px(73f) : Px(252f);
            grid.Position2D = new Position2D((int)grid.PositionX, (int)(cardsTop - pad));
            grid.SetSize((int)(ContentW + 2 * pad), (int)(Math.Max(Px(Basics.ContentBottom) - cardsTop, cardH) + 2 * pad));
            if (genre != null)
            {
                genreResults.Set(genre[0].Name);
                int at = groups.IndexOf(genre);
                if (at >= 0) genres.FocusCurrent(at);
            }
            loading.Bind(title);
            Reset(feeds);
        }

        void ChooseGenre(List<RequestGenre> group)
        {
            genreResults.Set(group[0].Name);
            Reset(RequestPages.GenreFeeds(group));
        }

        void Reset(IReadOnlyList<RequestPages.Feed> feeds)
        {
            request++;
            items.Clear();
            seen.Clear();
            grid.SetCount(0, keepFocus: false);
            grid.Rebind();
            activeFeeds = feeds;
            nextPage = 1;
            querying = false;
            status.Hide();
            loading.Show(genreGroups.Count == 0);
            LoadNext();
        }

        void LoadNext()
        {
            if (querying || activeFeeds.Count == 0) return;
            int token = request;
            querying = true;
            RequestPages.LoadFeeds(activeFeeds, nextPage, pages =>
            {
                if (token != request || !HasBody()) return;
                querying = false;
                loading.Hide();
                var combined = RequestPages.Interleave(pages).Where(t => seen.Add(t.Key)).ToList();
                items.AddRange(combined);
                bool any = pages.Values.Any(p => p != null);
                if (any)
                {
                    activeFeeds = pages.Where(kv => kv.Value?.HasMore == true).Select(kv => kv.Key).ToList();
                    nextPage++;
                }
                grid.SetCount(items.Count);
                grid.Rebind();
                if (items.Count == 0 && activeFeeds.Count > 0 && any) Ui.Post(() => { if (token == request && HasBody()) LoadNext(); });
                else if (items.Count == 0)
                {
                    var error = !any ? RequestsRepo.LastError : null;
                    if (genreGroups.Count > 0) genreResults.Set(error ?? T("requests.discover.empty"));
                    else
                    {
                        status.Bind(T("requests.discover.empty"), "", error ?? "", error != null ? T("action.retry") : T("common.back"),
                            () => { if (error != null) LoadNext(); else Act.Back(); });
                        status.Show();
                        if (IsShown) RequestFocus(status.Primary);
                    }
                }
                else
                {
                    status.Hide();
                    if (IsShown && genreGroups.Count == 0 && Unchosen()) grid.FocusCurrent();
                }
            });
        }
    }
}
