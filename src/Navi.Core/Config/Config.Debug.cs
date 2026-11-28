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
        public static bool? PeekGlassShader(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            try
            {
                var text = FileSync.Read(System.IO.Path.Combine(dir, "config.json"));
                return text != null && Json.Parse(text) is System.Collections.Generic.Dictionary<string, object> o
                    && o.Obj("debug") is System.Collections.Generic.Dictionary<string, object> d && d.TryGetValue("glassShader", out var v) && v is bool b
                    ? b : (bool?)null;
            }
            catch (System.FormatException) { return null; }
        }
    }
}
