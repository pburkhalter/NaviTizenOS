using System.Collections.Generic;
using System.Linq;
using System.Text;
using Navi.Core;
using Navi.Core.Api;
using static Check;

/// <summary>Android's ApiSwitchTest, case by case: the switches api.rest and api.mcp (docs/api.md → Switching the API off).</summary>
static class ApiSwitchChecks
{
    /// <summary>Every REST route behind the switch, pairing, the tools' REST twins and the config included.</summary>
    static readonly string[] Rest =
    {
        "/api/v1/state", "/api/v1/state/", "/api/v1/pair", "/api/v1/pair/abc", "/api/v1/tools/navi_get_state",
        "/api/v1/tools/navi_tv_channel", "/api/v1/image", "/api/v1/config", "/api/v1/secrets/api", "/api/v1/clients",
        "/api/v1/clients/x", "/api/v1/music", "/api/v1/weather", "/api/v1/player", "/api/v1/unknown", "/api/v2/x",
        "/api/v1/health/", "/api",
    };

    static readonly string[] McpPaths = { "/mcp", "/mcp/" };

    /// <summary>Always served: the health check, the phone setup page, the plugins' login callbacks (and Android's APK route).</summary>
    static readonly string[] Open = { "/api/v1/health", "/setup", "/setup/", "/setup/input", "/setup/music", "/callback/spotify", "/i/1234", "/", "/mcpx", "/apix" };

    static readonly (bool rest, bool mcp)[] States = { (true, true), (true, false), (false, true), (false, false) };

    static void Run()
    {
        Parts();
        RoutesBySwitchState();
        HealthSaysWhatIsOn();
        RestRefusal();
        McpRefusalAnswersEachRequestWithAJsonRpcError();
        McpRefusalWithoutARequestIsAnHttpError();
    }

    static void Parts()
    {
        foreach (var p in Rest) Eq((ApiSwitch.Part?)ApiSwitch.Part.Rest, ApiSwitch.PartOf(p), "part " + p);
        foreach (var p in McpPaths) Eq((ApiSwitch.Part?)ApiSwitch.Part.Mcp, ApiSwitch.PartOf(p), "part " + p);
        foreach (var p in Open) Eq(null, ApiSwitch.PartOf(p), "part " + p);
    }

    /// <summary>Routes × switch states: only the part switched off answers "disabled", the other one stays.</summary>
    static void RoutesBySwitchState()
    {
        foreach (var (r, m) in States)
        {
            foreach (var p in Rest) Eq(r ? null : (ApiSwitch.Part?)ApiSwitch.Part.Rest, ApiSwitch.Off(p, r, m), p + " rest=" + r + " mcp=" + m);
            foreach (var p in McpPaths) Eq(m ? null : (ApiSwitch.Part?)ApiSwitch.Part.Mcp, ApiSwitch.Off(p, r, m), p + " rest=" + r + " mcp=" + m);
            foreach (var p in Open) Eq(null, ApiSwitch.Off(p, r, m), p + " rest=" + r + " mcp=" + m);
        }
    }

    static void HealthSaysWhatIsOn()
    {
        foreach (var (r, m) in States)
        {
            // Through the writer, as a client reads it.
            var h = Check.O(Json.Write(ApiSwitch.Health("1.2.3", "AB:CD", r, m)));
            True(h.Bool("ok"), "health ok");
            Eq(r, h.Bool("rest"), "health rest=" + r);
            Eq(m, h.Bool("mcp"), "health mcp=" + m);
            Eq("1.2.3", h.Str("version"), "health version");
            True(h.Bool("tls"), "health tls");
            Eq("AB:CD", h.Str("tlsSha256"), "health tlsSha256");
            Eq("navi-tizen", h.Str("app"), "health: Tizen names the app");
        }
        True(!(bool)ApiSwitch.Health("1", "", true, true)["tls"], "health without a certificate: tls false");
    }

    static Dictionary<string, object> Body(ApiResponse r) => Check.O(Encoding.UTF8.GetString(r.Body));

    static void RestRefusal()
    {
        var r = ApiSwitch.RestRefusal("aus");
        Eq(403, r.Status, "rest refusal: 403");
        var b = Body(r);
        True(!b.Bool("ok", true), "rest refusal: ok false");
        Eq("aus", b.Str("error"), "rest refusal: the text");
        Eq("disabled", b.Str("code"), "rest refusal: code");
    }

    static void McpRefusalAnswersEachRequestWithAJsonRpcError()
    {
        var one = ApiSwitch.McpRefusal("POST", "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"initialize\",\"params\":{}}", "aus");
        Eq(200, one.Status, "mcp refusal: 200");
        var o = Body(one);
        Eq("2.0", o.Str("jsonrpc"), "mcp refusal: jsonrpc");
        Eq(7L, o.Long("id"), "mcp refusal: its id");
        var e = o.Obj("error");
        Eq((double)ApiSwitch.McpError, e.Num("code"), "mcp refusal: -32003");
        Eq("aus", e.Str("message"), "mcp refusal: the text");
        Eq("disabled", e.Obj("data").Str("code"), "mcp refusal: data.code");

        // A string id comes back as it was.
        Eq("a", Body(ApiSwitch.McpRefusal("POST", "{\"jsonrpc\":\"2.0\",\"id\":\"a\",\"method\":\"tools/list\"}", "x")).Str("id"), "mcp refusal: a string id");

        // A batch: one error per request, none for the notification.
        var batch = ApiSwitch.McpRefusal("POST", "[{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"},\n" +
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"},{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}]", "x");
        Eq(200, batch.Status, "mcp refusal batch: 200");
        var a = (List<object>)Json.Parse(Encoding.UTF8.GetString(batch.Body));
        Eq(2, a.Count, "mcp refusal batch: one per request");
        Eq(1L, a[0].Long("id"), "mcp refusal batch: first id");
        Eq(2L, a[1].Long("id"), "mcp refusal batch: second id");
    }

    static void McpRefusalWithoutARequestIsAnHttpError()
    {
        foreach (var body in new[] { "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", "", "not json", "[]" })
        {
            var r = ApiSwitch.McpRefusal("POST", body, "x");
            Eq(403, r.Status, "mcp refusal without a request: 403 for «" + body + "»");
            var o = Body(r);
            True(o.ContainsKey("id") && o["id"] == null, "mcp refusal without a request: id null");
            Eq("disabled", o.Obj("error").Obj("data").Str("code"), "mcp refusal without a request: disabled");
        }
        // GET (the SSE stream) and others: the REST refusal.
        var get = ApiSwitch.McpRefusal("GET", "", "x");
        Eq(403, get.Status, "mcp GET refusal: 403");
        Eq("disabled", Body(get).Str("code"), "mcp GET refusal: code");
    }
}
