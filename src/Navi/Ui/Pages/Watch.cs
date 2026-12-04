using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi.Pages
{
    /// <summary>
    /// Ansehen in the design (Android's ui/pages/Watch.kt; docs/design.md; design views 01/02 library, 21/22
    /// all, 23/24 genres, 55… genre results, 11 details, 12/58/59 episodes, 19 empty list, 43 loading): one screen with a
    /// stack of views. The first is the library with the section switch (Filme · Serien · Live-TV · Apps, those available)
    /// and the tabs (Für dich · Alle · Genres · Liste); a tab, a card or "Details" pushes a view, Back pops it and restores
    /// its focus, Back on the library leaves Ansehen. Data only through <see cref="MediaRepo"/>; the background follows the
    /// view's selected item.
    /// </summary>
    sealed class WatchScreen : StackScreen
    {
        readonly LibraryPage library;

        public WatchScreen(IPageHost host, Theme th) : base(host, th)
        {
            library = new LibraryPage(this);
            Begin(library);
            // A section shown or hidden while Ansehen is in front (`ui.navHide` over the API, the phone page or Bereiche): the
            // switch follows at once, centred again; behind another page the next OnShow does it.
            PluginRegistry.Config?.OnChange(this, () => { if (Host.Current == this) library.SyncSections(); });
            Likely(() => new DetailsPage(this), near: true, again: true);
            Likely(() => new SeriesDetailsPage(this), near: true, again: true);
            Likely(() => new EpisodesPage(this), near: true);
            Likely(() =>
            {
                var p = new OverviewPage(this);
                p.Ahead(MediaKind.Movie);
                return p;
            }, near: false);
            Likely(() => new GenresPage(this), near: false);
            // Ansehen phase 2: the tab Studios / Sender (F5) like Genres; a person's, a collection's and a studio's pages are
            // made when first opened (one row of cards each).
            Likely(() => new StudiosPage(this), near: false);
        }

        public override string Key => "watch";

        public override void Prepare() => library.Load();

        public override void OnShow()
        {
            base.OnShow();
            // The sections follow what is set up meanwhile (a library connected, live TV, `ui.navHide`).
            library.SyncSections();
            library.Refresh();
        }

        public override void ShowSection(string section)
        {
            PopToFirst();
            library.ShowSection(section == Nav.WatchDefault || section == Nav.Watch ? null : section);
            if (Host.Current == this) { library.FocusDefault(); Host.RefreshBackground(); }
        }

        public override void Home(string section) => ShowSection(section);

        /// <summary>A media card's options (d1) are built ahead with the views.</summary>
        protected override bool HasOptions => true;

        /// <summary>The focus moved: Für dich scrolls to a lower row that has it (a5/a6).</summary>
        public override void OnFocus(IFocusItem item)
        {
            base.OnFocus(item);
            library.Follow(item);
        }

        /// <summary>The API's view of Filme/Serien: their Alle overview (it opens in the look the config keeps for the library).</summary>
        public override bool ShowView(string view) => OverviewPage.IsLook(view) && library.OpenAll();

        /// <summary>The API's item: a movie's or a series' details, an episode's series' episodes, over the library.</summary>
        public override bool ShowItem(string itemId)
        {
            MediaRepo.Details(itemId, d =>
            {
                var item = d?.Item;
                if (item == null || !library.HasBody()) return;
                PopToFirst();
                if (item.Kind == MediaKind.Episode) WatchPages.Episodes(this, item);
                else if (item.Kind == MediaKind.Series) WatchPages.SeriesDetails(this, item);
                else WatchPages.Details(this, item);
            });
            return true;
        }
    }

    /// <summary>The library: section switch, tabs, and the chosen section's content (Für dich, Live-TV's guide or sources, apps).</summary>
    sealed class LibraryPage : StackPage
    {
        /// <summary>The sections in the design's order that exist now (<see cref="Available"/>); the switch is rebuilt when they change.</summary>
        List<string> sections = Available();
        public string Section { get; private set; }
        MediaKind Kind => Section == "series" ? MediaKind.Series : MediaKind.Movie;
        bool Media => Section == "movies" || Section == "series";

        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly List<ChoicePill> switchPills = new List<ChoicePill>();
        readonly TabGroup tabGroup;
        readonly IReadOnlyList<ChoicePill> tabs;

        // Für dich (render.py "library"; owner 2026-11-29, drafts a1/a2, a5/a6, a7): the hero, its two actions, then the
        // rows in the order Einstellungen → Ansehen → Für dich keeps (those switched on and with titles): the one to continue
        // („Weiterschauen“, „Als Nächstes“), „Neu hinzugefügt“ with „Alle ansehen“, „Weil du … geschaut hast“, „Nochmals
        // ansehen“, 300 px apart from 642/670. The second row peeks in; with the focus in a lower row the layer scrolls so
        // that row and the two above it show from y 190, the title, switch and tabs go and the header names the place.
        /// <summary>a1/a2: the first row (title baseline, cards' top), the others <see cref="RowPitch"/> apart.</summary>
        const float Row1Title = 642f, Row1Cards = 670f, RowPitch = 300f;
        /// <summary>One row alone (render.py's one row).</summary>
        const float RowTitle = 707f, RowCards = 735f;
        /// <summary>Scrolled (a5/a6): the first row shown has its title here.</summary>
        const float ScrolledTitle = 190f;
        /// <summary>Scrolled, nothing draws above this line (under the header's „‹ Zurück“ and tools).</summary>
        const float ScrollClip = 120f;
        readonly ScrollLayer forYou;
        readonly BaselineText heroTitle, heroMeta, heroText;
        readonly TextButton play, more;
        readonly ChoicePill seeAll;
        /// <summary>Für dich's rows by id (<see cref="Config.ForYouRowIds"/>); [shown] those placed now, in order.</summary>
        readonly Dictionary<string, Shelf> shelves = new Dictionary<string, Shelf>();
        List<Shelf> shown = new List<Shelf>();
        /// <summary>Scrolled (a lower row has the focus): the place next to „‹ Zurück“ instead of the title, switch and tabs.</summary>
        readonly BaselineText place;
        bool scrolled;

        /// <summary>One of Für dich's rows: its title, its cards, its items and where it sits.</summary>
        sealed class Shelf
        {
            public readonly string Id;
            public IReadOnlyList<MediaItem> Items = new MediaItem[0];
            public int Slot = -1;
            /// <summary>The slot was placed among several rows (one row alone sits elsewhere).</summary>
            public bool SlotTwo;
            public BaselineText Title;
            public RecyclingRow<MediaCard> Row;
            public Shelf(string id) { Id = id; }
        }

        readonly LoadingBlock loading;
        readonly StatusBlock status;
        readonly FixedLayer appsBox = new FixedLayer();
        CoverGrid<AppCard> appsGrid;
        List<AppEntry> apps = new List<AppEntry>();
        readonly FixedLayer liveBox = new FixedLayer();
        RecyclingGrid<DeviceCard> liveGrid;
        IReadOnlyList<Console> liveSources = new Console[0];
        /// <summary>Live-TV's guide (built when a live TV plugin is first there); the sources' cards without one.</summary>
        LiveSection live;
        /// <summary>The guide's build ahead waits for a calm frame.</summary>
        bool liveAhead;

        MediaItem hero, heroSeries;
        /// <summary>Answers to an older request are dropped.</summary>
        int req;
        int loadedAt;
        bool loaded;
        /// <summary><see cref="MediaRepo.Changes"/> when the data was asked: back from playback the hero ("Weiterschauen") is asked again.</summary>
        int loadedChanges;
        string heroArt;
        /// <summary>Constructed: the stack knows it (Tizen's stack has no top before its first view).</summary>
        bool built;

        public LibraryPage(IStackHost host) : base(host)
        {
            Section = sections.FirstOrDefault() ?? "apps";
            backItem = Back();
            head = Heading("", "", subBase: 215f);
            BuildSwitch();
            // Tabs at the right end, in their capsule up to the content edge.
            tabGroup = TabGroup(new[] { T("tab.for_you"), T("tab.all"), T("tab.genres"), T("tab.studios"), T("tab.list") });
            tabs = tabGroup.Pills;
            for (int i = 0; i < tabs.Count; i++)
            {
                int at = i;
                tabs[i].Ok = () => OpenTab(at);
                tabs[i].Keys = k => k == "Down" && Down();
            }
            tabs[0].Chosen = true;
            forYou = new ScrollLayer(Px(ScrollClip), Ui.H);
            Add(forYou.Window);
            heroTitle = forYou.Text(Th.Hero, Th.Ink, 700, M, Px(347f), ContentW);
            heroMeta = forYou.Text(Th.BodyLarge, Th.Muted, 400, M, Px(391f), ContentW);
            heroText = forYou.Text(Th.BodyLarge, Th.Ink, 400, M, Px(443f), ContentW);
            play = forYou.Item(new TextButton(Th, "", primary: true, play: true), M, Px(490f), Px(160f), Th.ButtonHeight);
            more = forYou.Item(new TextButton(Th, "", primary: false), M + Px(180f), Px(490f), Px(160f), Th.ButtonHeight);
            seeAll = new ChoicePill(Th, T("see_all") + "  ›", 0, inset: Px(16f));
            float sw = Basics.Measure(seeAll.Label, Th.Caption) + Px(32f);
            forYou.Item(seeAll, Right + Px(16f) - sw, Px(RowTitle) - Px(27f), sw, Px(40f));
            seeAll.Ok = () => OpenTab(1);
            seeAll.Keys = k => k == "Down" && shelves["new"].Row.Count > 0 && shelves["new"].Row.FocusCurrent();
            // The rows (render.py: five cards a row); more than five scroll sideways. A long OK opens a card's options, the
            // row to continue with its own „Aus … entfernen“.
            AddShelf("continue", true, () => Section == "series" ? WatchPages.Context.NextUp : WatchPages.Context.Continue, ContinueLine);
            AddShelf("new", false, () => WatchPages.Context.None, null);
            AddShelf("because", true, () => WatchPages.Context.None, MediaText.LikeLine);
            AddShelf("again", true, () => WatchPages.Context.None, i => MediaText.WatchedLine(i));
            place = Text(Th.Body, Th.Muted, 400, M + backItem.WidthFor() - 2 * Px(BackButton.Inset) + Px(24f), Px(80f), ContentW * 0.5f);
            place.Hide();
            play.Ok = PlayHero;
            more.Ok = () =>
            {
                var h = hero;
                if (h == null) return;
                if (h.Kind == MediaKind.Movie) WatchPages.Details(Host, h); else WatchPages.Episodes(Host, heroSeries ?? h);
            };
            // Explicit paths where the geometry would guess (the switch sits above "Details", the row's current card may be
            // any of five): the hero's actions Up → the chosen section, Down → the first row's current card; between the rows
            // to the other row's current card.
            foreach (var b in new[] { play, more })
                b.Keys = k => k == "Up" && RequestFocus(ChosenPill()) || k == "Down" && FirstRow() is RecyclingRow<MediaCard> r && r.FocusCurrent();
            loading = new LoadingBlock(Th);
            Add(loading);
            status = new StatusBlock(Th);
            Add(status);
            Add(appsBox);
            Add(liveBox);
            // Texts and visibility only; the data is asked when the page is prepared or shown (the stack shows its art then).
            Select(Section, force: true, load: false);
            built = true;
        }

        public override string Art => Media ? heroArt ?? WatchPages.PageArt(Th, Section == "series" ? "watch.series" : "watch") : WatchPages.PageArt(Th, "watch");

        /// <summary>The section's cards (Für dich's first row, the apps): their current one is the first focus (design 01: focus_index 0).</summary>
        protected override IRecycling Content
        {
            get
            {
                if (status.Visibility) return null;
                if (Media) return forYou.Visibility ? FirstRow() : null;
                return Section == "apps" ? appsGrid?.Grid : Section == "live" && !Guided ? liveGrid : (IRecycling)null;
            }
        }

        /// <summary>The first card when it can take the focus; until then ▷, else the chosen section's pill.</summary>
        public override IFocusItem DefaultFocus()
        {
            var c = Content;
            if (status.Visibility) return status.Primary;
            if (c != null && c.Count > 0 && c.Ready()) return c.CellFor(c.FocusIndex);
            if (Media && forYou.Visibility && play.Visibility) return play;
            if (Section == "live" && Guided && live != null) return live.Guide;
            return ChosenPill() ?? (IFocusItem)backItem;
        }

        /// <summary>The shown section's pill of the switch.</summary>
        ChoicePill ChosenPill() => switchPills.FirstOrDefault(p => p.Chosen) ?? switchPills.FirstOrDefault();

        /// <summary>Back from the content goes to the section switch (owner: „bis wir beim Chooser für Filme, Serien … sind“).</summary>
        protected override IFocusItem Chooser() => ChosenPill();

        /// <summary>Down from the header's tools: the chosen tab under them (Für dich), else (no tabs) the chosen section.</summary>
        public override IFocusItem HeaderDown() => tabs.FirstOrDefault(t => t.Chosen && t.Visibility) ?? (IFocusItem)ChosenPill();

        /// <summary>Down from the section switch or a tab: ▷ of the hero, else the section's content.</summary>
        bool Down()
        {
            if (status.Visibility) return RequestFocus(status.Primary);
            if (Media && forYou.Visibility) return play.Visibility && RequestFocus(play) || FirstRow() is RecyclingRow<MediaCard> r && r.FocusCurrent();
            if (Section == "apps") return appsGrid != null && appsGrid.Grid.Count > 0 && appsGrid.Grid.FocusCurrent();
            if (Section == "live" && Guided) return live != null && RequestFocus(live.Guide);
            if (Section == "live") return liveGrid != null && liveGrid.Count > 0 && liveGrid.FocusCurrent();
            return false;
        }

        /// <summary>Live-TV shows the programme guide (a live TV plugin is ready; Tizen without one: the live sources' cards).</summary>
        static bool Guided => LiveTvRepo.Plugin() != null;

        /// <summary>
        /// The sections in the design's order (<see cref="Nav.WatchSections"/>), those that exist (Filme/Serien with a library,
        /// Live-TV with its plugin, none switched off in `ui.navHide`; with demo data the made-up ones, <see cref="Nav"/>).
        /// </summary>
        static List<string> Available()
        {
            var av = Nav.Sections(Nav.Watch, PluginRegistry.Config).Select(d => d.Key).ToList();
            return Nav.WatchSections.Where(av.Contains).ToList();
        }

        /// <summary>One pill per section, centred on the page however many there are (render.py: 112 wide, 130 apart; <see cref="StackPage.Centred"/>).</summary>
        void BuildSwitch()
        {
            foreach (var p in switchPills) { Remove(p); Ui.DisposeTree(p); }
            switchPills.Clear();
            var xs = Centred(sections.Select(_ => Px(112f)).ToList());
            for (int j = 0; j < sections.Count; j++)
            {
                var k = sections[j];
                var p = new ChoicePill(Th, Nav.Get(k)?.Title?.Invoke() ?? "", Th.Chosen, boldChosen: false) { Chosen = k == Section };
                p.Ok = () => Select(k);
                p.Keys = key => key == "Down" && Down();
                switchPills.Add(Item(p, xs[j], Px(130f), Px(112f), Px(48f)));
            }
        }

        /// <summary>The sections available now; the switch is rebuilt when they changed (the shown one gone: the first one).</summary>
        public void SyncSections()
        {
            var now = Available();
            if (now.SequenceEqual(sections)) return;
            bool focused = switchPills.Any(p => p.Focused);
            sections = now;
            BuildSwitch();
            if (!sections.Contains(Section)) Select(sections.FirstOrDefault() ?? "apps", force: true);
            if (focused && IsShown) RequestFocus(ChosenPill());
        }

        /// <summary>Shows [s] (a section key; null = the first one, the Für dich of Filme).</summary>
        public void ShowSection(string s)
        {
            // Tizen: a section that came meanwhile (a live source set up while Ansehen was hidden) is there before it is asked for.
            SyncSections();
            var k = s != null && sections.Contains(s) ? s : sections.FirstOrDefault() ?? "apps";
            Select(k, force: true);
        }

        void Select(string k, bool force = false, bool load = true)
        {
            if (k == Section && !force) return;
            bool changed = k != Section;
            // The guide is asked only while it shows.
            if (changed && Section == "live") live?.Stop();
            Section = k;
            for (int j = 0; j < switchPills.Count; j++) switchPills[j].Chosen = sections[j] == k;
            var d = Nav.Get(k);
            head.title.Set(d?.Title?.Invoke() ?? "");
            head.subtitle.Set(k == "movies" ? T("movies.subtitle") : k == "series" ? T("series.subtitle") : d?.Subtitle?.Invoke() ?? "");
            tabGroup.Show(Media);
            tabGroup.Relabel(3, k == "series" ? T("tab.networks") : T("tab.studios"));
            appsBox.Show(k == "apps");
            liveBox.Show(k == "live" && !Guided);
            live?.Show(k == "live" && Guided);
            if (changed) { hero = null; heroArt = null; foreach (var sh in shelves.Values) sh.Items = new MediaItem[0]; Scroll(0); }
            // The section's content again when its data is there (a cached answer arrives before the next frame).
            forYou.Show(Media && hero != null);
            status.Hide();
            loading.Hide();
            if (load) Load();
            if (built) Host.ArtChanged(this);
        }

        /// <summary>
        /// Asks for the section's data (cached answers come at once; the live sources are the config's). Tizen: the guide
        /// built ahead (Ansehen prebuilt on Live-TV) only fetches its lineup and hours; its minute tick starts when it shows.
        /// </summary>
        public void Load()
        {
            req++;
            switch (Section)
            {
                case "movies":
                case "series": LoadForYou(); break;
                case "apps": LoadApps(); break;
                case "live": LoadLive(); break;
            }
            // Tizen: the guide built ahead in a calm frame on another section too (its row slots fill in idle time, the lineup
            // and hours come once), so Live-TV's first opening shows at once; its minute tick runs only while it shows.
            if (Section != "live" && Guided && live == null && !liveAhead)
            {
                liveAhead = true;
                Ui.Later(() =>
                {
                    liveAhead = false;
                    if (live == null && HasBody() && Guided) Live().Prefetch();
                    return false;
                });
            }
            loadedAt = Environment.TickCount;
            loaded = true;
            loadedChanges = MediaRepo.Changes;
        }

        /// <summary>
        /// Shown again: the data is asked again when it is older than a minute (the cache answers younger ones) or something
        /// was played meanwhile (progress, "Weiterschauen").
        /// </summary>
        public void Refresh()
        {
            if (!loaded || unchecked(Environment.TickCount - loadedAt) > 60_000 || Media && hero == null || loadedChanges != MediaRepo.Changes) Load();
        }

        public override void OnHidden() => live?.Stop();

        public override void OnShown()
        {
            if (Section == "live" && Guided) Live().Start();
        }

        // ---- Für dich ---------------------------------------------------------------------------------------------------

        void LoadForYou()
        {
            int r = req;
            var lib = MediaRepo.Status();
            // The status views of every page say the state, then what the service says, what to do, and offer it (G9).
            if (lib == null)
            {
                ShowStatus(T("watch.none"), T("status.no_service"), T("watch.none_text"), T("settings.cat.services_access"), OpenServices);
                return;
            }
            if (!lib.Ready)
            {
                ShowStatus(T("watch.none"), lib.Text, T("watch.none_text"), T("status.setup", lib.Name), () => Act.Open(lib.SetupRoute));
                return;
            }
            // The loading view only when the answer takes a moment (a cached one comes before the next frame).
            MainTimer.After(150, () => { if (r == req && hero == null && HasBody() && !status.Visibility) ShowLoading(); });
            var rows = RowsSetting().Where(x => x.Value).Select(x => x.Key).ToList();
            MediaRepo.ForYou(Kind, rows, fy =>
            {
                if (r != req || !HasBody()) return;
                // Tizen: a refused login (the library's status says so now) gets the setup view, anything else says why.
                if (fy == null && !MediaRepo.Ready()) LoadForYou();
                else if (fy == null)
                    ShowStatus(T("error.hero"), T("status.unreachable", lib.Name), MediaRepo.LastError ?? T("status.unreachable_text"),
                        T("action.retry"), Load);
                else Bind(fy);
            });
        }

        /// <summary>Einstellungen at "Dienste & Zugänge" (no library plugin at all; Android's openServices).</summary>
        void OpenServices()
        {
            Act.Navigate("settings");
            Act.Current?.ShowSection("services");
        }

        void ShowLoading()
        {
            loading.Bind(T("loading.hero"));
            head.subtitle.Set(T("loading.subtitle"));
            forYou.Hide();
            loading.Show();
        }

        void ShowStatus(string big, string meta, string text, string action, Action onAction)
        {
            status.Bind(big, meta, text, action, onAction);
            forYou.Hide();
            loading.Hide();
            // Nothing to filter without a library: no tabs (Für dich · Alle · Genres · Liste).
            tabGroup.Show(false);
            status.Show();
            if (IsShown && Unchosen()) RequestFocus(status.Primary);
        }

        /// <summary>Für dich's rows of this section, in order and on or off (A7), for the library's account.</summary>
        List<KeyValuePair<string, bool>> RowsSetting() =>
            PluginRegistry.Config.ForYouRows(MediaRepo.Account(), Section == "series" ? "series" : "movies");

        void AddShelf(string id, bool barRoom, Func<WatchPages.Context> context, Func<MediaItem, string> line)
        {
            var sh = new Shelf(id);
            sh.Title = forYou.Text(Th.Section, Th.Ink, 700, M, Px(RowTitle), ContentW * 0.7f);
            sh.Row = WatchPages.MediaRow(this, forYou, () => sh.Items, c => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); },
                Px(RowCards), barRoom: barRoom, line: line, options: c => Options(c, context()),
                keys: k => k == "Up" && Up(sh) || k == "Down" && Down(sh));
            shelves[id] = sh;
        }

        void Bind(MediaRepo.ForYouView fy)
        {
            bool focusIn = Act.Focused is IFocusItem f && Mine(f);
            tabGroup.Show(!scrolled);
            hero = fy.Hero;
            heroSeries = fy.Series;
            shelves["continue"].Items = fy.ContinueRow;
            shelves["new"].Items = fy.Row;
            shelves["because"].Items = fy.Because?.Items ?? new MediaItem[0];
            shelves["again"].Items = fy.Again;
            var h = fy.Hero;
            bool series = Section == "series";
            head.subtitle.Set(series ? T("series.subtitle") : T("movies.subtitle"));
            heroTitle.Set((fy.Series ?? h)?.Title ?? "");
            heroMeta.Set(h == null ? ""
                : h.Kind == MediaKind.Episode ? MediaText.Episode(h, minutes: false)
                : fy.Resume ? T("hero.resume", MediaText.Runtime(h.RemainingMinutes))
                : series ? T("hero.new_series") : T("hero.new_movie"));
            heroText.Set(fy.Series?.Overview ?? h?.Overview ?? "");
            play.Label = fy.Resume ? T("action.resume") : series ? T("action.watch_episode") : T("action.watch_movie");
            more.Label = series ? T("action.episodes") : T("action.details");
            float pw = play.WidthFor();
            forYou.Resize(play, pw);
            forYou.Resize(more, more.WidthFor());
            forYou.Move(more, M + pw + Px(20f), Px(490f));
            if (h == null) { play.Hide(); more.Hide(); } else { play.Show(); more.Show(); }
            shelves["continue"].Title.Set(series ? T("row.next_up") : T("row.continue_movies"));
            shelves["new"].Title.Set(T("row.new"));
            shelves["because"].Title.Set(fy.Because != null ? T("row.because", fy.Because.Source.Title) : "");
            shelves["again"].Title.Set(T("row.again"));
            PlaceRows();
            foreach (var sh in shelves.Values) { sh.Row.SetCount(sh.Items.Count); sh.Row.Rebind(); }
            loading.Hide();
            status.Hide();
            forYou.Show();
            // The page's background: the hero's picture (the design: the selected item's art at 24 %).
            heroArt = PageKit.ArtOf(Th, (fy.Series ?? h)?.Image(ImageKind.Backdrop, 1280));
            Host.ArtChanged(this);
            // The view came up before its data (the focus on a stand-in, "Zurück" or nowhere): the first card takes it.
            if (!focusIn && IsShown && Unchosen()) FirstRow()?.FocusCurrent(0);
        }

        /// <summary>The row the hero's actions lead down to: the first one shown.</summary>
        RecyclingRow<MediaCard> FirstRow() => shown.FirstOrDefault()?.Row;

        /// <summary>
        /// The rows switched on and with titles, in their order, each in its slot (a1/a2: 642/670, 300 apart; one row alone
        /// at render.py's 707/735); a row moves only when its slot changed. „Alle ansehen“ goes with „Neu hinzugefügt“.
        /// </summary>
        void PlaceRows()
        {
            shown = RowsSetting().Where(x => x.Value && shelves.ContainsKey(x.Key)).Select(x => shelves[x.Key]).Where(sh => sh.Items.Count > 0).ToList();
            int pad = Basics.RimPad(Th);
            foreach (var sh in shelves.Values)
            {
                int k = shown.IndexOf(sh);
                bool v = k >= 0;
                if (sh.Title.Visibility != v) { if (v) { sh.Title.Show(); sh.Row.Show(); } else { sh.Title.Hide(); sh.Row.Hide(); } }
                if (k < 0 || k == sh.Slot && shown.Count > 1 == sh.SlotTwo) continue;
                sh.Slot = k;
                sh.SlotTwo = shown.Count > 1;
                var (t, c) = SlotY(k);
                sh.Title.Place(M, Px(t), ContentW * 0.7f);
                sh.Row.Position2D = new Position2D((int)sh.Row.PositionX, (int)(Px(c) - pad));
                if (sh.Id == "new") forYou.Move(seeAll, seeAll.PositionX + seeAll.Pad, Px(t) - Px(27f));
            }
            if (shown.Contains(shelves["new"])) seeAll.Show(); else seeAll.Hide();
            if (scrolled && !(Act.Focused is IFocusItem f && Mine(f))) Scroll(0);
        }

        /// <summary>A slot's title baseline and cards' top (design px).</summary>
        (float title, float cards) SlotY(int k) =>
            shown.Count <= 1 ? (RowTitle, RowCards) : (Row1Title + k * RowPitch, Row1Cards + k * RowPitch);

        /// <summary>Up from a row: the row above, else ▷ (else the chosen section).</summary>
        bool Up(Shelf sh)
        {
            int k = shown.IndexOf(sh);
            if (k > 0) return shown[k - 1].Row.FocusCurrent();
            return play.Visibility && RequestFocus(play) || RequestFocus(ChosenPill());
        }

        /// <summary>Down from a row: the row below (none: stay).</summary>
        bool Down(Shelf sh)
        {
            int k = shown.IndexOf(sh);
            return k + 1 < shown.Count && shown[k + 1].Row.FocusCurrent() || k + 1 >= shown.Count;
        }

        /// <summary>
        /// The layer follows the focus (a5/a6): in the first row or above it rests at the top; in a lower row it scrolls so
        /// that row and up to two above it show from y 190.
        /// </summary>
        public void Follow(IFocusItem item)
        {
            if (item == null || !Media || !forYou.Visibility || !Mine(item)) return;
            var sh = shown.FirstOrDefault(s => s.Row.Owns(item) || item == seeAll && s.Id == "new");
            int k = sh == null ? 0 : shown.IndexOf(sh);
            if (k <= 0) { Scroll(0); return; }
            Scroll((int)Px(SlotY(Math.Max(0, k - 2)).title - ScrolledTitle));
        }

        /// <summary>Scrolls the layer to [y]; scrolled, the title, the switch and the tabs give way to the place beside „‹ Zurück“.</summary>
        void Scroll(int y)
        {
            forYou.To(y, IsShown);
            bool now = y > 0;
            if (now == scrolled) return;
            scrolled = now;
            place.Set(now ? "·   " + T("path", head.title.Shown, T("tab.for_you")) : "");
            foreach (View v in new View[] { head.title, head.subtitle }.Concat(switchPills)) { if (now) v.Hide(); else v.Show(); }
            if (Media) tabGroup.Show(!now);
            if (now) place.Show(); else place.Hide();
        }

        /// <summary>Back from a lower row (scrolled): up to the section switch first (owner 2026-11-25: „Zurück führt zuerst nach oben“).</summary>
        public override bool Dismiss()
        {
            if (!scrolled) return false;
            foreach (var sh in shown) sh.Row.ToStart();
            Scroll(0);
            RequestFocus(ChosenPill());
            return true;
        }

        bool Mine(IFocusItem item)
        {
            for (var v = item.View; v != null; v = v.GetParent() as View) if (v == forYou) return true;
            return false;
        }

        /// <summary>The second line of a card to continue: „noch 42 Min.“ (a movie), „S2 · F4 · Die verlorene Stadt“ (an episode).</summary>
        static string ContinueLine(MediaItem item) => item.Kind == MediaKind.Episode ? MediaText.EpisodeLine(item) : MediaText.Left(item);

        /// <summary>A card's options; a change shows at once (the library asked again).</summary>
        void Options(MediaCard c, WatchPages.Context context)
        {
            if (c.Payload is MediaItem it) WatchPages.Options(Host, c, it, context, Load);
        }

        void PlayHero()
        {
            var h = hero;
            if (h == null) return;
            if (h.Kind != MediaKind.Series) { Act.PlayMedia(h.Id, play); return; }
            // A series plays its next episode, unless the person left or the hero changed while it was asked.
            MediaRepo.NextUp(h.Id, ep => { if (IsShown && hero == h) Act.PlayMedia((ep ?? h).Id, play); });
        }

        /// <summary>The Alle overview of Filme or Serien (the API's navigate with a view); false in the other sections.</summary>
        public bool OpenAll()
        {
            if (!Media) return false;
            OpenTab(1);
            return true;
        }

        /// <summary>Für dich stays here; Alle, Genres, Studios / Sender and Liste are views of their own (21/22 and 01–05, 23/24, f5, 19).</summary>
        void OpenTab(int i)
        {
            if (i == 0 || !Media) return;
            if (i == 3) { StudioPages.OpenStudios(Host, Kind); return; }
            if (i == 2)
            {
                var g = Host.Page(() => new GenresPage(Host));
                g.Show(Kind);
                Host.Push(g);
                return;
            }
            var p = Host.Page(() => new OverviewPage(Host));
            if (i == 1) p.ShowAll(Kind); else p.ShowList(Kind);
            Host.Push(p);
        }

        // ---- Apps -------------------------------------------------------------------------------------------------------

        void LoadApps()
        {
            if (appsGrid == null)
            {
                appsBox.Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW, text: T("apps.row"));
                // App banners (16:9) five a row like the design's cards, rows 24 px apart.
                appsGrid = new CoverGrid<AppCard>(appsBox, Th, Px(350f), (ContentW - 4 * Th.CardGap) / 5 * 9 / 16, Px(24f), () => new AppCard(Th), (c, i) =>
                {
                    var e = i < apps.Count ? apps[i] : null;
                    c.Entry = e;
                    c.Ok = () => { if (e != null) Act.Launch(e.Id, c); };
                });
            }
            var grid = appsGrid.Grid;
            Apps.All(all =>
            {
                if (!HasBody()) return;
                apps = all;
                grid.SetCount(all.Count);
                grid.Rebind();
            });
        }

        // ---- Live-TV ----------------------------------------------------------------------------------------------------

        /// <summary>
        /// Live-TV: with a live TV plugin (Swisscom TV's app) the programme guide (<see cref="LiveSection"/>, the live sources
        /// as its first rows); without one, Tizen's sources of category live (the TV box on an input) as device cards in
        /// their colour, three a row like Spielen's Quellen (29), and a line on what happens; OK switches the TV to the source
        /// like a console (the HDMI view while it does; Samsung's Anynet+/HDMI-CEC wakes the box).
        /// </summary>
        void LoadLive()
        {
            bool guided = Guided;
            liveBox.Show(Section == "live" && !guided);
            if (guided)
            {
                var l = Live();
                l.Show(Section == "live");
                if (IsShown) l.Start(); else l.Prefetch();
                return;
            }
            if (live != null) { live.Stop(); live.Hide(); }
            if (liveGrid == null)
            {
                liveBox.Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW, text: T("live.sources"));
                float cellW = (ContentW - 2 * Th.CardGap) / 3;
                int pad = Basics.RimPad(Th);
                liveGrid = new RecyclingGrid<DeviceCard>(3, cellW, Px(200f), Th.CardGap, Px(224f), () =>
                {
                    var c = new DeviceCard(Th);
                    c.Ok = () => { if (c.Console != null) PlayPages.StartConsole(Host, c.Console); };
                    return c;
                }, (c, i) => c.Console = i < liveSources.Count ? liveSources[i] : null);
                liveBox.Put(liveGrid, M - pad, Px(350f) - pad, ContentW + 2 * pad, Px(200f) + 2 * pad);
                liveBox.Text(Th.Body, Th.Muted, 400, M, Px(620f), ContentW, maxLines: 2, text: T("watch.live.source_hint"));
            }
            var list = GamesRepo.LiveSources();
            bool same = liveSources.Select(c => c.Id).SequenceEqual(list.Select(c => c.Id));
            liveSources = list;
            liveGrid.SetCount(list.Count, keepFocus: same);
            liveGrid.Rebind();
        }

        LiveSection Live()
        {
            if (live != null) return live;
            // From under the switch to the content's bottom line (the guide shows whole rows above it).
            float top = Px(250f);
            int w = (int)(Th.CanvasW * Th.Scale), h = (int)(Px(Basics.ContentBottom) - top);
            live = Put(new LiveSection(this, w, h), 0, top, w, h);
            live.Show(Section == "live");
            return live;
        }
    }

    /// <summary>
    /// Live-TV in the library: Navi's programme guide (<see cref="GuideView"/>, unchanged layout and performance) in
    /// the design's colours, driven by the <see cref="GuideController"/> (what runs at most every 5 minutes,
    /// more hours as the focus moves right, nothing while it is hidden or idle; the plugin resolved at every show). Tizen:
    /// the live sources lead as rows of their own (OK switches the TV like a console); OK on a later broadcast opens its
    /// page in the operator's app where it has one (Swisscom TV's), else it is announced.
    /// </summary>
    sealed class LiveSection : FixedLayer
    {
        public readonly GuideView Guide;
        readonly GuideController live;
        /// <summary>Tizen: the lineup could not be read: said where the guide would be.</summary>
        readonly BaselineText failed;

        public LiveSection(StackPage page, int w, int h)
        {
            var act = page.Host.Main;
            var th = page.Host.Th;
            Size2D = new Size2D(w, h);
            Guide = new GuideView(WatchPages.GuidePalette(th));
            Add(Guide);
            Guide.Resize(w, h);
            failed = Text(th.BodyLarge, th.Muted, 400, th.Margin, th.Px(110f), w - 2 * th.Margin, maxLines: 2);
            live = new GuideController(120, 60, new Listener(this));
            Guide.OnPlay = c =>
            {
                var src = live.SourceOf(c);
                if (src != null) PlayPages.StartConsole(page.Host, src);
                else act.PlayChannel(c, Guide);
            };
            Guide.OnLater = (c, p) =>
            {
                if (LiveTvRepo.Plugin()?.OpensLater == true) act.PlayChannel(c, Guide, p);
                else act.Say(T("watch.guide.later", p.Title, TimeText.Clock(p.Start)), 5);
            };
            Guide.OnMoved = () => { act.Current?.Moved(); Sounds.Play("tick"); };
            Guide.OnNeedMore = to => live.More(to);
            Guide.EmptyText = T("watch.guide.loading");
        }

        /// <summary>It shows: the rows on screen still waiting for a calm frame at once (Tizen), then the data and the minute tick.</summary>
        public void Start()
        {
            Guide.Shown();
            live.Start();
        }

        public void Stop() => live.Stop();

        /// <summary>Tizen: built ahead while hidden, the lineup and the hours without the minute tick (<see cref="GuideController.Prefetch"/>).</summary>
        public void Prefetch() => live.Prefetch();

        /// <summary>The controller's answers into the guide (a late logo after the page went is dropped).</summary>
        sealed class Listener : GuideController.Listener
        {
            readonly LiveSection section;
            GuideView guide => section.Guide;
            BaselineText failed => section.failed;

            public Listener(LiveSection section) { this.section = section; }

            public override void OnChannels(IReadOnlyList<TvChannel> list)
            {
                if (!guide.HasBody()) return;
                if (list.Count > 0) failed.Set("");
                guide.SetChannels(list, section.live.Leading);
            }

            public override void OnFailed()
            {
                if (!guide.HasBody()) return;
                var name = (PluginRegistry.LiveTv() as IPlugin)?.Name ?? T("watch.live_tv");
                failed.Set(T("status.unreachable", name) + " " + T("status.unreachable_text"));
            }

            public override void OnLogo(string id, string file) { if (guide.HasBody()) guide.SetLogo(id, file); }

            public override void OnGuide(long from, long to, long max, IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> programs)
            {
                if (!guide.HasBody()) return;
                guide.EmptyText = T("watch.guide.no_info");
                guide.SetGuide(from, to, max, programs);
            }

            public override void OnMinute() { if (guide.HasBody()) guide.Tick(); }
        }
    }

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
            backItem = Back();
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

    /// <summary>
    /// A series' seasons and episodes (12, 58, 59; owner 2026-11-29, draft b): season pills with their unwatched episodes
    /// („Staffel 2  2 ungesehen“, a watched one ✓; more scroll sideways; a long OK marks the whole season after a question);
    /// left the focused episode (picture with its bar, „Staffel 2 · Folge 4 · noch 12 Min.“, title, overview, ▷ and „✓
    /// Gesehen“ for that episode), right the episode list (a <see cref="RecyclingGrid{C}"/> of one column) with ✓ on watched
    /// thumbnails and the bar and „noch 12 Min.“ on a started one. The focus starts on the episode to continue (or the one
    /// asked for).
    ///
    /// Tizen: the panel follows the focused episode one tick after the key (<see cref="ShowLater"/>): its three texts and
    /// the picture are more than S3's budget for a key's frame (two label layouts), and keys in a row show only the last.
    /// </summary>
    sealed class EpisodesPage : StackPage
    {
        /// <summary>How long after a key the panel shows the focused episode (one binder tick).</summary>
        const int PanelDelayMs = 40;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        /// <summary>The season pills (render.py: 52 high at y 250, 20 apart; b: as wide as their texts); more than fit scroll sideways.</summary>
        readonly PillStrip seasonRow;
        readonly MediaCard picture;
        readonly ImageView pictureTrack, pictureBar;
        readonly BaselineText meta, title, overview;
        readonly TextButton play;
        /// <summary>b (owner): the shown episode's watched state, short and beside ▷ („✓ Gesehen“ / „Ungesehen“).</summary>
        readonly TextButton seen;
        readonly RecyclingGrid<ListRow> list;
        readonly LoadingBlock loading;
        readonly StatusBlock status;
        /// <summary>The series' first answer came (episodes or a failure): no loading view any more.</summary>
        bool settled;
        MediaItem series;
        IReadOnlyList<Season> seasons = new Season[0];
        int season;
        IReadOnlyList<MediaItem> episodes = new MediaItem[0];
        int req;
        string seriesArt;
        /// <summary><see cref="MediaRepo.Changes"/> when the episodes were asked (back from playback or a mark: progress, ✓ again).</summary>
        int askedChanges;
        IDisposable panelLater;

        public EpisodesPage(IStackHost host) : base(host)
        {
            backItem = Back();
            head = Heading("", T("episodes.subtitle"));
            meta = Text(Th.Body, Th.Muted, 400, M, Px(690f), Px(570f));
            title = Text(Th.DisplaySmall, Th.Ink, 700, M, Px(742f), Px(570f));
            overview = Text(Th.Body, Th.Ink, 400, M, Px(790f), Px(570f), maxLines: 2);
            int rp = Basics.SeamPad(Th);
            seasonRow = new PillStrip(Th, Px(52f), Px(20f), () =>
            {
                var p = new SeasonPill(Th);
                p.Ok = () => { if (p.Payload is int i) LoadSeason(i, null); };
                p.LongOk = () => { if (p.Payload is int i && i < seasons.Count) WatchPages.ConfirmSeason(Host, p, seasons[i], SeriesName(), Refresh); };
                p.Keys = k => k == "Down" && (list.FocusCurrent() || RequestFocus(play));
                return p;
            }, (p, i) =>
            {
                p.Payload = i;
                if (i < seasons.Count) p.Bind(seasons[i]);
                p.Chosen = i == season;
            });
            Put(seasonRow, M - rp, Px(250f) - rp, ContentW + 2 * rp, Px(52f) + 2 * rp);
            picture = new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.CoverRadius };
            Item(picture, M, Px(335f), Px(570f), Px(300f));
            // The focused episode's bar on its picture (the drafts: 24 px in, 22 above the bottom, 6 px).
            pictureTrack = Put(Basics.NinePatch(Basics.Bar(6)), M + Px(24f), Px(335f + 300f - 22f), Px(570f - 48f), Px(6f));
            pictureBar = Put(Basics.NinePatch(Basics.Bar(6)), M + Px(24f), Px(335f + 300f - 22f), Px(6f), Px(6f));
            Basics.Tint(pictureTrack, Th.Calm);
            pictureTrack.Hide();
            pictureBar.Hide();
            play = Item(new TextButton(Th, "", primary: true, play: true), M, Px(865f), Px(200f), Th.ButtonHeight);
            seen = Item(new TextButton(Th, "", primary: false, lineIcon: "check"), M + Px(220f), Px(865f), Px(200f), Th.ButtonHeight);
            float listX = M + Px(646f), w = Right - listX;
            int pad = Basics.RimPad(Th);
            list = new RecyclingGrid<ListRow>(1, w, Px(94f), 0f, Px(112f), () =>
            {
                var c = new ListRow(Th, Th.Calm, Th.Body, Px(150f), valueRight: true);
                Row(c);
                return c;
            }, BindRow);
            Put(list, listX - pad, Px(335f) - pad, w + 2 * pad, Basics.RowsHeight(Th, Px(335f), Px(94f), Px(112f)));
            list.OnFocusIndex = i => ShowLater();
            loading = new LoadingBlock(Th);
            Add(loading);
            loading.Hide();
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
            play.Ok = () => { var ep = At(list.FocusIndex); if (ep != null) Act.PlayMedia(ep.Id, play); };
            seen.Ok = () => { var ep = At(list.FocusIndex); if (ep != null) ToggleSeen(ep); };
            // Explicit paths where the geometry would guess: the list's Up → the chosen season, Left → „Gesehen“; ▷'s and
            // „Gesehen“'s Right → the list (from ▷ first to „Gesehen“).
            play.Keys = k => k == "Up" && FocusSeason();
            seen.Keys = k => k == "Right" && list.FocusCurrent() || k == "Up" && FocusSeason();
        }

        public override string Art => seriesArt;

        protected override IRecycling Content => status.Visibility ? null : list;

        public override IFocusItem DefaultFocus() =>
            (status.Visibility ? status.Primary : null) ?? (list.Ready() ? list.CellFor(list.FocusIndex) : null) ?? (play.Visibility ? play : (IFocusItem)backItem);

        /// <summary>The seasons, the episode's panel and the list (hidden while the loading or the status view shows).</summary>
        View[] Body => new View[] { seasonRow, picture, meta, title, overview, list };

        /// <summary>The focused episode's picture comes back with the rows.</summary>
        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            if (episodes.Count > 0) Show(list.FocusIndex);
        }

        MediaItem At(int i) => i >= 0 && i < episodes.Count ? episodes[i] : null;

        bool FocusSeason() => seasons.Count > 0 && seasonRow.FocusCurrent(season);

        /// <summary>Back from the episodes goes to the chosen season.</summary>
        protected override IFocusItem Chooser() => seasons.Count == 0 ? null : seasonRow.CellFor(season);

        /// <summary>Back from playback or a mark elsewhere: the seasons and episodes again (progress, ✓), the focus where it was.</summary>
        public override void OnShown()
        {
            if (series != null && askedChanges != MediaRepo.Changes) Refresh();
        }

        public override void OnHidden()
        {
            panelLater?.Dispose();
            panelLater = null;
        }

        string SeriesName() => series == null ? "" : series.SeriesName ?? series.Title;

        /// <summary>
        /// [s]: a series, or an episode of it; [focus]: the episode to show first, else the season [seasonNumber] (its first
        /// episode not watched), else the episode to continue.
        /// </summary>
        public void Bind(MediaItem s, MediaItem focus = null, int seasonNumber = 0)
        {
            series = s;
            head.title.Set(s.SeriesName ?? s.Title);
            seriesArt = PageKit.ArtOf(Th, s.Image(ImageKind.Backdrop, 1280));
            episodes = new MediaItem[0];
            list.SetCount(0, keepFocus: false);
            ClearPanel();
            ShowBody();
            settled = false;
            Load(focus?.Id, focus?.SeasonNumber ?? seasonNumber);
        }

        /// <summary>The counts and marks again after a change (a mark here or elsewhere), the same season and episode in focus.</summary>
        void Refresh()
        {
            if (series == null || !HasBody()) return;
            var shown = At(list.FocusIndex);
            Load(shown?.Id, season < seasons.Count ? seasons[season].Number : 0, keepFocus: true);
        }

        /// <summary>The seasons, then [episodeId]'s season ([seasonNumber]) or the next episode's, then its episodes.</summary>
        void Load(string episodeId, int seasonNumber, bool keepFocus = false)
        {
            var s = series;
            if (s == null) return;
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            var sid = s.SeriesId ?? s.Id;
            LoadingLater(r);
            MediaRepo.Seasons(sid, found =>
            {
                if (r != req || !HasBody()) return;
                // The library did not answer (20): say why and offer to try again (ux review 2026-11-28: an empty page before).
                if (found == null) { Failed(() => Load(episodeId, seasonNumber, keepFocus)); return; }
                seasons = found;
                seasonRow.SetCount(seasons.Count, keepFocus: keepFocus);
                if (episodeId != null || seasonNumber > 0)
                {
                    int i = 0;
                    for (int j = 0; j < seasons.Count; j++) if (seasons[j].Number == seasonNumber) { i = j; break; }
                    LoadSeason(i, episodeId, keepFocus);
                    return;
                }
                MediaRepo.NextUp(sid, next =>
                {
                    if (r != req || !HasBody()) return;
                    int i = 0;
                    for (int j = 0; j < seasons.Count; j++) if (seasons[j].Number == next?.SeasonNumber) { i = j; break; }
                    LoadSeason(i, next?.Id);
                });
            });
        }

        void LoadSeason(int i, string focusId, bool keepFocus = false)
        {
            season = i;
            seasonRow.Rebind();
            var s = i < seasons.Count ? seasons[i] : null;
            if (series == null) return;
            var sid = series.SeriesId ?? series.Id;
            int r = req;
            MediaRepo.Episodes(sid, s?.Id, eps =>
            {
                if (r != req || season != i || !HasBody()) return;
                if (eps == null) { episodes = new MediaItem[0]; list.SetCount(0, keepFocus: false); Failed(() => LoadSeason(i, focusId, keepFocus)); return; }
                settled = true;
                ShowBody();
                episodes = eps;
                int at = -1;
                for (int j = 0; j < episodes.Count; j++) if (episodes[j].Id == focusId) { at = j; break; }
                if (at < 0) for (int j = 0; j < episodes.Count; j++) if (!episodes[j].Played) { at = j; break; }
                if (at < 0) at = 0;
                list.SetCount(episodes.Count, keepFocus: false);
                list.Rebind();
                Show(at);
                Ui.Post(() =>
                {
                    // Popped or covered meanwhile: no focus into a hidden view.
                    if (!IsShown) return;
                    var f = Act.Focused;
                    // A mark from the panel or a season: the focus stays where it is, the list on the same episode.
                    if (keepFocus && f != null && !list.Owns(f) && f.View.HasBody() && Ui.VisibleChain(f.View)) { list.MoveTo(at); return; }
                    // On first showing (or when the focus was in the old list, or not placed yet) the episode to continue takes it.
                    if (focusId != null || f == null || list.Owns(f) || !f.View.HasBody() || !Ui.VisibleChain(f.View) || Unchosen()) list.FocusCurrent(at);
                    else list.MoveTo(at);
                });
            });
        }

        /// <summary>The first answer takes a moment: the design's loading view (43) instead of an empty page (Android's; a cached one comes before).</summary>
        void LoadingLater(int r) => MainTimer.After(150, () =>
        {
            if (r != req || settled || !HasBody()) return;
            loading.Bind(T("loading.hero"));
            foreach (var v in Body) v.Hide();
            loading.Show();
        });

        /// <summary>The library did not answer (20): the reason and „Erneut versuchen“ ([retry]) instead of an empty series.</summary>
        void Failed(Action retry)
        {
            settled = true;
            ClearPanel();
            status.Bind(T("error.hero"), T("status.unreachable", MediaRepo.Status()?.Name ?? ""),
                MediaRepo.LastError ?? T("status.unreachable_text"), T("action.retry"), retry);
            foreach (var v in Body) v.Hide();
            loading.Hide();
            status.Show();
            if (IsShown) Ui.Post(() => { if (IsShown && Unchosen()) RequestFocus(status.Primary); });
        }

        /// <summary>The page's own views, no loading or status view (an answer came: the episode to continue takes the focus).</summary>
        void ShowBody()
        {
            if (!loading.Visibility && !status.Visibility) return;
            loading.Hide();
            status.Hide();
            foreach (var v in Body) v.Show();
        }

        void ClearPanel()
        {
            meta.Set("");
            title.Set("");
            overview.Set("");
            picture.Image = null;
            play.Hide();
            seen.Hide();
            pictureTrack.Hide();
            pictureBar.Hide();
        }

        /// <summary>The panel shows the focused episode a tick after the key (see the class).</summary>
        void ShowLater()
        {
            panelLater?.Dispose();
            panelLater = MainTimer.After(PanelDelayMs, () =>
            {
                panelLater = null;
                if (HasBody() && episodes.Count > 0) Show(list.FocusIndex);
            });
        }

        /// <summary>The panel on the left shows episode [i] (focused, or the one to continue).</summary>
        void Show(int i)
        {
            var ep = At(i);
            if (ep == null) { ClearPanel(); return; }
            bool started = WatchPages.Started(ep) && !ep.Played;
            meta.Set(started ? MediaText.Join(MediaText.Episode(ep, minutes: false), MediaText.Left(ep)) : MediaText.Episode(ep));
            title.Set(ep.Name);
            overview.Set(ep.Overview ?? "");
            play.Show();
            play.Label = started ? T("action.resume") : T("action.watch_episode");
            float playW = play.WidthFor();
            Resize(play, playW);
            seen.LineIcon = ep.Played ? "ring" : "check";
            seen.Label = ep.Played ? T("action.unplayed") : T("action.played");
            Resize(seen, seen.WidthFor());
            Move(seen, M + playW + Px(20f), Px(865f));
            seen.Show();
            if (started)
            {
                float w = Px(570f - 48f), h = Px(6f);
                pictureTrack.Show();
                Basics.Frame(pictureBar, M + Px(24f), Px(335f + 300f - 22f), Math.Max(h, w * ep.Progress), h);
                pictureBar.Show();
            }
            else { pictureTrack.Hide(); pictureBar.Hide(); }
            // Tizen: the same episode's picture is not asked again (no placeholder flash, no picture map change).
            if (ReferenceEquals(picture.Payload, ep) && picture.Image != null) return;
            picture.Payload = ep;
            int pw = (int)Px(570f), ph = (int)Px(300f);
            picture.LoadPicture(ep.Image(ImageKind.Backdrop, pw), pw, ph, f => picture.Image = f);
        }

        void BindRow(ListRow c, int i)
        {
            var ep = At(i);
            c.Payload = ep;
            if (ep == null) return;
            int n = ep.EpisodeNumber > 0 ? ep.EpisodeNumber : i + 1;
            bool started = WatchPages.Started(ep) && !ep.Played;
            c.Title = n.ToString("00", CultureInfo.InvariantCulture) + "  ·  " + ep.Name;
            c.ValueStrong = started;
            c.Value = started ? MediaText.Left(ep) : MediaText.Runtime(ep.RuntimeMinutes);
            c.ThumbWatched = ep.Played;
            c.ThumbProgress = started ? ep.Progress : -1f;
            int tw = (int)Px(150f);
            c.LoadPicture(ep.Image(ImageKind.Card, tw), tw, (int)Px(86f), f => c.Image = f);
        }

        /// <summary>A new list row: OK plays its episode, a long OK its options; Left goes to „Gesehen“, Up from the first row to the season.</summary>
        void Row(ListRow c)
        {
            c.Ok = () => { if (c.Payload is MediaItem ep) Act.PlayMedia(ep.Id, c); };
            c.LongOk = () => { if (c.Payload is MediaItem ep) WatchPages.Options(Host, c, ep, WatchPages.Context.None, Refresh); };
            c.Keys = k => k == "Left" && seen.Visibility && RequestFocus(seen) || k == "Up" && list.FocusIndex == 0 && FocusSeason();
        }

        /// <summary>„✓ Gesehen“: the shown episode watched (or not), the counts and marks follow.</summary>
        void ToggleSeen(MediaItem ep) =>
            MediaRepo.SetPlayed(ep.Id, !ep.Played, ok => { if (ok) Refresh(); else Act.Say(T("action.failed"), 4); });
    }

    /// <summary>
    /// An app as a card of the Apps section (Android's AppCard): its icon and name on the calm surface. Tizen's apps have
    /// an icon only, no TV banner, so Android's banner branch is not here.
    /// </summary>
    sealed class AppCard : FocusItem, IHasPictures
    {
        AppEntry entry;
        /// <summary>The app's icon file (<see cref="Apps.Art"/>, asked when the card is bound and sized).</summary>
        string art;
        bool asked;
        readonly ImageView surface, icon;
        readonly BaselineText label;
        string iconShown;

        public AppCard(Theme th) : base(th)
        {
            surface = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(surface, th.Surface);
            icon = AddOver(Basics.Placed(new ImageView()));
            label = AddOver(new BaselineText(th.Body, th.Ink, 600, HorizontalAlignment.Center));
            Arrange();
        }

        public AppEntry Entry
        {
            get => entry;
            set
            {
                if (value == entry && asked) return;
                entry = value;
                art = null;
                asked = false;
                Name = value?.Label ?? "";
                label.Set(value?.Label ?? "");
                if (value != null) AskArt(value);
                Arrange();
            }
        }

        /// <summary>Its picture goes (a trim); the next bind asks for it again.</summary>
        public void DropPictures()
        {
            art = null;
            asked = false;
            Arrange();
        }

        protected override void Sized()
        {
            if (entry != null && !asked) AskArt(entry);
            Arrange();
        }

        void AskArt(AppEntry e)
        {
            if (BoxW <= 0f) return;
            asked = true;
            Apps.Art(e, (int)BoxW, (int)BoxH, a => { if (entry == e) { art = a; Arrange(); } });
        }

        /// <summary>The calm surface, the icon (42 % of the height, 14 % from the top) and the name 16 % above the bottom.</summary>
        void Arrange()
        {
            if (BoxW <= 0f || entry == null) { surface.Hide(); icon.Hide(); label.Hide(); return; }
            Basics.Frame(surface, BoxX, BoxY, BoxW, BoxH);
            surface.Show();
            if (art != null)
            {
                float s = BoxH * 0.42f;
                if (iconShown != art) { iconShown = art; icon.ResourceUrl = art; }
                Basics.Frame(icon, BoxX + BoxW / 2 - s / 2, BoxY + BoxH * 0.14f, s, s);
                icon.Show();
            }
            else icon.Hide();
            label.Place(BoxX + BoxW / 2, BoxY + BoxH - BoxH * 0.16f, BoxW - Th.Px(24f));
            label.Show();
        }
    }

    /// <summary>Android's top-level helpers of Watch.kt: opening a card, the guide's palette, a row of media cards.</summary>
    static class WatchPages
    {
        /// <summary>Where a card's options were asked (d1): its row offers to leave it („Aus Weiterschauen entfernen“ …).</summary>
        public enum Context { None, Continue, NextUp }

        /// <summary>
        /// The options of a media card or row on a long OK (owner 2026-11-29, D1, draft d1; Android's showOptions): Abspielen
        /// (with „ab 39:10“ when it resumes) · Von vorne (when started) · Als gesehen / ungesehen markieren · Merken / Nicht
        /// mehr merken (an episode: its series) · the row's „Aus … entfernen“ · Zur Serie › (an episode) · Details ›. A change
        /// asks the library, then [changed] lets the page show it; a failure is said by the fairy.
        /// </summary>
        public static void Options(IStackHost host, FocusItem from, MediaItem item, Context context, Action changed)
        {
            var act = host.Main;
            var actions = new List<SheetEntry>();
            var links = new List<SheetEntry>();
            bool series = item.Kind == MediaKind.Series, episode = item.Kind == MediaKind.Episode;
            bool resumes = !series && Started(item) && !item.Played;
            void Done(bool ok) { if (ok) changed?.Invoke(); else act.Say(T("action.failed"), 4); }

            actions.Add(new SheetEntry("play", T("action.play"), () => PlayItem(host, item, from, Playback.PlayerScreen.Resume),
                hint: resumes && item.PositionMs > 0 ? T("action.play_from", MediaText.Clock(item.PositionMs)) : null));
            if (resumes) actions.Add(new SheetEntry("start", T("action.from_start"), () => act.PlayMedia(item.Id, from, 0)));
            bool played = item.Played;
            actions.Add(new SheetEntry("check", played ? T("action.mark_unplayed") : T("action.mark_played"),
                () => MediaRepo.SetPlayed(item.Id, !played, Done)));
            // „Merken“ is the person's list of movies and series: on an episode it is its series' (its state comes with the
            // series' details, usually cached; the label follows when they answer).
            var listId = episode ? item.SeriesId : item.Id;
            bool saved = !episode && item.Favorite;
            SheetEntry save = null;
            if (listId != null)
            {
                save = new SheetEntry("bookmark", saved ? T("action.unsave") : T("action.save"), () => MediaRepo.SetFavorite(listId, !saved, Done));
                actions.Add(save);
            }
            if (context == Context.Continue)
                actions.Add(new SheetEntry("remove", T("action.remove_continue"), () => MediaRepo.ResetProgress(item.Id, Done)));
            if (context == Context.NextUp && item.SeriesId != null)
                actions.Add(new SheetEntry("remove", T("action.remove_next_up"), () => MediaRepo.HideNextUp(item.SeriesId, item.Id, Done)));
            if (episode && item.SeriesId != null) links.Add(new SheetEntry(null, T("action.to_series"), () => SeriesDetails(host, item), link: true));
            links.Add(new SheetEntry(null, T("action.details"), () => OpenDetails(host, item), link: true));

            var sheet = host.Options(from, episode ? item.Name : item.Title, OptionsMeta(item), actions, links);
            if (sheet != null && episode && save != null) MediaRepo.Details(listId, d =>
            {
                if (d?.Item == null) return;
                saved = d.Item.Favorite;
                sheet.Relabel(save, saved ? T("action.unsave") : T("action.save"));
            });
        }

        /// <summary>The sheet's line about [item]: „Aurora · Staffel 2, Folge 4 · noch 12 Min.“, „2025 · 2 Std. 36 Min.“, „2023– · 3 Staffeln“.</summary>
        static string OptionsMeta(MediaItem item)
        {
            var left = MediaText.Left(item);
            var time = left.Length > 0 ? left : MediaText.Runtime(item.RuntimeMinutes);
            switch (item.Kind)
            {
                case MediaKind.Episode:
                    return MediaText.Join(item.SeriesName ?? "", item.SeasonNumber > 0 && item.EpisodeNumber > 0
                        ? T("media.episode_long", item.SeasonNumber, item.EpisodeNumber) : "", time);
                case MediaKind.Series: return MediaText.Join(MediaText.Years(item), MediaText.Seasons(item.SeasonCount));
                default: return MediaText.Join(item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "", time);
            }
        }

        /// <summary>
        /// Plays [item]: a movie or an episode itself, a series its next episode (the first when none is next); [startMs] as
        /// the player takes it (the options and the action bar resume without the „Fortsetzen ab …“ question: „Von vorne“
        /// stands beside them).
        /// </summary>
        static void PlayItem(IStackHost host, MediaItem item, FocusItem from, long startMs)
        {
            var act = host.Main;
            if (item.Kind != MediaKind.Series) { act.PlayMedia(item.Id, from, startMs); return; }
            MediaRepo.NextUp(item.Id, ep =>
            {
                if (ep != null) { act.PlayMedia(ep.Id, from, startMs); return; }
                MediaRepo.Episodes(item.Id, null, all => { var f = all?.FirstOrDefault(); if (f != null) act.PlayMedia(f.Id, from, 0); });
            });
        }

        /// <summary>An item's details: a movie's (11), a series' (c1), an episode's place in its series' episodes (12).</summary>
        public static void OpenDetails(IStackHost host, MediaItem item)
        {
            switch (item.Kind)
            {
                case MediaKind.Series: SeriesDetails(host, item); break;
                case MediaKind.Episode: Episodes(host, item, focus: item); break;
                default: Details(host, item); break;
            }
        }

        /// <summary>A card opens: a movie its details, a series its details (owner 2026-11-29, E1), an episode (or anything else) plays.</summary>
        public static void OpenItem(IStackHost host, MediaItem item)
        {
            switch (item.Kind)
            {
                case MediaKind.Movie: Details(host, item); break;
                case MediaKind.Series: SeriesDetails(host, item); break;
                default: host.Main.PlayMedia(item.Id, null); break;
            }
        }

        /// <summary>The series' details (c1) of a series, or of an episode's series, over the stack's top view.</summary>
        public static void SeriesDetails(IStackHost host, MediaItem series)
        {
            var p = host.Page(() => new SeriesDetailsPage(host));
            p.Bind(series);
            host.Push(p);
        }

        /// <summary>[item]'s details over the stack's top view.</summary>
        public static void Details(IStackHost host, MediaItem item)
        {
            var p = host.Page(() => new DetailsPage(host));
            p.Bind(item);
            host.Push(p);
        }

        /// <summary>
        /// [series]' (or an episode's series') seasons and episodes over the stack's top view; [focus] the episode to show
        /// first, else the season [seasonNumber] (its first episode not watched), else the episode to continue.
        /// </summary>
        public static void Episodes(IStackHost host, MediaItem series, MediaItem focus = null, int seasonNumber = 0)
        {
            var p = host.Page(() => new EpisodesPage(host));
            p.Bind(series, focus, seasonNumber);
            host.Push(p);
        }

        /// <summary>
        /// A season's watched state on a long OK (owner 2026-11-29, B3): „Staffel 2 als gesehen markieren?“ (or ungesehen,
        /// when every episode is watched), „Aurora · 5 Folgen“, then the library marks all its episodes ([changed] on success).
        /// </summary>
        public static void ConfirmSeason(IStackHost host, FocusItem from, Season season, string seriesName, Action changed)
        {
            var act = host.Main;
            bool mark = !season.Played;
            var question = mark ? T("season.confirm_played", season.Number) : T("season.confirm_unplayed", season.Number);
            var meta = MediaText.Join(seriesName ?? "", season.EpisodeCount > 0 ? MediaText.Episodes(season.EpisodeCount) : "");
            host.Confirm(from, question, meta, T("action.mark"), () =>
                MediaRepo.SetPlayed(season.Id, mark, ok => { if (ok) changed?.Invoke(); else act.Say(T("action.failed"), 4); }));
        }

        /// <summary>Started and not finished (Android's progress in 0.01..0.95): "Weiterschauen", a card's progress.</summary>
        public static bool Started(MediaItem item) => item.Progress >= 0.01f && item.Progress <= 0.95f;

        /// <summary>
        /// The trailer action of a details bar's row 2 (E4): the library's own trailer plays in Navi's player; else a YouTube
        /// trailer opens in the TV's YouTube app while it is installed and has not refused one (<see cref="YouTubeApp"/>;
        /// Android hands the address to whatever opens it). Neither: no button.
        /// </summary>
        public static List<ActionBar.Action> TrailerActions(IStackHost host, ActionBar bar, IReadOnlyList<MediaItem> local, IReadOnlyList<string> web)
        {
            var outp = new List<ActionBar.Action>();
            var tr = local.FirstOrDefault();
            if (tr != null) outp.Add(new ActionBar.Action("trailer", T("action.trailer"), () => host.Main.PlayMedia(tr.Id, bar.First, 0)));
            else if (YouTubeApp.Ready && WebTrailers.FirstYouTube(web) is string video)
                outp.Add(new ActionBar.Action("trailer", T("action.trailer"), () => YouTubeApp.Play(video)));
            return outp;
        }

        /// <summary>The design's art for page [key] ("watch", "watch.series"), or null.</summary>
        public static string PageArt(Theme th, string key) => th.Pages.TryGetValue(key, out var a) ? a : null;

        /// <summary>
        /// The guide in the design's colours and type scale: calm channel cells and blocks, running ones in the focused rows'
        /// fill, ink text (titles and channel names in the body size, times and the ruler in the caption size) and the now
        /// line (ink at 35 %, its dot on the ruler full) behind the titles; the focus as rim (dark edge + light line) with a
        /// light veil (the focus layer lies over the texts), whole rows only.
        /// </summary>
        public static GuidePalette GuidePalette(Theme th) => new GuidePalette(
            cell: th.Calm, cellFocus: th.Veil, block: th.Calm, blockRunning: th.FocusFill, blockPast: th.Inverse, blockFocus: th.Veil,
            progress: th.Ink, now: th.Ink, nowLine: (th.Ink & 0xFFFFFF) | 0x59000000u, tick: (th.Ink & 0xFFFFFF) | 0x59000000u,
            text: th.Ink, textDim: th.Muted, textFaint: (th.Muted & 0xFFFFFF) | 0x99000000u, focusRim: th.FocusColor,
            focusWidth: th.FocusWidth, focusOuter: th.FocusOuter, edge: (int)th.Margin, titleSize: th.Body, lineSize: th.Caption,
            focusRoom: Basics.RimPad(th) + 1);

        /// <summary>
        /// A row of media cards on [page] (render.py library: five 16:10 cards from y [top], default 735; more scroll
        /// sideways): a <see cref="RecyclingRow{C}"/> over [items], each card with its title, [line] under it, the progress of
        /// a started title, the ✓ of a watched one and its picture. [barRoom]: the row's texts stay clear of the bars
        /// (a1/a2); [options] a long OK's options (d1); [keys] explicit focus paths of every card.
        /// </summary>
        public static RecyclingRow<MediaCard> MediaRow(StackPage page, FixedLayer layer, Func<IReadOnlyList<MediaItem>> items, Action<MediaCard> click,
            float top = -1f, bool barRoom = false, Func<MediaItem, string> line = null, Action<MediaCard> options = null, Func<string, bool> keys = null,
            Func<MediaItem, string> name = null, Action<MediaCard> setup = null)
        {
            var th = page.Host.Th;
            float m = th.Margin, contentW = th.CanvasW * th.Scale - 2 * m;
            float w = (contentW - 4 * th.CardGap) / 5, h = th.Px(200f);
            int pad = Basics.RimPad(th);
            var cards = new RecyclingRow<MediaCard>(w, h, th.CardGap, () =>
            {
                var c = new MediaCard(th, row: true) { BarRoom = barRoom };
                c.Ok = () => click(c);
                if (options != null) c.LongOk = () => options(c);
                if (keys != null) c.Keys = keys;
                setup?.Invoke(c);
                return c;
            }, (c, i) =>
            {
                var list = items();
                var item = i < list.Count ? list[i] : null;
                c.Payload = item;
                if (item == null) return;
                c.Title = name?.Invoke(item) ?? item.SeriesName ?? item.Title;
                c.Subtitle = line?.Invoke(item) ?? "";
                c.Progress = Started(item) && !item.Played && item.Kind != MediaKind.Series ? item.Progress : -1f;
                c.Watched = item.Played;
                c.LoadPicture(item.Image(ImageKind.Card, (int)w), (int)w, (int)h, f => c.Image = f);
            });
            layer.Put(cards, m - pad, (top < 0 ? th.Px(735f) : top) - pad, contentW + 2 * pad, h + 2 * pad);
            return cards;
        }
    }
}
