namespace Navi.Core
{
    // Profiles (`profiles`, owner 2026-11-29, I1; Android's Config.profilesAsk / profilesGuest).
    public sealed partial class Config
    {
        /// <summary>„Wer sieht gerade fern?“ at a cold start and after standby (`profiles.ask`, default on).</summary>
        public bool ProfilesAsk { get => Bool("profiles", "ask", true); set => Put("profiles", "ask", value); }

        /// <summary>The account shown as „Gast“ (`profiles.guest`), "" = none.</summary>
        public string ProfilesGuest { get => Str("profiles", "guest"); set => Put("profiles", "guest", value ?? ""); }
    }
}
