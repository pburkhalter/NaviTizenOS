using System;
using System.Collections.Generic;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using static Navi.Text;

namespace Navi.Pages
{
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
            this.Back();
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
}
