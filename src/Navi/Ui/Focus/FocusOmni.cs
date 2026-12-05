using System;
using System.Globalization;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Omni in Fokus (mockups `omni_film`, `omni_musik`; Android's OmniScreen in Fokus's look, docs/designs.md → Fokus): a
    /// title an explicit request brought to the front (<c>POST /api/v1/omni</c>, MCP <c>navi_omni</c>); Back returns to the
    /// page shown before (a page of one request). The content comes from the service (<see cref="Omni.Take"/>) as for Klar's
    /// page; music with <c>play</c> plays and opens the player over it.
    /// </summary>
    sealed class FocusOmniScreen : StackScreen
    {
        readonly FocusOmniPage presentation;

        public FocusOmniScreen(IPageHost host, Theme th) : base(host, th)
        {
            presentation = new FocusOmniPage(this);
            Begin(presentation);
        }

        public override string Key => Routes.Omni;
        public override bool OneShot => true;

        public override void OnShow()
        {
            base.OnShow();
            Present();
        }

        /// <summary>The API's newer request while the page shows already.</summary>
        public override bool ShowView(string view)
        {
            if (view != Routes.Omni) return false;
            Present();
            return true;
        }

        void Present()
        {
            var content = Omni.Take();
            if (content == null) return;
            PopToFirst();
            presentation.Bind(content);
            if (Host.Current == this) presentation.FocusDefault();
            if (content is OmniContent.Audio a && a.Play && a.Entry() is MusicEntry e) Navi.Pages.MusicPages.PlayAndShow(this, e);
        }
    }

    /// <summary>
    /// Omni's view in Fokus (`pages_omni.py`): under the path „Home · &lt;Titel&gt;“ the kind („Film“, „Serie“, „Album“),
    /// the title large (two lines at most), a line of facts and two of its text in the left half, the cover at the right (a
    /// poster for a title, a square for music), Abspielen (Weiterschauen, Folge ansehen) and Details / Folgen / Zur Musik as
    /// pills, and the quiet line „Geöffnet auf Wunsch · Zurück führt zur vorherigen Seite“. The background is the title's
    /// colour field.
    /// </summary>
    sealed class FocusOmniPage : StackPage
    {
        const float CopyW = 900f, TitleSize = 96f, TitleBase = 425f, BtnH = 60f;
        readonly BaselineText kind, title, meta, summary, ask;
        readonly FButton primary, secondary;
        readonly MediaCard cover;
        string art, coverUrl, crumb;
        bool square;
        Action primaryRun, secondaryRun;
        int req;

        public FocusOmniPage(IStackHost host) : base(host)
        {
            float w = Px(CopyW);
            kind = Text(Px(24f), Th.Muted, 500, M, Px(322f), w);
            title = Text(Px(TitleSize), Th.Ink, 700, M, Px(TitleBase), w, maxLines: 2);
            meta = Text(Px(24f), Th.Muted, 400, M, Px(487f), w);
            summary = Text(Px(24f), Th.Ink, 300, M, Px(538f), Px(820f), maxLines: 2);
            primary = Item(new FButton(Th, "", "play_fill"), M, Px(627f), Px(200f), Px(BtnH));
            secondary = Item(new FButton(Th, ""), M, Px(627f), Px(200f), Px(BtnH));
            primary.Ok = () => primaryRun?.Invoke();
            secondary.Ok = () => secondaryRun?.Invoke();
            cover = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(12f) }, Right - Px(460f), Px(190f), Px(460f), Px(690f));
            ask = Text(Px(20f), Th.Muted, 400, M, Px(1012f), ContentW, text: T("omni.requested_tv"));
            primary.Hide();
            secondary.Hide();
            cover.Hide();
        }

        public override string Crumb => crumb;

        public override string Art => art;

        public override IFocusItem DefaultFocus() => primary.Visibility ? primary : secondary.Visibility ? secondary : (IFocusItem)Act.Kit.SectionPart();

        protected override void ReloadPictures() => LoadCover();

        public void Bind(OmniContent content)
        {
            req++;
            switch (content)
            {
                case OmniContent.Video v:
                    BindVideo(v, null, null);
                    int r = req;
                    MediaRepo.Details(v.ItemId, d =>
                    {
                        if (r != req || d == null || !HasBody()) return;
                        if (v.EpisodeId == null || v.EpisodeId == v.ItemId) { BindVideo(v, d, v.EpisodeId == null ? null : d.Item); return; }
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
            art = ThemeArt.ArtOf(Th, item?.Image(ImageKind.Backdrop, 1280) ?? episode?.Image(ImageKind.Backdrop, 1280) ?? item?.Image(ImageKind.Poster, 640));
            square = false;
            coverUrl = item?.Image(ImageKind.Poster, (int)Px(460f));
            kind.Set(item == null ? "" : T(series ? "search.kind.series" : "search.kind.movie"));
            crumb = item?.SeriesName ?? item?.Title ?? v.Title;
            title.Set(crumb);
            if (item == null) meta.Set("");
            else if (series && episode != null) meta.Set(Navi.Pages.MediaText.Join(Navi.Pages.MediaText.Episode(episode, minutes: false), Navi.Pages.MediaText.Left(episode)));
            else if (series) meta.Set(Navi.Pages.MediaText.Join(item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "", Navi.Pages.MediaText.Seasons(item.SeasonCount)));
            else meta.Set(Navi.Pages.MediaText.Movie(item, details.Genres));
            summary.Set(episode?.Overview ?? item?.Overview ?? "");
            primary.Label = T(playable != null && playable.PositionMs > 0 ? "omni.continue" : series ? "omni.play_episode" : "omni.play_movie");
            primaryRun = playable == null ? (Action)null : () => Act.PlayMedia(playable.Id, primary, Playback.PlayerScreen.Resume);
            secondary.Label = T(series ? "omni.episodes" : "action.details");
            secondaryRun = item == null ? (Action)null : () => Navi.Pages.WatchPages.OpenDetails(Host, item);
            Arrange(playable != null, item != null);
        }

        void BindAudio(OmniContent.Audio a)
        {
            var item = a.Item;
            var entry = a.Entry();
            square = true;
            coverUrl = item.LargeImageUrl ?? item.ImageUrl;
            art = ThemeArt.ArtOf(Th, coverUrl);
            kind.Set(T("music.title"));
            crumb = item.Title;
            title.Set(item.Title);
            meta.Set(item.Subtitle ?? "");
            summary.Set(Navi.Pages.MediaText.Join(entry?.Service.Name ?? "", item.DurationMs > 0 ? TimeText.Duration(item.DurationMs) : ""));
            primary.Label = T("action.play");
            primaryRun = entry == null ? (Action)null : () => Navi.Pages.MusicPages.PlayAndShow(Host, entry);
            secondary.Label = T("omni.to_music");
            secondaryRun = () => Act.Navigate("music");
            Arrange(entry != null, true);
        }

        /// <summary>The lines under the title (one or two lines tall) and the pills for their labels; the cover and the colour field.</summary>
        void Arrange(bool showPrimary, bool showSecondary)
        {
            float two = Basics.Measure(title.Shown, Px(TitleSize), 700) > Px(CopyW) ? title.LineHeight : 0f;
            kind.Place(M, Px(322f) - two, Px(CopyW));
            title.Place(M, Px(TitleBase) - two, Px(CopyW));
            float h = Px(BtnH), pw = primary.WantedWidth(h), sw = secondary.WantedWidth(h);
            Resize(primary, pw);
            Resize(secondary, sw);
            Move(secondary, showPrimary ? M + pw + Px(16f) : M, Px(627f));
            primary.Show(showPrimary);
            secondary.Show(showSecondary);
            if (square)
            {
                Move(cover, Right - Px(560f), Px(250f));
                cover.SetSize((int)Px(560f) + 2 * cover.Pad, (int)Px(560f) + 2 * cover.Pad);
            }
            else
            {
                Move(cover, Right - Px(460f), Px(190f));
                cover.SetSize((int)Px(460f) + 2 * cover.Pad, (int)Px(690f) + 2 * cover.Pad);
            }
            LoadCover();
            Host.ArtChanged(this);
            if (IsShown && (showPrimary || showSecondary) && Unchosen()) FocusDefault();
            if (ReferenceEquals(Act.Current, Host)) Act.Kit.OnShow(Act.Current);
        }

        void LoadCover()
        {
            var url = coverUrl;
            if (url == null) { cover.Hide(); cover.Image = null; return; }
            cover.Show();
            int w = (int)Px(square ? 560f : 460f), h = (int)Px(square ? 560f : 690f);
            cover.LoadPicture(url, w, h, f => cover.Image = f);
        }
    }
}
