using Navi.Core;
using Navi.Core.Util;
using static Check;

/// <summary>Start's greeting by the hour (Android's util/Greeting.kt has no test; its ranges, hour by hour).</summary>
static class GreetingChecks
{
    static void Run()
    {
        for (int h = 0; h < 24; h++)
        {
            string title = h >= 5 && h <= 10 ? "start.greeting.morning" : h >= 11 && h <= 16 ? "start.greeting.day" : h >= 17 ? "start.greeting.evening" : "start.greeting.night";
            Eq(Strings.T(title), Greeting.Title(h), "title at " + h);
        }
        Eq("Good morning.", Greeting.Title(5), "5 is morning");
        Eq("Hello.", Greeting.Title(11), "11 is day");
        Eq("Good evening.", Greeting.Title(17), "17 is evening");
        Eq(Strings.T("start.greeting.night"), Greeting.Title(4), "4 is night");
    }
}
