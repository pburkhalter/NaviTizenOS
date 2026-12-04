using System;
using System.Collections.Concurrent;

namespace Navi.Core.Api.Setup
{
    /// <summary>
    /// The phone page's sessions (Android's SetupSessions). The TV shows a QR code with a PIN (<see cref="ApiStore.OpenSetup"/>:
    /// Tizen keeps it in the shared secrets, because the UI app opens it and the service checks it); the first visit with the
    /// right PIN starts a 30-minute session (cookie <c>navi_setup</c>, HttpOnly, SameSite=Lax, path <c>/setup</c>), so
    /// logins that leave the page and come back work without typing it again. Five wrong PINs close it. The sessions live in
    /// the service's memory (only the service serves the page).
    /// </summary>
    internal sealed class SetupSessions
    {
        public const string Cookie = "navi_setup";

        readonly ConcurrentDictionary<string, Session> sessions = new ConcurrentDictionary<string, Session>();

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        /// <summary>
        /// One phone's visit. [GuestFormToken]: the guest Wi-Fi forms' synchronizer token. [Flash]: the last save's message,
        /// shown once in its section by the next page (never in the address: a link from elsewhere cannot put words on the
        /// page). [TvAnchor]: the section the TV's QR code pointed at (shown on top while no wizard runs).
        /// </summary>
        public sealed class Session
        {
            public readonly long ExpiresAt;
            public readonly string GuestFormToken;
            public volatile Flash Flash;
            public volatile string TvAnchor = "";

            public Session(long expiresAt, string guestFormToken) { ExpiresAt = expiresAt; GuestFormToken = guestFormToken; }

            public Flash TakeFlash()
            {
                var f = Flash;
                Flash = null;
                return f;
            }
        }

        /// <summary>A save's message for section [At]; [Connected]: the save connected its service (the success view).</summary>
        public sealed class Flash
        {
            public readonly string Text, At;
            public readonly bool Ok, Connected;

            public Flash(string text, bool ok, string at, bool connected = false) { Text = text ?? ""; Ok = ok; At = at ?? ""; Connected = connected; }
        }

        public Session Of(ApiRequest req)
        {
            var c = req.Header("cookie");
            if (c == null) return null;
            foreach (var part in c.Split(';'))
            {
                var p = part.Trim();
                if (!p.StartsWith(Cookie + "=", StringComparison.Ordinal)) continue;
                if (sessions.TryGetValue(p.Substring(Cookie.Length + 1), out var s) && s.ExpiresAt > Now) return s;
            }
            return null;
        }

        /// <summary>Why [given] does not open a session (a text key for the PIN page), null = it does (<see cref="Start"/>).</summary>
        public static string Check(string given)
        {
            switch (ApiStore.CheckSetupPin(given))
            {
                case ApiStore.PinResult.NotOpen: return "not_open";
                case ApiStore.PinResult.Wrong: return "wrong";
                default: return null;
            }
        }

        /// <summary>A new session: the redirect to [location] that sets its cookie ([secure]: the page is served over https).</summary>
        public ApiResponse Start(string location, bool secure, string tvAnchor)
        {
            var now = Now;
            foreach (var kv in sessions) if (kv.Value.ExpiresAt <= now) sessions.TryRemove(kv.Key, out _);
            var id = ApiStore.RandomToken(24);
            sessions[id] = new Session(now + ApiStore.SetupTtlMs, ApiStore.RandomToken(24)) { TvAnchor = tvAnchor ?? "" };
            return ApiResponse.Redirect(location, Cookie + "=" + id + "; Path=/setup; Max-Age=" + ApiStore.SetupTtlMs / 1000 +
                "; HttpOnly; SameSite=Lax" + (secure ? "; Secure" : ""));
        }
    }
}
