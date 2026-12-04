using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Musik in the design (Android's ui/pages/Music.kt; docs/design.md; design views 03 Alben, 04 Interpreten,
    /// 25 Playlists, 26 Radio, 27/28 all, 13 album, 52 playlist, 14 artist, 08/38/44/53 player): the library (tabs for what
    /// some service offers, a service switch when more than one is ready), grids, track lists, the artist page and the
    /// full-screen player (<see cref="MusicPlayerPage"/>). Data only through <see cref="MusicRepo"/>; ▷ plays on the
    /// service's device and opens the player.
    /// </summary>
    sealed class MusicScreen : StackScreen
    {
        readonly MusicLibraryPage library;

        public MusicScreen(IPageHost host, Theme th) : base(host, th)
        {
            library = new MusicLibraryPage(this);
            Begin(library);
            Likely(() => new TrackListPage(this), near: true);
            Likely(() => new MusicPlayerPage(this), near: true);
            Likely(() => new ArtistMusicPage(this), near: false);
            Likely(() => new MusicGridPage(this), near: false);
        }

        public override string Key => "music";

        /// <summary>The tabs and the service switch a step before the data (on the Q60R both were one step of 200 ms).</summary>
        public override bool PrepareViews()
        {
            MusicRepo.CheckAccounts();
            library.LoadHeader();
            return true;
        }

        public override void Prepare()
        {
            MusicRepo.CheckAccounts();
            library.Load();
        }

        public override void OnShow()
        {
            // Another music account (a new Spotify login): its lists, not the old ones. The services get their players
            // ready now, so the first ▷ does not wait.
            MusicRepo.CheckAccounts();
            MusicRepo.WarmUp();
            base.OnShow();
            library.Load();
        }

        public override void ShowSection(string section) => PopToFirst();
    }

    /// <summary>Android's top-level functions of Music.kt: playing, opening and binding music items.</summary>
    static class MusicPages
    {
        internal static readonly IReadOnlyList<MusicEntry> None = new MusicEntry[0];

        /// <summary>„1 Titel“ / „1 track“, „12 Titel“ (Android's trackCount).</summary>
        internal static string TrackCount(int n) => n == 1 ? T("music.track_count_one", n) : T("music.track_count", n);

        /// <summary>Plays [e] and shows the player (the design: a track, an album, a playlist or a station opens 08 / 53).</summary>
        internal static void PlayAndShow(IStackHost host, MusicEntry e)
        {
            Routed(host, cb => MusicRepo.Play(e, cb));
            ShowPlayer(host, e.Item);
        }

        /// <summary>
        /// Runs a play request ([play] gets the callback for its error text); a play without a device goes through the
        /// service's routing (Tizen: this TV's Spotify app). An error is said.
        /// </summary>
        internal static void Routed(IStackHost host, Action<Action<string>> play) =>
            play(err => { if (!string.IsNullOrEmpty(err)) host.Main.Say(err, 5); });

        internal static void ShowPlayer(IStackHost host, MusicItem hint = null)
        {
            var p = host.Page(() => new MusicPlayerPage(host));
            p.Expect(hint);
            host.Push(p);
        }

        /// <summary>An album, playlist, station or artist opens its view.</summary>
        internal static void OpenMusic(IStackHost host, MusicEntry e)
        {
            switch (e.Item.Kind)
            {
                case MusicKind.Artist:
                    var artist = host.Page(() => new ArtistMusicPage(host));
                    artist.Bind(e);
                    host.Push(artist);
                    break;
                case MusicKind.Station:
                case MusicKind.Track:
                    PlayAndShow(host, e);
                    break;
                default:
                    var tracks = host.Page(() => new TrackListPage(host));
                    tracks.Bind(e);
                    host.Push(tracks);
                    break;
            }
        }

        /// <summary>A card for a music item: a 16:10 cover with title and second line, or round for artists.</summary>
        internal static void BindMusicCard(MediaCard c, MusicEntry e, int w, int h)
        {
            c.Payload = e;
            if (e == null) { c.Hide(); return; }
            c.Show();
            c.Title = e.Item.Title;
            c.Subtitle = e.Item.Kind == MusicKind.Artist ? "" : e.Item.Subtitle;
            c.LoadPicture(e.Item.ImageUrl, w, h, f => c.Image = f);
        }

        /// <summary>A row title with the library's count: "Deine Alben · 42" (the title names what is counted).</summary>
        internal static string WithCount(string title, int n) => title + " · " + n.ToString("N0", Navi.Core.I18n.Locale);

        /// <summary>The library kind a grid or tab counts.</summary>
        internal static MusicKind? KindOf(MusicFeature f)
        {
            switch (f)
            {
                case MusicFeature.Albums: return MusicKind.Album;
                case MusicFeature.Artists: return MusicKind.Artist;
                case MusicFeature.Playlists: return MusicKind.Playlist;
                default: return null;
            }
        }

        /// <summary>Whether [a] and [b] show the same items (Tizen's rule: an answer that changes nothing rebinds nothing).</summary>
        internal static bool SameItems(IReadOnlyList<MusicEntry> a, IReadOnlyList<MusicEntry> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                MusicItem x = a[i].Item, y = b[i].Item;
                if (a[i].Service != b[i].Service || x.Uri != y.Uri || x.Title != y.Title || x.Subtitle != y.Subtitle || x.ImageUrl != y.ImageUrl)
                    return false;
            }
            return true;
        }
    }

    /// <summary>
    /// The library (03 Alben, 04 Interpreten): tabs at the right (Alben · Interpreten · Playlists · Radio, those some
    /// service offers; Playlists and Radio open their grids 25/26), a service switch in the centre when several services
    /// are ready, the hero (an album's cover or an artist's round picture, its title, ▷), and the row "Deine Alben" /
    /// "Deine Interpreten" (scrolls sideways beyond five) with "Alle ansehen ›" (27/28).
    ///
    /// Tizen: a service with playlists but no albums shows them as the library's row ("Deine Playlists", the hero the
    /// first one or what plays). A row that came back empty says so
    /// ("Hier ist noch nichts."); one that could not be read shows the status view with the reason and "Erneut versuchen".
    /// </summary>
    sealed class MusicLibraryPage : StackPage
    {
        enum Tab { Albums, Artists, Playlists, Stations }

        static readonly Tab[] Tabs = { Tab.Albums, Tab.Artists, Tab.Playlists, Tab.Stations };

        static MusicFeature FeatureOf(Tab t)
        {
            switch (t)
            {
                case Tab.Artists: return MusicFeature.Artists;
                case Tab.Playlists: return MusicFeature.Playlists;
                case Tab.Stations: return MusicFeature.Stations;
                default: return MusicFeature.Albums;
            }
        }

        Tab tab = Tab.Albums;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly Dictionary<Tab, ChoicePill> tabPills = new Dictionary<Tab, ChoicePill>();
        TabGroup tabGroup;
        string tabKey = "";
        readonly List<ChoicePill> switchPills = new List<ChoicePill>();
        string switchKey = "";

        readonly FixedLayer body = new FixedLayer();
        /// <summary>
        /// The hero's picture: an album's cover, an artist's circle. Tizen: one card per shape (a picture's mask is made for
        /// its corners when the card is placed; Android changes the radius of one card).
        /// </summary>
        readonly MediaCard albumCover, artistCover;
        readonly float hx;
        readonly BaselineText heroTitle, heroMeta, heroText;
        readonly TextButton play, more;
        readonly BaselineText rowTitle, rowNote;
        readonly ChoicePill seeAll;
        readonly float cardW;
        readonly RecyclingRow<MediaCard> albumRow, artistRow;
        readonly StatusBlock status;

        IReadOnlyList<MusicEntry> items = MusicPages.None;
        MusicEntry hero;
        MusicNow nowShown;
        string heroArt;
        int req;

        public MusicLibraryPage(IStackHost host) : base(host)
        {
            backItem = Back();
            head = Heading("", "", subBase: 215f);
            hx = M + Px(400f);
            heroTitle = body.Text(Th.Title, Th.Ink, 700, hx, Px(364f), Right - hx);
            heroMeta = body.Text(Th.BodyLarge, Th.Muted, 400, hx, Px(410f), Right - hx);
            heroText = body.Text(Th.Body, Th.Ink, 400, hx, Px(454f), Right - hx);
            play = new TextButton(Th, "", primary: true, play: true);
            more = new TextButton(Th, "", primary: false);
            rowTitle = body.Text(Th.Section, Th.Ink, 700, M, Px(707f), ContentW * 0.7f);
            rowNote = body.Text(Th.BodyLarge, Th.Muted, 400, M, Px(770f), ContentW);
            seeAll = new ChoicePill(Th, T("see_all") + "  ›", 0, inset: Px(16f));
            cardW = (ContentW - 4 * Th.CardGap) / 5;
            Add(body);
            albumCover = body.Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.CoverRadius }, M, Px(270f), Px(350f), Px(350f));
            artistCover = body.Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.ArtistRadius }, M, Px(270f), Px(350f), Px(350f));
            artistCover.Hide();
            body.Item(play, hx, Px(500f), Px(160f), Th.ButtonHeight);
            body.Item(more, hx + Px(180f), Px(500f), Px(160f), Th.ButtonHeight);
            float sw = Basics.Measure(seeAll.Label, Th.Caption) + Px(32f);
            body.Item(seeAll, Right + Px(16f) - sw, Px(680f), sw, Px(40f));
            seeAll.Ok = () => OpenGrid(FeatureOf(tab));
            int pad = Basics.RimPad(Th);
            RecyclingRow<MediaCard> MakeRow(int shape) => new RecyclingRow<MediaCard>(cardW, Px(200f), Th.CardGap, () =>
            {
                var c = new MediaCard(Th, shape, row: true);
                c.Ok = () => { if (c.Payload is MusicEntry e) MusicPages.OpenMusic(Host, e); };
                return c;
            }, (c, i) => MusicPages.BindMusicCard(c, i < items.Count ? items[i] : null, (int)cardW, (int)Px(200f)));
            albumRow = MakeRow(MediaCard.Card);
            artistRow = MakeRow(MediaCard.Round);
            foreach (var r in new[] { albumRow, artistRow }) body.Put(r, M - pad, Px(735f) - pad, ContentW + 2 * pad, Px(200f) + 2 * pad);
            artistRow.Hide();
            play.Ok = HeroPlay;
            more.Ok = HeroMore;
            // Explicit paths where the geometry would guess: the hero's actions Up → the chosen switch segment or tab, Down →
            // the row's current card.
            foreach (var b in new[] { play, more })
                b.Keys = k => k == "Up" && ChosenHeader() is IFocusItem h && RequestFocus(h) || k == "Down" && Row().Count > 0 && Row().FocusCurrent();
            // Hidden until there is something to play (an empty ▷ must not take the first focus).
            play.Hide();
            more.Hide();
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
        }

        public override string Art => heroArt ?? (Th.Pages.TryGetValue("music", out var a) ? a : null);

        protected override IRecycling Content => status.Visibility ? null : Row();

        /// <summary>The row's current card when it can take the focus; until then ▷, else the chosen tab.</summary>
        public override IFocusItem DefaultFocus()
        {
            if (status.Visibility) return status.Primary;
            var row = Row();
            if (row.Count > 0 && row.Ready()) return row.CellFor(row.FocusIndex);
            if (play.Visibility) return play;
            return ChosenHeader() ?? backItem;
        }

        RecyclingRow<MediaCard> Row() => tab == Tab.Artists ? artistRow : albumRow;

        MediaCard Cover => tab == Tab.Artists ? artistCover : albumCover;

        /// <summary>The chosen service's segment when there is a switch, else the chosen tab.</summary>
        IFocusItem ChosenHeader() =>
            switchPills.FirstOrDefault(p => p.Chosen) ?? (tabPills.TryGetValue(tab, out var t) ? t : null) ?? tabPills.Values.FirstOrDefault();

        /// <summary>Down from the header's tools: the chosen tab under them ("Alben"), else the chosen service's segment.</summary>
        public override IFocusItem HeaderDown() =>
            tabPills.TryGetValue(tab, out var t) && t.IsShown ? t : switchPills.FirstOrDefault(p => p.Chosen && p.IsShown);

        /// <summary>The hero's cover comes back with the row's pictures.</summary>
        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            BindHero();
        }

        public override void OnShown() => MusicRepo.Watch(this, NowChanged);

        public override void OnHidden() => MusicRepo.Unwatch(this);

        /// <summary>The switch and the tabs for the services now (made only when they changed); the services.</summary>
        public IReadOnlyList<MusicSource> LoadHeader()
        {
            var svcs = MusicRepo.Sources();
            BuildSwitch(svcs.Select(s => (s.Id, s.Name)).ToList());
            var features = MusicRepo.Features();
            BuildTabs(Tabs.Where(t => features.Contains(FeatureOf(t))).ToList());
            return svcs;
        }

        /// <summary>Tabs and switch for the services now, then the data of the chosen tab.</summary>
        public void Load()
        {
            var svcs = LoadHeader();
            var features = MusicRepo.Features();
            if (svcs.Count == 0)
            {
                var m0 = MusicRepo.ToConnect();
                head.title.Set(T("music.title"));
                head.subtitle.Set(T("music.subtitle"));
                // Like every page's status view: the state, what the service says, what to do, and the way to do it.
                if (m0 != null)
                    status.Bind(T("music.none"), m0.Text, T("music.none_text"), T("status.setup", m0.Name), () => Act.Open(m0.SetupRoute));
                else
                    status.Bind(T("music.none"), T("status.no_service"), T("music.none_text"), T("settings.cat.services_access"),
                        () => HomePages.OpenServices(Act));
                body.Hide();
                status.Show();
                if (IsShown && Unchosen()) RequestFocus(status.Primary);
                return;
            }
            status.Hide();
            body.Show();
            if (!features.Contains(FeatureOf(tab))) tab = Tabs.FirstOrDefault(t => features.Contains(FeatureOf(t)) && t != Tab.Stations);
            Show(tab);
        }

        /// <summary>
        /// Tizen: the row could not be read (the service did not answer): the status view like every page's, that it is not
        /// reachable and why, "Erneut versuchen".
        /// </summary>
        void ShowFailed()
        {
            var name = MusicRepo.Scope().FirstOrDefault()?.Name ?? T("music.title");
            status.Bind(T("error.hero"), T("status.unreachable", name), MusicRepo.LastError ?? T("status.unreachable_text"),
                T("action.retry"), () => { MusicRepo.Trim(); Load(); });
            body.Hide();
            status.Show();
            var f = Act.Focused;
            if (IsShown && (f == null || ReferenceEquals(f, backItem) || !Ui.VisibleChain(f.View))) RequestFocus(status.Primary);
        }

        void BuildTabs(IList<Tab> tabs)
        {
            var k = string.Join(",", tabs);
            if (k == tabKey) return;
            tabKey = k;
            tabGroup?.Remove(this);
            tabPills.Clear();
            // In their capsule up to the content edge.
            var g = TabGroup(tabs.Select(Label).ToList());
            tabGroup = g;
            for (int i = 0; i < tabs.Count; i++)
            {
                var tb = tabs[i];
                var p = g.Pills[i];
                p.Ok = () => { if (tb == Tab.Playlists || tb == Tab.Stations) OpenGrid(FeatureOf(tb)); else Show(tb); };
                p.Chosen = tb == tab;
                p.Keys = key => key == "Down" && Down();
                tabPills[tb] = p;
            }
        }

        /// <summary>One pill per service (and "Alle") when more than one is ready; picking one narrows the page to it.</summary>
        void BuildSwitch(IList<(string id, string name)> svcs)
        {
            var all = svcs.Count > 1 ? new[] { ((string)null, T("music.all_services")) }.Concat(svcs).ToList() : new List<(string, string)>();
            var k = string.Join(",", all.Select(a => a.Item1 ?? ""));
            if (k == switchKey) return;
            switchKey = k;
            foreach (var p in switchPills) { Remove(p); Ui.DisposeTree(p); }
            switchPills.Clear();
            // Centred on the page like Ansehen's switch.
            var ws = all.Select(a => Math.Max(Px(112f), Basics.Measure(a.Item2, Th.Caption, 600) + Px(40f))).ToList();
            var xs = Centred(ws);
            for (int i = 0; i < all.Count; i++)
            {
                var (id, name) = all[i];
                var pill = new ChoicePill(Th, name, Th.Chosen, boldChosen: false) { Chosen = MusicRepo.Selected == id };
                pill.Ok = () =>
                {
                    MusicRepo.Selected = id;
                    foreach (var p in switchPills) p.Chosen = p == pill;
                    Load();
                };
                pill.Keys = key => key == "Down" && Down();
                switchPills.Add(Item(pill, xs[i], Px(130f), ws[i], Px(48f)));
            }
        }

        /// <summary>Down from the switch or a tab: ▷ of the hero, else the row's current card.</summary>
        bool Down()
        {
            if (status.Visibility) return RequestFocus(status.Primary);
            if (play.Visibility) return RequestFocus(play);
            return Row().Count > 0 && Row().FocusCurrent();
        }

        static string Label(Tab tb)
        {
            switch (tb)
            {
                case Tab.Artists: return T("music.artists");
                case Tab.Playlists: return T("music.playlists");
                case Tab.Stations: return T("music.radio");
                default: return T("music.albums");
            }
        }

        void Show(Tab tb)
        {
            bool changed = tb != tab;
            tab = tb;
            foreach (var kv in tabPills) kv.Value.Chosen = kv.Key == tb;
            bool artists = tb == Tab.Artists;
            head.title.Set(Label(tb));
            head.subtitle.Set(artists ? T("music.artists_subtitle") : T("music.albums_subtitle"));
            // Tizen: the playlists as the library's row (a service without albums).
            var rowText = artists ? T("music.your_artists") : tb == Tab.Playlists ? T("music.your_playlists") : T("music.your_albums");
            rowTitle.Set(rowText);
            rowNote.Set("");
            // "Deine Alben · 42" when the services can count them (the noun is in the title already).
            MusicRepo.Count(artists ? MusicKind.Artist : tb == Tab.Playlists ? MusicKind.Playlist : MusicKind.Album,
                n => { if (tab == tb && n >= 0) rowTitle.Set(MusicPages.WithCount(rowText, n)); });
            var shown = artists ? artistCover : albumCover;
            if (!shown.Visibility)
            {
                // The other shape's picture goes (it comes back when its tab is chosen again).
                var hidden = artists ? albumCover : artistCover;
                hidden.Hide();
                hidden.Request?.Cancel();
                hidden.Request = null;
                hidden.Payload = null;
                hidden.Image = null;
                shown.Show();
            }
            if (artists) { artistRow.Show(); albumRow.Hide(); } else { albumRow.Show(); artistRow.Hide(); }
            if (changed) { items = MusicPages.None; Row().SetCount(0, keepFocus: false); }
            int r = ++req;
            MusicRepo.List(FeatureOf(tb), 0, MusicRepo.Page, list =>
            {
                if (r != req || !HasBody()) return;
                // Tizen: nothing came back (offline): the reason, not an empty page.
                if (list == null) { ShowFailed(); return; }
                var got = list ?? MusicPages.None;
                rowNote.Set(got.Count == 0 ? T("music.empty") : "");
                var row = Row();
                bool focusIn = Act.Focused != null && row.Owns(Act.Focused);
                // The same answer again (every show asks): nothing to rebind. Tizen: SetCount binds anew (Android: rebind).
                if (row.Count != got.Count || !MusicPages.SameItems(got, items))
                {
                    items = got;
                    row.SetCount(items.Count, keepFocus: !changed);
                }
                BindHero();
                // The view came up before its items (the focus on a stand-in, "Zurück" or nowhere): the first card takes it.
                if (IsShown && !focusIn && Unchosen()) row.FocusCurrent(0);
            });
        }

        // ---- hero: what plays (Alben), else the first of the row ---------------------------------------------------

        void NowChanged(MusicNow n)
        {
            nowShown = n != null && n.Np.Playing ? n : null;
            // Tizen: also over the playlists (a service without albums shows them as its library).
            if (tab != Tab.Artists) BindHero();
        }

        void BindHero()
        {
            var n = nowShown;
            var e = items.Count > 0 ? items[0] : null;
            hero = e;
            bool artists = tab == Tab.Artists;
            if (n != null && !artists)
            {
                // Something plays: the hero shows it and opens the player.
                heroTitle.Set(n.Np.Album ?? n.Np.Title);
                heroMeta.Set(T("music.now_meta", n.Np.Artist));
                heroText.Set(Join(n.Np.Album != null ? n.Np.Title : null, n.Np.Device));
                Buttons(T("music.open_player"), Album(n) != null ? T("music.show_tracks") : null);
                Image(n.Np.LargeImageUrl ?? n.Np.ImageUrl);
            }
            else if (e != null)
            {
                bool playlist = e.Item.Kind == MusicKind.Playlist;
                heroTitle.Set(e.Item.Title);
                heroMeta.Set(artists ? e.Item.Detail ?? "" : Join(e.Item.Subtitle.Length > 0 ? e.Item.Subtitle : null, e.Item.Detail));
                heroText.Set(artists ? T("music.artist_hint") : playlist ? T("music.playlist_hint") : T("music.album_hint"));
                Buttons(artists ? T("music.play_artist") : playlist ? T("music.play_playlist") : T("music.play_album"),
                    artists ? T("music.albums") : T("music.show_tracks"));
                Image(e.Item.LargeImageUrl ?? e.Item.ImageUrl);
            }
            else
            {
                heroTitle.Set("");
                heroMeta.Set("");
                heroText.Set("");
                Buttons("", null);
                Image(null);
            }
        }

        static string Join(string a, string b) => string.Join(" · ", new[] { a, b }.Where(s => s != null));

        MusicEntry Album(MusicNow n) => items.FirstOrDefault(it => it.Item.Uri == n.Np.ContextUri && it.Service == n.Service);

        void Buttons(string primary, string secondary)
        {
            play.Label = primary;
            float pw = play.WidthFor();
            body.Resize(play, pw);
            bool playOn = primary.Length > 0, moreOn = secondary != null && playOn;
            // A focused action that goes away hands the focus on first (▷, else the row): a hidden view keeps no focus.
            if (playOn && !play.Visibility) play.Show();
            if (more.Focused && !moreOn && playOn) RequestFocus(play);
            if (play.Focused && !playOn || more.Focused && !moreOn)
                RequestFocus((IFocusItem)Row().CellFor(Row().FocusIndex) ?? (IFocusItem)tabPills.Values.FirstOrDefault() ?? backItem);
            if (!playOn && play.Visibility) play.Hide();
            if (moreOn != more.Visibility) { if (moreOn) more.Show(); else more.Hide(); }
            more.Label = secondary ?? "";
            body.Resize(more, more.WidthFor());
            body.Move(more, hx + pw + Px(20f), Px(500f));
        }

        void Image(string url)
        {
            var newArt = PageKit.ArtOf(Th, url);
            if (newArt != heroArt) { heroArt = newArt; Host.ArtChanged(this); }
            // The same cover again (every now-playing answer): nothing to load.
            var cover = Cover;
            if (cover.Payload as string == url && (url == null || cover.Image != null || cover.Request != null)) return;
            cover.Payload = url;
            int s = (int)Px(350f);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
        }

        void HeroPlay()
        {
            if (nowShown != null && tab != Tab.Artists) { MusicPages.ShowPlayer(Host); return; }
            if (hero != null) MusicPages.PlayAndShow(Host, hero);
        }

        void HeroMore()
        {
            var n = nowShown;
            var e = n != null && tab != Tab.Artists ? Album(n) : hero;
            if (e == null) return;
            if (tab == Tab.Artists)
            {
                var p = Host.Page(() => new ArtistMusicPage(Host));
                p.Bind(e);
                Host.Push(p);
            }
            else MusicPages.OpenMusic(Host, e);
        }

        void OpenGrid(MusicFeature f)
        {
            var p = Host.Page(() => new MusicGridPage(Host));
            p.Show(f);
            Host.Push(p);
        }
    }

    /// <summary>
    /// The music grids (27 Alle Alben, 28 Alle Interpreten, 25 Playlists, 26 Radio): 16:10 cards in a
    /// <see cref="RecyclingGrid{C}"/>, five a row like the design (<see cref="CoverGrid{C}"/>), further pages asked as the
    /// grid nears the end of what it has.
    /// </summary>
    sealed class MusicGridPage : StackPage
    {
        MusicFeature feature = MusicFeature.Albums;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText rowTitle;
        readonly CoverGrid<MediaCard> covers;
        readonly RecyclingGrid<MediaCard> grid;
        readonly BaselineText note;
        List<MusicEntry> items = new List<MusicEntry>();
        bool more = true, loading;
        readonly PostOnce nextPage;
        int req;
        string rowText = "";
        /// <summary>How many items the services have (their count), -1 = unknown: the grid stops asking at the total.</summary>
        int total = -1;

        public MusicGridPage(IStackHost host) : base(host)
        {
            nextPage = new PostOnce(Next);
            backItem = Back();
            head = Heading("", "");
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW);
            // render.py "grid": 200 px tall cards from y 350, rows 270 apart.
            covers = new CoverGrid<MediaCard>(this, Th, Px(350f), Px(200f), Px(70f), () =>
            {
                var c = new MediaCard(Th);
                c.Ok = () => { if (c.Payload is MusicEntry e) MusicPages.OpenMusic(Host, e); };
                return c;
            }, (c, i) =>
            {
                MusicPages.BindMusicCard(c, i < items.Count ? items[i] : null, (int)covers.CellW, (int)covers.CellH);
                if (i >= items.Count - 10) NeedMore();
            });
            grid = covers.Grid;
            note = Text(Th.BodyLarge, Th.Muted, 400, M, Px(390f), ContentW);
        }

        public override string Art =>
            Th.Pages.TryGetValue("music.grid", out var a) ? a : Th.Pages.TryGetValue("music", out var m) ? m : null;

        protected override IRecycling Content => grid;

        public override IFocusItem DefaultFocus() => (grid.Ready() ? grid.CellFor(grid.FocusIndex) : null) ?? (IFocusItem)backItem;

        public void Show(MusicFeature f)
        {
            feature = f;
            req++;
            items = new List<MusicEntry>();
            more = true;
            loading = false;
            total = -1;
            grid.SetCount(0, keepFocus: false);
            note.Set("");
            string title, path, row;
            switch (f)
            {
                case MusicFeature.Artists: title = T("music.all_artists"); path = T("music.artists"); row = T("music.your_artists"); break;
                case MusicFeature.Playlists: title = T("music.playlists"); path = T("music.playlists"); row = T("music.your_playlists"); break;
                case MusicFeature.Stations: title = T("music.radio"); path = T("music.radio"); row = T("music.your_stations"); break;
                default: title = T("music.all_albums"); path = T("music.albums"); row = T("music.your_albums"); break;
            }
            head.title.Set(title);
            head.subtitle.Set(T("path", T("music.title"), path));
            rowTitle.Set(row);
            rowText = row;
            // "Deine Alben · 42": the grid knows how many there are.
            int r = req;
            if (MusicPages.KindOf(f) is MusicKind k)
                MusicRepo.Count(k, n =>
                {
                    if (r != req || n < 0 || !HasBody()) return;
                    total = n;
                    rowTitle.Set(MusicPages.WithCount(rowText, n));
                    if (items.Count >= n) more = false;
                });
            Next();
        }

        /// <summary>
        /// The grid nears the end of what it has: the next page. Tizen: asked after the binding (a cached answer comes at once
        /// and would rebind the grid inside its own binding).
        /// </summary>
        void NeedMore()
        {
            if (!loading && more) nextPage.Post();
        }

        /// <summary>The next page of items (one request at a time; stops at a short page).</summary>
        void Next()
        {
            if (loading || !more) return;
            loading = true;
            int r = req;
            int start = items.Count;
            MusicRepo.List(feature, start, MusicRepo.Page, list =>
            {
                // A spare that went (Back, a pause, unused for ten minutes) must not be touched: its views are disposed.
                if (r != req || !HasBody()) return;
                loading = false;
                // Failed: asked again when the grid needs more (the next scroll), or when the view opens again.
                if (list == null) { if (start == 0) note.Set(T("error.hero")); return; }
                items.AddRange(list);
                more = list.Count > 0 && feature != MusicFeature.Stations && (total < 0 || items.Count < total);
                bool first = start == 0;
                // Tizen: SetCount binds the cells anew (Android: setCount, then rebind).
                grid.SetCount(items.Count, keepFocus: !first);
                if (first)
                {
                    note.Set(items.Count == 0 ? T("music.empty") : "");
                    if (IsShown && items.Count > 0 && Unchosen()) grid.FocusCurrent(0);
                }
            });
        }
    }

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
            coverArt = PageKit.ArtOf(Th, e.Item.LargeImageUrl ?? e.Item.ImageUrl);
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
            coverArt = PageKit.ArtOf(Th, artist.Item.LargeImageUrl ?? artist.Item.ImageUrl);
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
            Back();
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
            coverArt = PageKit.ArtOf(Th, url);
            Host.ArtChanged(this);
            cover.Payload = url;
            int s = (int)Px(350f);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
        }
    }
}
