using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// An album's or playlist's tracks (13, 52): the panel with its title, "Ambient · Neoklassik" / "5 Titel · 28 Min." and
    /// ▷, the tracks on the right ("01 · Anfang", their length; paged). A playlist whose tracks the service does not list
    /// plays as a whole. OK on a track plays from there in its album or playlist.
    /// </summary>
    sealed class TrackListPage : SplitPage
    {
        MusicEntry entry;
        List<MusicEntry> tracks = new List<MusicEntry>();
        bool more = true, loading;
        readonly PostOnce nextPage;
        int req;
        string coverArt;

        public TrackListPage(IStackHost host) : base(host, playIcon: true) { nextPage = new PostOnce(Next); }

        public override string Art => coverArt ?? (Th.Pages.TryGetValue("music", out var a) ? a : null);

        /// <summary>▷ first (one OK plays the album; docs/design.md → Phase 2a deviations), the tracks when there is none.</summary>
        public override IFocusItem DefaultFocus() => Action.Visibility ? Action : base.DefaultFocus();

        public void Bind(MusicEntry e)
        {
            entry = e;
            bool playlist = e.Item.Kind == MusicKind.Playlist;
            Head.title.Set(e.Item.Title);
            Head.subtitle.Set(playlist
                ? T("music.playlist_path", e.Item.Subtitle.Length > 0 ? e.Item.Subtitle : T("music.your_music"))
                : string.Join(" · ", new[] { T("music.album"), e.Item.Subtitle }.Where(s => s.Length > 0)));
            Hero.Set(e.Item.Title);
            Meta.Set(e.Item.Detail ?? "");
            Desc.Set(playlist ? T("music.playlist_hint") : T("music.album_hint"));
            ActionLabel(playlist ? T("music.play_playlist") : T("music.play_album"));
            Action.Ok = () => MusicPages.PlayAndShow(Host, e);
            // 13: "Zufallswiedergabe" where the service can shuffle (shuffle on, then the album or playlist).
            bool canShuffle = e.Service.Features.Contains(MusicFeature.Shuffle) && (playlist || e.Item.Kind == MusicKind.Album);
            SecondLabel(canShuffle ? T("music.shuffle") : "", () =>
            {
                MusicPages.Routed(Host, cb => MusicRepo.Shuffle(e, cb));
                MusicPages.ShowPlayer(Host, e.Item);
            });
            ListLabel.Set(T("music.tracks"));
            coverArt = ClearKit.ArtOf(Th, e.Item.LargeImageUrl ?? e.Item.ImageUrl);
            ResetList();
            if (e.Item.TracksHidden) { Note.Set(T("music.as_whole")); more = false; return; }
            Next();
        }

        /// <summary>An artist's tracks ("Alle Titel" on 14).</summary>
        public void BindTracks(string title, MusicEntry artist, IReadOnlyList<MusicEntry> list)
        {
            entry = null;
            Head.title.Set(title);
            Head.subtitle.Set(T("music.artist"));
            Hero.Set(artist.Item.Title);
            Meta.Set(MusicPages.TrackCount(list.Count));
            Desc.Set(T("music.artist_hint"));
            ActionLabel(T("music.play_artist"));
            Action.Ok = () => MusicPages.PlayAndShow(Host, artist);
            SecondLabel("");
            ListLabel.Set(T("music.tracks"));
            coverArt = ClearKit.ArtOf(Th, artist.Item.LargeImageUrl ?? artist.Item.ImageUrl);
            ResetList();
            more = false;
            tracks.AddRange(list);
            // Tizen: SetCount binds the rows anew (Android: setCount, then rebind).
            List.SetCount(tracks.Count, keepFocus: false);
            if (list.Count == 0) Note.Set(T("music.empty"));
        }

        void ResetList()
        {
            req++;
            tracks = new List<MusicEntry>();
            more = true;
            loading = false;
            Note.Set("");
            List.SetCount(0, keepFocus: false);
        }

        /// <summary>The list nears the end of what it has: the next page, after the binding (<see cref="PostOnce"/>, as MusicGridPage's).</summary>
        void NeedMore()
        {
            if (!loading && more) nextPage.Post();
        }

        void Next()
        {
            var e = entry;
            if (e == null || loading || !more) return;
            loading = true;
            int r = req;
            int start = tracks.Count;
            MusicRepo.Tracks(e, start, MusicRepo.Page, got =>
            {
                if (r != req || !HasBody()) return;
                loading = false;
                // Failed: asked again when the list needs more (the next scroll).
                if (got == null) { if (start == 0) Note.Set(T("error.hero")); return; }
                more = got.Count >= MusicRepo.Page;
                tracks.AddRange(got);
                List.SetCount(tracks.Count, keepFocus: start > 0);
                if (start != 0) return;
                if (tracks.Count == 0) Note.Set(T("music.empty"));
                // The playlist's length once its first page is there ("5 Titel · 28 Min."), the album's genre stays.
                if (e.Item.Kind == MusicKind.Playlist || e.Item.Detail == null)
                {
                    int min = (int)(tracks.Sum(t => t.Item.DurationMs) / 60_000);
                    var count = MusicPages.TrackCount(tracks.Count) + (more ? "+" : "");
                    Meta.Set(!more && min > 0 ? count + " · " + MediaText.Runtime(min) : count);
                }
            });
        }

        protected override void BindRow(ListRow c, int i)
        {
            var e = i < tracks.Count ? tracks[i] : null;
            c.Payload = e;
            c.Title = e == null ? "" : (i < 9 ? "0" + (i + 1) : (i + 1).ToString()) + " · " + e.Item.Title;
            c.Value = e != null && e.Item.DurationMs > 0 ? TimeText.Duration(e.Item.DurationMs) : "";
            if (i >= tracks.Count - 10) NeedMore();
        }

        protected override void RowClicked(ListRow c)
        {
            if (c.Payload is MusicEntry e) MusicPages.PlayAndShow(Host, e);
        }
    }

    /// <summary>
    /// An artist (14): the round picture, the name, ▷ (plays the artist), "Alle Titel"; the row "Alben" (only the artist's
    /// own) or, without any, "Weitere Interpreten".
    /// </summary>
    sealed class ArtistMusicPage : StackPage
    {
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly MediaCard cover;
        readonly float hx;
        readonly BaselineText heroTitle, heroMeta, heroText;
        readonly TextButton play, all;
        readonly BaselineText rowTitle;
        readonly float cardW;
        readonly RecyclingRow<MediaCard> row;
        /// <summary>The artist's page could not be read (20): the reason and „Erneut versuchen“ (Android 4029bd8).</summary>
        readonly StatusBlock status;
        MusicEntry entry;
        IReadOnlyList<MusicEntry> items = MusicPages.None;
        IReadOnlyList<MusicEntry> top = MusicPages.None;
        string coverArt;
        int req;

        public ArtistMusicPage(IStackHost host) : base(host)
        {
            this.Back();
            head = Heading("", T("music.artist"));
            cover = new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.ArtistRadius };
            hx = M + Px(400f);
            heroTitle = Text(Th.Title, Th.Ink, 700, hx, Px(364f), Right - hx);
            heroMeta = Text(Th.BodyLarge, Th.Muted, 400, hx, Px(410f), Right - hx);
            heroText = Text(Th.Body, Th.Ink, 400, hx, Px(454f), Right - hx);
            play = new TextButton(Th, T("music.play_artist"), primary: true, play: true);
            all = new TextButton(Th, T("music.all_tracks"), primary: false);
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(707f), ContentW * 0.7f);
            cardW = (ContentW - 4 * Th.CardGap) / 5;
            Item(cover, M, Px(270f), Px(350f), Px(350f));
            float pw = play.WidthFor();
            Item(play, hx, Px(500f), pw, Th.ButtonHeight);
            Item(all, hx + pw + Px(20f), Px(500f), all.WidthFor(), Th.ButtonHeight);
            int pad = Basics.RimPad(Th);
            row = new RecyclingRow<MediaCard>(cardW, Px(200f), Th.CardGap, () =>
            {
                var c = new MediaCard(Th, MediaCard.Card, row: true);
                c.Ok = () => { if (c.Payload is MusicEntry e) MusicPages.OpenMusic(Host, e); };
                return c;
            }, (c, i) => MusicPages.BindMusicCard(c, i < items.Count ? items[i] : null, (int)cardW, (int)Px(200f)));
            Put(row, M - pad, Px(735f) - pad, ContentW + 2 * pad, Px(200f) + 2 * pad);
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
            play.Ok = () => { if (entry != null) MusicPages.PlayAndShow(Host, entry); };
            all.Ok = () =>
            {
                var e = entry;
                if (e == null) return;
                var p = Host.Page(() => new TrackListPage(Host));
                p.BindTracks(T("music.all_tracks"), e, top);
                Host.Push(p);
            };
        }

        public override string Art => coverArt ?? (Th.Pages.TryGetValue("music", out var a) ? a : null);

        /// <summary>▷ first (one OK plays the artist; docs/design.md → Phase 2a deviations); „Erneut versuchen“ when the service did not answer.</summary>
        public override IFocusItem DefaultFocus() => status.Visibility ? (IFocusItem)status.Primary : play;

        /// <summary>The picture, the texts, ▷ and the row (hidden while the status view shows; „Alle Titel“ comes with the data).</summary>
        IEnumerable<View> Body => new View[] { cover, heroTitle, heroMeta, heroText, play, rowTitle, row };

        /// <summary>The artist's page could not be read (20): the reason and „Erneut versuchen“ instead of a page without albums.</summary>
        void Failed(MusicEntry e)
        {
            status.Bind(T("error.hero"), T("status.unreachable", e.Service.Name), MusicRepo.LastError ?? T("status.unreachable_text"),
                T("action.retry"), () => Bind(e));
            foreach (var v in Body) v.Hide();
            all.Hide();
            status.Show();
            var f = Act.Focused;
            if (IsShown && (Unchosen() || ReferenceEquals(f, play))) RequestFocus(status.Primary);
        }

        /// <summary>The round picture comes back with the row's pictures.</summary>
        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            int s = (int)Px(350f);
            cover.LoadPicture(cover.Payload as string, s, s, f => cover.Image = f);
        }

        public void Bind(MusicEntry e)
        {
            entry = e;
            int r = ++req;
            head.title.Set(e.Item.Title);
            heroTitle.Set(e.Item.Title);
            heroMeta.Set(e.Item.Detail ?? "");
            heroText.Set(T("music.artist_hint"));
            rowTitle.Set("");
            items = MusicPages.None;
            top = MusicPages.None;
            row.SetCount(0, keepFocus: false);
            all.Hide();
            bool wasFailed = status.Visibility;
            status.Hide();
            foreach (var v in Body) v.Show();
            if (wasFailed && IsShown) RequestFocus(play);
            Image(e.Item.LargeImageUrl ?? e.Item.ImageUrl);
            MusicRepo.Artist(e, page =>
            {
                if (r != req || !HasBody()) return;
                if (page == null) { Failed(e); return; }
                var a = new MusicEntry(e.Service, page.Artist);
                entry = a;
                head.title.Set(a.Item.Title);
                heroTitle.Set(a.Item.Title);
                if (a.Item.Detail != null) heroMeta.Set(a.Item.Detail);
                if (e.Item.ImageUrl == null) Image(a.Item.LargeImageUrl ?? a.Item.ImageUrl);
                top = page.TopTracks.Select(t => new MusicEntry(e.Service, t)).ToList();
                if (top.Count == 0) all.Hide(); else all.Show();
                bool own = page.Albums.Count > 0;
                items = (own ? page.Albums : page.Related).Select(i => new MusicEntry(e.Service, i)).ToList();
                rowTitle.Set(own ? T("music.albums") : items.Count > 0 ? T("music.more_artists") : "");
                // Tizen: SetCount binds the cards anew (Android: setCount, then rebind).
                row.SetCount(items.Count, keepFocus: false);
            });
        }

        void Image(string url)
        {
            coverArt = ClearKit.ArtOf(Th, url);
            Host.ArtChanged(this);
            cover.Payload = url;
            int s = (int)Px(350f);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
        }
    }
}
