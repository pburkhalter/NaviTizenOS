using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Navi.Core.Data;
using static Check;

/// <summary>The image bytes on disk (Android's DiskCacheTest, case by case).</summary>
static class DiskCacheChecks
{
    static string FileOf(string dir, string key)
    {
        using (var sha = SHA1.Create())
            return Path.Combine(dir, string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(key)).Select(b => b.ToString("x2"))));
    }

    static string NewFolder(string name)
    {
        var d = Path.Combine(Check.Dir, name + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(d);
        return d;
    }

    static void Run()
    {
        KeepsBytesByUrl();
        DropsTheLeastRecentlyUsed();
    }

    // keepsBytesByUrl
    static void KeepsBytesByUrl()
    {
        var dir = NewFolder("img");
        var c = new DiskCache(dir, 10_000);
        Eq(null, c.Get("https://x/a.jpg"), "disk cache: nothing yet");
        c.Put("https://x/a.jpg", Enumerable.Repeat((byte)1, 100).ToArray());
        True(Enumerable.Repeat((byte)1, 100).SequenceEqual(c.Get("https://x/a.jpg") ?? new byte[0]), "disk cache: bytes by URL");
        // Names are hashes: no URL (or a token in one) on disk.
        True(File.Exists(FileOf(dir, "https://x/a.jpg")), "disk cache: file named by the hash");
        // Tizen: DALi loads the file itself.
        Eq(FileOf(dir, "https://x/a.jpg"), c.PathOf("https://x/a.jpg"), "disk cache: path of a kept key");
        Eq(null, c.PathOf("https://x/b.jpg"), "disk cache: no path for a missing key");
    }

    // dropsTheLeastRecentlyUsed
    static void DropsTheLeastRecentlyUsed()
    {
        var dir = NewFolder("img");
        var c = new DiskCache(dir, 1000);
        var keys = new[] { "u0", "u1", "u2" };
        for (int i = 0; i < keys.Length; i++)
        {
            c.Put(keys[i], new byte[300]);
            File.SetLastWriteTimeUtc(FileOf(dir, keys[i]), DateTimeOffset.FromUnixTimeMilliseconds(1_000_000L + i * 1000).UtcDateTime);
        }
        // Used now: the newest.
        True(c.Get("u0") != null, "disk cache: u0 kept");
        // 4 × 300 > 1000: down to ≤ 750, the least recently used first (u1, u2).
        c.Put("u3", new byte[300]);
        True(new DirectoryInfo(dir).GetFiles().Sum(f => f.Length) <= 750, "disk cache: trimmed to 3/4");
        Eq(null, c.Get("u1"), "disk cache: u1 dropped");
        Eq(null, c.Get("u2"), "disk cache: u2 dropped");
        True(c.Get("u0") != null, "disk cache: u0 still there");
        True(c.Get("u3") != null, "disk cache: u3 still there");
    }
}
