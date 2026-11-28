using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static Navi.Core.Strings;

namespace Navi.Core
{
    /// <summary>
    /// Tizen's routing (port of the Android TvRouting and Actions.tvSource): an external source's sources[].source, a ref
    /// "&lt;plugin&gt;:&lt;id&gt;" (e.g. "samsungtv:HDMI3") that resolves to an <see cref="ISourceControl"/> plugin; the
    /// names people use for the TV box ("box", "live" …) mean the first source of category live (Tizen's live TV: the
    /// Samsung TV switches to the box's input and Anynet+/HDMI-CEC wakes the box); a plain HDMI1..4/TV goes to the first
    /// source plugin.
    /// </summary>
    public sealed class TvRouting
    {
        /// <summary>The names people use for the TV box (agents pass on what they hear; "navi" like Android's).</summary>
        public static readonly IReadOnlyList<string> BoxNames = new[] { "box", "tv-box", "tvbox", "kabelbox", "wingo", "navi", "live", "livetv" };

        /// <summary>A plain input of the TV: HDMI1…HDMI4 (also "hdmi 2") or TV.</summary>
        public static bool IsInput(string target) => Regex.IsMatch((target ?? "").Trim().ToLowerInvariant(), "^(hdmi\\s*[1-4]|tv)$");

        public async Task Show(string target)
        {
            var t = (target ?? "").Trim().ToLowerInvariant();
            var cfg = PluginRegistry.Config;
            string sref;
            var src = cfg.Sources().FirstOrDefault(s => s.Id == t || s.Name.ToLowerInvariant() == t || s.Short.ToLowerInvariant() == t)
                ?? (BoxNames.Contains(t) ? cfg.LiveSources().FirstOrDefault() ?? throw new IOException(T("sources.box_unknown")) : null);
            bool live = src?.Category == ExternalSource.Live;
            if (src != null)
            {
                // Its wake device first (sources[].wake), also while the input is unknown.
                if (src.Wake.Length > 0) await Wake(src.Wake).ConfigureAwait(false);
                if (src.Source.Length == 0) throw new IOException(src.Hint.Length > 0 ? src.Name + ": " + src.Hint : T("sources.unknown_input", src.Name));
                sref = src.Source;
            }
            else if (IsInput(t))
            {
                var first = PluginRegistry.Sources().FirstOrDefault() ?? throw new IOException(T("sources.no_plugin", target));
                sref = first.Id + ":" + t.Replace(" ", "").ToUpperInvariant();
            }
            else throw new IOException(T("sources.unknown", target));
            var (plugin, id) = Resolve(sref);
            if (plugin == null) throw new IOException(T("sources.no_plugin", sref));
            if (live)
            {
                // Already on the box's input: nothing to send (the TV would show its source banner).
                string cur = null;
                try { cur = await plugin.Current().ConfigureAwait(false); } catch { }
                if (cur != null && cur.Equals(id, StringComparison.OrdinalIgnoreCase)) return;
            }
            await plugin.Activate(id).ConfigureAwait(false);
        }

        /// <summary>
        /// The natural action of a source's wake device (e.g. the Switch 2's ESP32 waker) before the TV switches. A wake
        /// that fails never keeps the TV from switching.
        /// </summary>
        static async Task Wake(string entity)
        {
            var home = PluginRegistry.Home();
            if (home == null || !home.Status().Ready) return;
            try { await home.Activate(entity).ConfigureAwait(false); } catch { }
        }

        /// <summary>
        /// Which input of the TV is showing right now, as a source ref ("samsungtv:HDMI2"), from any source plugin that can
        /// read it (Android's currentRef; the wizard's input detection); null when none can. Network.
        /// </summary>
        public static async Task<string> CurrentRef()
        {
            foreach (var p in PluginRegistry.Sources())
            {
                string cur = null;
                try { cur = await p.Current().ConfigureAwait(false); } catch { }
                if (cur != null) return p.Id + ":" + cur;
            }
            return null;
        }

        /// <summary>"samsungtv:HDMI3" → (the samsungtv plugin, "HDMI3"); (null, …) when no such plugin is in use (<see cref="PluginRegistry.Source"/>).</summary>
        public static (ISourceControl plugin, string id) Resolve(string sref) => PluginRegistry.Source(sref) ?? (null, "");
    }
}
