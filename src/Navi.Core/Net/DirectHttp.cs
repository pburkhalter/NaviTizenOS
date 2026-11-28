using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace Navi.Core.Net
{
    /// <summary>
    /// A GET over a plain socket and .NET's own SslStream, without System.Net.Http (Tizen's addition): the TVs' HttpClient
    /// runs on libcurl, and the Q60R's libcurl fails the handshake with servers that accept a single cipher (Swisscom's and
    /// Wingo's guide and logo hosts: ECDHE-ECDSA-AES256-GCM-SHA384, measured 2026-11-21 and 2026-11-28), where SslStream
    /// (OpenSSL) completes it. Certificates are validated normally ([pin]: <see cref="Http"/>'s SHA-256 pin). HTTP/1.1, one
    /// connection per request; the body by Content-Length, chunked or until the server closes; gzip unpacked. Errors as
    /// <see cref="Http.Request"/>'s: <see cref="IOException"/>, a timeout <see cref="SocketTimeoutException"/>; HTTP errors
    /// come back as a response. Blocking work runs on a pool thread.
    /// </summary>
    public static class DirectHttp
    {
        /// <summary>
        /// [timeoutMs] bounds connecting and each read; the whole exchange must end within [deadlineMs] (default five times
        /// [timeoutMs]). A body (unpacked) larger than [maxBytes] fails.
        /// </summary>
        public static Task<Http.Response> Get(string url, IDictionary<string, string> headers = null, int timeoutMs = 8000,
            long maxBytes = Http.MaxBytes, long deadlineMs = -1, string pin = null) =>
            Task.Run(() => Exchange(new Uri(url), headers, timeoutMs, maxBytes, deadlineMs < 0 ? timeoutMs * 5L : deadlineMs, pin));

        static Http.Response Exchange(Uri u, IDictionary<string, string> headers, int timeoutMs, long maxBytes, long deadlineMs, string pin)
        {
            var clock = Stopwatch.StartNew();
            var host = u.Host;
            using (var tcp = new TcpClient())
            {
                tcp.ReceiveTimeout = tcp.SendTimeout = timeoutMs;
                var connect = tcp.ConnectAsync(host, u.Port);
                try { if (!connect.Wait(timeoutMs)) throw new SocketTimeoutException(host + ": no connection in " + timeoutMs + " ms"); }
                catch (AggregateException e) { throw new IOException(host + ": " + e.GetBaseException().Message, e.GetBaseException()); }
                Stream s = tcp.GetStream();
                SslStream ssl = null;
                try
                {
                    if (u.Scheme == "https")
                    {
                        ssl = pin == null ? new SslStream(s, false) : new SslStream(s, false, Tls.Pinning(pin));
                        try { ssl.AuthenticateAsClient(host); }
                        catch (Exception e) when (!(e is IOException)) { throw new IOException(host + ": " + e.GetBaseException().Message, e); }
                        s = ssl;
                    }
                    var head = new StringBuilder();
                    head.Append("GET ").Append(u.PathAndQuery).Append(" HTTP/1.1\r\nHost: ").Append(u.IsDefaultPort ? host : host + ":" + u.Port)
                        .Append("\r\nAccept-Encoding: gzip\r\nConnection: close\r\n");
                    bool accept = false;
                    if (headers != null)
                        foreach (var kv in headers)
                        {
                            if (kv.Key.Equals("Accept-Encoding", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("Host", StringComparison.OrdinalIgnoreCase)
                                || kv.Key.Equals("Connection", StringComparison.OrdinalIgnoreCase)) continue;
                            accept |= kv.Key.Equals("Accept", StringComparison.OrdinalIgnoreCase);
                            head.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
                        }
                    if (!accept) head.Append("Accept: application/json\r\n");
                    head.Append("\r\n");
                    var req = Encoding.ASCII.GetBytes(head.ToString());
                    Wrap(host, () => { s.Write(req, 0, req.Length); s.Flush(); });
                    var r = new Reader(s, host, clock, deadlineMs);
                    var (code, hs) = ReadHead(r, host);
                    byte[] body;
                    if (hs.TryGetValue("transfer-encoding", out var te) && te.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0) body = Chunked(r, host, maxBytes);
                    else if (hs.TryGetValue("content-length", out var cl) && long.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                    {
                        if (n > maxBytes) throw new IOException(host + ": response too large (" + n + " bytes)");
                        body = r.Exactly((int)n);
                    }
                    else body = r.ToEnd(maxBytes);
                    if (hs.TryGetValue("content-encoding", out var ce) && ce.Trim().Equals("gzip", StringComparison.OrdinalIgnoreCase)) body = Gunzip(body, host, maxBytes);
                    return new Http.Response(code, body, hs);
                }
                finally { ssl?.Dispose(); }
            }
        }

        static (int code, Dictionary<string, string> headers) ReadHead(Reader r, string host)
        {
            var status = r.Line();
            var parts = status.Split(' ');
            if (parts.Length < 2 || !parts[0].StartsWith("HTTP/", StringComparison.Ordinal) || !int.TryParse(parts[1], out var code))
                throw new IOException(host + ": not an HTTP answer");
            var hs = new Dictionary<string, string>();
            for (int i = 0; i < 100; i++)
            {
                var line = r.Line();
                if (line.Length == 0) return (code, hs);
                int c = line.IndexOf(':');
                if (c <= 0) continue;
                var k = line.Substring(0, c).Trim().ToLowerInvariant();
                var v = line.Substring(c + 1).Trim();
                hs[k] = hs.TryGetValue(k, out var old) ? old + ", " + v : v;
            }
            throw new IOException(host + ": too many headers");
        }

        static byte[] Chunked(Reader r, string host, long maxBytes)
        {
            var outp = new MemoryStream();
            while (true)
            {
                var line = r.Line().Split(';')[0].Trim();
                if (!int.TryParse(line, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) || size < 0) throw new IOException(host + ": bad chunk");
                if (size == 0) return outp.ToArray();
                if (outp.Length + size > maxBytes) throw new IOException(host + ": response larger than " + maxBytes + " bytes");
                var b = r.Exactly(size);
                outp.Write(b, 0, b.Length);
                r.Line(); // the chunk's CRLF
            }
        }

        static byte[] Gunzip(byte[] data, string host, long maxBytes)
        {
            try
            {
                using (var z = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
                {
                    var outp = new MemoryStream(data.Length * 4);
                    var buf = new byte[16 * 1024];
                    int n;
                    while ((n = z.Read(buf, 0, buf.Length)) > 0)
                    {
                        outp.Write(buf, 0, n);
                        if (outp.Length > maxBytes) throw new IOException(host + ": response larger than " + maxBytes + " bytes");
                    }
                    return outp.ToArray();
                }
            }
            catch (InvalidDataException e) { throw new IOException(host + ": bad gzip", e); }
        }

        static void Wrap(string host, Action a)
        {
            try { a(); }
            catch (IOException e) when (e.InnerException is SocketException se && se.SocketErrorCode == SocketError.TimedOut)
            { throw new SocketTimeoutException(host + ": timed out"); }
        }

        /// <summary>Buffered reads with the per-read timeout (the socket's) and the overall deadline.</summary>
        sealed class Reader
        {
            readonly Stream s;
            readonly string host;
            readonly Stopwatch clock;
            readonly long deadlineMs;
            readonly byte[] buf = new byte[16 * 1024];
            int pos, len;
            bool eof;

            public Reader(Stream s, string host, Stopwatch clock, long deadlineMs) { this.s = s; this.host = host; this.clock = clock; this.deadlineMs = deadlineMs; }

            bool Fill()
            {
                if (eof) return false;
                if (clock.ElapsedMilliseconds > deadlineMs) throw new SocketTimeoutException(host + ": no complete answer in " + deadlineMs + " ms");
                int n = 0;
                Wrap(host, () => n = s.Read(buf, 0, buf.Length));
                if (n <= 0) { eof = true; return false; }
                pos = 0;
                len = n;
                return true;
            }

            /// <summary>One line without its CRLF (at most 8 KB).</summary>
            public string Line()
            {
                var sb = new StringBuilder();
                while (true)
                {
                    if (pos >= len && !Fill()) throw new IOException(host + ": the answer ended early");
                    byte b = buf[pos++];
                    if (b == '\n') return sb.ToString().TrimEnd('\r');
                    sb.Append((char)b);
                    if (sb.Length > 8192) throw new IOException(host + ": header line too long");
                }
            }

            public byte[] Exactly(int n)
            {
                var outp = new byte[n];
                int got = 0;
                while (got < n)
                {
                    if (pos >= len && !Fill()) throw new IOException(host + ": the answer ended early");
                    int k = Math.Min(n - got, len - pos);
                    Buffer.BlockCopy(buf, pos, outp, got, k);
                    pos += k;
                    got += k;
                }
                return outp;
            }

            public byte[] ToEnd(long maxBytes)
            {
                var outp = new MemoryStream();
                while (pos < len || Fill())
                {
                    outp.Write(buf, pos, len - pos);
                    pos = len;
                    if (outp.Length > maxBytes) throw new IOException(host + ": response larger than " + maxBytes + " bytes");
                }
                return outp.ToArray();
            }
        }
    }
}
