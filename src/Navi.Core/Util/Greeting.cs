using static Navi.Core.Strings;

namespace Navi.Core.Util
{
    /// <summary>Start's greeting by time of day (Android's util/Greeting.kt).</summary>
    public static class Greeting
    {
        /// <summary>5–10 morning, 11–16 day, 17–23 evening, else night.</summary>
        public static string Title(int hour)
        {
            if (hour >= 5 && hour <= 10) return T("start.greeting.morning");
            if (hour >= 11 && hour <= 16) return T("start.greeting.day");
            if (hour >= 17 && hour <= 23) return T("start.greeting.evening");
            return T("start.greeting.night");
        }
    }
}
