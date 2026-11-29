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
    /// local PIN per profile (set on the phone page; secret <c>profiles.pins</c>: {account: SHA-256 of "&lt;account&gt;:&lt;pin&gt;"}),
    /// the guest (<c>profiles.guest</c>, shown as „Gast“) and whether to ask at a cold start (<c>profiles.ask</c>; a Samsung
    /// TV ends its apps at standby, so after standby is a cold start too). Switching drops every cached answer of the library
    /// (<see cref="MediaRepo.AccountChanged"/>); Spotify, Zuhause and the consoles stay shared. Shared by the UI app and the
    /// background service (the phone page, the API); the library's calls run on <see cref="Bg.Io"/>, callbacks on the main
    /// thread.
    /// </summary>
    public static class Profiles
    {
        /// <summary>A profile: its account, whether it has a PIN, whether it is the guest.</summary>
        public sealed class Profile
        {
            public LibraryAccount Account { get; }
            public bool Pin { get; }
            public bool Guest { get; }
            public string Id => Account.Id;

            public Profile(LibraryAccount account, bool pin, bool guest) { Account = account; Pin = pin; Guest = guest; }
        }

        const string PinsSecret = "profiles.pins";
        public static readonly Regex Pin = new Regex("^[0-9]{4}$", RegexOptions.CultureInvariant);

        static volatile IReadOnlyList<Profile> known = new Profile[0];

        /// <summary>The profiles last read (the header's initial; the cold start's question); empty until asked once.</summary>
        public static IReadOnlyList<Profile> Known => known;

        /// <summary>„Wer sieht gerade fern?“ is due (a cold start); the UI asks when Start is in front.</summary>
        public static volatile bool AskDue = true;

        /// <summary>The profiles, the guest last (null: the library did not answer). [cb] on the main thread.</summary>
        public static void List(Action<IReadOnlyList<Profile>> cb) => Bg.Io.StartNew(async () =>
        {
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
            var all = (await lib.Accounts().ConfigureAwait(false)).Select(a => new Profile(a, pins.ContainsKey(a.Id), a.Id == guest)).ToList();
            return known = all.Where(p => !p.Guest).Concat(all.Where(p => p.Guest)).ToList();
        }

        /// <summary>The account playing now (the library's active one), or null. Cheap.</summary>
        public static string Active() => MediaRepo.Library()?.Account;

        /// <summary>Makes [id] the active profile; [cb] true when it is (every page then asks anew). Main thread.</summary>
        public static void Use(string id, Action<bool> cb)
        {
            var lib = MediaRepo.Library();
            if (lib == null) { cb(false); return; }
            if (lib.Account == id) { cb(true); return; }
            Bg.Io.StartNew(async () =>
            {
                bool ok;
                try { ok = await lib.SwitchAccount(id).ConfigureAwait(false); }
                catch (Exception e) { PluginRegistry.Log("profiles: switch " + e.GetBaseException().Message); ok = false; }
                Bg.Post(() =>
                {
                    if (ok) MediaRepo.AccountChanged();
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
