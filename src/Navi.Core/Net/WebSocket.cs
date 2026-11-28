using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Navi.Core.Net
{
    /// <summary>
    /// Minimal WebSocket client (RFC 6455), the port of Android's core/net/WebSocket.kt: text messages (also fragmented
    /// ones), ping/pong, close. Enough for the Samsung TV remote channel and Home Assistant without a library; its own
    /// framing on a socket (not ClientWebSocket), so a wait that times out before a message begins leaves the connection
    /// usable, and the certificate check needs no runtime-specific callback.
    ///
    /// TLS on a LAN device with a self-signed certificate: trust on first use (<see cref="Tls.Pinning"/>).
    /// [pinnedSha256] is the hex SHA-256 of the certificate seen at pairing; when set, any other certificate is rejected.
    /// [onCertificate] reports what was seen. [validate] replaces that rule (Home Assistant: <see cref="Tls.SystemOrPinned"/>).
    /// One reader at a time; sending is safe from any thread.
    /// </summary>
    public sealed class WebSocket : IDisposable
    {
        /// <summary>How long the rest of a message may take once its first byte arrived (default of <see cref="Connect"/>).</summary>
        public const int FrameMs = 15_000;
        /// <summary>The largest message accepted (Home Assistant's first state event of many entities stays far below).</summary>
        const int MaxMessage = 4_000_000;

        readonly TcpClient tcp;
        readonly Stream stream;
        readonly int frameMs;
        readonly byte[] buf = new byte[16 * 1024];
        int pos, len;
        /// <summary>A read begun by a wait that timed out before a message began: the next wait takes it over (nothing is lost).</summary>
        Task<int> pending;
        readonly SemaphoreSlim sending = new SemaphoreSlim(1, 1);
        static readonly RandomNumberGenerator rnd = RandomNumberGenerator.Create();
        /// <summary>Set once a frame broke off in the middle: the stream is out of step, nothing more can be read.</summary>
        volatile IOException broken;

        WebSocket(TcpClient tcp, Stream stream, int frameMs) { this.tcp = tcp; this.stream = stream; this.frameMs = frameMs; }

        public Task SendText(string text) => SendFrame(0x1, Encoding.UTF8.GetBytes(text));

        /// <summary>
        /// Reads the next text message; answers pings on the way. [timeoutMs] bounds the wait for a message to begin: a
        /// <see cref="SocketTimeoutException"/> means nothing arrived and the connection is still in step, so the caller
        /// may read again. Once a message has begun, the rest must follow within the frame timeout
        /// (<see cref="FrameMs"/>); otherwise the connection is closed and a plain <see cref="IOException"/> is thrown (a
        /// half-read frame would leave the stream out of step). Throws on close.
        /// </summary>
        public async Task<string> ReadText(int timeoutMs)
        {
            var b = broken;
            if (b != null) throw new IOException(b.Message);
            MemoryStream text = null; // a fragmented text message so far
            bool skipping = false;    // inside a fragmented binary message (not used here)
            int rest = Math.Max(timeoutMs, frameMs);
            while (true)
            {
                int b0 = text == null && !skipping
                    ? await ReadByte(timeoutMs).ConfigureAwait(false) // a timeout here has consumed nothing
                    : await MidFrame(() => ReadByte(rest)).ConfigureAwait(false);
                bool fin = (b0 & 0x80) != 0;
                var payload = await MidFrame(() => Payload(rest)).ConfigureAwait(false);
                switch (b0 & 0x0F)
                {
                    case 0x1:
                        if (fin) return Encoding.UTF8.GetString(payload);
                        text = new MemoryStream();
                        text.Write(payload, 0, payload.Length);
                        break;
                    case 0x0:
                        if (text != null)
                        {
                            text.Write(payload, 0, payload.Length);
                            if (text.Length > MaxMessage) Fail("message too large");
                            if (fin) return Encoding.UTF8.GetString(text.ToArray());
                        }
                        else if (skipping && fin) skipping = false;
                        break;
                    case 0x2: if (!fin) skipping = true; break;
                    case 0x8: throw new IOException("closed by peer");
                    case 0x9: await SendFrame(0xA, payload).ConfigureAwait(false); break;
                    // pong, reserved
                }
            }
        }

        /// <summary>The rest of a frame after its first byte (length, mask, payload).</summary>
        async Task<byte[]> Payload(int timeoutMs)
        {
            int b1 = await ReadByte(timeoutMs).ConfigureAwait(false);
            long n = b1 & 0x7F;
            if (n == 126) n = (await ReadByte(timeoutMs).ConfigureAwait(false) << 8) | await ReadByte(timeoutMs).ConfigureAwait(false);
            else if (n == 127) { n = 0; for (int i = 0; i < 8; i++) n = (n << 8) | (uint)await ReadByte(timeoutMs).ConfigureAwait(false); }
            byte[] mask = null;
            if ((b1 & 0x80) != 0) { mask = new byte[4]; for (int i = 0; i < 4; i++) mask[i] = (byte)await ReadByte(timeoutMs).ConfigureAwait(false); }
            if (n < 0 || n > MaxMessage) Fail("frame too large");
            var payload = new byte[n];
            int off = 0;
            while (off < payload.Length)
            {
                if (pos == len) await Fill(timeoutMs).ConfigureAwait(false);
                int k = Math.Min(len - pos, payload.Length - off);
                Buffer.BlockCopy(buf, pos, payload, off, k);
                pos += k;
                off += k;
            }
            if (mask != null) for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i % 4];
            return payload;
        }

        /// <summary>Runs [block] inside a frame: a timeout there breaks the connection instead of leaving half a frame unread.</summary>
        async Task<T> MidFrame<T>(Func<Task<T>> block)
        {
            try { return await block().ConfigureAwait(false); }
            catch (SocketTimeoutException) { Fail("timeout inside a frame"); throw; }
        }

        void Fail(string why)
        {
            var e = new IOException(why);
            broken = e;
            try { tcp.Dispose(); } catch { }
            throw e;
        }

        async Task<int> ReadByte(int timeoutMs)
        {
            if (pos == len) await Fill(timeoutMs).ConfigureAwait(false);
            return buf[pos++];
        }

        /// <summary>Waits up to [timeoutMs] for more bytes; on a timeout the read stays pending for the next wait.</summary>
        async Task Fill(int timeoutMs)
        {
            var read = pending ?? stream.ReadAsync(buf, 0, buf.Length);
            pending = null;
            if (!read.IsCompleted)
            {
                using (var cts = new CancellationTokenSource())
                {
                    var done = await Task.WhenAny(read, Task.Delay(timeoutMs, cts.Token)).ConfigureAwait(false);
                    cts.Cancel();
                    if (done != read)
                    {
                        pending = read;
                        throw new SocketTimeoutException("nothing within " + timeoutMs + " ms");
                    }
                }
            }
            int n;
            try { n = await read.ConfigureAwait(false); }
            catch (ObjectDisposedException) { throw new IOException("closed"); }
            if (n <= 0) throw new IOException("eof");
            pos = 0;
            len = n;
        }

        public void Close()
        {
            try { SendFrame(0x8, new byte[0]).Wait(1000); } catch { }
            var p = pending;
            p?.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            try { tcp.Dispose(); } catch { }
        }

        public void Dispose() => Close();

        async Task SendFrame(int opcode, byte[] payload)
        {
            var outp = new MemoryStream(payload.Length + 14);
            outp.WriteByte((byte)(0x80 | opcode));
            int n = payload.Length;
            if (n < 126) outp.WriteByte((byte)(0x80 | n));
            else if (n < 65536) { outp.WriteByte(0x80 | 126); outp.WriteByte((byte)(n >> 8)); outp.WriteByte((byte)(n & 0xFF)); }
            else { outp.WriteByte(0x80 | 127); for (int i = 7; i >= 0; i--) outp.WriteByte((byte)(((long)n >> (8 * i)) & 0xFF)); }
            var mask = new byte[4];
            lock (rnd) rnd.GetBytes(mask);
            outp.Write(mask, 0, 4);
            for (int i = 0; i < n; i++) outp.WriteByte((byte)(payload[i] ^ mask[i % 4]));
            var bytes = outp.ToArray();
            await sending.WaitAsync().ConfigureAwait(false);
            try
            {
                await stream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }
            finally { sending.Release(); }
        }

        /// <summary>Opens the connection; on any failure (refused, a changed certificate, no upgrade) the socket is closed.</summary>
        public static async Task<WebSocket> Connect(string url, int timeoutMs = 5000, string pinnedSha256 = null, int frameTimeoutMs = FrameMs,
            Action<string> onCertificate = null, RemoteCertificateValidationCallback validate = null)
        {
            var uri = new Uri(url);
            bool secure = uri.Scheme == "wss";
            int port = uri.IsDefaultPort || uri.Port <= 0 ? (secure ? 443 : 80) : uri.Port;
            var tcp = new TcpClient();
            try
            {
                await Within(tcp.ConnectAsync(uri.Host, port), timeoutMs, "connect").ConfigureAwait(false);
                Stream s = tcp.GetStream();
                if (secure)
                {
                    var ssl = new SslStream(s, false, validate ?? Tls.Pinning(pinnedSha256, onCertificate));
                    s = ssl;
                    await Within(ssl.AuthenticateAsClientAsync(uri.Host), timeoutMs, "TLS handshake").ConfigureAwait(false);
                }
                var key = new byte[16];
                lock (rnd) rnd.GetBytes(key);
                var req = "GET " + uri.PathAndQuery + " HTTP/1.1\r\nHost: " + uri.Host + ":" + port + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                    "Sec-WebSocket-Key: " + Convert.ToBase64String(key) + "\r\nSec-WebSocket-Version: 13\r\n\r\n";
                var bytes = Encoding.ASCII.GetBytes(req);
                await Within(s.WriteAsync(bytes, 0, bytes.Length), timeoutMs, "upgrade").ConfigureAwait(false);
                var ws = new WebSocket(tcp, s, frameTimeoutMs);
                var status = await ws.ReadHeaders(timeoutMs).ConfigureAwait(false);
                if (!status.Contains(" 101")) throw new IOException("websocket upgrade failed: " + status);
                return ws;
            }
            catch
            {
                try { tcp.Dispose(); } catch { }
                throw;
            }
        }

        static async Task Within(Task t, int timeoutMs, string what)
        {
            using (var cts = new CancellationTokenSource())
            {
                var done = await Task.WhenAny(t, Task.Delay(timeoutMs, cts.Token)).ConfigureAwait(false);
                cts.Cancel();
                if (done != t)
                {
                    _ = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    throw new SocketTimeoutException(what + ": no answer in " + timeoutMs + " ms");
                }
            }
            try { await t.ConfigureAwait(false); }
            catch (Exception e) when (!(e is IOException)) { throw new IOException(what + ": " + e.GetBaseException().Message, e); }
        }

        async Task<string> ReadHeaders(int timeoutMs)
        {
            var sb = new StringBuilder();
            string status = "";
            while (true)
            {
                int c = await ReadByte(timeoutMs).ConfigureAwait(false);
                if (c == '\n')
                {
                    var line = sb.ToString().TrimEnd('\r');
                    if (status.Length == 0) status = line;
                    if (line.Length == 0) return status;
                    sb.Length = 0;
                }
                else sb.Append((char)c);
                if (sb.Length > 8192) throw new IOException("header too long");
            }
        }
    }
}
