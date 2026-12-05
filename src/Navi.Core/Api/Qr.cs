using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Navi.Core.Api
{
    /// <summary>
    /// Minimal QR code encoder (ISO/IEC 18004), a port of the Android app's ui/Qr.kt: byte mode, error correction
    /// level M, versions 1–6 (up to 106 bytes, plenty for a setup URL), mask chosen by the standard penalty rules.
    /// Own code instead of a library (no dependencies); follows the structure of Project Nayuki's reference
    /// implementation. <see cref="Png"/> renders it as a grayscale PNG for the TV.
    /// </summary>
    public sealed class QrCode
    {
        public readonly int Size;
        readonly bool[,] modules; // [y, x]

        QrCode(int size, bool[,] m) { Size = size; modules = m; }

        public bool Dark(int x, int y) => modules[y, x];

        // Level M, index = version (1..6).
        static readonly int[] EccPerBlock = { -1, 10, 16, 26, 18, 24, 16 };
        static readonly int[] Blocks = { -1, 1, 1, 1, 2, 2, 4 };
        const int FormatM = 0; // M = 00

        public static QrCode Encode(string text)
        {
            var data = Encoding.UTF8.GetBytes(text ?? "");
            int ver = 1;
            while (ver <= 6 && 4 + 8 + data.Length * 8 > DataCodewords(ver) * 8) ver++;
            if (ver > 6) throw new ArgumentException("text too long for a QR code up to version 6");
            // Segment: byte mode 0100, 8-bit length (versions 1–9), data.
            var bits = new BitBuffer();
            bits.Append(0b0100, 4);
            bits.Append(data.Length, 8);
            foreach (var b in data) bits.Append(b, 8);
            int capacity = DataCodewords(ver) * 8;
            bits.Append(0, Math.Min(4, capacity - bits.Size));
            bits.Append(0, (8 - bits.Size % 8) % 8);
            for (int pad = 0xEC; bits.Size < capacity; pad ^= 0xEC ^ 0x11) bits.Append(pad, 8);
            var codewords = new byte[bits.Size / 8];
            for (int i = 0; i < codewords.Length; i++) codewords[i] = bits.ByteAt(i);
            return Build(ver, Interleave(ver, codewords));
        }

        static int RawModules(int ver)
        {
            int r = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int n = ver / 7 + 2;
                r -= (25 * n - 10) * n - 55;
            }
            return r;
        }

        static int DataCodewords(int ver) => RawModules(ver) / 8 - EccPerBlock[ver] * Blocks[ver];

        static byte[] Interleave(int ver, byte[] data)
        {
            int numBlocks = Blocks[ver], eccLen = EccPerBlock[ver], raw = RawModules(ver) / 8;
            int numShort = numBlocks - raw % numBlocks, shortLen = raw / numBlocks;
            var divisor = RsDivisor(eccLen);
            var blocks = new List<byte[]>();
            int k = 0;
            for (int i = 0; i < numBlocks; i++)
            {
                int datLen = shortLen - eccLen + (i < numShort ? 0 : 1);
                var dat = new byte[datLen];
                Array.Copy(data, k, dat, 0, datLen);
                k += datLen;
                var ecc = RsRemainder(dat, divisor);
                // Short blocks get a dummy byte at the end of their data part, skipped when interleaving.
                var block = new byte[shortLen + 1];
                Array.Copy(dat, 0, block, 0, datLen);
                Array.Copy(ecc, 0, block, shortLen + 1 - eccLen, eccLen);
                blocks.Add(block);
            }
            var outp = new byte[raw];
            int n = 0;
            for (int i = 0; i <= shortLen; i++)
                for (int j = 0; j < numBlocks; j++)
                    if (i != shortLen - eccLen || j >= numShort) outp[n++] = blocks[j][i];
            return outp;
        }

        static byte[] RsDivisor(int degree)
        {
            var r = new byte[degree];
            r[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    r[j] = (byte)GfMul(r[j], root);
                    if (j + 1 < degree) r[j] ^= r[j + 1];
                }
                root = GfMul(root, 0x02);
            }
            return r;
        }

        static byte[] RsRemainder(byte[] data, byte[] divisor)
        {
            var r = new byte[divisor.Length];
            foreach (var b in data)
            {
                int factor = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1);
                r[r.Length - 1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= (byte)GfMul(divisor[i], factor);
            }
            return r;
        }

        static int GfMul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z & 0xFF;
        }

        static QrCode Build(int ver, byte[] codewords)
        {
            int size = ver * 4 + 17;
            var m = new bool[size, size];
            var fn = new bool[size, size];
            void Set(int x, int y, bool dark) { m[y, x] = dark; fn[y, x] = true; }

            // Function patterns: timing, finders (with separators), alignment, format placeholder.
            for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
                for (int dy = -4; dy <= 4; dy++)
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (x < 0 || x >= size || y < 0 || y >= size) continue;
                        int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        Set(x, y, d != 2 && d != 4);
                    }
            if (ver >= 2)
            {
                // Versions 2–6 have exactly one alignment pattern besides the finders.
                int p = size - 7;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++) Set(p + dx, p + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
            DrawFormat(m, fn, size, 0);

            // Data in the zigzag order, skipping function modules.
            int bit = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (!fn[y, x] && bit < codewords.Length * 8)
                        {
                            m[y, x] = ((codewords[bit >> 3] >> (7 - (bit & 7))) & 1) != 0;
                            bit++;
                        }
                    }
            }

            // Best mask by penalty.
            int best = 0, bestPenalty = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(m, fn, size, mask);
                DrawFormat(m, fn, size, mask);
                int pen = Penalty(m, size);
                if (pen < bestPenalty) { bestPenalty = pen; best = mask; }
                ApplyMask(m, fn, size, mask); // undo (XOR)
            }
            ApplyMask(m, fn, size, best);
            DrawFormat(m, fn, size, best);
            return new QrCode(size, m);
        }

        static void DrawFormat(bool[,] m, bool[,] fn, int size, int mask)
        {
            int data = (FormatM << 3) | mask, rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;
            bool B(int i) => ((bits >> i) & 1) != 0;
            void Set(int x, int y, bool d) { m[y, x] = d; fn[y, x] = true; }
            for (int i = 0; i <= 5; i++) Set(8, i, B(i));
            Set(8, 7, B(6)); Set(8, 8, B(7)); Set(7, 8, B(8));
            for (int i = 9; i <= 14; i++) Set(14 - i, 8, B(i));
            for (int i = 0; i <= 7; i++) Set(size - 1 - i, 8, B(i));
            for (int i = 8; i <= 14; i++) Set(8, size - 15 + i, B(i));
            Set(8, size - 8, true);
        }

        static void ApplyMask(bool[,] m, bool[,] fn, int size, int mask)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (fn[y, x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert) m[y, x] = !m[y, x];
                }
        }

        static int Penalty(bool[,] m, int size)
        {
            int p = 0;
            var a = new bool[11];
            void Line(Func<int, bool> get)
            {
                int run = 1;
                for (int i = 1; i < size; i++)
                {
                    if (get(i) == get(i - 1)) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                    else run = 1;
                }
                // Finder-like 1:1:3:1:1 with four light modules on one side.
                for (int i = 0; i <= size - 11; i++)
                {
                    for (int k = 0; k < 11; k++) a[k] = get(i + k);
                    bool f1 = a[0] && !a[1] && a[2] && a[3] && a[4] && !a[5] && a[6] && !a[7] && !a[8] && !a[9] && !a[10];
                    bool f2 = !a[0] && !a[1] && !a[2] && !a[3] && a[4] && !a[5] && a[6] && a[7] && a[8] && !a[9] && a[10];
                    if (f1 || f2) p += 40;
                }
            }
            for (int y = 0; y < size; y++) { int yy = y; Line(i => m[yy, i]); }
            for (int x = 0; x < size; x++) { int xx = x; Line(i => m[i, xx]); }
            for (int y = 0; y < size - 1; y++)
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = m[y, x];
                    if (c == m[y, x + 1] && c == m[y + 1, x] && c == m[y + 1, x + 1]) p += 3;
                }
            int dark = 0;
            foreach (var c in m) if (c) dark++;
            int total = size * size;
            int k2 = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            p += Math.Max(0, k2) * 10;
            return p;
        }

        sealed class BitBuffer
        {
            readonly List<int> bytes = new List<int>();
            public int Size { get; private set; }

            public void Append(int value, int len)
            {
                for (int i = len - 1; i >= 0; i--)
                {
                    if (Size % 8 == 0) bytes.Add(0);
                    int bit = (value >> i) & 1;
                    bytes[Size / 8] |= bit << (7 - Size % 8);
                    Size++;
                }
            }

            public byte ByteAt(int i) => (byte)bytes[i];
        }

        /// <summary>
        /// The code as a grayscale PNG: [scale] pixels per module, the standard quiet zone of 4 modules, dark modules
        /// in Navi's night blue on white (crisp edges at any display size that is a multiple of the module size).
        /// </summary>
        public byte[] Png(int scale)
        {
            scale = Math.Max(1, scale);
            int n = Size + 8, w = n * scale;
            var raw = new byte[(w + 1) * w];
            for (int py = 0; py < w; py++)
            {
                int row = py * (w + 1);
                raw[row] = 0; // filter: none
                int my = py / scale - 4;
                for (int px = 0; px < w; px++)
                {
                    int mx = px / scale - 4;
                    bool dark = mx >= 0 && my >= 0 && mx < Size && my < Size && modules[my, mx];
                    raw[row + 1 + px] = dark ? (byte)0x0B : (byte)0xFF;
                }
            }
            return Navi.Core.Api.Png.Gray8(w, w, raw);
        }

        /// <summary>
        /// Android's QrView as an RGBA PNG of [px] × [px]: white, the modules centred with the 4-module quiet zone,
        /// each a (fractional) px / (size + 8) wide, so the code fills the same square as on Android whatever its
        /// version (the setup panel's card; its rounded corners are a mask). RGBA, not grayscale: DALi on the Q60R masks
        /// a one-channel picture as alpha only, and the card showed as a black square (2026-11-27).
        /// </summary>
        public byte[] Card(int px)
        {
            px = Math.Max(Size + 8, px);
            float cell = px / (float)(Size + 8), o = (px - cell * Size) / 2f;
            var raw = new byte[(px * 4 + 1) * px];
            for (int py = 0; py < px; py++)
            {
                int row = py * (px * 4 + 1);
                raw[row] = 0; // filter: none
                int my = (int)Math.Floor((py + 0.5f - o) / cell);
                for (int x = 0; x < px; x++)
                {
                    int mx = (int)Math.Floor((x + 0.5f - o) / cell);
                    bool dark = mx >= 0 && my >= 0 && mx < Size && my < Size && modules[my, mx];
                    byte v = dark ? (byte)0x0B : (byte)0xFF;
                    int at = row + 1 + x * 4;
                    raw[at] = raw[at + 1] = raw[at + 2] = v;
                    raw[at + 3] = 0xFF;
                }
            }
            return Navi.Core.Api.Png.Rgba8(px, px, raw);
        }
    }

    /// <summary>
    /// A minimal PNG writer (8-bit grayscale or RGBA, already filtered rows, zlib by DeflateStream) and reader (8-bit RGB
    /// or RGBA, not interlaced, every filter: the subpages' glass reads its blurred background copy).
    /// </summary>
    public static class Png
    {
        /// <summary>[data]'s pixels as RGBA rows (alpha 255 for RGB), or null when it is no 8-bit RGB/RGBA PNG.</summary>
        public static byte[] Rgba(byte[] data, out int w, out int h)
        {
            w = h = 0;
            if (data == null || data.Length < 33 || data[0] != 0x89 || data[1] != (byte)'P' || data[2] != (byte)'N' || data[3] != (byte)'G') return null;
            int pos = 8, bpp = 0;
            var idat = new MemoryStream();
            while (pos + 8 <= data.Length)
            {
                int n = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
                var type = Encoding.ASCII.GetString(data, pos + 4, 4);
                int body = pos + 8;
                if (n < 0 || body + n > data.Length) return null;
                if (type == "IHDR")
                {
                    w = (data[body] << 24) | (data[body + 1] << 16) | (data[body + 2] << 8) | data[body + 3];
                    h = (data[body + 4] << 24) | (data[body + 5] << 16) | (data[body + 6] << 8) | data[body + 7];
                    if (data[body + 8] != 8 || data[body + 12] != 0) return null;
                    bpp = data[body + 9] == 6 ? 4 : data[body + 9] == 2 ? 3 : 0;
                    if (bpp == 0) return null;
                }
                else if (type == "IDAT") idat.Write(data, body, n);
                else if (type == "IEND") break;
                pos = body + n + 4;
            }
            if (bpp == 0 || w <= 0 || h <= 0) return null;
            int stride = w * bpp;
            var raw = new byte[(stride + 1) * h];
            var z = idat.ToArray();
            using (var d = new DeflateStream(new MemoryStream(z, 2, z.Length - 2), CompressionMode.Decompress))
            {
                int got = 0, r;
                while (got < raw.Length && (r = d.Read(raw, got, raw.Length - got)) > 0) got += r;
                if (got < raw.Length) return null;
            }
            var outp = new byte[w * h * 4];
            var prev = new byte[stride];
            var line = new byte[stride];
            for (int y = 0; y < h; y++)
            {
                int f = raw[y * (stride + 1)];
                Array.Copy(raw, y * (stride + 1) + 1, line, 0, stride);
                for (int i = 0; i < stride; i++)
                {
                    int a = i >= bpp ? line[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    switch (f)
                    {
                        case 1: line[i] = (byte)(line[i] + a); break;
                        case 2: line[i] = (byte)(line[i] + b); break;
                        case 3: line[i] = (byte)(line[i] + (a + b) / 2); break;
                        case 4:
                            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                            line[i] = (byte)(line[i] + (pa <= pb && pa <= pc ? a : pb <= pc ? b : c));
                            break;
                    }
                }
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 4;
                    outp[o] = line[x * bpp]; outp[o + 1] = line[x * bpp + 1]; outp[o + 2] = line[x * bpp + 2];
                    outp[o + 3] = bpp == 4 ? line[x * bpp + 3] : (byte)255;
                }
                var t = prev; prev = line; line = t;
            }
            return outp;
        }

        /// <summary>[filtered]: per row one filter byte (0) followed by [w] gray bytes.</summary>
        public static byte[] Gray8(int w, int h, byte[] filtered) => Write(w, h, 0, filtered, CompressionLevel.Optimal);

        /// <summary>[filtered]: per row one filter byte (0) followed by [w] × R, G, B, A (straight alpha).</summary>
        public static byte[] Rgba8(int w, int h, byte[] filtered) => Write(w, h, 6, filtered, CompressionLevel.Optimal);

        /// <summary>The same with each row's own filter byte (0–4) and deflate at [level] (a photo: Sub and Fastest).</summary>
        public static byte[] Rgba8(int w, int h, byte[] filtered, CompressionLevel level) => Write(w, h, 6, filtered, level);

        static byte[] Write(int w, int h, byte colourType, byte[] filtered, CompressionLevel level)
        {
            using (var outp = new MemoryStream())
            {
                outp.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 }, 0, 8);
                var ihdr = new byte[13];
                BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h);
                ihdr[8] = 8; ihdr[9] = colourType; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
                Chunk(outp, "IHDR", ihdr);
                using (var z = new MemoryStream())
                {
                    z.WriteByte(0x78); z.WriteByte(0x9C);
                    using (var d = new DeflateStream(z, level, leaveOpen: true)) d.Write(filtered, 0, filtered.Length);
                    var ad = new byte[4];
                    BE(ad, 0, Adler32(filtered));
                    z.Write(ad, 0, 4);
                    Chunk(outp, "IDAT", z.ToArray());
                }
                Chunk(outp, "IEND", new byte[0]);
                return outp.ToArray();
            }
        }

        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4];
            BE(len, 0, (uint)data.Length);
            s.Write(len, 0, 4);
            var t = Encoding.ASCII.GetBytes(type);
            s.Write(t, 0, 4);
            s.Write(data, 0, data.Length);
            uint c = Crc(Crc(0xFFFFFFFFu, t), data) ^ 0xFFFFFFFFu;
            var cb = new byte[4];
            BE(cb, 0, c);
            s.Write(cb, 0, 4);
        }

        static void BE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        static uint[] table;

        static uint Crc(uint c, byte[] data)
        {
            if (table == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint x = n;
                    for (int k = 0; k < 8; k++) x = (x & 1) != 0 ? 0xEDB88320u ^ (x >> 1) : x >> 1;
                    t[n] = x;
                }
                table = t;
            }
            foreach (var b in data) c = table[(c ^ b) & 0xFF] ^ (c >> 8);
            return c;
        }

        static uint Adler32(byte[] data)
        {
            uint a = 1, b = 0;
            foreach (var x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
            return (b << 16) | a;
        }
    }
}
