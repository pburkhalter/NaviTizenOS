using Navi.Core.Navigation;

namespace Navi.Core.Content
{
    /// <summary>
    /// How the service behind an area (media, home, music) stands, for a page's status view (Android's
    /// content/AreaStatus.kt; docs/design.md → layers): [Name] of the service ("Jellyfin"), [Ready], [Text] what it says
    /// ("Nicht angemeldet · am Handy anmelden"), and [SetupRoute], the page that sets it up (<see cref="Routes.Setup"/>). The
    /// repositories hand this out instead of their plugin, so no page holds a capability. Cheap: no network.
    /// </summary>
    public sealed class AreaStatus
    {
        public string Name { get; }
        public bool Ready { get; }
        public string Text { get; }
        public string SetupRoute { get; }

        public AreaStatus(string name, bool ready, string text, string setupRoute)
        { Name = name ?? ""; Ready = ready; Text = text ?? ""; SetupRoute = setupRoute ?? ""; }

        public static AreaStatus Of(IPlugin p)
        {
            var st = p.Status();
            return new AreaStatus(p.Name, st.Ready, st.Text, Routes.Setup(p));
        }
    }
}
