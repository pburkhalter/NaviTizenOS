using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using static Check;

/// <summary>Android's ConfigPatchTest, case by case (app/src/test/…/data/ConfigPatchTest.kt).</summary>
static class ConfigPatchChecks
{
    static string Problem(string json) => ConfigPatch.Problem(O(json));

    static void Run()
    {
        // patchesThatMayBeApplied. The keys.map cases pass on the TV too: a Samsung TV has no Menu key of Navi's, so
        // Android's KeyRules check does not exist here and `keys` is only stored.
        Eq(null, Problem("{\"ui\":{\"startStyle\":\"design\"}}"), "may: ui.startStyle");
        Eq(null, Problem("{\"keys\":{\"enabled\":true}}"), "may: keys.enabled");
        Eq(null, Problem("{\"keys\":{\"map\":null}}"), "may: keys.map null");
        Eq(null, Problem("{\"keys\":{\"map\":[{\"code\":3,\"short\":\"navi:live\",\"long\":\"live\"}]}}"), "may: keys.map rules");
        Eq(null, Problem("{\"keys\":null}"), "may: keys null");
        Eq(null, Problem("{\"start\":[\"watch\",\"music\",\"play\",\"home\",\"settings\"]}"), "may: start's pages");
        Eq(null, Problem("{\"start\":[]}"), "may: start empty");
        Eq(null, Problem("{\"start\":null}"), "may: start null");

        // startListsPagesOnly (Android's text): a section or an unknown key would be dropped without a word.
        Eq("start: 'live' is not a page Start can show (sections but movies and series open from Ansehen); possible: " +
            "watch, movies, series, music, play, apps, home, settings",
            Problem("{\"start\":[\"watch\",\"live\"]}"), "refused: a section in start");
        True(Problem("{\"start\":[\"start\"]}") != null, "refused: start itself");
        True(Problem("{\"start\":[\"nope\"]}") != null, "refused: an unknown key");
        True(Problem("{\"start\":\"watch\"}") != null, "refused: not a list");
        True(Problem("{\"start\":[1]}") != null, "refused: not a text");

        // Scenes go through the home plugin's rule (security review 2026-11-28); the index names the entry.
        System.Func<string, string, string> rule = (a, e) => a == "lock.unlock" ? "no" : null;
        Eq(null, ConfigPatch.Problem(O("{\"home\":{\"scenes\":[{\"service\":\"script.turn_on\",\"entity\":\"script.a\"}]}}"), rule), "may: a scene the home runs");
        Eq("home.scenes[1]: no", ConfigPatch.Problem(O("{\"home\":{\"scenes\":[{\"entity\":\"script.a\"},{\"service\":\"lock.unlock\",\"entity\":\"lock.d\"}]}}"), rule),
            "refused: a scene the home does not run");
        Eq(null, ConfigPatch.Problem(O("{\"home\":{\"scenes\":[{\"service\":\"lock.unlock\"}]}}")), "without a home plugin's rule: nothing to ask");
        // Android's ConfigPatch.sceneProblem, its texts: a list of objects, each with its entity.
        Eq("home.scenes[0]: entity missing", ConfigPatch.Problem(O("{\"home\":{\"scenes\":[{\"service\":\"script.turn_on\"}]}}"), rule), "refused: a scene without its entity");
        Eq("home.scenes[1]: must be an object with label and entity", ConfigPatch.Problem(O("{\"home\":{\"scenes\":[{\"entity\":\"script.a\"},\"x\"]}}"), rule),
            "refused: a scene that is no object");
        Eq("home.scenes: must be a list of scenes", ConfigPatch.SceneProblem(O("{\"home\":{\"scenes\":\"x\"}}"), rule), "refused: scenes that are no list");
        Eq(null, ConfigPatch.SceneProblem(O("{\"home\":{\"scenes\":null}}"), rule), "may: scenes removed");
        Eq(null, ConfigPatch.SceneProblem(O("{\"home\":{\"favorites\":[]}}"), rule), "may: home without scenes");

        // refusedPatches: a version that would migrate the config again never gets stored. (Android's three keys.map
        // refusals check its Menu key rules: no counterpart on the TV.)
        True(Problem("{\"version\":1}") != null, "refused: version 1");
        True(Problem("{\"version\":null}") != null, "refused: version null");

        // mergeKeepsWhatThePatchDoesNotName
        var dst = O("{\"ui\":{\"startStyle\":\"cards\",\"language\":\"de\"},\"start\":[\"watch\"],\"plugins\":{\"jellyfin\":{\"url\":\"u\",\"userId\":\"x\"}}}");
        int wrapped = 0;
        ConfigPatch.Merge(dst, O("{\"ui\":{\"startStyle\":\"design\"},\"start\":[\"music\",\"play\"],\"plugins\":{\"jellyfin\":{\"userId\":null}},\"home\":{\"tiles\":[]}}"),
            o => { wrapped++; return o; });
        Eq("design", dst.Obj("ui").Str("startStyle"), "merge: startStyle replaced");
        Eq("de", dst.Obj("ui").Str("language"), "merge: language kept");
        Eq(2, dst.Arr("start").Count, "merge: array replaced");
        Eq("u", dst.Obj("plugins").Obj("jellyfin").Str("url"), "merge: url kept");
        Eq(false, dst.Obj("plugins").Obj("jellyfin").ContainsKey("userId"), "merge: null removes");
        Eq(true, dst.ContainsKey("home"), "merge: new object added");
        // Only objects new to the document are wrapped (Android: guarded by the config's lock; here: copied).
        Eq(1, wrapped, "merge: only new objects wrapped");
        // Without a wrapper a new object is a copy: the patch and the document share nothing.
        var src = O("{\"home\":{\"tiles\":[]}}");
        var doc = new Dictionary<string, object>();
        ConfigPatch.Merge(doc, src);
        ((Dictionary<string, object>)src["home"])["scenes"] = new List<object>();
        Eq(false, doc.Obj("home").ContainsKey("scenes"), "merge: new objects are copies");

        // defaultKeysMatchTheDefaults: ConfigChecks.Defaults (needs the texts of the defaults, which Check loads).
        Eq(string.Join(",", Config.DefaultKeys.OrderBy(x => x)), string.Join(",", Config.Defaults().Keys.OrderBy(x => x)), "default keys = the defaults' keys");
        Eq((double)Config.Version, Config.Defaults()["version"], "defaults at the current version");
        Eq(false, Config.Defaults().ContainsKey("box"), "no box keys: the Android box's own (Tizen is standalone)");
        Eq(false, Config.Defaults().Obj("plugins").ContainsKey("cec"), "no cec plugin");
    }
}
