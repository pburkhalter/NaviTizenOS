using System;
using Navi.Core;

namespace Navi.Start
{
    /// <summary>
    /// Start's layouts for every design (Android's ui/start/StartStyles.kt; config `ui.startStyle`, Einstellungen →
    /// Allgemein → Bedienung → Startseite): the live cards (`cards`, the default) or the design's tall art cards (`design`).
    /// The kit supplies both (<see cref="DesignKit.Start"/>), so this package names no design's pages.
    ///
    /// Tizen: Android's StartStyles is a page that holds the layouts and swaps them when the config changes. Here a design's
    /// Start page is one layout chosen when Start is built (a wrapper page would stand between the app and the page's own
    /// focus requests, <see cref="IPageHost.RequestFocus(Screen, IFocusItem)"/>); Klar's StartScreen draws both looks and
    /// switches between them itself at once. Android's full-screen layout (SpotlightStart) is not on Tizen yet.
    /// </summary>
    static class StartStyles
    {
        /// <summary>Live cards (`cards`); anything else is the design's art cards.</summary>
        public static bool IsLive(string style) => style == Config.StartCards;

        /// <summary>Start in the layout the config asks for: [liveCards] or [artCards], both the kit's.</summary>
        public static Screen Create(IPageHost host, Func<Screen> liveCards, Func<Screen> artCards) =>
            IsLive(PluginRegistry.Config?.StartStyle ?? Config.StartCards) ? liveCards() : artCards();
    }
}
