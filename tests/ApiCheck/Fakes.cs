using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;

/// <summary>The TV app as the plugins see it (the registry of the API's process): records log lines and app starts.</summary>
sealed class AppHost : IAppHost
{
    public string DataDir { get; set; }
    public readonly List<string> Logs = new List<string>();
    public void Log(string text) { lock (Logs) Logs.Add(text); }
    public void LaunchApp(string appId) => Log("launch " + appId);
    public void ReturnToNavi() => Log("front");
    public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra) => Log("launch " + appId + " " + operation);
    public AppRun AppState(string appId) => AppRun.Missing;
    public string BaseUrl => ApiStore.BaseUrl();
    public string PhoneSetupUrl(string pluginId) => ApiStore.SetupUrl(pluginId);
}

/// <summary>
/// The TV as the API sees it: records UI commands, a fixed app list, Navi in front or not, and a fake UI port: the
/// service's requests (<see cref="IApiHost.Ask"/>) go through the real <see cref="UiRequests"/> to [Answer], which plays
/// the UI app's Commands and replies on another thread by the request's id (null = the UI does not answer: busy).
/// </summary>
sealed class FakeTv : IApiHost
{
    public string Version => "0.2.0-test";
    public string DataDir { get; set; }
    public bool Running, Visible, Listening = true;
    /// <summary>What the page shows (ui.json): its key and the player's short state at its start (null: none plays).</summary>
    public string Screen = "start";
    public Dictionary<string, object> Player;
    /// <summary>The wizard's step the UI app reports in ui.json (the phone page's top card).</summary>
    public Navi.Core.Api.Setup.TvStep Setup;
    public readonly List<string> Commands = new List<string>();
    public readonly List<string> Logs = new List<string>();
    readonly UiRequests requests;

    /// <summary>The fake UI's answer to a request (command, its arguments); by default the UI app's plain answers.</summary>
    public Func<string, IDictionary<string, string>, UiReply> Answer;

    public FakeTv()
    {
        Answer = Plain;
        requests = new UiRequests(items =>
        {
            if (!Running || !Listening) return false;
            var cmd = items[UiProtocol.Command];
            var id = items[UiProtocol.Request];
            var args = items.Where(kv => kv.Key.StartsWith(UiProtocol.ArgPrefix) && kv.Key != UiProtocol.Command && kv.Key != UiProtocol.Request)
                .ToDictionary(kv => kv.Key.Substring(UiProtocol.ArgPrefix.Length), kv => kv.Value);
            lock (Commands) Commands.Add("ask " + cmd + " " + string.Join(",", args.Select(kv => kv.Key + "=" + kv.Value)));
            // The UI answers on its own thread, later (MessagePort → its main loop → the service's port).
            Task.Run(() =>
            {
                var reply = Answer(cmd, args);
                if (reply != null) requests.Received(k => reply.Items(id).TryGetValue(k, out var v) ? v : null);
            });
            return true;
        });
    }

    /// <summary>The UI app's answers without a page behind them: keys only in front, no player, play taken.</summary>
    public UiReply Plain(string cmd, IDictionary<string, string> args)
    {
        switch (cmd)
        {
            case "key": return Visible ? UiReply.Done("ok") : UiReply.Refused(409, ApiActions.NotInFront);
            case "player": return args.ContainsKey("body") ? UiReply.Refused(409, ApiActions.NoVideo) : UiReply.Done(data: new Dictionary<string, object> { ["active"] = false });
            case "play": return UiReply.Done("ok");
            // Omni's page (wave 3) takes the content it can read.
            case "omni": return OmniContent.Parse(args.TryGetValue("omni", out var o) ? o : null) != null ? UiReply.Done() : UiReply.Refused(400, "omni missing");
            default: return UiReply.Refused(400, "unknown command '" + cmd + "'");
        }
    }

    public Task<UiReply> Ask(string command, IDictionary<string, string> args, int timeoutMs) => requests.Ask(command, args, timeoutMs);

    /// <summary>Requests still waiting (a late answer is dropped).</summary>
    public int Waiting => requests.Waiting;

    public Task<IReadOnlyList<AppInfo>> Apps() => Task.FromResult<IReadOnlyList<AppInfo>>(new[]
    {
        new AppInfo { Id = "org.tizen.netflix-app", Label = "Netflix" },
        new AppInfo { Id = "9Ur5IzDKqV.TizenYouTube", Label = "YouTube" },
        new AppInfo { Id = "rJeHak5zRg.Spotify", Label = "Spotify" },
    });

    public void Launch(string appId) { lock (Commands) Commands.Add("launch " + appId); }

    public void Ui(string command, IDictionary<string, string> args)
    {
        lock (Commands) Commands.Add(("ui " + command + " " + string.Join(",", (args ?? new Dictionary<string, string>()).Select(kv => kv.Key + "=" + kv.Value))).TrimEnd());
        Running = true;
        Visible = true;
        if (command == "home") { Screen = "start"; Player = null; }
    }

    public bool Notify(string command, IDictionary<string, string> args)
    {
        if (!Running || !Listening) return false;
        lock (Commands) Commands.Add("notify " + command + " " + string.Join(",", args.Select(kv => kv.Key + "=" + kv.Value)));
        return true;
    }

    public UiState UiState() => new UiState
    {
        Running = Running, Visible = Running && Visible, Screen = Running ? Screen : "",
        Player = Running ? Player : null, Setup = Running ? Setup : null,
    };

    public void Log(string text) { lock (Logs) Logs.Add(text); }

    public string Last() { lock (Commands) return Commands.LastOrDefault() ?? ""; }

    /// <summary>The commands recorded since [from] (an index of <see cref="Commands"/>).</summary>
    public List<string> Since(int from) { lock (Commands) return Commands.Skip(from).ToList(); }

    public int Count { get { lock (Commands) return Commands.Count; } }
}
