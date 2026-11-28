using System;
using System.Linq;
using Navi.Core;
using Navi.Core.Plugins.Nintendo;
using static Check;
using static Navi.Core.Strings;

/// <summary>Nintendo: the session code from the login link, the play history, and the login's end and wording (no network).</summary>
static class NintendoChecks
{
    static void Run()
    {
        Eq("eyJabc.def", NintendoPlugin.SessionCode("npf5c38e31cd085304b://auth#session_state=x&session_token_code=eyJabc.def&state=y"), "nintendo code");
        Eq(null, NintendoPlugin.SessionCode("https://example.com"), "nintendo wrong link");
        var hist = NintendoPlugin.ParseHistory(O(@"{""playHistories"":[
            {""titleId"":""1"",""titleName"":""Old"",""lastPlayedAt"":""2026-01-01T10:00:00+09:00"",""totalPlayedMinutes"":30},
            {""titleId"":""2"",""titleName"":""New"",""imageUrl"":""img"",""lastPlayedAt"":""2026-11-01T10:00:00+09:00"",""totalPlayedMinutes"":600},
            {""titleId"":""3"",""titleName"":""Unknown""}]}"));
        Eq("New", hist[0].Name, "nintendo newest first"); Eq(600L, hist[0].PlayMinutes, "nintendo minutes");
        Eq(null, hist[1].ImageUrl, "nintendo: no image is null");
        Eq(null, hist[2].PlayMinutes, "nintendo: no play time is unknown");
        Eq(null, hist[2].LastPlayed, "nintendo: no date is unknown");

        var host = new AccountFakes.Host();
        var nintendo = new NintendoPlugin();
        nintendo.Init(host);
        Eq(T("nintendo.status.signed_out"), nintendo.Status().Text, "nintendo signed out");
        Eq(null, nintendo.LoginExpires(), "nintendo: no end before a login");
        var steps = nintendo.PhoneSteps();
        True(!steps.Any(s => s is PhoneStep.Done), "nintendo phone: not signed in");
        True(steps.OfType<PhoneStep.Link>().Single().Label == T("nintendo.phone.login"), "nintendo phone: first login");
        host.Secrets["nintendo.session"] = "session-test";
        long until = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 700 * 86_400_000L;
        host.Settings("nintendo")["sessionExpires"] = until;
        Eq(T("nintendo.status.signed_in"), nintendo.Status().Text, "nintendo signed in");
        Eq((long?)until, nintendo.LoginExpires(), "nintendo: the session's two years");
        steps = nintendo.PhoneSteps();
        True(steps.Any(s => s is PhoneStep.Done d && d.Value == T("nintendo.phone.signed_in")), "nintendo phone: signed in");
        True(steps.OfType<PhoneStep.Link>().Single().Label == T("nintendo.phone.login_again"), "nintendo phone: sign in again");
        Eq("switch", nintendo.SourceIds.Single(), "nintendo source default");
    }
}
