using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Content
{
    /// <summary>
    /// Zuhause's favourites as a list (Android's content/HomeFavorites.kt; config home.favorites, docs/design.md →
    /// Zuhause favourites): entity ids of devices and scenes in the owner's order, at most <see cref="Max"/>. Pure list
    /// operations; <see cref="HomeRepo"/> reads and stores them.
    /// </summary>
    public static class HomeFavorites
    {
        /// <summary>One row of tiles on Zuhause (06): six fit the content width.</summary>
        public const int Max = 6;

        /// <summary>What <see cref="Add"/> did.</summary>
        public enum Added { Added, Already, Full }

        /// <summary>The stored list made valid: no blanks, no duplicates, at most <see cref="Max"/> (the first ones win).</summary>
        public static IReadOnlyList<string> Normalize(IEnumerable<string> list) =>
            list.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Take(Max).ToList();

        /// <summary>[id] appended (a new favourite comes last), unless it is one already or the list is full.</summary>
        public static (IReadOnlyList<string> List, Added Result) Add(IReadOnlyList<string> list, string id)
        {
            if (list.Contains(id)) return (list, Added.Already);
            if (list.Count >= Max) return (list, Added.Full);
            return (list.Concat(new[] { id }).ToList(), Added.Added);
        }

        public static IReadOnlyList<string> Remove(IReadOnlyList<string> list, string id) => list.Where(s => s != id).ToList();

        /// <summary>The favourite at [from] moved to [to] (clamped to the list); the others keep their order.</summary>
        public static IReadOnlyList<string> Move(IReadOnlyList<string> list, int from, int to)
        {
            if (from < 0 || from >= list.Count) return list;
            int t = Math.Max(0, Math.Min(to, list.Count - 1));
            if (t == from) return list;
            var output = list.ToList();
            var item = output[from];
            output.RemoveAt(from);
            output.Insert(t, item);
            return output;
        }
    }
}
