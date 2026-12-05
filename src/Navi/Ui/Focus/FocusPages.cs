using Navi.Core;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Core.Theming;
using Navi.Stack;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's own pages (Android's ui/focus/FocusPages.kt; docs/designs.md → Fokus): the one place <see cref="FocusKit"/>
    /// asks. A page Fokus does not have yet answers null (false for the stack's views), and the base kit's (Klar's) page
    /// shows in Fokus's tokens. Waves 4b–4d fill the table area by area, each in its own files (FocusHome*, FocusWatch*,
    /// FocusMusic*, FocusPlay*, FocusZuhause*, FocusSettings, FocusSearch, FocusProfile), built ahead like Klar's
    /// (<see cref="DesignKit.PageKeys"/>, <c>StackScreen.Likely</c>).
    /// </summary>
    static class FocusPages
    {
        /// <summary>Fokus's Start for the live cards (Android's FocusHomeScreen in <c>StartStyles</c>), or null: the base kit's.</summary>
        public static Screen Start(IPageHost host, Theme th) => new FocusHome(host, th);

        /// <summary>Fokus's page for [key] (watch, music, play, home, settings, search, profile, a subpage), or null.</summary>
        public static Screen Screen(IPageHost host, Theme th, string key)
        {
            switch (key)
            {
                case "music": return FocusMusic.Create(host, th);
                case "play": return new FocusPlayScreen(host, th);
                // Apps (owner 2026-12-04, Android 1f2ae65): variant B „Bühne“.
                case Navi.Core.Navigation.Nav.Apps: return new FocusAppsScreen(host, th);
                // Ansehen (Android's FocusWatch*): the rows, Filme/Serien, details, episodes, Live-TV, Anfragen.
                case "watch": return new FocusWatchScreen(host, th);
                // Omni in Fokus's look (mockups omni_film, omni_musik).
                case Navi.Core.Navigation.Routes.Omni: return new FocusOmniScreen(host, th);
                case "home": return new FocusZuhauseScreen(host, th);
                case "settings": return new FocusSettingsScreen(host, th);
                case "search": return new FocusSearchScreen(host, th);
                case "profile": return new FocusProfilesScreen(host, th);
                // The subpages (phone page, a plugin's setup, a pairing request); null for the wizard and the rest.
                default: return FocusSubpages.Create(host, th, key);
            }
        }

        /// <summary>
        /// A search hit opens where it lives (Android's openHit): a title's details through the kit, an album or artist, a
        /// room or a device. Klar's views for what Fokus does not have its own of yet.
        /// </summary>
        public static void OpenHit(IStackHost host, SearchRepo.Hit h)
        {
            var room = h.Room;
            if (h.Media != null || h.Music != null || room == null) { Navi.Pages.SearchPages.OpenHit(host, h); return; }
            // The home's hits: Fokus's room and device views (Zuhause's).
            var device = h.Device ?? (room.EntityIds.Count == 1 ? room.EntityIds[0] : null);
            if (device != null)
            {
                var page = host.Page(() => new FocusControlPage(host));
                page.Bind(room, device);
                host.Push(page);
            }
            else
            {
                var page = host.Page(() => new FocusRoomPage(host));
                page.Bind(room);
                host.Push(page);
            }
        }

        /// <summary>A title's options on a long OK (the stack's sheet); false: the hit has none (it opens instead).</summary>
        public static bool HitOptions(IStackHost host, FocusItem from)
        {
            if (!(from.Payload is SearchRepo.Hit h) || h.Media == null) return false;
            Navi.Pages.SearchPages.Options(host, from);
            return true;
        }

        /// <summary>Fokus's details of [item] pushed onto [host] (Android's focusOpenItem); false: the base kit's.</summary>
        public static bool OpenItem(IStackHost host, MediaItem item) => FocusWatchViews.Open(host, item);

        /// <summary>Fokus's overview of every title of [kind] (Android's focusOpenAll); false: the base kit's.</summary>
        public static bool OpenAll(IStackHost host, MediaKind kind) => FocusWatchViews.All(host, kind);

        /// <summary>Fokus's episodes of [series] (Android's focusOpenEpisodes); false: the base kit's.</summary>
        public static bool OpenEpisodes(IStackHost host, MediaItem series) => FocusWatchViews.Episodes(host, series);

        /// <summary>Fokus's page of a title only the request service knows (Android's focusOpenRequestTitle).</summary>
        public static bool OpenRequestTitle(IStackHost host, RequestTitle title) => FocusWatchViews.RequestTitle(host, title);
    }
}
