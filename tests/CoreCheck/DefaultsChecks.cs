using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Plugins.HomeAssistant;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// Nothing of one household by default (2026-11-27, Android's 897312b and 47d2775): no Zuhause tiles or scenes, no
/// inputs, no service address. Jellyfin and Home
/// Assistant say they are not set up, Quick Connect asks for the address first without a request, and an address a
/// TV stored stays.
/// </summary>
static class DefaultsChecks
{
    sealed class SetupUi : ISetupUi
    {
        public readonly List<string> Shown = new List<string>();
        public void Show(string status, string code = null, string hint = "") => Shown.Add(status);
        public Task<string> Ask(string prompt, bool numeric) => Task.FromResult<string>(null);
        public Task<int> Choose(string prompt, IReadOnlyList<string> options) => Task.FromResult(-1);
        public void Link(string url, string caption = "") { }
        public bool Cancelled => false;
    }

    static async Task RunAsync()
    {
        var dir = Path.Combine(Check.Dir, "config-defaults");
        Directory.CreateDirectory(dir);
        var cfg = Config.Load(dir);
        Eq(null, cfg.PluginSetting("jellyfin", "url"), "fresh config: no Jellyfin address");
        Eq(null, cfg.PluginSetting("homeassistant", "url"), "fresh config: no Home Assistant address");
        Eq("", cfg.PluginSetting("samsungtv", "host"), "fresh config: the Samsung TV is this TV");
        Eq(0, cfg.HomeScenes().Count, "fresh config: no Zuhause scenes (2026-11-27)");
        Eq("", cfg.HomeWeather, "fresh config: no weather chosen (the home's first)");
        True(!File.ReadAllText(Path.Combine(dir, "config.json")).Contains("\"tiles\""), "fresh config: no tiles any more (2026-11-28)");
        Eq(0, cfg.Sources().Count, "fresh config: no inputs");

        var host = new AccountFakes.Host();
        host.Secrets["jellyfin.token"] = "token-test";
        var jf = new JellyfinPlugin();
        jf.Init(host);
        Eq(null, host.Setting("jellyfin", "url"), "Jellyfin writes no address of its own");
        Eq(false, jf.Status().Ready, "Jellyfin without an address: not ready");
        Eq(T("jellyfin.status.no_address"), jf.Status().Text, "Jellyfin without an address: its status");
        var ui = new SetupUi();
        await jf.Setup()(ui);
        Eq(T("jellyfin.setup.no_address"), string.Join(" | ", ui.Shown), "Quick Connect asks for the address first");
        Eq("no address", await jf.Check(), "Jellyfin's check without an address");

        host.Secrets["homeassistant.token"] = "token-test";
        var ha = new HomeAssistantPlugin();
        ha.Init(host);
        Eq(null, host.Setting("homeassistant", "url"), "Home Assistant writes no address of its own");
        Eq(T("homeassistant.status.no_token"), ha.Status().Text, "Home Assistant without an address: not set up");
        Eq("no address", await ha.Check(), "Home Assistant's check without an address");

        var kept = new AccountFakes.Host();
        kept.Settings("jellyfin")["url"] = "http://jellyfin.test:8096";
        kept.Settings("homeassistant")["url"] = "http://ha.test:8123";
        new JellyfinPlugin().Init(kept);
        new HomeAssistantPlugin().Init(kept);
        Eq("http://jellyfin.test:8096", kept.Setting("jellyfin", "url"), "a stored Jellyfin address stays");
        Eq("http://ha.test:8123", kept.Setting("homeassistant", "url"), "a stored Home Assistant address stays");
    }
}
