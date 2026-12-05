using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Pages;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's library grid (Android's FocusMusicGrid.kt; docs/designs.md → Fokus): Alben, Interpreten (round), Playlists,
    /// Radio or a list of Für dich as covers with their caption, eight to a row, under one small label with the count;
    /// paged like Klar's (<see cref="MusicGridPage"/>). The path names the grid; the colour field follows the focused cover.
    /// </summary>
    sealed class FocusMusicGridPage : StackPage
    {
        const int Cols = 8;
        const float Gap = 26f, GapY = 14f, LabelY = 160f;

        MusicFeature feature = MusicFeature.Albums;
        string title = "", rowText = "";
        readonly BaselineText label, note;
        readonly float cellW, cellH;
        readonly RecyclingGrid<MediaCard> grid;
        readonly PostOnce nextPage;
        List<MusicEntry> items = new List<MusicEntry>();
        bool more = true, loading;
        int req, total = -1;
        string focusArt;

        public FocusMusicGridPage(IStackHost host) : base(host)
        {
            nextPage = new PostOnce(Next);
            label = Text(Px(22f), Th.Muted, 500, M, Px(LabelY), ContentW);
            note = Text(Px(24f), Th.Muted, 400, M, Px(LabelY + 70f), ContentW);
            cellW = (ContentW - (Cols - 1) * Px(Gap)) / Cols;
            cellH = cellW + Px(MediaCard.SquareLabel);
            int pad = Basics.RimPad(Th);
            float top = Px(LabelY + 26f);
            grid = new RecyclingGrid<MediaCard>(Cols, cellW, cellH, Px(Gap), cellH + Px(GapY), () =>
            {
                var c = new MediaCard(Th, MediaCard.Square, row: true);
                c.Ok = () => { if (c.Payload is MusicEntry e) MusicViews.Open(Host, e); };
                c.FocusChanged += (item, on) => { if (on) Focused(item.Payload as MusicEntry); };
                // Up from the first row: the header's active section (the switch between the grids), not the path.
                c.Keys = k => k == "Up" && grid.FocusIndex < Cols && LibraryFeature != null
                    && Act.Kit.SectionPart() is IFocusItem s && Act.RequestFocus(Act.Current, s);
                return c;
            }, (c, i) =>
            {
                var e = i < items.Count ? items[i] : null;
                c.Payload = e;
                if (e == null) c.Hide();
                else
                {
                    c.Show();
                    c.Title = e.Item.Title;
                    c.Subtitle = e.Item.Kind == MusicKind.Artist ? "" : e.Item.Subtitle;
                    c.Radius = e.Item.Kind == MusicKind.Artist ? cellW / 2 : Px(10f);
                    c.LoadPicture(e.Item.ImageUrl, (int)cellW, (int)cellW, f => c.Image = f);
                }
                if (i >= items.Count - 10 && !loading && more) nextPage.Post();
            });
            Put(grid, M - pad, top - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, top, cellH, cellH + Px(GapY)));
        }

        /// <summary>Pushes the grid of [f] (a library section, Für dich's „Deine Playlists ›“).</summary>
        public static void Open(IStackHost host, MusicFeature f)
        {
            var p = host.Page(() => new FocusMusicGridPage(host));
            p.Show(f);
            host.Push(p);
        }

        /// <summary>The library section it shows (the header's sections), null for a list of Für dich.</summary>
        public MusicFeature? LibraryFeature { get; private set; }

        public override string Art => focusArt;
        public override string Crumb => title.Length > 0 ? title : null;
        protected override IRecycling Content => grid;

        public override IFocusItem DefaultFocus() => grid.Ready() ? grid.CellFor(grid.FocusIndex) : null;

        /// <summary>Up from the grid's first row: the header's active section.</summary>
        public override IFocusItem HeaderDown() => DefaultFocus();

        void Focused(MusicEntry e)
        {
            if (!(e?.Item.ImageUrl is string u)) return;
            var a = ThemeArt.Cover + u;
            if (a == focusArt) return;
            focusArt = a;
            Host.ArtChanged(this);
        }

        /// <summary>A list as it is (Für dich's rows): no further pages.</summary>
        public void ShowList(string t0, IReadOnlyList<MusicEntry> list)
        {
            LibraryFeature = null;
            req++;
            title = t0;
            items = new List<MusicEntry>(list);
            more = false;
            loading = false;
            total = list.Count;
            focusArt = null;
            label.Set(MusicPages.WithCount(t0, list.Count));
            note.Set(list.Count == 0 ? T("music.empty") : "");
            grid.SetCount(items.Count, keepFocus: false);
            if (IsShown && items.Count > 0 && Unchosen()) grid.FocusCurrent(0);
        }

        public void Show(MusicFeature f)
        {
            LibraryFeature = f;
            feature = f;
            req++;
            items = new List<MusicEntry>();
            more = true;
            loading = false;
            total = -1;
            focusArt = null;
            grid.SetCount(0, keepFocus: false);
            note.Set("");
            switch (f)
            {
                case MusicFeature.Artists: title = T("music.artists"); rowText = T("music.your_artists"); break;
                case MusicFeature.Playlists: title = T("music.playlists"); rowText = T("music.your_playlists"); break;
                case MusicFeature.Stations: title = T("music.radio"); rowText = T("music.your_stations"); break;
                default: title = T("music.albums"); rowText = T("music.your_albums"); break;
            }
            label.Set(rowText);
            int r = req;
            if (MusicPages.KindOf(f) is MusicKind k)
                MusicRepo.Count(k, n =>
                {
                    if (r != req || n < 0 || !HasBody()) return;
                    total = n;
                    label.Set(MusicPages.WithCount(rowText, n));
                    if (items.Count >= n) more = false;
                });
            Next();
        }

        /// <summary>The next page (one request at a time; stops at a short page or the total).</summary>
        void Next()
        {
            if (loading || !more) return;
            loading = true;
            int r = req;
            int start = items.Count;
            MusicRepo.List(feature, start, MusicRepo.Page, list =>
            {
                if (r != req || !HasBody()) return;
                loading = false;
                if (list == null) { if (start == 0) note.Set(T("error.hero")); return; }
                items.AddRange(list);
                more = list.Count > 0 && feature != MusicFeature.Stations && (total < 0 || items.Count < total);
                bool first = start == 0;
                grid.SetCount(items.Count, keepFocus: !first);
                if (!first) return;
                note.Set(items.Count == 0 ? T("music.empty") : "");
                if (IsShown && items.Count > 0 && Unchosen()) grid.FocusCurrent(0);
            });
        }
    }
}
