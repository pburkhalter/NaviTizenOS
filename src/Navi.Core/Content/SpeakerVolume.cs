using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Content
{
    /// <summary>
    /// The speakers' volume and a group's state (owner 2026-11-29, on the box; Android's content/SpeakerVolume.kt, 37f2404):
    /// a step moves to the next multiple of 5 (from 7: up 10, down 5; from 10: 15 and 5); a group shows its quietest
    /// member's volume and a change sets every member to the new value, so the group stays aligned; a group plays when any
    /// member plays. Pure (CoreCheck's SpeakerVolumeChecks).
    /// </summary>
    public static class SpeakerVolume
    {
        public const int StepSize = 5;

        /// <summary>One step [up] or down from [current], on the multiples of <see cref="StepSize"/>, within 0–100.</summary>
        public static int Step(int current, bool up)
        {
            int c = Math.Max(0, Math.Min(100, current));
            int r = c % StepSize;
            int b = c - r;
            int to = r == 0 ? b + (up ? StepSize : -StepSize) : up ? b + StepSize : b;
            return Math.Max(0, Math.Min(100, to));
        }

        /// <summary>
        /// The speakers a volume of [s] stands for: a group's members; a speaker that plays with others (its Sonos group,
        /// leader first) all of them when [together]; else itself.
        /// </summary>
        public static IReadOnlyList<string> Members(Speaker s, IReadOnlyDictionary<string, EntityState> states, bool together = false)
        {
            if (s.Group) return s.Members;
            if (together && states.TryGetValue(s.Id, out var st) && st?.Media?.Grouped.Count > 1) return st.Media.Grouped;
            return new[] { s.Id };
        }

        /// <summary>The volume [ids] show together: the quietest one's (null when none is known).</summary>
        public static int? Of(IEnumerable<string> ids, IReadOnlyDictionary<string, EntityState> states)
        {
            var levels = ids.Select(id => states.TryGetValue(id, out var s) ? s?.Level : null).Where(l => l != null).Select(l => l.Value).ToList();
            return levels.Count == 0 ? (int?)null : levels.Min();
        }

        /// <summary>The state that stands for [s]: a group's first member that plays (else its first member's, else its own).</summary>
        public static EntityState State(Speaker s, IReadOnlyDictionary<string, EntityState> states)
        {
            states.TryGetValue(s.Id, out var own);
            if (!s.Group) return own;
            var m = s.Members.Select(id => states.TryGetValue(id, out var x) ? x : null).Where(x => x != null).ToList();
            return m.FirstOrDefault(x => x.Media?.Playing == true) ?? m.FirstOrDefault() ?? own;
        }

        /// <summary>Whether [s] plays (a group: any member).</summary>
        public static bool Playing(Speaker s, IReadOnlyDictionary<string, EntityState> states) =>
            s.Group ? s.Members.Any(id => states.TryGetValue(id, out var x) && x?.Media?.Playing == true)
                : states.TryGetValue(s.Id, out var st) && st?.Media?.Playing == true;
    }
}
