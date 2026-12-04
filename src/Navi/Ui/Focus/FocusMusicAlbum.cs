using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Pages;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's album and playlist (Android's FocusMusicAlbum.kt; docs/designs.md → Fokus; mockup musik_album): the cover at
    /// the left with ▶ Abspielen and Zufällig under it, together as wide as the cover; the title, the artist and its line
    /// at the right, the tracks under them (number, title, length; the one that plays in the accent). Paged like Klar's
    /// (<see cref="TrackListPage"/>); OK on a track plays from there in its album or playlist. An artist's „Alle Titel“
    /// (<see cref="BindTracks"/>) shows its tracks as they are.
    /// </summary>
    sealed class FocusAlbumPage : StackPage
    {
        const float CoverW = 520f, ColX = 800f, ListY = 352f, RowH = 64f, RowPitch = 72f;

        readonly MediaCard cover;
        readonly FButton play, shuffle;
        readonly float colX;
        readonly BaselineText title, meta, note;
        readonly RecyclingGrid<FocusTrackRow> list;
        readonly PostOnce nextPage;
        MusicEntry entry;
        List<MusicEntry> tracks = new List<MusicEntry>();
        bool more = true, loading;
        int req;
        string coverArt, playingUri, crumbText;
        /// <summary>The rows show each track's cover and artist (a playlist, „Alle Titel“); an artist's tracks without the artist.</summary>
        bool pictures, artistTracks;

        public FocusAlbumPage(IStackHost host) : base(host)
        {
            nextPage = new PostOnce(Next);
            float cw = Px(CoverW);
            cover = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(12f) }, Px(176f), Px(170f), cw, cw);
            play = new FButton(Th, T("focus.music.play"), "play_fill");
            shuffle = new FButton(Th, T("focus.music.shuffle"), centred: true);
            colX = Px(ColX);
            title = Text(Px(72f), Th.Ink, 700, colX, Px(240f), Right - colX);
            meta = Text(Px(24f), Th.Muted, 400, colX, Px(292f), Right - colX);
            note = Text(Px(24f), Th.Muted, 400, colX, Px(400f), Right - colX, maxLines: 2);
            float h = Px(60f), sw = shuffle.WantedWidth(h);
            Item(play, Px(176f), Px(730f), cw - sw - Px(16f), h);
            Item(shuffle, Px(176f) + cw - sw, Px(730f), sw, h);
            int pad = Basics.RimPad(Th);
            float listY = Px(ListY);
            list = new RecyclingGrid<FocusTrackRow>(1, Right - colX, Px(RowH), 0f, Px(RowPitch), () =>
            {
                var r = new FocusTrackRow(Th);
                r.Ok = () => { if (r.Payload is MusicEntry e) MusicPages.PlayAndShow(Host, e); };
                r.Keys = k => k == "Left" && RequestFocus(play);
                return r;
            }, BindRow);
            Put(list, colX - pad, listY - pad, Right - colX + 2 * pad, Basics.RowsHeight(Th, listY, Px(RowH), Px(RowPitch)));
            foreach (var b in new[] { play, shuffle })
            {
                var button = b;
                b.Keys = k => k == "Right" && (button == shuffle || !shuffle.Visibility) && list.Count > 0 && list.FocusCurrent();
            }
        }

        public override string Art => coverArt;

        /// <summary>„Alle Titel“ names itself in the path (its artist is the place before it).</summary>
        public override string Crumb => crumbText ?? entry?.Item.Title;

        /// <summary>One OK plays the album (▶ first), like Klar's.</summary>
        public override IFocusItem DefaultFocus() => play;

        public override IFocusItem HeaderDown() => play;

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            int s = (int)Px(CoverW);
            cover.LoadPicture(cover.Payload as string, s, s, f => cover.Image = f);
        }

        void Cover(string url)
        {
            cover.Payload = url;
            int s = (int)Px(CoverW);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
            coverArt = url == null ? null : ThemeArt.Cover + url;
            Host.ArtChanged(this);
        }

        void PlayWidth(bool withShuffle)
        {
            float cw = Px(CoverW), h = Px(60f);
            Resize(play, withShuffle ? cw - shuffle.WantedWidth(h) - Px(16f) : cw);
            if (withShuffle) shuffle.Show(); else shuffle.Hide();
        }

        public void Bind(MusicEntry e)
        {
            entry = e;
            bool playlist = e.Item.Kind == MusicKind.Playlist;
            pictures = playlist;
            artistTracks = false;
            crumbText = null;
            title.Set(e.Item.Title);
            meta.Set(string.Join(" · ", new[] { e.Item.Subtitle, e.Item.Detail ?? "" }.Where(s => s.Length > 0)));
            play.Ok = () => MusicPages.PlayAndShow(Host, e);
            bool canShuffle = e.Service.Features.Contains(MusicFeature.Shuffle) && (playlist || e.Item.Kind == MusicKind.Album);
            shuffle.Ok = () =>
            {
                MusicPages.Routed(Host, cb => MusicRepo.Shuffle(e, cb));
                MusicPages.ShowPlayer(Host, e.Item);
            };
            PlayWidth(canShuffle);
            Cover(e.Item.LargeImageUrl ?? e.Item.ImageUrl);
            Reset();
            if (e.Item.TracksHidden) { note.Set(T("music.as_whole")); more = false; return; }
            Next();
        }

        /// <summary>An artist's „Alle Titel“: its picture, its name, the tracks as they are (no further pages); ▶ plays the artist.</summary>
        public void BindTracks(string heading, MusicEntry artist, IReadOnlyList<MusicEntry> all)
        {
            entry = artist;
            pictures = true;
            artistTracks = true;
            crumbText = heading;
            title.Set(artist.Item.Title);
            meta.Set(heading + " · " + MusicPages.TrackCount(all.Count));
            play.Ok = () => MusicPages.PlayAndShow(Host, artist);
            PlayWidth(false);
            Cover(artist.Item.LargeImageUrl ?? artist.Item.ImageUrl);
            Reset();
            more = false;
            tracks = new List<MusicEntry>(all);
            list.SetCount(tracks.Count, keepFocus: false);
            if (all.Count == 0) note.Set(T("music.empty"));
        }

        public override void OnShown()
        {
            // The track that plays now is in the accent: what the service tells while the page shows.
            MusicRepo.Watch(this, n =>
            {
                if (!HasBody()) return;
                var u = n?.Np.TrackUri;
                if (u != playingUri) { playingUri = u; list.Rebind(); }
            });
        }

        public override void OnHidden() => MusicRepo.Unwatch(this);

        void Reset()
        {
            req++;
            tracks = new List<MusicEntry>();
            more = true;
            loading = false;
            note.Set("");
            list.SetCount(0, keepFocus: false);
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
                if (got == null) { if (start == 0) note.Set(T("error.hero")); return; }
                more = got.Count >= MusicRepo.Page;
                tracks.AddRange(got);
                list.SetCount(tracks.Count, keepFocus: start > 0);
                if (start != 0) return;
                if (tracks.Count == 0) note.Set(T("music.empty"));
                // The length once the first page is there („10 Titel · 41 Min.“) after the artist.
                int min = (int)(tracks.Sum(t => t.Item.DurationMs) / 60_000);
                var count = string.Join(" · ", new[] { MusicPages.TrackCount(tracks.Count) + (more ? "+" : ""), !more && min > 0 ? MediaText.Runtime(min) : null }
                    .Where(s => s != null));
                // A playlist's own line already counts its tracks („Playlist · 5 Titel“): only its kind stays.
                var own = e.Item.Kind == MusicKind.Playlist ? e.Item.Subtitle.Split(new[] { " · " }, StringSplitOptions.None)[0] : e.Item.Subtitle;
                meta.Set(string.Join(" · ", new[] { own, count }.Where(s => s.Length > 0)));
            });
        }

        void BindRow(FocusTrackRow c, int i)
        {
            var e = i < tracks.Count ? tracks[i] : null;
            c.WithPicture = pictures;
            c.Sub = pictures && !artistTracks ? e?.Item.Subtitle ?? "" : "";
            if (pictures && e != null)
            {
                int s = (int)Px(50f);
                c.LoadPicture(e.Item.ImageUrl, s, s, f => c.Image = f);
            }
            c.Payload = e;
            c.Number = e == null ? "" : (i + 1).ToString();
            c.Title = e?.Item.Title ?? "";
            c.Length = e != null && e.Item.DurationMs > 0 ? TimeText.Duration(e.Item.DurationMs) : "";
            c.Playing = e != null && e.Item.Uri == playingUri;
            if (e == null) c.Hide(); else c.Show();
            if (i >= tracks.Count - 10 && !loading && more) nextPage.Post();
        }
    }

    /// <summary>
    /// A track's row in Fokus (Android's TrackRow): its number, title and length; the one that plays in the accent; focused
    /// the design's solid fill with dark text. With <see cref="WithPicture"/> the track's own small cover and its artist after
    /// the title (a playlist, „Alle Titel“). Texts are cut when they change, never in a focus step.
    /// </summary>
    sealed class FocusTrackRow : FocusItem
    {
        /// <summary>The muted text on a focused (white) row.</summary>
        const uint FocusMuted = 0xFF3A3D44;
        readonly ImageView fill;
        readonly RoundImage thumb;
        readonly BaselineText number, title, sub, length;
        string titleText = "", subText = "", image;
        bool playing, withPicture;
        float fillRadius = -1f;

        public FocusTrackRow(Theme th) : base(th, bare: true)
        {
            FairyX = 0.97f; FairyY = 0.1f; FairyScale = 0.36f;
            fill = AddOver(Basics.Placed(new ImageView()));
            fill.Hide();
            thumb = AddOver(new RoundImage());
            thumb.Hide();
            number = AddOver(new BaselineText(th.Px(21f), th.Muted, 400, HorizontalAlignment.End));
            title = AddOver(new BaselineText(th.Px(24f), th.Ink, 400));
            sub = AddOver(new BaselineText(th.Px(20f), th.Muted, 400));
            length = AddOver(new BaselineText(th.Px(21f), th.Muted, 400, HorizontalAlignment.End));
        }

        public string Number { set => number.Set(value ?? ""); }

        public string Title
        {
            get => titleText;
            set { value = value ?? ""; if (value == titleText) return; titleText = value; Name = value; Arrange(); }
        }

        public string Sub
        {
            set { value = value ?? ""; if (value == subText) return; subText = value; Arrange(); }
        }

        public string Length { set => length.Set(value ?? ""); }

        public bool Playing
        {
            set { if (value == playing) return; playing = value; Tint(); }
        }

        public bool WithPicture
        {
            set { if (value == withPicture) return; withPicture = value; if (value) thumb.Show(); else thumb.Hide(); Arrange(); }
        }

        /// <summary>The track's cover (a local file), or null.</summary>
        public string Image
        {
            get => image;
            set { if (value == image) return; image = value; thumb.Set(value); }
        }

        protected override void Sized()
        {
            Radius = Th.Px(12f);
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Basics.Tint(fill, Th.FocusSolid ?? Th.Ink);
            int s = (int)(BoxH - Th.Px(14f));
            thumb.Shape(s, s, Th.Px(6f), Th.PlaceholderTop, Th.PlaceholderBottom);
            Basics.Frame(thumb, BoxX + Th.Px(70f), BoxY + (BoxH - s) / 2, s, s);
            Arrange();
        }

        protected override void OnFocus(bool on)
        {
            if (on) fill.Show(); else fill.Hide();
            Tint();
        }

        void Tint()
        {
            bool f = Focused;
            uint ink = Th.FocusSolid.HasValue ? Th.FocusInk : Th.Light;
            title.Color = f ? ink : playing ? Th.On : Th.Ink;
            number.Color = f ? FocusMuted : playing ? Th.On : Th.Muted;
            length.Color = f ? FocusMuted : Th.Muted;
            sub.Color = f ? FocusMuted : Th.Muted;
        }

        /// <summary>The number at the left, the length at the right, the title (and the artist after it) between.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float baseLine = BoxY + BoxH / 2 + Th.Px(24f) * 0.36f;
            number.Place(BoxX + Th.Px(50f), baseLine, Th.Px(48f));
            length.Place(BoxX + BoxW - Th.Px(20f), baseLine, Th.Px(120f));
            if (!withPicture)
            {
                float w = BoxW - Th.Px(200f);
                title.Set(Basics.Fit(titleText, Th.Px(24f), 400, w));
                title.Place(BoxX + Th.Px(74f), baseLine, w);
                sub.Hide();
                return;
            }
            float x = BoxX + Th.Px(70f) + (BoxH - Th.Px(14f)) + Th.Px(20f);
            float room = BoxX + BoxW - Th.Px(150f) - x;
            var shown = Basics.Fit(titleText, Th.Px(24f), 400, room * 0.62f);
            float tw = Basics.Measure(shown, Th.Px(24f));
            title.Set(shown);
            title.Place(x, baseLine, Math.Max(1f, tw + Th.Px(4f)));
            if (subText.Length == 0) { sub.Hide(); return; }
            float sw = room - tw - Th.Px(16f);
            sub.Set(Basics.Fit(subText, Th.Px(20f), 400, Math.Max(1f, sw)));
            sub.Place(x + tw + Th.Px(16f), baseLine, Math.Max(1f, sw));
            sub.Show();
        }
    }
}
