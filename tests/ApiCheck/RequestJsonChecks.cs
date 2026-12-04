using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using static Check;

/// <summary>H2's requests for the API: Android's RequestJsonTest and ApiArgsTest.requestTitles, case by case.</summary>
static class RequestJsonChecks
{
    static void Run()
    {
        ARequestNamesItsTitleStateAndDownload();
        RequestTitles();
    }

    static void ARequestNamesItsTitleStateAndDownload()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        var t = new RequestTitle(MediaKind.Series, 1399, "Nordstern", 2023, status: Availability.Processing, progress: 0.624f);
        var o = (Dictionary<string, object>)Json.Parse(Json.Write(RequestJson.Mine(new RequestsRepo.Mine(
            new[] { new MediaRequest(7, t, new[] { 2 }, requestedAt: 1_790_000_000_000L, state: RequestState.Approved, progress: 0.624f, minutesLeft: 14) },
            new[] { new MediaIssue(3, new RequestTitle(MediaKind.Movie, 603, "Matrix", libraryId: "m1", status: Availability.Available),
                IssueKind.Subtitles, createdAt: 1_790_000_000_000L) }), zone)));
        var r = o.Arr("requests").Objects()[0];
        Eq("series", r.Obj("title").Str("kind"), "request json: kind");
        Eq(1399L, r.Obj("title").Long("tmdbId"), "request json: tmdbId");
        Eq("processing", r.Obj("title").Str("status"), "request json: status");
        True(r.Obj("title").ContainsKey("itemId") && r.Obj("title")["itemId"] == null, "request json: no library item");
        Eq("[2]", Json.Write(r["seasons"]), "request json: seasons");
        Eq("approved", r.Str("state"), "request json: state");
        True(r.Bool("running"), "request json: running");
        Eq(62L, r.Long("progressPercent"), "request json: percent");
        Eq(14L, r.Long("minutesLeft"), "request json: minutes left");
        Eq("2026-09-21T16:13:20+02:00", r.Str("requestedAt"), "request json: the TV's zone");
        True(r.ContainsKey("availableAt") && r["availableAt"] == null, "request json: not available yet");
        var i = o.Arr("issues").Objects()[0];
        Eq("subtitles", i.Str("kind"), "issue json: kind");
        Eq("m1", i.Obj("title").Str("itemId"), "issue json: the library's item");
        True(i.ContainsKey("season") && i["season"] == null, "issue json: the whole title");
        True(i.Bool("open"), "issue json: open");
        True(!Json.Write(o).Contains("http"), "request json: no pictures");
    }

    static void Refused(string hint, Action block)
    {
        try { block(); Fail("request args: accepted, expected a 400 about '" + hint + "'"); }
        catch (ApiError e)
        {
            Eq(400, e.Status, "request args: refusal status for '" + hint + "'");
            True(e.Message.Contains(hint), "request args: '" + e.Message + "' should mention '" + hint + "'");
        }
    }

    static void RequestTitles()
    {
        var q = ApiArgs.Request(O("{\"query\":\" Dune \",\"kind\":\"movie\"}"));
        Eq("Dune", q.Query, "request args: the query trimmed");
        Eq(MediaKind.Movie, q.Kind, "request args: kind");
        Eq(null, q.Seasons, "request args: no seasons");
        True(!q.Is4k, "request args: not 4K");
        var s = ApiArgs.Request(O("{\"tmdbId\":1399,\"kind\":\"series\",\"seasons\":[3,\"2\",3],\"is4k\":\"true\"}"));
        Eq(1399, s.TmdbId, "request args: tmdbId");
        Eq("2,3", string.Join(",", s.Seasons), "request args: seasons once each, sorted");
        True(s.Is4k, "request args: 4K as text");
        Refused("query or tmdbId", () => ApiArgs.Request(O("{}")));
        Refused("query or tmdbId", () => ApiArgs.Request(O("{\"query\":\"x\",\"tmdbId\":1,\"kind\":\"movie\"}")));
        Refused("needs kind", () => ApiArgs.Request(O("{\"tmdbId\":5}")));
        Refused("tmdbId", () => ApiArgs.Request(O("{\"tmdbId\":-5,\"kind\":\"movie\"}")));
        Refused("only for a series", () => ApiArgs.Request(O("{\"tmdbId\":5,\"kind\":\"movie\",\"seasons\":[1]}")));
        Refused("seasons", () => ApiArgs.Request(O("{\"tmdbId\":5,\"kind\":\"series\",\"seasons\":[0]}")));
        Refused("seasons", () => ApiArgs.Request(O("{\"tmdbId\":5,\"kind\":\"series\",\"seasons\":[]}")));
        Refused("unknown argument", () => ApiArgs.Request(O("{\"query\":\"x\",\"season\":1}")));
    }
}
