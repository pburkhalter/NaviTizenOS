using Navi.Core;

namespace Navi
{
    /// <summary>The UI's text helper (src/Navi/I18n.cs, whose file also reads Tizen's settings) for the UI files linked here.</summary>
    static class Text
    {
        public static string T(string key, params object[] args) => Strings.Format(I18n.Get(key), args);
    }
}
