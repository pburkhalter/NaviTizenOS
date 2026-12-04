using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.SamsungTv
{
    /// <summary>
    /// A Samsung Tizen TV over its two local APIs (port of Android's SamsungTvPlugin):
    /// - IP Control (JSON-RPC over HTTPS, <see cref="IpControl"/>): input source (HDMI1..4, TV), power, volume, mute and
    ///   state. This is how Navi switches inputs (no key emulation, no cloud).
    /// - Remote WebSocket (wss :8002): remote keys (volume, mute, power …), where IP Control lacks a method.
    /// Both are paired once on the TV ("Allow"); certificates are pinned on first use.
    ///
    /// Running on the TV itself, host "" means this TV: its LAN address from the TV's own device API
    /// (http://127.0.0.1:8001/api/v2/), because IP Control does not answer on loopback.
    /// A TV whose IP Control answers on neither port (IP Remote off, or a model without it; the 2023 Frame, 2026-11-27:
    /// 1515 and 1516 closed, only the remote's :8001/:8002 open) pairs the remote alone: keys and volume work, an input
    /// switch says what to turn on.
    /// Settings (<c>plugins.samsungtv</c>): host, ipPort (0 = no IP Control answered at the last pairing), ipCertSha256,
    /// certSha256.
    /// Secrets: <c>samsungtv.ipcontrol</c> (IP Control AccessToken), <c>samsungtv.token</c> (WebSocket).
    /// </summary>
    public sealed class SamsungTvPlugin : PluginBase, ISourceControl, ITvRemote, IDiscoverable
    {
        public override string Id => "samsungtv";
        public override string Name => T("samsungtv.name");
        public override string Description => T("samsungtv.description");
        public override IReadOnlyList<string> SecretNames { get; } = new[] { "ipcontrol", "token" };
        public override IReadOnlyList<Field> Fields => new[] { new Field("host", T("samsungtv.field.host"), hint: T("samsungtv.field.host_hint_self"), address: true) };

        public override ISet<string> ProtectedKeys => new HashSet<string> { "host", "certSha256", "ipPort", "ipCertSha256" };

        public static readonly string[] Inputs = { "HDMI1", "HDMI2", "HDMI3", "HDMI4", "TV" };
        /// <summary>Volume keys sent for one change at most (each takes ≈ 200 ms on the remote channel).</summary>
        public const int MaxKeySteps = 25;
        /// <summary>The client name the TV paired the WebSocket with (its token belongs to it): never translated.</summary>
        const string ClientName = "Navi Tizen";

        string IpToken => Secret("ipcontrol");
        string WsToken => Secret("token");
        string selfIp;

        /// <summary>The IP Control ports tried when pairing: 1516 (2020+), then 1515 (2019 and older); the checks use local ones.</summary>
        internal int[] IpPorts { get; set; } = { 1516, 1515 };

        /// <summary>Neither port answered at the last pairing: no inputs on this TV until IP Remote is on and it is paired again.</summary>
        bool NoIpControl => N("ipPort", 1515) == 0;

        public override PluginStatus Status()
        {
            var shown = S("host").Length > 0 ? S("host") : T("samsungtv.this_tv");
            if (IpToken.Length > 0 && WsToken.Length > 0) return new PluginStatus(true, T("samsungtv.status.paired", shown));
            if (IpToken.Length > 0) return new PluginStatus(true, T("samsungtv.status.inputs_only"));
            if (WsToken.Length > 0 && NoIpControl) return new PluginStatus(true, T("samsungtv.status.keys_no_inputs", shown));
            if (WsToken.Length > 0) return new PluginStatus(false, T("samsungtv.status.keys_only"), T("samsungtv.status.short_keys_only"));
            return new PluginStatus(false, T("samsungtv.status.not_paired"), T("plugin.short.not_paired"));
        }

        /// <summary>The configured host, else this TV's LAN address (asked once from the TV's device API).</summary>
        async Task<string> HostAddress()
        {
            var h = S("host");
            if (h.Length > 0) return h;
            if (selfIp != null) return selfIp;
            var r = Http.RequireOk(await Http.Get(TvDeviceApi.Url, null, 3000).ConfigureAwait(false), "TV device API");
            var ip = DeviceIp(r.Text());
            if (ip.Length == 0) throw new IOException("TV device API: no IP address");
            return selfIp = ip;
        }

        /// <summary>device.ip from the TV's /api/v2/ answer.</summary>
        public static string DeviceIp(string json) => TvDeviceApi.Ip(json);

        /// <summary>The model year from the TV's /api/v2/ answer (<see cref="TvDeviceApi.ModelYear"/>), 0 = unknown.</summary>
        public static int ModelYear(string json) => TvDeviceApi.ModelYear(json);

        /// <summary>
        /// Where „IP Remote“ is in this TV's menu: from 2022 under Verbindung, before under Allgemein (Samsung's IP Control
        /// worksheet). The year from the device API; unknown: the newer menu.
        /// </summary>
        async Task<string> IpRemoteMenu()
        {
            int year = 0;
            try
            {
                var host = S("host").Length > 0 ? S("host") : "127.0.0.1";
                year = ModelYear(Http.RequireOk(await Http.Get($"http://{host}:8001/api/v2/", null, 3000).ConfigureAwait(false), "TV device API").Text());
            }
            catch (Exception) { }
            return year > 0 && year < 2022 ? T("samsungtv.menu.ip_remote_2021") : T("samsungtv.menu.ip_remote");
        }

        /// <summary>The last IP Control client, kept while host, port and pin stay (as Android keeps it for its TLS sessions).</summary>
        volatile IpControl ipc;

        /// <summary>Pins the certificate seen first (checked and written in one step: two first calls may race).</summary>
        async Task<IpControl> Ip(int port = 0)
        {
            var host = await HostAddress().ConfigureAwait(false);
            if (port <= 0) port = (int)N("ipPort", 1515);
            var pin = S("ipCertSha256");
            var known = ipc;
            if (known != null && known.Host == host && known.Port == port && known.Pin == pin) return known;
            return ipc = new IpControl(host, port, pin, fp =>
            {
                if (S("ipCertSha256").Length == 0) Host.EditSettings(Id, st => { if (st.Str("ipCertSha256").Length == 0) st["ipCertSha256"] = fp; });
            });
        }

        /// <summary>
        /// Read-only: getTVStates with the stored token, or without one (the TV answers with an error then; no prompt
        /// on the screen: only createAccessToken asks). Shows whether IP Control is reachable and paired.
        /// </summary>
        public override async Task<string> Check()
        {
            var host = await HostAddress().ConfigureAwait(false);
            if (NoIpControl && IpToken.Length == 0)
            {
                foreach (var port in IpPorts)
                {
                    try { await (await Ip(port).ConfigureAwait(false)).Call("getTVStates", null).ConfigureAwait(false); }
                    catch (IpControl.Unreachable) { continue; }
                    catch (IpControl.RpcError) { }
                    return $"IP Control {host}:{port}: answers now (it did not when paired): pair again for the inputs";
                }
                return $"IP Control {host}: no answer on {string.Join(", ", IpPorts)} (IP Remote off or not on this model): no inputs; remote keys {(WsToken.Length > 0 ? "paired" : "not paired")}";
            }
            var ip = await Ip().ConfigureAwait(false);
            try
            {
                var st = await ip.Call("getTVStates", IpToken.Length > 0 ? IpToken : null).ConfigureAwait(false);
                return $"IP Control {host}: paired, input {st.Str("inputSource")}, volume {st.Str("volume")}";
            }
            catch (IpControl.RpcError e)
            {
                // Reachable (TLS and JSON-RPC answer), but the token is refused or there is none: pair again.
                Host.Log($"samsungtv check: IP Control {host}: {(IpToken.Length > 0 ? "token rejected" : "not paired")}: {e.Code}");
                throw new AuthExpired(T("samsungtv.error.not_paired"));
            }
        }

        // ---- IP Control: inputs and state ---------------------------------------------------------------------------

        public IReadOnlyList<SourceInfo> Sources() =>
            Inputs.Select(i => new SourceInfo(i, i == "TV" ? "TV" : "HDMI " + i.Substring(4))).ToList();

        /// <summary>Switches the TV input (HDMI1..4, TV).</summary>
        public async Task Activate(string sourceId)
        {
            var src = (sourceId ?? "").ToUpperInvariant();
            if (!Inputs.Contains(src)) throw new IOException(T("samsungtv.error.unknown_input", sourceId));
            if (IpToken.Length == 0)
                throw new IOException(NoIpControl ? T("samsungtv.error.no_inputs", await IpRemoteMenu().ConfigureAwait(false)) : T("samsungtv.error.not_paired"));
            try { await (await Ip().ConfigureAwait(false)).Call("inputSourceControl", IpToken, new Dictionary<string, object> { ["inputSource"] = src }).ConfigureAwait(false); }
            // Tizen: the page says what to do, not the TV's "Parse error".
            catch (IpControl.RpcError e) when (e.Unauthorized) { throw new AuthExpired(T("samsungtv.error.pairing_refused")); }
        }

        /// <summary>The current input (e.g. "HDMI3"), null when not paired or unknown.</summary>
        public async Task<string> Current()
        {
            if (IpToken.Length == 0) return null;
            return (await (await Ip().ConfigureAwait(false)).Call("getTVStates", IpToken).ConfigureAwait(false)).StrOrNull("inputSource");
        }

        public Task<bool?> Signal(string sourceId) => Task.FromResult<bool?>(null);

        // ---- power, volume, state (the control API; IP Control first, the remote's keys where a method is missing) ----

        /// <summary>
        /// IP Control's <c>powerControl</c> (<c>powerOn</c> / <c>powerOff</c>). Off falls back to KEY_POWER where the TV
        /// lacks the method (it answered, so it is on). On fails while the TV's network is asleep.
        /// </summary>
        public async Task<bool> Power(bool on)
        {
            if (IpToken.Length == 0)
            {
                if (on || WsToken.Length == 0) return false;
                await Keys("KEY_POWER").ConfigureAwait(false);
                return true;
            }
            try
            {
                await (await Ip().ConfigureAwait(false)).Call("powerControl", IpToken,
                    new Dictionary<string, object> { ["power"] = on ? "powerOn" : "powerOff" }).ConfigureAwait(false);
            }
            catch (IpControl.RpcError) when (!on && WsToken.Length > 0)
            {
                await Keys("KEY_POWER").ConfigureAwait(false);
            }
            return true;
        }

        /// <summary>IP Control's <c>directVolumeControl</c>; else the volume keys from the volume the TV reports.</summary>
        public async Task<bool> SetVolume(int level)
        {
            int v = Math.Max(0, Math.Min(100, level));
            if (IpToken.Length == 0) return false;
            try
            {
                await (await Ip().ConfigureAwait(false)).Call("directVolumeControl", IpToken, new Dictionary<string, object> { ["volume"] = v }).ConfigureAwait(false);
            }
            catch (IpControl.RpcError)
            {
                var now = (await State().ConfigureAwait(false))?.Volume;
                if (now == null || !await VolumeKeys(v - now.Value).ConfigureAwait(false)) throw;
            }
            return true;
        }

        /// <summary>From the volume the TV reports (<see cref="SetVolume"/>); without IP Control, the remote's volume keys.</summary>
        public async Task<bool> StepVolume(int delta)
        {
            if (delta == 0) return true;
            var now = IpToken.Length == 0 ? null : (await State().ConfigureAwait(false))?.Volume;
            if (now != null) return await SetVolume(now.Value + delta).ConfigureAwait(false);
            return await VolumeKeys(delta).ConfigureAwait(false);
        }

        /// <summary>KEY_VOLUP / KEY_VOLDOWN [delta] times (at most <see cref="MaxKeySteps"/>); false without the remote's pairing.</summary>
        async Task<bool> VolumeKeys(int delta)
        {
            if (WsToken.Length == 0) return false;
            if (delta == 0) return true;
            var k = delta > 0 ? "KEY_VOLUP" : "KEY_VOLDOWN";
            await Keys(Enumerable.Repeat(k, Math.Min(Math.Abs(delta), MaxKeySteps)).ToArray()).ConfigureAwait(false);
            return true;
        }

        /// <summary>IP Control's <c>muteControl</c>; else KEY_MUTE when the reported state differs.</summary>
        public async Task<bool> SetMuted(bool muted)
        {
            if (IpToken.Length == 0) return false;
            try
            {
                await (await Ip().ConfigureAwait(false)).Call("muteControl", IpToken,
                    new Dictionary<string, object> { ["mute"] = muted ? "muteOn" : "muteOff" }).ConfigureAwait(false);
            }
            catch (IpControl.RpcError)
            {
                var now = (await State().ConfigureAwait(false))?.Muted;
                if (now == null) throw;
                if (now != muted)
                {
                    if (WsToken.Length == 0) throw;
                    await Keys("KEY_MUTE").ConfigureAwait(false);
                }
            }
            return true;
        }

        /// <summary>
        /// <c>getTVStates</c> (input, volume, mute). Power is inferred: IP Control runs only while the TV is on, so an
        /// answer means on and a TV that cannot be reached (<see cref="IpControl.Unreachable"/>: refused, no route,
        /// timeout) counts as off; a refused token is an error.
        /// </summary>
        public async Task<TvState> State()
        {
            if (IpToken.Length == 0) return null;
            Dictionary<string, object> o;
            try { o = await (await Ip().ConfigureAwait(false)).Call("getTVStates", IpToken, timeoutMs: 4000).ConfigureAwait(false); }
            catch (IpControl.Unreachable) { return new TvState(false, null, null, null); }
            return ParseState(o);
        }

        /// <summary>
        /// <c>getTVStates</c>' answer as <see cref="TvState"/> (it answered: the TV is on). Lenient where TVs differ: the
        /// volume as number or text, mute as "muteOn"/"muteOff", "on"/"off" or a boolean.
        /// </summary>
        public static TvState ParseState(Dictionary<string, object> o)
        {
            int? volume = null;
            o.TryGetValue("volume", out var v);
            if (v is double d) volume = (int)d;
            else if (v is string vs && int.TryParse(vs.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)) volume = n;
            if (volume < 0 || volume > 100) volume = null;
            bool? muted = null;
            o.TryGetValue("mute", out var m);
            if (m is bool b) muted = b;
            else if (m is string ms)
                switch (ms.Trim().ToLowerInvariant())
                {
                    case "muteon": case "on": case "true": case "1": muted = true; break;
                    case "muteoff": case "off": case "false": case "0": muted = false; break;
                }
            var input = o.Str("inputSource").Trim();
            return new TvState(true, input.Length > 0 ? input : null, volume, muted);
        }

        /// <summary>
        /// Pairs IP Control: 1516 (2020+) first, then 1515 (2019 and older); the TV asks "Allow". False when no port
        /// answers at all (IP Remote off, or a TV without it): ipPort 0, the remote is paired alone. Any other failure
        /// (a refusal, a broken answer) ends the setup as before.
        /// </summary>
        async Task<bool> PairIpControl()
        {
            Exception last = null;
            bool answered = false;
            foreach (var port in IpPorts)
            {
                try
                {
                    var r = await (await Ip(port).ConfigureAwait(false)).Call("createAccessToken", null, timeoutMs: 40_000).ConfigureAwait(false);
                    answered = true;
                    var t = r.StrOrNull("AccessToken");
                    if (t == null) continue;
                    SetSecret("ipcontrol", t);
                    Put("ipPort", port);
                    return true;
                }
                catch (IpControl.Unreachable e) { last = e; }
                catch (Exception e) { last = e; answered = true; }
            }
            if (!answered)
            {
                Put("ipPort", 0);
                return false;
            }
            throw new IOException(T("samsungtv.error.ip_control", last != null ? Errors.Text(last) : T("samsungtv.error.no_answer")));
        }

        // ---- remote keys (WebSocket :8002) -------------------------------------------------------------------------

        /// <summary>The remote channel's port (the checks use a local server's).</summary>
        internal int RemotePort { get; set; } = 8002;

        /// <summary>The remote channel once the TV accepted it; the socket is closed on every other outcome.</summary>
        async Task<WebSocket> Connect(int waitMs)
        {
            var host = await HostAddress().ConfigureAwait(false);
            var name = Convert.ToBase64String(Encoding.UTF8.GetBytes(ClientName));
            var url = $"wss://{host}:{RemotePort}/api/v2/channels/samsung.remote.control?name={name}" + (WsToken.Length > 0 ? "&token=" + WsToken : "");
            string seen = null;
            var pin = S("certSha256");
            var ws = await WebSocket.Connect(url, 5000, pin, onCertificate: fp => seen = fp).ConfigureAwait(false);
            var deadline = DateTime.UtcNow.AddMilliseconds(waitMs);
            try
            {
                while (DateTime.UtcNow < deadline)
                {
                    var msg = Json.Parse(await ws.ReadText(Math.Max(500, (int)(deadline - DateTime.UtcNow).TotalMilliseconds)).ConfigureAwait(false));
                    switch (msg.Str("event"))
                    {
                        case "ms.channel.connect":
                            var t = msg.Obj("data").Str("token");
                            if (t.Length > 0 && t != WsToken) SetSecret("token", t);
                            if (pin.Length == 0 && seen != null) Host.EditSettings(Id, st => { if (st.Str("certSha256").Length == 0) st["certSha256"] = seen; });
                            return ws;
                        case "ms.channel.unauthorized": throw new IOException(T("samsungtv.error.denied"));
                        case "ms.channel.timeOut": throw new IOException(T("samsungtv.error.no_answer_tv"));
                    }
                }
                throw new IOException(T("samsungtv.error.timeout"));
            }
            catch { ws.Dispose(); throw; }
        }

        /// <summary>Sends remote keys (KEY_VOLUP …); "WAIT:&lt;ms&gt;" pauses.</summary>
        public async Task Keys(params string[] keys)
        {
            if (WsToken.Length == 0) throw new IOException(T("samsungtv.status.not_paired"));
            using (var ws = await Connect(8000).ConfigureAwait(false))
                foreach (var k in keys)
                {
                    if (k.StartsWith("WAIT:"))
                    {
                        if (!int.TryParse(k.Substring(5), out var ms)) ms = 500;
                        await Task.Delay(Math.Max(0, Math.Min(10_000, ms))).ConfigureAwait(false);
                        continue;
                    }
                    await ws.SendText(Json.Write(new Dictionary<string, object>
                    {
                        ["method"] = "ms.remote.control",
                        ["params"] = new Dictionary<string, object> { ["Cmd"] = "Click", ["DataOfCmd"] = k, ["Option"] = "false", ["TypeOfRemote"] = "SendRemoteKey" },
                    })).ConfigureAwait(false);
                    await Task.Delay(200).ConfigureAwait(false);
                }
        }

        // ---- discovery (the wizard's Fernseher; Android's SSDP search is not needed: Navi runs on the TV it finds) ----

        /// <summary>The device API the search asks (this TV's own; the checks' fake server).</summary>
        internal string DeviceApiUrl { get; set; } = TvDeviceApi.Url;

        /// <summary>
        /// This TV, as its own device API names it (Android's SamsungDiscovery asks every TV that answers SSDP; Tizen's
        /// Navi is the TV): one find with its LAN address, none when the API does not answer.
        /// </summary>
        public async Task<IReadOnlyList<Found>> Discover(long timeoutMs = 3000)
        {
            try
            {
                var r = await Http.Get(DeviceApiUrl, null, (int)Math.Max(500, Math.Min(timeoutMs, 5000))).ConfigureAwait(false);
                if (r.Code != 200) return new Found[0];
                var text = r.Text();
                var ip = DeviceIp(text);
                var f = ip.Length == 0 ? null : Device(text, ip);
                if (f != null) selfIp = ip;
                return f == null ? new Found[0] : new[] { f };
            }
            catch (Exception e) { Host.Log("samsungtv discovery: " + e.GetBaseException().Message); return new Found[0]; }
        }

        /// <summary>
        /// A Samsung TV from its <c>/api/v2/</c> answer ([json]) at [ip] (Android's SamsungDiscovery.device): „&lt;name&gt; ·
        /// &lt;model&gt;“ (the name without Samsung's „[TV] “, the model where the name lacks it), its detail „this TV“;
        /// null when the answer is no TV's.
        /// </summary>
        public static Found Device(string json, string ip)
        {
            var d = TvDeviceApi.Device(json);
            if (d.Count == 0) return null;
            var type = d.Str("type");
            if (type.Length > 0 && type.IndexOf("TV", StringComparison.OrdinalIgnoreCase) < 0) return null;
            var name = d.Str("name").Trim();
            if (name.StartsWith("[TV]", StringComparison.Ordinal)) name = name.Substring(4).Trim();
            var model = d.Str("modelName").Trim();
            if (model.Length == 0) model = d.Str("model").Trim();
            string label;
            if (name.Length == 0 && model.Length == 0) label = "Samsung TV";
            else if (name.Length == 0) label = model;
            else if (model.Length == 0 || name.IndexOf(model, StringComparison.OrdinalIgnoreCase) >= 0) label = name;
            else label = name + " · " + model;
            return new Found(label, ip, T("samsungtv.this_tv"));
        }

        /// <summary>A TV's address as discovery gives it: an IPv4 address or a host name (no scheme, no port).</summary>
        static readonly Regex HostPattern = new Regex(
            @"^(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}|[A-Za-z0-9](?:[A-Za-z0-9-]{0,62}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,62}[A-Za-z0-9])?)*)$",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// [found]'s address as the TV's, like the phone page's field; this TV's own address is kept as "" (this TV, asked
        /// anew from its device API). Another TV drops the pairing: its tokens, the pinned certificates and the IP Control
        /// port belong to the old one.
        /// </summary>
        public async Task<string> UseFound(Found found)
        {
            var addr = (found?.Address ?? "").Trim();
            if (!HostPattern.IsMatch(addr)) return T("samsungtv.discovery.bad_address");
            var value = addr == selfIp ? "" : addr;
            bool moved = false;
            Host.EditSettings(Id, st =>
            {
                moved = st.Str("host") != value;
                if (value.Length == 0) st.Remove("host"); else st["host"] = value;
                if (moved) { st.Remove("certSha256"); st.Remove("ipCertSha256"); st.Remove("ipPort"); }
            });
            if (moved) { foreach (var n in SecretNames) Host.SetSecret(Id + "." + n, null); ipc = null; }
            return await PhoneInput("host", value).ConfigureAwait(false);
        }

        /// <summary>Pairing on the TV: two "Allow" prompts (inputs, then keys); one where IP Control does not answer.</summary>
        public override SetupFlow Setup() => async ui =>
        {
            ui.Show(T("samsungtv.setup.inputs"), null, T("samsungtv.setup.inputs_hint"));
            bool inputs = await PairIpControl().ConfigureAwait(false);
            ui.Show(T("samsungtv.setup.keys"), null, T("samsungtv.setup.keys_hint"));
            (await Connect(30_000).ConfigureAwait(false)).Dispose();
            ui.Show(T("samsungtv.setup.done"), "✓",
                inputs ? T("samsungtv.setup.done_hint") : T("samsungtv.setup.done_no_inputs", await IpRemoteMenu().ConfigureAwait(false)));
        };

        /// <summary>Android's tools. Tizen's MCP has its own tv_input, tv_state and tv_key today.</summary>
        public override IReadOnlyList<Tool> Tools() => new[]
        {
            new Tool("tv_input", "Switches the Samsung TV directly to an input (HDMI1–HDMI4 or TV).",
                new[] { new ToolParam("input", "Input", options: Inputs) }, async a =>
                {
                    await Activate(a.Str("input")).ConfigureAwait(false);
                    return (object)("TV switched to " + a.Str("input") + ".");
                }),
            new Tool("tv_state", "Current input, volume and mute state of the Samsung TV.", null, async _ =>
            {
                if (IpToken.Length == 0) throw new ToolError("TV not paired");
                return (object)await (await Ip().ConfigureAwait(false)).Call("getTVStates", IpToken).ConfigureAwait(false);
            }),
            new Tool("tv_key", "Sends a key to the Samsung TV: KEY_VOLUP, KEY_VOLDOWN, KEY_MUTE, KEY_POWER …",
                new[] { new ToolParam("key", "Samsung key code") }, async a =>
                {
                    var k = a.Str("key").ToUpperInvariant();
                    if (!k.StartsWith("KEY_")) throw new ToolError("Key codes start with KEY_");
                    await Keys(k).ConfigureAwait(false);
                    return (object)("Key " + k + " sent.");
                }),
        };
    }
}
