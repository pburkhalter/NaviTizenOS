using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Navi.Core
{
    /// <summary>
    /// The TVs' older files. Android keeps a file below version 6 aside and starts from its defaults (every box has been
    /// at version 6 since 2026-11-21); the TVs' files are migrated instead, because what hangs on each TV's inputs
    /// lives there (sources[] with their wake devices), with the Zuhause tiles and scenes, the plugins' addresses and the
    /// sounds. Since 2026-11-27 (owner: „Die Tizen-App ist komplett eigenständig“) the Navi box's keys go
    /// (<see cref="Standalone"/>). Tizen's version 1 kept the language apart, in the data
    /// folder's settings.json ({"language": "de"}); version 6 keeps it as ui.language like Android.
    /// </summary>
    public sealed partial class Config
    {
        const string SettingsFile = "settings.json";

        /// <summary>Top-level objects of version 1 merged into the defaults (the TV's keys win); every other key is taken whole.</summary>
        static readonly string[] MergedOnMigration = { "ui", "watch", "api" };

        /// <summary>
        /// The language setting before the config is loaded (the texts load first, as in Android's Config.load): a
        /// version 6 config.json's ui.language, else the version 1 setting in settings.json; "" = automatic.
        /// </summary>
        public static string PeekLanguage(string dir, Action<string> log = null)
        {
            if (string.IsNullOrEmpty(dir)) return "";
            try
            {
                var text = FileSync.Read(Path.Combine(dir, "config.json"));
                if (text != null && Json.Parse(text) is Dictionary<string, object> o && AsLong(o.TryGetValue("version", out var v) ? v : null, 1) >= Version)
                    return AsString(o.Obj("ui") is Dictionary<string, object> ui && ui.TryGetValue("language", out var l) ? l : null, "");
            }
            catch (FormatException) { } // Load keeps it aside; the version 1 setting (if any) is the best guess meanwhile
            return SettingsLanguage(dir, log) ?? "";
        }

        /// <summary>Version 1's language in settings.json, or null when there is none.</summary>
        static string SettingsLanguage(string dir, Action<string> log)
        {
            var text = FileSync.Read(Path.Combine(dir, SettingsFile));
            if (text == null) return null;
            try { return Json.Parse(text) is Dictionary<string, object> o && o.TryGetValue("language", out var l) ? AsString(l, "") : null; }
            catch (FormatException e) { log?.Invoke("settings.json: " + e.Message); return null; }
        }

        /// <summary>The defaults of a fresh file (none, or kept aside); a language from version 1's settings.json stays.</summary>
        static Dictionary<string, object> Fresh(string dir, Action<string> log)
        {
            var d = Defaults();
            var lang = SettingsLanguage(dir, log);
            if (!string.IsNullOrEmpty(lang)) ((Dictionary<string, object>)d["ui"])["language"] = lang;
            return d;
        }

        /// <summary>
        /// A file below version 6 (Tizen's version 1) → version 6: the defaults with every key of the old file on top
        /// ("ui", "watch" and "api" merged, the rest taken whole: sources, home, plugins, sound …; the box's keys then go,
        /// <see cref="Standalone"/>), the
        /// language from settings.json. A file without "sound" gets the defaults' levels, which are the accessors' own
        /// since 2026-11-27 (the levels the TV played at). settings.json is left as it is (older builds read it).
        /// </summary>
        static Dictionary<string, object> Migrate(Dictionary<string, object> old, string dir, Action<string> log)
        {
            long from = AsLong(old.TryGetValue("version", out var v) ? v : null, 1);
            var d = Defaults();
            foreach (var kv in old)
            {
                if (kv.Key == "version") continue;
                if (Array.IndexOf(MergedOnMigration, kv.Key) >= 0 && kv.Value is Dictionary<string, object> o)
                    foreach (var x in o) Section(d, kv.Key)[x.Key] = x.Value;
                else d[kv.Key] = kv.Value;
            }
            // A TV that ran Navi before is set up: its first start after the update must not open the wizard.
            Section(d, "setup")["done"] = true;
            var lang = SettingsLanguage(dir, log);
            if (lang != null) Section(d, "ui")["language"] = lang;
            log?.Invoke("config: migrated from version " + from + " to " + Version + (lang != null ? " (language '" + lang + "' from settings.json)" : ""));
            return d;
        }

        /// <summary>The Spotify settings of the box's app as the fallback (gone with the box).</summary>
        static readonly string[] SpotifyBoxKeys = { "boxDevice", "boxDeviceName" };

        /// <summary>
        /// Tizen is standalone (owner 2026-11-27: no connection with the Android box): a file from the time the Navi box
        /// served this TV loses the box's keys — "services" (who served what), "box", plugins.navibox and the box's Spotify
        /// device — and the box's input (box.source) becomes a source of category live, „TV-Box“ on that input, unless one is
        /// set up already: the living-room TV keeps its Live-TV (switching to the box like to a console). Inputs, tiles,
        /// scenes and the other plugins' settings stay. True when something changed.
        /// </summary>
        static bool Standalone(Dictionary<string, object> o, Action<string> log)
        {
            bool changed = false;
            if (o.TryGetValue("box", out var b))
            {
                var input = b is Dictionary<string, object> box ? box.Str("source") : "";
                var sources = o.TryGetValue("sources", out var sv) && sv is List<object> l ? l : new List<object>();
                bool hasLive = sources.OfType<Dictionary<string, object>>().Any(x => x.Str("category") == ExternalSource.Live);
                if (input.Length > 0 && !hasLive)
                {
                    var m = Regex.Match(input, "(?i)hdmi\\s*(\\d+)");
                    sources.Insert(0, new ExternalSource
                    {
                        Id = sources.OfType<Dictionary<string, object>>().Any(x => x.Str("id") == "live") ? "tvbox" : "live",
                        Category = ExternalSource.Live, Name = "TV-Box", Short = "TV-Box", Caption = "TV-Box", Source = input,
                        Hdmi = m.Success ? int.Parse(m.Groups[1].Value) : 0, Color = unchecked((int)0xFF2E4A78),
                    }.ToJson());
                    o["sources"] = sources;
                    log?.Invoke("config: the box's input " + input + " is the live source „TV-Box“ now");
                }
                o.Remove("box");
                changed = true;
            }
            if (o.Remove("services")) changed = true;
            if (o.TryGetValue("plugins", out var pv) && pv is Dictionary<string, object> plugins)
            {
                if (plugins.Remove("navibox")) changed = true;
                if (plugins.TryGetValue("spotify", out var sp) && sp is Dictionary<string, object> spotify)
                    foreach (var k in SpotifyBoxKeys) if (spotify.Remove(k)) changed = true;
            }
            if (changed) log?.Invoke("config: the Navi box's keys removed (Tizen is standalone)");
            return changed;
        }
    }
}
