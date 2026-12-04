using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using static Navi.Core.Strings;

namespace Navi.Core.Api
{
    /// <summary>
    /// The guests' Wi-Fi on the phone page (owner 2026-11-29, Musik's „Gäste“; Android's WebSetup, 41910cd and 96f3733): the
    /// network's name (config <c>guests.ssid</c>, shown) and its password (secret <see cref="GuestWifi.Secret"/>, never shown:
    /// the field stays empty, empty keeps the stored one). The forms carry a synchronizer token of the page's session instead
    /// of the origin check (a phone's browser or proxy may leave out or rewrite the origin).
    /// </summary>
    public sealed partial class WebSetup
    {
        /// <summary>Musik's „Gäste“: the Wi-Fi guests join.</summary>
        public const string AnchorGuests = "guests";
        public const string GuestSave = "/setup/guests";
        public const string GuestRemove = "/setup/guests/remove";
        public const string GuestFormToken = "guest_form_token";

        /// <summary>Each page session's token for the guests' forms (session id → token), made at the session's first page.</summary>
        readonly ConcurrentDictionary<string, string> guestTokens = new ConcurrentDictionary<string, string>();

        static bool GuestForm(ApiRequest req, string path) => req.Method == "POST" && (path == GuestSave || path == GuestRemove);

        /// <summary>[session]'s token (made once; tokens of sessions that ended go).</summary>
        string GuestToken(string session)
        {
            foreach (var kv in guestTokens) if (!sessions.ContainsKey(kv.Key)) guestTokens.TryRemove(kv.Key, out _);
            return guestTokens.GetOrAdd(session, _ => ApiStore.RandomToken(24));
        }

        ApiResponse SaveGuestForm(string session, string path, Dictionary<string, string> form)
        {
            form.TryGetValue(GuestFormToken, out var given);
            guestTokens.TryGetValue(session, out var want);
            if (want == null || !Same(want, given ?? "")) return Back(T("web.guests.form_expired"), false, AnchorGuests);
            var cfg = PluginRegistry.Config;
            var secrets = PluginRegistry.SecretStore;
            try
            {
                if (path == GuestRemove)
                {
                    secrets.Set(GuestWifi.Secret, null);
                    cfg.GuestSsid = "";
                    Saved();
                    return Back(T("web.guests.removed"), true, AnchorGuests);
                }
                form.TryGetValue("ssid", out var ssidRaw);
                form.TryGetValue("password", out var entered);
                form.TryGetValue("open", out var open);
                var ssid = (ssidRaw ?? "").Trim();
                var pw = GuestWifi.PasswordForSave(entered ?? "", open == "1", () => secrets.Get(GuestWifi.Secret));
                switch (GuestWifi.Problem(ssid, pw))
                {
                    case "ssid": return Back(T("web.guests.ssid_format", GuestWifi.SsidMax), false, AnchorGuests);
                    case "password": return Back(T("web.guests.password_format", GuestWifi.PasswordMin, GuestWifi.PasswordMax), false, AnchorGuests);
                }
                secrets.Set(GuestWifi.Secret, pw);
                cfg.GuestSsid = ssid;
                Saved();
                return Back(T("web.guests.saved"), true, AnchorGuests);
            }
            catch (IOException) { return Back(T("common.error"), false, AnchorGuests); }
        }

        /// <summary>Compares in constant time (Android's MessageDigest.isEqual).</summary>
        static bool Same(string a, string b)
        {
            var x = Encoding.UTF8.GetBytes(a);
            var y = Encoding.UTF8.GetBytes(b);
            int diff = x.Length ^ y.Length;
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++) diff |= x[i] ^ y[i];
            return diff == 0;
        }

        /// <summary>The Wi-Fi's name (shown) and password (never shown: the field stays empty, empty keeps the stored one).</summary>
        void GuestsSection(StringBuilder sb, Note note, string session)
        {
            var ssid = PluginRegistry.Config.GuestSsid;
            bool hasPw = PluginRegistry.SecretStore.Has(GuestWifi.Secret);
            sb.Append("<section id=\"").Append(AnchorGuests).Append("\"><h2>").Append(Esc(T("web.guests.title")));
            if (ssid.Length > 0) sb.Append("<span class=\"badge ok\">").Append(Esc(ssid)).Append("</span>");
            sb.Append("</h2>");
            note.Put(sb, AnchorGuests);
            var tokenField = "<input type=\"hidden\" name=\"" + GuestFormToken + "\" value=\"" + Esc(GuestToken(session)) + "\">";
            // Tizen's own words: the password stays on the TV (Android: on the box).
            sb.Append("<p>").Append(Esc(T("web.guests.intro_tv"))).Append("</p><form method=\"post\" action=\"").Append(GuestSave).Append("\">")
                .Append(tokenField)
                .Append("<label for=\"gs\">").Append(Esc(T("web.guests.ssid"))).Append("</label>")
                .Append("<input id=\"gs\" name=\"ssid\" type=\"text\" autocomplete=\"off\" autocapitalize=\"none\" spellcheck=\"false\" maxlength=\"")
                .Append(GuestWifi.SsidMax).Append("\" value=\"").Append(Esc(ssid)).Append("\" required>")
                .Append("<label for=\"gp\">").Append(Esc(T("web.guests.password"))).Append("</label>")
                .Append("<input id=\"gp\" name=\"password\" type=\"password\" autocomplete=\"new-password\" oninput=\"if(this.value)this.form.elements.open.checked=false\" maxlength=\"").Append(GuestWifi.PasswordMax)
                .Append("\" placeholder=\"").Append(Esc(hasPw ? T("web.guests.password_kept") : "")).Append("\">")
                .Append("<label class=\"check\"><input type=\"checkbox\" name=\"open\" value=\"1\" onchange=\"if(this.checked)this.form.elements.password.value=''\"").Append(ssid.Length > 0 && !hasPw ? " checked" : "")
                .Append("> ").Append(Esc(T("web.guests.open"))).Append("</label>")
                .Append("<button>").Append(Esc(T("web.save"))).Append("</button></form>");
            if (ssid.Length > 0)
                sb.Append("<form method=\"post\" action=\"").Append(GuestRemove).Append("\">").Append(tokenField)
                    .Append("<button>").Append(Esc(T("web.guests.remove"))).Append("</button></form>");
            sb.Append("</section>");
        }
    }
}
