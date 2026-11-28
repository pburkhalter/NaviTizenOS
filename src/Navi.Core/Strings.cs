using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Navi.Core
{
    /// <summary>
    /// Texts of the plugins (status lines, setup steps, tile states). The keys live with the UI texts in the app's
    /// res/i18n (see <see cref="TextBundle"/>); the app sets <see cref="Translate"/> to its own lookup at start. Plugins
    /// use <c>using static Navi.Core.Strings;</c> then <c>T("spotify.status.signed_in")</c>.
    /// </summary>
    public static class Strings
    {
        /// <summary>key, positional arguments → text. Default (no app): the key itself.</summary>
        public static Func<string, object[], string> Translate = (key, args) => key;

        public static string T(string key, params object[] args) => Translate(key, args ?? Array.Empty<object>());

        /// <summary>[template] with {0}, {1} … replaced by [args] (other braces stay as they are).</summary>
        public static string Format(string template, object[] args)
        {
            var s = template ?? "";
            if (args == null || args.Length == 0 || s.IndexOf('{') < 0) return s;
            var sb = new StringBuilder(s.Length + 16);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '{')
                {
                    int j = i + 1, n = 0;
                    while (j < s.Length && s[j] >= '0' && s[j] <= '9' && j - i < 4) n = n * 10 + (s[j++] - '0');
                    if (j > i + 1 && j < s.Length && s[j] == '}' && n < args.Length)
                    {
                        sb.Append(Convert.ToString(args[n], CultureInfo.InvariantCulture));
                        i = j;
                        continue;
                    }
                }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        /// <summary>"de_DE", "de-CH.UTF-8", "DE" → "de" if it is one of [available] (a regional one such as "pt-br" first).</summary>
        public static string MatchLanguage(string code, IEnumerable<string> available)
        {
            if (string.IsNullOrEmpty(code)) return null;
            var list = available as ICollection<string> ?? new List<string>(available);
            var c = code.Split('.', '@')[0].Replace('_', '-').ToLowerInvariant();
            if (list.Contains(c)) return c;
            c = c.Split('-')[0];
            return list.Contains(c) ? c : null;
        }
    }

    /// <summary>
    /// UI texts of one language with English as fallback, for the background service (status lines, the phone setup
    /// page); the UI app's I18n reads the same files through <see cref="Languages"/> and <see cref="ReadTexts"/>. A
    /// language is two files in res/i18n: &lt;lang&gt;.json, generated from the Android app's bundles by
    /// tools/i18n_sync.py, and &lt;lang&gt;.tizen.json with Tizen's own keys, read after it. The language: the setting in the
    /// data folder's config.json (ui.language, "" = automatic; <see cref="Config.PeekLanguage"/>), else the TV's
    /// system language, else English.
    /// </summary>
    public sealed class TextBundle
    {
        public const string Fallback = "en";
        const string TizenSuffix = ".tizen";
        readonly Dictionary<string, string> texts, fallback;
        public string Language { get; }

        TextBundle(string lang, Dictionary<string, string> texts, Dictionary<string, string> fallback)
        { Language = lang; this.texts = texts; this.fallback = fallback; }

        /// <summary>The languages in [i18nDir] ("en.json" → "en"; "en.tizen.json" belongs to "en"), sorted.</summary>
        public static List<string> Languages(string i18nDir, Action<string> log = null)
        {
            var langs = new List<string>();
            try
            {
                foreach (var f in Directory.GetFiles(i18nDir, "*.json"))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (!name.EndsWith(TizenSuffix, StringComparison.Ordinal)) langs.Add(name);
                }
            }
            catch (Exception e) { log?.Invoke("i18n: " + e.Message); }
            langs.Sort(StringComparer.Ordinal);
            return langs;
        }

        /// <summary>One language's texts: &lt;lang&gt;.json, then &lt;lang&gt;.tizen.json on top (a missing file adds nothing).</summary>
        public static Dictionary<string, string> ReadTexts(string i18nDir, string lang, Action<string> log = null)
        {
            var d = new Dictionary<string, string>();
            foreach (var name in new[] { lang, lang + TizenSuffix })
            {
                var path = Path.Combine(i18nDir, name + ".json");
                try
                {
                    if (name != lang && !File.Exists(path)) continue;
                    if (Json.Parse(File.ReadAllText(path)) is Dictionary<string, object> o)
                        foreach (var kv in o) if (kv.Value is string s) d[kv.Key] = s;
                }
                catch (Exception e) { log?.Invoke("i18n " + name + ": " + e.Message); }
            }
            return d;
        }

        public static TextBundle Load(string i18nDir, string dataDir, string systemLocale, Action<string> log = null)
        {
            var langs = Languages(i18nDir, log);
            var setting = Config.PeekLanguage(dataDir, log);
            var lang = Strings.MatchLanguage(setting, langs) ?? Strings.MatchLanguage(systemLocale, langs) ?? Fallback;
            var fb = ReadTexts(i18nDir, Fallback, log);
            return new TextBundle(lang, lang == Fallback ? fb : ReadTexts(i18nDir, lang, log), fb);
        }

        public string Get(string key) => texts.TryGetValue(key, out var s) || fallback.TryGetValue(key, out s) ? s : key;

        public string T(string key, object[] args) => Strings.Format(Get(key), args);
    }
}
