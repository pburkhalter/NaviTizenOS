namespace Navi.Core
{
    // Einstellungen → System → Entwicklung (`debug`). Android's debug.dirtyRegions and debug.overdraw are HWUI views.
    public sealed partial class Config
    {
        /// <summary>Navi's performance overlay (`debug.perfOverlay`, default off).</summary>
        public bool DebugPerfOverlay { get => Bool("debug", "perfOverlay", false); set => Put("debug", "perfOverlay", value); }

        /// <summary>
        /// Tizen-only (P03): how the subpages' glass is drawn, `debug.glassShader` from [dir]'s config.json before the plugins
        /// load it: true = its shader, false = translucent 9-patches; null (absent) = the platform's choice (the Mac preview the
        /// shader, a TV the 9-patches until the shader has passed its device check). Read once at start: a change applies
        /// after a restart.
        /// </summary>
        public static bool? PeekGlassShader(string dir) => PeekDebug(dir, "glassShader");

        /// <summary>
        /// Tizen-only (perf round 2026-12-05): how pictures get their rounded corners, `debug.pictureMask` from [dir]'s
        /// config.json at start: true = DALi's alpha mask (the way before), false or absent = baked into the picture on a
        /// worker (the app's RoundPictures). A change applies after a restart.
        /// </summary>
        public static bool? PeekPictureMask(string dir) => PeekDebug(dir, "pictureMask");

        /// <summary>A switch `debug.[key]` of [dir]'s config.json (true/false), read before the plugins load it; null when absent.</summary>
        static bool? PeekDebug(string dir, string key)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            try
            {
                var text = FileSync.Read(System.IO.Path.Combine(dir, "config.json"));
                return text != null && Json.Parse(text) is System.Collections.Generic.Dictionary<string, object> o
                    && o.Obj("debug") is System.Collections.Generic.Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is bool b
                    ? b : (bool?)null;
            }
            catch (System.FormatException) { return null; }
        }
    }
}
