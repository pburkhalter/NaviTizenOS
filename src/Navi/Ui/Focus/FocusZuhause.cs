using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Zuhause in Fokus (Android's ui/focus/FocusZuhause.kt; docs/designs.md → Fokus; mockups zuhause*.png): its own
    /// Übersicht (<see cref="FocusHomeOverview"/>: the favourites as calm tiles, the scenes, the rooms as large pictures) and
    /// its own views behind it — a room, a device's control, the scenes and a scene's question, Alle Geräte, the favourites'
    /// edit page, the overview's visibility page (the header's views tool). The data and the actions are Klar's (HomeRepo).
    /// </summary>
    sealed class FocusZuhauseScreen : StackScreen
    {
        readonly FocusHomeOverview home;

        public FocusZuhauseScreen(IPageHost host, Theme th) : base(host, th)
        {
            home = new FocusHomeOverview(this);
            Begin(home);
            Likely(() => new FocusRoomPage(this), near: true);
            Likely(() => new FocusControlPage(this), near: true);
            Likely(() => new FocusScenePage(this), near: true);
            Likely(() => new FocusFavoritesPage(this), near: true);
            Likely(() => new FocusScenesPage(this), near: true);
            Likely(() => new FocusHomeAllPage(this), near: true);
            Likely(() => new FocusHomeVisibilityPage(this), near: true);
        }

        public override string Key => "home";

        /// <summary>Built ahead (idle after start): the rooms are asked now (no watch until the page shows).</summary>
        public override void Prepare() => home.Load(force: false);

        /// <summary>A favourite's page over the Übersicht (Start's live card, the API): its control or its scene's question.</summary>
        public void OpenFavorite(string id)
        {
            PopToFirst();
            home.OpenFavorite(id);
        }

        /// <summary>The favourites' edit page over the Übersicht (Start's „Favoriten wählen ›“).</summary>
        public void OpenFavorites()
        {
            PopToFirst();
            home.OpenEdit();
        }

        /// <summary>
        /// The API's view: "overview", "all" (Alle Geräte), "favorites" (the edit page). Tizen: Start's live card reaches a
        /// favourite through <see cref="ShowItem"/> and the edit page through "favorites" (Start names no design's screen).
        /// </summary>
        public override bool ShowView(string view)
        {
            switch (view)
            {
                case "all": PopToFirst(); home.OpenAll(); return true;
                case "favorites": OpenFavorites(); return true;
                case "overview": PopToFirst(); return true;
                default: return false;
            }
        }

        /// <summary>A favourite's (an entity's) page over the Übersicht.</summary>
        public override bool ShowItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return false;
            OpenFavorite(itemId);
            return true;
        }
    }

    /// <summary>
    /// Zuhause's Übersicht in Fokus (Android's FocusHomeOverview): „Favoriten“ with up to six calm tiles (and „Bearbeiten“),
    /// or „Favoriten wählen ›“ without any; the scenes as a row of pictures under „Szenen ›“; the rooms under „Räume ›“ as
    /// large pictures, four across, the focused room's picture as the page's colour field. Scenes and rooms the person hid
    /// (config home.hiddenOverview; the header's views tool → <see cref="FocusHomeVisibilityPage"/>) stay out. While shown it
    /// watches the favourites and the rooms' devices: a push binds the one tile or card that shows the device.
    /// </summary>
    sealed class FocusHomeOverview : StackPage
    {
        const float RoomH = 288f, Gap = 24f;
        readonly Dictionary<string, HomeRepo.Scene> foundScenes = new Dictionary<string, HomeRepo.Scene>();
        readonly HashSet<string> asked = new HashSet<string>();
        IReadOnlyList<Room> rooms = new Room[0], visibleRooms = new Room[0];
        IReadOnlyList<HomeRepo.Scene> scenes = new HomeRepo.Scene[0];
        IReadOnlyList<string> favs = new string[0];
        IDisposable watch, loadingLater;
        HashSet<string> watched = new HashSet<string>();
        bool shown;
        int req;
        long loadedAt;
        Room focusedRoom;
        /// <summary>The art each card shows (a card rebound to another room of the same picture keeps it).</summary>
        readonly Dictionary<MediaCard, string> shownArt = new Dictionary<MediaCard, string>();

        readonly BaselineText favLabel;
        readonly FButton edit, chooseFavorites;
        readonly FavTile[] tiles = new FavTile[HomeFavorites.Max];
        readonly RowLink roomsLink;
        readonly FocusSceneRow sceneRow;
        readonly float cardW;
        readonly RecyclingGrid<MediaCard> grid;
        readonly FocusStatus status;
        bool statusShown, loadingShown;

        public FocusHomeOverview(IStackHost host) : base(host)
        {
            float gap = Px(Gap);
            favLabel = Text(Px(21f), Th.Muted, 500, M, Px(178f), ContentW * 0.5f, text: T("home.favorites"));
            edit = new FButton(Th, T("focus.home.edit"));
            chooseFavorites = new FButton(Th, T("home.fav_choose") + "  ›", centred: true);
            float tileW = (ContentW - (HomeFavorites.Max - 1) * gap) / HomeFavorites.Max;
            for (int i = 0; i < tiles.Length; i++)
            {
                int k = i;
                tiles[i] = Item(new FavTile(Th) { Ok = () => OpenTile(k) }, M + i * (tileW + gap), Px(200f), tileW, Px(136f));
            }
            roomsLink = new RowLink(Th, T("focus.home.rooms") + "  ›");
            sceneRow = new FocusSceneRow(Th, ContentW, 4, 214f, sc => AskScene(sc), () =>
            {
                var p = Host.Page(() => new FocusScenesPage(Host));
                p.Bind(null);
                Host.Push(p);
            });
            float bh = Px(44f), editW = edit.WantedWidth(bh);
            Item(edit, Right - editW, Px(146f), editW, bh);
            edit.Ok = OpenEdit;
            float ch = Px(52f);
            Item(chooseFavorites, M + Px(155f), Px(146f), chooseFavorites.WantedWidth(ch), ch);
            chooseFavorites.Ok = OpenEdit;
            chooseFavorites.Keys = k => k == "Down" && (sceneRow.First() ?? (roomsLink.Visibility ? roomsLink : null)) is IFocusItem d && RequestFocus(d);
            sceneRow.AddTo(this, M, Px(373f));
            Item(roomsLink, M - Px(14f), Px(366f), roomsLink.WantedWidth, Px(44f));
            roomsLink.Ok = () => OpenAll(byRoom: true);
            roomsLink.Keys = k => k == "Down" && grid.FocusCurrent();
            cardW = (ContentW - 3 * gap) / 4;
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<MediaCard>(4, cardW, Px(RoomH), gap, Px(RoomH + 24f), () =>
            {
                var c = new MediaCard(Th) { Radius = Px(12f) };
                c.Ok = () => Open(c);
                return c;
            }, BindCard);
            grid.OnFocusIndex = i =>
            {
                var room = i >= 0 && i < visibleRooms.Count ? visibleRooms[i] : null;
                if (room != null && room != focusedRoom) { focusedRoom = room; Host.ArtChanged(this); }
            };
            Put(grid, M - pad, Px(419f) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(419f), Px(RoomH), Px(RoomH + 24f)));
            status = new FocusStatus(Th);
            Add(status);
            status.Hide();
            PluginRegistry.Config?.OnChange(host, () =>
            {
                if (!shown || !HasBody() || statusShown || loadingShown) return;
                if (!favs.SequenceEqual(HomeRepo.Favorites())) { BindFavorites(); Subscribe(); }
                BindShelves();
            });
        }

        /// <summary>The colour field of the room in focus (the living room before any).</summary>
        public override string Art => RoomArt.Of(Th, focusedRoom?.Name);

        /// <summary>„Übersicht anpassen“: which scenes and rooms show here (the header's views tool).</summary>
        public override Action Looks => () =>
        {
            var p = Host.Page(() => new FocusHomeVisibilityPage(Host));
            p.Bind(rooms, scenes);
            Host.Push(p);
        };

        public override IFocusItem DefaultFocus()
        {
            if (statusShown) return status.Primary.Visibility ? status.Primary : null;
            if (chooseFavorites.Visibility) return chooseFavorites;
            if (tiles[0].Visibility) return tiles[0];
            return (IFocusItem)sceneRow.First() ?? (grid.Ready() ? grid.CellFor(grid.FocusIndex) : null);
        }

        public override void OnShown()
        {
            shown = true;
            BindFavorites();
            if (!statusShown && !loadingShown) BindShelves();
            Load(force: Idle.Clock() - loadedAt > 60_000 && rooms.Count > 0);
        }

        public override void OnHidden()
        {
            shown = false;
            watch?.Dispose();
            watch = null;
            watched = new HashSet<string>();
        }

        /// <summary>The rooms (cached answers at once) and, while shown, one watch over the favourites and the rooms' devices.</summary>
        public void Load(bool force)
        {
            int r = ++req;
            var h = HomeRepo.Status();
            if (h == null)
            {
                ShowStatus(T("home.none.hero"), T("status.no_service"), T("home.none_text"), T("settings.cat.services_access"),
                    () => Act.Kit.OpenServices(Act));
                return;
            }
            if (!h.Ready)
            {
                ShowStatus(T("home.none.hero"), h.Text, T("home.none_text"), T("status.setup", h.Name), () => Act.Open(h.SetupRoute));
                return;
            }
            loadingLater?.Dispose();
            loadingLater = MainTimer.After(150, () => { if (HasBody() && r == req && rooms.Count == 0 && !statusShown) ShowLoading(); });
            HomeRepo.Rooms(list =>
            {
                if (r != req || !HasBody()) return;
                loadingLater?.Dispose();
                loadingLater = null;
                loadedAt = Idle.Clock();
                if (list == null)
                {
                    if (!HomeRepo.Ready()) { Load(force: false); return; }
                    ShowStatus(T("error.hero"), T("status.unreachable", h.Name), HomeRepo.LastError ?? T("status.unreachable_text"),
                        T("action.retry"), () => Load(force: true), T("action.setup"), () => Act.Open(h.SetupRoute));
                    return;
                }
                rooms = list;
                bool was = statusShown || loadingShown;
                statusShown = loadingShown = false;
                status.Hide();
                ShowOverview(true);
                BindFavorites();
                BindShelves();
                if (shown) Subscribe();
                if (was && Waiting()) FocusDefault();
                HomeRepo.Scenes(null, found =>
                {
                    if (r != req || !HasBody() || found == null) return;
                    scenes = found;
                    BindShelves();
                    if (Waiting()) FocusDefault();
                });
            }, force);
        }

        /// <summary>The focus waits for the content: nowhere, or on a status view that went.</summary>
        bool Waiting()
        {
            if (!HasBody() || !Visibility || !ReferenceEquals(Act.Current, Host)) return false;
            var f = Act.Focused;
            return f == null || !Ui.VisibleChain(f.View) || ReferenceEquals(f, status.Primary);
        }

        void BindShelves()
        {
            var config = PluginRegistry.Config;
            var hiddenRooms = config?.HiddenHomeItems(Config.HomeShelf.Rooms) ?? new HashSet<string>();
            var nextRooms = rooms.Where(x => !hiddenRooms.Contains(x.Id)).ToList();
            if (!nextRooms.SequenceEqual(visibleRooms))
            {
                visibleRooms = nextRooms;
                grid.SetCount(visibleRooms.Count);
                grid.Rebind();
                if (focusedRoom != null && !visibleRooms.Contains(focusedRoom))
                {
                    focusedRoom = null;
                    Host.ArtChanged(this);
                }
            }
            bool anyRooms = visibleRooms.Count > 0 && !statusShown && !loadingShown;
            grid.Show(anyRooms);
            roomsLink.Show(anyRooms);
            var hiddenScenes = config?.HiddenHomeItems(Config.HomeShelf.Scenes) ?? new HashSet<string>();
            sceneRow.Bind(scenes.Where(s => !hiddenScenes.Contains(s.Id)).ToList());
            if (statusShown || loadingShown) sceneRow.Hide();
            LayoutRows();
        }

        /// <summary>The scenes under the favourites (higher without favourites), the rooms under the scenes.</summary>
        void LayoutRows()
        {
            float b = favs.Count == 0 ? 222f : 373f;
            sceneRow.MoveTo(Px(b));
            float offset = sceneRow.Visibility ? sceneRow.HeightUnits + 36f : 0f;
            Move(roomsLink, M - Px(14f), Px(b + offset));
            float top = Px(b + offset + 66f);
            int pad = Basics.RimPad(Th);
            int y = (int)(top - pad);
            if (grid.PositionY != y) grid.PositionY = y;
            grid.SetSize((int)(ContentW + 2 * pad), (int)Basics.RowsHeight(Th, top, Px(RoomH), Px(RoomH + 24f)));
        }

        void ShowLoading()
        {
            loadingShown = true;
            status.Bind(T("home.loading"), T("loading.wait"), "", "", null);
            ShowOverview(false);
            status.Show();
        }

        void ShowStatus(string hero, string meta, string text, string action, Action onAction, string second = "", Action onSecond = null)
        {
            statusShown = true;
            loadingShown = false;
            status.Bind(hero, meta, text, action, onAction, second, onSecond);
            ShowOverview(false);
            status.Show();
            var f = Act.Focused;
            if (IsShown && (f == null || !Ui.VisibleChain(f.View))) RequestFocus(status.Primary);
        }

        void ShowOverview(bool on)
        {
            favLabel.Show(on);
            if (!on)
            {
                foreach (View v in new View[] { grid, roomsLink, edit, chooseFavorites, sceneRow }) v.Hide();
                foreach (var t in tiles) t.Hide();
            }
        }

        void BindFavorites()
        {
            favs = HomeRepo.Favorites();
            bool ready = !statusShown && !loadingShown;
            edit.Show(ready && favs.Count > 0);
            chooseFavorites.Show(ready && favs.Count == 0);
            for (int i = 0; i < tiles.Length; i++)
            {
                var id = i < favs.Count ? favs[i] : null;
                tiles[i].Show(ready && id != null);
                if (id != null) BindTile(tiles[i], id);
            }
            LayoutRows();
        }

        void BindTile(FavTile tile, string id)
        {
            var sc = Zuhause.SceneOf(id, foundScenes);
            if (sc != null) { tile.Bind("home_scene", sc.Name, T("home.scene"), false); return; }
            var s = HomeRepo.State(id);
            var room = rooms.FirstOrDefault(r => r.EntityIds.Contains(id));
            // No state and in no room: perhaps a scene of the home; asked once.
            if (s == null && room == null && asked.Add(id))
                HomeRepo.SceneOf(id, f => { if (f != null && HasBody()) { foundScenes[id] = f; BindFavorites(); } });
            var kind = s?.Kind ?? room?.Kind(id) ?? DeviceKind.Other;
            tile.Bind(Zuhause.Icon(kind), HomeRepo.Name(id), Zuhause.Value(s), HomeBoard.IsOn(s));
        }

        void BindCard(MediaCard c, int i)
        {
            var room = i < visibleRooms.Count ? visibleRooms[i] : null;
            if (room == null) return;
            c.Payload = room;
            c.Title = room.Name;
            var states = room.EntityIds.Select(HomeRepo.State).ToList();
            int on = states.Count(HomeBoard.IsOn), n = room.EntityIds.Count;
            c.Subtitle = on > 0 ? T("home.n_of_m_on", on, n)
                : states.Any(s => s == null) ? (n == 1 ? T("home.n_devices_one", n) : T("home.n_devices", n))
                : T("home.all_off");
            var art = RoomArt.Of(Th, room.Name);
            if (!shownArt.TryGetValue(c, out var had) || had != art || c.Image == null)
            {
                shownArt[c] = art;
                c.LoadPicture(Zuhause.ArtUrl(Th, art), (int)cardW, (int)Px(RoomH), f => c.Image = f);
            }
        }

        void Subscribe()
        {
            var ids = new List<string>(favs);
            foreach (var r in rooms) ids.AddRange(r.EntityIds);
            var set = new HashSet<string>(ids);
            if (set.SetEquals(watched) && watch != null) return;
            watch?.Dispose();
            watched = set;
            watch = HomeRepo.Watch(set.ToList(), Pushed);
        }

        /// <summary>A pushed state: the tile and the card that show it, nothing else.</summary>
        void Pushed(EntityState s)
        {
            if (!HasBody()) return;
            for (int i = 0; i < favs.Count && i < tiles.Length; i++) if (favs[i] == s.Id) BindTile(tiles[i], s.Id);
            for (int i = 0; i < visibleRooms.Count; i++)
                if (visibleRooms[i].EntityIds.Contains(s.Id) && grid.CellFor(i) is MediaCard c) BindCard(c, i);
        }

        void OpenTile(int i)
        {
            if (i >= favs.Count) { OpenEdit(); return; }
            var id = favs[i];
            var sc = Zuhause.SceneOf(id, foundScenes);
            if (sc != null) AskScene(sc); else Zuhause.OpenDevice(this, rooms, id);
        }

        void AskScene(HomeRepo.Scene sc) => Zuhause.AskScene(this, sc, rooms.FirstOrDefault(r => r.Id == sc.RoomId));

        public void OpenFavorite(string id)
        {
            var known = Zuhause.SceneOf(id, foundScenes);
            if (known != null) { AskScene(known); return; }
            HomeRepo.SceneOf(id, sc =>
            {
                if (!HasBody()) return;
                if (sc != null) AskScene(sc);
                else HomeRepo.Rooms(list => { if (HasBody()) Zuhause.OpenDevice(this, list ?? rooms, id); });
            });
        }

        public void OpenEdit() => Host.Push(Host.Page(() => new FocusFavoritesPage(Host)));

        /// <summary>Alle Geräte (<see cref="FocusHomeAllPage"/>); [byRoom]: in the rooms' order.</summary>
        public void OpenAll(bool byRoom = false)
        {
            var p = Host.Page(() => new FocusHomeAllPage(Host));
            p.Bind(rooms, byRoom);
            Host.Push(p);
        }

        void Open(MediaCard c)
        {
            if (!(c.Payload is Room room)) return;
            if (room.EntityIds.Count == 1) { Zuhause.OpenDevice(this, new[] { room }, room.EntityIds[0]); return; }
            var p = Host.Page(() => new FocusRoomPage(Host));
            p.Bind(room);
            Host.Push(p);
        }
    }

    /// <summary>
    /// A row of scenes as pictures under its link („Szenen ›“, which opens every scene of its scope; Android's
    /// FocusSceneRow): [columns] across, the design's tile art, the name and „Szene“ on each; OK asks before it runs.
    /// </summary>
    sealed class FocusSceneRow : FixedLayer
    {
        readonly Theme th;
        readonly float width, cellW, cellH, sideInset;
        readonly int pad;
        readonly RowLink title;
        readonly RecyclingRow<MediaCard> row;
        FixedLayer parent;
        IReadOnlyList<HomeRepo.Scene> scenes = new HomeRepo.Scene[0];

        /// <summary>Its height in design px (the link and the cards).</summary>
        public readonly float HeightUnits;

        public FocusSceneRow(Theme th, float width, int columns, float cardHeight, Action<HomeRepo.Scene> openScene, Action openList)
        {
            this.th = th;
            this.width = width;
            HeightUnits = cardHeight + 56f;
            float gap = th.Px(16f);
            cellH = th.Px(cardHeight);
            cellW = (width - (columns - 1) * gap) / columns;
            pad = Basics.RimPad(th);
            sideInset = th.Px(14f) + pad;
            title = new RowLink(th, T("focus.home.scenes") + "  ›");
            row = new RecyclingRow<MediaCard>(cellW, cellH, gap, () =>
            {
                var card = new MediaCard(th, row: true) { Radius = th.Px(10f) };
                card.Ok = () => { if (card.Payload is HomeRepo.Scene s) openScene(s); };
                card.Keys = k => k == "Up" && title.Visibility && Basics.FocusShown(title);
                return card;
            }, (card, i) =>
            {
                var s = i < scenes.Count ? scenes[i] : null;
                card.Payload = s;
                card.Title = s?.Name ?? "";
                card.Subtitle = s == null || cardHeight < 150f ? "" : T("home.scene");
                card.LoadPicture(s == null ? null : th.TileArtUrl(i), (int)cellW, (int)cellH, f => card.Image = f);
            });
            Item(title, sideInset - th.Px(14f), pad, title.WantedWidth, th.Px(42f));
            title.Ok = openList;
            title.Keys = k => k == "Down" && row.FocusCurrent();
            Put(row, sideInset - pad, th.Px(48f), width + 2 * pad, cellH + 2 * pad);
            Hide();
        }

        public bool HasScenes => scenes.Count > 0;

        /// <summary>Puts the row on [p] with its cards' left edge at [x] and its top at [y].</summary>
        public void AddTo(FixedLayer p, float x, float y)
        {
            parent = p;
            p.Put(this, x - sideInset, y - pad, width + 2 * sideInset, th.Px(HeightUnits) + 2 * pad);
        }

        public void MoveTo(float y)
        {
            int to = (int)(y - pad);
            if (PositionY != to) PositionY = to;
        }

        /// <summary>The link while there are scenes (the row's first focus from above), else null.</summary>
        public FocusItem First() => HasScenes && Visibility ? title : null;

        public void Bind(IReadOnlyList<HomeRepo.Scene> items)
        {
            if (!items.Select(s => s.Id + "\n" + s.Name).SequenceEqual(scenes.Select(s => s.Id + "\n" + s.Name)))
            {
                scenes = items;
                row.SetCount(items.Count);
                row.Rebind();
            }
            Show(HasScenes);
        }
    }
}
