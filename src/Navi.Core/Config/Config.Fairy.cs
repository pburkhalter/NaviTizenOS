namespace Navi.Core
{
    // The fairy (`fairy`, Einstellungen → Aussehen; Android's FairyLayer reads the same keys).
    public sealed partial class Config
    {
        /// <summary>The fairy shows at all (`fairy.enabled`; unset: the design's default, <see cref="FairyByDefault"/>, Android's
        /// fairyEnabled); off: no fairy, no fairy sounds, messages as a toast.</summary>
        public bool FairyEnabled { get => Bool("fairy", "enabled", FairyByDefault); set => Put("fairy", "enabled", value); }

        /// <summary>She gets bored and does tricks (`fairy.lively`, default on).</summary>
        public bool FairyLively { get => Bool("fairy", "lively", true); set => Put("fairy", "lively", value); }

        /// <summary>Time without a key until she gets bored (`fairy.boredAfter` in seconds, default 60, at least 5).</summary>
        public long FairyBoredMs => System.Math.Max(Long("fairy", "boredAfter", 60), 5) * 1000;

        /// <summary>Time without a key until she flies away (`fairy.awayAfter` in seconds, default 120, at least 10).</summary>
        public long FairyAwayMs => System.Math.Max(Long("fairy", "awayAfter", 120), 10) * 1000;
    }
}
