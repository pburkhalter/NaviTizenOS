using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;

namespace Navi.Core.Api
{
    /// <summary>
    /// The bell's answer (docs/api.md → Notifications; Android's api/NotifyJson.kt, 1f2ae65): the profile, what the dot
    /// counts, the filter the TV shows, the problems (first: they are current) and every requested title now in the
    /// library, the newest first; each with its <c>text</c> in the TV's UI language (a voice assistant says it).
    /// </summary>
    public static class NotifyJson
    {
        public static Dictionary<string, object> Of(Notifications.Snapshot s, Func<string, string> names, TimeZoneInfo zone = null) =>
            new Dictionary<string, object>
            {
                ["profile"] = s.Profile,
                ["unread"] = s.Unread,
                ["filter"] = s.Filter.Id(),
                ["seesAll"] = s.SeesAll,
                ["problems"] = s.Problems.Select(p => (object)Problem(p, zone)).ToList(),
                ["available"] = s.All.Select(e => (object)Entry(e, names, zone)).ToList(),
            };

        public static Dictionary<string, object> Problem(ServiceProblem p, TimeZoneInfo zone = null) => new Dictionary<string, object>
        {
            ["id"] = p.Id,
            ["kind"] = p.Kind.Id(),
            ["service"] = p.Service,
            ["area"] = p.Area,
            ["text"] = NotifyText.Title(p),
            ["since"] = LibraryJson.Date(p.Since, zone),
            ["action"] = p.Kind == ProblemKind.Login && p.SetupRoute != null ? "setup" : "retry",
        };

        public static Dictionary<string, object> Entry(NotifyEntry e, Func<string, string> names, TimeZoneInfo zone = null)
        {
            string by = null;
            if (!e.Mine)
            {
                var n = names?.Invoke(e.RequesterAccount);
                by = !string.IsNullOrEmpty(n) ? n : e.RequestedBy.Length > 0 ? e.RequestedBy : null;
            }
            return new Dictionary<string, object>
            {
                ["requestId"] = e.RequestId,
                ["kind"] = e.Kind == MediaKind.Series ? "series" : "movie",
                ["tmdbId"] = e.TmdbId,
                ["title"] = e.Title,
                ["seasons"] = e.Seasons.Cast<object>().ToList(),
                ["text"] = NotifyText.Title(e),
                ["itemId"] = e.LibraryId,
                ["requestedBy"] = by,
                ["mine"] = e.Mine,
                ["at"] = LibraryJson.Date(e.At, zone),
                ["read"] = e.Read,
            };
        }
    }
}
