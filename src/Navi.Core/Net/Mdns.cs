using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Navi.Core.Net
{
    /// <summary>
    /// A one-shot DNS-SD search over multicast DNS (RFC 6762 §5.1, 6.7; Tizen's counterpart of Android's NsdManager):
    /// the question goes to 224.0.0.251:5353 from an ordinary port, so every responder answers this socket directly
    /// (a "legacy unicast" answer with the service's SRV, TXT and address records); nothing binds port 5353 (the TV's
    /// own responder may hold it) and no group is joined. The second send asks for what the first answers left out (a
    /// responder that sent only the PTR, then the target's address). Blocking, never throws.
    /// </summary>
    public static class Mdns
    {
        public static readonly IPEndPoint Group = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
        public const int A = 1, Ptr = 12, Txt = 16, Aaaa = 28, Srv = 33;

        /// <summary>A service instance as its records describe it (any field may be missing until its record came).</summary>
        public sealed class Service
        {
            public string Instance = "", Target = "";
            public int Port;
            public readonly Dictionary<string, string> Txt = new Dictionary<string, string>();
            public bool HasSrv, HasTxt;
        }

        /// <summary>
        /// The instances of [type] (e.g. <c>_home-assistant._tcp.local</c>) that answer within [timeoutMs], with their
        /// records and each target's address ([ips]: host name → IPv4 first); [to] the address asked (null: the group).
        /// </summary>
        public static List<Service> Browse(string type, long timeoutMs, out Dictionary<string, string> ips, IPEndPoint to = null, Action<string> log = null)
        {
            var services = new Dictionary<string, Service>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            var addresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var target = to ?? Group;
            Discovery.Ask(Query((type, Ptr)), new[] { target }, timeoutMs, s =>
            {
                try { s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255); }
                catch (SocketException) { /* the default TTL works on most networks */ }
            }, (bytes, from) =>
            {
                foreach (var r in Records(bytes))
                {
                    lock (services)
                    {
                        Service Of(string name)
                        {
                            if (!services.TryGetValue(name, out var sv)) { services[name] = sv = new Service { Instance = name }; order.Add(name); }
                            return sv;
                        }
                        switch (r.Type)
                        {
                            case Ptr when r.Name.Equals(type, StringComparison.OrdinalIgnoreCase): Of(r.Target); break;
                            case Srv when IsOf(r.Name, type): { var sv = Of(r.Name); sv.Target = r.Target; sv.Port = r.Port; sv.HasSrv = true; break; }
                            case Txt when IsOf(r.Name, type): { var sv = Of(r.Name); foreach (var kv in r.Txt) sv.Txt[kv.Key] = kv.Value; sv.HasTxt = true; break; }
                            case A: addresses[r.Name] = r.Address; break;
                            case Aaaa: if (!addresses.ContainsKey(r.Name)) addresses[r.Name] = r.Address; break;
                        }
                    }
                }
            }, m => log?.Invoke("mdns: " + m), () =>
            {
                // The second round: the PTR again, and whatever the first answers left out.
                var qs = new List<(string, int)> { (type, Ptr) };
                lock (services)
                    foreach (var sv in services.Values)
                    {
                        if (!sv.HasSrv) qs.Add((sv.Instance, Srv));
                        if (!sv.HasTxt) qs.Add((sv.Instance, Txt));
                        if (sv.Target.Length > 0 && !addresses.ContainsKey(sv.Target)) qs.Add((sv.Target, A));
                    }
                return Query(qs.ToArray());
            }, rounds: 3);
            ips = addresses;
            lock (services) return order.Select(n => services[n]).ToList();
        }

        static bool IsOf(string instance, string type) => instance.EndsWith("." + type, StringComparison.OrdinalIgnoreCase);

        /// <summary>The instance's own label (<c>Home._home-assistant._tcp.local</c> → „Home“, DNS-SD's escapes kept).</summary>
        public static string Label(string instance, string type) =>
            IsOf(instance, type) ? instance.Substring(0, instance.Length - type.Length - 1) : instance;

        // ---- the wire format (RFC 1035 §4) -------------------------------------------------------------------------

        /// <summary>A query (id 0, no flags) asking [questions] (name, type) in class IN with the unicast-response bit.</summary>
        public static byte[] Query(params (string name, int type)[] questions)
        {
            var ms = new MemoryStream();
            void U16(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            U16(0); U16(0); U16(questions.Length); U16(0); U16(0); U16(0);
            foreach (var (name, type) in questions)
            {
                WriteName(ms, name);
                U16(type);
                U16(0x8001);
            }
            return ms.ToArray();
        }

        static void WriteName(Stream s, string name)
        {
            foreach (var label in SplitName(name))
            {
                var b = Encoding.UTF8.GetBytes(label);
                if (b.Length == 0 || b.Length > 63) throw new ArgumentException("DNS label length");
                s.WriteByte((byte)b.Length);
                s.Write(b, 0, b.Length);
            }
            s.WriteByte(0);
        }

        /// <summary>A name's labels; a dot after a backslash belongs to its label (DNS-SD's instance names).</summary>
        static IEnumerable<string> SplitName(string name)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c == '\\' && i + 1 < name.Length) { sb.Append(name[++i]); continue; }
                if (c == '.') { if (sb.Length > 0) yield return sb.ToString(); sb.Clear(); continue; }
                sb.Append(c);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        /// <summary>A resource record of an answer (the fields its type has).</summary>
        public sealed class Record
        {
            public string Name = "", Target = "", Address = "";
            public int Type, Port;
            public Dictionary<string, string> Txt = new Dictionary<string, string>();
        }

        /// <summary>Every record of a response's answer, authority and additional sections; none for a query or a broken message.</summary>
        public static List<Record> Records(byte[] m)
        {
            var outp = new List<Record>();
            try
            {
                if (m.Length < 12 || (m[2] & 0x80) == 0) return outp;
                int qd = U16(m, 4), total = U16(m, 6) + U16(m, 8) + U16(m, 10);
                int p = 12;
                for (int i = 0; i < qd; i++) { ReadName(m, ref p); p += 4; }
                for (int i = 0; i < total; i++)
                {
                    var r = new Record { Name = ReadName(m, ref p) };
                    r.Type = U16(m, p);
                    int len = U16(m, p + 8);
                    int data = p + 10;
                    if (data + len > m.Length) break;
                    p = data + len;
                    int q = data;
                    switch (r.Type)
                    {
                        case Ptr: r.Target = ReadName(m, ref q); break;
                        case Srv: r.Port = U16(m, data + 4); q = data + 6; r.Target = ReadName(m, ref q); break;
                        case A: if (len == 4) r.Address = new IPAddress(new[] { m[data], m[data + 1], m[data + 2], m[data + 3] }).ToString(); break;
                        case Aaaa:
                            if (len == 16) { var b = new byte[16]; Array.Copy(m, data, b, 0, 16); r.Address = new IPAddress(b).ToString(); }
                            break;
                        case Txt:
                            for (int at = data; at < data + len;)
                            {
                                int n = m[at++];
                                if (at + n > data + len) break;
                                var s = Encoding.UTF8.GetString(m, at, n);
                                at += n;
                                int eq = s.IndexOf('=');
                                var k = (eq < 0 ? s : s.Substring(0, eq)).ToLowerInvariant();
                                if (k.Length > 0 && !r.Txt.ContainsKey(k)) r.Txt[k] = eq < 0 ? "" : s.Substring(eq + 1);
                            }
                            break;
                    }
                    outp.Add(r);
                }
            }
            catch (Exception) { /* a broken message: the records read so far */ }
            return outp;
        }

        static int U16(byte[] m, int at) => (m[at] << 8) | m[at + 1];

        /// <summary>A name at [p] (compression pointers followed, at most 32 jumps); [p] moves past it. Dots in labels are escaped.</summary>
        static string ReadName(byte[] m, ref int p)
        {
            var labels = new List<string>();
            int at = p, jumps = 0;
            bool jumped = false;
            while (true)
            {
                int len = m[at];
                if (len == 0) { at++; break; }
                if ((len & 0xC0) == 0xC0)
                {
                    if (++jumps > 32) throw new InvalidDataException("DNS name loop");
                    int to = ((len & 0x3F) << 8) | m[at + 1];
                    if (!jumped) { p = at + 2; jumped = true; }
                    at = to;
                    continue;
                }
                var label = Encoding.UTF8.GetString(m, at + 1, len);
                labels.Add(label.Replace("\\", "\\\\").Replace(".", "\\."));
                at += 1 + len;
            }
            if (!jumped) p = at;
            return string.Join(".", labels);
        }

        // ---- answering (the checks' fake responder) --------------------------------------------------------------------

        /// <summary>The questions of a query (name, type); empty for a response.</summary>
        public static List<(string name, int type)> Questions(byte[] m)
        {
            var outp = new List<(string, int)>();
            try
            {
                if (m.Length < 12 || (m[2] & 0x80) != 0) return outp;
                int qd = U16(m, 4), p = 12;
                for (int i = 0; i < qd; i++) { var n = ReadName(m, ref p); outp.Add((n, U16(m, p))); p += 4; }
            }
            catch (Exception) { }
            return outp;
        }

        /// <summary>A response (id [id]) carrying [records] as answers: (name, type, data) with data already in wire form.</summary>
        public static byte[] Response(int id, IReadOnlyList<(string name, int type, byte[] data)> records)
        {
            var ms = new MemoryStream();
            void U(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            U(id); U(0x8400); U(0); U(records.Count); U(0); U(0);
            foreach (var (name, type, data) in records)
            {
                WriteName(ms, name);
                U(type); U(1); U(0); U(120); U(data.Length);
                ms.Write(data, 0, data.Length);
            }
            return ms.ToArray();
        }

        /// <summary>A name in wire form (an answer's PTR or SRV target).</summary>
        public static byte[] NameData(string name) { var ms = new MemoryStream(); WriteName(ms, name); return ms.ToArray(); }
    }
}
