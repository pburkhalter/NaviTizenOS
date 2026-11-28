using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Data;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// Made-up consoles for the preview (config <c>ui.demo</c> while no source or game plugin is ready): the design's three
    /// (05, 29: PlayStation 5 ready on HDMI 1, Nintendo Switch online on HDMI 2, Xbox off on HDMI 3) with what was played
    /// last, in the design's colours, each title with one of the design's pictures (like the demo library's). Their inputs
    /// are <see cref="DemoSources"/>, so starting one runs the real flow. The port of Android's content/DemoGames.kt.
    /// </summary>
    public static class DemoGames
    {
        const long Day = 24 * 3600_000L;

        /// <summary>[art]: a picture the design names (<see cref="Images.Art"/>), in place of the game's cover.</summary>
        static PlayedTitle Played(string name, int daysAgo, string art) =>
            new PlayedTitle(name.ToLowerInvariant(), name, Images.Art + art, Clock.NowMs - daysAgo * Day, null);

        static readonly Lazy<IReadOnlyList<Console>> consoles = new Lazy<IReadOnlyList<Console>>(() => new[]
        {
            new Console("ps5", "PlayStation 5", "PS5", "HDMI 1", unchecked((int)0xFF152C56), ConsoleState.Ready,
                recent: new[] { Played("Astro Bot", 1, "aurora"), Played("Horizon", 3, "landscape") }, sourceRef: DemoSources.Instance.Id + ":HDMI1"),
            new Console("switch", "Nintendo Switch", "Switch", "HDMI 2", unchecked((int)0xFF49243E), ConsoleState.Online,
                playing: Played("Sternenpfad", 0, "lake"), recent: new[] { Played("Waldläufer", 2, Images.ArtTile + 3) }, caption: "",
                sourceRef: DemoSources.Instance.Id + ":HDMI2"),
            new Console("xbox", "Xbox", "Xbox", "HDMI 3", unchecked((int)0xFF174137), ConsoleState.Off, caption: "", sourceRef: DemoSources.Instance.Id + ":HDMI3"),
        });

        public static IReadOnlyList<Console> Consoles => consoles.Value;
    }

    /// <summary>
    /// The demo consoles' TV inputs ("demo:HDMI1" …; <see cref="PluginRegistry.Source"/> hands it out with <c>ui.demo</c>):
    /// it answers like a TV, so the pages need no demo branch. Switching takes a moment, and the console that is off sends
    /// no picture ("Kein Signal").
    /// </summary>
    public sealed class DemoSources : SourceControlBase
    {
        public static readonly DemoSources Instance = new DemoSources();

        DemoSources() { }

        public override string Id => "demo";
        public override string Name => "Demo";
        public override string Description => T("demo.sources.name");

        public override PluginStatus Status() => new PluginStatus(true, T("common.ready"));

        public override IReadOnlyList<SourceInfo> Sources() =>
            DemoGames.Consoles.Select(c => new SourceInfo(c.SourceRef.Substring(c.SourceRef.IndexOf(':') + 1), c.Name)).ToList();

        /// <summary>Takes a moment, like a TV that switches its input.</summary>
        public override Task Activate(string sourceId) => Task.Delay(SwitchMs);

        public override Task<bool?> Signal(string sourceId) =>
            Task.FromResult<bool?>(DemoGames.Consoles.FirstOrDefault(c => c.SourceRef == Id + ":" + sourceId)?.State != ConsoleState.Off);

        const int SwitchMs = 1500;
    }
}
