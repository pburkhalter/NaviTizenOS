using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// „Profil hinzufügen“ (owner 2026-12-05, Android's content/ProfileAdd.kt, 46dd7b4; the profile picker's tile): two ways
    /// side by side — a code approved in the library's own app (<see cref="IMediaLibrary.BeginAccountLogin"/>: Jellyfin's
    /// Quick Connect) and the phone page's Profile section (account and password, <see cref="IMediaLibrary.SignIn"/>; on
    /// Tizen the page runs in the background service). <see cref="Run"/> is the sheet's one flow while it is open: it asks
    /// for the code, looks every <see cref="PollMs"/> whether it was approved and every <see cref="TickMs"/> whether the
    /// phone page saved something (<c>phoneSaves</c>: <see cref="Api.ApiStore.SetupSaves"/>, counted in the shared secrets
    /// after the save, so the new login is in the same file), then a new account among <see cref="IMediaLibrary.Accounts"/>.
    /// The first account added (or renewed by the code) ends it with <see cref="IListener.Added"/>; <see cref="Cancel"/>
    /// ends it without (Back). A code lives <see cref="LifeMs"/>, then <see cref="State.Expired"/> until <see cref="Renew"/>.
    /// Every listener call goes through [post] (the UI thread).
    /// </summary>
    public sealed class ProfileAdd
    {
        /// <summary>The code way's states; <see cref="None"/>: the library has no code way (the phone only).</summary>
        public enum State { Requesting, Waiting, Expired, Unavailable, Failed, None }

        public interface IListener
        {
            /// <summary>The code way's [state] with its [code] (null: none to show) and its words ([text]: the hint or why not).</summary>
            void State(State state, string code, string text);

            /// <summary>[accountId] was added (or its login renewed): the picker shows and focuses it.</summary>
            void Added(string accountId);
        }

        public const long TickMs = 500;
        public const long PollMs = 2000;
        /// <summary>A code's life on the TV (the setup flow's too); Jellyfin keeps one for 10 minutes.</summary>
        public const long LifeMs = 5 * 60_000L;

        readonly IMediaLibrary lib;
        readonly IListener listener;
        readonly Action<Action> post;
        readonly Func<long> phoneSaves;
        readonly Func<long, Task> sleep;
        readonly Func<long> clock;
        volatile bool cancelled, again;

        public ProfileAdd(IMediaLibrary lib, IListener listener, Action<Action> post, Func<long> phoneSaves,
            Func<long, Task> sleep = null, Func<long> clock = null)
        {
            this.lib = lib;
            this.listener = listener;
            this.post = post;
            this.phoneSaves = phoneSaves;
            this.sleep = sleep ?? (ms => Task.Delay(TimeSpan.FromMilliseconds(ms)));
            this.clock = clock ?? (() => DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond);
        }

        /// <summary>The sheet closed: the flow ends at its next look (a poll under way is dropped).</summary>
        public void Cancel() => cancelled = true;

        public bool Cancelled => cancelled;

        /// <summary>A new code (after <see cref="State.Expired"/> or <see cref="State.Failed"/>).</summary>
        public void Renew() => again = true;

        /// <summary>The flow (a worker; it awaits between its looks and holds no thread).</summary>
        public async Task Run()
        {
            var before = await Ids().ConfigureAwait(false) ?? new HashSet<string>();
            long seen = Saves();
            var login = await Begin().ConfigureAwait(false);
            long until = clock() + LifeMs, nextPoll = clock() + PollMs;
            while (!cancelled)
            {
                await sleep(TickMs).ConfigureAwait(false);
                if (cancelled) return;
                long saves = Saves();
                if (saves != seen)
                {
                    seen = saves;
                    var added = (await Ids().ConfigureAwait(false))?.FirstOrDefault(id => !before.Contains(id));
                    if (added != null) { Done(added); return; }
                }
                if (again)
                {
                    again = false;
                    login = await Begin().ConfigureAwait(false);
                    until = clock() + LifeMs;
                    nextPoll = clock() + PollMs;
                    continue;
                }
                var l = login;
                if (l == null) continue;
                if (clock() >= until) { login = null; Expire(); continue; }
                if (clock() < nextPoll) continue;
                nextPoll = clock() + PollMs;
                LibraryAccount account;
                try { account = await l.Poll().ConfigureAwait(false); }
                catch (AccountLogin.Expired) { login = null; Expire(); continue; }
                catch (Exception e)
                {
                    // A look that failed (the Wi-Fi a moment away): the next one tries again until the code's time is over.
                    PluginRegistry.Log("profile add: poll " + PluginRegistry.Scrub(e.GetBaseException().Message));
                    account = null;
                }
                if (account != null && !cancelled) { Done(account.Id); return; }
            }
        }

        async Task<AccountLogin> Begin()
        {
            Say(State.Requesting, null, T("profiles.add.requesting"));
            try
            {
                var l = await lib.BeginAccountLogin().ConfigureAwait(false);
                if (l == null) Say(State.None, null, T("profiles.add.phone_only"));
                else Say(State.Waiting, l.Code, l.Hint);
                return l;
            }
            catch (AccountLogin.Unavailable e)
            {
                Say(State.Unavailable, null, string.IsNullOrEmpty(e.Message) ? T("profiles.add.phone_only") : e.Message);
                return null;
            }
            catch (Exception e)
            {
                PluginRegistry.Log("profile add: begin " + PluginRegistry.Scrub(e.GetBaseException().Message));
                Say(State.Failed, null, Errors.Text(e));
                return null;
            }
        }

        void Expire() => Say(State.Expired, null, T("profiles.add.expired"));

        long Saves()
        {
            try { return phoneSaves(); } catch (Exception) { return 0; }
        }

        async Task<HashSet<string>> Ids()
        {
            try { return new HashSet<string>((await lib.Accounts().ConfigureAwait(false)).Select(a => a.Id)); }
            catch (Exception) { return null; }
        }

        void Say(State state, string code, string text)
        {
            if (cancelled) return;
            post(() => { if (!cancelled) listener.State(state, code, text); });
        }

        void Done(string id)
        {
            if (cancelled) return;
            post(() => { if (!cancelled) listener.Added(id); });
        }
    }
}
