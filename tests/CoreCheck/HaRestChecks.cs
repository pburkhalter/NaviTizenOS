using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.HomeAssistant;
using static Check;

/// <summary>
/// Android's HaRestTest: the REST side against a fake transport: which 401 means "sign-in expired" and which a refused
/// action (R2C-3).
/// </summary>
static class HaRestChecks
{
    const string Base = "http://ha.test:8123";

    /// <summary>The plugin's view of Navi: its settings in memory, one token.</summary>
    sealed class Host : IPluginHost
    {
        readonly Dictionary<string, object> config = new Dictionary<string, object> { ["url"] = Base };
        public object Setting(string pluginId, string key) => config.TryGetValue(key, out var v) ? v : null;
        public void SetSetting(string pluginId, string key, object value) { if (value == null) config.Remove(key); else config[key] = value; }
        public void EditSettings(string pluginId, Action<Dictionary<string, object>> block) => block(config);
        public string Secret(string name) => name == "homeassistant.token" ? "token-1" : "";
        public void SetSecret(string name, string value) { }
        public string FreshSecret(string name) => Secret(name);
        public Config Config => null;
        public string BaseUrl => "https://navi.test";
        public string PhoneSetupUrl(string pluginId) => "";
        public void Log(string text) { }
        public void LaunchInBackground(string appId, long returnAfterMs) { }
        public void ReturnToNavi() { }
        public AppRun AppState(string appId) => AppRun.Missing;
        public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra) { }
        public string LibraryAccount => "";
        public System.Threading.Tasks.Task<bool> ApproveLibraryLogin(string code) => System.Threading.Tasks.Task.FromResult(false);
    }

    /// <summary>One plugin with answers per "METHOD path" (unknown routes 404) and the calls it made.</summary>
    sealed class Rig
    {
        public readonly Dictionary<string, int> Routes = new Dictionary<string, int>();
        public readonly List<string> Calls = new List<string>();
        public readonly HomeAssistantPlugin Ha = new HomeAssistantPlugin();

        public Rig()
        {
            Ha.Init(new Host());
            Ha.Transport = (method, url, headers, body, timeout) =>
            {
                var key = method + " " + (url.StartsWith(Base, StringComparison.Ordinal) ? url.Substring(Base.Length) : url);
                lock (Calls) Calls.Add(key);
                var code = Routes.TryGetValue(key, out var c) ? c : 404;
                return Task.FromResult(new Http.Response(code, key == "GET /api/states" ? Encoding.UTF8.GetBytes("[]") : new byte[0]));
            };
        }
    }

    /// <summary>What [call] threw: "auth" (AuthExpired), "io: message" (another IOException), "none", or the exception's type.</summary>
    static async Task<string> Outcome(Func<Task> call)
    {
        try { await call(); return "none"; }
        catch (AuthExpired) { return "auth"; }
        catch (IOException e) { return "io: " + e.Message; }
        catch (Exception e) { return e.GetType().Name; }
    }

    static async Task RunAsync()
    {
        await AnActionTheUserMayNotRunIsAnActionErrorNotAnExpiredLogin();
        await ASceneThatIsNoSceneIsRefusedWithoutARequest();
        await AnActionWithARefusedTokenMarksTheLoginExpired();
        await ARefusedReadMarksTheLoginExpiredWithoutAskingAgain();
        await OtherFailuresAreNoLoginProblem();
    }

    static async Task AnActionTheUserMayNotRunIsAnActionErrorNotAnExpiredLogin()
    {
        var x = new Rig();
        x.Routes["POST /api/services/script/turn_on"] = 401;
        x.Routes["GET /api/"] = 200;
        Eq("io: Home Assistant does not allow script.turn_on for Navi", await Outcome(() => x.Ha.RunScene("script.turn_on", "script.a")),
            "HA refused action: an action error, not a refused token");
        HaFixtures.Seq(new[] { "POST /api/services/script/turn_on", "GET /api/" }, x.Calls, "HA refused action: asks /api/ once");
        True(x.Ha.Status().Ready, "HA refused action: login stays valid");
    }

    /// <summary>Android's aSceneThatIsNoSceneIsRefusedWithoutARequest (security review 2026-11-28).</summary>
    static async Task ASceneThatIsNoSceneIsRefusedWithoutARequest()
    {
        var x = new Rig();
        Eq("io: " + Strings.T("homeassistant.error.not_a_scene", "homeassistant.restart"), await Outcome(() => x.Ha.RunScene("homeassistant.restart", "")),
            "a scene may not restart Home Assistant");
        True((await Outcome(() => x.Ha.RunScene("lock.unlock", "lock.door"))).StartsWith("io: "), "nor unlock a door");
        Eq(0, x.Calls.Count, "refused scenes make no request");
        Eq("'lock.unlock' is not a scene action for 'lock.door'", x.Ha.SceneProblem("lock.unlock", "lock.door"), "the agents' text");
        Eq(null, x.Ha.SceneProblem("", "script.mood_light"), "a script's natural action is a scene");
        Eq(null, x.Ha.SceneProblem("input_boolean.turn_on", "input_boolean.night_mode"), "an input_boolean's own service is a scene");
    }

    static async Task AnActionWithARefusedTokenMarksTheLoginExpired()
    {
        var x = new Rig();
        x.Routes["POST /api/services/light/toggle"] = 401;
        x.Routes["GET /api/"] = 401;
        Eq("auth", await Outcome(() => x.Ha.Activate("light.a")), "HA refused token on an action");
        True(!x.Ha.Status().Ready, "HA refused token: not ready");
        Eq("Sign-in expired · renew it on the phone", x.Ha.Status().Text, "HA refused token: status");
        // The next successful call clears the mark.
        x.Routes["POST /api/services/light/toggle"] = 200;
        Eq("none", await Outcome(() => x.Ha.Activate("light.a")), "HA action after a new success");
        True(x.Ha.Status().Ready, "HA success clears the mark");
    }

    static async Task ARefusedReadMarksTheLoginExpiredWithoutAskingAgain()
    {
        var x = new Rig();
        x.Routes["GET /api/states"] = 401;
        Eq("auth", await Outcome(() => x.Ha.Entities()), "HA refused read");
        HaFixtures.Seq(new[] { "GET /api/states" }, x.Calls, "HA refused read: no second request");
        True(!x.Ha.Status().Ready, "HA refused read: not ready");
    }

    static async Task OtherFailuresAreNoLoginProblem()
    {
        var x = new Rig();
        x.Routes["POST /api/services/script/turn_on"] = 500;
        True((await Outcome(() => x.Ha.RunScene("script.turn_on", "script.a"))).StartsWith("io: "), "HA 500 on an action: an IOException");
        // A 401 whose check fails otherwise (HA restarting) says what happened and marks nothing.
        x.Routes["POST /api/services/script/turn_on"] = 401;
        x.Routes["GET /api/"] = 503;
        Eq("io: HA script.turn_on: HTTP 401, /api/: HTTP 503", await Outcome(() => x.Ha.RunScene("script.turn_on", "script.a")), "HA 401 with a failing check");
        True(x.Ha.Status().Ready, "HA other failures: login stays valid");
    }
}
