using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Api
{
    /// <summary>
    /// The control API's two switches, <c>api.rest</c> and <c>api.mcp</c> (default on; Einstellungen → Dienste &amp; Zugänge →
    /// Steuerung von aussen; docs/api.md → Switching the API off), the port of Android's api/ApiSwitch.kt (pure: ApiCheck's
    /// ApiSwitchChecks).
    ///
    /// A switched-off part answers before any token is looked at, the same to every caller, the admin token included: a
    /// switched-off API is never switched back on through itself (the TV and the config file are the way back). Open
    /// whatever the switches say: the health check (so a client tells "switched off" from "offline"), the phone setup page
    /// and the plugins' login callbacks — setup flows started on the TV, each with its own code.
    /// </summary>
    public static class ApiSwitch
    {
        public enum Part { Rest, Mcp }

        /// <summary>Stable for clients: the <c>code</c> of a REST refusal, the <c>error.data.code</c> of an MCP one.</summary>
        public const string Code = "disabled";

        /// <summary>The JSON-RPC error code of a switched-off MCP server (JSON-RPC's range for implementation-defined server errors).</summary>
        public const int McpError = -32003;

        public const string HealthPath = "/api/v1/health";

        /// <summary>
        /// The switch [path] belongs to: <c>/mcp</c> the MCP server's, every other <c>/api/…</c> route REST's — pairing and
        /// the tools' REST twins (<c>/api/v1/tools/&lt;name&gt;</c>) too — except <see cref="HealthPath"/>; null = neither.
        /// </summary>
        public static Part? PartOf(string path)
        {
            if (path == HealthPath) return null;
            var p = (path ?? "").TrimEnd('/');
            if (p == "/mcp") return Part.Mcp;
            if (p == "/api" || p.StartsWith("/api/", StringComparison.Ordinal)) return Part.Rest;
            return null;
        }

        /// <summary>The part [path] belongs to when it is switched off ([rest], [mcp] = <c>api.rest</c>, <c>api.mcp</c>); null = it is served.</summary>
        public static Part? Off(string path, bool rest, bool mcp)
        {
            switch (PartOf(path))
            {
                case Part.Rest: return rest ? (Part?)null : Part.Rest;
                case Part.Mcp: return mcp ? (Part?)null : Part.Mcp;
                default: return null;
            }
        }

        /// <summary>
        /// <c>GET /api/v1/health</c>, answered whatever the switches say, with what they say. Tizen also names the app
        /// (<c>app: "navi-tizen"</c>), so a client tells a TV from the box.
        /// </summary>
        public static Dictionary<string, object> Health(string version, string tlsSha256, bool rest, bool mcp) => new Dictionary<string, object>
        {
            ["ok"] = true, ["version"] = version, ["rest"] = rest, ["mcp"] = mcp, ["tls"] = (tlsSha256 ?? "").Length > 0,
            ["tlsSha256"] = tlsSha256 ?? "", ["app"] = "navi-tizen",
        };

        /// <summary>A REST route while REST is off: <c>403 {"ok":false,"error":&lt;message&gt;,"code":"disabled"}</c>.</summary>
        public static ApiResponse RestRefusal(string message) =>
            ApiResponse.Json(403, new Dictionary<string, object> { ["ok"] = false, ["error"] = message, ["code"] = Code });

        /// <summary>
        /// <c>/mcp</c> while MCP is off, the way MCP clients take it best: every request in the POST (one, or a batch) gets a
        /// JSON-RPC error with its id, <c>200</c> like any answer, so the client's <c>initialize</c> or <c>tools/call</c> fails
        /// with [message] (an HTTP error status leaves some client libraries waiting for an answer that never comes). Nothing
        /// to answer (notifications only, no JSON-RPC at all): <c>403</c> with an id-less JSON-RPC error, the Streamable HTTP
        /// transport's "cannot accept". Any other method: the REST refusal.
        /// </summary>
        public static ApiResponse McpRefusal(string method, string body, string message)
        {
            if (method != "POST") return RestRefusal(message);
            var text = (body ?? "").Trim();
            bool batch = text.StartsWith("[", StringComparison.Ordinal);
            List<Dictionary<string, object>> messages;
            try
            {
                var parsed = Json.Parse(text);
                messages = batch ? (parsed as List<object> ?? new List<object>()).Objects()
                    : parsed is Dictionary<string, object> one ? new List<Dictionary<string, object>> { one } : new List<Dictionary<string, object>>();
            }
            catch (FormatException) { messages = new List<Dictionary<string, object>>(); }
            // As Mcp.Handle (and Android): a message with an id is a request, a JSON null id too (Mcp refuses it as such).
            var errors = messages.Where(m => m.ContainsKey("id")).Select(m => (object)RpcError(m["id"], message)).ToList();
            if (errors.Count == 0) return ApiResponse.Json(403, RpcError(null, message));
            return ApiResponse.Json(200, batch ? (object)errors : errors[0]);
        }

        static Dictionary<string, object> RpcError(object id, string message) => new Dictionary<string, object>
        {
            ["jsonrpc"] = "2.0", ["id"] = id,
            ["error"] = new Dictionary<string, object> { ["code"] = McpError, ["message"] = message, ["data"] = new Dictionary<string, object> { ["code"] = Code } },
        };
    }
}
