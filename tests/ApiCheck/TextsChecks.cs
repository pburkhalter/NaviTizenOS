using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using static Check;

/// <summary>The texts the API, the phone page and the TV's own screens use: both languages, placeholders, the language choice.</summary>
static class TextsChecks
{
    static void Run()
    {
        var dir = Path.Combine(Repo, "src/Navi/res/i18n");
        var de = TextBundle.Load(dir, null, "de_CH.UTF-8");
        Eq("de", de.Language, "system locale de_CH → de");
        Eq("Zulassen", de.Get("pair.allow"), "German pairing text");
        Eq("en", TextBundle.Load(dir, null, "fr_FR").Language, "unknown language → English");
        // The setting wins: config ui.language (version 6), or version 1's settings.json until the config is migrated.
        var data = Path.Combine(Check.Dir, "texts");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), "{\"language\":\"en\"}");
        Eq("en", TextBundle.Load(dir, data, "de_DE").Language, "settings.json override wins (version 1)");
        File.WriteAllText(Path.Combine(data, "config.json"), "{\"version\":6,\"ui\":{\"language\":\"\"}}");
        Eq("de", TextBundle.Load(dir, data, "de_DE").Language, "config ui.language wins over settings.json (version 6)");
        File.WriteAllText(Path.Combine(data, "config.json"), "{\"version\":6,\"ui\":{\"language\":\"en\"}}");
        Eq("en", TextBundle.Load(dir, data, "de_DE").Language, "config ui.language override wins");
        Eq("„A“ (1.2.3.4) möchte Navi steuern.", de.T("pair.request", new object[] { "A", "1.2.3.4" }), "placeholders");
        // Every key the API and the TV's new screens use exists in both languages (generated + Tizen's own file) with the
        // same placeholders.
        var enJ = TextBundle.ReadTexts(dir, "en");
        var deJ = TextBundle.ReadTexts(dir, "de");
        foreach (var k in new[] { "web.title", "web.pin.intro", "web.pin.where", "web.pin.label", "web.intro", "web.copy", "web.copied", "web.save", "web.saved",
            "web.session_expired", "web.unknown_service", "web.action_done", "web.not_open", "web.wrong_pin", "web.back_to_setup", "web.tv.all_done",
            "web.tv.open", "web.tv.scan", "web.tv.saved", "web.home.badge", "web.home.setup_first", "web.home.no_answer", "web.home.intro", "web.home.weather",
            "web.home.saved", "pair.title", "pair.subtitle", "pair.hint", "pair.allow", "pair.deny", "pair.expired", "pair.request", "pair.done",
            "pair.unnamed", "phone.title", "phone.subtitle", "settings.cat.clients", "settings.clients.note", "settings.clients.none", "settings.clients.since",
            "settings.info.api", "settings.info.mcp", "settings.info.tls", "settings.info.no_tls", "settings.cat.general", "settings.cat.services_access", "settings.cat.system",
            "settings.section.language", "settings.language.label", "settings.language_auto_is", "settings.cat.setup", "settings.section.ui",
            "settings.section.start", "settings.sounds.music_sub", "settings.remove",
            "settings.remove_confirm", "settings.section.api", "settings.section.navi",
            "phone.service_off", "web.music.intro_tv", "web.wake.title", "web.home.favorites", "common.removed", "common.ready", "common.next", "home.title", "home.scenes" })
        {
            True(enJ.ContainsKey(k), "en has " + k);
            True(deJ.ContainsKey(k), "de has " + k);
            if (enJ.ContainsKey(k) && deJ.ContainsKey(k))
                Eq(Placeholders(enJ[k]), Placeholders(deJ[k]), "placeholders of " + k);
        }
        Eq(enJ.Count, deJ.Count, "en and de have the same number of keys");
        foreach (var k in enJ.Keys) if (!deJ.ContainsKey(k)) Fail("de misses " + k);
    }

    static string Placeholders(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, "\\{[0-9]\\}").Select(m => m.Value).OrderBy(x => x));
}
