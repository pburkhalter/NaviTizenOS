using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using static Check;

/// <summary>Config, secrets, the registry's choice of plugins, local routing and setup inputs that need no network (the box and Home Assistant only on closed ports, fake tokens).</summary>
static class RegistryChecks
{
    static async Task RunAsync()
    {
        var dir = Path.Combine(Check.Dir, "registry");
        Directory.CreateDirectory(dir);
        // A TV the Navi box served until 2026-11-27 (owner: Tizen is standalone): its box.json, the box's token, the box's
        // config keys and who served what go at the start; its box input becomes a live source „TV-Box“.
        const string fakeBoxToken = "fake-box-token-0123456789";
        const string pin = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff";
        File.WriteAllText(Path.Combine(dir, "box.json"), Json.Write(new Dictionary<string, object> { ["url"] = "https://127.0.0.1:9", ["token"] = fakeBoxToken, ["sha256"] = pin }));
        File.WriteAllText(Path.Combine(dir, "secrets.json"), Json.Write(new Dictionary<string, object> { ["navibox.token"] = fakeBoxToken }));
        File.WriteAllText(Path.Combine(dir, "config.json"), Json.Write(new Dictionary<string, object>
        {
            ["version"] = 6.0,
            ["box"] = new Dictionary<string, object> { ["source"] = "samsungtv:HDMI4" },
            ["services"] = new Dictionary<string, object> { ["home"] = "navibox", ["music"] = "", ["sources"] = "navibox" },
            ["sources"] = new List<object>
            {
                new Dictionary<string, object> { ["id"] = "ps5", ["category"] = "console", ["name"] = "PlayStation 5", ["short"] = "PS5", ["source"] = "samsungtv:HDMI3" },
            },
            ["home"] = new Dictionary<string, object> { ["tiles"] = new List<object>
                { new Dictionary<string, object> { ["entity"] = "light.l", ["label"] = "Licht", ["icon"] = "lightbulb" },
                  new Dictionary<string, object> { ["entity"] = "weather.w", ["label"] = "Wetter", ["icon"] = "partly_cloudy_day" } } },
            ["plugins"] = new Dictionary<string, object>
            {
                ["navibox"] = new Dictionary<string, object> { ["url"] = "https://127.0.0.1:9", ["certSha256"] = pin },
                ["spotify"] = new Dictionary<string, object> { ["tvDeviceName"] = "Samsung Q60", ["boxDevice"] = "b1", ["boxDeviceName"] = "TV-Box 1" },
                ["homeassistant"] = new Dictionary<string, object> { ["url"] = "http://127.0.0.1:9" },
            },
        }));
        var host = new FakeHost { DataDir = dir };
        PluginRegistry.Init(host);

        True(!File.Exists(Path.Combine(dir, "box.json")), "standalone: box.json removed");
        True(!File.ReadAllText(Path.Combine(dir, "secrets.json")).Contains(fakeBoxToken), "standalone: the box's token removed");
        var cfgText = File.ReadAllText(Path.Combine(dir, "config.json"));
        True(!cfgText.Contains("navibox") && !cfgText.Contains("\"services\"") && !cfgText.Contains("\"box\"") && !cfgText.Contains("boxDevice"),
            "standalone: the box's config keys removed");
        Eq("live,ps5", string.Join(",", PluginRegistry.Config.Sources().Select(x => x.Id)), "standalone: the box's input is a live source, first");
        var live = PluginRegistry.Config.LiveSources().Single();
        Eq("live|TV-Box|samsungtv:HDMI4|4", live.Category + "|" + live.Name + "|" + live.Source + "|" + live.Hdmi, "standalone: „TV-Box“ on the box's input");
        Eq("weather.w", PluginRegistry.Config.HomeWeather, "standalone: the weather tile became Start's weather (the tiles are gone, 2026-11-28)");
        True(!cfgText.Contains("\"tiles\""), "standalone: no tiles in the file");
        Eq("Samsung Q60", PluginRegistry.Config.PluginSetting("spotify", "tvDeviceName"), "standalone: the plugins' settings kept");
        Eq("http://127.0.0.1:9", PluginRegistry.Config.PluginSetting("homeassistant", "url"), "standalone: a plugin's address kept");
        Eq(null, PluginRegistry.Get("navibox"), "standalone: no box plugin");
        Eq("jellyfin,homeassistant,samsungtv,spotify,psn,nintendo,swisscomtv,seerr", string.Join(",", PluginRegistry.All.Select(x => x.Id)), "the plugins, Android's order");
        True(host.Logs.Any(l => l.Contains("live source")), "standalone: logged");
        // Loaded again: nothing more to change (the file stays as it is).
        var again = Config.Load(dir);
        Eq(File.ReadAllText(Path.Combine(dir, "config.json")), cfgText, "standalone: once");
        Eq(1, again.LiveSources().Count, "standalone: one live source");
        // The live source is what "box" means for the routing; the TV is not paired here, so it stops before any network.
        await Throws(() => PluginRegistry.Router().Show("box"), "TV not paired", "route box → the live source");
        PluginRegistry.Config.SetSources(new List<ExternalSource>());
        await Throws(() => PluginRegistry.Router().Show("box"), Strings.T("sources.box_unknown"), "route box without a live source");
        Eq(0, PluginRegistry.Config.Sources().Count, "no sources now");
        // Sound settings (Android keys and defaults: a fresh file has Android's defaults(), volume 5, the tick on)
        Eq(5, PluginRegistry.Config.SoundVolume, "sound volume default");
        Eq(true, PluginRegistry.Config.SoundTick, "tick default");
        PluginRegistry.Config.MusicVolume = 35;
        PluginRegistry.Config.SoundTick = false;
        PluginRegistry.Config.Save();
        Eq(35, PluginRegistry.Config.MusicVolume, "sound level saved");
        Eq(false, PluginRegistry.Config.SoundTick, "sound switch saved");
        var soundText = File.ReadAllText(Path.Combine(dir, "config.json"));
        True(soundText.Contains("\"tick\":false") && soundText.Contains("\"musicVolume\":35"), "sound in config.json");
        // The living room: the TV box on HDMI 4 (Live-TV), the PS5 on HDMI 3, the Switch's input unknown.
        PluginRegistry.Config.Patch(new Dictionary<string, object>
        {
            ["sources"] = new List<object>
            {
                new Dictionary<string, object> { ["id"] = "live", ["category"] = "live", ["name"] = "TV-Box", ["short"] = "TV-Box", ["source"] = "samsungtv:HDMI4" },
                new Dictionary<string, object> { ["id"] = "ps5", ["category"] = "console", ["name"] = "PlayStation 5", ["short"] = "PS5", ["source"] = "samsungtv:HDMI3" },
                new Dictionary<string, object> { ["id"] = "switch", ["category"] = "console", ["name"] = "Nintendo Switch", ["short"] = "Switch",
                    ["hint"] = "Input of the Switch not known yet", ["source"] = "" },
                new Dictionary<string, object> { ["id"] = "xbox", ["category"] = "console", ["name"] = "Xbox", ["source"] = "", ["enabled"] = false },
            },
        });
        Eq("ps5,switch", string.Join(",", PluginRegistry.Config.Consoles().Select(x => x.Id)), "consoles: enabled, category console");
        Eq("live", string.Join(",", PluginRegistry.Config.LiveSources().Select(x => x.Id)), "live sources: category live");
        Eq(Strings.T("source.category.live"), ExternalSource.CategoryName(ExternalSource.Live), "the live category's name");

        // Each capability has its direct plugin (Android's registry); fake tokens against closed ports only.
        Eq("homeassistant", PluginRegistry.Home()?.Id, "home: Home Assistant");
        Eq(null, PluginRegistry.Configure("homeassistant", new Dictionary<string, object> { ["url"] = "http://127.0.0.1:9" },
            new Dictionary<string, object> { ["token"] = "fake-ha-token-abcdef" }), "configure HA");
        Eq("x *** y", PluginRegistry.Scrub("x fake-ha-token-abcdef y"), "scrub secrets");
        True(PluginRegistry.Configure("homeassistant", null, new Dictionary<string, object> { ["password"] = "x" }).Contains("unknown secret"), "unknown secret refused");
        True(PluginRegistry.Configure("homeassistant", new Dictionary<string, object> { ["token"] = "x" }, null).Contains("is a secret"), "secret in config refused");
        var ha = PluginRegistry.Home();
        Eq(true, ha.Status().Ready, "HA ready with a token");
        await Throws(() => ha.States(new List<string> { "light.l", PluginRegistry.Config.HomeWeather }), "", "HA unreachable: its states fail");
        var described = Json.Write(PluginRegistry.Describe()) + Json.Write(PluginRegistry.All.Select(p => PluginRegistry.DescribeOne(p, steps: true)).ToList());
        True(!described.Contains("fake-ha-token"), "describe never shows a token");
        True(described.Contains("\"secrets\":{\"token\":true}"), "describe shows the token is set");
        // A new address drops the token the old one issued.
        Eq(null, PluginRegistry.Configure("homeassistant", new Dictionary<string, object> { ["url"] = "http://127.0.0.1:10" }, null), "HA new url");
        Eq(false, PluginRegistry.Get("homeassistant").Status().Ready, "HA token dropped on address change");
        Eq("Token missing", PluginRegistry.Home().Status().Text, "HA not set up: why");
        // Android's own choices and the TV plugin (config watch.library, tv.plugin).
        PluginRegistry.Config.Patch(new Dictionary<string, object> { ["watch"] = new Dictionary<string, object> { ["library"] = "jellyfin" } });
        Eq("jellyfin", PluginRegistry.Media()?.Id, "watch.library");
        PluginRegistry.Config.Patch(new Dictionary<string, object> { ["tv"] = new Dictionary<string, object> { ["plugin"] = Config.TvNone } });
        Eq(null, PluginRegistry.Tv(), "tv.plugin none: no TV plugin");
        Eq(0, PluginRegistry.Sources().Count, "tv.plugin none: no TV inputs");
        PluginRegistry.Config.Patch(new Dictionary<string, object> { ["tv"] = new Dictionary<string, object> { ["plugin"] = null } });
        Eq("samsungtv", PluginRegistry.Tv()?.Id, "tv.plugin \"\": the first TV plugin");
        Eq("spotify", PluginRegistry.Music()?.Id, "spotify is the music");
        Eq("psn,nintendo", string.Join(",", PluginRegistry.Games().Select(g => g.Id)), "the game accounts");
        Eq("swisscomtv", PluginRegistry.LiveTv()?.Id, "live TV: Swisscom TV's plugin (Android's id)");
        Eq(null, PluginRegistry.LiveTvReady(), "live TV: not ready without the app (the fake TV has none)");
        Eq("Wingo TV app not installed", PluginRegistry.LiveTv().Status().Text, "live TV: why (Wingo first)");
        Eq("Not set up · set it up on the phone", PluginRegistry.Music().Status().Text, "spotify not set up");
        var accounts = PluginRegistry.Games();
        Eq(false, accounts.First(g => g.Id == "psn").Status().Ready, "psn not connected");
        Eq("PlayStation is not connected.", Strings.T("games.not_connected", accounts.First(g => g.Id == "psn").Name), "psn hint");
        Eq("Nintendo is not connected.", Strings.T("games.not_connected", accounts.First(g => g.Id == "nintendo").Name), "nintendo hint");
        // Routing stops before any network: the TV is not paired here.
        await Throws(() => PluginRegistry.Router().Show("ps5"), "TV not paired", "route ps5 → samsungtv:HDMI3");
        await Throws(() => PluginRegistry.Router().Show("box"), "TV not paired", "route box → the live source on samsungtv:HDMI4");
        await Throws(() => PluginRegistry.Router().Show("live"), "TV not paired", "route live → the live source by its id");
        await Throws(() => PluginRegistry.Router().Show("switch"), "Nintendo Switch: Input of the Switch", "route switch → hint");
        await Throws(() => PluginRegistry.Router().Show("hdmi 2"), "TV not paired", "route plain input");
        await Throws(() => PluginRegistry.Router().Show("gameboy"), "No source", "route unknown");

        // Setup inputs that need no network.
        var spotify = PluginRegistry.Get("spotify");
        // The TV's LAN address is no redirect Spotify takes: the loopback, the same for every TV (owner 2026-11-27).
        True(spotify.PhoneSteps().Any(s => s is PhoneStep.Copy c && c.Value == "http://127.0.0.1:8770/callback/spotify"), "spotify redirect uri step");
        Eq(null, await PluginRegistry.ApplyInput(spotify, "clientId", "0123456789abcdef"), "spotify client id stored");
        Eq("0123456789abcdef", PluginRegistry.Config.PluginSetting("spotify", "clientId"), "spotify client id in config");
        True(spotify.PhoneSteps().Any(s => s is PhoneStep.Link l && l.Url.StartsWith("https://accounts.spotify.com/authorize?") && l.Url.Contains("code_challenge_method=S256")), "spotify login link");
        Eq("This sign-in has expired or belongs to an earlier attempt. Please start the sign-in again: tap “Sign in with Spotify” on the setup page once more.",
            await PluginRegistry.ApplyInput(spotify, "callback", "http://127.0.0.1:8770/callback/spotify?code=abc&state=unknown"), "spotify unknown state");
        Eq("That is not an NPSSO (64 letters and digits).", await PluginRegistry.ApplyInput(PluginRegistry.Get("psn"), "npsso", "nope"), "psn wrong npsso");
        Eq("That is not the right link. Long-press the “Select this person” button and copy the link.",
            await PluginRegistry.ApplyInput(PluginRegistry.Get("nintendo"), "link", "https://example.com"), "nintendo wrong link");
        True(PluginRegistry.Get("nintendo").PhoneSteps().Any(s => s is PhoneStep.Link l && l.Url.Contains("session_token_code_challenge=")), "nintendo login link");
        True(!File.ReadAllText(Path.Combine(dir, "config.json")).Contains("fake-"), "config never holds secrets");
        foreach (var p in PluginRegistry.All) True(p.PhoneSteps().Count > 0, p.Id + " has setup steps");
        True(!host.Logs.Any(l => l.Contains("fake-")), "logs without fake tokens");

        // Android's applyInput: an address is stored only when it is one, normalized.
        var jf = PluginRegistry.Get("jellyfin");
        Eq(Strings.T("setup.error.address"), await PluginRegistry.ApplyInput(jf, "url", "not an address"), "address refused");
        Eq(null, await PluginRegistry.ApplyInput(jf, "url", " http://127.0.0.1:9/ "), "address stored");
        Eq("http://127.0.0.1:9", PluginRegistry.Config.PluginSetting("jellyfin", "url"), "address normalized");
        True(PluginRegistry.ProtectedKeys("samsungtv").Contains("ipCertSha256") && PluginRegistry.ProtectedKeys("jellyfin").Contains("url"), "protected keys");
        True(PluginRegistry.SecretAllowed("psn.npsso") && PluginRegistry.SecretAllowed("api") && !PluginRegistry.SecretAllowed("psn.other"), "secret names");

        // The demo hook (config ui.demo; P06 fills it): a stand-in only where the area's plugin is not ready.
        PluginRegistry.Demo = new FakeDemo();
        Eq("homeassistant", PluginRegistry.Home()?.Id, "no demo without ui.demo");
        PluginRegistry.Config.Patch(new Dictionary<string, object> { ["ui"] = new Dictionary<string, object> { ["demo"] = true } });
        Eq("demohome", PluginRegistry.Home()?.Id, "demo stands in for a home that is not ready");
        Eq("jellyfin", PluginRegistry.Media()?.Id, "no stand-in: the real plugin");
        PluginRegistry.Config.Patch(new Dictionary<string, object> { ["ui"] = new Dictionary<string, object> { ["demo"] = false } });
        PluginRegistry.Demo = null;
        Eq("homeassistant", PluginRegistry.Home()?.Id, "demo off again");
    }

    sealed class FakeDemo : IDemoProvider
    {
        public IMediaLibrary Library => null;
        public IHomeControl Home { get; } = new DemoHome();
        public ILiveTv LiveTv => null;
        public IMusicService Music => null;
        public ISourceControl Sources => null;
    }

    sealed class DemoHome : HomeControlBase
    {
        public override string Id => "demohome";
        public override string Name => "Demo";
        public override PluginStatus Status() => new PluginStatus(true, "");
        public override Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids) =>
            Task.FromResult<IReadOnlyDictionary<string, EntityState>>(new Dictionary<string, EntityState>());
        public override bool CanActivate(string id) => false;
        public override Task Activate(string id) => Task.CompletedTask;
        public override Task RunScene(string action, string target) => Task.CompletedTask;
        public override Task<IReadOnlyList<EntityInfo>> Entities() => Task.FromResult<IReadOnlyList<EntityInfo>>(new EntityInfo[0]);
    }
}
