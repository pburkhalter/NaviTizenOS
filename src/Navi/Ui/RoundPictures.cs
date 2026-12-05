using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Navi
{
    /// <summary>
    /// A picture with its rounded corners baked in, at exactly its display size (perf round 2026-12-05, the owner: „es lagt
    /// zum Teil deutlich wenn content cover geladen werden“; docs/research/design-on-nui.md named it as the fallback of
    /// DALi's alpha masks): on a worker the local file (ImageCache's display file, a res picture, an own weather picture) is
    /// decoded small (JPEG 1/2–1/8 like ImageCache's shrink), cropped to w × h at its side (alignX), scaled box-then-linear
    /// like DALi, its corners made transparent and written as a PNG into the cache folder (Navi.Core's
    /// <see cref="Navi.Core.Theming.RoundedPicture"/>, checked in CoreCheck). DALi then only decodes a small
    /// PNG of exactly the view's size: no alpha mask (whose application, mask texture and scaling DALi does per picture,
    /// in the event thread on older DALi), no resampling, a texture of the view's size. A picture that cannot be baked (a
    /// huge PNG, a decoder failure) answers null and <see cref="Kit.RoundImage"/> falls back to DALi's mask.
    ///
    /// Threads: the UI thread asks memory only (<see cref="Known"/>) and posts nothing but the answer; two own threads below
    /// normal priority bake, newest wish first, a cancelled wish (a recycled cell shows another item now) is skipped.
    /// Files: named by the source's path, length and time and the shape; at most <see cref="MaxFiles"/> (the oldest go).
    /// Config `debug.pictureMask` true keeps DALi's mask instead (after a restart; the device check compares both).
    /// </summary>
    static class RoundPictures
    {
        /// <summary>Bumped when the drawing changes (the files stay in the cache folder across starts).</summary>
        const int Version = 1;
        const int MaxFiles = 500, Threads = 2;
        /// <summary>A PNG source larger than this many pixels is left to DALi (its whole decode would be too large here).</summary>
        const long MaxPngPixels = 4L * 1024 * 1024;

        /// <summary>Whether pictures are baked here (false: DALi's alpha mask, config `debug.pictureMask`).</summary>
        public static bool On { get; private set; } = true;

        /// <summary>Reads the switch from [dataDir]'s config.json (App.Start, on a worker).</summary>
        public static void Init(string dataDir)
        {
            var mask = Navi.Core.Config.PeekPictureMask(dataDir);
            On = mask != true;
            Diag.Note("pictures: " + (On ? "corners baked" : "DALi's alpha mask") + (mask == null ? " (default)" : " (debug.pictureMask)"));
        }

        /// <summary>A wish not baked yet; <see cref="Cancel"/> drops it. UI thread.</summary>
        public sealed class Request
        {
            internal readonly string Key;
            internal Action<string> Done;
            internal volatile bool Cancelled;
            internal Request(string key, Action<string> done) { Key = key; Done = done; }
            public void Cancel() { Cancelled = true; Done = null; }
        }

        sealed class Job
        {
            public string Key, Source;
            public int W, H;
            public float Radius, Align;
            public readonly List<Request> Waiters = new List<Request>(1);
            /// <summary>Someone still waits for it (lock <see cref="Waiters"/>).</summary>
            public bool Wanted => Waiters.Any(r => !r.Cancelled);
        }

        /// <summary>The baked file of a key known in this run (any thread; a trimmed file goes from it).</summary>
        static readonly ConcurrentDictionary<string, string> ready = new ConcurrentDictionary<string, string>();
        /// <summary>UI thread: the bakes under way by key.</summary>
        static readonly Dictionary<string, Job> pending = new Dictionary<string, Job>();
        static readonly LinkedList<Job> queue = new LinkedList<Job>();
        static readonly SemaphoreSlim queued = new SemaphoreSlim(0);
        static int threads;
        static string dir;
        public static int Baked, Failed;

        static string Dir
        {
            get
            {
                if (dir != null) return dir;
                var d = Path.Combine(Tizen.Applications.Application.Current.DirectoryInfo.Cache, "round");
                Directory.CreateDirectory(d);
                return dir = d;
            }
        }

        static string R(float v) => ((int)Math.Round(v * 10)).ToString();

        static string Key(string file, int w, int h, float radius, float align) => file + "|" + w + "x" + h + "|" + R(radius) + "|" + R(align);

        /// <summary>The baked file for these, when this run knows it (memory only). Any thread.</summary>
        public static string Known(string file, int w, int h, float radius, float align) =>
            ready.TryGetValue(Key(file, w, h, radius, align), out var f) ? f : null;

        /// <summary>
        /// [file] at [w] × [h] with corners [radius], a wider picture keeping its side [align]: [done] gets the baked PNG on
        /// the UI thread (null: it cannot be baked; DALi's mask then), at once when known (the request is then null). UI thread.
        /// </summary>
        public static Request Get(string file, int w, int h, float radius, float align, Action<string> done)
        {
            var key = Key(file, w, h, radius, align);
            if (ready.TryGetValue(key, out var known)) { done(known); return null; }
            var r = new Request(key, done);
            if (pending.TryGetValue(key, out var job)) { lock (job.Waiters) job.Waiters.Add(r); return r; }
            job = new Job { Key = key, Source = file, W = w, H = h, Radius = radius, Align = align };
            job.Waiters.Add(r);
            pending[key] = job;
            lock (queue) queue.AddFirst(job);
            queued.Release();
            if (Interlocked.Increment(ref threads) <= Threads)
                new Thread(Work) { IsBackground = true, Name = "navi-round", Priority = ThreadPriority.BelowNormal }.Start();
            else Interlocked.Decrement(ref threads);
            return r;
        }

        static void Work()
        {
            while (true)
            {
                queued.Wait();
                Job job;
                lock (queue)
                {
                    if (queue.Count == 0) continue;
                    job = queue.First.Value;
                    queue.RemoveFirst();
                }
                string file = null;
                bool skipped = false;
                // Waiters change on the UI thread; a stale read only bakes one picture too many or answers it a moment later.
                bool wanted;
                lock (job.Waiters) wanted = job.Wanted;
                if (!wanted) skipped = true;
                else
                {
                    try { file = Bake(job); }
                    catch (Exception e) { Failed++; Diag.Note("round: " + e.GetBaseException().Message); }
                    if (file != null) ready[job.Key] = file;
                }
                Ui.Post(() => Answer(job, file, skipped));
            }
        }

        /// <summary>The bake of [job] is done (or skipped: nobody wanted it). UI thread.</summary>
        static void Answer(Job job, string file, bool skipped)
        {
            if (pending.TryGetValue(job.Key, out var p) && p == job) pending.Remove(job.Key);
            List<Request> waiters;
            lock (job.Waiters) { waiters = job.Waiters.ToList(); job.Waiters.Clear(); }
            if (skipped)
            {
                // Someone asked again meanwhile: baked after all.
                var again = waiters.Where(r => !r.Cancelled).ToList();
                foreach (var r in again) { var d = r.Done; if (d != null) Get(job.Source, job.W, job.H, job.Radius, job.Align, d); }
                return;
            }
            // Each view's picture in the hand-out's budget (a burst of bakes spreads over frames).
            foreach (var r in waiters)
                Pictures.HandOut(() =>
                {
                    var d = r.Done;
                    if (r.Cancelled || d == null) return;
                    long t0 = Navi.Core.Util.UiGuard.Start();
                    d(file);
                    Navi.Core.Util.UiGuard.Done(t0, "picture RoundImage.ShowBaked");
                });
        }

        // ---- the bake (worker) -------------------------------------------------------------------------------------------

        static string Bake(Job job)
        {
            var src = job.Source;
            var info = new FileInfo(src);
            if (!info.Exists || job.W <= 0 || job.H <= 0) return null;
            string name;
            using (var sha = SHA1.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(src + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                name = $"{sb}_{job.W}x{job.H}_{R(job.Radius)}_{R(job.Align)}_v{Version}.png";
            }
            var path = Path.Combine(Dir, name);
            if (File.Exists(path))
            {
                Touch(path);
                LocalServer.Files[Path.GetFullPath(path)] = true; // tools/shot.py draws it from the developer server
                return path;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var bytes = File.ReadAllBytes(src);
            var (iw, ih) = Size(bytes);
            if (iw <= 0 || ih <= 0) return null;
            bool jpeg = bytes[0] == 0xFF;
            if (!jpeg && (long)iw * ih > MaxPngPixels) return null;
            // The cover scale: the picture fills w × h (its middle, or its side for a wider one).
            double s = Math.Max((double)job.W / iw, (double)job.H / ih);
            var scale = Tizen.Multimedia.Util.JpegDownscale.None;
            int k = 1;
            if (jpeg)
            {
                // The largest of 1/2, 1/4, 1/8 that still leaves at least the display size.
                while (k < 8 && s * k * 2 <= 1.0) k *= 2;
                scale = k == 8 ? Tizen.Multimedia.Util.JpegDownscale.OneEighth : k == 4 ? Tizen.Multimedia.Util.JpegDownscale.OneFourth
                    : k == 2 ? Tizen.Multimedia.Util.JpegDownscale.OneHalf : Tizen.Multimedia.Util.JpegDownscale.None;
            }
            Tizen.Multimedia.Util.BitmapFrame frame;
            using (var dec = jpeg ? (Tizen.Multimedia.Util.ImageDecoder)new Tizen.Multimedia.Util.JpegDecoder { Downscale = scale } : new Tizen.Multimedia.Util.PngDecoder())
            {
                dec.SetColorSpace(Tizen.Multimedia.ColorSpace.Rgba8888);
                frame = dec.DecodeAsync(bytes).Result.FirstOrDefault();
            }
            bytes = null;
            if (frame == null) return null;
            long decoded = sw.ElapsedMilliseconds;
            var png = Navi.Core.Theming.RoundedPicture.Draw(frame.Buffer, frame.Size.Width, frame.Size.Height, job.W, job.H, job.Radius, job.Align);
            var tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
            File.WriteAllBytes(tmp, png);
            try { if (File.Exists(path)) File.Delete(tmp); else File.Move(tmp, path); }
            catch (IOException) { try { File.Delete(tmp); } catch (IOException) { } }
            LocalServer.Files[Path.GetFullPath(path)] = true;
            if (Baked++ < 5) Diag.Note($"round: {iw}x{ih} → {job.W}x{job.H} in {sw.ElapsedMilliseconds} ms (decode {decoded}, {png.Length / 1024} KB)");
            if (Baked % 50 == 0) Trim();
            return path;
        }

        /// <summary>A JPEG's or PNG's size from its header, or (0, 0).</summary>
        static (int w, int h) Size(byte[] b)
        {
            if (b.Length > 24 && b[0] == 0x89 && b[1] == (byte)'P')
                return ((b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]);
            return b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8 ? ImageCache.JpegSize(b) : (0, 0);
        }

        static void Touch(string path)
        {
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// <summary>Beyond <see cref="MaxFiles"/> the oldest files go, and this run forgets them. Worker.</summary>
        static void Trim()
        {
            try
            {
                var files = new DirectoryInfo(Dir).GetFiles("*.png");
                if (files.Length <= MaxFiles) return;
                var gone = new HashSet<string>();
                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxFiles))
                {
                    gone.Add(f.FullName);
                    f.Delete();
                }
                foreach (var kv in ready) if (gone.Contains(Path.GetFullPath(kv.Value))) ready.TryRemove(kv.Key, out _);
            }
            catch (Exception e) { Diag.Note("round: trim " + e.Message); }
        }
    }
}
