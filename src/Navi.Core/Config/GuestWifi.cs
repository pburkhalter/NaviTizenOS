using System;
using System.Linq;
using System.Text;

namespace Navi.Core
{
    /// <summary>
    /// The guests' Wi-Fi as a QR code (owner 2026-11-29, Musik's „Gäste“, draft D; Android's data/GuestWifi.kt, f542272):
    /// the network's name in the config (<see cref="Config.GuestSsid"/>, `guests.ssid`), its password a secret
    /// (<see cref="Secret"/>) that the TV shows only inside the code and as dots. The text is the format phone cameras join
    /// from (<c>WIFI:T:WPA;S:&lt;name&gt;;P:&lt;password&gt;;;</c>, without a password <c>T:nopass</c>).
    /// </summary>
    public static class GuestWifi
    {
        /// <summary>The password's secret (secrets.json; never in the config, a reply or a log).</summary>
        public const string Secret = "guests.wifi";

        /// <summary>What a Wi-Fi name and a WPA password may be (IEEE 802.11: 32 bytes; WPA: 8–63 characters).</summary>
        public const int SsidMax = 32, PasswordMin = 8, PasswordMax = 63;

        /// <summary>A newly entered password takes precedence over the form's open-network checkbox.</summary>
        public static string PasswordForSave(string entered, bool open, Func<string> stored)
        {
            if (!string.IsNullOrEmpty(entered)) return entered;
            return open ? "" : stored();
        }

        /// <summary>The QR code's text for [ssid] and [password] ("" = an open network); null without a name.</summary>
        public static string QrText(string ssid, string password)
        {
            if (string.IsNullOrEmpty(ssid)) return null;
            password = password ?? "";
            var sec = password.Length == 0 ? "T:nopass;" : "T:WPA;";
            return "WIFI:" + sec + "S:" + Escape(ssid) + ";" + (password.Length == 0 ? "" : "P:" + Escape(password) + ";") + ";";
        }

        /// <summary>Why [ssid] / [password] cannot be stored ("ssid", "password"), or null (the phone page's form).</summary>
        public static string Problem(string ssid, string password)
        {
            ssid = ssid ?? "";
            password = password ?? "";
            if (ssid.Length == 0) return "ssid";
            if (Encoding.UTF8.GetByteCount(ssid) > SsidMax || ssid.Any(char.IsControl)) return "ssid";
            if (password.Length > 0 && (password.Length < PasswordMin || password.Length > PasswordMax || password.Any(char.IsControl))) return "password";
            return null;
        }

        /// <summary>The format's special characters behind a backslash: \ ; , : "</summary>
        static string Escape(string s)
        {
            var b = new StringBuilder(s.Length + 4);
            foreach (var c in s)
            {
                if (c == '\\' || c == ';' || c == ',' || c == ':' || c == '"') b.Append('\\');
                b.Append(c);
            }
            return b.ToString();
        }
    }
}
