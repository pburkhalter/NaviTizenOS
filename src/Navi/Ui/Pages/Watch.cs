using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Ansehen in the design (Android's ui/pages/Watch.kt; docs/design.md; design views 01/02 library, 21/22
    /// all, 23/24 genres, 55… genre results, 11 details, 12/58/59 episodes, 19 empty list, 43 loading): one screen with a
    /// stack of views. The first is the library with the section switch (Filme · Serien · Live-TV, those available)
    /// and the tabs (Für dich · Alle · Genres · Liste); a tab, a card or "Details" pushes a view, Back pops it and restores
    /// its focus, Back on the library leaves Ansehen. Data only through <see cref="MediaRepo"/>; the background follows the
    /// view's selected item.
    /// </summary>
    sealed class WatchScreen : StackScreen
    {
        readonly LibraryPage library;

        public WatchScreen(IPageHost host, Theme th) : base(host, th)
        {
            library = new LibraryPage(this);
            Begin(library);
            // A section shown or hidden while Ansehen is in front (`ui.navHide` over the API, the phone page or Bereiche): the
            // switch follows at once, centred again; behind another page the next OnShow does it.
            PluginRegistry.Config?.OnChange(this, () => { if (Host.Current == this) library.SyncSections(); });
            Likely(() => new DetailsPage(this), near: true, again: true);
            Likely(() => new SeriesDetailsPage(this), near: true, again: true);
            Likely(() => new EpisodesPage(this), near: true);
            Likely(() =>
            {
                var p = new OverviewPage(this);
                p.Ahead(MediaKind.Movie);
                return p;
            }, near: false);
            Likely(() => new GenresPage(this), near: false);
            // Ansehen phase 2: the tab Studios / Sender (F5) like Genres; a person's, a collection's and a studio's pages are
            // made when first opened (one row of cards each).
            Likely(() => new StudiosPage(this), near: false);
            // Anfragen (H2), while the request service is ready: a title's page one OK from Entdecken, its full lists, and
            // the request and problem sheets of the details.
            Likely(() => new RequestTitlePage(this), near: true, when: RequestsRepo.Ready);
            Likely(() => new RequestBrowsePage(this), near: false, when: RequestsRepo.Ready);
            // Entdecken's field opens Suche's keyboard for the request service (s2).
            Likely(() => new SearchPage(this), near: false, when: RequestsRepo.Ready);
            LikelyForm(() => new RequestSheet(this), RequestsRepo.Ready);
            LikelyForm(() => new IssueSheet(this), RequestsRepo.Ready);
        }

        /// <summary>After its likely views the video player's views (<see cref="Navi.Playback.PlayerSpare"/>): a film's OK only binds them.</summary>
        public override bool BuildAhead() => base.BuildAhead() || Navi.Playback.PlayerSpare.BuildAhead();

        public override void DropAhead()
        {
            base.DropAhead();
            Navi.Playback.PlayerSpare.Drop();
        }

        public override string Key => "watch";

        /// <summary>Entdecken's search (H2) on this stack: a keyboard's letters and digits type into it, as in Suche.</summary>
        public override bool OnKey(string key) => Top is SearchPage p && (p.ListenKey(key) || p.TypeKey(key));

        public override void Prepare() => library.Load();

        public override void OnShow()
        {
            base.OnShow();
            // The sections follow what is set up meanwhile (a library connected, live TV, `ui.navHide`).
            library.SyncSections();
            library.Refresh();
        }

        public override void ShowSection(string section)
        {
            PopToFirst();
            library.ShowSection(section == Nav.WatchDefault || section == Nav.Watch ? null : section);
            if (Host.Current == this) { library.FocusDefault(); Host.RefreshBackground(); }
        }

        public override void Home(string section) => ShowSection(section);

        /// <summary>A media card's options (d1) are built ahead with the views.</summary>
        protected override bool HasOptions => true;

        /// <summary>The focus moved: Für dich scrolls to a lower row that has it (a5/a6).</summary>
        public override void OnFocus(IFocusItem item)
        {
            base.OnFocus(item);
            library.Follow(item);
        }

        /// <summary>The API's view of Filme/Serien: their Alle overview (it opens in the look the config keeps for the library).</summary>
        public override bool ShowView(string view) => OverviewPage.IsLook(view) && library.OpenAll();

        /// <summary>The API's item: a movie's or a series' details, an episode's series' episodes, over the library.</summary>
        public override bool ShowItem(string itemId)
        {
            MediaRepo.Details(itemId, d =>
            {
                var item = d?.Item;
                if (item == null || !library.HasBody()) return;
                PopToFirst();
                if (item.Kind == MediaKind.Episode) WatchPages.Episodes(this, item);
                else if (item.Kind == MediaKind.Series) WatchPages.SeriesDetails(this, item);
                else WatchPages.Details(this, item);
            });
            return true;
        }
    }

    /// <summary>Android's top-level helpers of Watch.kt: opening a card, the guide's palette, a row of media cards.</summary>
    static class WatchPages
    {
        /// <summary>Where a card's options were asked (d1): its row offers to leave it („Aus Weiterschauen entfernen“ …).</summary>
        public enum Context { None, Continue, NextUp }

        /// <summary>
        /// The options of a media card or row on a long OK (owner 2026-11-29, D1, draft d1; Android's showOptions): Abspielen
        /// (with „ab 39:10“ when it resumes) · Von vorne (when started) · Als gesehen / ungesehen markieren · Merken / Nicht
        /// mehr merken (an episode: its series) · the row's „Aus … entfernen“ · Zur Serie › (an episode) · Details ›. A change
        /// asks the library, then [changed] lets the page show it; a failure is said by the fairy.
        /// </summary>
        public static void Options(IStackHost host, FocusItem from, MediaItem item, Context context, Action changed)
        {
            var act = host.Main;
            var actions = new List<SheetEntry>();
            var links = new List<SheetEntry>();
            bool series = item.Kind == MediaKind.Series, episode = item.Kind == MediaKind.Episode;
            bool resumes = !series && Started(item) && !item.Played;
            void Done(bool ok) { if (ok) changed?.Invoke(); else act.Say(T("action.failed"), 4); }

            actions.Add(new SheetEntry("play", T("action.play"), () => PlayItem(host, item, from, Playback.PlayerScreen.Resume),
                hint: resumes && item.PositionMs > 0 ? T("action.play_from", MediaText.Clock(item.PositionMs)) : null));
            if (resumes) actions.Add(new SheetEntry("start", T("action.from_start"), () => act.PlayMedia(item.Id, from, 0)));
            bool played = item.Played;
            actions.Add(new SheetEntry("check", played ? T("action.mark_unplayed") : T("action.mark_played"),
                () => MediaRepo.SetPlayed(item.Id, !played, Done)));
            // „Merken“ is the person's list of movies and series: on an episode it is its series' (its state comes with the
            // series' details, usually cached; the label follows when they answer).
            var listId = episode ? item.SeriesId : item.Id;
            bool saved = !episode && item.Favorite;
            SheetEntry save = null;
            if (listId != null)
            {
                save = new SheetEntry("bookmark", saved ? T("action.unsave") : T("action.save"), () => MediaRepo.SetFavorite(listId, !saved, Done));
                actions.Add(save);
            }
            if (context == Context.Continue)
                actions.Add(new SheetEntry("remove", T("action.remove_continue"), () => MediaRepo.ResetProgress(item.Id, Done)));
            if (context == Context.NextUp && item.SeriesId != null)
                actions.Add(new SheetEntry("remove", T("action.remove_next_up"), () => MediaRepo.HideNextUp(item.SeriesId, item.Id, Done)));
            if (episode && item.SeriesId != null) links.Add(new SheetEntry(null, T("action.to_series"), () => SeriesDetails(host, item), link: true));
            links.Add(new SheetEntry(null, T("action.details"), () => OpenDetails(host, item), link: true));

            var sheet = host.Options(from, episode ? item.Name : item.Title, OptionsMeta(item), actions, links);
            if (sheet != null && episode && save != null) MediaRepo.Details(listId, d =>
            {
                if (d?.Item == null) return;
                saved = d.Item.Favorite;
                sheet.Relabel(save, saved ? T("action.unsave") : T("action.save"));
            });
        }

        /// <summary>The sheet's line about [item]: „Aurora · Staffel 2, Folge 4 · noch 12 Min.“, „2025 · 2 Std. 36 Min.“, „2023– · 3 Staffeln“.</summary>
        static string OptionsMeta(MediaItem item)
        {
            var left = MediaText.Left(item);
            var time = left.Length > 0 ? left : MediaText.Runtime(item.RuntimeMinutes);
            switch (item.Kind)
            {
                case MediaKind.Episode:
                    return MediaText.Join(item.SeriesName ?? "", item.SeasonNumber > 0 && item.EpisodeNumber > 0
                        ? T("media.episode_long", item.SeasonNumber, item.EpisodeNumber) : "", time);
                case MediaKind.Series: return MediaText.Join(MediaText.Years(item), MediaText.Seasons(item.SeasonCount));
                default: return MediaText.Join(item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "", time);
            }
        }

        /// <summary>
        /// Plays [item]: a movie or an episode itself, a series its next episode (the first when none is next); [startMs] as
        /// the player takes it (the options and the action bar resume without the „Fortsetzen ab …“ question: „Von vorne“
        /// stands beside them).
        /// </summary>
        static void PlayItem(IStackHost host, MediaItem item, FocusItem from, long startMs)
        {
            var act = host.Main;
            if (item.Kind != MediaKind.Series) { act.PlayMedia(item.Id, from, startMs); return; }
            MediaRepo.NextUp(item.Id, ep =>
            {
                if (ep != null) { act.PlayMedia(ep.Id, from, startMs); return; }
                MediaRepo.Episodes(item.Id, null, all => { var f = all?.FirstOrDefault(); if (f != null) act.PlayMedia(f.Id, from, 0); });
            });
        }

        /// <summary>An item's details: a movie's (11), a series' (c1), an episode's place in its series' episodes (12).</summary>
        public static void OpenDetails(IStackHost host, MediaItem item)
        {
            // A design's own details (IStackHost.OpenItem: none in Klar) come first.
            if (host.OpenItem(item)) return;
            switch (item.Kind)
            {
                case MediaKind.Series: SeriesDetails(host, item); break;
                case MediaKind.Episode: Episodes(host, item, focus: item); break;
                default: Details(host, item); break;
            }
        }

        /// <summary>A card opens: a movie its details, a series its details (owner 2026-11-29, E1), an episode (or anything else) plays.</summary>
        public static void OpenItem(IStackHost host, MediaItem item)
        {
            if (item.Kind == MediaKind.Movie && host.OpenItem(item)) return;
            switch (item.Kind)
            {
                case MediaKind.Movie: Details(host, item); break;
                case MediaKind.Series: SeriesDetails(host, item); break;
                default: host.Main.PlayMedia(item.Id, null); break;
            }
        }

        /// <summary>The series' details (c1) of a series, or of an episode's series, over the stack's top view.</summary>
        public static void SeriesDetails(IStackHost host, MediaItem series)
        {
            if (series.Kind == MediaKind.Series && host.OpenItem(series)) return;
            var p = host.Page(() => new SeriesDetailsPage(host));
            p.Bind(series);
            host.Push(p);
        }

        /// <summary>[item]'s details over the stack's top view.</summary>
        public static void Details(IStackHost host, MediaItem item)
        {
            var p = host.Page(() => new DetailsPage(host));
            p.Bind(item);
            host.Push(p);
        }

        /// <summary>
        /// [series]' (or an episode's series') seasons and episodes over the stack's top view; [focus] the episode to show
        /// first, else the season [seasonNumber] (its first episode not watched), else the episode to continue.
        /// </summary>
        public static void Episodes(IStackHost host, MediaItem series, MediaItem focus = null, int seasonNumber = 0)
        {
            var p = host.Page(() => new EpisodesPage(host));
            p.Bind(series, focus, seasonNumber);
            host.Push(p);
        }

        /// <summary>
        /// A season's watched state on a long OK (owner 2026-11-29, B3): „Staffel 2 als gesehen markieren?“ (or ungesehen,
        /// when every episode is watched), „Aurora · 5 Folgen“, then the library marks all its episodes ([changed] on success).
        /// </summary>
        public static void ConfirmSeason(IStackHost host, FocusItem from, Season season, string seriesName, Action changed)
        {
            var act = host.Main;
            bool mark = !season.Played;
            var question = mark ? T("season.confirm_played", season.Number) : T("season.confirm_unplayed", season.Number);
            var meta = MediaText.Join(seriesName ?? "", season.EpisodeCount > 0 ? MediaText.Episodes(season.EpisodeCount) : "");
            host.Confirm(from, question, meta, T("action.mark"), () =>
                MediaRepo.SetPlayed(season.Id, mark, ok => { if (ok) changed?.Invoke(); else act.Say(T("action.failed"), 4); }));
        }

        /// <summary>Started and not finished (Android's progress in 0.01..0.95): "Weiterschauen", a card's progress.</summary>
        public static bool Started(MediaItem item) => item.Progress >= 0.01f && item.Progress <= 0.95f;

        /// <summary>
        /// The trailer action of a details bar's row 2 (E4): the library's own trailer plays in Navi's player; else a YouTube
        /// trailer opens in the TV's YouTube app while it is installed and has not refused one (<see cref="YouTubeApp"/>;
        /// Android hands the address to whatever opens it). Neither: no button.
        /// </summary>
        public static List<ActionBar.Action> TrailerActions(IStackHost host, ActionBar bar, IReadOnlyList<MediaItem> local, IReadOnlyList<string> web)
        {
            var outp = new List<ActionBar.Action>();
            var tr = local.FirstOrDefault();
            if (tr != null) outp.Add(new ActionBar.Action("trailer", T("action.trailer"), () => host.Main.PlayMedia(tr.Id, bar.First, 0)));
            else if (YouTubeApp.Ready && WebTrailers.FirstYouTube(web) is string video)
                outp.Add(new ActionBar.Action("trailer", T("action.trailer"), () => YouTubeApp.Play(video)));
            return outp;
        }

        /// <summary>The design's art for page [key] ("watch", "watch.series"), or null.</summary>
        public static string PageArt(Theme th, string key) => th.Pages.TryGetValue(key, out var a) ? a : null;

        /// <summary>
        /// The guide in the design's colours and type scale: calm channel cells and blocks, running ones in the focused rows'
        /// fill, ink text (titles and channel names in the body size, times and the ruler in the caption size) and the now
        /// line (ink at 35 %, its dot on the ruler full) behind the titles; the focus as rim (dark edge + light line) with a
        /// light veil (the focus layer lies over the texts), whole rows only.
        /// </summary>
        public static GuidePalette GuidePalette(Theme th) => new GuidePalette(
            cell: th.Calm, cellFocus: th.Veil, block: th.Calm, blockRunning: th.FocusFill, blockPast: th.Inverse, blockFocus: th.Veil,
            progress: th.Ink, now: th.Ink, nowLine: (th.Ink & 0xFFFFFF) | 0x59000000u, tick: (th.Ink & 0xFFFFFF) | 0x59000000u,
            text: th.Ink, textDim: th.Muted, textFaint: (th.Muted & 0xFFFFFF) | 0x99000000u, focusRim: th.FocusColor,
            focusWidth: th.FocusWidth, focusOuter: th.FocusOuter, edge: (int)th.Margin, titleSize: th.Body, lineSize: th.Caption,
            focusRoom: Basics.RimPad(th) + 1);

        /// <summary>
        /// A row of media cards on [page] (render.py library: five 16:10 cards from y [top], default 735; more scroll
        /// sideways): a <see cref="RecyclingRow{C}"/> over [items], each card with its title, [line] under it, the progress of
        /// a started title, the ✓ of a watched one and its picture. [barRoom]: the row's texts stay clear of the bars
        /// (a1/a2); [options] a long OK's options (d1); [keys] explicit focus paths of every card.
        /// </summary>
        public static RecyclingRow<MediaCard> MediaRow(StackPage page, FixedLayer layer, Func<IReadOnlyList<MediaItem>> items, Action<MediaCard> click,
            float top = -1f, bool barRoom = false, Func<MediaItem, string> line = null, Action<MediaCard> options = null, Func<string, bool> keys = null,
            Func<MediaItem, string> name = null, Action<MediaCard> setup = null)
        {
            var th = page.Host.Th;
            float m = th.Margin, contentW = th.CanvasW * th.Scale - 2 * m;
            float w = (contentW - 4 * th.CardGap) / 5, h = th.Px(200f);
            int pad = Basics.RimPad(th);
            var cards = new RecyclingRow<MediaCard>(w, h, th.CardGap, () =>
            {
                var c = new MediaCard(th, row: true) { BarRoom = barRoom };
                c.Ok = () => click(c);
                if (options != null) c.LongOk = () => options(c);
                if (keys != null) c.Keys = keys;
                setup?.Invoke(c);
                return c;
            }, (c, i) =>
            {
                var list = items();
                var item = i < list.Count ? list[i] : null;
                c.Payload = item;
                if (item == null) return;
                c.Title = name?.Invoke(item) ?? item.SeriesName ?? item.Title;
                c.Subtitle = line?.Invoke(item) ?? "";
                c.Progress = Started(item) && !item.Played && item.Kind != MediaKind.Series ? item.Progress : -1f;
                c.Watched = item.Played;
                c.LoadPicture(item.Image(ImageKind.Card, (int)w), (int)w, (int)h, f => c.Image = f);
            });
            layer.Put(cards, m - pad, (top < 0 ? th.Px(735f) : top) - pad, contentW + 2 * pad, h + 2 * pad);
            return cards;
        }
    }
}
