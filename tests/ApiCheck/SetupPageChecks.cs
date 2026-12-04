using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Navi.Core;
using Navi.Core.Api.Setup;
using static Check;

/// <summary>
/// The phone page's rendering and parsing without a server (Android 1f2ae65's SetupPageTest, docs/api.md → Phone setup
/// page): one form for a plugin's fields, a saved secret never sent back, numbered steps, one primary action, sign-out in
/// red, the short status as a chip, no inline code, the wizard's step on top with its section open, the success view.
/// </summary>
static class SetupPageChecks
{
    const int Order = 1;

    static SetupSections.PluginView View(IReadOnlyList<PhoneStep> steps, bool ready = false, string text = "Nicht eingerichtet · am Handy einrichten",
        string shortText = null, ISet<string> fields = null, Dictionary<string, string> values = null, ISet<string> saved = null) =>
        new SetupSections.PluginView("homeassistant", "Home Assistant", "Licht und Szenen", ready, text, shortText, steps, fields, values, saved);

    static string Html(SetupSections.PluginView v)
    {
        var sb = new StringBuilder();
        SetupSections.Render(sb, v);
        return sb.ToString();
    }

    static readonly PhoneStep[] HaSteps =
    {
        new PhoneStep.Input("url", "Adresse", hint: "z. B. http://192.168.1.20:8123"),
        new PhoneStep.Input("token", "Langzeit-Token", secret: true),
    };

    static string Page(IReadOnlyList<SetupHtml.Section> plugins, string at = null, SetupSessions.Flash flash = null, TvStep step = null) =>
        Encoding.UTF8.GetString(SetupHtml.Page("TV", plugins, new SetupHtml.Section[0], new SetupHtml.Section[0], at, flash, "", step, "").Body);

    static SetupHtml.Section Spotify() => SetupSections.Of(new SetupSections.PluginView("spotify", "Spotify", "Musik", false, "Nicht angemeldet", null,
        new PhoneStep[] { new PhoneStep.Text("x") }));

    static void Run()
    {
        // Home Assistant's address and token are one form with one button; a saved token is never sent back.
        var h = Html(View(HaSteps, fields: new HashSet<string> { "url", "token" }, values: new Dictionary<string, string> { ["url"] = "http://192.168.1.20:8123" },
            saved: new HashSet<string> { "token" }));
        Eq(1, Regex.Matches(h, "<form ").Count, "fields: one form");
        True(h.Contains("name=\"v.url\"") && h.Contains("name=\"v.token\"") && h.Contains("value=\"http://192.168.1.20:8123\""), "fields: both, the address filled in");
        Eq(1, Regex.Matches(h, "<button class=\"btn").Count, "fields: one button");
        var token = Regex.Match(h, "<input[^>]*name=\"v.token\"[^>]*>").Value;
        True(!token.Contains("value=") && !token.Contains("required") && token.Contains("placeholder="), "fields: a saved token's field stays empty, „gespeichert“, not required");

        // Inputs that are no plugin fields (a pasted address) keep their own form.
        var other = new PhoneStep[] { new PhoneStep.Input("paste", "Adresse aus der Adresszeile"), new PhoneStep.Input("clientId", "Client-ID (nur zum Ändern)") };
        Eq(2, SetupSections.Blocks(other, new HashSet<string> { "clientId" }).Count, "blocks: other inputs apart");
        Eq(2, Regex.Matches(Html(View(other, fields: new HashSet<string> { "clientId" })), "<form ").Count, "blocks: two forms");

        // What is done comes first; the plugin's „N. …“ becomes a numbered step; one primary button; sign-out in red.
        var steps = new PhoneStep[]
        {
            new PhoneStep.Input("url", "Jellyfin-Adresse"),
            new PhoneStep.Done("Verbunden mit http://192.168.1.20:8096"),
            new PhoneStep.Link("1. Bei PlayStation anmelden", "https://example.com/login"),
            new PhoneStep.Action("sign_out", "Abmelden"),
        };
        True(SetupSections.Blocks(steps, new HashSet<string> { "url" })[0].First is PhoneStep.Done, "steps: done first");
        h = Html(View(steps, ready: true, fields: new HashSet<string> { "url" }));
        True(h.IndexOf("class=\"done\"") < h.IndexOf("<form"), "steps: ✓ before the form");
        Eq(1, Regex.Matches(h, "class=\"btn[^\"]*\\bpri\\b").Count, "steps: one primary");
        True(h.Contains("<button class=\"btn bad\">Abmelden</button>"), "steps: sign-out outlined red");
        True(h.Contains("<span class=\"n\" aria-hidden=\"true\">1</span>") && h.Contains(">Bei PlayStation anmelden</a>"), "steps: numbered");
        True(h.Contains("rel=\"noopener noreferrer\""), "steps: links without opener or referrer");
        True(!Html(View(new PhoneStep[] { new PhoneStep.Link("Öffnen", "javascript:alert(1)") })).Contains("javascript:"), "links: web pages only");

        Eq(("3", "Den Wert einfügen"), SetupSections.Number("3. Den Wert einfügen"), "numbering");
        Eq(((string)null, "Neu: 1. Bei Nintendo anmelden"), SetupSections.Number("Neu: 1. Bei Nintendo anmelden"), "numbering: only at the start");
        Eq(((string)null, "Version 2.0 ist da"), SetupSections.Number("Version 2.0 ist da"), "numbering: a version is none");

        // The chip is the short status (the badge that ran past a phone's edge held the whole text).
        Eq("Nicht eingerichtet", SetupSections.Chip(View(new PhoneStep[0], shortText: "Nicht eingerichtet")), "chip: the short status");
        Eq("Nicht eingerichtet", SetupSections.Chip(View(new PhoneStep[0])), "chip: the status' first part");
        var connected = View(new PhoneStep[0], ready: true, text: "Verbunden mit http://192.168.1.20:8123");
        Eq(Strings.T("web.status.ready"), SetupSections.Chip(connected), "chip: a long status → Eingerichtet");
        Eq("Verbunden mit http://192.168.1.20:8123", SetupSections.Sub(connected, SetupSections.Chip(connected)), "sub: the rest of the status");
        Eq("Licht und Szenen", SetupSections.Sub(View(new PhoneStep[0]), "Nicht eingerichtet"), "sub: what the service is for while not set up");

        // No inline code anywhere: the CSP allows only the page's own files.
        var v = View(HaSteps.Concat(new PhoneStep[] { new PhoneStep.Copy("Redirect-URI", "https://navi.example.com/callback/spotify"), new PhoneStep.Action("sign_out", "Abmelden") }).ToList(),
            fields: new HashSet<string> { "url", "token" });
        var page = Page(new[] { SetupSections.Of(v) });
        True(!Regex.IsMatch(page, "\\son[a-z]+=", RegexOptions.IgnoreCase), "page: no inline handlers");
        True(!Regex.IsMatch(page, "<script(?![^>]*(src=|type=\"application/json\"))") && !page.Contains(" style="), "page: no inline script or style");
        True(!SetupHtml.Csp.Contains("unsafe") && SetupHtml.Csp.Contains("script-src 'self'") && SetupHtml.Csp.Contains("frame-ancestors 'none'"), "CSP");
        var r = SetupHtml.Page("TV", new SetupHtml.Section[0], new SetupHtml.Section[0], new SetupHtml.Section[0], null, null, "", null, "");
        Eq(SetupHtml.Csp, r.Headers["Content-Security-Policy"], "page: its CSP");
        Eq("DENY", r.Headers["X-Frame-Options"], "page: no framing");

        // The wizard's step on top, its section open; without a wizard the first open service.
        var a = SetupSections.Of(View(HaSteps, fields: new HashSet<string> { "url", "token" }));
        page = Page(new[] { a, Spotify() }, step: new TvStep("spotify", 8, 10, "Spotify"));
        True(page.Contains(SetupHtml.Esc(Strings.T("web.now.step", 8, 10))), "step: on top");
        True(page.Contains("<details class=\"sec\" id=\"spotify\" open>") && page.Contains("<details class=\"sec\" id=\"homeassistant\">"), "step: its section open, the others folded");
        True(Page(new[] { a, Spotify() }).Contains("<details class=\"sec\" id=\"homeassistant\" open>"), "no step: the first open service open");
        True(SetupHtml.Signature(new[] { a }, null) != SetupHtml.Signature(new[] { a }, new TvStep("spotify", 8, 10, "Spotify")), "signature: changes with the step");

        // A save that connected its service: the success view with the next open service as the button.
        var done = SetupSections.Of(View(HaSteps, ready: true, text: "Verbunden", fields: new HashSet<string> { "url", "token" }));
        page = Page(new[] { done, Spotify() }, "homeassistant", new SetupSessions.Flash("Home Assistant ist verbunden.", true, "homeassistant", connected: true));
        True(page.Contains("class=\"success\"") && page.Contains("data-open=\"spotify\""), "success: the next open service");
        True(!page.Contains(SetupHtml.Esc(Strings.T("web.success.tv"))), "success: no „am Fernseher geht es weiter“ without a wizard");
        page = Page(new[] { done, Spotify() }, "homeassistant", new SetupSessions.Flash("x", true, "homeassistant", connected: true), new TvStep("homeassistant", 7, 9, "Zuhause"));
        True(page.Contains(SetupHtml.Esc(Strings.T("web.success.tv"))) && page.Contains(SetupHtml.Esc(Strings.T("web.now.step_done"))), "success: the TV goes on (wizard)");

        Eq("spotify", SetupPage.Anchor("spotify"), "anchor");
        Eq("", SetupPage.Anchor("x\r\nSet-Cookie: a=b"), "anchor: no header injection");
        Eq("", SetupPage.Anchor("../x"), "anchor: no path");
        Eq("", SetupPage.Anchor(null), "anchor: none");

        // The page's own files, versioned; others are not served from here.
        var css = SetupAssets.Serve(SetupAssets.CssPath);
        True(css.ContentType.StartsWith("text/css") && css.Headers["Cache-Control"].Contains("max-age"), "assets: the stylesheet, cached");
        True(SetupAssets.Serve(SetupAssets.JsPath).ContentType.StartsWith("text/javascript"), "assets: the script");
        True(SetupAssets.Serve("/setup/other.js") == null, "assets: nothing else");
        True(!SetupAssets.Js.Contains("eval("), "assets: no eval");
        True(SetupAssets.Css.Contains(".chip{") && SetupAssets.Css.Contains("text-overflow:ellipsis"), "assets: the chip never runs past the edge");
        True(SetupAssets.Css.Contains("min-height:44px") && SetupAssets.Css.Contains("min-height:50px"), "assets: targets ≥ 44 px");
        True(!SetupAssets.Texts().Contains("<"), "assets: the texts cannot close their script element");
    }
}
