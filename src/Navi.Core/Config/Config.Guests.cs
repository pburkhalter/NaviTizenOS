namespace Navi.Core
{
    // Guests (`guests`, owner 2026-11-29, Musik's „Gäste“, draft D; Android's Config.guestSsid, f542272).
    public sealed partial class Config
    {
        /// <summary>
        /// The Wi-Fi guests join for Musik's „Gäste“ (`guests.ssid`; its password is the secret <see cref="GuestWifi.Secret"/>,
        /// set on the phone page, never in the config), "" = not set.
        /// </summary>
        public string GuestSsid { get => Str("guests", "ssid"); set => Put("guests", "ssid", value ?? ""); }
    }
}
