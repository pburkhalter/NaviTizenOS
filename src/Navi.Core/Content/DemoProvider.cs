using System.Collections.Generic;

namespace Navi.Core.Content
{
    /// <summary>
    /// The demo stand-ins the registry hands out with config <c>ui.demo</c> for every area whose plugin is not ready
    /// (<see cref="PluginRegistry.Demo"/>; Android's PluginRegistry names them directly). Each process installs it once,
    /// right before <see cref="PluginRegistry.Init"/>: the UI app (Services.Start) and the background service (its API
    /// sees the same demo, as Android's does). The made-up consoles go to GamesRepo through <see cref="IDemoGames"/>, the requests to
    /// <see cref="PluginRegistry.Requests"/> through <see cref="IDemoRequests"/>.
    /// </summary>
    public sealed class DemoProvider : IDemoProvider, IDemoGames, IDemoRequests
    {
        DemoProvider() { }

        /// <summary>Makes <see cref="PluginRegistry.Demo"/> this provider. Idempotent, cheap: nothing is built before it is asked.</summary>
        public static void Install()
        {
            if (!(PluginRegistry.Demo is DemoProvider)) PluginRegistry.Demo = new DemoProvider();
        }

        public IMediaLibrary Library => DemoLibrary.Instance;
        public IHomeControl Home => DemoHome.Instance;
        /// <summary>Android's made-up lineup and guide, while no Swisscom TV app is there (its TV box stays a live source too).</summary>
        public ILiveTv LiveTv => DemoLiveTv.Instance;
        public IMusicService Music => DemoMusic.Instance;
        public ISourceControl Sources => DemoSources.Instance;
        public IReadOnlyList<Console> Consoles => DemoGames.Consoles;
        /// <summary>Android's DemoRequests (H2), while no request service is ready.</summary>
        public IMediaRequests Requests => DemoRequests.Instance;
    }
}
