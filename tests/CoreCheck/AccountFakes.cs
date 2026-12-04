using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Plugins.Spotify;

/// <summary>
/// The launcher side for the account plugins' checks (Spotify, PlayStation, Nintendo, Samsung TV; Android's Fakes.kt):
/// config and secrets in memory, app starts and Navi's return recorded, and Spotify's Web API answered from fixtures
/// (tests/CoreCheck/Fixtures/spotify, recorded shapes with invented values). Nothing here touches a network.
/// </summary>
static class AccountFakes
{
    /// <summary>A plugin host in memory (Android's FakeHost).</summary>
    public sealed class Host : IPluginHost
    {
        readonly Dictionary<string, Dictionary<string, object>> sections = new Dictionary<string, Dictionary<string, object>>();
        Config config;
        public readonly Dictionary<string, string> Secrets = new Dictionary<string, string>();
        public readonly List<string> Logs = new List<string>();
        public readonly List<string> Launched = new List<string>();
        public int Returns;

        /// <summary>The live section of [pluginId] (Android's settings(id)).</summary>
        public Dictionary<string, object> Settings(string pluginId)
        {
            if (!sections.TryGetValue(pluginId, out var s)) sections[pluginId] = s = new Dictionary<string, object>();
            return s;
        }

        public object Setting(string pluginId, string key) => Settings(pluginId).TryGetValue(key, out var v) ? v : null;

        public void SetSetting(string pluginId, string key, object value)
        {
            if (value == null) Settings(pluginId).Remove(key); else Settings(pluginId)[key] = value;
        }

        public void EditSettings(string pluginId, Action<Dictionary<string, object>> block)
        {
            var copy = new Dictionary<string, object>(Settings(pluginId));
            block(copy);
            sections[pluginId] = copy;
        }

        public string Secret(string name) => Secrets.TryGetValue(name, out var v) ? v : "";

        public void SetSecret(string name, string value)
        {
            if (string.IsNullOrEmpty(value)) Secrets.Remove(name); else Secrets[name] = value;
        }

        public string FreshSecret(string name) => Secret(name);

        /// <summary>A real config in this run's temporary folder, made on first use (box.source and the like).</summary>
        public Config Config
        {
            get
            {
                if (config == null)
                {
                    var dir = Path.Combine(Check.Dir, "accounts-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(dir);
                    config = Config.Load(dir, Log);
                }
                return config;
            }
        }

        /// <summary>Navi's address (a public https name; a check sets the TV's LAN address for the loopback redirect).</summary>
        public string BaseUrl { get; set; } = "https://navi.example";
        public string PhoneSetupUrl(string pluginId) => BaseUrl + "/setup#" + pluginId;
        public void Log(string text) { lock (Logs) Logs.Add(text); }
        public void LaunchInBackground(string appId, long returnAfterMs) => Launched.Add(appId);
        public void ReturnToNavi() => Returns++;
        public AppRun AppState(string appId) => AppRun.Missing;
        public void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra) => Launched.Add(appId);
        /// <summary>The library's active account a check lends (Android's FakeHost.libraryAccount), "" = none.</summary>
        public string LibraryAccount { get; set; } = "";
        /// <summary>The codes approved (<see cref="ApproveLibraryLogin"/>), and whether it approves.</summary>
        public readonly List<string> Approved = new List<string>();
        public bool Approves { get; set; }
        public System.Threading.Tasks.Task<bool> ApproveLibraryLogin(string code) { Approved.Add(code); return System.Threading.Tasks.Task.FromResult(Approves); }
    }

    /// <summary>Spotify for the checks (Android's FakeNet): answers per "METHOD /path" in order (the last answer repeats) and records every call.</summary>
    public sealed class Net : ITransport
    {
        public sealed class Call
        {
            public string Method { get; }
            public string Url { get; }
            public string Body { get; }
            public IDictionary<string, string> Headers { get; }
            public string Path { get; }
            /// <summary>Decoded query parameters.</summary>
            public Dictionary<string, string> Query { get; } = new Dictionary<string, string>();

            public Call(string method, string url, string body, IDictionary<string, string> headers)
            {
                Method = method; Url = url; Body = body; Headers = headers;
                var u = new Uri(url);
                Path = u.AbsolutePath;
                foreach (var kv in u.Query.TrimStart('?').Split('&').Where(x => x.Length > 0))
                {
                    int eq = kv.IndexOf('=');
                    string Dec(string s) => Uri.UnescapeDataString(s.Replace('+', ' '));
                    Query[Dec(eq < 0 ? kv : kv.Substring(0, eq))] = eq < 0 ? "" : Dec(kv.Substring(eq + 1));
                }
            }

            public string Q(string key) => Query.TryGetValue(key, out var v) ? v : null;
            public Dictionary<string, object> Json() => (Dictionary<string, object>)Navi.Core.Json.Parse(Body);
            public override string ToString() => Method + " " + Url;
        }

        public readonly List<Call> Calls = new List<Call>();
        readonly Dictionary<string, Queue<Reply>> routes = new Dictionary<string, Queue<Reply>>();
        readonly Dictionary<string, Func<Call, Reply>> servers = new Dictionary<string, Func<Call, Reply>>();

        /// <summary>The answers to "[method] [path]" from now on (replaces earlier ones).</summary>
        public void On(string method, string path, params Reply[] replies) => routes[method + " " + path] = new Queue<Reply>(replies);

        /// <summary>Answers "[method] [path]" from the request itself (e.g. its offset and limit).</summary>
        public void Serve(string method, string path, Func<Call, Reply> answer) => servers[method + " " + path] = answer;

        /// <summary>Calls to the Web API (not the token endpoint).</summary>
        public List<Call> Api => Calls.Where(c => c.Path.StartsWith("/v1/")).ToList();

        public List<Call> Of(string method, string path) => Calls.Where(c => c.Method == method && c.Path == path).ToList();

        public Task<Reply> Request(string method, string url, IDictionary<string, string> headers, byte[] body, string contentType)
        {
            var c = new Call(method, url, body == null ? null : Encoding.UTF8.GetString(body), new Dictionary<string, string>(headers));
            Calls.Add(c);
            if (servers.TryGetValue(method + " " + c.Path, out var serve)) return Task.FromResult(serve(c));
            if (!routes.TryGetValue(method + " " + c.Path, out var q)) throw new InvalidOperationException("unexpected request: " + c);
            return Task.FromResult(q.Count > 1 ? q.Dequeue() : q.Peek());
        }
    }

    public static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(Check.Repo, "tests/CoreCheck/Fixtures/spotify", name));

    /// <summary>A fixture as a JSON object, to change before it is served.</summary>
    public static Dictionary<string, object> FixtureJson(string name) => (Dictionary<string, object>)Json.Parse(Encoding.UTF8.GetString(Fixture(name)));

    public static Reply Ok(string fixture) => new Reply(200, Fixture(fixture));

    public static Reply Ok(Dictionary<string, object> json) => new Reply(200, Encoding.UTF8.GetBytes(Json.Write(json)));

    public static Reply Status(int code, long? retryAfterS = null) => new Reply(code, Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object>
    {
        ["error"] = new Dictionary<string, object> { ["status"] = code, ["message"] = "test" },
    })), retryAfterS);

    public static readonly Reply NoContent = new Reply(204, new byte[0]);

    static Dictionary<string, object> O(params (string k, object v)[] kv) => kv.ToDictionary(p => p.k, p => p.v);

    /// <summary>A generated page of [n] simplified tracks (offset paging), for paging checks.</summary>
    public static Dictionary<string, object> TrackPage(string prefix, int offset, int n, int total) => O(("total", total), ("offset", offset), ("limit", n),
        ("items", Enumerable.Range(offset, n).Select(i => (object)O(("id", prefix + i), ("name", "Track " + i), ("type", "track"),
            ("uri", "spotify:track:" + prefix + i), ("duration_ms", 100_000 + i), ("is_local", false),
            ("artists", new List<object> { O(("id", "art2"), ("name", "Various Inventions")) }))).ToList()));

    /// <summary>
    /// A generated playlist of [total] entries served by offset and limit; entries where [localAt] is true are local files
    /// (left out by the plugin). Track ids are "pl" + the entry's position.
    /// </summary>
    public static Func<Net.Call, Reply> PlaylistServer(int total, Func<int, bool> localAt) => c =>
    {
        int offset = int.Parse(c.Q("offset")), limit = int.Parse(c.Q("limit"));
        var items = new List<object>();
        for (int i = offset; i < Math.Min(total, offset + limit); i++)
        {
            var tr = O(("type", "track"), ("id", "pl" + i), ("name", "Entry " + i), ("duration_ms", 120_000),
                ("uri", localAt(i) ? "spotify:local:a:b:Entry+" + i + ":120" : "spotify:track:pl" + i),
                ("artists", new List<object> { O(("name", "Invented Band"), ("uri", "spotify:artist:art1")) }),
                ("album", O(("name", "Nordlicht"), ("images", new List<object>()))));
            items.Add(O(("is_local", localAt(i)), ("item", tr)));
        }
        return Ok(O(("total", total), ("items", items)));
    };

    /// <summary>A generated page of [n] saved albums without tracks.</summary>
    public static Dictionary<string, object> AlbumPage(int offset, int n, int total) => O(("total", total), ("offset", offset), ("limit", n),
        ("items", Enumerable.Range(offset, n).Select(i => (object)O(("added_at", "2026-01-01T00:00:00Z"), ("album", O(
            ("id", "galb" + i), ("name", "Album " + i), ("uri", "spotify:album:galb" + i), ("total_tracks", 10),
            ("release_date", "2020"), ("images", new List<object>()),
            ("artists", new List<object> { O(("id", "art2"), ("name", "Various Inventions")) }))))).ToList()));

    /// <summary>A devices answer of (id, name, type), none active.</summary>
    public static Reply Devices(params (string id, string name, string type)[] d) => Ok(O(("devices",
        d.Select(x => (object)O(("id", x.id), ("name", x.name), ("type", x.type), ("is_active", false))).ToList())));
}
