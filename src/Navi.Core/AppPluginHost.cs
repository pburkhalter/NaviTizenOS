using System;
using System.Collections.Generic;
using System.Threading;

namespace Navi.Core
{
    /// <summary>
    /// Navi's side of the plugin contract (<see cref="IPluginHost"/>, the port of Android's AppPluginHost): a plugin's
    /// config section and secrets, the phone page's addresses, other apps (started, in the background or with data, and
    /// whether they run) and Navi back in front.
    /// What it needs of the process comes in through <see cref="IAppHost"/> (the UI app, the background
    /// service, the checks), wired once in <see cref="PluginRegistry.Init"/>, so plugins depend on neither.
    /// </summary>
    public sealed class AppPluginHost : IPluginHost
    {
        readonly Secrets secrets;
        readonly IAppHost app;
        readonly object edits = new object();
        Timer back;

        public AppPluginHost(Config cfg, Secrets secrets, IAppHost app) { Config = cfg; this.secrets = secrets; this.app = app; }

        public Config Config { get; }
        public object Setting(string pluginId, string key) => Config.PluginSetting(pluginId, key);
        public void SetSetting(string pluginId, string key, object value) => Config.SetPluginSetting(pluginId, key, value);

        public void EditSettings(string pluginId, Action<Dictionary<string, object>> block)
        {
            lock (edits)
            {
                var before = Config.PluginSection(pluginId);
                var after = Config.PluginSection(pluginId);
                block(after);
                foreach (var kv in after)
                    if (!before.TryGetValue(kv.Key, out var old) || Json.Write(old) != Json.Write(kv.Value)) Config.SetPluginSetting(pluginId, kv.Key, kv.Value);
                foreach (var k in before.Keys)
                    if (!after.ContainsKey(k)) Config.SetPluginSetting(pluginId, k, null);
            }
        }

        public string Secret(string name) => secrets.Get(name);
        public void SetSecret(string name, string value) => secrets.Set(name, value);

        public string FreshSecret(string name)
        {
            secrets.Refresh();
            return secrets.Get(name);
        }

        public string BaseUrl => app.BaseUrl;
        public string PhoneSetupUrl(string pluginId) => app.PhoneSetupUrl(pluginId);
        public void Log(string text) => app.Log(PluginRegistry.Scrub(text));

        public void LaunchInBackground(string appId, long returnAfterMs)
        {
            app.LaunchApp(appId);
            lock (edits)
            {
                back?.Dispose();
                back = returnAfterMs > 0 ? new Timer(_ => app.ReturnToNavi(), null, returnAfterMs, Timeout.Infinite) : null;
            }
        }

        public AppRun AppState(string appId) => app.AppState(appId);
        public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra) => app.LaunchApp(appId, operation, extra);

        public void ReturnToNavi()
        {
            lock (edits)
            {
                back?.Dispose();
                back = null;
            }
            app.ReturnToNavi();
        }
    }
}
