using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using static Navi.Core.Strings;

namespace Navi.Core.Api.Setup
{
    /// <summary>
    /// The phone page's HTML (Android's SetupHtml): one page, top to bottom — which TV and which wizard step the person is
    /// at (the „now“ card), then a section per service in the wizard's order („Einrichtung“), the things to adjust
    /// („Anpassen“) and the everyday tools („Werkzeuge“). A section is a <c>&lt;details&gt;</c>: compact when done (its short
    /// status and „Ändern“), open when the TV points at it, a save came from it or it is the next open one. Works without a
    /// script (plain forms, 303 back to the section); <see cref="SetupAssets"/>' script saves in place and refreshes only that
    /// section.
    /// </summary>
    internal static class SetupHtml
    {
        /// <summary>No inline code at all: the stylesheet and script are the page's own files (<see cref="SetupAssets"/>).</summary>
        public const string Csp = "default-src 'none'; style-src 'self'; script-src 'self'; img-src blob:; connect-src 'self'; " +
            "form-action 'self'; frame-ancestors 'none'; base-uri 'none'";

        /// <summary>The page's language (the UI language the service follows; WebSetup sets it).</summary>
        public static volatile string Lang = "en";

        /// <summary>One section of the page: [Chip] the short status ([ChipKind] "ok", "warn" or "" for neutral), [Sub] one line.</summary>
        public sealed class Section
        {
            public readonly string Id, Title, Chip, ChipKind, Sub;
            /// <summary>True: set up; false: still open (counts for the progress and „next“); null: optional (Anpassen, Werkzeuge).</summary>
            public readonly bool? Ready;
            public readonly Action<StringBuilder> Body;

            public Section(string id, string title, string chip, string chipKind, string sub, bool? ready, Action<StringBuilder> body)
            {
                Id = id; Title = title ?? ""; Chip = chip ?? ""; ChipKind = chipKind ?? ""; Sub = sub ?? ""; Ready = ready; Body = body;
            }
        }

        /// <summary>A page (status [status]): the document with the page's stylesheet, script and texts, and the headers.</summary>
        public static ApiResponse Shell(string body, int status = 200, bool scripts = true)
        {
            var texts = scripts ? "<script type=\"application/json\" id=\"navi-texts\">" + SetupAssets.Texts() + "</script>" +
                "<script src=\"" + SetupAssets.JsPath + "?v=" + SetupAssets.JsVersion + "\" defer></script>" : "";
            var html = "<!doctype html><html lang=\"" + Esc(Lang) + "\"><head><meta charset=\"utf-8\">" +
                "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><meta name=\"color-scheme\" content=\"dark light\">" +
                "<title>" + Esc(T("web.title")) + "</title><link rel=\"stylesheet\" href=\"" + SetupAssets.CssPath + "?v=" + SetupAssets.CssVersion + "\">" +
                texts + "</head><body>" + body + "</body></html>";
            var r = ApiResponse.Html(status, html);
            r.Headers["Content-Security-Policy"] = Csp;
            r.Headers["X-Frame-Options"] = "DENY";
            // Form submissions need a same-origin Origin header. External links still send no referrer.
            r.Headers["Referrer-Policy"] = "same-origin";
            return r;
        }

        public static ApiResponse Page403(string message) =>
            Shell("<main><h1>" + Esc(T("web.title")) + "</h1><p class=\"msg\">" + Esc(message) + "</p></main>", 403, scripts: false);

        /// <summary>The PIN form; [at] the section to open after it.</summary>
        public static ApiResponse PinPage(string message, string at = "") => Shell(
            "<main class=\"pin\"><h1>" + Esc(T("web.title")) + "</h1><p class=\"lead\">" + Esc(T("web.pin.intro")) + "</p>" +
            (message != null ? "<p class=\"msg\" role=\"alert\">" + Esc(message) + "</p>" : "") +
            "<form method=\"post\" action=\"/setup\">" + (at.Length > 0 ? Hidden("at", at) : "") +
            "<label class=\"lab\" for=\"pin\">" + Esc(T("web.pin.label")) + "</label>" +
            "<input id=\"pin\" name=\"pin\" inputmode=\"numeric\" pattern=\"[0-9]*\" maxlength=\"6\" autocomplete=\"one-time-code\" required>" +
            "<button class=\"btn pri\">" + Esc(T("common.next")) + "</button></form>" +
            "<p class=\"hint\">" + Esc(T("web.pin.where")) + "</p></main>", scripts: false);

        /// <summary>A small page with one message (end of a phone login): [ok] the plugin is ready now.</summary>
        public static ApiResponse Message(string text, bool ok) => Shell(
            "<main><div class=\"result\">" + (ok ? "<div class=\"tick\" aria-hidden=\"true\">✓</div>" : "") +
            "<p class=\"msg" + (ok ? " ok" : "") + "\" role=\"status\">" + Esc(text) + "</p>" +
            "<a class=\"btn pri\" href=\"/setup\">" + Esc(T("web.back_to_setup")) + "</a></div></main>", scripts: false);

        /// <summary>
        /// The page: [device] the TV's name, [plugins] the services in order, [customize] and [tools] the other groups; [at]
        /// the section asked for (the address' <c>at</c>), [flash] the last save's message, [tvAnchor] the section the TV's QR
        /// code pointed at, [step] the wizard's step the TV shows (null: none).
        /// </summary>
        public static ApiResponse Page(string device, IReadOnlyList<Section> plugins, IReadOnlyList<Section> customize, IReadOnlyList<Section> tools,
            string at, SetupSessions.Flash flash, string tvAnchor, TvStep step, string sig)
        {
            var all = plugins.Concat(customize).Concat(tools).ToList();
            var ids = new HashSet<string>(all.Select(s => s.Id));
            var firstOpen = plugins.FirstOrDefault(s => s.Ready == false);
            string open = !string.IsNullOrEmpty(at) && ids.Contains(at) ? at
                : step != null && ids.Contains(step.Anchor) ? step.Anchor
                : ids.Contains(tvAnchor ?? "") ? tvAnchor
                : firstOpen?.Id;
            var sb = new StringBuilder("<main data-sig=\"").Append(Esc(sig)).Append("\">");
            sb.Append("<p class=\"tv\">").Append(Esc(device)).Append("</p><h1>").Append(Esc(T("web.title"))).Append("</h1><p class=\"lead\">")
                .Append(Esc(T("web.intro"))).Append("</p>");
            NowCard(sb, plugins, all, step, tvAnchor ?? "");
            Group(sb, T("web.group.setup"), plugins, open, flash, plugins, step);
            Group(sb, T("web.group.customize"), customize, open, flash, plugins, step);
            Group(sb, T("web.group.tools"), tools, open, flash, plugins, step);
            sb.Append("</main>");
            return Shell(sb.ToString());
        }

        /// <summary>
        /// On top: the wizard's step the TV shows („Gerade am Fernseher · Schritt 8 von 10“, its section one tap away), else
        /// the section the TV's QR code opened, else how much is set up and what comes next.
        /// </summary>
        static void NowCard(StringBuilder sb, IReadOnlyList<Section> plugins, List<Section> all, TvStep step, string tvAnchor)
        {
            int readyCount = plugins.Count(s => s.Ready == true);
            var next = plugins.FirstOrDefault(s => s.Ready == false);
            sb.Append("<section id=\"now\" class=\"now");
            if (step != null)
            {
                var s = all.FirstOrDefault(x => x.Id == step.Anchor);
                sb.Append(s?.Ready == true ? " done" : "").Append("\"><p class=\"eyebrow\">").Append(Esc(T("web.now.step", step.Index, step.Count)))
                    .Append("</p><h2>").Append(Esc(step.Title)).Append("</h2>");
                if (s == null) sb.Append("<p>").Append(Esc(T("web.now.on_tv"))).Append("</p>");
                else if (s.Ready == true) sb.Append("<p>✓ ").Append(Esc(T("web.now.step_done"))).Append("</p>");
                else { sb.Append("<p>").Append(Esc(s.Sub)).Append("</p>"); OpenLink(sb, s.Id, T("web.now.open", s.Title), true); }
            }
            else if (tvAnchor.Length > 0 && all.Any(x => x.Id == tvAnchor))
            {
                var s = all.First(x => x.Id == tvAnchor);
                sb.Append("\"><p class=\"eyebrow\">").Append(Esc(T("web.now.from_tv"))).Append("</p><h2>").Append(Esc(s.Title)).Append("</h2>")
                    .Append("<p>").Append(Esc(s.Sub)).Append("</p>");
                OpenLink(sb, s.Id, T("web.now.show", s.Title), true);
            }
            else if (next != null)
            {
                sb.Append("\"><p class=\"eyebrow\">").Append(Esc(T("web.now.progress", readyCount, plugins.Count))).Append("</p><h2>")
                    .Append(Esc(T("web.now.next", next.Title))).Append("</h2><p>").Append(Esc(next.Sub)).Append("</p>");
                OpenLink(sb, next.Id, T("web.now.open", next.Title), true);
            }
            else
            {
                sb.Append(" done\"><p class=\"eyebrow\">").Append(Esc(T("web.now.progress", readyCount, plugins.Count))).Append("</p><h2>")
                    .Append(Esc(T("web.now.all_done"))).Append("</h2><p>").Append(Esc(T("web.now.all_done_text"))).Append("</p>");
            }
            sb.Append("</section>");
        }

        static void Group(StringBuilder sb, string title, IReadOnlyList<Section> sections, string open, SetupSessions.Flash flash,
            IReadOnlyList<Section> plugins, TvStep step)
        {
            if (sections.Count == 0) return;
            sb.Append("<h2 class=\"group\">").Append(Esc(title)).Append("</h2>");
            foreach (var s in sections)
                Frame(sb, s, s.Id == open || flash?.At == s.Id, flash != null && flash.At == s.Id ? flash : null, plugins, step);
        }

        /// <summary>A section's frame: the summary (title, short status, one line, „Ändern“/„Einrichten“) and its body.</summary>
        static void Frame(StringBuilder sb, Section s, bool open, SetupSessions.Flash flash, IReadOnlyList<Section> plugins, TvStep step)
        {
            sb.Append("<details class=\"sec\" id=\"").Append(Esc(s.Id)).Append("\"").Append(open ? " open" : "").Append("><summary>")
                .Append("<span class=\"s-main\"><span class=\"s-title\">").Append(Esc(s.Title)).Append("</span><span class=\"s-line\">");
            if (s.Chip.Length > 0) sb.Append("<span class=\"chip ").Append(s.ChipKind).Append("\">").Append(Esc(s.Chip)).Append("</span>");
            if (s.Sub.Length > 0) sb.Append("<span class=\"s-sub\">").Append(Esc(s.Sub)).Append("</span>");
            var go = s.Ready == true ? T("web.sum.change") : s.Ready == false ? T("web.sum.set_up") : T("web.sum.open");
            sb.Append("</span></span><span class=\"s-go\">").Append(Esc(go)).Append("</span></summary><div class=\"body\">");
            if (flash != null) Flashed(sb, flash, s, plugins, step);
            s.Body(sb);
            sb.Append("</div></details>");
        }

        /// <summary>
        /// The last save's message in its section; a save that connected the service is the success view: a big ✓, the
        /// message, where the TV goes on (during the wizard) and the next open service as the one button.
        /// </summary>
        static void Flashed(StringBuilder sb, SetupSessions.Flash f, Section s, IReadOnlyList<Section> plugins, TvStep step)
        {
            if (!f.Connected)
            {
                sb.Append("<p class=\"msg").Append(f.Ok ? " ok" : "").Append("\" role=\"status\" tabindex=\"-1\" data-flash>")
                    .Append(Esc(f.Text)).Append("</p>");
                return;
            }
            var next = plugins.FirstOrDefault(x => x.Ready == false && x.Id != s.Id);
            sb.Append("<div class=\"success\" role=\"status\" tabindex=\"-1\" data-flash><div class=\"tick\" aria-hidden=\"true\">✓</div><h3>")
                .Append(Esc(f.Text)).Append("</h3>");
            if (step != null) sb.Append("<p class=\"muted\">").Append(Esc(T("web.success.tv"))).Append("</p>");
            if (next != null) OpenLink(sb, next.Id, T("web.success.next", next.Title), true);
            else sb.Append("<p class=\"muted\">").Append(Esc(T("web.now.all_done"))).Append("</p>");
            sb.Append("</div>");
        }

        /// <summary>A link that opens section [id] (<c>?at=</c> without a script; the script opens it in place).</summary>
        public static void OpenLink(StringBuilder sb, string id, string label, bool primary)
        {
            sb.Append("<a class=\"btn").Append(primary ? " pri" : "").Append(" go\" href=\"/setup?at=").Append(Esc(id)).Append("#").Append(Esc(id))
                .Append("\" data-open=\"").Append(Esc(id)).Append("\">").Append(Esc(label)).Append("</a>");
        }

        /// <summary>
        /// What the page's script compares to notice a change made elsewhere (the TV went on, a service connected on the TV):
        /// the wizard's step and every section's status, hashed.
        /// </summary>
        public static string Signature(IEnumerable<Section> sections, TvStep step)
        {
            var s = new StringBuilder(step != null ? step.Anchor + ":" + step.Index + ":" + step.Count : "-");
            foreach (var x in sections)
                s.Append('|').Append(x.Id).Append(':').Append(x.Ready == null ? "null" : x.Ready.Value ? "true" : "false").Append(':').Append(x.Chip);
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s.ToString())).Take(8).Select(b => b.ToString("x2")));
        }

        // ---- small pieces ------------------------------------------------------------------------------------------------

        public static string Hidden(string name, string value) => "<input type=\"hidden\" name=\"" + Esc(name) + "\" value=\"" + Esc(value) + "\">";

        public static void Option(StringBuilder sb, string value, string label, bool selected) =>
            sb.Append("<option value=\"").Append(Esc(value)).Append("\"").Append(selected ? " selected" : "").Append(">").Append(Esc(label)).Append("</option>");

        public static void Check(StringBuilder sb, string name, string id, string label, bool on)
        {
            sb.Append("<label class=\"check\"><input type=\"checkbox\" name=\"").Append(Esc(name)).Append("\" value=\"").Append(Esc(id)).Append("\"")
                .Append(on ? " checked" : "").Append("><span>").Append(Esc(label));
            if (label != id) sb.Append(" <span class=\"muted id\">").Append(Esc(id)).Append("</span>");
            sb.Append("</span></label>");
        }

        /// <summary>A button: [kind] "pri" (the section's one primary action), "" (secondary) or "bad" (destructive, red outline).</summary>
        public static void Button(StringBuilder sb, string label, string kind) =>
            sb.Append("<button class=\"btn").Append(kind.Length > 0 ? " " + kind : "").Append("\">").Append(Esc(label)).Append("</button>");

        /// <summary>A form that posts to [action]; the script saves it in place and refreshes section [at].</summary>
        public static void Form(StringBuilder sb, string action, string at) =>
            sb.Append("<form method=\"post\" action=\"").Append(Esc(action)).Append("\" data-ajax data-at=\"").Append(Esc(at)).Append("\">");

        public static string Esc(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
    }
}
