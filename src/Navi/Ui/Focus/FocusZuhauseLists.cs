using System;
using System.Collections.Generic;
using System.Globalization;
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

namespace Navi.Focus
{
    /// <summary>A row with a ✓ at its right (Android's FRow with <c>checked</c>): the title, focused the solid fill with dark text.</summary>
    sealed class CheckRow : FocusItem
    {
        readonly ImageView fill, check;
        readonly BaselineText title;
        bool isChecked;

        public CheckRow(Theme th) : base(th, bare: true)
        {
            Radius = th.Px(10f);
            FairyX = 0.985f;
            FairyY = 0.06f;
            FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.FocusSolid ?? th.Ink);
            fill.Hide();
            title = AddOver(new BaselineText(th.Px(24f), th.Ink, 400));
            check = AddOver(Basics.Placed(new ImageView(Ui.Res(Ui.Icon("check")))));
            check.Hide();
        }

        public string Title { set { Name = value; title.Set(value ?? ""); } }

        public bool Checked
        {
            get => isChecked;
            set { isChecked = value; if (value) check.Show(); else check.Hide(); Tint(); }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            title.Place(BoxX + Th.Px(20f), BoxY + BoxH / 2 + Th.Px(24f) * 0.36f, Math.Max(1f, BoxW - Th.Px(90f)));
            Zuhause.Centre(check, BoxX + BoxW - Th.Px(34f), BoxY + BoxH / 2, Th.Px(26f));
        }

        protected override void OnFocus(bool on) => Tint();

        void Tint()
        {
            if (Focused) fill.Show(); else fill.Hide();
            title.Color = Focused ? Th.FocusInk : Th.Ink;
            Basics.Tint(check, Focused ? Th.FocusInk : Th.Ink);
        }
    }

    /// <summary>
    /// „Übersicht anpassen“ (Android's FocusHomeVisibilityPage, the header's views tool on the Übersicht): every scene and
    /// room as a row at the left with ✓ while it shows there; OK hides or shows it (config home.hiddenOverview). At the right
    /// what the page does. Rows come from a pool made ahead (<see cref="GrowAhead"/>); a longer list than its first
    /// screen fills in steps (<see cref="ListSteps"/>: rows past the pool are made one per tick, not in the data's frame).
    /// </summary>
    sealed class FocusHomeVisibilityPage : StackPage
    {
        const float ListTop = 150f, RowH = 58f, Ahead = 12;
        readonly ScrollList list = new ScrollList();
        readonly ListSteps steps;
        readonly List<CheckRow> pool = new List<CheckRow>();
        readonly List<SlotText> heads = new List<SlotText>();
        readonly BaselineText hero, desc;
        readonly float rowW;
        int generation;

        public FocusHomeVisibilityPage(IStackHost host) : base(host)
        {
            rowW = Px(720f);
            float tx = M + Px(864f), tw = Px(760f);
            hero = Text(Px(52f), Th.Ink, 700, tx, Px(195f), tw, maxLines: 2, text: T("focus.home.visibility"));
            desc = Text(Px(24f), Th.Ink, 300, tx, Px(260f), tw, maxLines: 5);
            Put(list, M, Px(ListTop), rowW, Px(Basics.ContentBottom - ListTop));
            steps = new ListSteps(list);
        }

        public override string Crumb => T("focus.home.visibility");
        public override string Art => RoomArt.Of(Th, null);
        public override IFocusItem DefaultFocus() => list.First();

        public override bool GrowAhead()
        {
            if (pool.Count < Ahead) { pool.Add(NewRow()); return true; }
            if (heads.Count < 2) { heads.Add(new SlotText(Px(21f), Th.Muted, 500, 0f)); return true; }
            return false;
        }

        CheckRow NewRow()
        {
            var r = new CheckRow(Th);
            r.SetSize((int)rowW, (int)Px(RowH));
            r.Ok = () =>
            {
                if (!(r.Payload is Tuple<Config.HomeShelf, string> p)) return;
                bool visible = !r.Checked;
                PluginRegistry.Config?.SetHomeItemVisible(p.Item1, p.Item2, visible);
                r.Checked = visible;
            };
            return r;
        }

        public void Bind(IReadOnlyList<Room> rooms, IReadOnlyList<HomeRepo.Scene> scenes)
        {
            ShowItems(rooms, scenes);
            int request = ++generation;
            var allRooms = rooms;
            var allScenes = scenes;
            HomeRepo.Rooms(found =>
            {
                if (request != generation || found == null || !HasBody() || found.SequenceEqual(allRooms)) return;
                allRooms = found;
                ShowItems(allRooms, allScenes);
            });
            HomeRepo.Scenes(null, found =>
            {
                if (request != generation || found == null || !HasBody() || found.SequenceEqual(allScenes)) return;
                allScenes = found;
                ShowItems(allRooms, allScenes);
            });
        }

        void ShowItems(IReadOnlyList<Room> rooms, IReadOnlyList<HomeRepo.Scene> scenes)
        {
            var groups = new[]
            {
                (Config.HomeShelf.Scenes, scenes.Select(s => (s.Id, s.Name)).ToList()),
                (Config.HomeShelf.Rooms, rooms.Select(r => (r.Id, r.Name)).ToList()),
            };
            // Each entry takes its row (or heading) when it is made: the first screen at once, the rest one per tick.
            var entries = new List<Func<(View, int)>>();
            int rows = 0, hs = 0;
            foreach (var (shelf, items) in groups)
            {
                if (items.Count == 0) continue;
                int head = hs++;
                bool first = entries.Count == 0;
                var label = T(shelf == Config.HomeShelf.Scenes ? "focus.home.scenes" : "focus.home.rooms");
                entries.Add(() =>
                {
                    while (heads.Count <= head) heads.Add(new SlotText(Px(21f), Th.Muted, 500, 0f));
                    var h = heads[head];
                    h.Baseline = Px(first ? 22f : 44f);
                    h.Text = label;
                    return (h, (int)Px(first ? 34f : 56f));
                });
                var hidden = PluginRegistry.Config?.HiddenHomeItems(shelf) ?? new HashSet<string>();
                var seen = new HashSet<string>();
                foreach (var (id, name) in items)
                {
                    if (!seen.Add(id)) continue;
                    int at = rows++;
                    var payload = Tuple.Create(shelf, id);
                    bool shown = !hidden.Contains(id);
                    entries.Add(() =>
                    {
                        while (pool.Count <= at) pool.Add(NewRow());
                        var r = pool[at];
                        r.Payload = payload;
                        r.Title = name;
                        r.Checked = shown;
                        return (r, (int)Px(RowH + 2f));
                    });
                }
            }
            steps.Set(entries);
            desc.Set(T(rooms.Count == 0 && scenes.Count == 0 ? "focus.home.visibility_empty" : "focus.home.visibility_text"));
            var f = Act.Focused;
            if (IsShown && (f == null || !Ui.VisibleChain(f.View))) RequestFocus(list.First());
        }
    }

    /// <summary>The home's scenes (or a room's) as calm tiles, four across (Android's FocusScenesPage); OK asks before it runs.</summary>
    sealed class FocusScenesPage : StackPage
    {
        readonly BaselineText empty;
        readonly RecyclingGrid<FavTile> grid;
        Room room;
        IReadOnlyList<HomeRepo.Scene> scenes = new HomeRepo.Scene[0];
        int req;

        public FocusScenesPage(IStackHost host) : base(host)
        {
            float gap = Px(24f), tileW = (ContentW - 3 * gap) / 4;
            Text(Px(21f), Th.Muted, 500, M, Px(178f), ContentW, text: T("focus.home.scenes"));
            empty = Text(Px(26f), Th.Muted, 400, M, Px(260f), ContentW);
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<FavTile>(4, tileW, Px(150f), gap, Px(174f), () =>
            {
                var c = new FavTile(Th);
                c.Ok = () => { if (c.Payload is HomeRepo.Scene s) Zuhause.AskScene(this, s, room); };
                return c;
            }, (c, i) =>
            {
                var s = i < scenes.Count ? scenes[i] : null;
                if (s == null) return;
                c.Payload = s;
                c.Bind("home_scene", s.Name, T("home.scene"), false);
            });
            Put(grid, M - pad, Px(200f) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(200f), Px(150f), Px(174f)));
        }

        public override string Crumb => T("focus.home.scenes");
        public override string Art => RoomArt.Of(Th, room?.Name);
        protected override IRecycling Content => grid;
        public override IFocusItem DefaultFocus() => grid.Ready() ? grid.CellFor(grid.FocusIndex) : null;

        public void Bind(Room r)
        {
            room = r;
            int n = ++req;
            HomeRepo.Scenes(r?.Id, all =>
            {
                if (n != req || !HasBody()) return;
                var s = all != null && r != null ? HomeRepo.RoomScenes(all, r.Id) : all;
                scenes = s ?? new HomeRepo.Scene[0];
                empty.Set(s == null ? HomeRepo.LastError ?? T("status.unreachable_text") : s.Count == 0 ? T("home.no_scenes") : "");
                grid.SetCount(scenes.Count, keepFocus: false);
                grid.Rebind();
            });
        }
    }

    /// <summary>
    /// A scene's question in Fokus (Android's FocusScenePage; mockup zuhause_szene): over the dimmed page a calm panel
    /// „Szene „Kino“ starten?“, what it sets, „Starten“ (focused), „Abbrechen“ and the star; once it ran, the fairy says so
    /// and the view goes back. A view of a moment (<see cref="Transient"/>).
    /// </summary>
    sealed class FocusScenePage : StackPage
    {
        readonly BaselineText ask, what;
        readonly FButton start, cancel;
        readonly FavoritePill favorite;
        HomeRepo.Scene scene;
        Room room;
        bool busy;

        public FocusScenePage(IStackHost host) : base(host)
        {
            float w = Th.CanvasW * Th.Scale, pw = Px(840f), x = (w - pw) / 2, bh = Px(60f);
            var veil = Put(new View { BackgroundColor = Colors.C(0x55000000u) }, 0f, 0f, w, Ui.H);
            veil.Size2D = new Size2D((int)w, Ui.H);
            var panel = Put(Basics.NinePatch(Basics.Fill(Px(22f))), x, Px(330f), pw, Px(400f));
            Basics.Tint(panel, Th.SheetTop);
            ask = Text(Px(44f), Th.Ink, 700, x + Px(48f), Px(420f), pw - Px(96f), maxLines: 2);
            what = Text(Px(23f), Th.Muted, 400, x + Px(48f), Px(470f), pw - Px(96f), maxLines: 2);
            start = new FButton(Th, T("focus.home.start"), "play_fill");
            cancel = new FButton(Th, T("focus.home.cancel"));
            favorite = new FavoritePill(this, Th);
            float sw = start.WantedWidth(bh), cw = cancel.WantedWidth(bh), fw = Math.Max(favorite.Button.WantedWidth(bh), Px(260f));
            Item(start, x + Px(48f), Px(600f), sw, bh);
            Item(cancel, x + Px(48f) + sw + Px(16f), Px(600f), cw, bh);
            Item(favorite.Button, x + pw - Px(48f) - fw, Px(600f), fw, bh);
            start.Ok = Run;
            cancel.Ok = () => Act.GoBack();
        }

        public override bool Transient => true;
        public override string Crumb => scene?.Name;
        public override string Art => RoomArt.Of(Th, room?.Name);
        public override IFocusItem DefaultFocus() => start;

        public void Bind(HomeRepo.Scene s, Room r)
        {
            scene = s;
            room = r;
            busy = false;
            ask.Set(T("focus.home.scene_ask", s.Name));
            what.Set(s.Confirm ? T("home.scene_confirm_text") : "");
            favorite.Bind(s.Id);
            HomeRepo.SceneDevices(s, devices =>
            {
                if (!ReferenceEquals(scene, s) || !HasBody() || devices.Count == 0) return;
                what.Set(Zuhause.Join(" ", s.Confirm ? T("home.scene_confirm_text") : null, T("focus.home.scene_sets", string.Join(", ", devices))));
            });
        }

        public override void OnShown() => favorite.Refresh();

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
                Act.Say(T("home.scene_done", s.Name), 3);
                if (ReferenceEquals(scene, s) && IsShown) Act.GoBack();
            });
        }
    }

    /// <summary>
    /// Every device in Fokus (Android's FocusHomeAllPage; mockup zuhause_alle) in columns — by room, name or kind — each a
    /// heading („Wohnzimmer · 2 an“) over its rows (sign, name, value; on = the accent). „Nach Raum“ cycles the order, „Nur
    /// eingeschaltete“ filters; four columns show, further ones come in with the focus (<see cref="FocusBoard"/>).
    /// </summary>
    sealed class FocusHomeAllPage : StackPage
    {
        readonly BaselineText count, empty;
        readonly FButton sortBtn, filterBtn;
        readonly FocusBoard board;
        readonly IComparer<string> collator;
        IReadOnlyList<Room> rooms = new Room[0];
        IReadOnlyList<HomeBoard.Device> devices = new HomeBoard.Device[0];
        HomeBoard.Sort sort = HomeBoard.Sort.Room;
        bool onlyOn;
        IDisposable watch;

        public FocusHomeAllPage(IStackHost host) : base(host)
        {
            var compare = Core.I18n.Locale.CompareInfo;
            collator = Comparer<string>.Create((a, b) => compare.Compare(a, b, CompareOptions.IgnoreCase));
            count = Text(Px(21f), Th.Muted, 400, Right, Px(178f), Px(600f), align: HorizontalAlignment.End);
            float h = Px(48f);
            sortBtn = Item(new FButton(Th, SortLabel(), "home_sort"), M, Px(140f), Px(200f), h);
            filterBtn = Item(new FButton(Th, T("focus.home.only_on"), "home_filter"), M, Px(140f), Px(200f), h);
            sortBtn.Ok = () => { sort = (HomeBoard.Sort)(((int)sort + 1) % 3); Build(keep: false); };
            filterBtn.Ok = () => { onlyOn = !onlyOn; filterBtn.On = onlyOn; Build(keep: false); };
            board = new FocusBoard(Th, BindRow, g => g.Devices.Count(d => HomeBoard.IsOn(HomeRepo.State(d.Id))), Above,
                id => Zuhause.OpenDevice(this, rooms, id));
            Add(board);
            empty = board.Text(Px(26f), Th.Muted, 400, M, Px(300f), ContentW);
            PlaceButtons();
        }

        public override string Crumb => T("home.all");
        public override string Art => RoomArt.Of(Th, null);
        public override IFocusItem DefaultFocus() => (IFocusItem)board.FirstRow() ?? sortBtn;

        /// <summary>The board's rows, one a step ahead of their first showing.</summary>
        public override bool GrowAhead() => board.Grow();

        public void Bind(IReadOnlyList<Room> list, bool byRoom = false)
        {
            rooms = list;
            if (byRoom) sort = HomeBoard.Sort.Room;
            Build(keep: false);
        }

        public override void OnShown()
        {
            HomeRepo.Rooms(r =>
            {
                if (r == null || !HasBody() || r.SequenceEqual(rooms)) return;
                rooms = r;
                Build(keep: true);
                Subscribe();
            });
            Subscribe();
        }

        public override void OnHidden()
        {
            watch?.Dispose();
            watch = null;
        }

        void Subscribe()
        {
            watch?.Dispose();
            watch = HomeRepo.Watch(rooms.SelectMany(r => r.EntityIds).Distinct().ToList(), s =>
            {
                if (!HasBody()) return;
                var d = devices.FirstOrDefault(x => x.Id == s.Id);
                if (onlyOn && d != null && d.On != HomeBoard.IsOn(s)) Regroup(s.Id);
                else board.Changed(s.Id);
            });
        }

        string SortLabel()
        {
            switch (sort)
            {
                case HomeBoard.Sort.Name: return T("focus.home.sort_name");
                case HomeBoard.Sort.Kind: return T("focus.home.sort_kind");
                default: return T("focus.home.sort_room");
            }
        }

        void PlaceButtons()
        {
            float h = Px(48f), sw = sortBtn.WantedWidth(h);
            Resize(sortBtn, sw);
            Resize(filterBtn, filterBtn.WantedWidth(h));
            Move(filterBtn, M + sw + Px(14f), Px(140f));
        }

        void Build(bool keep)
        {
            sortBtn.Label = SortLabel();
            PlaceButtons();
            devices = HomeBoard.Devices(rooms, HomeRepo.State, HomeRepo.Name);
            var g = HomeBoard.Groups(devices, sort, onlyOn, FocusBoard.Rows, HomeText.KindLabel, collator);
            count.Set(T("focus.home.count", devices.Count));
            board.SetGroups(g, keep);
            empty.Set(g.Count > 0 ? "" : onlyOn ? T("home.none_on") : T("home.no_devices"));
            var f = Act.Focused;
            if (IsShown && (f == null || !Ui.VisibleChain(f.View))) RequestFocus(DefaultFocus());
        }

        /// <summary>
        /// A device [id] switched on or off while „Nur eingeschaltete“ filters: it comes or goes in place (Android rebuilds the
        /// board; here only the rows that show another device now are bound, the columns keep their scroll).
        /// </summary>
        void Regroup(string id)
        {
            devices = HomeBoard.Devices(rooms, HomeRepo.State, HomeRepo.Name);
            var g = HomeBoard.Groups(devices, sort, onlyOn, FocusBoard.Rows, HomeText.KindLabel, collator);
            count.Set(T("focus.home.count", devices.Count));
            board.Update(g);
            board.Changed(id);
            empty.Set(g.Count > 0 ? "" : T("home.none_on"));
            var f = Act.Focused;
            if (IsShown && (f == null || !Ui.VisibleChain(f.View))) RequestFocus(DefaultFocus());
        }

        void BindRow(DevRow row, HomeBoard.Device d)
        {
            var s = HomeRepo.State(d.Id);
            var name = sort == HomeBoard.Sort.Room ? HomeRepo.Name(d.Id) : HomeRepo.Name(d.Id) + " · " + d.Room;
            row.Bind(Zuhause.Icon(s?.Kind ?? d.Kind), name, Zuhause.Value(s), HomeBoard.IsOn(s));
        }

        /// <summary>Up from a column's first row: the button above it nearest by x.</summary>
        IFocusItem Above(IFocusItem v)
        {
            var r = Screen.RectOf(v);
            float cx = r.Left + r.Width / 2f;
            var a = Screen.RectOf(sortBtn);
            var b = Screen.RectOf(filterBtn);
            return Math.Abs(a.Left + a.Width / 2f - cx) <= Math.Abs(b.Left + b.Width / 2f - cx) ? sortBtn : (IFocusItem)filterBtn;
        }
    }
}
