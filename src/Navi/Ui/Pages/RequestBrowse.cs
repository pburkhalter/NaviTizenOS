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
