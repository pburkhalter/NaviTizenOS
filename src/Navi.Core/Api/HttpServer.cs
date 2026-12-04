using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Navi.Core.Api
{
    /// <summary>A parsed HTTP request (one per connection).</summary>
    public sealed class ApiRequest
    {
        public string Method = "", Path = "", Target = "";
        public Dictionary<string, string> Query = new Dictionary<string, string>();
        /// <summary>Header names in lowercase.</summary>
        public Dictionary<string, string> Headers = new Dictionary<string, string>();
        public byte[] Body = new byte[0];
        /// <summary>
        /// On an upload route (<see cref="ApiServer.Uploads"/>) the body on disk instead of <see cref="Body"/> (removed
        /// after the answer unless the handler moved it); null otherwise.
        /// </summary>
        public string Upload;
        public IPAddress Remote = IPAddress.None;

        public string Header(string name) => Headers.TryGetValue(name.ToLowerInvariant(), out var v) ? v : null;
        public string Text() => Encoding.UTF8.GetString(Body);
        public string RemoteIp => Remote.IsIPv4MappedToIPv6 ? Remote.MapToIPv4().ToString() : Remote.ToString();
    }

    public sealed class ApiResponse
    {
        public int Status;
        public string ContentType = "application/json; charset=utf-8";
        public byte[] Body = new byte[0];
        public readonly Dictionary<string, string> Headers = new Dictionary<string, string>();

        public static ApiResponse Json(int status, object json) =>
            new ApiResponse { Status = status, Body = Encoding.UTF8.GetBytes(json is string s ? s : Navi.Core.Json.Write(json)) };

        public static ApiResponse Error(int status, string message) =>
            Json(status, new Dictionary<string, object> { ["ok"] = false, ["error"] = PluginRegistry.Scrub(message) });

        public static ApiResponse Ok(string message) => Json(200, new Dictionary<string, object> { ["ok"] = true, ["message"] = message });

        public static ApiResponse Html(int status, string html) =>
            new ApiResponse { Status = status, ContentType = "text/html; charset=utf-8", Body = Encoding.UTF8.GetBytes(html) };

        public static ApiResponse Empty(int status) => new ApiResponse { Status = status, ContentType = "text/plain" };

        public static ApiResponse Redirect(string location, string cookie = null)
        {
            var r = Empty(303);
            r.Headers["Location"] = location;
            if (cookie != null) r.Headers["Set-Cookie"] = cookie;
            return r;
        }
    }


    /// <summary>A request the server answers itself with [Status] (malformed, too large; Android's HttpError).</summary>
    public sealed class HttpError : IOException
    {
        public int Status { get; }
        public HttpError(int status, string message) : base(message) { Status = status; }
    }

    /// <summary>
    /// A small HTTPS server for the API (no dependencies): TcpListener + SslStream, one request per connection, one
    /// thread per connection with at most <see cref="Slots"/> at a time (a client beyond that is dropped). Anyone on the
    /// LAN can connect, so every connection is bounded (Android's HttpServer, with the TV's own limits): the TLS handshake
    /// within <see cref="HandshakeMs"/>, the whole request (8 KB of headers, at most 64 KB of body: Content-Length only, no
    /// chunked bodies) within <see cref="ReadMs"/> however the bytes trickle in (<see cref="DeadlineInput"/>), the answer
    /// taken within [writeMs] (a peer that stops reading is closed), 60 requests per 10 s per client address (then 429).
    /// The handler runs on the connection's thread and may block; it never runs on a UI thread.
    ///
    /// Uploads (Android's HttpServer.UPLOADS: a PUT to one of <see cref="Uploads"/> or below <see cref="UploadPrefixes"/>,
    /// when the server has an upload folder): at most <see cref="MaxUpload"/> (a weather picture 10 MB: the router's
    /// refusal), authorized from the headers alone ([uploadRefusal]) before the body is read, then
    /// streamed into a file of that folder within <see cref="UploadMs"/>, never into memory.
    /// </summary>
    public sealed class ApiServer
    {
        public const int MaxHeader = 8192, MaxBody = 64 * 1024, Slots = 8, HandshakeMs = 10_000, ReadMs = 10_000, HandlerMs = 60_000;
        /// <summary>The answer's deadline: this plus its size at <see cref="MinRate"/> bytes per millisecond (64 KB/s).</summary>
        public const long WriteMs = 15_000, MinRate = 64;
        /// <summary>The largest upload (the own music file; the phone page says „bis 24 MB“) and the time it may take.</summary>
        public const long MaxUpload = 25L * 1024 * 1024, UploadMs = 180_000;
        /// <summary>The routes whose PUT body goes to a file (<see cref="ApiRequest.Upload"/>).</summary>
        public static readonly IReadOnlyCollection<string> Uploads = new HashSet<string> { "/setup/music", "/api/v1/music" };
        /// <summary>Routes under these whose PUT body goes to a file: a weather picture by its id (<see cref="Data.WeatherArt"/>).</summary>
        public static readonly IReadOnlyList<string> UploadPrefixes = new[] { "/setup/weather/", "/api/v1/weather/" };

        /// <summary>Whether a PUT to [path] is an upload (<see cref="Uploads"/>, an id after one of <see cref="UploadPrefixes"/>): its body goes to a file.</summary>
        public static bool IsUpload(string path) =>
            System.Linq.Enumerable.Contains(Uploads, path)
            || System.Linq.Enumerable.Any(UploadPrefixes, p => path.StartsWith(p, StringComparison.Ordinal) && path.Length > p.Length);
        const int WindowMs = (int)AddressLimits.RequestsMs, PerWindow = AddressLimits.Requests;

        volatile int port;
        readonly X509Certificate2 cert;
        readonly Func<ApiRequest, Task<ApiResponse>> handler;
        readonly Action<string> log;
        readonly Func<int, long> writeMs;
        readonly string uploadDir;
        readonly Func<ApiRequest, ApiResponse> uploadRefusal;
        readonly SemaphoreSlim slots = new SemaphoreSlim(Slots);
        readonly AddressLimits rate = new AddressLimits(PerWindow, WindowMs);
        TcpListener listener;
        volatile bool running;

        /// <summary>What the server is doing ("listening on 8770 (https)", "failed: …").</summary>
        public string Status { get; private set; } = "not started";
        /// <summary>The port it listens on: the one given, or the one the system chose for 0 once <see cref="Start"/> returned.</summary>
        public int Port => port;

        /// <summary>
        /// [port] 0 = a free one the system picks (the checks: several runs at once never collide; see <see cref="Port"/>).
        /// [cert] with its private key; null = plain HTTP (tests and debugging only). [writeMs]: how long a peer may take to
        /// read an answer of that many bytes (default <see cref="WriteMs"/> plus the time at <see cref="MinRate"/>).
        /// [uploadDir]: where upload bodies go (on the data folder's file system, so storing one is a rename; emptied at
        /// start); null = no uploads (a PUT to an upload route is an ordinary small request). [uploadRefusal]: the answer
        /// for an upload that may not send its body (given its request without a body), null = it may.
        /// </summary>
        public ApiServer(int port, X509Certificate2 cert, Func<ApiRequest, Task<ApiResponse>> handler, Action<string> log, Func<int, long> writeMs = null,
            string uploadDir = null, Func<ApiRequest, ApiResponse> uploadRefusal = null)
        {
            this.port = port; this.cert = cert; this.handler = handler; this.log = log ?? (_ => { });
            this.writeMs = writeMs ?? (size => WriteMs + size / MinRate);
            this.uploadDir = uploadDir;
            this.uploadRefusal = uploadRefusal ?? (_ => null);
        }

        public void Start()
        {
            if (running) return;
            running = true;
            if (uploadDir != null)
            {
                // Uploads a killed process left behind.
                try
                {
                    Directory.CreateDirectory(uploadDir);
                    foreach (var f in Directory.GetFiles(uploadDir)) File.Delete(f);
                }
                catch (Exception e) { log("api uploads: " + e.Message); }
            }
            var started = new ManualResetEventSlim();
            new Thread(() =>
            {
                try
                {
                    listener = new TcpListener(IPAddress.Any, port);
                    listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    listener.Start(16);
                    port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    Status = "listening on " + port + (cert != null ? " (https)" : " (http)");
                    log("api: " + Status);
                    started.Set();
                    while (running)
                    {
                        TcpClient c;
                        try { c = listener.AcceptTcpClient(); }
                        catch (Exception) { if (running) { Thread.Sleep(50); continue; } break; }
                        if (!slots.Wait(0)) { try { c.Dispose(); } catch { } continue; }
                        new Thread(() => { try { Serve(c); } finally { slots.Release(); } }) { IsBackground = true, Name = "api-conn" }.Start();
                    }
                }
                catch (Exception e) { Status = "failed: " + e.Message; log("api: " + Status); }
                finally { running = false; started.Set(); }
            }) { IsBackground = true, Name = "api-accept" }.Start();
            started.Wait(3000);
        }

        public void Stop()
        {
            running = false;
            try { listener?.Stop(); } catch { }
        }

        static SslProtocols Protocols()
        {
            // .NET Core 3.0+ (Tizen 6+, the Mac) knows TLS 1.3 and "None" lets the OS pick the best; the Q60R's .NET Core
            // 2.1 gets TLS 1.2 explicitly.
            return Enum.IsDefined(typeof(SslProtocols), 12288) ? SslProtocols.None : SslProtocols.Tls12;
        }

        void Serve(TcpClient c)
        {
            using (c)
            {
                Stream stream = null;
                string file = null;
                try
                {
                    c.NoDelay = true;
                    var remote = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
                    var net = c.GetStream();
                    net.ReadTimeout = ReadMs;
                    net.WriteTimeout = ReadMs;
                    stream = net;
                    if (cert != null)
                    {
                        var ssl = new SslStream(net, false);
                        stream = ssl;
                        var hs = ssl.AuthenticateAsServerAsync(cert, false, Protocols(), false);
                        if (!hs.Wait(HandshakeMs)) return;
                    }
                    // One deadline for the whole request: a byte every few seconds does not keep a connection.
                    var timed = stream;
                    var deadline = new DeadlineInput(stream, ms => timed.ReadTimeout = ms, ReadMs);
                    var input = new BufferedStream(deadline, 4096);
                    ApiRequest req;
                    try
                    {
                        var head = Http1.ReadHead(input);
                        if (head == null) return;
                        var path = head.Path.Length > 1 ? head.Path.TrimEnd('/') : head.Path;
                        if (uploadDir != null && head.Method == "PUT" && IsUpload(path))
                        {
                            // An upload: checked from its headers, then its body goes to a file (never into memory).
                            if (head.Length > MaxUpload) throw new HttpError(413, "body too large");
                            var bare = head.Request(new byte[0], remote);
                            if (!Allow(bare.RemoteIp)) { Write(c, stream, ApiResponse.Error(429, "too many requests")); return; }
                            var refusal = uploadRefusal(bare);
                            if (refusal != null) { Write(c, stream, refusal); return; }
                            if ("100-continue".Equals(head.Header("expect"), StringComparison.OrdinalIgnoreCase))
                            {
                                var go = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                                stream.Write(go, 0, go.Length);
                                stream.Flush();
                            }
                            deadline.Extend(UploadMs);
                            file = Path.Combine(uploadDir, "upload-" + Guid.NewGuid().ToString("N") + ".tmp");
                            using (var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write)) Http1.Copy(input, f, head.Length);
                            req = head.Request(new byte[0], remote);
                            req.Upload = file;
                        }
                        else
                        {
                            if (head.Length > MaxBody) throw new HttpError(413, "body too large");
                            req = head.Request(Http1.Body(input, (int)head.Length), remote);
                            if (!Allow(req.RemoteIp)) { Write(c, stream, ApiResponse.Error(429, "too many requests")); return; }
                        }
                    }
                    catch (HttpError e) { Write(c, stream, ApiResponse.Error(e.Status, e.Message)); return; }
                    ApiResponse res;
                    try
                    {
                        var t = handler(req);
                        res = t.Wait(HandlerMs) ? t.Result : ApiResponse.Error(504, "timed out");
                    }
                    catch (Exception e) { log("api handler: " + PluginRegistry.Scrub(e.GetBaseException().Message)); res = ApiResponse.Error(500, "internal error"); }
                    Write(c, stream, res);
                }
                catch (Exception e) when (e is IOException || e is AuthenticationException || e is AggregateException || e is ObjectDisposedException || e is SocketException) { }
                catch (Exception e) { log("api connection: " + e.GetType().Name + " " + e.Message); }
                finally
                {
                    try { stream?.Dispose(); } catch { }
                    // An upload the handler did not take over.
                    if (file != null) try { File.Delete(file); } catch { }
                }
            }
        }

        /// <summary>A sliding window per client address (the same LAN host gets 60 requests per 10 s; Android's AddressLimits).</summary>
        bool Allow(string ip) => rate.Take(ip, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        /// <summary>"a=1&amp;b=x%20y" (also '+' for spaces) → map; the last value of a repeated key wins (the phone page's forms).</summary>
        public static Dictionary<string, string> ParseForm(string s)
        {
            var d = new Dictionary<string, string>();
            foreach (var (k, v) in ParseFormList(s)) d[k] = v;
            return d;
        }

        public static List<(string key, string value)> ParseFormList(string s)
        {
            var l = new List<(string, string)>();
            foreach (var part in (s ?? "").Split('&'))
            {
                if (part.Length == 0) continue;
                int e = part.IndexOf('=');
                var k = WebUtility.UrlDecode(e >= 0 ? part.Substring(0, e) : part);
                var v = e >= 0 ? WebUtility.UrlDecode(part.Substring(e + 1)) : "";
                l.Add((k, v));
            }
            return l;
        }

        static string Reason(int code)
        {
            switch (code)
            {
                case 200: return "OK"; case 202: return "Accepted"; case 204: return "No Content"; case 303: return "See Other";
                case 400: return "Bad Request"; case 401: return "Unauthorized"; case 403: return "Forbidden"; case 404: return "Not Found";
                case 405: return "Method Not Allowed"; case 409: return "Conflict"; case 411: return "Length Required"; case 413: return "Payload Too Large";
                case 429: return "Too Many Requests"; case 431: return "Request Header Fields Too Large"; case 500: return "Internal Server Error";
                case 502: return "Bad Gateway"; case 503: return "Service Unavailable"; case 504: return "Gateway Timeout";
                default: return "Status";
            }
        }

        /// <summary>
        /// The answer. Socket timeouts bound each write only: a peer that stops taking it (a TV client switched off, a LAN
        /// client that never reads) would hold this slot until TCP gives up. Past [writeMs] the connection is closed, which
        /// ends the blocked write.
        /// </summary>
        void Write(TcpClient c, Stream s, ApiResponse r)
        {
            var h = new StringBuilder()
                .Append("HTTP/1.1 ").Append(r.Status).Append(' ').Append(Reason(r.Status)).Append("\r\n")
                .Append("Content-Type: ").Append(r.ContentType).Append("\r\n")
                .Append("Content-Length: ").Append(r.Body.Length).Append("\r\n")
                .Append("Connection: close\r\nX-Content-Type-Options: nosniff\r\n");
            // Defaults a response may set itself: the phone page's script and stylesheet are cached, and its forms need
            // Referrer-Policy same-origin (with no-referrer a browser sends "Origin: null" on its own POSTs, which the page
            // refuses as cross-site; Android 1f2ae65).
            if (!r.Headers.ContainsKey("Cache-Control")) h.Append("Cache-Control: no-store\r\n");
            if (!r.Headers.ContainsKey("Referrer-Policy")) h.Append("Referrer-Policy: no-referrer\r\n");
            foreach (var kv in r.Headers) h.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            h.Append("\r\n");
            var head = Encoding.UTF8.GetBytes(h.ToString());
            using (new Timer(_ => { try { c.Close(); } catch { } }, null, Math.Max(1, Math.Min(writeMs(r.Body.Length), int.MaxValue)), Timeout.Infinite))
            {
                s.Write(head, 0, head.Length);
                if (r.Body.Length > 0) s.Write(r.Body, 0, r.Body.Length);
                s.Flush();
            }
        }
    }

    /// <summary>
    /// [inner] with one deadline for everything read through it (Android's DeadlineInput): before each read the remaining
    /// time becomes the stream's read timeout ([setTimeout]), and past the deadline a read fails at once. [Extend] starts
    /// a new deadline.
    /// </summary>
    public sealed class DeadlineInput : Stream
    {
        readonly Stream inner;
        readonly Action<int> setTimeout;
        long until;

        public DeadlineInput(Stream inner, Action<int> setTimeout, long ms)
        {
            this.inner = inner; this.setTimeout = setTimeout;
            Extend(ms);
        }

        static long Ticks => System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency;

        public void Extend(long ms) => until = Ticks + ms;

        void Arm()
        {
            long left = until - Ticks;
            if (left <= 0) throw new Net.SocketTimeoutException("deadline passed");
            setTimeout((int)Math.Min(left, int.MaxValue));
        }

        public override int Read(byte[] buffer, int offset, int count) { Arm(); return inner.Read(buffer, offset, count); }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>HTTP/1.1 request parsing, without sockets (Android's Http1; ApiCheck's HttpParseChecks).</summary>
    public static class Http1
    {
        public const int MaxLine = 8192;
        public const int MaxHeaders = 100;

        public sealed class Head
        {
            public string Method { get; }
            /// <summary>The target's path, percent-decoded.</summary>
            public string Path { get; }
            public string Target { get; }
            public Dictionary<string, string> Query { get; }
            /// <summary>Header names in lowercase.</summary>
            public Dictionary<string, string> Headers { get; }
            public long Length { get; }

            public Head(string method, string path, string target, Dictionary<string, string> query, Dictionary<string, string> headers, long length)
            { Method = method; Path = path; Target = target; Query = query; Headers = headers; Length = length; }

            public string Header(string name) => Headers.TryGetValue(name.ToLowerInvariant(), out var v) ? v : null;

            public ApiRequest Request(byte[] body, IPAddress remote) => new ApiRequest
            {
                Method = Method, Path = Path, Target = Target, Query = Query, Headers = Headers, Body = body ?? new byte[0], Remote = remote ?? IPAddress.None,
            };
        }

        /// <summary>
        /// Request line and headers; null when the connection closed before a request. Throws <see cref="HttpError"/> when
        /// malformed: 400 (request line, Content-Length, query), 411 (a chunked body: Content-Length only), 431 (a line over
        /// <see cref="MaxLine"/>, more than <see cref="MaxHeaders"/> headers, more than [maxHead] bytes in all).
        /// </summary>
        public static Head ReadHead(Stream input, int maxHead = ApiServer.MaxHeader)
        {
            int left = maxHead;
            var requestLine = Line(input, ref left);
            if (requestLine == null) return null;
            var parts = requestLine.Split(' ');
            if (parts.Length < 2 || parts[0].Length == 0 || !parts[1].StartsWith("/", StringComparison.Ordinal)) throw new HttpError(400, "bad request line");
            var headers = new Dictionary<string, string>();
            int n = 0;
            while (true)
            {
                var l = Line(input, ref left);
                if (l == null || l.Length == 0) break;
                if (++n > MaxHeaders) throw new HttpError(431, "too many headers");
                int i = l.IndexOf(':');
                if (i > 0) headers[l.Substring(0, i).Trim().ToLowerInvariant()] = l.Substring(i + 1).Trim();
            }
            if (headers.ContainsKey("transfer-encoding")) throw new HttpError(411, "send a Content-Length body");
            long length = 0;
            if (headers.TryGetValue("content-length", out var cl) && !long.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out length))
                throw new HttpError(400, "bad Content-Length");
            var target = parts[1];
            int q = target.IndexOf('?');
            var path = Uri.UnescapeDataString(q >= 0 ? target.Substring(0, q) : target);
            return new Head(parts[0].ToUpperInvariant(), path, target, q >= 0 ? Query(target.Substring(q + 1)) : new Dictionary<string, string>(), headers, length);
        }

        /// <summary>A target's query: key=value pairs (a part without '=' is left out); a broken escape is a 400.</summary>
        public static Dictionary<string, string> Query(string s)
        {
            var outp = new Dictionary<string, string>();
            foreach (var kv in (s ?? "").Split('&'))
            {
                int e = kv.IndexOf('=');
                if (e > 0) outp[Decode(kv.Substring(0, e))] = Decode(kv.Substring(e + 1));
            }
            return outp;
        }

        /// <summary>Java's URLDecoder: '+' is a space, %XX a byte of UTF-8; anything else after '%' is an error.</summary>
        static string Decode(string s)
        {
            if (s.IndexOf('%') < 0 && s.IndexOf('+') < 0) return s;
            var bytes = new List<byte>(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '+') bytes.Add((byte)' ');
                else if (c == '%')
                {
                    if (i + 2 >= s.Length || !IsHex(s[i + 1]) || !IsHex(s[i + 2])) throw new HttpError(400, "bad query");
                    bytes.Add((byte)Convert.ToInt32(s.Substring(i + 1, 2), 16));
                    i += 2;
                }
                else bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        static bool IsHex(char c) => c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F';

        /// <summary>Exactly [len] bytes; a body that ends early is an error (never a half-read JSON).</summary>
        public static byte[] Body(Stream input, int len)
        {
            var body = new byte[len];
            int off = 0;
            while (off < len)
            {
                int n = input.Read(body, off, len - off);
                if (n <= 0) throw new IOException("body ended after " + off + " of " + len + " bytes");
                off += n;
            }
            return body;
        }

        /// <summary>Copies exactly [len] bytes from [input] to [output] (an upload to a file).</summary>
        public static void Copy(Stream input, Stream output, long len)
        {
            var buf = new byte[64 * 1024];
            long left = len;
            while (left > 0)
            {
                int n = input.Read(buf, 0, (int)Math.Min(buf.Length, left));
                if (n <= 0) throw new IOException("upload ended " + (len - left) + " of " + len + " bytes in");
                output.Write(buf, 0, n);
                left -= n;
            }
        }

        /// <summary>One line (CRLF or LF), null at the end of the stream; longer than <see cref="MaxLine"/> is an error.</summary>
        public static string Line(Stream input)
        {
            int left = int.MaxValue;
            return Line(input, ref left);
        }

        /// <summary><see cref="Line(Stream)"/> that also counts its bytes off [left] (the head's total; 431 when it runs out).</summary>
        static string Line(Stream input, ref int left)
        {
            var outp = new MemoryStream();
            while (true)
            {
                int c = input.ReadByte();
                if (c < 0) return outp.Length == 0 ? null : Encoding.UTF8.GetString(outp.ToArray());
                if (--left < 0) throw new HttpError(431, "headers too large");
                if (c == '\n') return Encoding.UTF8.GetString(outp.ToArray()).TrimEnd('\r');
                outp.WriteByte((byte)c);
                if (outp.Length > MaxLine) throw new HttpError(431, "line too long");
            }
        }
    }
}
