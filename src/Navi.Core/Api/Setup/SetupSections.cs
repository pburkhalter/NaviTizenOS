using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static Navi.Core.Api.Setup.SetupHtml;
using static Navi.Core.Strings;

namespace Navi.Core.Api.Setup
{
    /// <summary>
    /// The services' sections (Android's SetupSections: each plugin's <see cref="PhoneStep"/>s; no HTML in plugins). In the
    /// wizard's order, then the rest. A section shows what is done first (✓), then its steps: the plugin's own numbering
    /// („1. …“) becomes a numbered step, consecutive fields of the plugin are one form with one button (Home Assistant's
    /// address and token), a saved secret reads „gespeichert“ and is never sent back, the first action is the section's one
    /// primary button and a sign-out or reset is outlined in red.
    /// </summary>
    internal static class SetupSections
    {
        /// <summary>The wizard's order on this TV (no remote access, no box: Tizen), then the rest; unknown plugins after these.</summary>
        public static readonly string[] Order = { "samsungtv", "jellyfin", "spotify", "homeassistant", "seerr", "psn", "nintendo", "swisscomtv" };

        /// <summary>A key of an action that undoes something (signs out, removes, resets): a red outline, never the primary button.</summary>
        static readonly Regex Destructive = new Regex("sign_?out|log_?out|remove|reset|clear|delete|forget|unpair", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>A plugin's own step number („3. Den Wert einfügen“).</summary>
        static readonly Regex Numbered = new Regex("^(\\d{1,2})\\.\\s+(.+)$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        const int ShortMax = 24;

        /// <summary>A plugin as the page shows it; plain data, so the rendering is tested without a TV.</summary>
        public sealed class PluginView
        {
            public readonly string Id, Name, Description, Text, Short;
            public readonly bool Ready;
            public readonly IReadOnlyList<PhoneStep> Steps;
            /// <summary>The plugin's <see cref="Field"/> keys (stored by Navi: consecutive ones share one form).</summary>
            public readonly ISet<string> FieldKeys;
            /// <summary>Current plain values (never a secret's).</summary>
            public readonly IReadOnlyDictionary<string, string> Values;
            /// <summary>Secret inputs that hold a value (shown as „gespeichert“).</summary>
            public readonly ISet<string> SavedSecrets;

            public PluginView(string id, string name, string description, bool ready, string text, string shortText, IReadOnlyList<PhoneStep> steps,
                ISet<string> fieldKeys = null, IReadOnlyDictionary<string, string> values = null, ISet<string> savedSecrets = null)
            {
                Id = id; Name = name ?? ""; Description = description ?? ""; Ready = ready; Text = text ?? ""; Short = shortText; Steps = steps;
                FieldKeys = fieldKeys ?? new HashSet<string>();
                Values = values ?? new Dictionary<string, string>();
                SavedSecrets = savedSecrets ?? new HashSet<string>();
            }
        }

        /// <summary>Every plugin with phone steps, in <see cref="Order"/> (a failing plugin is left out, noted in [log]).</summary>
        public static List<PluginView> Views(Action<string> log = null)
        {
            var cfg = PluginRegistry.Config;
            var secrets = PluginRegistry.SecretStore;
            var out_ = new List<PluginView>();
            foreach (var p in PluginRegistry.All)
            {
                IReadOnlyList<PhoneStep> steps;
                try { steps = p.PhoneSteps(); }
                catch (Exception e) { log?.Invoke(p.Id + ": phone steps failed: " + PluginRegistry.Scrub(e.Message)); continue; }
                if (steps == null || steps.Count == 0) continue;
                PluginStatus st = null;
                try { st = p.Status(); } catch (Exception) { }
                string desc = "";
                try { desc = p.Description ?? ""; } catch (Exception) { }
                var inputs = steps.OfType<PhoneStep.Input>().ToList();
                var values = new Dictionary<string, string>();
                foreach (var i in inputs.Where(i => !i.Secret))
                    values[i.Key] = Convert.ToString(cfg?.PluginSetting(p.Id, i.Key) ?? "", CultureInfo.InvariantCulture);
                var saved = new HashSet<string>(inputs.Where(i => i.Secret && secrets != null && secrets.IsSet(p.Id + "." + i.Key)).Select(i => i.Key));
                out_.Add(new PluginView(p.Id, p.Name, desc, st?.Ready == true, st?.Text ?? "", st?.Short, steps,
                    new HashSet<string>(p.Fields.Select(f => f.Key)), values, saved));
            }
            return out_.Select((v, n) => (v, n)).OrderBy(x => { int i = Array.IndexOf(Order, x.v.Id); return i < 0 ? Order.Length : i; })
                .ThenBy(x => x.n).Select(x => x.v).ToList();
        }

        public static Section Of(PluginView v)
        {
            var chip = Chip(v);
            return new Section(v.Id, v.Name, chip, v.Ready ? "ok" : "warn", Sub(v, chip), v.Ready, sb => Render(sb, v));
        }

        /// <summary>The short status for the chip (≤ <see cref="ShortMax"/> characters): the plugin's short one, else its status' first part.</summary>
        public static string Chip(PluginView v)
        {
            if (!string.IsNullOrWhiteSpace(v.Short)) return v.Short.Length > ShortMax + 8 ? v.Short.Substring(0, ShortMax + 8) : v.Short;
            int cut = v.Text.IndexOf(" · ", StringComparison.Ordinal);
            var head = (cut < 0 ? v.Text : v.Text.Substring(0, cut)).Trim();
            return head.Length > 0 && head.Length <= ShortMax ? head : T(v.Ready ? "web.status.ready" : "web.status.open");
        }

        /// <summary>The summary's line: when set up, the rest of the status („Verbunden mit …“), else what the service is for.</summary>
        public static string Sub(PluginView v, string chip)
        {
            if (!v.Ready) return v.Description;
            var rest = (v.Text.StartsWith(chip, StringComparison.Ordinal) ? v.Text.Substring(chip.Length).TrimStart(' ', '·') : v.Text).Trim();
            return rest.Length > 0 ? rest : v.Description;
        }

        /// <summary>Steps grouped for the page: done ones first, consecutive field inputs in one form.</summary>
        public sealed class Block
        {
            public readonly List<PhoneStep> Steps;
            public Block(List<PhoneStep> steps) { Steps = steps; }
            public PhoneStep First => Steps[0];
            public bool Actionable => First is PhoneStep.Link || First is PhoneStep.Input || First is PhoneStep.Action;
            public bool IsDestructive => First is PhoneStep.Action a && Destructive.IsMatch(a.Key);
        }

        public static List<Block> Blocks(IReadOnlyList<PhoneStep> steps, ISet<string> fieldKeys)
        {
            var out_ = new List<Block>();
            var ordered = steps.OfType<PhoneStep.Done>().Cast<PhoneStep>().Concat(steps.Where(s => !(s is PhoneStep.Done)));
            List<PhoneStep> form = null;
            foreach (var s in ordered)
            {
                if (s is PhoneStep.Input i && fieldKeys.Contains(i.Key))
                {
                    if (form != null && form.Count > 0 && !Numbered.IsMatch(i.Label)) { form.Add(s); continue; }
                    form = new List<PhoneStep> { s };
                    out_.Add(new Block(form));
                    continue;
                }
                form = null;
                out_.Add(new Block(new List<PhoneStep> { s }));
            }
            return out_;
        }

        /// <summary>„3. Den Wert einfügen“ → ("3", "Den Wert einfügen"); else (null, text).</summary>
        public static (string num, string text) Number(string text)
        {
            var m = Numbered.Match((text ?? "").Trim());
            return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : (null, text ?? "");
        }

        public static void Render(StringBuilder sb, PluginView v)
        {
            var blocks = Blocks(v.Steps, v.FieldKeys);
            int primary = blocks.FindIndex(b => b.Actionable && !b.IsDestructive);
            int n = 0;
            for (int bi = 0; bi < blocks.Count; bi++)
            {
                var b = blocks[bi];
                var kind = bi == primary ? "pri" : b.IsDestructive ? "bad" : "";
                var s = b.First;
                (string num, string label) = s is PhoneStep.Text tx ? Number(tx.Value)
                    : s is PhoneStep.Link lk ? Number(lk.Label)
                    : s is PhoneStep.Input inp ? Number(inp.Label)
                    : s is PhoneStep.Action act ? Number(act.Label)
                    : ((string)null, "");
                if (num != null) sb.Append("<div class=\"step\"><span class=\"n\" aria-hidden=\"true\">").Append(num).Append("</span><div class=\"st\">");
                switch (s)
                {
                    case PhoneStep.Done d: sb.Append("<p class=\"done\">").Append(Esc(d.Value)).Append("</p>"); break;
                    case PhoneStep.Text _: sb.Append("<p>").Append(Esc(label)).Append("</p>"); break;
                    case PhoneStep.Link l:
                        // Only web pages, and they learn nothing about this page (no opener, no referrer).
                        if (l.Url.StartsWith("https://", StringComparison.Ordinal) || l.Url.StartsWith("http://", StringComparison.Ordinal))
                            sb.Append("<a class=\"btn ext").Append(kind.Length > 0 ? " " + kind : "").Append("\" target=\"_blank\" rel=\"noopener noreferrer\" href=\"")
                                .Append(Esc(l.Url)).Append("\">").Append(Esc(label)).Append("</a>");
                        break;
                    case PhoneStep.Copy c:
                    {
                        var id = v.Id + "-c" + n++;
                        sb.Append("<p class=\"lab\">").Append(Esc(c.Label)).Append("</p><div class=\"copy\"><code id=\"").Append(Esc(id)).Append("\">")
                            .Append(Esc(c.Value)).Append("</code><button type=\"button\" class=\"mini\" data-copy=\"").Append(Esc(id)).Append("\">")
                            .Append(Esc(T("web.copy"))).Append("</button></div>");
                        break;
                    }
                    case PhoneStep.Input _: n = InputForm(sb, v, b.Steps.OfType<PhoneStep.Input>().ToList(), label, kind, n); break;
                    case PhoneStep.Action a:
                        Form(sb, "/setup/input", v.Id);
                        sb.Append(Hidden("plugin", v.Id)).Append(Hidden("key", a.Key)).Append(Hidden("value", "1")).Append(Hidden("action", "1"));
                        Button(sb, label, kind);
                        sb.Append("</form>");
                        break;
                }
                if (num != null) sb.Append("</div></div>");
            }
        }

        /// <summary>
        /// One form for [inputs] (<c>v.&lt;key&gt;</c> each, in order: an address before its token). Beside each field „Einfügen“
        /// (the clipboard where the browser lets the page read it, else the field focused with a hint to paste by hand). A saved
        /// secret's field stays empty with „gespeichert“; empty keeps it.
        /// </summary>
        static int InputForm(StringBuilder sb, PluginView v, List<PhoneStep.Input> inputs, string firstLabel, string kind, int start)
        {
            int n = start;
            Form(sb, "/setup/input", v.Id);
            sb.Append(Hidden("plugin", v.Id));
            for (int i = 0; i < inputs.Count; i++)
            {
                var s = inputs[i];
                var id = v.Id + "-f" + n++;
                bool saved = s.Secret && v.SavedSecrets.Contains(s.Key);
                sb.Append("<label class=\"lab\" for=\"").Append(Esc(id)).Append("\">").Append(Esc(i == 0 ? firstLabel : s.Label)).Append("</label>")
                    .Append("<div class=\"field\"><input id=\"").Append(Esc(id)).Append("\" name=\"v.").Append(Esc(s.Key))
                    .Append("\" autocomplete=\"off\" autocapitalize=\"none\" autocorrect=\"off\" spellcheck=\"false\" ");
                if (s.Secret) sb.Append("type=\"password\"").Append(saved ? " placeholder=\"" + Esc(T("web.saved_secret")) + "\"" : " required");
                else sb.Append("type=\"text\" value=\"").Append(Esc(v.Values.TryGetValue(s.Key, out var cur) ? cur : "")).Append("\" required");
                sb.Append("><button type=\"button\" class=\"mini\" data-paste=\"").Append(Esc(id)).Append("\">").Append(Esc(T("web.paste"))).Append("</button></div>")
                    .Append("<small class=\"hint\" id=\"").Append(Esc(id)).Append("-p\" hidden></small>");
                if (saved) sb.Append("<small class=\"hint ok\">✓ ").Append(Esc(T("web.secret_saved"))).Append("</small>");
                if (s.Hint.Length > 0) sb.Append("<small class=\"hint\">").Append(Esc(s.Hint)).Append("</small>");
            }
            var label = inputs.LastOrDefault(x => x.Button.Length > 0)?.Button
                ?? (inputs.Count > 1 && !v.Ready ? T("web.connect") : T("web.save"));
            Button(sb, label, kind);
            sb.Append("</form>");
            return n;
        }
    }
}
