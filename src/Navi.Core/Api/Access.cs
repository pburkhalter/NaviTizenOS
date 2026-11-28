using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Api
{
    /// <summary>
    /// What a request may do by where it comes from and what it sets (Android's api/Access.kt, its texts): a browser page of
    /// another site gets nothing from the API or MCP, posts nothing to the phone page, and a paired client sets no secret,
    /// address or protected key of a plugin. Pure, checked in ApiCheck.
    /// </summary>
    public static class Access
    {
        /// <summary>
        /// Whether [origin] (the <c>Origin</c> header, null = none) is the request's own ([host], the <c>Host</c> header): a page
        /// of another site may not drive the API or MCP (the MCP spec asks servers to check it), and may not post to the
        /// phone page. Only the authority is compared (a reverse proxy may end TLS).
        /// </summary>
        public static bool SameOrigin(string origin, string host)
        {
            if (origin == null) return true;
            // The authority as the browser wrote it ("https://192.168.1.30:8770" → "192.168.1.30:8770"); "null" has none.
            var o = origin.Trim();
            int i = o.IndexOf("://", StringComparison.Ordinal);
            if (i <= 0) return false;
            var rest = o.Substring(i + 3);
            int end = rest.IndexOfAny(new[] { '/', '?', '#' });
            var authority = end >= 0 ? rest.Substring(0, end) : rest;
            return authority.Length > 0 && host != null && string.Equals(authority, host.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether a phone page request is a cross-site one (CSRF): a POST or PUT whose <c>Origin</c> is not its own, or,
        /// without an <c>Origin</c>, whose <c>Sec-Fetch-Site</c> ([fetchSite]) is not same-origin. Without either header
        /// (curl, an old browser) it passes: the session cookie is <c>SameSite=Lax</c> too.
        /// </summary>
        public static bool CrossSite(string method, string origin, string fetchSite, string host)
        {
            if (method != "POST" && method != "PUT") return false;
            if (origin != null) return !SameOrigin(origin, host);
            var f = fetchSite?.Trim().ToLowerInvariant();
            return f != null && f != "same-origin" && f != "none";
        }

        /// <summary>
        /// Why a caller may not set [key] of [plugin]'s setup over the API (<c>navi_setup_input</c>), null = it may. [offered]:
        /// the keys the plugin offers (its fields, its phone page's inputs and actions), anything else is a typo or a probe
        /// (400). [guarded]: its secret fields and inputs, addresses and protected keys — a paired client could otherwise swap
        /// a token or point a service at its own host; only the [admin] token or the phone page set them (403).
        /// </summary>
        public static ApiError SetupInputRefusal(bool admin, string plugin, string key, ICollection<string> offered, ICollection<string> guarded)
        {
            if (!offered.Contains(key)) return new ApiError(400, "unknown key '" + key + "' for " + plugin);
            if (!admin && guarded.Contains(key)) return new ApiError(403, "'" + plugin + "." + key + "' can only be set with the admin token or on the phone setup page");
            return null;
        }

        static readonly string[] LanSuffixes = { ".local", ".lan", ".home", ".home.arpa", ".internal", ".ts.net" };

        /// <summary>
        /// Whether [address] sends its token in the clear across the internet: <c>http://</c> to a host that is no LAN or
        /// tunnel address (private, link-local, loopback and CGNAT/Tailscale IPv4 ranges, IPv6 ULA and link-local,
        /// single-label names and <c>.local</c>, <c>.lan</c>, <c>.home</c>, <c>.home.arpa</c>, <c>.internal</c>,
        /// <c>.ts.net</c>). By name only: nothing is looked up. The phone page saves it anyway and says so.
        /// </summary>
        public static bool CleartextOutside(string address)
        {
            var v = (address ?? "").Trim();
            if (!v.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return false;
            if (!Uri.TryCreate(v, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return false;
            var host = u.Host.ToLowerInvariant().Trim('[', ']').TrimEnd('.');
            if (host.Contains(':')) return !(host == "::1" || host.StartsWith("fd", StringComparison.Ordinal) || host.StartsWith("fc", StringComparison.Ordinal) || host.StartsWith("fe80", StringComparison.Ordinal));
            var parts = host.Split('.');
            var ip = parts.Select(x => int.TryParse(x, out var n) && n >= 0 && n <= 255 ? n : -1).Where(n => n >= 0).ToList();
            if (ip.Count == 4 && parts.Length == 4)
                return !(ip[0] == 10 || ip[0] == 127 || ip[0] == 192 && ip[1] == 168 || ip[0] == 172 && ip[1] >= 16 && ip[1] <= 31 ||
                    ip[0] == 169 && ip[1] == 254 || ip[0] == 100 && ip[1] >= 64 && ip[1] <= 127);
            return host.Contains('.') && !LanSuffixes.Any(s => host.EndsWith(s, StringComparison.Ordinal));
        }
    }
}
