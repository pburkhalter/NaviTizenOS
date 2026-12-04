using System.Collections.Generic;
using System.Threading.Tasks;

namespace Navi.Core.Api
{
    /// <summary>
    /// What the API needs from the platform (the background service on the TV; a fake in tests/ApiCheck). The UI
    /// actions go to the UI app, which comes to the front for them (Tizen AppControl with extra data).
    /// </summary>
    public interface IApiHost
    {
        /// <summary>Navi's version ("0.2.0").</summary>
        string Version { get; }

        /// <summary>The package's data folder (config.json, secrets.json, the API's certificate).</summary>
        string DataDir { get; }

        /// <summary>The apps people open (id, label), see <see cref="TvApps.IsUserApp"/>.</summary>
        Task<IReadOnlyList<AppInfo>> Apps();

        /// <summary>Starts an app; throws with a message when it cannot.</summary>
        void Launch(string appId);

        /// <summary>
        /// A command for the UI app, which comes to the front (starting if needed): "open" (screen with view, category or
        /// item), "home" (Start with nothing selected), "play" (item, start, audio, subtitle), "say" (text, seconds), "input"
        /// (step aside after a source switch). Never for a request nobody authenticated (pairing: <see cref="Notify"/> only
        /// while Navi is in front). Throws when the UI cannot be reached.
        /// </summary>
        void Ui(string command, IDictionary<string, string> args);

        /// <summary>
        /// The same command without bringing the UI to the front (Tizen MessagePort): "say" and "pair" while Navi is in
        /// front, "input" after a source switch, "weather" after an own weather picture changed, "notifications" after the API
        /// cleared a profile's titles of the bell. False when the UI does not
        /// run or does not listen.
        /// </summary>
        bool Notify(string command, IDictionary<string, string> args);

        /// <summary>
        /// A command for the UI app that waits for its answer (MessagePort with the service's port as the reply port,
        /// <see cref="UiRequests"/>), without bringing it to the front: "key" (one key of the remote), "player" (its state,
        /// or a command of <c>POST /player</c>), "play" while Navi is in front, "dictation" (the phone page's search words, H1). Null when the UI does not run or does not
        /// listen; an <see cref="ApiError"/> 503 when it does not answer within [timeoutMs].
        /// </summary>
        Task<UiReply> Ask(string command, IDictionary<string, string> args, int timeoutMs = UiRequests.DefaultTimeoutMs);

        /// <summary>Whether the UI runs and is in front, and what it shows (cheap).</summary>
        UiState UiState();

        /// <summary>A diagnostics line (never with secrets).</summary>
        void Log(string text);
    }

    /// <summary>
    /// How the two processes of the package talk (names shared by the UI app and the service):
    /// AppControl extra data / MessagePort bundles carry "navi.cmd" and the arguments as "navi.&lt;name&gt;"; a request
    /// that wants an answer (<see cref="UiRequests"/>) adds "navi.req" (its id), and the UI answers on the service's port
    /// "navi.service" with "navi.req", "navi.status" and "navi.message"/"navi.data". The UI app writes ui.json (running,
    /// visible, screen, destination, nav, focused, player, setup: the wizard's step) and the service writes service.json (its diagnostics) into the
    /// package's data folder.
    /// </summary>
    public static class UiProtocol
    {
        public const string Command = "navi.cmd", ArgPrefix = "navi.", UiPort = "navi.ui", ServicePort = "navi.service";
        public const string Request = "navi.req", ReplyStatus = "navi.status", ReplyText = "navi.message", ReplyData = "navi.data";
        public const string UiStateFile = "ui.json", ServiceStateFile = "service.json";
        /// <summary>
        /// The UI app's launch request to the service (its <see cref="Command"/>): start the UI again once it has ended (a
        /// design switch; a Tizen UI app cannot relaunch itself, Android's SettingsHost.restart).
        /// </summary>
        public const string Relaunch = "relaunch";

        /// <summary>A command's items: "navi.cmd", each non-empty argument as "navi.&lt;name&gt;", and the request id when given.</summary>
        public static Dictionary<string, string> RequestItems(string command, IDictionary<string, string> args, string id = null)
        {
            var d = new Dictionary<string, string> { [Command] = command };
            if (args != null)
                foreach (var kv in args)
                    if (!string.IsNullOrEmpty(kv.Value)) d[ArgPrefix + kv.Key] = kv.Value;
            if (id != null) d[Request] = id;
            return d;
        }
    }

    public sealed class AppInfo
    {
        public string Id = "", Label = "";
    }

    /// <summary>
    /// What the UI app shows (ui.json): [Screen] the page's key; [Player] the player's short state when it started or ended (<c>GET /state</c>'s player when the UI does not answer),
    /// null when none plays.
    /// </summary>
    public sealed class UiState
    {
        public bool Running, Visible;
        public string Screen = "", Focused = "";
        public Dictionary<string, object> Player;
        /// <summary>The setup wizard's step while it shows (ui.json's <c>"setup"</c>), else null: the phone page names it.</summary>
        public Setup.TvStep Setup;
    }

    /// <summary>A mistake of the caller (400 with the message, or another status such as 409 "not in front").</summary>
    public sealed class ActionError : System.Exception
    {
        public readonly int Status;
        public ActionError(string message, int status = 400) : base(message) { Status = status; }
    }
}
