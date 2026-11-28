using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Navi.Core.Api;
using Navi.Core.Net;
using static Check;

/// <summary>Android's HttpParseTest, case by case: the HTTP/1.1 request parsing without sockets (Http1, DeadlineInput).</summary>
static class HttpParseChecks
{
    static Stream S(string s) => new MemoryStream(Encoding.UTF8.GetBytes(s));

    static int StatusOf(string s)
    {
        try { Http1.ReadHead(S(s)); return -1; }
        catch (HttpError e) { return e.Status; }
    }

    static void Run()
    {
        RequestLineHeadersAndQuery();
        ClosedBeforeARequest();
        MalformedRequests();
        BodyMustBeComplete();
        DeadlineCoversAllReads();
    }

    static void RequestLineHeadersAndQuery()
    {
        var h = Http1.ReadHead(S("patch /api/v1/config?w=200&url=https%3A%2F%2Fx%2Fa.png HTTP/1.1\r\nHost: box\r\nContent-Length: 12\r\nX-Name:  a b \r\n\r\n{\"ui\":{}}xyz"));
        Eq("PATCH", h.Method, "parse: method uppercase");
        Eq("/api/v1/config", h.Path, "parse: path");
        Eq("200", h.Query["w"], "parse: query value");
        Eq("https://x/a.png", h.Query["url"], "parse: query decoded");
        Eq(12L, h.Length, "parse: Content-Length");
        Eq("a b", h.Header("X-Name"), "parse: header trimmed, any case");
        var r = h.Request(new byte[0], IPAddress.Loopback);
        Eq("box", r.Header("host"), "parse: the request's headers");
    }

    static void ClosedBeforeARequest() => Eq(null, Http1.ReadHead(S("")), "parse: closed before a request");

    static void MalformedRequests()
    {
        Eq(400, StatusOf("GARBAGE\r\n\r\n"), "parse: no target");
        Eq(400, StatusOf("GET relative HTTP/1.1\r\n\r\n"), "parse: a relative target");
        Eq(400, StatusOf("PUT /api/v1/music HTTP/1.1\r\nContent-Length: -5\r\n\r\n"), "parse: negative Content-Length");
        Eq(400, StatusOf("PUT /api/v1/music HTTP/1.1\r\nContent-Length: lots\r\n\r\n"), "parse: Content-Length no number");
        Eq(400, StatusOf("GET /x?a=%zz HTTP/1.1\r\n\r\n"), "parse: a broken escape in the query");
        Eq(431, StatusOf("GET /" + new string('a', Http1.MaxLine + 1) + " HTTP/1.1\r\n\r\n"), "parse: a line too long");
        Eq(431, StatusOf("GET / HTTP/1.1\r\n" + string.Concat(Enumerable.Repeat("X-A: 1\r\n", Http1.MaxHeaders + 1)) + "\r\n"), "parse: too many headers");
        // Tizen's own limits: a chunked body, more than 8 KB of headers in all.
        Eq(411, StatusOf("POST /api/v1/launch HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n"), "parse: chunked bodies refused");
        Eq(431, StatusOf("GET / HTTP/1.1\r\n" + string.Concat(Enumerable.Repeat("X-A: " + new string('b', 1000) + "\r\n", 9)) + "\r\n"), "parse: 9 KB of headers");
    }

    static void BodyMustBeComplete()
    {
        Eq("abc", Encoding.UTF8.GetString(Http1.Body(S("abcdef"), 3)), "body: exactly its length");
        try { Http1.Body(S("ab"), 3); Fail("body: a short body accepted"); } catch (IOException) { Pass(); }
        var outp = new MemoryStream();
        Http1.Copy(S(new string('x', 200_000)), outp, 150_000);
        Eq(150_000L, outp.Length, "copy: exactly its length");
        try { Http1.Copy(S("short"), new MemoryStream(), 10); Fail("copy: a short upload accepted"); } catch (IOException) { Pass(); }
    }

    /// <summary>A stream that gives one byte every 30 ms.</summary>
    sealed class Slow : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) { Thread.Sleep(30); buffer[offset] = (byte)'a'; return 1; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>C7: one deadline for everything read, however the bytes trickle in.</summary>
    static void DeadlineCoversAllReads()
    {
        var timeouts = new List<int>();
        var d = new DeadlineInput(new Slow(), timeouts.Add, 100);
        try { while (true) d.ReadByte(); }
        catch (SocketTimeoutException) { }
        True(timeouts.Count >= 2 && timeouts.Count <= 6, "deadline: stopped after a few reads, not per-read timeouts: " + timeouts.Count);
        True(timeouts.All(t => t >= 1 && t <= 100), "deadline: each read gets what is left");
        // A new deadline for the body.
        d.Extend(1000);
        Eq((int)'a', d.ReadByte(), "deadline: extended");
    }
}
