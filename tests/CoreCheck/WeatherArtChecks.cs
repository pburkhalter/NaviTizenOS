using System;
using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Data;
using static Check;

/// <summary>
/// Start's weather pictures (owner 2026-11-28, Data/WeatherArt): the 16 ids, the defaults, the file names the phone page
/// understands, the picture check by the first bytes, own pictures under stamped names (the newest counts, the one before
/// stays, the rest go) and their removal; Navi's own night (Sun.IsNight).
/// </summary>
static class WeatherArtChecks
{
    static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F' };
    static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 };

    static void Run()
    {
        Ids();
        Names();
        Pictures();
        Own();
        Night();
    }

    static void Ids()
    {
        Eq(16, WeatherArt.Ids.Count, "weather: 16 ids");
        Eq("day-clear,day-partly-cloudy,day-cloudy,day-fog,day-rain,day-sleet,day-snow,day-thunder", string.Join(",", WeatherArt.Ids.Take(8)), "weather: the day's ids first");
        Eq("night-thunder", WeatherArt.Ids[15], "weather: the night's last");
        Eq("night-partly-cloudy", WeatherArt.Id(WeatherCondition.PartlyCloudy, true), "weather: id of a condition by night");
        Eq("asset:weather/day-fog.jpg", WeatherArt.Default("day-fog"), "weather: the default picture is an asset");
        foreach (var id in WeatherArt.Ids)
            True(File.Exists(Path.Combine(Check.Repo, "src/Navi/res/weather", id + ".jpg")), "weather: res/weather/" + id + ".jpg ships");
        True(!WeatherArt.IsId("day-tornado") && !WeatherArt.IsId(null), "weather: no other ids");
    }

    static void Names()
    {
        Eq("day-clear", WeatherArt.Match("tag-sonnig.png"), "weather name: tag-sonnig");
        Eq("night-clear", WeatherArt.Match("Nacht-Klar.JPG"), "weather name: case-insensitive, klar");
        Eq("day-clear", WeatherArt.Match("tag-klar.jpeg"), "weather name: tag-klar is clear too");
        Eq("night-partly-cloudy", WeatherArt.Match("nacht-teilbewoelkt.png"), "weather name: teilbewoelkt");
        Eq("day-sleet", WeatherArt.Match("tag-schneeregen.webp"), "weather name: schneeregen (not schnee)");
        Eq("night-thunder", WeatherArt.Match("night-thunder.png"), "weather name: an id itself");
        Eq("day-rain", WeatherArt.Match(" day-rain "), "weather name: without an extension, trimmed");
        Eq(null, WeatherArt.Match("bern.png"), "weather name: unknown");
        Eq(null, WeatherArt.Match("tag-heiter.png"), "weather name: an unknown word");
        Eq(16 + 18, WeatherArt.Aliases.Count, "weather names: the ids and 18 German names");
    }

    static void Pictures()
    {
        var dir = Path.Combine(Check.Dir, "wx-pictures");
        Directory.CreateDirectory(dir);
        string F(string name, byte[] b) { var f = Path.Combine(dir, name); File.WriteAllBytes(f, b); return f; }
        True(WeatherArt.IsPicture(F("a.jpg", Jpeg)), "weather picture: a JPEG");
        True(WeatherArt.IsPicture(F("b.png", Png)), "weather picture: a PNG");
        True(!WeatherArt.IsPicture(F("c.txt", System.Text.Encoding.ASCII.GetBytes("<html>"))), "weather picture: not text");
        True(!WeatherArt.IsPicture(F("d.bin", new byte[] { 0xFF, 0xD8 })), "weather picture: too short");
        True(!WeatherArt.IsPicture(Path.Combine(dir, "missing.jpg")), "weather picture: no file");
    }

    static void Own()
    {
        var data = Path.Combine(Check.Dir, "wx-data");
        Directory.CreateDirectory(data);
        string Upload() { var f = Path.Combine(Check.Dir, "wx-upload-" + Guid.NewGuid().ToString("N") + ".tmp"); File.WriteAllBytes(f, Jpeg); return f; }
        Eq(0, WeatherArt.Own(data).Count, "weather own: none at first");
        var up = Upload();
        WeatherArt.Save(data, "day-clear", up);
        True(!File.Exists(up), "weather own: the upload was taken over");
        var first = WeatherArt.Own(data)["day-clear"];
        True(Path.GetFileName(first).StartsWith("day-clear.", StringComparison.Ordinal) && first.EndsWith(".jpg", StringComparison.Ordinal),
            "weather own: stored under a stamped name (DALi keeps a picture by its path)");
        WeatherArt.Save(data, "day-clear", Upload());
        var second = WeatherArt.Own(data)["day-clear"];
        True(second != first, "weather own: a new upload has a new name");
        True(File.Exists(first), "weather own: the one before stays (a card may still show it)");
        WeatherArt.Save(data, "day-clear", Upload());
        True(!File.Exists(first), "weather own: older ones go");
        WeatherArt.Save(data, "night-rain", Upload());
        Eq("day-clear,night-rain", string.Join(",", WeatherArt.Own(data).Keys.OrderBy(k => k)), "weather own: one per id");
        File.WriteAllBytes(Path.Combine(data, "weather", "bern.jpg"), Jpeg);
        Eq(2, WeatherArt.Own(data).Count, "weather own: a file of no id is left out");
        try { WeatherArt.Save(data, "day-tornado", Upload()); Fail("weather own: an unknown id is refused"); }
        catch (ArgumentException) { Pass(); }
        Eq(1, WeatherArt.Remove(data, "night-rain"), "weather own: one removed");
        Eq("day-clear", string.Join(",", WeatherArt.Own(data).Keys), "weather own: the other stays");
        WeatherArt.Save(data, "day-fog", Upload());
        Eq(2, WeatherArt.Remove(data), "weather own: every own one removed");
        Eq(0, WeatherArt.Own(data).Count, "weather own: the defaults again");
        True(File.Exists(Path.Combine(data, "weather", "bern.jpg")), "weather own: other files are not touched");
    }

    static void Night()
    {
        // Zurich: the sun is up at noon and down at 23:00 every day of the year; above the polar circle in December it never rises.
        foreach (var month in new[] { 1, 6, 12 })
        {
            var noon = new DateTimeOffset(2026, month, 15, 12, 0, 0, TimeSpan.FromHours(1));
            var late = new DateTimeOffset(2026, month, 15, 23, 0, 0, TimeSpan.FromHours(1));
            True(!Sun.IsNight(noon, Config.DefaultLat, Config.DefaultLon), "sun: day at noon in month " + month);
            True(Sun.IsNight(late, Config.DefaultLat, Config.DefaultLon), "sun: night at 23:00 in month " + month);
        }
        True(Sun.IsNight(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.FromHours(1)), 78.2, 15.6), "sun: polar night at noon");
        True(!Sun.IsNight(new DateTimeOffset(2026, 6, 21, 0, 30, 0, TimeSpan.FromHours(2)), 78.2, 15.6), "sun: midnight sun");
        // Android's WeatherArtTest: the rise cut towards zero makes this midnight-sun day 1439 minutes long.
        True(!Sun.IsNight(new DateTimeOffset(2026, 6, 21, 23, 50, 0, TimeSpan.FromHours(2)), 78.2, 40), "sun: midnight sun, a 1439-minute day");
    }
}
