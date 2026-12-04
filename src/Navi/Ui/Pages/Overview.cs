using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Navi.Core.Theming;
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
            backItem = Back();
            head = Heading("", "");
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW);
            screenH = Px(1080f);
            cellsLook = view.Look;
            shape = LibraryView.ShapeOf(view.Look, view.Size, ContentW, Th.CardGap, Th.Scale);
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<FocusItem>(shape.Columns, shape.CellW, shape.CellH, shape.GapX, shape.Pitch, Cell, BindCell);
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
            Apply(LibraryView.From(Cfg?.LibraryView(Key)));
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
            Apply(LibraryView.From(Cfg?.LibraryView(Key)));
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
            grid.Reshape(s.Columns, s.CellW, s.CellH, s.Pitch, s.GapX, remake);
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
        FocusItem Cell()
        {
            FocusItem c;
            switch (cellsLook)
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
            if (panel != null) return panel.Grow();
            MakePanel();
            return true;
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
            Cfg?.SetLibraryView(Key, v.ToJson());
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

    /// <summary>
    /// The „Darstellung“ panel (design 05, draft f1; Android's ViewPanel): an opaque panel on the right, inside the margins
    /// under the header, over a light scrim, in two pages. The view page (from „⇅ Sortierung“): Ansicht (the four views),
    /// Grösse (Gross · Mittel · Klein, "7 Poster pro Reihe"), Sortierung (the chosen one with its direction and ✓; again
    /// turns it round) and the row „Filter  Ungesehen, 4K ⌄“. The filter page (from „Filter“): the row „Ansicht · Poster,
    /// Mittel, Name A–Z ⌃“, Filter (Ungesehen, Favoriten, Angefangen), Bild, Ton und Untertitel (4K, Untertitel
    /// vorhanden), Eingrenzen (Tonsprache, Altersfreigabe „bis 12“, Studio / Sender, Genre, Jahr: each opens a list in the
    /// panel) and „12 von 36 Titeln“ with „Zurücksetzen“. Every choice applies at once (<see cref="IListener"/>); the focus
    /// stays inside (an <see cref="IFocusMover"/>; the list's rows keep it at their ends); Back closes the list, then the
    /// panel. No HDR chip: the library cannot filter by it (F1). Tizen: the lifted look is design.py's shadow, the sheet's
    /// gradient baked once for its size (<see cref="Basics.Diagonal"/>) and a 1 px ring (<see cref="Shapes.Ring"/>); the
    /// list's rows are made when it first opens.
    /// </summary>
    sealed class ViewPanel : FixedLayer, IFocusMover
    {
        public interface IListener
        {
            void OnLook(LibraryLook look);
            void OnSize(LibrarySize size);
            void OnSort(MediaSort sort);
            /// <summary>[name]: one of LibraryView's Filter… ids (Ungesehen, Favoriten, Angefangen, 4K, Untertitel) turned on or off.</summary>
            void OnFilter(string name);
            /// <summary>[id] null: any genre.</summary>
            void OnGenre(string id, string name);
            /// <summary>0: any year.</summary>
            void OnYear(int year);
            /// <summary>A sound language (<see cref="LibraryView.Audio"/>); null: any.</summary>
            void OnAudio(string code);
            /// <summary>Rated for this age or younger; -1: any.</summary>
            void OnAge(int max);
            /// <summary>[id] null: any studio.</summary>
            void OnStudio(string id, string name);
            /// <summary>„Zurücksetzen“: every filter off.</summary>
            void OnReset();
        }

        enum Pick { Audio, Age, Studio, Genre, Year }

        public const int SortSection = 0, FilterSection = 1;
        /// <summary>The room design.py's sheet shadow leaves around the panel (3 × its spot blur + its drop + 4).</summary>
        const int ShadowPad = 96;
        /// <summary>f1: the footer's line (the count and „Zurücksetzen“ centred on it).</summary>
        const float Footer = 804f;
        readonly IListener listener;
        readonly Theme th;
        readonly float pad, iw, panelH;
        readonly FixedLayer main = new FixedLayer(), filters = new FixedLayer(), pick = new FixedLayer();
        readonly BaselineText sub;
        BaselineText filterSub, sizeNote, pickTitle, pickSub, count;
        readonly List<PanelTile> tiles = new List<PanelTile>();
        readonly List<ChoicePill> sizes = new List<ChoicePill>();
        readonly List<PanelRow> sorts = new List<PanelRow>();
        PanelRow filterRow, viewRow, audioRow, ageRow, studioRow, genreRow, yearRow;
        PanelChip unplayed, favorites, resumable, uhd, subtitles;
        ChoicePill reset;
        RecyclingGrid<PanelRow> pickList;
        /// <summary>The parts made so far (<see cref="Grow"/>): the frame and heading with the panel, then a section a step.</summary>
        int stage;
        const int Stages = 6;
        readonly List<IFocusItem> scratch = new List<IFocusItem>();
        LibraryView view = new LibraryView();
        MediaKind kind = MediaKind.Movie;
        bool genrePage, pickSized;
        /// <summary>The list open in the panel and the row it came from; null: a page.</summary>
        Pick? picking;
        PanelRow pickFrom;
        /// <summary>The list's choices: an id (null: any) and its label.</summary>
        List<(string id, string label)> choices = new List<(string, string)>();
        int chosen, req;
        /// <summary>What the library offers for the rows (null: not asked yet); a row without choices is left out.</summary>
        IReadOnlyList<int> years;
        IReadOnlyList<string> ratings;
        IReadOnlyList<Studio> studios;

        public ViewPanel(IStackHost host, IListener listener)
        {
            this.listener = listener;
            th = host.Th;
            float w = th.Px(640f);
            panelH = th.Px(932f);
            pad = th.Px(36f);
            iw = w - 2 * pad;
            // The panel lifts off the page (design: a soft shadow 24 px below it), on the page's own light lifted
            // (#e1e4f1 → #c6cde1 from top left to bottom right) with a 1 px light edge.
            Add(Framed(Basics.NinePatch($"design_sheetshadow_{(int)th.PanelRadius}.9.png", borderOnly: true), -ShadowPad, -ShadowPad,
                w + 2 * ShadowPad, panelH + 2 * ShadowPad));
            // The sheet's gradient and its edge through Shapes.Get: a first run bakes them on a worker, never in a key's frame.
            var sheet = Basics.Placed(new ImageView());
            Add(Framed(sheet, 0, 0, w, panelH));
            int sheetW = (int)w, sheetH = (int)panelH;
            float radius = th.PanelRadius;
            uint top = th.SheetTop, bottom = th.SheetBottom, edgeTint = th.FocusFill;
            Shapes.Get(() => Basics.Diagonal(sheetW, sheetH, radius, top, bottom), u => { if (sheet.HasBody()) sheet.ResourceUrl = u; });
            var edge = Basics.Placed(new ImageView());
            Add(Framed(edge, 0, 0, w, panelH));
            Shapes.Get(() => Shapes.Ring(radius, 1f), u =>
            {
                if (!edge.HasBody()) return;
                var map = new PropertyMap();
                map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.NPatch));
                map.Add(ImageVisualProperty.URL, new PropertyValue(u));
                map.Add(ImageVisualProperty.BorderOnly, new PropertyValue(true));
                edge.Image = map;
                Basics.Tint(edge, edgeTint);
            });
            foreach (var layer in new[] { main, filters, pick })
            {
                layer.Size2D = new Size2D((int)w, (int)panelH);
                Add(layer);
            }
            filters.Hide();
            pick.Hide();
            Hide();

            main.Text(th.Symbol, th.Ink, 700, pad, th.Px(66f), iw, text: T("view.panel"));
            sub = main.Text(th.Caption, th.Muted, 400, pad, th.Px(102f), iw);
        }

        /// <summary>Every section is made (<see cref="Grow"/>).</summary>
        public bool Built => stage >= Stages;

        /// <summary>The panel's sections that are not made yet, at once (its first opening without the steps ahead).</summary>
        public void Complete()
        {
            while (Grow()) { }
        }

        /// <summary>
        /// Makes the next section (Ansicht, Grösse, Sortierung, the filter page's chips, its rows, the lists): false when all
        /// are there. Tizen: built ahead a section per prebuild step (<see cref="OverviewPage.GrowAhead"/>; the whole panel is
        /// some thirty controls and their texts, several hundred ms on the Q60R in one step).
        /// </summary>
        public bool Grow()
        {
            switch (stage)
            {
                case 0: MakeLooks(); break;
                case 1: MakeSizes(); break;
                case 2: MakeSorts(); break;
                case 3: MakeFilterChips(); break;
                case 4: MakeFilterRows(); break;
                case 5: MakePick(); break;
                default: return false;
            }
            stage++;
            return true;
        }

        void MakeLooks()
        {
            main.Text(th.Body, th.Ink, 600, pad, th.Px(150f), iw, text: T("view.look"));
            float tw = (iw - 3 * th.Px(12f)) / 4;
            for (int j = 0; j < LibraryView.Looks.Length; j++)
            {
                var l = LibraryView.Looks[j];
                var tile = main.Item(new PanelTile(th, Glyphs.Of(l), OverviewPage.LookName(l)), pad + j * (tw + th.Px(12f)), th.Px(166f), tw, th.Px(92f));
                tile.Ok = () => listener.OnLook(l);
                tiles.Add(tile);
            }
        }

        void MakeSizes()
        {
            main.Text(th.Body, th.Ink, 600, pad, th.Px(306f), iw, text: T("view.size"));
            sizeNote = main.Text(th.Caption, th.Muted, 400, pad + iw, th.Px(306f), iw / 2, align: HorizontalAlignment.End);
            main.Put(new PanelSurface(th.Calm, th.Px(26f)), pad, th.Px(322f), iw, th.Px(52f));
            float sw = iw / 3;
            for (int j = 0; j < LibraryView.Sizes.Length; j++)
            {
                var s = LibraryView.Sizes[j];
                var p = main.Item(new ChoicePill(th, SizeName(s), th.Primary, 0, size: th.Px(22f)), pad + j * sw, th.Px(322f), sw, th.Px(52f));
                p.Ok = () => listener.OnSize(s);
                sizes.Add(p);
            }
        }

        void MakeSorts()
        {
            main.Text(th.Body, th.Ink, 600, pad, th.Px(422f), iw, text: T("view.sort"));
            foreach (MediaSort s in Enum.GetValues(typeof(MediaSort)))
            {
                var sort = s;
                var row = main.Item(new PanelRow(th) { Label = OverviewPage.SortName(s) }, pad, th.Px(438f) + sorts.Count * th.Px(58f), iw, th.Px(50f));
                row.Ok = () => listener.OnSort(sort);
                sorts.Add(row);
            }
            // f1: the row to the filter page under the sorts.
            filterRow = main.Item(new PanelRow(th) { Label = T("view.filter"), Link = "down" }, pad, th.Px(766f), iw, th.Px(52f));
            filterRow.Ok = () => ShowPage(filters, unplayed);
        }

        /// <summary>The filter page's head, its row back to the view page and its chips (f1: Filter at 238, Bild, Ton und Untertitel at 346).</summary>
        void MakeFilterChips()
        {
            filters.Text(th.Symbol, th.Ink, 700, pad, th.Px(66f), iw, text: T("view.panel"));
            filterSub = filters.Text(th.Caption, th.Muted, 400, pad, th.Px(102f), iw);
            viewRow = filters.Item(new PanelRow(th) { Link = "up" }, pad, th.Px(126f), iw, th.Px(48f));
            viewRow.Ok = () => ShowPage(main, tiles[(int)view.Look]);
            filters.Text(th.Body, th.Ink, 600, pad, th.Px(222f), iw, text: T("view.filter"));
            filters.Text(th.Body, th.Ink, 600, pad, th.Px(330f), iw, text: T("filter.av"));
            unplayed = new PanelChip(th) { Label = T("filter.unplayed") };
            favorites = new PanelChip(th) { Label = T("filter.favorites") };
            resumable = new PanelChip(th) { Label = T("filter.resumable") };
            uhd = new PanelChip(th) { Label = T("filter.uhd") };
            subtitles = new PanelChip(th) { Label = T("filter.subtitles") };
            unplayed.Ok = () => listener.OnFilter(LibraryView.FilterUnplayed);
            favorites.Ok = () => listener.OnFilter(LibraryView.FilterFavorites);
            resumable.Ok = () => listener.OnFilter(LibraryView.FilterResumable);
            uhd.Ok = () => listener.OnFilter(LibraryView.FilterUhd);
            subtitles.Ok = () => listener.OnFilter(LibraryView.FilterSubtitles);
            foreach (var c in new[] { unplayed, favorites, resumable }) filters.Item(c, pad, th.Px(238f), th.Px(120f), th.Px(48f));
            foreach (var c in new[] { uhd, subtitles }) filters.Item(c, pad, th.Px(346f), th.Px(120f), th.Px(48f));
        }

        /// <summary>Eingrenzen's rows (from 454, 60 apart) and the footer: the count and „Zurücksetzen“ on one line at 804.</summary>
        void MakeFilterRows()
        {
            filters.Text(th.Body, th.Ink, 600, pad, th.Px(438f), iw, text: T("filter.narrow"));
            PanelRow Row(string label, Pick what)
            {
                var row = filters.Item(new PanelRow(th) { Label = label, Link = "chevron" }, pad, th.Px(454f), iw, th.Px(52f));
                row.Ok = () => ShowPick(what, row);
                return row;
            }
            audioRow = Row(T("filter.audio_title"), Pick.Audio);
            ageRow = Row(T("filter.age_title"), Pick.Age);
            studioRow = Row(T("filter.studio_title"), Pick.Studio);
            genreRow = Row(T("filter.genre_title"), Pick.Genre);
            yearRow = Row(T("filter.year_title"), Pick.Year);
            count = filters.Text(th.BodyLarge, th.Ink, 400, pad, th.Px(Footer) + th.BodyLarge * 0.36f, iw * 0.6f);
            reset = new ChoicePill(th, T("filter.reset"), th.Calm, th.Calm, th.Body);
            float rw = Basics.Measure(reset.Label, th.Body, 600) + th.Px(64f);
            filters.Item(reset, pad + iw - rw, th.Px(Footer) - th.ButtonHeight / 2, rw, th.ButtonHeight);
            reset.Chosen = true;
            reset.Ok = () => listener.OnReset();
        }

        void MakePick()
        {
            // The lists (rows like the sorts', the chosen one with ✓; whole rows down to the panel's padding).
            pickTitle = pick.Text(th.Symbol, th.Ink, 700, pad, th.Px(66f), iw);
            pickSub = pick.Text(th.Caption, th.Muted, 400, pad, th.Px(102f), iw);
            pickList = new RecyclingGrid<PanelRow>(1, iw, th.Px(50f), 0f, th.Px(58f), () =>
            {
                var row = new PanelRow(th);
                row.Ok = () => { if (row.Payload is int i) Picked(i); };
                // The list's ends keep the focus inside the panel.
                row.Keys = k => k == "Left" || k == "Right" || k == "Up" && pickList.FocusIndex == 0;
                return row;
            }, (row, i) =>
            {
                row.Payload = i;
                row.Label = i < choices.Count ? choices[i].label : "";
                row.Chosen = i == chosen;
            });
            int rp = Basics.RimPad(th);
            // Its rows are made when the list first opens (Tizen: not with the panel).
            pick.Put(pickList, pad - rp, th.Px(140f) - rp, iw + 2 * rp, 0);
        }

        static View Framed(View v, float x, float y, float w, float h)
        {
            Basics.Frame(v, x, y, w, h);
            return v;
        }

        static bool Focus(IFocusItem item) => Basics.FocusShown(item);

        /// <summary>
        /// Shows [v] for [k]'s titles ([genrePage]: a genre's own page, no genre filter; [listPage]: Liste, no favourites);
        /// [on] the names of the filters that are on (the view page's „Filter“ row).
        /// </summary>
        public void Bind(LibraryView v, MediaKind k, bool genrePage, bool listPage, LibraryView.Shape shape, IReadOnlyList<string> on)
        {
            Complete();
            if (k != kind) { years = null; ratings = null; studios = null; }
            view = v;
            kind = k;
            this.genrePage = genrePage;
            sub.Set(k == MediaKind.Series ? T("view.applies_series") : T("view.applies_movies"));
            filterSub.Set(sub.Shown);
            for (int j = 0; j < tiles.Count; j++) tiles[j].Chosen = j == (int)v.Look;
            for (int j = 0; j < sizes.Count; j++) sizes[j].Chosen = j == (int)v.Size;
            sizeNote.Set(v.Look == LibraryLook.List ? T("view.rows", shape.WholeRows)
                : v.Look == LibraryLook.Wide ? T("view.per_row_cards", shape.Columns)
                : T("view.per_row_posters", shape.Columns));
            for (int j = 0; j < sorts.Count; j++)
            {
                sorts[j].Chosen = j == (int)v.Sort;
                sorts[j].Value = sorts[j].Chosen ? OverviewPage.SortWay(v.Sort, v.Reversed) : "";
            }
            filterRow.Value = on.Count == 0 ? T("filter.none") : string.Join(", ", on);
            var sort = v.Sort == MediaSort.Name ? OverviewPage.SortName(v.Sort) + " " + OverviewPage.SortWay(v.Sort, v.Reversed)
                : OverviewPage.SortName(v.Sort) + (v.Reversed ? " (" + OverviewPage.SortWay(v.Sort, true) + ")" : "");
            viewRow.Label = T("path", T("view.look"), string.Join(", ", OverviewPage.LookName(v.Look), SizeName(v.Size), sort));
            unplayed.On = v.Unplayed;
            favorites.On = v.Favorites;
            resumable.On = v.Resumable;
            uhd.On = v.Uhd;
            subtitles.On = v.Subtitles;
            if (listPage) favorites.Hide(); else favorites.Show();
            audioRow.Value = v.AudioLanguage == null ? T("filter.any") : LanguageName(v.AudioLanguage);
            ageRow.Value = v.AgeMax < 0 ? T("filter.any") : AgeName(v.AgeMax);
            studioRow.Label = k == MediaKind.Series ? T("filter.network_title") : T("filter.studio_title");
            studioRow.Value = v.StudioId == null ? T("filter.any") : v.StudioName;
            genreRow.Value = v.GenreId == null ? T("filter.any") : v.GenreName;
            yearRow.Value = v.Year > 0 ? v.Year.ToString(CultureInfo.InvariantCulture) : T("filter.any");
            LayoutChips();
            LayoutRows();
            // The rows the library has choices for (asked once per kind; cached by the repository besides).
            if (years == null) MediaRepo.Years(k, ys => { if (kind == k && HasBody()) { years = ys ?? new int[0]; LayoutRows(); } });
            if (ratings == null) MediaRepo.AgeRatings(k, rs => { if (kind == k && HasBody()) { ratings = rs ?? new string[0]; LayoutRows(); } });
            if (studios == null) MediaRepo.Studios(k, ss => { if (kind == k && HasBody()) { studios = ss ?? new Studio[0]; LayoutRows(); } });
        }

        /// <summary>„12 von 36 Titeln“ ([all] the titles without the filters; filters on), else „36 Titel“.</summary>
        public void Counts(int shown, int all, bool filtered)
        {
            if (count == null) return;
            count.Set(filtered && all > 0 ? T("overview.n_of_m", shown, all)
                : shown == 1 ? T("overview.title_one") : T("overview.titles", shown));
        }

        /// <summary>The chips one after the other from the left, 12 apart (f1: row 1 at 238, row 2 at 346).</summary>
        void LayoutChips()
        {
            foreach (var (row, y) in new[] { (new[] { unplayed, favorites, resumable }, 238f), (new[] { uhd, subtitles }, 346f) })
            {
                float x = pad;
                foreach (var c in row)
                {
                    if (!c.Visibility) continue;
                    float w = c.WidthFor();
                    filters.Resize(c, w);
                    filters.Move(c, x, th.Px(y));
                    x += w + th.Px(12f);
                }
            }
        }

        /// <summary>Eingrenzen's rows from 454, 60 apart: those the library has choices for (or that are set).</summary>
        void LayoutRows()
        {
            var shown = new[]
            {
                (audioRow, true),
                (ageRow, ratings == null || LibraryView.Ages(ratings).Count > 0 || view.AgeMax >= 0),
                (studioRow, studios == null || studios.Count > 0 || view.StudioId != null),
                (genreRow, !genrePage),
                (yearRow, years == null || years.Count > 0 || view.Year > 0),
            };
            float y = th.Px(454f);
            foreach (var (row, on) in shown)
            {
                if (!on) { row.Hide(); continue; }
                row.Show();
                filters.Move(row, pad, y);
                y += th.Px(60f);
            }
        }

        /// <summary>Puts the focus on the chosen sort (<see cref="SortSection"/>, the view page) or the first filter (<see cref="FilterSection"/>, the filter page).</summary>
        public void FocusAt(int section)
        {
            ClosePick();
            if (section == SortSection) ShowPage(main, sorts[(int)view.Sort]); else ShowPage(filters, unplayed);
        }

        void ShowPage(FixedLayer page, IFocusItem focus)
        {
            if (page == main) { main.Show(); filters.Hide(); } else { filters.Show(); main.Hide(); }
            Focus(focus);
        }

        /// <summary>Back: the list closes (true), else nothing here (false: the page closes the panel).</summary>
        public bool Back()
        {
            if (picking == null) return false;
            var from = pickFrom;
            ClosePick();
            Focus(from);
            return true;
        }

        /// <summary>The panel closes: its list too.</summary>
        public void Close() => ClosePick();

        void ClosePick()
        {
            if (picking == null) return;
            picking = null;
            req++;
            pick.Hide();
            filters.Show();
        }

        /// <summary>Opens [what]'s list from [row]; the chosen choice takes the focus.</summary>
        void ShowPick(Pick what, PanelRow row)
        {
            picking = what;
            pickFrom = row;
            pickTitle.Set(row.Label);
            pickSub.Set(sub.Shown);
            int r = ++req;
            void Show(List<(string id, string label)> list, string current)
            {
                if (r != req || !HasBody()) return;
                choices = new List<(string, string)> { (null, T("filter.any")) };
                choices.AddRange(list);
                int i = current == null ? -1 : list.FindIndex(x => x.id == current);
                chosen = i < 0 ? 0 : 1 + i;
                filters.Hide();
                pick.Show();
                if (!pickSized)
                {
                    pickSized = true;
                    int rp = Basics.RimPad(th);
                    int rows = (int)((panelH - pad - th.Px(140f) - th.Px(50f)) / th.Px(58f)) + 1;
                    pickList.SetSize((int)(iw + 2 * rp), (int)((rows - 1) * th.Px(58f) + th.Px(50f) + 2 * rp));
                }
                pickList.SetCount(choices.Count, keepFocus: false);
                pickList.Rebind();
                pickList.FocusCurrent(chosen);
            }
            switch (what)
            {
                case Pick.Audio:
                    Show(LibraryView.Audio.Select(c => (c, LanguageName(c))).ToList(), view.AudioLanguage);
                    break;
                case Pick.Age:
                    MediaRepo.AgeRatings(kind, rs => Show(LibraryView.Ages(rs ?? new string[0])
                        .Select(a => (a.ToString(CultureInfo.InvariantCulture), AgeName(a))).ToList(),
                        view.AgeMax >= 0 ? view.AgeMax.ToString(CultureInfo.InvariantCulture) : null));
                    break;
                case Pick.Studio:
                    MediaRepo.Studios(kind, ss => Show((ss ?? new Studio[0]).Select(x => (x.Id, x.Name)).ToList(), view.StudioId));
                    break;
                case Pick.Genre:
                    MediaRepo.Genres(kind, list => Show((list ?? new Genre[0]).Select(g => (g.Id, g.Name)).ToList(), view.GenreId));
                    break;
                default:
                    MediaRepo.Years(kind, ys => Show((ys ?? new int[0]).Select(y => { var s = y.ToString(CultureInfo.InvariantCulture); return (s, s); }).ToList(),
                        view.Year > 0 ? view.Year.ToString(CultureInfo.InvariantCulture) : null));
                    break;
            }
        }

        void Picked(int i)
        {
            var what = picking;
            if (what == null || i < 0 || i >= choices.Count) return;
            var (id, label) = choices[i];
            int n = id != null && int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : -1;
            switch (what.Value)
            {
                case Pick.Audio: listener.OnAudio(id); break;
                case Pick.Age: listener.OnAge(n); break;
                case Pick.Studio: listener.OnStudio(id, label); break;
                case Pick.Genre: listener.OnGenre(id, label); break;
                default: listener.OnYear(Math.Max(0, n)); break;
            }
            Back();
        }

        // ---- the focus stays inside (Android's focusSearch: the panel's own items, else where it is) ---------------------

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            if (!Owns(focused)) return null;
            scratch.Clear();
            Collect(pick.Visibility ? pick : filters.Visibility ? filters : main, scratch);
            return FocusFinder.Find(focused, dir, scratch, Screen.RectOf) ?? focused;
        }

        public bool Owns(IFocusItem item)
        {
            for (var v = item?.View; v != null; v = v.GetParent() as View) if (v == this) return true;
            return false;
        }

        static void Collect(View v, List<IFocusItem> into)
        {
            for (uint i = 0; i < v.ChildCount; i++)
            {
                var c = v.GetChildAt(i);
                if (!c.Visibility) continue;
                if (c is FocusItem item) { if (item.CanFocus) into.Add(item); continue; }
                if (c.ChildCount > 0) Collect(c, into);
            }
        }

        public static string SizeName(LibrarySize s) =>
            s == LibrarySize.Large ? T("view.size_large") : s == LibrarySize.Medium ? T("view.size_medium") : T("view.size_small");

        /// <summary>„Deutsch“ for "ger" (the TV's language).</summary>
        public static string LanguageName(string code) => Core.Player.Langs.Name(code, Core.I18n.Language) ?? code;

        /// <summary>„bis 12“; 0: „ohne Altersgrenze“.</summary>
        public static string AgeName(int age) => age == 0 ? T("filter.age_zero") : T("filter.age_upto", age);
    }
}
