using System;
using System.Collections.Generic;
using System.Globalization;
using Navi.Core;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// A series' seasons and episodes (12, 58, 59; owner 2026-11-29, draft b): season pills with their unwatched episodes
    /// („Staffel 2  2 ungesehen“, a watched one ✓; more scroll sideways; a long OK marks the whole season after a question);
    /// left the focused episode (picture with its bar, „Staffel 2 · Folge 4 · noch 12 Min.“, title, overview, ▷ and „✓
    /// Gesehen“ for that episode), right the episode list (a <see cref="RecyclingGrid{C}"/> of one column) with ✓ on watched
    /// thumbnails and the bar and „noch 12 Min.“ on a started one. The focus starts on the episode to continue (or the one
    /// asked for).
    ///
    /// Tizen: the panel follows the focused episode one tick after the key (<see cref="ShowLater"/>): its three texts and
    /// the picture are more than S3's budget for a key's frame (two label layouts), and keys in a row show only the last.
    /// </summary>
    sealed class EpisodesPage : StackPage
    {
        /// <summary>How long after a key the panel shows the focused episode (one binder tick).</summary>
        const int PanelDelayMs = 40;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        /// <summary>The season pills (render.py: 52 high at y 250, 20 apart; b: as wide as their texts); more than fit scroll sideways.</summary>
        readonly PillStrip seasonRow;
        readonly MediaCard picture;
        readonly ImageView pictureTrack, pictureBar;
        readonly BaselineText meta, title, overview;
        readonly TextButton play;
        /// <summary>b (owner): the shown episode's watched state, short and beside ▷ („✓ Gesehen“ / „Ungesehen“).</summary>
        readonly TextButton seen;
        readonly RecyclingGrid<ListRow> list;
        readonly LoadingBlock loading;
        readonly StatusBlock status;
        /// <summary>The series' first answer came (episodes or a failure): no loading view any more.</summary>
        bool settled;
        MediaItem series;
        IReadOnlyList<Season> seasons = new Season[0];
        int season;
        IReadOnlyList<MediaItem> episodes = new MediaItem[0];
        int req;
        string seriesArt;
        /// <summary><see cref="MediaRepo.Changes"/> when the episodes were asked (back from playback or a mark: progress, ✓ again).</summary>
        int askedChanges;
        IDisposable panelLater;

        public EpisodesPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", T("episodes.subtitle"));
            meta = Text(Th.Body, Th.Muted, 400, M, Px(690f), Px(570f));
            title = Text(Th.DisplaySmall, Th.Ink, 700, M, Px(742f), Px(570f));
            overview = Text(Th.Body, Th.Ink, 400, M, Px(790f), Px(570f), maxLines: 2);
            int rp = Basics.SeamPad(Th);
            seasonRow = new PillStrip(Th, Px(52f), Px(20f), () =>
            {
                var p = new SeasonPill(Th);
                p.Ok = () => { if (p.Payload is int i) LoadSeason(i, null); };
                p.LongOk = () => { if (p.Payload is int i && i < seasons.Count) WatchPages.ConfirmSeason(Host, p, seasons[i], SeriesName(), Refresh); };
                p.Keys = k => k == "Down" && (list.FocusCurrent() || RequestFocus(play));
                return p;
            }, (p, i) =>
            {
                p.Payload = i;
                if (i < seasons.Count) p.Bind(seasons[i]);
                p.Chosen = i == season;
            });
            Put(seasonRow, M - rp, Px(250f) - rp, ContentW + 2 * rp, Px(52f) + 2 * rp);
            picture = new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.CoverRadius };
            Item(picture, M, Px(335f), Px(570f), Px(300f));
            // The focused episode's bar on its picture (the drafts: 24 px in, 22 above the bottom, 6 px).
            pictureTrack = Put(Basics.NinePatch(Basics.Bar(6)), M + Px(24f), Px(335f + 300f - 22f), Px(570f - 48f), Px(6f));
            pictureBar = Put(Basics.NinePatch(Basics.Bar(6)), M + Px(24f), Px(335f + 300f - 22f), Px(6f), Px(6f));
            Basics.Tint(pictureTrack, Th.Calm);
            pictureTrack.Hide();
            pictureBar.Hide();
            play = Item(new TextButton(Th, "", primary: true, play: true), M, Px(865f), Px(200f), Th.ButtonHeight);
            seen = Item(new TextButton(Th, "", primary: false, lineIcon: "check"), M + Px(220f), Px(865f), Px(200f), Th.ButtonHeight);
            float listX = M + Px(646f), w = Right - listX;
            int pad = Basics.RimPad(Th);
            list = new RecyclingGrid<ListRow>(1, w, Px(94f), 0f, Px(112f), () =>
            {
                var c = new ListRow(Th, Th.Calm, Th.Body, Px(150f), valueRight: true);
                Row(c);
                return c;
            }, BindRow);
            Put(list, listX - pad, Px(335f) - pad, w + 2 * pad, Basics.RowsHeight(Th, Px(335f)));
            list.OnFocusIndex = i => ShowLater();
            loading = new LoadingBlock(Th);
            Add(loading);
            loading.Hide();
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
            play.Ok = () => { var ep = At(list.FocusIndex); if (ep != null) Act.PlayMedia(ep.Id, play); };
            seen.Ok = () => { var ep = At(list.FocusIndex); if (ep != null) ToggleSeen(ep); };
            // Explicit paths where the geometry would guess: the list's Up → the chosen season, Left → „Gesehen“; ▷'s and
            // „Gesehen“'s Right → the list (from ▷ first to „Gesehen“).
            play.Keys = k => k == "Up" && FocusSeason();
            seen.Keys = k => k == "Right" && list.FocusCurrent() || k == "Up" && FocusSeason();
        }

        public override string Art => seriesArt;

        protected override IRecycling Content => status.Visibility ? null : list;

        public override IFocusItem DefaultFocus() =>
            (status.Visibility ? status.Primary : null) ?? (list.Ready() ? list.CellFor(list.FocusIndex) : null) ?? (play.Visibility ? play : (IFocusItem)backItem);

        /// <summary>The seasons, the episode's panel and the list (hidden while the loading or the status view shows).</summary>
        View[] Body => new View[] { seasonRow, picture, meta, title, overview, list };

        /// <summary>The focused episode's picture comes back with the rows.</summary>
        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            if (episodes.Count > 0) Show(list.FocusIndex);
        }

        MediaItem At(int i) => i >= 0 && i < episodes.Count ? episodes[i] : null;

        bool FocusSeason() => seasons.Count > 0 && seasonRow.FocusCurrent(season);

        /// <summary>Back from the episodes goes to the chosen season.</summary>
        protected override IFocusItem Chooser() => seasons.Count == 0 ? null : seasonRow.CellFor(season);

        /// <summary>Back from playback or a mark elsewhere: the seasons and episodes again (progress, ✓), the focus where it was.</summary>
        public override void OnShown()
        {
            if (series != null && askedChanges != MediaRepo.Changes) Refresh();
        }

        public override void LibraryChanged() => OnShown();

        public override void OnHidden()
        {
            panelLater?.Dispose();
            panelLater = null;
        }

        string SeriesName() => series == null ? "" : series.SeriesName ?? series.Title;

        /// <summary>
        /// [s]: a series, or an episode of it; [focus]: the episode to show first, else the season [seasonNumber] (its first
        /// episode not watched), else the episode to continue.
        /// </summary>
        public void Bind(MediaItem s, MediaItem focus = null, int seasonNumber = 0)
        {
            series = s;
            head.title.Set(s.SeriesName ?? s.Title);
            seriesArt = ClearKit.ArtOf(Th, s.Image(ImageKind.Backdrop, 1280));
            episodes = new MediaItem[0];
            list.SetCount(0, keepFocus: false);
            ClearPanel();
            ShowBody();
            settled = false;
            Load(focus?.Id, focus?.SeasonNumber ?? seasonNumber);
        }

        /// <summary>The counts and marks again after a change (a mark here or elsewhere), the same season and episode in focus.</summary>
        void Refresh()
        {
            if (series == null || !HasBody()) return;
            var shown = At(list.FocusIndex);
            Load(shown?.Id, season < seasons.Count ? seasons[season].Number : 0, keepFocus: true);
        }

        /// <summary>The seasons, then [episodeId]'s season ([seasonNumber]) or the next episode's, then its episodes.</summary>
        void Load(string episodeId, int seasonNumber, bool keepFocus = false)
        {
            var s = series;
            if (s == null) return;
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            var sid = s.SeriesId ?? s.Id;
            LoadingLater(r);
            MediaRepo.Seasons(sid, found =>
            {
                if (r != req || !HasBody()) return;
                // The library did not answer (20): say why and offer to try again (ux review 2026-11-28: an empty page before).
                if (found == null) { Failed(() => Load(episodeId, seasonNumber, keepFocus)); return; }
                seasons = found;
                seasonRow.SetCount(seasons.Count, keepFocus: keepFocus);
                if (episodeId != null || seasonNumber > 0)
                {
                    int i = 0;
                    for (int j = 0; j < seasons.Count; j++) if (seasons[j].Number == seasonNumber) { i = j; break; }
                    LoadSeason(i, episodeId, keepFocus);
                    return;
                }
                MediaRepo.NextUp(sid, next =>
                {
                    if (r != req || !HasBody()) return;
                    int i = 0;
                    for (int j = 0; j < seasons.Count; j++) if (seasons[j].Number == next?.SeasonNumber) { i = j; break; }
                    LoadSeason(i, next?.Id);
                });
            });
        }

        void LoadSeason(int i, string focusId, bool keepFocus = false)
        {
            season = i;
            seasonRow.Rebind();
            var s = i < seasons.Count ? seasons[i] : null;
            if (series == null) return;
            var sid = series.SeriesId ?? series.Id;
            int r = req;
            MediaRepo.Episodes(sid, s?.Id, eps =>
            {
                if (r != req || season != i || !HasBody()) return;
                if (eps == null) { episodes = new MediaItem[0]; list.SetCount(0, keepFocus: false); Failed(() => LoadSeason(i, focusId, keepFocus)); return; }
                settled = true;
                ShowBody();
                episodes = eps;
                int at = -1;
                for (int j = 0; j < episodes.Count; j++) if (episodes[j].Id == focusId) { at = j; break; }
                if (at < 0) for (int j = 0; j < episodes.Count; j++) if (!episodes[j].Played) { at = j; break; }
                if (at < 0) at = 0;
                list.SetCount(episodes.Count, keepFocus: false);
                list.Rebind();
                Show(at);
                Ui.Post(() =>
                {
                    // Popped or covered meanwhile: no focus into a hidden view.
                    if (!IsShown) return;
                    var f = Act.Focused;
                    // A mark from the panel or a season: the focus stays where it is, the list on the same episode.
                    if (keepFocus && f != null && !list.Owns(f) && f.View.HasBody() && Ui.VisibleChain(f.View)) { list.MoveTo(at); return; }
                    // On first showing (or when the focus was in the old list, or not placed yet) the episode to continue takes it.
                    if (focusId != null || f == null || list.Owns(f) || !f.View.HasBody() || !Ui.VisibleChain(f.View) || Unchosen()) list.FocusCurrent(at);
                    else list.MoveTo(at);
                });
            });
        }

        /// <summary>The first answer takes a moment: the design's loading view (43) instead of an empty page (Android's; a cached one comes before).</summary>
        void LoadingLater(int r) => MainTimer.After(150, () =>
        {
            if (r != req || settled || !HasBody()) return;
            loading.Bind(T("loading.hero"));
            foreach (var v in Body) v.Hide();
            loading.Show();
        });

        /// <summary>The library did not answer (20): the reason and „Erneut versuchen“ ([retry]) instead of an empty series.</summary>
        void Failed(Action retry)
        {
            settled = true;
            ClearPanel();
            status.Bind(T("error.hero"), T("status.unreachable", MediaRepo.Status()?.Name ?? ""),
                MediaRepo.LastError ?? T("status.unreachable_text"), T("action.retry"), retry);
            foreach (var v in Body) v.Hide();
            loading.Hide();
            status.Show();
            if (IsShown) Ui.Post(() => { if (IsShown && Unchosen()) RequestFocus(status.Primary); });
        }

        /// <summary>The page's own views, no loading or status view (an answer came: the episode to continue takes the focus).</summary>
        void ShowBody()
        {
            if (!loading.Visibility && !status.Visibility) return;
            loading.Hide();
            status.Hide();
            foreach (var v in Body) v.Show();
        }

        void ClearPanel()
        {
            meta.Set("");
            title.Set("");
            overview.Set("");
            picture.Image = null;
            play.Hide();
            seen.Hide();
            pictureTrack.Hide();
            pictureBar.Hide();
        }

        /// <summary>The panel shows the focused episode a tick after the key (see the class).</summary>
        void ShowLater()
        {
            panelLater?.Dispose();
            panelLater = MainTimer.After(PanelDelayMs, () =>
            {
                panelLater = null;
                if (HasBody() && episodes.Count > 0) Show(list.FocusIndex);
            });
        }

        /// <summary>The panel on the left shows episode [i] (focused, or the one to continue).</summary>
        void Show(int i)
        {
            var ep = At(i);
            if (ep == null) { ClearPanel(); return; }
            bool started = WatchPages.Started(ep) && !ep.Played;
            meta.Set(started ? MediaText.Join(MediaText.Episode(ep, minutes: false), MediaText.Left(ep)) : MediaText.Episode(ep));
            title.Set(ep.Name);
            overview.Set(ep.Overview ?? "");
            play.Show();
            play.Label = started ? T("action.resume") : T("action.watch_episode");
            float playW = play.WidthFor();
            Resize(play, playW);
            seen.LineIcon = ep.Played ? "ring" : "check";
            seen.Label = ep.Played ? T("action.unplayed") : T("action.played");
            Resize(seen, seen.WidthFor());
            Move(seen, M + playW + Px(20f), Px(865f));
            seen.Show();
            if (started)
            {
                float w = Px(570f - 48f), h = Px(6f);
                pictureTrack.Show();
                Basics.Frame(pictureBar, M + Px(24f), Px(335f + 300f - 22f), Math.Max(h, w * ep.Progress), h);
                pictureBar.Show();
            }
            else { pictureTrack.Hide(); pictureBar.Hide(); }
            // Tizen: the same episode's picture is not asked again (no placeholder flash, no picture map change).
            if (ReferenceEquals(picture.Payload, ep) && picture.Image != null) return;
            picture.Payload = ep;
            int pw = (int)Px(570f), ph = (int)Px(300f);
            picture.LoadPicture(ep.Image(ImageKind.Backdrop, pw), pw, ph, f => picture.Image = f);
        }

        void BindRow(ListRow c, int i)
        {
            var ep = At(i);
            c.Payload = ep;
            if (ep == null) return;
            int n = ep.EpisodeNumber > 0 ? ep.EpisodeNumber : i + 1;
            bool started = WatchPages.Started(ep) && !ep.Played;
            c.Title = n.ToString("00", CultureInfo.InvariantCulture) + "  ·  " + ep.Name;
            c.ValueStrong = started;
            c.Value = started ? MediaText.Left(ep) : MediaText.Runtime(ep.RuntimeMinutes);
            c.ThumbWatched = ep.Played;
            c.ThumbProgress = started ? ep.Progress : -1f;
            int tw = (int)Px(150f);
            c.LoadPicture(ep.Image(ImageKind.Card, tw), tw, (int)Px(86f), f => c.Image = f);
        }

        /// <summary>A new list row: OK plays its episode, a long OK its options; Left goes to „Gesehen“, Up from the first row to the season.</summary>
        void Row(ListRow c)
        {
            c.Ok = () => { if (c.Payload is MediaItem ep) Act.PlayMedia(ep.Id, c); };
            c.LongOk = () => { if (c.Payload is MediaItem ep) WatchPages.Options(Host, c, ep, WatchPages.Context.None, Refresh); };
            c.Keys = k => k == "Left" && seen.Visibility && RequestFocus(seen) || k == "Up" && list.FocusIndex == 0 && FocusSeason();
        }

        /// <summary>„✓ Gesehen“: the shown episode watched (or not), the counts and marks follow.</summary>
        void ToggleSeen(MediaItem ep) =>
            MediaRepo.SetPlayed(ep.Id, !ep.Played, ok => { if (ok) Refresh(); else Act.Say(T("action.failed"), 4); });
    }
}
