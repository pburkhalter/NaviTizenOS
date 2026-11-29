using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Navi.Core
{
    /// <summary>
    /// UI texts in several languages (Android's core/I18n.kt): one flat JSON object per language (key → text) in
    /// res/i18n, &lt;lang&gt;.json generated from the Android app's bundles plus &lt;lang&gt;.tizen.json with Tizen's own
    /// keys (<see cref="TextBundle.ReadTexts"/>). <see cref="Init"/> loads the language once: the setting (config
    /// `ui.language`, "" = automatic; <see cref="Config.PeekLanguage"/> reads it before the config is loaded), else the
    /// system language if a bundle exists, else English. A missing key falls back to English (read only when first
    /// needed), then to the key (noted once). The UI app's I18n hands in the TV's system locale and the res folder.
    /// </summary>
    public static class I18n
    {
        public const string Fallback = "en";

        static readonly object sync = new object();
        static volatile Dictionary<string, string> texts = new Dictionary<string, string>();
        static volatile Dictionary<string, string> english;
        static readonly HashSet<string> missing = new HashSet<string>();
        static readonly Dictionary<string, string> names = new Dictionary<string, string>();
        static string dir, system;
        static Action<string> log;
        static bool loaded;

        /// <summary>The language the texts were loaded in ("en", "de" …).</summary>
        public static string Language { get; private set; } = Fallback;

        /// <summary>Available languages (res/i18n/&lt;lang&gt;.json; a .tizen.json belongs to its language), sorted.</summary>
        public static IReadOnlyList<string> Languages { get; private set; } = new[] { Fallback };

        /// <summary>Culture of <see cref="Language"/>, for number and date formatting.</summary>
        public static CultureInfo Locale
        {
            get
            {
                try { return CultureInfo.GetCultureInfo(Language); }
                catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
            }
        }

        /// <summary>
        /// Loads the texts for [setting] ("" = the system language [systemLocale]) from [i18nDir], once per process:
        /// later calls are free. A changed setting applies at the next start, so all texts on screen stay in one language.
        /// </summary>
        public static void Init(string i18nDir, string setting, string systemLocale, Action<string> log = null)
        {
            lock (sync)
            {
                if (loaded) return;
                Load(i18nDir, setting, systemLocale, log);
            }
        }

        /// <summary>Loads the texts again (a process that follows a language changed elsewhere, the checks).</summary>
        public static void Load(string i18nDir, string setting, string systemLocale, Action<string> log = null)
        {
            lock (sync)
            {
                I18n.log = log;
                dir = i18nDir;
                system = systemLocale;
                var langs = TextBundle.Languages(i18nDir, log);
                Languages = langs.Count > 0 ? langs : new List<string> { Fallback };
                var lang = Resolve(setting);
                var t = TextBundle.ReadTexts(i18nDir, lang, log);
                english = lang == Fallback ? t : null;
                texts = t;
                Language = lang;
                lock (missing) missing.Clear();
                lock (names) names.Clear();
                loaded = true;
                log?.Invoke($"i18n: {lang} (setting '{setting}', system '{systemLocale}', available {string.Join(",", Languages)}): {t.Count} texts");
            }
        }

        /// <summary>The text for [key]: current language, English, or the key itself (noted once).</summary>
        public static string Get(string key)
        {
            if (texts.TryGetValue(key, out var s) || English().TryGetValue(key, out s)) return s;
            lock (missing) if (missing.Add(key)) log?.Invoke("i18n: missing " + key);
            return key;
        }

        /// <summary>A language's own name ("English", "Deutsch") from its bundle's `language.name`; the code if it has none.</summary>
        public static string NameOf(string lang)
        {
            if (lang == Language && texts.TryGetValue("language.name", out var n)) return n;
            lock (names)
            {
                if (names.TryGetValue(lang, out n)) return n;
                n = dir != null && TextBundle.ReadTexts(dir, lang, log).TryGetValue("language.name", out var own) && own.Length > 0 ? own : lang;
                names[lang] = n;
                return n;
            }
        }

        /// <summary>[ms] as a local date in the current language (pattern `format.date` of the core bundle, Java's letters).</summary>
        public static string Date(long ms)
        {
            var t = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
            try { return t.ToString(DotNetPattern(Get("format.date")), Locale); }
            catch (FormatException) { return t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        }

        /// <summary>
        /// [ms] as a local date in the pattern of text [key] (Java's letters, as <see cref="Date"/>): „14. Jan.“ for
        /// <c>format.day_month</c>; <see cref="Date"/> when the pattern does not parse.
        /// </summary>
        public static string Format(long ms, string key)
        {
            var t = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
            try { return t.ToString(DotNetPattern(Get(key)), Locale); }
            catch (FormatException) { return Date(ms); }
        }

        /// <summary>The language a setting ("" = automatic) stands for: an available bundle, else English.</summary>
        public static string Resolve(string setting) =>
            Strings.MatchLanguage(setting, Languages) ?? Strings.MatchLanguage(system, Languages) ?? Fallback;

        static Dictionary<string, string> English()
        {
            var e = english;
            if (e != null) return e;
            lock (sync)
            {
                if (english == null) english = dir != null ? TextBundle.ReadTexts(dir, Fallback, log) : new Dictionary<string, string>();
                return english;
            }
        }

        /// <summary>
        /// A SimpleDateFormat pattern ("d.M.yyyy", "MMM d, yyyy", "EEEE") as .NET's: the letters the bundles use mean the
        /// same, but for the day names (E → ddd/dddd) and a single letter (a standard format in .NET).
        /// </summary>
        static string DotNetPattern(string java)
        {
            var sb = new StringBuilder(java.Length + 4);
            for (int i = 0; i < java.Length; i++)
            {
                if (java[i] == '\'')
                {
                    int end = java.IndexOf('\'', i + 1);
                    if (end < 0) end = java.Length - 1;
                    sb.Append(java, i, end - i + 1);
                    i = end;
                }
                else if (java[i] == 'E')
                {
                    int j = i;
                    while (j < java.Length && java[j] == 'E') j++;
                    sb.Append(j - i >= 4 ? "dddd" : "ddd");
                    i = j - 1;
                }
                else sb.Append(java[i]);
            }
            return sb.Length == 1 ? "%" + sb : sb.ToString();
        }
    }
}
