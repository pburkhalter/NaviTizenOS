using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Navi
{
    /// <summary>
    /// Compiles Navi's own methods on a worker before the UI thread first calls them (perf round 2026-12-05). The Q60R's
    /// /diag showed the first build of a page or a first answer's bind at 60–320 ms where the Mac preview, counting the
    /// same views and labels, needs a few: one-time costs that follow how much code of its own a page has (Spielen,
    /// Zuhause, Einstellungen, Apps: their own classes) rather than how many views it makes — the JIT of ARM code on the UI
    /// thread (the TV's install-time AOT, `prefer_dotnet_aot`, shortened the cold start by less than 0.2 s). Here every
    /// method and constructor of Navi.dll and Navi.Core.dll is prepared (<see cref="RuntimeHelpers.PrepareMethod"/>) on a
    /// thread below normal priority, the pages' code first; a method the UI thread needs meanwhile is compiled there as
    /// before. Precompiled code is only looked up. /diag notes how many and how long (`jit: …`).
    /// </summary>
    static class JitWarm
    {
        static int started;

        public static void Start()
        {
            if (Interlocked.Exchange(ref started, 1) != 0) return;
            new Thread(Run) { IsBackground = true, Name = "navi-jit", Priority = ThreadPriority.BelowNormal }.Start();
        }

        static void Run()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int done = 0, failed = 0;
            try
            {
                // The UI's assembly first (the pages, the kit), then the core's (repositories, plugins, models).
                foreach (var asm in new[] { typeof(JitWarm).Assembly, typeof(Navi.Core.Config).Assembly })
                {
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                    // The pages and their pieces before the rest (they are built ahead first).
                    foreach (var t in types.OrderBy(Rank))
                    {
                        if (t.IsInterface || t.IsGenericTypeDefinition || t.ContainsGenericParameters) continue;
                        // The service's API server and phone page: the UI process uses little of it (memory for code it never runs).
                        if ((t.Namespace ?? "").StartsWith("Navi.Core.Api", StringComparison.Ordinal)) continue;
                        MethodBase[] methods;
                        try
                        {
                            const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                            methods = t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)).ToArray();
                        }
                        catch (Exception) { failed++; continue; }
                        foreach (var m in methods)
                        {
                            if (m.IsAbstract || m.ContainsGenericParameters || (m.Attributes & MethodAttributes.PinvokeImpl) != 0) continue;
                            try { RuntimeHelpers.PrepareMethod(m.MethodHandle); done++; }
                            catch (Exception) { failed++; }
                        }
                    }
                }
            }
            catch (Exception e) { Diag.Note("jit: " + e.GetType().Name + " " + e.Message); }
            Diag.Note($"jit: {done} methods prepared in {sw.ElapsedMilliseconds} ms ({failed} skipped) @{Diag.SinceStartMs:F0}");
        }

        /// <summary>The order: the pages' namespaces, then the kit and the hosts, then the rest.</summary>
        static int Rank(Type t)
        {
            var ns = t.Namespace ?? "";
            if (ns == "Navi.Pages" || ns == "Navi.Focus" || ns == "Navi.Start") return 0;
            if (ns == "Navi.Kit" || ns == "Navi.Stack" || ns == "Navi") return 1;
            if (ns.StartsWith("Navi.Core.Content", StringComparison.Ordinal) || ns.StartsWith("Navi.Core.Settings", StringComparison.Ordinal)) return 2;
            return 3;
        }
    }
}
