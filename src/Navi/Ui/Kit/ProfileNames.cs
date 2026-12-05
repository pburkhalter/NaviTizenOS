using System.Linq;
using Navi.Core.Content;
using static Navi.Text;

namespace Navi.Kit
{
    /// <summary>
    /// Android's top-level helpers of ProfilesPage.kt: a profile's name and initial, for the profile pages of every design
    /// and the header's profile tool (Klar's, Fokus's and the full-screen Start's).
    /// </summary>
    static class ProfileNames
    {
        /// <summary>The name a profile shows: its name in Navi (<see cref="Profiles.DisplayName"/>), the guest's „Gast“.</summary>
        public static string NameOf(Profiles.Profile p) => p.Guest ? T("profiles.guest") : p.Name;

        /// <summary>
        /// The header's profile tool (every design's and the full-screen Start's): the active profile's initial while there
        /// are several (I1), else "" (the person glyph).
        /// </summary>
        public static string ActiveInitial()
        {
            var p = Profiles.Known;
            var active = Profiles.Active();
            var f = p.Count < 2 ? null : p.FirstOrDefault(x => x.Id == active);
            return f == null ? "" : InitialOf(f);
        }

        /// <summary>A profile's initial: the first letter of its name (the guest's „G“ of „Gast“).</summary>
        public static string InitialOf(Profiles.Profile p)
        {
            var n = NameOf(p).Trim();
            return n.Length == 0 ? "" : n.Substring(0, 1).ToUpperInvariant();
        }
    }
}
