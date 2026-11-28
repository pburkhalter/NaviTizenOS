using Navi.Core;
using Navi.Core.Navigation;

namespace Navi
{
    /// <summary>
    /// The subpages (Android's host/Subpages.kt; <see cref="Routes"/>: the wizard, the phone page,
    /// a pairing request, a plugin's setup; docs/design.md: the design shows them on its dark gradient at its margin).
    /// A key that is neither a page of the navigation nor one of these leads to Start with the fairy saying so
    /// (<see cref="GoneScreen"/>). Android's "share" page (the APK for
    /// other TVs) is platform-specific.
    /// </summary>
    static class Subpages
    {
        public static Screen Create(IPageHost host, string key)
        {
            switch (Routes.Parse(key))
            {
                case Routes.Route.PairRequest r:
                    return new PairScreen(host, r.Id);
                case Routes.Route.Phone r:
                    return SetupScreen.Phone(host, key, r.Anchor);
                case Routes.Route.Setup r:
                    var plugin = PluginRegistry.Get(r.PluginId);
                    if (plugin != null) return new SetupScreen(host, plugin);
                    break;
                case Routes.Route.Page _:
                    if (key == Routes.Wizard) return new WizardScreen(host);
                    if (key == Routes.Phone) return SetupScreen.Phone(host, key, "");
                    break;
            }
            return new GoneScreen(host, key);
        }
    }
}
