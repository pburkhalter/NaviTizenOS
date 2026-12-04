using Navi.Core.Api;
using Tizen.Applications;

namespace NaviService
{
    /// <summary>
    /// Navi's background service (same package as the UI app, <c>ch.pburkhalter.navi.service</c>). It hosts the API:
    /// HTTPS REST + MCP + the phone setup page on port 8770 (<see cref="Service"/>). Samsung TVs end every app in
    /// standby and ignore on-boot for third-party services, so the UI app starts it on every launch (App Booting
    /// brings the UI back after power-on); from then on it answers while the TV is on, also when the UI app has
    /// been closed or sits in the background.
    /// </summary>
    class Program : ServiceApplication
    {
        protected override void OnCreate()
        {
            base.OnCreate();
            Service.Start();
        }

        /// <summary>
        /// The UI app's start request on every launch (nothing to do: running is enough), or its wish to be started again
        /// once it has ended (<see cref="UiProtocol.Relaunch"/>: a design switch).
        /// </summary>
        protected override void OnAppControlReceived(AppControlReceivedEventArgs e)
        {
            base.OnAppControlReceived(e);
            Service.Start();
            string cmd = null;
            try { e.ReceivedAppControl.ExtraData.TryGet(UiProtocol.Command, out cmd); } catch { } // TryGet throws for a missing key on some versions
            if (cmd == UiProtocol.Relaunch) Service.RelaunchUi();
        }

        protected override void OnTerminate()
        {
            Service.Stop();
            base.OnTerminate();
        }

        static void Main(string[] args) => new Program().Run(args);
    }
}
