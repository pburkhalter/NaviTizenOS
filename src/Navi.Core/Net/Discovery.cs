using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Navi.Core.Net
{
    /// <summary>
    /// What the plugins' searches on the home network share (<see cref="IDiscoverable"/>; Android's JfDiscovery and
    /// HaDiscovery helpers): a found server's address cleaned like the phone page's field, the IPv4 broadcast
    /// addresses, a datagram loop that sends twice (a packet lost on the way out) and collects answers until its time is up.
    /// Plain .NET sockets: the TV's .NET Core 2.1 and the Mac's .NET 8.
    /// </summary>
    public static class Discovery
    {
        /// <summary>[raw] as a server address (<c>http(s)://host[:port][/path]</c>, no trailing slash), or null when it is none.</summary>
        public static string CleanUrl(string raw)
        {
            var v = (raw ?? "").Trim();
            if (v.Length == 0 || v.Any(c => char.IsWhiteSpace(c) || c < 0x20)) return null;
            if (!Uri.TryCreate(v, UriKind.Absolute, out var u)) return null;
            var scheme = u.Scheme.ToLowerInvariant();
            if (scheme != "http" && scheme != "https") return null;
            // The authority as written: no user info, a host; no query, no fragment.
            int start = v.IndexOf("://", StringComparison.Ordinal) + 3;
            int end = v.IndexOfAny(new[] { '/', '?', '#' }, start);
            var authority = end < 0 ? v.Substring(start) : v.Substring(start, end - start);
            if (authority.Length == 0 || authority.Contains('@') || u.Host.Length == 0) return null;
            if (v.IndexOf('?') >= 0 || v.IndexOf('#') >= 0) return null;
            return v.TrimEnd('/');
        }

        /// <summary>An IP address as it stands in a URL's host ([ip] in brackets when it is IPv6, its zone dropped).</summary>
        public static string HostPart(string ip)
        {
            int zone = ip.IndexOf('%');
            if (zone >= 0) ip = ip.Substring(0, zone);
            return ip.Contains(':') ? "[" + ip + "]" : ip;
        }

        /// <summary>255.255.255.255 plus each running IPv4 interface's own broadcast address (some routers drop the limited one).</summary>
        public static List<IPAddress> BroadcastAddresses()
        {
            var outp = new List<IPAddress> { IPAddress.Broadcast };
            try
            {
                foreach (var nif in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nif.OperationalStatus != OperationalStatus.Up || nif.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in nif.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        var a = ua.Address.GetAddressBytes();
                        var m = ua.IPv4Mask.GetAddressBytes();
                        if (m.All(b => b == 0)) continue;
                        var b4 = new byte[4];
                        for (int i = 0; i < 4; i++) b4[i] = (byte)(a[i] | ~m[i]);
                        var bc = new IPAddress(b4);
                        if (!outp.Contains(bc)) outp.Add(bc);
                    }
                }
            }
            catch (Exception) { /* no interfaces to read: the limited broadcast alone */ }
            return outp;
        }

        /// <summary>
        /// Blocking (a worker): sends [ask] to every [targets] from one socket, [rounds] times spread over the first part of
        /// [timeoutMs] (round n at n / (rounds + 1) of it; [again] makes a later round's message, e.g. what the answers so far
        /// left out), and hands every datagram that comes back within [timeoutMs] to [answer] (its bytes and the sender).
        /// [setup] prepares the socket (broadcast, multicast TTL). Never throws; [log] hears what failed.
        /// </summary>
        public static void Ask(byte[] ask, IReadOnlyList<IPEndPoint> targets, long timeoutMs, Action<Socket> setup,
            Action<byte[], IPEndPoint> answer, Action<string> log, Func<byte[]> again = null, int rounds = 2)
        {
            var start = DateTime.UtcNow;
            var end = start.AddMilliseconds(timeoutMs);
            int sent = 1;
            DateTime NextAt() => start.AddMilliseconds(timeoutMs * (double)sent / (rounds + 1));
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Bind(new IPEndPoint(IPAddress.Any, 0));
                    setup?.Invoke(s);
                    Send(s, ask, targets, log);
                    var buf = new byte[9000];
                    while (true)
                    {
                        var now = DateTime.UtcNow;
                        if (now >= end) break;
                        if (sent < rounds && now >= NextAt()) { Send(s, again?.Invoke() ?? ask, targets, log); sent++; }
                        var until = sent < rounds ? NextAt() : end;
                        int waitMs = Math.Max(1, (int)(until - now).TotalMilliseconds);
                        if (!s.Poll(waitMs * 1000, SelectMode.SelectRead)) continue;
                        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        int n;
                        try { n = s.ReceiveFrom(buf, ref from); }
                        catch (SocketException e) { log("receive: " + e.SocketErrorCode); continue; }
                        var bytes = new byte[n];
                        Array.Copy(buf, bytes, n);
                        try { answer(bytes, (IPEndPoint)from); }
                        catch (Exception e) { log("answer: " + e.GetType().Name + ": " + e.Message); }
                    }
                }
            }
            catch (Exception e) { log(e.GetType().Name + ": " + e.Message); }
        }

        static void Send(Socket s, byte[] bytes, IReadOnlyList<IPEndPoint> targets, Action<string> log)
        {
            foreach (var t in targets)
            {
                try { s.SendTo(bytes, t); }
                catch (Exception e) { log("no datagram to " + t + ": " + e.Message); }
            }
        }
    }
}
