using System;
using System.Threading.Tasks;
using Navi.Core.Net;
using Navi.Core.Player;

namespace Navi.Playback
{
    /// <summary>
    /// What this TV is, for <see cref="DeviceCaps"/> (Android measures its decoders; a TV has no codec probe, so the
    /// facts choose Samsung's tables, docs/research/player-tizen.md §3): the TV's own device API
    /// (<c>http://127.0.0.1:8001/api/v2/</c>: model "19_MUSEM_QTV", modelName, resolution) and the platform version.
    /// Read once per process on a worker, a few seconds after the start (<see cref="PlayerScreen.Warm"/>).
    /// </summary>
    static class DeviceProbe
    {
        const string PlatformKey = "http://tizen.org/feature/platform.version";

        /// <summary>
        /// The facts; without the device API only the platform's, which yields the weakest TV's table (2019, at
        /// 1920 × 1080). Never throws.
        /// </summary>
        public static async Task<DeviceFacts> Read()
        {
            string platform = "";
            try { if (!Tizen.System.Information.TryGetValue(PlatformKey, out platform)) platform = ""; }
            catch (Exception e) { Diag.Note("player: platform version " + e.GetType().Name); }
            string json = null;
            try
            {
                var r = await Http.Get("http://127.0.0.1:8001/api/v2/", null, 3000).ConfigureAwait(false);
                if (r.Ok) json = r.Text();
            }
            catch (Exception e) { Diag.Note("player: TV device API " + e.GetType().Name); }
            return DeviceFacts.Parse(json, platform);
        }
    }
}
