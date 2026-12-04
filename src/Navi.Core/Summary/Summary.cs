using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Summary
{
    /// <summary>
    /// What a live card on Start shows for one destination (Android's summary/Summary.kt; Start style "cards",
    /// docs/navigation.md → Start styles): a status line and the live content behind it (continue watching, what is
    /// playing, the console, the home). UI-free: a style decides how it looks; a summary only says what there is. Built by
    /// <see cref="Summaries"/> from the content repositories (no plugin knows it). A value: an answer equal to the one shown
    /// is not drawn again (Equals compares every field).
    /// </summary>
    public sealed class DestinationSummary : IEquatable<DestinationSummary>
    {
        static readonly IReadOnlyList<SummaryAction> NoActions = new SummaryAction[0];

        /// <summary>The line under the card's title, e.g. "Weiterschauen", "Aktuelles Album", "Konsole bereit".</summary>
        public string Status { get; }
        /// <summary>Main line of the content (series, album, game, the temperature „18°“).</summary>
        public string Title { get; }
        /// <summary>Second line (episode, artist, "Zuletzt gespielt · gestern", „Bern · Sonnig“).</summary>
        public string Detail { get; }
        /// <summary>
        /// Artwork: an http(s) URL, "asset:&lt;path&gt;" for an image shipped with the app (the default weather pictures) or a
        /// local file (an own weather picture); null = none.
        /// </summary>
        public string Image { get; }
        public ArtShape ImageShape { get; }
        /// <summary>Which part of a wider picture a narrow stage keeps: 0 its left edge, 0.5 its middle, 1 its right edge (Android d9e6c57).</summary>
        public float ImageAlignX { get; }
        /// <summary>0..1 (watched, played), or &lt; 0 for none.</summary>
        public float Progress { get; }
        /// <summary>Controls inside the card, in order (reachable with Down from the card): buttons or mini tiles.</summary>
        public IReadOnlyList<SummaryAction> Actions { get; }
        /// <summary>
        /// Its place among the library's latest unfinished titles (<see cref="SpotlightSummaries"/>: the full-screen Start
        /// leads with the one watched last; Android d9e6c57); <see cref="int.MaxValue"/> = not one of them or unknown.
        /// </summary>
        public int ResumeRank { get; }

        public DestinationSummary(string status, string title = "", string detail = "", string image = null, ArtShape imageShape = ArtShape.Wide,
            float progress = -1f, IReadOnlyList<SummaryAction> actions = null, float imageAlignX = 0.5f, int resumeRank = int.MaxValue)
        {
            Status = status ?? ""; Title = title ?? ""; Detail = detail ?? ""; Image = image; ImageShape = imageShape;
            Progress = progress; Actions = actions ?? NoActions; ImageAlignX = imageAlignX; ResumeRank = resumeRank;
        }

        /// <summary>A copy with [resumeRank] (Kotlin's copy).</summary>
        public DestinationSummary WithResumeRank(int resumeRank) =>
            new DestinationSummary(Status, Title, Detail, Image, ImageShape, Progress, Actions, ImageAlignX, resumeRank);

        public bool Equals(DestinationSummary o) =>
            o != null && Status == o.Status && Title == o.Title && Detail == o.Detail && Image == o.Image && ImageShape == o.ImageShape &&
            Progress.Equals(o.Progress) && Actions.SequenceEqual(o.Actions) && ImageAlignX.Equals(o.ImageAlignX) && ResumeRank == o.ResumeRank;

        public override bool Equals(object obj) => Equals(obj as DestinationSummary);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Status.GetHashCode();
                h = h * 31 + Title.GetHashCode();
                h = h * 31 + Detail.GetHashCode();
                h = h * 31 + (Image ?? "").GetHashCode();
                h = h * 31 + Progress.GetHashCode();
                h = h * 31 + Actions.Count;
                return h;
            }
        }
    }

    /// <summary>Wide: a picture across the card's stage (backdrop, console art, weather); Square: a cover at its left (album).</summary>
    public enum ArtShape { Wide, Square }

    /// <summary>
    /// A control inside a card. [Id] goes back to the summary that made it. A button shows [Icon] ([Label] is its
    /// description); a mini tile ([Tile]) shows [Icon], [Label] and [State] and glows warm while [Active]. [Opens]: OK opens
    /// what it shows (Zuhause's favourites: the device's control page) instead of switching it, so nothing is shown
    /// switched in advance. A value like <see cref="DestinationSummary"/>.
    /// </summary>
    public sealed class SummaryAction : IEquatable<SummaryAction>
    {
        public string Id { get; }
        public string Label { get; }
        public string Icon { get; }
        public string State { get; }
        public bool Active { get; }
        public bool Tile { get; }
        public bool Opens { get; }

        public SummaryAction(string id, string label, string icon, string state = "", bool active = false, bool tile = false, bool opens = false)
        { Id = id ?? ""; Label = label ?? ""; Icon = icon ?? ""; State = state ?? ""; Active = active; Tile = tile; Opens = opens; }

        public bool Equals(SummaryAction o) =>
            o != null && Id == o.Id && Label == o.Label && Icon == o.Icon && State == o.State && Active == o.Active && Tile == o.Tile && Opens == o.Opens;

        public override bool Equals(object obj) => Equals(obj as SummaryAction);

        public override int GetHashCode()
        {
            unchecked { return ((Id.GetHashCode() * 31 + Label.GetHashCode()) * 31 + State.GetHashCode()) * 31 + (Active ? 1 : 0); }
        }
    }
}
