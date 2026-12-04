using System.Collections.Generic;
using System.Linq;

namespace Navi.Core
{
    // The Apps page (owner 2026-12-04, Android 1f2ae65: Apps left Ansehen and is a page of its own between Spielen and
    // Zuhause): its order and the apps „Ausblenden“ took off it. One order per TV, not per profile (Android: per box).
    public sealed partial class Config
    {
        /// <summary>
        /// The Apps page's order (`apps.order`): app ids; apps not in it follow in the list's order
        /// (<see cref="Content.AppsModel.Arrange"/>).
        /// </summary>
        public List<string> AppsOrder
        {
            get => StringList("apps", "order");
            set => Put("apps", "order", (value ?? new List<string>()).Select(x => (object)x).ToList());
        }

        /// <summary>The apps „Ausblenden“ took off the Apps page (`apps.hidden`, app ids); Einstellungen → Apps brings them back.</summary>
        public List<string> AppsHidden
        {
            get => StringList("apps", "hidden");
            set => Put("apps", "hidden", (value ?? new List<string>()).Distinct().Select(x => (object)x).ToList());
        }

        /// <summary>
        /// The Apps page's order seeded once from Ansehen's chosen apps (`watch.apps`, until 2026-12-04 its section), which
        /// go (Android's seedApps); a config with `apps` keeps it. A Tizen file usually names none (Ansehen found its
        /// favourites by name): the order starts empty. True when [o] changed.
        /// </summary>
        internal static bool SeedApps(Dictionary<string, object> o)
        {
            if (o == null || o.ContainsKey("apps")) return false;
            var watch = o.TryGetValue("watch", out var w) ? w as Dictionary<string, object> : null;
            var order = new List<object>();
            if (watch != null && watch.TryGetValue("apps", out var a) && a is List<object> list)
                foreach (var x in list)
                    if (x is Dictionary<string, object> d && d.Str("pkg") is string p && p.Length > 0 && !order.Contains(p)) order.Add(p);
            o["apps"] = new Dictionary<string, object> { ["order"] = order, ["hidden"] = new List<object>() };
            watch?.Remove("apps");
            return true;
        }
    }
}
