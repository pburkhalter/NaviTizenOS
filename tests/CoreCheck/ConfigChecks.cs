using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Navi.Core;
using Navi.Core.Api;
using static Check;

/// <summary>
/// Config v6 (port of Android's data/Config.kt): every key's default against Android's defaults() (Fixtures/
/// android_defaults.json, the platform's differences named below), the accessors' defaults and validation, patches
/// with null, the API's protected keys, listeners, the delayed writes, files kept as .bad-&lt;time&gt;, and the TVs'
/// version 1 files migrated (Fixtures/config_v1_living_room.json + settings_living_room.json like the Q60R's: box on
/// HDMI 4, PS5 on HDMI 3, the Switch with its wake device, own sound levels, German; config_v1_frame.json +
/// settings_frame.json like the Frame's: no inputs, Home Assistant chosen directly, an API address behind a proxy).
/// The fixtures are written from the docs, never read from a TV; ids, pins and client ids are fake.
/// </summary>
static class ConfigChecks
{
    /// <summary>Where Tizen's defaults differ from Android's, and why (a path covers what is below it).</summary>
    static readonly Dictionary<string, string> Platform = new Dictionary<string, string>
    {
        ["watch.apps"] = "Android packages; the TV finds its apps by name (ids differ between TV generations)",
        ["music.apps"] = "Android packages",
        ["box"] = "the Android box's own keys (its input, putting the TV on it); Tizen is standalone: its TV box is a live source",
        ["plugins.samsungtv"] = "host \"\" = this TV itself (Android's box names no TV until one is entered)",
        ["api.enabled"] = "the TV's API is always on",
        ["api.allow"] = "no IP allow-list on the TV",
        ["api.port"] = "8770 (8765 is the developer server)",
    };

    static string Fixture(string name) => Path.Combine(Repo, "tests/CoreCheck/Fixtures", name);

    static string NewDir(string name)
    {
        var d = Path.Combine(Check.Dir, "config-" + name);
        Directory.CreateDirectory(d);
        return d;
    }

    static Dictionary<string, object> D(params (string k, object v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

    static void Run()
    {
        Defaults();
        AccessorDefaults();
        Validation();
        Models();
        Patches();
        ProtectedKeys();
        Listeners();
        KeptAside();
        Migration();
    }

    // ---- defaults ---------------------------------------------------------------------------------------------------

    /// <summary>The marker "$t:key" or "$t:key|arg" as text, recursively.</summary>
    static object Resolve(object v)
    {
        switch (v)
        {
            case string s when s.StartsWith("$t:"):
                var parts = s.Substring(3).Split('|');
                return Strings.T(parts[0], parts.Skip(1).Cast<object>().ToArray());
            case Dictionary<string, object> d: return d.Where(kv => kv.Key != "_comment").ToDictionary(kv => kv.Key, kv => Resolve(kv.Value));
            case List<object> l: return l.Select(Resolve).ToList();
            default: return v;
        }
    }

    static bool Covered(string path) => Platform.Keys.Any(p => path == p || path.StartsWith(p + ".", StringComparison.Ordinal));

    /// <summary>Every leaf of [a] that no platform entry covers equals [b]'s at the same path; arrays are compared whole.</summary>
    static void Compare(string path, Dictionary<string, object> a, Dictionary<string, object> b, string what)
    {
        foreach (var kv in a)
        {
            var p = path.Length == 0 ? kv.Key : path + "." + kv.Key;
            if (Covered(p)) continue;
            if (!b.TryGetValue(kv.Key, out var other)) { Fail(what + ": " + p + " missing"); continue; }
            if (kv.Value is Dictionary<string, object> da && other is Dictionary<string, object> db) Compare(p, da, db, what);
            else Eq(Json.Write(kv.Value), Json.Write(other), what + ": " + p);
        }
    }

    static void Defaults()
    {
        var android = (Dictionary<string, object>)Resolve(Json.Parse(File.ReadAllText(Fixture("android_defaults.json"))));
        var tizen = Config.Defaults();
        Compare("", android, tizen, "Android's default");
        Compare("", tizen, android, "Tizen's default without Android's");
        Eq("[]", Json.Write(tizen["sources"]), "a fresh TV names no inputs");
        True(!tizen.ContainsKey("box") && !tizen.ContainsKey("services"), "no box keys (Tizen is standalone)");
        Eq("", tizen.Obj("plugins").Obj("samsungtv").Str("host"), "the Samsung plugin on this TV");
        Eq(8770.0, tizen.Obj("api")["port"], "API port default");
        True(!tizen.Obj("watch").ContainsKey("apps") && !tizen.Obj("music").ContainsKey("apps"), "no Android packages for the app rows");
        True(!tizen.Obj("api").ContainsKey("enabled") && !tizen.Obj("api").ContainsKey("allow"), "no API switches of the box");
        // Android's defaultKeysMatchTheDefaults: the list of top-level keys matches the defaults.
        Eq(string.Join(",", Config.DefaultKeys.OrderBy(x => x)), string.Join(",", tizen.Keys.OrderBy(x => x)), "DefaultKeys = the defaults' keys");
        Eq(string.Join(",", Config.DefaultPlugins.OrderBy(x => x)), string.Join(",", tizen.Obj("plugins").Keys.OrderBy(x => x)), "DefaultPlugins = the defaults' plugin sections");
        Eq((double)Config.Version, tizen["version"], "defaults at version 6");
        Eq(6, Config.Version, "config version");
        True(!tizen.Obj("plugins").ContainsKey("cec") && !tizen.Obj("plugins").ContainsKey("swisscomtv"), "no box-only plugins");
        // A fresh file is the defaults.
        var cfg = Config.Load(NewDir("fresh"));
        Eq(5, cfg.SoundVolume, "fresh: effects volume 5 (owner 2026-11-27)");
        Eq(10, cfg.MusicVolume, "fresh: music volume 10");
        Eq("", cfg.Language, "fresh: language automatic");
    }

    // ---- accessors --------------------------------------------------------------------------------------------------

    static void AccessorDefaults()
    {
        var cfg = Config.Load(NewDir("accessors"));
        // Without the sections, every accessor gives Android's getter default (the file's defaults are something else).
        cfg.Patch(D(("fairy", null), ("sound", null), ("ui", null), ("start", null), ("watch", null), ("music", null),
            ("home", null), ("box", null), ("tv", null), ("api", null)));
        Eq("", cfg.Language, "language");
        Eq(0, cfg.NavHidden.Count, "nothing hidden");
        Eq("cards", cfg.StartStyle, "start style: live cards by default (owner 2026-11-27)");
        Eq(false, cfg.Demo, "demo off");
        Eq("http://127.0.0.1:8642/", cfg.DemoMedia, "demo media on the Mac's loopback");
        Eq("watch,music,play,apps,home", string.Join(",", cfg.StartPages), "start pages");
        Eq(false, cfg.SetupDone, "setup not done");
        Eq(47.37, cfg.LocationLat, "lat Zurich");
        Eq(8.54, cfg.LocationLon, "lon Zurich");
        Eq("", cfg.LocationName, "no place name");
        Eq(true, cfg.FairyEnabled, "fairy on");
        Eq(true, cfg.FairyLively, "fairy lively");
        Eq(60_000L, cfg.FairyBoredMs, "bored after 60 s");
        Eq(120_000L, cfg.FairyAwayMs, "away after 120 s");
        Eq(true, cfg.SoundEffects, "effects on");
        Eq(5, cfg.SoundVolume, "volume 5 when missing");
        Eq(true, cfg.SoundTick, "tick on");
        Eq(true, cfg.SoundCall, "call on");
        Eq(false, cfg.Music, "music off");
        Eq(10, cfg.MusicVolume, "music volume 10 when missing");
        Eq(null, cfg.MusicName, "no own music");
        Eq("", cfg.AudioLanguage, "audio language: the file's default");
        Eq("default", cfg.SubtitleMode, "subtitle mode");
        Eq("", cfg.SubtitleLanguage, "subtitle language");
        Eq(true, cfg.RememberPerSeries, "remember per series");
        Eq("medium", cfg.SubtitleSize, "subtitle size");
        Eq("none", cfg.SubtitleBackground, "subtitle background");
        Eq("bottom", cfg.SubtitlePosition, "subtitle position");
        Eq(null, cfg.LibraryView("movies"), "no overview look yet");
        Eq("", cfg.WatchLibrary, "library: the first one");
        Eq("", cfg.WatchLiveTv, "live TV: the first one");
        Eq(0, cfg.Apps("watch").Count, "no watch apps");
        Eq("", cfg.HomeWeather, "no weather chosen without home (the home's first)");
        Eq(0, cfg.HomeFavorites.Count, "no favourites");
        Eq(0, cfg.LiveSources().Count, "no live source");
        Eq("", cfg.TvPlugin, "TV plugin: the first one");
        Eq(8770, cfg.ApiPort, "API port");
        Eq("", cfg.ApiUrl, "API address: the LAN address");
        Eq(true, cfg.ApiRest, "REST on");
        Eq(true, cfg.ApiMcp, "MCP on");
        Eq(false, cfg.DebugPerfOverlay, "perf overlay off");
        Eq(true, cfg.PluginEnabled("jellyfin"), "plugins on by default");
        // The next load fills the sections again.
        cfg.Flush();
        var again = Config.Load(Path.Combine(Check.Dir, "config-accessors"));
        Eq("", again.Obj("ui").Str("language"), "a missing section is filled at the next load");
    }

    static void Validation()
    {
        var cfg = Config.Load(NewDir("validation"));
        cfg.StartStyle = "";
        Eq("cards", cfg.StartStyle, "empty start style → cards");
        cfg.StartStyle = "cards";
        Eq("cards", cfg.StartStyle, "cards");
        cfg.SubtitleMode = "x"; cfg.SubtitleSize = "huge"; cfg.SubtitleBackground = "x"; cfg.SubtitlePosition = "top";
        Eq("default|medium|none|bottom", cfg.SubtitleMode + "|" + cfg.SubtitleSize + "|" + cfg.SubtitleBackground + "|" + cfg.SubtitlePosition, "unknown subtitle choices → defaults");
        cfg.SubtitleMode = "forced"; cfg.SubtitleSize = "large"; cfg.SubtitleBackground = "box"; cfg.SubtitlePosition = "raised";
        Eq("forced|large|box|raised", cfg.SubtitleMode + "|" + cfg.SubtitleSize + "|" + cfg.SubtitleBackground + "|" + cfg.SubtitlePosition, "subtitle choices kept");
        cfg.SoundVolume = 150;
        Eq(100, cfg.SoundVolume, "volume at most 100");
        cfg.SoundVolume = -5;
        Eq(0, cfg.SoundVolume, "volume at least 0");
        cfg.Patch(D(("sound", D(("volume", 35.7), ("musicVolume", "50"), ("effects", "false")))));
        Eq(35, cfg.SoundVolume, "a fraction is cut like org.json's optInt");
        Eq(50, cfg.MusicVolume, "a number as text is read");
        Eq(false, cfg.SoundEffects, "\"false\" as text is read");
        cfg.MusicName = new string('x', 100);
        Eq(80, cfg.MusicName.Length, "own music name at most 80 characters");
        cfg.MusicName = "";
        Eq(null, cfg.MusicName, "empty music name removes it");
        True(!cfg.Obj("sound").ContainsKey("musicName"), "musicName removed from the file");
        cfg.Patch(D(("fairy", D(("boredAfter", 1.0), ("awayAfter", 3.0)))));
        Eq(5_000L, cfg.FairyBoredMs, "bored after at least 5 s");
        Eq(10_000L, cfg.FairyAwayMs, "away after at least 10 s");
        cfg.Patch(D(("fairy", D(("boredAfter", "30")))));
        Eq(30_000L, cfg.FairyBoredMs, "seconds as text");
        cfg.Patch(D(("ui", D(("demoMedia", "http://h:1"), ("navHide", new List<object> { "play", "", 3.0 }), ("demo", true)))));
        Eq("http://h:1/", cfg.DemoMedia, "demo media ends in /");
        Eq("play,3", string.Join(",", cfg.NavHidden), "hidden: non-empty strings");
        Eq(true, cfg.Demo, "demo on");
        cfg.Patch(D(("start", new List<object>()), ("location", D(("lat", 46.2), ("lon", "6.1"), ("name", "Genf")))));
        Eq("watch,music,play,apps,home", string.Join(",", cfg.StartPages), "empty start list → the default pages");
        Eq(46.2, cfg.LocationLat, "lat");
        Eq(6.1, cfg.LocationLon, "lon as text");
        Eq("Genf", cfg.LocationName, "place name");
        cfg.Patch(D(("api", D(("port", 80.0), ("url", " https://navi.example/ ")))));
        Eq(8770, cfg.ApiPort, "a privileged port → 8770");
        Eq("https://navi.example", cfg.ApiUrl, "API address trimmed");
        cfg.Patch(D(("api", D(("port", 8765.0)))));
        Eq(8770, cfg.ApiPort, "the developer server's port → 8770");
        cfg.Patch(D(("api", D(("port", 9000.0)))));
        Eq(9000, cfg.ApiPort, "own port");
        cfg.ApiRest = false; cfg.ApiMcp = false;
        Eq("False|False", cfg.ApiRest + "|" + cfg.ApiMcp, "REST and MCP off");
        cfg.HomeFavorites = new List<string> { "light.a", "scene.b", "light.a", "" };
        Eq("light.a,scene.b", string.Join(",", cfg.HomeFavorites), "favourites once each, no empty ids");
        cfg.Patch(D(("plugins", D(("jellyfin", D(("enabled", "false")))))));
        Eq(false, cfg.PluginEnabled("jellyfin"), "plugin off (as text)");
        cfg.Patch(D(("watch", D(("library", "plex")))));
        Eq("plex", cfg.WatchLibrary, "watch.library");
        cfg.SetLibraryView("movies", D(("view", "poster"), ("size", 2.0)));
        Eq("poster", cfg.LibraryView("movies").Str("view"), "overview look kept");
        cfg.LibraryView("movies")["view"] = "list";
        Eq("poster", cfg.LibraryView("movies").Str("view"), "the look is a copy");
        cfg.TvPlugin = Config.TvNone; cfg.DebugPerfOverlay = true; cfg.Language = "de";
        cfg.Flush();
        var back = Config.Load(Path.Combine(Check.Dir, "config-validation"));
        Eq("none|True|de", back.TvPlugin + "|" + back.DebugPerfOverlay + "|" + back.Language, "setters written");
    }

    static void Models()
    {
        var cfg = Config.Load(NewDir("models"));
        cfg.Patch(D(("sources", new List<object>
        {
            D(("id", "ps5"), ("name", "PlayStation 5"), ("hdmi", 3.0), ("color", "#1E3F9A"), ("source", "samsungtv:HDMI3")),
            D(("id", "switch"), ("name", "Nintendo Switch"), ("short", "Switch"), ("caption", ""), ("category", ""), ("wake", "button.switch_2_wake")),
            D(("id", "bd"), ("category", "player"), ("enabled", false), ("color", "nope")),
            D(("name", "no id")),
        })));
        var s = cfg.Sources();
        Eq("ps5,switch,bd", string.Join(",", s.Select(x => x.Id)), "sources without an id are skipped");
        Eq("PlayStation 5", s[0].Short, "short defaults to the name");
        Eq("PlayStation 5", s[0].Caption, "caption defaults to short");
        Eq(3, s[0].Hdmi, "hdmi");
        Eq(unchecked((int)0xFF1E3F9A), s[0].Color, "colour parsed");
        Eq("console", s[0].Category, "category defaults to console");
        Eq("", s[1].Caption, "an empty caption stays empty");
        Eq("console", s[1].Category, "an empty category → console");
        Eq("button.switch_2_wake", s[1].Wake, "wake device");
        Eq("bd", s[2].Name, "name defaults to the id");
        Eq(unchecked((int)0xFF333A55), s[2].Color, "a bad colour → the default");
        Eq(false, s[2].Enabled, "disabled");
        Eq("ps5,switch", string.Join(",", cfg.Consoles().Select(x => x.Id)), "consoles: enabled, category console");
        Eq("Player", ExternalSource.CategoryName("player"), "category name");
        cfg.SetSources(s);
        var round = cfg.Sources();
        Eq(Json.Write(s.Select(x => x.ToJson()).ToList()), Json.Write(round.Select(x => x.ToJson()).ToList()), "sources round trip");
        Eq("#1E3F9A", round[0].ToJson()["color"], "colour written as #RRGGBB");

        cfg.Patch(D(("home", D(("weather", "weather.home"),
            ("scenes", new List<object> { D(("entity", "script.a")), D(("service", "scene.turn_on"), ("label", "B"), ("confirm", true)), D(("label", "nothing")) })))));
        Eq("weather.home", cfg.HomeWeather, "Start's weather (home.weather)");
        var scenes = cfg.HomeScenes();
        Eq(2, scenes.Count, "a scene needs an entity or an action");
        Eq("script.a|auto_awesome||False", scenes[0].Label + "|" + scenes[0].Icon + "|" + scenes[0].Action + "|" + scenes[0].Confirm, "scene defaults");
        Eq("B|scene.turn_on|True", scenes[1].Label + "|" + scenes[1].Action + "|" + scenes[1].Confirm, "scene with an action");
        cfg.SetHomeScenes(scenes);
        Eq(Json.Write(scenes.Select(x => x.ToJson()).ToList()), Json.Write(cfg.HomeScenes().Select(x => x.ToJson()).ToList()), "scenes round trip");
        Eq("", cfg.HomeScenes()[0].Action, "the natural action stays \"\"");
        TilesSeedTheWeather();

        cfg.Patch(D(("watch", D(("apps", new List<object> { D(("pkg", "3201907018807"), ("label", "Netflix")), D(("label", "no pkg")), D(("pkg", "x"), ("activity", "")) })))));
        var apps = cfg.Apps("watch");
        Eq(2, apps.Count, "an app needs a package");
        Eq("Netflix", apps[0].Label, "label override");
        Eq(null, apps[1].Activity, "empty activity → null");
        cfg.SetApps("music", new List<AppRef> { new AppRef("rJeHak5zRg.Spotify") });
        Eq("rJeHak5zRg.Spotify", cfg.Apps("music")[0].Pkg, "music apps");
        Eq("{\"pkg\":\"rJeHak5zRg.Spotify\"}", Json.Write(cfg.Apps("music")[0].ToJson()), "no null fields written");
    }

    // ---- patches, protected keys ------------------------------------------------------------------------------------

    static void Patches()
    {
        var cfg = Config.Load(NewDir("patch"));
        cfg.Patch(O("{\"plugins\":{\"jellyfin\":{\"url\":\"http://jellyfin.test:8096\"}}}"));
        var patch = O("{\"ui\":{\"startStyle\":\"design\"},\"plugins\":{\"jellyfin\":{\"userId\":\"x\"}}}");
        cfg.Patch(patch);
        ((Dictionary<string, object>)patch["ui"])["startStyle"] = "cards";
        Eq("design", cfg.StartStyle, "a patch is copied (changing it later changes nothing)");
        Eq("", cfg.Language, "a patch keeps what it does not name");
        Eq("x", cfg.PluginSetting("jellyfin", "userId"), "deep merge");
        Eq("http://jellyfin.test:8096", cfg.PluginSetting("jellyfin", "url"), "sibling kept");
        cfg.Patch(O("{\"plugins\":{\"jellyfin\":{\"userId\":null}}}"));
        Eq(null, cfg.PluginSetting("jellyfin", "userId"), "null removes");
        var gen = cfg.Generation;
        try { cfg.Patch(D(("version", 1.0), ("ui", D(("startStyle", "cards"))))); Fail("version patch: no exception"); }
        catch (InvalidOperationException e) { Eq("version is set by Navi", e.Message, "version refused (the API answers 400)"); }
        Eq("design", cfg.StartStyle, "a refused patch changes nothing");
        Eq(gen, cfg.Generation, "a refused patch is no change");
        Eq(6.0, cfg.Snapshot()["version"], "version untouched");
        var onDisk = (Dictionary<string, object>)Json.Parse(File.ReadAllText(Path.Combine(Check.Dir, "config-patch", "config.json")));
        Eq("design", onDisk.Obj("ui").Str("startStyle"), "a patch is written at once");
    }

    static void ProtectedKeys()
    {
        // The API's rule (Android's Access.protectedKey, kept by ApiStore with the plugins' declarations): where tokens go and the API's own reach.
        string Key(string json) => ApiStore.ProtectedKey(O(json), PluginRegistry.ProtectedKeys);
        Eq("api", Key("{\"api\":{\"rest\":false}}"), "api.* protected");
        Eq("plugins.jellyfin.url", Key("{\"plugins\":{\"jellyfin\":{\"url\":\"http://evil\"}}}"), "an address is protected");
        Eq("plugins.samsungtv.ipCertSha256", Key("{\"plugins\":{\"samsungtv\":{\"ipCertSha256\":\"00\"}}}"), "a pin is protected");
        Eq("plugins", Key("{\"plugins\":null}"), "removing all plugins is protected");
        Eq("plugins.jellyfin", Key("{\"plugins\":{\"jellyfin\":null}}"), "removing a plugin's section is protected");
        Eq(null, Key("{\"ui\":{\"startStyle\":\"design\"},\"plugins\":{\"jellyfin\":{\"userId\":\"x\"}}}"), "other keys pass");
    }

    // ---- listeners and writes ---------------------------------------------------------------------------------------

    static void Listeners()
    {
        var dir = NewDir("listeners");
        var a = Config.Load(dir);
        var b = Config.Load(dir);
        var owner = new object();
        int heard = 0, other = 0;
        a.OnChange(owner, () => heard++);
        a.OnChange(new object(), () => other++);
        var gen = a.Generation;
        a.StartStyle = "design";
        Eq(1, heard, "a setter tells the listeners");
        True(a.Generation > gen, "generation grows with a change");
        True(a.Unsaved, "a setter's write waits");
        True(!File.ReadAllText(Path.Combine(dir, "config.json")).Contains("\"design\""), "not written at once");
        Thread.Sleep(Config.SaveDelayMs + 400);
        True(!a.Unsaved && File.ReadAllText(Path.Combine(dir, "config.json")).Contains("\"design\""), "written shortly after");
        a.SetupDone = true;
        Eq(1, heard, "setup.done is written, not announced");
        a.Flush();
        True(File.ReadAllText(Path.Combine(dir, "config.json")).Contains("\"done\":true"), "flush writes at once");
        a.ClearListeners(owner);
        a.Language = "de";
        Eq(1, heard, "cleared listeners hear nothing");
        Eq(2, other, "only the owner's listeners are cleared");
        a.Flush();
        // A change of the other process reaches the listeners when it is read.
        int seen = 0;
        b.OnChange(owner, () => seen++);
        b.Refresh();
        Eq(1, seen, "a change read from disk tells the listeners");
        Eq("de", b.Language, "the other process's change read");
        b.Refresh();
        Eq(1, seen, "nothing new: no call");
        // A burst writes at most SaveMaxDelayMs after its first change (a held slider), not only after the last one.
        var file = Path.Combine(dir, "config.json");
        var before = File.ReadAllText(file);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long firstWrite = -1;
        for (int i = 0; i < 30 && firstWrite < 0; i++)
        {
            a.SoundVolume = 50 + i;
            Thread.Sleep(100);
            if (File.ReadAllText(file) != before) firstWrite = sw.ElapsedMilliseconds;
        }
        True(firstWrite >= Config.SaveMaxDelayMs - 200 && firstWrite < Config.SaveMaxDelayMs + 600,
            "a burst is written once, " + Config.SaveMaxDelayMs + " ms after its first change (" + firstWrite + " ms)");
        a.Flush();
        Eq(a.SoundVolume, Config.Load(dir).SoundVolume, "the burst's last value written");
        // Listeners on a dispatcher (the UI's main thread).
        var posted = new List<Action>();
        Config.Dispatch = posted.Add;
        try
        {
            int late = 0;
            a.OnChange(owner, () => late++);
            a.SoundTick = true;
            Eq(0, late, "with a dispatcher the listeners run there");
            foreach (var p in posted.ToList()) p();
            Eq(1, late, "posted listener ran");
        }
        finally { Config.Dispatch = null; }
        a.Flush();
        True(!Directory.GetFiles(dir, "*.tmp").Any(), "no temporary files left");
    }

    static void KeptAside()
    {
        var dir = NewDir("bad");
        var f = Path.Combine(dir, "config.json");
        File.WriteAllText(f, "{\"version\":6,\"ui\":");
        var logs = new List<string>();
        var cfg = Config.Load(dir, logs.Add);
        var bad = Directory.GetFiles(dir, "config.json.bad-*");
        Eq(1, bad.Length, "a config that does not parse is kept aside");
        True(bad.Length == 1 && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(bad[0]), "^config\\.json\\.bad-[0-9]{13}$"), "named .bad-<epoch ms>");
        Eq("{\"version\":6,\"ui\":", bad.Length == 1 ? File.ReadAllText(bad[0]) : "", "its content untouched");
        Eq("watch,music,play,apps,home", string.Join(",", cfg.StartPages), "the defaults instead");
        Eq(6.0, ((Dictionary<string, object>)Json.Parse(File.ReadAllText(f)))["version"], "a new file at version 6");
        True(logs.Any(l => l.Contains("does not parse") && l.Contains(".bad-")), "logged");

        var s = Path.Combine(dir, "secrets.json");
        File.WriteAllText(s, "{\"jellyfin.token\":");
        var secrets = Secrets.Load(dir);
        var badS = Directory.GetFiles(dir, "secrets.json.bad-*");
        Eq(1, badS.Length, "secrets that do not parse are kept aside");
        Eq("", secrets.Get("jellyfin.token"), "no secret from a broken file");
        secrets.Set("x.token", "fake-x");
        Eq("fake-x", Secrets.Load(dir).Get("x.token"), "a new secrets file");
        Eq("{\"jellyfin.token\":", badS.Length == 1 ? File.ReadAllText(badS[0]) : "", "the broken file is never written over");
        Eq(true, secrets.Has("x.token"), "Has");
    }

    // ---- migration ----------------------------------------------------------------------------------------------------

    static string MigrateDir(string name, string config, string settings)
    {
        var dir = NewDir(name);
        File.Copy(Fixture(config), Path.Combine(dir, "config.json"));
        if (settings != null) File.Copy(Fixture(settings), Path.Combine(dir, "settings.json"));
        return dir;
    }

    static void Migration()
    {
        // The living room (Q60R).
        var dir = MigrateDir("living-room", "config_v1_living_room.json", "settings_living_room.json");
        Eq("de", Config.PeekLanguage(dir), "before the migration the language comes from settings.json");
        var logs = new List<string>();
        var cfg = Config.Load(dir, logs.Add);
        var disk = (Dictionary<string, object>)Json.Parse(File.ReadAllText(Path.Combine(dir, "config.json")));
        Eq(6.0, disk["version"], "living room: version 6 on disk");
        True(logs.Any(l => l.Contains("migrated from version 1 to 6")), "living room: migration logged");
        Eq(0, Directory.GetFiles(dir, "*.bad-*").Length, "living room: migrated, not kept aside");
        Eq(File.ReadAllText(Fixture("config_v1_living_room.json")), File.ReadAllText(Path.Combine(dir, "config.v1.json")),
            "living room: the version 1 file is kept as config.v1.json");
        True(File.Exists(Path.Combine(dir, "settings.json")), "settings.json left for older builds");
        Eq("de", cfg.Language, "living room: language from settings.json → ui.language");
        True(cfg.SetupDone, "living room: a TV that ran Navi before counts as set up (no wizard after the update)");
        Eq("de", Config.PeekLanguage(dir), "after the migration the language comes from the config");
        // Tizen is standalone (owner 2026-11-27): the box on HDMI 4 became the live source „TV-Box“, first.
        var src = cfg.Sources();
        Eq("live,ps5,switch,xbox", string.Join(",", src.Select(x => x.Id)), "living room: its sources and the TV box");
        Eq("live|TV-Box|samsungtv:HDMI4|4", src[0].Category + "|" + src[0].Name + "|" + src[0].Source + "|" + src[0].Hdmi, "living room: the TV box as live source on HDMI 4");
        Eq("samsungtv:HDMI3", src[1].Source, "living room: PS5 on HDMI 3");
        Eq("button.switch_2_wake", src[2].Wake, "living room: the Switch's wake device");
        Eq(false, src[3].Enabled, "living room: Xbox off");
        True(!disk.ContainsKey("box") && !disk.ContainsKey("services") && !disk.Obj("plugins").ContainsKey("navibox"), "living room: the box's keys gone");
        Eq("ps5,switch", string.Join(",", cfg.Consoles().Select(x => x.Id)), "living room: consoles");
        Eq("weather.forecast_home", cfg.HomeWeather, "living room: its weather tile became Start's weather (the tiles are gone, 2026-11-28)");
        True(!disk.Obj("home").ContainsKey("tiles"), "living room: no tiles on disk");
        Eq("light.living_room", string.Join(",", cfg.HomeFavorites), "living room: its other tile became a favourite (Start's mini tile stays)");
        Eq("Moodlight,Gute Nacht", string.Join(",", cfg.HomeScenes().Select(x => x.Label)), "living room: its scenes");
        Eq(true, cfg.HomeScenes()[1].Confirm, "living room: confirm kept");
        Eq("00000000000000000000000000000000", cfg.PluginSetting("jellyfin", "userId"), "living room: plugin settings kept");

        Eq("0123456789abcdef0123456789abcdef", cfg.PluginSetting("spotify", "clientId"), "living room: Spotify client id kept");
        Eq("", cfg.PluginSetting("samsungtv", "host"), "living room: this TV");

        Eq(35, cfg.SoundVolume, "living room: its volume");
        Eq(true, cfg.Music, "living room: its music switch");
        Eq(10, cfg.MusicVolume, "living room: the music level it played at (not a fresh file's 20)");
        Eq("cards|True", cfg.StartStyle + "|" + cfg.FairyEnabled, "living room: new keys at their defaults");
        Eq("de", disk.Obj("ui").Str("language"), "living room: ui gets the defaults with its language");
        Eq(8770, cfg.ApiPort, "living room: API port");
        Eq(true, cfg.ApiRest && cfg.ApiMcp, "living room: REST and MCP on");
        True(Config.DefaultKeys.All(disk.ContainsKey), "living room: every v6 key on disk");
        var first = Json.Write(cfg.Snapshot());
        var logs2 = new List<string>();
        var again = Config.Load(dir, logs2.Add);
        Eq(first, Json.Write(again.Snapshot()), "living room: a second load changes nothing");
        var file = Path.Combine(dir, "config.json");
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, old);
        Config.Load(dir);
        Eq(old, File.GetLastWriteTimeUtc(file), "living room: a third load does not write the file");
        // A fresh TV (no Jellyfin, no Home Assistant section): the file is written once, not at every start of both processes.
        var fresh = Path.Combine(Check.Dir, "config-fresh-twice");
        Directory.CreateDirectory(fresh);
        Config.Load(fresh);
        var freshFile = Path.Combine(fresh, "config.json");
        File.SetLastWriteTimeUtc(freshFile, old);
        Config.Load(fresh);
        Eq(old, File.GetLastWriteTimeUtc(freshFile), "fresh TV: a second load does not write the file");
        True(!logs2.Any(l => l.Contains("migrated")), "living room: migrated once");

        // The bedroom Frame.
        dir = MigrateDir("frame", "config_v1_frame.json", "settings_frame.json");
        cfg = Config.Load(dir);
        Eq(0, cfg.Sources().Count, "Frame: no consoles and no live source (no box on it)");
        Eq("", cfg.Language, "Frame: language automatic");
        Eq(5, cfg.SoundVolume, "Frame: no sound settings → the defaults (effects 5, owner 2026-11-27)");
        Eq(10, cfg.MusicVolume, "Frame: music level 10");
        Eq("https://navi-bedroom.example", cfg.ApiUrl, "Frame: API address kept");
        Eq(8770, cfg.ApiPort, "Frame: API port default");
        Eq("", cfg.HomeWeather, "Frame: its only tile was a light: no weather chosen (the home's first)");
        Eq("light.licht_schlafzimmer", string.Join(",", cfg.HomeFavorites), "Frame: its light became a favourite");
        True(!File.ReadAllText(Path.Combine(dir, "config.json")).Contains("\"tiles\""), "Frame: the tiles gone from the file");
        True(!File.ReadAllText(Path.Combine(dir, "config.json")).Contains("navibox"), "Frame: the box's services gone");

        // A version 1 TV whose config.json went missing keeps its language.
        dir = NewDir("only-settings");
        File.Copy(Fixture("settings_living_room.json"), Path.Combine(dir, "settings.json"));
        Eq("de", Config.Load(dir).Language, "no config.json: the language from settings.json");
        // A file with the keys of the old design (2026-11-28: one design) loads as it is; Navi reads none of them.
        dir = NewDir("old-design");
        File.WriteAllText(Path.Combine(dir, "config.json"), "{\"version\":6,\"background\":\"custom\",\"backgroundStamp\":7," +
            "\"ui\":{\"theme\":\"navi\",\"nav\":\"rail\",\"startStyle\":\"pills\"},\"watch\":{\"liveView\":\"list\"}}");
        cfg = Config.Load(dir);
        Eq("pills|custom", cfg.StartStyle + "|" + cfg.Snapshot().Str("background"), "old design: its keys stay as they are");
        Eq("", cfg.Language, "old design: language automatic");
        Eq(Config.Version, (int)(double)cfg.Snapshot()["version"], "a v6 file is not migrated");
    }

    /// <summary>Owner 2026-11-28 (Android ebf7e69's ConfigTest): the tiles go; an old file's first weather tile becomes Start's weather once.</summary>
    static void TilesSeedTheWeather()
    {
        var old = J("{\"home\":{\"tiles\":[{\"entity\":\"light.a\",\"icon\":\"lightbulb\"},{\"entity\":\"weather.forecast_home\"},{\"entity\":\"weather.other\"}],\"scenes\":[]}}");
        True(Config.SeedFromTiles(old), "seed: tiles found");
        Eq("weather.forecast_home", old.Obj("home").Str("weather"), "seed: the first weather tile");
        True(!old.Obj("home").ContainsKey("tiles"), "seed: the tiles go");
        True(!Config.SeedFromTiles(old), "seed: once");
        var chosen = J("{\"home\":{\"weather\":\"weather.x\",\"tiles\":[{\"entity\":\"weather.y\"}]}}");
        True(Config.SeedFromTiles(chosen), "seed: tiles beside a chosen weather");
        Eq("weather.x", chosen.Obj("home").Str("weather"), "seed: a chosen weather stays");
        var none = J("{\"home\":{\"tiles\":[{\"entity\":\"light.a\"}]}}");
        True(Config.SeedFromTiles(none), "seed: tiles without a weather");
        True(!none.Obj("home").ContainsKey("weather"), "seed: no weather from a light");
        True(!Config.SeedFromTiles(J("{}")), "seed: nothing without home");
        TilesSeedTheFavorites();
    }

    /// <summary>
    /// Owner 2026-11-28 („da waren doch buttons vorgesehen“; Android 4c43097's ConfigTest): without favourites the other
    /// tiles become them, in order.
    /// </summary>
    static void TilesSeedTheFavorites()
    {
        var old = J("{\"home\":{\"tiles\":[{\"entity\":\"light.licht\",\"icon\":\"lightbulb\"},{\"entity\":\"weather.home\",\"icon\":\"partly_cloudy_day\"},"
            + "{\"entity\":\"light.mood\"},{\"entity\":\"climate.ac\"},{\"entity\":\"input_boolean.away\"},{\"entity\":\"light.licht\"},"
            + "{\"label\":\"no entity\"},{\"entity\":\"switch.a\"},{\"entity\":\"switch.b\"},{\"entity\":\"switch.c\"}],\"scenes\":[]}}");
        True(Config.SeedFromTiles(old), "seed favourites: tiles found");
        Eq("light.licht,light.mood,climate.ac,input_boolean.away,switch.a,switch.b", Favs(old), "seed favourites: the other tiles in order, each once, at most six");
        Eq("weather.home", old.Obj("home").Str("weather"), "seed favourites: the weather tile is the weather, no favourite");
        var empty = J("{\"home\":{\"tiles\":[{\"entity\":\"light.a\"}],\"favorites\":[]}}");
        True(Config.SeedFromTiles(empty), "seed favourites: an empty list");
        Eq("light.a", Favs(empty), "seed favourites: an empty list counts as none");
        var chosen = J("{\"home\":{\"tiles\":[{\"entity\":\"light.a\"},{\"entity\":\"light.b\"}],\"favorites\":[\"scene.x\"]}}");
        True(Config.SeedFromTiles(chosen), "seed favourites: tiles beside favourites");
        Eq("scene.x", Favs(chosen), "seed favourites: chosen favourites stay as they are");
        var weatherOnly = J("{\"home\":{\"tiles\":[{\"entity\":\"weather.home\"}]}}");
        True(Config.SeedFromTiles(weatherOnly), "seed favourites: only a weather tile");
        True(!weatherOnly.Obj("home").ContainsKey("favorites"), "seed favourites: no favourites from a weather");
        var noTiles = J("{\"home\":{\"scenes\":[],\"favorites\":[]}}");
        True(!Config.SeedFromTiles(noTiles), "seed favourites: no tiles, no change");
        Eq("{\"scenes\":[],\"favorites\":[]}", Json.Write(noTiles.Obj("home")), "seed favourites: no tiles, home untouched");
    }

    static Dictionary<string, object> J(string json) => (Dictionary<string, object>)Json.Parse(json);

    static string Favs(Dictionary<string, object> o) =>
        o.Obj("home").TryGetValue("favorites", out var f) && f is List<object> l ? string.Join(",", l) : "";
}
