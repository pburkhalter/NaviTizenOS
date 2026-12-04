using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Pages
{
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
            backItem = this.Back();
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
            this.Back();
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
            this.Back();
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
