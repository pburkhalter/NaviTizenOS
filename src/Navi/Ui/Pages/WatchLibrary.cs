using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi.Pages
{
    /// <summary>
    /// The library: section switch, tabs, and the chosen section's content (Für dich, Live-TV's guide or sources). Apps left
    /// Ansehen for a page of their own (owner 2026-12-04, Android 1f2ae65: <c>AppsScreen</c>).
    /// </summary>
    sealed class LibraryPage : StackPage
    {
        /// <summary>The sections in the design's order that exist now (<see cref="Available"/>); the switch is rebuilt when they change.</summary>
        List<string> sections = Available();
        public string Section { get; private set; }
        MediaKind Kind => Section == "series" ? MediaKind.Series : MediaKind.Movie;
        bool Media => Section == "movies" || Section == "series";
        /// <summary>In a path the library is its section („Serien“), not Ansehen (Android's LibraryPage.crumb).</summary>
        public override string Crumb => Section == null ? null : Nav.Get(Section)?.Title();

        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly List<ChoicePill> switchPills = new List<ChoicePill>();
        readonly TabGroup tabGroup;
        readonly IReadOnlyList<ChoicePill> tabs;
        /// <summary>Anfragen's tabs (H2): Entdecken · Meine Anfragen, where Filme and Serien have theirs.</summary>
        readonly TabGroup rqTabs;
        /// <summary>Anfragen's content (built ahead while the request service is ready, else when it is first chosen).</summary>
        RequestsSection requests;
        List<IGrowable> requestPools;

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
            Section = sections.FirstOrDefault() ?? Fallback;
            backItem = this.Back();
            head = Heading("", "", subBase: 215f);
            BuildSwitch();
            // Tabs at the right end, in their capsule up to the content edge.
            tabGroup = this.TabGroup(new[] { T("tab.for_you"), T("tab.all"), T("tab.genres"), T("tab.studios"), T("tab.list") });
            tabs = tabGroup.Pills;
            for (int i = 0; i < tabs.Count; i++)
            {
                int at = i;
                tabs[i].Ok = () => OpenTab(at);
                tabs[i].Keys = k => k == "Down" && Down();
            }
            tabs[0].Chosen = true;
            rqTabs = this.TabGroup(new[] { T("requests.tab.discover"), T("requests.tab.mine") });
            for (int i = 0; i < rqTabs.Pills.Count; i++)
            {
                int at = i;
                rqTabs.Pills[i].Ok = () => RequestTab(at);
                rqTabs.Pills[i].Keys = k => k == "Down" && Down();
            }
            rqTabs.Pills[0].Chosen = true;
            rqTabs.Show(false);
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
                // A design's own details or episodes (IStackHost.OpenItem/OpenEpisodes: none in Klar) come first.
                if (h.Kind == MediaKind.Movie) { if (!Host.OpenItem(h)) WatchPages.Details(Host, h); }
                else if (!Host.OpenEpisodes(heroSeries ?? h)) WatchPages.Episodes(Host, heroSeries ?? h);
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
            Add(liveBox);
            // Texts and visibility only; the data is asked when the page is prepared or shown (the stack shows its art then).
            Select(Section, force: true, load: false);
            built = true;
        }

        public override string Art => Media ? heroArt ?? WatchPages.PageArt(Th, Section == "series" ? "watch.series" : "watch") : WatchPages.PageArt(Th, "watch");

        /// <summary>Without any section (no library, no live TV): Filme's, which says what is missing.</summary>
        const string Fallback = "movies";

        /// <summary>The section's cards (Für dich's first row, the live sources): their current one is the first focus (design 01: focus_index 0).</summary>
        protected override IRecycling Content
        {
            get
            {
                if (status.Visibility) return null;
                if (Media) return forYou.Visibility ? FirstRow() : null;
                return Section == "live" && !Guided ? liveGrid : (IRecycling)null;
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
            if (Section == "requests" && requests?.First() is IFocusItem rf) return rf;
            return ChosenPill() ?? (IFocusItem)backItem;
        }

        /// <summary>The shown section's pill of the switch.</summary>
        ChoicePill ChosenPill() => switchPills.FirstOrDefault(p => p.Chosen) ?? switchPills.FirstOrDefault();

        /// <summary>Back from the content goes to the section switch (owner: „bis wir beim Chooser für Filme, Serien … sind“).</summary>
        protected override IFocusItem Chooser() => ChosenPill();

        /// <summary>Down from the header's tools: the chosen tab under them (Für dich), else (no tabs) the chosen section.</summary>
        public override IFocusItem HeaderDown() =>
            tabs.Concat(rqTabs.Pills).FirstOrDefault(t => t.Chosen && t.Visibility) ?? (IFocusItem)ChosenPill();

        /// <summary>Down from the section switch or a tab: ▷ of the hero, else the section's content.</summary>
        bool Down()
        {
            if (status.Visibility) return RequestFocus(status.Primary);
            if (Media && forYou.Visibility) return play.Visibility && RequestFocus(play) || FirstRow() is RecyclingRow<MediaCard> r && r.FocusCurrent();
            if (Section == "live" && Guided) return live != null && RequestFocus(live.Guide);
            if (Section == "live") return liveGrid != null && liveGrid.Count > 0 && liveGrid.FocusCurrent();
            if (Section == "requests") return requests != null && requests.FocusFirst();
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
            if (!sections.Contains(Section)) Select(sections.FirstOrDefault() ?? Fallback, force: true);
            if (focused && IsShown) RequestFocus(ChosenPill());
        }

        /// <summary>Shows [s] (a section key; null = the first one, the Für dich of Filme).</summary>
        public void ShowSection(string s)
        {
            // Tizen: a section that came meanwhile (a live source set up while Ansehen was hidden) is there before it is asked for.
            SyncSections();
            var k = s != null && sections.Contains(s) ? s : sections.FirstOrDefault() ?? Fallback;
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
            rqTabs.Show(k == "requests");
            requests?.Rest();
            if (k == "requests")
            {
                var r = Requests();
                if (RequestsSection.NextTab >= 0) { r.ShowTab(RequestsSection.NextTab); RequestsSection.NextTab = -1; }
                for (int j = 0; j < rqTabs.Pills.Count; j++) rqTabs.Pills[j].Chosen = j == r.Tab;
                head.subtitle.Set(RequestsSubtitle(r.Tab));
                r.Show();
            }
            else requests?.Hide();
            tabGroup.Relabel(3, k == "series" ? T("tab.networks") : T("tab.studios"));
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
                case "live": LoadLive(); break;
                case "requests": Requests().Load(force: Requests().Tab == RequestsSection.Mine); break;
            }
            // Tizen: the guide built ahead in a calm frame on another section too (its row slots fill in idle time, the lineup
            // and hours come once), so Live-TV's first opening shows at once; its minute tick runs only while it shows.
            if (Section != "live" && Guided && live == null && !liveAhead)
            {
                liveAhead = true;
                // Two calm steps: the section with its guide, then the lineup's request (the TV's /diag of 2026-12-05: one
                // step of 114 ms for both).
                bool made = false;
                Ui.Later(() =>
                {
                    if (!made)
                    {
                        made = true;
                        if (live != null || !HasBody() || !Guided) { liveAhead = false; return false; }
                        Live();
                        return true;
                    }
                    liveAhead = false;
                    if (live != null && HasBody()) live.Prefetch();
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
            if (Section == "requests") { if (loaded) requests?.Refresh(); else Load(); return; }
            if (!loaded || unchecked(Environment.TickCount - loadedAt) > 60_000 || Media && hero == null || loadedChanges != MediaRepo.Changes) Load();
        }

        /// <summary>The library changed while this view is on top (the player's stop came after Navi was back): as when shown again.</summary>
        public override void LibraryChanged() => Refresh();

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
            heroArt = ClearKit.ArtOf(Th, (fy.Series ?? h)?.Image(ImageKind.Backdrop, 1280));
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
            forYou.Refade();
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
            if (Section == "requests") { requests?.Follow(item); return; }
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
            if (Section == "requests" && requests != null && requests.BackToTop())
            {
                RequestFocus(ChosenPill());
                return true;
            }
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
            // A design's own overview of every title (IStackHost.OpenAll: none in Klar) comes first.
            if (i == 1 && Host.OpenAll(Kind)) return;
            var p = Host.Page(() => new OverviewPage(Host));
            if (i == 1) p.ShowAll(Kind); else p.ShowList(Kind);
            Host.Push(p);
        }

        // ---- Anfragen (H2) ------------------------------------------------------------------------------------------------

        /// <summary>The section's content, made when first needed (built ahead: <see cref="GrowAhead"/>).</summary>
        RequestsSection Requests()
        {
            if (requests != null) return requests;
            requests = new RequestsSection(this);
            Add(requests);
            requests.OnUp = () => rqTabs.Pills.FirstOrDefault(p => p.Chosen) is ChoicePill p && RequestFocus(p);
            requests.Show(Section == "requests");
            requests.OnScrolled = HeadAway;
            return requests;
        }

        /// <summary>
        /// Tizen, built ahead while the request service is ready: the section (its rows' cards waiting in their pools), then
        /// a card of its pools a step, then its rows of Meine Anfragen; false when all are there.
        /// </summary>
        public override bool GrowAhead()
        {
            if (GrowLive()) return true;
            if (!RequestsRepo.Ready()) return false;
            if (requests == null)
            {
                Basics.BuildingAhead(() => Requests(), out requestPools);
                return true;
            }
            while (requestPools != null && requestPools.Count > 0)
            {
                if (requestPools[0].Grow()) return true;
                requestPools.RemoveAt(0);
            }
            return requests.Grow();
        }

        /// <summary>Entdecken (0) or Meine Anfragen (1); Meine Anfragen is asked anew each time it opens.</summary>
        void RequestTab(int i)
        {
            var r = Requests();
            for (int j = 0; j < rqTabs.Pills.Count; j++) rqTabs.Pills[j].Chosen = j == i;
            if (r.Tab == i) return;
            r.ShowTab(i);
            head.subtitle.Set(RequestsSubtitle(i));
            r.Load(force: i == RequestsSection.Mine);
        }

        static string RequestsSubtitle(int tab) => tab == RequestsSection.Mine ? T("requests.mine.subtitle") : "";

        /// <summary>Entdecken scrolled (a lower row has the focus): the title, the switch and the tabs give way to the place beside „‹ Zurück“.</summary>
        void HeadAway(bool now)
        {
            place.Set(now ? "·   " + T("path", head.title.Shown, T("requests.tab.discover")) : "");
            foreach (View v in new View[] { head.title, head.subtitle }.Concat(switchPills)) { if (now) v.Hide(); else v.Show(); }
            rqTabs.Show(!now && Section == "requests");
            if (now) place.Show(); else place.Hide();
        }

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            requests?.ReloadPictures();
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
            MakeLiveGrid();
            var list = GamesRepo.LiveSources();
            bool same = liveSources.Select(c => c.Id).SequenceEqual(list.Select(c => c.Id));
            liveSources = list;
            liveGrid.SetCount(list.Count, keepFocus: same);
            liveGrid.Rebind();
        }

        /// <summary>The live sources' pools (built ahead), grown a card a step.</summary>
        List<IGrowable> livePools;

        /// <summary>
        /// Tizen, built ahead while Live-TV is a section without a guide: its cards' grid (waiting with its pool), then a
        /// card a step, so its first opening only binds; false when there is nothing (more) to make.
        /// </summary>
        bool GrowLive()
        {
            if (liveGrid == null)
            {
                if (!sections.Contains("live") || Guided) return false;
                Basics.BuildingAhead(() => { MakeLiveGrid(); return liveGrid; }, out livePools);
                return true;
            }
            while (livePools != null && livePools.Count > 0)
            {
                if (liveGrid.HasBody() && livePools[0].Grow()) return true;
                livePools.RemoveAt(0);
            }
            return false;
        }

        /// <summary>The live sources' heading, grid and line (once).</summary>
        void MakeLiveGrid()
        {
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
}
