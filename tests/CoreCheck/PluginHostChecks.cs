using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using static Check;

/// <summary>
/// The split plugin host (Android's PluginHost.kt: PluginSettings + SecretStore + DeviceAccess + PhoneLink +
/// LibraryBroker): the union and its parts, Navi's AppPluginHost implementing every one, and the library broker lending
/// the media library's account (Android's AppPluginHost.libraryAccount / approveLibraryLogin, f542272).
/// </summary>
static class PluginHostChecks
{
    static readonly Type[] Parts = { typeof(IPluginSettings), typeof(ISecretStore), typeof(IDeviceAccess), typeof(IPhoneLink), typeof(ILibraryBroker) };

    static async Task RunAsync()
    {
        // The union: exactly Android's five parts.
        Eq(string.Join(",", Parts.Select(t => t.Name).OrderBy(n => n)),
            string.Join(",", typeof(IPluginHost).GetInterfaces().Select(t => t.Name).OrderBy(n => n)), "host: the union of the five parts");
        // Every part's member has its implementation in AppPluginHost (an interface map per part, none left abstract).
        foreach (var part in Parts)
        {
            True(part.IsAssignableFrom(typeof(AppPluginHost)), "host: AppPluginHost is a " + part.Name);
            var map = typeof(AppPluginHost).GetInterfaceMap(part);
            True(map.TargetMethods.Length == part.GetMethods().Length && map.TargetMethods.All(m => m != null && !m.IsAbstract && m.DeclaringType == typeof(AppPluginHost)),
                "host: AppPluginHost implements every member of " + part.Name);
        }
        // The parts are narrow: settings and secrets alone (what a plugin's helper takes).
        Eq("Config,EditSettings,SetSetting,Setting", string.Join(",", typeof(IPluginSettings).GetMembers().Select(m => m.Name.Replace("get_", "")).Distinct().OrderBy(n => n)),
            "host: settings part");
        Eq("FreshSecret,Secret,SetSecret", string.Join(",", typeof(ISecretStore).GetMembers().Select(m => m.Name).Distinct().OrderBy(n => n)), "host: secrets part");

        var dir = Path.Combine(Check.Dir, "pluginhost");
        Directory.CreateDirectory(dir);
        var cfg = Config.Load(dir);
        IPluginHost host = new AppPluginHost(cfg, Secrets.Load(dir), new FakeHost { DataDir = dir });

        // Through the narrow parts: one plugin's settings and secrets, the phone link.
        IPluginSettings settings = host;
        settings.SetSetting("x", "a", "1");
        Eq("1", settings.Setting("x", "a"), "host parts: a setting through the settings part");
        ISecretStore store = host;
        store.SetSecret("x.token", "fake-1");
        Eq("fake-1", store.Secret("x.token"), "host parts: a secret through the secrets part");
        store.SetSecret("x.token", null);
        Eq("", store.Secret("x.token"), "host parts: null removes a secret");
        Eq("https://192.168.1.31:8770", ((IPhoneLink)host).BaseUrl, "host parts: the phone link");

        // The broker: the configured library's account (never the demo's), "" without one; approving never throws.
        ILibraryBroker broker = host;
        Eq(PluginRegistry.RealMedia()?.Account ?? "", broker.LibraryAccount, "broker: the real library's active account");
        Eq(false, await broker.ApproveLibraryLogin("123456"), "broker: no library approves by default");

        // A check's host lends the account it is given (AccountFakes, Android's FakeHost).
        var fake = new AccountFakes.Host { LibraryAccount = "u1", Approves = true };
        ILibraryBroker lent = fake;
        Eq("u1", lent.LibraryAccount, "broker fake: the account");
        Eq(true, await lent.ApproveLibraryLogin("654321"), "broker fake: approves");
        Eq("654321", fake.Approved.Single(), "broker fake: the code it was asked");
    }
}
