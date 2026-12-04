using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// The full-screen picture behind the pages (Android's ui/BackgroundView.kt with the decoding and cache of
    /// data/Backgrounds.kt). Static between switches; a page switch crossfades the old and the new picture (320 ms): the
    /// new one fades in over the old one, which stays whole underneath until the end. A picture is decoded by DALi once
    /// (the soft page art at 2/3 of the screen) and kept on its own view at opacity 0 (DALi draws nothing then), at most
    /// <see cref="Max"/> of them, so a page switch never decodes again; a crossfade starts once its picture is decoded
    /// (ImageView.ResourceReady). UI thread.
    /// </summary>
    sealed class BackgroundView : View
    {
        /// <summary>Pictures kept decoded (Android: five).</summary>
        public const int Max = 5;
        /// <summary>A page switch's crossfade.</summary>
        const int FadeMs = 320;
        /// <summary>The longest wait for DALi's "decoded" before a crossfade goes ahead anyway (the picture pops in).</summary>
        const uint ReadyWaitMs = 2000;

        sealed class Picture
        {
            public readonly string Key, File;
            public readonly ImageView View;
            /// <summary>A picture over <see cref="View"/> at its opacity (an item's background: two layers), or null.</summary>
            public ImageView Over;
            public ImageCache.Request OverRequest;
            /// <summary>Ready = the picture and its <see cref="Over"/> decoded (or given up on).</summary>
            public bool Ready, BaseReady, OverReady = true;
            public Action Waiting;

            public Picture(string key, string file, ImageView view) { Key = key; File = file; View = view; }
        }

        /// <summary>Least recently used first.</summary>
        readonly List<Picture> cache = new List<Picture>();
        Picture shown, prev;
        // One animation and one timer per purpose, kept in fields (a collected one stops where it is).
        Animation fade;
        readonly Timer half, slow;
        Action halfway;

        public BackgroundView()
        {
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D(Ui.W, Ui.H);
            half = new Timer(FadeMs / 2);
            half.Tick += Ui.Tick("background halfway", () => { var h = halfway; halfway = null; h?.Invoke(); return false; });
            slow = new Timer(ReadyWaitMs);
            slow.Tick += Ui.Tick("background wait", () => { foreach (var p in cache.ToList()) if (!p.Ready) { p.OverReady = true; Loaded(p); } return false; });
        }

        /// <summary>The key shown (or fading in).</summary>
        public string Key => shown?.Key;

        /// <summary>Is [key] on screen (shown or still fading out)?</summary>
        public bool Shows(string key) => shown?.Key == key || prev?.Key == key;

        /// <summary>How many pictures are kept decoded (for the trim note).</summary>
        public int CachedCount => cache.Count;

        /// <summary>Decodes [key] ([file], [art] over it) ahead of its first showing; [done] on the UI thread once it is there.</summary>
        public void Preload(string key, string file, Action done, (string url, float opacity) art = default) => Get(key, file, art, done);

        /// <summary>
        /// Shows [key] ([file], with [art] over it at its opacity: <see cref="DesignKit.BackgroundArt"/>): a crossfade once
        /// it is decoded ([fade]; else at once); [halfway] runs when the new picture is half visible, at once without a fade.
        /// </summary>
        public void Show(string key, string file, bool fade, Action halfway, (string url, float opacity) art = default)
        {
            wanted = key;
            // Only the latest wish shows: a picture decoded after a newer one was asked for does not come in.
            Get(key, file, art, () => { if (wanted == key) Crossfade(Find(key), fade, halfway); });
        }

        /// <summary>The key last asked for (<see cref="Show"/>).</summary>
        string wanted;

        /// <summary>Memory: every picture goes but those in [keep] and those on screen.</summary>
        public void Trim(ICollection<string> keep)
        {
            foreach (var p in cache.ToList()) if (!keep.Contains(p.Key) && p != shown && p != prev) Drop(p);
        }

        Picture Find(string key)
        {
            for (int i = 0; i < cache.Count; i++) if (cache[i].Key == key) return cache[i];
            return null;
        }

        /// <summary>[key]'s picture, made and decoded when it is new (LRU order kept); [ready] once it is decoded.</summary>
        void Get(string key, string file, (string url, float opacity) art, Action ready)
        {
            var p = Find(key);
            if (p == null)
            {
                var v = new ImageView();
                Ui.TopLeftPlaced(v);
                v.Size2D = new Size2D(Ui.W, Ui.H);
                v.Opacity = 0f;
                p = new Picture(key, file, v);
                var pic = p;
                v.ResourceReady += (s, e) => { long t0 = UiGuard.Start(); Ui.Safe("background ready", () => Loaded(pic)); UiGuard.Done(t0, "background ready"); };
                Add(v);
                cache.Add(p);
                // The soft page art (gradients with the art at 24 %) looks the same at 2/3 of the screen and costs less than
                // half the memory.
                int w = Ui.W * 2 / 3, h = Ui.H * 2 / 3;
                v.Image = Map(file, w, h, cover: false);
                if (art.url != null) Over(p, art, w, h);
                if (v.IsResourceReady()) p.BaseReady = true; // a texture DALi had already (signalled before we listened)
                p.Ready = p.BaseReady && p.OverReady;
                Evict(p);
            }
            else
            {
                cache.Remove(p);
                cache.Add(p);
            }
            if (p.Ready) { ready(); return; }
            p.Waiting += ready;
            slow.Stop();
            slow.Start();
        }

        static PropertyMap Map(string file, int w, int h, bool cover)
        {
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(file));
            map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(w));
            map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(h));
            // Cover the screen, centred (Android's "xMidYMid slice" of an item's picture).
            if (cover) map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
            return map;
        }

        /// <summary>
        /// [art]'s picture over [p] at its opacity (ImageCache brings the file; a picture that cannot be had leaves the
        /// gradient alone, like Android's bake): [p] is ready once both are decoded.
        /// </summary>
        void Over(Picture p, (string url, float opacity) art, int w, int h)
        {
            var o = new ImageView();
            Ui.TopLeftPlaced(o);
            o.Size2D = new Size2D(Ui.W, Ui.H);
            o.Opacity = art.opacity;
            p.Over = o;
            p.OverReady = false;
            p.View.Add(o);
            o.ResourceReady += (s, e) => { long t0 = UiGuard.Start(); p.OverReady = true; Ui.Safe("background ready", () => Loaded(p, overlay: true)); UiGuard.Done(t0, "background ready"); };
            p.OverRequest = ImageCache.Load(art.url, w, h, false, f =>
            {
                p.OverRequest = null;
                if (!cache.Contains(p)) return;
                if (f == null) { p.OverReady = true; Loaded(p, overlay: true); return; }
                o.Image = Map(f, w, h, cover: true);
                if (o.IsResourceReady()) { p.OverReady = true; Loaded(p, overlay: true); }
            });
        }

        /// <summary>[p]'s picture (or, [overlay], the one over it) is decoded: ready once both are.</summary>
        void Loaded(Picture p, bool overlay = false)
        {
            if (!overlay) p.BaseReady = true;
            if (p.Ready || !p.BaseReady || !p.OverReady) return;
            p.Ready = true;
            var w = p.Waiting;
            p.Waiting = null;
            w?.Invoke();
        }

        /// <summary>Beyond <see cref="Max"/> the oldest goes.</summary>
        void Evict(Picture added)
        {
            while (cache.Count > Max)
            {
                var victim = cache.FirstOrDefault(p => p != added && p != shown && p != prev);
                if (victim == null) break;
                Drop(victim);
            }
        }

        void Drop(Picture p)
        {
            cache.Remove(p);
            p.Waiting = null;
            p.OverRequest?.Cancel();
            p.OverRequest = null;
            Remove(p.View);
            Ui.DisposeTree(p.View);
        }

        void Crossfade(Picture next, bool fadeIn, Action halfwayCb)
        {
            if (next == null) return; // dropped while it was decoding
            if (next == shown) { halfwayCb?.Invoke(); return; }
            fade?.Stop();
            half.Stop();
            var pending = halfway;
            halfway = null;
            pending?.Invoke(); // an interrupted crossfade's halfway still happens
            // An interrupted crossfade: the picture it brought in stands whole; the one it covered goes.
            if (prev != null && prev != next) prev.View.Opacity = 0f;
            prev = null;
            var old = shown;
            shown = next;
            next.View.RaiseToTop();
            if (old == null || !fadeIn)
            {
                if (old != null) old.View.Opacity = 0f;
                next.View.Opacity = 1f;
                if (old == null && fadeIn)
                {
                    // The very first picture comes in like Android's (220 ms from black).
                    next.View.Opacity = 0f;
                    Animate(next, 220, AlphaFunction.BuiltinFunctions.EaseOut);
                }
                halfwayCb?.Invoke();
                return;
            }
            if (old != null) old.View.Opacity = 1f;
            prev = old;
            next.View.Opacity = 0f;
            halfway = halfwayCb;
            half.Start();
            Animate(next, FadeMs, AlphaFunction.BuiltinFunctions.EaseOut);
        }

        void Animate(Picture next, int ms, AlphaFunction.BuiltinFunctions curve)
        {
            if (fade == null)
            {
                fade = new Animation(ms);
                fade.Finished += (s, e) => Ui.Safe("background faded", () =>
                {
                    // The covered picture stops being drawn (unless it came back meanwhile).
                    if (prev != null && prev != shown) prev.View.Opacity = 0f;
                    prev = null;
                });
            }
            else fade.Clear();
            fade.Duration = ms;
            fade.AnimateTo(next.View, "Opacity", 1f, new AlphaFunction(curve));
            fade.Play();
        }
    }
}
