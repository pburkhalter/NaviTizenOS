using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;

namespace Navi.Core.Plugins.SamsungTv
{
    /// <summary>
    /// Samsung "IP Control": JSON-RPC 2.0 over HTTPS, port 1515 on 2019-and-older TVs, 1516 from 2020 (port of the
    /// Android IpControl.kt). Local API for input source (<c>inputSourceControl</c>: HDMI1..4, TV), power, volume, mute,
    /// and state (<c>getTVStates</c>).
    ///
    /// Quirks measured on the QE65Q60R (2019): the request (headers and compact JSON) must arrive in one write, the
    /// server insists on <c>Accept: application/json</c>, it handles one connection at a time (calls are serialised per
    /// host), and its TLS offers DHE with a 1024-bit group or plain RSA key exchange. A stale or missing token answers
    /// -32700 "Parse error" on this firmware, -32010 on others. The self-signed certificate (valid until 2027-03-13 on
    /// the Q60R) is pinned on first use. From the TV app itself: only the TV's LAN address answers, not loopback. Keep one
    /// instance per TV (host, port, pin), as Android does.
    /// </summary>
    public sealed class IpControl
    {
        public sealed class RpcError : IOException
        {
            public readonly int Code;
            public RpcError(int code, string message) : base(message) { Code = code; }
            /// <summary>Token missing, stale or revoked: pair again.</summary>
            public bool Unauthorized => Code == -32010 || Code == -32700;
        }

        /// <summary>
        /// Nothing answered: the connection was refused, had no route or timed out, or the TLS handshake did not finish in
        /// time (Android's ConnectException, NoRouteToHostException, SocketTimeoutException). IP Control runs only while
        /// the TV is on.
        /// </summary>
        public sealed class Unreachable : IOException
        {
            public Unreachable(string message, Exception inner = null) : base(message, inner) { }
        }

        static readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new ConcurrentDictionary<string, SemaphoreSlim>();

        readonly Action<string> onCertificate;

        public string Host { get; }
        public int Port { get; }
        /// <summary>The pinned certificate's SHA-256; "" = trust on first use.</summary>
        public string Pin { get; }

        public IpControl(string host, int port, string pin, Action<string> onCertificate)
        {
            Host = host; Port = port; Pin = pin ?? ""; this.onCertificate = onCertificate;
        }

        /// <summary>
        /// Calls [method]; [token] goes into params as AccessToken (null for createAccessToken). [args] are strings or
        /// numbers (<c>directVolumeControl</c> takes its volume as a number).
        /// </summary>
        public async Task<Dictionary<string, object>> Call(string method, string token, IDictionary<string, object> args = null, int timeoutMs = 8000)
        {
            var p = new Dictionary<string, object>();
            if (token != null) p["AccessToken"] = token;
            if (args != null) foreach (var kv in args) p[kv.Key] = kv.Value;
            var req = new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method };
            if (p.Count > 0) req["params"] = p;
            var gate = gates.GetOrAdd(Host + ":" + Port, _ => new SemaphoreSlim(1, 1));
            if (!await gate.WaitAsync(timeoutMs + 4000).ConfigureAwait(false)) throw new SocketTimeoutException("IP Control: busy");
            try
            {
                return await Task.Run(() =>
                {
                    using (AcrossProcesses(timeoutMs + 4000)) return Exchange(Json.Write(req), timeoutMs);
                }).ConfigureAwait(false);
            }
            finally { gate.Release(); }
        }

        /// <summary>
        /// The TV takes one connection at a time, and the UI app and the background service each call it (an API
        /// /tv/state during a page's input switch): a lock file in the shared data folder serialises them too (structure
        /// review 2026-11-28). Null (no lock) without a data folder, or when the other process holds it past [waitMs].
        /// </summary>
        IDisposable AcrossProcesses(int waitMs)
        {
            var dir = PluginRegistry.DataDir;
            if (string.IsNullOrEmpty(dir)) return null;
            var name = "ipcontrol-" + new string((Host + "-" + Port).Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
            return FileSync.Lock(Path.Combine(dir, name), null, waitMs);
        }

        Dictionary<string, object> Exchange(string json, int timeoutMs)
        {
            var body = Encoding.UTF8.GetBytes(json);
            var head = Encoding.ASCII.GetBytes($"POST / HTTP/1.1\r\nHost: {Host}:{Port}\r\nContent-Type: application/json\r\nAccept: application/json\r\n" +
                $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
            var request = new byte[head.Length + body.Length];
            Buffer.BlockCopy(head, 0, request, 0, head.Length);
            Buffer.BlockCopy(body, 0, request, head.Length, body.Length);
            using (var tcp = new TcpClient())
            {
                try
                {
                    if (!tcp.ConnectAsync(Host, Port).Wait(4000))
                        throw new Unreachable($"IP Control: no connection to {Host}:{Port}", new SocketTimeoutException("connect: no answer in 4000 ms"));
                }
                catch (AggregateException e)
                {
                    var inner = e.GetBaseException();
                    var msg = $"IP Control: {Host}:{Port}: " + inner.Message;
                    throw inner is SocketException s && Unanswered(s.SocketErrorCode) ? new Unreachable(msg, inner) : new IOException(msg, inner);
                }
                tcp.ReceiveTimeout = timeoutMs;
                tcp.SendTimeout = 5000;
                string seen = null;
                using (var ssl = new SslStream(tcp.GetStream(), false, (s, cert, chain, errors) =>
                {
                    if (cert == null) return false;
                    seen = Tls.Sha256Hex(cert);
                    return Pin.Length == 0 || string.Equals(seen, Pin, StringComparison.OrdinalIgnoreCase);
                }))
                {
                    try
                    {
                        if (!ssl.AuthenticateAsClientAsync(Host, null, SslProtocols.Tls12, false).Wait(6000))
                            throw new Unreachable("IP Control: TLS timeout", new SocketTimeoutException("TLS handshake: no answer in 6000 ms"));
                    }
                    catch (AggregateException e)
                    {
                        var inner = e.GetBaseException();
                        bool changed = inner is AuthenticationException && Pin.Length > 0 && seen != null && seen != Pin;
                        throw new IOException(changed ? "IP Control: certificate changed" : "IP Control: TLS " + inner.Message, inner);
                    }
                    if (seen != null) onCertificate?.Invoke(seen);
                    ssl.Write(request, 0, request.Length); // one write: the TV parses only what arrives with the headers
                    ssl.Flush();
                    return Parse(ReadReply(ssl));
                }
            }
        }

        /// <summary>An answer that is no JSON-RPC reply: worded as such (<see cref="Errors"/>: the inner FormatException).</summary>
        static IOException BadReply(string what) => new IOException("IP Control: " + what, new FormatException(what));

        static bool Unanswered(SocketError code) =>
            code == SocketError.ConnectionRefused || code == SocketError.HostUnreachable || code == SocketError.NetworkUnreachable ||
            code == SocketError.TimedOut || code == SocketError.HostDown;

        /// <summary>Reads the HTTP reply until its Content-Length is complete or the TV closes the connection.</summary>
        static string ReadReply(Stream s)
        {
            var buf = new byte[4096];
            var all = new MemoryStream();
            int bodyStart = -1, length = -1;
            while (true)
            {
                int n;
                try { n = s.Read(buf, 0, buf.Length); }
                catch (IOException e) { if (all.Length == 0) throw new IOException("IP Control: no answer", e); break; }
                if (n <= 0) break;
                all.Write(buf, 0, n);
                if (all.Length > 1_000_000) throw BadReply("reply too large");
                if (bodyStart < 0)
                {
                    var text = Encoding.ASCII.GetString(all.GetBuffer(), 0, (int)all.Length);
                    int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (end >= 0)
                    {
                        bodyStart = end + 4;
                        foreach (var line in text.Substring(0, end).Split(new[] { "\r\n" }, StringSplitOptions.None))
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(line.Substring(15).Trim(), out length);
                    }
                }
                if (bodyStart >= 0 && length >= 0 && all.Length - bodyStart >= length) break;
            }
            var raw = Encoding.UTF8.GetString(all.ToArray());
            int i = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            return i < 0 ? "" : raw.Substring(i + 4).Trim();
        }

        /// <summary>The result object; an error ({"error":{…}} or a top-level {"code","message"}) throws <see cref="RpcError"/>.</summary>
        public static Dictionary<string, object> Parse(string json)
        {
            if (json.Length == 0) throw BadReply("empty reply");
            var o = Json.Parse(json) as Dictionary<string, object> ?? throw BadReply("unexpected reply");
            var err = o.Obj("error") ?? (o.Has("code") ? o : null);
            if (err != null) throw new RpcError(err.Int("code"), err.Str("message", "error"));
            return o.Obj("result") ?? new Dictionary<string, object>();
        }
    }
}
