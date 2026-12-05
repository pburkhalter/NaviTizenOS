namespace Navi.Playback
{
    /// <summary>
    /// The video player's views made ahead (the perf round of 2026-12-05): its overlay and the menu's bar and panels, ≈ 150
    /// views that the key opening a film made in its own frame (17 ms on the Mac, the TV's worst first opening). Ansehen
    /// builds one set in an idle step after its likely views (<see cref="BuildAhead"/>, Klar's and Fokus's Ansehen), the
    /// next <see cref="PlayerScreen"/> takes it (<see cref="Take"/>; without one it makes its own as before), and Ansehen
    /// builds the next set when it shows again. A memory trim drops it (<see cref="Drop"/>). UI thread.
    /// </summary>
    sealed class PlayerSpare
    {
        public readonly Style St;
        public readonly PlayerOverlay Overlay;
        public readonly ControlBar Bar;
        public readonly MenuPanel List;
        public readonly CardStrip Strip;
        public readonly InfoPanel Info;

        PlayerSpare(Style st)
        {
            St = st;
            Overlay = new PlayerOverlay(st);
            Bar = new ControlBar(st);
            List = new MenuPanel(st);
            Strip = new CardStrip(st);
            Info = new InfoPanel(st);
        }

        static PlayerSpare spare;

        /// <summary>The set made ahead, else a new one (in the opening key's frame, as before).</summary>
        public static PlayerSpare Take()
        {
            var s = spare;
            spare = null;
            return s ?? new PlayerSpare(Style.Of());
        }

        /// <summary>One idle step: a set made when none waits and no player shows; false when there is nothing to make.</summary>
        public static bool BuildAhead()
        {
            if (spare != null || PlayerScreen.Live != null) return false;
            spare = new PlayerSpare(Style.Of());
            return true;
        }

        /// <summary>Memory short (Navi behind another app): the set goes; Ansehen makes it again later.</summary>
        public static void Drop()
        {
            var s = spare;
            spare = null;
            if (s == null) return;
            Ui.DisposeTree(s.Overlay.Root);
            foreach (var v in new Tizen.NUI.BaseComponents.View[] { s.Bar, s.List, s.Strip, s.Info }) Ui.DisposeTree(v);
        }
    }
}
