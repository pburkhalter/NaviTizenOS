using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// A movie's details (11, 81 …; owner 2026-11-29, c2, e5, e6, e2): "Filmdetails", the title (in the library's case, like
    /// 81 …), „2025 · ab 12 · 2 Std. 36 Min. · Drama · ★ 7.4“, the overview, the compact action bar (▷ Abspielen /
    /// Weiterschauen / Erneut abspielen · Von vorne beginnen · Merken · Als gesehen markieren · ⌄ Mehr: Trailer), the pill
    /// „Teil der Sammlung „…“ · Film 2 von 3 ›“ when it is part of one, then the rows Extras, Besetzung and Ähnliche Filme
    /// (those it has), 300 px apart; in a lower row the page scrolls like Für dich (<see cref="Shelves"/>). The focus starts
    /// on ▷ (one OK plays it). Tizen: a trailer only on the web (YouTube) gets no button (no verified way to hand a URL to
    /// the TV's YouTube app on API 5).
    /// </summary>
    sealed class DetailsPage : StackPage
    {
        /// <summary>The rows' first title (render.py 707); 30 lower under the collection's pill (e5).</summary>
        const float FirstRow = 707f, PillShift = 30f;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly ScrollLayer body;
        readonly Shelves shelves;
        readonly BaselineText heroTitle, heroText, place;
        readonly MetaLine meta;
        readonly ActionBar bar;
        readonly CollectionPill collectionPill;
        readonly ChoicePill seeAll;
        readonly Shelves.Row extrasRow, castRow, similarRow;
        readonly List<Shelves.Row> rows;
        readonly RecyclingRow<MediaCard> extrasCards, similarCards;
        readonly RecyclingRow<PersonCell> castCells;
        IReadOnlyList<MediaItem> similar = new MediaItem[0], extras = new MediaItem[0];
        IReadOnlyList<Person> people = new Person[0];
        IReadOnlyList<MediaItem> trailers = new MediaItem[0];
        IReadOnlyList<string> webTrailers = new string[0];
        IReadOnlyList<string> genres = new string[0];
        CollectionRef collection;
        MediaItem item;
        /// <summary>The request service's view of the film (H2: row 2's „4K anfragen“, „⚠ Problem melden“), null without one.</summary>
        RequestDetails rq;
        int req;
        string itemArt;
        /// <summary><see cref="MediaRepo.Changes"/> when the details were asked (back from playback: "Weiterschauen" again).</summary>
        int askedChanges;

        public DetailsPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading(T("details.title"), T("details.subtitle"), subBase: 215f);
            body = new ScrollLayer(Px(Shelves.Clip), Ui.H);
            Add(body.Window);
            shelves = new Shelves(body, Th, () => Act.Focused, Scrolled);
            heroTitle = body.Text(Th.Hero, Th.Ink, 700, M, Px(347f), ContentW);
            meta = new MetaLine(body, Th, M, Px(391f), ContentW, Th.BodyLarge, Th.Muted);
            heroText = body.Text(Th.BodyLarge, Th.Ink, 400, M, Px(443f), ContentW);
            bar = new ActionBar(body, Th, M, Px(490f));
            // Tizen: made ahead with the page (the four actions, „Mehr“, the trailer; ★ and its rating).
            bar.Prepare(5, 3);
            meta.Prepare(2, 1, 0);
            collectionPill = body.Item(new CollectionPill(Th), M, Px(590f), Px(400f), Th.ButtonHeight);
            collectionPill.Hide();
            collectionPill.Ok = () => { var c = collection; if (c != null) CollectionPage.Open(Host, c.Id, c.Name); };
            collectionPill.Keys = k => k == "Up" && bar.FocusLast() || k == "Down" && FirstRowFocus();
            place = Text(Th.Body, Th.Muted, 400, M + backItem.WidthFor() - 2 * Px(BackButton.Inset) + Px(24f), Px(80f), ContentW * 0.6f);
            place.Hide();
            seeAll = new ChoicePill(Th, T("see_all") + "  ›", 0, inset: Px(16f));
            float sw = Basics.Measure(seeAll.Label, Th.Caption) + Px(32f);
            body.Item(seeAll, Right + Px(16f) - sw, Px(680f), sw, Px(40f));
            seeAll.Ok = () =>
            {
                var p = Host.Page(() => new OverviewPage(Host));
                p.ShowAll(item?.Kind ?? MediaKind.Movie);
                Host.Push(p);
            };
            // e6: the extras play from the start; their cards carry the ▷ disc and the running time.
            extrasCards = WatchPages.MediaRow(this, body, () => extras, c => { if (c.Payload is MediaItem it) Act.PlayMedia(it.Id, c, 0); },
                line: i => MediaText.Runtime(i.RuntimeMinutes), setup: c => c.PlayMark = true, keys: k => RowKey(extrasRow, k));
            extrasRow = new Shelves.Row(body.Text(Th.Section, Th.Ink, 700, M, Px(FirstRow), ContentW * 0.7f), extrasCards);
            castCells = People.CastRow(this, body, () => people, 735f, c => c.Keys = k => RowKey(castRow, k),
                p => People.OpenPerson(Host, p, item?.Title ?? ""), () => People.OpenCast(Host, people, item?.Title ?? ""));
            // The portraits are taller than the cards (240 + 100).
            castRow = new Shelves.Row(body.Text(Th.Section, Th.Ink, 700, M, Px(FirstRow), ContentW * 0.7f, text: T("cast.title")), castCells,
                pitch: PersonCell.Height + 100f);
            similarCards = WatchPages.MediaRow(this, body, () => similar, c => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); },
                barRoom: true, options: c => { if (c.Payload is MediaItem it) WatchPages.Options(Host, c, it, WatchPages.Context.None, Reload); },
                keys: k => RowKey(similarRow, k));
            similarRow = new Shelves.Row(body.Text(Th.Section, Th.Ink, 700, M, Px(FirstRow), ContentW * 0.7f, text: T("details.similar")),
                similarCards, seeAll);
            rows = new List<Shelves.Row> { extrasRow, castRow, similarRow };
            seeAll.Keys = k => k == "Down" && similarCards.FocusCurrent();
            bar.Down = () => collectionPill.Visibility && RequestFocus(collectionPill) || FirstRowFocus();
            shelves.Place(rows, new Shelves.Row[0], FirstRow);
        }

        public override string Art => itemArt;

        public override IFocusItem DefaultFocus() => (IFocusItem)bar.First ?? backItem;

        /// <summary>Back from playback or a mark elsewhere: the details again (the resume point, "Weiterschauen", ✓).</summary>
        public override void OnShown()
        {
            if (item != null && askedChanges != MediaRepo.Changes) Details(item);
        }

        public override void LibraryChanged() => OnShown();

        /// <summary>The rows follow the focus (a lower row scrolls the page like Für dich).</summary>
        public override void FocusMoved(IFocusItem f) => shelves.Follow(f);

        /// <summary>Back from a lower row goes up to the bar first.</summary>
        public override bool Dismiss()
        {
            if (!shelves.Scrolled) return false;
            shelves.Top();
            bar.Focus();
            return true;
        }

        public void Bind(MediaItem it)
        {
            item = it;
            heroTitle.Set(it.Title);
            genres = new string[0];
            trailers = new MediaItem[0];
            webTrailers = new string[0];
            collection = null;
            rq = null;
            heroText.Set(it.Overview ?? "");
            bar.Reset();
            Facts(it);
            similar = new MediaItem[0];
            extras = new MediaItem[0];
            people = new Person[0];
            collectionPill.Hide();
            shelves.Place(rows, new Shelves.Row[0], FirstRow);
            similarCards.SetCount(0, keepFocus: false);
            extrasCards.SetCount(0, keepFocus: false);
            castCells.SetCount(0, keepFocus: false);
            itemArt = ClearKit.ArtOf(Th, it.Image(ImageKind.Backdrop, 1280));
            Details(it);
        }

        /// <summary>The details again after a change made here (a mark, „Merken“).</summary>
        void Reload() { if (item != null) Details(item); }

        void Details(MediaItem it)
        {
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Details(it.Id, d =>
            {
                if (r != req || d == null || !HasBody()) return;
                item = d.Item;
                genres = d.Genres;
                trailers = d.Trailers;
                webTrailers = d.TrailerUrls;
                if (!string.IsNullOrEmpty(d.Item.Overview)) heroText.Set(d.Item.Overview);
                Facts(d.Item);
                collection = d.Collection;
                if (d.Collection != null)
                {
                    collectionPill.Bind(T("collection.part_of", d.Collection.Name, d.Collection.Index, d.Collection.Count));
                    body.Resize(collectionPill, collectionPill.WidthFor());
                    collectionPill.Show();
                }
                else collectionPill.Hide();
                bool same = similar.Select(s => s.Id).SequenceEqual(d.Similar.Select(s => s.Id));
                similar = d.Similar;
                extras = d.Extras;
                people = d.People;
                extrasRow.Title.Set(T("details.extras", d.Extras.Count));
                similarCards.SetCount(similar.Count, keepFocus: same);
                similarCards.Rebind();
                extrasCards.SetCount(extras.Count);
                extrasCards.Rebind();
                castCells.SetCount(People.CastCount(people));
                castCells.Rebind();
                shelves.Place(rows, rows.Where(x => x.Cells.Count > 0).ToList(), d.Collection != null ? FirstRow + PillShift : FirstRow);
                // H2: the request service's view of the film, corrected by the library (it has the film).
                RequestPages.Details(d.Item, rd =>
                {
                    if (r != req || rd == null || !HasBody()) return;
                    rq = RequestsRepo.LibraryView(rd);
                    if (item != null) Facts(item);
                });
            });
        }

        /// <summary>The meta line and the bar for [movie]'s state (c2); „Mehr“: the library's own trailer (E4).</summary>
        void Facts(MediaItem movie)
        {
            var line = MediaText.MovieLine(movie, genres);
            bool rated = movie.Rating > 0f;
            var parts = new List<MetaLine.Part> { MetaLine.Part.Of(rated && line.Length > 0 ? line + " · " : line) };
            if (rated) parts.Add(MetaLine.Part.IconOf("star_filled", MediaText.Rating(movie.Rating), bold: true));
            meta.Set(parts);
            bool started = WatchPages.Started(movie) && !movie.Played;
            bar.Set(new[]
            {
                new ActionBar.Action("play", movie.Played ? T("action.replay") : started ? T("action.resume") : T("action.play"),
                    () => Act.PlayMedia(movie.Id, bar.First, movie.Played ? 0 : Playback.PlayerScreen.Resume), primary: true),
                new ActionBar.Action("start", T("action.from_start_long"), () => Act.PlayMedia(movie.Id, bar.First, 0)),
                new ActionBar.Action("bookmark", movie.Favorite ? T("action.unsave") : T("action.save"), () => ToggleFavorite(movie), on: movie.Favorite),
                new ActionBar.Action("check", movie.Played ? T("action.mark_unplayed") : T("action.mark_played"), () => TogglePlayed(movie), on: movie.Played),
            }, WatchPages.TrailerActions(Host, bar, trailers, webTrailers)
                .Concat(RequestPages.Actions(Host, movie, rq, () => RequestPages.Focused(Host) ?? bar.First, Reload)).ToList());
        }

        void ToggleFavorite(MediaItem it) => MediaRepo.SetFavorite(it.Id, !it.Favorite, ok => Done(ok));

        void TogglePlayed(MediaItem it) => MediaRepo.SetPlayed(it.Id, !it.Played, ok => Done(ok));

        void Done(bool ok)
        {
            if (ok) { if (HasBody()) Reload(); }
            else Act.Say(T("action.failed"), 4);
        }

        /// <summary>The first row's current card (Down from the bar or the collection's pill).</summary>
        bool FirstRowFocus() => shelves.Shown.Count > 0 && shelves.Shown[0].Cells.FocusCurrent();

        /// <summary>Up and Down between the rows; Up from the first row to the collection's pill or the bar; „Alle ansehen“ when above.</summary>
        bool RowKey(Shelves.Row r, string k)
        {
            if (k == "Down") return shelves.Down(r);
            if (k != "Up") return false;
            if (r == similarRow && seeAll.Visibility && Act.Focused is IFocusItem f && Ui.TopLeft(f.View).x + f.View.SizeWidth > Ui.TopLeft(seeAll).x)
                return RequestFocus(seeAll);
            return shelves.Up(r) || collectionPill.Visibility && RequestFocus(collectionPill) || bar.FocusLast();
        }

        /// <summary>Scrolled: the head gives way to the title beside „‹ Zurück“.</summary>
        void Scrolled(bool on)
        {
            place.Set(on ? "·   " + T("path", T("details.title"), item?.Title ?? "") : "");
            if (on) { head.title.Hide(); head.subtitle.Hide(); place.Show(); }
            else { head.title.Show(); head.subtitle.Show(); place.Hide(); }
        }
    }
}
