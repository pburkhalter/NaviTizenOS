using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Navi.Core;

namespace Navi
{
    /// <summary>
    /// Starts Navi.Core's plugins for the UI app (config.json and secrets.json in the app's data folder) and gives
    /// them what only the app can do (<see cref="IAppHost"/>, behind Core's <see cref="AppPluginHost"/>): logging into
    /// /diag, starting another app (also with data, and how it runs), coming back to the front. Pages await
    /// <see cref="Ready"/> before their first call (the plugins load on a worker thread while the Start page is built).
    /// </summary>
    static class Services
    {
        static readonly TaskCompletionSource<bool> ready = new TaskCompletionSource<bool>();
        public static Task Ready => ready.Task;

        sealed class Host : IAppHost
        {
            public string DataDir => Tizen.Applications.Application.Current.DirectoryInfo.Data;
            public void Log(string text) => Diag.Note(text);
            public void LaunchApp(string appId) => Apps.Launch(appId);
            public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra)
            {
                AppRunner.Launch(appId, operation, extra);
                Diag.Note("launch " + appId + " " + operation + (extra != null && extra.Count > 0 ? " (" + string.Join(",", extra.Keys) + ")" : ""));
            }
            public AppRun AppState(string appId) => AppRunner.State(appId);
            public void ReturnToNavi() => Program.BringToFront();
            // The background service serves the API, the phone page and the OAuth redirects (https://<TV>:8770).
            public string BaseUrl => Navi.Core.Api.ApiStore.BaseUrl();
            public string PhoneSetupUrl(string pluginId) => Navi.Core.Api.ApiStore.SetupUrl(pluginId);
        }

        /// <summary>
        /// Once at start (after I18n.Load): plugin texts through the app's T(), Core's main thread is the UI thread
        /// (<see cref="Bg.Post"/> = <see cref="Ui.Post"/>), the demo stand-ins (config ui.demo), then the plugins on a worker
        /// thread.
        /// </summary>
        public static void Start()
        {
            Strings.Translate = (key, args) => Text.T(key, args);
            Bg.SetMain(Ui.Post);
            Navi.Core.Content.DemoProvider.Install();
            Task.Run(() =>
            {
                try { PluginRegistry.Init(new Host()); }
                catch (Exception e) { Diag.Note("services: " + e.Message); }
                // The design's tokens read and parsed here, not by the UI thread (the first build, the player).
                try
                {
                    _ = Navi.Core.Theming.Theme.Current;
                    // The full-screen Start's own tokens too when it is Start's layout (Android's Theme.warm).
                    if (PluginRegistry.Config?.StartStyle == Config.StartFullscreen) _ = Navi.Start.StartStyles.SpotlightTheme();
                }
                catch (Exception e) { Diag.Note("services: design " + e.Message); }
                // Which own weather pictures exist (Start's Zuhause card picks its picture from this reading at once).
                if (PluginRegistry.Ready) Navi.Core.Data.WeatherArt.Refresh();
                ready.TrySetResult(true);
            });
        }
    }
}
