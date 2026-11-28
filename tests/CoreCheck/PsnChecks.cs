using System;
using System.Linq;
using Navi.Core;
using Navi.Core.Plugins.Psn;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// PlayStation: play times, the NPSSO, the login code, titles and presence from sample answers; the login's end and
/// status from the kept NPSSO (Android 3337ec8: the login lasts as long as the NPSSO, not the refresh token's 10 days).
/// No network: only what the plugin decides from its settings and secrets.
/// </summary>
static class PsnChecks
{
    static void Run()
    {
        Eq(13736L, PsnPlugin.Minutes("PT228H56M33S"), "psn minutes");
        Eq(1560L, PsnPlugin.Minutes("P1DT2H"), "psn minutes with days");
        Eq(-1L, PsnPlugin.Minutes(""), "psn minutes empty");
        var npsso = new string('a', 30) + new string('B', 30) + "1234";
        Eq(npsso, PsnPlugin.ExtractNpsso("{\"npsso\":\"" + npsso + "\"}"), "psn npsso from page");
        Eq(null, PsnPlugin.ExtractNpsso("{\"npsso\":\"short\"}"), "psn short npsso");
        Eq("v3.AbC", PsnPlugin.CodeFromRedirect("com.scee.psxandroid.scecompcall://redirect/?code=v3.AbC&cid=1"), "psn code");
        var titles = PsnPlugin.ParseTitles(O(@"{""titles"":[{""titleId"":""PPSA1"",""name"":""Astro Bot"",""imageUrl"":""https://image.api.playstation.com/a.png"",
            ""lastPlayedDateTime"":""2026-11-20T19:12:00.000Z"",""playDuration"":""PT12H3M""}]}"));
        Eq("Astro Bot", titles[0].Name, "psn title"); Eq(723L, titles[0].PlayMinutes, "psn play time");
        Eq(new DateTimeOffset(2026, 11, 20, 19, 12, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), titles[0].LastPlayed, "psn last played");
        var pres = PsnPlugin.ParsePresence(O(@"{""basicPresence"":{""primaryPlatformInfo"":{""onlineStatus"":""online"",""platform"":""PS5""},
            ""gameTitleInfoList"":[{""npTitleId"":""PPSA2"",""titleName"":""Gran Turismo 7"",""conceptIconUrl"":""icon""}]}}"));
        Eq("Gran Turismo 7", pres.Playing?.Name, "psn presence"); Eq(true, pres.Online, "psn presence online"); Eq("PS5", pres.Device, "psn presence platform");
        Eq("icon", pres.Playing?.ImageUrl, "psn presence icon");
        Eq(null, PsnPlugin.ParsePresence(O("{\"basicPresence\":{}}")).Playing, "psn no presence");
        Eq(false, PsnPlugin.ParsePresence(O("{\"basicPresence\":{\"primaryPlatformInfo\":{\"onlineStatus\":\"offline\"}}}")).Online, "psn offline (Android: the platform's status only)");
        Eq(null, PsnPlugin.ParsePresence(O("{}")), "psn no basic presence");
        LoginExpiry(npsso);
    }

    /// <summary>The login's end (loginExpires) and its lines on the phone page and in the status.</summary>
    static void LoginExpiry(string npsso)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), day = 86_400_000L;
        var host = new AccountFakes.Host();
        var psn = new PsnPlugin();
        psn.Init(host);
        var st = host.Settings("psn");
        Eq(T("psn.status.no_npsso"), psn.Status().Text, "psn never signed in");
        Eq(null, psn.LoginExpires(), "psn: no login, no end");

        // A kept NPSSO with Sony's date: that date, also while the 10-day refresh token runs out sooner.
        host.Secrets["psn.npsso"] = npsso;
        host.Secrets["psn.refresh"] = "refresh-test";
        st["npssoExpires"] = now + 58 * day;
        st["refreshExpires"] = now + 9 * day;
        Eq((long?)(now + 58 * day), psn.LoginExpires(), "psn: the NPSSO's date, not the refresh token's");
        Eq(T("psn.status.signed_in"), psn.Status().Text, "psn signed in");
        var steps = psn.PhoneSteps();
        True(steps.Any(s => s is PhoneStep.Done d && d.Value == T("psn.phone.signed_in_until", I18n.Date(now + 58 * day))), "psn phone: valid until the NPSSO's date");
        True(steps.Any(s => s is PhoneStep.Text t && t.Value.StartsWith(T("psn.phone.renews"))), "psn phone: renews by itself");

        // The NPSSO kept, its date unknown (missing after a renewal): no end yet, never the refresh token's 10 days.
        st.Remove("npssoExpires");
        Eq(null, psn.LoginExpires(), "psn: NPSSO kept, date unknown");
        True(psn.PhoneSteps().Any(s => s is PhoneStep.Done d && d.Value == T("psn.phone.signed_in")), "psn phone: signed in without a date");

        // Without an NPSSO only the refresh token's date is left.
        host.Secrets.Remove("psn.npsso");
        Eq((long?)(now + 9 * day), psn.LoginExpires(), "psn: without the NPSSO the refresh token's date");
        Eq(true, psn.Status().Ready, "psn: the refresh token alone still works");

        // Both ran out: "expired" (the NPSSO's date passed), not "never signed in".
        host.Secrets["psn.npsso"] = npsso;
        st["npssoExpires"] = now - day;
        st["refreshExpires"] = now - day;
        Eq(T("psn.status.expired"), psn.Status().Text, "psn expired");
        True(!psn.PhoneSteps().Any(s => s is PhoneStep.Done), "psn phone: no 'signed in' line when expired");
        Eq("ps5", psn.SourceIds.Single(), "psn source default");
    }
}
