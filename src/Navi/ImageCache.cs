using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using Navi.Core.Data;
using Navi.Core.Net;
using Navi.Core.Util;

namespace Navi
{
    /// <summary>
    /// Remote pictures (Jellyfin art, covers, channel logos) for display at a size (Android's Images): fetched on the
    /// app's own two threads, newest request first, so the pictures of the page on screen never wait behind older or
    /// prefetched ones; a request can be cancelled (a fetch nobody waits for is not made). Downloaded bytes are kept on
    /// disk (<see cref="DiskCache"/>, 40 MB, files named by the URL's hash) and DALi decodes the file at the display size.
    /// Tizen's own: a downloaded JPEG at least twice the display size is shrunk with the TV's JPEG decoder (scaled
    /// decode 1/2, 1/4 or 1/8, then re-encoded) — DALi's own loading of 1024² covers stalled the UI thread for up to
    /// 1.1 s at the start, and even local full-size covers cost 30–40 ms each. Names: `asset:&lt;path&gt;` is a picture
    /// in res/, `art:&lt;name&gt;` one the design names (<see cref="Art"/>), a local path is used as it is.
    /// </summary>
    static class ImageCache
    {
        const long DiskBytes = 40L * 1024 * 1024;
        /// <summary>The largest picture downloaded (a 4K backdrop JPEG is ≈ 2 MB); a bigger answer is not kept.</summary>
        const long DownloadBytes = 12L * 1024 * 1024;

        /// <summary>Prefix of a picture shipped in res/, e.g. `asset:sources/ps5_card.jpg` (<see cref="Navi.Core.Data.Images.Asset"/>).</summary>
        public const string Asset = Navi.Core.Data.Images.Asset;
        /// <summary>
        /// Prefix of a picture the design names (`art:lake`, `art:tile/3`: the demo data names its pictures so, it knows
        /// no design; <see cref="Navi.Core.Data.Images.Art"/>); <see cref="Art"/> says which res file that is.
        /// </summary>
        public const string ArtPrefix = Navi.Core.Data.Images.Art;
        /// <summary>After <see cref="ArtPrefix"/>: the i-th picture of the design's card cycle (`art:tile/3`, <see cref="Navi.Core.Data.Images.ArtTile"/>).</summary>
        public const string ArtTile = Navi.Core.Data.Images.ArtTile;
        /// <summary>The res path an `art:` name stands for (set from the design at the first build; any thread), or null.</summary>
        public static volatile Func<string, string> Art = _ => null;

        static readonly HttpClient http = MakeClient();

        static HttpClient MakeClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0"); // a generic client, no device details
            return c;
        }

        static DiskCache disk;
        static readonly object diskGate = new object();

        static DiskCache Disk
        {
            get
            {
                lock (diskGate)
                {
                    if (disk != null) return disk;
                    var cache = Tizen.Applications.Application.Current.DirectoryInfo.Cache;
                    // The cache before 2026-11-26 (url|size files, about 250 kept) goes once.
                    var old = Path.Combine(cache, "images");
                    if (Directory.Exists(old)) System.Threading.Tasks.Task.Run(() => { try { Directory.Delete(old, true); } catch (Exception) { } });
                    disk = new DiskCache(Path.Combine(cache, "img"), DiskBytes);
                    // A file the cache let go is no longer known (the UI thread trusts `ready` without asking the disk).
                    disk.Removed = f =>
                    {
                        foreach (var kv in ready) if (kv.Value == f) ready.TryRemove(kv.Key, out _);
                    };
                    return disk;
                }
            }
        }

        /// <summary>A <see cref="Load"/> that is still waiting; <see cref="Cancel"/> drops it (a recycled cell shows another item now). UI thread.</summary>
        public sealed class Request
        {
            internal readonly string Key;
            internal readonly Action<string> Cb;
            internal Request(string key, Action<string> cb) { Key = key; Cb = cb; }
            public void Cancel() => ImageCache.Cancel(this);
        }

        /// <summary>One fetch and the requests waiting for it; cancelled when none is left (the fetch is skipped).</summary>
        sealed class Job
        {
            public readonly string Url;
            public readonly int W, H;
            public readonly bool Fit;
            public readonly List<Request> Waiters = new List<Request>(2);
            public volatile bool Cancelled;
            public Job(string url, int w, int h, bool fit) { Url = url; W = w; H = h; Fit = fit; }
        }

        /// <summary>UI thread: the fetches under way by key.</summary>
        static readonly Dictionary<string, Job> pending = new Dictionary<string, Job>();
        /// <summary>The display file of a key once a worker made it (any thread).</summary>
        static readonly ConcurrentDictionary<string, string> ready = new ConcurrentDictionary<string, string>();

        // Last in, first out: the newest request (the page on screen) is fetched next. Two own threads.
        static readonly LinkedList<Action> queue = new LinkedList<Action>();
        static readonly SemaphoreSlim queued = new SemaphoreSlim(0);
        static int threads;

        static string Key(string url, int w, int h, bool fit) => url + "|" + w + "|" + h + "|" + (fit ? "fit" : "crop");

        /// <summary>
        /// Loads [url] for display at [w]×[h] px (cropped to fill, or with [fit] inside w×h keeping transparency: logos).
        /// [cb] runs on the UI thread with a local file DALi decodes at that size (null: none); at once when it is known,
        /// then the result is null. The returned request can be cancelled.
        /// </summary>
        public static Request Load(string url, int w, int h, bool fit, Action<string> cb)
        {
            var local = Local(url);
            if (local != null || string.IsNullOrEmpty(url) || !url.StartsWith("http")) { cb(local); return null; }
            var key = Key(url, w, h, fit);
            var known = Known(key);
            if (known != null) { cb(known); return null; }
            var r = new Request(key, cb);
            if (pending.TryGetValue(key, out var job)) { job.Waiters.Add(r); job.Cancelled = false; return r; }
            job = new Job(url, w, h, fit);
            job.Waiters.Add(r);
            pending[key] = job;
            Run(key, job);
            return r;
        }

        /// <summary>A res or local file for [url] (`asset:`, `art:`, a path), or null when it must be fetched. Any thread.</summary>
        public static string LocalFile(string url) => Local(url);

        /// <summary>A res or local file for [url], or null when it must be fetched.</summary>
        static string Local(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (url.StartsWith(Asset)) return Ui.Res(url.Substring(Asset.Length));
            if (url.StartsWith(ArtPrefix)) { var a = Art(url.Substring(ArtPrefix.Length)); return a != null ? Ui.Res(a) : null; }
            if (url.StartsWith("/"))
            {
                LocalServer.Files[Path.GetFullPath(url)] = true; // an own picture (the weather's): tools/shot.py draws it from the developer server
                return url;
            }
            return null;
        }

        /// <summary>
        /// The display file of [key] made this run, or null. Memory only: the UI thread asks it for every picture, and a
        /// file on disk from an earlier run is the worker's to find (<see cref="Work"/>: one stat, a SHA-1 and a touch per
        /// picture were the UI thread's before).
        /// </summary>
        static string Known(string key) => ready.TryGetValue(key, out var f) ? f : null;

        static void Run(string key, Job job)
        {
            lock (queue) queue.AddFirst(() => Work(key, job));
            queued.Release();
            if (Interlocked.Increment(ref threads) <= 2) new Thread(Worker) { IsBackground = true, Name = "navi-img" }.Start();
            else Interlocked.Decrement(ref threads);
        }

        static void Worker()
        {
            while (true)
            {
                queued.Wait();
                Action a;
                lock (queue) { a = queue.First.Value; queue.RemoveFirst(); }
                try { a(); } catch (Exception e) { Diag.Note("image: " + Why(e)); }
            }
        }

        static void Work(string key, Job job)
        {
            if (job.Cancelled)
            {
                // Nobody waits any more: not fetched. Someone who asked meanwhile gets it fetched after all.
                Ui.Post(() =>
                {
                    if (!pending.TryGetValue(key, out var p) || p != job) return;
                    if (job.Waiters.Count == 0) pending.Remove(key); else { job.Cancelled = false; Run(key, job); }
                });
                return;
            }
            string path = null;
            // The display file of an earlier run first (shrunk or proxied for this size), else fetched and made.
            try { path = Disk.PathOf(key) ?? Fetch(key, job.Url, job.W, job.H, job.Fit); }
            catch (Exception e) { Diag.Note("image: " + Why(e)); }
            if (path != null)
            {
                ready[key] = path;
                LocalServer.Files[Path.GetFullPath(path)] = true; // for tools/shot.py
                if (job.Fit) ImageHeader.Size(path); // a logo's size is read here, not by the UI thread that fits it
            }
            Ui.Post(() => Deliver(() =>
            {
                if (pending.TryGetValue(key, out var p) && p == job) pending.Remove(key);
                foreach (var r in job.Waiters.ToList())
                {
                    long t0 = UiGuard.Start();
                    r.Cb(path);
                    // A picture whose binding took long (the TV's /diag named only ImageCache's post: 115 ms).
                    UiGuard.Done(t0, () => "picture " + UiGuard.Name(r.Cb));
                }
            }));
        }

        // ---- handing pictures to their views (UI thread) ----------------------------------------------------------------

        /// <summary>Pictures a frame (20 ms) hands to their views; the rest wait in order (S3: a picture map change costs the frame).</summary>
        const int PicturesPerFrame = 3;
        const uint DeliverMs = 20;
        static readonly long DeliverTicks = System.Diagnostics.Stopwatch.Frequency * DeliverMs / 1000;
        static readonly Queue<Action> deliveries = new Queue<Action>();
        static int deliverLeft = PicturesPerFrame;
        static long deliverRefilled;
        // Kept in a field: a collected NUI timer never fires.
        static Tizen.NUI.Timer deliverTimer;

        /// <summary>
        /// A fetched picture goes to its views now when the frame has room, else on a 20 ms ticker in order: a burst of
        /// answers (a grid's posters from the disk cache, a row's covers) is spread over frames instead of one. UI thread.
        /// </summary>
        static void Deliver(Action a)
        {
            RefillDeliveries();
            if (deliveries.Count == 0 && deliverLeft > 0) { deliverLeft--; Ui.Safe("picture", a); return; }
            deliveries.Enqueue(a);
            if (deliverTimer == null)
            {
                deliverTimer = new Tizen.NUI.Timer(DeliverMs);
                // One view's picture handler that fails must not hold back the others' (each runs under the guard).
                deliverTimer.Tick += Ui.Tick("pictures", () =>
                {
                    RefillDeliveries();
                    while (deliverLeft > 0 && deliveries.Count > 0) { deliverLeft--; Ui.Safe("picture", deliveries.Dequeue()); }
                    return deliveries.Count > 0;
                }, keepOnError: true);
            }
            if (!deliverTimer.IsRunning()) deliverTimer.Start();
        }

        static void RefillDeliveries()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now - deliverRefilled < DeliverTicks) return;
            deliverRefilled = now;
            deliverLeft = PicturesPerFrame;
        }

        static void Cancel(Request r)
        {
            if (!pending.TryGetValue(r.Key, out var job)) return;
            job.Waiters.Remove(r);
            if (job.Waiters.Count == 0) job.Cancelled = true;
        }

        /// <summary>The display file for [url] at w×h: shrunk or the downloaded bytes themselves. Worker thread.</summary>
        static string Fetch(string key, string url, int w, int h, bool fit)
        {
            Services.Ready.Wait();
            byte[] made = null;
            var bytes = Bytes(url);
            if (bytes == null || !Checked(bytes, url)) return null;
            if (!fit)
            {
                var small = Shrink(bytes, w, h);
                if (!ReferenceEquals(small, bytes)) made = small;
            }
            if (made == null) return Disk.PathOf(url);
            if (!Checked(made, url)) return null;
            Disk.Put(key, made);
            return Disk.PathOf(key);
        }

        /// <summary>DALi decodes JPEG and PNG (it finds the format by the first bytes).</summary>
        static bool Checked(byte[] b, string url)
        {
            bool ok = b.Length > 4 && ((b[0] == 0xFF && b[1] == 0xD8) || (b[0] == 0x89 && b[1] == (byte)'P'));
            if (!ok) Diag.Note("image: not a JPEG/PNG from " + new Uri(url).Host);
            return ok;
        }

        /// <summary>The bytes of an http(s) picture: from the disk cache, else downloaded (and kept). Worker thread.</summary>
        static byte[] Bytes(string url)
        {
            var cached = Disk.Get(url);
            if (cached != null) return cached;
            var b = Download(url);
            if (b == null || b.Length == 0) return null;
            if (b.Length > DownloadBytes) throw new IOException("picture too large");
            Disk.Put(url, b);
            return b;
        }

        // ---- the calls of today's pages (they move to Load with their packages) -----------------------------------

        /// <summary>The display file for [url] at w×h when it is ready (either a logo or a picture), else null. UI thread.</summary>
        public static string Cached(string url, int w, int h)
        {
            var local = Local(url);
            if (local != null) return local;
            if (string.IsNullOrEmpty(url)) return null;
            return Known(Key(url, w, h, false)) ?? Known(Key(url, w, h, true));
        }

        /// <summary>Fetches [url] in the background; [onUi] gets the local file on the UI thread (not called on failure).</summary>
        public static void Get(string url, int w, int h, Action<string> onUi, bool logo = false) =>
            Load(url, w, h, logo, f => { if (f != null) onUi(f); });

        // ---- Tizen: shrinking, downloads ---------------------------------------------------------------------------

        /// <summary>
        /// A JPEG at least twice [w]×[h] is decoded at 1/2, 1/4 or 1/8 (libjpeg's scaled decode, cheap) and encoded again
        /// at quality 88; anything else is returned as it is. Worker thread only.
        /// </summary>
        static byte[] Shrink(byte[] data, int w, int h)
        {
            var (iw, ih) = JpegSize(data);
            if (iw <= 0 || w <= 0 || h <= 0) return data;
            int f = Math.Min(iw / w, ih / h);
            var scale = f >= 8 ? Tizen.Multimedia.Util.JpegDownscale.OneEighth : f >= 4 ? Tizen.Multimedia.Util.JpegDownscale.OneFourth
                : f >= 2 ? Tizen.Multimedia.Util.JpegDownscale.OneHalf : Tizen.Multimedia.Util.JpegDownscale.None;
            if (scale == Tizen.Multimedia.Util.JpegDownscale.None) return data;
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var dec = new Tizen.Multimedia.Util.JpegDecoder { Downscale = scale })
                {
                    dec.SetColorSpace(Tizen.Multimedia.ColorSpace.Rgba8888);
                    var frame = dec.DecodeAsync(data).Result.First();
                    using (var enc = new Tizen.Multimedia.Util.JpegEncoder(88))
                    using (var ms = new MemoryStream())
                    {
                        enc.SetColorSpace(Tizen.Multimedia.ColorSpace.Rgba8888);
                        enc.SetResolution(frame.Size);
                        enc.EncodeAsync(frame.Buffer, ms).Wait();
                        if (shrinkNotes++ < 3) Diag.Note($"image: shrunk {iw}x{ih} to {frame.Size.Width}x{frame.Size.Height} in {sw.ElapsedMilliseconds} ms ({data.Length / 1024} → {ms.Length / 1024} KB)");
                        return ms.ToArray();
                    }
                }
            }
            catch (Exception e) { Diag.Note("image: shrink " + e.GetBaseException().Message); return data; }
        }

        static int shrinkNotes;

        static readonly ConcurrentDictionary<string, bool> curlFails = new ConcurrentDictionary<string, bool>();

        /// <summary>
        /// GET through HttpClient; when its TLS handshake fails (the Q60R's libcurl cannot talk to Swisscom's logo server,
        /// which accepts only ECDHE-ECDSA-AES256-GCM-SHA384), once more through .NET's own SslStream. Worker thread.
        /// </summary>
        static byte[] Download(string url)
        {
            var host = new Uri(url).Host;
            if (!curlFails.ContainsKey(host))
            {
                try { return http.GetByteArrayAsync(url).Result; }
                catch (Exception e) when (url.StartsWith("https://") && Why(e).Contains("SSL"))
                {
                    curlFails[host] = true;
                    Diag.Note("image: " + host + ": " + Why(e) + "; using SslStream");
                }
            }
            return SslGet(url);
        }

        /// <summary>The same GET over .NET's own SslStream (<see cref="DirectHttp"/>: normal certificate validation), max 8 MB.</summary>
        static byte[] SslGet(string url)
        {
            var r = DirectHttp.Get(url, Navi.Core.Net.Http.Headers(("User-Agent", "Mozilla/5.0"), ("Accept", "*/*")), timeoutMs: 15_000, maxBytes: 8_000_000)
                .GetAwaiter().GetResult();
            if (r.Code != 200) throw new IOException("HTTP " + r.Code);
            return r.Body;
        }

        /// <summary>The messages of an exception and its inner ones (a TLS failure hides inside "An error occurred while sending the request").</summary>
        public static string Why(Exception e)
        {
            var sb = new StringBuilder();
            for (var x = e; x != null; x = x.InnerException)
            {
                if (x is AggregateException) continue;
                if (sb.Length > 0) sb.Append(" ← ");
                sb.Append(x.Message);
            }
            return sb.ToString();
        }

        /// <summary>Developer check (LocalServer POST /image-test): the direct path (download, shrink) without the cache.</summary>
        public static string Test(string url, int w, int h)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var data = Download(url);
            long got = sw.ElapsedMilliseconds;
            var (iw, ih) = JpegSize(data);
            var small = Shrink(data, w, h);
            var (ow, oh) = JpegSize(small);
            return $"downloaded {data.Length / 1024} KB {iw}x{ih} in {got} ms; shrunk to {ow}x{oh}, {small.Length / 1024} KB in {sw.ElapsedMilliseconds - got} ms";
        }

        /// <summary>Width and height from a JPEG's SOF marker; (0, 0) when it is not a JPEG.</summary>
        internal static (int w, int h) JpegSize(byte[] b)
        {
            if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return (0, 0);
            int i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) { i++; continue; }
                byte m = b[i + 1];
                if (m == 0xD8 || m == 0x01 || (m >= 0xD0 && m <= 0xD7)) { i += 2; continue; }
                int len = (b[i + 2] << 8) | b[i + 3];
                if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                    return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                i += 2 + len;
            }
            return (0, 0);
        }
    }
}
