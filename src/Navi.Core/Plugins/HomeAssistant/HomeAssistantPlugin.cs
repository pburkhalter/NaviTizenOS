using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.HomeAssistant
{
    /// <summary>
    /// Home Assistant as a dedicated non-admin user ("Navi TV", see the Android repo's tools/ha_provision.py; a separate
    /// token for this TV is best). Port of Android's HomeAssistantPlugin.kt. Settings (<c>plugins.homeassistant</c>): url;
    /// wsCertSha256 (an https address whose certificate the system does not trust, e.g. self-signed: the WebSocket's
    /// certificate, pinned on first use). Secret: <c>homeassistant.token</c>.
    ///
    /// Reading goes through one shared WebSocket (<see cref="HaSocket"/>): live states pushed by <c>subscribe_entities</c>
    /// (<see cref="Watch"/>), one-shot states (<see cref="States"/>), rooms from the registries (<see cref="Rooms"/>); every
    /// command used works for a non-admin user. Actions are single REST calls (<c>POST /api/services/&lt;domain&gt;/&lt;service&gt;</c>).
    /// See the Android repo's docs/plugins.md → Home Assistant. A refused token (WebSocket <c>auth_invalid</c>, REST 401 on a
    /// read) makes <see cref="Status"/> "expired" until a new token is entered; a 401 on an action is first checked against
    /// the token (<see cref="Perform"/>).
    /// </summary>
    public sealed partial class HomeAssistantPlugin : HomeControlBase
    {
        const int TimeoutMs = 6_000;
        const int RegistryTimeoutMs = 15_000;
        const long RegistryTtlMs = 10 * 60_000L;
        // All four work for a non-admin user (no require_admin in homeassistant/components/config/*_registry.py).
        static readonly string[] RegistryCommands =
        {
            "config/area_registry/list", "config/floor_registry/list", "config/device_registry/list",
            "config/entity_registry/list_for_display",
        };
        /// <summary>A service name as Home Assistant writes them ("script.turn_on", "input_boolean.toggle").</summary>
        static readonly Regex Service = new Regex(@"^[a-z][a-z0-9_]*\.[a-z0-9_]+\z", RegexOptions.CultureInvariant);
        static readonly HashSet<string> Actionable = new HashSet<string>
            { "light", "switch", "input_boolean", "fan", "cover", "media_player", "climate", "group", "script", "scene", "button", "input_button" };
        static readonly HashSet<string> Pickable = new HashSet<string>(Actionable.Concat(new[] { "sensor", "binary_sensor", "weather" }));
        static readonly HashSet<string> OneShots = new HashSet<string> { "scene", "button", "input_button" };

        public override string Id => "homeassistant";
        public override string Name => "Home Assistant";
        public override string Description => T("homeassistant.description");
        public override IReadOnlyList<string> SecretNames { get; } = new[] { "token" };

        public override IReadOnlyList<Field> Fields => new[]
        {
            new Field("url", T("homeassistant.field.url"), hint: T("homeassistant.field.url_hint"), address: true),
            new Field("token", T("homeassistant.field.token"), secret: true, hint: T("homeassistant.field.token_hint")),
        };

        public override ISet<string> ProtectedKeys => new HashSet<string> { "url", "wsCertSha256" };

        readonly HaSocket socket;
        volatile HaRegistry registry;
        readonly SemaphoreSlim registryLock = new SemaphoreSlim(1, 1);
        /// <summary>The token a REST call saw refused (the socket keeps its own, <see cref="HaSocket.Refused"/>).</summary>
        readonly LoginState login = new LoginState();
        long areasTriedAt;

        /// <summary>The HTTP call (method, url, headers, body, timeout); the checks answer with recorded responses.</summary>
        internal Func<string, string, IDictionary<string, string>, byte[], int, Task<Http.Response>> Transport =
            (method, url, headers, body, timeout) => Http.Request(method, url, headers, body, timeoutMs: timeout);

        public HomeAssistantPlugin()
        {
            socket = new HaSocket(Endpoint, OpenWire, ToState, log: Log);
        }

        string Base => S("url").TrimEnd('/');
        string Token => Secret("token");
        Dictionary<string, string> Headers() => Http.Headers(("Authorization", "Bearer " + Token));

        void Log(string text) => Host?.Log("homeassistant: " + text);

        /// <summary>Tizen keeps its own wording for a missing token (<c>homeassistant.status.token_missing</c>).</summary>
        public override PluginStatus Status()
        {
            var tok = Token;
            // No default address (2026-11-27, Android's): the household enters its own; a stored one stays.
            if (Base.Length == 0) return new PluginStatus(false, T("homeassistant.status.no_token"), T("plugin.short.not_set_up"));
            if (tok.Length == 0) return new PluginStatus(false, T("homeassistant.status.token_missing"), T("plugin.short.not_set_up"));
            if (socket.Refused(tok) || login.Refused(tok)) return new PluginStatus(false, T("homeassistant.status.login_expired"), T("plugin.short.login_expired"));
            return new PluginStatus(true, T("homeassistant.status.connected", Base));
        }

        /// <summary>
        /// Tizen-only. With a token: GET /api/ ({"message":"API running."}, or 401 when the token is rejected). Without one
        /// only the public /manifest.json: an unauthenticated /api/ counts as a failed login in Home Assistant (a
        /// notification, and an IP ban when ip_ban_enabled), and the settings page runs this check on every visit.
        /// </summary>
        public override async Task<string> Check()
        {
            if (Base.Length == 0) return "no address";
            if (Token.Length == 0)
            {
                var m = Http.RequireOk(await Http.Get(Base + "/manifest.json", null, 5000).ConfigureAwait(false), "Home Assistant");
                return "reachable (" + m.Json().Str("name") + "), no token";
            }
            // A rejected token (401) or an error status throws: the settings row says so, not "reachable".
            var r = Http.RequireOk(await Http.Get(Base + "/api/", Headers(), 5000).ConfigureAwait(false), "Home Assistant");
            return "reachable, token accepted: " + r.Json().Str("message");
        }

        // ---- states ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// Open watches answer without network; else one short subscription; REST per entity only as a fallback. Names come
        /// without their room in front (<see cref="Areas"/>).
        /// </summary>
        public override async Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids)
        {
            var want = Valid(ids);
            if (want.Count == 0) return new Dictionary<string, EntityState>();
            var cached = socket.Cached(want);
            if (cached != null) return cached;
            await Areas().ConfigureAwait(false);
            if (!socket.OnSocketThread)
            {
                try
                {
                    var raws = await socket.Snapshot(want, TimeoutMs).ConfigureAwait(false);
                    return Collect(want, raws);
                }
                catch (HaSocket.AuthRejected)
                {
                    throw new AuthExpired(T("homeassistant.error.token_invalid"));
                }
                catch (IOException e)
                {
                    Log("states over REST: " + e.Message);
                }
            }
            return await RestStates(want).ConfigureAwait(false);
        }

        /// <summary>
        /// One subscription on the shared socket; it lingers a few seconds after the last handle. Null without a token.
        /// Tizen: never waits for the home (Android's caller is a worker that waits): while the rooms' names are first read
        /// (<see cref="Areas"/>) the handle is already open and subscribes when they are there.
        /// </summary>
        public override IDisposable Watch(IReadOnlyList<string> ids, Action<EntityState> onChange)
        {
            if (Token.Length == 0) return null;
            var want = Valid(ids);
            if (want.Count == 0) return new Later();
            var areas = Areas();
            if (areas.IsCompleted) return socket.Watch(want, onChange);
            var later = new Later();
            areas.ContinueWith(_ => later.Open(() => socket.Watch(want, onChange)), TaskScheduler.Default);
            return later;
        }

        /// <summary>A handle that opens its watch later; disposed before that, it never opens.</summary>
        sealed class Later : IDisposable
        {
            readonly object sync = new object();
            IDisposable inner;
            bool closed;

            public void Open(Func<IDisposable> open) { lock (sync) if (!closed) inner = open(); }

            public void Dispose()
            {
                IDisposable h;
                lock (sync) { closed = true; h = inner; inner = null; }
                h?.Dispose();
            }
        }

        /// <summary>
        /// The rooms' names, which <see cref="ToState"/> cuts from the front of entity names: the registries are read once
        /// when no one asked <see cref="Rooms"/> yet (later <see cref="Rooms"/> keeps them fresh), so a name never depends on
        /// the order of calls. Never on the socket thread (pushes map with what is there); a failure leaves the names whole
        /// and is not tried again for <see cref="RegistryTtlMs"/> (an unreachable home must not cost every request a second
        /// attempt).
        /// </summary>
        async Task Areas()
        {
            if (registry != null || socket.OnSocketThread) return;
            long at = Now();
            long tried = Interlocked.Read(ref areasTriedAt);
            if (tried != 0 && at - tried < RegistryTtlMs) return;
            Interlocked.Exchange(ref areasTriedAt, at);
            try { await Registry().ConfigureAwait(false); }
            catch (IOException e) { Log("rooms for names: " + e.Message); }
        }

        EntityState ToState(string eid, IReadOnlyDictionary<string, RawState> raws)
        {
            if (!raws.TryGetValue(eid, out var raw)) return null;
            return HaStates.Map(eid, raw, HaStates.MembersOn(eid, raw, raws), socket.Unit, registry?.AreaName(eid), Base);
        }

        Dictionary<string, EntityState> Collect(IEnumerable<string> ids, IReadOnlyDictionary<string, RawState> raws)
        {
            var outp = new Dictionary<string, EntityState>();
            foreach (var id in ids) if (ToState(id, raws) is EntityState st) outp[st.Id] = st;
            return outp;
        }

        async Task<IReadOnlyDictionary<string, EntityState>> RestStates(List<string> ids)
        {
            var raws = new Dictionary<string, RawState>();
            await Fetch(ids, raws).ConfigureAwait(false);
            // Light groups that are on: count their members ("3 an").
            var members = ids.SelectMany(eid => raws.TryGetValue(eid, out var r) && r.State == "on" ? HaStates.GroupMembers(eid, r) : new List<string>())
                .Where(m => !raws.ContainsKey(m)).Distinct().ToList();
            await Fetch(members, raws).ConfigureAwait(false);
            return Collect(ids, raws);
        }

        async Task Fetch(IEnumerable<string> ids, Dictionary<string, RawState> into)
        {
            foreach (var eid in ids)
            {
                var r = await Rest(() => Transport("GET", Base + "/api/states/" + eid, Headers(), null, 5000)).ConfigureAwait(false);
                if (r.Ok && r.Json() is Dictionary<string, object> o) into[eid] = RawState.Of(o);
            }
        }

        // ---- rooms and scenes -------------------------------------------------------------------------------------------

        public override async Task<IReadOnlyList<Room>> Rooms() => (await Registry().ConfigureAwait(false)).Rooms;

        /// <summary>Scenes and scripts (<see cref="HaRegistry.SceneInfos"/>): the room's first; names and members from one short subscription.</summary>
        public override async Task<IReadOnlyList<EntityInfo>> Scenes(string roomId = null)
        {
            var reg = await Registry().ConfigureAwait(false);
            var picked = reg.ScenesFor(roomId);
            if (picked.Count == 0) return new EntityInfo[0];
            Dictionary<string, RawState> raws;
            try { raws = await socket.Snapshot(picked, TimeoutMs).ConfigureAwait(false); }
            catch (HaSocket.AuthRejected) { throw new AuthExpired(T("homeassistant.error.token_invalid")); }
            return reg.SceneInfos(roomId, raws);
        }

        /// <summary>
        /// The registries, cached for <see cref="RegistryTtlMs"/> (they change rarely; ≈ 235 KB for 170 devices, 750
        /// entities). When a refresh fails the last one stays in use.
        /// </summary>
        async Task<HaRegistry> Registry()
        {
            await registryLock.WaitAsync().ConfigureAwait(false);
            try
            {
                var old = registry;
                if (old != null && Now() - old.LoadedAt < RegistryTtlMs) return old;
                List<HaSocket.Reply> r;
                try
                {
                    r = await socket.Call(RegistryCommands.Select(c => new Dictionary<string, object> { ["type"] = c }).ToList(), RegistryTimeoutMs)
                        .ConfigureAwait(false);
                }
                catch (HaSocket.AuthRejected)
                {
                    throw new AuthExpired(T("homeassistant.error.token_invalid"));
                }
                catch (IOException) when (old != null)
                {
                    return old;
                }
                // Floors (Home Assistant 2024.4+) are optional; the other lists are needed.
                foreach (var i in new[] { 0, 2, 3 })
                    if (r[i].Error != null)
                    {
                        if (old != null) return old;
                        throw new IOException("HA " + RegistryCommands[i] + ": " + r[i].Error);
                    }
                var reg = HaRegistry.Parse(r[0].Result as List<object> ?? new List<object>(), r[1].Result as List<object>,
                    r[2].Result as List<object> ?? new List<object>(), r[3].Result as Dictionary<string, object> ?? new Dictionary<string, object>(), Now());
                registry = reg;
                return reg;
            }
            finally { registryLock.Release(); }
        }

        // ---- actions ------------------------------------------------------------------------------------------------------

        public override bool CanActivate(string id) => Actionable.Contains(HaStates.Domain(id));

        public override Task Activate(string id)
        {
            var domain = HaStates.Domain(id);
            string service;
            if (domain == "script" || domain == "scene") service = "turn_on";
            else if (domain == "button" || domain == "input_button") service = "press";
            else if (Actionable.Contains(domain)) service = "toggle";
            else return Task.FromException(new IOException(T("homeassistant.error.no_action", id)));
            return Perform(new ServiceCall(domain, service, new Dictionary<string, object> { ["entity_id"] = id }));
        }

        /// <summary>
        /// A chosen scene: [action] its service ("script.turn_on", "input_boolean.toggle"), "" = the natural one
        /// (<see cref="HaServices.Scene"/>); anything else is refused before any call (security review 2026-11-28).
        /// </summary>
        public override Task RunScene(string action, string target)
        {
            var call = HaServices.Scene(action, target);
            if (call == null)
                return Task.FromException(new IOException(T("homeassistant.error.not_a_scene", string.IsNullOrEmpty(target) ? action ?? "" : target)));
            return Perform(call);
        }

        /// <summary>Why [action] on [entity] is no scene (English, agents read it), null = it is: <see cref="HaServices.Scene"/>.</summary>
        public override string SceneProblem(string action, string entity) =>
            HaServices.Scene(action, entity) == null ? "'" + action + "' is not a scene action for '" + entity + "'" : null;

        public override async Task Turn(string id, bool on)
        {
            // Switching off a one-shot (scene, button) means nothing.
            if (!on && OneShots.Contains(HaStates.Domain(id))) return;
            var attrs = id.StartsWith("climate.", StringComparison.Ordinal) ? (await Raw(id).ConfigureAwait(false))?.Attrs : null;
            await Perform(HaServices.Turn(id, on, attrs) ?? throw new IOException(T("homeassistant.error.no_action", id))).ConfigureAwait(false);
        }

        public override Task SetLevel(string id, int percent) =>
            HaServices.Level(id, percent) is ServiceCall c ? Perform(c) : Task.FromException(new IOException(T("homeassistant.error.no_action", id)));

        public override Task SetTarget(string id, double value) =>
            HaServices.Target(id, value) is ServiceCall c ? Perform(c) : Task.FromException(new IOException(T("homeassistant.error.no_action", id)));

        /// <summary>The current raw state of [id]: from an open watch, else one short subscription; null when unknown.</summary>
        async Task<RawState> Raw(string id)
        {
            var cached = socket.CachedRaw(id);
            if (cached != null || socket.OnSocketThread) return cached;
            try { return (await socket.Snapshot(new[] { id }, TimeoutMs).ConfigureAwait(false)).TryGetValue(id, out var r) ? r : null; }
            catch (IOException) { return null; }
        }

        /// <summary>
        /// One action; a service name that is not <c>&lt;domain&gt;.&lt;service&gt;</c> (lower case, digits, <c>_</c>) fails
        /// without a request. Home Assistant answers 401 also when the token is fine but its user may not run the action: its
        /// request handler turns <c>Unauthorized</c> into HTTP 401, and an admin-only service (<c>homeassistant.restart</c>,
        /// <c>*.reload</c>, set as a scene's service) or an entity outside the user's permissions raises it for the non-admin
        /// "Navi TV". So a 401 here asks <c>GET /api/</c> (any user): the token accepted there is a refused action (its own
        /// error), not "sign-in expired".
        /// </summary>
        async Task Perform(ServiceCall c)
        {
            var name = c.Domain + "." + c.Service;
            if (!Service.IsMatch(name)) throw new ArgumentException("HA: not a service name");
            var r = await login.Watch(Token, async () =>
            {
                var resp = await Transport("POST", Base + c.Path, Headers(), Encoding.UTF8.GetBytes(Json.Write(c.Data)), 6000).ConfigureAwait(false);
                if (resp.Code == 401)
                {
                    var check = await Transport("GET", Base + "/api/", Headers(), null, 5000).ConfigureAwait(false);
                    if (check.Ok) { login.Succeeded(); throw new IOException(T("homeassistant.error.not_allowed", name)); }
                    if (check.Code == 401) throw new AuthExpired(T("homeassistant.error.token_invalid"));
                    throw new IOException("HA " + name + ": HTTP 401, /api/: HTTP " + check.Code);
                }
                return resp;
            }).ConfigureAwait(false);
            Http.RequireOk(r, "HA " + name);
        }

        /// <summary>A REST read with the token: a 401 means it was refused (<see cref="AuthExpired"/>, <see cref="Status"/> says "expired").</summary>
        Task<Http.Response> Rest(Func<Task<Http.Response>> call) => login.Watch(Token, async () =>
        {
            var r = await call().ConfigureAwait(false);
            if (r.Code == 401) throw new AuthExpired(T("homeassistant.error.token_invalid"));
            return r;
        });

        // ---- speakers (owner 2026-11-29: Musik's Audioausgabe and Gäste; Android 5999e5b) --------------------------------

        /// <summary>
        /// The Sonos players (they play Spotify through their own account), named as their device (the Sonos room: the name
        /// Spotify shows), in the home's room order; then the home's media player groups whose members are all of them (one
        /// row for the flat, named as the group). Other players (TVs, voice satellites, the HomePod) are none.
        /// </summary>
        public override async Task<IReadOnlyList<Speaker>> Speakers()
        {
            var reg = await Registry().ConfigureAwait(false);
            var groups = reg.Players.Where(p => p.Platform == HaStates.GroupPlatform).Select(p => p.Id).ToList();
            IReadOnlyDictionary<string, RawState> raws = new Dictionary<string, RawState>();
            if (groups.Count > 0)
            {
                try { raws = await socket.Snapshot(groups, TimeoutMs).ConfigureAwait(false); }
                catch (HaSocket.AuthRejected) { throw new AuthExpired(T("homeassistant.error.token_invalid")); }
                catch (IOException e) { Log("speaker groups: " + e.Message); }
            }
            return HaStates.Speakers(reg.Players, raws, FallbackName);
        }

        /// <summary>A group: its members join its first one, then the first plays (Sonos plays for the whole group).</summary>
        public override async Task PlayLink(string speaker, string link)
        {
            var members = HaStates.PlayerMembers(speaker, await Raw(speaker).ConfigureAwait(false));
            if (members.Count > 1)
            {
                await Perform(HaServices.Join(members[0], members.Skip(1).ToList())).ConfigureAwait(false);
                await Perform(HaServices.PlayLink(members[0], link)).ConfigureAwait(false);
            }
            else await Perform(HaServices.PlayLink(speaker, link)).ConfigureAwait(false);
        }

        /// <summary>A group's transport goes to its leader (Sonos takes it for the group).</summary>
        public override async Task SpeakerControl(string speaker, MusicControl action)
        {
            var members = HaStates.PlayerMembers(speaker, await Raw(speaker).ConfigureAwait(false));
            await Perform(HaServices.Transport(members.Count > 0 ? members[0] : speaker, action)).ConfigureAwait(false);
        }

        public override Task Group(string leader, IReadOnlyList<string> members) =>
            members == null || members.Count == 0 ? Task.CompletedTask : Perform(HaServices.Join(leader, members));

        public override Task Ungroup(string speaker) => Perform(HaServices.Unjoin(speaker));

        // ---- settings picker, tools -------------------------------------------------------------------------------------

        /// <summary>The room only when the registry is already loaded (no extra request); a scene's members from its state.</summary>
        public override async Task<IReadOnlyList<EntityInfo>> Entities()
        {
            var resp = Http.RequireOk(await Rest(() => Transport("GET", Base + "/api/states", Headers(), null, 10_000)).ConfigureAwait(false), "HA states");
            if (!(resp.Json() is List<object> arr)) throw new FormatException("HA states: not a list");
            var reg = registry;
            return arr.Objects()
                .Where(o => Pickable.Contains(HaStates.Domain(o.Str("entity_id"))))
                .Select(o =>
                {
                    var eid = o.Str("entity_id");
                    var raw = RawState.Of(o);
                    return new EntityInfo(eid, raw.Attrs.StrOrNull("friendly_name") ?? eid, reg?.Area(eid), HaStates.SceneMembers(eid, raw), HaStates.Kind(eid));
                })
                .OrderBy(e => e.Name.ToLowerInvariant(), StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>"light.decke_kueche" → "Decke kueche": the object id, readable, until the state brings the friendly name.</summary>
        public override string FallbackName(string id)
        {
            var s = HaStates.ObjectId(id).Replace('_', ' ');
            return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        public override IReadOnlyList<Tool> Tools() => new[]
        {
            new Tool("home_state", "State of Home Assistant entities (e.g. light.living_room), as the Home page shows it.",
                new[] { new ToolParam("entities", "Comma-separated entity ids") }, async a =>
                {
                    var ids = a.Str("entities").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    var outp = new Dictionary<string, object>();
                    foreach (var kv in await States(ids).ConfigureAwait(false)) outp[kv.Key] = kv.Value.Display;
                    return (object)outp;
                }),
            new Tool("home_rooms", "The home's rooms (Home Assistant areas) with their devices' entity ids, in the home's order.", new ToolParam[0], async _ =>
                (object)(await Rooms().ConfigureAwait(false)).Select(r => (object)new Dictionary<string, object>
                {
                    ["id"] = r.Id, ["name"] = r.Name, ["entities"] = r.EntityIds.Cast<object>().ToList(),
                }).ToList()),
        };

        // ---- WebSocket ----------------------------------------------------------------------------------------------------

        HaSocket.Endpoint Endpoint()
        {
            var tok = Token;
            if (tok.Length == 0) return null;
            var b = Base;
            string url;
            if (b.StartsWith("https://", StringComparison.Ordinal)) url = "wss://" + b.Substring(8);
            else if (b.StartsWith("http://", StringComparison.Ordinal)) url = "ws://" + b.Substring(7);
            else return null;
            return new HaSocket.Endpoint(url + "/api/websocket", tok);
        }

        /// <summary>
        /// An https address: the system's validation first (chain and host name, as REST has it), so a publicly trusted
        /// certificate is never pinned and its renewals keep working; one the system does not trust (self-signed on the
        /// LAN) is pinned on first use (like the TV's), and a changed one stops the socket (states then come over REST)
        /// until <c>wsCertSha256</c> is cleared. A certificate that validates clears an old pin (Android d620795). Runs on
        /// the socket thread, which waits for it.
        /// </summary>
        IHaWire OpenWire(HaSocket.Endpoint ep)
        {
            var pinned = S("wsCertSha256");
            var pin = pinned.Length == 0 ? null : pinned;
            var ws = Wire.Wait(WebSocket.Connect(ep.Url, 5000, validate: Tls.SystemOrPinned(pin, fp =>
            {
                if (pin == null) Host.EditSettings(Id, d => { if (d.StrOrNull("wsCertSha256") == null) d["wsCertSha256"] = fp; });
            }, () =>
            {
                if (pin != null) Host.EditSettings(Id, d => d.Remove("wsCertSha256"));
            })));
            return new Wire(ws);
        }

        /// <summary>Core's WebSocket as the socket thread uses it: blocking, like Android's; every failure an <see cref="IOException"/>.</summary>
        sealed class Wire : IHaWire
        {
            const int SendMs = 10_000;
            readonly WebSocket ws;

            public Wire(WebSocket ws) { this.ws = ws; }

            /// <summary>Bounded: a peer that stops reading must not hold the send lock for ever.</summary>
            public void Send(string text)
            {
                var t = ws.SendText(text);
                using (var cts = new CancellationTokenSource())
                {
                    var done = Task.WhenAny(t, Task.Delay(SendMs, cts.Token)).GetAwaiter().GetResult();
                    cts.Cancel();
                    if (done != t)
                    {
                        ws.Close();
                        throw new SocketTimeoutException("Home Assistant: send timed out");
                    }
                }
                Wait(t);
            }

            public string Read(int timeoutMs) => Wait(ws.ReadText(timeoutMs));

            public void Close() => ws.Close();

            /// <summary>[t]'s result on this thread (it is not the UI thread); a failure other than an <see cref="IOException"/> becomes one.</summary>
            public static T Wait<T>(Task<T> t)
            {
                try { return t.GetAwaiter().GetResult(); }
                catch (Exception e) when (!(e is IOException)) { throw new IOException(e.GetType().Name + ": " + e.Message, e); }
            }

            static void Wait(Task t)
            {
                try { t.GetAwaiter().GetResult(); }
                catch (Exception e) when (!(e is IOException)) { throw new IOException(e.GetType().Name + ": " + e.Message, e); }
            }
        }

        static long Now() => System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1000);

        static List<string> Valid(IEnumerable<string> ids) => ids.Where(HaStates.ValidId).Distinct().ToList();
    }
}
