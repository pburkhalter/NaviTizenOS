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
            if (!keep)
            {
                // New columns (a sort, the filter, the first data): the first one's top row now, the rest a row a tick.
                first = 0;
                for (int c = 0; c < Columns; c++) { PlaceColumn(cols[c], c); Defer(cols[c], c); }
                FocusRow(cols[0], 0);
                StartBinder();
            }
            else
            {
                first = Math.Max(0, Math.Min(first, Math.Max(0, g.Count - Columns)));
                for (int c = 0; c < Columns; c++) { PlaceColumn(cols[c], c); BindColumn(cols[c], first + c); }
            }
            if (f == null) return;
            var to = FocusRow(cols[f.Value.c], f.Value.r) ?? FirstRow();
            if (to != null && Ui.VisibleChain(this)) Basics.RequestFocus(to);
        }

        /// <summary>
        /// The same board with other groups in place (a device switched on or off under „Nur eingeschaltete“): the columns
        /// keep their places and scroll, and only rows that show another device now, the headings and counts are bound.
        /// </summary>
        public void Update(IReadOnlyList<HomeBoard.Group> g)
        {
            Complete();
            var f = Focused();
            var old = groups;
            groups = g;
            first = Math.Max(0, Math.Min(first, Math.Max(0, g.Count - Columns)));
            for (int c = 0; c < Columns; c++)
            {
                var col = cols[c];
                int gi = first + c;
                var grp = gi < groups.Count ? groups[gi] : null;
                // A column that shows another group now (one before it emptied) starts at its top.
                var was = col.Group >= 0 && col.Group < old.Count ? old[col.Group] : null;
                if (grp == null || was == null || was.Title != grp.Title) col.Top = 0;
                col.Group = grp == null ? -1 : gi;
                if (!col.HeadPending) col.Title.Set(grp?.Title ?? "");
                col.Top = Math.Max(0, Math.Min(col.Top, Math.Max(0, (grp?.Devices.Count ?? 0) - Rows)));
                if (grp == null) col.Count.Set(""); else BindCount(col, grp);
                for (int r = 0; r < Rows; r++)
                {
                    var row = col.Rows[r];
                    int i = col.Top + r;
                    var d = grp != null && i < grp.Devices.Count ? grp.Devices[i] : null;
                    // A row still waiting for the ticker is bound there (it reads the groups then).
                    if (pending.Contains(row) || Equals(row.Payload, d?.Id) && row.Visibility == (d != null)) continue;
                    BindAt(col, r);
                }
            }
            if (f == null) return;
            var at = cols[f.Value.c].Rows[f.Value.r];
            if (at.Visibility) return;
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
            Defer(came, first + (d > 0 ? Columns - 1 : 0));
            FocusRow(came, r);
            StartBinder();
        }

        /// <summary>[col] shows group [gi] from its top: its heading and rows hidden until the ticker binds them.</summary>
        void Defer(Column col, int gi)
        {
            var g = gi >= 0 && gi < groups.Count ? groups[gi] : null;
            col.Group = g == null ? -1 : gi;
            col.Top = 0;
            col.HeadPending = true;
            col.Title.Hide();
            col.Count.Hide();
            for (int k = 0; k < Rows; k++)
            {
                var row = col.Rows[k];
                if (g != null && k < g.Devices.Count) { pending.Add(row); row.Hide(); }
                else { pending.Remove(row); row.Payload = null; row.Hide(); }
            }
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
