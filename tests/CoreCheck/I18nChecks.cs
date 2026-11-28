using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using static Check;

/// <summary>Navi.Core's I18n (Android's core/I18n.kt): language from the setting or the system, fallbacks, names, dates.</summary>
static class I18nChecks
{
    static long Noon(int y, int m, int d) => new DateTimeOffset(new DateTime(y, m, d, 12, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();

    static void Run()
    {
        var res = Path.Combine(Repo, "src/Navi/res/i18n");
        var logs = new List<string>();
        I18n.Load(res, "", "de_CH.UTF-8", logs.Add);
        Eq("de", I18n.Language, "system de_CH → de");
        Eq("de,en", string.Join(",", I18n.Languages), "languages sorted");
        Eq("Zulassen", I18n.Get("pair.allow"), "German text");
        Eq("Deutsch", I18n.NameOf("de"), "own name");
        Eq("English", I18n.NameOf("en"), "other language's name");
        Eq("xx", I18n.NameOf("xx"), "unknown: the code");
        Eq("26.11.2026", I18n.Date(Noon(2026, 11, 26)), "German date (d.M.yyyy)");
        Eq("de", I18n.Locale.Name, "locale");
        Eq("de", I18n.Resolve(""), "automatic = the system");
        Eq("en", I18n.Resolve("en"), "setting wins");
        Eq("de", I18n.Resolve("fr"), "unknown setting → the system");
        I18n.Load(res, "en", "de_DE", logs.Add);
        Eq("en", I18n.Language, "setting en over the system");
        Eq("Nov 26, 2026", I18n.Date(Noon(2026, 11, 26)), "English date (MMM d, yyyy)");
        I18n.Load(res, "", "fr_FR", logs.Add);
        Eq("en", I18n.Language, "no bundle for the system → English");
        True(logs.Any(l => l.StartsWith("i18n: en (setting '', system 'fr_FR'")), "the choice is logged");

        // Fallbacks: the language, its Tizen file, English (read only when needed), the key (noted once).
        var dir = Path.Combine(Check.Dir, "i18n");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "en.json"), "{\"a\":\"A\",\"b\":\"B\",\"language.name\":\"English\",\"format.date\":\"EEE d\"}");
        File.WriteAllText(Path.Combine(dir, "de.json"), "{\"a\":\"Ä\",\"language.name\":\"Deutsch\",\"format.date\":\"EEEE\"}");
        File.WriteAllText(Path.Combine(dir, "de.tizen.json"), "{\"c\":\"Tizen\"}");
        logs.Clear();
        I18n.Load(dir, "de", null, logs.Add);
        Eq("Ä", I18n.Get("a"), "own language");
        Eq("Tizen", I18n.Get("c"), "the .tizen.json on top");
        Eq("B", I18n.Get("b"), "English for a missing text");
        Eq("zzz", I18n.Get("zzz"), "the key at last");
        I18n.Get("zzz");
        Eq(1, logs.Count(l => l == "i18n: missing zzz"), "a missing key is noted once");
        Eq("Donnerstag", I18n.Date(Noon(2026, 11, 26)), "Java's EEEE = the day's name");
        I18n.Load(dir, "en", null, logs.Add);
        Eq("Thu 26", I18n.Date(Noon(2026, 11, 26)), "Java's EEE = the short name");
        // Init loads once per process: later calls are free.
        I18n.Init(res, "de", null);
        Eq("en", I18n.Language, "Init after a load changes nothing");
        I18n.Load(res, "", "en_US");
    }
}
