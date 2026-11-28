using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core.Api;

namespace Navi.Core.Data
{
    /// <summary>
    /// The weather pictures of Start's Zuhause card (owner 2026-11-28: „per default die wetter cards …, aber so machen, dass
    /// man eigene hinterlegen kann“; Android's data/WeatherArt.kt): one per condition by day and by night, 16 ids
    /// `day-&lt;condition&gt;` / `night-&lt;condition&gt;` (<see cref="WeatherConditions.Id"/>). The defaults ship in
    /// res/weather/&lt;id&gt;.jpg (Android's assets/weather, copied by tools/design_sync.py); own ones live in the data
    /// folder's weather/ (uploaded with `PUT /api/v1/weather/&lt;id&gt;` or on the phone page) and replace the default of
    /// their id only. Tizen: each upload has its own name, &lt;id&gt;.&lt;stamp&gt;.jpg, because DALi keeps a picture by its
    /// path (the reason of BackgroundFile's stamped names too); the newest per id counts. The service stores the uploads,
    /// the UI reads which exist on a worker (<see cref="Refresh"/>, <see cref="Watch"/>). No Tizen classes.
    /// </summary>
    public static class WeatherArt
    {
        public const string Folder = "weather";
        /// <summary>The largest upload (the phone page sends 960 × 540 JPEGs of ≈ 100 KB).</summary>
        public const long MaxBytes = 10L * 1024 * 1024;

        /// <summary>Every picture id: the day's eight conditions, then the night's.</summary>
        public static readonly IReadOnlyList<string> Ids =
            WeatherConditions.All.Select(c => Id(c, false)).Concat(WeatherConditions.All.Select(c => Id(c, true))).ToList();

        static readonly HashSet<string> known = new HashSet<string>(Ids);

        public static string Id(WeatherCondition c, bool night) => (night ? "night-" : "day-") + c.Id();

        public static bool IsId(string id) => id != null && known.Contains(id);

        /// <summary>The default picture of [id] (an `asset:` name).</summary>
        public static string Default(string id) => Images.Asset + Folder + "/" + id + ".jpg";

        // ---- own pictures (files: a worker, the service) ------------------------------------------------------------------

        static string DirIn(string dataDir) => Path.Combine(dataDir ?? "", Folder);

        /// <summary>The own pictures in [dataDir] by id (the newest file of each). Reads the folder: never on the UI thread.</summary>
        public static IReadOnlyDictionary<string, string> Own(string dataDir)
        {
            var outp = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(dataDir)) return outp;
            var stamps = new Dictionary<string, long>();
            foreach (var (file, id, stamp) in Files(DirIn(dataDir)))
                if (!stamps.TryGetValue(id, out var s) || stamp > s) { stamps[id] = stamp; outp[id] = file; }
            return outp;
        }

        /// <summary>Every own picture file of the folder: (path, id, stamp); a name of no id is left out.</summary>
        static IEnumerable<(string file, string id, long stamp)> Files(string dir)
        {
            string[] files;
            try { files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.jpg") : new string[0]; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { files = new string[0]; }
            foreach (var f in files)
            {
                var name = Path.GetFileNameWithoutExtension(f);
                int dot = name.LastIndexOf('.');
                long stamp = 0;
                var id = dot > 0 && long.TryParse(name.Substring(dot + 1), out stamp) ? name.Substring(0, dot) : name;
                if (IsId(id)) yield return (f, id, stamp);
            }
        }

        /// <summary>
        /// Takes over [upload] (the request's body on disk; checked: <see cref="IsPicture"/>) as the own picture of [id] in
        /// one step under a new name; the older ones of the id go but the one before (a card may still show it until its next
        /// summary). The service and the checks call it.
        /// </summary>
        public static void Save(string dataDir, string id, string upload)
        {
            if (!IsId(id)) throw new ArgumentException("unknown weather picture " + id);
            var dir = DirIn(dataDir);
            Directory.CreateDirectory(dir);
            var mine = Files(dir).Where(f => f.id == id).OrderByDescending(f => f.stamp).ToList();
            long stamp = Math.Max(mine.Count > 0 ? mine[0].stamp + 1 : 0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            UploadFiles.MoveInto(upload, Path.Combine(dir, id + "." + stamp + ".jpg"));
            foreach (var old in mine.Skip(1)) Delete(old.file);
        }

        /// <summary>Removes the own pictures of [id], or every own picture with null (the defaults again); how many went.</summary>
        public static int Remove(string dataDir, string id = null)
        {
            if (string.IsNullOrEmpty(dataDir)) return 0;
            var files = Files(DirIn(dataDir)).Where(f => id == null || f.id == id).ToList();
            foreach (var f in files) Delete(f.file);
            return files.Select(f => f.id).Distinct().Count();
        }

        static void Delete(string f)
        {
            try { File.Delete(f); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>
        /// The largest side the API takes (Android's MAX_SIDE; owner decision 2026-11-28: the same rule for the person in
        /// both apps). Android scales a picture over 960 × 540 at save; Tizen keeps the file and DALi decodes it at the
        /// card's size (RoundImage's desired size), so a large upload costs no more at display time.
        /// </summary>
        public const int MaxSide = 8000;

        /// <summary>
        /// Why [file] (a JPEG or PNG by its first bytes) is no weather picture of the API's, null when it is one: a side over
        /// <see cref="MaxSide"/> by its header (Android's text), or a header without a size (DALi could not show it either).
        /// </summary>
        public static string SizeProblem(string file)
        {
            var size = PictureSize(file);
            return size is (int w, int h) && w <= MaxSide && h <= MaxSide ? null : "Not a JPEG or PNG picture (at most 10 MB).";
        }

        /// <summary>A JPEG's (its frame header) or PNG's (IHDR) width and height, read from the file's start; null when there is none.</summary>
        public static (int w, int h)? PictureSize(string file)
        {
            byte[] b;
            try
            {
                using (var s = File.OpenRead(file))
                {
                    b = new byte[(int)Math.Min(s.Length, 512 * 1024)];
                    int n = 0, r;
                    while (n < b.Length && (r = s.Read(b, n, b.Length - n)) > 0) n += r;
                    if (n < b.Length) Array.Resize(ref b, n);
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            int Be16(int i) => b[i] << 8 | b[i + 1];
            if (b.Length >= 24 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[12] == 'I' && b[13] == 'H' && b[14] == 'D' && b[15] == 'R')
            {
                long w = (long)b[16] << 24 | (long)b[17] << 16 | (long)b[18] << 8 | b[19];
                long h = (long)b[20] << 24 | (long)b[21] << 16 | (long)b[22] << 8 | b[23];
                return w > 0 && h > 0 && w <= int.MaxValue && h <= int.MaxValue ? ((int)w, (int)h) : ((int, int)?)null;
            }
            if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return null;
            int at = 2;
            while (at + 3 < b.Length)
            {
                if (b[at] != 0xFF) return null;
                int m = b[at + 1];
                if (m == 0xFF) { at++; continue; }                          // fill bytes
                if (m == 0x01 || m >= 0xD0 && m <= 0xD8) { at += 2; continue; } // markers without a length
                if (m == 0xD9 || m == 0xDA) return null;                    // the end or the picture data before a frame header
                int len = Be16(at + 2);
                if (len < 2) return null;
                // SOF0…SOF15 but DHT (C4), JPG (C8) and DAC (CC): precision, height, width.
                if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                {
                    if (at + 8 >= b.Length) return null;
                    int h = Be16(at + 5), w = Be16(at + 7);
                    return w > 0 && h > 0 ? (w, h) : ((int, int)?)null;
                }
                at += 2 + len;
            }
            return null;
        }

        /// <summary>[file] starts like a JPEG (FF D8 FF) or a PNG (89 50 4E 47 0D 0A 1A 0A).</summary>
        public static bool IsPicture(string file)
        {
            var b = new byte[8];
            int n;
            try { using (var s = File.OpenRead(file)) n = s.Read(b, 0, b.Length); }
            catch (IOException) { return false; }
            if (n >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return true;
            return n == 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A;
        }

        /// <summary>
        /// File base names (lower case, without extension) the phone page understands: the ids themselves and the design
        /// packages' German names, `tag-|nacht-` + the condition (`sonnig` and `klar` both mean clear).
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> Aliases = MakeAliases();

        static Dictionary<string, string> MakeAliases()
        {
            var words = new Dictionary<string, WeatherCondition>
            {
                ["sonnig"] = WeatherCondition.Clear, ["klar"] = WeatherCondition.Clear, ["teilbewoelkt"] = WeatherCondition.PartlyCloudy,
                ["bedeckt"] = WeatherCondition.Cloudy, ["nebel"] = WeatherCondition.Fog, ["regen"] = WeatherCondition.Rain,
                ["schneeregen"] = WeatherCondition.Sleet, ["schnee"] = WeatherCondition.Snow, ["gewitter"] = WeatherCondition.Thunder,
            };
            var outp = new Dictionary<string, string>();
            foreach (var (prefix, night) in new[] { ("tag", false), ("nacht", true) })
                foreach (var kv in words) outp[prefix + "-" + kv.Key] = Id(kv.Value, night);
            foreach (var i in Ids) outp[i] = i;
            return outp;
        }

        /// <summary>The <see cref="Aliases"/> id of a file name ("Tag-Sonnig.PNG" → `day-clear`), or null. The phone page's script does the same.</summary>
        public static string Match(string fileName)
        {
            var n = fileName ?? "";
            int dot = n.LastIndexOf('.');
            if (dot >= 0) n = n.Substring(0, dot);
            return Aliases.TryGetValue(n.Trim().ToLowerInvariant(), out var id) ? id : null;
        }

        // ---- what the UI shows (a snapshot, refreshed off the UI thread) --------------------------------------------------

        static volatile IReadOnlyDictionary<string, string> shown = new Dictionary<string, string>();

        /// <summary>The own pictures as last read (<see cref="Refresh"/>): id → file. Any thread.</summary>
        public static IReadOnlyDictionary<string, string> Shown => shown;

        /// <summary>The picture of [id] now: the own file when there is one, else the default.</summary>
        public static string Url(string id) => shown.TryGetValue(id, out var f) ? f : Default(id);

        /// <summary>The own pictures changed (a <see cref="Refresh"/> found others than <see cref="Shown"/>). Main thread.</summary>
        static event Action Changed;

        /// <summary>
        /// While the returned handle is open, [changed] runs on the main thread when own pictures came or went. No folder
        /// polling (perf review 2026-11-28): the service tells the UI after it stored or removed one (MessagePort command
        /// "weather" → <see cref="Refresh"/>), and Start reads the folder once when it shows (uploads while the UI was not
        /// running). Android hears its own saves; here they come from another process.
        /// </summary>
        public static IDisposable Watch(Action changed)
        {
            if (changed == null) return null;
            lock (typeof(WeatherArt)) Changed += changed;
            return new Unwatch(changed);
        }

        sealed class Unwatch : IDisposable
        {
            Action changed;
            public Unwatch(Action changed) { this.changed = changed; }
            public void Dispose()
            {
                lock (typeof(WeatherArt)) { if (changed != null) Changed -= changed; changed = null; }
            }
        }

        /// <summary>
        /// Reads the own pictures of this process's data folder on a worker (the other process — the service — stores the
        /// uploads); [changed] and every <see cref="Watch"/> run on the main thread when they differ from <see cref="Shown"/>,
        /// [done] after every reading.
        /// </summary>
        public static void Refresh(Action changed = null, Action done = null)
        {
            var dir = PluginRegistry.DataDir;
            Bg.Io.StartNew(() =>
            {
                var now = Own(dir);
                var before = shown;
                bool differs = now.Count != before.Count || now.Any(kv => !before.TryGetValue(kv.Key, out var f) || f != kv.Value);
                if (differs) shown = now;
                Action watchers;
                lock (typeof(WeatherArt)) watchers = Changed;
                if (differs && (changed != null || watchers != null) || done != null)
                    Bg.Post(() =>
                    {
                        if (differs) { changed?.Invoke(); watchers?.Invoke(); }
                        done?.Invoke();
                    });
            });
        }
    }
}
