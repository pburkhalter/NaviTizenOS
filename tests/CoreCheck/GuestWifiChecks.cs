using System;
using System.IO;
using Navi.Core;
using static Check;

/// <summary>Android's GuestWifiTest (f542272) and the guests' Wi-Fi name in the config (`guests.ssid`).</summary>
static class GuestWifiChecks
{
    static void Run()
    {
        // theFormatPhonesJoinFrom
        Eq("WIFI:T:WPA;S:Zuhause-Gäste;P:sonnenschein;;", GuestWifi.QrText("Zuhause-Gäste", "sonnenschein"), "guest wifi: WPA");
        Eq("WIFI:T:nopass;S:Cafe;;", GuestWifi.QrText("Cafe", ""), "guest wifi: open");
        Eq(null, GuestWifi.QrText("", "whatever1"), "guest wifi: no name, no code");

        // specialCharactersAreEscaped: each of ; , : \ " behind a backslash.
        Eq("WIFI:T:WPA;S:a\\;b\\,c;P:p\\:w\\\\d\\\"x1;;", GuestWifi.QrText("a;b,c", "p:w\\d\"x1"), "guest wifi: escaped");

        // whatMayBeStored
        Eq(null, GuestWifi.Problem("Netz", "12345678"), "guest wifi: may: name and password");
        Eq(null, GuestWifi.Problem("Netz", ""), "guest wifi: may: open network");
        Eq("ssid", GuestWifi.Problem("", "12345678"), "guest wifi: no name");
        Eq("ssid", GuestWifi.Problem(new string('x', 33), "12345678"), "guest wifi: name over 32 bytes");
        Eq("ssid", GuestWifi.Problem(new string('ä', 17), "12345678"), "guest wifi: 32 bytes counted in UTF-8");
        Eq("password", GuestWifi.Problem("Netz", "kurz"), "guest wifi: password too short");
        Eq("password", GuestWifi.Problem("Netz", new string('x', 64)), "guest wifi: password too long");

        // passwordSaveCanSwitchAnOpenNetworkToProtected
        Func<string> unused = () => throw new InvalidOperationException("unused");
        Eq("new-password", GuestWifi.PasswordForSave("new-password", true, unused), "guest wifi save: entered wins over open");
        Eq("new-password", GuestWifi.PasswordForSave("new-password", false, unused), "guest wifi save: entered");
        Eq("", GuestWifi.PasswordForSave("", true, unused), "guest wifi save: open");
        Eq("old-password", GuestWifi.PasswordForSave("", false, () => "old-password"), "guest wifi save: kept");

        // The name in the config, the password only a secret's name (never a config key).
        Eq("guests.wifi", GuestWifi.Secret, "guest wifi: the secret's name");
        var dir = Path.Combine(Check.Dir, "guests");
        Directory.CreateDirectory(dir);
        var cfg = Config.Load(dir);
        Eq("", cfg.GuestSsid, "guests.ssid: unset");
        cfg.GuestSsid = "Gäste";
        cfg.Flush();
        Eq("Gäste", Config.Load(dir).GuestSsid, "guests.ssid: kept");
        True(!File.ReadAllText(Path.Combine(dir, "config.json")).Contains("wifi"), "guests: no password key in the config");
    }
}
