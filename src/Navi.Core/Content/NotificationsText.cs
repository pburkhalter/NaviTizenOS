using System;
using System.Linq;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// The bell's words (UI language; Android's content/NotificationsText.kt, 1f2ae65), shared by the designs' lists and the
    /// API (a voice assistant says them): „Sternenpfad ist verfügbar.“, „Film · angefragt von dir · vor 12 Min.“, „Home
    /// Assistant nicht erreichbar“, „Zuhause · seit 19:52“. The times are <see cref="Clock"/>'s.
    /// </summary>
    public static class NotifyText
    {
        /// <summary>„Sternenpfad ist verfügbar.“, „Hochland · Staffel 2 ist verfügbar.“</summary>
        public static string Title(NotifyEntry e)
        {
            if (e.Kind != MediaKind.Series || e.Seasons.Count == 0) return T("notify.available", e.Title);
            if (e.Seasons.Count == 1) return T("notify.available_season", e.Title, e.Seasons[0]);
            return T("notify.available_seasons", e.Title, string.Join(", ", e.Seasons));
        }

        /// <summary>„Film · angefragt von dir · vor 12 Min.“ ([names]: a library account's Navi profile name, else null).</summary>
        public static string Line(NotifyEntry e, Func<string, string> names, long? now = null) =>
            T(e.Kind == MediaKind.Series ? "notify.kind.series" : "notify.kind.movie") + " · " + By(e, names) + " · " + Ago(e.At, now ?? Clock.NowMs);

        /// <summary>Who asked: „angefragt von dir“, else the Navi profile's name for that account, else the request service's.</summary>
        public static string By(NotifyEntry e, Func<string, string> names)
        {
            if (e.Mine) return T("notify.by_you");
            var n = names?.Invoke(e.RequesterAccount);
            return T("notify.by", !string.IsNullOrWhiteSpace(n) ? n : !string.IsNullOrWhiteSpace(e.RequestedBy) ? e.RequestedBy : T("notify.by_someone"));
        }

        /// <summary>„gerade eben“, „vor 12 Min.“, „vor 2 Std.“, then the days („gestern“, „vor 3 Tagen“).</summary>
        public static string Ago(long at, long now)
        {
            long min = (now - at) / 60_000L;
            if (min < 1) return T("notify.time.now");
            if (min < 60) return T("notify.time.minutes", min);
            if (min < 24 * 60 && SameDay(at, now)) return T("notify.time.hours", min / 60);
            return TimeText.Ago(at, now);
        }

        /// <summary>„Home Assistant nicht erreichbar“, „Mediathek nicht erreichbar“, „Spotify-Anmeldung abgelaufen“.</summary>
        public static string Title(ServiceProblem p)
        {
            switch (p.Kind)
            {
                case ProblemKind.Login: return T("notify.problem.login", p.Service);
                // Tizen has no remote access of its own (no Tailscale): never made here, worded like Android's anyway.
                case ProblemKind.Disconnected: return T("notify.problem.unreachable", p.Service);
                default: return p.Library ? T("notify.problem.library") : T("notify.problem.unreachable", p.Service);
            }
        }

        /// <summary>„Zuhause · seit 19:52“ (today), „· seit gestern“, „· seit 3 Tagen“.</summary>
        public static string Line(ServiceProblem p, long? now = null)
        {
            int days = (int)((StartOfDay(now ?? Clock.NowMs) - StartOfDay(p.Since)).TotalDays);
            var since = days <= 0 ? T("notify.since", TimeText.Clock(p.Since)) : days == 1 ? T("notify.since_yesterday") : T("notify.since_days", days);
            return p.Area.Length == 0 ? since : p.Area + " · " + since;
        }

        /// <summary>The row's one action: „Einrichten ›“ for a login, else „Erneut versuchen“.</summary>
        public static string Action(ServiceProblem p) =>
            p.Kind == ProblemKind.Login && p.SetupRoute != null ? T("notify.action.setup") : T("notify.action.retry");

        static DateTime StartOfDay(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().Date;

        static bool SameDay(long a, long b) => StartOfDay(a) == StartOfDay(b);
    }
}
