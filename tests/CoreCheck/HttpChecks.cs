using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Check;

/// <summary>Android's HttpTest: Core's Http against a scripted server on localhost: headers, redirects, the size cap and the overall deadline.</summary>
static class HttpChecks
{
    /// <summary>A loopback server that answers every request with [answer] (the request's headers are read first); dispose to stop.</summary>
    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        public string Url { get; }

        public Server(Action<Stream> answer)
        {
            listener.Start();
            Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/x";
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = listener.AcceptTcpClient();
                        new Thread(() =>
                        {
                            using (c)
                            {
                                var s = c.GetStream();
                                int tail = 0;
                                while (tail != 0x0D0A0D0A) { int b = s.ReadByte(); if (b < 0) return; tail = (tail << 8) | b; }
                                try { answer(s); } catch (IOException) { } catch (ObjectDisposedException) { }
                            }
                        }) { IsBackground = true }.Start();
                    }
                }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
            }) { IsBackground = true }.Start();
        }

        public void Dispose() => listener.Stop();
    }

    static void Reply(Stream s, string head, string body = "")
    {
        var b = Encoding.UTF8.GetBytes(body);
        var bytes = Encoding.ASCII.GetBytes(head + "\r\nConnection: close\r\nContent-Length: " + b.Length + "\r\n\r\n");
        s.Write(bytes, 0, bytes.Length);
        s.Write(b, 0, b.Length);
        s.Flush();
    }

    static void Write(Stream s, string text) { var b = Encoding.ASCII.GetBytes(text); s.Write(b, 0, b.Length); s.Flush(); }

    static async Task RunAsync()
    {
        // headersComeWithTheResponse
        using (var srv = new Server(s => Reply(s, "HTTP/1.1 429 Too Many Requests\r\nRetry-After: 7\r\nX-Two: a\r\nX-Two: b")))
        {
            var r = await Http.Get(srv.Url);
            Eq(429, r.Code, "http: status");
            Eq("7", r.Header("retry-after"), "http: a header by its lower-case name");
            Eq("7", r.Header("Retry-After"), "http: a header in any case");
            True(r.Headers["x-two"].Contains("a") && r.Headers["x-two"].Contains("b"), "http: a repeated header joined: " + r.Headers["x-two"]);
        }

        // aRedirectCanBeReadInsteadOfFollowed
        using (var srv = new Server(s => Reply(s, "HTTP/1.1 302 Found\r\nLocation: app://redirect?code=abc")))
        {
            var r = await Http.Request("GET", srv.Url, followRedirects: false);
            Eq(302, r.Code, "http: a redirect as it is");
            Eq("app://redirect?code=abc", r.Header("Location"), "http: its location");
        }

        // aTooLargeContentLengthFailsBeforeTheBody
        using (var srv = new Server(s => { Write(s, "HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 5000000\r\n\r\n"); Thread.Sleep(2000); }))
        {
            var t0 = DateTime.UtcNow;
            try { await Http.Get(srv.Url, maxBytes: 1000); Fail("http: accepted a large body"); }
            catch (SocketTimeoutException) { Fail("http: a large body is no timeout"); }
            catch (IOException) { Pass(); }
            True((DateTime.UtcNow - t0).TotalMilliseconds < 1500, "http: a large Content-Length fails at once");
        }

        // aBodyWithoutLengthStopsAtTheCap
        using (var srv = new Server(s =>
        {
            Write(s, "HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n");
            for (int i = 0; i < 100; i++) { s.Write(new byte[1024], 0, 1024); s.Flush(); }
        }))
        {
            try { await Http.Get(srv.Url, maxBytes: 10_000); Fail("http: accepted a body past the cap"); }
            catch (IOException e) { True(e.Message.Contains("larger"), "http: stops at the cap: " + e.Message); }
        }

        // aTricklingServerHitsTheDeadline
        using (var srv = new Server(s =>
        {
            Write(s, "HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 100\r\n\r\n");
            for (int i = 0; i < 100; i++) { s.WriteByte((byte)'x'); s.Flush(); Thread.Sleep(100); }
        }))
        {
            var t0 = DateTime.UtcNow;
            // Each byte comes well within the read timeout; only the overall deadline ends it.
            try { await Http.Request("GET", srv.Url, timeoutMs: 1000, deadlineMs: 800); Fail("http: no deadline"); }
            catch (SocketTimeoutException) { Pass(); }
            catch (Exception e) { Fail("http: deadline: " + e.GetType().Name + " " + e.Message); }
            True((DateTime.UtcNow - t0).TotalMilliseconds < 3000, "http: ended near the deadline");
        }

        // aRefusedLoginIsAuthExpired
        using (var srv = new Server(s => Reply(s, "HTTP/1.1 401 Unauthorized", "{}")))
        {
            try { Http.RequireOk(await Http.Get(srv.Url), "Test"); Fail("http: 401 accepted"); }
            catch (AuthExpired e) { Eq("Test: HTTP 401", e.Message, "http: 401 is AuthExpired"); }
        }

        // otherErrorsAreNoAuthExpired
        using (var srv = new Server(s => Reply(s, "HTTP/1.1 500 Internal Server Error", "{}")))
        {
            try { Http.RequireOk(await Http.Get(srv.Url), "Test"); Fail("http: 500 accepted"); }
            catch (AuthExpired) { Fail("http: 500 is no AuthExpired"); }
            catch (IOException) { Pass(); }
        }
    }
}
