using System.Linq;
using System.Text.RegularExpressions;

namespace Navi.Core.Theming
{
    /// <summary>
    /// The art of a room's views in Zuhause (Android's top-level roomArt in ui/pages/Home.kt, kept here so the
    /// checks run it on the Mac): the design's bedroom or kitchen picture by the room's name, else the page's (living room).
    /// Matched by whole words: a word that starts with a room word ("Schlafzimmer", "Esszimmer", "Kinderzimmer") or ends
    /// with one ("Wohnküche", "Elternschlafzimmer"); never inside a word ("Fitness", "Tessa" are no kitchen). Pure.
    /// </summary>
    public static class RoomArt
    {
        static readonly Regex NonLetters = new Regex(@"[^\p{L}]+", RegexOptions.CultureInvariant);
        static readonly string[] BedStarts = { "schlaf", "bed", "kinder", "gäste", "gaeste", "guest" }, BedEnds = { "schlafzimmer", "bedroom" };
        static readonly string[] KitchenStarts = { "küche", "kueche", "kitchen", "ess", "dining" }, KitchenEnds = { "küche", "kueche", "kitchen" };

        /// <summary>The art name for the room called [name] (null: unknown), or the page's art when no room word matches.</summary>
        public static string Of(Theme th, string name)
        {
            var words = NonLetters.Split((name ?? "").ToLowerInvariant()).Where(w => w.Length > 0).ToList();
            bool Any(string[] starts, string[] ends) =>
                words.Any(w => starts.Any(s => w.StartsWith(s, System.StringComparison.Ordinal)) || ends.Any(e => w.EndsWith(e, System.StringComparison.Ordinal)));
            string art = Any(BedStarts, BedEnds) ? "bedroom" : Any(KitchenStarts, KitchenEnds) ? "kitchen" : null;
            if (art != null && th.Art.ContainsKey(art)) return art;
            return th.Pages.TryGetValue("home", out var page) ? page : null;
        }
    }
}
