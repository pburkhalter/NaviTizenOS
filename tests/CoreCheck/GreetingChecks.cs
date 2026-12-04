using Navi.Core;
using Navi.Core.Util;
using static Check;

/// <summary>
/// Start's greeting by the hour (Android's util/Greeting.kt: its ranges, hour by hour) and with the first name (Android's
/// GreetingTest, de75b56: the name's key per range, blank = none).
/// </summary>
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

        // theHourAndTheName: the night greets like the evening; null and blank are no name.
        Eq(Strings.T("start.greeting.morning_name", "Patrik"), Greeting.Title(7, "Patrik"), "morning with the name");
        Eq(Strings.T("start.greeting.day_name", "Patrik"), Greeting.Title(12, "Patrik"), "day with the name");
        Eq(Strings.T("start.greeting.evening_name", "Patrik"), Greeting.Title(20, "Patrik"), "evening with the name");
        Eq(Strings.T("start.greeting.night_name", "Patrik"), Greeting.Title(2, "Patrik"), "night with the name");
        Eq(Strings.T("start.greeting.night_name", "Patrik"), Greeting.Title(2, " Patrik "), "the name trimmed");
        Eq("Good evening.", Greeting.Title(21, null), "no name: the hour's greeting");
        Eq("Good morning.", Greeting.Title(6, " "), "a blank name is none");
    }
}
