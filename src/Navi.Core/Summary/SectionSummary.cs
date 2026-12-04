using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using static Navi.Core.Strings;

namespace Navi.Core.Summary
{
    /// <summary>
    /// Filme or Serien as a live card of their own on Start (owner 2026-11-29, beside Ansehen's; Android 123ef79; off by
    /// default, config <c>start</c> names them, only with a media library): Filme the film to continue („noch 42 Min.“ and
    /// its bar, „Weiterschauen ›“ resumes at once: <see cref="WatchSummary.Resume"/>), else the newest film („Ansehen ›“
    /// opens its details: <see cref="WatchSummary.Details"/>); Serien the next episode of „Als Nächstes“ („S2 · F4 · Titel“,
    /// „Weiterschauen ›“), else the series with the newest episodes. The picture is the item's backdrop. Für dich's own
    /// answers (<see cref="MediaRepo.ContinueRow"/>, <see cref="MediaRepo.Newest"/>), so the card costs no request of its own
    /// once Ansehen asked.
    /// </summary>
    public sealed class SectionSummary : SummarySourceBase
    {
        readonly MediaKind kind;

        public SectionSummary(MediaKind kind) { this.kind = kind; }

        public MediaKind Kind => kind;

        public override long RefreshMs => 5 * 60_000L;

        public override IDisposable Watch(Action onChange) => MediaRepo.Listen(onChange);

        public override void Load(Action<DestinationSummary, bool> cb)
        {
            if (!MediaRepo.Ready()) { cb(null, false); return; }
            bool series = kind == MediaKind.Series;
            MediaRepo.ContinueRow(kind, cont =>
            {
                var next = cont?.FirstOrDefault();
                if (next != null)
                {
                    cb(new DestinationSummary(
                        status: T(series ? "start.card.series.next" : "start.card.movies.resume"),
                        title: series ? next.SeriesName ?? next.Title : next.Title,
                        detail: series ? SummaryText.EpisodeLine(next) : SummaryText.Left(next),
                        image: next.Image(ImageKind.Backdrop, 480),
                        progress: next.Progress >= 0.01f && next.Progress <= 0.95f ? next.Progress : -1f,
                        actions: new[] { new SummaryAction(WatchSummary.Resume + next.Id, T("start.card.section.resume"), "chevron_right") }), false);
                    return;
                }
                MediaRepo.Newest(kind, list =>
                {
                    // Neither answered (the library is down): the card keeps what it shows.
                    if (list == null) { cb(null, cont == null); return; }
                    var item = list.FirstOrDefault();
                    if (item == null) { cb(null, false); return; }
                    cb(new DestinationSummary(
                        status: T(series ? "start.card.series.new" : "start.card.movies.new"),
                        title: item.Title,
                        detail: item.Subtitle,
                        image: item.Image(ImageKind.Backdrop, 480),
                        actions: new[] { new SummaryAction(WatchSummary.Details + item.Id, T("start.card.section.open"), "chevron_right") }), false);
                });
            });
        }

        /// <summary>Both buttons play or open (the Start page does that: the player and the pages live in the UI).</summary>
        public override void Perform(string actionId, Action<string> say) => say(null);
    }

    /// <summary>
    /// The media lines the summaries write (the UI's MediaText, Android's ui/pages/MediaText.kt, for the cards made in
    /// Navi.Core): the same keys and rules.
    /// </summary>
    public static class SummaryText
    {
        static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));

        /// <summary>"28 Min.", "2 Std.", "1 Std. 52 Min."; "" when unknown.</summary>
        public static string Runtime(int min)
        {
            if (min <= 0) return "";
            if (min < 60) return T("runtime.m", min);
            if (min % 60 == 0) return T("runtime.h", min / 60);
            return T("runtime.hm", min / 60, min % 60);
        }

        /// <summary>"S2 · F4"; "" without numbers.</summary>
        public static string EpisodeCode(MediaItem item) =>
            item.SeasonNumber > 0 && item.EpisodeNumber > 0 ? T("media.episode_code", item.SeasonNumber, item.EpisodeNumber) : "";

        /// <summary>An episode's card line: "S2 · F4 · Die verlorene Stadt".</summary>
        public static string EpisodeLine(MediaItem item) => Join(EpisodeCode(item), item.Name);

        /// <summary>What is left of a started movie or episode: "noch 42 Min."; "" when not started.</summary>
        public static string Left(MediaItem item) =>
            item.Progress >= 0.01f && item.RemainingMinutes > 0 ? T("remaining", Runtime(item.RemainingMinutes)) : "";
    }
}
