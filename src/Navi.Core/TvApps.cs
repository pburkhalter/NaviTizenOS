using System.Linq;

namespace Navi.Core
{
    /// <summary>
    /// Which installed Tizen apps people open (Ansehen's app rows and the API's app list): store apps (a 10-character
    /// package prefix such as "rJeHak5zRg.Spotify") and a few built-ins without a store id; no background services,
    /// no Samsung tools (Security Center, Workspace, the e-manual, ids shown as labels).
    /// </summary>
    public static class TvApps
    {
        public const string NaviId = "ch.pburkhalter.navi", ServiceId = "ch.pburkhalter.navi.service";

        /// <summary>Apps without a store id that people open (Netflix and Prime Video on The Frame, the browser, Apple TV).</summary>
        static readonly string[] BuiltIns = { "org.tizen.netflix-app", "org.tizen.primevideo", "org.tizen.browser", "com.samsung.tv.aria-video" };

        static readonly string[] SystemIdParts = { "securitycenter", "workspace", "emanual", "service", ".topshelf", ".tvdevicemanager" };

        public static bool IsUserApp(string id, string label)
        {
            id = id ?? "";
            label = label ?? "";
            if (id == NaviId || id == ServiceId) return false;
            var l = label.ToLowerInvariant();
            bool store = id.Length > 11 && id[10] == '.' && id.Substring(0, 10).All(char.IsLetterOrDigit);
            if (!store && !BuiltIns.Contains(id)) return false;
            if (SystemIdParts.Any(x => id.ToLowerInvariant().Contains(x))) return false;
            // A label that is itself an id ("2023.SmartTV.Kant" on The Frame) belongs to a system component.
            if (label.IndexOf(' ') < 0 && label.Count(ch => ch == '.') >= 2) return false;
            return !(l.Contains("service") || l.Contains("promotion") || l.Contains("privacy"));
        }

        /// <summary>The label people know ("Spotify - Music and Podcasts" → "Spotify").</summary>
        public static string CleanLabel(string label) => (label ?? "").Replace(" - Music and Podcasts", "");
    }
}
