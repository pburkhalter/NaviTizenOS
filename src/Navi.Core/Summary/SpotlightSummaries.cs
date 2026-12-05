using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Summary
{
    /// <summary>
    /// The data of the full-screen Start („Vollbild“, Android's summary/SpotlightSummaries.kt, d9e6c57): larger artwork and
    /// the pages' own playback actions. Filme and Serien lead with what was watched last (<see cref="DestinationSummary.ResumeRank"/>:
    /// its place in the library's „Weiterschauen“, so the page can order the two by it), else the section's row to continue,
    /// else (films) the film watched last, else the newest; Live-TV the running broadcast of the channel watched last; Musik, Spielen and Apps
    /// the live cards' sources in their full-screen form. The look comes with the page (a later wave); this is what it shows.
    /// </summary>
    public static class SpotlightSummaries
    {
        /// <summary>A button that plays from the start: <see cref="SummaryAction.Id"/> = this + the item's id.</summary>
        public const string Play = "play:";
        /// <summary>Live-TV's button: <see cref="SummaryAction.Id"/> = this + the channel's id.</summary>
        public const string Channel = "channel:";

        /// <summary>The source of a full-screen entry, or null. Cheap: no network. [sourceShown]: as <see cref="Summaries.Source"/>.</summary>
        public static ISummarySource Source(string key, Action sourceShown = null)
        {
            switch (key)
            {
                case "movies": return new Video(MediaKind.Movie);
                case "series": return new Video(MediaKind.Series);
                case "live": return new Live();
                case "music": return new MusicSummary(highResolution: true);
                case "play": return new PlaySummary(sourceShown, fullscreen: true);
                case "apps": return new AppsSummary(fullscreen: true);
                case "home": return new HomeSummary(fullscreen: true);
                default: return null;
            }
        }

        /// <summary>The button [action] plays from the beginning (<see cref="Play"/>), not from the saved position.</summary>
        public static bool StartsAtBeginning(string action) => action.StartsWith(Play, StringComparison.Ordinal);

        /// <summary>The item [action] plays (its id after <see cref="Play"/>).</summary>
        public static string StartingItem(string action) => StartsAtBeginning(action) ? action.Substring(Play.Length) : action;

        /// <summary>Resumable: started and not finished (Android's 0.01..0.95).</summary>
        static bool Started(MediaItem i) => i.Progress >= 0.01f && i.Progress <= 0.95f;

        sealed class Video : SummarySourceBase
        {
            readonly MediaKind kind;
            public Video(MediaKind kind) { this.kind = kind; }

            public override long RefreshMs => 5 * 60_000L;

            public override IDisposable Watch(Action onChange) => MediaRepo.Listen(onChange);

            public override void Load(Action<DestinationSummary, bool> cb)
            {
                if (!MediaRepo.Ready()) { cb(null, false); return; }
                MediaRepo.ContinueWatching(recent =>
                {
                    var wanted = kind == MediaKind.Series ? MediaKind.Episode : MediaKind.Movie;
                    int rank = -1;
                    if (recent != null)
                        for (int i = 0; i < recent.Count; i++)
                            if (recent[i].Kind == wanted && Started(recent[i])) { rank = i; break; }
                    if (rank >= 0) { cb(Make(recent[rank]).WithResumeRank(rank), false); return; }
                    Regular(cb);
                });
            }

            void Regular(Action<DestinationSummary, bool> cb)
            {
                MediaRepo.ContinueRow(kind, rows =>
                {
                    if (rows == null) { cb(null, true); return; }
                    var first = rows.FirstOrDefault();
                    if (first != null) { cb(Make(first), false); return; }
                    if (kind == MediaKind.Movie)
                        MediaRepo.Page(new MediaQuery(kind, MediaSort.Played, played: true, limit: 1), page =>
                        {
                            var movie = page?.Items.FirstOrDefault();
                            if (movie == null) Newest(cb); else cb(Make(movie), false);
                        });
                    else Newest(cb);
                });
            }

            void Newest(Action<DestinationSummary, bool> cb)
            {
                MediaRepo.Newest(kind, rows =>
                {
                    if (rows == null) { cb(null, true); return; }
                    var first = rows.FirstOrDefault();
                    if (first == null) { cb(null, false); return; }
                    if (kind == MediaKind.Series) MediaRepo.NextUp(first.Id, next => cb(Make(next ?? first), false));
                    else cb(Make(first), false);
                });
            }

            DestinationSummary Make(MediaItem item)
            {
                bool series = kind == MediaKind.Series;
                bool resume = Started(item);
                bool episode = item.Kind == MediaKind.Episode;
                var episodeLabel = episode && item.SeasonNumber > 0 && item.EpisodeNumber > 0
                    ? T("start.fullscreen.episode", item.SeasonNumber, item.EpisodeNumber) : item.Subtitle;
                string detail;
                if (episode && !resume && !string.IsNullOrWhiteSpace(episodeLabel)) detail = T("start.fullscreen.next", episodeLabel);
                else if (episode) detail = string.Join(" · ", new[] { episodeLabel, SummaryText.Left(item) }.Where(s => !string.IsNullOrWhiteSpace(s)));
                else if (resume && item.RemainingMinutes > 0 && item.RuntimeMinutes > item.RemainingMinutes)
                    detail = T("start.fullscreen.watched", SummaryText.Runtime(item.RuntimeMinutes - item.RemainingMinutes)) + " · " + SummaryText.Left(item);
                else if (resume) { var left = SummaryText.Left(item); detail = string.IsNullOrWhiteSpace(left) ? item.Subtitle : left; }
                else detail = item.Subtitle;
                SummaryAction action;
                if (series && !episode) action = new SummaryAction(WatchSummary.Details + item.Id, T("start.card.section.open"), "play_fill");
                else if (resume) action = new SummaryAction(WatchSummary.Resume + item.Id, T("start.card.section.resume"), "play_fill");
                else if (episode) action = new SummaryAction(Play + item.Id, T("start.fullscreen.episode_play"), "play_fill");
                else action = new SummaryAction(Play + item.Id, T("start.fullscreen.play"), "play_fill");
                return new DestinationSummary(
                    status: T(series ? "start.fullscreen.series" : "start.fullscreen.movie"),
                    title: series ? item.SeriesName ?? item.Title : item.Title,
                    detail: detail,
                    image: item.Image(ImageKind.Backdrop, 1920) ?? item.Image(ImageKind.Card, 1280),
                    progress: resume ? item.Progress : -1f,
                    actions: new[] { action });
            }
        }

        /// <summary>
        /// Live-TV: the channel watched last (<see cref="LiveTvRepo.Last"/>, Android 1f2ae65) and what runs on it now (its
        /// progress) over its still (the guide's, Android fe5a30f; else the live TV app's landscape,
        /// <see cref="AppsSummary.LivePicture"/>); its button plays the channel (<see cref="Channel"/>), and
        /// the page puts „Programm“ (`apps.guide`, Ansehen's guide) beside it.
        /// </summary>
        sealed class Live : SummarySourceBase
        {
            public override long RefreshMs => 60_000L;

            public override void Load(Action<DestinationSummary, bool> cb)
            {
                LiveTvRepo.Last(channel =>
                {
                    if (channel == null) { cb(null, false); return; }
                    long now = Clock.NowMs;
                    long hour = now - now % 3_600_000L;
                    LiveTvRepo.Guide(new[] { channel }, hour, hour + 3_600_000L, guide =>
                    {
                        TvProgram program = null;
                        if (guide != null && guide.TryGetValue(channel.Id, out var list))
                            program = list.FirstOrDefault(p => now >= p.Start && now < p.End);
                        cb(new DestinationSummary(
                            status: T("watch.tab.live"),
                            title: program?.Title ?? channel.Name,
                            detail: program == null ? "" : channel.Name + " · " + TimeText.Clock(program.Start) + "–" + TimeText.Clock(program.End),
                            image: program?.Image ?? AppsSummary.LivePicture,
                            progress: program == null ? -1f : (float)(now - program.Start) / (program.End - program.Start),
                            actions: new[] { new SummaryAction(Channel + channel.Id, T("start.fullscreen.live"), "play_fill") }), false);
                    });
                });
            }
        }
    }
}
