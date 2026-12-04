using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Jellyfin
{
    /// <summary>
    /// Jellyfin's client discovery (Android's JfDiscovery, docs/plugins.md → Jellyfin → Discovery): the text
    /// <c>who is JellyfinServer?</c> as a UDP broadcast to port 7359 (255.255.255.255 and each interface's own broadcast
    /// address, sent twice against a lost packet); every server answers the sender directly with
    /// <c>{"Address":"http://…:8096","Id":"…","Name":"…"}</c>. Blocking, never throws.
    /// </summary>
    public static class JfDiscovery
    {
        public const int Port = 7359;
        public const string AskText = "who is JellyfinServer?";

        /// <summary>
        /// The servers that answer within [timeoutMs] (300 ms to 15 s); [targets] the addresses asked (null: the broadcast
        /// addresses), [port] theirs (the checks' fake servers listen on loopback).
        /// </summary>
        public static List<Found> Find(long timeoutMs, IReadOnlyList<IPAddress> targets = null, int port = Port, Action<string> log = null)
        {
            var total = Math.Max(300, Math.Min(15_000, timeoutMs));
            var to = (targets ?? Discovery.BroadcastAddresses()).Select(a => new IPEndPoint(a, port)).ToList();
            var answers = new List<KeyValuePair<string, Found>>();
            Discovery.Ask(Encoding.ASCII.GetBytes(AskText), to, total, s => s.EnableBroadcast = true, (bytes, from) =>
            {
                var a = Parse(Encoding.UTF8.GetString(bytes));
                if (a != null) answers.Add(a.Value);
            }, m => log?.Invoke("jellyfin discovery: " + m));
            return Dedupe(answers);
        }

        /// <summary>One server's answer as (its id, what was found); null for anything else (another program on the port).</summary>
        public static KeyValuePair<string, Found>? Parse(string text)
        {
            Dictionary<string, object> o;
            try { o = Json.Parse((text ?? "").Trim()) as Dictionary<string, object>; }
            catch (Exception) { return null; }
            if (o == null) return null;
            var address = Discovery.CleanUrl(o.Str("Address"));
            if (address == null) return null;
            var name = o.Str("Name").Trim();
            if (name.Length == 0) name = new Uri(address).Host;
            var id = o.Str("Id").Trim();
            if (id.Length == 0) id = address;
            return new KeyValuePair<string, Found>(id, new Found(name, address));
        }

        /// <summary>The first answer per server id (a server answers each broadcast address it got), in the order they came.</summary>
        public static List<Found> Dedupe(IEnumerable<KeyValuePair<string, Found>> answers)
        {
            var seen = new HashSet<string>();
            return answers.Where(a => seen.Add(a.Key.ToLowerInvariant())).Select(a => a.Value).ToList();
        }
    }

    public sealed partial class JellyfinPlugin : IDiscoverable
    {
        /// <summary>The addresses the search asks (null: the broadcast addresses) and their port; the checks' fake servers.</summary>
        internal IReadOnlyList<IPAddress> DiscoveryTargets { get; set; }
        internal int DiscoveryPort { get; set; } = JfDiscovery.Port;

        /// <summary>Servers that answer Jellyfin's UDP discovery (<see cref="JfDiscovery"/>), on a worker.</summary>
        public Task<IReadOnlyList<Found>> Discover(long timeoutMs = 3000) =>
            Task.Run(() => (IReadOnlyList<Found>)JfDiscovery.Find(timeoutMs, DiscoveryTargets, DiscoveryPort, Log));

        /// <summary>[found]'s address as the library's, like the phone page's field: a new server drops the stored login.</summary>
        public async Task<string> UseFound(Found found)
        {
            var url = Discovery.CleanUrl(found?.Address);
            if (url == null) return T("jellyfin.discovery.bad_address");
            bool moved = false;
            Host.EditSettings(Id, st => { moved = st.Str("url").TrimEnd('/') != url; st["url"] = url; });
            if (moved) foreach (var n in SecretNames) Host.SetSecret(Id + "." + n, null);
            return await PhoneInput("url", url).ConfigureAwait(false);
        }
    }
}
