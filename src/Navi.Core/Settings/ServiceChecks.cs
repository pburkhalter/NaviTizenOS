using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static Navi.Core.Strings;

namespace Navi.Core.Settings
{
    /// <summary>
    /// „Dienste prüfen“ (Tizen, Einstellungen → Dienste &amp; Zugänge): every plugin that is set up and serves a page runs
    /// its read-only check (<see cref="IPlugin.Check"/>: it never changes anything); the answers
    /// ("erreichbar" or the error in plain words, secrets scrubbed) stay for the process and show on the plugins' rows.
    /// </summary>
    public static class ServiceChecks
    {
        static readonly object sync = new object();
        static Dictionary<string, string> results = new Dictionary<string, string>();
        static bool running;

        /// <summary>The last check's answer for plugin [id], "" when it was not checked.</summary>
        public static string Of(string id)
        {
            lock (sync) return results.TryGetValue(id, out var r) ? r : "";
        }

        /// <summary>Checks the serving plugins off the main thread; [done] runs on the main thread when the answers are in.</summary>
        public static void Run(Action done)
        {
            lock (sync)
            {
                if (running) return;
                running = true;
            }
            Task.Run(async () =>
            {
                var answers = new Dictionary<string, string>();
                try
                {
                    // Only plugins that are set up: the others' checks would not contact anything (or only say "no token").
                    var plugins = new IPlugin[] { PluginRegistry.Home(), PluginRegistry.Media() }.Concat(PluginRegistry.MusicServices())
                        .Concat(PluginRegistry.Games()).Concat(PluginRegistry.Sources()).Concat(new IPlugin[] { PluginRegistry.LiveTv() })
                        .Where(p => p != null && p.Status().Ready && PluginRegistry.All.Contains(p)).Distinct().ToList();
                    await Task.WhenAll(plugins.Select(async p =>
                    {
                        // The check's own line is English (for the developer endpoint); the row says "reachable" or the error.
                        string r;
                        try { await p.Check().ConfigureAwait(false); r = T("settings.check_reachable"); }
                        catch (Exception e) { r = PluginRegistry.Scrub(Net.Errors.Text(e)); }
                        lock (answers) answers[p.Id] = r;
                    })).ConfigureAwait(false);
                }
                finally
                {
                    lock (sync)
                    {
                        results = answers;
                        running = false;
                    }
                    Bg.Post(done);
                }
            });
        }
    }
}
