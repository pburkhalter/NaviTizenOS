using System.Collections.Generic;
using System.IO;
using Navi.Core;
using Navi.Core.Plugins.Spotify;
using static Check;

/// <summary>
/// Tizen: this TV's Spotify app id (<see cref="SpotifyPlugin.TvApp"/>) lives in the plugin's config
/// (<c>plugins.spotify.tvApp</c>): the UI app writes what it found (Apps.FollowSpotify), the background service's plugin
/// reads it, so API and MCP plays start the same app. Two configs on one data folder stand for the two processes, each
/// with the real <see cref="AppPluginHost"/>.
/// </summary>
static class SpotifyTvAppChecks
{
    sealed class App : IAppHost
    {
        public App(string dir) { DataDir = dir; }
        public string DataDir { get; }
        public void Log(string text) { }
        public void LaunchApp(string appId) { }
        public void ReturnToNavi() { }
        public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra) { }
        public AppRun AppState(string appId) => AppRun.Missing;
        public string BaseUrl => "https://navi.example";
        public string PhoneSetupUrl(string pluginId) => BaseUrl + "/setup";
    }

    static SpotifyPlugin Plugin(Config cfg, string dir)
    {
        var p = new SpotifyPlugin();
        p.Init(new AppPluginHost(cfg, Secrets.Load(dir), new App(dir)));
        return p;
    }

    static void Run()
    {
        var dir = Path.Combine(Check.Dir, "spotify-tvapp");
        Directory.CreateDirectory(dir);
        var uiCfg = Config.Load(dir);
        var serviceCfg = Config.Load(dir);
        var ui = Plugin(uiCfg, dir);
        var service = Plugin(serviceCfg, dir);

        Eq(SpotifyPlugin.DefaultTvApp, ui.TvApp, "spotify tvApp: unset, the Q60R's app");
        Eq(null, uiCfg.PluginSetting("spotify", "tvApp"), "spotify tvApp: the default is not written");

        ui.TvApp = "Tv7Id.Spotify";
        Eq("Tv7Id.Spotify", ui.TvApp, "spotify tvApp: the UI's find");
        Eq("Tv7Id.Spotify", uiCfg.PluginSetting("spotify", "tvApp"), "spotify tvApp: kept in plugins.spotify.tvApp");
        uiCfg.Flush();
        serviceCfg.Refresh();
        Eq("Tv7Id.Spotify", service.TvApp, "spotify tvApp: the service's plugin starts the same app");

        var gen = uiCfg.Generation;
        ui.TvApp = "Tv7Id.Spotify";
        Eq(gen, uiCfg.Generation, "spotify tvApp: the same id again writes nothing");

        uiCfg.SetPluginSetting("spotify", "tvApp", "");
        Eq(SpotifyPlugin.DefaultTvApp, ui.TvApp, "spotify tvApp: an empty setting is the default");
        ui.TvApp = null;
        Eq(null, uiCfg.PluginSetting("spotify", "tvApp"), "spotify tvApp: null removes the setting");
        Eq(SpotifyPlugin.DefaultTvApp, ui.TvApp, "spotify tvApp: back to the default");
        uiCfg.Flush();
    }
}
