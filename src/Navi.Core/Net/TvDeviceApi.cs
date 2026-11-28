using System.Collections.Generic;
using System.Text;

namespace Navi.Core.Net
{
    /// <summary>
    /// The Samsung TV's own device API (<see cref="Url"/>, the remote-control service on loopback; no plugin needed): its
    /// LAN address, model, developer host. A neutral helper for the API (the phone page's address), the developer server
    /// and the Samsung TV plugin, so nothing outside <see cref="PluginRegistry"/> names a plugin.
    /// </summary>
    public static class TvDeviceApi
    {
        public const string Url = "http://127.0.0.1:8001/api/v2/";

        /// <summary>The "device" object of the answer (it may carry control characters, which JSON forbids); empty when there is none.</summary>
        public static Dictionary<string, object> Device(string json)
        {
            var clean = new StringBuilder((json ?? "").Length);
            foreach (char c in json ?? "") if (c >= 0x20) clean.Append(c);
            try { return (Json.Parse(clean.ToString()) as Dictionary<string, object>)?.Obj("device") ?? new Dictionary<string, object>(); }
            catch (System.FormatException) { return new Dictionary<string, object>(); }
        }

        /// <summary>The TV's LAN address ("" when unknown).</summary>
        public static string Ip(string json) => Device(json).Str("ip");

        /// <summary>The host the TV's developer mode trusts ("" when none).</summary>
        public static string DeveloperIp(string json) => Device(json).Str("developerIP");

        /// <summary>The model year (device.model "23_KANTSU2E_FTV_OS80" → 2023), 0 = unknown.</summary>
        public static int ModelYear(string json)
        {
            var m = Device(json).Str("model");
            return m.Length > 2 && char.IsDigit(m[0]) && char.IsDigit(m[1]) && m[2] == '_' ? 2000 + (m[0] - '0') * 10 + (m[1] - '0') : 0;
        }
    }
}
