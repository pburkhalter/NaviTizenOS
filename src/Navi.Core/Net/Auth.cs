using System;
using System.IO;
using System.Threading.Tasks;

namespace Navi.Core.Net
{
    /// <summary>
    /// The service refused the stored login (HTTP 401, a refused refresh token or session): the person has to sign in
    /// again. The one way plugins say it, so callers can tell it from a network error; <see cref="Http.RequireOk"/> throws
    /// it on 401. The plugin's Status() then reports "needs login" through a <see cref="LoginState"/>.
    /// </summary>
    public class AuthExpired : IOException
    {
        public AuthExpired(string message) : base(message) { }
    }

    /// <summary>
    /// Nothing arrived in time (Java's SocketTimeoutException, which Android's helpers throw): a connect, a read or a
    /// whole exchange ran out of time. A WebSocket read that times out before a message began has consumed nothing.
    /// </summary>
    public class SocketTimeoutException : IOException
    {
        public SocketTimeoutException(string message) : base(message) { }
    }

    /// <summary>
    /// Remembers which login a service refused, for a plugin's Status() (cheap, any thread). A plugin runs its calls
    /// through <see cref="Watch{T}"/> with the login they use (its token): an <see cref="AuthExpired"/> marks that login as
    /// refused, a successful call clears the mark. A new login clears it as well, because <see cref="Refused"/> compares the
    /// login it is given now.
    /// </summary>
    public sealed class LoginState
    {
        volatile string refusedLogin;
        /// <summary>Counts <see cref="Refuse"/> calls: a mark set inside <see cref="Watch{T}"/> (e.g. Refuse("") after deleting a token) is kept.</summary>
        int marks;

        /// <summary>Whether [login] (the stored token now) is the one the service refused.</summary>
        public bool Refused(string login) => refusedLogin == login;

        /// <summary>
        /// Marks [login] as refused. Refuse("") after deleting a refused token: the status says "expired", not "never
        /// signed in", until a new login is stored.
        /// </summary>
        public void Refuse(string login)
        {
            refusedLogin = login;
            System.Threading.Interlocked.Increment(ref marks);
        }

        /// <summary>Runs [block], a call made with [login]; see the class.</summary>
        public async Task<T> Watch<T>(string login, Func<Task<T>> block)
        {
            int before = System.Threading.Volatile.Read(ref marks);
            T r;
            try { r = await block().ConfigureAwait(false); }
            catch (AuthExpired)
            {
                if (System.Threading.Volatile.Read(ref marks) == before) Refuse(login);
                throw;
            }
            Succeeded();
            return r;
        }

        /// <summary>A call went through or a new login was stored: nothing is refused any more.</summary>
        public void Succeeded() { if (refusedLogin != null) refusedLogin = null; }
    }

    /// <summary>
    /// One renewal of an access token at a time, shared by every caller that comes while it runs, its failure too (Android's
    /// core Renewal since 1d24abc): callers that waited do not try again one after another, so an unreachable service
    /// costs parallel calls (Spotify's four shelves, a console's presence and titles) one time limit, not one each.
    /// </summary>
    public sealed class Renewal
    {
        readonly object sync = new object();
        Task<string> running;

        /// <summary>The renewal under way, else [renew] started now (the new access token, or its failure).</summary>
        public Task<string> Run(Func<Task<string>> renew)
        {
            lock (sync)
            {
                if (running != null && !running.IsCompleted) return running;
                try { running = renew(); }
                catch (Exception e) { running = Task.FromException<string>(e); }
                return running;
            }
        }
    }

    /// <summary>
    /// An account plugin's access token (Spotify, PlayStation, Nintendo): its value, its end and the login it came from,
    /// renewed one at a time (<see cref="Renewal"/>). Tizen runs two processes: a login made in the service (phone page,
    /// callback) is a new [login] for the UI process too, so the UI's token of the old account is renewed at once instead
    /// of serving the old library for the rest of its hour.
    /// </summary>
    public sealed class AccessToken
    {
        sealed class Held { public string Value, Login; public long Until; }

        readonly Func<long> clock;
        readonly Renewal renewal = new Renewal();
        volatile Held held;

        public AccessToken(Func<long> clock) { this.clock = clock; }

        /// <summary>The token while it lasts and came from [login]; null otherwise.</summary>
        public string Valid(string login)
        {
            var h = held;
            return h != null && h.Login == login && clock() < h.Until ? h.Value : null;
        }

        /// <summary>A valid token of [login], else [renew]'s (one renewal at a time, shared by its waiters).</summary>
        public Task<string> Get(string login, Func<Task<string>> renew)
        {
            var v = Valid(login);
            return v != null ? Task.FromResult(v) : renewal.Run(renew);
        }

        /// <summary>Keeps [token] of [login] for [expiresInS] less a minute; returns it (callers return this, never the field).</summary>
        public string Take(string token, long expiresInS, string login)
        {
            held = new Held { Value = token, Login = login, Until = clock() + (expiresInS - 60) * 1000 };
            return token;
        }

        /// <summary>The login of the token held, valid or not (null when none): differs from the stored one after a new login.</summary>
        public string HeldLogin => held?.Login;

        /// <summary>Forgets the token (refused before its time: a 401).</summary>
        public void Drop() => held = null;
    }
}
