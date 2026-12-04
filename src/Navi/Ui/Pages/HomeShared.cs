using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using static Navi.Text;

namespace Navi.Pages
{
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
}
