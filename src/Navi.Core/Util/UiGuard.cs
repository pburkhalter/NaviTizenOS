using System;
using System.Diagnostics;

namespace Navi.Core.Util
{
    /// <summary>
    /// Finds what holds the UI thread (owner 2026-11-27: „Laden von Informationen immer unabhängig vom UI in einem eigenen
    /// Thread … Wir wollen keine Lags“): a section of main-thread work that takes longer than <see cref="SlowMs"/> (a frame
    /// at 60 Hz) is reported with its origin — a post's or delayed run's method, a key, a config listener's owner, a cache
    /// answer's kind, a prebuild step — and the app keeps a count, the longest and the last time per origin (/diag
    /// `slowUi`, /perf since its reset). Two timestamps per section and nothing else unless it was slow; a slow section
    /// inside another one is reported by both (the inner one names the culprit). Called on the main thread.
    /// </summary>
    public static class UiGuard
    {
        public const double SlowMs = 16;

        /// <summary>Where slow sections go (the app's Diag); nothing by default (checks, the service).</summary>
        public static Action<string, double> Report = (_, __) => { };

        public static long Start() => Stopwatch.GetTimestamp();

        public static double Ms(long t0) => (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

        /// <summary>The section that began at [t0] ends: reported as [origin] when it was slow.</summary>
        public static void Done(long t0, string origin)
        {
            double ms = Ms(t0);
            if (ms > SlowMs) Report(origin, ms);
        }

        /// <summary>The same with [origin]'s text made only when it was slow.</summary>
        public static void Done(long t0, Func<string> origin)
        {
            double ms = Ms(t0);
            if (ms > SlowMs) Report(origin(), ms);
        }

        /// <summary>The section of running [d] ends: reported under the method that wrote it (<see cref="Name"/>).</summary>
        public static void Done(long t0, Delegate d)
        {
            double ms = Ms(t0);
            if (ms > SlowMs) Report(Name(d), ms);
        }

        static readonly System.Collections.Generic.Dictionary<string, int> failures = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>
        /// A callback of [origin] threw (the app catches it: an exception leaving a native callback ends a Tizen app):
        /// how many times [origin] failed so far, this one included.
        /// </summary>
        public static int Failed(string origin)
        {
            lock (failures)
            {
                failures.TryGetValue(origin ?? "?", out int n);
                return failures[origin ?? "?"] = n + 1;
            }
        }

        /// <summary>Whether the [n]th failure of an origin is noted: the first three, then every thousandth (a loop that throws each frame).</summary>
        public static bool Noted(int n) => n <= 3 || n % 1000 == 0;

        /// <summary>
        /// A delegate as "Type.Method": a lambda's compiler names (`&lt;&gt;c__DisplayClass4_0`, `&lt;Load&gt;b__0`) become the
        /// type and the method it was written in ("LibraryPage.Load").
        /// </summary>
        public static string Name(Delegate d)
        {
            if (d == null) return "?";
            var m = d.Method;
            var t = m.DeclaringType;
            while (t != null && t.Name.StartsWith("<", StringComparison.Ordinal) && t.DeclaringType != null) t = t.DeclaringType;
            string method = m.Name;
            if (method.StartsWith("<", StringComparison.Ordinal))
            {
                int end = method.IndexOf('>');
                if (end > 1) method = method.Substring(1, end - 1);
            }
            return (t?.Name ?? "?") + "." + method;
        }
    }
}
