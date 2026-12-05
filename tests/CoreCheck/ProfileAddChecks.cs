using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using static Check;
using static JfTest;
using static Navi.Core.Strings;

/// <summary>
/// „Profil hinzufügen“ (owner 2026-12-05, Android 46dd7b4): the flow (Android's ProfileAddTest: the code way and the
/// phone way side by side; the first account added ends it, an expired code waits for „Neuer Code“, Back ends it without
/// a word more) and Jellyfin's Quick Connect for it (Android's AddAccountTest: the login kept beside the others, the active
/// one unchanged, a known account renewed and never twice), and the demo's self-approving code.
/// </summary>
static class ProfileAddChecks
{
    /// <summary>A library whose code ways are [logins] in order (null: none; an exception: thrown by BeginAccountLogin).</summary>
    sealed class Lib : MediaLibraryBase
    {
        public override string Id => "fake";
        public override string Name => "Fake";
        public override string Description => "Fake";
        public override PluginStatus Status() => new PluginStatus(true, "ready");
        public override Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5) => Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[0]);
        public readonly List<LibraryAccount> Accts = new List<LibraryAccount> { new LibraryAccount("anna", "Anna") };
        readonly Queue<object> queue;
        public int Begun;
        public Lib(params object[] logins) { queue = new Queue<object>(logins); }
        public override Task<IReadOnlyList<LibraryAccount>> Accounts() { lock (Accts) return Task.FromResult<IReadOnlyList<LibraryAccount>>(Accts.ToList()); }
        public override bool AddsAccounts => true;
        public override Task<AccountLogin> BeginAccountLogin()
        {
            Begun++;
            var next = queue.Dequeue();
            if (next is Exception e) throw e;
            return Task.FromResult((AccountLogin)next);
        }
    }

    /// <summary>A code approved at its [approvedAt]th look (0: never), or expired at [expiresAt].</summary>
    sealed class FakeCode : AccountLogin
    {
        readonly string code;
        readonly int approvedAt, expiresAt;
        readonly LibraryAccount account;
        public int Looks;
        public FakeCode(string code, int approvedAt = 0, int expiresAt = 0, LibraryAccount account = null)
        { this.code = code; this.approvedAt = approvedAt; this.expiresAt = expiresAt; this.account = account; }
        public override string Code => code;
        public override string Hint => "approve it";
        public override Task<LibraryAccount> Poll()
        {
            Looks++;
            if (Looks == expiresAt) throw new Expired();
            return Task.FromResult(Looks == approvedAt ? account : null);
        }
    }

    sealed class Seen : ProfileAdd.IListener
    {
        public readonly List<(ProfileAdd.State State, string Code, string Text)> States = new List<(ProfileAdd.State, string, string)>();
        public readonly List<string> AddedIds = new List<string>();
        public Action<ProfileAdd.State> OnState = _ => { };
        public void State(ProfileAdd.State state, string code, string text) { States.Add((state, code, text)); OnState(state); }
        public void Added(string accountId) => AddedIds.Add(accountId);
    }

    sealed class Clock
    {
        public long Now;
        public int Ticks;
        public Action<int> OnTick = _ => { };
        public Task Sleep(long ms) { Now += ms; Ticks++; OnTick(Ticks); return Task.CompletedTask; }
    }

    static ProfileAdd Flow(Lib lib, Seen seen, Clock clock, Func<long> saves = null) =>
        new ProfileAdd(lib, seen, a => a(), saves ?? (() => 0), clock.Sleep, () => clock.Now);

    static string States(Seen s) => string.Join(",", s.States.Select(x => x.State));

    static async Task RunAsync()
    {
        // anApprovedCodeAddsItsAccount
        {
            var lib = new Lib(new FakeCode("123456", approvedAt: 2, account: new LibraryAccount("ben", "Ben")));
            var seen = new Seen();
            var clock = new Clock();
            await Flow(lib, seen, clock).Run();
            Eq("Requesting,Waiting", States(seen), "profile add: requesting, then waiting");
            Eq("123456", seen.States[1].Code, "profile add: the code shown");
            Eq("approve it", seen.States[1].Text, "profile add: the library's hint");
            Eq("ben", string.Join(",", seen.AddedIds), "profile add: the approved account");
            // One look every two seconds, not every tick.
            Eq(2 * ProfileAdd.PollMs, clock.Now, "profile add: a look every two seconds");
        }
        // theAccountAddedOnThePhoneEndsItToo
        {
            var lib = new Lib(new FakeCode("123456"));
            var seen = new Seen();
            var clock = new Clock();
            long saves = 0;
            clock.OnTick = n =>
            {
                // The phone page saves a PIN first (nothing new), then signs Ben in.
                if (n == 3) saves++;
                if (n == 6) { lock (lib.Accts) lib.Accts.Add(new LibraryAccount("ben", "Ben")); saves++; }
            };
            await Flow(lib, seen, clock, () => saves).Run();
            Eq("ben", string.Join(",", seen.AddedIds), "profile add: the phone's account ends it");
            Eq(6, clock.Ticks, "profile add: at the phone's save");
        }
        // anExpiredCodeWaitsForANewOne
        {
            var lib = new Lib(new FakeCode("111111", expiresAt: 1), new FakeCode("222222", approvedAt: 1, account: new LibraryAccount("ben", "Ben")));
            var seen = new Seen();
            var clock = new Clock();
            ProfileAdd f = null;
            seen.OnState = s => { if (s == ProfileAdd.State.Expired) clock.OnTick = _ => { f.Renew(); clock.OnTick = __ => { }; }; };
            f = Flow(lib, seen, clock);
            await f.Run();
            Eq("Requesting,Waiting,Expired,Requesting,Waiting", States(seen), "profile add: expired, then a new code");
            Eq(T("profiles.add.expired"), seen.States[2].Text, "profile add: „Der Code ist abgelaufen.“");
            Eq("222222", seen.States[4].Code, "profile add: the new code");
            Eq(2, lib.Begun, "profile add: two codes asked");
            Eq("ben", string.Join(",", seen.AddedIds), "profile add: the new code's account");
        }
        // aCodeOlderThanItsLifeExpiresWithoutAsking
        {
            var code = new FakeCode("123456");
            var lib = new Lib(code);
            var seen = new Seen();
            var clock = new Clock();
            ProfileAdd f = null;
            seen.OnState = s => { if (s == ProfileAdd.State.Expired) f.Cancel(); };
            f = Flow(lib, seen, clock);
            await f.Run();
            Eq(ProfileAdd.State.Expired, seen.States.Last().State, "profile add: expired after its life");
            True(clock.Now >= ProfileAdd.LifeMs, "profile add: not before five minutes");
            Eq((int)(ProfileAdd.LifeMs / ProfileAdd.PollMs - 1), code.Looks, "profile add: a look every two seconds until then");
        }
        // quickConnectOffLeavesThePhone
        {
            var lib = new Lib(new AccountLogin.Unavailable("Quick Connect is off"));
            var seen = new Seen();
            var clock = new Clock();
            long saves = 0;
            clock.OnTick = n => { if (n == 2) { lock (lib.Accts) lib.Accts.Add(new LibraryAccount("ben", "Ben")); saves++; } };
            await Flow(lib, seen, clock, () => saves).Run();
            Eq(ProfileAdd.State.Unavailable, seen.States.Last().State, "profile add: Quick Connect off");
            Eq("Quick Connect is off", seen.States.Last().Text, "profile add: the library's words why");
            Eq("ben", string.Join(",", seen.AddedIds), "profile add: the phone still adds");
        }
        // aLibraryWithoutACodeWayAndOneThatFailed
        {
            var none = new Seen();
            var clock = new Clock();
            ProfileAdd f = null;
            clock.OnTick = _ => f.Cancel();
            f = Flow(new Lib(new object[] { null }), none, clock);
            await f.Run();
            Eq(ProfileAdd.State.None, none.States.Last().State, "profile add: no code way");
            Eq(T("profiles.add.phone_only"), none.States.Last().Text, "profile add: the phone only");
            var failed = new Seen();
            f = Flow(new Lib(new IOException("down")), failed, clock);
            await f.Run();
            Eq(ProfileAdd.State.Failed, failed.States.Last().State, "profile add: failed");
            Eq("down", failed.States.Last().Text, "profile add: why it failed");
        }
        // backEndsItWithoutAWordMore
        {
            var lib = new Lib(new FakeCode("123456", approvedAt: 3, account: new LibraryAccount("ben", "Ben")));
            var seen = new Seen();
            var clock = new Clock();
            ProfileAdd f = null;
            clock.OnTick = n => { if (n == 2) f.Cancel(); };
            f = Flow(lib, seen, clock);
            await f.Run();
            Eq(0, seen.AddedIds.Count, "profile add: Back adds nothing");
            Eq(2, clock.Ticks, "profile add: Back ends it at once");
        }
        await Jellyfin();
        await Demo();
    }

    /// <summary>Android's AddAccountTest.</summary>
    static async Task Jellyfin()
    {
        const string ben = "22222222222222222222222222222222";
        FakeServer Server() => new FakeServer()
            .OnBody("GET", "/Users/" + USER, @"{""Id"":""" + USER + @""",""Name"":""Anna"",""PrimaryImageTag"":""t1""}")
            .OnBody("POST", "/QuickConnect/Initiate", @"{""Code"":""654321"",""Secret"":""s3cret""}")
            .OnBody("GET", "/QuickConnect/Connect", @"{""Authenticated"":false}");
        void Approve(FakeServer server, string id, string name, string token)
        {
            server.OnBody("GET", "/QuickConnect/Connect", @"{""Authenticated"":true}");
            server.OnBody("POST", "/Users/AuthenticateWithQuickConnect",
                @"{""AccessToken"":""" + token + @""",""User"":{""Id"":""" + id + @""",""Name"":""" + name + @""",""PrimaryImageTag"":""b1""}}");
        }
        string TokenOf(Host h, string id) => (Json.Parse(h.Secret("jellyfin.tokens")) as Dictionary<string, object>).Str(id);
        // anApprovedCodeAddsTheAccountBesideTheActiveOne
        {
            var host = new Host();
            var server = Server();
            var p = Plugin(server, host);
            True(p.AddsAccounts, "jf add: adds accounts");
            var login = await p.BeginAccountLogin();
            Eq("654321", login.Code, "jf add: the code");
            Eq(T("jellyfin.profiles.add_hint"), login.Hint, "jf add: the hint");
            True(!server.Only("POST", "/QuickConnect/Initiate").Headers["Authorization"].Contains("Token="), "jf add: Initiate without a token");
            Eq(null, await login.Poll(), "jf add: waiting");
            Approve(server, ben, "Ben", "tok-ben");
            var added = await login.Poll();
            Eq(ben, added?.Id, "jf add: Ben approved");
            Eq("Ben", added?.Name, "jf add: his name");
            Eq(BASE + "/Users/" + ben + "/Images/Primary?tag=b1&maxWidth=400", added?.Image, "jf add: his picture");
            Eq("s3cret", server.Only("POST", "/Users/AuthenticateWithQuickConnect").Json.Str("Secret"), "jf add: the secret authenticates");
            Eq("s3cret", server.Requests.First(r => r.Path == "/QuickConnect/Connect").Param("secret"), "jf add: the secret looked at");
            Eq("Anna,Ben", string.Join(",", (await p.Accounts()).Select(a => a.Name)), "jf add: Ben beside Anna");
            // The active profile stays: the picker focuses the new one, OK makes it active.
            Eq(USER, p.Account, "jf add: Anna stays active");
            Eq(TOKEN, host.Secret("jellyfin.token"), "jf add: the active token stays");
            Eq("tok-ben", TokenOf(host, ben), "jf add: Ben's login kept");
        }
        // aKnownAccountIsRenewedNotAddedTwice
        {
            var host = new Host();
            var server = Server();
            var p = Plugin(server, host);
            Approve(server, USER, "Anna", "tok-anna-new");
            Eq(USER, (await (await p.BeginAccountLogin()).Poll())?.Id, "jf renew: Anna again");
            Eq("Anna", string.Join(",", (await p.Accounts()).Select(a => a.Name)), "jf renew: not twice");
            Eq("tok-anna-new", TokenOf(host, USER), "jf renew: the new login kept");
            // The active account's login is the new one at once.
            Eq(USER, p.Account, "jf renew: still active");
            Eq("tok-anna-new", host.Secret("jellyfin.token"), "jf renew: the active token is the new one");
        }
        // quickConnectSwitchedOffSaysSo
        {
            var server = new FakeServer().On("POST", "/QuickConnect/Initiate", null, code: 401);
            string why = null;
            try { await Plugin(server).BeginAccountLogin(); }
            catch (AccountLogin.Unavailable e) { why = e.Message; }
            Eq(T("jellyfin.profiles.quick_connect_off"), why, "jf add: Quick Connect off says so");
        }
        // anUnknownSecretIsAnExpiredCode
        {
            var server = Server().On("GET", "/QuickConnect/Connect", null, code: 404);
            var login = await Plugin(server).BeginAccountLogin();
            bool expired = false;
            try { await login.Poll(); } catch (AccountLogin.Expired) { expired = true; }
            True(expired, "jf add: an unknown secret is an expired code");
        }
        // withoutAnAddressThereIsNoCode
        {
            var host = new Host();
            host.Settings["url"] = "";
            string why = null;
            try { await Plugin(new FakeServer(), host).BeginAccountLogin(); }
            catch (AccountLogin.Unavailable e) { why = e.Message; }
            Eq(T("jellyfin.setup.no_address"), why, "jf add: no address, no code");
        }
    }

    /// <summary>The demo's code approves itself (the visit), no network.</summary>
    static async Task Demo()
    {
        var demo = DemoLibrary.Instance;
        True(demo.AddsAccounts, "demo add: adds accounts");
        long was = DemoLibrary.DemoApproveMs;
        DemoLibrary.DemoApproveMs = 0;
        try
        {
            var login = await demo.BeginAccountLogin();
            True(login.Code.Length == 6 && login.Code.All(char.IsDigit), "demo add: a six-digit code");
            Eq(T("demo.profile.add_hint"), login.Hint, "demo add: its hint");
            var visit = await login.Poll();
            Eq("demo-guest", visit?.Id, "demo add: the visit approved");
            True((await demo.Accounts()).Any(a => a.Id == "demo-guest"), "demo add: the visit among the accounts");
            await login.Poll();
            Eq(1, (await demo.Accounts()).Count(a => a.Id == "demo-guest"), "demo add: never twice");
        }
        finally
        {
            DemoLibrary.DemoApproveMs = was;
            // The demo's three accounts again (the other areas count them).
            await demo.SignOutAccount("demo-guest");
        }
    }
}
