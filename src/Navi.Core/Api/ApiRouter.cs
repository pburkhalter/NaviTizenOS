using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static Navi.Core.Strings;

namespace Navi.Core.Api
{
    /// <summary>
    /// The TV's control API (REST v1 + MCP + the phone setup page), the port of Android's api/Api.kt with the routes that
    /// exist on Samsung TVs; see docs/api.md.
    ///
    /// Auth (<see cref="ApiStore.Who"/>): <c>Authorization: Bearer &lt;token&gt;</c> of a paired client (stored only as
    /// SHA-256, revocable under Einstellungen → Dienste &amp; Zugänge) or the admin token (secret "api", only its hash is
    /// kept), which alone mints and removes clients and writes secrets. Open: GET /api/v1/health, the pairing requests,
    /// /setup (PIN from the TV) and the OAuth redirects of plugins. No loopback exemption (every app on the TV could
    /// otherwise use it); no IP allow-list. After 20 failed logins in a minute a client address is refused (429) for the
    /// rest of the minute. REST and MCP can each be switched off on the TV (<see cref="ApiSwitch"/>, config api.rest/api.mcp).
    /// </summary>
    public sealed class ApiRouter
    {
        readonly IApiHost host;
        readonly ApiActions actions;
        readonly Mcp mcp;
        readonly WebSetup setup;
        readonly Func<string> fingerprint;
        readonly AddressLimits failures = new AddressLimits(AddressLimits.FailedLogins, AddressLimits.FailedLoginsMs);
        readonly Dictionary<string, long> lastPair = new Dictionary<string, long>();
        readonly object pairLock = new object();

        public ApiRouter(IApiHost host, string language, Func<string> tlsFingerprint)
        {
            this.host = host;
            actions = new ApiActions(host);
            mcp = new Mcp(actions, host.Version);
            setup = new WebSetup(language, host.DataDir)
            {
                WeatherChanged = actions.WeatherChanged, Dictated = actions.Dictated, Logger = host.Log,
                // The problem sheet waits for its note while the TV shows the note's phone page (H2, s4).
                NoteWaiting = () => host.UiState().Screen == Navigation.Routes.PhoneAt(WebSetup.AnchorNote),
                // The wizard's step while Navi shows it in front (the UI app writes it into ui.json).
                TvStepNow = () => { var s = host.UiState(); return s.Visible ? s.Setup : null; },
            };
            fingerprint = tlsFingerprint ?? (() => "");
        }

        public Mcp Mcp => mcp;
        public WebSetup Setup => setup;

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public async Task<ApiResponse> Handle(ApiRequest req)
        {
            if (!PluginRegistry.Ready) return ApiResponse.Error(503, "services not ready");
            var cfg = PluginRegistry.Config;
            if (req.Path == ApiSwitch.HealthPath) return ApiResponse.Json(200, ApiSwitch.Health(host.Version, fingerprint(), cfg.ApiRest, cfg.ApiMcp));
            // Switched off on the TV: before any token, the same answer for every caller (pairing included).
            var off = ApiSwitch.Off(req.Path, cfg.ApiRest, cfg.ApiMcp);
            if (off != null) return SwitchedOff(off.Value, req);
            var p = req.Path.Length > 1 ? req.Path.TrimEnd('/') : req.Path;
            var m = req.Method;
            // Pairing: anyone on the LAN may ask; the owner decides on the TV.
            if (p == "/api/v1/pair" && m == "POST") return PairStart(req);
            if (p.StartsWith("/api/v1/pair/", StringComparison.Ordinal) && m == "GET") return PairPoll(p.Substring("/api/v1/pair/".Length));
            // OAuth redirects of plugins (the Spotify login on the phone); the plugin checks its own state parameter.
            if (p.StartsWith("/callback/", StringComparison.Ordinal) && m == "GET")
            {
                var cb = PluginRegistry.Get(p.Substring("/callback/".Length)) as IHttpCallback;
                if (cb == null) return ApiResponse.Error(404, "not found");
                var msg = await cb.OnCallback(req.Query).ConfigureAwait(false);
                return setup.Message(msg, cb.Status().Ready);
            }
            // The phone setup page: protected by the PIN the TV shows, not by the API token.
            if (p == "/setup" || p.StartsWith("/setup/", StringComparison.Ordinal)) return await setup.Handle(req).ConfigureAwait(false);
            var refused = Refusal(req);
            if (refused != null) return refused;
            var who = ApiStore.Who(Bearer(req));
            try
            {
                return await Route(req, p, m, who).ConfigureAwait(false);
            }
            catch (ApiError e) { return ApiResponse.Error(e.Status, e.Message); }
            catch (ActionError e) { return ApiResponse.Error(e.Status, e.Message); }
            catch (FormatException e) { return ApiResponse.Error(400, "invalid JSON: " + e.Message); }
            catch (InvalidOperationException e) { return ApiResponse.Error(400, e.Message); }
            catch (Exception e) when (e is IOException || e is TimeoutException || e is System.Net.Http.HttpRequestException || e is AggregateException)
            {
                return ApiResponse.Error(502, e.GetBaseException().Message);
            }
        }

        /// <summary>The answer of a part switched off on the TV; the text in the UI language (a person reads it: Home Assistant, a frontend).</summary>
        static ApiResponse SwitchedOff(ApiSwitch.Part part, ApiRequest req) => part == ApiSwitch.Part.Rest
            ? ApiSwitch.RestRefusal(T("api.off.rest"))
            : ApiSwitch.McpRefusal(req.Method, req.Text(), T("api.off.mcp"));

        /// <summary>The weather pictures by id (<c>PUT</c> and <c>DELETE /api/v1/weather/&lt;id&gt;</c>).</summary>
        const string WeatherPrefix = "/api/v1/weather/";
        /// <summary>Switching a profile passes its PIN (I1): REST and MCP refuse it without the admin token.</summary>
        public const string ProfilesAdminOnly = "profiles are switched only with the admin token (a PIN may guard them)";

        static ApiResponse Unauthorized() => ApiResponse.Json(401, new Dictionary<string, object> { ["error"] = "unauthorized" });

        /// <summary>
        /// Why an upload (<see cref="ApiServer.IsUpload"/>, headers only, body not read yet) may not send its body, null = it
        /// may (Android's Api.uploadRefusal): the phone page's session for /setup/…, else REST switched on and any
        /// authorized caller. A weather picture larger than <see cref="Data.WeatherArt.MaxBytes"/> is refused before it is read.
        /// </summary>
        public ApiResponse UploadRefusal(ApiRequest req)
        {
            if (req.Path.Contains("/weather/") && long.TryParse(req.Header("content-length"), out var length) && length > Data.WeatherArt.MaxBytes)
                return ApiResponse.Json(413, new Dictionary<string, object> { ["ok"] = false, ["error"] = "picture larger than 10 MB" });
            if (!PluginRegistry.Ready) return ApiResponse.Error(503, "services not ready");
            if (req.Path.StartsWith("/setup/", StringComparison.Ordinal))
                return setup.CrossSite(req) ? setup.CrossSitePage() : setup.HasSession(req) ? null : Unauthorized();
            var cfg = PluginRegistry.Config;
            var off = ApiSwitch.Off(req.Path, cfg.ApiRest, cfg.ApiMcp);
            if (off != null) return SwitchedOff(off.Value, req);
            return Refusal(req);
        }

        /// <summary>
        /// Why an API or MCP request goes no further, null = it may (Android's Api.refusal): a page of another site (403,
        /// <see cref="Access.SameOrigin"/>), an address over its failed logins (429), no valid token (401, counted as a failed
        /// login).
        /// </summary>
        ApiResponse Refusal(ApiRequest req)
        {
            if (!Access.SameOrigin(req.Header("origin"), req.Header("host"))) return ApiResponse.Error(403, "cross-origin request refused");
            if (Blocked(req.RemoteIp)) return ApiResponse.Error(429, "too many failed logins, try again in a minute");
            if (ApiStore.Who(Bearer(req)) != Principal.None) return null;
            Failed(req.RemoteIp);
            return Unauthorized();
        }

        // ---- auth ---------------------------------------------------------------------------------------------------

        static string Bearer(ApiRequest req)
        {
            var a = req.Header("authorization") ?? "";
            return a.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? a.Substring(7).Trim() : "";
        }

        /// <summary>20 failed logins within a sliding minute block the address until the oldest leaves it (Android's rule).</summary>
        bool Blocked(string ip) => failures.Full(ip, Now);

        void Failed(string ip) => failures.Take(ip, Now);

        // ---- pairing ------------------------------------------------------------------------------------------------

        ApiResponse PairStart(ApiRequest req)
        {
            Dictionary<string, object> body;
            try { body = Body(req); } catch (FormatException) { return ApiResponse.Error(400, "invalid JSON"); }
            ApiStore.PairRequest r;
            lock (pairLock)
            {
                if (ApiStore.ExpirePairs() >= 3) return ApiResponse.Error(429, "Too many open pairing requests.");
                var ip = req.RemoteIp;
                if (lastPair.TryGetValue(ip, out var last) && Now - last < 5_000) return ApiResponse.Error(429, "Please wait a moment and try again.");
                if (!ApiStore.Pairings.Take(Now)) return ApiResponse.Error(429, "Too many pairing requests, try again in a few minutes.");
                if (lastPair.Count > 256) lastPair.Clear();
                lastPair[ip] = Now;
                r = ApiStore.CreatePair(body.Str("name"), ip);
            }
            host.Log("pair: request from " + r.Remote + " (" + r.Name + ")");
            // Android's rule: an unauthenticated request never takes the screen from another app or the player. The TV
            // asks at once only while Navi is in front without a video (MessagePort, no raise); otherwise when Navi is
            // opened next (the UI shows open requests at every start and return).
            try
            {
                var ui = host.UiState();
                if (ui.Visible && ui.Player == null) host.Notify("pair", new Dictionary<string, string> { ["id"] = r.Id });
            }
            catch (Exception e) { host.Log("pair: TV prompt failed: " + e.Message); }
            return ApiResponse.Json(200, new Dictionary<string, object> { ["id"] = r.Id, ["code"] = r.Code, ["expiresIn"] = ApiStore.PairTtlMs / 1000 });
        }

        /// <summary>pending | denied | expired, or once {"status":"approved","token","tlsSha256"} (the token exists only here).</summary>
        ApiResponse PairPoll(string id)
        {
            lock (pairLock)
            {
                var r = ApiStore.GetPair(id);
                var o = new Dictionary<string, object>();
                if (r == null || r.Expired(Now)) { if (r != null) ApiStore.RemovePair(id); o["status"] = "expired"; }
                else if (r.Status == "approved")
                {
                    // The client first, then the request goes: a failed write keeps the approval for the next poll.
                    if (ApiStore.Clients().Count >= ApiActions.MaxClients)
                        return ApiResponse.Error(409, "Too many clients (" + ApiActions.MaxClients + "); remove one first.");
                    string token;
                    try { token = ApiStore.AddClient(r.Name); }
                    catch (IOException e) { host.Log("pair: client not stored: " + e.Message); return ApiResponse.Error(503, "the client list could not be written, try again"); }
                    ApiStore.RemovePair(id);
                    o["status"] = "approved";
                    o["token"] = token;
                    o["tlsSha256"] = fingerprint();
                    host.Log("pair: " + r.Name + " paired");
                }
                else if (r.Status == "denied") { ApiStore.RemovePair(id); o["status"] = "denied"; }
                else o["status"] = "pending";
                return ApiResponse.Json(200, o);
            }
        }

        // ---- routes -------------------------------------------------------------------------------------------------

        /// <summary>
        /// A body for <c>/library/item/&lt;itemId&gt;[suffix]</c>: the body's arguments with the path's item id (a body naming
        /// another item is refused: it may name only the state).
        /// </summary>
        static Dictionary<string, object> ItemBody(ApiRequest req, string p, string suffix)
        {
            var b = Body(req);
            if (b.ContainsKey("itemId")) throw new ApiError(400, "itemId goes in the path, not the body");
            var id = p.Substring("/api/v1/library/item/".Length);
            b["itemId"] = id.Substring(0, id.Length - suffix.Length);
            return b;
        }

        static Dictionary<string, object> Body(ApiRequest req)
        {
            var t = req.Text().Trim();
            if (t.Length == 0) return new Dictionary<string, object>();
            return Json.Parse(t) as Dictionary<string, object> ?? throw new FormatException("a JSON object is expected");
        }

        /// <summary>A GET's query parameters as arguments (texts: <see cref="ApiArgs"/> reads "true" and "30" too).</summary>
        static Dictionary<string, object> Params(ApiRequest req) => req.Query.ToDictionary(kv => kv.Key, kv => (object)kv.Value);

        static ApiResponse Ok(string message) => ApiResponse.Ok(message);

        /// <summary>An upload route's body on disk (<see cref="ApiServer.Uploads"/>); 400 without one.</summary>
        static string Upload(ApiRequest req) => req.Upload ?? throw new ActionError("body missing");

        static ApiResponse J(object o) => ApiResponse.Json(200, o);

        async Task<ApiResponse> Route(ApiRequest req, string p, string m, Principal who)
        {
            switch (m + " " + p)
            {
                case "POST /mcp":
                {
                    var outp = await mcp.Handle(req.Text(), who).ConfigureAwait(false);
                    return outp == null ? ApiResponse.Empty(202) : J(outp);
                }
                case "GET /mcp": return ApiResponse.Error(405, "no SSE stream: POST JSON-RPC");
                case "GET /api/v1/state": return J(await actions.State().ConfigureAwait(false));
                case "GET /api/v1/apps": return J(await actions.ListApps().ConfigureAwait(false));
                case "POST /api/v1/launch": return Ok(await actions.LaunchApp(ApiArgs.Launch(Body(req))).ConfigureAwait(false));
                case "POST /api/v1/navigate": return Ok(await actions.Navigate(ApiArgs.Navigate(Body(req), ApiActions.Categories)).ConfigureAwait(false));
                case "POST /api/v1/omni": return J(await actions.Omni(ApiArgs.Omni(Body(req))).ConfigureAwait(false));
                case "POST /api/v1/keys": return Ok(await actions.Keys(ApiArgs.RemoteKeys(Body(req))).ConfigureAwait(false));
                case "POST /api/v1/fairy/say":
                {
                    var f = ApiArgs.FairySay(Body(req));
                    return Ok(actions.FairySay(f.Text, f.Seconds, f.Front));
                }
                case "POST /api/v1/tv/source": return Ok(await actions.TvSource(ApiArgs.TvSource(Body(req))).ConfigureAwait(false));
                case "POST /api/v1/tv/power": return Ok(await actions.TvPower(ApiArgs.Power(Body(req))).ConfigureAwait(false));
                case "POST /api/v1/tv/volume": return Ok(await actions.TvVolume(ApiArgs.Volume(Body(req))).ConfigureAwait(false));
                case "GET /api/v1/tv/state": return J(await actions.TvState(maxAgeMs: 0).ConfigureAwait(false));
                case "POST /api/v1/play": return J(await actions.Play(ApiArgs.Play(Body(req))).ConfigureAwait(false));
                case "GET /api/v1/player": return J(await actions.PlayerState().ConfigureAwait(false));
                case "POST /api/v1/player": return Ok(await actions.PlayerControl(Body(req)).ConfigureAwait(false));
                case "POST /api/v1/tv/keys": return Ok(await actions.TvKeys(ApiArgs.TvKeys(Body(req))).ConfigureAwait(false));
                // The library for agents (read only; the arguments as query parameters, checked like the MCP tools' own).
                case "GET /api/v1/library": return J(await actions.Library(ApiArgs.Library(Params(req))).ConfigureAwait(false));
                case "GET /api/v1/library/genres": return J(await actions.LibraryGenres(ApiArgs.LibraryKind(Params(req))).ConfigureAwait(false));
                case "GET /api/v1/library/continue": return J(await actions.ContinueWatching(ApiArgs.ContinueLimit(Params(req))).ConfigureAwait(false));
                // Requests of missing films and series (H2): the active profile's, through the request service (Seerr).
                case "GET /api/v1/requests": return J(await actions.Requests().ConfigureAwait(false));
                case "POST /api/v1/requests": return J(await actions.RequestMedia(ApiArgs.Request(Body(req))).ConfigureAwait(false));
                // The bell (owner 2026-12-04): what the TV last polled for a profile; DELETE clears its titles.
                case "GET /api/v1/notifications": return J(await actions.Notifications(ApiArgs.Notifications(Params(req))).ConfigureAwait(false));
                case "DELETE /api/v1/notifications":
                    return J(await actions.Notifications(new NotifyArgs(ApiArgs.Notifications(Params(req)).Profile, clear: true)).ConfigureAwait(false));
                case "POST /api/v1/home/scene": return Ok(await actions.HomeScene(ApiArgs.HomeScene(Body(req))).ConfigureAwait(false));
                // Data for other frontends (a dashboard, a script) and agents.
                case "GET /api/v1/home": return J(await actions.HomeData().ConfigureAwait(false));
                case "POST /api/v1/home/activate": return Ok(await actions.HomeActivate(ApiArgs.HomeEntity(Body(req))).ConfigureAwait(false));
                case "GET /api/v1/music": return J(await actions.MusicData(!(req.Query.TryGetValue("shelves", out var sh) && sh == "0")).ConfigureAwait(false));
                case "GET /api/v1/music/devices": return J(await actions.MusicDevices().ConfigureAwait(false));
                // The home's speakers (owner 2026-11-29, Android 3bfaaeb).
                case "GET /api/v1/music/speakers": return J(await actions.MusicSpeakers().ConfigureAwait(false));
                case "POST /api/v1/music/speakers": return Ok(await actions.MusicSpeaker(ApiArgs.Speaker(Body(req))).ConfigureAwait(false));
                case "POST /api/v1/music/play": return Ok(await actions.MusicPlay(ApiArgs.MusicPlay(Body(req))).ConfigureAwait(false));
                case "POST /api/v1/music/control":
                {
                    var (action, service) = ApiArgs.MusicControl(Body(req));
                    return Ok(await actions.MusicControl(action, service).ConfigureAwait(false));
                }
                case "POST /api/v1/music/transfer":
                {
                    var (device, service) = ApiArgs.MusicTransfer(Body(req));
                    return Ok(await actions.MusicTransfer(device, service).ConfigureAwait(false));
                }
                case "GET /api/v1/games/recent":
                    req.Query.TryGetValue("source", out var source);
                    return J(await actions.GamesRecent(string.IsNullOrWhiteSpace(source) ? null : source.Trim()).ConfigureAwait(false));
                case "GET /api/v1/tv/guide":
                {
                    var g = ApiArgs.Guide(Params(req));
                    return J(await actions.TvGuide(g.From, g.Hours).ConfigureAwait(false));
                }
                // Tizen aliases of the live TV tools (also POST /api/v1/tools/navi_tv_channels etc.).
                case "GET /api/v1/tv/channels": return J(await actions.TvChannels().ConfigureAwait(false));
                case "POST /api/v1/tv/channel": return J(new Dictionary<string, object> { ["ok"] = true, ["result"] = await actions.TvChannel(Body(req).Str("channel")).ConfigureAwait(false) });
                case "POST /api/v1/tv/live": return J(new Dictionary<string, object> { ["ok"] = true, ["result"] = await actions.TvLive(Body(req).Str("action")).ConfigureAwait(false) });
                case "GET /api/v1/setup": return J(actions.SetupList());
                case "POST /api/v1/setup/input": return Ok(await actions.SetupInput(ApiArgs.SetupInput(Body(req)), who).ConfigureAwait(false));
                case "PUT /api/v1/music": return Ok(actions.SaveMusic(Upload(req), req.Header("x-name")));
                case "GET /api/v1/weather": return J(actions.WeatherPictures());
                case "DELETE /api/v1/weather": return Ok(actions.RemoveWeather(null));
                case "GET /api/v1/config": return J(actions.ConfigGet());
                case "PATCH /api/v1/config":
                case "POST /api/v1/config": return J(actions.ConfigPatch(Body(req)));
            }
            if (m == "POST" && p.StartsWith("/api/v1/tools/", StringComparison.Ordinal))
                return J(await mcp.CallTool(p.Substring("/api/v1/tools/".Length), Body(req), who).ConfigureAwait(false));
            if (p.StartsWith(WeatherPrefix, StringComparison.Ordinal))
            {
                var id = p.Substring(WeatherPrefix.Length);
                if (m == "PUT") return Ok(actions.SaveWeather(id, Upload(req)));
                if (m == "DELETE") return Ok(actions.RemoveWeather(id));
            }
            // Watched and the list („Merken“), as the pages mark them (owner 2026-11-29: Ansehen phase 1).
            if (m == "POST" && p.StartsWith("/api/v1/library/item/", StringComparison.Ordinal) && p.EndsWith("/played", StringComparison.Ordinal))
            {
                var (id, v) = ApiArgs.ItemFlag(ItemBody(req, p, "/played"), "played");
                return J(await actions.SetPlayed(id, v).ConfigureAwait(false));
            }
            if (m == "POST" && p.StartsWith("/api/v1/library/item/", StringComparison.Ordinal) && p.EndsWith("/favorite", StringComparison.Ordinal))
            {
                var (id, v) = ApiArgs.ItemFlag(ItemBody(req, p, "/favorite"), "favorite");
                return J(await actions.SetFavorite(id, v).ConfigureAwait(false));
            }
            if (m == "GET" && p.StartsWith("/api/v1/library/item/", StringComparison.Ordinal))
                return J(await actions.LibraryItem(ApiArgs.LibraryItem(new Dictionary<string, object> { ["itemId"] = p.Substring("/api/v1/library/item/".Length) })).ConfigureAwait(false));
            // Clients without the TV's prompt: admin token only (ApiStore.MayManageClients).
            if (p == "/api/v1/clients" || p.StartsWith("/api/v1/clients/", StringComparison.Ordinal))
            {
                if (!ApiStore.MayManageClients(who)) return ApiResponse.Error(403, "clients are managed only with the admin token");
                if (p == "/api/v1/clients" && m == "GET") return J(new Dictionary<string, object> { ["clients"] = actions.Clients() });
                if (p == "/api/v1/clients" && m == "POST") return J(actions.MintClient(ApiArgs.ClientName(Body(req))));
                if (p != "/api/v1/clients" && m == "DELETE") return Ok(actions.RemoveClient(ApiArgs.ClientId(p.Substring("/api/v1/clients/".Length))));
            }
            // Profiles (I1): who is watching; switching passes the PIN, so only with the admin token.
            if (p == "/api/v1/profiles" && m == "GET") return J(await actions.Profiles().ConfigureAwait(false));
            if (p == "/api/v1/profiles/active" && m == "POST")
            {
                if (who != Principal.Admin) return ApiResponse.Error(403, ProfilesAdminOnly);
                return Ok(await actions.UseProfile(ApiArgs.ProfileId(Body(req))).ConfigureAwait(false));
            }
            if (p.StartsWith("/api/v1/secrets/", StringComparison.Ordinal) && m == "PUT")
            {
                if (!ApiStore.MaySetSecret(who))
                    return ApiResponse.Error(403, "secrets can only be set with the admin token; services are set up on the phone setup page");
                var name = p.Substring("/api/v1/secrets/".Length);
                if (!PluginRegistry.SecretAllowed(name)) return ApiResponse.Json(404, new Dictionary<string, object> { ["error"] = "unknown secret" });
                var v = req.Text().Trim();
                if (v.StartsWith("{", StringComparison.Ordinal)) v = Body(req).Str("value");
                return Ok(actions.SetSecret(name, v));
            }
            return ApiResponse.Json(404, new Dictionary<string, object> { ["error"] = "not found", ["see"] = "docs/api.md" });
        }
    }
}
