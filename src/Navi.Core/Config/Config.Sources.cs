using System.Collections.Generic;
using System.Linq;

namespace Navi.Core
{
    // What hangs on this TV's inputs (`sources[]`, per TV: the defaults name none) and the TV plugin (`tv.plugin`).
    public sealed partial class Config
    {
        /// <summary><see cref="TvPlugin"/>: no TV pairing.</summary>
        public const string TvNone = "none";

        /// <summary>External sources on TV inputs (consoles, players, …; `sources`), in order.</summary>
        public List<ExternalSource> Sources()
        {
            lock (sync)
                return root.Arr("sources").Select(x => ExternalSource.From(x as Dictionary<string, object>)).Where(x => x != null).ToList();
        }

        /// <summary>The consoles Spielen shows: the enabled <see cref="Sources"/> of category console.</summary>
        public List<ExternalSource> Consoles() => Sources().Where(s => s.Enabled && s.Category == ExternalSource.Console).ToList();

        /// <summary>Tizen's live TV: the enabled <see cref="Sources"/> of category live (a TV box on an input), in order.</summary>
        public List<ExternalSource> LiveSources() => Sources().Where(s => s.Enabled && s.Category == ExternalSource.Live).ToList();

        public void SetSources(List<ExternalSource> list)
        {
            var json = Json.Write(list.Select(x => (object)x.ToJson()).ToList());
            Change(r => r["sources"] = Json.Parse(json));
        }

        /// <summary>The TV plugin (`tv.plugin`): "" = the first TV plugin, <see cref="TvNone"/> = no pairing, else its id.</summary>
        public string TvPlugin { get => Str("tv", "plugin"); set => Put("tv", "plugin", value ?? ""); }
    }
}
