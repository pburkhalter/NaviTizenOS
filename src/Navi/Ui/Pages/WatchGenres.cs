using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// The genres (render.py "grid", 23/24): a card per genre (its picture, else the design's card art) in the design's grid
    /// of five (<see cref="CoverGrid{C}"/>); OK opens the genre's titles (<see cref="OverviewPage"/>).
    /// </summary>
    sealed class GenresPage : StackPage
    {
        MediaKind kind = MediaKind.Movie;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText rowTitle;
        readonly CoverGrid<MediaCard> covers;
        readonly RecyclingGrid<MediaCard> grid;
        readonly LoadingBlock loading;
        readonly StatusBlock status;
        IReadOnlyList<Genre> genres = new Genre[0];
        int req;

        public GenresPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", "");
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW, text: T("genres.row"));
            // render.py "grid": 200 px tall cards from y 350, rows 270 apart.
            covers = new CoverGrid<MediaCard>(this, Th, Px(350f), Px(200f), Px(70f), () =>
            {
                var c = new MediaCard(Th);
                c.Ok = () => Clicked(c);
                return c;
            }, BindCell);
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

        public void Show(MediaKind k)
        {
            kind = k;
            req++;
            genres = new Genre[0];
            grid.SetCount(0, keepFocus: false);
            head.title.Set(k == MediaKind.Series ? T("genres.series") : T("genres.movies"));
            head.subtitle.Set(T("path", k == MediaKind.Series ? T("watch.tab.series") : T("watch.tab.movies"), T("tab.genres")));
            int r = req;
            loading.Bind(T("loading.hero"));
            rowTitle.Hide();
            grid.Hide();
            status.Hide();
            loading.Show();
            MediaRepo.Genres(k, list =>
            {
                if (r != req || !HasBody()) return;
                loading.Hide();
                // The library did not answer: say why and offer to try again (ux review 2026-11-28: an empty grid before).
                if (list == null)
                {
                    status.Bind(T("error.hero"), T("status.unreachable", MediaRepo.Status()?.Name ?? ""),
                        MediaRepo.LastError ?? T("status.unreachable_text"), T("action.retry"), () => Show(kind));
                    status.Show();
                    if (IsShown) Ui.Post(() => { if (IsShown && Unchosen()) RequestFocus(status.Primary); });
                    return;
                }
                genres = list;
                rowTitle.Show();
                grid.Show();
                grid.SetCount(genres.Count, keepFocus: false);
                grid.Rebind();
                if (IsShown) Ui.Post(() => { if (IsShown && Unchosen()) grid.FocusCurrent(0); });
            });
        }

        void BindCell(MediaCard c, int i)
        {
            var g = i < genres.Count ? genres[i] : null;
            c.Payload = g;
            c.Title = g?.Name ?? "";
            c.Progress = -1f;
            c.LoadPicture(g?.Image ?? Th.TileArtUrl(i), (int)covers.CellW, (int)covers.CellH, f => c.Image = f);
        }

        void Clicked(MediaCard c)
        {
            if (!(c.Payload is Genre g)) return;
            var p = Host.Page(() => new OverviewPage(Host));
            p.ShowGenre(kind, g);
            Host.Push(p);
        }
    }
}
