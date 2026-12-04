using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.HomeAssistant;
using Navi.Core.Plugins.Jellyfin;
using Navi.Core.Plugins.SamsungTv;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// Android's JfDiscoveryTest, HaDiscoveryTest and SamsungDiscoveryTest's device answer, and the searches themselves
/// against fake responders on loopback (a Jellyfin server answering UDP 7359's question, a Home Assistant answering an
/// mDNS question, the TV's device API): never a real network.
/// </summary>
static class DiscoveryChecks
{
    const string Base = JfTest.BASE;

    static async Task RunAsync()
    {
        JellyfinParse();
        await JellyfinUse();
        await JellyfinSearch();
        HomeAssistantFound();
        await HomeAssistantUse();
        MdnsWire();
        await HomeAssistantSearch();
        SamsungDevice();
        await SamsungSearchAndUse();
        Eq(null, Discovery.CleanUrl("http://user@192.168.1.20:8096"), "clean url: no user info");
        Eq(null, Discovery.CleanUrl("http://192.168.1.20:8096/?a=1"), "clean url: no query");
        Eq("https://jf.example.com/jellyfin", Discovery.CleanUrl(" https://jf.example.com/jellyfin/ "), "clean url: a path kept, its slash dropped");
    }

    // ---- Jellyfin ----

    static void JellyfinParse()
    {
        var a = JfDiscovery.Parse("{\"Address\":\"http://192.168.1.20:8096/\",\"Id\":\"abc123\",\"Name\":\"Medienserver\",\"EndpointAddress\":null}").Value;
        Eq("abc123", a.Key, "jf discovery: id");
        Eq("Medienserver", a.Value.Name, "jf discovery: name");
        Eq("http://192.168.1.20:8096", a.Value.Address, "jf discovery: address without its slash");
        Eq("192.168.1.20", JfDiscovery.Parse("{\"Address\":\"http://192.168.1.20:8096\",\"Id\":\"x\"}").Value.Value.Name, "jf discovery: nameless by its host");
        Eq(false, JfDiscovery.Parse(JfDiscovery.AskText).HasValue, "jf discovery: the question is no server");
        Eq(false, JfDiscovery.Parse("{\"Name\":\"No address\"}").HasValue, "jf discovery: no address");
        Eq(false, JfDiscovery.Parse("{\"Address\":\"ftp://192.168.1.20\",\"Id\":\"x\"}").HasValue, "jf discovery: not http");
        Eq(false, JfDiscovery.Parse("{\"Address\":\"http://user@192.168.1.20:8096\",\"Id\":\"x\"}").HasValue, "jf discovery: user info");
        Eq(false, JfDiscovery.Parse("not json").HasValue, "jf discovery: not json");
        var list = JfDiscovery.Dedupe(new[]
        {
            new KeyValuePair<string, Found>("A1", new Found("Medienserver", "http://192.168.1.20:8096")),
            new KeyValuePair<string, Found>("a1", new Found("Medienserver", "http://192.168.1.20:8096")),
            new KeyValuePair<string, Found>("B2", new Found("Zweiter", "http://192.168.1.21:8096")),
        });
        Eq("Medienserver,Zweiter", string.Join(",", list.Select(f => f.Name)), "jf discovery: one per server");
    }

    static async Task JellyfinUse()
    {
        var host = new JfTest.Host();
        var p = new JellyfinPlugin();
        p.Init(host);
        Eq(null, await p.UseFound(new Found("Medienserver", Base + "/")), "jf use: the same server");
        Eq(Base, host.Setting("jellyfin", "url"), "jf use: its address");
        Eq(JfTest.TOKEN, host.Secret("jellyfin.token"), "jf use: the same server keeps the login");
        Eq(null, await p.UseFound(new Found("Zweiter", "http://192.168.1.21:8096")), "jf use: another server");
        Eq("http://192.168.1.21:8096", host.Setting("jellyfin", "url"), "jf use: the other address");
        Eq("", host.Secret("jellyfin.token"), "jf use: another server drops the login");
        var h2 = new JfTest.Host();
        var p2 = new JellyfinPlugin();
        p2.Init(h2);
        Eq(T("jellyfin.discovery.bad_address"), await p2.UseFound(new Found("?", "192.168.1.21 8096")), "jf use: a broken address");
        Eq(Base + "/", h2.Setting("jellyfin", "url"), "jf use: a broken address changes nothing");
    }

    /// <summary>A fake Jellyfin on loopback answers the question with its JSON (twice: two sends); the search lists it once.</summary>
    static async Task JellyfinSearch()
    {
        using (var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            int port = ((IPEndPoint)server.Client.LocalEndPoint).Port;
            int asked = 0;
            var loop = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var r = await server.ReceiveAsync();
                        if (Encoding.ASCII.GetString(r.Buffer) != JfDiscovery.AskText) continue;
                        Interlocked.Increment(ref asked);
                        var answer = Encoding.UTF8.GetBytes("{\"Address\":\"http://192.168.1.20:8096\",\"Id\":\"abc\",\"Name\":\"Medienserver\"}");
                        await server.SendAsync(answer, answer.Length, r.RemoteEndPoint);
                    }
                }
                catch (Exception) { }
            });
            var p = new JellyfinPlugin { DiscoveryTargets = new[] { IPAddress.Loopback }, DiscoveryPort = port };
            p.Init(new JfTest.Host());
            var found = await p.Discover(600);
            Eq(1, found.Count, "jf search: one server");
            Eq("Medienserver", found.FirstOrDefault()?.Name, "jf search: its name");
            Eq("http://192.168.1.20:8096", found.FirstOrDefault()?.Address, "jf search: its address");
            Eq(2, Volatile.Read(ref asked), "jf search: asked twice (a lost packet)");
        }
        // Nobody answers: an empty list after the time, no exception.
        using (var silent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            int port = ((IPEndPoint)silent.Client.LocalEndPoint).Port;
            var t0 = DateTime.UtcNow;
            var none = JfDiscovery.Find(300, new[] { IPAddress.Loopback }, port);
            Eq(0, none.Count, "jf search: nothing found");
            True((DateTime.UtcNow - t0).TotalMilliseconds < 2000, "jf search: ends with its time");
        }
    }

    // ---- Home Assistant ----

    static readonly Dictionary<string, string> Txt = new Dictionary<string, string>
    {
        ["location_name"] = "Zuhause", ["uuid"] = "0123abcd", ["version"] = "2026.11.0",
        ["internal_url"] = "http://192.168.1.40:8123/", ["base_url"] = "http://192.168.1.40:8123", ["requires_api_password"] = "True",
    };

    static Dictionary<string, string> With(Dictionary<string, string> d, string drop = null, params (string k, string v)[] add)
    {
        var c = new Dictionary<string, string>(d);
        if (drop != null) c.Remove(drop);
        foreach (var (k, v) in add) c[k] = v;
        return c;
    }

    static void HomeAssistantFound()
    {
        var a = HaDiscovery.Found("Home", Txt, "192.168.1.40", 8123).Value;
        Eq("0123abcd", a.Key, "ha found: uuid");
        Eq("Zuhause", a.Value.Name, "ha found: location name");
        Eq("http://192.168.1.40:8123", a.Value.Address, "ha found: internal url");
        Eq("https://ha.example.com", HaDiscovery.Found("Home", With(Txt, "internal_url", ("base_url", "https://ha.example.com")), "192.168.1.40", 8123).Value.Value.Address,
            "ha found: base url without an internal one");
        Eq("http://192.168.1.40:8123", HaDiscovery.Found("Home", new Dictionary<string, string> { ["base_url"] = "http://homeassistant.local:8123" }, "192.168.1.40", 8123).Value.Value.Address,
            "ha found: a .local name becomes the resolved address");
        var bare = HaDiscovery.Found("Home\\032Assistant", new Dictionary<string, string>(), "192.168.1.40", 8123).Value;
        Eq("Home Assistant", bare.Value.Name, "ha found: the service name unescaped");
        Eq("http://192.168.1.40:8123", bare.Value.Address, "ha found: host and port without urls");
        Eq("http://192.168.1.40:8123", bare.Key, "ha found: the url as its id");
        Eq("http://[fd00::40]:8123", HaDiscovery.Found("Home", new Dictionary<string, string>(), "fd00::40%eth0", 8123).Value.Value.Address, "ha found: ipv6 in brackets, zone dropped");
        Eq(false, HaDiscovery.Found("Home", new Dictionary<string, string> { ["base_url"] = "not a url" }, null, 0).HasValue, "ha found: nothing to reach");
        var b = HaDiscovery.Found("Home (2)", Txt, "192.168.1.40", 8123).Value;
        var other = HaDiscovery.Found("Other", new Dictionary<string, string> { ["uuid"] = "ffff" }, "192.168.1.41", 8123).Value;
        Eq("Zuhause,Other", string.Join(",", HaDiscovery.Dedupe(new[] { a, b, other }).Select(f => f.Name)), "ha found: one per installation");
    }

    static async Task HomeAssistantUse()
    {
        var host = new AccountFakes.Host();
        host.Settings("homeassistant")["url"] = "http://192.168.1.40:8123";
        host.Settings("homeassistant")["wsCertSha256"] = "aa";
        host.SetSecret("homeassistant.token", "t");
        var p = new HomeAssistantPlugin();
        p.Init(host);
        Eq(null, await p.UseFound(new Found("Zweites", "http://192.168.1.41:8123/")), "ha use: another server");
        Eq("http://192.168.1.41:8123", host.Setting("homeassistant", "url"), "ha use: its address");
        Eq(false, host.Settings("homeassistant").ContainsKey("wsCertSha256"), "ha use: the old pin goes");
        Eq("", host.Secret("homeassistant.token"), "ha use: the old token goes");
        host.SetSecret("homeassistant.token", "t");
        Eq(null, await p.UseFound(new Found("Zweites", "http://192.168.1.41:8123")), "ha use: the same server");
        Eq("t", host.Secret("homeassistant.token"), "ha use: the same server keeps the token");
        var h2 = new AccountFakes.Host();
        var p2 = new HomeAssistantPlugin();
        p2.Init(h2);
        True(await p2.UseFound(new Found("?", "192.168.1.40:8123")) != null, "ha use: a broken address is refused");
        Eq(false, h2.Settings("homeassistant").ContainsKey("url"), "ha use: a broken address changes nothing");
    }

    static void MdnsWire()
    {
        var q = Mdns.Query((HaDiscovery.Type, Mdns.Ptr));
        var asked = Mdns.Questions(q);
        Eq(1, asked.Count, "mdns: one question");
        Eq(HaDiscovery.Type, asked[0].name, "mdns: the service type");
        Eq(Mdns.Ptr, asked[0].type, "mdns: PTR");
        Eq(0, Mdns.Records(q).Count, "mdns: a query has no records");
        var inst = "Mein\\.Heim." + HaDiscovery.Type;
        var resp = Mdns.Response(0, new[] { (HaDiscovery.Type, Mdns.Ptr, Mdns.NameData(inst)) });
        var rs = Mdns.Records(resp);
        Eq(inst, rs.Single().Target, "mdns: a dot inside a label survives the round trip");
        Eq("Mein\\.Heim", Mdns.Label(inst, HaDiscovery.Type), "mdns: the instance's label");
        Eq("Mein.Heim", HaDiscovery.Unescape(Mdns.Label(inst, HaDiscovery.Type)), "mdns: unescaped");
        Eq(0, Mdns.Records(new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 5 }).Count, "mdns: a cut message reads as nothing");
        // A compression loop is no endless loop.
        var loop = new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12, 0, 12, 0, 1, 0, 0, 0, 0, 0, 0 };
        Eq(0, Mdns.Records(loop).Count, "mdns: a pointer loop is no record");
    }

    static byte[] U16(int port) => new[] { (byte)(port >> 8), (byte)port };

    static byte[] TxtData(Dictionary<string, string> txt)
    {
        var outp = new List<byte>();
        foreach (var kv in txt) { var b = Encoding.UTF8.GetBytes(kv.Key + "=" + kv.Value); outp.Add((byte)b.Length); outp.AddRange(b); }
        return outp.ToArray();
    }

    /// <summary>
    /// A fake responder on loopback: the first PTR question gets the PTR alone (a terse responder); the second round asks
    /// for SRV, TXT and the address, which it answers then.
    /// </summary>
    static async Task HomeAssistantSearch()
    {
        using (var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            int port = ((IPEndPoint)server.Client.LocalEndPoint).Port;
            var inst = "Home Assistant." + HaDiscovery.Type;
            var seen = new List<string>();
            var loop = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var r = await server.ReceiveAsync();
                        var records = new List<(string, int, byte[])>();
                        foreach (var (name, type) in Mdns.Questions(r.Buffer))
                        {
                            lock (seen) seen.Add(type + " " + name);
                            if (type == Mdns.Ptr && name == HaDiscovery.Type) records.Add((HaDiscovery.Type, Mdns.Ptr, Mdns.NameData(inst)));
                            if (type == Mdns.Srv && name == inst)
                                records.Add((inst, Mdns.Srv, new byte[] { 0, 0, 0, 0 }.Concat(U16(8123)).Concat(Mdns.NameData("ha.local")).ToArray()));
                            if (type == Mdns.Txt && name == inst) records.Add((inst, Mdns.Txt, TxtData(With(Txt, "internal_url", ("base_url", "http://homeassistant.local:8123")))));
                            if (type == Mdns.A && name == "ha.local") records.Add(("ha.local", Mdns.A, new byte[] { 192, 168, 1, 40 }));
                        }
                        var resp = Mdns.Response(0, records);
                        await server.SendAsync(resp, resp.Length, r.RemoteEndPoint);
                    }
                }
                catch (Exception) { }
            });
            var p = new HomeAssistantPlugin { DiscoveryTarget = new IPEndPoint(IPAddress.Loopback, port) };
            p.Init(new AccountFakes.Host());
            var found = await p.Discover(900);
            Eq(1, found.Count, "ha search: one installation");
            Eq("Zuhause", found.FirstOrDefault()?.Name, "ha search: named by its TXT");
            Eq("http://192.168.1.40:8123", found.FirstOrDefault()?.Address, "ha search: its .local url on the resolved address");
            lock (seen)
            {
                True(seen.Contains(Mdns.Srv + " " + inst) && seen.Contains(Mdns.Txt + " " + inst), "ha search: the second round asks for what was missing");
                True(seen.Contains(Mdns.A + " ha.local"), "ha search: and the target's address");
            }
        }
    }

    // ---- Samsung (this TV) ----

    const string DeviceJson = "{\"device\":{\"type\":\"Samsung SmartTV\",\"name\":\"[TV] Wohnzimmer\",\"modelName\":\"QE65Q60RAT\",\"model\":\"19_MUSEL_UHD\",\"ip\":\"192.168.1.30\"}}";

    static void SamsungDevice()
    {
        var f = SamsungTvPlugin.Device(DeviceJson, "192.168.1.30");
        Eq("Wohnzimmer · QE65Q60RAT", f?.Name, "samsung device: name and model");
        Eq("192.168.1.30", f?.Address, "samsung device: its address");
        Eq(T("samsungtv.this_tv"), f?.Detail, "samsung device: this TV");
        Eq("QE65Q60RAT", SamsungTvPlugin.Device("{\"device\":{\"modelName\":\"QE65Q60RAT\"}}", "x")?.Name, "samsung device: the model alone");
        Eq("Samsung QE65Q60RAT", SamsungTvPlugin.Device("{\"device\":{\"name\":\"Samsung QE65Q60RAT\",\"modelName\":\"QE65Q60RAT\"}}", "x")?.Name, "samsung device: a name with its model");
        Eq("Samsung TV", SamsungTvPlugin.Device("{\"device\":{\"type\":\"Samsung SmartTV\"}}", "x")?.Name, "samsung device: no name");
        Eq(null, SamsungTvPlugin.Device("{\"device\":{\"type\":\"Speaker\"}}", "x"), "samsung device: not a TV");
        Eq(null, SamsungTvPlugin.Device("[]", "x"), "samsung device: no device");
    }

    static async Task SamsungSearchAndUse()
    {
        using (var api = new NetFakes.Server(r => (200, DeviceJson)))
        {
            var host = new AccountFakes.Host();
            host.SetSecret("samsungtv.token", "w");
            host.SetSecret("samsungtv.ipcontrol", "i");
            host.Settings("samsungtv")["ipCertSha256"] = "pin";
            var p = new SamsungTvPlugin { DeviceApiUrl = api.Url + "/api/v2/" };
            p.Init(host);
            var found = await p.Discover(1000);
            Eq(1, found.Count, "samsung search: this TV");
            Eq("192.168.1.30", found.FirstOrDefault()?.Address, "samsung search: its address");
            Eq(null, await p.UseFound(found[0]), "samsung use: this TV");
            Eq(null, host.Setting("samsungtv", "host"), "samsung use: this TV stays \"\" (asked anew)");
            Eq("w", host.Secret("samsungtv.token"), "samsung use: this TV keeps its pairing");
            Eq(null, await p.UseFound(new Found("Andere", "192.168.1.31")), "samsung use: another TV");
            Eq("192.168.1.31", host.Setting("samsungtv", "host"), "samsung use: its address");
            Eq("", host.Secret("samsungtv.token"), "samsung use: another TV drops the pairing");
            Eq(null, host.Setting("samsungtv", "ipCertSha256"), "samsung use: and the pin");
            True(await p.UseFound(new Found("?", "http://192.168.1.31:8001")) != null, "samsung use: a URL is no TV address");
        }
        using (var down = new NetFakes.Server(r => (500, "")))
        {
            var p = new SamsungTvPlugin { DeviceApiUrl = down.Url + "/api/v2/" };
            p.Init(new AccountFakes.Host());
            Eq(0, (await p.Discover(500)).Count, "samsung search: no answer, nothing found");
        }
    }
}
