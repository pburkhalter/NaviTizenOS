using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Navi.Core.Theming;

namespace Navi
{
    /// <summary>
    /// A background baked at runtime from an item's picture (Android's ThemeArt bakes; docs/designs.md): Fokus's colour field
    /// (<see cref="Kind.Field"/>, ThemeArt.field for `img:` and `cover:` keys) and Klar's cover field of Musik
    /// (<see cref="Kind.Cover"/> on the gradient, <see cref="Kind.DarkCover"/> on the dark one: ThemeArt.COVER), baked once
    /// per item, kind, design and mode into the cache folder (<see cref="ColourField"/>: 320 × 180, one texture DALi
    /// stretches over the screen) and handed to the background as a file. The page backgrounds' art is baked at build time
    /// (tools/design_sync.py); only an item's own picture comes here. Shared: a design's kit asks for its kind.
    ///
    /// Threads (CLAUDE.md → Performance; Android 1f2ae65's item bakers): the UI thread only asks memory and posts; a
    /// picture that must be fetched comes through <see cref="ImageCache"/>'s own threads first (the bake never waits in that
    /// queue, nor in any network queue), then the bake runs on this class's two threads below the UI's priority (decode at
    /// JPEG 1/2–1/8, crop, blur, veil, PNG). Newest first: a focus moving through a row leaves only the last few wishes
    /// (<see cref="MaxWaiting"/>), the others are dropped. Budget (Android: 6 MB of baked item backgrounds, at least two):
    /// the files known in memory, least recently used first, at most <see cref="BudgetBytes"/> of decoded texture (≈ 26
    /// fields; the background view keeps five decoded at most), and on disk at most <see cref="MaxFiles"/> (the oldest go).
    /// </summary>
    static class PictureFields
    {
        /// <summary>What is baked of the picture.</summary>
        public enum Kind { Field, Cover, DarkCover }

        /// <summary>Android's budget for baked item backgrounds.</summary>
        const long BudgetBytes = 6L * 1024 * 1024;
        const long FieldBytes = ColourField.OutW * ColourField.OutH * 4L;
        const int MaxFiles = 60, MaxWaiting = 3;
        /// <summary>The fetch size asked of ImageCache for a remote picture (enough for the 80 × 45 field after any crop).</summary>
        const int FetchW = 480, FetchH = 270;
        /// <summary>Bumped when the drawing changes (the files stay in the cache folder across starts).</summary>
        const int Version = 2;
        /// <summary>The smallest decode a kind needs (the field's crop, the cover's square).</summary>
        static (int w, int h) Least(Kind k) => k == Kind.Field ? (ColourField.FieldW, ColourField.FieldH) : (ColourField.CoverPx, ColourField.CoverPx);

        /// <summary>Key → file, least recently used first (UI thread only).</summary>
        static readonly LinkedList<(string key, string file)> known = new LinkedList<(string, string)>();
        static readonly Dictionary<string, LinkedListNode<(string key, string file)>> index = new Dictionary<string, LinkedListNode<(string, string)>>();
        /// <summary>Wishes not baked yet, newest first (the worker's queue), and who waits for each key (UI thread).</summary>
        static readonly LinkedList<(string key, string source, Theme th, Kind kind)> queue = new LinkedList<(string, string, Theme, Kind)>();
        static readonly Dictionary<string, List<Action<string>>> waiting = new Dictionary<string, List<Action<string>>>();
        static readonly SemaphoreSlim queued = new SemaphoreSlim(0);
        /// <summary>The bake threads made so far, at most <see cref="Threads"/> (Android 1f2ae65: two for items' pictures).</summary>
        static int threads;
        const int Threads = 2;
        static string dir;
        public static int Baked, Dropped;

        static string Dir
        {
            get
            {
                if (dir != null) return dir;
                var d = Path.Combine(Tizen.Applications.Application.Current.DirectoryInfo.Cache, "fields");
                Directory.CreateDirectory(d);
                return dir = d;
            }
        }

        /// <summary>The cache key of [url]'s bake of [kind] in [th]'s design and mode.</summary>
        static string Key(Theme th, string url, Kind kind)
        {
            var id = url + "|" + (int)kind + "|" + th.Id + "|" + th.Mode;
            if (keys.TryGetValue(id, out var k)) return k;
            if (keys.Count > 512) keys.Clear();
            return keys[id] = Hash(th, url, kind);
        }

        /// <summary>Keys made before (UI thread): a focus moving along a row asks the same few again and again.</summary>
        static readonly Dictionary<string, string> keys = new Dictionary<string, string>();

        static string Hash(Theme th, string url, Kind kind)
        {
            using (var sha = SHA1.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                var k = kind == Kind.Field ? "" : kind == Kind.Cover ? "_cover" : "_darkcover";
                return $"{sb}{k}_{th.Id}_{(th.Mode.Length > 0 ? th.Mode : "one")}_v{Version}";
            }
        }

        /// <summary>
        /// [url]'s bake of [kind] for [th]: [done] gets the PNG's path on the UI thread, at once when it is known in memory,
        /// else after the bake (null when the picture cannot be had: the page's gradient then). UI thread.
        /// </summary>
        public static void Get(Theme th, string url, Kind kind, Action<string> done)
        {
            var key = Key(th, url, kind);
            if (index.TryGetValue(key, out var node))
            {
                known.Remove(node);
                known.AddLast(node);
                // Used again: newest on disk too (Trim keeps the newest by time, so a file known here is never trimmed), on a worker.
                var used = node.Value.file;
                ThreadPool.QueueUserWorkItem(_ => Touch(used));
                done(used);
                return;
            }
            if (waiting.TryGetValue(key, out var list)) { list.Add(done); return; }
            waiting[key] = new List<Action<string>> { done };
            var local = ImageCache.LocalFile(url);
            if (local != null || !url.StartsWith("http", StringComparison.Ordinal)) { Enqueue(key, local, th, kind); return; }
            // A remote picture: fetched (or found on disk) on ImageCache's threads, then baked on ours. Those threads serve
            // every picture download: only the newest few fetches stay, an older one is cancelled (the focus moved on; a
            // focus run along a row fetched and shrank every passed item before, perf round 2026-12-05).
            ImageCache.Request req = null;
            bool answered = false;
            req = ImageCache.Load(url, FetchW, FetchH, false, f =>
            {
                answered = true;
                for (var n = fetching.First; n != null; n = n.Next) if (n.Value.req == req) { fetching.Remove(n); break; }
                Enqueue(key, f, th, kind);
            });
            if (req == null || answered) return; // known at once: no fetch on its way
            fetching.AddFirst((key, req));
            while (fetching.Count > MaxWaiting)
            {
                var old = fetching.Last.Value;
                fetching.RemoveLast();
                old.req?.Cancel();
                Dropped++;
                Deliver(old.key, null, remember: false);
            }
        }

        /// <summary>Remote pictures on their way for a bake, newest first (UI thread).</summary>
        static readonly LinkedList<(string key, ImageCache.Request req)> fetching = new LinkedList<(string key, ImageCache.Request req)>();

        static void Enqueue(string key, string source, Theme th, Kind kind)
        {
            lock (queue)
            {
                queue.AddFirst((key, source, th, kind));
                // Only the newest few wishes are baked; the older ones' waiters get nothing (the focus has moved on).
                while (queue.Count > MaxWaiting)
                {
                    var old = queue.Last.Value;
                    queue.RemoveLast();
                    Dropped++;
                    Ui.Post(() => Deliver(old.key, null, remember: false));
                }
            }
            queued.Release();
            if (Interlocked.Increment(ref threads) <= Threads)
                new Thread(Work) { IsBackground = true, Name = "navi-field", Priority = ThreadPriority.BelowNormal }.Start();
            else Interlocked.Decrement(ref threads);
        }

        static void Work()
        {
            while (true)
            {
                queued.Wait();
                (string key, string source, Theme th, Kind kind) job;
                lock (queue)
                {
                    if (queue.Count == 0) continue;
                    job = queue.First.Value;
                    queue.RemoveFirst();
                }
                string file = null;
                try { file = Bake(job.key, job.source, job.th, job.kind); }
                catch (Exception e) { Diag.Note("field: " + e.GetBaseException().Message); }
                var f = file;
                Ui.Post(() => Deliver(job.key, f, remember: f != null));
            }
        }

        /// <summary>The bake's file for [key]: from an earlier bake on disk, else baked from [source] (null: none). Worker.</summary>
        static string Bake(string key, string source, Theme th, Kind kind)
        {
            var path = Path.Combine(Dir, key + ".png");
            if (File.Exists(path)) { Touch(path); return path; }
            if (source == null || !File.Exists(source)) return null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var bytes = File.ReadAllBytes(source);
            var frame = Decode(bytes, Least(kind));
            if (frame == null) return null;
            long decoded = sw.ElapsedMilliseconds;
            var png = kind == Kind.Field ? ColourField.Bake(th, frame.Buffer, frame.Size.Width, frame.Size.Height)
                : ColourField.BakeCover(th, frame.Buffer, frame.Size.Width, frame.Size.Height, dark: kind == Kind.DarkCover);
            var tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
            File.WriteAllBytes(tmp, png);
            try { if (File.Exists(path)) File.Delete(tmp); else File.Move(tmp, path); }
            catch (IOException) { try { File.Delete(tmp); } catch (IOException) { } }
            LocalServer.Files[Path.GetFullPath(path)] = true; // tools/shot.py draws it from the developer server
            if (Baked++ < 5) Diag.Note($"field: baked {kind} {frame.Size.Width}x{frame.Size.Height} in {sw.ElapsedMilliseconds} ms (decode {decoded})");
            Trim();
            return path;
        }

        /// <summary>The picture decoded small: a JPEG at 1/2, 1/4 or 1/8 while it stays at least [least]; a PNG whole.</summary>
        static Tizen.Multimedia.Util.BitmapFrame Decode(byte[] bytes, (int w, int h) least)
        {
            bool jpeg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8;
            bool png = bytes.Length > 3 && bytes[0] == 0x89 && bytes[1] == (byte)'P';
            if (!jpeg && !png) return null;
            Tizen.Multimedia.Util.ImageDecoder dec;
            if (jpeg)
            {
                var (w, h) = JpegSize(bytes);
                int f = w > 0 && h > 0 ? Math.Min(w / least.w, h / least.h) : 1;
                var scale = f >= 8 ? Tizen.Multimedia.Util.JpegDownscale.OneEighth : f >= 4 ? Tizen.Multimedia.Util.JpegDownscale.OneFourth
                    : f >= 2 ? Tizen.Multimedia.Util.JpegDownscale.OneHalf : Tizen.Multimedia.Util.JpegDownscale.None;
                dec = new Tizen.Multimedia.Util.JpegDecoder { Downscale = scale };
            }
            else dec = new Tizen.Multimedia.Util.PngDecoder();
            using (dec)
            {
                dec.SetColorSpace(Tizen.Multimedia.ColorSpace.Rgba8888);
                return dec.DecodeAsync(bytes).Result.FirstOrDefault();
            }
        }

        /// <summary>A JPEG's size from its SOF marker, or (0, 0).</summary>
        static (int w, int h) JpegSize(byte[] b)
        {
            int i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) { i++; continue; }
                byte m = b[i + 1];
                if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                    return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                int len = (b[i + 2] << 8) | b[i + 3];
                i += 2 + len;
            }
            return (0, 0);
        }

        static void Touch(string path)
        {
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// <summary>Beyond <see cref="MaxFiles"/> the oldest files go. Worker.</summary>
        static void Trim()
        {
            try
            {
                var files = new DirectoryInfo(Dir).GetFiles("*.png");
                if (files.Length <= MaxFiles) return;
                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxFiles)) f.Delete();
            }
            catch (Exception e) { Diag.Note("field: trim " + e.Message); }
        }

        /// <summary>The bake of [key] is done: its waiters hear [file]; known in memory within the budget. UI thread.</summary>
        static void Deliver(string key, string file, bool remember)
        {
            if (remember && file != null && !index.ContainsKey(key))
            {
                index[key] = known.AddLast((key, file));
                while (known.Count * FieldBytes > BudgetBytes)
                {
                    index.Remove(known.First.Value.key);
                    known.RemoveFirst();
                }
            }
            if (!waiting.TryGetValue(key, out var list)) return;
            waiting.Remove(key);
            foreach (var d in list) Ui.Safe("field", () => d(file));
        }
    }
}
