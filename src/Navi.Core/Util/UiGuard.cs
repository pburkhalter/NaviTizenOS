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
        /// <summary>
        /// A section longer than this is reported: a frame at 60 Hz. The Mac preview may lower it (NAVI_SLOW_MS, e.g. 4: the
        /// Mac is 3–5× faster than the Q60R, so a 4 ms section there is one the TV feels).
        /// </summary>
        public static double SlowMs = 16;

        /// <summary>Where slow sections go (the app's Diag); nothing by default (checks, the service).</summary>
        public static Action<string, double> Report = (_, __) => { };

        public static long Start()
        {
            long t = Stopwatch.GetTimestamp();
            if (Cost == null) return t;
            lock (costAt)
            {
                if (costAt.Count > 4096) costAt.Clear(); // sections whose Done never came (an exception between)
                while (costAt.ContainsKey(t)) t++;
                costAt[t] = Cost();
            }
            return t;
        }

        public static double Ms(long t0) => (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

        /// <summary>The section that began at [t0] ends: reported as [origin] when it was slow.</summary>
        public static void Done(long t0, string origin)
        {
            double ms = Ms(t0);
            if (ms > SlowMs) Report(origin, ms);
            if (Cost != null && Costly(t0) is double c) ReportCost(origin, c);
        }

        /// <summary>The same with [origin]'s text made only when it was slow.</summary>
        public static void Done(long t0, Func<string> origin)
        {
            double ms = Ms(t0);
            if (ms > SlowMs) Report(origin(), ms);
            if (Cost != null && Costly(t0) is double c) ReportCost(origin(), c);
        }

        /// <summary>The section of running [d] ends: reported under the method that wrote it (<see cref="Name"/>).</summary>
        public static void Done(long t0, Delegate d)
        {
            double ms = Ms(t0);
            if (ms > SlowMs) Report(Name(d), ms);
            if (Cost != null && Costly(t0) is double c) ReportCost(Name(d), c);
        }

        // ---- the Mac preview's estimate of the TV's cost ----------------------------------------------------------------

        /// <summary>
        /// The Mac preview only (null elsewhere): the work given to DALi so far (views, labels, texts, pictures made or set,
        /// counted by the preview's stand-in) as the Q60R's milliseconds, a cumulative sum. The Mac's own times are no guide
        /// to the TV's (a page the Mac builds in 3 ms took the Q60R 316 ms: DALi's label layout and view making on the TV's
        /// event thread), the counts are: every section is also reported by its estimate (<see cref="ReportCost"/>).
        /// </summary>
        public static Func<double> Cost;

        /// <summary>Where sections whose estimated TV cost is over <see cref="CostMs"/> go (the preview's /diag `tvCost`).</summary>
        public static Action<string, double> ReportCost = (_, __) => { };

        /// <summary>A section estimated over this on the TV is reported (half a 50 Hz frame of the fairy's).</summary>
        public static double CostMs = 10;

        static readonly System.Collections.Generic.Dictionary<long, double> costAt = new System.Collections.Generic.Dictionary<long, double>();

        /// <summary>The estimated TV cost of the section that began at [t0] when it is over <see cref="CostMs"/>, else null.</summary>
        static double? Costly(long t0)
        {
            double at;
            lock (costAt)
            {
                if (!costAt.TryGetValue(t0, out at)) return null;
                costAt.Remove(t0);
            }
            double c = Cost() - at;
            return c > CostMs ? c : (double?)null;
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
