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
    /// what the page does. Rows come from a pool made ahead (<see cref="GrowAhead"/>).
    /// </summary>
    sealed class FocusHomeVisibilityPage : StackPage
    {
        const float ListTop = 150f, RowH = 58f, Ahead = 12;
        readonly ScrollList list = new ScrollList();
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
            var views = new List<(View, int)>();
            int rows = 0, hs = 0;
            foreach (var (shelf, items) in groups)
            {
                if (items.Count == 0) continue;
                while (heads.Count <= hs) heads.Add(new SlotText(Px(21f), Th.Muted, 500, 0f));
                var h = heads[hs++];
                bool first = views.Count == 0;
                h.Baseline = Px(first ? 22f : 44f);
                h.Text = T(shelf == Config.HomeShelf.Scenes ? "focus.home.scenes" : "focus.home.rooms");
                views.Add((h, (int)Px(first ? 34f : 56f)));
                var hidden = PluginRegistry.Config?.HiddenHomeItems(shelf) ?? new HashSet<string>();
                var seen = new HashSet<string>();
                foreach (var (id, name) in items)
                {
                    if (!seen.Add(id)) continue;
                    while (pool.Count <= rows) pool.Add(NewRow());
                    var r = pool[rows++];
                    r.Payload = Tuple.Create(shelf, id);
                    r.Title = name;
                    r.Checked = !hidden.Contains(id);
                    views.Add((r, (int)Px(RowH + 2f)));
                }
            }
            list.Set(views);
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
                if (onlyOn && d != null && d.On != HomeBoard.IsOn(s)) Build(keep: true);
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

    /// <summary>
    /// Alle Geräte's columns in Fokus (Klar's DeviceBoard in Fokus's geometry and rows): four columns of <see cref="Rows"/>
    /// rows from y 276 (56 px, 64 apart), the heading at 254 with „2 an“ / „alles aus“ at the column's right. More groups
    /// than four: the window of columns moves by one when the focus leaves the fourth (or the first) to the side; a longer
    /// group scrolls by whole rows with the focus. Keys inside are explicit (<see cref="IFocusMover"/>). The rows are fixed
    /// views that change places (a scroll binds one row; a column that came in binds its focused row at once, the rest on a
    /// 40 ms ticker), made ahead in the Prebuilder's steps (<see cref="Grow"/>).
    /// </summary>
    sealed class FocusBoard : FixedLayer, IFocusMover
    {
        public const int Rows = 11;
        const int Columns = 4, TickMs = 40;
        const float Top = 220f, Pitch = 64f, RowH = 56f;

        sealed class Column
        {
            public BaselineText Title, Count;
            public readonly List<DevRow> Rows = new List<DevRow>(FocusBoard.Rows);
            public int Group = -1, Top;
            public bool HeadPending;
        }

        readonly Theme th;
        readonly Action<DevRow, HomeBoard.Device> bindRow;
        readonly Func<HomeBoard.Group, int> countOn;
        readonly Func<IFocusItem, IFocusItem> up;
        readonly Action<string> onOpen;
        readonly List<Column> cols = new List<Column>(Columns);
        readonly HashSet<DevRow> pending = new HashSet<DevRow>();
        readonly float colW, gap;
        int made, first;
        IReadOnlyList<HomeBoard.Group> groups = new HomeBoard.Group[0];
        Timer binder;

        public FocusBoard(Theme th, Action<DevRow, HomeBoard.Device> bindRow, Func<HomeBoard.Group, int> countOn,
            Func<IFocusItem, IFocusItem> up, Action<string> onOpen)
        {
            this.th = th;
            this.bindRow = bindRow;
            this.countOn = countOn;
            this.up = up;
            this.onOpen = onOpen;
            gap = th.Px(40f);
            colW = (th.CanvasW * th.Scale - 2 * th.Margin - 3 * gap) / 4;
            for (int c = 0; c < Columns; c++)
            {
                float x = X(c);
                cols.Add(new Column
                {
                    Title = Text(th.Px(26f), th.Ink, 600, x + th.Px(10f), th.Px(Top + 34f), colW * 0.62f),
                    Count = Text(th.Px(19f), th.Muted, 400, x + colW - th.Px(10f), th.Px(Top + 34f), colW * 0.36f, align: HorizontalAlignment.End),
                });
            }
        }

        /// <summary>One more row view, column by column; false when all are made.</summary>
        public bool Grow()
        {
            if (made >= Columns * Rows) return false;
            int c = made / Rows, r = made % Rows;
            var row = new DevRow(th);
            row.Ok = () => { if (row.Payload is string id) onOpen(id); };
            row.Hide();
            cols[c].Rows.Add(Item(row, X(c), RowY(r), colW, th.Px(RowH)));
            made++;
            return true;
        }

        void Complete() { while (Grow()) { } }

        float X(int slot) => th.Margin + slot * (colW + gap);
        float RowY(int slot) => th.Px(Top + 56f + slot * Pitch);

        public void SetGroups(IReadOnlyList<HomeBoard.Group> g, bool keep)
        {
            Complete();
            var f = Focused();
            groups = g;
            if (!keep) { first = 0; foreach (var col in cols) col.Top = 0; }
            first = Math.Max(0, Math.Min(first, Math.Max(0, g.Count - Columns)));
            for (int c = 0; c < Columns; c++) { PlaceColumn(cols[c], c); BindColumn(cols[c], first + c); }
            if (f == null) return;
            var to = FocusRow(cols[f.Value.c], f.Value.r) ?? FirstRow();
            if (to != null && Ui.VisibleChain(this)) Basics.RequestFocus(to);
        }

        public void Changed(string id)
        {
            Complete();
            foreach (var col in cols)
            {
                if (col.Group < 0 || col.Group >= groups.Count) continue;
                var g = groups[col.Group];
                int i = -1;
                for (int k = 0; k < g.Devices.Count; k++) if (g.Devices[k].Id == id) { i = k; break; }
                if (i < 0) continue;
                BindCount(col, g);
                int r = i - col.Top;
                if (r >= 0 && r < Rows && !pending.Contains(col.Rows[r])) bindRow(col.Rows[r], g.Devices[i]);
            }
        }

        public FocusItem FirstRow()
        {
            Complete();
            var r = cols[0].Rows[0];
            return r.Visibility ? r : null;
        }

        void PlaceColumn(Column col, int slot)
        {
            float x = X(slot);
            col.Title.Place(x + th.Px(10f), th.Px(Top + 34f), colW * 0.62f);
            col.Count.Place(x + colW - th.Px(10f), th.Px(Top + 34f), colW * 0.36f);
            for (int k = 0; k < Rows; k++) Move(col.Rows[k], x, RowY(k));
        }

        void BindColumn(Column col, int gi)
        {
            var g = gi >= 0 && gi < groups.Count ? groups[gi] : null;
            col.Group = g == null ? -1 : gi;
            ShowHead(col);
            col.Title.Set(g?.Title ?? "");
            col.Top = Math.Max(0, Math.Min(col.Top, Math.Max(0, (g?.Devices.Count ?? 0) - Rows)));
            if (g == null) col.Count.Set(""); else BindCount(col, g);
            for (int r = 0; r < Rows; r++) BindAt(col, r);
        }

        void BindAt(Column col, int r)
        {
            var row = col.Rows[r];
            pending.Remove(row);
            var g = col.Group >= 0 && col.Group < groups.Count ? groups[col.Group] : null;
            int i = col.Top + r;
            var d = g != null && i < g.Devices.Count ? g.Devices[i] : null;
            row.Payload = d?.Id;
            if (d != null) { bindRow(row, d); row.Show(); } else row.Hide();
        }

        void ShowHead(Column col)
        {
            if (!col.HeadPending) return;
            col.HeadPending = false;
            col.Title.Show();
            col.Count.Show();
        }

        void BindCount(Column col, HomeBoard.Group g)
        {
            int n = countOn(g);
            col.Count.Set(n == 0 ? T("focus.home.none_on") : T("focus.home.n_on", n));
        }

        (int c, int r)? Focused()
        {
            for (int c = 0; c < Columns; c++)
                for (int r = 0; r < cols[c].Rows.Count; r++)
                    if (cols[c].Rows[r].Focused) return (c, r);
            return null;
        }

        DevRow FocusRow(Column col, int r)
        {
            if (col.Group < 0 || col.Group >= groups.Count) return null;
            int n = Math.Min(Rows, groups[col.Group].Devices.Count - col.Top);
            if (n <= 0) return null;
            int k = Math.Max(0, Math.Min(r, n - 1));
            if (pending.Contains(col.Rows[k])) BindAt(col, k);
            return col.Rows[k];
        }

        void Scroll(Column col, int slot, int d)
        {
            col.Top += d;
            DevRow moved;
            if (d > 0) { moved = col.Rows[0]; col.Rows.RemoveAt(0); col.Rows.Add(moved); }
            else { moved = col.Rows[Rows - 1]; col.Rows.RemoveAt(Rows - 1); col.Rows.Insert(0, moved); }
            for (int r = 0; r < Rows; r++) Move(col.Rows[r], X(slot), RowY(r));
            BindAt(col, d > 0 ? Rows - 1 : 0);
        }

        void Shift(int d, int r)
        {
            first += d;
            Column came;
            if (d > 0) { came = cols[0]; cols.RemoveAt(0); cols.Add(came); }
            else { came = cols[Columns - 1]; cols.RemoveAt(Columns - 1); cols.Insert(0, came); }
            for (int c = 0; c < Columns; c++)
            {
                var col = cols[c];
                PlaceColumn(col, c);
                if (col != came && col.Top != 0) { col.Top = 0; BindColumn(col, first + c); }
            }
            var g = groups[first + (d > 0 ? Columns - 1 : 0)];
            came.Group = first + (d > 0 ? Columns - 1 : 0);
            came.Top = 0;
            came.HeadPending = true;
            came.Title.Hide();
            came.Count.Hide();
            for (int k = 0; k < Rows; k++)
            {
                var row = came.Rows[k];
                if (k < g.Devices.Count) { pending.Add(row); row.Hide(); }
                else { pending.Remove(row); row.Payload = null; row.Hide(); }
            }
            FocusRow(came, r);
            StartBinder();
        }

        void StartBinder()
        {
            if (pending.Count == 0 && !cols.Any(c => c.HeadPending)) return;
            if (binder == null)
            {
                binder = new Timer(TickMs);
                binder.Tick += Ui.Tick("focus board", Tick);
            }
            if (!binder.IsRunning()) binder.Start();
        }

        bool Tick()
        {
            if (!HasBody()) return false;
            foreach (var col in cols)
            {
                if (!col.HeadPending) continue;
                var g = col.Group >= 0 && col.Group < groups.Count ? groups[col.Group] : null;
                col.Title.Set(g?.Title ?? "");
                if (g == null) col.Count.Set(""); else BindCount(col, g);
                ShowHead(col);
                return true;
            }
            for (int c = 0; c < Columns; c++)
                for (int r = 0; r < Rows; r++)
                {
                    if (!pending.Contains(cols[c].Rows[r])) continue;
                    BindAt(cols[c], r);
                    return true;
                }
            pending.Clear();
            return false;
        }

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            var at = Focused();
            if (at == null || !(focused is DevRow)) return null;
            int c = at.Value.c, r = at.Value.r;
            var col = cols[c];
            int size = col.Group >= 0 && col.Group < groups.Count ? groups[col.Group].Devices.Count : 0;
            switch (dir)
            {
                case FocusDir.Up:
                    if (r > 0) return FocusRow(col, r - 1) ?? focused;
                    if (col.Top > 0) { Scroll(col, c, -1); return col.Rows[0]; }
                    return up(col.Rows[r]) ?? focused;
                case FocusDir.Down:
                    if (col.Top + r + 1 < size)
                    {
                        if (r + 1 < Rows) return FocusRow(col, r + 1) ?? focused;
                        Scroll(col, c, 1);
                        return col.Rows[Rows - 1];
                    }
                    return focused;
                default:
                    int d = dir == FocusDir.Left ? -1 : 1;
                    int t = c + d;
                    if (t >= 0 && t < Columns && cols[t].Group >= 0) return FocusRow(cols[t], r) ?? focused;
                    int next = first + d;
                    if ((t < 0 || t >= Columns) && next >= 0 && next + Columns <= groups.Count)
                    {
                        Shift(d, r);
                        return FocusRow(cols[c], r) ?? focused;
                    }
                    return focused;
            }
        }

        public bool Owns(IFocusItem item) => item is DevRow row && row.GetParent() == this;
    }

    /// <summary>
    /// The favourites in Fokus (Android's FocusFavoritesPage; mockup zuhause_favoriten): numbered rows at the left — OK picks
    /// one up (a ring in the accent), ▲ ▼ move it, OK puts it down (stored then, and when the view is left with one still
    /// picked up); ◀ removes a row. The last row „+ Favorit hinzufügen · 5 von 6“ opens Alle Geräte (a device's page adds
    /// it with „☆ Zu Favoriten“). At the right what the favourites are and the keys.
    /// </summary>
    sealed class FocusFavoritesPage : StackPage
    {
        readonly FavRow[] rows = new FavRow[HomeFavorites.Max];
        readonly FButton add;
        readonly float listW;
        readonly Dictionary<string, HomeRepo.Scene> foundScenes = new Dictionary<string, HomeRepo.Scene>();
        readonly HashSet<string> asked = new HashSet<string>();
        IReadOnlyList<string> list = new string[0];
        IReadOnlyList<Room> rooms = new Room[0];
        int picked = -1;
        IDisposable watch;

        public FocusFavoritesPage(IStackHost host) : base(host)
        {
            listW = Px(1100f);
            for (int i = 0; i < rows.Length; i++)
            {
                int k = i;
                rows[i] = Item(new FavRow(Th) { Ok = () => Pick(k) }, M, Px(150f + i * 80f), listW, Px(64f));
                rows[i].Keys = key => Key(k, key);
                rows[i].Hide();
            }
            add = Item(new FButton(Th, "", "add"), M, Px(150f), Px(200f), Px(56f));
            add.Ok = () =>
            {
                var p = Host.Page(() => new FocusHomeAllPage(Host));
                p.Bind(rooms);
                Host.Push(p);
            };
            float x = M + listW + Px(84f), w = Right - x;
            Text(Px(40f), Th.Ink, 700, x, Px(196f), w, text: T("focus.home.fav_title"));
            Text(Px(22f), Th.Muted, 400, x, Px(244f), w, maxLines: 3, text: T("focus.home.fav_text"));
            Text(Px(20f), Th.Muted, 400, x, Px(360f), w, text: "OK   " + T("focus.home.fav_key_ok"));
            Text(Px(20f), Th.Muted, 400, x, Px(400f), w, text: "◀   " + T("focus.home.fav_key_left"));
        }

        public override string Crumb => T("focus.home.fav_title");
        public override string Art => RoomArt.Of(Th, null);
        public override IFocusItem DefaultFocus() => list.Count == 0 ? (IFocusItem)add : rows[0];

        public override void OnShown()
        {
            picked = -1;
            list = HomeRepo.Favorites();
            HomeRepo.Rooms(r => { if (r != null && HasBody()) { rooms = r; BindRows(); } });
            BindRows();
            watch?.Dispose();
            watch = HomeRepo.Watch(list, s => { if (HasBody() && list.Contains(s.Id)) BindRows(); });
        }

        public override void OnHidden()
        {
            Drop();
            watch?.Dispose();
            watch = null;
        }

        void BindRows()
        {
            for (int i = 0; i < rows.Length; i++)
            {
                var id = i < list.Count ? list[i] : null;
                rows[i].Show(id != null);
                if (id == null) continue;
                var sc = Zuhause.SceneOf(id, foundScenes);
                var room = rooms.FirstOrDefault(r => r.EntityIds.Contains(id));
                // No state and in no room: perhaps a scene of the home; asked once.
                if (sc == null && room == null && HomeRepo.State(id) == null && asked.Add(id))
                {
                    var key = id;
                    HomeRepo.SceneOf(key, f => { if (f != null && HasBody()) { foundScenes[key] = f; BindRows(); } });
                }
                var kind = HomeRepo.State(id)?.Kind ?? room?.Kind(id) ?? DeviceKind.Other;
                var where = sc != null ? T("home.scene") : room?.Name ?? T("home.whole_home");
                rows[i].Bind(i + 1, sc != null ? "home_scene" : Zuhause.Icon(kind), sc?.Name ?? HomeRepo.Name(id), where, i == picked);
            }
            bool full = list.Count >= HomeFavorites.Max;
            add.Show(!full);
            add.Label = T("focus.home.fav_add_row") + "   " + T("focus.home.n_of_max", list.Count, HomeFavorites.Max);
            float h = Px(56f);
            Resize(add, add.WantedWidth(h));
            Move(add, M, Px(150f + list.Count * 80f + 4f));
        }

        void Pick(int i)
        {
            if (picked == i) { Drop(); return; }
            if (picked >= 0 || i >= list.Count) return;
            picked = i;
            BindRows();
        }

        /// <summary>While a row is picked up ▲ ▼ move it; otherwise ◀ removes the row.</summary>
        bool Key(int i, string k)
        {
            if (picked == i)
            {
                int d = k == "Up" ? -1 : k == "Down" ? 1 : 0;
                if (d == 0) return k == "Left" || k == "Right";
                int to = Math.Max(0, Math.Min(list.Count - 1, picked + d));
                if (to != picked)
                {
                    list = HomeFavorites.Move(list, picked, to);
                    picked = to;
                    BindRows();
                    RequestFocus(rows[to]);
                }
                return true;
            }
            if (k == "Left") { Remove(i); return true; }
            return false;
        }

        void Drop()
        {
            if (picked < 0) return;
            picked = -1;
            HomeRepo.SetFavorites(list);
            BindRows();
        }

        void Remove(int i)
        {
            if (i >= list.Count) return;
            list = HomeFavorites.Remove(list, list[i]);
            HomeRepo.SetFavorites(list);
            BindRows();
            RequestFocus(list.Count == 0 ? (IFocusItem)add : rows[Math.Min(i, list.Count - 1)]);
        }
    }
}
