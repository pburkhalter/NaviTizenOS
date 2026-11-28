using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi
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
            Likely(() => new EpisodesPage(this), near: true);
            Likely(() =>
            {
                var p = new OverviewPage(this);
                p.Ahead(MediaKind.Movie);
                return p;
            }, near: false);
            Likely(() => new GenresPage(this), near: false);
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

        /// <summary>The API's view of Filme/Serien: their Alle overview (it opens in the look the config keeps for the library).</summary>
        public override bool ShowView(string view) => OverviewPage.IsLook(view) && library.OpenAll();

        /// <summary>The API's item: a movie's details, a series' (or an episode's series') episodes, over the library.</summary>
        public override bool ShowItem(string itemId)
        {
            MediaRepo.Details(itemId, d =>
            {
                var item = d?.Item;
                if (item == null || !library.HasBody()) return;
                PopToFirst();
                if (item.Kind == MediaKind.Series || item.Kind == MediaKind.Episode) WatchPages.Episodes(this, item);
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

        // Für dich (render.py "library"): the hero, its two actions, the row with "Alle ansehen".
        readonly FixedLayer forYou = new FixedLayer();
        readonly BaselineText heroTitle, heroMeta, heroText, rowTitle;
        readonly TextButton play, more;
        readonly ChoicePill seeAll;
        readonly RecyclingRow<MediaCard> cards;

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
        IReadOnlyList<MediaItem> row = new MediaItem[0];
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
            tabGroup = TabGroup(new[] { T("tab.for_you"), T("tab.all"), T("tab.genres"), T("tab.list") });
            tabs = tabGroup.Pills;
            for (int i = 0; i < tabs.Count; i++)
            {
                int at = i;
                tabs[i].Ok = () => OpenTab(at);
                tabs[i].Keys = k => k == "Down" && Down();
            }
            tabs[0].Chosen = true;
            Add(forYou);
            heroTitle = forYou.Text(Th.Hero, Th.Ink, 700, M, Px(347f), ContentW);
            heroMeta = forYou.Text(Th.BodyLarge, Th.Muted, 400, M, Px(391f), ContentW);
            heroText = forYou.Text(Th.BodyLarge, Th.Ink, 400, M, Px(443f), ContentW);
            play = forYou.Item(new TextButton(Th, "", primary: true, play: true), M, Px(490f), Px(160f), Th.ButtonHeight);
            more = forYou.Item(new TextButton(Th, "", primary: false), M + Px(180f), Px(490f), Px(160f), Th.ButtonHeight);
            rowTitle = forYou.Text(Th.Section, Th.Ink, 700, M, Px(707f), ContentW * 0.7f);
            seeAll = new ChoicePill(Th, T("see_all") + "  ›", 0, inset: Px(16f));
            float sw = Basics.Measure(seeAll.Label, Th.Caption) + Px(32f);
            forYou.Item(seeAll, Right + Px(16f) - sw, Px(707f) - Px(7f) - Px(20f), sw, Px(40f));
            seeAll.Ok = () => OpenTab(1);
            // The row (render.py: five cards from y 735); more than five scroll sideways.
            cards = WatchPages.MediaRow(this, forYou, () => row, c => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); });
            play.Ok = PlayHero;
            more.Ok = () =>
            {
                var h = hero;
                if (h == null) return;
                if (h.Kind == MediaKind.Movie) WatchPages.Details(Host, h); else WatchPages.Episodes(Host, heroSeries ?? h);
            };
            // Explicit paths where the geometry would guess (the switch sits above "Details", the row's current card may be
            // any of five): the hero's actions Up → the chosen section, Down → the row's current card.
            foreach (var b in new[] { play, more })
                b.Keys = k => k == "Up" && RequestFocus(ChosenPill()) || k == "Down" && cards.Count > 0 && cards.FocusCurrent();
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

        /// <summary>The section's cards (Für dich's row, the apps): their current one is the first focus (design 01: focus_index 0).</summary>
        protected override IRecycling Content
        {
            get
            {
                if (status.Visibility) return null;
                if (Media) return forYou.Visibility ? cards : null;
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
            if (Media && forYou.Visibility) return play.Visibility && RequestFocus(play) || cards.Count > 0 && cards.FocusCurrent();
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
            appsBox.Show(k == "apps");
            liveBox.Show(k == "live" && !Guided);
            live?.Show(k == "live" && Guided);
            if (changed) { hero = null; heroArt = null; row = new MediaItem[0]; }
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
            MediaRepo.ForYou(Kind, fy =>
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

        void Bind(MediaRepo.ForYouView fy)
        {
            bool focusIn = Act.Focused is IFocusItem f && cards.Owns(f);
            tabGroup.Show(true);
            hero = fy.Hero;
            heroSeries = fy.Series;
            row = fy.Row;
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
            rowTitle.Set(series ? T("row.series") : T("row.picks"));
            cards.SetCount(row.Count);
            cards.Rebind();
            loading.Hide();
            status.Hide();
            forYou.Show();
            // The page's background: the hero's picture (the design: the selected item's art at 24 %).
            heroArt = PageKit.ArtOf(Th, (fy.Series ?? h)?.Image(ImageKind.Backdrop, 1280));
            Host.ArtChanged(this);
            // The view came up before its data (the focus on a stand-in, "Zurück" or nowhere): the first card takes it.
            if (!focusIn && IsShown && Unchosen()) cards.FocusCurrent(0);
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

        /// <summary>Für dich stays here; Alle, Genres and Liste are views of their own (21/22 and 01–05, 23/24, 19).</summary>
        void OpenTab(int i)
        {
            if (i == 0 || !Media) return;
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
    /// A movie's details (11, 81 …): "Filmdetails", the title (in the library's case, like 81 …), "2025 · Drama · 2 Std.
    /// 36 Min.", the overview, ▷ Film ansehen (Weiterschauen when started) and Merken, then "Ähnliche Filme". The focus
    /// starts on the primary action (one OK plays it). Rating, age rating and cast stay unshown: the design's details (11,
    /// 81 …) show none of them.
    /// </summary>
    sealed class DetailsPage : StackPage
    {
        readonly BaselineText heroTitle, heroMeta, heroText, rowTitle;
        readonly TextButton play, save;
        readonly ChoicePill seeAll;
        readonly RecyclingRow<MediaCard> cards;
        IReadOnlyList<MediaItem> similar = new MediaItem[0];
        MediaItem item;
        bool favorite;
        int req;
        string itemArt;
        /// <summary><see cref="MediaRepo.Changes"/> when the details were asked (back from playback: "Weiterschauen" again).</summary>
        int askedChanges;

        public DetailsPage(IStackHost host) : base(host)
        {
            Back();
            Heading(T("details.title"), T("details.subtitle"), subBase: 215f);
            heroTitle = Text(Th.Hero, Th.Ink, 700, M, Px(347f), ContentW);
            heroMeta = Text(Th.BodyLarge, Th.Muted, 400, M, Px(391f), ContentW);
            heroText = Text(Th.BodyLarge, Th.Ink, 400, M, Px(443f), ContentW);
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(707f), ContentW * 0.7f, text: T("details.similar"));
            play = Item(new TextButton(Th, "", primary: true, play: true), M, Px(490f), Px(160f), Th.ButtonHeight);
            save = Item(new TextButton(Th, "", primary: false), M + Px(180f), Px(490f), Px(160f), Th.ButtonHeight);
            seeAll = new ChoicePill(Th, T("see_all") + "  ›", 0, inset: Px(16f));
            float sw = Basics.Measure(seeAll.Label, Th.Caption) + Px(32f);
            Item(seeAll, Right + Px(16f) - sw, Px(680f), sw, Px(40f));
            cards = WatchPages.MediaRow(this, this, () => similar, c => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); });
            play.Ok = () => { if (item != null) Act.PlayMedia(item.Id, play); };
            save.Ok = ToggleFavorite;
            seeAll.Ok = () =>
            {
                var p = Host.Page(() => new OverviewPage(Host));
                p.ShowAll(item?.Kind ?? MediaKind.Movie);
                Host.Push(p);
            };
        }

        public override string Art => itemArt;

        public override IFocusItem DefaultFocus() => play;

        /// <summary>Back from playback: the details again (the resume point, "Weiterschauen").</summary>
        public override void OnShown()
        {
            if (item != null && askedChanges != MediaRepo.Changes) Details(item);
        }

        public void Bind(MediaItem it)
        {
            item = it;
            heroTitle.Set(it.Title);
            heroMeta.Set(MediaText.Movie(it));
            heroText.Set(it.Overview ?? "");
            favorite = it.Favorite;
            Labels(it);
            similar = new MediaItem[0];
            cards.SetCount(0, keepFocus: false);
            itemArt = PageKit.ArtOf(Th, it.Image(ImageKind.Backdrop, 1280));
            Details(it);
        }

        void Details(MediaItem it)
        {
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Details(it.Id, d =>
            {
                if (r != req || d == null || !HasBody()) return;
                heroMeta.Set(MediaText.Movie(d.Item, d.Genres));
                if (!string.IsNullOrEmpty(d.Item.Overview)) heroText.Set(d.Item.Overview);
                favorite = d.Item.Favorite;
                Labels(d.Item);
                bool same = similar.Select(s => s.Id).SequenceEqual(d.Similar.Select(s => s.Id));
                similar = d.Similar;
                cards.SetCount(similar.Count, keepFocus: same);
                cards.Rebind();
                if (d.Similar.Count == 0) { rowTitle.Hide(); seeAll.Hide(); } else { rowTitle.Show(); seeAll.Show(); }
            });
        }

        void Labels(MediaItem it)
        {
            play.Label = WatchPages.Started(it) ? T("action.resume") : T("action.watch_movie");
            save.Label = favorite ? T("action.saved") : T("action.save");
            float pw = play.WidthFor();
            Resize(play, pw);
            Resize(save, save.WidthFor());
            Move(save, M + pw + Px(20f), Px(490f));
        }

        void ToggleFavorite()
        {
            var it = item;
            if (it == null) return;
            bool want = !favorite;
            favorite = want;
            Labels(it);
            MediaRepo.SetFavorite(it.Id, want, ok => { if (!ok && item == it && HasBody()) { favorite = !want; Labels(it); } });
        }
    }

    /// <summary>
    /// A series' seasons and episodes (12, 58, 59): season pills; left the focused episode (picture, "Staffel 2 · Folge 4 ·
    /// 51 Min.", title, overview, ▷), right the episode list (a <see cref="RecyclingGrid{C}"/> of one column). The focus
    /// starts on the episode to continue.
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
        /// <summary>The season pills (render.py: 155 × 52 at y 250, 175 apart); more than fit scroll sideways.</summary>
        readonly RecyclingRow<ChoicePill> seasonRow;
        readonly MediaCard picture;
        readonly BaselineText meta, title, overview;
        readonly TextButton play;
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
        /// <summary><see cref="MediaRepo.Changes"/> when the episodes were asked (back from playback: progress and the next episode again).</summary>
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
            seasonRow = new RecyclingRow<ChoicePill>(Px(155f), Px(52f), Px(20f), () =>
            {
                var p = new ChoicePill(Th, "", Th.Chosen, Th.Calm);
                p.Ok = () => { if (p.Payload is int i) LoadSeason(i, null); };
                p.Keys = k => k == "Down" && (list.FocusCurrent() || RequestFocus(play));
                return p;
            }, (p, i) =>
            {
                p.Payload = i;
                var s = i < seasons.Count ? seasons[i] : null;
                p.Label = s == null ? "" : s.Title.Length > 0 ? s.Title : T("media.season", s.Number);
                p.Chosen = i == season;
            });
            Put(seasonRow, M - rp, Px(250f) - rp, ContentW + 2 * rp, Px(52f) + 2 * rp);
            picture = new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.CoverRadius };
            Item(picture, M, Px(335f), Px(570f), Px(300f));
            play = Item(new TextButton(Th, "", primary: true, play: true), M, Px(865f), Px(200f), Th.ButtonHeight);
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
            // Explicit paths where the geometry would guess: the list's Up → the chosen season, Left → ▷; ▷'s Right → list.
            play.Keys = k => k == "Right" && list.FocusCurrent() || k == "Up" && FocusSeason();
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

        /// <summary>Back from playback: the episodes again (progress), the focus on the one to continue.</summary>
        public override void OnShown()
        {
            if (series != null && askedChanges != MediaRepo.Changes) Bind(series);
        }

        public override void OnHidden()
        {
            panelLater?.Dispose();
            panelLater = null;
        }

        public void Bind(MediaItem s)
        {
            series = s;
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            head.title.Set(s.SeriesName ?? s.Title);
            seriesArt = PageKit.ArtOf(Th, s.Image(ImageKind.Backdrop, 1280));
            var sid = s.SeriesId ?? s.Id;
            episodes = new MediaItem[0];
            list.SetCount(0, keepFocus: false);
            ClearPanel();
            ShowBody();
            settled = false;
            LoadingLater(r);
            MediaRepo.Seasons(sid, found =>
            {
                if (r != req || !HasBody()) return;
                // The library did not answer (20): say why and offer to try again (ux review 2026-11-28: an empty page before).
                if (found == null) { Failed(() => Bind(s)); return; }
                seasons = found;
                BuildSeasons();
                MediaRepo.NextUp(sid, next =>
                {
                    if (r != req || !HasBody()) return;
                    int i = 0;
                    for (int j = 0; j < seasons.Count; j++) if (seasons[j].Number == next?.SeasonNumber) { i = j; break; }
                    LoadSeason(i, next?.Id);
                });
            });
        }

        /// <summary>render.py: x = margin + i × 175, 155 × 52 at y 250, the chosen one light; more scroll sideways.</summary>
        void BuildSeasons()
        {
            seasonRow.SetCount(seasons.Count, keepFocus: false);
            seasonRow.Rebind();
        }

        void LoadSeason(int i, string focusId)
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
                if (eps == null) { episodes = new MediaItem[0]; list.SetCount(0, keepFocus: false); Failed(() => LoadSeason(i, focusId)); return; }
                settled = true;
                ShowBody();
                episodes = eps;
                int at = 0;
                for (int j = 0; j < episodes.Count; j++) if (episodes[j].Id == focusId) { at = j; break; }
                list.SetCount(episodes.Count, keepFocus: false);
                list.Rebind();
                Show(at);
                Ui.Post(() =>
                {
                    // Popped or covered meanwhile: no focus into a hidden view.
                    if (!IsShown) return;
                    var f = Act.Focused;
                    // On first showing (or when the focus was in the old list, or not placed yet) the episode to continue takes it.
                    if (focusId != null || f == null || list.Owns(f) || !f.View.HasBody() || !Ui.VisibleChain(f.View) || Unchosen()) list.FocusCurrent(at);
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
            meta.Set(MediaText.Episode(ep));
            title.Set(ep.Name);
            overview.Set(ep.Overview ?? "");
            play.Show();
            play.Label = WatchPages.Started(ep) ? T("action.resume") : T("action.watch_episode");
            Resize(play, play.WidthFor());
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
            c.Title = n.ToString("00", CultureInfo.InvariantCulture) + "  ·  " + ep.Name;
            c.Value = MediaText.Runtime(ep.RuntimeMinutes);
            int tw = (int)Px(150f);
            c.LoadPicture(ep.Image(ImageKind.Card, tw), tw, (int)Px(86f), f => c.Image = f);
        }

        /// <summary>A new list row: OK plays its episode; Left goes to ▷ of the panel, Up from the first row to the chosen season.</summary>
        void Row(ListRow c)
        {
            c.Ok = () => { if (c.Payload is MediaItem ep) Act.PlayMedia(ep.Id, c); };
            c.Keys = k => k == "Left" && play.Visibility && RequestFocus(play) || k == "Up" && list.FocusIndex == 0 && FocusSeason();
        }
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
        /// <summary>A card opens: a movie its details, a series its episodes, an episode (or anything else) plays.</summary>
        public static void OpenItem(IStackHost host, MediaItem item)
        {
            switch (item.Kind)
            {
                case MediaKind.Movie: Details(host, item); break;
                case MediaKind.Series: Episodes(host, item); break;
                default: host.Main.PlayMedia(item.Id, null); break;
            }
        }

        /// <summary>[item]'s details over the stack's top view.</summary>
        public static void Details(IStackHost host, MediaItem item)
        {
            var p = host.Page(() => new DetailsPage(host));
            p.Bind(item);
            host.Push(p);
        }

        /// <summary>[series]' (or an episode's series') seasons and episodes over the stack's top view.</summary>
        public static void Episodes(IStackHost host, MediaItem series)
        {
            var p = host.Page(() => new EpisodesPage(host));
            p.Bind(series);
            host.Push(p);
        }

        /// <summary>Started and not finished (Android's progress in 0.01..0.95): "Weiterschauen", a card's progress.</summary>
        public static bool Started(MediaItem item) => item.Progress >= 0.01f && item.Progress <= 0.95f;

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
        /// A row of media cards on [page] (render.py library: five 16:10 cards from y 735, more scroll sideways): a
        /// <see cref="RecyclingRow{C}"/> over [items], each card with its title, progress and picture.
        /// </summary>
        public static RecyclingRow<MediaCard> MediaRow(StackPage page, FixedLayer layer, Func<IReadOnlyList<MediaItem>> items, Action<MediaCard> click)
        {
            var th = page.Host.Th;
            float m = th.Margin, contentW = th.CanvasW * th.Scale - 2 * m;
            float w = (contentW - 4 * th.CardGap) / 5, h = th.Px(200f);
            int pad = Basics.RimPad(th);
            var cards = new RecyclingRow<MediaCard>(w, h, th.CardGap, () =>
            {
                var c = new MediaCard(th, row: true);
                c.Ok = () => click(c);
                return c;
            }, (c, i) =>
            {
                var list = items();
                var item = i < list.Count ? list[i] : null;
                c.Payload = item;
                if (item == null) return;
                c.Title = item.SeriesName ?? item.Title;
                c.Progress = Started(item) ? item.Progress : -1f;
                c.LoadPicture(item.Image(ImageKind.Card, (int)w), (int)w, (int)h, f => c.Image = f);
            });
            layer.Put(cards, m - pad, th.Px(735f) - pad, contentW + 2 * pad, h + 2 * pad);
            return cards;
        }
    }
}
