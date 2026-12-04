using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Net;
using static Check;

/// <summary>
/// P26, rebuilt with Android 1f2ae65's page (one flow: the „now“ card, sections in the wizard's order, folded when done,
/// a save's message kept in the session and shown once in its section): the phone page's sections over TLS with the demo
/// home (config ui.demo) on a server with an upload folder: the Zuhause favourites in the order sent (↑ ↓), the wake
/// device per source, the own music file (stored, its cap, removed), uploads refused from their headers before a byte of
/// the body, the TV page's flow (QR link, "Gespeichert" after a save on the phone), Spotify's steps (owner 2026-11-27: the
/// portal, the client id, the login, the pasted address; „Einfügen“ beside every field, the message in the section the
/// page opens at), the wizard's step from ui.json on top. Runs after RoutesChecks on a server of its own.
/// </summary>
static class WebSetupChecks
{
    const int Order = 2;
    static int port;
    static string pin;
    static readonly FakeTv tv = new FakeTv();

    static async Task RunAsync()
    {
        DemoProvider.Install();
        PluginRegistry.Init(new AppHost { DataDir = Check.Dir });
        tv.DataDir = Check.Dir;
        var cert = ApiTls.LoadOrCreate(Check.Dir, NaviService.SelfSigned.Create, tv.Log);
        var fp = ApiStore.Fingerprint(Path.Combine(Check.Dir, ApiTls.CertFile));
        pin = Tls.NormalizePin(fp);
        var uploads = Path.Combine(Check.Dir, "uploads");
        Directory.CreateDirectory(uploads);
        File.WriteAllText(Path.Combine(uploads, "upload-left.tmp"), "from a killed process");
        var router = new ApiRouter(tv, "en", () => fp);
        var server = new ApiServer(0, cert, router.Handle, tv.Log, uploadDir: uploads, uploadRefusal: router.UploadRefusal);
        server.Start();
        port = server.Port;
        True(!File.Exists(Path.Combine(uploads, "upload-left.tmp")), "uploads: a killed process's leftovers go at start");
        var cfg = PluginRegistry.Config;
        cfg.Patch(O(("ui", O(("demo", true))), ("api", O(("url", "https://127.0.0.1:" + port))),
            ("sources", new List<object>
            {
                O(("id", "ps5"), ("category", "console"), ("name", "PlayStation 5"), ("short", "PS5"), ("source", "samsungtv:HDMI3"), ("wake", "scene.keep")),
                O(("id", "switch"), ("category", "console"), ("name", "Nintendo Switch"), ("short", "Switch")),
            })));
        try
        {
            await Flow();
            var jar = await Login();
            await Page(jar);
            await WizardStep(jar);
            await Spotify(jar);
            await Favourites(jar);
            await Wake(jar);
            await Search(jar);
            await Note(jar);
            await ProfilesPage(jar);
            await Guests(jar);
            await Music(jar, uploads);
            await Weather(jar, uploads, router);
            await ApiUploads();
            True(Directory.GetFiles(uploads).Length == 0, "uploads: nothing left in the upload folder");
        }
        finally
        {
            cfg.Patch(O(("ui", O(("demo", false))), ("sources", new List<object>())));
            ApiStore.CloseSetup();
            server.Stop();
        }
    }

    static Dictionary<string, object> O(params (string k, object v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

    /// <summary>A request as the phone's browser makes it: a POST or PUT carries the page's own Origin unless [headers] name one (or Sec-Fetch-Site).</summary>
    static async Task<Http.Response> Call(string method, string path, string body = null, Dictionary<string, string> headers = null,
        string contentType = "application/x-www-form-urlencoded", byte[] raw = null)
    {
        await Pace();
        return await Http.Request(method, "https://127.0.0.1:" + port + path, Browser(method, path, headers, port), raw ?? (body == null ? null : Encoding.UTF8.GetBytes(body)), contentType,
            timeoutMs: 20_000, followRedirects: false, pin: pin);
    }

    static readonly Queue<DateTime> sent = new Queue<DateTime>();

    /// <summary>
    /// The server allows 60 requests per 10 s per address (a sliding window): a request that would be the 56th within the
    /// last 10 s waits until the oldest of them left it.
    /// </summary>
    static async Task Pace()
    {
        while (sent.Count > 0 && DateTime.UtcNow - sent.Peek() > TimeSpan.FromSeconds(10.3)) sent.Dequeue();
        if (sent.Count >= 55)
        {
            var wait = sent.Peek().AddSeconds(10.3) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            sent.Dequeue();
        }
        sent.Enqueue(DateTime.UtcNow);
    }

    /// <summary>[headers] with the page's own Origin for a POST or PUT under /setup (a browser sends it), unless they name one.</summary>
    public static Dictionary<string, string> Browser(string method, string path, IDictionary<string, string> headers, int port)
    {
        var h = new Dictionary<string, string>(headers ?? new Dictionary<string, string>());
        if (method != "GET" && path.StartsWith("/setup", StringComparison.Ordinal) && !h.Keys.Any(k => k == "Origin" || k == "Sec-Fetch-Site" || k == "X-No-Origin"))
            h["Origin"] = "https://127.0.0.1:" + port;
        h.Remove("X-No-Origin");
        return h;
    }

    /// <summary>A JPEG of [w] × [h] as far as its header goes (SOI, a frame header SOF0), then [pad] bytes.</summary>
    public static byte[] Jpeg(int w, int h, int pad = 2000) =>
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00, 0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 0x03 }
            .Concat(Enumerable.Repeat((byte)7, pad)).ToArray();

    /// <summary>A PNG of [w] × [h] as far as its header goes (signature, IHDR), then [pad] bytes.</summary>
    public static byte[] Png(int w, int h, int pad = 500)
    {
        var b = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h };
        return b.Concat(new byte[pad]).ToArray();
    }

    /// <summary>[n] bytes that start like an MP3 with an ID3 tag (or [magic]), the rest random.</summary>
    public static byte[] Sound(int n, string magic = "ID3", int at = 0, int seed = 3)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        for (int i = 0; i < magic.Length; i++) b[at + i] = (byte)magic[i];
        return b;
    }

    static string Loc(Http.Response r) => r.Header("location") ?? "";

    /// <summary>
    /// What a save said: the page it redirects to (with the session) shows its message once in its section
    /// (<c>data-flash</c>: a plain message, or the success view's heading); ok, the text, the section it stands in.
    /// </summary>
    static async Task<(bool ok, string text, string at)> Said(Http.Response r, Dictionary<string, string> jar)
    {
        if (r.Code != 303) return (false, "(no redirect: " + r.Code + ")", "");
        var html = (await Call("GET", Loc(r), headers: jar)).Text();
        int f = html.IndexOf(" data-flash>", StringComparison.Ordinal);
        if (f < 0) return (false, "(no message)", "");
        int d = html.LastIndexOf("<details class=\"sec\" id=\"", f, StringComparison.Ordinal);
        var at = d < 0 ? "" : html.Substring(d + 25, html.IndexOf('"', d + 25) - d - 25);
        int tagStart = html.LastIndexOf('<', f);
        var tag = html.Substring(tagStart, f - tagStart);
        if (tag.StartsWith("<div class=\"success\"", StringComparison.Ordinal))
        {
            int h = html.IndexOf("<h3>", f, StringComparison.Ordinal) + 4;
            return (true, WebUtility.HtmlDecode(html.Substring(h, html.IndexOf("</h3>", h, StringComparison.Ordinal) - h)), at);
        }
        int a = f + " data-flash>".Length;
        return (tag.Contains("msg ok"), WebUtility.HtmlDecode(html.Substring(a, html.IndexOf("</p>", a, StringComparison.Ordinal) - a)), at);
    }

    /// <summary>The TV side: a QR link to the page with its PIN, what is open, "Gespeichert" after a save (another process counts it).</summary>
    static async Task Flow()
    {
        var ui = new FakeUi();
        var run = WebSetup.Flow("home")(ui);
        await Task.Delay(300);
        var p = ApiStore.SetupPin();
        Eq(6, p?.Length ?? 0, "flow: opens a PIN");
        True(ui.Links.Any(l => l.EndsWith("/setup?pin=" + p + "&at=home#home")), "flow: the QR links the page at its section (at= for the page, # to scroll): " + string.Join(" ", ui.Links));
        True(ui.Shows.Any(s => s.status == T("web.tv.pin") && s.code == p), "flow: the PIN as the big code under „PIN“ (not the page's title again): " + string.Join(" | ", ui.Shows.Select(s => s.status + "/" + s.code)));
        ApiStore.NoteSetupSave();
        Eq(1L, ApiStore.SetupSaves(), "flow: a save is counted with the open PIN");
        await Task.Delay(900);
        True(ui.Shows.Any(s => s.status == T("web.tv.saved")), "flow: the TV says Saved after a save on the phone");
        ui.Cancel();
        await run;
        var notice = new FakeUi();
        var run2 = WebSetup.Flow("", () => "service off")(notice);
        await Task.Delay(300);
        True(notice.Shows.Any(s => s.hint == "service off"), "flow: Tizen's notice instead of what is open while the service is away");
        True(notice.Shows.All(s => s.code == null) && notice.Links.Count == 0, "flow: while the service is away no PIN and no link to scan");
        True(notice.Shows.All(s => s.status == T("error.hero")), "flow: the notice under „Keine Verbindung“, not „PIN“: " + string.Join(" | ", notice.Shows.Select(s => s.status)));
        notice.Cancel();
        await run2;
    }

    sealed class FakeUi : ISetupUi
    {
        public readonly List<(string status, string code, string hint)> Shows = new List<(string, string, string)>();
        public readonly List<string> Links = new List<string>();
        bool cancelled;
        public void Show(string status, string code = null, string hint = "") { lock (Shows) Shows.Add((status, code, hint)); }
        public void Link(string url, string caption = "") { lock (Links) Links.Add(url); }
        public Task<string> Ask(string prompt, bool numeric) => Task.FromResult<string>(null);
        public Task<int> Choose(string prompt, IReadOnlyList<string> options) => Task.FromResult(-1);
        public bool Cancelled => cancelled;
        public void Cancel() => cancelled = true;
    }

    /// <summary>The PIN from the TV gives the session cookie (read from the raw answer).</summary>
    static async Task<Dictionary<string, string>> Login()
    {
        var p = ApiStore.OpenSetup();
        var raw = await Raw("GET /setup?pin=" + p + " HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
        var cookie = raw.Split("\r\n").FirstOrDefault(l => l.StartsWith("Set-Cookie: ")) ?? "";
        True(cookie.StartsWith("Set-Cookie: navi_setup="), "login: session cookie");
        return new Dictionary<string, string> { ["Cookie"] = cookie.Substring(12).Split(';')[0] };
    }

    static async Task Page(Dictionary<string, string> jar)
    {
        var r = await Call("GET", "/setup", headers: jar);
        var html = r.Text();
        Eq(200, r.Code, "page with session");
        foreach (var id in new[] { WebSetup.AnchorHome, WebSetup.AnchorWake, WebSetup.AnchorMusic, WebSetup.AnchorSearch, WebSetup.AnchorWeather, WebSetup.AnchorGuests, WebSetup.AnchorProfiles })
            True(html.Contains("<details class=\"sec\" id=\"" + id + "\""), "page: section " + id);
        True(html.Contains("<section id=\"now\" class=\"now"), "page: the „now“ card on top");
        int setupAt = html.IndexOf(">" + T("web.group.setup") + "<", StringComparison.Ordinal), customize = html.IndexOf(">" + T("web.group.customize") + "<", StringComparison.Ordinal),
            tools = html.IndexOf(">" + T("web.group.tools") + "<", StringComparison.Ordinal);
        True(setupAt > 0 && customize > setupAt && tools > customize, "page: Einrichtung, Anpassen, Werkzeuge in this order");
        int sp = html.IndexOf("id=\"spotify\"", StringComparison.Ordinal), ha = html.IndexOf("id=\"homeassistant\"", StringComparison.Ordinal),
            jf = html.IndexOf("id=\"jellyfin\"", StringComparison.Ordinal), tvAt = html.IndexOf("id=\"samsungtv\"", StringComparison.Ordinal);
        True(tvAt > 0 && jf > tvAt && sp > jf && ha > sp, "page: the services in the wizard's order (TV, library, Spotify, Home Assistant)");
        True(html.Contains("name=\"favs\" value=\"1\"") && html.Contains("data-move=\"-1\"") && html.Contains("data-move=\"1\""), "page: favourites with ↑ ↓");
        True(html.Contains("name=\"wake.ps5\"") && html.Contains("name=\"wake.switch\""), "page: a wake choice per enabled source");
        True(html.Contains("<option value=\"scene.keep\" selected>"), "page: a wake device the home no longer lists stays selected");
        True(html.Contains("data-upload=\"music\"") && html.Contains("Waldlicht"), "page: the music section (Waldlicht, no own file yet)");
        True(!System.Text.RegularExpressions.Regex.IsMatch(html, "\\son[a-z]+=", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "page: no inline handlers");
        True(!System.Text.RegularExpressions.Regex.IsMatch(html, "<script(?![^>]*(src=|type=\"application/json\"))") && !html.Contains(" style=") && !html.Contains("<style"),
            "page: no inline script or style");
        True(html.Contains("<script src=\"/setup/app.js?v=") && html.Contains("<link rel=\"stylesheet\" href=\"/setup/app.css?v="), "page: its own script and stylesheet");
        var csp = r.Header("content-security-policy") ?? "";
        True(csp.Contains("connect-src 'self'") && csp.Contains("default-src 'none'"), "page: CSP lets the upload go to itself only: " + csp);
        True(csp.Contains("img-src blob:"), "page: CSP lets a chosen weather picture be read for its canvas: " + csp);
        True(csp.Contains("script-src 'self'") && csp.Contains("style-src 'self'") && !csp.Contains("unsafe"), "page: CSP without inline code: " + csp);
        var js = await Call("GET", "/setup/app.js");
        True(js.Code == 200 && (js.Header("content-type") ?? "").StartsWith("text/javascript") && js.Text().Contains("navigator.clipboard.readText"),
            "page: the script is served without a session (the PIN page uses the stylesheet too)");
        var css = await Call("GET", "/setup/app.css");
        True(css.Code == 200 && css.Text().Contains(".chip{"), "page: the stylesheet");
        var now = await Call("GET", "/setup/now", headers: jar);
        True(now.Code == 200 && now.Json().Str("sig").Length == 16, "page: /setup/now gives the page's signature: " + now.Text());
        Eq(401, (await Call("GET", "/setup/now")).Code, "page: /setup/now without a session → 401");
        File.WriteAllText(Path.Combine(Check.Dir, "..", "navi-setup-page-p26.html"), html);
    }

    /// <summary>The section [id] (its summary and body).</summary>
    static string Section(string html, string id)
    {
        int a = html.IndexOf("<details class=\"sec\" id=\"" + id + "\"", StringComparison.Ordinal);
        if (a < 0) return "";
        int b = html.IndexOf("</details>", a, StringComparison.Ordinal);
        return b < 0 ? html.Substring(a) : html.Substring(a, b - a);
    }

    /// <summary>
    /// The wizard's step on top (Android's tvStep; Tizen: from the UI app's ui.json while Navi is in front): „Gerade am
    /// Fernseher · Schritt n von m“ with its section open, gone when Navi is behind another app; a QR code scanned again
    /// makes its section the TV's (the PIN leaves the address).
    /// </summary>
    static async Task WizardStep(Dictionary<string, string> jar)
    {
        tv.Running = true;
        tv.Visible = true;
        tv.Setup = new Navi.Core.Api.Setup.TvStep("spotify", 5, 10, "Spotify");
        try
        {
            var html = (await Call("GET", "/setup", headers: jar)).Text();
            True(html.Contains(WebSetup.Esc(T("web.now.step", 5, 10))) && html.Contains("<h2>Spotify</h2>"), "wizard: the TV's step on top");
            True(html.Contains("<details class=\"sec\" id=\"spotify\" open>"), "wizard: its section open");
            True(html.Contains("data-open=\"spotify\""), "wizard: one tap to its section");
            var sig = (await Call("GET", "/setup/now", headers: jar)).Json().Str("sig");
            tv.Visible = false;
            html = (await Call("GET", "/setup", headers: jar)).Text();
            True(!html.Contains(WebSetup.Esc(T("web.now.step", 5, 10))), "wizard: Navi behind another app: no step on top");
            True(sig != (await Call("GET", "/setup/now", headers: jar)).Json().Str("sig"), "wizard: the signature changes with the TV's step (the page refreshes)");
            var r = await Call("GET", "/setup?pin=" + ApiStore.SetupPin() + "&at=homeassistant", headers: jar);
            True(r.Code == 303 && Loc(r) == "/setup?at=homeassistant#homeassistant", "wizard: a QR code scanned again: its section, the PIN out of the address: " + Loc(r));
            html = (await Call("GET", "/setup", headers: jar)).Text();
            True(html.Contains(WebSetup.Esc(T("web.now.from_tv"))) && html.Contains("<details class=\"sec\" id=\"homeassistant\" open>"), "wizard: the TV's QR section on top and open");
            r = await Call("GET", "/setup?at=x%0d%0aSet-Cookie:%20a=b", headers: jar);
            True(!(r.Text()).Contains("Set-Cookie: a"), "wizard: a section id that is none is ignored");
        }
        finally
        {
            tv.Setup = null;
            tv.Visible = false;
            tv.Running = false;
        }
    }

    /// <summary>
    /// Spotify on the page step by step (no Spotify login: the token endpoint is never asked). The page's address is an IP
    /// (api.url https://127.0.0.1:port), so the redirect is the loopback and the address the browser ends on is pasted.
    /// </summary>
    static async Task Spotify(Dictionary<string, string> jar)
    {
        var cfg = PluginRegistry.Config;
        cfg.SetPluginSetting("spotify", "clientId", null);
        var redirect = "http://127.0.0.1:" + port + "/callback/spotify";
        var html = (await Call("GET", "/setup", headers: jar)).Text();
        var sp = Section(html, "spotify");
        True(sp.Contains("href=\"https://developer.spotify.com/dashboard\"") && sp.Contains("target=\"_blank\"") &&
            sp.Contains(">" + WebSetup.Esc(T("spotify.phone.open_dashboard")) + "</a>") && sp.Contains("<span class=\"n\" aria-hidden=\"true\">1</span>"),
            "spotify: ① a button to the developer portal (new tab), a numbered step");
        True(System.Text.RegularExpressions.Regex.Matches(sp, "class=\"btn[^\"]*\\bpri\\b").Count == 1, "spotify: one primary action");
        True(sp.Contains("<span class=\"chip warn\">"), "spotify: the short status as a chip");
        True(sp.Contains(WebSetup.Esc(T("spotify.phone.create_app"))) && sp.Contains(WebSetup.Esc(T("spotify.phone.create_app_save"))), "spotify: how to create the app there");
        True(sp.Contains("<code id=\"") && sp.Contains(">" + redirect + "</code>") && sp.Contains("data-copy="), "spotify: the redirect URI with a copy button");
        True(sp.Contains(">" + WebSetup.Esc(T("spotify.phone.client_id")) + "</label>") && sp.Contains("name=\"v.clientId\"") && sp.Contains("<span class=\"n\" aria-hidden=\"true\">2</span>"),
            "spotify: ② the client id field, a numbered step");
        True(sp.Contains("data-paste=\"") && sp.Contains(">" + WebSetup.Esc(T("web.paste")) + "</button>"), "spotify: „Einfügen“ beside the field");
        True(sp.Contains("autocapitalize=\"none\""), "spotify: no capital first letter on a phone");
        True(html.Contains("<script src=\"/setup/app.js") && Navi.Core.Api.Setup.SetupAssets.Js.Contains("navigator.clipboard.readText") && html.Contains("\"pasteHint\":"),
            "spotify: the paste script (clipboard, else the field focused with a hint)");
        True(!sp.Contains("accounts.spotify.com"), "spotify: no login before the client id");
        File.WriteAllText(Path.Combine(Check.Dir, "..", "navi-setup-page-spotify-start.html"), html);
        // ② saved: back at the section, the message in it.
        var r = await Call("POST", "/setup/input", "plugin=spotify&key=clientId&value=" + Uri.EscapeDataString(" 0123456789abcdef0123456789abcdef "), jar);
        True(r.Code == 303 && Loc(r) == "/setup?at=spotify#spotify", "spotify: saved, back at the section (no message in the address): " + Loc(r));
        Eq("0123456789abcdef0123456789abcdef", cfg.PluginSetting("spotify", "clientId"), "spotify: the client id stored, trimmed");
        html = (await Call("GET", Loc(r), headers: jar)).Text();
        sp = Section(html, "spotify");
        True(sp.Contains("<p class=\"msg ok\" role=\"status\" tabindex=\"-1\" data-flash>" + WebSetup.Esc(T("web.saved")) + "</p>"), "spotify: the message in the section the page opens at");
        True(html.IndexOf("class=\"msg", StringComparison.Ordinal) > html.IndexOf("id=\"spotify\"", StringComparison.Ordinal), "spotify: not on top as well");
        True(sp.StartsWith("<details class=\"sec\" id=\"spotify\" open>"), "spotify: its section open");
        True(!Section((await Call("GET", Loc(r), headers: jar)).Text(), "spotify").Contains("data-flash"), "spotify: the message shows once");
        // The form's way (v.<key>): the same, and an empty field keeps what is stored.
        r = await Call("POST", "/setup/input", "plugin=spotify&v.clientId=", jar);
        True((await Said(r, jar)).text == T("web.nothing"), "spotify: an empty form saves nothing");
        r = await Call("POST", "/setup/input", "plugin=spotify&v.notAKey=x", jar);
        True((await Said(r, jar)).text == T("web.unknown_service"), "spotify: a key the plugin does not offer is refused");
        True(sp.Contains("href=\"https://accounts.spotify.com/authorize?response_type=code&amp;client_id=0123456789abcdef0123456789abcdef&amp;redirect_uri=" + WebSetup.Esc(OAuth.Enc(redirect))) &&
            sp.Contains(">" + WebSetup.Esc(T("spotify.phone.login")) + "</a>"), "spotify: ③ the login to the loopback");
        True(sp.Contains(WebSetup.Esc(T("spotify.phone.paste_steps"))) && sp.Contains("<span class=\"n\" aria-hidden=\"true\">4</span>"), "spotify: ④ what the browser shows and what to do");
        True(sp.Contains("name=\"v.callback\"") && sp.Contains(">" + WebSetup.Esc(T("spotify.phone.connect")) + "</button>"), "spotify: ④ the address field with „Verbinden“");
        True(sp.Contains(WebSetup.Esc(Strings.T("spotify.phone.paste_address_hint", redirect))), "spotify: ④ what the address starts with");
        File.WriteAllText(Path.Combine(Check.Dir, "..", "navi-setup-page-spotify.html"), html);
        // ④ in plain words, in the section (nothing reaches Spotify).
        r = await Call("POST", "/setup/input", "plugin=spotify&v.callback=" + Uri.EscapeDataString("hallo"), jar);
        True(Loc(r).EndsWith("#spotify"), "spotify: garbage refused, back at the section: " + Loc(r));
        var said = await Said(r, jar);
        True(!said.ok && said.at == "spotify" && said.text == Strings.T("spotify.error.wrong_address", redirect), "spotify: why, in the section: " + said.text);
        r = await Call("POST", "/setup/input", "plugin=spotify&key=callback&value=" + Uri.EscapeDataString("https://accounts.spotify.com/authorize?client_id=x&redirect_uri=y&state=z"), jar);
        True((await Said(r, jar)).text.Contains(T("spotify.error.spotify_page")), "spotify: Spotify's own error page: the redirect URI or the client id");
        r = await Call("POST", "/setup/input", "plugin=spotify&key=callback&value=" + Uri.EscapeDataString(redirect + "?code=abc&state=from-another-try"), jar);
        True((await Said(r, jar)).text.Contains(T("spotify.callback.expired")), "spotify: a state of another try: start again");
        r = await Call("POST", "/setup/input", "plugin=spotify&key=callback&value=" + Uri.EscapeDataString(redirect + "?error=access_denied&state=x"), jar);
        True((await Said(r, jar)).text.Contains(T("spotify.callback.cancelled")), "spotify: cancelled at Spotify");
        cfg.SetPluginSetting("spotify", "clientId", null);
    }

    static async Task Favourites(Dictionary<string, string> jar)
    {
        var cfg = PluginRegistry.Config;
        var entities = await HomeRepo.EntitiesBlocking();
        var all = entities.Select(e => e.Id).ToList();
        var weather = entities.First(e => e.Kind == DeviceKind.Weather).Id;
        var keepWeather = cfg.HomeWeather;
        var scenes = (await HomeRepo.OfferedScenesBlocking()).Select(e => e.Id).ToList();
        var devices = all.Where(id => !scenes.Contains(id)).ToList();
        // The page's order after ↑ ↓: a scene first, then two devices, an unknown id (ignored), more than six checked.
        var order = new List<string> { scenes[0], devices[2], devices[0], "light.unknown", devices[1], devices[3], devices[4], devices[5], devices[6] };
        var form = "favs=1&" + string.Join("&", order.Select(id => "fav=" + Uri.EscapeDataString(id))) +
            "&weather=" + Uri.EscapeDataString(weather) + "&scene=" + Uri.EscapeDataString(scenes[0]);
        int saves = (int)ApiStore.SetupSaves();
        var r = await Call("POST", "/setup/home", form, jar);
        var homeSaid = await Said(r, jar);
        True(homeSaid.ok && homeSaid.at == "home" && Loc(r).EndsWith("#home"), "home: saved, back at the section: " + Loc(r) + " " + homeSaid.text);
        var want = order.Where(id => id != "light.unknown").Take(HomeFavorites.Max).ToList();
        Eq(string.Join(",", want), string.Join(",", cfg.HomeFavorites), "home: favourites in the order sent, at most six, only what the home offers");
        Eq(weather, cfg.HomeWeather, "home: Start's weather chosen (Android ebf7e69: no tiles any more)");
        var scene = cfg.HomeScenes().SingleOrDefault();
        True(scene != null && scene.Entity == scenes[0] && scene.Action == "", "home: a new scene runs its natural action");
        Eq((long)saves + 1, ApiStore.SetupSaves(), "home: the save is counted for the TV");
        // A form without the favourites section keeps them.
        r = await Call("POST", "/setup/home", "weather=weather.unknown", jar);
        Eq(string.Join(",", want), string.Join(",", cfg.HomeFavorites), "home: a form without favs keeps the favourites");
        Eq(weather, cfg.HomeWeather, "home: a weather the home does not offer is not taken");
        r = await Call("POST", "/setup/home", "weather=", jar);
        Eq("", cfg.HomeWeather, "home: „Automatisch“ (the home's first)");
        r = await Call("POST", "/setup/home", "scene=" + Uri.EscapeDataString(scenes[0]), jar);
        Eq("", cfg.HomeWeather, "home: a form without the weather keeps it");
        // Without a session nothing is stored.
        r = await Call("POST", "/setup/home", "favs=1", null);
        True(r.Text().Contains("expired"), "home: without a session the PIN page");
        Eq(want.Count, cfg.HomeFavorites.Count, "home: nothing changed without a session");
        var page = (await Call("GET", "/setup", headers: jar)).Text();
        int a = page.IndexOf("value=\"" + want[0] + "\" checked", StringComparison.Ordinal), b = page.IndexOf("value=\"" + want[1] + "\" checked", StringComparison.Ordinal);
        True(a > 0 && b > a, "home: the page lists the favourites first, in their order");
        True(page.Contains("<select id=\"home-wx\" name=\"weather\">") && page.Contains("value=\"" + weather + "\""), "home: the weather as a choice");
        True(!page.Contains("name=\"tile\""), "home: no tiles on the page");
        cfg.HomeWeather = keepWeather;
    }

    static async Task Wake(Dictionary<string, string> jar)
    {
        var cfg = PluginRegistry.Config;
        var scene = (await HomeRepo.OfferedScenesBlocking())[1].Id;
        var r = await Call("POST", "/setup/wake", "wake.switch=" + Uri.EscapeDataString(" " + scene + " ") + "&wake.unknown=x", jar);
        var wakeSaid = await Said(r, jar);
        True(wakeSaid.ok && wakeSaid.at == "wake" && wakeSaid.text == T("web.wake.saved"), "wake: saved, back at the section: " + Loc(r));
        Eq(scene, cfg.Sources().Single(s => s.Id == "switch").Wake, "wake: the device stored (trimmed)");
        Eq("scene.keep", cfg.Sources().Single(s => s.Id == "ps5").Wake, "wake: a source the form does not name keeps its device");
        Eq(2, cfg.Sources().Count, "wake: no source made up");
        r = await Call("POST", "/setup/wake", "wake.ps5=", jar);
        Eq("", cfg.Sources().Single(s => s.Id == "ps5").Wake, "wake: „Nicht wecken“ clears it");
    }

    /// <summary>
    /// A problem's note (H2, s4): the section shows only while the TV shows the note's phone page (`phone:note`); its words
    /// go to the UI as "dictation" (trimmed, at most 2000 characters), nobody waiting → web.note.nobody, nothing → web.note.empty.
    /// </summary>
    static async Task Note(Dictionary<string, string> jar)
    {
        bool keepRunning = tv.Running;
        var keepScreen = tv.Screen;
        var keepAnswer = tv.Answer;
        string heard = null;
        try
        {
            tv.Running = true;
            tv.Screen = "start";
            True(!(await Call("GET", "/setup", headers: jar)).Text().Contains("action=\"/setup/note\""), "note: no field while no sheet waits");
            tv.Screen = Navi.Core.Navigation.Routes.PhoneAt(WebSetup.AnchorNote);
            var html = Section((await Call("GET", "/setup", headers: jar)).Text(), WebSetup.AnchorNote);
            True(html.Contains("action=\"/setup/note\"") && html.Contains("name=\"note\"") && html.Contains("maxlength=\"2000\""), "note: the page's field");
            tv.Answer = (cmd, args) => cmd == "dictation" ? (heard = args["text"]) == "nobody" ? UiReply.Refused(409, "no") : UiReply.Done() : tv.Plain(cmd, args);
            var r = await Call("POST", "/setup/note", "note=" + Uri.EscapeDataString("  Ton fehlt ab Minute 12  "), jar);
            var sent = await Said(r, jar);
            True(sent.ok && sent.at == "note" && Loc(r).EndsWith("#note"), "note: sent, back at the field: " + Loc(r));
            Eq(T("web.note.sent"), sent.text, "note: „An den Fernseher gesendet“");
            Eq("Ton fehlt ab Minute 12", heard, "note: the words trimmed");
            await Call("POST", "/setup/note", "note=" + new string('a', 2100), jar);
            Eq(2000, heard?.Length ?? 0, "note: at most 2000 characters");
            r = await Call("POST", "/setup/note", "note=nobody", jar);
            var nobody = await Said(r, jar);
            True(!nobody.ok && nobody.text == T("web.note.nobody"), "note: no sheet waiting → web.note.nobody");
            heard = null;
            r = await Call("POST", "/setup/note", "note=%20", jar);
            True(heard == null && (await Said(r, jar)).text == T("web.note.empty"), "note: nothing written → web.note.empty");
        }
        finally
        {
            tv.Running = keepRunning;
            tv.Screen = keepScreen;
            tv.Answer = keepAnswer;
        }
    }

    /// <summary>
    /// Suche's dictation (H1): the page's field goes to the UI as "dictation" (squeezed, at most 100 characters); Suche takes
    /// it, nobody waits (409), the UI does not run, nothing typed.
    /// </summary>
    static async Task Search(Dictionary<string, string> jar)
    {
        var html = Section((await Call("GET", "/setup", headers: jar)).Text(), WebSetup.AnchorSearch);
        True(html.Contains("action=\"/setup/search\"") && html.Contains("name=\"q\"") && html.Contains("maxlength=\"100\""), "search: the page's field");
        bool keepRunning = tv.Running;
        var keepAnswer = tv.Answer;
        string heard = null;
        tv.Running = true;
        tv.Answer = (cmd, args) => cmd == "dictation" ? (heard = args["text"]) == "nobody" ? UiReply.Refused(409, "no") : UiReply.Done() : tv.Plain(cmd, args);
        try
        {
            var r = await Call("POST", "/setup/search", "q=" + Uri.EscapeDataString("  der   Pate  ") + "&x=1", jar);
            var sent0 = await Said(r, jar);
            True(sent0.ok && sent0.at == "search" && Loc(r).EndsWith("#search"), "search: sent, back at the field: " + Loc(r));
            Eq("der Pate", heard, "search: the words squeezed");
            Eq(T("web.search.sent"), sent0.text, "search: „Gesendet“");
            await Call("POST", "/setup/search", "q=" + new string('a', 150), jar);
            Eq(100, heard?.Length ?? 0, "search: at most 100 characters");
            r = await Call("POST", "/setup/search", "q=nobody", jar);
            var nobody = await Said(r, jar);
            True(!nobody.ok && nobody.text == T("web.search.nobody"), "search: Suche not waiting → web.search.nobody");
            heard = null;
            r = await Call("POST", "/setup/search", "q=%20%20", jar);
            True(heard == null && (await Said(r, jar)).text == T("web.search.empty"), "search: nothing typed → web.search.empty, the UI not asked");
            tv.Running = false;
            r = await Call("POST", "/setup/search", "q=Pate", jar);
            True(heard == null && (await Said(r, jar)).text == T("web.search.nobody"), "search: the UI not running → web.search.nobody");
        }
        finally
        {
            tv.Running = keepRunning;
            tv.Answer = keepAnswer;
        }
    }

    /// <summary>
    /// The guests' Wi-Fi (owner 2026-11-29, Musik's „Gäste“; Android 41910cd, 96f3733): the name shown, the password never
    /// (stored as the secret guests.wifi), the forms with the session's synchronizer token instead of the origin check.
    /// </summary>
    static async Task Guests(Dictionary<string, string> jar)
    {
        var cfg = PluginRegistry.Config;
        var secrets = PluginRegistry.SecretStore;
        string Token(string html)
        {
            var m = System.Text.RegularExpressions.Regex.Match(html, "name=\"" + WebSetup.GuestFormToken + "\" value=\"([A-Za-z0-9_-]+)\"");
            return m.Success ? m.Groups[1].Value : "";
        }
        var html = Section((await Call("GET", "/setup", headers: jar)).Text(), WebSetup.AnchorGuests);
        True(html.Contains("action=\"" + WebSetup.GuestSave + "\"") && html.Contains("name=\"ssid\"") && html.Contains("type=\"password\""), "guests: the form");
        var token = Token(html);
        Eq(32, token.Length, "guests: the session's token in the form (24 random bytes)");
        True(!html.Contains(WebSetup.GuestRemove), "guests: nothing to remove yet");
        var r = await Call("POST", WebSetup.GuestSave, "ssid=Gaeste&password=geheim123", jar);
        var exp = await Said(r, jar);
        True(!exp.ok && exp.text == T("web.guests.form_expired") && Loc(r).EndsWith("#guests"), "guests: without the token → expired: " + Loc(r));
        Eq("", cfg.GuestSsid, "guests: nothing stored without the token");
        r = await Call("POST", WebSetup.GuestSave, WebSetup.GuestFormToken + "=" + new string('A', 32) + "&ssid=Gaeste&password=geheim123", jar);
        Eq("", cfg.GuestSsid, "guests: nothing stored with a wrong token");
        // The token, not the origin: a phone's browser that sends another one (or a proxy that rewrites it) still saves.
        r = await Call("POST", WebSetup.GuestSave, WebSetup.GuestFormToken + "=" + token + "&ssid=%20Gaeste%20&password=geheim123", jar.Concat(new[]
            { new KeyValuePair<string, string>("Origin", "https://proxy.example") }).ToDictionary(kv => kv.Key, kv => kv.Value));
        var gsaved = await Said(r, jar);
        True(gsaved.ok && gsaved.text == T("web.guests.saved"), "guests: saved: " + gsaved.text);
        Eq("Gaeste", cfg.GuestSsid, "guests: the name (trimmed)");
        Eq("geheim123", secrets.Get(GuestWifi.Secret), "guests: the password as the secret");
        var file = File.ReadAllText(Path.Combine(Check.Dir, "config.json"));
        True(!file.Contains("geheim123"), "guests: the password never in the config");
        var page = (await Call("GET", "/setup", headers: jar)).Text();
        html = Section(page, WebSetup.AnchorGuests);
        True(!page.Contains("geheim123"), "guests: the page never shows the password");
        True(html.Contains(WebSetup.GuestRemove) && html.Contains("placeholder=\"" + WebSetup.Esc(T("web.saved_secret")) + "\"") && html.Contains(WebSetup.Esc(T("web.secret_saved"))),
            "guests: stored („gespeichert“, never shown), removable");
        True(html.Contains("<button class=\"btn bad\">" + WebSetup.Esc(T("web.guests.remove")) + "</button>"), "guests: removing is outlined red");
        Eq(token, Token(html), "guests: one token per session");
        // Empty keeps the stored password; a short one is refused; an open network drops it.
        await Call("POST", WebSetup.GuestSave, WebSetup.GuestFormToken + "=" + token + "&ssid=Gaeste2&password=", jar);
        True(cfg.GuestSsid == "Gaeste2" && secrets.Get(GuestWifi.Secret) == "geheim123", "guests: an empty field keeps the password");
        r = await Call("POST", WebSetup.GuestSave, WebSetup.GuestFormToken + "=" + token + "&ssid=Gaeste&password=kurz", jar);
        var shortPw = await Said(r, jar);
        True(!shortPw.ok && shortPw.text == T("web.guests.password_format", GuestWifi.PasswordMin, GuestWifi.PasswordMax), "guests: a short password refused: " + shortPw.text);
        Eq("Gaeste2", cfg.GuestSsid, "guests: a refused save changes nothing");
        r = await Call("POST", WebSetup.GuestSave, WebSetup.GuestFormToken + "=" + token + "&ssid=" + new string('w', 33) + "&password=", jar);
        True((await Said(r, jar)).text == T("web.guests.ssid_format", GuestWifi.SsidMax), "guests: a name too long refused");
        await Call("POST", WebSetup.GuestSave, WebSetup.GuestFormToken + "=" + token + "&ssid=Offen&password=&open=1", jar);
        True(cfg.GuestSsid == "Offen" && !secrets.IsSet(GuestWifi.Secret), "guests: an open network has no password");
        // Without a session: the PIN page.
        r = await Call("POST", WebSetup.GuestSave, WebSetup.GuestFormToken + "=" + token + "&ssid=X");
        True(r.Text().Contains("name=\"pin\"") && cfg.GuestSsid == "Offen", "guests: no session → the PIN page");
        await Call("POST", WebSetup.GuestSave, WebSetup.GuestFormToken + "=" + token + "&ssid=Gaeste&password=geheim123", jar);
        r = await Call("POST", WebSetup.GuestRemove, WebSetup.GuestFormToken + "=" + token, jar);
        True((await Said(r, jar)).text == T("web.guests.removed"), "guests: removed: " + Loc(r));
        True(cfg.GuestSsid == "" && !secrets.IsSet(GuestWifi.Secret), "guests: the name and the password gone");
        // The server allows 60 requests per 10 s per address: the next sections get a window of their own.
        await Task.Delay(10_500);
    }

    /// <summary>
    /// Profiles (I1) on the page with the demo's accounts: each with its PIN form and „Abmelden“, „Profil hinzufügen“ with
    /// the server's accounts not signed in yet; a PIN of four digits (hashed, never shown), removed again; an account added
    /// and signed out; anything else refused.
    /// </summary>
    static async Task ProfilesPage(Dictionary<string, string> jar)
    {
        var html = Section((await Call("GET", "/setup", headers: jar)).Text(), WebSetup.AnchorProfiles);
        True(html.Contains("Anna") && html.Contains("Ben") && html.Contains(T("demo.profile.kids")), "profiles: the accounts");
        True(html.Contains("action=\"/setup/profiles/pin\"") && html.Contains("action=\"/setup/profiles/remove\""), "profiles: PIN and Abmelden per account");
        True(html.Contains("<button class=\"btn bad\">" + WebSetup.Esc(T("web.profiles.remove")) + "</button>"), "profiles: Abmelden outlined red");
        True(html.Contains("<option value=\"" + T("demo.profile.visit") + "\">"), "profiles: the server's account not signed in yet to add");
        // The name in Navi (Android d7b94b3): a field per account, saved in this TV's config (the demo keeps none on a server).
        True(html.Contains("action=\"/setup/profiles/name\"") && html.Contains("maxlength=\"" + Navi.Core.Content.Profiles.NameMax + "\""),
            "profiles: a name field per account");
        var r = await Call("POST", "/setup/profiles/name", "account=demo-ben&name=%20Benjamin%20%20Keller%20", jar);
        True((await Said(r, jar)) is var ns && ns.ok && ns.text == T("web.profiles.name_saved"), "profiles: name saved: " + Loc(r));
        Eq("Benjamin Keller", PluginRegistry.Config.ProfileName("demo-ben"), "profiles: the name, spaces folded");
        True(Section((await Call("GET", "/setup", headers: jar)).Text(), WebSetup.AnchorProfiles).Contains("value=\"Benjamin Keller\""), "profiles: the name shown");
        r = await Call("POST", "/setup/profiles/name", "account=demo-ben&name=" + new string('x', Navi.Core.Content.Profiles.NameMax + 1), jar);
        True(!(await Said(r, jar)).ok, "profiles: a name too long refused");
        r = await Call("POST", "/setup/profiles/name", "account=someone&name=X", jar);
        True(!(await Said(r, jar)).ok, "profiles: no name for an account not signed in");
        r = await Call("POST", "/setup/profiles/name", "account=demo-ben&name=", jar);
        True((await Said(r, jar)).text == T("web.profiles.name_reset") && PluginRegistry.Config.ProfileName("demo-ben") == null,
            "profiles: an empty name resets it");
        r = await Call("POST", "/setup/profiles/pin", "account=demo-ben&pin=12", jar);
        True((await Said(r, jar)) is var pf && !pf.ok && pf.text == T("web.profiles.pin_format"), "profiles: four digits only");
        r = await Call("POST", "/setup/profiles/pin", "account=demo-ben&pin=1234", jar);
        True((await Said(r, jar)).ok && Loc(r).EndsWith("#profiles"), "profiles: PIN set: " + Loc(r));
        True(Navi.Core.Content.Profiles.HasPin("demo-ben") && Navi.Core.Content.Profiles.PinOk("demo-ben", "1234")
            && !Navi.Core.Content.Profiles.PinOk("demo-ben", "0000"), "profiles: the PIN checks");
        True(!File.ReadAllText(Path.Combine(Check.Dir, "secrets.json")).Contains("1234"), "profiles: the PIN is kept as a hash");
        True(Section((await Call("GET", "/setup", headers: jar)).Text(), WebSetup.AnchorProfiles).Contains(T("web.profiles.has_pin")), "profiles: „mit PIN“");
        r = await Call("POST", "/setup/profiles/pin", "account=demo-ben&pin=", jar);
        True((await Said(r, jar)).text == T("web.profiles.pin_removed") && !Navi.Core.Content.Profiles.HasPin("demo-ben"), "profiles: PIN removed");
        r = await Call("POST", "/setup/profiles/pin", "account=someone&pin=1234", jar);
        True(!(await Said(r, jar)).ok, "profiles: no PIN for an account not signed in");
        r = await Call("POST", "/setup/profiles/add", "name=" + Uri.EscapeDataString(T("demo.profile.visit")) + "&password=", jar);
        True((await Said(r, jar)) is var added && added.ok && added.text == T("web.profiles.added", T("demo.profile.visit")), "profiles: added: " + Loc(r));
        Eq(4, (await MediaRepo.Library().Accounts()).Count, "profiles: four accounts");
        r = await Call("POST", "/setup/profiles/add", "name=Nobody&password=x", jar);
        True((await Said(r, jar)) is var unk && !unk.ok && unk.text.Contains(T("demo.profile.unknown")), "profiles: an unknown account");
        r = await Call("POST", "/setup/profiles/add", "name=%20&password=x", jar);
        True((await Said(r, jar)).text == T("web.profiles.no_name"), "profiles: no name");
        r = await Call("POST", "/setup/profiles/remove", "account=demo-guest", jar);
        True((await Said(r, jar)) is var gone && gone.ok && gone.text == T("web.profiles.removed"), "profiles: signed out");
        Eq(3, (await MediaRepo.Library().Accounts()).Count, "profiles: three again");
    }

    static async Task Music(Dictionary<string, string> jar, string uploads)
    {
        var cfg = PluginRegistry.Config;
        var dest = Path.Combine(Check.Dir, MusicFile.FileName);
        // Refused from the headers: no session, too large. The server answers before the body (none is sent).
        var t = Stopwatch.StartNew();
        var raw = await Raw("PUT /setup/music HTTP/1.1\r\nHost: x\r\nOrigin: https://x\r\nContent-Length: 50000\r\n\r\n", readMs: 8000);
        True(raw.StartsWith("HTTP/1.1 401") && t.ElapsedMilliseconds < 6000, $"music: no session → 401 before the body ({t.ElapsedMilliseconds} ms): " + First(raw));
        // Another site's page (security review 2026-11-28: SameSite=Lax alone): refused before the body, the session too.
        raw = await Raw("PUT /setup/music HTTP/1.1\r\nHost: x\r\nOrigin: https://evil.example\r\nCookie: " + jar["Cookie"] + "\r\nContent-Length: 50000\r\n\r\n", readMs: 8000);
        True(raw.StartsWith("HTTP/1.1 403") && raw.Contains(WebSetup.Esc(T("web.cross_site"))) && raw.Contains("text/html"),
            "music: another site's upload → 403 page (web.cross_site) before the body: " + First(raw));
        // Neither Origin nor Sec-Fetch-Site (curl, an old browser): it passes this rule (Android's crossSite; the cookie is SameSite=Lax).
        raw = await Raw("PUT /setup/music HTTP/1.1\r\nHost: x\r\nContent-Length: 50000\r\n\r\n", readMs: 8000);
        True(raw.StartsWith("HTTP/1.1 401"), "music: an upload without Origin or Sec-Fetch-Site is no cross-site one (here: no session → 401): " + First(raw));
        var r0 = await Call("POST", "/setup/music/remove", "", new Dictionary<string, string>(jar) { ["Origin"] = "https://navi.example.org" });
        True(r0.Code == 403 && r0.Text().Contains(WebSetup.Esc(T("web.cross_site"))), "a form from another site → the 403 page: " + r0.Text());
        r0 = await Call("POST", "/setup/music/remove", "", new Dictionary<string, string>(jar) { ["Origin"] = "null" });
        Eq(403, r0.Code, "Origin null (a sandboxed page) → 403");
        r0 = await Call("POST", "/setup/music/remove", "", new Dictionary<string, string>(jar) { ["Sec-Fetch-Site"] = "same-site" });
        Eq(403, r0.Code, "Sec-Fetch-Site same-site (another *.domain page) → 403");
        r0 = await Call("POST", "/setup/music/remove", "", new Dictionary<string, string>(jar) { ["Sec-Fetch-Site"] = "same-origin" });
        Eq(303, r0.Code, "Sec-Fetch-Site same-origin without Origin: the page's own form");
        raw = await Raw("PUT /setup/music HTTP/1.1\r\nHost: x\r\nOrigin: https://x\r\nCookie: " + jar["Cookie"] + "\r\nContent-Length: " + (ApiServer.MaxUpload + 1) + "\r\n\r\n", readMs: 8000);
        True(raw.StartsWith("HTTP/1.1 413"), "music: over 25 MB → 413 before the body: " + First(raw));
        // Too small: the page's error in the UI language, nothing stored.
        var r = await Call("PUT", "/setup/music", headers: jar, raw: new byte[500], contentType: "audio/mpeg");
        True(r.Code == 400 && r.Json().Str("error") == T("web.music.empty"), "music: an empty file is refused: " + r.Text());
        True(!File.Exists(dest), "music: nothing stored");
        // Not an audio file (its first bytes): refused in the page's words, nothing stored.
        r = await Call("PUT", "/setup/music", headers: jar, raw: new byte[5000], contentType: "audio/mpeg");
        True(r.Code == 400 && r.Json().Str("error") == T("web.music.not_audio") && !File.Exists(dest), "music: not an audio file is refused: " + r.Text());
        // A file: stored in the data folder under its name (the page sends it URL-encoded).
        var body = Sound(300_000);
        var h = new Dictionary<string, string>(jar) { ["X-Name"] = Uri.EscapeDataString("Mein Lied ä.mp3") };
        r = await Call("PUT", "/setup/music", headers: h, raw: body, contentType: "audio/mpeg");
        True(r.Code == 200 && r.Json().Bool("ok"), "music: upload stored: " + r.Text());
        True(File.Exists(dest) && File.ReadAllBytes(dest).SequenceEqual(body), "music: the file is the body, byte for byte");
        Eq("Mein Lied ä.mp3", cfg.MusicName, "music: its name in config sound.musicName");
        Eq(dest, MusicFile.File(Check.Dir), "music: Music on Start finds the own file");
        var page = (await Call("GET", "/setup", headers: jar)).Text();
        True(page.Contains("Mein Lied ä.mp3 (292 KB)") && page.Contains("action=\"/setup/music/remove\""), "music: the page shows the own file and its remove button");
        True(Section(page, WebSetup.AnchorMusic).Contains("<span class=\"chip \">" + WebSetup.Esc(T("web.music.own")) + "</span>"), "music: „eigene Datei“ as its chip");
        // Another file replaces it in one step.
        r = await Call("PUT", "/setup/music", headers: new Dictionary<string, string>(jar) { ["X-Name"] = "b.m4a" }, raw: Sound(2048, "ftypM4A ", 4), contentType: "audio/mp4");
        True(r.Code == 200 && new FileInfo(dest).Length == 2048 && cfg.MusicName == "b.m4a", "music: a new upload replaces the old one");
        r = await Call("POST", "/setup/music/remove", "", jar);
        True(Loc(r).EndsWith("#music") && (await Said(r, jar)).text == T("web.music.removed"), "music: removed, back at the section");
        True(!File.Exists(dest) && cfg.MusicName == null && MusicFile.File(Check.Dir) == null, "music: file and name gone (Waldlicht again)");
        True(Directory.GetFiles(uploads).Length == 0, "music: no upload left behind");
    }

    /// <summary>
    /// Start's weather pictures on the phone page (owner 2026-11-28): the section (badge, the names it understands, the
    /// picker), a scaled picture per id with the page's session, the reset; the script's name matching is WeatherArt's.
    /// </summary>
    static async Task Weather(Dictionary<string, string> jar, string uploads, ApiRouter router)
    {
        var page = (await Call("GET", "/setup", headers: jar)).Text();
        int at = page.IndexOf("<details class=\"sec\" id=\"" + WebSetup.AnchorWeather + "\"", StringComparison.Ordinal);
        True(at > 0 && at < page.IndexOf("<details class=\"sec\" id=\"" + WebSetup.AnchorMusic + "\"", StringComparison.Ordinal), "weather page: its section, before the music");
        True(Section(page, WebSetup.AnchorWeather).Contains(">" + T("weather.art.default") + "</span>"), "weather page: the default set");
        True(page.Contains("accept=\"image/*\" multiple data-upload=\"weather\"") && !page.Contains("action=\"/setup/weather/remove\""), "weather page: the picker, no reset yet");
        True(page.Contains("\"tag-sonnig\":\"day-clear\"") && page.Contains("\"nacht-klar\":\"night-clear\"") && page.Contains("\"day-fog\":\"day-fog\""),
            "weather page: the script knows the ids and the German names");
        var jpeg = Jpeg(960, 540);
        var raw = await Raw("PUT /setup/weather/day-clear HTTP/1.1\r\nHost: x\r\nOrigin: https://x\r\nContent-Length: 2004\r\n\r\n", readMs: 8000);
        True(raw.StartsWith("HTTP/1.1 401"), "weather page: no session → 401 before the body: " + First(raw));
        int told = 0;
        router.Setup.WeatherChanged = () => told++;
        var r = await Call("PUT", "/setup/weather/day-clear", headers: jar, raw: jpeg, contentType: "image/jpeg");
        True(r.Code == 200 && r.Json().Bool("ok"), "weather page: a picture saved: " + r.Text());
        Eq(1, told, "weather page: the UI is told after the save");
        r = await Call("PUT", "/setup/weather/nacht-klar", headers: jar, raw: jpeg, contentType: "image/jpeg");
        True(r.Code == 400 && r.Json().Str("error") == T("common.error"), "weather page: the script sends ids only: " + r.Text());
        r = await Call("PUT", "/setup/weather/night-fog", headers: jar, raw: Encoding.UTF8.GetBytes("no picture"), contentType: "image/jpeg");
        Eq(400, r.Code, "weather page: not a picture → 400");
        r = await Call("PUT", "/setup/weather/night-fog", headers: jar, raw: Jpeg(8001, 3000), contentType: "image/jpeg");
        True(r.Code == 400 && r.Json().Str("error") == T("common.error"), "weather page: over 8000 px → 400 (the page scales its own): " + r.Text());
        True(Navi.Core.Data.WeatherArt.Own(Check.Dir).Keys.SequenceEqual(new[] { "day-clear" }), "weather page: one own picture");
        page = (await Call("GET", "/setup", headers: jar)).Text();
        True(page.Contains(Strings.T("weather.art.own", 1)) && page.Contains("action=\"/setup/weather/remove\""), "weather page: one own, the reset button");
        r = await Call("POST", "/setup/weather/remove", "", jar);
        True(Loc(r).EndsWith("#weather") && (await Said(r, jar)) is var wx && wx.ok && wx.at == WebSetup.AnchorWeather && wx.text == T("web.weather.reset_done"),
            "weather page: reset, back at the section with its message");
        Eq(0, Navi.Core.Data.WeatherArt.Own(Check.Dir).Count, "weather page: the defaults again");
        True(Directory.GetFiles(uploads).Length == 0, "weather page: no upload left behind");
    }

    /// <summary>The API's upload routes (P28 adds their actions) are refused from their headers like Android's.</summary>
    static async Task ApiUploads()
    {
        var raw = await Raw("PUT /api/v1/music HTTP/1.1\r\nHost: x\r\nContent-Length: 50000\r\n\r\n", readMs: 8000);
        True(raw.StartsWith("HTTP/1.1 401"), "api upload without a token → 401 before the body: " + First(raw));
        // A weather picture over 10 MB: 413 from its headers (the 25 MB of the other uploads do not apply).
        raw = await Raw("PUT /api/v1/weather/day-fog HTTP/1.1\r\nHost: x\r\nContent-Length: " + (Navi.Core.Data.WeatherArt.MaxBytes + 1) + "\r\n\r\n", readMs: 8000);
        True(raw.StartsWith("HTTP/1.1 413") && raw.Contains("picture larger than 10 MB"), "api weather upload over 10 MB → 413 before the body: " + First(raw));
        raw = await Raw("PUT /api/v1/weather/day-fog HTTP/1.1\r\nHost: x\r\nContent-Length: 50000\r\n\r\n", readMs: 8000);
        True(raw.StartsWith("HTTP/1.1 401"), "api weather upload without a token → 401 before the body: " + First(raw));
        var cfg = PluginRegistry.Config;
        cfg.ApiRest = false;
        try
        {
            raw = await Raw("PUT /api/v1/music HTTP/1.1\r\nHost: x\r\nContent-Length: 50000\r\n\r\n", readMs: 8000);
            True(raw.StartsWith("HTTP/1.1 403") && raw.Contains("disabled"), "api upload with REST off → 403 disabled: " + First(raw));
        }
        finally { cfg.ApiRest = true; }
    }

    static string First(string raw) => raw.Split('\n').FirstOrDefault()?.Trim() ?? "";

    /// <summary>A hand-made request over TLS (headers without the body they announce).</summary>
    static async Task<string> Raw(string request, int readMs = 15_000)
    {
        await Pace();
        using (var c = new TcpClient())
        {
            await c.ConnectAsync("127.0.0.1", port);
            using (var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, e) => true))
            {
                await ssl.AuthenticateAsClientAsync("127.0.0.1");
                var b = Encoding.UTF8.GetBytes(request);
                await ssl.WriteAsync(b, 0, b.Length);
                var ms = new MemoryStream();
                var buf = new byte[8192];
                var sw = Stopwatch.StartNew();
                try
                {
                    while (sw.ElapsedMilliseconds < readMs)
                    {
                        var t = ssl.ReadAsync(buf, 0, buf.Length);
                        if (await Task.WhenAny(t, Task.Delay(readMs)) != t) break;
                        int n = t.Result;
                        if (n <= 0) break;
                        ms.Write(buf, 0, n);
                    }
                }
                catch (Exception) { }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    static string T(string key, params object[] args) => Strings.T(key, args);

}
