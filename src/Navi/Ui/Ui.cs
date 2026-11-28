using System;
using System.Collections.Concurrent;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// Small helpers: resource paths, the UI thread's posts, ticks and guards, absolute placement in the 1920×1080 UI plane; Android's screen metrics (the
    /// UI plane is 960×540 dp at density 2 on both platforms, so dp × 2 = px and sp × 2 = PixelSize).
    /// </summary>
    static class Ui
    {
        public const int W = 1920, H = 1080, Edge = 144, Gap = 40;
        /// <summary>Android's density on the box (and this plane): px per dp.</summary>
        public const float Density = 2f;
        public static int ScreenW => W;
        public static int ScreenH => H;

        public static string Res(string path) => NUIApplication.Current.DirectoryInfo.Resource + path;

        public static ImageView Image(string res, int w, int h)
        {
            var v = new ImageView(Res(res))
            {
                Size2D = new Size2D(w, h),
                ParentOrigin = ParentOrigin.TopLeft,
                PivotPoint = PivotPoint.TopLeft,
                PositionUsesPivotPoint = true,
            };
            return v;
        }

        /// <summary>Text width as laid out (TextLabel natural size).</summary>
        public static float NaturalWidth(TextLabel t)
        {
            try { return t.NaturalSize2D.Width; } catch { return t.Text.Length * t.PixelSize * 0.55f; }
        }

        public static float Clamp(float v, float lo, float hi) => Math.Max(lo, Math.Min(hi, v));

        static readonly ConcurrentQueue<Action> posted = new ConcurrentQueue<Action>();
        static System.Threading.SynchronizationContext uiContext;

        /// <summary>Uses Tizen's UI synchronisation context when NUI provides one; otherwise a light timer pumps.</summary>
        public static void InitDispatcher()
        {
            uiContext = System.Threading.SynchronizationContext.Current;
            Diag.Note("dispatcher: " + (uiContext?.GetType().Name ?? "timer"));
        }

        public static bool NeedsPump => uiContext == null;

        /// <summary>Runs [a] on the UI thread (from background tasks: network results, the local server).</summary>
        public static void Post(Action a)
        {
            if (uiContext != null) uiContext.Post(_ => Run(a), null);
            else posted.Enqueue(a);
        }

        public static void Pump()
        {
            var until = Environment.TickCount + 8; // a time budget per tick
            while (posted.TryDequeue(out var a)) { Run(a); if (Environment.TickCount > until) break; }
        }

        /// <summary>
        /// A NUI timer's tick under the UI thread's guard (<see cref="UiGuard"/>: over 16 ms it is counted as [origin]):
        /// `timer.Tick += Ui.Tick("toast", () => …)`. An exception leaving a native callback ends the app on the TV, so it
        /// is caught and noted (<see cref="Fail"/>); the timer then stops, or with [keepOnError] runs on (a queue whose
        /// failed item is gone already, a loop whose own state decides).
        /// </summary>
        public static EventHandlerWithReturnType<object, Timer.TickEventArgs, bool> Tick(string origin, Func<bool> tick, bool keepOnError = false) => (s, e) =>
        {
            long t0 = UiGuard.Start();
            bool more;
            try { more = tick(); }
            catch (Exception x) { Fail(origin, x); more = keepOnError; }
            UiGuard.Done(t0, origin);
            return more;
        };

        /// <summary>The same, counted under the method [origin] names (a row's bind, <see cref="UiGuard.Name"/>).</summary>
        public static EventHandlerWithReturnType<object, Timer.TickEventArgs, bool> Tick(Delegate origin, Func<bool> tick, bool keepOnError = false) => (s, e) =>
        {
            long t0 = UiGuard.Start();
            bool more;
            try { more = tick(); }
            catch (Exception x) { Fail(UiGuard.Name(origin), x); more = keepOnError; }
            UiGuard.Done(t0, origin);
            return more;
        };

        /// <summary>
        /// Runs a native callback's work ([a]: a key, an animation's end, a picture that is ready, a pointer event) under the
        /// guard: an exception is noted, never left to DALi (it would end the app).
        /// </summary>
        public static void Safe(string origin, Action a)
        {
            try { a(); }
            catch (Exception e) { Fail(origin, e); }
        }

        /// <summary>
        /// A callback failed: noted in /diag as `ui &lt;origin&gt;: …` (the first three of each origin, then every thousandth:
        /// a frame loop that throws must not flood the notes, <see cref="UiGuard.Failed"/>).
        /// </summary>
        public static void Fail(string origin, Exception e)
        {
            int n = UiGuard.Failed(origin);
            if (UiGuard.Noted(n)) Diag.Note("ui " + origin + ": " + e.GetType().Name + " " + e.Message + (n > 1 ? " (" + n + "×)" : ""));
#if PREVIEW
            Diag.Log(e.ToString()); // the preview's log has room for where it came from
#endif
        }

        static readonly System.Collections.Generic.Queue<Func<bool>> later = new System.Collections.Generic.Queue<Func<bool>>();
        static Timer laterTimer;
        static int laterWaits;
        static bool laterPaused;

        /// <summary>True while the fairy only hovers (or is away): background UI work runs then.</summary>
        public static Func<bool> Calm = () => true;

        /// <summary>
        /// Queues UI work that may wait (building prefetched rows): [step] runs once per tick while it returns true, one
        /// step per 40 ms tick and only when <see cref="Calm"/> (at most ~1.2 s of waiting), so it never lands in the
        /// fairy's fast frames. UI thread only.
        /// </summary>
        public static void Later(Func<bool> step)
        {
            later.Enqueue(step);
            if (laterTimer == null)
            {
                laterTimer = new Timer(40);
                laterTimer.Tick += Tick("later", LaterTick, keepOnError: true);
            }
            if (later.Count == 1 && !laterPaused) laterTimer.Start();
        }

        /// <summary>
        /// Navi went behind another app ([paused]) or came back: the steps wait meanwhile (a dispose pass or a bind must not
        /// compete with the app that starts; review 2026-11-28) and go on in calm frames once Navi is in front.
        /// </summary>
        public static void PauseLater(bool paused)
        {
            laterPaused = paused;
            if (laterTimer == null) return;
            if (paused) laterTimer.Stop();
            else if (later.Count > 0 && !laterTimer.IsRunning()) laterTimer.Start();
        }

        static bool LaterTick()
        {
            if (later.Count == 0 || laterPaused) return false;
            if (!Calm() && ++laterWaits < 30) return true;
            laterWaits = 0;
            var step = later.Peek();
            long t0 = UiGuard.Start();
            bool more;
            try { more = step(); }
            catch (Exception e) { Diag.Note("later: " + e.GetType().Name + " " + e.Message); more = false; }
            if (!more) later.Dequeue();
            UiGuard.Done(t0, step);
            return later.Count > 0;
        }

        static void Run(Action a)
        {
            long t0 = UiGuard.Start();
            try { a(); }
            catch (Exception e) { Fail(UiGuard.Name(a), e); }
            UiGuard.Done(t0, a);
        }

        /// <summary>Disposes a view and everything below it (View.Dispose alone only unparents the children).</summary>
        public static void DisposeTree(View v)
        {
            while (v.ChildCount > 0)
            {
                var c = v.GetChildAt(0);
                v.Remove(c);
                DisposeTree(c);
            }
            v.Dispose();
        }

        /// <summary>
        /// Top-left of a view on screen from positions only, ignoring scale (all views use ParentOrigin TopLeft). A view
        /// with PositionUsesPivotPoint false is placed by its top-left corner (the pages' components, like Android's
        /// layout), the others by their pivot point. Android's layoutPos: the resting place, so targets do not jump while a
        /// card scales on focus.
        /// </summary>
        public static (float x, float y) TopLeft(View v)
        {
            float x = 0, y = 0;
            for (var a = v; a != null; a = a.GetParent() as View)
            {
                x += a.PositionX;
                y += a.PositionY;
                if (a.PositionUsesPivotPoint)
                {
                    x -= a.PivotPoint.X * a.SizeWidth;
                    y -= a.PivotPoint.Y * a.SizeHeight;
                }
            }
            return (x, y);
        }

        /// <summary>
        /// What a focused item shows, for the API's state (Android: the focused view's contentDescription): the view's Name
        /// where an item keeps its description there (the pages' items, the guide's block, the live cards'
        /// controls), else its first shown text.
        /// </summary>
        public static string Description(View v) => v == null ? "" : !string.IsNullOrEmpty(v.Name) ? v.Name : FirstText(v);

        /// <summary>[v]'s description set from data that may come without a key: the API's state follows at once while [v] has the focus.</summary>
        public static void Describe(View v, string text)
        {
            if (v.Name == text) return;
            v.Name = text;
            App.Live?.DescriptionChanged(v);
        }

        /// <summary>The first shown text in [v] or below it, depth first ("" for none).</summary>
        public static string FirstText(View v)
        {
            if (v == null || !v.Visibility) return "";
            if (v is TextLabel t && !string.IsNullOrWhiteSpace(t.Text)) return t.Text.Trim();
            for (uint i = 0; i < v.ChildCount; i++)
            {
                var s = FirstText(v.GetChildAt(i));
                if (s.Length > 0) return s;
            }
            return "";
        }

        /// <summary>Whether [v] and all its parents are shown (Android's visibleChain).</summary>
        public static bool VisibleChain(View v)
        {
            for (var a = v; a != null; a = a.GetParent() as View) if (!a.Visibility) return false;
            return true;
        }

        /// <summary>
        /// A view placed by its top-left corner (the pages' components): ParentOrigin TopLeft, PositionUsesPivotPoint
        /// false, so its Position is the top-left like Android's layout, while scale turns around its centre.
        /// </summary>
        public static void TopLeftPlaced(View v)
        {
            v.ParentOrigin = ParentOrigin.TopLeft;
            v.PivotPoint = PivotPoint.Center;
            v.PositionUsesPivotPoint = false;
        }

        /// <summary>An image (resource or URL) decoded at display size, with rounded corners from an alpha mask.</summary>
        /// <summary>[fill]: scaled to fill w×h and cropped (keeps the aspect: backdrops and stills); else shrunk to fit.</summary>
        public static ImageView Picture(string url, int w, int h, string mask, bool fill = false)
        {
            var v = new ImageView
            {
                Size2D = new Size2D(w, h),
                ParentOrigin = ParentOrigin.TopLeft,
                PivotPoint = PivotPoint.TopLeft,
                PositionUsesPivotPoint = true,
            };
            SetPicture(v, url, w, h, mask, fill);
            return v;
        }

        public static void SetPicture(ImageView v, string url, int w, int h, string mask, bool fill = false)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (url.StartsWith("http"))
            {
                // Remote pictures come from the app's own cache (downloaded on a background thread), never through DALi.
                var local = ImageCache.Cached(url, w, h);
                if (local == null) { ImageCache.Get(url, w, h, f => { if (v.HasBody()) SetPicture(v, f, w, h, mask, fill); }); return; }
                url = local;
            }
            if (!url.StartsWith("http") && !url.StartsWith("/")) url = Res(url);
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(url));
            map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(w));
            map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(h));
            if (fill) map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
            if (mask != null)
            {
                map.Add(ImageVisualProperty.AlphaMaskURL, new PropertyValue(Res("images/" + mask + ".png")));
                // DALi masks the decoded picture on the CPU and by default crops it to the mask's own pixel size: the
                // masks are smaller than the pictures (mask_hero is a quarter), so they are scaled to the picture instead.
                map.Add(ImageVisualProperty.CropToMask, new PropertyValue(false));
            }
            v.Image = map;
        }

        /// <summary>An icon's res file by name (asked of the disk once per name: views are made with icons all the time).</summary>
        public static string Icon(string name)
        {
            lock (icons)
            {
                if (icons.TryGetValue(name ?? "", out var known)) return known;
                var f = "images/icon_" + name + ".png";
                return icons[name ?? ""] = System.IO.File.Exists(Res(f)) ? f : "images/icon_auto_awesome.png";
            }
        }

        static readonly System.Collections.Generic.Dictionary<string, string> icons = new System.Collections.Generic.Dictionary<string, string>();
    }

    /// <summary>Android's units: dp and sp × 2 on the 1920×1080 plane (Kotlin's `16.dp`, `16f.dp` → `16.Dp()`, `16f.Dp()`).</summary>
    static class Units
    {
        public static int Dp(this int v) => (int)(v * Ui.Density + 0.5f);
        public static float Dp(this float v) => v * Ui.Density;
        /// <summary>A text size in sp as TextLabel.PixelSize (the box's scaled density is its density).</summary>
        public static float Sp(this float v) => v * Ui.Density;
    }
}
