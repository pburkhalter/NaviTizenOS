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

namespace Navi.Pages
{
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
            backItem = this.Back();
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
            // The six tiles in a step of their own when built ahead (Basics.Ahead: Zuhause's build was ≈ 120 ms of DALi work
            // on the Q60R by the preview's counts); they exist before any data is bound or the page shows.
            Basics.Ahead(() =>
            {
                for (int i = 0; i < HomeFavorites.Max; i++)
                {
                    int k = i;
                    tiles[i] = overview.Item(new FavoriteTile(Th) { Ok = () => OpenTile(k) }, M + i * (tileW + Th.CardGap), Px(350f), tileW, Px(190f));
                }
            });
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
            overview.Put(grid, M - pad, Px(RowTop) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(RowTop)));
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
            if (favs.Count > 0 && tiles[0] != null) return tiles[0];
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
                if (tiles[i] == null) continue; // still to be built ahead (Basics.Ahead): bound when the page shows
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
            overview.Refade();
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
            if (fi >= 0 && fi < tiles.Length && tiles[fi] != null) binder.Bind(tiles[fi], s.Id, BindFavorites);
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
}
