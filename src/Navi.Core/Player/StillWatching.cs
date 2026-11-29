using System;
using static Navi.Core.Strings;

namespace Navi.Core.Player
{
    /// <summary>What <see cref="StillWatching"/> shows: the card „Schaust du noch?“ (the player screen's StillCard).</summary>
    public interface IStillView
    {
        /// <summary>The card with [message] (why it asks); „Weiter“ takes the focus.</summary>
        void Show(string message);

        /// <summary>„Hält in 0:45 an“; null hides it (the countdown ran out).</summary>
        void Left(string text);

        void Hide();
    }

    /// <summary>
    /// „Schaust du noch?“ (owner 2026-11-29, G2; Android's player/StillWatching.kt): Navi does not play into an empty room.
    /// An episode during which no key was pressed counts; at the next episode's offer of the [episodes]-th such episode in
    /// a row (<see cref="AtOffer"/>) the card asks instead of the next-episode card. Two hours without a key ask too (films
    /// as well). The card counts a minute down („Hält in 0:45 an“) and then pauses; „Weiter“ goes on, „Stopp“ ends
    /// playback. Any key starts both counts anew. Main thread; nothing runs while it is off ([episodes] 0).
    /// </summary>
    public sealed class StillWatching
    {
        public interface IHost
        {
            /// <summary>The card comes: the menu and the chrome go.</summary>
            void StillShows();
            void StillPause();
            void StillContinue(bool ended);
            void StillStop();
            /// <summary>Playing now (not paused, not between streams).</summary>
            bool StillPlaying { get; }
        }

        /// <summary>Two hours without a key.</summary>
        public const long IdleMs = 2 * 3600_000L;
        /// <summary>The card's countdown before it pauses.</summary>
        public const int CountdownS = 60;

        readonly IStillView ui;
        readonly ITimers timers;
        /// <summary>Episodes in a row without a key before it asks (`watch.stillWatching`, 0 = off).</summary>
        readonly Func<int> episodes;
        readonly IHost host;
        readonly Action idleRun, tickRun;
        int quiet, left;
        bool keyed;

        public StillWatching(IStillView ui, ITimers timers, Func<int> episodes, IHost host)
        {
            this.ui = ui; this.timers = timers; this.episodes = episodes; this.host = host;
            idleRun = Idle;
            tickRun = Tick;
        }

        /// <summary>The card shows.</summary>
        public bool Shown { get; private set; }

        /// <summary>The stream ended while the card showed: „Weiter“ starts the next episode.</summary>
        public bool Ended { get; private set; }

        /// <summary>A key: both counts start anew (the card's own keys too).</summary>
        public void Key()
        {
            keyed = true;
            quiet = 0;
            ArmIdle();
        }

        /// <summary>Playback starts (the first item): the two hours count from here.</summary>
        public void Start() => ArmIdle();

        /// <summary>Another item begins: its own keys count.</summary>
        public void NewItem()
        {
            keyed = false;
            Ended = false;
        }

        /// <summary>At the next episode's offer: true when the card asks instead (the next-episode card waits).</summary>
        public bool AtOffer(string next)
        {
            int n = episodes();
            if (n <= 0) return false;
            quiet = keyed ? 0 : quiet + 1;
            if (quiet < n) return false;
            Show(T("player.still.episodes", quiet, next ?? ""));
            return true;
        }

        /// <summary>The stream ended while the card shows.</summary>
        public void StreamEnded() => Ended = true;

        /// <summary>Back on the card: „Weiter“.</summary>
        public void Back() => Answer(true);

        /// <summary>Another item starts (by a key): the card goes without an answer.</summary>
        public void Dismiss()
        {
            if (Shown) HideCard();
        }

        /// <summary>The card's pills: „Weiter“ (true) or „Stopp“.</summary>
        public void Answer(bool go)
        {
            if (!Shown) return;
            bool wasEnded = Ended;
            HideCard();
            quiet = 0;
            Ended = false;
            ArmIdle();
            if (go) host.StillContinue(wasEnded); else host.StillStop();
        }

        void ArmIdle()
        {
            timers.Cancel(idleRun);
            if (episodes() > 0) timers.PostDelayed(idleRun, IdleMs);
        }

        void Idle()
        {
            if (Shown) return;
            if (!host.StillPlaying) { ArmIdle(); return; }
            Show(T("player.still.hours"));
        }

        void Show(string line)
        {
            host.StillShows();
            Shown = true;
            left = CountdownS;
            ui.Show(line);
            ui.Left(T("player.still.in", Clock(left)));
            timers.Cancel(tickRun);
            timers.PostDelayed(tickRun, 1000);
        }

        void HideCard()
        {
            Shown = false;
            timers.Cancel(tickRun);
            ui.Hide();
        }

        void Tick()
        {
            if (!Shown) return;
            left--;
            if (left > 0)
            {
                ui.Left(T("player.still.in", Clock(left)));
                timers.PostDelayed(tickRun, 1000);
                return;
            }
            ui.Left(null);
            host.StillPause();
        }

        /// <summary>„0:45“.</summary>
        public static string Clock(int s) => (s / 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
            (s % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
    }
}
