using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Content
{
    /// <summary>
    /// The Apps page's rules without the platform (Android's content/AppsModel.kt, owner 2026-12-04; CoreCheck's
    /// AppsModelChecks): which apps show in which order, moving one, and what the launches Navi made say („Zuletzt
    /// geöffnet“, „Diese Woche 4×“, the apps used last).
    /// </summary>
    public static class AppsModel
    {
        /// <summary>Launch times kept per app: the last <see cref="KeepDays"/> days, at most <see cref="Keep"/>.</summary>
        public const int Keep = 40;
        public const int KeepDays = 30;
        const long Day = 86_400_000L;

        /// <summary>
        /// The page's apps: [installed] (in their own order, the list's) without [hidden], those in the owner's [order] first
        /// in that order, every other one (a new app) after them in [installed]'s order. Duplicates go.
        /// </summary>
        public static List<string> Arrange(IReadOnlyList<string> installed, IReadOnlyList<string> order, ICollection<string> hidden)
        {
            var shown = installed.Where(p => !hidden.Contains(p)).Distinct().ToList();
            var set = new HashSet<string>(shown);
            var first = order.Where(set.Contains).Distinct().ToList();
            var known = new HashSet<string>(first);
            return first.Concat(shown.Where(p => !known.Contains(p))).ToList();
        }

        /// <summary>[list] with the entry at [from] moved to [to] (both clamped to the list).</summary>
        public static List<T> Move<T>(IReadOnlyList<T> list, int from, int to)
        {
            var outp = list.ToList();
            if (outp.Count == 0 || from < 0 || from >= outp.Count) return outp;
            var v = outp[from];
            outp.RemoveAt(from);
            outp.Insert(System.Math.Max(0, System.Math.Min(to, outp.Count)), v);
            return outp;
        }

        /// <summary>
        /// The order to store after the page showed [shown] in a new order: [shown]'s, then what [stored] had of apps the page
        /// does not show now (hidden or uninstalled ones keep their place for when they come back, at the end).
        /// </summary>
        public static List<string> StoreOrder(IReadOnlyList<string> shown, IReadOnlyList<string> stored) =>
            shown.Concat(stored.Where(p => !shown.Contains(p))).ToList();

        /// <summary>[times] with a launch at [now]: only the last <see cref="KeepDays"/> days, at most <see cref="Keep"/>, newest last.</summary>
        public static List<long> Record(IReadOnlyList<long> times, long now)
        {
            var l = times.Where(t => now - t < KeepDays * Day).Concat(new[] { now }).ToList();
            return l.Skip(System.Math.Max(0, l.Count - Keep)).ToList();
        }

        /// <summary>Launches of the last seven days before [now].</summary>
        public static int Week(IReadOnlyList<long> times, long now) => times.Count(t => now - t >= 0 && now - t < 7 * Day);

        /// <summary>The apps of [shown] launched last, newest first, at most [n] (never-launched ones not at all).</summary>
        public static List<string> Recent(IReadOnlyDictionary<string, IReadOnlyList<long>> launches, IReadOnlyList<string> shown, int n) =>
            shown.Where(p => launches.TryGetValue(p, out var t) && t.Count > 0)
                .Select(p => (p, at: launches[p].Max()))
                .OrderByDescending(x => x.at)
                .Take(n).Select(x => x.p).ToList();
    }
}
