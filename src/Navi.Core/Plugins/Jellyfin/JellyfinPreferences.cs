using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Navi.Core.Net;

namespace Navi.Core.Plugins.Jellyfin
{
    // Navi's profile preferences on the server (Android 96f3733, JellyfinPlugin.syncPreferences): the account's display
    // preferences of client "navi" (`/DisplayPreferences/usersettings?userId=…&client=navi`), Navi's values in its
    // CustomPrefs as `navi.<key>` beside whatever else is there, always with that account's own login.
    public sealed partial class JellyfinPlugin : ILibraryProfilePreferences
    {
        /// <summary>The configured server (the cache's key with the account); null without an address.</summary>
        public string PreferencesServer => Base.Length == 0 ? null : Base;

        /// <summary>The path of [account]'s Navi preferences (Android's JfApi.naviPreferences).</summary>
        internal static string NaviPreferencesPath(string account) =>
            new JfApi.Q("/DisplayPreferences/usersettings").P("userId", account).P("client", "navi").ToString();

        public async Task<IReadOnlyDictionary<string, string>> SyncPreferences(string server, string account,
            IReadOnlyDictionary<string, string> defaults, IReadOnlyDictionary<string, string> changes)
        {
            string tok;
            lock (accountLock)
            {
                if (Base != server || account == null || !IdPattern.IsMatch(account)) throw new InvalidOperationException("Jellyfin preferences: the account changed");
                tok = Tokens().Str(account);
                if (tok.Length == 0 && UserId == account) tok = Token;
            }
            if (tok.Length == 0) throw new InvalidOperationException("Jellyfin preferences: the account is signed out");
            var url = server + NaviPreferencesPath(account);
            var headers = AuthWith(tok);
            var dto = Http.RequireOk(await Transport("GET", url, headers, null, 8000).ConfigureAwait(false), "Jellyfin preferences").Json()
                as Dictionary<string, object> ?? throw new FormatException("Jellyfin preferences: not a JSON object");
            var prefs = dto.Obj("CustomPrefs") ?? new Dictionary<string, object>();
            var values = new Dictionary<string, string>();
            bool modified = false;
            foreach (var key in LibraryProfilePreferences.Keys)
            {
                var field = "navi." + key;
                var existing = prefs.TryGetValue(field, out var e) ? e as string : null;
                string value = changes != null && changes.TryGetValue(key, out var c) ? c
                    : existing ?? (defaults != null && defaults.TryGetValue(key, out var d) ? d : null);
                if (value == null) continue;
                if (existing != value)
                {
                    prefs[field] = value;
                    modified = true;
                }
                values[key] = value;
            }
            if (modified)
            {
                dto["CustomPrefs"] = prefs;
                Http.RequireOk(await Transport("POST", url, headers, Encoding.UTF8.GetBytes(Json.Write(dto)), 8000).ConfigureAwait(false), "Jellyfin preferences");
            }
            return values;
        }
    }
}
