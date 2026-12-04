using Navi.Core;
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
        /// <summary>Fokus's Start (Android's FocusHomeScreen in <c>StartStyles</c>), or null: the base kit's.</summary>
        public static Screen Start(IPageHost host, Theme th) => null;

        /// <summary>Fokus's page for [key] (watch, music, play, home, settings, search, profile, a subpage), or null.</summary>
        public static Screen Screen(IPageHost host, Theme th, string key)
        {
            switch (key)
            {
                // Apps (owner 2026-12-04, Android 1f2ae65): variant B „Bühne“.
                case Navi.Core.Navigation.Nav.Apps: return new FocusAppsScreen(host, th);
                default: return null;
            }
        }

        /// <summary>Fokus's details of [item] pushed onto [host] (Android's focusOpenItem); false: the base kit's.</summary>
        public static bool OpenItem(IStackHost host, MediaItem item) => false;

        /// <summary>Fokus's overview of every title of [kind] (Android's focusOpenAll); false: the base kit's.</summary>
        public static bool OpenAll(IStackHost host, MediaKind kind) => false;

        /// <summary>Fokus's episodes of [series] (Android's focusOpenEpisodes); false: the base kit's.</summary>
        public static bool OpenEpisodes(IStackHost host, MediaItem series) => false;
    }
}
