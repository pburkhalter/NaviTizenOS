using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Settings;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// The launcher's side of the settings model, for the settings page (Android's host/SettingsHost.kt): pages. Tizen: the
    /// sounds and the music act at once through the UI app's players,
    /// the TV, the developer server and the control API's state come from here (the API's off the UI thread:
    /// <see cref="ReadApi"/>); a restart goes through the background service (a TV app cannot relaunch itself).
    /// </summary>
    sealed class SettingsHost : ISettingsHost
    {
        readonly IPageHost host;
        ApiState api;

        /// <summary>The page's rebuild of its shown category (<see cref="Changed"/>).</summary>
        public Action OnChanged;

        public SettingsHost(IPageHost host)
        {
            this.host = host;
            // System's versions, read on a worker while the page is built ahead (shown at once when System opens).
            SystemInfo.Warm();
        }

        public void Open(string key) => host.Open(key);

        /// <summary>The row wrote the setting just now; the app's listener applies it on its next turn, the sound now.</summary>
        public void PlaySound(string name)
        {
            Sounds.LoadSettings(PluginRegistry.Config);
            Sounds.Play(name);
        }

        public void FairyCall()
        {
            Sounds.LoadSettings(PluginRegistry.Config);
            Sounds.Call(force: true);
        }

        public void MusicVolumeChanged()
        {
            Sounds.LoadSettings(PluginRegistry.Config);
            Music.VolumeChanged();
        }

        /// <summary>The page's row as its page shows it (<see cref="Apps.ForPage"/>; the TV's apps are loaded once the grid shows).</summary>
        public IReadOnlyList<string> AppsOf(string page)
        {
            List<AppEntry> all = null;
            Apps.All(l => all = l);
            return Apps.ForPage(PluginRegistry.Config, page, all ?? new List<AppEntry>()).Select(e => e.Id).ToList();
        }

        /// <summary>The Roboto font (res/fonts, OFL-1.1; the icons' line comes from the settings model, both apps').</summary>
        public IReadOnlyList<string> Licenses => new[] { T("settings.licenses.roboto") };

        /// <summary>„Samsung“ and the model when the system names one (<see cref="SystemInfo"/>, read on a worker).</summary>
        public string Tv => T("settings.info.tv_value", SystemInfo.Model).Trim();

        /// <summary>
        /// Tizen's version and build date, the kernel's (<see cref="SystemInfo"/>, read once on a worker; the shown category
        /// is built again once they are read).
        /// </summary>
        public Platform Platform()
        {
            SystemInfo.Warm(Changed);
            return SystemInfo.Platform;
        }

        public ApiState Api => api;

        public string DeveloperServer => Diag.Listen;

        public void Changed() => OnChanged?.Invoke();

        /// <summary>The config is written at the end; the background service starts Navi again (<see cref="Program.Relaunch"/>).</summary>
        public void Restart() => Program.Relaunch();

        /// <summary>
        /// Reads the control API's address, the certificate's fingerprint (the service makes it after its first start) and
        /// whether the service listens, off the UI thread (a file, the network interfaces); <see cref="Changed"/> when it
        /// differs from the last reading.
        /// </summary>
        public void ReadApi()
        {
            Task.Run(() =>
            {
                string baseUrl = "", tls = "";
                bool up = false;
                try
                {
                    baseUrl = ApiStore.BaseUrl();
                    var dir = Tizen.Applications.Application.Current.DirectoryInfo.Data;
                    tls = ApiStore.Fingerprint(Path.Combine(dir, ApiTls.CertFile));
                    var st = Json.Parse(FileSync.Read(Path.Combine(dir, UiProtocol.ServiceStateFile)) ?? "{}");
                    up = st.Str("api").StartsWith("listening") && Tizen.Applications.ApplicationManager.IsRunning(TvApps.ServiceId);
                }
                catch (Exception e) { Diag.Note("settings: api " + e.Message); }
                var now = new ApiState(baseUrl, tls, up);
                Ui.Post(() =>
                {
                    if (now.Equals(api)) return;
                    api = now;
                    Changed();
                });
            });
        }
    }
}
