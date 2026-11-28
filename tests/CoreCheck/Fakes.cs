using System.Collections.Generic;
using Navi.Core;

/// <summary>
/// The TV app as the plugins see it: records log lines and app starts, never touches a TV. Other apps' states are
/// scripted (<see cref="States"/>: unknown ids are not installed).
/// </summary>
sealed class FakeHost : IAppHost
{
    public string DataDir { get; set; }
    public readonly List<string> Logs = new List<string>();
    public readonly Dictionary<string, AppRun> States = new Dictionary<string, AppRun>();
    /// <summary>Each launch with data: the app, the operation and its extras.</summary>
    public readonly List<(string app, string op, IReadOnlyDictionary<string, string> extra)> Launches =
        new List<(string, string, IReadOnlyDictionary<string, string>)>();

    public void Log(string text) { lock (Logs) Logs.Add(text); }
    public void LaunchApp(string appId) => Log("launch " + appId);
    public void ReturnToNavi() => Log("front");
    public string BaseUrl => "https://192.168.1.31:8770";
    public string PhoneSetupUrl(string pluginId) => "";

    public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra)
    {
        lock (Launches) Launches.Add((appId, operation, extra));
        lock (States) States[appId] = AppRun.Front;
    }

    public AppRun AppState(string appId) { lock (States) return States.TryGetValue(appId, out var s) ? s : AppRun.Missing; }
}
