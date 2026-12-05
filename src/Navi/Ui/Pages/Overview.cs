using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// A library's titles (Android's ui/pages/Overview.kt OverviewPage; docs/design.md of NaviAndroidTV → Overview
    /// views; design renderings 01–05): all movies or series (21/22), a genre's titles (55 …) and the person's list
    /// (Liste; empty: the status view 19), in four views — Breitbild (render.py's 16:10 grid), Poster (2:3 with the title
    /// and a line under each), Liste (one row each) and Kompakt (posters only, the focused title's facts above them, an A–Z
    /// bar while sorted by name) — each in three sizes. The toolbar on the title line switches the view with one press;
    /// „⇅ Sortierung“ and „Filter“ open the „Darstellung“ panel (view, size, sort, filters; every choice applies at once,
    /// Back closes it). Filme and Serien each keep theirs (config `watch.views.&lt;key&gt;`, <see cref="LibraryView"/>). One
    /// <see cref="RecyclingGrid{C}"/> for every view (another view makes its few cells anew, once); the items come page by
    /// page as the grid needs them, with only the facts and the picture the view shows. Rows under the content's bottom
    /// line peek in like the design's, the focus scrolls them up first.
    ///
    /// Ansehen (Watch.cs) opens it through <see cref="ShowAll"/>, <see cref="ShowGenre"/> and
    /// <see cref="ShowList"/>, bound before the push; <see cref="IsLook"/> checks the API's view names.
    ///
    /// Tizen: the grid is sized only by <see cref="Apply"/> (no pool for a view it never shows); the compact view's line
    /// follows the focus a tick after the key (its texts are more than S3's budget for a key's frame); a cell bound again
    /// with the item it shows keeps its picture (no placeholder flash); the panel keeps the focus inside as an
    /// <see cref="IFocusMover"/> (Android: its focusSearch).
    /// </summary>
    sealed class OverviewPage : StackPage, ViewPanel.IListener
    {
        enum Mode { All, Genre, List }

        const int PageSize = 60;
        const int LoadingMs = 150;
        /// <summary>The A–Z bar jumps when a letter rests this long (holding Up/Down asks nothing in between).</summary>
        const int JumpMs = 250;
        /// <summary>How long after a key the compact view's line shows the focused title (one binder tick).</summary>
        const int InfoMs = 40;

        static Config Cfg => PluginRegistry.Config;

        Mode mode = Mode.All;
        MediaKind kind = MediaKind.Movie;
        Genre genre;
        LibraryView view = new LibraryView();
        /// <summary>
        /// The profile whose look it shows (Android 96f3733: the view and size are the profile's, kept on the library's
        /// server by <see cref="ProfilePreferences"/>; sort and filters stay this TV's); null without such a library.
        /// </summary>
        ProfilePreferences.Account preferenceAccount;
        /// <summary>Opened on a list once (built ahead it only took a look's shape).</summary>
        bool opened;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText rowTitle;
        readonly InfoLine info;
        readonly float screenH;
        /// <summary>The view the grid's cells are made for (another one makes them anew).</summary>
        LibraryLook cellsLook;
        LibraryView.Shape shape;
        readonly RecyclingGrid<FocusItem> grid;
        readonly LetterBar letters;
        // The toolbar (design 01): four view segments on one calm pill, the sort and the filter pill, right-aligned.
        readonly PanelSurface segmentsBack;
        readonly List<ToolPill> segments = new List<ToolPill>();
        readonly List<BaselineText> tips = new List<BaselineText>();
        readonly ToolPill sortPill, filterPill;
        readonly LoadingBlock loading;
        readonly StatusBlock status;
        readonly View scrim;
        ViewPanel panel;
        /// <summary>The pill that opened the panel (the focus returns there).</summary>
        FocusItem opener;
        MediaItem[] items = new MediaItem[0];
        /// <summary>The request [items] belong to: a page of another list (sort, filters changed meanwhile) is never mixed in.</summary>
        int itemsReq = -1;
        int total;
        /// <summary>The titles without the filters (0: not asked, or no filter on).</summary>
        int allTotal;
        /// <summary>The library's age ratings for an age limit (asked when one is set; per kind).</summary>
        IReadOnlyList<string> ratings;
        readonly HashSet<int> pending = new HashSet<int>();
        /// <summary>Page starts answered for the current request: asked once each.</summary>
        readonly HashSet<int> answered = new HashSet<int>();
        int req;
        IDisposable jumpLater, infoLater, loadingLater;

        public OverviewPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", "");
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW);
            screenH = Px(1080f);
            cellsLook = view.Look;
            shape = LibraryView.ShapeOf(view.Look, view.Size, ContentW, Th.CardGap, Th.Scale);
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<FocusItem>(shape.Columns, shape.CellW, shape.CellH, shape.GapX, shape.Pitch, () => Cell(cellsLook), BindCell);
            // A pool per look: another look's cells wait hidden, grown ahead while the overview shows (GrowAhead).
            grid.MakeOf = l => Cell((LibraryLook)l);
            grid.Kind = cellsLook;
            // No height yet: the pool is made for the view the library keeps (Apply), not for the default one first.
            Put(grid, M - pad, shape.Top - pad, shape.Width + 2 * pad, 0);
            // Below the content's bottom line rows only peek in (the focus never rests there).
            grid.Peek = (int)(screenH - Px(Basics.ContentBottom) - pad);
            grid.OnFocusIndex = Focused;
            info = new InfoLine(Th);
            Put(info, M, Px(300f) - info.BaselineY, ContentW - Px(LibraryView.BarW + 24f), info.BaselineY + info.Descent);
            letters = Item(new LetterBar(Th), Right - Px(LibraryView.BarW), Px(262f), Px(LibraryView.BarW), Px(782f));
            letters.OnMove = _ => { jumpLater?.Dispose(); jumpLater = MainTimer.After(JumpMs, () => { jumpLater = null; Jump(); }); };
            letters.Ok = () => grid.FocusCurrent();
            var step = letters.Keys;
            letters.Keys = k => k == "Left" && grid.FocusCurrent() || step(k);
            segmentsBack = Put(new PanelSurface(Th.Calm, Px(24f)), 0, Px(130f), Px(64f) * LibraryView.Looks.Length, Px(48f));
            foreach (var l in LibraryView.Looks)
            {
                var look = l;
                var s = Item(new ToolPill(Th, Glyphs.Of(l), segment: true) { Label = LookName(l) }, 0, Px(130f), Px(64f), Px(48f));
                s.Ok = () => OnLook(look);
                segments.Add(s);
                // The focused segment names its view under it (design 01: "Poster" at baseline 209).
                var tip = Text(Th.Caption, Th.Ink, 600, 0, Px(209f), Px(160f), text: s.Label, align: HorizontalAlignment.Center);
                tip.Hide();
                tips.Add(tip);
                s.FocusChanged += (item, has) => { if (has) tip.Show(); else tip.Hide(); };
            }
            sortPill = Item(new ToolPill(Th, Glyphs.Sort, segment: false), 0, Px(130f), Px(120f), Px(48f));
            filterPill = Item(new ToolPill(Th, Glyphs.Filter, segment: false), 0, Px(130f), Px(120f), Px(48f));
            sortPill.Ok = () => OpenPanel(sortPill);
            filterPill.Ok = () => OpenPanel(filterPill);
            foreach (var v in segments.Concat(new[] { sortPill, filterPill })) v.Keys = k => k == "Down" && Down();
            loading = new LoadingBlock(Th);
            Add(loading);
            status = new StatusBlock(Th);
            Add(status);
            scrim = Basics.Box(Ui.W, Ui.H);
            scrim.BackgroundColor = Colors.C(Th.Scrim);
            Add(scrim);
            scrim.Hide();
            loading.Hide();
            status.Hide();
        }

        /// <summary>An overview's look by the API's name (LibraryView's ids: wide, poster, list, compact).</summary>
        public static bool IsLook(string id) => LibraryView.LookOf(id) != null;

        public override string Art => WatchPages.PageArt(Th, kind == MediaKind.Series ? "watch.series" : "watch");

        protected override IRecycling Content => !status.Visibility && grid.Visibility ? grid : null;

        public override IFocusItem DefaultFocus()
        {
            if (status.Visibility) return status.Primary;
            if (grid.Count > 0 && grid.Ready()) return grid.CellFor(grid.FocusIndex);
            return backItem;
        }

        /// <summary>Down from the header's tools: the chosen view's segment.</summary>
        public override IFocusItem HeaderDown() => segments[(int)view.Look];

        public override void OnHidden()
        {
            jumpLater?.Dispose();
            jumpLater = null;
            infoLater?.Dispose();
            infoLater = null;
            ClosePanel(focus: false);
        }

        /// <summary>Back with the panel open: its list closes, then the panel (the focus returns to its pill).</summary>
        public override bool Dismiss()
        {
            var p = panel;
            if (p == null || !p.Visibility) return false;
            if (!p.Back()) ClosePanel(focus: true);
            return true;
        }

        // ---- what it shows ------------------------------------------------------------------------------------------

        public void ShowAll(MediaKind k)
        {
            Open(Mode.All, k, null);
            head.title.Set(k == MediaKind.Series ? T("all.series") : T("all.movies"));
            rowTitle.Set(k == MediaKind.Series ? T("all.series_row") : T("all.movies_row"));
            LoadItems();
        }

        public void ShowGenre(MediaKind k, Genre g)
        {
            Open(Mode.Genre, k, g);
            head.title.Set(g.Name);
            rowTitle.Set(k == MediaKind.Series ? T("genre.series_row", g.Name) : T("genre.movies_row", g.Name));
            LoadItems();
        }

        public void ShowList(MediaKind k)
        {
            Open(Mode.List, k, null);
            head.title.Set(T("list.title"));
            rowTitle.Set(T("list.row"));
            LoadItems();
        }

        /// <summary>
        /// Built ahead (Tizen, <see cref="StackScreen.BuildAhead"/>): the grid takes the shape of [k]'s look now, so its
        /// pool grows in the idle steps and the first <see cref="ShowAll"/> in that look makes no cells.
        /// </summary>
        public void Ahead(MediaKind k)
        {
            kind = k;
            Apply(Saved(ProfilePreferences.AccountOf()));
        }

        /// <summary>The look kept for this library and [account] (the profile's view and size over this TV's sort and filters).</summary>
        LibraryView Saved(ProfilePreferences.Account account)
        {
            var cfg = Cfg;
            return LibraryView.From(cfg == null ? null : ProfilePreferences.View(cfg, account, Key));
        }

        /// <summary>
        /// Shown (again): the profile's look as the config has it now (another profile's, or the server's answer since), and
        /// the server asked anew (Android's onShown).
        /// </summary>
        public override void OnShown()
        {
            if (opened)
            {
                var saved = Saved(preferenceAccount);
                if (!saved.Equals(view)) ShowChangedView(saved);
            }
            ProfilePreferences.Sync();
        }

        /// <summary>The library's own look (Filme and Serien each keep theirs).</summary>
        string Key => kind == MediaKind.Series ? "series" : "movies";

        void Open(Mode md, MediaKind k, Genre g)
        {
            if (k != kind) ratings = null;
            mode = md;
            kind = k;
            genre = g;
            ClosePanel(focus: false);
            opened = true;
            preferenceAccount = ProfilePreferences.AccountOf();
            Apply(Saved(preferenceAccount));
            req++;
            items = new MediaItem[0];
            itemsReq = -1;
            total = 0;
            allTotal = 0;
            pending.Clear();
            answered.Clear();
            grid.SetCount(0, keepFocus: false);
            Subtitle();
        }

        /// <summary>Shows [v]: the grid's shape, the toolbar, the panel.</summary>
        void Apply(LibraryView v)
        {
            view = v;
            bool bar = BarShown(v);
            var s = LibraryView.ShapeOf(v.Look, v.Size, ContentW, Th.CardGap, Th.Scale, bar);
            bool remake = cellsLook != v.Look;
            cellsLook = v.Look;
            shape = s;
            int pad = Basics.RimPad(Th);
            grid.Position2D = new Position2D((int)(M - pad), (int)(s.Top - pad));
            // Tizen: without a height the reshape makes no cells; the new height then makes the pool once, for the new shape.
            grid.SetSize(Math.Max(1, (int)grid.SizeWidth), 0);
            grid.Reshape(s.Columns, s.CellW, s.CellH, s.Pitch, s.GapX, remake, v.Look);
            grid.SetSize((int)(s.Width + 2 * pad), (int)(screenH - s.Top + pad));
            forcedSeen = grid.ForcedTexts;
            if (v.Look == LibraryLook.Compact) info.Show(); else info.Hide();
            if (bar) letters.Show(); else letters.Hide();
            if (v.Look == LibraryLook.Wide && grid.Visibility) rowTitle.Show(); else rowTitle.Hide();
            for (int i = 0; i < segments.Count; i++) segments[i].Chosen = i == (int)v.Look;
            sortPill.Label = SortName(v.Sort);
            sortPill.Value = v.Reversed ? SortWay(v.Sort, true) : "";
            int n = v.FilterCount(mode == Mode.Genre, mode == Mode.List);
            filterPill.Label = T("view.filter");
            filterPill.Value = n == 0 ? "" : n == 1 ? FilterNames(v)[0] : n.ToString(CultureInfo.InvariantCulture);
            LayoutToolbar();
            // A panel still growing ahead is bound when it opens (OpenPanel).
            if (panel != null && panel.Built) panel.Bind(v, kind, mode == Mode.Genre, mode == Mode.List, s, FilterNames(v));
            if (v.Look == LibraryLook.Compact) ShowInfo();
        }

        static bool BarShown(LibraryView v) => v.Look == LibraryLook.Compact && v.Sort == MediaSort.Name;

        /// <summary>Right-aligned on the content's edge at y 130: the segments, 16, the sort pill, 16, the filter pill.</summary>
        void LayoutToolbar()
        {
            float y = Px(130f), gap = Px(16f);
            float fw = filterPill.WidthFor(), x = Right - fw;
            Resize(filterPill, fw);
            Move(filterPill, x, y);
            float sw = sortPill.WidthFor();
            x -= gap + sw;
            Resize(sortPill, sw);
            Move(sortPill, x, y);
            float w = Px(64f);
            x -= gap + w * segments.Count;
            segmentsBack.Position2D = new Position2D((int)x, (int)y);
            for (int i = 0; i < segments.Count; i++)
            {
                Move(segments[i], x + i * w, y);
                tips[i].Place(x + i * w + w / 2, Px(209f), Px(160f));
            }
        }

        /// <summary>"Serien · Alle · 22 Titel".</summary>
        void Subtitle()
        {
            var words = kind == MediaKind.Series ? T("watch.tab.series") : T("watch.tab.movies");
            var tab = mode == Mode.All ? T("tab.all") : mode == Mode.Genre ? T("tab.genres") : T("tab.list");
            var path = T("path", words, tab);
            head.subtitle.Set(itemsReq != req || total == 0 ? path
                : Filtered() && allTotal > 0 ? T("path", path, T("overview.n_of_m", total, allTotal))
                : T("path", path, total == 1 ? T("overview.title_one") : T("overview.titles", total)));
        }

        // ---- data ---------------------------------------------------------------------------------------------------

        MediaQuery Query(int start, int limit = PageSize, LibraryView v = null) =>
            (v ?? view).Query(kind, start, limit, genre: mode == Mode.Genre ? genre?.Id : null, list: mode == Mode.List, ratings: ratings);

        /// <summary>
        /// Asks the first page of the list. [keep]: the same list in another view (other facts and pictures): the items
        /// shown stay as stand-ins until their pages come again; otherwise the grid keeps what it shows until the answer
        /// (no loading view unless it takes more than 150 ms and nothing shows).
        /// </summary>
        void LoadItems(bool keep = false)
        {
            int r = req;
            // An age limit needs the library's ratings first (cached by the repository).
            if (view.AgeMax >= 0 && ratings == null)
            {
                MediaRepo.AgeRatings(kind, rs => { if (r == req && HasBody()) { ratings = rs ?? new string[0]; LoadItems(keep); } });
                return;
            }
            pending.Clear();
            answered.Clear();
            CountAll(r);
            if (keep) itemsReq = r;
            loadingLater?.Dispose();
            loadingLater = MainTimer.After(LoadingMs, () =>
            {
                loadingLater = null;
                if (r == req && itemsReq != r && grid.Count == 0 && HasBody() && !status.Visibility) ShowLoading();
            });
            pending.Add(0);
            MediaRepo.Page(Query(0), p =>
            {
                if (r != req || !HasBody()) return;
                pending.Remove(0);
                if (p == null)
                {
                    if (itemsReq == r && grid.Count > 0) return;
                    status.Bind(T("error.hero"), T("watch.unreachable.text"), MediaRepo.LastError ?? "", T("action.retry"), Reload);
                    ShowStatus();
                    return;
                }
                answered.Add(0);
                if (itemsReq != r || p.Total != items.Length) items = new MediaItem[p.Total];
                itemsReq = r;
                for (int i = 0; i < p.Items.Count && i < items.Length; i++) items[i] = p.Items[i];
                total = p.Total;
                Subtitle();
                panel?.Counts(total, allTotal, Filtered());
                if (p.Total == 0) { ShowEmpty(); return; }
                ShowGrid(keep);
            });
        }

        /// <summary>With filters on: the titles without them, for „12 von 36 Titeln“ (one count, no items).</summary>
        void CountAll(int r)
        {
            allTotal = 0;
            if (!Filtered()) return;
            MediaRepo.Page(Query(0, 0, view.Unfiltered()), p =>
            {
                if (r != req || p == null || !HasBody()) return;
                allTotal = p.Total;
                Subtitle();
                panel?.Counts(total, allTotal, true);
            });
        }

        bool Filtered() => view.FilterCount(mode == Mode.Genre, mode == Mode.List) > 0;

        void Reload()
        {
            req++;
            LoadItems();
        }

        /// <summary>The same list again after a title changed (a mark, „Merken“): the shown titles stay until their pages come.</summary>
        void Refresh()
        {
            req++;
            LoadItems(keep: true);
        }

        /// <summary>Loads the page around [i] (the grid scrolled there); each page once per request, a failed one again later.</summary>
        void Need(int i)
        {
            if (itemsReq != req) return;
            int start = i / PageSize * PageSize;
            if (answered.Contains(start) || !pending.Add(start)) return;
            int r = req;
            MediaRepo.Page(Query(start), p =>
            {
                if (r != req || !HasBody()) return;
                pending.Remove(start);
                if (p == null) return;
                answered.Add(start);
                bool filled = false;
                for (int k = 0; k < p.Items.Count; k++)
                {
                    int j = start + k;
                    if (j < items.Length && !ReferenceEquals(items[j], p.Items[k])) { items[j] = p.Items[k]; filled = true; }
                }
                // Only new items bind again (a cached answer comes at once: no rebind without anything new).
                if (filled) { grid.Rebind(); forcedSeen = grid.ForcedTexts; ShowInfo(); }
            });
        }

        MediaItem At(int i) => i >= 0 && i < items.Length ? items[i] : null;

        void ShowLoading()
        {
            loading.Bind(T("loading.hero"));
            rowTitle.Hide();
            grid.Hide();
            info.Hide();
            status.Hide();
            loading.Show();
        }

        void ShowStatus()
        {
            rowTitle.Hide();
            grid.Hide();
            info.Hide();
            letters.Hide();
            loading.Hide();
            status.Show();
            // The view came up with the focus on "Zurück" while it loaded: the primary action takes it now.
            if (IsShown && Unchosen()) RequestFocus(status.Primary);
        }

        void ShowGrid(bool keep)
        {
            loading.Hide();
            status.Hide();
            grid.Show();
            if (view.Look == LibraryLook.Wide) rowTitle.Show(); else rowTitle.Hide();
            if (view.Look == LibraryLook.Compact) info.Show(); else info.Hide();
            if (BarShown(view)) letters.Show(); else letters.Hide();
            if (!keep || grid.Count != items.Length) grid.SetCount(items.Length, keepFocus: keep);
            grid.Rebind();
            forcedSeen = grid.ForcedTexts;
            Focused(grid.FocusIndex);
            if (!keep && IsShown) Ui.Post(() => { if (IsShown && Unchosen()) grid.FocusCurrent(0); });
        }

        /// <summary>Nothing: the list's own empty view (19), else "Keine Titel" with the way back (filters off).</summary>
        void ShowEmpty()
        {
            bool filtered = view.FilterCount(mode == Mode.Genre, mode == Mode.List) > 0;
            if (mode == Mode.List && !filtered)
                status.Bind(T("list.empty"), T("list.empty_meta"), T("list.empty_text"), T("list.discover_movies"),
                    () => Host.Home("movies"), T("list.discover_series"), () => Host.Home("series"), T("list.discover"),
                    new List<(string, Action)> { (T("watch.tab.movies"), () => Host.Home("movies")), (T("watch.tab.series"), () => Host.Home("series")) });
            else if (filtered)
                status.Bind(T("overview.none"), T("overview.none_meta"), T("overview.none_text"), T("overview.reset"),
                    () => Change(view.Unfiltered()));
            else status.Bind(T("overview.none"), "", "", T("action.retry"), Reload);
            grid.SetCount(0, keepFocus: false);
            ShowStatus();
        }

        // ---- cells --------------------------------------------------------------------------------------------------

        /// <summary>A cell for the grid's view; Up from the top row goes to the chosen view's segment (Android's focusSearch).</summary>
        FocusItem Cell(LibraryLook look)
        {
            FocusItem c;
            switch (look)
            {
                case LibraryLook.Wide: c = new MediaCard(Th); break;
                case LibraryLook.Poster: c = new PosterCard(Th, compact: false); break;
                case LibraryLook.List: c = new TitleRow(Th); break;
                default: c = new PosterCard(Th, compact: true); break;
            }
            c.Ok = () => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); };
            // A long OK: the title's options (owner 2026-11-29, d1); a change asks the list again (its marks and filters).
            c.LongOk = () => { if (c.Payload is MediaItem it) WatchPages.Options(Host, c, it, WatchPages.Context.None, Refresh); };
            c.Keys = k => k == "Up" && grid.FocusIndex < grid.Columns && RequestFocus(HeaderDown());
            return c;
        }

        void BindCell(FocusItem c, int i)
        {
            var item = At(i);
            // Tizen: the same item bound again keeps its picture (a page answered, the view shown again).
            bool same = item != null && ReferenceEquals(c.Payload, item);
            c.Payload = item;
            // Not there yet, or a stand-in from the view before: its page comes (once).
            if (item == null || !answered.Contains(i / PageSize * PageSize)) Need(i);
            long now = Clock.NowMs;
            switch (c)
            {
                case MediaCard card:
                    card.Title = item == null ? "" : item.SeriesName ?? item.Title;
                    card.Progress = item != null && LibraryView.Started(item) ? item.Progress : -1f;
                    card.Watched = item?.Played == true;
                    if (!same || card.Image == null) Picture(card, item, ImageKind.Card, shape.CellW, shape.CellH, f => card.Image = f);
                    break;
                case PosterCard poster:
                    poster.Bind(item, now);
                    if (!same || poster.Image == null) Picture(poster, item, ImageKind.Poster, shape.CellW, shape.PictureH, f => poster.Image = f);
                    break;
                case TitleRow row:
                    row.Bind(item, now);
                    if (!same || row.Image == null) Picture(row, item, ImageKind.Card, TitleRow.ThumbW(shape.CellH, Th), shape.CellH - Px(10f), f => row.Image = f);
                    break;
            }
        }

        /// <summary>[item]'s picture of [kind] decoded at [w] × [h] (the server scales it to the width).</summary>
        static void Picture(FocusItem c, MediaItem item, ImageKind kind, float w, float h, Action<string> set) =>
            c.LoadPicture(item?.Image(kind, (int)w), (int)w, (int)h, set);

        /// <summary>
        /// The focus moved to [i]: the compact view's line, the A–Z bar's letter. Tizen: rows the key had to bind at once
        /// (S3's budget: their texts land in the key's frame) are noted in /diag.
        /// </summary>
        void Focused(int i)
        {
            ShowInfo();
            if (letters.Visibility && At(i) is MediaItem it) letters.Current = Letters.Position(Letters.Of(it.SeriesName ?? it.Title));
            int forced = grid.ForcedTexts - forcedSeen;
            forcedSeen = grid.ForcedTexts;
            if (forced > 0) Diag.Note($"overview {LibraryView.Id(view.Look)}: {forced} texts in the key's frame (rows at once {grid.ForcedRows}, on the ticker {grid.DeferredRows})");
        }

        int forcedSeen;

        /// <summary>The compact view's line shows the grid's current title a tick later (keys in a row show only the last).</summary>
        void ShowInfo()
        {
            if (view.Look != LibraryLook.Compact) return;
            infoLater?.Dispose();
            infoLater = MainTimer.After(InfoMs, () =>
            {
                infoLater = null;
                if (HasBody() && view.Look == LibraryLook.Compact) info.Show(At(grid.FocusIndex), Clock.NowMs);
            });
        }

        /// <summary>Down from the toolbar: the grid's current title (or the status view's action).</summary>
        bool Down()
        {
            if (status.Visibility) return RequestFocus(status.Primary);
            return grid.Count > 0 && grid.FocusCurrent();
        }

        /// <summary>
        /// The A–Z bar rested on a letter: the grid moves to its first title (one count of the titles before it), the focus
        /// stays on the bar (Left or OK takes it there).
        /// </summary>
        void Jump()
        {
            if (!HasBody()) return;
            var letter = Letters.All[letters.Current];
            var bound = Letters.Bound(letter, view.Reversed);
            if (bound == null) { LandAt(0); return; }
            int r = req;
            MediaRepo.Page(Query(0, 1).With(nameLessThan: bound), p =>
            {
                if (r != req || p == null || total == 0 || !HasBody()) return;
                LandAt(Math.Min(Letters.Index(p.Total, total, view.Reversed), total - 1));
            });
        }

        void LandAt(int i)
        {
            int t0 = BaselineText.Changes;
            grid.MoveTo(i);
            forcedSeen = grid.ForcedTexts;
            Diag.Note($"overview jump to {i}: {BaselineText.Changes - t0} texts in its frame");
            ShowInfo();
        }

        // ---- the „Darstellung“ panel ----------------------------------------------------------------------------------

        /// <summary>The panel, made (hidden) the first time it is needed: in a prebuild step (<see cref="GrowAhead"/>), else at its first OK.</summary>
        void MakePanel()
        {
            if (panel != null) return;
            panel = new ViewPanel(Host, this);
            Put(panel, Px(1168f), Px(112f), Px(640f), Px(932f));
        }

        /// <summary>
        /// Tizen, built ahead: the „Darstellung“ panel (17 controls and their texts), its frame and then a section a step
        /// (<see cref="ViewPanel.Grow"/>), so the first OK on Sortierung or Filter only binds and shows it (review
        /// 2026-11-28: built in the key's frame, several hundred ms on the Q60R).
        /// </summary>
        public override bool GrowAhead()
        {
            if (panel == null) { MakePanel(); return true; }
            if (panel.Grow()) return true;
            return opened && GrowLooks();
        }

        /// <summary>
        /// Opened once (a spare built ahead never shows a look): one cell of another look's pool a step, at the size the
        /// overview shows, so choosing that look (its segment, the panel) only binds (≈ 35 cards were made in the key's frame).
        /// </summary>
        bool GrowLooks()
        {
            int pad = Basics.RimPad(Th);
            foreach (var l in LibraryView.Looks)
            {
                if (l == cellsLook) continue;
                var v = view.With(look: l);
                var s = LibraryView.ShapeOf(l, v.Size, ContentW, Th.CardGap, Th.Scale, BarShown(v));
                int n = grid.PoolFor(s.Columns, s.CellH, s.Pitch, (int)(screenH - s.Top + pad));
                if (grid.GrowKind(l, n, s.CellW, s.CellH)) return true;
            }
            return false;
        }

        void OpenPanel(FocusItem from)
        {
            MakePanel();
            panel.Bind(view, kind, mode == Mode.Genre, mode == Mode.List, shape, FilterNames(view));
            panel.Counts(total, allTotal, Filtered());
            opener = from;
            // Over everything of the page (Tizen: a focused control was raised over its neighbours for its seam).
            scrim.RaiseToTop();
            panel.RaiseToTop();
            scrim.Show();
            panel.Show();
            panel.FocusAt(from == sortPill ? ViewPanel.SortSection : ViewPanel.FilterSection);
        }

        void ClosePanel(bool focus)
        {
            var p = panel;
            if (p == null || !p.Visibility) return;
            p.Close();
            p.Hide();
            scrim.Hide();
            if (focus && IsShown) RequestFocus(opener ?? segments[(int)view.Look]);
        }

        /// <summary>A new look: kept for the library, shown at once; the list asked again only when it is another one.</summary>
        void Change(LibraryView v)
        {
            var old = view;
            if (v.Equals(old)) return;
            var fields = new List<string>();
            if (old.Look != v.Look) fields.Add("view");
            if (old.Size != v.Size) fields.Add("size");
            var cfg = Cfg;
            if (cfg != null) ProfilePreferences.SaveView(cfg, preferenceAccount, Key, v.ToJson(), fields);
            ShowChangedView(v);
        }

        /// <summary>[v] shown: the list asked again only when it is another one (another look: the same titles anew).</summary>
        void ShowChangedView(LibraryView v)
        {
            var old = view;
            Apply(v);
            bool sameList = old.With(look: v.Look, size: v.Size).Equals(v);
            if (!sameList) Reload();
            // The same titles in another view: other facts and pictures, the shown ones stay until they come.
            else if (old.Look != v.Look) { req++; LoadItems(keep: true); }
        }

        public void OnLook(LibraryLook look) => Change(view.With(look: look));

        public void OnSize(LibrarySize size) => Change(view.With(size: size));

        /// <summary>The chosen sort again turns its order round.</summary>
        public void OnSort(MediaSort sort) =>
            Change(sort == view.Sort ? view.With(reversed: !view.Reversed) : view.With(sort: sort, reversed: false));

        public void OnFilter(string name)
        {
            switch (name)
            {
                case LibraryView.FilterUnplayed: Change(view.With(unplayed: !view.Unplayed)); break;
                case LibraryView.FilterFavorites: Change(view.With(favorites: !view.Favorites)); break;
                case LibraryView.FilterUhd: Change(view.With(uhd: !view.Uhd)); break;
                case LibraryView.FilterSubtitles: Change(view.With(subtitles: !view.Subtitles)); break;
                default: Change(view.With(resumable: !view.Resumable)); break;
            }
        }

        public void OnAudio(string code) => Change(view.With(audio: code));

        public void OnAge(int max) => Change(view.With(ageMax: max));

        public void OnStudio(string id, string name) => Change(view.With(studioId: id, studioName: id == null ? "" : name));

        /// <summary>Every filter off; a genre's page keeps its genre, Liste its favourites (they are the page, not filters).</summary>
        public void OnReset() => Change(view.Unfiltered());

        public void OnGenre(string id, string name) => Change(view.With(genreId: id, genreName: id == null ? "" : name));

        public void OnYear(int year) => Change(view.With(year: year));

        /// <summary>The names of the filters that are on (the toolbar names one).</summary>
        List<string> FilterNames(LibraryView v)
        {
            var l = new List<string>();
            if (v.Unplayed) l.Add(T("filter.unplayed"));
            if (v.Favorites && mode != Mode.List) l.Add(T("filter.favorites"));
            if (v.Resumable) l.Add(T("filter.resumable"));
            if (v.GenreId != null && mode != Mode.Genre) l.Add(v.GenreName);
            if (v.Year > 0) l.Add(v.Year.ToString(CultureInfo.InvariantCulture));
            if (v.Uhd) l.Add(T("filter.uhd"));
            if (v.Subtitles) l.Add(T("filter.subtitles"));
            if (v.AudioLanguage != null) l.Add(ViewPanel.LanguageName(v.AudioLanguage));
            if (v.AgeMax >= 0) l.Add(ViewPanel.AgeName(v.AgeMax));
            if (v.StudioId != null) l.Add(v.StudioName);
            return l;
        }

        public static string LookName(LibraryLook l)
        {
            switch (l)
            {
                case LibraryLook.Wide: return T("view.wide");
                case LibraryLook.Poster: return T("view.poster");
                case LibraryLook.List: return T("view.list");
                default: return T("view.compact");
            }
        }

        public static string SortName(MediaSort s)
        {
            switch (s)
            {
                case MediaSort.Name: return T("sort.name");
                case MediaSort.Added: return T("sort.added");
                case MediaSort.Released: return T("sort.released");
                case MediaSort.Rating: return T("sort.rating");
                default: return T("sort.played");
            }
        }

        /// <summary>Which way [s] runs ([reversed]: turned round): "A–Z", "Neueste zuerst" …</summary>
        public static string SortWay(MediaSort s, bool reversed)
        {
            switch (s)
            {
                case MediaSort.Name: return reversed ? T("sort.za") : T("sort.az");
                case MediaSort.Rating: return reversed ? T("sort.worst") : T("sort.best");
                default: return reversed ? T("sort.oldest") : T("sort.newest");
            }
        }
    }
}
