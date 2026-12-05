using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Pages
{
    /// <summary>
    /// A title the library does not have, as the request service shows it (owner 2026-11-29, H2: Entdecken's and a search
    /// hit's OK; Android's RequestTitlePage): the poster at the right, the title, „Film · 2024“ with its state, the overview,
    /// and the bar: „+ Anfragen“ (a series with seasons missing: „Fehlende Staffeln anfragen“), else „Meine Anfragen ›“;
    /// „Trailer“ beside it when the service knows one (owner 2026-12-05, Android 67da25a: in the display language, else the
    /// original's or English) and the TV's YouTube app can take it (<see cref="WatchPages.TrailerActions"/>).
    /// </summary>
    sealed class RequestTitlePage : StackPage
    {
        const float PosterW = 320f, BarY = 560f;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText heroTitle, overview;
        readonly MetaLine meta;
        readonly ActionBar bar;
        readonly MediaCard poster;
        RequestTitle title;
        RequestDetails details;
        string trailer;
        int req, askedChanges = -1;

        public RequestTitlePage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", T("requests.page.subtitle"), subBase: 215f);
            float textW = ContentW - Px(PosterW + 60f);
            heroTitle = Text(Th.Hero, Th.Ink, 700, M, Px(347f), textW);
            meta = new MetaLine(this, Th, M, Px(391f), textW, Th.BodyLarge, Th.Muted);
            meta.Prepare(1, 0, 1);
            // Three lines: a fourth would touch the bar (Seerr's long German overviews).
            overview = Text(Th.BodyLarge, Th.Ink, 400, M, Px(443f), textW, maxLines: 3);
            bar = new ActionBar(this, Th, M, Px(BarY));
            // The primary and „Trailer“: both made ahead, so a trailer that comes later only binds.
            bar.Prepare(2, 0);
            poster = Item(new MediaCard(Th, MediaCard.Picture), Right - Px(PosterW), Px(250f), Px(PosterW), Px(PosterW * 1.5f));
            poster.CanFocus = false;
        }

        public override string Art => title?.Backdrop != null ? ClearKit.ArtOf(Th, title.Backdrop) : WatchPages.PageArt(Th, "watch");

        public override IFocusItem DefaultFocus() => bar.First != null && bar.First.Visibility ? bar.First : (IFocusItem)backItem;

        public override void OnShown()
        {
            if (askedChanges != RequestsRepo.Changes && title != null) Load(title);
        }

        public void Bind(RequestTitle r)
        {
            title = r;
            details = null;
            trailer = null;
            head.title.Set(T(r.Kind == MediaKind.Series ? "series_details.title" : "details.title"));
            heroTitle.Set(r.Title);
            overview.Set(r.Overview ?? "");
            Facts(r);
            bar.Reset();
            Actions();
            poster.Payload = r;
            poster.LoadPicture(r.Poster, (int)Px(PosterW), (int)Px(PosterW * 1.5f), f => poster.Image = f);
            Host.ArtChanged(this);
            Load(r);
            RequestsRepo.Trailer(r.Kind, r.TmdbId, url =>
            {
                if (title?.Key != r.Key || url == null || !HasBody()) return;
                trailer = url;
                Actions();
            });
        }

        void Load(RequestTitle r)
        {
            req++;
            int k = req;
            askedChanges = RequestsRepo.Changes;
            RequestsRepo.Details(r.Kind, r.TmdbId, d =>
            {
                if (k != req || d == null || !HasBody()) return;
                details = d;
                title = d.Title;
                heroTitle.Set(d.Title.Title);
                if (d.Title.Overview != null) overview.Set(d.Title.Overview);
                Facts(d.Title);
                Actions();
            });
        }

        void Facts(RequestTitle r)
        {
            var chip = RequestText.ChipOf(r);
            var parts = new List<MetaLine.Part> { MetaLine.Part.Of(RequestText.KindYear(r)) };
            if (!chip.Action) parts.Add(MetaLine.Part.ChipOf(chip.Label, chip.Icon));
            meta.Set(parts);
        }

        void Actions()
        {
            var r = title;
            if (r == null) return;
            var d = details;
            bool missing = d != null && d.Seasons.Any(s => s.Status == Availability.Unknown);
            ActionBar.Action primary;
            if (r.Kind == MediaKind.Series && missing && r.Status != Availability.Unknown)
                primary = new ActionBar.Action("plus", T("requests.action.ask_missing"), Ask, primary: true);
            else if (r.Status == Availability.Unknown) primary = new ActionBar.Action("plus", T("requests.action.request"), Ask, primary: true);
            else primary = new ActionBar.Action("chevron", T("requests.action.mine"), () => RequestPages.OpenMine(Act), primary: true);
            var first = new List<ActionBar.Action> { primary };
            if (trailer != null) first.AddRange(WatchPages.TrailerActions(Host, bar, new MediaItem[0], new[] { trailer }));
            bar.Set(first, new ActionBar.Action[0]);
        }

        void Ask()
        {
            var d = details;
            if (d == null) { Act.Say(T("requests.loading"), 3); return; }
            Host.Form(() => new RequestSheet(Host)).Open(bar.First, d, onDone: () => { if (title != null && HasBody()) Load(title); });
        }
    }

    /// <summary>
    /// Android's top-level helpers of Requests.kt and RequestSheets.kt, shared by every design: opening a title the service
    /// named, Meine Anfragen, the discover feeds, a poster's state, and the request parts of a library title's details.
    /// </summary>
    static class RequestPages
    {
        /// <summary>One list of the service (a genre's: its number).</summary>
        public sealed class Feed : IEquatable<Feed>
        {
            public readonly DiscoverList List;
            public readonly int? GenreId;
            public Feed(DiscoverList list, int? genreId = null) { List = list; GenreId = genreId; }
            public bool Equals(Feed o) => o != null && o.List == List && o.GenreId == GenreId;
            public override bool Equals(object obj) => Equals(obj as Feed);
            public override int GetHashCode() => (int)List * 31 + (GenreId ?? -1);
        }

        /// <summary>
        /// A title the request service named opens where it lives: in the library when it has it (its details), else a
        /// design's own page (<see cref="DesignKit.OpenRequestTitle"/>), else its page at the service.
        /// </summary>
        public static void OpenRequestTitle(IStackHost host, RequestTitle r)
        {
            var id = r.LibraryId;
            if (id != null && MediaRepo.Ready())
            {
                MediaRepo.Details(id, d =>
                {
                    if (d?.Item != null) WatchPages.OpenItem(host, d.Item);
                    else TitlePage(host, r);
                });
                return;
            }
            TitlePage(host, r);
        }

        static void TitlePage(IStackHost host, RequestTitle r)
        {
            if (host.OpenRequestTitle(r)) return;
            var p = host.Page(() => new RequestTitlePage(host));
            p.Bind(r);
            host.Push(p);
        }

        /// <summary>Ansehen → Anfragen → Meine Anfragen (a request's „Meine Anfragen ›“).</summary>
        public static void OpenMine(IPageHost act)
        {
            RequestsSection.NextTab = RequestsSection.Mine;
            act.Navigate("requests");
        }

        public static List<Feed> GenreFeeds(IReadOnlyList<RequestGenre> genres) =>
            genres.Select(g => new Feed(g.Kind == MediaKind.Movie ? DiscoverList.PopularMovies : DiscoverList.PopularSeries, g.Id)).ToList();

        /// <summary>Every feed's page [page]; [done] with each one's answer (null: failed), in their order. A failed half keeps the other usable.</summary>
        public static void LoadFeeds(IReadOnlyList<Feed> feeds, int page, Action<Dictionary<Feed, DiscoverPage>> done)
        {
            var results = new Dictionary<Feed, DiscoverPage>();
            int left = feeds.Count;
            foreach (var feed in feeds)
            {
                var f = feed;
                RequestsRepo.Discover(f.List, page, f.GenreId, result =>
                {
                    results[f] = result;
                    if (--left == 0)
                    {
                        var ordered = new Dictionary<Feed, DiscoverPage>();
                        foreach (var x in feeds) ordered[x] = results.TryGetValue(x, out var v) ? v : null;
                        done(ordered);
                    }
                });
            }
        }

        /// <summary>The pages' titles in turns (one of each list), each title once, at most [limit].</summary>
        public static List<RequestTitle> Interleave(Dictionary<Feed, DiscoverPage> pages, int limit = int.MaxValue)
        {
            var lists = pages.Values.Select(p => p?.Titles ?? (IReadOnlyList<RequestTitle>)new RequestTitle[0]).ToList();
            int n = lists.Count == 0 ? 0 : lists.Max(l => l.Count);
            var seen = new HashSet<string>();
            var outp = new List<RequestTitle>();
            for (int i = 0; i < n && outp.Count < limit; i++)
                foreach (var l in lists)
                    if (i < l.Count && seen.Add(l[i].Key) && outp.Count < limit) outp.Add(l[i]);
            return outp;
        }

        /// <summary>A poster of Entdecken (s2): the title, „Film · 2024“ while focused, the state's chip, a download's bar.</summary>
        public static void BindPoster(MediaCard card, RequestTitle item, float width, float height)
        {
            card.Payload = item;
            card.Title = item.Title;
            card.Subtitle = RequestText.KindYear(item);
            var chip = RequestText.ChipOf(item);
            card.ChipIcon = chip.Icon;
            card.ChipAction = chip.Action;
            card.Chip = chip.Label;
            card.QuietWhenUnfocused = true;
            card.BarRoom = true;
            card.Progress = item.Status == Availability.Processing ? item.Progress : -1f;
            card.Name = MediaText.Join(item.Title, card.Subtitle, chip.Label);
            card.LoadPicture(item.Poster, (int)width, (int)height, f => card.Image = f);
        }

        /// <summary>A row of the service's genres (16:9 tiles with the genre's picture and name); [open] on OK.</summary>
        public static RecyclingRow<MediaCard> GenreRow(Theme th, float width, float height, Func<int, List<RequestGenre>> at,
            Action<List<RequestGenre>> open, Func<string, bool> keys) =>
            new RecyclingRow<MediaCard>(width, height, th.CardGap, () =>
            {
                var c = new MediaCard(th, row: true);
                c.Ok = () => { if (c.Payload is List<RequestGenre> g) open(g); };
                c.Keys = keys;
                return c;
            }, (c, i) =>
            {
                var group = at(i);
                c.Payload = group;
                if (group == null) return;
                c.Title = group[0].Name;
                c.LoadPicture(group.Select(g => g.Backdrop).FirstOrDefault(b => b != null), (int)width, (int)height, f => c.Image = f);
            });

        /// <summary>A full list or a genre's titles (Entdecken's „Alle ansehen ›“, a genre tile).</summary>
        public static void OpenBrowse(IStackHost host, string title, IReadOnlyList<Feed> feeds, List<List<RequestGenre>> groups = null, List<RequestGenre> genre = null)
        {
            var p = host.Page(() => new RequestBrowsePage(host));
            p.Bind(title, feeds, groups, genre);
            host.Push(p);
        }

        /// <summary>The request service's view of a library title (its TMDB number), when it is ready; [cb] null otherwise.</summary>
        public static void Details(MediaItem item, Action<RequestDetails> cb)
        {
            if (item.TmdbId <= 0 || !RequestsRepo.Ready() || item.Kind != MediaKind.Movie && item.Kind != MediaKind.Series) { cb(null); return; }
            RequestsRepo.Details(item.Kind, item.TmdbId, cb);
        }

        /// <summary>
        /// The request parts of a library title's details (owner 2026-11-29, H2, draft c1-mehr): a series' „Fehlende Staffeln
        /// anfragen“ while a season is missing (aired or to come), a film's „4K anfragen“ when the server offers 4K and has no
        /// 4K version, and „⚠ Problem melden“ (the service knows the title). A library title never gets „+ Anfragen“. Empty
        /// without a ready service or its view ([d] null). [from] the item the sheet comes from (the bar's focused button).
        /// </summary>
        public static List<ActionBar.Action> Actions(IStackHost host, MediaItem item, RequestDetails d, Func<FocusItem> from, Action done,
            Func<IReadOnlyList<MediaItem>> episodes = null, Func<MediaItem> current = null)
        {
            var outp = new List<ActionBar.Action>();
            if (d == null) return outp;
            if (item.Kind == MediaKind.Series)
            {
                if (d.Seasons.Any(s => s.Status == Availability.Unknown))
                    outp.Add(new ActionBar.Action("plus", T("requests.action.ask_missing"), () => host.Form(() => new RequestSheet(host)).Open(from(), d, onDone: done)));
            }
            else if (d.Can4k && d.Title.Status4k == Availability.Unknown)
                outp.Add(new ActionBar.Action("plus", T("requests.action.request_4k"), () => host.Form(() => new RequestSheet(host)).Open(from(), d, only4k: true, onDone: done)));
            if (d.MediaId > 0)
                outp.Add(new ActionBar.Action("warn", T("requests.action.report"),
                    () => host.Form(() => new IssueSheet(host)).Open(from(), d.Title, episodes?.Invoke(), current?.Invoke())));
            return outp;
        }

        /// <summary>The focused item of [page]'s host when it is one of its (a sheet's anchor).</summary>
        public static FocusItem Focused(IStackHost host) => host.Main.Focused as FocusItem;
    }
}
