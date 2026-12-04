using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using static Check;

/// <summary>
/// The profiles' config of Android f542272: Navi's own name per profile (`profiles.names`) and the cache of a library
/// account's server preferences (`profiles.serverPreferences`, Android's Config.ProfilePreferences and ProfileNamesTest).
/// </summary>
static class ProfileConfigChecks
{
    static string Text(IReadOnlyDictionary<string, string> d) => string.Join(",", d.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value));

    static void Run()
    {
        var dir = Path.Combine(Check.Dir, "profile-config");
        Directory.CreateDirectory(dir);
        var cfg = Config.Load(dir);

        // profiles.names: none given → null; trimmed; blank removes.
        Eq(null, cfg.ProfileName("u1"), "profile name: none given");
        cfg.SetProfileName("u1", "  Mia Sophie ");
        Eq("Mia Sophie", cfg.ProfileName("u1"), "profile name: trimmed");
        cfg.SetProfileName("u2", "Ben");
        cfg.SetProfileName("u2", "   ");
        Eq(null, cfg.ProfileName("u2"), "profile name: blank removes it");
        Eq(null, cfg.ProfileName(null), "profile name: no account");
        cfg.Flush();
        Eq("Mia Sophie", Config.Load(dir).ProfileName("u1"), "profile name: kept in the file");

        // pullKeepsEditsMadeWhileTheRequestWasPending (Android's ProfileNamesTest).
        var local = new Config.ProfilePreferences(
            new Dictionary<string, string> { ["displayName"] = "", ["movies.size"] = "large" },
            new Dictionary<string, string> { ["displayName"] = "", ["movies.size"] = "large" });
        var result = local.Confirmed(
            new Dictionary<string, string> { ["displayName"] = "Previous", ["movies.size"] = "large" },
            new Dictionary<string, string> { ["displayName"] = "Previous", ["movies.size"] = "large", ["series.view"] = "wide" });
        Eq("displayName=", Text(result.Pending), "server preferences: the edit made meanwhile stays pending");
        Eq("displayName=,movies.size=large,series.view=wide", Text(result.Values), "server preferences: the server's values under the pending edit");

        // The cache in the config: empty at first, an edit is kept with its pending part, an unchanged edit writes nothing.
        var empty = cfg.ProfilePreferencesOf("k1");
        Eq("|", Text(empty.Values) + "|" + Text(empty.Pending), "server preferences: none cached");
        var edited = cfg.ProfilePreferencesOf("k1", old => new Config.ProfilePreferences(
            new Dictionary<string, string> { ["movies.view"] = "list" }, new Dictionary<string, string> { ["movies.view"] = "list" }));
        Eq("movies.view=list", Text(edited.Pending), "server preferences: the edit pending");
        cfg.Flush();
        var back = Config.Load(dir).ProfilePreferencesOf("k1");
        Eq("movies.view=list|movies.view=list", Text(back.Values) + "|" + Text(back.Pending), "server preferences: kept in the file");
        True(back.Equals(edited), "server preferences: a value");
        var confirmed = cfg.ProfilePreferencesOf("k1", p => p.Confirmed(p.Pending, new Dictionary<string, string> { ["movies.view"] = "list", ["displayName"] = "Mia" }));
        Eq("displayName=Mia,movies.view=list|", Text(confirmed.Values) + "|" + Text(confirmed.Pending), "server preferences: confirmed, nothing pending");
    }
}
