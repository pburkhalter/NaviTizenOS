using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

/// <summary>
/// Local servers for the status checks (StatusChecks): a host that accepts and never answers, a port nobody listens on,
/// and a scripted one that answers HTTP, a WebSocket upgrade or Samsung's JSON-RPC, over TLS with a self-signed
/// certificate when asked. Loopback only; dispose to stop.
/// </summary>
static class NetFakes
{
    /// <summary>A port on 127.0.0.1 that refuses connections (a listener opened and closed again).</summary>
    public static int ClosedPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static X509Certificate2 cert, other;

    /// <summary>One self-signed server certificate for the run (made with the API's own maker, kept with its key).</summary>
    public static X509Certificate2 Certificate()
    {
        if (cert != null) return cert;
        using (var made = NaviService.SelfSigned.Create())
            // macOS serves TLS only with a key it can export: round-trip through PKCS#12.
            return cert = new X509Certificate2(made.Export(X509ContentType.Pkcs12), (string)null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>A second self-signed certificate (a device that replaced its own).</summary>
    public static X509Certificate2 OtherCertificate()
    {
        if (other != null) return other;
        using (var made = NaviService.SelfSigned.Create())
            return other = new X509Certificate2(made.Export(X509ContentType.Pkcs12), (string)null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>Accepts every connection and reads what comes, but never answers (a host whose service hangs).</summary>
    public sealed class Silent : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly List<TcpClient> held = new List<TcpClient>();
        public int Port { get; }
        public string Url => "http://127.0.0.1:" + Port;

        public Silent()
        {
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = listener.AcceptTcpClient();
                        lock (held) held.Add(c);
                        new Thread(() =>
                        {
                            var buf = new byte[4096];
                            try { var s = c.GetStream(); while (s.Read(buf, 0, buf.Length) > 0) { } }
                            catch (Exception) { }
                        }) { IsBackground = true }.Start();
                    }
                }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
        }

        public void Dispose()
        {
            listener.Stop();
            lock (held) foreach (var c in held) c.Dispose();
        }
    }

    /// <summary>A request as the scripted server read it.</summary>
    public sealed class Request
    {
        public string Method, Path;
        public readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Body = "";
        public bool Upgrade => Headers.TryGetValue("Upgrade", out var u) && u.Equals("websocket", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Answers every request with [answer] (status and JSON body); a WebSocket upgrade is accepted and [socket] runs with
    /// the raw stream. With [tls] the connection is TLS with [cert] (default <see cref="Certificate"/>). Every request is
    /// counted in [Asked].
    /// </summary>
    public sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly List<TcpClient> held = new List<TcpClient>();
        public int Port { get; }
        public string Url => "http://127.0.0.1:" + Port;
        public int Asked;

        readonly X509Certificate2 serverCert;

        public Server(Func<Request, (int code, string body)> answer, Action<Stream> socket = null, bool tls = false, X509Certificate2 cert = null)
        {
            serverCert = cert;
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = listener.AcceptTcpClient();
                        lock (held) held.Add(c);
                        new Thread(() => Serve(c, answer, socket, tls)) { IsBackground = true }.Start();
                    }
                }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
        }

        void Serve(TcpClient c, Func<Request, (int code, string body)> answer, Action<Stream> socket, bool tls)
        {
            try
            {
                Stream s = c.GetStream();
                if (tls)
                {
                    var ssl = new SslStream(s, false);
                    ssl.AuthenticateAsServer(serverCert ?? Certificate(), false, SslProtocols.Tls12, false);
                    s = ssl;
                }
                while (true)
                {
                    var r = Read(s);
                    if (r == null) return;
                    Interlocked.Increment(ref Asked);
                    if (r.Upgrade && socket != null)
                    {
                        Write(s, "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n");
                        socket(s);
                        return;
                    }
                    var (code, body) = answer(r);
                    var b = Encoding.UTF8.GetBytes(body ?? "");
                    Write(s, "HTTP/1.1 " + code + " X\r\nContent-Type: application/json\r\nContent-Length: " + b.Length + "\r\n\r\n");
                    s.Write(b, 0, b.Length);
                    s.Flush();
                }
            }
            catch (Exception) { }
        }

        /// <summary>One request (headers, then a body of Content-Length); null when the client closed.</summary>
        static Request Read(Stream s)
        {
            var head = new StringBuilder();
            int tail = 0;
            while (tail != 0x0D0A0D0A)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                tail = (tail << 8) | b;
                head.Append((char)b);
            }
            var lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            var r = new Request { Method = first[0], Path = first.Length > 1 ? first[1] : "/" };
            foreach (var l in lines)
            {
                int i = l.IndexOf(':');
                if (i > 0) r.Headers[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            if (r.Headers.TryGetValue("Content-Length", out var len) && int.TryParse(len, out var n) && n > 0)
            {
                var body = new byte[n];
                int got = 0;
                while (got < n) { int k = s.Read(body, got, n - got); if (k <= 0) break; got += k; }
                r.Body = Encoding.UTF8.GetString(body, 0, got);
            }
            return r;
        }

        public void Dispose()
        {
            listener.Stop();
            lock (held) foreach (var c in held) c.Dispose();
        }
    }

    public static void Write(Stream s, string text)
    {
        var b = Encoding.ASCII.GetBytes(text);
        s.Write(b, 0, b.Length);
        s.Flush();
    }

    /// <summary>A server's text frame (unmasked).</summary>
    public static void Frame(Stream s, string text)
    {
        var p = Encoding.UTF8.GetBytes(text);
        var head = p.Length < 126 ? new byte[] { 0x81, (byte)p.Length } : new byte[] { 0x81, 126, (byte)(p.Length >> 8), (byte)p.Length };
        s.Write(head, 0, head.Length);
        s.Write(p, 0, p.Length);
        s.Flush();
    }

    /// <summary>Skips one client frame (masked; small: the frames these servers read are short).</summary>
    public static void SkipFrame(Stream s)
    {
        s.ReadByte();
        int n = s.ReadByte() & 0x7F;
        if (n == 126) n = (s.ReadByte() << 8) | s.ReadByte();
        for (int i = 0; i < 4 + n; i++) if (s.ReadByte() < 0) return;
    }
}
