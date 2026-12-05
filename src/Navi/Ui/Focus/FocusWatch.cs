using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Ansehen in Fokus (Android's ui/focus/FocusWatch.kt; docs/designs.md → Fokus): its first view is the page of rows
    /// (<see cref="FocusAnsehenPage"/>) whose labels open the sections; a section is a view of its own over it — Filme and
    /// Serien their titles by genre (<see cref="FocusAllPage"/>), Live-TV the guide (<see cref="FocusLivePage"/>), Anfragen
    /// (<see cref="FocusRequestsPage"/>). The header's switch changes between the sections; on their detail pages the path
    /// continues from the section. Every view one OK away is built ahead (details, episodes, the overview, a request's
    /// title page and its sheets), the guide and Anfragen while the page shows.
    /// </summary>
    sealed class FocusWatchScreen : StackScreen
    {
        public const string Movies = "movies", Series = "series", Live = "live", Requests = "requests";
        readonly FocusAnsehenPage rows;

        public FocusWatchScreen(IPageHost host, Theme th) : base(host, th)
        {
            rows = new FocusAnsehenPage(this);
            Begin(rows);
            // A section switched on or off while Ansehen shows (the API, the phone page): the rows and the switch follow.
            PluginRegistry.Config?.OnChange(this, () =>
            {
                if (Host.Current != this) return;
                rows.SyncSections();
                Host.Kit.OnShow(this);
            });
            Likely(() => new FocusDetailsPage(this), near: true, again: true);
            Likely(() => new FocusEpisodesPage(this), near: true);
            Likely(() =>
            {
                var p = new FocusAllPage(this);
                p.Ahead(MediaKind.Movie);
                return p;
            }, near: true);
            Likely(() => new FocusLivePage(this), near: false, when: () => Destinations().Any(d => d.Key == Live));
            Likely(() => new FocusRequestsPage(this), near: false, when: RequestsRepo.Ready);
            Likely(() => new FocusRequestTitlePage(this), near: false, when: RequestsRepo.Ready);
            // A row title's whole list (Entdecken's „Im Trend ›“): Klar's page, as Android's Fokus shows it.
            Likely(() => new Navi.Pages.RequestBrowsePage(this), near: false, when: RequestsRepo.Ready);
            Likely(() => new Navi.Pages.PersonPage(this), near: false);
            LikelyForm(() => new Navi.Pages.RequestSheet(this), RequestsRepo.Ready);
            LikelyForm(() => new Navi.Pages.IssueSheet(this), RequestsRepo.Ready);
        }

        /// <summary>After its likely views the video player's views (<see cref="Navi.Playback.PlayerSpare"/>): a film's OK only binds them.</summary>
        public override bool BuildAhead() => base.BuildAhead() || Navi.Playback.PlayerSpare.BuildAhead();

        public override void DropAhead()
        {
            base.DropAhead();
            Navi.Playback.PlayerSpare.Drop();
        }

        public override string Key => "watch";

        /// <summary>A media card's options (a long OK) are built ahead with the views.</summary>
        protected override bool HasOptions => true;

        public override void Prepare() => rows.Load();

        public override void OnShow()
        {
            rows.SyncSections();
            // The rows on top refresh in their OnShown; below another view they follow now.
            base.OnShow();
            if (!ReferenceEquals(Top, rows)) rows.Refresh();
        }

        /// <summary>A section over the rows stands for Ansehen in the path („Home · Serien · …“); a title opened from the rows keeps it.</summary>
        public override IReadOnlyList<Crumb> Crumbs()
        {
            var all = base.Crumbs();
            var views = Stack.Views;
            bool section = views.Count > 1 && (views[1] is FocusAllPage || views[1] is FocusLivePage || views[1] is FocusRequestsPage);
            return section && views.Count > 2 && all.Count > 1 ? all.Skip(1).ToList() : all;
        }

        /// <summary>The sections Ansehen shows now, in its order (Filme · Serien · Anfragen · Live-TV, those available).</summary>
        public static List<Destination> Destinations()
        {
            var cfg = PluginRegistry.Config;
            var av = cfg == null ? new List<Destination>() : Nav.Sections(Nav.Watch, cfg).ToList();
            return Nav.WatchSections.Select(k => av.FirstOrDefault(d => d.Key == k)).Where(d => d != null).ToList();
        }

        /// <summary>The header's switch: Für dich, then every section (only on the rows and a section's own view).</summary>
        public override Sections Sections()
        {
            var views = Stack.Views;
            if (views.Count == 0 || views.Count > 2) return null;
            string active;
            switch (Top)
            {
                case FocusAnsehenPage _: active = null; break;
                case FocusAllPage a: active = a.SectionKey; break;
                case FocusLivePage _: active = Live; break;
                case FocusRequestsPage _: active = Requests; break;
                default: return null;
            }
            var destinations = Destinations();
            if (destinations.Count == 0) return null;
            int index = destinations.FindIndex(d => d.Key == active) + 1;
            var items = new List<Section>
            {
                new Section(T("watch.tab.for_you"), _ =>
                {
                    PopToFirst();
                    rows.FocusDefault();
                }),
            };
            foreach (var d in destinations)
            {
                var key = d.Key;
                items.Add(new Section(d.Title(), _ =>
                {
                    if (key == active) Top.FocusDefault();
                    else SwitchSection(key);
                }));
            }
            return new Sections(items, index);
        }

        public override IFocusItem HeaderDown() => Top.HeaderDown() ?? Top.DefaultFocus();

        void SwitchSection(string section)
        {
            var page = SectionPage(section);
            if (page == null) return;
            if (Top == rows) Push(page); else Replace(page);
        }

        public override void ShowSection(string section)
        {
            PopToFirst();
            OpenSection(section);
            if (Host.Current == this) { Top.FocusDefault(); Host.RefreshBackground(); }
        }

        /// <summary>A section over the rows (a row's link, the API); an unknown one: the rows.</summary>
        public void OpenSection(string section)
        {
            var page = SectionPage(section);
            if (page != null) Push(page); else if (Host.Current == this) rows.FocusDefault();
        }

        StackPage SectionPage(string section)
        {
            switch (section)
            {
                case Movies:
                case Series:
                    // Filme ↔ Serien in the header: the overview on top shows the other library itself (Replace takes the
                    // same view): no second overview is made in the key's frame (0.6–4.4 s on the Q60R, 2026-12-05) nor kept.
                    var p = Top as FocusAllPage ?? Page(() => new FocusAllPage(this));
                    p.Show(section == Series ? MediaKind.Series : MediaKind.Movie);
                    return p;
                case Live: return Page(() => new FocusLivePage(this));
                case Requests: return Page(() => new FocusRequestsPage(this));
                default: return null;
            }
        }

        public override void Home(string section) => ShowSection(section);

        /// <summary>The API's look of Filme or Serien: shown at once when their overview is on top.</summary>
        public override bool ShowView(string view)
        {
            var look = LibraryView.LookOf(view);
            if (look == null || !(Top is FocusAllPage all)) return false;
            all.SetLook(look.Value);
            return true;
        }

        /// <summary>The API's item: its details (an episode: its series' episodes) over the rows.</summary>
        public override bool ShowItem(string itemId)
        {
            MediaRepo.Details(itemId, d =>
            {
                var item = d?.Item;
                if (item == null || !rows.HasBody()) return;
                PopToFirst();
                FocusWatchViews.Open(this, item);
            });
            return true;
        }
    }

    /// <summary>Fokus's views of a title on any page's stack (Ansehen, Suche, a person's page …: <see cref="DesignKit.OpenItem"/>).</summary>
    static class FocusWatchViews
    {
        /// <summary>A movie's or a series' details, an episode in its series' episodes; false for anything else.</summary>
        public static bool Open(IStackHost host, MediaItem item)
        {
            switch (item.Kind)
            {
                case MediaKind.Movie:
                case MediaKind.Series:
                    var d = host.Page(() => new FocusDetailsPage(host));
                    d.Bind(item);
                    host.Push(d);
                    return true;
                case MediaKind.Episode:
                    if (item.SeriesId == null) return false;
                    var e = host.Page(() => new FocusEpisodesPage(host));
                    e.Bind(item.SeriesId, item.SeriesName ?? "", item);
                    host.Push(e);
                    return true;
                default:
                    return false;
            }
        }

        public static bool Episodes(IStackHost host, MediaItem series)
        {
            var e = host.Page(() => new FocusEpisodesPage(host));
            e.Bind(series.Id, series.Title, null);
            host.Push(e);
            return true;
        }

        public static bool All(IStackHost host, MediaKind kind)
        {
            var p = host.Page(() => new FocusAllPage(host));
            p.Show(kind);
            host.Push(p);
            return true;
        }

        public static bool RequestTitle(IStackHost host, RequestTitle title)
        {
            var p = host.Page(() => new FocusRequestTitlePage(host));
            p.Bind(title);
            host.Push(p);
            return true;
        }

        /// <summary>The colour field of [item]: its backdrop, else its poster (Android's setArt).</summary>
        public static string ArtOf(Theme th, MediaItem item) =>
            item == null ? null : ThemeArt.ArtOf(th, item.Image(ImageKind.Backdrop, 1280) ?? item.Image(ImageKind.Poster, 640));

        /// <summary>Started and not finished (Android's progress in 0.01..0.95).</summary>
        public static float Progress(MediaItem item) => item != null && item.Progress >= 0.01f && item.Progress <= 0.95f ? item.Progress : -1f;
    }
}
