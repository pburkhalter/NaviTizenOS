using System;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Omni (Android's ui/pages/Omni.kt, 96f3733): a title an explicit request brought to the front (<c>POST /api/v1/omni</c>,
    /// MCP <c>navi_omni</c>, navigate <c>screen: omni</c>); Back returns to the page shown before (a page of one request:
    /// it goes once left). The service hands the content over (<see cref="Omni.Pending"/>); the page takes it when it shows,
    /// or at once when it shows already (<see cref="ShowView"/> with <see cref="Routes.Omni"/>). Music with <c>play</c> plays
    /// and opens the music player over it.
    /// </summary>
    sealed class OmniScreen : StackScreen
    {
        readonly OmniPage presentation;

        public OmniScreen(IPageHost host, Theme th) : base(host, th)
        {
            presentation = new OmniPage(this);
            Begin(presentation);
        }

        public override string Key => Routes.Omni;
        public override bool OneShot => true;

        public override void OnShow()
        {
            base.OnShow();
            Present();
        }

        /// <summary>The API's newer request while the page shows already (Commands' "omni").</summary>
        public override bool ShowView(string view)
        {
            if (view != Routes.Omni) return false;
            Present();
            return true;
        }

        /// <summary>The newest content, if one waits: shown from its first view, the focus on its first button.</summary>
        void Present()
        {
            var content = Omni.Take();
            if (content == null) return;
            PopToFirst();
            presentation.Bind(content);
            if (Host.Current == this) presentation.FocusDefault();
            if (content is OmniContent.Audio a && a.Play && a.Entry() is MusicEntry e) MusicPages.PlayAndShow(this, e);
        }
    }

    /// <summary>
    /// Omni's view in Klar (Android's OmniPage): „‹ Zurück“ and the clock at the top, the kind („Film“, „Serie“, „Musik“,
    /// muted), the title large (two lines at most), a line of facts and two of its overview on the left 55 %, the cover at
    /// the right (music), the primary button (Film ansehen / Folge ansehen / Weiterschauen, Abspielen) and the second
    /// (Details or Folgen, Zur Musik). The background is the item's own picture as Klar's details show it
    /// (<see cref="ClearKit.ArtOf"/>; Fokus draws Omni on its colour field with a quiet line „Geöffnet auf Wunsch“ — its
    /// own page, later).
    /// </summary>
    sealed class OmniPage : StackPage
    {
        const float TitleBase = 490f, TitleSize = 88f;
        readonly BackButton backItem;
        readonly HeaderClock clock;
        readonly float copyW;
        readonly BaselineText kind, title, meta, summary;
        readonly TextButton primary, secondary;
        readonly MediaCard cover;
        string art, coverUrl;
        Action primaryRun, secondaryRun;
        IDisposable clockNext;
        int req;
        /// <summary>Presented before its buttons were known: they take the focus once they show.</summary>
        bool focusWaits;

        public OmniPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            copyW = ContentW * 0.55f;
            clock = Put(new HeaderClock(Th), Right - Px(90f), Px(56f), Px(90f), Px(48f));
            kind = Text(Th.BodyLarge, Th.Muted, 600, M, Px(375f), copyW);
            title = Text(Px(TitleSize), Th.Ink, 700, M, Px(TitleBase), copyW, maxLines: 2);
            meta = Text(Th.BodyLarge, Th.Ink, 400, M, Px(TitleBase + 57f), copyW);
            summary = Text(Th.BodyLarge, Th.Ink, 400, M, Px(TitleBase + 114f), copyW, maxLines: 2);
            cover = new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.PanelRadius };
            Item(cover, Right - Px(550f), Px(265f), Px(520f), Px(520f));
            primary = Item(new TextButton(Th, "", primary: true, play: true), M, 0f, Px(160f), Th.ButtonHeight);
            secondary = Item(new TextButton(Th, "", primary: false), M, 0f, Px(160f), Th.ButtonHeight);
            primary.Ok = () => primaryRun?.Invoke();
            secondary.Ok = () => secondaryRun?.Invoke();
            foreach (var b in new[] { primary, secondary }) b.Keys = k => k == "Up" && RequestFocus(backItem);
            backItem.Keys = k => k == "Down" && RequestFocus(primary.Visibility ? primary : secondary);
            primary.Hide();
            secondary.Hide();
            cover.Hide();
        }

        public override bool Fullscreen => true;

        public override string Art => art;

        public override IFocusItem DefaultFocus() => primary.Visibility ? primary : secondary.Visibility ? (IFocusItem)secondary : backItem;

        /// <summary>The clock follows the minute while the page shows (the header's clock is hidden over a full-screen view).</summary>
        public override void OnShown()
        {
            Tick();
        }

        public override void OnHidden()
        {
            clockNext?.Dispose();
            clockNext = null;
        }

        void Tick()
        {
            clockNext?.Dispose();
            clock.Update();
            clockNext = MainTimer.After(60_000L - Clock.NowMs % 60_000L, () => Ui.Safe("omni clock", () => { if (HasBody()) Tick(); }));
        }

        protected override void ReloadPictures() => LoadCover();

        public void Bind(OmniContent content)
        {
            req++;
            focusWaits = true;
            switch (content)
            {
                case OmniContent.Video v:
                    // The title the service resolved at once; the details (and a series' episode) follow from the library.
                    BindVideo(v, null, null);
                    int r = req;
                    MediaRepo.Details(v.ItemId, d =>
                    {
                        if (r != req || d == null || !HasBody()) return;
                        if (v.EpisodeId == null || v.EpisodeId == v.ItemId)
                        {
                            BindVideo(v, d, v.EpisodeId == null ? null : d.Item);
                            return;
                        }
                        MediaRepo.Details(v.EpisodeId, e => { if (r == req && HasBody()) BindVideo(v, d, e?.Item); });
                    });
                    break;
                case OmniContent.Audio a:
                    BindAudio(a);
                    break;
            }
        }

        void BindVideo(OmniContent.Video v, MediaDetails details, MediaItem episode)
        {
            var item = details?.Item;
            bool series = item != null && item.Kind != MediaKind.Movie;
            var playable = item == null ? null : item.Kind == MediaKind.Series ? episode : item;
            art = ClearKit.ArtOf(Th, item?.Image(ImageKind.Backdrop, 1440) ?? episode?.Image(ImageKind.Backdrop, 1440))
                ?? (Th.Pages.TryGetValue("watch", out var w) ? w : null);
            coverUrl = null;
            kind.Set(item == null ? "" : T(series ? "search.kind.series" : "search.kind.movie"));
            title.Set(item?.SeriesName ?? item?.Title ?? v.Title);
            if (item == null) meta.Set("");
            else if (series && episode != null) meta.Set(MediaText.Join(MediaText.Episode(episode, minutes: false), MediaText.Left(episode)));
            else if (series) meta.Set(MediaText.Join(item.Year > 0 ? item.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) : "", MediaText.Seasons(item.SeasonCount)));
            else meta.Set(MediaText.Movie(item, details.Genres));
            summary.Set(episode?.Overview ?? item?.Overview ?? "");
            primary.Label = T(playable != null && playable.PositionMs > 0 ? "omni.continue" : series ? "omni.play_episode" : "omni.play_movie");
            primaryRun = playable == null ? (Action)null : () => Act.PlayMedia(playable.Id, primary, Playback.PlayerScreen.Resume);
            secondary.Label = T(series ? "omni.episodes" : "action.details");
            secondaryRun = item == null ? (Action)null : () => WatchPages.OpenItem(Host, item);
            Arrange(playable != null, item != null);
        }

        void BindAudio(OmniContent.Audio a)
        {
            var item = a.Item;
            var entry = a.Entry();
            art = Th.Pages.TryGetValue("watch", out var w) ? w : null;
            coverUrl = item.LargeImageUrl ?? item.ImageUrl;
            kind.Set(T("music.title"));
            title.Set(item.Title);
            meta.Set(item.Subtitle ?? "");
            summary.Set(MediaText.Join(entry?.Service.Name ?? "", item.DurationMs > 0 ? TimeText.Duration(item.DurationMs) : ""));
            primary.Label = T("action.play");
            primaryRun = entry == null ? (Action)null : () => MusicPages.PlayAndShow(Host, entry);
            secondary.Label = T("omni.to_music");
            secondaryRun = () => Act.Navigate("music");
            Arrange(entry != null, true);
        }

        /// <summary>The lines under the title (one or two lines tall) and the buttons for their labels; the background and the cover.</summary>
        void Arrange(bool showPrimary, bool showSecondary)
        {
            float titleBottom = Px(TitleBase) + (Basics.Measure(title.Shown, Px(TitleSize), 700) > copyW ? title.LineHeight : 0f);
            meta.Place(M, titleBottom + Px(57f), copyW);
            summary.Place(M, titleBottom + Px(114f), copyW);
            float y = titleBottom + Px(215f), pw = primary.WidthFor(), sw = secondary.WidthFor();
            Move(primary, M, y);
            Resize(primary, pw);
            Move(secondary, showPrimary ? M + pw + Px(20f) : M, y);
            Resize(secondary, sw);
            Show(primary, showPrimary);
            Show(secondary, showSecondary);
            LoadCover();
            Host.ArtChanged(this);
            // The buttons came after the page showed (the details' answer): the focus moves to them unless it was moved.
            if (focusWaits && (showPrimary || showSecondary) && IsShown && Act.Focused == backItem) FocusDefault();
            if (showPrimary || showSecondary) focusWaits = false;
        }

        static void Show(Tizen.NUI.BaseComponents.View v, bool on)
        {
            if (on) v.Show(); else v.Hide();
        }

        void LoadCover()
        {
            var url = coverUrl;
            if (url == null) { cover.Hide(); cover.Image = null; return; }
            cover.Show();
            cover.LoadPicture(url, (int)Px(520f), (int)Px(520f), f => cover.Image = f);
        }
    }
}
