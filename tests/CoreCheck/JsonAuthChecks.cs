using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using static Check;

/// <summary>Android's JsonAuthTest: the JSON opt helpers (missing = default, JSON null = null) and LoginState.</summary>
static class JsonAuthChecks
{
    static async Task RunAsync()
    {
        // strIsNullForMissingNullAndEmpty
        var o = O(@"{""a"":""x"",""n"":null,""e"":"""",""num"":3}");
        Eq("x", o.StrOrNull("a"), "str: a text");
        Eq(null, o.StrOrNull("n"), "str: JSON null");
        Eq("", o.Str("n"), "plain Str gives the default for JSON null (Android's optString: the text null)");
        Eq(null, o.StrOrNull("e"), "str: empty");
        Eq(null, o.StrOrNull("missing"), "str: missing");
        Eq("3", o.StrOrNull("num"), "str: a number as text");
        Eq(null, ((Dictionary<string, object>)null).StrOrNull("a"), "str: no object");
        Eq(3, o.IntOrNull("num"), "int: a number");
        Eq(null, o.IntOrNull("n"), "int: JSON null");

        // stringsAndObjectsSkipTheRest
        var a = (List<object>)Json.Parse(@"[""a"",null,"""",{""k"":1},""b""]");
        Eq("a|{\"k\":1}|b", string.Join("|", a.Strings()), "strings: entries as text, null and empty left out");
        Eq(1, a.Objects().Count, "objects: only objects");
        int n = 0;
        a.ForEachObject(x => n += x.Int("k"));
        Eq(1, n, "for each object");

        // aRefusedLoginStaysRefusedUntilANewOneOrASuccess
        var s = new LoginState();
        Eq(false, s.Refused("tok"), "login: nothing refused");
        try { await s.Watch<int>("tok", () => throw new AuthExpired("no")); Fail("login: no exception"); } catch (AuthExpired) { Pass(); }
        Eq(true, s.Refused("tok"), "login: refused");
        Eq(false, s.Refused("tok2"), "a new token is a new login");
        Eq(1, await s.Watch("tok", () => Task.FromResult(1)), "login: a call goes through");
        Eq(false, s.Refused("tok"), "a successful call clears it");

        // aMarkSetInsideWatchIsKept
        s = new LoginState();
        try
        {
            await s.Watch<int>("old", () => { s.Refuse(""); throw new AuthExpired("refresh token refused and deleted"); });
            Fail("mark inside watch: no exception");
        }
        catch (AuthExpired) { Pass(); }
        Eq(true, s.Refused(""), "the deleted login reads as expired");
        Eq(false, s.Refused("old"), "the old login is not the mark");

        // otherErrorsMarkNothing
        s = new LoginState();
        try { await s.Watch<int>("tok", () => throw new IOException("offline")); Fail("offline: no exception"); } catch (IOException) { Pass(); }
        Eq(false, s.Refused("tok"), "other errors mark nothing");
    }
}
