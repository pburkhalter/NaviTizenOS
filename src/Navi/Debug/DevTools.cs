using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// The tools of Einstellungen → System → Entwicklung (Android's debug/DevTools, config <c>debug</c>, off by
    /// default): the performance overlay (<see cref="PerfOverlay"/>). Android's redrawn areas and HWUI's overdraw view
    /// are platform-specific (DALi on API 5 has neither). <see cref="Attach"/> when Navi comes to the front (Android:
    /// onStart), <see cref="Detach"/> when it goes behind another app (onStop); while the setting is off its tool
    /// registers nothing. Also the developer server's <c>GET /perf</c> (tools/measure.py, docs/measure.md). UI thread
    /// (but <see cref="PerfJson"/>).
    /// </summary>
    static class DevTools
    {
        public static void Attach() => PerfOverlay.Attach(Page);

        public static void Detach() => PerfOverlay.Detach();

        /// <summary>The performance plate while it shows (the scene export draws it, so preview shots have it), else null.</summary>
        public static View Plate => PerfOverlay.Plate;

        /// <summary>The shown page's key and views: the player while it shows (Android: its own activity), else the page.</summary>
        static (string key, View root) Page()
        {
            if (Playback.PlayerScreen.Live is Playback.PlayerScreen p) return ("player", p.Root);
            var s = App.Live?.Current;
            return (s?.Key, s?.Root);
        }

        /// <summary>[v] and every view below it (0 for none).</summary>
        public static int Count(View v)
        {
            if (v == null) return 0;
            int n = 1;
            for (uint i = 0, c = v.ChildCount; i < c; i++) n += Count(v.GetChildAt(i));
            return n;
        }

        /// <summary>Every view in the window's layers but the performance plate's.</summary>
        static int WindowViews()
        {
            var win = Window.Instance;
            int n = 0;
            for (uint i = 0, layers = win.LayerCount; i < layers; i++)
            {
                var l = win.GetLayer(i);
                for (uint c = 0, k = l.ChildCount; c < k; c++) n += Count(l.GetChildAt(c));
            }
            return n - Count(Plate);
        }

        /// <summary>
        /// The developer server's <c>GET /perf</c> (a measurement step of tools/measure.py): frames and keys since the last
        /// <c>POST /reset</c> (<see cref="Diag.Numbers"/>), Navi's version, the process's CPU time and uptime (a step's CPU share is the
        /// difference of two readings), memory read now on the calling thread (smaps walks every mapping: never on the UI
        /// thread), and through [onUi] on the UI thread the shown page, its views, every view in the window, the design
        /// and whether the plate shows.
        /// </summary>
        public static string PerfJson(Func<Func<string>, string> onUi)
        {
            var mem = ProcStats.ReadMemory();
            var d = Diag.Numbers();
            d["version"] = NaviVersion.Value;
            d["cpuMs"] = ProcStats.CpuMs();
            d["uptimeMs"] = (long)Diag.SinceStartMs;
            var devices = new Dictionary<string, object>();
            foreach (var kv in mem.Devices) devices[kv.Key] = kv.Value;
            d["memory"] = new Dictionary<string, object>
            {
                ["source"] = mem.Source,
                ["pssKb"] = mem.PssKb,
                ["rssKb"] = mem.RssKb,
                ["anonKb"] = mem.AnonKb,
                ["graphicsKb"] = mem.GraphicsKb,
                ["managedKb"] = mem.ManagedKb,
                ["devices"] = devices,
            };
            var ui = onUi(() =>
            {
                var (key, root) = Page();
                return Json.Write(new Dictionary<string, object>
                {
                    ["page"] = key,
                    ["views"] = Count(root),
                    ["windowViews"] = WindowViews(),
                    // Per built page (tools/measure.py's memory rows): which pages hold the window's views.
                    ["pageViews"] = (App.Live?.BuiltPages ?? Enumerable.Empty<(string key, View root)>()).ToDictionary(p => p.key, p => (object)Count(p.root)),
                    ["overlay"] = Plate != null,
                    ["prebuilding"] = App.Live?.Prebuilding ?? false,
                    ["prebuild"] = App.Live?.PrebuildState,
                    ["front"] = App.Live?.IsVisible ?? false,
                });
            });
            var all = Json.Write(d);
            return all.Substring(0, all.Length - 1) + ",\"ui\":" + ui + "}";
        }
    }
}
