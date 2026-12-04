using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Navi.Core.Api
{
    /// <summary>
    /// Who calls the API (Android's Principal): the admin token (secret "api"), a paired client, nobody. Android's
    /// ALLOWED_IP has no counterpart: the TV's API has no IP allow-list.
    /// </summary>
    public enum Principal { Admin, Client, None }

    /// <summary>
    /// The API's state that both processes need, kept in secrets.json (shared and coherent, see <see cref="Secrets"/>;
    /// never returned by an endpoint), and its access decisions (Android's Pairing.kt and Access.kt):
    /// <code>
    /// api              SHA-256 of the admin token (Android: the token itself) — set by the developer route or
    ///                  PUT /api/v1/secrets/api with the admin token; mints clients and writes secrets over REST
    /// api.clients      [{id, name, hash (SHA-256 of the token), created}] — paired clients, revocable under Zugänge
    /// api.pair.&lt;id&gt;   {name, code, remote, created, status: pending|approved|denied} — a pairing request: the
    ///                  service writes it, the TV's dialog (UI app) decides, the service hands out the token once
    /// api.setup        {pin, until, failures} — the phone setup page's PIN (the TV shows it in its QR code)
    /// </code>
    /// Tokens are 256-bit random, stored only as SHA-256 hashes and compared in constant time.
    /// </summary>
    public static class ApiStore
    {
        const string ClientsKey = "api.clients", PairPrefix = "api.pair.", SetupKey = "api.setup";
        /// <summary>The admin token's secret (Android's name).</summary>
        public const string AdminSecret = "api";
        public const long PairTtlMs = 120_000, SetupTtlMs = 30 * 60_000;
        static readonly RandomNumberGenerator rnd = RandomNumberGenerator.Create();

        static Secrets S => PluginRegistry.SecretStore ?? throw new InvalidOperationException("services not ready");

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        /// <summary>All of the LAN together: six pairing requests per ten minutes, however many devices (or addresses) ask.</summary>
        public static readonly RateWindow Pairings = new RateWindow(6, 10 * 60_000L);

        // ---- access (Android's Access.kt) -------------------------------------------------------------------------------

        /// <summary>
        /// [bearer] is the request's token ("" when none), [adminHash] the admin token's SHA-256 ("" = none set), [paired]
        /// whether a token is a paired client's. No loopback exemption (every app on the TV could otherwise use the API) and
        /// no IP allow-list.
        /// </summary>
        public static Principal PrincipalOf(string bearer, string adminHash, Func<string, bool> paired)
        {
            bearer = bearer ?? "";
            if (bearer.Length > 0 && bearer.Length <= 200 && !string.IsNullOrEmpty(adminHash) && FixedEquals(Sha256Hex(bearer), adminHash)) return Principal.Admin;
            if (bearer.Length > 0 && paired(bearer)) return Principal.Client;
            return Principal.None;
        }

        /// <summary>The caller of a request with [bearer] (the stored admin hash and paired clients).</summary>
        public static Principal Who(string bearer) => PrincipalOf(bearer, S.Get(AdminSecret), ValidToken);

        /// <summary>
        /// Secrets are written over REST only with the admin token: a paired client could otherwise plant an admin token that
        /// outlives its own revocation, or replace a service's token. The phone page writes them its own way.
        /// </summary>
        public static bool MaySetSecret(Principal p) => p == Principal.Admin;

        /// <summary>
        /// Clients are minted (<c>POST /api/v1/clients</c>, without the TV's prompt), listed and removed over REST only with
        /// the admin token: a paired client could otherwise give itself tokens that outlive its own revocation, or revoke others.
        /// </summary>
        public static bool MayManageClients(Principal p) => p == Principal.Admin;

        /// <summary>
        /// The first key of [patch] an API client may not change, or null: <c>api.*</c>, and per plugin the keys
        /// [protectedKeys] names (<see cref="IPlugin.ProtectedKeys"/>: its addresses and pins). Replacing or removing all of
        /// <c>plugins</c> or one plugin's section (null, a string …) would drop those keys with it, so it counts as changing
        /// them. A paired client could otherwise point a service at its own host and collect the token with the next request.
        /// </summary>
        public static string ProtectedKey(Dictionary<string, object> patch, Func<string, ISet<string>> protectedKeys)
        {
            if (patch.ContainsKey("api")) return "api";
            if (!patch.TryGetValue("plugins", out var pv)) return null;
            if (!(pv is Dictionary<string, object> plugins)) return "plugins";
            foreach (var kv in plugins)
            {
                if (!(kv.Value is Dictionary<string, object> p)) return "plugins." + kv.Key;
                var keys = protectedKeys(kv.Key);
                foreach (var k in p.Keys) if (keys.Contains(k)) return "plugins." + kv.Key + "." + k;
            }
            return null;
        }

        // ---- the admin token (Tizen: issued by the developer route, kept as its hash) -------------------------------------

        /// <summary>A fresh admin token (the old one stops working); returns it once, stores only its SHA-256.</summary>
        public static string IssueAdmin()
        {
            var token = RandomToken(32);
            SetAdmin(token);
            return token;
        }

        /// <summary>[token] becomes the admin token (its SHA-256 is stored); null removes it.</summary>
        public static void SetAdmin(string token) => S.Set(AdminSecret, string.IsNullOrEmpty(token) ? null : Sha256Hex(token));

        // ---- paired clients -----------------------------------------------------------------------------------------

        public sealed class Client
        {
            public string Id = "", Name = "";
            public long Created;
        }

        static List<Dictionary<string, object>> ReadClients(string json)
        {
            try { return (Json.Parse(json.Length > 0 ? json : "[]") as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList(); }
            catch { return new List<Dictionary<string, object>>(); }
        }

        /// <summary>The paired clients, oldest first (no hashes).</summary>
        public static List<Client> Clients() =>
            ReadClients(S.Get(ClientsKey)).Select(c => new Client { Id = c.Str("id"), Name = c.Str("name"), Created = c.Long("created") }).ToList();

        /// <summary>A new client with a fresh token; returns the token (shown once, never stored in plain).</summary>
        public static string AddClient(string name) => Mint(name).token;

        /// <summary>
        /// A paired client without the TV prompt (the pairing poll, <c>POST /api/v1/clients</c> with the admin token, the
        /// developer route), listed and revocable like one the TV allowed: its id and its token (shown once, stored only as a hash).
        /// </summary>
        public static (string id, string token) Mint(string name)
        {
            var token = RandomToken(32);
            var id = RandomToken(9);
            var entry = new Dictionary<string, object>
            {
                ["id"] = id, ["name"] = CleanName(name), ["hash"] = Sha256Hex(token), ["created"] = (double)Now,
            };
            S.Update(ClientsKey, cur =>
            {
                var list = ReadClients(cur);
                list.Add(entry);
                return Json.Write(list);
            });
            return (id, token);
        }

        public static bool RemoveClient(string id)
        {
            bool removed = false;
            S.Update(ClientsKey, cur =>
            {
                var list = ReadClients(cur);
                removed = list.RemoveAll(c => c.Str("id") == id) > 0;
                return list.Count == 0 ? null : Json.Write(list);
            });
            return removed;
        }

        /// <summary>True when [token] belongs to a paired client (hash compared in constant time against every client).</summary>
        public static bool ValidToken(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > 200) return false;
            var h = Sha256Hex(token);
            bool ok = false;
            foreach (var c in ReadClients(S.Get(ClientsKey))) ok |= FixedEquals(h, c.Str("hash"));
            return ok;
        }

        public static string CleanName(string name)
        {
            var sb = new StringBuilder();
            foreach (var ch in (name ?? "").Trim()) if (!char.IsControl(ch)) sb.Append(ch);
            var s = sb.ToString();
            if (s.Length > 40) s = s.Substring(0, 40);
            return s.Length > 0 ? s : Strings.T("pair.unnamed");
        }

        // ---- pairing requests -----------------------------------------------------------------------------------------

        public sealed class PairRequest
        {
            public string Id = "", Name = "", Code = "", Remote = "", Status = "pending";
            public long Created;

            public bool Expired(long now) => now - Created > (Status == "pending" ? PairTtlMs : 10 * 60_000L);

            internal string ToJson() => Json.Write(new Dictionary<string, object>
            {
                ["name"] = Name, ["code"] = Code, ["remote"] = Remote, ["created"] = (double)Created, ["status"] = Status,
            });

            internal static PairRequest Parse(string id, string json)
            {
                try
                {
                    var o = Json.Parse(json);
                    return new PairRequest { Id = id, Name = o.Str("name"), Code = o.Str("code"), Remote = o.Str("remote"), Created = o.Long("created"), Status = o.Str("status", "pending") };
                }
                catch { return null; }
            }
        }

        /// <summary>A new request (the service): stored for the TV's dialog.</summary>
        public static PairRequest CreatePair(string name, string remote)
        {
            var r = new PairRequest { Id = RandomToken(12), Name = CleanName(name), Code = RandomDigits(4), Remote = remote ?? "", Created = Now };
            S.Set(PairPrefix + r.Id, r.ToJson());
            return r;
        }

        /// <summary>The request [id] as the file has it now (the TV may have just decided); null when unknown.</summary>
        public static PairRequest GetPair(string id, bool fresh = true)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 40) return null;
            if (fresh) S.Refresh();
            var v = S.Get(PairPrefix + id);
            return v.Length == 0 ? null : PairRequest.Parse(id, v);
        }

        /// <summary>Open requests (the TV's dialog), oldest first; expired ones are dropped.</summary>
        public static List<PairRequest> PendingPairs(bool fresh = true)
        {
            if (fresh) S.Refresh();
            long now = Now;
            var list = new List<PairRequest>();
            foreach (var k in S.Names(PairPrefix))
            {
                var r = PairRequest.Parse(k.Substring(PairPrefix.Length), S.Get(k));
                if (r == null || r.Expired(now)) { S.Set(k, null); continue; }
                if (r.Status == "pending") list.Add(r);
            }
            return list.OrderBy(r => r.Created).ToList();
        }

        /// <summary>The TV's answer (UI app): only a pending, unexpired request changes. True when it did.</summary>
        public static bool Decide(string id, bool allow)
        {
            bool changed = false;
            S.Update(PairPrefix + id, cur =>
            {
                var r = cur.Length > 0 ? PairRequest.Parse(id, cur) : null;
                if (r == null || r.Status != "pending" || r.Expired(Now)) return cur;
                r.Status = allow ? "approved" : "denied";
                changed = true;
                return r.ToJson();
            });
            return changed;
        }

        public static void RemovePair(string id) => S.Set(PairPrefix + id, null);

        /// <summary>Drops expired requests and those answered but never picked up (10 minutes).</summary>
        public static int ExpirePairs()
        {
            long now = Now;
            int open = 0;
            foreach (var k in S.Names(PairPrefix))
            {
                var r = PairRequest.Parse(k.Substring(PairPrefix.Length), S.Get(k));
                if (r == null || r.Expired(now)) S.Set(k, null);
                else if (r.Status == "pending") open++;
            }
            return open;
        }

        // ---- phone setup PIN ------------------------------------------------------------------------------------------

        /// <summary>The open setup PIN, a new one when none is open (or [renew]); valid for 30 minutes.</summary>
        public static string OpenSetup(bool renew = false)
        {
            string pin = null;
            S.Update(SetupKey, cur =>
            {
                long now = Now;
                if (!renew && cur.Length > 0)
                {
                    try
                    {
                        var o = Json.Parse(cur);
                        if (o.Long("until") > now && o.Str("pin").Length == 6) { pin = o.Str("pin"); return cur; }
                    }
                    catch { }
                }
                pin = RandomDigits(6);
                return Json.Write(new Dictionary<string, object> { ["pin"] = pin, ["until"] = (double)(now + SetupTtlMs), ["failures"] = 0.0 });
            });
            return pin;
        }

        /// <summary>The open PIN or null (no side effects).</summary>
        public static string SetupPin()
        {
            try
            {
                var o = Json.Parse(S.Get(SetupKey).Length > 0 ? S.Get(SetupKey) : "{}");
                return o.Long("until") > Now && o.Str("pin").Length == 6 ? o.Str("pin") : null;
            }
            catch { return null; }
        }

        public enum PinResult { Ok, Wrong, NotOpen }

        /// <summary>Checks a PIN from the phone (constant time); five wrong ones close the setup.</summary>
        public static PinResult CheckSetupPin(string given)
        {
            var result = PinResult.NotOpen;
            S.Update(SetupKey, cur =>
            {
                if (cur.Length == 0) return cur;
                Dictionary<string, object> o;
                try { o = Json.Parse(cur) as Dictionary<string, object>; } catch { return null; }
                if (o == null || o.Long("until") <= Now || o.Str("pin").Length != 6) return null;
                if (FixedEquals((given ?? "").Trim(), o.Str("pin"))) { result = PinResult.Ok; return cur; }
                result = PinResult.Wrong;
                long f = o.Long("failures") + 1;
                if (f >= 5) return null;
                o["failures"] = (double)f;
                return Json.Write(o);
            });
            return result;
        }

        public static void CloseSetup() => S.Set(SetupKey, null);

        /// <summary>
        /// A save on the phone page (the service): counted in the open setup's record, so the TV's page in the other
        /// process says "Gespeichert" (<see cref="SetupSaves"/>; Android's WebSetup.saves). Nothing while none is open.
        /// </summary>
        public static void NoteSetupSave()
        {
            S.Update(SetupKey, cur =>
            {
                if (cur.Length == 0) return cur;
                Dictionary<string, object> o;
                try { o = Json.Parse(cur) as Dictionary<string, object>; } catch { return cur; }
                if (o == null) return cur;
                o["saves"] = (double)(o.Long("saves") + 1);
                return Json.Write(o);
            });
        }

        /// <summary>The saves counted since the open setup began (0 while none is open; no side effects).</summary>
        public static long SetupSaves()
        {
            try
            {
                var s = S.Get(SetupKey);
                return s.Length > 0 ? Json.Parse(s).Long("saves") : 0;
            }
            catch { return 0; }
        }

        // ---- addresses --------------------------------------------------------------------------------------------------

        /// <summary>Where phones and clients reach the API: config api.url, else https://&lt;LAN address&gt;:&lt;port&gt;.</summary>
        public static string BaseUrl()
        {
            var cfg = PluginRegistry.Config;
            var url = cfg?.ApiUrl ?? "";
            if (url.StartsWith("https://") || url.StartsWith("http://")) return url;
            return "https://" + (LanAddress() ?? "tv") + ":" + (cfg?.ApiPort ?? Config.DefaultApiPort);
        }

        /// <summary>
        /// The phone page with the PIN filled in (opens one when none is open), opened at [anchor] (a plugin id or one of
        /// WebSetup's anchors): <c>at</c> tells the page which section to open (a browser does not send the fragment), the
        /// fragment scrolls there (Android's WebSetup.urlFor).
        /// </summary>
        public static string SetupUrl(string anchor = "") =>
            BaseUrl() + "/setup?pin=" + OpenSetup() + (string.IsNullOrEmpty(anchor) ? "" : "&at=" + Uri.EscapeDataString(anchor) + "#" + anchor);

        static string lanIp;
        static long lanAt;

        /// <summary>This device's IPv4 address in the LAN (cached a minute); null when there is none.</summary>
        public static string LanAddress()
        {
            if (lanIp != null && Now - lanAt < 60_000) return lanIp;
            string best = null;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != AddressFamily.InterNetwork || System.Net.IPAddress.IsLoopback(a.Address)) continue;
                        var s = a.Address.ToString();
                        if (s.StartsWith("169.254.")) continue;
                        // Prefer private LAN ranges (a TV has no other kind, but a Mac running the tests may).
                        bool lan = s.StartsWith("192.168.") || s.StartsWith("10.") || s.StartsWith("172.");
                        if (best == null || lan) best = s;
                        if (lan) break;
                    }
                }
            }
            catch { }
            if (best == null)
            {
                // The TV's own device API knows its LAN address (as the Samsung TV plugin uses it); not on the Mac.
                try
                {
                    var t = Net.Http.Get(Net.TvDeviceApi.Url, null, 2000);
                    if (t.Wait(2500) && t.Result.Ok)
                    {
                        var ip = Net.TvDeviceApi.Ip(t.Result.Text());
                        if (ip.Length > 0) best = ip;
                    }
                }
                catch { }
            }
            lanIp = best;
            lanAt = Now;
            return best;
        }

        /// <summary>"AB:CD:…" (Android's format) of a DER certificate file; "" when there is none.</summary>
        public static string Fingerprint(string certFile)
        {
            try
            {
                if (!File.Exists(certFile)) return "";
                return Colons(Net.Tls.Sha256Hex(File.ReadAllBytes(certFile)));
            }
            catch { return ""; }
        }

        public static string Colons(string hex)
        {
            var sb = new StringBuilder();
            for (int i = 0; i + 1 < hex.Length; i += 2) { if (i > 0) sb.Append(':'); sb.Append(char.ToUpperInvariant(hex[i])).Append(char.ToUpperInvariant(hex[i + 1])); }
            return sb.ToString();
        }

        // ---- helpers ----------------------------------------------------------------------------------------------------

        public static string RandomToken(int bytes)
        {
            var b = new byte[bytes];
            lock (rnd) rnd.GetBytes(b);
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public static string RandomDigits(int n)
        {
            var sb = new StringBuilder(n);
            var b = new byte[4];
            for (int i = 0; i < n; i++)
            {
                uint v;
                do { lock (rnd) rnd.GetBytes(b); v = BitConverter.ToUInt32(b, 0); } while (v >= 4_294_967_290u); // no modulo bias
                sb.Append((char)('0' + v % 10));
            }
            return sb.ToString();
        }

        public static string Sha256Hex(string s) => Net.Tls.Sha256Hex(Encoding.UTF8.GetBytes(s ?? ""));

        static readonly System.Text.RegularExpressions.Regex HostName =
            new System.Text.RegularExpressions.Regex("^[A-Za-z0-9]([A-Za-z0-9_-]{0,62})(\\.[A-Za-z0-9_-]{1,63})*\\.?$");

        /// <summary>
        /// [raw] as a service address, or null when it is none (Android's Access.normalizeAddress):
        /// <c>http(s)://host[:port][/path]</c> without a trailing slash (so "http://x/" and "http://x" are the same server),
        /// or a bare host name or IP with an optional port. No user info, query or fragment: they have no place in a
        /// server address.
        /// </summary>
        public static string NormalizeAddress(string raw)
        {
            var v = (raw ?? "").Trim();
            if (v.Length == 0 || v.Any(c => char.IsWhiteSpace(c) || c < 0x20)) return null;
            if (v.Contains("://"))
            {
                if (!Uri.TryCreate(v, UriKind.Absolute, out var u)) return null;
                var scheme = u.Scheme.ToLowerInvariant();
                if (scheme != "http" && scheme != "https") return null;
                int start = v.IndexOf("://", StringComparison.Ordinal) + 3;
                int end = v.IndexOfAny(new[] { '/', '?', '#' }, start);
                var authority = end < 0 ? v.Substring(start) : v.Substring(start, end - start);
                if (authority.Length == 0 || authority.IndexOf('@') >= 0 || v.IndexOf('?') >= 0 || v.IndexOf('#') >= 0) return null;
                return v.TrimEnd('/');
            }
            int colon = v.IndexOf(':');
            var host = colon < 0 ? v : v.Substring(0, colon);
            var port = colon < 0 ? "" : v.Substring(colon + 1);
            if (!HostName.IsMatch(host)) return null;
            if (port.Length > 0 && !(int.TryParse(port, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= 65535)) return null;
            return v;
        }

        /// <summary>Compares in time that depends only on the lengths (tokens, hashes, PINs).</summary>
        public static bool FixedEquals(string a, string b)
        {
            a = a ?? ""; b = b ?? "";
            int diff = a.Length ^ b.Length;
            for (int i = 0; i < a.Length && i < b.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }

    /// <summary>At most [max] events per sliding [windowMs] (Android's RateWindow; pure: ApiCheck's RateWindowChecks).</summary>
    public sealed class RateWindow
    {
        readonly int max;
        readonly long windowMs;
        readonly Queue<long> times = new Queue<long>();

        public RateWindow(int max, long windowMs) { this.max = max; this.windowMs = windowMs; }

        /// <summary>Counts an event at [now] and true, or false (not counted) when [max] happened within the window already.</summary>
        public bool Take(long now)
        {
            lock (times)
            {
                Drop(now);
                if (times.Count >= max) return false;
                times.Enqueue(now);
                return true;
            }
        }

        /// <summary>Whether [max] events happened within the window (nothing is counted).</summary>
        public bool Full(long now)
        {
            lock (times)
            {
                Drop(now);
                return times.Count >= max;
            }
        }

        void Drop(long now)
        {
            while (times.Count > 0 && now - times.Peek() >= windowMs) times.Dequeue();
        }
    }

    /// <summary>
    /// A <see cref="RateWindow"/> per client address (Android's AddressLimits): requests per address (<see cref="Requests"/>
    /// per 10 s) and failed logins per address (<see cref="FailedLogins"/> per minute, then every request of that address is
    /// refused until the window passes). Sliding windows (review 2026-11-28: the fixed ones let a burst through when it
    /// straddled a window's end). At most <see cref="MaxAddresses"/> addresses are kept; more start over (a LAN has a few
    /// dozen).
    /// </summary>
    public sealed class AddressLimits
    {
        public const int MaxAddresses = 256, Requests = 60, FailedLogins = 20;
        public const long RequestsMs = 10_000L, FailedLoginsMs = 60_000L;
        readonly int max;
        readonly long windowMs;
        readonly Dictionary<string, RateWindow> windows = new Dictionary<string, RateWindow>();

        public AddressLimits(int max, long windowMs) { this.max = max; this.windowMs = windowMs; }

        RateWindow Of(string address)
        {
            lock (windows)
            {
                if (windows.Count >= MaxAddresses && !windows.ContainsKey(address)) windows.Clear();
                if (!windows.TryGetValue(address, out var w)) windows[address] = w = new RateWindow(max, windowMs);
                return w;
            }
        }

        /// <summary>Counts an event of [address]; false when the address is over its limit (the event is not counted).</summary>
        public bool Take(string address, long now) => Of(address ?? "").Take(now);

        /// <summary>Whether [address] is over its limit (nothing is counted).</summary>
        public bool Full(string address, long now)
        {
            RateWindow w;
            lock (windows) windows.TryGetValue(address ?? "", out w);
            return w != null && w.Full(now);
        }
    }
}
