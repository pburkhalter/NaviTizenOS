using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static JfTest;

/// <summary>
/// Android's AccountSwitchTest (6dd4b63, ux review 2026-11-28 #7): signing out and connecting another account, on the TV
/// (the setup flow) and on the phone page.
/// </summary>
static class JellyfinAccountChecks
{
    sealed class Ui : ISetupUi
    {
        readonly int pick;
        public readonly List<string> Shown = new List<string>();
        public IReadOnlyList<string> Offered = new string[0];
        public Ui(int pick) { this.pick = pick; }
        public void Show(string status, string code = null, string hint = "") => Shown.Add(status);
        public Task<string> Ask(string prompt, bool numeric) => Task.FromResult<string>(null);
        public Task<int> Choose(string prompt, IReadOnlyList<string> options) { Offered = options; return Task.FromResult(pick); }
        public void Link(string url, string caption = "") { }
        public bool Cancelled => false;
    }

    static FakeServer Connected() =>
        new FakeServer().OnBody("GET", "/Users/" + USER, "{\"Name\":\"Anna\"}").On("POST", "/Sessions/Logout", null, code: 204);

    static async Task RunAsync()
    {
        // signOutOnTheTvForgetsTheTokenAndTheUser
        {
            var server = Connected();
            var host = new Host();
            var p = Plugin(server, host);
            var ui = new Ui(1);
            await p.Setup()(ui);
            Eq(Strings.T("jellyfin.setup.reconnect") + "|" + Strings.T("jellyfin.setup.sign_out"), string.Join("|", ui.Offered), "jf sign out: the two choices");
            Eq(Strings.T("jellyfin.quick_connect.done", "Anna") + "|" + Strings.T("jellyfin.setup.signed_out"), string.Join("|", ui.Shown),
                "jf sign out: the account, then signed out");
            Eq("", host.Secret("jellyfin.token"), "jf sign out: the token is gone");
            True(!host.Settings.ContainsKey("userId"), "jf sign out: the user is gone");
            True(!p.Status().Ready, "jf sign out: not ready");
            Eq(Strings.T("jellyfin.status.not_connected"), p.Status().Text, "jf sign out: not connected");
            // The server forgets this device's token too, with the old token.
            True(server.Only("POST", "/Sessions/Logout").Headers["Authorization"].EndsWith("Token=\"" + TOKEN + "\"", StringComparison.Ordinal),
                "jf sign out: the server's logout with the old token");
        }
        // connectAgainSignsOutAndStartsQuickConnect
        {
            var server = Connected();
            var host = new Host();
            try { await Plugin(server, host).Setup()(new Ui(0)); }
            catch (Exception) { /* the fake server has no Quick Connect: it is enough that it was asked, without the old token */ }
            Eq("", host.Secret("jellyfin.token"), "jf reconnect: the old token is gone");
            var initiate = server.Only("POST", "/QuickConnect/Initiate");
            True(!initiate.Headers["Authorization"].Contains("Token="), "jf reconnect: Quick Connect without the old token");
        }
        // leavingTheChoiceChangesNothing
        {
            var host = new Host();
            await Plugin(Connected(), host).Setup()(new Ui(-1));
            Eq(TOKEN, host.Secret("jellyfin.token"), "jf leave: the token stays");
            Eq(USER, host.Settings.Str("userId"), "jf leave: the user stays");
        }
        // thePhonePageSignsOutWhileConnected
        {
            var host = new Host();
            var p = Plugin(Connected(), host);
            var actions = p.PhoneSteps().OfType<PhoneStep.Action>().ToList();
            Eq(1, actions.Count, "jf phone: one action while connected");
            Eq(Strings.T("jellyfin.phone.sign_out"), actions.Single().Label, "jf phone: „Abmelden“");
            Eq(null, await p.PhoneInput(actions.Single().Key, "1"), "jf phone: sign out answers nothing");
            True(!p.Status().Ready, "jf phone: signed out");
            // Signed out: the address and how to connect, no sign-out button.
            True(!p.PhoneSteps().Any(s => s is PhoneStep.Action), "jf phone: no sign-out button once signed out");
            True(p.PhoneSteps().Any(s => s is PhoneStep.Input i && i.Key == "url"), "jf phone: the address field");
        }
    }
}
