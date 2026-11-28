using System;
using System.Globalization;
using Navi.Core;

namespace Navi
{
    /// <summary>
    /// The UI app's side of the texts: Navi.Core's <see cref="Core.I18n"/> (Android's I18n: res/i18n bundles, the
    /// language from config `ui.language`, fallback to English, then to the key) with what only the app knows, the TV's
    /// system locale and the res folder. <see cref="Load"/> runs once at start, before any page is built; the language
    /// setting is read from config.json before the plugins load it (<see cref="Config.PeekLanguage"/>).
    /// </summary>
    static class I18n
    {
        static string DataDir => Tizen.Applications.Application.Current.DirectoryInfo.Data;

        /// <summary>Reads the texts once, before any page is built.</summary>
        public static void Load()
        {
            Core.I18n.Init(Ui.Res("i18n"), Config.PeekLanguage(DataDir, Diag.Note), SystemLocale(), Diag.Note);
        }

        static string SystemLocale()
        {
            try
            {
                var s = Tizen.System.SystemSettings.LocaleLanguage;
                if (!string.IsNullOrEmpty(s)) return s;
            }
            catch (Exception e) { Diag.Note("i18n: system locale: " + e.Message); }
            try { return CultureInfo.CurrentUICulture.Name; } catch { return null; }
        }

        /// <summary>The text for [key]: current language, English, or the key itself (noted once in /diag).</summary>
        public static string Get(string key) => Core.I18n.Get(key);
    }

    /// <summary>The text helper for the UI: <c>using static Navi.Text;</c> then <c>T("play.recent_on", name)</c>.</summary>
    static class Text
    {
        /// <summary>The localized text for [key] with {0}, {1} … replaced by [args] (other braces stay as they are).</summary>
        public static string T(string key, params object[] args) => Strings.Format(I18n.Get(key), args);
    }
}
