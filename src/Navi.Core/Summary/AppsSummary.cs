using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Data;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Summary
{
    /// <summary>
    /// Apps on Start (Android's summary/AppsSummary.kt, owner 2026-12-04, draft `docs/design/apps/` b5): the app Navi
    /// started last (<see cref="AppsRepo"/>'s launches), else the first of the page; the operator's TV app with what runs
    /// now on the channel watched last (<see cref="LiveTvRepo.LastNow"/>). OK starts it (<see cref="Open"/> + its id: Start
    /// launches it the pages' way, live TV resuming the last channel). The full-screen Start ([fullscreen]) adds up to
    /// three more apps used last as mini tiles („Ebenfalls zuletzt“).
    /// </summary>
    public sealed class AppsSummary : SummarySourceBase
    {
        /// <summary>OK starts the app: <see cref="SummaryAction.Id"/> = this + its id.</summary>
        public const string Open = "app:";
        /// <summary>The live TV app's picture (the stage's and Start's) when the guide has no still of the broadcast: the design's own landscape.</summary>
        public const string LivePicture = Images.Asset + "designs/clear/landscape.jpg";
        /// <summary>The full-screen Start's small tiles beside the action (b5).</summary>
        public const int Minis = 3;

        readonly bool fullscreen;

        public AppsSummary(bool fullscreen = false) { this.fullscreen = fullscreen; }

        public override long RefreshMs => 60_000L;

        public override IDisposable Watch(Action onChange) => AppsRepo.Listen(onChange);

        public override void Load(Action<DestinationSummary, bool> cb) => AppsRepo.Load(lists =>
        {
            var recent = AppsRepo.Recent(lists.Shown, 4);
            var main = recent.FirstOrDefault() ?? lists.Shown.FirstOrDefault();
            if (main == null) { cb(null, false); return; }
            bool used = recent.Count > 0;
            var minis = fullscreen ? recent.Skip(1).Take(Minis).Select(Tile).ToList() : new List<SummaryAction>();
            if (!main.Live) { cb(App(main, used, minis), false); return; }
            LiveTvRepo.LastNow(l => cb(l == null ? App(main, used, minis) : Live(main, used, l.Channel, l.Now, minis), false));
        });

        string Status(AppItem item, bool used) =>
            fullscreen && used ? T("apps.used_last_named", item.Label) : used ? T("apps.used_last") : T("apps.yours");

        DestinationSummary App(AppItem item, bool used, List<SummaryAction> minis) => new DestinationSummary(
            status: Status(item, used),
            title: item.Label,
            detail: string.Join(" · ", AppsRepo.OpenedParts(item.Id)),
            image: item.Icon,
            actions: new[] { new SummaryAction(Open + item.Id, T("apps.open"), fullscreen ? "open" : "chevron_right") }.Concat(minis).ToList());

        DestinationSummary Live(AppItem item, bool used, TvChannel c, TvProgram p, List<SummaryAction> minis)
        {
            long now = Clock.NowMs;
            var parts = new List<string> { c.Name };
            if (fullscreen)
            {
                if (!string.IsNullOrWhiteSpace(p?.Subtitle)) parts.Add(p.Subtitle);
                if (p != null) parts.Add(T("apps.live_left", Math.Max(1, (p.End - now) / 60_000L)));
            }
            else if (p != null) parts.Add(TimeText.Clock(p.Start) + " – " + TimeText.Clock(p.End));
            return new DestinationSummary(
                status: Status(item, used),
                title: p?.Title ?? c.Name,
                detail: string.Join(" · ", parts),
                image: p?.Image ?? LivePicture,
                progress: p == null ? -1f : (float)(now - p.Start) / (p.End - p.Start),
                actions: new[] { new SummaryAction(Open + item.Id, T("apps.live_resume", c.Name), fullscreen ? "play_fill" : "chevron_right") }
                    .Concat(minis).ToList());
        }

        /// <summary>A mini tile of the full-screen Start: [SummaryAction.State] = its id, [SummaryAction.Icon] = its icon file ("" = none: Tizen's tiles draw the icon).</summary>
        static SummaryAction Tile(AppItem item) => new SummaryAction(Open + item.Id, item.Label, item.Icon ?? "", state: item.Id, tile: true, opens: true);

        /// <summary>The page launches (the UI process owns the launch); nothing to do here.</summary>
        public override void Perform(string actionId, Action<string> say) => say(null);
    }
}
