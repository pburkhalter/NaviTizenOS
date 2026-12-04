using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Navi.Core.Net;

namespace Navi.Core.Content
{
    /// <summary>
    /// Navi's portable settings of a profile (Android's content/ProfilePreferences.kt, 96f3733): its name in Navi and the
    /// overviews' looks (Filme/Serien: view and size), kept on the library's server for the account
    /// (<see cref="ILibraryProfilePreferences"/>: Jellyfin's display preferences, client "navi"), so every Navi of the
    /// household shows the same. Local edits take effect at once and stay pending (config
    /// <c>profiles.serverPreferences.&lt;key&gt;</c>, <see cref="Config.ProfilePreferencesOf"/>) until the server confirmed
    /// them; a sync that fails is tried again at the next one (a profile read, a switch, the phone page). Without such a
    /// library (none, the demo) the names stay in this TV's config (<c>profiles.names</c>) and the looks in
    /// <c>watch.views</c>. Any thread; the server's calls run on <see cref="Bg.Io"/>, one at a time per account.
    /// </summary>
    public static class ProfilePreferences
    {
        static readonly object sync = new object();
        static readonly HashSet<string> running = new HashSet<string>();
        /// <summary>Accounts asked for again while their sync ran: whether the next one seeds the looks.</summary>
        static readonly Dictionary<string, bool> queued = new Dictionary<string, bool>();

        /// <summary>The library's settings of one account on one server; [Key] names its cache (a digest: no address in the config's keys).</summary>
        public sealed class Account
        {
            public ILibraryProfilePreferences Plugin { get; }
            public string Server { get; }
            public string Id { get; }
            public string Key { get; }

            public Account(ILibraryProfilePreferences plugin, string server, string id)
            {
                Plugin = plugin; Server = server; Id = id;
                Key = Tls.Sha256Hex(Encoding.UTF8.GetBytes(server + "\n" + id));
            }
        }

        /// <summary>[id]'s account (null: the active one) on the library in use, when that library keeps preferences; else null. Cheap.</summary>
        public static Account AccountOf(string id = null)
        {
            var library = MediaRepo.Library();
            if (!(library is ILibraryProfilePreferences plugin)) return null;
            var server = plugin.PreferencesServer;
            if (server == null) return null;
            var account = id ?? library.Account;
            return account == null ? null : new Account(plugin, server, account);
        }

        /// <summary>Reads [id]'s preferences from the server (null: the active account's, with the looks seeded), in the background.</summary>
        public static void Sync(string id = null)
        {
            var cfg = PluginRegistry.Config;
            var account = AccountOf(id);
            if (cfg == null || account == null) return;
            Enqueue(cfg, account, includeViews: id == null || account.Id == MediaRepo.Library()?.Account);
        }

        /// <summary>The name the server keeps for [account] (as last read or set here); null when none or no such account.</summary>
        public static string Name(Config cfg, Account account) =>
            account != null && cfg.ProfilePreferencesOf(account.Key).Values.TryGetValue(LibraryProfilePreferences.Name, out var v) ? v : null;

        /// <summary>Sets [id]'s name (null: the derived one again): on the server when the library keeps it, else in this TV's config.</summary>
        public static void Rename(string id, string name)
        {
            var cfg = PluginRegistry.Config;
            if (cfg == null) return;
            var account = AccountOf(id);
            if (account == null) cfg.SetProfileName(id, name);
            else Update(cfg, account, new Dictionary<string, string> { [LibraryProfilePreferences.Name] = name ?? "" },
                includeViews: id == MediaRepo.Library()?.Account);
        }

        /// <summary>
        /// The look of the overview [kind] ("movies", "series"): this TV's (<see cref="Config.LibraryView"/>: it still owns
        /// the sort and the filters) with the profile's view and size from the server; null when neither knows one.
        /// </summary>
        public static Dictionary<string, object> View(Config cfg, Account account, string kind)
        {
            var local = cfg.LibraryView(kind);
            if (account == null) return local;
            var values = cfg.ProfilePreferencesOf(account.Key).Values;
            values.TryGetValue(kind + ".view", out var style);
            values.TryGetValue(kind + ".size", out var size);
            if (style == null && size == null) return local;
            var v = local ?? new Dictionary<string, object>();
            if (style != null) v["view"] = style;
            if (size != null) v["size"] = size;
            return v;
        }

        /// <summary>
        /// Keeps [view] as [kind]'s look: its view and size [changed] go to the profile on the server, the rest (sort, filters)
        /// stays on this TV; without such a library all of it stays on this TV.
        /// </summary>
        public static void SaveView(Config cfg, Account account, string kind, Dictionary<string, object> view, ICollection<string> changed)
        {
            if (account == null) { cfg.SetLibraryView(kind, view); return; }
            var previous = cfg.LibraryView(kind);
            var local = new Dictionary<string, object>(view);
            foreach (var field in new[] { "view", "size" })
            {
                local.Remove(field);
                if (previous != null && previous.TryGetValue(field, out var old) && old != null) local[field] = old;
            }
            cfg.SetLibraryView(kind, local);
            var changes = changed.Where(f => view.TryGetValue(f, out var x) && x is string)
                .ToDictionary(f => kind + "." + f, f => (string)view[f]);
            Update(cfg, account, changes, includeViews: true);
        }

        /// <summary>Makes [style] the active profile's view of the overview [kind] (the API's navigate with a view).</summary>
        public static void SelectView(string kind, string style)
        {
            var cfg = PluginRegistry.Config;
            if (cfg == null) return;
            var account = AccountOf();
            var view = View(cfg, account, kind) ?? new Dictionary<string, object>();
            if (view.TryGetValue("view", out var v) && v as string == style) return;
            view["view"] = style;
            SaveView(cfg, account, kind, view, new[] { "view" });
        }

        static void Update(Config cfg, Account account, IReadOnlyDictionary<string, string> changes, bool includeViews)
        {
            if (changes.Count == 0) return;
            cfg.ProfilePreferencesOf(account.Key, old =>
            {
                var values = old.Values.ToDictionary(kv => kv.Key, kv => kv.Value);
                var pending = old.Pending.ToDictionary(kv => kv.Key, kv => kv.Value);
                foreach (var kv in changes) { values[kv.Key] = kv.Value; pending[kv.Key] = kv.Value; }
                return new Config.ProfilePreferences(values, pending);
            });
            Enqueue(cfg, account, includeViews);
        }

        /// <summary>
        /// One sync per account at a time; a request while one runs makes it run once more (seeding the looks when either
        /// asked for that). The server gets the pending values; what it does not have yet is filled from this TV's name and
        /// (when [includeViews]) the looks this TV kept before.
        /// </summary>
        static void Enqueue(Config cfg, Account account, bool includeViews)
        {
            lock (sync)
            {
                queued[account.Key] = (queued.TryGetValue(account.Key, out var q) && q) || includeViews;
                if (!running.Add(account.Key)) return;
            }
            Bg.Io.StartNew(async () =>
            {
                while (true)
                {
                    bool seedViews;
                    lock (sync)
                    {
                        seedViews = queued.TryGetValue(account.Key, out var q) && q;
                        queued.Remove(account.Key);
                    }
                    try
                    {
                        var sent = cfg.ProfilePreferencesOf(account.Key).Pending;
                        var defaults = new Dictionary<string, string>();
                        var name = cfg.ProfileName(account.Id);
                        if (name != null) defaults[LibraryProfilePreferences.Name] = name;
                        if (seedViews)
                            foreach (var kind in new[] { "movies", "series" })
                            {
                                var legacy = cfg.LibraryView(kind);
                                if (legacy == null) continue;
                                foreach (var field in new[] { "view", "size" })
                                    if (legacy.TryGetValue(field, out var v) && v is string s) defaults[kind + "." + field] = s;
                            }
                        var remote = await account.Plugin.SyncPreferences(account.Server, account.Id, defaults, sent).ConfigureAwait(false);
                        cfg.ProfilePreferencesOf(account.Key, p => p.Confirmed(sent, remote));
                    }
                    catch (Exception e) { PluginRegistry.Log("profile preferences: the sync will be tried again (" + e.GetType().Name + ")"); }
                    lock (sync)
                    {
                        if (!queued.ContainsKey(account.Key)) { running.Remove(account.Key); return; }
                    }
                }
            });
        }
    }
}
