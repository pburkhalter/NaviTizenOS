using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Navi.Core.Data
{
    /// <summary>
    /// Downloaded image bytes on disk, so a new process does not fetch every poster, logo and backdrop again (Jellyfin's
    /// image URLs carry the picture's tag, so they never change). Files are named by the key's hash (no URL, token or
    /// title on disk), written atomically, and the least recently used ones go when the cache passes [maxBytes]. Worker
    /// threads only (disk I/O). No Tizen classes. Tizen: DALi loads a picture by its path, so <see cref="PathOf"/> hands
    /// out the file itself (DALi finds the format by its first bytes, a name needs no extension).
    /// </summary>
    public sealed class DiskCache
    {
        readonly string dir;
        readonly long maxBytes;
        readonly object gate = new object();
        /// <summary>Bytes on disk; counted on first use.</summary>
        long size = -1;

        /// <summary>A file the cache deleted to stay under its size (its full path; the worker thread that trimmed).</summary>
        public Action<string> Removed;

        public DiskCache(string dir, long maxBytes)
        {
            this.dir = dir;
            this.maxBytes = maxBytes;
        }

        public byte[] Get(string key)
        {
            var f = FileOf(key);
            byte[] bytes;
            try { bytes = File.ReadAllBytes(f); } catch (Exception) { return null; }
            Touch(f);
            return bytes;
        }

        /// <summary>The file that holds [key]'s bytes (marked as used), or null.</summary>
        public string PathOf(string key)
        {
            var f = FileOf(key);
            if (!File.Exists(f)) return null;
            Touch(f);
            return f;
        }

        public void Put(string key, byte[] bytes)
        {
            var f = FileOf(key);
            string tmp = null;
            try
            {
                Directory.CreateDirectory(dir);
                // Its own name: the same picture may arrive twice at once (two sizes of one URL).
                tmp = Path.Combine(dir, Path.GetFileName(f) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
                File.WriteAllBytes(tmp, bytes);
                lock (gate)
                {
                    long old = File.Exists(f) ? new FileInfo(f).Length : 0L;
                    if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
                    tmp = null;
                    if (size < 0) size = Count(); else size += bytes.Length - old;
                    if (size > maxBytes) Trim();
                }
            }
            catch (Exception) { if (tmp != null) try { File.Delete(tmp); } catch (Exception) { } }
        }

        string FileOf(string key) => Path.Combine(dir, Sha1(key));

        /// <summary>Recently used: kept longest.</summary>
        static void Touch(string f)
        {
            try { File.SetLastWriteTimeUtc(f, DateTime.UtcNow); } catch (Exception) { }
        }

        /// <summary>The cache's size; drops what a killed process left half-written.</summary>
        long Count()
        {
            FileInfo[] all;
            try { all = new DirectoryInfo(dir).GetFiles(); } catch (Exception) { return 0L; }
            var old = DateTime.UtcNow.AddSeconds(-60);
            foreach (var t in all.Where(x => x.Name.EndsWith(".tmp") && x.LastWriteTimeUtc < old))
                try { t.Delete(); } catch (Exception) { }
            return all.Where(x => !x.Name.EndsWith(".tmp")).Sum(x => x.Length);
        }

        /// <summary>Down to 3/4 of [maxBytes], oldest use first (so the next pictures do not trim again at once).</summary>
        void Trim()
        {
            FileInfo[] files;
            try { files = new DirectoryInfo(dir).GetFiles().Where(x => !x.Name.EndsWith(".tmp")).OrderBy(x => x.LastWriteTimeUtc).ToArray(); }
            catch (Exception) { return; }
            long total = files.Sum(x => x.Length);
            foreach (var f in files)
            {
                if (total <= maxBytes * 3 / 4) break;
                long n = f.Length;
                try { f.Delete(); total -= n; Removed?.Invoke(f.FullName); } catch (Exception) { }
            }
            size = total;
        }

        static string Sha1(string s)
        {
            using (var sha = SHA1.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder(40);
                foreach (var b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
