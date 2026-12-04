using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.HomeAssistant
{
    /// <summary>
    /// Home Assistant on the home network (Android's HaDiscovery, docs/plugins.md → Home Assistant → Discovery): mDNS
    /// <c>_home-assistant._tcp</c> (<see cref="Mdns"/>: a one-shot question, the answers come to this socket); each
    /// installation named by its TXT records (<c>location_name</c>, <c>internal_url</c> / <c>base_url</c>, <c>uuid</c>).
    /// Blocking, never throws.
    /// </summary>
    public static class HaDiscovery
    {
        public const string Type = "_home-assistant._tcp.local";

        /// <summary>The installations that answer within [timeoutMs] (500 ms to 15 s); [to] the address asked (null: the mDNS group).</summary>
        public static List<Found> Find(long timeoutMs, IPEndPoint to = null, Action<string> log = null)
        {
            var services = Mdns.Browse(Type, Math.Max(500, Math.Min(15_000, timeoutMs)), out var ips, to, m => log?.Invoke("homeassistant discovery: " + m));
            var answers = new List<KeyValuePair<string, Found>>();
            foreach (var s in services)
            {
                ips.TryGetValue(s.Target, out var ip);
                var f = Found(Mdns.Label(s.Instance, Type), s.Txt, ip, s.HasSrv ? s.Port : 0);
                if (f != null) answers.Add(f.Value);
            }
            return Dedupe(answers);
        }

        /// <summary>
        /// One Home Assistant as (its id, what was found) from its service [name], [txt] records and resolved [ip] / [port]:
        /// named by <c>location_name</c>, addressed by <c>internal_url</c>, else <c>base_url</c>, else
        /// <c>http://&lt;ip&gt;:&lt;port&gt;</c>; a <c>.local</c> name in the URL becomes [ip] (the TV resolves no mDNS
        /// names). Null when no address comes out.
        /// </summary>
        public static KeyValuePair<string, Found>? Found(string name, IReadOnlyDictionary<string, string> txt, string ip, int port)
        {
            string hostIp = null;
            if (!string.IsNullOrEmpty(ip))
            {
                int zone = ip.IndexOf('%');
                hostIp = zone >= 0 ? ip.Substring(0, zone) : ip;
                if (hostIp.Length == 0) hostIp = null;
            }
            string url = null;
            foreach (var k in new[] { "internal_url", "base_url" })
                if (txt.TryGetValue(k, out var v) && (url = Discovery.CleanUrl(v)) != null) break;
            if (url != null) url = LocalToIp(url, hostIp);
            else if (hostIp != null && port >= 1 && port <= 65535) url = "http://" + Discovery.HostPart(hostIp) + ":" + port;
            else return null;
            var label = txt.TryGetValue("location_name", out var ln) && ln.Trim().Length > 0 ? ln.Trim() : Unescape(name).Trim();
            if (label.Length == 0) label = "Home Assistant";
            var id = txt.TryGetValue("uuid", out var u) && u.Trim().Length > 0 ? u.Trim() : url;
            return new KeyValuePair<string, Found>(id, new Found(label, url));
        }

        /// <summary>The first answer per installation (<c>uuid</c>), in the order they came.</summary>
        public static List<Found> Dedupe(IEnumerable<KeyValuePair<string, Found>> answers)
        {
            var seen = new HashSet<string>();
            return answers.Where(a => seen.Add(a.Key.ToLowerInvariant())).Select(a => a.Value).ToList();
        }

        /// <summary>[url] with a <c>.local</c> host replaced by [ip] (port and path kept); unchanged otherwise.</summary>
        static string LocalToIp(string url, string ip)
        {
            if (ip == null) return url;
            var u = new Uri(url);
            if (!u.Host.ToLowerInvariant().TrimEnd('.').EndsWith(".local", StringComparison.Ordinal)) return url;
            var port = u.IsDefaultPort ? "" : ":" + u.Port;
            return (u.Scheme + "://" + Discovery.HostPart(ip) + port + u.AbsolutePath).TrimEnd('/');
        }

        static readonly Regex Escape = new Regex(@"\\(\d{3})|\\(.)", RegexOptions.CultureInvariant);

        /// <summary>DNS-SD's escapes in a service name (<c>Home\032Assistant</c> → „Home Assistant“).</summary>
        public static string Unescape(string name) =>
            Escape.Replace(name ?? "", m => m.Groups[1].Success ? ((char)int.Parse(m.Groups[1].Value)).ToString() : m.Groups[2].Value);
    }

    public sealed partial class HomeAssistantPlugin : IDiscoverable
    {
        /// <summary>The address the search asks (null: the mDNS group); the checks' fake responder.</summary>
        internal IPEndPoint DiscoveryTarget { get; set; }

        /// <summary>Home Assistants that answer mDNS <c>_home-assistant._tcp</c> (<see cref="HaDiscovery"/>), on a worker.</summary>
        public Task<IReadOnlyList<Found>> Discover(long timeoutMs = 3000) =>
            Task.Run(() => (IReadOnlyList<Found>)HaDiscovery.Find(timeoutMs, DiscoveryTarget, m => Host.Log(m)));

        /// <summary>
        /// [found]'s address as Home Assistant's, like the phone page's field: another server drops the stored token and the
        /// pinned certificate (both belonged to the old one).
        /// </summary>
        public async Task<string> UseFound(Found found)
        {
            var url = Discovery.CleanUrl(found?.Address);
            if (url == null) return T("homeassistant.discovery.bad_address");
            bool moved = false;
            Host.EditSettings(Id, st =>
            {
                moved = st.Str("url").TrimEnd('/') != url;
                st["url"] = url;
                if (moved) st.Remove("wsCertSha256");
            });
            if (moved) foreach (var n in SecretNames) Host.SetSecret(Id + "." + n, null);
            return await PhoneInput("url", url).ConfigureAwait(false);
        }
    }
}
