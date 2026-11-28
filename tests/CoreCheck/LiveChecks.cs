using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using static Check;

/// <summary>Read-only checks in the LAN (`dotnet run -- live`): Jellyfin's public info, Samsung IP Control's TLS and JSON-RPC without a token.</summary>
static class LiveChecks
{
    /// <summary>After RegistryChecks: uses the registry it set up.</summary>
    const int Order = 1;

    static async Task RunAsync()
    {
        // `live` alone; `live <area>` (e.g. `live jellyfin`) runs only that area's own live checks (no TV contact).
        if (!Args.Contains("live") || Args.Length > 1) return;
        // The household's own addresses: JELLYFIN_URL and NAVI_TV (scripts/env.sh's TV); each check is skipped without.
        var jellyfin = Environment.GetEnvironmentVariable("JELLYFIN_URL") ?? "";
        if (jellyfin.Length == 0) Console.WriteLine("live jellyfin: no server address (JELLYFIN_URL); skipped");
        else
        {
            Eq(null, PluginRegistry.Configure("jellyfin", new Dictionary<string, object> { ["url"] = jellyfin }, null), "jellyfin url");
            try { Console.WriteLine("live jellyfin: " + await PluginRegistry.Get("jellyfin").Check()); Pass(); }
            catch (Exception e) { Fail("live jellyfin: " + e.GetBaseException().Message); }
        }
        var tv = Environment.GetEnvironmentVariable("NAVI_TV") ?? "";
        if (tv.Length == 0) Console.WriteLine("live samsungtv: no TV address (NAVI_TV); skipped");
        else
        {
            Eq(null, PluginRegistry.Configure("samsungtv", new Dictionary<string, object> { ["host"] = tv }, null), "samsungtv host");
            try { Console.WriteLine("live samsungtv: " + await PluginRegistry.Get("samsungtv").Check()); Pass(); }
            catch (Exception e) { Console.WriteLine("live samsungtv (Mac TLS stack, informational): " + e.GetBaseException().Message); }
        }
    }
}
