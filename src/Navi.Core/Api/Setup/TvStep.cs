using System.Collections.Generic;

namespace Navi.Core.Api.Setup
{
    /// <summary>
    /// The wizard's step the TV shows (Android's WebSetup.TvStep): the phone page's section for it ([Anchor], "" = none),
    /// its place ([Index] from 1 of [Count]) and its name. Tizen: the wizard runs in the UI app and the phone page in the
    /// service, so the UI writes it into ui.json (<c>"setup"</c>, <see cref="UiState.Setup"/>) while the wizard shows, and
    /// the service's page reads it from there.
    /// </summary>
    public sealed class TvStep
    {
        public readonly string Anchor, Title;
        public readonly int Index, Count;

        public TvStep(string anchor, int index, int count, string title)
        {
            Anchor = anchor ?? "";
            Index = index;
            Count = count;
            Title = title ?? "";
        }

        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["anchor"] = Anchor, ["index"] = Index, ["count"] = Count, ["title"] = Title,
        };

        /// <summary>The step from ui.json's <c>"setup"</c> object; null when there is none (the wizard does not show).</summary>
        public static TvStep From(Dictionary<string, object> o)
        {
            if (o == null) return null;
            int index = o.Int("index"), count = o.Int("count");
            if (index < 1 || count < index) return null;
            return new TvStep(o.Str("anchor"), index, count, o.Str("title"));
        }
    }
}
