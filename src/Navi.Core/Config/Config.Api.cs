namespace Navi.Core
{
    // The service's HTTPS API, MCP and phone page (`api`). Android's api.enabled, api.tls and api.allow have no
    // counterpart: the TV's API is always on, HTTPS only, without an IP allow-list.
    public sealed partial class Config
    {
        public const int DefaultApiPort = 8770;

        /// <summary>The API's public address (`api.url`, a reverse proxy); "" = this TV's LAN address.</summary>
        public string ApiUrl => Str("api", "url").Trim().TrimEnd('/');

        /// <summary>The API's port (`api.port`, default 8770; 8765 is the UI app's developer server).</summary>
        public int ApiPort
        {
            get
            {
                long p = Long("api", "port", DefaultApiPort);
                return p > 1024 && p < 65536 && p != 8765 ? (int)p : DefaultApiPort;
            }
        }

        /// <summary>
        /// The REST API and the MCP server (`api.rest`, `api.mcp`, default on; Einstellungen → Dienste &amp; Zugänge):
        /// off, their routes answer "disabled" from the next request on. Changed on the TV, never through the API
        /// itself (`api.*` is a protected key).
        /// </summary>
        public bool ApiRest { get => Bool("api", "rest", true); set => Put("api", "rest", value); }
        public bool ApiMcp { get => Bool("api", "mcp", true); set => Put("api", "mcp", value); }
    }
}
