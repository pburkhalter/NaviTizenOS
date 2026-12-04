using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using static Check;

/// <summary>
/// <c>GET/DELETE /api/v1/notifications</c> and MCP <c>navi_notifications</c> (the bell, owner 2026-12-04; Android's
/// NotifyApiTest, 1f2ae65): their arguments, the tool, and the answer's shape.
/// </summary>
static class NotifyApiChecks
{
    static bool Refused(System.Action block)
    {
        try { block(); return false; }
        catch (ApiError e) { return e.Status == 400; }
    }

    static Dictionary<string, object> J(string s) => Check.O(s);

    static void Run()
    {
        TheArguments();
        TheToolIsOffered();
        TheAnswer();
    }

    static void TheArguments()
    {
        var active = ApiArgs.Notifications(J("{}"));
        True(active.Profile == null && !active.Clear, "notify args: the active profile, no clearing");
        Eq("abc-123_x", ApiArgs.Notifications(J("{\"profile\":\" abc-123_x \"}")).Profile, "notify args: a profile's id, trimmed");
        True(Refused(() => ApiArgs.Notifications(J("{\"profile\":\"../etc\"}"))), "notify args: a path is no profile");
        True(Refused(() => ApiArgs.Notifications(J("{\"profile\":\"" + new string('a', 65) + "\"}"))), "notify args: at most 64 characters");
        // The query takes no action (DELETE clears); MCP's action is list or clear.
        True(Refused(() => ApiArgs.Notifications(J("{\"action\":\"clear\"}"))), "notify args: the query takes no action");
        True(ApiArgs.Notifications(J("{\"action\":\"clear\"}"), mcp: true).Clear, "notify args: MCP clear");
        True(!ApiArgs.Notifications(J("{\"action\":\"list\"}"), mcp: true).Clear, "notify args: MCP list");
        True(Refused(() => ApiArgs.Notifications(J("{\"action\":\"delete\"}"), mcp: true)), "notify args: list or clear only");
        True(Refused(() => ApiArgs.Notifications(J("{\"x\":1}"), mcp: true)), "notify args: unknown keys");
    }

    static void TheToolIsOffered()
    {
        var tool = McpTools.Base(new[] { "start" }, new[] { "general" }).First(t => t.Name == "navi_notifications");
        var props = tool.Schema.Obj("properties");
        True(props.ContainsKey("profile"), "navi_notifications: profile");
        Eq("clear", (string)props.Obj("action").Arr("enum")[1], "navi_notifications: action list or clear");
    }

    static void TheAnswer()
    {
        var f = new NotesFile();
        var p = f.Notes("acc");
        NotifyModel.Merge(p, new MediaRequest[0], 1_790_000_000_000L, false);
        NotifyModel.Merge(p, new[]
        {
            new MediaRequest(42, new RequestTitle(MediaKind.Series, 20000, "Hochland", status: Availability.Available, libraryId: "item1"), new[] { 2 },
                availableAt: 1_790_000_060_000L),
            new MediaRequest(43, new RequestTitle(MediaKind.Movie, 30000, "Nebel", status: Availability.Available), availableAt: 1_790_000_030_000L,
                requestedBy: "Leo", requesterAccount: "leo", mine: false),
        }, 1_790_000_100_000L, false);
        NotifyModel.ApplyProblems(f, new[] { new ServiceProblem("homeassistant", ProblemKind.Unreachable, "Home Assistant", "Zuhause", 0) },
            1_790_000_000_000L);
        // As a client reads it (numbers parsed back).
        var o = (Dictionary<string, object>)Json.Parse(Json.Write(NotifyJson.Of(Navi.Core.Content.Notifications.SnapshotOf(f, "acc"),
            a => a == "leo" ? "Leonie" : null)));
        // Unread: the own title and the problem (other people's titles never count).
        Eq("acc|2|mine|False", o.Str("profile") + "|" + o.Long("unread") + "|" + o.Str("filter") + "|" + o.Bool("seesAll"), "notify answer: the head");
        var problem = (Dictionary<string, object>)((List<object>)o["problems"]).Single();
        Eq("homeassistant|unreachable|retry|Home Assistant unreachable", problem.Str("id") + "|" + problem.Str("kind") + "|" + problem.Str("action") + "|" +
            problem.Str("text"), "notify answer: a problem");
        var titles = ((List<object>)o["available"]).Cast<Dictionary<string, object>>().ToList();
        Eq("42,43", string.Join(",", titles.Select(t => t.Long("requestId"))), "notify answer: every title, the newest first");
        Eq("series|Hochland · Season 2 is available.|item1|True", titles[0].Str("kind") + "|" + titles[0].Str("text") + "|" + titles[0].Str("itemId") + "|" +
            titles[0].Bool("mine"), "notify answer: a title");
        True(titles[0]["requestedBy"] == null, "notify answer: one's own has no name");
        Eq("Leonie", titles[1].Str("requestedBy"), "notify answer: the profile's name for someone else's");
        True(Json.Write(o).Contains("\"at\":\""), "notify answer: dated");
    }
}
