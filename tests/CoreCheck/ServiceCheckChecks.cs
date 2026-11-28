using System;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.HomeAssistant;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// „Dienste prüfen“: a plugin's read-only Check() throws when the service fails (a rejected token, an error status, no
/// answer), so the settings row shows the reason (<see cref="Errors.Text"/>) instead of "reachable"; it returns its
/// line only when the service works. Against local servers (NetFakes).
/// </summary>
static class ServiceCheckChecks
{
    static HomeAssistantPlugin Ha(string url)
    {
        var host = new AccountFakes.Host();
        host.Settings("homeassistant")["url"] = url;
        host.Secrets["homeassistant.token"] = "token-test";
        var p = new HomeAssistantPlugin();
        p.Init(host);
        return p;
    }

    static JellyfinPlugin Jellyfin(string url)
    {
        var host = new AccountFakes.Host();
        host.Settings("jellyfin")["url"] = url;
        host.Settings("jellyfin")["userId"] = new string('a', 32);
        host.Secrets["jellyfin.token"] = "token-test";
        var p = new JellyfinPlugin();
        p.Init(host);
        return p;
    }

    /// <summary>[check] must fail, worded as [want] in the UI language.</summary>
    static async Task Fails(Func<Task<string>> check, string want, string what)
    {
        try { var line = await check(); Fail(what + ": reported as working («" + line + "»)"); }
        catch (Exception e) { Eq(want, Errors.Text(e), what); }
    }

    static async Task RunAsync()
    {
        using (var ok = new NetFakes.Server(_ => (200, "{\"message\":\"API running.\",\"ServerName\":\"Test\",\"Version\":\"10.10\",\"Items\":[]}")))
        using (var refusing = new NetFakes.Server(_ => (401, "{}")))
        using (var failing = new NetFakes.Server(_ => (500, "{}")))
        using (var jfRefusing = new NetFakes.Server(r => r.Path.StartsWith("/System/Info/Public") ? (200, "{\"ServerName\":\"Test\",\"Version\":\"10.10\"}") : (401, "{}")))
        using (var silent = new NetFakes.Silent())
        {
            True((await Ha(ok.Url).Check()).StartsWith("reachable, token accepted"), "service check: home assistant works");
            await Fails(() => Ha(refusing.Url).Check(), T("net.login_refused"), "service check: home assistant refuses the token");
            await Fails(() => Ha(failing.Url).Check(), T("net.server_error", 500), "service check: home assistant answers 500");
            await Fails(() => Ha(silent.Url).Check(), T("net.timeout"), "service check: home assistant does not answer");
            True((await Jellyfin(ok.Url).Check()).Contains("signed in"), "service check: jellyfin works");
            await Fails(() => Jellyfin(jfRefusing.Url).Check(), T("net.login_refused"), "service check: jellyfin refuses the token");
            await Fails(() => Jellyfin(failing.Url).Check(), T("net.server_error", 500), "service check: jellyfin answers 500");
        }
    }
}
