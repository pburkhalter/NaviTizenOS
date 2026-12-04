using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core
{
    // Profiles (`profiles`, owner 2026-11-29, I1; Android's Config.profilesAsk / profilesGuest / profileName /
    // profilePreferences, f542272).
    public sealed partial class Config
    {
        /// <summary>„Wer sieht gerade fern?“ at a cold start and after standby (`profiles.ask`, default on).</summary>
        public bool ProfilesAsk { get => Bool("profiles", "ask", true); set => Put("profiles", "ask", value); }

        /// <summary>The account shown as „Gast“ (`profiles.guest`), "" = none.</summary>
        public string ProfilesGuest { get => Str("profiles", "guest"); set => Put("profiles", "guest", value ?? ""); }

        /// <summary>
        /// A profile's own name in Navi (`profiles.names`: account id → name; owner 2026-11-29: Jellyfin keeps only a user
        /// name), null when none was given (the profiles derive one from the user name then).
        /// </summary>
        public string ProfileName(string account)
        {
            lock (sync)
            {
                var v = root.Obj("profiles").Obj("names") is Dictionary<string, object> names && account != null && names.TryGetValue(account, out var x)
                    ? AsString(x, "").Trim() : "";
                return v.Length > 0 ? v : null;
            }
        }

        /// <summary>Sets [account]'s name; null or blank: the one derived from its user name again.</summary>
        public void SetProfileName(string account, string name)
        {
            if (string.IsNullOrEmpty(account)) return;
            var v = name?.Trim() ?? "";
            Mutate(r =>
            {
                var names = Section(Section(r, "profiles"), "names");
                if (v.Length == 0) names.Remove(account); else names[account] = v;
            });
            Changed();
        }

        /// <summary>
        /// A library account's server-side preferences as Navi last knew them ([Values]) and the local edits the server has
        /// not confirmed yet ([Pending]; Android's Config.ProfilePreferences, kept together so a restart retries an offline
        /// change). A value: Equals compares both maps.
        /// </summary>
        public sealed class ProfilePreferences : IEquatable<ProfilePreferences>
        {
            static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

            public IReadOnlyDictionary<string, string> Values { get; }
            public IReadOnlyDictionary<string, string> Pending { get; }

            public ProfilePreferences(IReadOnlyDictionary<string, string> values = null, IReadOnlyDictionary<string, string> pending = null)
            {
                Values = values ?? None;
                Pending = pending ?? None;
            }

            /// <summary>
            /// After a sync that sent [sent] and got [remote]: the edits made meanwhile (pending values that differ from what
            /// was sent) stay pending and win over the server's answer.
            /// </summary>
            public ProfilePreferences Confirmed(IReadOnlyDictionary<string, string> sent, IReadOnlyDictionary<string, string> remote)
            {
                var unconfirmed = Pending.Where(kv => !(sent.TryGetValue(kv.Key, out var s) && s == kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
                var values = new Dictionary<string, string>();
                foreach (var kv in Values) values[kv.Key] = kv.Value;
                foreach (var kv in remote) values[kv.Key] = kv.Value;
                foreach (var kv in unconfirmed) values[kv.Key] = kv.Value;
                return new ProfilePreferences(values, unconfirmed);
            }

            static bool Same(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
                a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

            public bool Equals(ProfilePreferences o) => o != null && Same(Values, o.Values) && Same(Pending, o.Pending);
            public override bool Equals(object obj) => Equals(obj as ProfilePreferences);
            public override int GetHashCode() => Values.Count * 31 + Pending.Count;
        }

        /// <summary>
        /// The cache of [key]'s server preferences (`profiles.serverPreferences.&lt;key&gt;`: values and pending, strings
        /// only; Android's profilePreferences). [edit] changes it in one step under the config's lock; a changed result is
        /// written shortly after and announced.
        /// </summary>
        public ProfilePreferences ProfilePreferencesOf(string key, Func<ProfilePreferences, ProfilePreferences> edit = null)
        {
            bool updated = false;
            ProfilePreferences next;
            lock (sync)
            {
                var entry = root.Obj("profiles").Obj("serverPreferences").Obj(key);
                Dictionary<string, string> Read(string name)
                {
                    var d = new Dictionary<string, string>();
                    if (entry.Obj(name) is Dictionary<string, object> o)
                        foreach (var kv in o) if (kv.Value is string s) d[kv.Key] = s;
                    return d;
                }
                var old = new ProfilePreferences(Read("values"), Read("pending"));
                next = edit?.Invoke(old) ?? old;
                if (!next.Equals(old))
                {
                    var json = Json.Write(new Dictionary<string, object>
                    {
                        ["values"] = next.Values.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
                        ["pending"] = next.Pending.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
                    });
                    Mutate(r => Section(Section(r, "profiles"), "serverPreferences")[key] = Json.Parse(json));
                    updated = true;
                }
            }
            if (updated) Changed();
            return next;
        }
    }
}
