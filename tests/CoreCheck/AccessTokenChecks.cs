using System;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.Nintendo;
using static Check;

/// <summary>
/// The account plugins' access token (Spotify, PlayStation, Nintendo): kept with the login it came from, so a login made
/// in the other Tizen process (the service's phone page) renews the UI's token of the old account at once; one renewal at
/// a time. Nintendo against a local server as the end-to-end case.
/// </summary>
static class AccessTokenChecks
{
    static async Task RunAsync()
    {
        long now = 1_000_000;
        var t = new AccessToken(() => now);
        Eq(null, t.Valid("a"), "access token: none at first");
        Eq("x1", t.Take("x1", 3600, "a"), "access token: take returns it");
        Eq("x1", t.Valid("a"), "access token: valid for its login");
        Eq(null, t.Valid("b"), "access token: not for another login");
        Eq("a", t.HeldLogin, "access token: the login it came from");
        now += 3539_000;
        Eq("x1", t.Valid("a"), "access token: until a minute before its end");
        now += 2_000;
        Eq(null, t.Valid("a"), "access token: then renewed");
        t.Take("x2", 3600, "a");
        t.Drop();
        Eq(null, t.Valid("a"), "access token: dropped after a 401");
        int renewals = 0;
        var gate = new TaskCompletionSource<string>();
        var first = t.Get("a", () => { renewals++; return gate.Task; });
        var second = t.Get("a", () => { renewals++; return Task.FromResult("other"); });
        gate.SetResult("x3");
        Eq("x3", await first, "access token: the renewal's token");
        Eq("x3", await second, "access token: a caller during the renewal shares it");
        Eq(1, renewals, "access token: one renewal at a time");

        // Nintendo: a new session stored by the other process (a new login) is used at once.
        string lastSession = null;
        using (var server = new NetFakes.Server(r =>
        {
            if (r.Path.EndsWith("/api/token"))
            {
                lastSession = Navi.Core.Json.Parse(r.Body).Str("session_token");
                return (200, "{\"access_token\":\"access-" + lastSession + "\",\"expires_in\":900}");
            }
            return (200, "{\"playHistories\":[{\"titleId\":\"1\",\"titleName\":\"" + r.Headers["Authorization"] + "\"}]}");
        }))
        {
            var host = new AccountFakes.Host();
            host.Secrets["nintendo.session"] = "s1";
            var p = new NintendoPlugin { Route = url => "http://127.0.0.1:" + server.Port + new Uri(url).PathAndQuery };
            p.Init(host);
            Eq("Bearer access-s1", (await p.Recent(1))[0].Name, "nintendo: the session's token");
            Eq("Bearer access-s1", (await p.Recent(1))[0].Name, "nintendo: kept");
            int asked = server.Asked;
            host.Secrets["nintendo.session"] = "s2";
            Eq("Bearer access-s2", (await p.Recent(1))[0].Name, "nintendo: a new login's token at once");
            Eq(asked + 2, server.Asked, "nintendo: one renewal for the new login");
        }
    }
}
