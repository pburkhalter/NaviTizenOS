using System;
using System.Runtime.CompilerServices;
using Navi.Core;
using Navi.Core.Theming;

namespace Navi.Start
{
    /// <summary>
    /// Start's layouts for every design (Android's ui/start/StartStyles.kt; config `ui.startStyle`, Einstellungen →
    /// Allgemein → Bedienung → Startseite): the live cards (`cards`, the default), the design's tall art cards (`design`) or
    /// the full-screen Start („Vollbild“, `fullscreen`: <see cref="SpotlightStart"/>, the same in every design). The kit
    /// supplies the first two (<see cref="DesignKit.Start"/>), so this package names no design's pages.
    ///
    /// Tizen: Android's StartStyles is a page that holds the layouts and swaps them inside when the config changes. Here
    /// Start is one layout made for the style (a wrapper page would stand between the app and the page's own focus requests,
    /// <see cref="IPageHost.RequestFocus(Screen, IFocusItem)"/>); when the config asks for another layout the app makes the
    /// new Start and swaps it in (<see cref="Fits"/>, <c>Navigator.ReplaceStart</c>). Klar's StartScreen draws both card
    /// looks and switches between them itself at once (its kit hands no art cards: <see cref="Create"/>).
    /// </summary>
    static class StartStyles
    {
        /// <summary>The layout each Start was made as (`fullscreen`, `cards`, `design`, or `page`: one page for both card looks).</summary>
        static readonly ConditionalWeakTable<Screen, string> made = new ConditionalWeakTable<Screen, string>();

        /// <summary>Live cards (`cards`); anything else but `fullscreen` is the design's art cards.</summary>
        public static bool IsLive(string style) => style == Config.StartCards;

        static string Style => PluginRegistry.Config?.StartStyle ?? Config.StartCards;

        /// <summary>The layout [style] asks for: [separate] when the kit has its own page for the art cards.</summary>
        static string Layout(string style, bool separate) =>
            style == Config.StartFullscreen ? Config.StartFullscreen : !separate ? "page" : IsLive(style) ? Config.StartCards : Config.StartDesign;

        /// <summary>
        /// Start in the layout the config asks for: the full-screen Start, or [liveCards] / [artCards] (both the kit's; no
        /// [artCards]: [liveCards] draws both looks).
        /// </summary>
        public static Screen Create(IPageHost host, Theme theme, Func<Screen> liveCards, Func<Screen> artCards = null)
        {
            var layout = Layout(Style, artCards != null);
            var s = layout == Config.StartFullscreen ? new SpotlightStart(host, theme)
                : layout == Config.StartDesign ? artCards() : liveCards();
            made.Remove(s);
            made.Add(s, layout + (artCards != null ? "|separate" : ""));
            return s;
        }

        /// <summary>[start] is the layout `ui.startStyle` asks for now (false: the app makes Start again, <see cref="Create"/>).</summary>
        public static bool Fits(Screen start)
        {
            if (start == null || !made.TryGetValue(start, out var m)) return true;
            bool separate = m.EndsWith("|separate", StringComparison.Ordinal);
            return m == Layout(Style, separate) + (separate ? "|separate" : "");
        }

        /// <summary>
        /// The full-screen Start's tokens, whatever the design (Android's Theme.spotlight: Fokus's dark, parsed once; Services
        /// reads it on its worker at the start when it is Start's layout).
        /// </summary>
        public static Theme SpotlightTheme() => Theme.Get(Designs.Focus, Designs.Dark);
    }
}
