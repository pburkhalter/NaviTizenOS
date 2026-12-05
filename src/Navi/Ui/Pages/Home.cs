using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Stack;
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
            // A scene's page and the favourites' (Bearbeiten ›, the placeholder tile): one OK away, built while Zuhause shows.
            Likely(() => new ScenePage(this), near: false);
            Likely(() => new FavoritesPage(this), near: false);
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

        /// <summary>
        /// The API's view: "overview" (Übersicht), "all" (Alle Geräte) or "favorites" (the favourites page: Start's
        /// „Favoriten wählen ›“ goes through it, so Start names no design's Zuhause).
        /// </summary>
        public override bool ShowView(string view)
        {
            switch (view)
            {
                case "all": ShowAllDevices(); return true;
                case "overview": PopToFirst(); home.ShowOverview(); return true;
                case "favorites": OpenFavorites(); return true;
                default: return false;
            }
        }

        /// <summary>A favourite's (an entity's) control page over Zuhause's first view (Start's mini tiles).</summary>
        public override bool ShowItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return false;
            OpenFavorite(itemId);
            return true;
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
}
