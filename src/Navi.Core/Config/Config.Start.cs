using System.Collections.Generic;
using System.Linq;

namespace Navi.Core
{
    // Start's entries (`start`; Android's Config.START_DEFAULT and setStartPages, f542272). The reader is StartPages
    // (Config.Ui.cs); what `start` may list is Nav.StartKeys (the top-level pages and Ansehen's Filme and Serien,
    // Nav.StartSections, off by default).
    public sealed partial class Config
    {
        /// <summary>Start's entries when config `start` names none (Apps between Spielen and Zuhause, Android 1f2ae65).</summary>
        public static readonly IReadOnlyList<string> StartDefault = new[] { "watch", "music", "play", "apps", "home" };

        /// <summary>
        /// Start's entries in order (Einstellungen → Allgemein → Bedienung → Karten auf der Startseite); null: the default
        /// again. The caller passes keys of <see cref="Navigation.Nav.StartKeys"/>.
        /// </summary>
        public void SetStartPages(IReadOnlyList<string> keys)
        {
            if (keys == null) Mutate(r => r.Remove("start"));
            else
            {
                var json = Json.Write(keys.Select(k => (object)k).ToList());
                Mutate(r => r["start"] = Json.Parse(json));
            }
            Changed();
        }
    }
}
