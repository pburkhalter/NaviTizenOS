using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Net;
using Navi.Core.Plugins.HomeAssistant;
using Navi.Core.Plugins.Jellyfin;
using Navi.Core.Plugins.Nintendo;
using Navi.Core.Plugins.Psn;
using Navi.Core.Plugins.SamsungTv;
using Navi.Core.Plugins.Spotify;
using Navi.Core.Summary;
using static Check;
using static Navi.Core.Strings;
using Console = Navi.Core.Content.Console;

/// <summary>
/// No page waits for good (Tizen is standalone since 2026-11-27: every area hangs on its direct plugin). Each direct
/// plugin against local servers (NetFakes): not set up, a refused login, a host that accepts and never answers, a port
/// nobody listens on, and a wrong certificate where TLS is pinned. Asserted: the words the page shows (Errors.Text, UI
/// language), the plugin's status afterwards, and how long the call took: one request (connect and answer) at most
/// <see cref="CallMs"/>, a page's whole call at most <see cref="PageMs"/>, a closed port at once. Then the repositories
/// and Start's cards on the same silent servers: their callbacks come, with the reason for the status views. The
/// slow cases run side by side, so the area takes about its longest case (NAVI_STATUS_TIMES=1 prints every case's time).
/// </summary>
static class StatusChecks
{
    /// <summary>After RegistryChecks: the repository part needs the registry's config (ContentBench).</summary>
    const int Order = 2;

    /// <summary>One request against a silent host: connecting and the answer's beginning.</summary>
    const long CallMs = 10_000;
    /// <summary>A page's whole call (a chain of requests).</summary>
    const long PageMs = 20_000;
    /// <summary>A port that refuses: at once.</summary>
    const long RefusedMs = 2_000;

    /// <summary>What one call did: its failure (or none), its time, the plugin's status text after it.</summary>
    sealed class Outcome
    {
        public string What, Status;
        public Exception Error;
        public long Ms;
    }

    /// <summary>Runs [call] (on the pool: the cases run side by side) and records what happened; asserted later on this thread.</summary>
    static Task<Outcome> Try(string what, Func<Task> call, IPlugin status = null) => Task.Run(async () =>
    {
        var sw = Stopwatch.StartNew();
        var o = new Outcome { What = what };
        try { await call().ConfigureAwait(false); }
        catch (Exception e) { o.Error = e; }
        o.Ms = sw.ElapsedMilliseconds;
        o.Status = status?.Status().Text;
        return o;
    });

    /// <summary>[o] failed within [maxMs] with the page's words [words] (and the status [status] when given).</summary>
    static void Expect(Outcome o, string words, long maxMs, string status = null)
    {
        if (o.Error == null) { Fail("status " + o.What + ": no failure"); return; }
        Eq(words, Errors.Text(o.Error), "status " + o.What + ": the page's words (" + o.Error.GetType().Name + ": " + o.Error.Message + ")");
        True(o.Ms <= maxMs, "status " + o.What + ": ended in " + o.Ms + " ms (at most " + maxMs + ")");
        if (status != null) Eq(status, o.Status, "status " + o.What + ": the plugin's status after it");
    }

    static Func<string, string> To(int port) => url => "http://127.0.0.1:" + port + new Uri(url).PathAndQuery;

    // ---- the plugins, set up against [url] / [port] -----------------------------------------------------------------

    static JellyfinPlugin Jellyfin(string url, bool signedIn = true)
    {
        var host = new AccountFakes.Host();
        host.Settings("jellyfin")["url"] = url;
        if (signedIn) { host.Settings("jellyfin")["userId"] = new string('a', 32); host.Secrets["jellyfin.token"] = "token-test"; }
        var p = new JellyfinPlugin();
        p.Init(host);
        return p;
    }

    static HomeAssistantPlugin Ha(string url, bool token = true, string pin = null)
    {
        var host = new AccountFakes.Host();
        host.Settings("homeassistant")["url"] = url;
        if (pin != null) host.Settings("homeassistant")["wsCertSha256"] = pin;
        if (token) host.Secrets["homeassistant.token"] = "token-test";
        var p = new HomeAssistantPlugin();
        p.Init(host);
        return p;
    }

    static SpotifyPlugin Spotify(int port, bool signedIn = true)
    {
        var host = new AccountFakes.Host();
        host.Settings("spotify")["clientId"] = "client-test";
        if (signedIn) host.Secrets["spotify.refresh"] = "refresh-test";
        var p = new SpotifyPlugin(new UrlTransport(To(port)), () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ms => Task.Delay((int)ms));
        p.Init(host);
        return p;
    }

    static PsnPlugin Psn(int port, bool signedIn = true)
    {
        var host = new AccountFakes.Host();
        if (signedIn)
        {
            host.Secrets["psn.npsso"] = new string('a', 64);
            host.Secrets["psn.refresh"] = "refresh-test";
            host.Settings("psn")["npssoExpires"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 30 * 86_400_000L;
        }
        var p = new PsnPlugin { Route = To(port) };
        p.Init(host);
        return p;
    }

    static NintendoPlugin Nintendo(int port, bool signedIn = true)
    {
        var host = new AccountFakes.Host();
        if (signedIn) host.Secrets["nintendo.session"] = "session-test";
        var p = new NintendoPlugin { Route = To(port) };
        p.Init(host);
        return p;
    }

    static SamsungTvPlugin Samsung(int port, string pin = null, bool paired = true)
    {
        var host = new AccountFakes.Host();
        var st = host.Settings("samsungtv");
        st["host"] = "127.0.0.1";
        st["ipPort"] = port;
        if (pin != null) { st["ipCertSha256"] = pin; st["certSha256"] = pin; }
        if (paired) { host.Secrets["samsungtv.ipcontrol"] = "ip-test"; host.Secrets["samsungtv.token"] = "ws-test"; }
        var p = new SamsungTvPlugin { RemotePort = port };
        p.Init(host);
        return p;
    }

    // ---- the servers' scripts ---------------------------------------------------------------------------------------

    /// <summary>
    /// Refuses every login: HTTP 401, Spotify's and PlayStation's token endpoints answer (so the Web API's own 401 is
    /// what refuses), Home Assistant's WebSocket says auth_invalid, Samsung's remote channel "unauthorized".
    /// </summary>
    static (int, string) Refusing(NetFakes.Request r) =>
        r.Path == "/api/token" && r.Body.Contains("refresh_token=refresh-test") ? (200, "{\"access_token\":\"a\",\"expires_in\":3600}") : (401, "{}");

    /// <summary>Home Assistant's WebSocket refusing the token.</summary>
    static void RefusingHa(System.IO.Stream s)
    {
        NetFakes.Frame(s, "{\"type\":\"auth_required\"}");
        NetFakes.SkipFrame(s);
        NetFakes.Frame(s, "{\"type\":\"auth_invalid\",\"message\":\"Invalid access token\"}");
    }

    /// <summary>Samsung's remote channel refusing Navi (the TV's "Deny").</summary>
    static void RefusingRemote(System.IO.Stream s) => NetFakes.Frame(s, "{\"event\":\"ms.channel.unauthorized\"}");

    /// <summary>Samsung's IP Control refusing the token (the Q60R's answer to a stale one).</summary>
    static (int, string) RpcRefusing(NetFakes.Request r) => (200, "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32700,\"message\":\"Parse error\"}}");

    static async Task RunAsync()
    {
        NotSetUp();
        string wrongPin = new string('0', 64);
        int closed = NetFakes.ClosedPort();
        string closedUrl = "http://127.0.0.1:" + closed;
        using (var silent = new NetFakes.Silent())
        using (var refusing = new NetFakes.Server(Refusing, RefusingHa))
        using (var tls = new NetFakes.Server(RpcRefusing, RefusingRemote, tls: true))
        {
            string pin = Tls.Sha256Hex(NetFakes.Certificate());
            var q = new MediaQuery(MediaKind.Movie, MediaSort.Added, limit: 20);
            var ids = new[] { "light.a", "weather.home" };
            JellyfinPlugin jfRefused = Jellyfin(refusing.Url);
            HomeAssistantPlugin haRefused = Ha(refusing.Url);
            SpotifyPlugin spRefused = Spotify(refusing.Port);
            PsnPlugin psnRefused = Psn(refusing.Port);
            NintendoPlugin niRefused = Nintendo(refusing.Port);
            var cases = new Dictionary<string, Task<Outcome>>
            {
                ["jellyfin silent"] = Try("jellyfin silent: Für dich", () => Jellyfin(silent.Url).ContinueWatching(6)),
                ["jellyfin closed"] = Try("jellyfin closed: Alle", () => Jellyfin(closedUrl).Items(q)),
                ["jellyfin refused"] = Try("jellyfin refused", () => jfRefused.ContinueWatching(6), jfRefused),

                ["ha silent rooms"] = Try("home assistant silent: rooms", () => Ha(silent.Url).Rooms()),
                ["ha silent states"] = Try("home assistant silent: tiles", () => Ha(silent.Url).States(ids)),
                ["ha closed"] = Try("home assistant closed: rooms", () => Ha(closedUrl).Rooms()),
                ["ha closed states"] = Try("home assistant closed: tiles", () => Ha(closedUrl).States(ids)),
                ["ha refused"] = Try("home assistant refused", () => haRefused.Rooms(), haRefused),
                ["ha pin"] = Try("home assistant wrong certificate", () => Ha("https://127.0.0.1:" + tls.Port, pin: wrongPin).Rooms()),

                ["spotify silent shelves"] = Try("spotify silent: the shelves", () => Spotify(silent.Port).Shelves()),
                ["spotify silent albums"] = Try("spotify silent: Alben", () => Spotify(silent.Port).Albums(0, 50)),
                ["spotify closed"] = Try("spotify closed: now playing", () => Spotify(closed).NowPlaying()),
                ["spotify refused"] = Try("spotify refused", () => spRefused.Albums(0, 50), spRefused),

                ["psn silent"] = Try("playstation silent: recent", () => Psn(silent.Port).Recent()),
                ["psn closed"] = Try("playstation closed: recent", () => Psn(closed).Recent()),
                ["psn refused"] = Try("playstation refused", () => psnRefused.Recent(), psnRefused),

                ["nintendo silent"] = Try("nintendo silent: recent", () => Nintendo(silent.Port).Recent()),
                ["nintendo closed"] = Try("nintendo closed: recent", () => Nintendo(closed).Recent()),
                ["nintendo refused"] = Try("nintendo refused", () => niRefused.Recent(), niRefused),

                ["samsung silent"] = Try("samsung silent: switch the input", () => Samsung(silent.Port).Activate("HDMI4")),
                ["samsung closed"] = Try("samsung closed: switch the input", () => Samsung(closed).Activate("HDMI4")),
                ["samsung pin"] = Try("samsung wrong certificate: switch the input", () => Samsung(tls.Port, wrongPin).Activate("HDMI4")),
                ["samsung refused"] = Try("samsung refused: switch the input", () => Samsung(tls.Port, pin).Activate("HDMI4")),
                ["samsung remote silent"] = Try("samsung silent: remote keys", () => Samsung(silent.Port).Keys("KEY_MUTE")),
                ["samsung remote pin"] = Try("samsung wrong certificate: remote keys", () => Samsung(tls.Port, wrongPin).Keys("KEY_MUTE")),
                ["samsung remote refused"] = Try("samsung refused: remote keys", () => Samsung(tls.Port, pin).Keys("KEY_MUTE")),
            };
            // The repositories and Start's cards on the same servers meanwhile (this thread pumps their main queue).
            Repositories(silent, closed);
            await Task.WhenAll(cases.Values);
            var o = cases.ToDictionary(kv => kv.Key, kv => kv.Value.Result);
            if (Environment.GetEnvironmentVariable("NAVI_STATUS_TIMES") == "1") System.Console.WriteLine("plugins: " + string.Join(", ", o.Select(kv => kv.Key + " " + kv.Value.Ms)));
            string timeout = T("net.timeout"), unreachable = T("net.unreachable"), secure = T("net.secure");

            Expect(o["jellyfin silent"], timeout, CallMs);
            Expect(o["jellyfin closed"], unreachable, RefusedMs);
            Expect(o["jellyfin refused"], T("net.login_refused"), RefusedMs, T("jellyfin.status.login_expired"));

            Expect(o["ha silent rooms"], timeout, CallMs);
            // The socket's attempt, then one REST read (Home Assistant's fallback for a socket that does not answer).
            Expect(o["ha silent states"], timeout, PageMs);
            Expect(o["ha closed"], unreachable, RefusedMs);
            Expect(o["ha closed states"], unreachable, RefusedMs);
            Expect(o["ha refused"], T("homeassistant.error.token_invalid"), RefusedMs, T("homeassistant.status.login_expired"));
            Expect(o["ha pin"], secure, RefusedMs);

            // Four shelves side by side share one token renewal: one wait, and the page says why.
            Expect(o["spotify silent shelves"], timeout, CallMs);
            Expect(o["spotify silent albums"], timeout, CallMs);
            Expect(o["spotify closed"], unreachable, RefusedMs);
            Expect(o["spotify refused"], T("spotify.error.unauthorized"), RefusedMs, T("spotify.status.login_expired"));

            Expect(o["psn silent"], timeout, CallMs);
            Expect(o["psn closed"], unreachable, RefusedMs);
            Expect(o["psn refused"], T("psn.error.npsso_invalid"), RefusedMs, T("psn.status.expired"));

            Expect(o["nintendo silent"], timeout, CallMs);
            Expect(o["nintendo closed"], unreachable, RefusedMs);
            Expect(o["nintendo refused"], T("net.login_refused"), RefusedMs, T("nintendo.status.login_expired"));

            Expect(o["samsung silent"], timeout, CallMs);
            Expect(o["samsung closed"], unreachable, RefusedMs);
            Expect(o["samsung pin"], secure, RefusedMs);
            Expect(o["samsung refused"], T("samsungtv.error.pairing_refused"), RefusedMs);
            Expect(o["samsung remote silent"], timeout, CallMs);
            Expect(o["samsung remote pin"], secure, RefusedMs);
            Expect(o["samsung remote refused"], T("samsungtv.error.denied"), RefusedMs);
        }
    }

    /// <summary>Not set up: the status the page's setup view shows, and the pages get no request (Ready false).</summary>
    static void NotSetUp()
    {
        int port = NetFakes.ClosedPort();
        var jf = Jellyfin("http://127.0.0.1:" + port, signedIn: false);
        Eq(false, jf.Status().Ready, "status jellyfin not set up: not ready");
        Eq(T("jellyfin.status.not_connected"), jf.Status().Text, "status jellyfin not set up");
        var ha = Ha("http://127.0.0.1:" + port, token: false);
        Eq(T("homeassistant.status.token_missing"), ha.Status().Text, "status home assistant not set up");
        Eq(null, ha.Watch(new[] { "light.a" }, _ => { }), "status home assistant not set up: no watch (the page polls nothing)");
        var sp = Spotify(port, signedIn: false);
        Eq(T("spotify.status.signed_out"), sp.Status().Text, "status spotify not set up");
        Eq(0, sp.Features.Count, "status spotify not set up: no library tabs");
        Eq(T("psn.status.no_npsso"), Psn(port, signedIn: false).Status().Text, "status playstation not set up");
        Eq(T("nintendo.status.signed_out"), Nintendo(port, signedIn: false).Status().Text, "status nintendo not set up");
        var tv = Samsung(port, paired: false);
        Eq(T("samsungtv.status.not_paired"), tv.Status().Text, "status samsung not paired");
        try { tv.Activate("HDMI4").GetAwaiter().GetResult(); Fail("status samsung not paired: switched"); }
        catch (Exception e) { Eq(T("samsungtv.error.not_paired"), Errors.Text(e), "status samsung not paired: says so without a request"); }
    }

    // ---- repositories and Start's cards -------------------------------------------------------------------------------

    /// <summary>
    /// The repositories with the real plugins on a silent host (the bench's demo hook hands them out): every callback
    /// comes within <see cref="PageMs"/>, failed, with the reason for the status views; Start's cards keep their art.
    /// </summary>
    static void Repositories(NetFakes.Silent silent, int closed)
    {
        using (var ownTv = new NetFakes.Silent())
        using (var b = new ContentBench())
        {
            if (!b.Ready) return;
            var psn = Psn(silent.Port);
            // Its own silent TV: IP Control takes one call per TV at a time, and the plugin cases hold the shared one.
            var tv = Samsung(ownTv.Port);
            b.Demo.Library = Jellyfin(silent.Url);
            b.Demo.Home = Ha(silent.Url);
            b.Demo.Music = Spotify(silent.Port);
            b.Demo.Sources = tv;
            GamesRepo.Accounts = () => new IGameService[] { psn, Nintendo(silent.Port) };
            PluginRegistry.Config.Patch(new Dictionary<string, object>
            {
                ["sources"] = new List<object>
                {
                    new Dictionary<string, object> { ["id"] = "ps5", ["category"] = "console", ["name"] = "PlayStation 5", ["short"] = "PS5", ["source"] = "samsungtv:HDMI3" },
                    new Dictionary<string, object> { ["id"] = "tvbox", ["category"] = "live", ["name"] = "TV-Box", ["short"] = "TV-Box", ["source"] = "samsungtv:HDMI4" },
                },
            });
            MediaRepo.Trim();
            MusicRepo.Trim();
            // Past every answer the earlier checks left in the repositories' caches (their benches moved the clock too).
            b.Now += 365 * 86_400_000L;
            b.Key();
            var sw = Stopwatch.StartNew();
            var at = new Dictionary<string, long>();
            void Done(string what) { if (!at.ContainsKey(what)) at[what] = sw.ElapsedMilliseconds; }

            MediaRepo.ForYouView forYou = null;
            string mediaError = null;
            MediaRepo.ForYou(MediaKind.Movie, v => { forYou = v; mediaError = MediaRepo.LastError; Done("media"); });
            IReadOnlyList<Room> rooms = new Room[0];
            string homeError = null;
            HomeRepo.Rooms(r => { rooms = r; homeError = HomeRepo.LastError; Done("home"); }, force: true);
            string fetchError = null;
            HomeRepo.Fetch(new[] { "light.a" }, (r, err) => { fetchError = err; Done("tiles"); });
            IReadOnlyList<MusicEntry> albums = new MusicEntry[0];
            string musicError = null;
            MusicRepo.List(MusicFeature.Albums, 0, 50, l => { albums = l; musicError = MusicRepo.LastError; Done("music"); });
            IReadOnlyList<Console> consoles = null;
            int consoleAnswers = 0;
            GamesRepo.Consoles(l => { consoles = l; if (++consoleAnswers == 2) Done("games"); });
            string startError = null;
            var box = GamesRepo.LiveSources().FirstOrDefault(c => c.Id == "tvbox");
            if (box == null) Fail("status repositories: the live source");
            else GamesRepo.Start(box, err => { startError = err; Done("live"); });

            var cards = new Dictionary<string, (DestinationSummary s, bool failed)>();
            foreach (var key in new[] { "watch", "music", "play", "home" })
            {
                var k = key;
                Summaries.Source(k).Load((s, failed) => { cards[k] = (s, failed); Done("card " + k); });
            }
            var all = new[] { "media", "home", "tiles", "music", "games", "live", "card watch", "card music", "card play", "card home" };
            b.Pump(() => all.All(at.ContainsKey), "status repositories", (int)PageMs + 2_000);
            foreach (var w in all)
                if (!at.TryGetValue(w, out var ms)) Fail("status repositories: " + w + " never answered");
                else True(ms <= PageMs, "status repositories: " + w + " answered in " + ms + " ms (at most " + PageMs + ")");
            if (Environment.GetEnvironmentVariable("NAVI_STATUS_TIMES") == "1") System.Console.WriteLine("repositories: " + string.Join(", ", at.Select(kv => kv.Key + " " + kv.Value)));

            string timeout = T("net.timeout");
            Eq(null, forYou, "status repositories: Für dich failed");
            Eq(timeout, mediaError, "status repositories: Ansehen's reason");
            Eq(null, rooms, "status repositories: rooms failed");
            Eq(timeout, homeError, "status repositories: Zuhause's reason");
            Eq(timeout, fetchError, "status repositories: the tiles' reason");
            Eq(null, albums, "status repositories: albums failed");
            Eq(timeout, musicError, "status repositories: Musik's reason");
            var ps5 = consoles?.FirstOrDefault(c => c.Id == "ps5");
            Eq("PlayStation: " + timeout, ps5?.Error, "status repositories: Spielen says why the titles are missing");
            Eq(timeout, startError, "status repositories: Live-TV's OK says why the TV did not switch");
            // Start's cards: a failure keeps what the card shows (its art), the console card shows its console at once.
            Eq(true, cards.TryGetValue("watch", out var watch) && watch.s == null && watch.failed, "status cards: Ansehen failed (art stays)");
            Eq(true, cards.TryGetValue("music", out var music) && music.s == null && music.failed, "status cards: Musik failed (art stays)");
            Eq(true, cards.TryGetValue("home", out var home) && home.s == null && home.failed, "status cards: Zuhause failed (art stays)");
            Eq("PlayStation 5", cards.TryGetValue("play", out var play) ? play.s?.Title : null, "status cards: Spielen shows the console");
        }
    }
}
