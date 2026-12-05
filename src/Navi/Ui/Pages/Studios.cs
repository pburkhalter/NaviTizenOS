using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /*
     * Studios and networks (owner 2026-11-29, F5, drafts f5-studios and f5-studio-seite; Android's Studios.kt): the
     * library's tab „Studios“ (series: „Sender“) opens a grid of logo-free tiles, the most titles first; a tile opens the
     * studio's titles, the newest first.
     */

    /// <summary>A studio as a tile (f5): its name, „12 Filme“ and three stills of its titles at the bottom; no logo.</summary>
    sealed class StudioTile : FocusItem, IHasPictures
    {
        const int Stills = 3;
        const float StillW = 64f, StillH = 52f;
        readonly ImageView fill;
        readonly BaselineText name, count;
        readonly RoundImage[] stills = new RoundImage[Stills];
        readonly ImageCache.Request[] requests = new ImageCache.Request[Stills];
        string nameS = "";

        public StudioTile(Theme th) : base(th)
        {
            FairyX = 0.92f; FairyY = 0.05f; FairyScale = 0.42f;
            Radius = th.CardRadius;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.Calm);
            name = AddOver(new BaselineText(th.Px(29f), th.Ink, 700));
            count = AddOver(new BaselineText(th.Body, th.Ink, 400));
            for (int i = 0; i < Stills; i++) stills[i] = AddOver(new RoundImage());
        }

        public string StudioName { get => nameS; set { nameS = value ?? ""; Name = nameS; ShowName(); } }
        public string Count { set => count.Set(value ?? ""); }

        /// <summary>Loads [urls]' stills (at most three) for what the tile shows now; the previous ones are dropped first.</summary>
        public void LoadStills(IReadOnlyList<string> urls)
        {
            DropPictures();
            var p = Payload;
            int w = (int)Th.Px(StillW), h = (int)Th.Px(StillH);
            for (int i = 0; i < Stills; i++)
            {
                if (urls == null || i >= urls.Count) continue;
                int at = i;
                requests[i] = ImageCache.Load(urls[i], w, h, false, f =>
                {
                    if (!ReferenceEquals(Payload, p) || !HasBody()) return;
                    requests[at] = null;
                    stills[at].Set(f);
                });
            }
        }

        /// <summary>No stills (a recycled tile, a trim).</summary>
        public void DropPictures()
        {
            for (int i = 0; i < Stills; i++)
            {
                requests[i]?.Cancel();
                requests[i] = null;
                stills[i].Set(null);
            }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float x = BoxX + Th.Px(24f), top = BoxY + Th.Px(124f);
            int w = (int)Th.Px(StillW), h = (int)Th.Px(StillH);
            for (int i = 0; i < Stills; i++)
            {
                Basics.Frame(stills[i], x + i * Th.Px(StillW + 8f), top, w, h);
                stills[i].Shape(w, h, Th.Px(8f), Th.PlaceholderTop, Th.PlaceholderBottom);
            }
            count.Place(x, BoxY + Th.Px(92f), BoxW - Th.Px(48f));
            ShowName();
        }

        void ShowName()
        {
            if (BoxW <= 0) return;
            float w = BoxW - Th.Px(48f);
            name.Place(BoxX + Th.Px(24f), BoxY + Th.Px(56f), w);
            name.Set(Basics.Fit(nameS, Th.Px(29f), 700, w));
        }
    }

    static class StudioPages
    {
        /// <summary>„12 Filme“, „1 Serie“.</summary>
        public static string TitleCount(MediaKind kind, int n) =>
            kind == MediaKind.Series ? (n == 1 ? T("count.series_one") : T("count.series", n))
                : n == 1 ? T("count.movie_one") : T("count.movies", n);

        /// <summary>„Filme · Studios“, „Serien · Sender“.</summary>
        public static string Path(MediaKind kind) => kind == MediaKind.Series
            ? T("path", T("watch.tab.series"), T("tab.networks")) : T("path", T("watch.tab.movies"), T("tab.studios"));

        public static void OpenStudios(IStackHost host, MediaKind kind)
        {
            var p = host.Page(() => new StudiosPage(host));
            p.Show(kind);
            host.Push(p);
        }
    }

    /// <summary>
    /// The studios (f5-studios; series: the networks): „Studios · 10“ with „Nach Anzahl“, a grid of five tiles a row from
    /// y 350, rows 270 apart (render.py's grid), the most titles first; OK opens a studio's titles (<see cref="StudioPage"/>).
    /// </summary>
    sealed class StudiosPage : StackPage
    {
        MediaKind kind = MediaKind.Movie;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText rowTitle, order;
        readonly RecyclingGrid<StudioTile> grid;
        readonly LoadingBlock loading;
        readonly StatusBlock status;
        IReadOnlyList<Studio> studios = new Studio[0];
        int req;

        public StudiosPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", "");
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW * 0.7f);
            order = Text(Th.Body, Th.Ink, 400, Right, Px(310f), ContentW * 0.3f, text: T("studios.by_count"), align: HorizontalAlignment.End);
            grid = new CoverGrid<StudioTile>(this, Th, Px(350f), Px(200f), Px(70f), () =>
            {
                var c = new StudioTile(Th);
                c.Ok = () => Clicked(c);
                return c;
            }, BindTile).Grid;
            loading = new LoadingBlock(Th);
            Add(loading);
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
        }

        public override string Art => WatchPages.PageArt(Th, kind == MediaKind.Series ? "watch.series" : "watch");

        protected override IRecycling Content => status.Visibility ? null : grid;

        public override IFocusItem DefaultFocus() =>
            (status.Visibility ? status.Primary : null) ?? (grid.Count > 0 && grid.Ready() ? grid.CellFor(grid.FocusIndex) : null) ?? (IFocusItem)backItem;

        public void Show(MediaKind k)
        {
            kind = k;
            req++;
            studios = new Studio[0];
            grid.SetCount(0, keepFocus: false);
            bool series = k == MediaKind.Series;
            head.title.Set(series ? T("studios.series") : T("studios.movies"));
            head.subtitle.Set(StudioPages.Path(k));
            int r = req;
            loading.Bind(T("loading.hero"));
            rowTitle.Hide();
            order.Hide();
            grid.Hide();
            status.Hide();
            loading.Show();
            MediaRepo.Studios(k, list =>
            {
                if (r != req || !HasBody()) return;
                loading.Hide();
                if (list == null)
                {
                    status.Bind(T("error.hero"), T("status.unreachable", MediaRepo.Status()?.Name ?? ""),
                        MediaRepo.LastError ?? T("status.unreachable_text"), T("action.retry"), () => Show(kind));
                    status.Show();
                    if (IsShown) Ui.Post(() => { if (IsShown && Unchosen()) RequestFocus(status.Primary); });
                    return;
                }
                studios = list;
                rowTitle.Set(T("path", series ? T("tab.networks") : T("tab.studios"), list.Count.ToString(CultureInfo.InvariantCulture)));
                rowTitle.Show();
                order.Show();
                grid.Show();
                grid.SetCount(list.Count, keepFocus: false);
                grid.Rebind();
                if (IsShown) Ui.Post(() => { if (IsShown && Unchosen()) grid.FocusCurrent(0); });
            });
        }

        void BindTile(StudioTile c, int i)
        {
            var s = i < studios.Count ? studios[i] : null;
            c.Payload = s;
            c.StudioName = s?.Name ?? "";
            c.Count = s == null ? "" : StudioPages.TitleCount(kind, s.Count);
            c.LoadStills(s?.Images);
        }

        void Clicked(StudioTile c)
        {
            if (!(c.Payload is Studio s)) return;
            var p = Host.Page(() => new StudioPage(Host));
            p.Show(kind, s);
            Host.Push(p);
        }
    }

    /// <summary>
    /// A studio's titles (f5-studio-seite): its name, „Filme · Studios · 12 Filme“, „12 Filme“ with „Neueste zuerst“, the
    /// cards five a row from y 340, rows 260 apart, with their year, ✓ and progress; OK opens a title's details.
    /// </summary>
    sealed class StudioPage : StackPage
    {
        /// <summary>A studio's titles in one answer (the cards only).</summary>
        const int Limit = 300;
        MediaKind kind = MediaKind.Movie;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText rowTitle, order;
        readonly CoverGrid<MediaCard> covers;
        readonly RecyclingGrid<MediaCard> grid;
        readonly LoadingBlock loading;
        readonly StatusBlock status;
        IReadOnlyList<MediaItem> items = new MediaItem[0];
        Studio studio;
        int req, askedChanges;

        public StudioPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", "");
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(300f), ContentW * 0.7f);
            order = Text(Th.Body, Th.Ink, 400, Right, Px(300f), ContentW * 0.3f, text: T("sort.newest"), align: HorizontalAlignment.End);
            covers = new CoverGrid<MediaCard>(this, Th, Px(340f), Px(200f), Px(60f), () =>
            {
                var c = new MediaCard(Th) { BarRoom = true };
                c.Ok = () => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); };
                c.LongOk = () => { if (c.Payload is MediaItem it) WatchPages.Options(Host, c, it, WatchPages.Context.None, Load); };
                return c;
            }, BindCard);
            grid = covers.Grid;
            loading = new LoadingBlock(Th);
            Add(loading);
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
        }

        public override string Art => WatchPages.PageArt(Th, kind == MediaKind.Series ? "watch.series" : "watch");

        protected override IRecycling Content => status.Visibility ? null : grid;

        public override IFocusItem DefaultFocus() =>
            (status.Visibility ? status.Primary : null) ?? (grid.Count > 0 && grid.Ready() ? grid.CellFor(grid.FocusIndex) : null) ?? (IFocusItem)backItem;

        /// <summary>Back from playback or a mark: the cards' ✓ and progress again.</summary>
        public override void OnShown()
        {
            if (studio != null && askedChanges != MediaRepo.Changes) Load();
        }

        public override void LibraryChanged() => OnShown();

        public void Show(MediaKind k, Studio s)
        {
            kind = k;
            studio = s;
            items = new MediaItem[0];
            grid.SetCount(0, keepFocus: false);
            head.title.Set(s.Name);
            head.subtitle.Set(T("path", StudioPages.Path(k), StudioPages.TitleCount(k, s.Count)));
            rowTitle.Set(StudioPages.TitleCount(k, s.Count));
            loading.Bind(T("loading.hero"));
            rowTitle.Hide();
            order.Hide();
            grid.Hide();
            status.Hide();
            loading.Show();
            Load();
        }

        void Load()
        {
            var s = studio;
            if (s == null) return;
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Page(new MediaQuery(kind, MediaSort.Released, studio: s.Id, limit: Limit, facts: new MediaFact[0], image: ImageKind.Card), p =>
            {
                if (r != req || !HasBody()) return;
                loading.Hide();
                if (p == null)
                {
                    status.Bind(T("error.hero"), T("status.unreachable", MediaRepo.Status()?.Name ?? ""),
                        MediaRepo.LastError ?? T("status.unreachable_text"), T("action.retry"), Load);
                    status.Show();
                    if (IsShown) Ui.Post(() => { if (IsShown && Unchosen()) RequestFocus(status.Primary); });
                    return;
                }
                bool same = items.Select(i => i.Id).SequenceEqual(p.Items.Select(i => i.Id));
                items = p.Items;
                rowTitle.Set(StudioPages.TitleCount(kind, p.Total));
                head.subtitle.Set(T("path", StudioPages.Path(kind), StudioPages.TitleCount(kind, p.Total)));
                rowTitle.Show();
                order.Show();
                grid.Show();
                grid.SetCount(items.Count, keepFocus: same);
                grid.Rebind();
                if (IsShown && !same) Ui.Post(() => { if (IsShown && Unchosen()) grid.FocusCurrent(0); });
            });
        }

        void BindCard(MediaCard c, int i)
        {
            var item = i < items.Count ? items[i] : null;
            c.Payload = item;
            c.Title = item?.Title ?? "";
            c.Subtitle = item != null && item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "";
            c.Watched = item?.Played == true;
            c.Progress = item != null && LibraryView.Started(item) ? item.Progress : -1f;
            c.LoadPicture(item?.Image(ImageKind.Card, (int)covers.CellW), (int)covers.CellW, (int)covers.CellH, f => c.Image = f);
        }
    }
}
