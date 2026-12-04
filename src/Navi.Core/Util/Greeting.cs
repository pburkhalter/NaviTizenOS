using static Navi.Core.Strings;

namespace Navi.Core.Util
{
    /// <summary>
    /// Start's greeting by time of day (Android's util/Greeting.kt), with the active profile's first name when there is one
    /// (owner 2026-11-29, Android de75b56): „Guten Morgen, Patrik.“; without a profile (no media library, the guest)
    /// „Guten Abend.“. The night greets like the evening when it has a name.
    /// </summary>
    public static class Greeting
    {
        /// <summary>5–10 morning, 11–16 day, 17–23 evening, else night; [name] (the first name, blank = none) goes with it.</summary>
        public static string Title(int hour, string name = null)
        {
            var n = name?.Trim() ?? "";
            if (hour >= 5 && hour <= 10) return n.Length == 0 ? T("start.greeting.morning") : T("start.greeting.morning_name", n);
            if (hour >= 11 && hour <= 16) return n.Length == 0 ? T("start.greeting.day") : T("start.greeting.day_name", n);
            if (hour >= 17 && hour <= 23) return n.Length == 0 ? T("start.greeting.evening") : T("start.greeting.evening_name", n);
            return n.Length == 0 ? T("start.greeting.night") : T("start.greeting.night_name", n);
        }
    }
}
