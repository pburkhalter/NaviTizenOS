using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Plugins.SamsungTv;
using static Check;

/// <summary>
/// Samsung TV: IP Control's JSON-RPC replies and the TV's own address; getTVStates as TvState (Android's TvStateTest, its
/// three cases); what the remote calls answer before any pairing (no network: they decide from the stored tokens); and
/// a TV without IP Control (the 2023 Frame): its remote pairs alone against local servers.
/// </summary>
static class SamsungTvChecks
{
    static async Task RunAsync()
    {
        try { IpControl.Parse("{\"code\": -32700, \"message\": \"Parse error\"}"); Fail("ipc parse error: no exception"); }
        catch (IpControl.RpcError e) { Eq(-32700, e.Code, "ipc top-level error"); True(e.Unauthorized, "ipc -32700 = not paired"); }
        try { IpControl.Parse("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32010,\"message\":\"Unauthorized\"}}"); Fail("ipc error object: no exception"); }
        catch (IpControl.RpcError e) { Eq(-32010, e.Code, "ipc error object"); }
        Eq("HDMI4", IpControl.Parse("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"inputSource\":\"HDMI4\",\"volume\":11}}").Str("inputSource"), "ipc result");
        Eq("192.168.1.30", SamsungTvPlugin.DeviceIp("{\"device\":{\"ip\":\"192.168.1.30\",\"name\":\"[TV] Q60\u0001\"},\"name\":\"x\"}"), "TV device ip");
        Eq(2023, SamsungTvPlugin.ModelYear("{\"device\":{\"model\":\"23_KANTSU2E_FTV_OS80\"}}"), "TV model year (the Frame)");
        Eq(0, SamsungTvPlugin.ModelYear("{\"device\":{\"model\":\"QE65Q60R\"}}"), "TV model year unknown");

        FullAnswer();
        LenientValues();
        UnknownStaysNull();
        await Unpaired();
        await RemoteAlone();
        await IpControlRefusing();
    }

    static TvState Parse(string json) => SamsungTvPlugin.ParseState(O(json));

    // ---- Android's TvStateTest ----

    static void FullAnswer()
    {
        var s = Parse("{\"inputSource\":\"HDMI4\",\"volume\":11,\"mute\":\"muteOff\",\"pictureMode\":\"Standard\"}");
        Eq((bool?)true, s.Power, "tv state: an answer means on");
        Eq("HDMI4", s.Input, "tv state input");
        Eq((int?)11, s.Volume, "tv state volume");
        Eq((bool?)false, s.Muted, "tv state mute off");
    }

    static void LenientValues()
    {
        var s = Parse("{\"inputSource\":\" TV \",\"volume\":\"23\",\"mute\":\"muteOn\"}");
        Eq("TV", s.Input, "tv state input trimmed");
        Eq((int?)23, s.Volume, "tv state volume as text");
        Eq((bool?)true, s.Muted, "tv state muteOn");
        Eq((bool?)true, Parse("{\"mute\":true}").Muted, "tv state mute as boolean");
        Eq((bool?)false, Parse("{\"mute\":\"off\"}").Muted, "tv state mute off as text");
    }

    static void UnknownStaysNull()
    {
        var s = Parse("{\"volume\":\"loud\",\"mute\":\"maybe\"}");
        Eq((bool?)true, s.Power, "tv state power without fields");
        Eq(null, s.Input, "tv state no input");
        Eq(null, s.Volume, "tv state volume unknown");
        Eq(null, s.Muted, "tv state mute unknown");
        // Outside 0–100 is no volume.
        Eq(null, Parse("{\"volume\":250}").Volume, "tv state volume out of range");
    }

    // ---- before pairing: the calls say "cannot" instead of reaching out ----

    static async Task Unpaired()
    {
        var host = new AccountFakes.Host();
        var tv = new SamsungTvPlugin();
        tv.Init(host);
        Eq(false, tv.Status().Ready, "samsung not paired");
        Eq(false, await tv.Power(true), "samsung power on needs IP Control");
        Eq(false, await tv.Power(false), "samsung power off needs a pairing");
        Eq(false, await tv.SetVolume(30), "samsung volume needs IP Control");
        Eq(false, await tv.SetMuted(true), "samsung mute needs IP Control");
        Eq(true, await tv.StepVolume(0), "samsung no step is done");
        Eq(false, await tv.StepVolume(2), "samsung volume keys need the remote's pairing");
        Eq(null, await tv.State(), "samsung state unknown before pairing");
        Eq(null, await tv.Current(), "samsung input unknown before pairing");
        await Throws(() => tv.Activate("HDMI5"), "Unknown input", "samsung unknown input");
        True(tv.ProtectedKeys.Contains("ipCertSha256") && tv.ProtectedKeys.Contains("host"), "samsung protected keys");
        Eq(3, tv.Tools().Count, "samsung tools (Android's tv_input, tv_state, tv_key)");
        Eq(0, host.Logs.Count, "samsung: nothing tried");
    }

    // ---- a TV without IP Control (the 2023 Frame: 1515 and 1516 closed, only the remote's channel) ----

    sealed class FlowUi : ISetupUi
    {
        public readonly List<string> Hints = new List<string>();
        public void Show(string status, string code = null, string hint = "") => Hints.Add(hint ?? "");
        public Task<string> Ask(string prompt, bool numeric) => Task.FromResult<string>(null);
        public Task<int> Choose(string prompt, IReadOnlyList<string> options) => Task.FromResult(-1);
        public void Link(string url, string caption = "") { }
        public bool Cancelled => false;
    }

    static SamsungTvPlugin Tv(AccountFakes.Host host, int remotePort, params int[] ipPorts)
    {
        host.Settings("samsungtv")["host"] = "127.0.0.1";
        var p = new SamsungTvPlugin { RemotePort = remotePort, IpPorts = ipPorts };
        p.Init(host);
        return p;
    }

    /// <summary>No port answers: the remote pairs alone, the plugin is ready without inputs, a switch says what to turn on.</summary>
    static async Task RemoteAlone()
    {
        using (var remote = new NetFakes.Server(r => (404, "{}"), s => NetFakes.Frame(s, "{\"event\":\"ms.channel.connect\",\"data\":{\"token\":\"ws-test\"}}"), tls: true))
        {
            var host = new AccountFakes.Host();
            var tv = Tv(host, remote.Port, NetFakes.ClosedPort(), NetFakes.ClosedPort());
            var ui = new FlowUi();
            await tv.Setup()(ui);
            Eq("ws-test", host.Secret("samsungtv.token"), "no IP Control: the remote is paired");
            Eq("", host.Secret("samsungtv.ipcontrol"), "no IP Control: no token for it");
            Eq("0", Convert.ToString(host.Setting("samsungtv", "ipPort"), System.Globalization.CultureInfo.InvariantCulture), "no IP Control: ipPort 0");
            True(ui.Hints[ui.Hints.Count - 1].Contains("IP Remote"), "no IP Control: the last hint says how to get the inputs");
            True(tv.Status().Ready, "no IP Control: ready with keys");
            Eq(Strings.T("samsungtv.status.keys_no_inputs", "127.0.0.1"), tv.Status().Text, "no IP Control: the status says so");
            await Throws(() => tv.Activate("HDMI1"), "IP Remote", "no IP Control: a switch says what to turn on");
            True((await tv.Check()).Contains("no answer"), "no IP Control: the check says so");
        }
    }

    /// <summary>IP Control answers, but with an error (the Q60R's own refusal): the setup fails as before, nothing is paired.</summary>
    static async Task IpControlRefusing()
    {
        using (var ipc = new NetFakes.Server(r => (200, "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32700,\"message\":\"Parse error\"}}"), tls: true))
        {
            var host = new AccountFakes.Host();
            var tv = Tv(host, NetFakes.ClosedPort(), NetFakes.ClosedPort(), ipc.Port);
            await Throws(() => tv.Setup()(new FlowUi()), "IP Control", "IP Control refusing: the setup fails");
            Eq(null, host.Setting("samsungtv", "ipPort"), "IP Control refusing: no ipPort written");
            Eq("", host.Secret("samsungtv.token"), "IP Control refusing: the remote is not asked");
        }
    }
}
