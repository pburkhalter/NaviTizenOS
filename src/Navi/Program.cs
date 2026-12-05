using System.Collections.Generic;
using System.Threading.Tasks;
using Tizen.NUI;
using Navi.Core;
using Navi.Core.Api;

namespace Navi
{
    /// <summary>Entry point. All work happens in <see cref="App"/>; this only forwards the life cycle.</summary>
    class Program : NUIApplication
    {
        App app;

        protected override void OnCreate()
        {
            base.OnCreate();
            Diag.Mark("create");
            RunLog.Start(Tizen.Applications.Application.Current.DirectoryInfo.Data); // the last run's end and memory, before anything can fail
            app = new App();
            app.Start();
            StartService();
        }

        // The life cycle's callbacks run under the UI's guard (an exception leaving one ends the app).
        protected override void OnPause() => Ui.Safe("pause", () => app?.Pause());

        protected override void OnResume()
        {
            Ui.Safe("resume", () => app?.Resume());
            StartService();
        }

        protected override void OnTerminate()
        {
            Ui.Safe("terminate", () => app?.Terminate());
            RunLog.Terminated();
            base.OnTerminate();
        }

        /// <summary>Tizen's low-memory signal: noted in the run log (data/runlog.json, /diag) with the memory now.</summary>
        protected override void OnLowMemory(Tizen.Applications.LowMemoryEventArgs e)
        {
            base.OnLowMemory(e);
            Ui.Safe("low memory", () => RunLog.LowMemory(e.LowMemoryStatus.ToString()));
        }

        /// <summary>
        /// A launch request: Smart Hub (no extra data) or Navi's background service with a command of the API
        /// ("navi.cmd": open, home, play, say, pair; arguments "navi.&lt;name&gt;", <see cref="Commands"/>). Navi is already in
        /// front when this arrives.
        /// </summary>
        protected override void OnAppControlReceived(Tizen.Applications.AppControlReceivedEventArgs e)
        {
            base.OnAppControlReceived(e);
            var ac = e.ReceivedAppControl;
            var cmd = Extra(ac, UiProtocol.Command);
            if (string.IsNullOrEmpty(cmd)) return;
            var args = new Dictionary<string, string>();
            foreach (var k in Commands.Args) { var v = Extra(ac, UiProtocol.ArgPrefix + k); if (v != null) args[k] = v; }
            Ui.Post(() => Commands.Run(cmd, args));
        }

        static string Extra(Tizen.Applications.AppControl ac, string key)
        {
            try { return ac.ExtraData.TryGet(key, out string v) ? v : null; }
            catch { return null; } // TryGet throws for a missing key on some versions
        }

        /// <summary>
        /// Navi's background service hosts the API (port 8770). Samsung TVs end it in standby and never start it at
        /// power-on, so every launch and every return to the front starts it (a running service only gets a message).
        /// </summary>
        static void StartService()
        {
            Task.Run(() =>
            {
                try
                {
                    Tizen.Applications.AppControl.SendLaunchRequest(new Tizen.Applications.AppControl
                        { ApplicationId = TvApps.ServiceId, Operation = Tizen.Applications.AppControlOperations.Default });
                }
                catch (System.Exception e) { Diag.Note("service start: " + e.Message); }
            });
        }

        /// <summary>
        /// Starts Navi again (a design switch, Android's SettingsHost.restart): a Tizen UI app cannot relaunch itself, so the
        /// background service is asked to launch it once this process has ended (<see cref="UiProtocol.Relaunch"/>), then Navi
        /// ends (its Terminate writes the config). The request goes on a worker; Navi ends when it was sent. UI thread.
        /// </summary>
        public static void Relaunch()
        {
            Diag.Note("restart: asking the service to start Navi again");
            Task.Run(() =>
            {
                try
                {
                    var ac = new Tizen.Applications.AppControl { ApplicationId = TvApps.ServiceId, Operation = Tizen.Applications.AppControlOperations.Default };
                    ac.ExtraData.Add(UiProtocol.Command, UiProtocol.Relaunch);
                    Tizen.Applications.AppControl.SendLaunchRequest(ac);
                }
                catch (System.Exception e) { Diag.Note("restart: " + e.Message); return; }
                Ui.Post(() => Tizen.Applications.Application.Current.Exit());
            });
        }

        /// <summary>Brings Navi back to the front (after starting another app it needs in the background).</summary>
        public static void BringToFront()
        {
            try
            {
                Tizen.Applications.AppControl.SendLaunchRequest(new Tizen.Applications.AppControl
                    { ApplicationId = "ch.pburkhalter.navi", Operation = Tizen.Applications.AppControlOperations.Default });
            }
            catch (System.Exception e) { Diag.Note("front: " + e.Message); }
        }

        static void Main(string[] args)
        {
            Diag.Mark("main");
            new Program().Run(args);
        }
    }
}
