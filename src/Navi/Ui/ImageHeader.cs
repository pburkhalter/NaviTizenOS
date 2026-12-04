using System;
using System.IO;

namespace Navi
{
    /// <summary>
    /// A picture's pixel size from its file header (PNG's IHDR, JPEG's frame header), so a logo can be fitted into its box
    /// keeping its aspect without decoding it; (0, 0) when the file is neither or cannot be read. A few bytes per logo.
    /// </summary>
    static class ImageHeader
    {
        /// <summary>Sizes read before (ImageCache reads a logo's on its worker, so the UI thread finds it here).</summary>
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int w, int h)> known =
            new System.Collections.Concurrent.ConcurrentDictionary<string, (int w, int h)>();

        /// <summary>The size read before, or (0, 0): no disk (the UI thread).</summary>
        public static (int w, int h) Cached(string file) => known.TryGetValue(file, out var s) ? s : (0, 0);

        public static (int w, int h) Size(string file)
        {
            if (known.TryGetValue(file, out var s)) return s;
            s = Read(file);
            if (s.w > 0) known[file] = s;
            return s;
        }

        static (int w, int h) Read(string file)
        {
            try
            {
                using (var f = File.OpenRead(file))
                {
                    var b = new byte[Math.Min(64 * 1024, (int)Math.Min(f.Length, int.MaxValue))];
                    int n = f.Read(b, 0, b.Length);
                    if (n >= 24 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G')
                        return (Be32(b, 16), Be32(b, 20));
                    if (n >= 4 && b[0] == 0xFF && b[1] == 0xD8)
                    {
                        int i = 2;
                        while (i + 9 < n && b[i] == 0xFF)
                        {
                            int marker = b[i + 1], len = (b[i + 2] << 8) | b[i + 3];
                            // SOF0…SOF15 but DHT (C4), JPG (C8) and DAC (CC): height, then width.
                            if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                                return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                            i += 2 + len;
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return (0, 0);
        }

        static int Be32(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
    }
}
