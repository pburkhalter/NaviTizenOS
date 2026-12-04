using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static JfTest;

/// <summary>
/// A profile's name in Navi (owner 2026-11-29): derived from the library's user name until one is given (Android's
/// ProfileNamesTest, d7b94b3), kept on the library's server (Android's ProfilesTest of 96f3733: Jellyfin's display
/// preferences of client "navi"), and the content side between them (<see cref="ProfilePreferences"/> on a fake library).
/// </summary>
static class ProfileNamesChecks
{
    /// <summary>After RegistryChecks: the registry and its config must be there.</summary>
    const int Order = 1;

    static async Task RunAsync()
    {
        Derive();
        await Jellyfin();
        Content();
    }

    static void Derive()
    {
        // aUserNameBecomesAPersonsName
        Eq("Patrik Burkhalter", Profiles.Derive("patrik.burkhalter"), "derive: dot");
        Eq("Anna Maria Muster", Profiles.Derive("anna_maria-muster"), "derive: underscore and dash");
        Eq("Ben Keller", Profiles.Derive("  ben   keller "), "derive: spaces");
        Eq("Lea Ö", Profiles.Derive("lea.ö"), "derive: an umlaut capitalised");
        // A name without separators stays as it is.
        Eq("anna", Profiles.Derive("anna"), "derive: one word stays");
        Eq("Kinder", Profiles.Derive("Kinder"), "derive: one word stays (capital)");
        Eq("", Profiles.Derive(""), "derive: empty");
        Eq("Ab", Profiles.Derive(".ab."), "derive: separators at the ends");
        // theFirstWordIsTheFirstName
        Eq("Patrik", new Profiles.Profile(new LibraryAccount("1", "patrik.burkhalter"), false, false).FirstName, "first name: derived");
        Eq("Mia", new Profiles.Profile(new LibraryAccount("2", "x"), false, false, "Mia Sophie").FirstName, "first name: of the name given");
        Eq("Patrik Burkhalter", new Profiles.Profile(new LibraryAccount("1", "patrik.burkhalter"), false, false).Name, "name: derived by default");
    }

    static async Task Jellyfin()
    {
        const string ben = "22222222222222222222222222222222";
        const string path = "/DisplayPreferences/usersettings";
        // settingsAreMergedInNavisNamespaceWithTheRequestedAccountsLogin
        {
            var server = new FakeServer()
                .OnBody("GET", "/Users/" + USER, @"{""Id"":""" + USER + @""",""Name"":""Anna""}")
                .OnBody("POST", "/Users/AuthenticateByName", @"{""AccessToken"":""tok-ben"",""User"":{""Id"":""" + ben + @""",""Name"":""Ben""}}")
                .OnBody("GET", path, @"{""Id"":""prefs"",""SortBy"":""Name"",""CustomPrefs"":{""navi.movies.view"":""wide"",""other"":""keep""}}")
                .On("POST", path, null, code: 204);
            var p = Plugin(server);
            Eq(null, await p.SignIn("Ben", ""), "jf prefs: Ben signed in");
            Eq(BASE, p.PreferencesServer, "jf prefs: the server is the configured address");
            var got = await p.SyncPreferences(BASE, ben, new Dictionary<string, string> { ["movies.view"] = "poster", ["movies.size"] = "medium" },
                new Dictionary<string, string> { ["displayName"] = "Benjamin" });
            Eq("displayName=Benjamin,movies.size=medium,movies.view=wide", Text(got), "jf prefs: changes, the server's values, then the defaults");
            foreach (var method in new[] { "GET", "POST" })
            {
                var req = server.Only(method, path);
                Eq("client=navi,userId=" + ben, string.Join(",", req.Params.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value)),
                    "jf prefs: " + method + " for Ben's account, client navi");
                True(req.Headers["Authorization"].EndsWith("Token=\"tok-ben\"", StringComparison.Ordinal), "jf prefs: " + method + " with Ben's own login");
            }
            var post = server.Only("POST", path).Json;
            Eq("Name", post.Str("SortBy"), "jf prefs: the other settings stay");
            var prefs = post.Obj("CustomPrefs");
            Eq("keep", prefs.Str("other"), "jf prefs: another client's value stays");
            Eq("Benjamin", prefs.Str("navi.displayName"), "jf prefs: the name in Navi's namespace");
            Eq("wide", prefs.Str("navi.movies.view"), "jf prefs: the server's view kept");
            Eq("medium", prefs.Str("navi.movies.size"), "jf prefs: a missing value from the defaults");
            Eq(USER, p.Account, "jf prefs: the active account unchanged");
        }
        // readingExistingPreferencesDoesNotRewriteThem
        {
            var server = new FakeServer().OnBody("GET", path, @"{""CustomPrefs"":{""navi.displayName"":"""",""navi.series.size"":""small""}}");
            var p = Plugin(server);
            var got = await p.SyncPreferences(BASE, USER, new Dictionary<string, string> { ["displayName"] = "Legacy" }, new Dictionary<string, string>());
            Eq("displayName=,series.size=small", Text(got), "jf prefs: the server's values win over the defaults");
            Eq("GET", string.Join(",", server.Requests.Select(r => r.Method)), "jf prefs: nothing written when nothing changed");
        }
        // Another server or a foreign id: no request at all.
        {
            var server = new FakeServer();
            var p = Plugin(server);
            await Throws<InvalidOperationException>(() => p.SyncPreferences("http://other.test", USER, null, null), "jf prefs: another server refused");
            await Throws<InvalidOperationException>(() => p.SyncPreferences(BASE, "nope", null, null), "jf prefs: a foreign id refused");
            await Throws<InvalidOperationException>(() => p.SyncPreferences(BASE, ben, null, null), "jf prefs: an account without a login refused");
            Eq(0, server.Requests.Count, "jf prefs: no request for a refused account");
        }
    }

    static string Text(IReadOnlyDictionary<string, string> d) => string.Join(",", d.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value));

    /// <summary>A library that keeps preferences like Jellyfin (in memory) and records each sync.</summary>
    sealed class PrefsLibrary : MediaLibraryBase, ILibraryProfilePreferences
    {
        public readonly ConcurrentDictionary<string, Dictionary<string, string>> Server = new ConcurrentDictionary<string, Dictionary<string, string>>();
        public readonly ConcurrentQueue<string> Syncs = new ConcurrentQueue<string>();
        public volatile bool Fail;

        public override string Id => "prefslib";
        public override string Name => "Bibliothek";
        public override PluginStatus Status() => new PluginStatus(true, "");
        public override string Account => "anna";
        public override Task<IReadOnlyList<LibraryAccount>> Accounts() =>
            Task.FromResult<IReadOnlyList<LibraryAccount>>(new[] { new LibraryAccount("anna", "anna.keller"), new LibraryAccount("ben", "Ben") });
        public override Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5) => Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[0]);

        public string PreferencesServer => "fake://prefs";

        public Task<IReadOnlyDictionary<string, string>> SyncPreferences(string server, string account,
            IReadOnlyDictionary<string, string> defaults, IReadOnlyDictionary<string, string> changes)
        {
            Syncs.Enqueue(account + ":" + Text(changes));
            if (Fail) throw new System.IO.IOException("offline");
            var mine = Server.GetOrAdd(account, _ => new Dictionary<string, string>());
            lock (mine)
            {
                foreach (var k in LibraryProfilePreferences.Keys)
                {
                    if (changes.TryGetValue(k, out var c)) mine[k] = c;
                    else if (!mine.ContainsKey(k) && defaults.TryGetValue(k, out var d)) mine[k] = d;
                }
                return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(mine));
            }
        }
    }

    static void Content()
    {
        using (var b = new ContentBench())
        {
            if (!b.Ready) return;
            var cfg = PluginRegistry.Config;
            // Without a library that keeps preferences (the bench's own): the name stays in this TV's config.
            Eq(null, ProfilePreferences.AccountOf("anna"), "prefs: the bench's library keeps none");
            Profiles.Rename("anna", "  Anna K. ");
            Eq("Anna K.", cfg.ProfileName("anna"), "prefs: without one the name goes to profiles.names");
            Eq("Anna K.", Profiles.DisplayName(new LibraryAccount("anna", "anna.keller")), "prefs: the name given here");
            Profiles.Rename("anna", " ");
            Eq(null, cfg.ProfileName("anna"), "prefs: a blank name removes it");
            Eq("Anna Keller", Profiles.DisplayName(new LibraryAccount("anna", "anna.keller")), "prefs: derived again");

            var lib = new PrefsLibrary();
            var old = b.Demo.Library;
            var oldLook = cfg.LibraryView("movies");
            b.Demo.Library = lib;
            MediaRepo.Trim();
            try
            {
                // A name this TV kept before seeds the server's (a default); reading the profiles syncs every account.
                cfg.SetProfileName("ben", "Benni");
                lib.Server["anna"] = new Dictionary<string, string> { ["displayName"] = "Anna vom Server" };
                var list = Profiles.Read().Result;
                b.Pump(() => cfg.ProfilePreferencesOf(ProfilePreferences.AccountOf("ben").Key).Values.ContainsKey("displayName")
                    && cfg.ProfilePreferencesOf(ProfilePreferences.AccountOf("anna").Key).Values.ContainsKey("displayName"), "prefs: both synced");
                Eq("Benni", lib.Server["ben"]["displayName"], "prefs: this TV's name seeds the server's");
                Eq("Anna vom Server", Profiles.DisplayName(list[0].Account), "prefs: the server's name wins");
                Eq("Anna vom Server", Profiles.RefreshNames().First(p => p.Id == "anna").Name, "prefs: the known profiles follow");
                Eq("Anna", Profiles.ActiveProfile()?.FirstName, "prefs: the active profile's first name (the greeting)");

                // A rename goes to the server; offline it stays pending and shows at once, the next sync sends it.
                lib.Fail = true;
                Profiles.Rename("anna", "Annabelle");
                var key = ProfilePreferences.AccountOf("anna").Key;
                Eq("Annabelle", cfg.ProfilePreferencesOf(key).Pending.TryGetValue("displayName", out var pend) ? pend : null, "prefs: offline, the name pending");
                Eq("Annabelle", Profiles.DisplayName(new LibraryAccount("anna", "anna.keller")), "prefs: the pending name shows at once");
                b.Pump(() => lib.Syncs.Contains("anna:displayName=Annabelle"), "prefs: the rename was sent");
                lib.Fail = false;
                ProfilePreferences.Sync("anna");
                b.Pump(() => cfg.ProfilePreferencesOf(key).Pending.Count == 0, "prefs: confirmed by the next sync");
                Eq("Annabelle", lib.Server["anna"]["displayName"], "prefs: the server has the new name");

                // The overview's look: view and size to the server, the sort stays on this TV.
                var acc = ProfilePreferences.AccountOf();
                ProfilePreferences.SaveView(cfg, acc, "movies",
                    new Dictionary<string, object> { ["view"] = "list", ["size"] = "large", ["sort"] = "added" }, new[] { "view", "size" });
                var local = cfg.LibraryView("movies");
                Eq("added", local?.Str("sort"), "prefs: the sort stays on this TV");
                var view = ProfilePreferences.View(cfg, acc, "movies");
                Eq("list|large|added", view.Str("view") + "|" + view.Str("size") + "|" + view.Str("sort"), "prefs: the look with the profile's view and size");
                b.Pump(() => lib.Server["anna"].TryGetValue("movies.view", out var v) && v == "list", "prefs: the view on the server");
                ProfilePreferences.SelectView("movies", "wide");
                Eq("wide", ProfilePreferences.View(cfg, ProfilePreferences.AccountOf(), "movies").Str("view"), "prefs: the API's view selected");
                b.Pump(() => cfg.ProfilePreferencesOf(key).Pending.Count == 0, "prefs: the view confirmed");
            }
            finally
            {
                b.Demo.Library = old;
                MediaRepo.Trim();
                cfg.SetProfileName("ben", null);
                cfg.SetLibraryView("movies", oldLook);
                foreach (var a in new[] { "anna", "ben" })
                    cfg.ProfilePreferencesOf(new ProfilePreferences.Account(lib, lib.PreferencesServer, a).Key, _ => new Config.ProfilePreferences());
            }
        }
    }
}
