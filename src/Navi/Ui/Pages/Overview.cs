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
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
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
            mode = md;
            kind = k;
            genre = g;
            ClosePanel(focus: false);
            Apply(LibraryView.From(Cfg?.LibraryView(Key)));
            req++;
            items = new MediaItem[0];
            itemsReq = -1;
            total = 0;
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
            if (panel != null && panel.Built) panel.Bind(v, kind, mode == Mode.Genre, mode == Mode.List, s);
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
                : T("path", path, total == 1 ? T("overview.title_one") : T("overview.titles", total)));
        }

        // ---- data ---------------------------------------------------------------------------------------------------

        MediaQuery Query(int start, int limit = PageSize) =>
            view.Query(kind, start, limit, genre: mode == Mode.Genre ? genre?.Id : null, list: mode == Mode.List);

        /// <summary>
        /// Asks the first page of the list. [keep]: the same list in another view (other facts and pictures): the items
        /// shown stay as stand-ins until their pages come again; otherwise the grid keeps what it shows until the answer
        /// (no loading view unless it takes more than 150 ms and nothing shows).
        /// </summary>
        void LoadItems(bool keep = false)
        {
            int r = req;
            pending.Clear();
            answered.Clear();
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
                if (p.Total == 0) { ShowEmpty(); return; }
                ShowGrid(keep);
            });
        }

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
            panel.Bind(view, kind, mode == Mode.Genre, mode == Mode.List, shape);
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
                default: Change(view.With(resumable: !view.Resumable)); break;
            }
        }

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
    /// The „Darstellung“ panel (design 05, Android's ViewPanel): an opaque panel on the right, inside the margins under the
    /// header, over a light scrim. Ansicht (the four views), Grösse (Gross · Mittel · Klein, "7 Poster pro Reihe"),
    /// Sortierung (the chosen one with its direction and ✓; again turns it round) and Filter (Ungesehen, Favoriten,
    /// Angefangen; Genre and Jahr open a list in the panel). Every choice applies at once (<see cref="IListener"/>); the
    /// focus stays inside (an <see cref="IFocusMover"/>; the list's rows keep it at their ends); Back closes the list,
    /// then the panel. Tizen: the lifted look is design.py's shadow, the sheet's gradient baked once for its size
    /// (<see cref="Basics.Diagonal"/>) and a 1 px ring (<see cref="Shapes.Ring"/>); the list's rows are made when it first
    /// opens.
    /// </summary>
    sealed class ViewPanel : FixedLayer, IFocusMover
    {
        public interface IListener
        {
            void OnLook(LibraryLook look);
            void OnSize(LibrarySize size);
            void OnSort(MediaSort sort);
            /// <summary>[name]: <see cref="LibraryView.FilterUnplayed"/>, <see cref="LibraryView.FilterFavorites"/> or <see cref="LibraryView.FilterResumable"/> turned on or off.</summary>
            void OnFilter(string name);
            /// <summary>[id] null: any genre.</summary>
            void OnGenre(string id, string name);
            /// <summary>0: any year.</summary>
            void OnYear(int year);
        }

        public const int SortSection = 0, FilterSection = 1;
        /// <summary>The room design.py's sheet shadow leaves around the panel (3 × its spot blur + its drop + 4).</summary>
        const int ShadowPad = 96;
        readonly IListener listener;
        readonly Theme th;
        readonly float pad, iw, panelH;
        readonly FixedLayer main = new FixedLayer(), pick = new FixedLayer();
        readonly BaselineText sub;
        BaselineText sizeNote, pickTitle, pickSub;
        readonly List<PanelTile> tiles = new List<PanelTile>();
        readonly List<ChoicePill> sizes = new List<ChoicePill>();
        readonly List<PanelRow> sorts = new List<PanelRow>();
        PanelChip unplayed, favorites, resumable, genreChip, yearChip;
        RecyclingGrid<PanelRow> pickList;
        /// <summary>The parts made so far (<see cref="Grow"/>): the frame and heading with the panel, then a section a step.</summary>
        int stage;
        const int Stages = 5;
        readonly List<IFocusItem> scratch = new List<IFocusItem>();
        LibraryView view = new LibraryView();
        MediaKind kind = MediaKind.Movie;
        bool pickSized;
        /// <summary>The list open in the panel (genre or year), null: the main view.</summary>
        PanelChip picking;
        /// <summary>The list's choices: an id (null: any) and its label.</summary>
        List<(string id, string label)> choices = new List<(string, string)>();
        int chosen, req;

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
            main.Size2D = new Size2D((int)w, (int)panelH);
            pick.Size2D = new Size2D((int)w, (int)panelH);
            Add(main);
            Add(pick);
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
        /// Makes the next section (Ansicht, Grösse, Sortierung, Filter, the genre/year list): false when all are there. Tizen:
        /// built ahead a section per prebuild step (<see cref="OverviewPage.GrowAhead"/>; the whole panel is 17 controls and
        /// their texts, several hundred ms on the Q60R in one step).
        /// </summary>
        public bool Grow()
        {
            switch (stage)
            {
                case 0: MakeLooks(); break;
                case 1: MakeSizes(); break;
                case 2: MakeSorts(); break;
                case 3: MakeFilters(); break;
                case 4: MakePick(); break;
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
        }

        void MakeFilters()
        {
            main.Text(th.Body, th.Ink, 600, pad, th.Px(766f), iw, text: T("view.filter"));
            unplayed = new PanelChip(th) { Label = T("filter.unplayed") };
            favorites = new PanelChip(th) { Label = T("filter.favorites") };
            resumable = new PanelChip(th) { Label = T("filter.resumable") };
            genreChip = new PanelChip(th, T("filter.genre"), link: true);
            yearChip = new PanelChip(th, T("filter.year"), link: true);
            unplayed.Ok = () => listener.OnFilter(LibraryView.FilterUnplayed);
            favorites.Ok = () => listener.OnFilter(LibraryView.FilterFavorites);
            resumable.Ok = () => listener.OnFilter(LibraryView.FilterResumable);
            genreChip.Ok = () => ShowPick(genreChip);
            yearChip.Ok = () => ShowPick(yearChip);
            foreach (var c in new[] { unplayed, favorites, resumable }) main.Item(c, pad, th.Px(782f), th.Px(120f), th.Px(48f));
            foreach (var c in new[] { genreChip, yearChip }) main.Item(c, pad, th.Px(842f), th.Px(120f), th.Px(48f));
            // Down from the last sort: the first filter (the geometry picks the chip under the row's middle).
            sorts[sorts.Count - 1].Keys = k => k == "Down" && Focus(unplayed);
        }

        void MakePick()
        {
            // The genre and year lists (rows like the sorts', the chosen one with ✓; whole rows down to the panel's padding).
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

        /// <summary>Shows [v] for [k]'s titles ([genrePage]: a genre's own page, no genre filter; [listPage]: Liste, no favourites).</summary>
        public void Bind(LibraryView v, MediaKind k, bool genrePage, bool listPage, LibraryView.Shape shape)
        {
            Complete();
            view = v;
            kind = k;
            sub.Set(k == MediaKind.Series ? T("view.applies_series") : T("view.applies_movies"));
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
            unplayed.On = v.Unplayed;
            favorites.On = v.Favorites;
            resumable.On = v.Resumable;
            if (listPage) favorites.Hide(); else favorites.Show();
            if (genrePage) genreChip.Hide(); else genreChip.Show();
            genreChip.Label = v.GenreId == null ? T("filter.any") : v.GenreName;
            yearChip.Label = v.Year > 0 ? v.Year.ToString(CultureInfo.InvariantCulture) : T("filter.any");
            LayoutChips();
            // A library without years (it does not offer them) shows no year filter.
            int r = ++req;
            MediaRepo.Years(k, ys =>
            {
                if (r != req || !HasBody()) return;
                if ((ys == null || ys.Count == 0) && view.Year == 0) yearChip.Hide(); else yearChip.Show();
                LayoutChips();
            });
        }

        /// <summary>The chips one after the other from the left, 12 apart (design: row 1 at 782, row 2 at 842).</summary>
        void LayoutChips()
        {
            foreach (var row in new[] { new[] { unplayed, favorites, resumable }, new[] { genreChip, yearChip } })
            {
                float x = pad;
                foreach (var c in row)
                {
                    if (!c.Visibility) continue;
                    float w = c.WidthFor();
                    main.Resize(c, w);
                    main.Move(c, x, c == genreChip || c == yearChip ? th.Px(842f) : th.Px(782f));
                    x += w + th.Px(12f);
                }
            }
        }

        /// <summary>Puts the focus on the chosen sort (<see cref="SortSection"/>) or the first filter (<see cref="FilterSection"/>).</summary>
        public void FocusAt(int section)
        {
            ClosePick();
            Focus(section == SortSection ? sorts[(int)view.Sort] : (IFocusItem)unplayed);
        }

        /// <summary>Back: the genre or year list closes (true), else nothing here (false: the page closes the panel).</summary>
        public bool Back()
        {
            if (picking == null) return false;
            var c = picking;
            ClosePick();
            Focus(c);
            return true;
        }

        /// <summary>The panel closes: its list too.</summary>
        public void Close() => ClosePick();

        void ClosePick()
        {
            picking = null;
            req++;
            pick.Hide();
            main.Show();
        }

        /// <summary>Opens the genre or year list from [chip]; the chosen choice takes the focus.</summary>
        void ShowPick(PanelChip chip)
        {
            picking = chip;
            bool genres = chip == genreChip;
            pickTitle.Set(genres ? T("filter.genre_title") : T("filter.year_title"));
            pickSub.Set(sub.Shown);
            int r = ++req;
            void Show(List<(string id, string label)> list, int at)
            {
                if (r != req || !HasBody()) return;
                choices = new List<(string, string)> { (null, T("filter.any")) };
                choices.AddRange(list);
                chosen = at;
                main.Hide();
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
            if (genres)
                MediaRepo.Genres(kind, list =>
                {
                    var l = (list ?? new Genre[0]).Select(g => (g.Id, g.Name)).ToList();
                    int i = view.GenreId == null ? -1 : l.FindIndex(x => x.Id == view.GenreId);
                    Show(l, i < 0 ? 0 : 1 + i);
                });
            else
                MediaRepo.Years(kind, ys =>
                {
                    var l = (ys ?? new int[0]).Select(y => { var s = y.ToString(CultureInfo.InvariantCulture); return (s, s); }).ToList();
                    var want = view.Year.ToString(CultureInfo.InvariantCulture);
                    int i = view.Year == 0 ? -1 : l.FindIndex(x => x.Item1 == want);
                    Show(l, i < 0 ? 0 : 1 + i);
                });
        }

        void Picked(int i)
        {
            var c = picking;
            if (c == null || i < 0 || i >= choices.Count) return;
            var (id, label) = choices[i];
            if (c == genreChip) listener.OnGenre(id, label);
            else listener.OnYear(id != null && int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) ? y : 0);
            ClosePick();
            Focus(c);
        }

        // ---- the focus stays inside (Android's focusSearch: the panel's own items, else where it is) ---------------------

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            if (!Owns(focused)) return null;
            scratch.Clear();
            Collect(main.Visibility ? main : pick, scratch);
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
    }
}
