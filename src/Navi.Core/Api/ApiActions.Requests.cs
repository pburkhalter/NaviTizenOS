using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Content;
using static Navi.Core.Strings;

namespace Navi.Core.Api
{
    public sealed partial class ApiActions
    {
        // ---- requests (H2, docs/api.md → Requests; Android's Actions, f542272): through RequestsRepo (the pages' cache, the demo) ----

        /// <summary>A ready request service, else 409 in the UI language.</summary>
        static void ReadyRequests()
        {
            if (!RequestsRepo.Ready()) throw new ApiError(409, T("api.requests.unavailable"));
        }

        /// <summary><c>GET /requests</c>: the active profile's requests and reported problems.</summary>
        public async Task<object> Requests()
        {
            ReadyRequests();
            var m = await RequestsRepo.MineBlocking().ConfigureAwait(false) ?? throw new IOException("The request service did not answer.");
            return RequestJson.Mine(m);
        }

        /// <summary>
        /// <c>POST /requests</c>: asks for a title (by name: the best hit of the request service's search, a title of the name
        /// first); the answer's message is in the TV's UI language (a voice assistant says it). 404 nothing found, 409 the
        /// service said no (it is there already, asked already …).
        /// </summary>
        public async Task<object> RequestMedia(RequestArgs a)
        {
            ReadyRequests();
            RequestTitle title;
            if (a.Query != null)
            {
                var hits = (await RequestsRepo.SearchBlocking(a.Query).ConfigureAwait(false) ?? new RequestTitle[0])
                    .Where(t => a.Kind == null || t.Kind == a.Kind).ToList();
                title = hits.FirstOrDefault(t => string.Equals(t.Title, a.Query, StringComparison.OrdinalIgnoreCase)) ?? hits.FirstOrDefault()
                    ?? throw new ApiError(404, T("api.requests.none", a.Query));
            }
            else
                title = (await RequestsRepo.DetailsBlocking(a.Kind.Value, a.TmdbId).ConfigureAwait(false))?.Title
                    ?? throw new ApiError(404, T("api.requests.unknown"));
            if (title.Status == Availability.Available && !a.Is4k) throw new ApiError(409, T("api.requests.available", title.Title));
            var err = await RequestsRepo.RequestBlocking(title.Kind, title.TmdbId, a.Seasons, a.Is4k).ConfigureAwait(false);
            if (err != null) throw new ApiError(409, err);
            return new Dictionary<string, object> { ["ok"] = true, ["message"] = T("api.requests.done", title.Title), ["title"] = RequestJson.Title(title) };
        }
    }
}
