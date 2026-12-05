using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Every title of a kind in Fokus (Android's FocusAllPage, FocusWatchAll.kt; mockups `serien.png`, `filme_*.png`), path
    /// „Home · Filme“. Its default look is the owner's reference: the library's genres as small labels, each with a row of
    /// posters (212 × 318, seven to a row, pictures only; a genre asked when its row comes near). The header's views tool
    /// opens „Darstellung“ (Ansicht Poster · Breitbild · Liste · Kompakt, Titeldetails oben, Sortierung and its way, the
    /// filters Ungesehen, Angefangen, Favoriten, Genre, Jahr; kept per library like Klar's, the view and size per profile
    /// through <see cref="ProfilePreferences"/>): any other look, sort or filter shows one paged grid of every title in that
    /// look (<see cref="LibraryView"/>: its query and geometry), with the A–Z bar while sorted by name. With „Titeldetails
    /// oben“ the focused title's name and line stand above the titles. The colour field follows the focused title.
    ///
    /// Tizen: the genre rows are recycled vertically — four rows (the one in focus, one above, two below) are rebound as
    /// the focus moves down the genres, each a <see cref="RecyclingRow{C}"/> of its own; the grid is sized only for the look
    /// it shows (no pool for a look it never shows); the „Darstellung“ list is made with the page (<see cref="FocusMenu"/>).
    /// </summary>
    sealed class FocusAllPage : StackPage
    {
        const int Columns = 7, RowLimit = 40, PageSize = 60, GenreRows = 4, JumpMs = 400;
        const float PosterW = 212f, PosterH = 318f, Top = 150f, LabelH = 38f, Pitch = 392f, Clip = 128f, PanelW = 520f, InfoShift = 98f;

        MediaKind? kind;
        LibraryView view = new LibraryView();
        ProfilePreferences.Account account;
        int req;
        MediaItem selected;
        string art;
        readonly BaselineText selectionTitle, selectionMeta;
        readonly FocusMenu menu;

        // ---- by genre ----
        sealed class GenreRow
        {
            public int Index = -1;
            public BaselineText Label;
            public RecyclingRow<MediaCard> Row;
        }

        readonly ScrollLayer list;
        readonly List<GenreRow> genreRows = new List<GenreRow>();
        IReadOnlyList<Genre> genres = new Genre[0];
        readonly Dictionary<int, IReadOnlyList<MediaItem>> genreItems = new Dictionary<int, IReadOnlyList<MediaItem>>();
        readonly HashSet<int> genreAsked = new HashSet<int>();
        readonly float cellW, cellH, gap;
        int focusedGenre;

        // ---- one grid ----
        LibraryView.Shape shape;
        LibraryLook cellsLook;
        readonly RecyclingGrid<FocusItem> grid;
        readonly Navi.Pages.LetterBar letters;
        MediaItem[] items = new MediaItem[0];
        int total;
        readonly HashSet<int> asked = new HashSet<int>();
        IDisposable jumpLater;
        readonly FixedLayer empty = new FixedLayer();
        readonly BaselineText emptyTitle, emptyDetail;
        readonly FButton resetFilters, emptyLooks;

        public FocusAllPage(IStackHost host) : base(host)
        {
            selectionTitle = Text(Px(44f), Th.Ink, 600, M, Px(181f), ContentW - Px(96f));
            selectionMeta = Text(Px(24f), Th.Muted, 400, M, Px(220f), ContentW - Px(96f));
            cellW = Px(PosterW);
            cellH = Px(PosterH);
            gap = (ContentW - Columns * cellW) / (Columns - 1);
            list = new ScrollLayer(Px(Clip), Ui.H);
            Add(list.Window);
            int pad = Basics.RimPad(Th);
            for (int k = 0; k < GenreRows; k++)
            {
                var g = new GenreRow();
                g.Label = list.Text(Px(21f), Th.Muted, 400, M, Px(Top + 21f), ContentW);
                g.Row = new RecyclingRow<MediaCard>(cellW, cellH, gap, () =>
                {
                    var c = new MediaCard(Th, MediaCard.Picture, row: true) { Radius = Px(8f) };
                    c.Ok = () => { if (c.Payload is MediaItem it) Navi.Pages.WatchPages.OpenDetails(Host, it); };
                    c.LongOk = () =>
                    {
                        if (c.Payload is MediaItem it) Navi.Pages.WatchPages.Options(Host, c, it, Navi.Pages.WatchPages.Context.None, () => Reask(g.Index));
                    };
                    c.Keys = key => key == "Down" && FocusGenre(g.Index + 1) || key == "Up" && (g.Index > 0 ? FocusGenre(g.Index - 1) : ToHeader());
                    return c;
                }, (c, i) =>
                {
                    var l = g.Index >= 0 && genreItems.TryGetValue(g.Index, out var x) ? x : null;
                    BindPoster(c, l != null && i < l.Count ? l[i] : null);
                });
                list.Put(g.Row, M - pad, Px(Top + LabelH) - pad, ContentW + 2 * pad, cellH + 2 * pad);
                g.Label.Hide();
                g.Row.Hide();
                genreRows.Add(g);
            }

            cellsLook = view.Look;
            shape = LibraryView.ShapeOf(view.Look, view.Size, ContentW, Th.CardGap, Th.Scale);
            grid = new RecyclingGrid<FocusItem>(shape.Columns, shape.CellW, shape.CellH, shape.GapX, shape.Pitch, () => Cell(cellsLook), BindCell);
            // A pool per look: another look's cells wait hidden, grown ahead while the overview shows (GrowAhead).
            grid.MakeOf = l => Cell((LibraryLook)l);
            grid.Kind = cellsLook;
            // No height yet: the pool is made for the look the library keeps (Apply), not for the default one first.
            Put(grid, M - pad, Px(Top) - pad, ContentW + 2 * pad, 0);
            grid.OnFocusIndex = i =>
            {
                var it = At(i);
                if (it != null) Follow(it);
                if (letters.Visibility && it != null) letters.Current = Letters.Position(Letters.Of(it.SeriesName ?? it.Title));
            };
            grid.Hide();
            letters = Item(new Navi.Pages.LetterBar(Th), Right - Px(LibraryView.BarW), Px(Top), Px(LibraryView.BarW), Px(Basics.ContentBottom - Top));
            letters.OnMove = _ => { jumpLater?.Dispose(); jumpLater = MainTimer.After(JumpMs, () => Ui.Safe("letters", () => { jumpLater = null; Jump(); })); };
            letters.Ok = () => grid.FocusCurrent();
            var step = letters.Keys;
            letters.Keys = k => k == "Left" && grid.FocusCurrent() || step(k);
            letters.Hide();

            Add(empty);
            emptyTitle = empty.Text(Px(65f), Th.Ink, 600, M, Px(395f), ContentW);
            emptyDetail = empty.Text(Px(28f), Th.Muted, 400, M, Px(451f), ContentW);
            float bh = Px(64f);
            resetFilters = new FButton(Th, T("focus.view.reset_filters"), centred: true);
            emptyLooks = new FButton(Th, T("focus.view.appearance") + "  ›", centred: true);
            empty.Item(resetFilters, M, Px(485f), resetFilters.WantedWidth(bh), bh);
            empty.Item(emptyLooks, M + resetFilters.WantedWidth(bh) + Px(12f), Px(485f), emptyLooks.WantedWidth(bh), bh);
            resetFilters.Ok = () => Change(view.Unfiltered());
            emptyLooks.Ok = OpenLooks;
            empty.Hide();

            menu = new FocusMenu(Th, 12, 3);
            Add(menu);
        }

        public override string Crumb => kind == MediaKind.Series ? T("watch.tab.series") : T("watch.tab.movies");

        public override string Art => art;

        public override Action Looks => OpenLooks;

        /// <summary>The header's section this overview stands for ("movies" or "series").</summary>
        public string SectionKey => kind == MediaKind.Series ? FocusWatchScreen.Series : FocusWatchScreen.Movies;

        bool ByGenre => view.Look == LibraryLook.Poster && view.Sort == MediaSort.Name && !view.Reversed &&
            view.FilterCount(genrePage: false, listPage: false) == 0;

        GenreRow RowOf(int index) => genreRows.FirstOrDefault(g => g.Index == index);

        protected override IRecycling Content => menu.IsOpen || empty.Visibility ? null : ByGenre ? (IRecycling)RowOf(focusedGenre)?.Row : grid;

        public override IFocusItem DefaultFocus()
        {
            if (empty.Visibility) return resetFilters.Visibility ? resetFilters : emptyLooks;
            var c = Content;
            if (c != null && c.Ready()) return c.CellFor(c.FocusIndex);
            return Act.Kit.SectionPart();
        }

        public override void OnHidden()
        {
            jumpLater?.Dispose();
            jumpLater = null;
            menu.Close();
        }

        /// <summary>Back with „Darstellung“ open closes it.</summary>
        public override bool Dismiss()
        {
            if (!menu.IsOpen) return false;
            CloseLooks();
            return true;
        }

        /// <summary>
        /// Built ahead (Tizen): the look the library keeps for [k] shapes the grid now, so its pool grows in the idle steps
        /// and the first <see cref="Show"/> in that look makes no cells.
        /// </summary>
        public void Ahead(MediaKind k)
        {
            var keep = kind;
            kind = k;
            view = Saved(ProfilePreferences.AccountOf());
            if (!ByGenre) Reshape();
            kind = keep;
        }

        /// <summary>Shows every title of [k] in the look kept for its library; the same kind again keeps where it was.</summary>
        public void Show(MediaKind k)
        {
            var acc = ProfilePreferences.AccountOf();
            var saved = Saved(acc, k);
            if (k == kind && saved.Equals(view) && (genreRows.Any(g => g.Row.Count > 0) || grid.Count > 0)) return;
            kind = k;
            account = acc;
            view = saved;
            genres = new Genre[0];
            genreItems.Clear();
            genreAsked.Clear();
            Apply();
        }

        /// <summary>The API's look: kept for the library, shown at once.</summary>
        public void SetLook(LibraryLook look) => Change(view.With(look: look));

        string KeyOf(MediaKind? k) => k == MediaKind.Series ? "series" : "movies";

        LibraryView Saved(ProfilePreferences.Account acc, MediaKind? k = null)
        {
            var cfg = PluginRegistry.Config;
            return LibraryView.From(cfg == null ? null : ProfilePreferences.View(cfg, acc, KeyOf(k ?? kind)));
        }

        /// <summary>Shown again: another profile's look (or the server's answer since) applies.</summary>
        public override void OnShown()
        {
            if (kind != null)
            {
                var saved = Saved(account);
                if (!saved.Equals(view)) { view = saved; Apply(); }
            }
            ProfilePreferences.Sync();
        }

        void Change(LibraryView v)
        {
            if (v.Equals(view)) return;
            bool onlyInfo = v.Equals(view.With(selectionInfo: v.SelectionInfo));
            var fields = new List<string>();
            if (v.Look != view.Look) fields.Add("view");
            if (v.Size != view.Size) fields.Add("size");
            view = v;
            var cfg = PluginRegistry.Config;
            if (cfg != null) ProfilePreferences.SaveView(cfg, account, KeyOf(kind), v.ToJson(), fields);
            if (onlyInfo) LayoutSelection(); else Apply();
        }

        void Apply()
        {
            req++;
            empty.Hide();
            selected = null;
            LayoutSelection();
            if (ByGenre)
            {
                grid.Hide();
                letters.Hide();
                list.Window.Show();
                if (genres.Count == 0) LoadGenres();
                else { genreItems.Clear(); genreAsked.Clear(); Assign(0, force: true); }
            }
            else
            {
                list.Window.Hide();
                grid.Show();
                Reshape();
                items = new MediaItem[0];
                total = 0;
                asked.Clear();
                grid.SetCount(0, keepFocus: false);
                Need(0);
            }
        }

        // ---- by genre ------------------------------------------------------------------------------------------------

        void LoadGenres()
        {
            var k = kind;
            if (k == null) return;
            int r = req;
            foreach (var g in genreRows) { g.Index = -1; g.Label.Hide(); g.Row.Hide(); g.Row.SetCount(0, keepFocus: false); }
            list.To(0, animate: false);
            MediaRepo.Genres(k.Value, gs =>
            {
                if (r != req || gs == null || !HasBody()) return;
                genres = gs;
                Assign(0, force: true);
                if (IsShown && Unchosen()) ClaimFocus(Act.Focused);
            });
        }

        /// <summary>The four rows hold the genres around [at] (one above, two below); a row that changes genre is rebound.</summary>
        void Assign(int at, bool force = false)
        {
            focusedGenre = Math.Max(0, Math.Min(at, Math.Max(0, genres.Count - 1)));
            if (force) foreach (var g in genreRows) g.Index = -1;
            var wanted = new List<int>();
            for (int i = focusedGenre - 1; i <= focusedGenre + 2; i++) if (i >= 0 && i < genres.Count) wanted.Add(i);
            var free = genreRows.Where(g => !wanted.Contains(g.Index)).ToList();
            int pad = Basics.RimPad(Th);
            float top = Top + (view.SelectionInfo ? InfoShift : 0f);
            foreach (int i in wanted)
            {
                if (RowOf(i) != null || free.Count == 0) continue;
                var g = free[0];
                free.RemoveAt(0);
                g.Index = i;
                float y = top + i * Pitch;
                g.Label.Set(genres[i].Name);
                g.Label.Place(M, Px(y + 21f), ContentW);
                g.Row.PositionY = (int)(Px(y + LabelH) - pad);
                var l = genreItems.TryGetValue(i, out var x) ? x : null;
                g.Row.SetCount(l?.Count ?? 0, keepFocus: false);
                g.Row.Rebind();
                g.Label.Show(l == null || l.Count > 0);
                g.Row.Show();
                Ask(i);
            }
            foreach (var g in free) { g.Index = -1; g.Label.Hide(); g.Row.Hide(); }
        }

        /// <summary>The focus to genre [i]'s row (its titles, when they came).</summary>
        bool FocusGenre(int i)
        {
            if (i < 0 || i >= genres.Count) return i >= genres.Count;
            // An empty genre is skipped in the direction of the move.
            int dir = i >= focusedGenre ? 1 : -1;
            while (i >= 0 && i < genres.Count && genreItems.TryGetValue(i, out var l) && l.Count == 0) i += dir;
            if (i < 0) return ToHeader();
            if (i >= genres.Count) return true;
            Assign(i);
            var row = RowOf(i)?.Row;
            return row != null && row.FocusCurrent();
        }

        bool ToHeader()
        {
            list.To(0, animate: true);
            return Basics.FocusShown(Act.Kit.SectionPart());
        }

        void BindPoster(MediaCard c, MediaItem item)
        {
            bool same = item != null && ReferenceEquals(c.Payload, item);
            c.Payload = item;
            c.Title = item?.Title ?? "";
            c.Progress = FocusWatchViews.Progress(item);
            if (same && c.Image != null) return;
            c.LoadPicture(item?.Image(ImageKind.Poster, (int)cellW), (int)cellW, (int)cellH, f => c.Image = f);
        }

        void Ask(int i)
        {
            var k = kind;
            if (k == null || i < 0 || i >= genres.Count || !genreAsked.Add(i)) return;
            int r = req;
            MediaRepo.Page(new MediaQuery(k.Value, genre: genres[i].Id, limit: RowLimit, image: ImageKind.Poster,
                facts: LibraryView.Facts(LibraryLook.Compact, k.Value)), p =>
            {
                if (r != req || !HasBody()) return;
                var l = p?.Items ?? (IReadOnlyList<MediaItem>)new MediaItem[0];
                genreItems[i] = l;
                var g = RowOf(i);
                if (g != null)
                {
                    g.Row.SetCount(l.Count, keepFocus: false);
                    g.Row.Rebind();
                    g.Label.Show(l.Count > 0);
                }
                if (i == 0 && selected == null && l.Count > 0) Follow(l[0]);
                if (i == focusedGenre && IsShown && Unchosen() && l.Count > 0) ClaimFocus(Act.Focused);
            });
        }

        void Reask(int i)
        {
            if (i < 0) return;
            genreAsked.Remove(i);
            Ask(i);
        }

        /// <summary>The focus moved into a genre's row: the list scrolls there, the rows below are asked.</summary>
        public override void FocusMoved(IFocusItem item)
        {
            if (ByGenre)
            {
                var g = genreRows.FirstOrDefault(x => x.Index >= 0 && x.Row.Owns(item));
                if (g != null)
                {
                    if (g.Index != focusedGenre) Assign(g.Index);
                    list.To((int)Px(g.Index * Pitch), animate: true);
                }
            }
            if (item is FocusItem f && f.Payload is MediaItem it) Follow(it);
        }

        // ---- one grid in the chosen look -------------------------------------------------------------------------------

        bool Bar => view.Sort == MediaSort.Name;

        void Reshape()
        {
            bool bar = Bar;
            var (s, cols, cw, ch, pitch, width, top) = Geometry(view);
            shape = s;
            bool remake = cellsLook != view.Look;
            cellsLook = view.Look;
            int pad = Basics.RimPad(Th);
            grid.Position2D = new Position2D((int)(M - pad), (int)(top - pad));
            // Tizen: without a height the reshape makes no cells; the new height then makes the pool once, for the new shape.
            grid.SetSize(Math.Max(1, (int)grid.SizeWidth), 0);
            grid.Reshape(cols, cw, ch, pitch, s.GapX, remake, view.Look);
            grid.SetSize((int)(width + 2 * pad), (int)(Ui.H - top + pad));
            if (bar && grid.Visibility) letters.Show(); else letters.Hide();
            Move(letters, Right - Px(LibraryView.BarW), top);
        }

        /// <summary>The grid's geometry for [v]: its shape, columns, cell size, row pitch, width and top (px).</summary>
        (LibraryView.Shape s, int cols, float cw, float ch, float pitch, float width, float top) Geometry(LibraryView v)
        {
            bool bar = v.Sort == MediaSort.Name;
            var s = LibraryView.ShapeOf(v.Look, v.Size, ContentW, Th.CardGap, Th.Scale, bar && v.Look == LibraryLook.Compact);
            // Beside the A–Z bar the grid is narrower (every look, not only Kompakt like Klar's).
            float width = bar ? ContentW - Px(LibraryView.BarW + 24f) : ContentW;
            bool rows = v.Look == LibraryLook.List;
            int cols = rows ? 1 : s.Columns;
            float cw = rows ? width : (width - (cols - 1) * s.GapX) / cols;
            float ch = rows ? s.CellH : cw * s.CellH / s.CellW;
            return (s, cols, cw, ch, ch + (s.Pitch - s.CellH), width, Px(Top + (v.SelectionInfo ? InfoShift : 0f)));
        }

        /// <summary>
        /// Shown once (a spare built ahead never shows a look): one cell of another look's pool a step, at the size the
        /// overview would show it, so a change of look in „Darstellung“ only binds (≈ 35 cards were made in the key's frame).
        /// </summary>
        public override bool GrowAhead()
        {
            if (kind == null) return false;
            int pad = Basics.RimPad(Th);
            foreach (var l in LibraryView.Looks)
            {
                if (Equals(grid.Kind, l)) continue;
                var (_, cols, cw, ch, pitch, _, top) = Geometry(view.With(look: l));
                int n = grid.PoolFor(cols, ch, pitch, (int)(Ui.H - top + pad));
                if (grid.GrowKind(l, n, cw, ch)) return true;
            }
            return false;
        }

        FocusItem Cell(LibraryLook look)
        {
            FocusItem c;
            switch (look)
            {
                case LibraryLook.Wide: c = new MediaCard(Th) { Radius = Px(10f) }; break;
                case LibraryLook.Poster: c = new Navi.Pages.PosterCard(Th, compact: false); break;
                case LibraryLook.List: c = new Navi.Pages.TitleRow(Th); break;
                default: c = new Navi.Pages.PosterCard(Th, compact: true); break;
            }
            c.Ok = () => { if (c.Payload is MediaItem it) Navi.Pages.WatchPages.OpenItem(Host, it); };
            c.LongOk = () => { if (c.Payload is MediaItem it) Navi.Pages.WatchPages.Options(Host, c, it, Navi.Pages.WatchPages.Context.None, Apply); };
            c.Keys = k => k == "Up" && grid.FocusIndex < grid.Columns && ToHeader();
            return c;
        }

        MediaItem At(int i) => i >= 0 && i < items.Length ? items[i] : null;

        void BindCell(FocusItem c, int i)
        {
            var item = At(i);
            bool same = item != null && ReferenceEquals(c.Payload, item);
            c.Payload = item;
            if (item == null) Need(i);
            long now = Clock.NowMs;
            float w = grid.CellW, h = grid.CellH;
            switch (c)
            {
                case MediaCard card:
                    card.Title = item == null ? "" : item.SeriesName ?? item.Title;
                    card.Progress = item != null && LibraryView.Started(item) ? item.Progress : -1f;
                    card.Watched = item?.Played == true;
                    if (!same || card.Image == null) card.LoadPicture(item?.Image(ImageKind.Card, (int)w), (int)w, (int)h, f => card.Image = f);
                    break;
                case Navi.Pages.PosterCard poster:
                    poster.Bind(item, now);
                    float ph = cellsLook == LibraryLook.Poster ? w * 1.5f : h;
                    if (!same || poster.Image == null) poster.LoadPicture(item?.Image(ImageKind.Poster, (int)w), (int)w, (int)ph, f => poster.Image = f);
                    break;
                case Navi.Pages.TitleRow row:
                    row.Bind(item, now);
                    float tw = Navi.Pages.TitleRow.ThumbW(h, Th);
                    if (!same || row.Image == null) row.LoadPicture(item?.Image(ImageKind.Card, (int)tw), (int)tw, (int)(h - Px(10f)), f => row.Image = f);
                    break;
            }
        }

        /// <summary>The page of titles that holds index [i] (once per request).</summary>
        void Need(int i)
        {
            var k = kind;
            if (k == null) return;
            int start = i / PageSize * PageSize;
            if (!asked.Add(start)) return;
            int r = req;
            MediaRepo.Page(view.Query(k.Value, start, PageSize), p =>
            {
                if (r != req || p == null || !HasBody()) return;
                if (total != p.Total || items.Length != p.Total)
                {
                    total = p.Total;
                    Array.Resize(ref items, p.Total);
                    grid.SetCount(p.Total, keepFocus: start > 0);
                }
                for (int j = 0; j < p.Items.Count; j++) if (start + j < items.Length) items[start + j] = p.Items[j];
                grid.Rebind();
                if (start == 0) ShowResult(k.Value);
            });
        }

        void ShowResult(MediaKind k)
        {
            bool none = total == 0;
            bool filtered = !view.Equals(view.Unfiltered());
            emptyTitle.Set(none ? T(k == MediaKind.Movie ? "focus.view.no_films" : "focus.view.no_titles") : "");
            emptyDetail.Set(none && filtered ? T("overview.none_meta") : "");
            resetFilters.Show(filtered);
            float bh = Px(64f);
            empty.Move(emptyLooks, filtered ? M + resetFilters.WantedWidth(bh) + Px(12f) : M, Px(485f));
            empty.Show(none);
            if (!none && Bar) letters.Show(); else letters.Hide();
            if (none)
            {
                if (IsShown && !menu.IsOpen && Unchosen()) RequestFocus(DefaultFocus());
                return;
            }
            if (selected == null && items.Length > 0 && items[0] != null) Follow(items[0]);
            if (IsShown && !menu.IsOpen && Unchosen()) ClaimFocus(Act.Focused);
        }

        /// <summary>The A–Z bar rested on a letter: the grid moves to its first title (one count of the titles before it).</summary>
        void Jump()
        {
            var k = kind;
            if (k == null || !HasBody()) return;
            var bound = Letters.Bound(Letters.All[letters.Current], view.Reversed);
            if (bound == null) { grid.MoveTo(0); return; }
            int r = req;
            MediaRepo.Page(view.Query(k.Value, 0, 1).With(nameLessThan: bound), p =>
            {
                if (r != req || p == null || total == 0 || !HasBody()) return;
                grid.MoveTo(Math.Min(Letters.Index(p.Total, total, view.Reversed), total - 1));
            });
        }

        // ---- „Darstellung“ ---------------------------------------------------------------------------------------------

        void OpenLooks()
        {
            var k = kind;
            if (menu.IsOpen || k == null) return;
            MediaRepo.Genres(k.Value, gs => MediaRepo.Years(k.Value, ys =>
            {
                if (!IsShown || menu.IsOpen) return;
                ShowLooks(gs ?? new Genre[0], ys ?? new int[0]);
            }));
        }

        static string LookName(LibraryLook l)
        {
            switch (l)
            {
                case LibraryLook.Poster: return T("view.poster");
                case LibraryLook.Wide: return T("view.wide");
                case LibraryLook.List: return T("view.list");
                default: return T("view.compact");
            }
        }

        static string OnOff(bool b) => b ? T("focus.on") : T("focus.off");

        static T Next<T>(IList<T> all, T cur, int d)
        {
            int i = Math.Max(0, all.IndexOf(cur));
            return all[((i + d) % all.Count + all.Count) % all.Count];
        }

        void ShowLooks(IReadOnlyList<Genre> gs, IReadOnlyList<int> ys)
        {
            var looks = new List<LibraryLook> { LibraryLook.Poster, LibraryLook.Wide, LibraryLook.List, LibraryLook.Compact };
            var sorts = ((MediaSort[])Enum.GetValues(typeof(MediaSort))).ToList();
            var genreList = new List<Genre> { null };
            genreList.AddRange(gs);
            var years = new List<int> { 0 };
            years.AddRange(ys.OrderByDescending(y => y));
            string Year(int y) => y > 0 ? y.ToString(CultureInfo.InvariantCulture) : T("filter.any");
            var entries = new List<FocusMenu.Entry>
            {
                new FocusMenu.Entry(T("view.look"), LookName(view.Look), d => { Change(view.With(look: Next(looks, view.Look, d))); return LookName(view.Look); }),
                new FocusMenu.Entry(T("focus.view.selection_info"), OnOff(view.SelectionInfo), _ => { Change(view.With(selectionInfo: !view.SelectionInfo)); return OnOff(view.SelectionInfo); }),
                new FocusMenu.Entry(T("view.sort"), Navi.Pages.OverviewPage.SortName(view.Sort), d => { Change(view.With(sort: Next(sorts, view.Sort, d))); return Navi.Pages.OverviewPage.SortName(view.Sort); }),
                new FocusMenu.Entry(T("focus.view.way"), Navi.Pages.OverviewPage.SortWay(view.Sort, view.Reversed), _ => { Change(view.With(reversed: !view.Reversed)); return Navi.Pages.OverviewPage.SortWay(view.Sort, view.Reversed); }),
                FocusMenu.Entry.Line(),
                new FocusMenu.Entry(T("filter.unplayed"), OnOff(view.Unplayed), _ => { Change(view.With(unplayed: !view.Unplayed)); return OnOff(view.Unplayed); }),
                new FocusMenu.Entry(T("filter.resumable"), OnOff(view.Resumable), _ => { Change(view.With(resumable: !view.Resumable)); return OnOff(view.Resumable); }),
                new FocusMenu.Entry(T("filter.favorites"), OnOff(view.Favorites), _ => { Change(view.With(favorites: !view.Favorites)); return OnOff(view.Favorites); }),
                new FocusMenu.Entry(T("filter.genre_title"), view.GenreId == null ? T("filter.any") : view.GenreName, d =>
                {
                    var cur = genreList.FirstOrDefault(g => g?.Id == view.GenreId);
                    var g2 = Next(genreList, cur, d);
                    Change(view.With(genreId: g2?.Id, genreName: g2?.Name ?? ""));
                    return g2?.Name ?? T("filter.any");
                }),
                new FocusMenu.Entry(T("filter.year_title"), Year(view.Year), d => { var y = Next(years, view.Year, d); Change(view.With(year: y)); return Year(y); }),
                FocusMenu.Entry.Line(),
                new FocusMenu.Entry(T("focus.view.reset"), run: () => Change(view.Unfiltered().With(look: LibraryLook.Poster, sort: MediaSort.Name, reversed: false))),
            };
            float h = menu.Bind(entries, PanelW, CloseLooks);
            Ui.TopLeftPlaced(menu);
            menu.Position2D = new Position2D((int)(Right - Px(PanelW)), (int)Px(112f));
            menu.RaiseToTop();
            menu.Show();
            RequestFocus(menu.First);
        }

        void CloseLooks()
        {
            if (!menu.IsOpen) return;
            menu.Close();
            if (IsShown) FocusDefault();
        }

        // ---- the selected title ----------------------------------------------------------------------------------------

        void LayoutSelection()
        {
            bool on = view.SelectionInfo;
            selectionTitle.Show(on);
            selectionMeta.Show(on);
            float offset = on ? InfoShift : 0f;
            // Scrolled rows pass under the focused title's lines, not over them.
            list.ClipTop(Px(Clip + offset));
            int pad = Basics.RimPad(Th);
            float top = Px(Top + offset);
            foreach (var g in genreRows.Where(x => x.Index >= 0))
            {
                float y = Top + offset + g.Index * Pitch;
                g.Label.Place(M, Px(y + 21f), ContentW);
                g.Row.PositionY = (int)(Px(y + LabelH) - pad);
            }
            if (grid.Visibility) Reshape();
            else Move(letters, Right - Px(LibraryView.BarW), top);
            BindSelection(selected);
        }

        void BindSelection(MediaItem item)
        {
            selectionTitle.Set(item?.Title ?? "");
            selectionMeta.Set(item == null ? "" : Navi.Pages.MediaText.Join(Navi.Pages.MediaText.PosterLine(item),
                item.Genres?.FirstOrDefault() ?? "", Navi.Pages.MediaText.AgeOf(item.AgeRating)));
        }

        void Follow(MediaItem item)
        {
            if (!ReferenceEquals(selected, item))
            {
                selected = item;
                if (view.SelectionInfo) BindSelection(item);
            }
            var a = FocusWatchViews.ArtOf(Th, item);
            if (a == null || a == art) return;
            art = a;
            Host.ArtChanged(this);
        }
    }
}
