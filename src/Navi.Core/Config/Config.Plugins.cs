using System.Collections.Generic;

namespace Navi.Core
{
    // The plugins' own sections (`plugins.<id>.*`: url, host, client id …; their secrets live in Secrets). Android
    // hands a plugin its live section (plugin(id)); here every change goes through the config, so the other process's
    // writes merge with it.
    public sealed partial class Config
    {
        public object PluginSetting(string id, string key)
        {
            lock (sync) return Section(Section(root, "plugins"), id).TryGetValue(key, out var v) ? v : null;
        }

        /// <summary>Sets a plugin's setting (null removes it); written at once, not announced (a plugin's own state).</summary>
        public void SetPluginSetting(string id, string key, object value)
        {
            var v = Normalize(value);
            ChangeNow(r =>
            {
                var s = Section(Section(r, "plugins"), id);
                if (v == null) s.Remove(key); else s[key] = Clone(v);
            }, notify: false);
        }

        /// <summary>A copy of a plugin's section (non-secret settings only, there are no secrets in the config).</summary>
        public Dictionary<string, object> PluginSection(string id)
        {
            lock (sync) return Copy(Section(Section(root, "plugins"), id));
        }

        /// <summary>The plugin is switched on (`plugins.&lt;id&gt;.enabled`, default on).</summary>
        public bool PluginEnabled(string id) => AsBool(PluginSetting(id, "enabled"), true);
    }
}
