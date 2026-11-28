using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Navi.Core.Net
{
    /// <summary>
    /// Minimal HTTP client for the plugins (the port of Android's core/net/Http.kt on System.Net.Http, no dependencies).
    /// One HttpClient per kind (redirects or not, certificate pin), kept for the app's life. Cookies are never stored (a
    /// plugin sends a Cookie header itself), so one account's session never leaks into another request.
    ///
    /// TLS (Tizen's addition): public services are validated normally. LAN devices with self-signed certificates are
    /// pinned by SHA-256: [pin] = the certificate's fingerprint; "" = trust on first use, [onCertificate] reports what was
    /// seen (the caller stores it, and from then on passes it as the pin).
    /// </summary>
    public static class Http
    {
        /// <summary>[Headers] by lower-case name; a header sent several times has its values joined with ", ".</summary>
        public sealed class Response
        {
            public int Code { get; }
            public byte[] Body { get; }
            public IReadOnlyDictionary<string, string> Headers { get; }

            public Response(int code, byte[] body, IReadOnlyDictionary<string, string> headers = null)
            { Code = code; Body = body ?? new byte[0]; Headers = headers ?? new Dictionary<string, string>(); }

            public bool Ok => Code >= 200 && Code <= 299;

            /// <summary>The header [name] (any case), null when it was not sent.</summary>
            public string Header(string name) => Headers.TryGetValue(name.ToLowerInvariant(), out var v) ? v : null;

            public string Text() => Encoding.UTF8.GetString(Body);

            /// <summary>The body as parsed JSON (a Dictionary or a List; <see cref="Navi.Core.Json"/>).</summary>
            public object Json() => Navi.Core.Json.Parse(Text());
        }

        /// <summary>The largest body read by default: a bigger one is refused before it fills the low-RAM heap.</summary>
        public const long MaxBytes = 16L << 20;

        static readonly ConcurrentDictionary<string, HttpClient> clients = new ConcurrentDictionary<string, HttpClient>();

        static HttpClient Client(bool redirects, string pin, Action<string> onCertificate)
        {
            // TOFU clients report every certificate they see, so they are not shared.
            if (pin == "" && onCertificate != null) return Make(redirects, pin, onCertificate);
            return clients.GetOrAdd((redirects ? "r" : "n") + "|" + (pin ?? "-"), _ => Make(redirects, pin, null));
        }

        static HttpClient Make(bool redirects, string pin, Action<string> onCertificate)
        {
            var h = new HttpClientHandler { AllowAutoRedirect = redirects, UseCookies = false };
            if (pin != null)
                h.ServerCertificateCustomValidationCallback = (msg, cert, chain, errors) =>
                {
                    if (cert == null) return false;
                    var fp = Tls.Sha256Hex(cert.GetRawCertData());
                    if (pin.Length == 0) { onCertificate?.Invoke(fp); return true; }
                    return string.Equals(fp, pin, StringComparison.OrdinalIgnoreCase);
                };
            return new HttpClient(h) { Timeout = Timeout.InfiniteTimeSpan };
        }

        /// <summary>
        /// One exchange. [timeoutMs] bounds connecting together with the wait for the answer to begin, and each read of the
        /// body after that; the whole exchange (headers and body) must also end within [deadlineMs] (default five times
        /// [timeoutMs]), so a server that trickles a byte at a time cannot hold a worker. A body larger than [maxBytes] fails early (<see cref="IOException"/>): at once when Content-Length says
        /// so, else as soon as that much arrived. [followRedirects] false returns a 3xx as it is (its <c>Location</c> in
        /// <see cref="Response.Headers"/>). Network errors throw <see cref="IOException"/> (a timeout
        /// <see cref="SocketTimeoutException"/>); HTTP errors come back as a response. [pin]/[onCertificate]: see the class.
        /// </summary>
        public static async Task<Response> Request(string method, string url, IDictionary<string, string> headers = null, byte[] body = null,
            string contentType = "application/json", int timeoutMs = 6000, long maxBytes = MaxBytes, long deadlineMs = -1, bool followRedirects = true,
            string pin = null, Action<string> onCertificate = null)
        {
            if (deadlineMs < 0) deadlineMs = timeoutMs * 5L;
            var host = new Uri(url).Host;
            var started = DateTime.UtcNow;
            using (var req = new HttpRequestMessage(new HttpMethod(method), url))
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(deadlineMs)))
            {
                req.Headers.TryAddWithoutValidation("Accept", "application/json");
                if (headers != null)
                    foreach (var kv in headers)
                    {
                        if (kv.Key.Equals("Accept", StringComparison.OrdinalIgnoreCase)) req.Headers.Remove("Accept");
                        req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                    }
                if (body != null)
                {
                    req.Content = new ByteArrayContent(body);
                    req.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
                }
                HttpResponseMessage r;
                // Connecting and the answer's beginning together (HttpClient cannot time them apart): a host that accepts and
                // stays silent ends after [timeoutMs], as Android's read timeout ends it, not after twice that.
                using (var first = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token))
                {
                    first.CancelAfter(timeoutMs);
                    try { r = await Client(followRedirects, pin, onCertificate).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, first.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (first.IsCancellationRequested)
                    {
                        throw deadline.IsCancellationRequested ? Overdue(host, deadlineMs) : new SocketTimeoutException(host + ": no answer in " + timeoutMs + " ms");
                    }
                    catch (HttpRequestException e) { throw new IOException(host + ": " + e.GetBaseException().Message, e); }
                }
                using (r)
                {
                    var length = r.Content?.Headers.ContentLength ?? -1;
                    if (length > maxBytes) throw new IOException(host + ": response too large (" + length + " bytes)");
                    var outp = new MemoryStream(length > 0 && length <= maxBytes ? (int)length : 16 * 1024);
                    if (r.Content != null)
                    {
                        Stream s;
                        try { s = await r.Content.ReadAsStreamAsync().ConfigureAwait(false); }
                        catch (HttpRequestException e) { throw new IOException(host + ": " + e.GetBaseException().Message, e); }
                        var buf = new byte[16 * 1024];
                        while (true)
                        {
                            int n = await ReadWithin(s, buf, timeoutMs, deadline.Token, r, host, deadlineMs).ConfigureAwait(false);
                            if (n <= 0) break;
                            outp.Write(buf, 0, n);
                            if (outp.Length > maxBytes) throw new IOException(host + ": response larger than " + maxBytes + " bytes");
                            if ((DateTime.UtcNow - started).TotalMilliseconds > deadlineMs) throw Overdue(host, deadlineMs);
                        }
                    }
                    return new Response((int)r.StatusCode, outp.ToArray(), HeadersOf(r));
                }
            }
        }

        /// <summary>One read of the body: at most [timeoutMs], and never past the deadline (both abort the exchange).</summary>
        static async Task<int> ReadWithin(Stream s, byte[] buf, int timeoutMs, CancellationToken deadline, HttpResponseMessage r, string host, long deadlineMs)
        {
            Task<int> read;
            try { read = s.ReadAsync(buf, 0, buf.Length, deadline); }
            catch (Exception e) when (!(e is IOException)) { throw new IOException(host + ": " + e.GetBaseException().Message, e); }
            if (!read.IsCompleted)
            {
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(deadline))
                {
                    var done = await Task.WhenAny(read, Task.Delay(timeoutMs, wait.Token)).ConfigureAwait(false);
                    wait.Cancel();
                    if (done != read)
                    {
                        // Disposing the response aborts the read (the handler's own cancellation may not reach a blocked socket).
                        r.Dispose();
                        Observe(read);
                        throw deadline.IsCancellationRequested ? Overdue(host, deadlineMs) : new SocketTimeoutException(host + ": read timed out after " + timeoutMs + " ms");
                    }
                }
            }
            try { return await read.ConfigureAwait(false); }
            catch (OperationCanceledException) { throw Overdue(host, deadlineMs); }
            catch (IOException) when (deadline.IsCancellationRequested) { throw Overdue(host, deadlineMs); }
            catch (Exception e) when (!(e is IOException)) { throw new IOException(host + ": " + e.GetBaseException().Message, e); }
        }

        static SocketTimeoutException Overdue(string host, long deadlineMs) => new SocketTimeoutException(host + ": no complete answer in " + deadlineMs + " ms");

        static void Observe(Task t) => t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);

        static Dictionary<string, string> HeadersOf(HttpResponseMessage r)
        {
            var outp = new Dictionary<string, string>();
            void Add(IEnumerable<KeyValuePair<string, IEnumerable<string>>> hs)
            {
                foreach (var h in hs)
                {
                    var k = h.Key.ToLowerInvariant();
                    var v = string.Join(", ", h.Value);
                    outp[k] = outp.TryGetValue(k, out var old) ? old + ", " + v : v;
                }
            }
            Add(r.Headers);
            if (r.Content != null) Add(r.Content.Headers);
            // .NET parses Location into a Uri and gives back its normalized form ("app://x?c" → "app://x/?c"): the raw one, as sent.
            if (r.Headers.Location != null) outp["location"] = r.Headers.Location.OriginalString;
            return outp;
        }

        public static Task<Response> Get(string url, IDictionary<string, string> headers = null, int timeoutMs = 6000, long maxBytes = MaxBytes, string pin = null) =>
            Request("GET", url, headers, timeoutMs: timeoutMs, maxBytes: maxBytes, pin: pin);

        public static Task<Response> PostJson(string url, object json, IDictionary<string, string> headers = null, int timeoutMs = 6000, string pin = null) =>
            Request("POST", url, headers, Encoding.UTF8.GetBytes(json == null ? "" : Navi.Core.Json.Write(json)), timeoutMs: timeoutMs, pin: pin);

        /// <summary>[r] when it succeeded; a 401 throws <see cref="Unauthorized"/> (the stored login was refused), other codes <see cref="StatusError"/>.</summary>
        public static Response RequireOk(Response r, string what)
        {
            if (r.Code == 401) throw new Unauthorized(what);
            if (!r.Ok) throw new StatusError(r.Code, what);
            return r;
        }

        /// <summary><see cref="RequireOk"/>'s failure: the service answered [Code] to [what] (the message, for logs and the API).</summary>
        public class StatusError : IOException
        {
            public int Code { get; }
            public StatusError(int code, string what) : base(what + ": HTTP " + code) { Code = code; }
        }

        /// <summary><see cref="RequireOk"/>'s 401: an <see cref="AuthExpired"/> (<see cref="LoginState"/> sees it) that <see cref="Errors"/> words as a refused login.</summary>
        public class Unauthorized : AuthExpired
        {
            public Unauthorized(string what) : base(what + ": HTTP 401") { }
        }

        /// <summary>Request headers from pairs (Kotlin's mapOf).</summary>
        public static Dictionary<string, string> Headers(params (string k, string v)[] kv) => kv.ToDictionary(p => p.k, p => p.v);
    }
}
