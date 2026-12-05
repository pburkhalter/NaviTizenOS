using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Pages;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's artist (Android's FocusMusicArtist.kt; docs/designs.md → Fokus; mockup musik_kuenstler): the round picture at
    /// the left with ▶ Abspielen and Zufällig under it, together as wide as the picture; at the right the name, its line,
    /// „Beliebt“ (the top five tracks: OK plays from there, „Alle Titel“ when there are more) and the albums (or related
    /// artists) as a row of covers. The colour field is the picture's. Data like Klar's artist page
    /// (<see cref="ArtistMusicPage"/>): <see cref="MusicRepo.Artist"/>.
    /// </summary>
    sealed class FocusArtistPage : StackPage
    {
        const float Pic = 420f, Col = 720f, RowY = 820f, Gap = 26f;
        const int TopN = 5;

        readonly MediaCard picture;
        readonly FButton play, shuffle, allTracks;
        readonly float colX, cellW;
        readonly BaselineText name, meta, topTitle, rowTitle;
        readonly FocusTrackRow[] topRows = new FocusTrackRow[TopN];
        readonly RecyclingRow<MediaCard> row;
        readonly StatusBlock status;
        MusicEntry entry;
        IReadOnlyList<MusicEntry> top = MusicPages.None, items = MusicPages.None;
        string art;
        int req;

        public FocusArtistPage(IStackHost host) : base(host)
        {
            float pw = Px(Pic);
            picture = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = pw / 2 }, Px(176f), Px(170f), pw, pw);
            play = new FButton(Th, T("focus.music.play"), "play_fill");
            shuffle = new FButton(Th, T("focus.music.shuffle"), centred: true);
            colX = Px(Col);
            name = Text(Px(72f), Th.Ink, 700, colX, Px(240f), Right - colX);
            meta = Text(Px(24f), Th.Muted, 400, colX, Px(292f), Right - colX);
            topTitle = Text(Px(22f), Th.Muted, 500, colX, Px(368f), Right - colX, text: T("focus.music.popular"));
            float h = Px(60f), sw = shuffle.WantedWidth(h);
            Item(play, Px(176f), Px(170f) + pw + Px(36f), pw - sw - Px(16f), h);
            Item(shuffle, Px(176f) + pw - sw, Px(170f) + pw + Px(36f), sw, h);
            for (int i = 0; i < TopN; i++)
            {
                int at = i;
                var r = Item(new FocusTrackRow(Th), colX - Px(20f), Px(392f) + i * Px(66f), Right - colX + Px(20f), Px(60f));
                r.Number = (i + 1).ToString();
                r.Ok = () => { if (at < top.Count) MusicPages.PlayAndShow(Host, top[at]); };
                r.Keys = k => k == "Left" && RequestFocus(play);
                r.Hide();
                topRows[i] = r;
            }
            allTracks = new FButton(Th, T("music.all_tracks"), centred: true);
            float ah = Px(48f);
            Item(allTracks, colX, Px(392f) + TopN * Px(66f) + Px(6f), allTracks.WantedWidth(ah), ah);
            allTracks.Ok = () =>
            {
                var e = entry;
                if (e == null) return;
                var p = Host.Page(() => new FocusAlbumPage(Host));
                p.BindTracks(T("music.all_tracks"), e, top);
                Host.Push(p);
            };
            allTracks.Hide();
            rowTitle = Text(Px(22f), Th.Muted, 500, M, Px(RowY), ContentW);
            cellW = (ContentW - 6 * Px(Gap)) / 7;
            float ch = cellW + Px(MediaCard.SquareLabel);
            int pad = Basics.RimPad(Th);
            row = new RecyclingRow<MediaCard>(cellW, ch, Px(Gap), () =>
            {
                var c = new MediaCard(Th, MediaCard.Square, row: true) { Radius = Px(10f) };
                c.Ok = () => { if (c.Payload is MusicEntry e) MusicViews.Open(Host, e); };
                return c;
            }, (c, i) =>
            {
                var e = i < items.Count ? items[i] : null;
                c.Payload = e;
                if (e == null) { c.Hide(); return; }
                c.Show();
                c.Title = e.Item.Title;
                c.Subtitle = e.Item.Subtitle;
                c.LoadPicture(e.Item.ImageUrl, (int)cellW, (int)cellW, f => c.Image = f);
            });
            Put(row, M - pad, Px(RowY + 22f) - pad, ContentW + 2 * pad, ch + 2 * pad);
            play.Ok = () => { if (entry != null) MusicPages.PlayAndShow(Host, entry); };
            shuffle.Ok = () => { if (entry != null) MusicRepo.Shuffle(entry, err => { if (err != null) Act.Toast(err); }); };
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
        }

        public override string Art => art;
        public override string Crumb => entry?.Item.Title;

        public override IFocusItem DefaultFocus() => status.Visibility ? (IFocusItem)status.Primary : play;

        public override IFocusItem HeaderDown() => DefaultFocus();

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            int s = (int)Px(Pic);
            picture.LoadPicture(picture.Payload as string, s, s, f => picture.Image = f);
        }

        public void Bind(MusicEntry e)
        {
            entry = e;
            int r = ++req;
            name.Set(e.Item.Title);
            meta.Set(e.Item.Detail ?? "");
            top = MusicPages.None;
            items = MusicPages.None;
            BindTop();
            rowTitle.Set("");
            row.SetCount(0, keepFocus: false);
            bool wasFailed = status.Visibility;
            status.Hide();
            if (wasFailed && IsShown) RequestFocus(play);
            Image(e.Item.LargeImageUrl ?? e.Item.ImageUrl);
            MusicRepo.Artist(e, page =>
            {
                if (r != req || !HasBody()) return;
                if (page == null)
                {
                    status.Bind(T("error.hero"), T("status.unreachable", e.Service.Name), MusicRepo.LastError ?? T("status.unreachable_text"),
                        T("action.retry"), () => Bind(e));
                    status.Show();
                    if (IsShown && Unchosen()) RequestFocus(status.Primary);
                    return;
                }
                var a = new MusicEntry(e.Service, page.Artist);
                entry = a;
                name.Set(a.Item.Title);
                if (a.Item.Detail != null) meta.Set(a.Item.Detail);
                if (e.Item.ImageUrl == null) Image(a.Item.LargeImageUrl ?? a.Item.ImageUrl);
                top = page.TopTracks.Select(t => new MusicEntry(e.Service, t)).ToList();
                BindTop();
                bool own = page.Albums.Count > 0;
                items = (own ? page.Albums : page.Related).Select(i => new MusicEntry(e.Service, i)).ToList();
                rowTitle.Set(own ? T("music.albums") : items.Count > 0 ? T("music.more_artists") : "");
                row.SetCount(items.Count, keepFocus: false);
            });
        }

        /// <summary>„Beliebt“: the first five tracks; „Alle Titel“ when there are more.</summary>
        void BindTop()
        {
            if (top.Count == 0) topTitle.Hide(); else topTitle.Show();
            for (int i = 0; i < TopN; i++)
            {
                var r = topRows[i];
                var e = i < top.Count ? top[i] : null;
                if (e == null) { if (r.Focused) RequestFocus(play); r.Hide(); continue; }
                r.Title = e.Item.Title;
                // A track's second line is its artist: the page names it already.
                r.Length = "";
                r.Show();
            }
            if (top.Count > TopN) allTracks.Show(); else allTracks.Hide();
        }

        void Image(string url)
        {
            art = url == null ? null : ThemeArt.Cover + url;
            Host.ArtChanged(this);
            picture.Payload = url;
            int s = (int)Px(Pic);
            picture.LoadPicture(url, s, s, f => picture.Image = f);
        }
    }
}
