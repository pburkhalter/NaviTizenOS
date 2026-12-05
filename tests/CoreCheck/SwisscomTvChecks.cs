using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.SwisscomTv;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// The Swisscom TV plugin (live TV in Wingo TV or blue TV on the TV): its guide client on made-up answers in the backend's
/// shape (Android's Epg: hours fetched once, batches, the running broadcast's id), the lineup, the deep link's payload, the
/// brand (set, or the installed app's), playing a channel on a scripted TV (a cold start with the deep link, a running app
/// brought up as it was, no broadcast), the phone page, and <see cref="DirectHttp"/> (the path past the Q60R's libcurl)
/// against local servers. Nothing here reaches Swisscom: every answer is made up (its notice: nothing of the guide goes
/// into the repo).
/// </summary>
static class SwisscomTvChecks
{
    const long Hour = 3_600_000L;

    static async Task RunAsync()
    {
        Payload();
        ParseGuide();
        Still();
        Lineup();
        await Window();
        await Play();
        await Phone();
        await Direct();
    }

    // ---- the payload ----------------------------------------------------------------------------------------------------

    static void Payload()
    {
        Eq("{\"values\":\"/tv/detail/t065118193de6abb\"}", SwisscomTvPlugin.Payload("/tv/detail/t065118193de6abb"), "swisscomtv: Smart Hub's payload, as tested on the Q60R");
        Eq("http://samsung.com/appcontrol/operation/eden_resume", SwisscomTvPlugin.EdenResume, "swisscomtv: the deep link's operation");
        Eq("wingo SKCwdZ5Hwg.wingotv https://services.sg101.wingo.winp01.sctv.ch|blue SKCwdZ5Hxp.swisscombluetv https://services.sg101.prd.sctv.ch",
            string.Join("|", SwisscomTvPlugin.Brands.Select(b => b.Id + " " + b.AppId + " " + b.Host)), "swisscomtv: the brands, Wingo first");
        Eq("srf2", SwisscomTvPlugin.Norm("SRF zwei"), "swisscomtv: names compared like Android's");
        Eq(20, SwisscomTvPlugin.Preset.Count, "swisscomtv: Android's preset");
        Eq("399,1,SRF 1", SwisscomTvPlugin.Preset[0].Id + "," + SwisscomTvPlugin.Preset[0].Number + "," + SwisscomTvPlugin.Preset[0].Name, "swisscomtv: the preset starts with SRF 1");
    }

    // ---- the guide client -----------------------------------------------------------------------------------------------

    static string Iso(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>A list answer in the backend's shape: per channel id its broadcasts (title, start, end, subtitle, id).</summary>
    static string ListAnswer(IEnumerable<(string channel, IEnumerable<(string title, long start, long end, string sub, string id)> items)> chans) =>
        Json.Write(new Dictionary<string, object>
        {
            ["Status"] = new Dictionary<string, object> { ["Status"] = "OK" },
            ["Nodes"] = new Dictionary<string, object>
            {
                ["Items"] = chans.Select(c => (object)new Dictionary<string, object>
                {
                    ["Domain"] = "TV", ["Identifier"] = c.channel, ["Kind"] = "Channel",
                    ["Content"] = new Dictionary<string, object>
                    {
                        ["Description"] = new Dictionary<string, object> { ["Title"] = "Kanal " + c.channel },
                        ["Nodes"] = new Dictionary<string, object>
                        {
                            ["Items"] = c.items.Select(b =>
                            {
                                var d = new Dictionary<string, object> { ["Title"] = b.title };
                                if (b.sub != null) d["Subtitle"] = b.sub;
                                return (object)new Dictionary<string, object>
                                {
                                    ["Domain"] = "TV", ["Identifier"] = b.id, ["Kind"] = "Broadcast", ["Channel"] = c.channel,
                                    ["Content"] = new Dictionary<string, object> { ["Description"] = d, ["Nodes"] = new Dictionary<string, object> { ["Items"] = new List<object>() } },
                                    ["Availabilities"] = new List<object> { new Dictionary<string, object> { ["AvailabilityStart"] = Iso(b.start), ["AvailabilityEnd"] = Iso(b.end) } },
                                };
                            }).ToList(),
                        },
                    },
                }).ToList(),
            },
        });

    static void ParseGuide()
    {
        long t = 1_795_000_000_000L - 1_795_000_000_000L % Hour;
        var json = Json.Parse(ListAnswer(new List<(string, IEnumerable<(string, long, long, string, string)>)>
        {
            ("651", new List<(string, long, long, string, string)>
            {
                ("Wetterfilm", t - Hour, t + Hour, null, "t0651aaaa"), ("Nachrichten", t + Hour, t + Hour + 20 * 60_000L, "Am Abend", "t0651bbbb"),
                ("", t + 2 * Hour, t + 3 * Hour, null, "t0651cccc"), ("Rückwärts", t + 3 * Hour, t + 3 * Hour, null, "t0651dddd"),
            }),
            ("399", new List<(string, long, long, string, string)> { ("Tagesschau", t, t + Hour, null, null) }),
        }));
        var got = Epg.Parse(json);
        Eq("399,651", string.Join(",", got.Keys.OrderBy(k => k)), "swisscomtv guide: per channel id");
        var vox = got["651"];
        Eq(2, vox.Count, "swisscomtv guide: a broadcast without a title or with no length is left out");
        Eq("Wetterfilm|t0651aaaa|" + (t - Hour) + "|" + (t + Hour), vox[0].Title + "|" + vox[0].Id + "|" + vox[0].Start + "|" + vox[0].End, "swisscomtv guide: title, id and times");
        Eq("Am Abend", vox[1].Subtitle, "swisscomtv guide: the subtitle");
        Eq(null, got["399"][0].Id, "swisscomtv guide: a broadcast without an id");
        Eq(0, Epg.Parse(Json.Parse("{\"Status\":{}}")).Count, "swisscomtv guide: an answer without nodes is empty");
    }

    /// <summary>A broadcast whose pictures are [images] (role, content path), in the guide's level=minimal shape (as served 2026-12-05).</summary>
    static Dictionary<string, object> Pictured(params (string role, string path)[] images) => new Dictionary<string, object>
    {
        ["Content"] = new Dictionary<string, object>
        {
            ["Nodes"] = new Dictionary<string, object>
            {
                ["Items"] = images.Select(i => (object)new Dictionary<string, object> { ["Kind"] = "Image", ["Role"] = i.role, ["ContentPath"] = i.path }).ToList(),
            },
        },
    };

    /// <summary>A broadcast's still (Android fe5a30f's StillTest): the Stage picture first, else the Landscape one, else none.</summary>
    static void Still()
    {
        const string root = "https://guide.example.com";
        Eq(root + "/content/images/tv/program/p1_Backdrop_W1920.jpg",
            Epg.Still(root, Pictured(("Lane", "tv/program/1/p1_BannerL2"), ("Landscape", "tv/program/1/p1_Backdrop"), ("Stage", "tv/program/p1_Backdrop"))),
            "swisscomtv still: the Stage picture first");
        Eq(root + "/content/images/tv/program/1/p1_Backdrop_W1920.jpg", Epg.Still(root, Pictured(("Landscape", "tv/program/1/p1_Backdrop"))),
            "swisscomtv still: the Landscape picture without a Stage one");
        Eq(null, Epg.Still(root, Pictured(("Lane", "tv/program/1/p1_BannerL2"))), "swisscomtv still: no Stage or Landscape picture, none");
        Eq(null, Epg.Still(root, new Dictionary<string, object> { ["Content"] = new Dictionary<string, object>() }), "swisscomtv still: no pictures, none");
        Eq(null, Epg.Still(root, Pictured(("Stage", ""))), "swisscomtv still: an empty path, none");
        long t = 1_795_000_000_000L - 1_795_000_000_000L % Hour;
        var b = Pictured(("Stage", "tv/program/p1_Backdrop"));
        ((Dictionary<string, object>)b["Content"])["Description"] = new Dictionary<string, object> { ["Title"] = "Wetterfilm" };
        b["Availabilities"] = new List<object> { new Dictionary<string, object> { ["AvailabilityStart"] = Iso(t), ["AvailabilityEnd"] = Iso(t + Hour) } };
        var answer = new Dictionary<string, object>
        {
            ["Nodes"] = new Dictionary<string, object>
            {
                ["Items"] = new List<object>
                {
                    new Dictionary<string, object>
                    {
                        ["Identifier"] = "651",
                        ["Content"] = new Dictionary<string, object> { ["Nodes"] = new Dictionary<string, object> { ["Items"] = new List<object> { b } } },
                    },
                },
            },
        };
        var got = Epg.Parse(Json.Parse(Json.Write(answer)), root);
        Eq(root + "/content/images/tv/program/p1_Backdrop_W1920.jpg", got["651"][0].Image, "swisscomtv guide: a broadcast carries its still");
    }

    static void Lineup()
    {
        var text = "[" + string.Join(",", new[]
        {
            "{\"Identifier\":\"651\",\"Title\":\"VOX\",\"Position\":29,\"State\":\"Active\",\"Visibility\":\"Visible\",\"Description\":\"a } and a \\\" in text {\"}",
            "{\"Identifier\":\"399\",\"Title\":\"SRF 1\",\"Position\":1,\"State\":\"Active\",\"Visibility\":\"Visible\",\"Images\":[{\"Role\":\"x\"}]}",
            "{\"Identifier\":\"1221\",\"Title\":\"blue Zoom D\",\"Position\":0,\"Positions\":[{\"Position\":0},{\"Position\":12},{\"Position\":7,\"End\":\"2020-01-01T00:00:00Z\"}],\"State\":\"Active\",\"Visibility\":\"Visible\"}",
            "{\"Identifier\":\"9\",\"Title\":\"Hidden\",\"Position\":3,\"State\":\"Active\",\"Visibility\":\"Hidden\"}",
            "{\"Identifier\":\"8\",\"Title\":\"Gone\",\"Position\":4,\"State\":\"Inactive\",\"Visibility\":\"Visible\"}",
            "{\"Identifier\":\"77\",\"Title\":\"No number\",\"State\":\"Active\",\"Visibility\":\"Visible\"}",
        }) + "]";
        var list = Epg.ParseLineup(text);
        Eq("1 SRF 1,12 blue Zoom D,29 VOX,0 No number", string.Join(",", list.Select(c => c.Number + " " + c.Name)),
            "swisscomtv lineup: visible, active, by number (the lowest running position when none; none last); braces in texts skipped");
    }

    /// <summary>A scripted guide backend: answers list requests from [programs] and records every URL.</summary>
    sealed class FakeBackend
    {
        public readonly List<string> Urls = new List<string>();
        public Func<string, bool> Fails = _ => false;
        public string LineupText = "[]";
        public readonly Dictionary<string, List<(string title, long start, long end, string sub, string id)>> Programs =
            new Dictionary<string, List<(string, long, long, string, string)>>();

        public Task<Http.Response> Get(string url, IDictionary<string, string> headers, int timeoutMs)
        {
            lock (Urls) Urls.Add(url);
            if (Fails(url)) return Task.FromException<Http.Response>(new IOException("down"));
            if (url.EndsWith("/portfolio/tv/channels")) return Task.FromResult(new Http.Response(200, Encoding.UTF8.GetBytes(LineupText)));
            var ids = url.Substring(url.IndexOf("(ids=", StringComparison.Ordinal) + 5).Split(';')[0].Split(',');
            var body = ListAnswer(ids.Where(Programs.ContainsKey).OrderBy(i => i, StringComparer.Ordinal)
                .Select(i => (i, (IEnumerable<(string, long, long, string, string)>)Programs[i])));
            return Task.FromResult(new Http.Response(200, Encoding.UTF8.GetBytes(body)));
        }
    }

    static async Task Window()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long h = now - now % Hour;
        var be = new FakeBackend();
        var ids = Enumerable.Range(1, 25).Select(i => i.ToString()).ToList();
        long m = now - now % 60_000L;
        foreach (var id in ids) be.Programs[id] = new List<(string, long, long, string, string)> { ("Jetzt " + id, m - 30 * 60_000L, m + 30 * 60_000L, null, "t" + id + "a"), ("Später " + id, m + 30 * 60_000L, m + 3 * Hour, null, "t" + id + "b") };
        var logs = new List<string>();
        var epg = new Epg("https://guide.invalid/", s => { lock (logs) logs.Add(s); }, get: be.Get);
        Eq("https://guide.invalid/catalog/tv/channels/list/(ids=1,2;start=202611281000;end=202611281300;level=minimal)",
            epg.ListUrl(new[] { "1", "2" }, Date("2026-11-28T10:00:00Z"), Date("2026-11-28T13:00:00Z")), "swisscomtv guide: Android's request (UTC stamps)");

        var g = await epg.Window(ids, h, h + 2 * Hour);
        Eq(2, be.Urls.Count, "swisscomtv guide: 25 channels in batches of 20");
        Eq(25, g.Count, "swisscomtv guide: every channel answered");
        Eq("Jetzt 7,Später 7", string.Join(",", g["7"].Select(p => p.Title)), "swisscomtv guide: sorted by start, the one running at the start included");
        await epg.Window(ids, h + Hour / 2, h + 2 * Hour);
        Eq(2, be.Urls.Count, "swisscomtv guide: fetched hours are not asked again");
        await epg.Window(ids, h, h + 3 * Hour);
        Eq(4, be.Urls.Count, "swisscomtv guide: only the missing hour is asked (once per batch)");
        True(be.Urls[2].Contains("start=" + Stamp(h + 2 * Hour)), "swisscomtv guide: from the first missing hour");

        var nn = await epg.NowNext(new[] { "3" });
        Eq("Jetzt 3 → Später 3", nn["3"].Now?.Title + " → " + nn["3"].Next?.Title, "swisscomtv guide: now and next");
        Eq("t3a", epg.Known("3", now)?.Id, "swisscomtv guide: the running broadcast as fetched (no request)");

        // Two callers at once share the hours (the second waits for the first's request).
        var slow = new FakeBackend();
        slow.Programs["1"] = be.Programs["1"];
        var gate = new TaskCompletionSource<bool>();
        int asked = 0;
        var e2 = new Epg("https://guide.invalid", null, get: async (u, hh, tt) =>
        {
            Interlocked.Increment(ref asked);
            await gate.Task;
            return await slow.Get(u, hh, tt);
        });
        var first = e2.Window(new[] { "1" }, h, h + Hour);
        var second = e2.Window(new[] { "1" }, h, h + Hour);
        await Task.Delay(50);
        gate.SetResult(true);
        var r1 = await first;
        var r2 = await second;
        Eq(1, asked, "swisscomtv guide: an hour being fetched is waited for, not asked twice");
        Eq("Jetzt 1", r2["1"].First().Title + (r1.Count == 1 ? "" : "?"), "swisscomtv guide: the waiting caller gets it too");

        // A failed request answers with what is known and is tried again next time.
        var down = new FakeBackend { Fails = _ => true };
        var e3 = new Epg("https://guide.invalid", s => { lock (logs) logs.Add(s); }, get: down.Get);
        Eq(0, (await e3.Window(new[] { "1" }, h, h + Hour)).Count, "swisscomtv guide: a failure is empty, not an exception");
        await e3.Window(new[] { "1" }, h, h + Hour);
        Eq(2, down.Urls.Count, "swisscomtv guide: a failed hour is asked again");
        True(logs.Any(l => l.StartsWith("swisscomtv: guide: down")), "swisscomtv guide: the failure is logged");

        // The lineup: read once a day, a failure keeps what was known.
        be.LineupText = "[{\"Identifier\":\"651\",\"Title\":\"VOX\",\"Position\":29,\"State\":\"Active\",\"Visibility\":\"Visible\"}]";
        Eq("651", (await epg.Lineup()).Single().Id, "swisscomtv lineup: downloaded");
        int before = be.Urls.Count;
        await epg.Lineup();
        Eq(before, be.Urls.Count, "swisscomtv lineup: kept for a day");
        Eq(0, (await e3.Lineup()).Count, "swisscomtv lineup: a failure without one known is empty");
    }

    static long Date(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

    static string Stamp(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);

    // ---- playing a channel ----------------------------------------------------------------------------------------------

    const string Wingo = "SKCwdZ5Hwg.wingotv", Blue = "SKCwdZ5Hxp.swisscombluetv";

    static (SwisscomTvPlugin plugin, FakeHost tv, FakeBackend backend, Config cfg) Plugin(string name, params (string app, AppRun state)[] apps)
    {
        var dir = Path.Combine(Check.Dir, "swisscomtv-" + name);
        Directory.CreateDirectory(dir);
        var tv = new FakeHost { DataDir = dir };
        foreach (var (app, state) in apps) tv.States[app] = state;
        var cfg = Config.Load(dir);
        var p = new SwisscomTvPlugin();
        var be = new FakeBackend();
        p.Get = be.Get;
        p.Init(new AppPluginHost(cfg, Secrets.Load(dir), tv));
        return (p, tv, be, cfg);
    }

    static async Task<bool> Until(Func<bool> c)
    {
        for (int i = 0; i < 100 && !c(); i++) await Task.Delay(20);
        return c();
    }

    static async Task Play()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var vox = new TvChannel("651", 29, "VOX");

        var (p, tv, be, cfg) = Plugin("missing");
        Eq(false, p.Status().Ready, "swisscomtv: not ready without an app");
        Eq("Wingo TV app not installed", p.Status().Text, "swisscomtv: why (Wingo first)");
        await Throws(() => p.Play(vox, null), "not installed", "swisscomtv: playing without the app");

        // Only blue TV installed: the brand follows the app (its guide host and logos too).
        (p, tv, be, cfg) = Plugin("blue", (Blue, AppRun.Stopped));
        True(await Until(() => p.Status().Ready), "swisscomtv: ready with blue TV's app");
        Eq("blue", p.Current.Id, "swisscomtv: the installed brand");
        Eq(Blue, p.AppPackage, "swisscomtv: blue TV's app");
        Eq("https://services.sg101.prd.sctv.ch/content/images/tv/channel/651_image_7_W176.png", p.Logo(vox), "swisscomtv: blue TV's logo host");
        be.Programs["651"] = new List<(string, long, long, string, string)> { ("Film", now - Hour, now + Hour, null, "t0651blue") };
        await p.Play(vox, null);
        True(be.Urls.Last().StartsWith("https://services.sg101.prd.sctv.ch/catalog/tv/channels/list/(ids=651;"), "swisscomtv: blue TV's guide host");
        Eq(Blue + " {\"values\":\"/tv/detail/t0651blue\"}", tv.Launches.Last().app + " " + tv.Launches.Last().extra["PAYLOAD"], "swisscomtv blue: the deep link");
        // Set by the person: wins over what is installed.
        cfg.SetPluginSetting("swisscomtv", "brand", "wingo");
        Eq(Wingo, p.AppPackage, "swisscomtv: config brand wingo");
        Eq("Wingo TV app not installed", p.Status().Text, "swisscomtv: the chosen brand's app is missing");

        // Both installed: Wingo first. Not running: the running broadcast's page.
        (p, tv, be, cfg) = Plugin("cold", (Wingo, AppRun.Stopped), (Blue, AppRun.Stopped));
        True(await Until(() => p.Status().Ready), "swisscomtv: ready once the app is found");
        Eq("wingo", p.Current.Id, "swisscomtv: Wingo first");
        Eq("Ready (20 channels)", p.Status().Text, "swisscomtv: Android's preset of 20");
        be.Programs["651"] = new List<(string, long, long, string, string)> { ("Film", now - Hour, now + Hour, null, "t065118193de6abb"), ("Später", now + Hour, now + 2 * Hour, null, "t0651later") };
        await p.Play(vox, null);
        var l = tv.Launches.Single();
        Eq(Wingo + " " + SwisscomTvPlugin.EdenResume, l.app + " " + l.op, "swisscomtv cold: the deep link");
        Eq("{\"values\":\"/tv/detail/t065118193de6abb\"}", l.extra["PAYLOAD"], "swisscomtv cold: the running broadcast's page");
        Eq("https://services.sg101.wingo.winp01.sctv.ch/content/images/tv/channel/651_image_7_W176.png", p.Logo(vox), "swisscomtv: Wingo's logo host");

        // A later broadcast of the guide opens its own page.
        tv.States[Wingo] = AppRun.Stopped;
        await p.Play(vox, new TvProgram("Später", now + Hour, now + 2 * Hour, id: "t0651later"));
        Eq("{\"values\":\"/tv/detail/t0651later\"}", tv.Launches.Last().extra["PAYLOAD"], "swisscomtv: a later broadcast's page");
        Eq(true, p.OpensLater, "swisscomtv: later broadcasts open (the guide on)");

        // Running behind Navi or in front: it ignores a deep link, so it comes up as it was (never ended, no hint).
        foreach (var running in new[] { AppRun.Background, AppRun.Front })
        {
            tv.States[Wingo] = running;
            int asked = be.Urls.Count;
            await p.Play(vox, null);
            Eq(null, tv.Launches.Last().op, "swisscomtv " + running + ": the app as it was");
            Eq(asked, be.Urls.Count, "swisscomtv " + running + ": no guide asked");
        }

        // No broadcast known (the guide does not answer): the app as it is.
        tv.States[Wingo] = AppRun.Stopped;
        be.Fails = _ => true;
        await p.Play(new TvChannel("399", 1, "SRF 1"), null);
        Eq(null, tv.Launches.Last().op, "swisscomtv no broadcast: a plain start");
        be.Fails = _ => false;

        // Back to live: the app as it was.
        await p.ResumeLive();
        Eq(null, tv.Launches.Last().op, "swisscomtv resume: a plain start");
    }

    // ---- the phone page -------------------------------------------------------------------------------------------------

    static async Task Phone()
    {
        var (p, _, be, cfg) = Plugin("phone", (Wingo, AppRun.Stopped));
        var steps = p.PhoneSteps();
        Eq("20 channels (default list)", (steps[0] as PhoneStep.Done)?.Value, "swisscomtv phone: the preset");
        Eq(null, await p.PhoneInput("add", "29 651 VOX"), "swisscomtv phone: number, id and name");
        var list = await p.Channels();
        Eq(21, list.Count, "swisscomtv phone: one more");
        Eq("29 VOX", list.Last().Number + " " + list.Last().Name, "swisscomtv phone: by number");
        Eq("21 channels (own list)", (p.PhoneSteps()[0] as PhoneStep.Done)?.Value, "swisscomtv phone: an own list");
        be.LineupText = "[{\"Identifier\":\"321\",\"Title\":\"Kabel Eins\",\"Position\":30,\"State\":\"Active\",\"Visibility\":\"Visible\"}]";
        Eq(null, await p.PhoneInput("add", "30 Kabel eins"), "swisscomtv phone: number and name, the id from the lineup");
        Eq("321", (await p.Channels()).Last().Id, "swisscomtv phone: the lineup's id");
        Eq(T("swisscomtv.error.not_in_lineup", "Nope TV"), await p.PhoneInput("add", "31 Nope TV"), "swisscomtv phone: unknown name");
        Eq(T("swisscomtv.error.add_format"), await p.PhoneInput("add", "VOX"), "swisscomtv phone: no number");
        Eq(null, await p.PhoneInput("remove", "29"), "swisscomtv phone: remove by number");
        True((await p.Channels()).All(c => c.Id != "651"), "swisscomtv phone: removed");
        Eq("No channel “Nope” in the list.", await p.PhoneInput("remove", "Nope"), "swisscomtv phone: remove unknown");
        Eq(null, await p.PhoneInput("epg", ""), "swisscomtv phone: the guide off");
        Eq(false, p.OpensLater, "swisscomtv phone: the guide off: later broadcasts are announced");
        Eq(0, (await p.NowNext(new[] { "399" })).Count, "swisscomtv phone: the guide off asks nothing");
        await p.PhoneInput("epg", "");
        Eq(true, p.OpensLater, "swisscomtv phone: the guide on again");
        Eq(null, await p.PhoneInput("reset", ""), "swisscomtv phone: back to the preset");
        Eq(20, (await p.Channels()).Count, "swisscomtv phone: the preset again");
        Eq("Channels open in: Wingo TV|Switch to blue TV", (p.PhoneSteps()[1] as PhoneStep.Text)?.Value + "|" + (p.PhoneSteps()[2] as PhoneStep.Action)?.Label,
            "swisscomtv phone: the brand and the other one");
        Eq(null, await p.PhoneInput("brand", ""), "swisscomtv phone: switch the brand");
        Eq("blue", cfg.PluginSetting("swisscomtv", "brand"), "swisscomtv phone: plugins.swisscomtv.brand");
        Eq("SKCwdZ5Hxp.swisscombluetv", p.AppPackage, "swisscomtv phone: blue TV's app now");
        await p.PhoneInput("brand", "wingo");
        Eq("wingo", cfg.PluginSetting("swisscomtv", "brand"), "swisscomtv phone: a brand by its id");
        cfg.Flush();
    }

    // ---- DirectHttp ---------------------------------------------------------------------------------------------------

    /// <summary>A loopback server that writes [answer] raw after reading a request's headers; dispose to stop.</summary>
    sealed class Raw : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        public string Url { get; }
        public string LastRequest = "";

        public Raw(Action<Stream> answer)
        {
            listener.Start();
            Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/x?y=1";
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = listener.AcceptTcpClient();
                        new Thread(() =>
                        {
                            using (c)
                            {
                                var s = c.GetStream();
                                var head = new StringBuilder();
                                int tail = 0;
                                while (tail != 0x0D0A0D0A) { int b = s.ReadByte(); if (b < 0) return; tail = (tail << 8) | b; head.Append((char)b); }
                                LastRequest = head.ToString();
                                try { answer(s); } catch (IOException) { } catch (ObjectDisposedException) { }
                            }
                        }) { IsBackground = true }.Start();
                    }
                }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { } // stopped before this thread first accepted
            }) { IsBackground = true }.Start();
        }

        public void Dispose() => listener.Stop();
    }

    static void Write(Stream s, byte[] b) { s.Write(b, 0, b.Length); s.Flush(); }
    static void Write(Stream s, string t) => Write(s, Encoding.UTF8.GetBytes(t));

    static byte[] Gzip(string text)
    {
        var ms = new MemoryStream();
        using (var z = new GZipStream(ms, CompressionMode.Compress, true)) { var b = Encoding.UTF8.GetBytes(text); z.Write(b, 0, b.Length); }
        return ms.ToArray();
    }

    static async Task Direct()
    {
        using (var srv = new Raw(s => Write(s, "HTTP/1.1 200 OK\r\nContent-Length: 11\r\nX-Two: a\r\nX-Two: b\r\n\r\n{\"ok\":true}")))
        {
            var r = await DirectHttp.Get(srv.Url, Http.Headers(("User-Agent", "Mozilla/5.0"), ("Accept-Language", "de")));
            Eq("200 {\"ok\":true}", r.Code + " " + r.Text(), "direct: a body by Content-Length");
            Eq("a, b", r.Header("x-two"), "direct: repeated headers joined");
            True(srv.LastRequest.StartsWith("GET /x?y=1 HTTP/1.1\r\n"), "direct: the path and query");
            True(srv.LastRequest.Contains("Accept-Language: de\r\n") && srv.LastRequest.Contains("Accept-Encoding: gzip\r\n")
                && srv.LastRequest.Contains("Accept: application/json\r\n") && srv.LastRequest.Contains("Host: 127.0.0.1:"), "direct: the request's headers");
        }
        using (var srv = new Raw(s => Write(s, "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n4\r\nWing\r\n2;x=y\r\no!\r\n0\r\n\r\n")))
            Eq("Wingo!", (await DirectHttp.Get(srv.Url)).Text(), "direct: chunked");
        var big = string.Concat(Enumerable.Repeat("{\"Identifier\":\"1\"},", 2000));
        var zipped = Gzip(big);
        using (var srv = new Raw(s => { Write(s, "HTTP/1.1 200 OK\r\nContent-Encoding: gzip\r\nContent-Length: " + zipped.Length + "\r\n\r\n"); Write(s, zipped); }))
            Eq(big, (await DirectHttp.Get(srv.Url)).Text(), "direct: gzip unpacked");
        using (var srv = new Raw(s => Write(s, "HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nuntil the end")))
            Eq("until the end", (await DirectHttp.Get(srv.Url)).Text(), "direct: a body until the server closes");
        using (var srv = new Raw(s => Write(s, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n")))
            Eq(404, (await DirectHttp.Get(srv.Url)).Code, "direct: an HTTP error is a response");
        using (var srv = new Raw(s => Write(s, "HTTP/1.1 200 OK\r\nContent-Length: 100000\r\n\r\n")))
            await Throws(() => DirectHttp.Get(srv.Url, maxBytes: 1000), "too large", "direct: the size cap");
        using (var srv = new Raw(s => { Write(s, "HTTP/1.1 200 OK\r\nContent-Length: 50\r\n\r\nshort"); }))
            await Throws(() => DirectHttp.Get(srv.Url), "ended early", "direct: a body shorter than said");
        using (var silent = new NetFakes.Silent())
        {
            var t0 = DateTime.UtcNow;
            try { await DirectHttp.Get(silent.Url + "/", timeoutMs: 400); Fail("direct: a silent server: no exception"); }
            catch (SocketTimeoutException) { True((DateTime.UtcNow - t0).TotalMilliseconds < 3000, "direct: a silent server ends after the read timeout"); }
            catch (Exception e) { Fail("direct: a silent server: " + e.GetType().Name + " " + e.Message); }
        }
        try { await DirectHttp.Get("http://127.0.0.1:" + NetFakes.ClosedPort() + "/"); Fail("direct: a closed port: no exception"); }
        catch (IOException e) { True(e.Message.StartsWith("127.0.0.1: "), "direct: a closed port names the host"); }
        // TLS: the checks' self-signed server only with its pin (the TV validates public certificates normally).
        using (var tls = new NetFakes.Server(_ => (200, "{\"tls\":true}"), tls: true))
        {
            var url = "https://127.0.0.1:" + tls.Port + "/";
            var pin = Tls.Sha256Hex(NetFakes.Certificate());
            Eq("{\"tls\":true}", (await DirectHttp.Get(url, pin: pin)).Text(), "direct: TLS over SslStream");
            try { await DirectHttp.Get(url); Fail("direct: an untrusted certificate: no exception"); }
            catch (IOException) { Pass(); }
            catch (Exception e) { Fail("direct: an untrusted certificate: " + e.GetType().Name); }
        }
    }
}
