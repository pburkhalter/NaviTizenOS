using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Check;

/// <summary>
/// Android's WebSocketFrameTest (Home Assistant's transport): Core's WebSocket against a scripted server on localhost: a
/// read timeout must never leave half a frame unread (the stream would be out of step and every later message garbage).
/// </summary>
static class WebSocketFrameChecks
{
    /// <summary>Accepts one client, answers the upgrade, then runs [script] with the raw stream; dispose to stop.</summary>
    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly ManualResetEventSlim done = new ManualResetEventSlim();
        public int Port { get; }

        public Server(Action<Stream> script)
        {
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            new Thread(() =>
            {
                try
                {
                    using (var c = listener.AcceptTcpClient())
                    {
                        var s = c.GetStream();
                        int tail = 0; // the last four bytes of the request: its headers end with an empty line
                        while (tail != 0x0D0A0D0A) { int b = s.ReadByte(); if (b < 0) return; tail = (tail << 8) | b; }
                        var up = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n");
                        s.Write(up, 0, up.Length);
                        s.Flush();
                        script(s);
                        done.Wait(5000);
                    }
                }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
        }

        public void Dispose() { done.Set(); listener.Stop(); }
    }

    static byte[] Frame(int opcode, string text, bool fin = true)
    {
        var p = Encoding.UTF8.GetBytes(text);
        return new[] { (byte)((fin ? 0x80 : 0) | opcode), (byte)p.Length }.Concat(p).ToArray();
    }

    static Task<WebSocket> Connect(int port, int frameMs = 2000) =>
        WebSocket.Connect("ws://127.0.0.1:" + port + "/api/websocket", 2000, frameTimeoutMs: frameMs);

    static async Task RunAsync()
    {
        // aQuietWaitTimesOutCleanlyAndAFrameAcrossAPauseArrivesWhole
        using (var go = new ManualResetEventSlim())
        using (var srv = new Server(s =>
        {
            go.Wait(3000);
            var f = Frame(0x1, "hello world");
            s.Write(f, 0, 3); s.Flush(); // the frame begins …
            Thread.Sleep(300);           // … and pauses longer than the reader waits for a message
            s.Write(f, 3, f.Length - 3);
            var next = Frame(0x1, "next");
            s.Write(next, 0, next.Length); s.Flush();
        }))
        {
            var ws = await Connect(srv.Port);
            try { await ws.ReadText(50); Fail("ws: something arrived"); }
            catch (SocketTimeoutException) { Pass(); }
            go.Set();
            Eq("hello world", await ws.ReadText(150), "ws: a frame across a pause arrives whole");
            Eq("next", await ws.ReadText(500), "ws: the stream stays in step");
            ws.Close();
        }

        // aFrameThatStopsHalfwayBreaksTheConnection
        using (var srv = new Server(s => { s.Write(Frame(0x1, "hello world"), 0, 4); s.Flush(); }))
        {
            var ws = await Connect(srv.Port, frameMs: 150);
            try { await ws.ReadText(50); Fail("ws: a half frame was accepted"); }
            catch (SocketTimeoutException) { Fail("ws: a half frame is not a harmless timeout"); }
            catch (IOException) { Pass(); }
            try { await ws.ReadText(50); Fail("ws: read after a broken frame"); }
            catch (IOException) { Pass(); }
        }

        // fragmentedTextIsJoinedAndPingsAreAnswered
        var pong = new ManualResetEventSlim();
        using (var srv = new Server(s =>
        {
            var b = Frame(0x1, "hel", fin: false).Concat(Frame(0x9, "p")).Concat(Frame(0x0, "lo")).ToArray();
            s.Write(b, 0, b.Length); s.Flush();
            if ((s.ReadByte() & 0x0F) == 0xA) pong.Set();
        }))
        {
            var ws = await Connect(srv.Port);
            Eq("hello", await ws.ReadText(1000), "ws: fragmented text joined");
            True(pong.Wait(2000), "ws: pong sent");
            ws.Close();
        }
    }
}
