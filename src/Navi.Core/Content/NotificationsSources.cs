using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Authentication;
using System.Threading.Tasks;
using Navi.Core.Navigation;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// „Jetzt verfügbar“ (owner 2026-12-04; Android's RequestsSource, 1f2ae65): the request service
    /// (<see cref="RequestsRepo.Service"/>: Seerr, or the demo's) asked for the requests in the library now. Requests are
    /// approved by the server itself, so nothing else of them is told.
    /// </summary>
    static class RequestsSource
    {
        /// <summary>What one poll found: [SeesAll] whether everyone's requests were asked, [Requests] null when the service failed.</summary>
        public sealed class Found
        {
            public readonly bool SeesAll;
            public readonly IReadOnlyList<MediaRequest> Requests;
            public Found(bool seesAll, IReadOnlyList<MediaRequest> requests) { SeesAll = seesAll; Requests = requests; }
        }

        /// <summary>
        /// [service]'s available requests, everyone's when the login may see them; titles are named only for ids [named] wants
        /// (not at a baseline, not for those handled before). A worker.
        /// </summary>
        public static async Task<Found> Fetch(IMediaRequests service, Func<int, bool> named)
        {
            try
            {
                bool all = await service.SeesAllRequests().ConfigureAwait(false);
                return new Found(all, await service.AvailableRequests(all, named).ConfigureAwait(false));
            }
            catch (Exception e)
            {
                PluginRegistry.Log("notify: requests: " + e.GetBaseException().Message);
                return new Found(false, null);
            }
        }
    }

    /// <summary>
    /// „Dienste“ (owner 2026-12-04; Android's ServiceProblems, 1f2ae65): problems of services that are configured and used,
    /// never of one not set up: a login that ran out (the plugin's own word, <see cref="PluginStatus.Short"/>'s
    /// <c>plugin.short.login_expired</c>) and a server that gives no answer at all (the media library, the home, the request
    /// service: one plain request to its address, any answer counts). The TVs and consoles are left out: they sleep. A
    /// problem goes by itself at the next check once the service is back. Tizen has no remote access of its own (Android's
    /// Tunnel, „Fernzugang getrennt“).
    /// </summary>
    public static class ServiceProblems
    {
        public const string Demo = "demo-home";
        const int ProbeMs = 4000;

        /// <summary>A service to report or to probe: [Kind] known without the network, else [Address] to probe (unreachable).</summary>
        public sealed class Probe
        {
            public readonly string Id, Service, Area, SetupRoute, Address;
            public readonly ProblemKind? Kind;
            public readonly bool Library;
            public Probe(string id, ProblemKind? kind, string service, string area, string setupRoute, string address = null, bool library = false)
            { Id = id; Kind = kind; Service = service; Area = area; SetupRoute = setupRoute; Address = address; Library = library; }

            public ServiceProblem Problem(long since) => new ServiceProblem(Id, Kind ?? ProblemKind.Unreachable, Service, Area, since, SetupRoute, Library);
        }

        /// <summary>The probes from the plugins' states (cheap: their status and config).</summary>
        public static List<Probe> Collect()
        {
            var outp = new List<Probe>();
            var cfg = PluginRegistry.Config;
            if (cfg == null) return outp;
            // `ui.demo`: one made-up problem, so the list shows its „Dienste“ (the demo home is never really down).
            if (cfg.Demo) outp.Add(new Probe(Demo, ProblemKind.Unreachable, "Home Assistant", AreaTitle("home"), null));
            var expired = T("plugin.short.login_expired");
            var media = PluginRegistry.RealMedia();
            foreach (var p in PluginRegistry.All)
            {
                PluginStatus st;
                try { st = p.Status(); } catch (Exception) { continue; }
                if (!st.Ready && st.Short == expired) { outp.Add(new Probe(p.Id, ProblemKind.Login, p.Name, AreaOf(p), Routes.Setup(p))); continue; }
                bool served = ReferenceEquals(p, media) || p is IHomeControl || p is IMediaRequests;
                if (st.Ready && served && AddressOf(cfg, p) is string a)
                    outp.Add(new Probe(p.Id, null, p.Name, AreaOf(p), null, a, library: p is IMediaLibrary));
            }
            return outp;
        }

        /// <summary>The problems among [probes] ([reach]: whether an address answers; the probes run at once). A worker.</summary>
        public static async Task<List<Probe>> Check(IReadOnlyList<Probe> probes, Func<string, Task<bool>> reach = null)
        {
            reach = reach ?? Reachable;
            var asked = probes.Select(async p => p.Kind != null || (p.Address != null && !await reach(p.Address).ConfigureAwait(false))).ToList();
            var down = await Task.WhenAll(asked).ConfigureAwait(false);
            return probes.Where((p, i) => down[i]).ToList();
        }

        /// <summary>Whether [url] gives any answer (a status, a redirect, even a refused TLS): only no answer at all is down.</summary>
        public static async Task<bool> Reachable(string url)
        {
            try
            {
                await Http.Request("GET", url, timeoutMs: ProbeMs, maxBytes: 64 * 1024, followRedirects: false).ConfigureAwait(false);
                return true;
            }
            catch (Exception e) { return !Unreachable(e); }
        }

        /// <summary>No answer at all: anything but a TLS handshake the server answered (Android's Errors.unreachable).</summary>
        public static bool Unreachable(Exception e)
        {
            for (var x = e; x != null; x = x.InnerException)
                if (x is AuthenticationException) return false;
            return true;
        }

        /// <summary>The first address field's value of [p] (its server), or null.</summary>
        static string AddressOf(Config cfg, IPlugin p)
        {
            var s = cfg.PluginSection(p.Id);
            foreach (var f in p.Fields.Where(f => f.Address))
                if (s.Str(f.Key).Trim() is string v && v.StartsWith("http", StringComparison.Ordinal)) return v;
            return null;
        }

        /// <summary>The part of Navi a plugin serves, in the UI's words („Zuhause“, „Ansehen“).</summary>
        static string AreaOf(IPlugin p)
        {
            if (p is IMediaRequests) return T("watch.tab.requests");
            if (p is IMediaLibrary) return AreaTitle(Nav.Watch);
            if (p is IHomeControl) return AreaTitle("home");
            if (p is IMusicService) return AreaTitle("music");
            if (p is IGameService) return AreaTitle("play");
            return "";
        }

        static string AreaTitle(string key) => Nav.Get(key)?.Title?.Invoke() ?? "";
    }
}
