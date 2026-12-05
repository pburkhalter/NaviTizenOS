using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core.Net;

namespace Navi.Core.Content
{
    /// <summary>
    /// Profiles (owner 2026-11-29, I1; Android's content/Profiles.kt): each person their own account on the media library,
    /// signed in on this TV (the library keeps one login per account: <see cref="IMediaLibrary.Accounts"/>). Navi adds a
    /// name per profile (<see cref="DisplayName"/>: Jellyfin users have only a user name; owner 2026-11-29, Android d7b94b3,
    /// kept on the library's server with <see cref="ProfilePreferences"/>, Android 96f3733), a local PIN per profile (set on the phone page; secret <c>profiles.pins</c>: {account: SHA-256 of "&lt;account&gt;:&lt;pin&gt;"}),
    /// the guest (<c>profiles.guest</c>, shown as „Gast“) and whether to ask at a cold start (<c>profiles.ask</c>; a Samsung
    /// TV ends its apps at standby, so after standby is a cold start too). Switching drops every cached answer of the library
    /// (<see cref="MediaRepo.AccountChanged"/>); Spotify, Zuhause and the consoles stay shared. Shared by the UI app and the
    /// background service (the phone page, the API); the library's calls run on <see cref="Bg.Io"/>, callbacks on the main
    /// thread.
    /// </summary>
    public static class Profiles
    {
        /// <summary>A profile: its account, whether it has a PIN, whether it is the guest, and its [Name] in Navi.</summary>
        public sealed class Profile
        {
            public LibraryAccount Account { get; }
            public bool Pin { get; }
            public bool Guest { get; }
            /// <summary>Its name in Navi (<see cref="DisplayName"/>; without one given: <see cref="Derive"/>d from the user name).</summary>
            public string Name { get; }
            public string Id => Account.Id;
            /// <summary>The first word of <see cref="Name"/> (Start's greeting).</summary>
            public string FirstName => Spaces.Split(Name.Trim())[0];

            public Profile(LibraryAccount account, bool pin, bool guest, string name = null)
            { Account = account; Pin = pin; Guest = guest; Name = name ?? Derive(account.Name); }
        }

        const string PinsSecret = "profiles.pins";
        public static readonly Regex Pin = new Regex("^[0-9]{4}$", RegexOptions.CultureInvariant);
        /// <summary>Java's \s (ASCII white space), as Android splits.</summary>
        static readonly Regex Separators = new Regex("[._\\- \\t\\n\\x0B\\f\\r]+", RegexOptions.CultureInvariant);
        static readonly Regex Spaces = new Regex("[ \\t\\n\\x0B\\f\\r]+", RegexOptions.CultureInvariant);
        /// <summary>A name's longest length (the phone page's field).</summary>
        public const int NameMax = 40;

        static volatile IReadOnlyList<Profile> known = new Profile[0];

        /// <summary>The profiles last read (the header's initial; the cold start's question); empty until asked once.</summary>
        public static IReadOnlyList<Profile> Known => known;

        /// <summary>„Wer sieht gerade fern?“ is due (a cold start); the UI asks when Start is in front.</summary>
        public static volatile bool AskDue = true;

        /// <summary>
        /// The profiles, the guest last (null: the library did not answer). [cb] on the main thread. [fresh]: the secrets are
        /// read from disk first (the other process signed an account in: its login is saved before its name, so a config
        /// change seen means the login is on disk, even if this process's watch has not looked yet).
        /// </summary>
        public static void List(Action<IReadOnlyList<Profile>> cb, bool fresh = false) => Bg.Io.StartNew(async () =>
        {
            if (fresh) { try { PluginRegistry.SecretStore?.Refresh(); } catch (Exception) { } }
            IReadOnlyList<Profile> r;
            try { r = await Read().ConfigureAwait(false); }
            catch (Exception e) { PluginRegistry.Log("profiles: " + e.GetBaseException().Message); r = null; }
            Bg.Post(() => cb(r));
        });

        /// <summary><see cref="List"/>, waited for (a worker: the API, the phone page).</summary>
        public static async Task<IReadOnlyList<Profile>> Read()
        {
            var lib = MediaRepo.Library();
            if (lib == null) return known = new Profile[0];
            var pins = PinsMap();
            var guest = PluginRegistry.Config?.ProfilesGuest ?? "";
            var all = (await lib.Accounts().ConfigureAwait(false)).Select(a =>
            {
                ProfilePreferences.Sync(a.Id);
                return new Profile(a, pins.ContainsKey(a.Id), a.Id == guest, DisplayName(a));
            }).ToList();
            return known = all.Where(p => !p.Guest).Concat(all.Where(p => p.Guest)).ToList();
        }

        /// <summary>
        /// [a]'s name in Navi: the one kept on the library's server (<see cref="ProfilePreferences"/>), else the one given on
        /// this TV before (config <c>profiles.names</c>), else <see cref="Derive"/>d from its user name. Any thread.
        /// </summary>
        public static string DisplayName(LibraryAccount a)
        {
            var cfg = PluginRegistry.Config;
            var given = (cfg == null ? null : ProfilePreferences.Name(cfg, ProfilePreferences.AccountOf(a.Id))) ?? cfg?.ProfileName(a.Id);
            given = given?.Trim();
            if (given != null && given.Length > NameMax) given = given.Substring(0, NameMax);
            return !string.IsNullOrEmpty(given) && !given.Any(char.IsControl) ? given : Derive(a.Name);
        }

        /// <summary>
        /// A user name as a person's name: „anna.keller“ → „Anna Keller“ (split at . _ - and spaces, each part
        /// capitalised); a name without them stays as it is („Anna“, „anna“).
        /// </summary>
        public static string Derive(string user)
        {
            var u = (user ?? "").Trim();
            var parts = Separators.Split(u).Where(p => p.Length > 0).ToList();
            if (parts.Count == 0 || !Separators.IsMatch(u)) return u;
            return string.Join(" ", parts.Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));
        }

        /// <summary>
        /// Sets [id]'s name (blank: the derived one again), on the library's server when it keeps them (else in this TV's
        /// config). The pages that show it follow the config's change (Start's greeting, the header's initial). Any thread.
        /// </summary>
        public static void Rename(string id, string name)
        {
            var given = name?.Trim();
            if (string.IsNullOrEmpty(given)) given = null;
            known = known.Select(p => p.Id == id ? new Profile(p.Account, p.Pin, p.Guest, given ?? Derive(p.Account.Name)) : p).ToList();
            ProfilePreferences.Rename(id, given);
        }

        /// <summary>The active profile (its name for the greeting) when the profiles were read; null without one. Cheap.</summary>
        public static Profile ActiveProfile()
        {
            var a = Active();
            return a == null ? null : RefreshNames().FirstOrDefault(p => p.Id == a);
        }

        /// <summary>
        /// <see cref="Known"/> with the names the config has now (<c>profiles.names</c> and the server's names also change in
        /// the other process and over the API's config patch); the list itself is kept when nothing changed. Cheap (a few
        /// profiles), any thread.
        /// </summary>
        public static IReadOnlyList<Profile> RefreshNames()
        {
            var now = known;
            if (now.All(p => p.Name == DisplayName(p.Account))) return now;
            return known = now.Select(p => new Profile(p.Account, p.Pin, p.Guest, DisplayName(p.Account))).ToList();
        }

        /// <summary>The account playing now (the library's active one), or null. Cheap.</summary>
        public static string Active() => MediaRepo.Library()?.Account;

        /// <summary>Makes [id] the active profile; [cb] true when it is (every page then asks anew). Main thread.</summary>
        public static void Use(string id, Action<bool> cb)
        {
            var lib = MediaRepo.Library();
            if (lib == null) { cb(false); return; }
            if (lib.Account == id) { ProfilePreferences.Sync(); cb(true); return; }
            Bg.Io.StartNew(async () =>
            {
                bool ok;
                try { ok = await lib.SwitchAccount(id).ConfigureAwait(false); }
                catch (Exception e) { PluginRegistry.Log("profiles: switch " + e.GetBaseException().Message); ok = false; }
                Bg.Post(() =>
                {
                    if (ok) { MediaRepo.AccountChanged(); ProfilePreferences.Sync(); }
                    cb(ok);
                });
            });
        }

        /// <summary>[pin] opens [id]'s profile (a profile without a PIN: any).</summary>
        public static bool PinOk(string id, string pin)
        {
            var want = PinsMap().Str(id ?? "");
            return want.Length == 0 || want == Hash(id, pin ?? "");
        }

        public static bool HasPin(string id) => PinsMap().ContainsKey(id ?? "");

        /// <summary>Sets [id]'s PIN (four digits) or removes it (null or empty). False for anything but four digits.</summary>
        public static bool SetPin(string id, string pin)
        {
            var store = PluginRegistry.SecretStore;
            if (store == null) return false;
            if (!string.IsNullOrEmpty(pin) && !Pin.IsMatch(pin)) return false;
            store.Update(PinsSecret, raw =>
            {
                var p = Parse(raw);
                if (string.IsNullOrEmpty(pin)) p.Remove(id ?? ""); else p[id ?? ""] = Hash(id, pin);
                return p.Count == 0 ? null : Json.Write(p);
            });
            return true;
        }

        static Dictionary<string, object> PinsMap() => Parse(PluginRegistry.SecretStore?.Get(PinsSecret) ?? "");

        static Dictionary<string, object> Parse(string raw)
        {
            try { return (string.IsNullOrEmpty(raw) ? null : Json.Parse(raw) as Dictionary<string, object>) ?? new Dictionary<string, object>(); }
            catch (FormatException) { return new Dictionary<string, object>(); }
        }

        static string Hash(string id, string pin) => Tls.Sha256Hex(Encoding.UTF8.GetBytes((id ?? "") + ":" + pin));
    }
}
