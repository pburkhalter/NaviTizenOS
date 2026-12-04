using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Zuhause in the design (Android's ui/pages/Home.kt; docs/design.md of NaviAndroidTV; approved renderings
    /// 06 Übersicht with favourites, 07 Alle Geräte, 08 a favourite set; design 60 a room's devices, 10/41/47/48/77/78
    /// light, 61/79 blinds, 62/80 heating, 30 scenes, 56/69/71/73 a scene, 57/70/72/74 its confirmation, 20 no connection):
    /// a stack of views over <see cref="HomeRepo"/>. Each view watches the entities it shows while it is on top (Home
    /// Assistant pushes, nothing polls) and closes the watch when it is covered or the page is hidden. Changes are
    /// optimistic; the pushed state corrects them.
    ///
    /// Tizen: the loading view ends when the rooms answered (a home without rooms answers at once; Android shows it for
    /// good when that answer comes within 150 ms).
    /// </summary>
    sealed class HomeScreen : StackScreen
    {
        readonly HomePage home;

        public HomeScreen(IPageHost host, Theme th) : base(host, th)
        {
            home = new HomePage(this);
            Begin(home);
            Likely(() => new RoomPage(this), near: true);
            Likely(() => new ControlPage(this), near: true);
            Likely(() => new ScenesPage(this), near: false);
        }

        public override string Key => "home";

        /// <summary>Built ahead (idle after start): the rooms are asked now (no watch until the page shows).</summary>
        public override void Prepare() => home.Load(force: false);

        /// <summary>The focus moved: the Übersicht follows it (Android's requestChildFocus).</summary>
        public override void OnFocus(IFocusItem item)
        {
            base.OnFocus(item);
            home.Follow(item);
        }

        /// <summary>Start's live card: a favourite's control page (a scene's page) over Zuhause's first view; Back returns to it.</summary>
        public void OpenFavorite(string entity)
        {
            PopToFirst();
            home.OpenFavorite(entity);
        }

        /// <summary>Start's live card without favourites („Favoriten wählen ›“): the favourites page over Zuhause's first view.</summary>
        public void OpenFavorites()
        {
            PopToFirst();
            home.OpenEdit();
        }

        /// <summary>The first view's Alle Geräte with its first row focused (the edit page without favourites).</summary>
        public void ShowAllDevices()
        {
            PopToFirst();
            home.ShowAll();
        }

        /// <summary>The API's view: "overview" (Übersicht) or "all" (Alle Geräte).</summary>
        public override bool ShowView(string view)
        {
            switch (view)
            {
                case "all": ShowAllDevices(); return true;
                case "overview": PopToFirst(); home.ShowOverview(); return true;
                default: return false;
            }
        }
    }

    /// <summary>Android's top-level helpers of Home.kt (roomArt is Navi.Core's <see cref="RoomArt"/>, checked on the Mac).</summary>
    static class HomePages
    {
        /// <summary>A device in no room (a favourite set elsewhere): its control page's title says "Ganzes Haus".</summary>
        internal static Room WholeHome(string id) =>
            new Room("", T("home.whole_home"), new[] { id }, new Dictionary<string, DeviceKind> { [id] = HomeRepo.State(id)?.Kind ?? DeviceKind.Other });

        /// <summary>A device's value on a tile or row: "75 %", "21 °C", "Aus", "Zu" (closed blinds, 07), "Offline" while unreachable.</summary>
        internal static string DeviceValue(EntityState s)
        {
            if (s != null && !s.Available) return T("home.offline");
            if (s?.Kind == DeviceKind.Cover && s.Level == 0) return T("home.shut");
            return HomeText.Value(s);
        }

        /// <summary>Whether the value reads bold ink (on, a position, an appliance's state) or regular muted ("Aus", "Offline").</summary>
        internal static bool StrongValue(EntityState s) =>
            s != null && s.Available && (HomeBoard.IsOn(s) || s.Kind == DeviceKind.Cover || !s.Controls.Contains(HomeFeature.Toggle));

        /// <summary>Einstellungen at "Dienste &amp; Zugänge" (a page whose service has no plugin at all).</summary>
        internal static void OpenServices(IPageHost act) => OpenSettings(act, "services");

        /// <summary>„1 Szene“, „4 Szenen“ (Android's nScenes).</summary>
        internal static string NScenes(int n) => n == 1 ? T("home.n_scenes_one", n) : T("home.n_scenes", n);

        /// <summary>Einstellungen with category [id] (<see cref="Navi.Core.Settings.SettingsModel"/>'s ids) open (Android's openSettings).</summary>
        internal static void OpenSettings(IPageHost act, string id)
        {
            act.Navigate("settings");
            act.Current?.ShowSection(id);
        }

        /// <summary>Zuhause's Alle Geräte (from the edit page without favourites, wherever it was opened).</summary>
        internal static void ShowAllDevices(IPageHost act)
        {
            act.Navigate("home");
            (act.Current as HomeScreen)?.ShowAllDevices();
        }

        /// <summary>Kotlin's listOfNotNull(…).joinToString([sep]).</summary>
        internal static string Join(string sep, params string[] parts) => string.Join(sep, parts.Where(p => p != null));

        internal static int IndexOf(IReadOnlyList<string> list, string id)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == id) return i;
            return -1;
        }
    }

    /// <summary>
    /// Zuhause's first view (Android's HomePage): the switch on the title line („Übersicht“ / „Alle Geräte“, 06/07; the
    /// chosen view stays while Navi runs) and the chosen view. Übersicht (06): the favourites (config `home.favorites`: up to
    /// six tiles with their live values, „Favoriten bearbeiten ›“), the scenes (owner 2026-11-28, „Können wir die Szenen
    /// auch einfügen?“: the chosen ones, else the home's, as 30's picture cards) and the rooms (a card per room with how
    /// many devices are on and a chip or two). Taller than the screen with scenes: it scrolls the rooms up under the scenes
    /// while a room has the focus (<see cref="ScrollLayer"/>). Alle Geräte (07): every device of the rooms in columns
    /// (<see cref="DeviceBoard"/>) by room, name or kind, optionally only those that are on. OK on a device opens its
    /// control page (owner, 2026-11-24: no toggle on OK); OK on a scene starts it (a favourite's "▶ Starten" too; one that
    /// also switches things off asks on its page first). While shown it watches the favourites and the rooms' devices: a
    /// push binds the tile, card or row that shows the device; nothing is rebuilt.
    /// </summary>
    sealed class HomePage : StackPage
    {
        /// <summary>The row under the favourites (Deine Szenen, else Deine Räume): its title's baseline and its cards' top (design px).</summary>
        const float RowTitle = 668f, RowTop = 708f;
        /// <summary>The scenes' picture cards (30).</summary>
        const float SceneH = 200f;
        /// <summary>Deine Räume under the scenes: their cards, then 84 to its title like the hint above (06), its cards 40 lower.</summary>
        const float Shift = SceneH + 124f;
        /// <summary>Scrolled, nothing of the Übersicht draws above this (the subtitle and the switch stay clear).</summary>
        const float ClipTop = 280f;
        /// <summary>At the top, the rooms under the scenes peek in this far: their cards' edge, not yet their names.</summary>
        const float Peek = 20f;

        readonly FavoriteBinder binder;
        IReadOnlyList<Room> rooms = new Room[0];
        IReadOnlyList<string> favs = new string[0];
        IReadOnlyList<HomeRepo.Scene> scenes = new HomeRepo.Scene[0];
        bool allMode, onlyOn, shown;
        HomeBoard.Sort sort = HomeBoard.Sort.Room;
        IReadOnlyList<HomeBoard.Device> devices = new HomeBoard.Device[0];
        IDisposable watch, loadingLater;
        HashSet<string> watched = new HashSet<string>();
        int req;
        long loadedAt;
        readonly IComparer<string> collator;

        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly float[] segW;
        readonly PanelSurface segBg;
        readonly ChoicePill[] segs = new ChoicePill[2];
        readonly IconPill sortPill, filterPill;
        readonly ScrollLayer overview;
        readonly ChoicePill editLink;
        readonly FavoriteTile[] tiles = new FavoriteTile[HomeFavorites.Max];
        readonly BaselineText hint, scenesTitle, lastScene, roomsTitle;
        readonly float sceneW;
        readonly RecyclingRow<MediaCard> sceneRow;
        readonly RecyclingGrid<RoomCard> grid;
        readonly DeviceBoard board;
        readonly BaselineText boardEmpty;
        readonly LoadingBlock loading;
        readonly StatusBlock status;

        public HomePage(IStackHost host) : base(host)
        {
            binder = new FavoriteBinder(Th);
            // Android's Collator at SECONDARY strength: accents count, case does not.
            var compare = Core.I18n.Locale.CompareInfo;
            collator = Comparer<string>.Create((a, b) => compare.Compare(a, b, CompareOptions.IgnoreCase));
            backItem = Back();
            head = Heading(T("home.title"), T("home.subtitle"));

            // The title line (07: 48 px pills, 16 apart, ending at the content edge): the switch, and in Alle Geräte the sort
            // and the filter. The switch's segments keep their width when chosen (measured bold).
            var labels = new[] { T("home.overview"), T("home.all") };
            segW = labels.Select(l => Basics.Measure(l, Th.Caption, 600) + Px(40f)).ToArray();
            segBg = Put(new PanelSurface(Th.Calm, Px(24f)), 0f, Px(130f), segW.Sum(), Px(48f));
            for (int i = 0; i < 2; i++)
            {
                bool all = i == 1;
                segs[i] = Item(new ChoicePill(Th, labels[i], Th.Chosen) { Ok = () => Select(all) }, 0f, Px(130f), segW[i], Px(48f));
            }
            sortPill = Item(ToolbarPill(SortLabel(), "home_sort"), 0f, Px(130f), Px(160f), Px(48f));
            sortPill.Ok = NextSort;
            filterPill = Item(ToolbarPill(T("home.only_on"), "home_filter"), 0f, Px(130f), Px(160f), Px(48f));
            filterPill.Ok = ToggleFilter;

            // Übersicht (06): Favoriten at 310, six tiles from 350 (190 tall), the hint at 584; Deine Szenen at 668, the scenes
            // from 708 (30's cards: 200 tall, five across like the rooms, more scroll sideways), the scene run last at its
            // right; Deine Räume [Shift] lower (992), the rooms from 1032 (250 tall, five across; more rows scroll in their
            // band). Without scenes the rooms take their place (668/708, all on one screen).
            overview = new ScrollLayer(Px(ClipTop), Px(RowTop + Shift + Peek));
            overview.Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW * 0.6f, text: T("home.favorites"));
            editLink = new ChoicePill(Th, T("home.edit_favorites") + "  ›", 0, inset: Px(16f));
            float tileW = (ContentW - (HomeFavorites.Max - 1) * Th.CardGap) / HomeFavorites.Max;
            for (int i = 0; i < HomeFavorites.Max; i++)
            {
                int k = i;
                tiles[i] = overview.Item(new FavoriteTile(Th) { Ok = () => OpenTile(k) }, M + i * (tileW + Th.CardGap), Px(350f), tileW, Px(190f));
            }
            hint = overview.Text(Th.Caption, Th.Muted, 400, M, Px(584f), ContentW);
            scenesTitle = overview.Text(Th.Section, Th.Ink, 700, M, Px(RowTitle), ContentW * 0.6f, text: T("home.scenes_row"));
            lastScene = overview.Text(Th.Caption, Th.Muted, 400, Right, Px(RowTitle), ContentW * 0.35f, align: HorizontalAlignment.End);
            sceneW = (ContentW - 4 * Th.CardGap) / 5;
            sceneRow = new RecyclingRow<MediaCard>(sceneW, Px(SceneH), Th.CardGap, () =>
            {
                var c = new MediaCard(Th, row: true);
                c.Ok = () => { if (c.Payload is HomeRepo.Scene s) StartScene(s); };
                return c;
            }, BindScene);
            roomsTitle = overview.Text(Th.Section, Th.Ink, 700, M, Px(RowTitle), ContentW, text: T("home.rooms_row"));

            // Alle Geräte (07).
            board = new DeviceBoard(Th, BindRow, g => g.Devices.Count(d => HomeBoard.IsOn(HomeRepo.State(d.Id))), Above, id => OpenDevice(id));
            boardEmpty = board.Text(Th.BodyLarge, Th.Muted, 400, M, Px(400f), ContentW);

            loading = new LoadingBlock(Th);
            status = new StatusBlock(Th);

            float sw = Basics.Measure(editLink.Label, Th.Caption) + Px(32f);
            overview.Item(editLink, Right + Px(16f) - sw, Px(310f - 7f - 20f), sw, Px(40f));
            editLink.Ok = OpenEdit;
            float cw = (ContentW - 4 * Th.CardGap) / 5;
            int pad = Basics.RimPad(Th);
            overview.Put(sceneRow, M - pad, Px(RowTop) - pad, ContentW + 2 * pad, Px(SceneH) + 2 * pad);
            grid = new RecyclingGrid<RoomCard>(5, cw, Px(250f), Th.CardGap, Px(274f), () =>
            {
                var c = new RoomCard(Th);
                c.Ok = () => Open(c);
                return c;
            }, BindCard);
            overview.Put(grid, M - pad, Px(RowTop) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(RowTop), Px(250f), Px(274f)));
            PlaceRows();
            board.Text(Th.Caption, Th.Muted, 400, M, Px(1000f), ContentW, text: T("home.all_hint"));
            Add(overview.Window);
            Add(board);
            Add(loading);
            Add(status);
            loading.Hide();
            status.Hide();
            ShowMode();
            // The phone page (or the API) changed the favourites or the chosen scenes while Zuhause shows (the screen owns
            // the listener).
            PluginRegistry.Config?.OnChange(host, () =>
            {
                if (!shown || !HasBody()) return;
                if (!favs.SequenceEqual(HomeRepo.Favorites())) { BindFavorites(); Subscribe(); }
                HomeRepo.Scenes(null, s => { if (s != null && shown && HasBody()) BindScenes(s); });
            });
        }

        IconPill ToolbarPill(string label, string icon) =>
            new IconPill(Th, label, icon, Th.Caption, Px(22f), Px(18f), Px(10f), Px(22f), Th.Calm);

        public override string Art => Th.Pages.TryGetValue("home", out var a) ? a : null;

        /// <summary>The first row under the favourites: the scenes, else the rooms.</summary>
        IRecycling FirstRow => scenes.Count > 0 ? (IRecycling)sceneRow : grid;

        /// <summary>Without favourites the first row's current card is the first focus (it may take it only once the row is laid out).</summary>
        protected override IRecycling Content => !status.Visibility && !allMode && favs.Count == 0 ? FirstRow : null;

        /// <summary>Alle Geräte's rows, one a step ahead of their first showing (<see cref="DeviceBoard.Grow"/>).</summary>
        public override bool GrowAhead() => board.Grow();

        public override IFocusItem DefaultFocus()
        {
            if (status.Visibility) return status.Primary;
            if (allMode) return (IFocusItem)board.FirstRow() ?? segs[1];
            if (favs.Count > 0) return tiles[0];
            var r = FirstRow;
            return r.Count > 0 && r.Ready() ? r.CellFor(r.FocusIndex) ?? (IFocusItem)backItem : backItem;
        }

        /// <summary>
        /// The focus moved to [item] (the screen hears every move; Android's requestChildFocus): the Übersicht with scenes is
        /// taller than the screen, so while a room has the focus it rests [Shift] up (the scenes where the favourites were,
        /// the rooms in their usual place), at its top for anything else of this view. Items of other views change nothing.
        /// </summary>
        public void Follow(IFocusItem item, bool animate = true)
        {
            if (item == null || !Mine(item)) return;
            bool down = scenes.Count > 0 && grid.Owns(item);
            overview.To(down ? (int)Px(Shift) : 0, animate && IsShown);
        }

        bool Mine(IFocusItem item)
        {
            for (var v = item.View; v != null; v = v.GetParent() as View) if (v == this) return true;
            return false;
        }

        /// <summary>Down from the header's tools: the chosen view's segment under them.</summary>
        public override IFocusItem HeaderDown()
        {
            var s = segs[allMode ? 1 : 0];
            return s.Visibility ? s : null;
        }

        public override void OnShown()
        {
            shown = true;
            BindFavorites();
            BindLastScene();
            // Again after a while (rooms are cached for 10 minutes; a refresh that fails keeps them).
            Load(force: Idle.Clock() - loadedAt > 60_000 && rooms.Count > 0);
        }

        public override void OnHidden()
        {
            shown = false;
            watch?.Dispose();
            watch = null;
            watched = new HashSet<string>();
        }

        /// <summary>
        /// Asks the rooms and the scenes (cached answers come at once) and, while shown, watches the favourites and the
        /// rooms' devices.
        /// </summary>
        public void Load(bool force)
        {
            int r = ++req;
            var h = HomeRepo.Status();
            // The status views of every page say the state, then what the service says, what to do, and offer it.
            if (h == null)
            {
                ShowStatus(T("home.none.hero"), T("status.no_service"), T("home.none_text"), T("settings.cat.services_access"),
                    () => HomePages.OpenServices(Act));
                return;
            }
            if (!h.Ready)
            {
                ShowStatus(T("home.none.hero"), h.Text, T("home.none_text"), T("status.setup", h.Name), () => Act.Open(h.SetupRoute));
                return;
            }
            loadingLater?.Dispose();
            loadingLater = MainTimer.After(150, () => { if (HasBody() && r == req && rooms.Count == 0 && !status.Visibility) ShowLoading(); });
            HomeRepo.Rooms(list =>
            {
                if (r != req || !HasBody()) return;
                // Answered (Tizen): a home without rooms must not get the loading view after its answer (Android shows it
                // for good when the answer comes within 150 ms).
                loadingLater?.Dispose();
                loadingLater = null;
                loadedAt = Idle.Clock();
                if (list == null)
                {
                    // Tizen: a refused login (the home's status says so now) gets the setup view, anything else says why.
                    if (!HomeRepo.Ready()) { Load(force: false); return; }
                    ShowStatus(T("error.hero"), T("status.unreachable", h.Name), HomeRepo.LastError ?? T("status.unreachable_text"),
                        T("action.retry"), () => Load(force: true), T("action.setup"), () => Act.Open(h.SetupRoute));
                    return;
                }
                rooms = list;
                binder.Rooms = list;
                Bind();
                if (shown) Subscribe();
            }, force);
            // The chosen scenes answer at once, the home's from the cache (a failure keeps the row as it is).
            HomeRepo.Scenes(null, s => { if (r == req && s != null && HasBody()) BindScenes(s); });
        }

        void ShowLoading()
        {
            loading.Bind(T("home.loading"));
            status.Hide();
            Chrome(false);
            loading.Show();
        }

        void ShowStatus(string hero, string meta, string text, string action, Action onAction, string second = "", Action onSecond = null)
        {
            status.Bind(hero, meta, text, action, onAction, second, onSecond);
            loading.Hide();
            Chrome(false);
            status.Show();
            var f = Act.Focused;
            if (IsShown && (f == null || !Ui.VisibleChain(f.View) || ReferenceEquals(f, backItem) || grid.Owns(f) || sceneRow.Owns(f)
                    || f.View.GetParent() == overview || f.View.GetParent() == board))
                RequestFocus(status.Primary);
        }

        /// <summary>The views and the title line's switch, hidden while the loading or status view shows.</summary>
        void Chrome(bool on)
        {
            if (on)
            {
                segBg.Show();
                foreach (var s in segs) s.Show();
                ShowMode();
                return;
            }
            segBg.Hide();
            foreach (var s in segs) s.Hide();
            overview.Hide();
            board.Hide();
            sortPill.Hide();
            filterPill.Hide();
        }

        void Bind()
        {
            loading.Hide();
            status.Hide();
            Chrome(true);
            grid.SetCount(rooms.Count);
            grid.Rebind();
            PlaceRows();
            BindFavorites();
            if (allMode) BindBoard(keep: true);
            // The page came up before its rooms (focus on "Zurück"): the content takes the focus when they arrive.
            if (!Waiting()) return;
            if (allMode) { var f = board.FirstRow(); if (f != null) RequestFocus(f); }
            else if (favs.Count > 0) RequestFocus(tiles[0]);
            else Basics.FocusLater(FirstRow, Waiting);
        }

        /// <summary>
        /// The focus waits for the content: nowhere, on "Zurück" or on a status view that is gone. (Not <see cref="IsShown"/>:
        /// right after a cold start the window is not attached yet when the rooms arrive.)
        /// </summary>
        bool Waiting()
        {
            if (!HasBody() || !Visibility || !ReferenceEquals(Act.Current, Host)) return false;
            var f = Act.Focused;
            return f == null || !Ui.VisibleChain(f.View) || ReferenceEquals(f, backItem) || ReferenceEquals(f, status.Primary);
        }

        // ---- the switch ----------------------------------------------------------------------------------------------

        /// <summary>Alle Geräte, its first row focused (else its segment).</summary>
        public void ShowAll()
        {
            Select(true);
            RequestFocus((IFocusItem)board.FirstRow() ?? segs[1]);
        }

        /// <summary>Übersicht with its default focus (the API's navigate).</summary>
        public void ShowOverview()
        {
            Select(false);
            if (ReferenceEquals(Act.Current, Host)) FocusDefault();
        }

        void Select(bool all)
        {
            if (all == allMode) return;
            allMode = all;
            ShowMode();
            if (all) BindBoard(keep: false);
        }

        /// <summary>The chosen view, its segment, the title line's pills (Alle Geräte only) and the subtitle.</summary>
        void ShowMode()
        {
            segs[0].Chosen = !allMode;
            segs[1].Chosen = allMode;
            if (allMode) { sortPill.Show(); filterPill.Show(); overview.Hide(); board.Show(); }
            else { sortPill.Hide(); filterPill.Hide(); overview.Show(); board.Hide(); }
            PlaceToolbar();
            Subtitle();
        }

        /// <summary>Right-aligned at the content edge: [filter] [sort] (Alle Geräte), then the switch to their left.</summary>
        void PlaceToolbar()
        {
            float y = Px(130f), x = Right;
            if (allMode)
            {
                foreach (var p in new[] { filterPill, sortPill })
                {
                    float w = p.WidthFor();
                    x -= w;
                    Resize(p, w);
                    Move(p, x, y);
                    x -= Px(16f);
                }
            }
            x -= segW.Sum();
            Move(segs[0], x, y);
            Move(segs[1], x + segW[0], y);
            if (segBg.PositionX != (int)x) segBg.Position2D = new Position2D((int)x, (int)y);
        }

        void Subtitle()
        {
            if (!allMode) { head.subtitle.Set(T("home.subtitle")); return; }
            int on = devices.Count(d => HomeBoard.IsOn(HomeRepo.State(d.Id)));
            head.subtitle.Set(devices.Count == 1 ? T("home.all_sub_one", 1, on) : T("home.all_sub", devices.Count, on));
        }

        string SortLabel()
        {
            switch (sort)
            {
                case HomeBoard.Sort.Name: return T("home.sort_name");
                case HomeBoard.Sort.Kind: return T("home.sort_kind");
                default: return T("home.sort_room");
            }
        }

        /// <summary>"⇅ Nach Raum" → "Nach Name" → "Nach Typ" → …</summary>
        void NextSort()
        {
            sort = (HomeBoard.Sort)(((int)sort + 1) % 3);
            sortPill.Label = SortLabel();
            PlaceToolbar();
            BindBoard(keep: false);
        }

        void ToggleFilter()
        {
            onlyOn = !onlyOn;
            filterPill.On = onlyOn;
            BindBoard(keep: false);
        }

        // ---- Alle Geräte -----------------------------------------------------------------------------------------------

        /// <summary>The board's columns for the rooms now (new groups bind every row at once: an OK's content change; noted).</summary>
        void BindBoard(bool keep)
        {
            int t0 = BaselineText.Changes;
            devices = HomeBoard.Devices(rooms, HomeRepo.State, HomeRepo.Name);
            var g = HomeBoard.Groups(devices, sort, onlyOn, DeviceBoard.Rows, HomeText.KindLabel, collator);
            board.SetGroups(g, keep);
            boardEmpty.Set(g.Count > 0 ? "" : onlyOn ? T("home.none_on") : T("home.no_devices"));
            Subtitle();
            int n = BaselineText.Changes - t0;
            if (n > 0) Diag.Note($"home board: {n} texts for {g.Count} columns ({sort}{(onlyOn ? ", on only" : "")})");
        }

        void BindRow(DeviceRow row, HomeBoard.Device d)
        {
            var s = HomeRepo.State(d.Id);
            // By name or kind the columns mix rooms: the room after the name tells the two "Deckenlicht" apart.
            var name = sort == HomeBoard.Sort.Room ? HomeRepo.Name(d.Id) : HomeRepo.Name(d.Id) + " · " + d.Room;
            row.Bind(HomeViews.HomeIcon(s?.Kind ?? d.Kind), HomeViews.DiscFill(Th, s, 0x0F), HomeBoard.IsOn(s), s != null && !s.Available, name,
                HomePages.DeviceValue(s), HomePages.StrongValue(s), favs.Contains(d.Id));
        }

        /// <summary>Up from a column's first row: the title line's element nearest above it.</summary>
        IFocusItem Above(IFocusItem v)
        {
            float cx = CenterX(v);
            FocusItem best = null;
            float bestD = float.MaxValue;
            foreach (var p in new FocusItem[] { segs[0], segs[1], sortPill, filterPill })
            {
                if (!p.Visibility) continue;
                float d = Math.Abs(CenterX(p) - cx);
                if (d < bestD) { bestD = d; best = p; }
            }
            return best;
        }

        static float CenterX(IFocusItem i)
        {
            var r = Screen.RectOf(i);
            return r.Left + r.Width / 2f;
        }

        // ---- Übersicht -------------------------------------------------------------------------------------------------

        /// <summary>The favourite tiles (a placeholder "Favoriten wählen" without any), the hint and the edit link.</summary>
        void BindFavorites()
        {
            favs = HomeRepo.Favorites();
            if (favs.Count == 0) editLink.Hide(); else editLink.Show();
            hint.Set(favs.Count == 0 ? T("home.fav_empty_hint") : T("home.fav_hint"));
            for (int i = 0; i < tiles.Length; i++)
            {
                var id = i < favs.Count ? favs[i] : null;
                if (id != null || i == 0) tiles[i].Show(); else tiles[i].Hide();
                if (id != null) binder.Bind(tiles[i], id, BindFavorites);
                else if (i == 0) binder.Placeholder(tiles[i]);
            }
        }

        /// <summary>The scenes' row: anew only when the scenes changed (their names and order), so no picture blinks.</summary>
        void BindScenes(IReadOnlyList<HomeRepo.Scene> list)
        {
            if (list.Select(s => s.Id + "\n" + s.Name).SequenceEqual(scenes.Select(s => s.Id + "\n" + s.Name))) return;
            scenes = list;
            sceneRow.SetCount(list.Count);
            sceneRow.Rebind();
            PlaceRows();
            Follow(Act.Focused, animate: false);
            // The page came up without favourites before its scenes: the first scene takes the focus.
            if (list.Count > 0 && favs.Count == 0 && !allMode && Waiting()) Basics.FocusLater(sceneRow, Waiting);
        }

        /// <summary>A scene's picture card (30): its name on the design's tile art.</summary>
        void BindScene(MediaCard c, int i)
        {
            var s = i < scenes.Count ? scenes[i] : null;
            c.Payload = s;
            c.Title = s?.Name ?? "";
            c.Progress = -1f;
            c.LoadPicture(Th.TileArtUrl(i), (int)sceneW, (int)Px(SceneH), f => c.Image = f);
        }

        /// <summary>„Filmabend zuletzt“ at the scenes' right: the scene run last from Navi.</summary>
        void BindLastScene() => lastScene.Set(HomeRepo.LastScene != null ? T("home.last_scene", HomeRepo.LastScene) : "");

        /// <summary>The scenes' row while there are any; Deine Räume under it, or in its place without (nothing to scroll then).</summary>
        void PlaceRows()
        {
            bool any = scenes.Count > 0;
            foreach (View v in new View[] { scenesTitle, lastScene, sceneRow }) if (any) v.Show(); else v.Hide();
            if (rooms.Count > 0) roomsTitle.Show(); else roomsTitle.Hide();
            float dy = any ? Px(Shift) : 0f;
            roomsTitle.Place(M, Px(RowTitle) + dy, ContentW);
            int y = (int)(Px(RowTop) + dy) - Basics.RimPad(Th);
            if (grid.PositionY != y) grid.PositionY = y;
        }

        void BindCard(RoomCard c, int i)
        {
            var room = i < rooms.Count ? rooms[i] : null;
            if (room == null) return;
            c.Payload = room;
            c.Title = room.Name;
            var states = room.EntityIds.Select(HomeRepo.State).ToList();
            int on = states.Count(HomeBoard.IsOn);
            c.Line = on > 0 ? T("home.n_of_m_on", on, room.EntityIds.Count)
                : states.Any(s => s == null) ? (room.EntityIds.Count == 1 ? T("home.n_devices_one", 1) : T("home.n_devices", room.EntityIds.Count))
                : T("home.all_off");
            // Up to two chips: the temperature, the blinds, an appliance's state (06).
            var chips = new List<(string icon, string text)>(2);
            var climate = states.FirstOrDefault(s => s?.Kind == DeviceKind.Climate && s.Available);
            if (climate != null)
                chips.Add(("home_climate", climate.Current != null ? HomeText.Temperature(climate.Current.Value, climate.Unit) : HomeText.Value(climate)));
            var cover = states.FirstOrDefault(s => s?.Kind == DeviceKind.Cover && s.Available);
            if (cover != null)
            {
                var lvl = cover.Level;
                chips.Add(("home_cover", lvl == 0 || lvl == null && !cover.Active ? T("home.shut") : lvl != null ? T("format.percent", lvl.Value) : T("home.state.open")));
            }
            if (chips.Count < 2)
            {
                var other = states.FirstOrDefault(s => s?.Kind == DeviceKind.Other && s.Available && !string.IsNullOrWhiteSpace(s.Display));
                if (other != null) chips.Add(("home_device", other.Display));
            }
            c.Chips(chips.Count > 0 ? chips[0].icon : "", chips.Count > 0 ? chips[0].text : "", chips.Count > 1 ? chips[1].icon : "", chips.Count > 1 ? chips[1].text : "");
        }

        /// <summary>Watches the favourites and every device of the rooms while the page is shown (one watch, opened again when they change).</summary>
        void Subscribe()
        {
            var ids = new List<string>(favs);
            foreach (var r in rooms) ids.AddRange(r.EntityIds);
            var set = new HashSet<string>(ids);
            if (set.SetEquals(watched) && watch != null) return;
            watch?.Dispose();
            watched = set;
            watch = HomeRepo.Watch(ids.Distinct().ToList(), Pushed);
        }

        /// <summary>A pushed state: the tile, the card and the row that show it, nothing else.</summary>
        void Pushed(EntityState s)
        {
            if (!HasBody()) return;
            int fi = HomePages.IndexOf(favs, s.Id);
            if (fi >= 0 && fi < tiles.Length) binder.Bind(tiles[fi], s.Id, BindFavorites);
            int ri = -1;
            for (int i = 0; i < rooms.Count && ri < 0; i++) if (rooms[i].EntityIds.Contains(s.Id)) ri = i;
            if (ri >= 0 && grid.CellFor(ri) is RoomCard card) BindCard(card, ri);
            if (!allMode) return;
            var d = devices.FirstOrDefault(x => x.Id == s.Id);
            // Only those that are on: a device that went on or off joins or leaves its column.
            if (onlyOn && d != null && d.On != HomeBoard.IsOn(s)) BindBoard(keep: true);
            else { board.Changed(s.Id); Subtitle(); }
        }

        // ---- opening -----------------------------------------------------------------------------------------------------

        void OpenTile(int i)
        {
            // The placeholder: the favourites page, which leads to every device and every scene (like Start's „Favoriten wählen ›“).
            if (i >= favs.Count) { OpenEdit(); return; }
            var id = favs[i];
            var sc = binder.Scene(id);
            if (sc != null) StartScene(sc); else OpenDevice(id);
        }

        /// <summary>A device's control page; [list] the rooms to find it in (its room's name is the page's title).</summary>
        void OpenDevice(string id, IReadOnlyList<Room> list = null)
        {
            var room = (list ?? rooms).FirstOrDefault(r => r.EntityIds.Contains(id)) ?? HomePages.WholeHome(id);
            var p = Host.Page(() => new ControlPage(Host));
            p.Bind(room, id);
            Host.Push(p);
        }

        /// <summary>Start's live card: the favourite's control page, or its scene's page.</summary>
        public void OpenFavorite(string id)
        {
            var known = binder.Scene(id);
            if (known != null) { OpenScene(known); return; }
            HomeRepo.SceneOf(id, sc =>
            {
                if (!HasBody()) return;
                if (sc != null) OpenScene(sc);
                else HomeRepo.Rooms(list => { if (HasBody()) OpenDevice(id, list ?? rooms); });
            });
        }

        void OpenScene(HomeRepo.Scene sc)
        {
            var p = Host.Page(() => new ScenePage(Host));
            p.Bind(sc, rooms.FirstOrDefault(r => r.Id == sc.RoomId));
            Host.Push(p);
        }

        /// <summary>A scene card or tile: the scene runs (the fairy says so); one that also switches things off asks first on its page.</summary>
        void StartScene(HomeRepo.Scene sc)
        {
            if (sc.Confirm) { OpenScene(sc); return; }
            Act.Fairy?.Wake();
            HomeRepo.Activate(sc, err =>
            {
                if (err != null) { Act.Say(err, 5); return; }
                Act.Say(T("home.scene_done", sc.Name), 3);
                if (HasBody()) BindLastScene();
            });
        }

        /// <summary>The favourites page („Favoriten bearbeiten ›“; Start's „Favoriten wählen ›“).</summary>
        public void OpenEdit() => Host.Push(Host.Page(() => new FavoritesPage(Host)));

        void Open(RoomCard c)
        {
            if (!(c.Payload is Room room)) return;
            // A room with one device opens its control at once (design: Schlafzimmer → 47).
            if (room.EntityIds.Count == 1)
            {
                var cp = Host.Page(() => new ControlPage(Host));
                cp.Bind(room, room.EntityIds[0]);
                Host.Push(cp);
                return;
            }
            var rp = Host.Page(() => new RoomPage(Host));
            rp.Bind(room);
            Host.Push(rp);
        }
    }

    /// <summary>
    /// Binds favourite tiles (Zuhause's Übersicht and its edit page; Android's FavoriteBinder): a device by its state
    /// (<see cref="HomeRepo"/>, pushed) and its room ("Wohnzimmer · Warmweiss"), a scene by <see cref="Scene"/> (a chosen one
    /// by its label, else one the home has, asked once per id; when found, `again` binds anew).
    /// </summary>
    sealed class FavoriteBinder
    {
        readonly Theme th;
        public IReadOnlyList<Room> Rooms = new Room[0];
        readonly Dictionary<string, HomeRepo.Scene> scenes = new Dictionary<string, HomeRepo.Scene>();
        readonly HashSet<string> asked = new HashSet<string>();

        public FavoriteBinder(Theme th) { this.th = th; }

        /// <summary>
        /// The scene behind favourite [id]: a chosen one (config home.scenes, whatever state its entity has: a switch used as
        /// „Gute Nacht“), one <see cref="HomeRepo.SceneOf"/> found, or an entity of a scene's kind; null for a device (or not
        /// known yet).
        /// </summary>
        public HomeRepo.Scene Scene(string id)
        {
            if (scenes.TryGetValue(id, out var found)) return found;
            var chosen = HomeRepo.ChosenScene(id);
            if (chosen != null) return chosen;
            var s = HomeRepo.State(id);
            return s != null && (s.Kind == DeviceKind.Scene || s.Kind == DeviceKind.Script) ? new HomeRepo.Scene(id, HomeRepo.Name(id)) : null;
        }

        public void Bind(FavoriteTile tile, string id, Action again)
        {
            var s = HomeRepo.State(id);
            var room = Rooms.FirstOrDefault(r => r.EntityIds.Contains(id));
            var sc = Scene(id);
            if (sc != null)
            {
                var l = sc.Members.Count == 0 ? T("home.scene") : sc.Members.Count == 1 ? T("home.scene_devices_one", 1) : T("home.scene_devices", sc.Members.Count);
                tile.Bind("home_scene", HomeViews.InkAlpha(th, 0x14), false, sc.Name, l, l, "", false, -1, scene: true);
                return;
            }
            // No state and in no room: perhaps a scene (the home's or a chosen one); asked once.
            if (s == null && room == null && asked.Add(id)) HomeRepo.SceneOf(id, f => { if (f != null) { scenes[id] = f; Ui.Post(again); } });
            var kind = s?.Kind ?? room?.Kind(id) ?? DeviceKind.Other;
            int level = s != null && s.Available && s.Controls.Contains(HomeFeature.Level) && s.Level != null
                ? (s.Active || kind == DeviceKind.Cover ? s.Level.Value : 0) : -1;
            var where = room?.Name ?? T("home.whole_home");
            tile.Bind(HomeViews.HomeIcon(kind), HomeViews.DiscFill(th, s, 0x14), HomeBoard.IsOn(s), HomeRepo.Name(id),
                HomePages.Join(" · ", where, Detail(s)), where, HomePages.DeviceValue(s), HomePages.StrongValue(s), level, scene: false);
        }

        /// <summary>No favourites yet: one tile that leads to the favourites page (every device and scene from there).</summary>
        public void Placeholder(FavoriteTile tile)
        {
            var line = T("home.fav_choose_line");
            tile.Bind("home_star_outline", HomeViews.InkAlpha(th, 0x14), false, T("home.fav_choose"), line, line, "", false, -1, scene: false);
        }

        /// <summary>The state after the room: a light's colour, "Heizen", whether the blinds are open ("offen").</summary>
        static string Detail(EntityState s)
        {
            if (s == null || !s.Available) return null;
            switch (s.Kind)
            {
                case DeviceKind.Cover:
                    return ((s.Level ?? (s.Active ? 100 : 0)) > 0 ? T("home.state.open") : T("home.state.closed")).ToLower(Core.I18n.Locale);
                case DeviceKind.Light: case DeviceKind.Climate: case DeviceKind.Media:
                    return s.Active ? s.Detail : null;
                default:
                    return null;
            }
        }
    }

    /// <summary>A room's devices and scenes (60; Android's RoomPage): one card per device (its kind as title when it is the only one), then "Szenen".</summary>
    sealed class RoomPage : StackPage
    {
        static readonly object ScenesCard = new object();
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly RecyclingGrid<HomeDeviceCard> grid;
        Room room;
        IReadOnlyList<string> ids = new string[0];
        IReadOnlyList<HomeRepo.Scene> scenes = new HomeRepo.Scene[0];
        IDisposable watch;
        int req;

        public RoomPage(IStackHost host) : base(host)
        {
            backItem = Back();
            head = Heading("", T("path", T("home.title"), T("home.devices")));
            Text(Th.Section, Th.Ink, 700, M, Px(320f), ContentW, text: T("home.devices_row"));
            float w = (ContentW - 3 * Th.CardGap) / 4;
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<HomeDeviceCard>(4, w, Px(320f), Th.CardGap, Px(344f), () =>
            {
                var c = new HomeDeviceCard(Th);
                c.Ok = () => Open(c);
                return c;
            }, BindCard);
            Put(grid, M - pad, Px(360f) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(360f), Px(320f), Px(344f)));
        }

        public override string Art => RoomArt.Of(Th, room?.Name);

        protected override IRecycling Content => grid;

        public override IFocusItem DefaultFocus() => grid.Ready() ? grid.CellFor(grid.FocusIndex) ?? (IFocusItem)backItem : backItem;

        public void Bind(Room r)
        {
            bool same = r.Id == room?.Id;
            room = r;
            ids = r.EntityIds;
            head.title.Set(r.Name);
            int n = ++req;
            if (!same) scenes = new HomeRepo.Scene[0];
            grid.SetCount(ids.Count + (scenes.Count == 0 ? 0 : 1), keepFocus: same);
            grid.Rebind();
            HomeRepo.Scenes(r.Id, s =>
            {
                if (n != req || s == null || !HasBody()) return;
                // The room's own scenes (the home tells their rooms); the card counts only those.
                scenes = HomeRepo.RoomScenes(s, r.Id);
                grid.SetCount(ids.Count + (scenes.Count == 0 ? 0 : 1));
                grid.Rebind();
            });
        }

        public override void OnShown()
        {
            watch?.Dispose();
            watch = HomeRepo.Watch(ids, s =>
            {
                int i = HomePages.IndexOf(ids, s.Id);
                if (i >= 0 && HasBody() && grid.CellFor(i) is HomeDeviceCard c) BindCard(c, i);
            });
            grid.Rebind();
        }

        public override void OnHidden()
        {
            watch?.Dispose();
            watch = null;
        }

        void BindCard(HomeDeviceCard c, int i)
        {
            var id = i < ids.Count ? ids[i] : null;
            if (id == null)
            {
                c.Payload = ScenesCard;
                c.Title = T("home.scenes");
                c.Value = scenes.Count > 0 ? scenes[0].Name : "";
                c.Detail = HomePages.NScenes(scenes.Count);
                return;
            }
            c.Payload = id;
            var s = HomeRepo.State(id);
            var kind = room?.Kind(id) ?? DeviceKind.Other;
            bool alone = ids.Count(x => room?.Kind(x) == kind) == 1;
            var name = HomeText.Name(s, kind);
            c.Title = alone || name == null ? HomeText.KindLabel(kind) : name;
            c.Value = HomeText.Value(s);
            // "Deckenlicht · An" under its kind, "Licht · An" under its name (render.py 60).
            var word = HomeText.StateWord(s);
            c.Detail = HomePages.Join(" · ", alone ? name : HomeText.KindLabel(kind), word.Length == 0 ? null : word);
        }

        void Open(HomeDeviceCard c)
        {
            var r = room;
            if (r == null) return;
            if (c.Payload is string id)
            {
                var p = Host.Page(() => new ControlPage(Host));
                p.Bind(r, id);
                Host.Push(p);
            }
            else if (c.Payload == ScenesCard)
            {
                var p = Host.Page(() => new ScenesPage(Host));
                p.Bind(r);
                Host.Push(p);
            }
        }
    }

    /// <summary>
    /// One device (render.py `home` 10/41 and `control` 61/62/79/80; Android's ControlPage): the room as title, the kind,
    /// the big value, the slider (Left/Right in 5 % steps) or the stepper (by the device's step), a line ("Warmweiß ·
    /// Deckenlicht") and the on/off action. Lights and fans: the action is primary at 620 and has the focus (one OK
    /// switches); blinds and media: the slider has it, the action is secondary at 740; heating: "−" has it, the action at
    /// 740 (primary while it is off, the stepper hidden). While held, the slider sends at most every <see cref="SendMs"/>
    /// and the final value on release (the shell's key-up).
    /// </summary>
    sealed class ControlPage : StackPage
    {
        /// <summary>A held slider sends at most this often (the design's rule: smooth, not a request per key repeat).</summary>
        public const long SendMs = 250;
        const long EditMs = 1200;
        readonly BackButton backItem;
        readonly BaselineText title, subtitle, value, line;
        readonly Slider slider;
        readonly KeyButton minus, plus;
        readonly TextButton primary, secondary;
        readonly FavoriteControl favorite;
        Room room;
        string id = "";
        IDisposable watch, sendLater, finalTarget;
        /// <summary>Until then the page keeps what the person set (pushes and binds do not move the slider back).</summary>
        long editUntil;
        long sentAt;
        object sent, pending;
        double target;
        /// <summary>A stepper's last value waits to go out (<see cref="FinalTarget"/>).</summary>
        bool finalPending;

        public ControlPage(IStackHost host) : base(host)
        {
            backItem = Back();
            title = Text(Th.Hero, Th.Ink, 700, M, Px(260f), ContentW * 0.6f);
            subtitle = Text(Th.BodyLarge, Th.Muted, 400, M, Px(310f), ContentW * 0.6f);
            value = Text(Th.Metric, Th.Ink, 400, M, Px(460f), ContentW * 0.6f);
            line = Text(Th.Body, Th.Ink, 400, M, Px(570f), ContentW * 0.6f);
            slider = new Slider(Th);
            minus = new KeyButton(Th, "−", Th.Surface, Th.Primary, Th.Symbol);
            plus = new KeyButton(Th, "+", Th.Surface, Th.Primary, Th.Symbol);
            primary = new TextButton(Th, "", primary: true);
            secondary = new TextButton(Th, "", primary: false);
            favorite = new FavoriteControl(this, Th, ContentW * 0.8f);
            this.PutSlider(slider, Th, M, Px(500f), Px(640f));
            Item(minus, M, Px(620f), Px(128f), Px(68f));
            Item(plus, M + Px(148f), Px(620f), Px(128f), Px(68f));
            Item(primary, M, Px(620f), Px(160f), Th.ButtonHeight);
            Item(secondary, M, Px(740f), Px(160f), Th.ButtonHeight);
            slider.OnStep = v => { Edited(); ShowLevel(v); Send(v); };
            slider.OnRelease = v => Flush(v);
            minus.Ok = () => StepTarget(-1);
            plus.Ok = () => StepTarget(1);
            primary.Ok = Toggle;
            secondary.Ok = Toggle;
            minus.Keys = k => k == "Down" && secondary.IsShown && RequestFocus(secondary);
            plus.Keys = k => k == "Down" && secondary.IsShown && RequestFocus(secondary);
            // Down from the slider: the action, not the favourite pill beside it that the geometry would pick (08).
            slider.Keys = k => k == "Down" && RequestFocus(primary.IsShown ? primary : secondary.IsShown ? secondary : null);
        }

        public override string Art => RoomArt.Of(Th, room?.Name);

        DeviceKind Kind => room != null && room.Kinds.TryGetValue(id, out var k) ? k : State?.Kind ?? DeviceKind.Other;

        EntityState State => HomeRepo.State(id);

        public override IFocusItem DefaultFocus()
        {
            var s = State;
            var k = Kind;
            if (s == null || !s.Available) return backItem;
            if (k == DeviceKind.Climate) return minus.Visibility ? minus : (IFocusItem)primary;
            if (k == DeviceKind.Cover || k == DeviceKind.Media) return slider.Visibility ? slider : VisibleButton();
            return VisibleButton();
        }

        /// <summary>The shown action, else the slider (Tizen: else "Zurück", so the view always has a focus).</summary>
        IFocusItem VisibleButton() =>
            primary.Visibility ? primary : secondary.Visibility ? secondary : slider.Visibility ? slider : (IFocusItem)backItem;

        public void Bind(Room r, string entity)
        {
            room = r;
            id = entity;
            editUntil = 0;
            sent = null;
            pending = null;
            // Nothing of the device shown before goes out to this one (the view is reused from the pool).
            sendLater?.Dispose();
            sendLater = null;
            finalTarget?.Dispose();
            finalTarget = null;
            finalPending = false;
            title.Set(r.Name);
            BindState();
            // The state arrives: the focus moves from "Zurück" (where it waited) to the control, not from where the person put it.
            if (State == null) HomeRepo.Fetch(new[] { entity }, (_, __) =>
            {
                if (id != entity || !HasBody()) return;
                BindState();
                var f = Act.Focused;
                if (IsShown && (f == null || ReferenceEquals(f, backItem) || !Ui.VisibleChain(f.View))) RequestFocus(DefaultFocus());
            });
        }

        public override void OnShown()
        {
            watch?.Dispose();
            watch = HomeRepo.Watch(new[] { id }, s => { if (s.Id == id && HasBody()) BindState(); });
            // Back from the edit page (a favourite removed there).
            favorite.Refresh();
        }

        public override void OnHidden()
        {
            watch?.Dispose();
            watch = null;
            // A value still waiting goes out now (to this device, before the view is reused).
            if (pending != null) { sendLater?.Dispose(); sendLater = null; Out(pending); }
            if (finalPending) { finalTarget?.Dispose(); finalTarget = null; finalPending = false; Flush(target); }
        }

        void BindState()
        {
            var s = State;
            var k = Kind;
            subtitle.Set(HomeText.KindLabel(k));
            bool editing = Idle.Clock() < editUntil;
            int? level = s != null && s.Controls.Contains(HomeFeature.Level) ? s.Level : null;
            bool stepper = s != null && s.Controls.Contains(HomeFeature.Target) && (s.Active || !s.Controls.Contains(HomeFeature.Toggle));
            Show(slider, level != null && s.Available);
            Show(minus, stepper && s.Available);
            Show(plus, stepper && s.Available);
            if (!editing)
            {
                if (level != null) slider.Value = level.Value;
                if (s?.Target != null) target = s.Target.Value;
                string v;
                if (s == null) v = "…";
                else if (k == DeviceKind.Climate && stepper) v = HomeText.Temperature(target, s.Unit);
                else if (level != null && (k == DeviceKind.Cover || k == DeviceKind.Media)) v = T("format.percent", level.Value);
                else if (level != null) v = s.Active ? T("format.percent", level.Value) : T("format.percent", 0);
                else v = HomeText.Value(s);
                value.Set(v);
            }
            line.Set(Describe(s));
            // The action: on/off by kind; lights and fans primary at 620, the others at 740 (primary while off: 80).
            bool canToggle = s != null && s.Available && s.Controls.Contains(HomeFeature.Toggle);
            string label;
            if (!canToggle) label = "";
            else if (k == DeviceKind.Cover) label = (level ?? (s.Active ? 100 : 0)) > 0 ? T("home.close") : T("home.open_cover");
            else if (k == DeviceKind.Climate) label = s.Active ? T("home.turn_off_kind", HomeText.KindLabel(k)) : T("home.turn_on_kind", HomeText.KindLabel(k));
            else label = s.Active ? T("home.turn_off") : T("home.turn_on");
            // render.py: the `home` page (lights) has its action at 620, the `control` pages (blinds, heating) at 740.
            bool lightLike = k != DeviceKind.Climate && (k != DeviceKind.Cover && k != DeviceKind.Media || !slider.Visibility);
            bool usePrimary = canToggle && (lightLike || k == DeviceKind.Climate && !stepper);
            var f = Act.Focused;
            bool had = ReferenceEquals(f, primary) || ReferenceEquals(f, secondary);
            Show(primary, usePrimary);
            Show(secondary, canToggle && !usePrimary);
            var b = usePrimary ? primary : secondary;
            b.Label = label;
            Resize(b, b.WidthFor());
            Move(b, M, Px(lightLike ? 620f : 740f));
            // 08: "☆ Zu Favoriten" 20 px right of the action (where there is none: in its place), its hint below.
            favorite.Bind(id, s != null ? HomeText.Name(s, k) ?? HomeText.KindLabel(k) : HomeText.KindLabel(k));
            favorite.Place(canToggle ? M + b.WidthFor() + Px(20f) : M, Px(lightLike ? 620f : 740f));
            // The focus stays on the action when it changed its kind (heating switched off: "−" disappears).
            bool gone = f != null && !Ui.VisibleChain(f.View);
            if (IsShown && (had || gone) && b.Visibility && !b.Focused) RequestFocus(b);
            else if (IsShown && gone) RequestFocus(DefaultFocus());
        }

        static void Show(View v, bool on) { if (on) v.Show(); else v.Hide(); }

        /// <summary>"Warmweiß · Deckenlicht", "Position · Wohnzimmer", "Solltemperatur · Aktuell 20 °C".</summary>
        string Describe(EntityState s)
        {
            if (s == null) return "";
            if (!s.Available) return T("home.unavailable_line");
            var k = Kind;
            var name = HomeText.Name(s, k);
            switch (k)
            {
                case DeviceKind.Climate:
                    // Tizen: "Solltemperatur" only where there is one (a home that tells no target).
                    return HomePages.Join(" · ",
                        !s.Active && s.Controls.Contains(HomeFeature.Toggle) ? T("home.climate_off", HomeText.KindLabel(k)) : s.Target != null ? T("home.state.target") : null,
                        s.Current != null ? T("home.current", HomeText.Temperature(s.Current.Value, s.Unit)) : null);
                case DeviceKind.Cover:
                    return HomePages.Join(" · ", HomeText.StateWord(s), room?.Name);
                default:
                    return HomePages.Join("  ·  ", s.Active && k == DeviceKind.Light ? s.Detail : null, name ?? room?.Name);
            }
        }

        void Edited() => editUntil = Idle.Clock() + EditMs;

        void ShowLevel(int level) => value.Set(T("format.percent", level));

        void StepTarget(int d)
        {
            var s = State;
            if (s == null) return;
            double step = s.Step ?? 0.5;
            double v = Math.Max(s.Min ?? double.NegativeInfinity, Math.Min(s.Max ?? double.PositiveInfinity, target + d * step));
            if (v == target) return;
            target = v;
            Edited();
            value.Set(HomeText.Temperature(v, s.Unit));
            Send(v);
            // A press is a release too: the last value goes out once the presses stop.
            finalTarget?.Dispose();
            finalPending = true;
            finalTarget = MainTimer.After(SendMs, FinalTarget);
        }

        void FinalTarget()
        {
            finalTarget = null;
            finalPending = false;
            Flush(target);
        }

        /// <summary>At most every <see cref="SendMs"/> while the value changes; the rest waits for the next slot.</summary>
        void Send(object v)
        {
            long now = Idle.Clock();
            sendLater?.Dispose();
            sendLater = null;
            if (now - sentAt >= SendMs) Out(v);
            else { pending = v; sendLater = MainTimer.After(SendMs - (now - sentAt), SendPending); }
        }

        void SendPending()
        {
            sendLater = null;
            if (pending != null) Out(pending);
        }

        /// <summary>The key was let go: the final value (unless it went out already).</summary>
        void Flush(object v)
        {
            sendLater?.Dispose();
            sendLater = null;
            Edited();
            if (!Equals(v, sent)) Out(v);
        }

        void Out(object v)
        {
            pending = null;
            sent = v;
            sentAt = Idle.Clock();
            var e = id;
            if (v is int i) HomeRepo.SetLevel(e, i, err => Act.Say(err, 5));
            else if (v is double t) HomeRepo.SetTarget(e, t, err => Act.Say(err, 5));
        }

        void Toggle()
        {
            var s = State;
            if (s == null) return;
            editUntil = 0;
            bool on = Kind == DeviceKind.Cover ? (s.Level ?? (s.Active ? 100 : 0)) == 0 : !s.Active;
            HomeRepo.Turn(id, on, err => Act.Say(err, 5));
        }
    }

    /// <summary>
    /// „☆ Zu Favoriten“ / „★ In Favoriten“ on a device's or a scene's page (08; Android's FavoriteControl): a secondary pill
    /// (64 px, body, bold, `surface`, at least 268 wide) beside the main action and one line under it ("Deckenlicht
    /// erscheint auf Zuhause unter Favoriten. OK entfernt es wieder."). With six favourites already that line is a link,
    /// „Höchstens 6 Favoriten · bearbeiten ›“ (the edit page); OK on „Zu Favoriten“ then moves the focus to it.
    /// </summary>
    sealed class FavoriteControl
    {
        readonly StackPage page;
        readonly Theme th;
        readonly IconPill pill;
        readonly BaselineText hint;
        readonly ChoicePill full;
        string id = "", name = "";

        public FavoriteControl(StackPage page, Theme th, float hintW, int hintLines = 1)
        {
            this.page = page;
            this.th = th;
            pill = page.Item(new IconPill(th, T("home.fav_add"), "home_star_outline", th.Body, th.Px(26f), th.Px(32f), th.Px(12f), th.Px(32f),
                th.Surface, bold: true), 0f, 0f, th.Px(268f), th.ButtonHeight);
            hint = page.Text(th.Body, th.Muted, 400, 0f, 0f, hintW, maxLines: hintLines);
            full = new ChoicePill(th, T("home.fav_full"), 0, size: th.Body, inset: th.Px(16f));
            page.Item(full, 0f, 0f, Basics.Measure(full.Label, th.Body, 600) + th.Px(32f), th.Px(44f));
            full.Hide();
            pill.Ok = Toggle;
            full.Ok = () => page.Host.Push(page.Host.Page(() => new FavoritesPage(page.Host)));
        }

        /// <summary>The device or scene [entity] (its [label] in the line).</summary>
        public void Bind(string entity, string label)
        {
            id = entity;
            name = label;
            Refresh();
        }

        /// <summary>The pill's shape at [x], [y]; the line starts at [textX], its baseline 130 px below the pill's top (08: 620 → 750).</summary>
        public void Place(float x, float y, float textX = -1f)
        {
            if (textX < 0) textX = th.Margin;
            page.Move(pill, x, y);
            float b = y + th.Px(130f);
            hint.Place(textX, b, hint.Width);
            // The link's text on the same baseline and edge (its pill reaches 16 px further left, render.py's links).
            page.Move(full, textX - th.Px(16f), b - th.Body * 0.36f - th.Px(22f));
        }

        /// <summary>The pill and the line for the favourites as they are now (also after the edit page changed them).</summary>
        public void Refresh()
        {
            if (id.Length == 0) return;
            var favs = HomeRepo.Favorites();
            bool inFav = favs.Contains(id);
            pill.Label = inFav ? T("home.fav_in") : T("home.fav_add");
            pill.Icon = inFav ? "home_star" : "home_star_outline";
            page.Resize(pill, Math.Max(pill.WidthFor(), th.Px(268f)));
            bool isFull = !inFav && favs.Count >= HomeFavorites.Max;
            if (isFull) { full.Show(); hint.Hide(); } else { full.Hide(); hint.Show(); }
            hint.Set(inFav ? T("home.fav_in_hint", name) : T("home.fav_add_hint", name));
        }

        void Toggle()
        {
            if (HomeRepo.IsFavorite(id)) HomeRepo.RemoveFavorite(id);
            else if (HomeRepo.AddFavorite(id) == HomeFavorites.Added.Full)
            {
                Refresh();
                if (Ui.VisibleChain(full)) Basics.RequestFocus(full);
                return;
            }
            Refresh();
        }
    }

    /// <summary>
    /// „Favoriten bearbeiten“ (Zuhause's „Favoriten bearbeiten ›“, a full list's link; Android's FavoritesPage): the
    /// favourites as on Zuhause (one row of tiles at 350) with „Entfernen“ under each. OK picks a tile up (`primary`), the
    /// arrows move it (Left/Up one place earlier, Right/Down one later), OK puts it down; the order is stored then, and
    /// when the view is left with one still picked up. The ways to add one: „Alle Geräte“ and „Szenen“ (owner 2026-11-28:
    /// scenes are favourites too; there OK opens a device's or a scene's page with „☆ Zu Favoriten“), under „Weitere
    /// hinzufügen“, or under the sentence while there are none; with six, none.
    /// </summary>
    sealed class FavoritesPage : StackPage
    {
        readonly BaselineText count, hint, empty, addTitle;
        readonly FavoriteTile[] tiles = new FavoriteTile[HomeFavorites.Max];
        readonly IconPill[] removes = new IconPill[HomeFavorites.Max];
        readonly TextButton allButton, scenesButton;
        readonly FavoriteBinder binder;
        IReadOnlyList<string> list = new string[0];
        /// <summary>The home has scenes to offer („Szenen“ shows then).</summary>
        bool hasScenes;
        int picked = -1;
        IDisposable watch;

        public FavoritesPage(IStackHost host) : base(host)
        {
            Back();
            Heading(T("home.edit_title"), T("path", T("home.title"), T("home.favorites")));
            Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW * 0.6f, text: T("home.favorites"));
            count = Text(Th.Caption, Th.Muted, 400, Right, Px(310f), Px(400f), align: HorizontalAlignment.End);
            float tileW = (ContentW - (HomeFavorites.Max - 1) * Th.CardGap) / HomeFavorites.Max;
            for (int i = 0; i < HomeFavorites.Max; i++)
            {
                int k = i;
                tiles[i] = Item(new FavoriteTile(Th) { Ok = () => Pick(k) }, M + i * (tileW + Th.CardGap), Px(350f), tileW, Px(190f));
                var p = new IconPill(Th, T("home.remove"), "home_remove", Th.Caption, Px(22f), Px(18f), Px(10f), Px(22f), Th.Calm);
                float w = p.WidthFor();
                p.Ok = () => Remove(k);
                removes[i] = Item(p, M + i * (tileW + Th.CardGap) + (tileW - w) / 2, Px(564f), w, Px(48f));
                // Carrying a tile: the arrows move it (and only it) until OK puts it down.
                tiles[i].Keys = key => picked == k && Carry(key);
            }
            hint = Text(Th.Body, Th.Muted, 400, M, Px(690f), ContentW);
            empty = Text(Th.BodyLarge, Th.Muted, 400, M, Px(390f), ContentW, text: T("home.edit_empty"));
            addTitle = Text(Th.Section, Th.Ink, 700, M, Px(790f), ContentW * 0.6f, text: T("home.fav_more"));
            allButton = new TextButton(Th, T("home.all"), primary: true);
            scenesButton = new TextButton(Th, T("home.scenes"), primary: false);
            binder = new FavoriteBinder(Th);
            Item(allButton, M, Px(440f), allButton.WidthFor(), Th.ButtonHeight);
            Item(scenesButton, M + allButton.WidthFor() + Px(20f), Px(440f), scenesButton.WidthFor(), Th.ButtonHeight);
            allButton.Ok = () => HomePages.ShowAllDevices(Act);
            scenesButton.Ok = () =>
            {
                var p = Host.Page(() => new ScenesPage(Host));
                p.Bind(null);
                Host.Push(p);
            };
        }

        public override string Art => Th.Pages.TryGetValue("home", out var a) ? a : null;

        public override IFocusItem DefaultFocus() => list.Count == 0 ? (IFocusItem)allButton : tiles[0];

        public override void OnShown()
        {
            picked = -1;
            list = HomeRepo.Favorites();
            HomeRepo.Rooms(r => { if (r != null && HasBody()) { binder.Rooms = r; BindTiles(); } });
            HomeRepo.Scenes(null, s => { hasScenes = s != null && s.Count > 0; BindTiles(); });
            BindTiles();
            watch?.Dispose();
            watch = HomeRepo.Watch(list, s =>
            {
                int i = HomePages.IndexOf(list, s.Id);
                if (i >= 0 && HasBody()) binder.Bind(tiles[i], s.Id, BindTiles);
            });
        }

        public override void OnHidden()
        {
            Drop();
            watch?.Dispose();
            watch = null;
        }

        void BindTiles()
        {
            if (!HasBody()) return;
            for (int i = 0; i < tiles.Length; i++)
            {
                var id = i < list.Count ? list[i] : null;
                if (id == null) { tiles[i].Hide(); removes[i].Hide(); } else { tiles[i].Show(); removes[i].Show(); }
                tiles[i].Picked = i == picked;
                if (id != null) binder.Bind(tiles[i], id, BindTiles);
            }
            bool none = list.Count == 0, full = list.Count >= HomeFavorites.Max;
            count.Set(T("home.n_of_max", list.Count, HomeFavorites.Max));
            if (none) empty.Show(); else empty.Hide();
            if (none || full) addTitle.Hide(); else addTitle.Show();
            // The ways to add: under the sentence without favourites, under „Weitere hinzufügen“ with some, none with six.
            float y = Px(none ? 440f : 830f);
            Move(allButton, M, y);
            Move(scenesButton, M + allButton.WidthFor() + Px(20f), y);
            if (full) allButton.Hide(); else allButton.Show();
            if (full || !hasScenes) scenesButton.Hide(); else scenesButton.Show();
            hint.Set(none ? "" : picked >= 0 ? T("home.edit_moving", Label(list[picked])) : T("home.edit_hint"));
        }

        string Label(string id) => binder.Scene(id)?.Name ?? HomeRepo.Name(id);

        /// <summary>OK on a tile: picks it up, or puts the one carried down.</summary>
        void Pick(int i)
        {
            if (picked == i) { Drop(); return; }
            if (picked >= 0 || i >= list.Count) return;
            picked = i;
            BindTiles();
        }

        /// <summary>An arrow while a tile is carried: it moves one place (and the focus with it); the row is not left.</summary>
        bool Carry(string key)
        {
            int d = key == "Left" || key == "Up" ? -1 : key == "Right" || key == "Down" ? 1 : 0;
            if (d == 0) return false;
            int to = Math.Max(0, Math.Min(list.Count - 1, picked + d));
            if (to != picked)
            {
                list = HomeFavorites.Move(list, picked, to);
                picked = to;
                BindTiles();
                RequestFocus(tiles[to]);
            }
            return true;
        }

        /// <summary>Puts the carried tile down and stores the order.</summary>
        void Drop()
        {
            if (picked < 0) return;
            picked = -1;
            HomeRepo.SetFavorites(list);
            BindTiles();
        }

        void Remove(int i)
        {
            Drop();
            if (i >= list.Count) return;
            var id = list[i];
            list = HomeFavorites.Remove(list, id);
            HomeRepo.SetFavorites(list);
            BindTiles();
            // The focus stays in the row: "Entfernen" at the same place, else the last one, else "Alle Geräte".
            RequestFocus(list.Count == 0 ? (IFocusItem)allButton : removes[Math.Min(i, list.Count - 1)]);
        }
    }

    /// <summary>
    /// The scenes (30; Android's ScenesPage): picture cards in the grid of five like the design (<see cref="CoverGrid{C}"/>),
    /// the design's tile art; OK opens the scene's page.
    /// </summary>
    sealed class ScenesPage : StackPage
    {
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText rowTitle;
        readonly CoverGrid<MediaCard> covers;
        readonly RecyclingGrid<MediaCard> grid;
        readonly StatusBlock status;
        Room room;
        IReadOnlyList<HomeRepo.Scene> scenes = new HomeRepo.Scene[0];
        int req;

        public ScenesPage(IStackHost host) : base(host)
        {
            backItem = Back();
            head = Heading(T("home.scenes"), "");
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW, text: T("home.scenes_row"));
            // render.py "grid": 200 px tall cards from y 350, rows 270 apart.
            covers = new CoverGrid<MediaCard>(this, Th, Px(350f), Px(200f), Px(70f), () =>
            {
                var c = new MediaCard(Th);
                c.Ok = () => Open(c);
                return c;
            }, BindCell);
            grid = covers.Grid;
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
        }

        public override string Art => Th.Pages.TryGetValue("home.scenes", out var a) ? a : "landscape";

        protected override IRecycling Content => status.Visibility ? null : grid;

        public override IFocusItem DefaultFocus()
        {
            if (status.Visibility) return status.Primary;
            return grid.Ready() ? grid.CellFor(grid.FocusIndex) ?? (IFocusItem)backItem : backItem;
        }

        public void Bind(Room r)
        {
            bool same = r?.Id == room?.Id && scenes.Count > 0;
            room = r;
            head.subtitle.Set(T("path", r?.Name ?? T("home.title"), T("home.scenes")));
            int n = ++req;
            if (!same) { scenes = new HomeRepo.Scene[0]; grid.SetCount(0, keepFocus: false); }
            status.Hide();
            HomeRepo.Scenes(r?.Id, all =>
            {
                if (n != req || !HasBody()) return;
                // A room's scenes are its own where the home tells their rooms (the card on the room counts those).
                var s = all != null && r != null ? HomeRepo.RoomScenes(all, r.Id) : all;
                if (s == null || s.Count == 0)
                {
                    bool failed = s == null;
                    status.Bind(failed ? T("error.hero") : T("home.no_scenes"), failed ? HomeRepo.LastError ?? T("status.unreachable_text") : "", "",
                        failed ? T("action.retry") : T("common.back"), () => { if (failed) Bind(room); else Act.GoBack(); });
                    status.Show();
                    grid.Hide();
                    rowTitle.Hide();
                    if (IsShown) RequestFocus(status.Primary);
                    return;
                }
                scenes = s;
                grid.Show();
                rowTitle.Show();
                grid.SetCount(s.Count, keepFocus: same);
                grid.Rebind();
                if (IsShown && Unchosen()) Ui.Post(() => { if (IsShown) grid.FocusCurrent(); });
            });
        }

        void BindCell(MediaCard c, int i)
        {
            var s = i < scenes.Count ? scenes[i] : null;
            c.Payload = s;
            c.Title = s?.Name ?? "";
            c.Progress = -1f;
            c.LoadPicture(Th.TileArtUrl(i), (int)covers.CellW, (int)covers.CellH, f => c.Image = f);
        }

        void Open(MediaCard c)
        {
            if (!(c.Payload is HomeRepo.Scene s)) return;
            var p = Host.Page(() => new ScenePage(Host));
            p.Bind(s, room);
            Host.Push(p);
        }
    }

    /// <summary>
    /// A scene (56, 69, 71, 73; render.py `split-list`; Android's ScenePage): the info panel with its name, "Wohnzimmer ·
    /// Szene", what it does and "Szene aktivieren" (focused: one OK runs it), the devices it sets on the right (where the
    /// home tells them).
    /// </summary>
    sealed class ScenePage : StackPage
    {
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText hero, meta, description, rowsTitle;
        readonly TextButton action;
        readonly ListRow[] rows = new ListRow[5];
        /// <summary>08 for scenes: under "Szene aktivieren" (the panel is too narrow beside it), its line in two lines of the panel.</summary>
        readonly FavoriteControl favorite;
        HomeRepo.Scene scene;
        Room room;
        bool busy;

        public ScenePage(IStackHost host) : base(host)
        {
            Back();
            head = Heading("", T("path", T("home.title"), T("home.scene")));
            Put(new PanelSurface(Th.Panel, Th.PanelRadius), M, Px(278f), Px(570f), Px(540f));
            hero = Text(Th.DisplaySmall, Th.Ink, 700, M + Px(36f), Px(350f), Px(498f));
            meta = Text(Th.Body, Th.Muted, 400, M + Px(36f), Px(398f), Px(498f));
            description = Text(Th.Body, Th.Ink, 400, M + Px(36f), Px(453f), Px(498f), maxLines: 2);
            action = new TextButton(Th, T("home.activate"), primary: true);
            float listX = M + Px(646f);
            rowsTitle = Text(Th.Section, Th.Ink, 700, listX, Px(302f), Right - listX, text: T("home.devices_short"));
            for (int i = 0; i < rows.Length; i++)
                rows[i] = Item(new ListRow(Th) { CanFocus = false }, listX, Px(332f + i * 100f), Right - listX, Px(82f));
            favorite = new FavoriteControl(this, Th, Px(498f), hintLines: 2);
            Item(action, M + Px(36f), Px(520f), action.WidthFor(), Th.ButtonHeight);
            action.Ok = Run;
            favorite.Place(M + Px(36f), Px(604f), M + Px(36f));
        }

        /// <summary>Back from the edit page (a favourite removed there).</summary>
        public override void OnShown() => favorite.Refresh();

        public override string Art => RoomArt.Of(Th, room?.Name);

        public override IFocusItem DefaultFocus() => action;

        public void Bind(HomeRepo.Scene s, Room r)
        {
            scene = s;
            room = r;
            busy = false;
            head.title.Set(s.Name);
            hero.Set(s.Name);
            favorite.Bind(s.Id, s.Name);
            meta.Set(HomePages.Join(" · ", r?.Name, T("home.scene")));
            // Opened from all scenes (no room): the scene's own room where the home tells it ("Wohnzimmer · Szene", 69).
            if (r == null && s.RoomId != null) HomeRepo.Rooms(list =>
            {
                var own = list?.FirstOrDefault(x => x.Id == s.RoomId);
                if (own == null || !ReferenceEquals(scene, s) || !HasBody()) return;
                room = own;
                meta.Set(own.Name + " · " + T("home.scene"));
                Host.ArtChanged(this);
            });
            description.Set(s.Confirm ? T("home.scene_confirm_text") : T("home.scene_text"));
            // What it sets, by the members' names (none for a script).
            HomeRepo.SceneDevices(s, devices =>
            {
                if (!ReferenceEquals(scene, s) || !HasBody()) return;
                if (devices.Count == 0) rowsTitle.Hide(); else rowsTitle.Show();
                for (int i = 0; i < rows.Length; i++)
                {
                    rows[i].Title = i < devices.Count ? devices[i] : "";
                    if (i < devices.Count) rows[i].Show(); else rows[i].Hide();
                }
            });
        }

        void Run()
        {
            var s = scene;
            if (s == null || busy) return;
            busy = true;
            Act.Fairy?.Wake();
            HomeRepo.Activate(s, err =>
            {
                busy = false;
                if (err != null) { Act.Say(err, 5); return; }
                // Left meanwhile (Back, another page): the scene ran, no confirmation over whatever shows now.
                if (!ReferenceEquals(scene, s) || !IsShown) return;
                var done = Host.Page(() => new SceneDonePage(Host));
                done.Bind(s, room);
                if (Host is StackScreen stack) stack.Replace(done); else Host.Push(done);
            });
        }
    }

    /// <summary>
    /// The confirmation (57, 70, 72, 74; render.py `status`; Android's SceneDonePage): "Szene aktiviert", "Filmabend ·
    /// Wohnzimmer", Fertig (back to the scenes) and "Geräte ansehen" (the room's devices), the devices it set as plain cards.
    /// </summary>
    sealed class SceneDonePage : StackPage
    {
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly StatusBlock status;
        Room room;
        HomeRepo.Scene shownScene;

        public SceneDonePage(IStackHost host) : base(host)
        {
            Back();
            head = Heading("", T("path", T("home.title"), T("home.scene")));
            status = new StatusBlock(Th);
            Add(status);
        }

        public override string Art => RoomArt.Of(Th, room?.Name);

        /// <summary>The confirmation belongs to its moment: leaving Zuhause (the Menu key) takes it off the stack.</summary>
        public override bool Transient => true;

        public override IFocusItem DefaultFocus() => status.Primary;

        public void Bind(HomeRepo.Scene s, Room r)
        {
            room = r;
            head.title.Set(s.Name);
            shownScene = s;
            HomeRepo.SceneDevices(s, devices =>
            {
                if (!ReferenceEquals(shownScene, s) || !HasBody()) return;
                status.Bind(T("home.scene_activated"), HomePages.Join(" · ", s.Name, r?.Name), T("home.scene_done_text"),
                    T("home.done"), () => Act.GoBack(),
                    r != null ? T("home.show_devices") : "", ShowDevices,
                    devices.Count == 0 ? "" : T("home.devices_short"), devices.Select(d => (d, (Action)(() => { }))).ToList());
            });
        }

        /// <summary>Back to the room's devices (the page below the scenes), else the room's page anew.</summary>
        void ShowDevices()
        {
            var r = room;
            if (r == null) return;
            if (Host is StackScreen stack && stack.PopTo<RoomPage>()) return;
            var p = Host.Page(() => new RoomPage(Host));
            p.Bind(r);
            Host.Push(p);
        }
    }
}
