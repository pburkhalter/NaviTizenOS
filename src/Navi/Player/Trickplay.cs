using System;
using System.Collections.Generic;
using System.IO;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Player;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Playback
{
    /// <summary>
    /// Pictures above the knob while scrubbing (owner 2026-11-29, G3, draft g3-spulen-vorschau; Android's
    /// player/Trickplay.kt): the library's trickplay tiles (Jellyfin: 10 × 10 pictures of 320 px in one JPEG) are fetched
    /// once each with the stream's headers (a tile needs the login) to a file of their own, and DALi shows the one picture
    /// wanted out of its tile (<see cref="ImageView.PixelArea"/>): moving through a tile changes only that area, no decode.
    /// Tizen: API 5 has no region decoder on the app's side, so the shown tile is DALi's one texture, decoded at most
    /// <see cref="MaxTileWidth"/> wide (a 3200 × 1800 tile: ≈ 9 MB instead of 23); at most two tile files are kept, and
    /// the texture goes when the preview hides. API 5 cannot mask a part of a texture, so the picture's square corners lie
    /// under the light frame (whose radius, <see cref="Radius"/>, is a little smaller than Android's 14 for that). Without
    /// trickplay data nothing shows and the bar works as before. Main thread, except the fetch.
    /// </summary>
    sealed class TrickplayPreview
    {
        /// <summary>The preview's width on the canvas (draft g3: 320).</summary>
        public const float Width = 320f;
        /// <summary>Canvas y of the preview's lower edge before the control bar's lift (draft g3: 856, the time under it).</summary>
        public const float Bottom = 860f;
        /// <summary>A tile is decoded at most this wide (its pictures shown at <see cref="Width"/> from a little less).</summary>
        public const int MaxTileWidth = 2048;
        const long MaxTileBytes = 8L * 1024 * 1024;
        /// <summary>The frame's line, the picture inside it.</summary>
        const float Frame = 3f;
        /// <summary>The frame's corner: its line covers the picture's square corner up to a radius of Frame / (1 − 1/√2).</summary>
        public const float Radius = 10f;

        readonly Style st;
        /// <summary>What the chrome adds: the picture and its frame.</summary>
        public readonly View View;
        readonly ImageView picture, frame;
        Trickplay tp;
        IReadOnlyDictionary<string, string> headers = new Dictionary<string, string>();
        /// <summary>Which source's pictures: a tile of another one is never shown.</summary>
        int gen;
        int shownTile = -1, loadingTile = -1, wantedIndex = -1;
        /// <summary>Fetched tiles: their file and the JPEG's size (the last tile may have fewer rows).</summary>
        readonly Dictionary<int, (string Path, int W, int H)> files = new Dictionary<int, (string, int, int)>();
        readonly HashSet<int> failed = new HashSet<int>();
        /// <summary>The tiles an earlier run left in the cache go before the first fetch (workers, under the lock).</summary>
        static bool cleaned;
        static readonly object cleanGate = new object();

        public TrickplayPreview(Style st)
        {
            this.st = st;
            View = Basics.Placed(new View());
            picture = Basics.Placed(new ImageView());
            frame = Basics.Placed(new ImageView());
            Style.SetPatch(frame, Shapes.Ring(st.Px(Radius), st.Px(Frame)));
            Basics.Tint(frame, st.Light);
            View.Add(picture);
            View.Add(frame);
            View.Hide();
        }

        /// <summary>Previews exist for the stream that plays.</summary>
        public bool Available => tp != null;

        /// <summary>The stream's previews ([t] null: none); the same tiles again keep what was fetched.</summary>
        public void Bind(Trickplay t, IReadOnlyDictionary<string, string> h)
        {
            if (t?.TileUrl == tp?.TileUrl && t?.IntervalMs == tp?.IntervalMs) { tp = t; headers = h ?? headers; return; }
            gen++;
            tp = t;
            headers = h ?? new Dictionary<string, string>();
            shownTile = -1;
            loadingTile = -1;
            wantedIndex = -1;
            failed.Clear();
            DropFiles();
            Hide();
            if (t == null) return;
            float w = st.Px(Width), f = st.Px(Frame);
            float ht = (float)Math.Round(w * (t.Width > 0 && t.Height > 0 ? (float)t.Height / t.Width : 9f / 16f));
            View.Size2D = new Size2D((int)w, (int)ht);
            Basics.Frame(picture, f, f, w - 2 * f, ht - 2 * f);
            Basics.Frame(frame, 0, 0, w, ht);
            View.PositionY = (int)(st.Px(Bottom - ControlBar.Lift) - ht);
        }

        /// <summary>Shows the picture at [posMs] centred over [knobX] (screen px; kept inside the margins).</summary>
        public void Show(long posMs, float knobX)
        {
            var t = tp;
            if (t == null) return;
            float w = st.Px(Width);
            View.PositionX = (int)(Math.Max(st.Px(st.Margin) + w / 2, Math.Min(st.Px(st.Right) - w / 2, knobX)) - w / 2);
            int i = (int)Math.Max(0, Math.Min(t.Count - 1, posMs / t.IntervalMs));
            wantedIndex = i;
            int n = i / (t.Columns * t.Rows);
            if (n == shownTile) { if (Area(t, i)) View.Show(); return; }
            Load(t, n);
        }

        public void Hide()
        {
            wantedIndex = -1;
            if (View.Visibility) View.Hide();
            // The tile's texture goes with the preview (the file stays for the next scrub).
            if (shownTile >= 0) { picture.ResourceUrl = ""; shownTile = -1; }
        }

        /// <summary>
        /// Picture [i] of the shown tile: that cell's area (Android's rect: a cell is the tile's width / columns wide and
        /// the set's height high); false when the tile has no such row (the picture shown stays).
        /// </summary>
        bool Area(Trickplay t, int i)
        {
            if (!files.TryGetValue(shownTile, out var tile) || tile.W <= 0 || tile.H <= 0) return false;
            int local = i % (t.Columns * t.Rows);
            float cw = tile.W / (float)t.Columns, ch = t.Height > 0 ? t.Height : cw * 9f / 16f;
            float y = local / t.Columns * ch;
            if (y + ch > tile.H + 0.5f) return false;
            picture.PixelArea = new RelativeVector4(local % t.Columns * cw / tile.W, y / tile.H, cw / tile.W, ch / tile.H);
            return true;
        }

        /// <summary>Tile [n]: its file when fetched, else fetched once on a worker (the newest wish wins when it comes).</summary>
        void Load(Trickplay t, int n)
        {
            if (files.TryGetValue(n, out var file)) { ShowTile(t, n, file); return; }
            if (loadingTile == n || failed.Contains(n)) return;
            loadingTile = n;
            int g = gen;
            var url = t.Url(n);
            var h = headers;
            var dir = System.IO.Path.Combine(Tizen.Applications.Application.Current.DirectoryInfo.Cache, "trickplay");
            Bg.Io.StartNew(() =>
            {
                (string, int, int)? got = null;
                try
                {
                    lock (cleanGate)
                    {
                        if (!cleaned && Directory.Exists(dir)) foreach (var old in Directory.GetFiles(dir)) TryDelete(old);
                        cleaned = true;
                    }
                    var r = Http.Get(url, new Dictionary<string, string>(h), timeoutMs: 10_000, maxBytes: MaxTileBytes).GetAwaiter().GetResult();
                    var (w, ht) = r.Code == 200 ? ImageCache.JpegSize(r.Body) : (0, 0);
                    if (w > 0 && ht > 0)
                    {
                        Directory.CreateDirectory(dir);
                        var path = System.IO.Path.Combine(dir, g + "-" + n + ".jpg");
                        File.WriteAllBytes(path, r.Body);
                        got = (path, w, ht);
                    }
                    else Diag.Note("trickplay tile " + n + ": " + (r.Code == 200 ? "not a JPEG" : "HTTP " + r.Code));
                }
                catch (Exception e) { Diag.Note("trickplay tile " + n + ": " + e.GetBaseException().Message); }
                Bg.Post(() => Ui.Safe("trickplay", () => Fetched(g, n, got)));
            });
        }

        void Fetched(int g, int n, (string Path, int W, int H)? got)
        {
            if (g != gen) { TryDelete(got?.Path); return; }
            if (loadingTile == n) loadingTile = -1;
            if (got == null) { failed.Add(n); return; }
            files[n] = got.Value;
            // At most two tile files: the newest and the one shown.
            foreach (var k in new List<int>(files.Keys))
                if (files.Count > 2 && k != n && k != shownTile) { TryDelete(files[k].Path); files.Remove(k); }
            var t = tp;
            if (t == null || wantedIndex < 0) return;
            if (wantedIndex / (t.Columns * t.Rows) == n) ShowTile(t, n, got.Value);
        }

        /// <summary>Tile [n] as the picture's texture, at most <see cref="MaxTileWidth"/> wide.</summary>
        void ShowTile(Trickplay t, int n, (string Path, int W, int H) tile)
        {
            float scale = Math.Min(1f, (float)MaxTileWidth / tile.W);
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(tile.Path));
            map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue((int)(tile.W * scale)));
            map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue((int)(tile.H * scale)));
            picture.Image = map;
            shownTile = n;
            if (wantedIndex >= 0 && Area(t, wantedIndex)) View.Show();
        }

        void DropFiles()
        {
            var old = new List<string>();
            foreach (var f in files.Values) old.Add(f.Path);
            files.Clear();
            if (old.Count > 0) Bg.Io.StartNew(() => { foreach (var f in old) TryDelete(f); });
        }

        static void TryDelete(string path)
        {
            if (path == null) return;
            try { File.Delete(path); } catch (Exception) { }
        }
    }
}
