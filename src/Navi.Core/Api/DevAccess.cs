using System;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using Navi.Core.Net;

namespace Navi.Core.Api
{
    /// <summary>
    /// Who may use the UI app's developer server (LocalServer, port 8765; security review 2026-11-28: „not an open door
    /// in any build“). It exists only in a build that carries a developer token: scripts/deploy.sh (and the Mac preview)
    /// make one per Mac in a file (mode 600, never printed) and build with its SHA-256 as assembly metadata
    /// (<see cref="MetadataKey"/>); a build without it (a friend's release, check.sh's tpk) has no developer server.
    /// Every request carries the token (<see cref="Header"/>), from the TV itself or the TV's developer host (loopback is
    /// not trusted on its own: any app or web page on the TV reaches it); a request with an Origin header (a web page)
    /// is refused, and the Host header must be an IP address (no DNS rebinding).
    /// </summary>
    public static class DevAccess
    {
        public const string Header = "X-Navi-Dev-Token";
        public const string MetadataKey = "NaviDevTokenHash";

        public enum Verdict { Allowed, Forbidden, Unauthorized }

        /// <summary>The token hash [a] carries (64 hex digits, lower case); null = no developer server in this build.</summary>
        public static string HashOf(Assembly a)
        {
            try
            {
                var v = a.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(m => m.Key == MetadataKey)?.Value;
                return IsHash(v) ? v.ToLowerInvariant() : null;
            }
            catch { return null; }
        }

        public static bool IsHash(string v) =>
            v != null && v.Length == 64 && v.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F');

        /// <summary>
        /// One request: [hash] the build's (null: none), [trustedPeer] it comes from the TV itself or its developer host,
        /// [host] its Host header, [origin] its Origin header (null when absent), [token] its <see cref="Header"/>.
        /// </summary>
        public static Verdict Check(string hash, bool trustedPeer, string host, string origin, string token)
        {
            if (!IsHash(hash) || !trustedPeer || !IpHost(host) || !string.IsNullOrEmpty(origin)) return Verdict.Forbidden;
            var t = (token ?? "").Trim();
            if (t.Length == 0) return Verdict.Unauthorized;
            var got = Encoding.ASCII.GetBytes(Tls.Sha256Hex(Encoding.UTF8.GetBytes(t)));
            var want = Encoding.ASCII.GetBytes(hash.ToLowerInvariant());
            int diff = got.Length ^ want.Length;
            for (int i = 0; i < Math.Min(got.Length, want.Length); i++) diff |= got[i] ^ want[i];
            return diff == 0 ? Verdict.Allowed : Verdict.Unauthorized;
        }

        /// <summary>The Host header names an IP address (with or without a port; IPv6 in brackets) or localhost.</summary>
        public static bool IpHost(string host)
        {
            var h = (host ?? "").Trim();
            if (h.StartsWith("[", StringComparison.Ordinal))
            {
                int end = h.IndexOf(']');
                if (end < 0) return false;
                h = h.Substring(1, end - 1);
            }
            else if (h.Count(c => c == ':') == 1) h = h.Substring(0, h.IndexOf(':'));
            return h == "localhost" || h.Length > 0 && IPAddress.TryParse(h, out _);
        }
    }
}
