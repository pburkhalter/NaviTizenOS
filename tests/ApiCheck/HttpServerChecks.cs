using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Api;
using static Check;

/// <summary>Android's HttpServerTest: the server on a local port, plain HTTP.</summary>
static class HttpServerChecks
{
    static async Task RunAsync()
    {
        await PeersThatStopReadingAreClosedAfterTheWriteDeadline();
    }

    /// <summary>
    /// R2C-4: peers that never read their (large) answer do not hold the slots past the write deadline. Tizen drops a
    /// connection while every slot is busy (Android queues it), so the request comes once the deadline has passed.
    /// </summary>
    static async Task PeersThatStopReadingAreClosedAfterTheWriteDeadline()
    {
        var big = new byte[32 * 1024 * 1024];
        var server = new ApiServer(0, null, req => Task.FromResult(req.Path == "/big"
            ? new ApiResponse { Status = 200, ContentType = "application/octet-stream", Body = big }
            : new ApiResponse { Status = 200, ContentType = "text/plain", Body = Encoding.UTF8.GetBytes("ok") }), null, writeMs: _ => 500L);
        server.Start();
        int port = server.Port;
        var stalled = new List<TcpClient>();
        try
        {
            // Every slot busy with a peer that reads nothing (32 MB fill any socket buffer).
            for (int i = 0; i < ApiServer.Slots; i++) stalled.Add(await Request(port, "/big"));
            await Task.Delay(1500);
            var sw = Stopwatch.StartNew();
            using (var c = await Request(port, "/small"))
            {
                var answer = await ReadAll(c.GetStream(), 10_000);
                True(answer.StartsWith("HTTP/1.1 200", StringComparison.Ordinal) && answer.EndsWith("ok", StringComparison.Ordinal), "server: answered after the stalled peers: " + First(answer));
            }
            True(sw.ElapsedMilliseconds < 10_000, "server: answered after " + sw.ElapsedMilliseconds + " ms");
        }
        finally
        {
            foreach (var s in stalled) s.Dispose();
            server.Stop();
        }
    }

    static async Task<TcpClient> Request(int port, string path)
    {
        // The server binds on its own thread: try until it listens.
        var until = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            // A small receive buffer, so the answer fills it soon.
            var c = new TcpClient { ReceiveBufferSize = 4096 };
            try { await c.ConnectAsync("127.0.0.1", port); }
            catch (SocketException) { c.Dispose(); if (DateTime.UtcNow > until) throw; await Task.Delay(50); continue; }
            var b = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.1\r\nHost: x\r\n\r\n");
            await c.GetStream().WriteAsync(b, 0, b.Length);
            return c;
        }
    }

    static async Task<string> ReadAll(Stream s, int ms)
    {
        var outp = new MemoryStream();
        var buf = new byte[4096];
        var sw = Stopwatch.StartNew();
        try
        {
            while (sw.ElapsedMilliseconds < ms)
            {
                var t = s.ReadAsync(buf, 0, buf.Length);
                if (await Task.WhenAny(t, Task.Delay(ms)) != t) break;
                if (t.Result <= 0) break;
                outp.Write(buf, 0, t.Result);
            }
        }
        catch (IOException) { }
        return Encoding.UTF8.GetString(outp.ToArray());
    }

    static string First(string raw) => raw.Split('\n')[0].Trim();

}
