using System.Collections.Generic;
using System.Linq;

namespace Navi.Core
{
    // Zuhause (`home`): Start's weather, the scenes, the favourites (the tiles are gone: owner 2026-11-28).
    public sealed partial class Config
    {
        /// <summary>
        /// Start's weather (`home.weather`, owner 2026-11-28: the Zuhause card's weather, the tiles are gone; Android's
        /// homeWeather): an entity id of the home; "" = the home's first weather entity (<see cref="Content.HomeRepo.Weather()"/>).
        /// </summary>
        public string HomeWeather
        {
            get => Str("home", "weather");
            set => Put("home", "weather", value ?? "");
        }

        /// <summary>The scenes (`home.scenes[]`), in order; an entry needs an entity or an action.</summary>
        public List<HomeScene> HomeScenes()
        {
            lock (sync)
                return root.Obj("home").Arr("scenes").Select(x => HomeScene.From(x as Dictionary<string, object>)).Where(x => x != null).ToList();
        }

        /// <summary>Replaces the Zuhause scenes (the phone setup page, Einstellungen); written at once.</summary>
        public void SetHomeScenes(List<HomeScene> scenes)
        {
            var json = Json.Write(scenes.Select(x => (object)x.ToJson()).ToList());
            ChangeNow(r => Section(r, "home")["scenes"] = Json.Parse(json));
        }

        /// <summary>
        /// `home.tiles` (until 2026-11-28, owner: „Kacheln“ go; Android's seedFromTiles): read once, its first weather tile
        /// becomes Start's weather (<see cref="HomeWeather"/>) unless one is chosen, its other tiles in their order the
        /// favourites (<see cref="HomeFavorites"/>, at most <see cref="Content.HomeFavorites.Max"/>) unless there are some
        /// (Start's mini tiles stay), and the tiles go. True when [o] changed.
        /// </summary>
        internal static bool SeedFromTiles(Dictionary<string, object> o)
        {
            if (!(o?.TryGetValue("home", out var h) == true && h is Dictionary<string, object> home)) return false;
            if (!(home.TryGetValue("tiles", out var t) && t is List<object> tiles))
            {
                if (!home.ContainsKey("tiles")) return false;
                home.Remove("tiles");
                return true;
            }
            var list = tiles.OfType<Dictionary<string, object>>().Where(x => x.Str("entity").Length > 0).ToList();
            bool IsWeather(Dictionary<string, object> x) =>
                x.Str("entity").StartsWith("weather.", System.StringComparison.Ordinal) || x.Str("icon") == "partly_cloudy_day";
            var weather = list.FirstOrDefault(IsWeather);
            if (home.Str("weather").Length == 0 && weather != null) home["weather"] = weather.Str("entity");
            var others = list.Where(x => !IsWeather(x)).Select(x => x.Str("entity")).ToList();
            bool noFavorites = !(home.TryGetValue("favorites", out var f) && f is List<object> favs && favs.Any(x => x is string s && s.Length > 0));
            if (noFavorites && others.Count > 0) home["favorites"] = Content.HomeFavorites.Normalize(others).Select(x => (object)x).ToList();
            home.Remove("tiles");
            return true;
        }

        /// <summary>
        /// Zuhause's favourites (`home.favorites`): entity ids of devices and scenes in their order, each once (at
        /// most HomeFavorites.MAX, kept by its owner); none by default.
        /// </summary>
        public List<string> HomeFavorites
        {
            get => StringList("home", "favorites").Distinct().ToList();
            set => Put("home", "favorites", (value ?? new List<string>()).Select(x => (object)x).ToList());
        }

        /// <summary>Zuhause's two overview shelves whose items can be hidden (Android's Config.HomeShelf, f542272).</summary>
        public enum HomeShelf { Scenes, Rooms }

        /// <summary>The shelf's key under `home.hiddenOverview`.</summary>
        public static string HomeShelfKey(HomeShelf shelf) => shelf == HomeShelf.Rooms ? "rooms" : "scenes";

        /// <summary>
        /// The ids hidden on [shelf] (`home.hiddenOverview.scenes` / `.rooms`). Overrides only: a new scene or room
        /// shows until it is hidden explicitly.
        /// </summary>
        public ISet<string> HiddenHomeItems(HomeShelf shelf)
        {
            lock (sync)
                return new HashSet<string>(root.Obj("home").Obj("hiddenOverview").Arr(HomeShelfKey(shelf))
                    .Select(x => AsString(x, "")).Where(s => s.Length > 0));
        }

        /// <summary>Shows or hides [id] on [shelf]; written shortly after and announced only when it changed.</summary>
        public void SetHomeItemVisible(HomeShelf shelf, string id, bool visible)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (sync)
            {
                var hidden = HiddenHomeItems(shelf);
                if (visible ? !hidden.Remove(id) : !hidden.Add(id)) return;
                var list = hidden.OrderBy(s => s, System.StringComparer.Ordinal).Select(s => (object)s).ToList();
                var json = Json.Write(list);
                Mutate(r => Section(Section(r, "home"), "hiddenOverview")[HomeShelfKey(shelf)] = Json.Parse(json));
            }
            Changed();
        }
    }
}
