using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Pages;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's Musik (Android's ui/focus/FocusMusic.kt; docs/designs.md → Fokus): Klar's Musik page with Fokus's own views
    /// wherever Musik opens them (<see cref="MusicViews"/>: Für dich, the library, Suche): Für dich
    /// (<see cref="FocusMusicHomePage"/>), the player (<see cref="FocusPlayerPage"/>), album or playlist
    /// (<see cref="FocusAlbumPage"/>), the artist (<see cref="FocusArtistPage"/>), the library's grids
    /// (<see cref="FocusMusicGridPage"/>), the Audioausgabe (<see cref="FocusOutputPage"/>) and the grouping
    /// (<see cref="FocusGroupPage"/>). MusicViews is set once per process (a design change restarts Navi).
    /// </summary>
    static class FocusMusic
    {
        public static Screen Create(IPageHost host, Theme th)
        {
            MusicViews.Start = h => new FocusMusicHomePage(h);
            MusicViews.Player = (h, hint) =>
            {
                var p = h.Page(() => new FocusPlayerPage(h));
                p.Expect(hint);
                h.Push(p);
            };
            MusicViews.TrackList = (h, e) =>
            {
                var p = h.Page(() => new FocusAlbumPage(h));
                p.Bind(e);
                h.Push(p);
            };
            // Fokus has no library page with tabs: the header's sections switch between its grids.
            MusicViews.Library = (h, f) => FocusMusicGridPage.Open(h, f);
            MusicViews.Grid = (h, f) => FocusMusicGridPage.Open(h, f);
            MusicViews.List = (h, title, l) =>
            {
                var p = h.Page(() => new FocusMusicGridPage(h));
                p.ShowList(title, l);
                h.Push(p);
            };
            MusicViews.Artist = (h, e) =>
            {
                var p = h.Page(() => new FocusArtistPage(h));
                p.Bind(e);
                h.Push(p);
            };
            MusicViews.Output = h =>
            {
                var p = h.Page(() => new FocusOutputPage(h));
                p.Bind();
                h.Push(p);
            };
            return new FocusMusicScreen(host, th);
        }
    }

    /// <summary>
    /// Musik in Fokus (Android's FocusMusicScreen): Klar's Musik page whose header switches between Für dich, the library's
    /// grids the services offer (Alben, Interpreten, Playlists, Radio) and Gäste, shown over Für dich and the library grids
    /// (<see cref="Sections"/>). Its views one OK away are built ahead like Klar's.
    /// </summary>
    sealed class FocusMusicScreen : MusicScreen
    {
        public FocusMusicScreen(IPageHost host, Theme th) : base(host, th) { }

        protected override void LikelyViews()
        {
            Likely(() => new FocusPlayerPage(this), near: true);
            Likely(() => new FocusAlbumPage(this), near: true);
            Likely(() => new FocusMusicGridPage(this), near: true);
            Likely(() => new FocusArtistPage(this), near: true);
            Likely(() => new FocusOutputPage(this), near: true);
            Likely(() => new FocusGroupPage(this), near: false);
        }

        static readonly (MusicFeature feature, string label)[] tabs =
        {
            (MusicFeature.Albums, "music.albums"), (MusicFeature.Artists, "music.artists"),
            (MusicFeature.Playlists, "music.playlists"), (MusicFeature.Stations, "music.radio"),
        };

        /// <summary>The switch over Für dich and a library grid; none over the other views (album, player, …).</summary>
        public override Sections Sections()
        {
            if (!(ForYou is FocusMusicHomePage home)) return null;
            MusicFeature? feature;
            if (Top is FocusMusicHomePage) feature = null;
            else if (Top is FocusMusicGridPage g && g.LibraryFeature is MusicFeature f) feature = f;
            else return null;
            var available = MusicRepo.Features();
            var labels = tabs.Where(t => available.Contains(t.feature)).ToList();
            var entries = new List<Section>
            {
                new Section(T("music.for_you"), _ => { PopToFirst(); Top.FocusDefault(); }),
            };
            foreach (var (key, label) in labels)
                entries.Add(new Section(T(label), _ =>
                {
                    if (Top == ForYou) MusicViews.Grid(this, key);
                    else if (Top is FocusMusicGridPage grid && grid.LibraryFeature != key)
                    {
                        // The grid on top shows the other section itself (Replace takes the same view): no second grid
                        // made in the key's frame, as Ansehen's Filme ↔ Serien.
                        grid.Show(key);
                        Replace(grid);
                    }
                    else Top.FocusDefault();
                }));
            entries.Add(new Section(T("music.guests"), trigger =>
            {
                // The guests' sheet lies over Für dich (Tizen: a layer of that view, built ahead).
                if (Top != ForYou) PopToFirst();
                home.OpenGuests(Host.Kit.SectionPart() ?? trigger);
            }));
            int active = feature == null ? 0 : labels.FindIndex(t => t.feature == feature) + 1;
            return new Sections(entries, active);
        }
    }
}
