using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Musik's start view, Für dich (owner 2026-11-29, variant A, drafts musik-a-*; Android's MusicForYou.kt, a8030a7,
    /// 7cedf22, c5f3a95, 96f3733; docs/design.md → Musik): „Musik“ with the tabs Für dich · Alben · Interpreten · Playlists
    /// (· Radio) and „Gäste“ left of them. The hero shows what plays — on the music service, or on a speaker of the home
    /// (its state from Home Assistant, pushed; the controls go there) — with its progress and ⏮ ⏯ ⏭; ⛶ „Player“, the output
    /// chip („🔈 Navi ›“: the Audioausgabe) and the output's volume („35 %“: Up/Down in its sheet, steps of 5) sit at the
    /// right of that row. Nothing playing: what played last with „Fortsetzen“ and „≡ Album öffnen“. Then the rows Zuletzt
    /// gehört, Deine Top-Künstler, Deine Playlists. With the focus in a lower row the view scrolls, the title and tabs give
    /// way to the place, and while something plays a slim strip with its cover, title and ⏯ stays at the top (OK on it
    /// scrolls back up to the hero). Data only through <see cref="MusicRepo"/> and <see cref="HomeRepo"/>.
    ///
    /// Tizen: the backdrop stays the page's art (Android lays the cover as a colour field behind it, ThemeArt.COVER; the
    /// field's picture is <see cref="CoverField"/> for when that machinery comes). The guests' and the volume's sheets are
    /// layers of this view built ahead (<see cref="GrowAhead"/>), so opening them only binds.
    /// </summary>
    sealed class MusicForYouPage : StackPage, IMusicStart
    {
        /// <summary>What the hero shows: what the service plays, a speaker of the home, what played last, or nothing.</summary>
        enum HeroKind { None, Now, Speaker, Last }

        const float CoverY = 270f, Cover = 350f, TitleBase = 362f, MetaBase = 408f, BarTop = 458f, Times = 495f;
        /// <summary>The rows (drafts musik-a-*): the first title's baseline, the cards 32 below it.</summary>
        const float Row0 = 710f, CardsBelow = 32f, RoundD = 160f;
        /// <summary>A cover row's cover (8 a row, 24 apart, over the 1696 of content) and its second line's baseline under it.</summary>
        const float CoverCell = (1696f - 7 * 24f) / 8, CoverLastLine = 62f;
        /// <summary>An artist row's name: its baseline under the circle (MediaCard.RoundLabel − 4).</summary>
        const float RoundLastLine = RoundD + 35f;
        /// <summary>From a row's last line to the next heading (team-lead 2026-11-29, 7cedf22: Ansehen's 72 + 8 descent … 94).</summary>
        const float RowGap = 94f;
        const float PitchSquare = CardsBelow + CoverCell + CoverLastLine + RowGap;
        const float PitchRound = CardsBelow + RoundLastLine + RowGap;
        /// <summary>Scrolled (musik-a-weiter-unten): the first row's title here, nothing drawn above <see cref="ScrollClip"/>.</summary>
        const float ScrolledTitle = 170f, ScrollClip = 120f;
        /// <summary>The strip in the header line (its ⏯ 16 to its right).</summary>
        const float StripX = 660f, StripW = 560f, StripY = 42f, StripH = 64f;
        const long OptimisticMs = 4000;

        static float RowTitle(int k) => Row0 + (k >= 1 ? PitchSquare : 0f) + (k >= 2 ? PitchRound : 0f);

        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        TabGroup tabGroup;
        string tabKey = "";
        IReadOnlyList<MusicFeature> tabFeatures = new MusicFeature[0];
        readonly ToolPill guests;
        readonly BaselineText place;

        readonly ScrollLayer layer;
        readonly float hx, actionY;
        readonly MediaCard cover;
        readonly BaselineText title, meta, elapsed, total;
        readonly ToolPill player, chip;
        readonly ChoicePill volume;
        readonly FocusItem[] outputActions;
        readonly HeroProgress progress;
        readonly ActionBar bar;
        string barKey = "";
        /// <summary>A volume set here, shown until the answers carry it (<see cref="ActiveOutputs.HoldMs"/>).</summary>
        int heldVolume = -1;
        long heldAt;
        string heldOutput;

        /// <summary>One of the rows: its title, „Alle ansehen ›“, its cards and its items.</summary>
        sealed class Row
        {
            public IReadOnlyList<MusicEntry> Items = MusicPages.None;
            public BaselineText Title, Note;
            public ChoicePill All;
            public RecyclingRow<MediaCard> Cards;
            public bool Round;
            public float CellW;
        }

        readonly Row[] rows = new Row[3];
        readonly StatusBlock status;
        readonly NowStrip strip;
        readonly BarButton stripToggle;

        MusicNow now;
        MusicRepo.Last last;
        HeroKind hero = HeroKind.None;
        ActiveOutput heroOut;
        IReadOnlyList<Speaker> speakers = new Speaker[0];
        readonly Dictionary<string, EntityState> speakerStates = new Dictionary<string, EntityState>();
        IDisposable speakerWatch;
        /// <summary>⏯ was pressed: shown at once for <see cref="OptimisticMs"/> (the service's answers follow a moment later).</summary>
        bool? optimistic;
        long optimisticAt;
        bool scrolled, showing;
        int req;
        /// <summary>The progress's clock (Android's tick runnable): once a second, every 5 s when idle; only while it shows.</summary>
        Timer tick;
        /// <summary>The sheets over this view (built ahead), the one open now.</summary>
        GuestSheet guestSheet;
        VolumeSheet volumeSheet;
        CentredSheet openSheet;

        public MusicForYouPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading(T("music.title"), "");
            guests = new ToolPill(Th, "people") { Label = T("music.guests") };
            place = Text(Th.Body, Th.Muted, 400, M + backItem.WidthFor() - 2 * Px(BackButton.Inset) + Px(24f), Px(80f), ContentW * 0.4f);

            layer = new ScrollLayer(Px(ScrollClip), Ui.H);
            Add(layer.Window);
            hx = M + Px(400f);
            cover = layer.Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.CoverRadius }, M, Px(CoverY), Px(Cover), Px(Cover));
            title = layer.Text(Th.Title, Th.Ink, 700, hx, Px(TitleBase), Right - hx);
            meta = layer.Text(Th.BodyLarge, Th.Muted, 400, hx, Px(MetaBase), Right - hx);
            player = new ToolPill(Th, "expand") { Label = T("music.player_short") };
            chip = new ToolPill(Th, "speaker");
            volume = new ChoicePill(Th, "", Th.Primary, Th.Calm);
            outputActions = new FocusItem[] { player, chip, volume };
            actionY = Px(CoverY + Cover) - Th.ButtonHeight;
            foreach (var c in outputActions) layer.Item(c, hx, actionY, Px(112f), Th.ButtonHeight);
            progress = layer.Put(new HeroProgress(Th), hx, Px(BarTop), Right - hx, Px(6f));
            elapsed = layer.Text(Th.Caption, Th.Muted, 400, hx, Px(Times), Px(200f));
            total = layer.Text(Th.Caption, Th.Muted, 400, Right, Px(Times), Px(200f), align: HorizontalAlignment.End);
            bar = new ActionBar(layer, Th, hx, actionY);
            // ⏮ ⏯ ⏭ made here (built ahead), so the first answer only binds them.
            bar.Prepare(3, 0);

            for (int k = 0; k < rows.Length; k++) rows[k] = MakeRow(k, round: k == 1);
            rows[0].Title.Set(T("music.recent"));
            rows[1].Title.Set(T("music.top_artists"));
            rows[2].Title.Set(T("music.your_playlists"));
            rows[0].All.Ok = () => MusicViews.List(Host, T("music.recent"), rows[0].Items);
            rows[1].All.Ok = () => MusicViews.List(Host, T("music.top_artists"), rows[1].Items);
            rows[2].All.Ok = () => MusicViews.Grid(Host, MusicFeature.Playlists);

            player.Name = T("music.open_player");
            player.Ok = () => MusicViews.Player(Host, null);
            chip.Ok = () => MusicViews.Output(Host);
            volume.Ok = OpenVolume;
            foreach (var c in outputActions)
            {
                var control = c;
                control.Keys = k =>
                {
                    var visible = outputActions.Where(x => x.Visibility).ToList();
                    int i = visible.IndexOf(control);
                    switch (k)
                    {
                        case "Left": return i > 0 ? RequestFocus(visible[i - 1]) : bar.Focus();
                        case "Right": if (i + 1 < visible.Count) RequestFocus(visible[i + 1]); return true;
                        case "Up": return bar.Up();
                        case "Down": return bar.Down();
                        default: return false;
                    }
                };
            }
            bar.Up = () => ChosenTab() is IFocusItem t && RequestFocus(t);
            bar.Down = () => FirstFilled() is Row r && r.Cards.FocusCurrent();
            bar.Right = () => outputActions.FirstOrDefault(x => x.Visibility) is FocusItem f && RequestFocus(f);
            guests.Ok = OpenGuests;
            guests.Keys = k => k == "Down" && HeroFocus();

            // The strip: in the header line between the place and the tools, ⏯ beside it.
            strip = Item(new NowStrip(Th), Px(StripX), Px(StripY), Px(StripW), Px(StripH));
            stripToggle = Item(new BarButton(Th) { Icon = "pause" }, Px(StripX + StripW + 16f), Px(StripY), Th.ButtonHeight, Th.ButtonHeight);
            // Its label shows while it has the focus (the bar's circles grow the same way).
            stripToggle.FocusChanged += (_, has) => Resize(stripToggle, has ? stripToggle.Full : Th.ButtonHeight);
            strip.Ok = () => { Scroll(0); bar.Focus(); };
            stripToggle.Ok = Toggle;
            foreach (var v in new FocusItem[] { strip, stripToggle }) v.Keys = k => k == "Down" && rows[0].Cards.FocusCurrent();
            strip.Hide();
            stripToggle.Hide();
            place.Hide();
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
            BindHero();
        }

        Row MakeRow(int k, bool round)
        {
            var r = new Row { Round = round };
            float y = Px(RowTitle(k));
            r.Title = layer.Text(Th.Section, Th.Ink, 700, M, y, ContentW * 0.7f);
            r.Note = layer.Text(Th.BodyLarge, Th.Muted, 400, M, y + Px(80f), ContentW);
            r.All = new ChoicePill(Th, T("see_all") + "  ›", 0, inset: Px(16f));
            int n = round ? 7 : 8;
            float cellW = (ContentW - (n - 1) * Th.CardGap) / n;
            r.CellW = cellW;
            float cellH = round ? Px(RoundD + MediaCard.RoundLabel) : cellW + Px(MediaCard.SquareLabel);
            int corner = (int)(cellW / 2);
            r.Cards = new RecyclingRow<MediaCard>(cellW, cellH, Th.CardGap, () =>
            {
                var c = new MediaCard(Th, round ? MediaCard.Round : MediaCard.Square, row: true);
                if (!round) c.Radius = Th.CardRadius;
                c.Ok = () => { if (c.Payload is MusicEntry e) MusicViews.Open(Host, e); };
                c.Keys = key => key == "Up" && Up(r) || key == "Down" && Down(r);
                return c;
            }, (c, i) =>
            {
                var e = i < r.Items.Count ? r.Items[i] : null;
                c.Payload = e;
                if (e == null) { c.Hide(); return; }
                c.Show();
                c.Title = e.Item.Title;
                c.Subtitle = round ? "" : e.Item.Subtitle;
                // An artist among the covers is round (draft musik-a-spielt: „Mira Feld · Künstlerin“).
                if (!round) c.SetCorner(e.Item.Kind == MusicKind.Artist ? corner : Th.CardRadius);
                int pw = round ? (int)Px(RoundD) : (int)cellW;
                c.LoadPicture(e.Item.ImageUrl, pw, pw, f => c.Image = f);
            });
            int pad = Basics.RimPad(Th);
            layer.Put(r.Cards, M - pad, y + Px(CardsBelow) - pad, ContentW + 2 * pad, cellH + 2 * pad);
            float sw = Basics.Measure(r.All.Label, Th.Caption) + Px(32f);
            layer.Item(r.All, Right + Px(16f) - sw, y - Px(27f), sw, Px(40f));
            r.All.Keys = key => key == "Down" && r.Cards.Count > 0 && r.Cards.FocusCurrent() || key == "Up" && Up(r);
            r.All.Hide();
            return r;
        }

        /// <summary>The page's art (Tizen: Android's colour field of the cover comes with the colour-field machinery).</summary>
        public override string Art => Th.Pages.TryGetValue("music", out var a) ? a : null;

        /// <summary>
        /// The picture Android lays behind the view as a colour field (ThemeArt.COVER + this: the playing or last cover,
        /// decoded at 24 × 24); null: none. Not drawn yet on Tizen (the colour field machinery is the Fokus wave's).
        /// </summary>
        public string CoverField { get; private set; }

        protected override IRecycling Content => hero == HeroKind.None && !status.Visibility ? FirstFilled()?.Cards : null;

        /// <summary>The hero's primary (⏯, „Fortsetzen“), else the first row's card.</summary>
        public override IFocusItem DefaultFocus()
        {
            if (status.Visibility) return status.Primary;
            if (hero != HeroKind.None && bar.Current is BarButton b && b.Visibility) return b;
            var r = FirstFilled()?.Cards;
            if (r != null && r.Ready()) return r.CellFor(r.FocusIndex);
            return ChosenTab() ?? (IFocusItem)backItem;
        }

        public override IFocusItem HeaderDown() => ChosenTab() is ChoicePill t && t.IsShown ? t : null;

        ChoicePill ChosenTab() => tabGroup?.Pills.FirstOrDefault();

        Row FirstFilled() => rows.FirstOrDefault(r => r.Items.Count > 0);

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            cover.Payload = null;
            strip.DropPictures();
            BindHero();
        }

        public override void OnShown()
        {
            showing = true;
            MusicRepo.Watch(this, n => { now = n; BindHero(); });
            WatchSpeakers();
            if (tick == null)
            {
                tick = new Timer(1000);
                tick.Tick += Ui.Tick("music for you", Tick);
            }
            else tick.Stop();
            tick.Interval = 1000;
            tick.Start();
            guestSheet?.Prepare();
        }

        public override void OnHidden()
        {
            showing = false;
            MusicRepo.Unwatch(this);
            speakerWatch?.Dispose();
            speakerWatch = null;
            tick?.Stop();
            CloseSheet(focus: false);
        }

        /// <summary>
        /// Built ahead: the guests' sheet (its frame and parts in one step), then the volume's; false when both are there.
        /// </summary>
        public override bool GrowAhead()
        {
            if (guestSheet == null) { guestSheet = new GuestSheet(Th, Act, ChangeVolume, () => CloseSheet(focus: true)); Add(guestSheet); return true; }
            if (volumeSheet == null) { volumeSheet = new VolumeSheet(Th, () => CloseSheet(focus: true), up => { if (ActiveOut() is ActiveOutput o) ChangeVolume(o, up); }); Add(volumeSheet); return true; }
            return false;
        }

        /// <summary>A sheet first; then Back from a lower row goes up to the hero's line (owner 2026-11-25: „Zurück führt zuerst nach oben“).</summary>
        public override bool Dismiss()
        {
            if (openSheet != null) { CloseSheet(focus: true); return true; }
            if (!scrolled) return false;
            foreach (var r in rows) r.Cards.ToStart();
            Scroll(0);
            if (!HeroFocus() && ChosenTab() is ChoicePill t) RequestFocus(t);
            return true;
        }

        public override void FocusMoved(IFocusItem item) => Follow(item);

        /// <summary>The tabs for what the services offer (a step before the data).</summary>
        public void LoadHeader() => BuildTabs(new[] { MusicFeature.Albums, MusicFeature.Artists, MusicFeature.Playlists, MusicFeature.Stations }
            .Where(MusicRepo.Features().Contains).ToList());

        /// <summary>The tabs for what the services offer, then the hero's and the rows' data.</summary>
        public void Load()
        {
            var svcs = MusicRepo.Sources();
            LoadHeader();
            if (svcs.Count == 0)
            {
                var m0 = MusicRepo.ToConnect();
                if (m0 != null)
                    status.Bind(T("music.none"), m0.Text, T("music.none_text"), T("status.setup", m0.Name), () => Act.Open(m0.SetupRoute));
                else
                    status.Bind(T("music.none"), T("status.no_service"), T("music.none_text"), T("settings.cat.services_access"), () => HomePages.OpenServices(Act));
                layer.Window.Hide();
                status.Show();
                if (IsShown && Unchosen()) RequestFocus(status.Primary);
                return;
            }
            status.Hide();
            layer.Window.Show();
            int r = ++req;
            MusicRepo.LastPlayed(l => { if (r == req && HasBody()) { last = l; BindHero(); } });
            MusicRepo.Recent(l => { if (r == req && HasBody()) BindRow(0, l); });
            MusicRepo.TopArtists(l => { if (r == req && HasBody()) BindRow(1, l); });
            MusicRepo.List(MusicFeature.Playlists, 0, MusicRepo.Page, l => { if (r == req && HasBody()) BindRow(2, l); });
            HomeRepo.Speakers(l =>
            {
                if (r != req || !HasBody()) return;
                speakers = l ?? new Speaker[0];
                foreach (var s in speakers) if (HomeRepo.State(s.Id) is EntityState st) speakerStates[s.Id] = st;
                if (showing) WatchSpeakers();
                BindHero();
            });
        }

        void BindRow(int k, IReadOnlyList<MusicEntry> list)
        {
            var row = rows[k];
            var got = list ?? MusicPages.None;
            row.Note.Set(list != null && list.Count == 0 ? T("music.empty") : "");
            if (got.Count == 0) row.All.Hide(); else row.All.Show();
            bool focusIn = Act.Focused != null && row.Cards.Owns(Act.Focused);
            // The same answer again (every show asks): nothing to rebind.
            if (row.Cards.Count != got.Count || !MusicPages.SameItems(got, row.Items))
            {
                row.Items = got;
                row.Cards.SetCount(got.Count, keepFocus: focusIn);
            }
            // The view came up before its items (nothing in the hero): the first card takes the focus.
            if (IsShown && hero == HeroKind.None && Unchosen() && got.Count > 0 && rows.Take(k).All(x => x.Items.Count == 0)) row.Cards.FocusCurrent(0);
        }

        /// <summary>The speakers' states pushed while the view shows (never polled).</summary>
        void WatchSpeakers()
        {
            speakerWatch?.Dispose();
            speakerWatch = null;
            if (speakers.Count == 0) return;
            speakerWatch = HomeRepo.Watch(speakers.Select(s => s.Id).ToList(), st =>
            {
                if (!HasBody()) return;
                speakerStates[st.Id] = st;
                BindHero();
            });
        }

        void BuildTabs(IReadOnlyList<MusicFeature> features)
        {
            var k = string.Join(",", features);
            if (k == tabKey) return;
            tabKey = k;
            tabFeatures = features;
            tabGroup?.Remove(this);
            var g = this.TabGroup(new[] { T("music.for_you") }.Concat(features.Select(Label)).ToList());
            tabGroup = g;
            for (int i = 0; i < g.Pills.Count; i++)
            {
                int at = i;
                var p = g.Pills[i];
                p.Chosen = i == 0;
                p.Ok = () => { if (at > 0) OpenTab(tabFeatures[at - 1]); };
                p.Keys = key => key == "Down" && HeroFocus();
            }
            // „Gäste“ left of the tabs, on their line.
            float w = guests.WidthFor();
            if (guests.GetParent() == null) Item(guests, g.Left - Px(24f) - w, Px(130f), w, Px(48f));
            else { Move(guests, g.Left - Px(24f) - w, Px(130f)); Resize(guests, w); }
            if (scrolled) { g.Show(false); guests.Hide(); }
        }

        static string Label(MusicFeature f)
        {
            switch (f)
            {
                case MusicFeature.Artists: return T("music.artists");
                case MusicFeature.Playlists: return T("music.playlists");
                case MusicFeature.Stations: return T("music.radio");
                default: return T("music.albums");
            }
        }

        void OpenTab(MusicFeature f)
        {
            if (f == MusicFeature.Playlists || f == MusicFeature.Stations) MusicViews.Grid(Host, f);
            else MusicViews.Library(Host, f);
        }

        // ---- the hero -----------------------------------------------------------------------------------------------

        /// <summary>
        /// The active output (<see cref="ActiveOutputs.Pick"/>: what the service plays, else a speaker of the home that plays,
        /// else what the service holds paused), else what played last.
        /// </summary>
        void Pick()
        {
            heroOut = ActiveOutputs.Pick(now, speakers, speakerStates, HomeRepo.SentTo);
            hero = heroOut is ActiveOutput.ServiceOutput ? HeroKind.Now : heroOut is ActiveOutput.HomeOutput ? HeroKind.Speaker
                : last != null ? HeroKind.Last : HeroKind.None;
        }

        void BindHero()
        {
            if (!HasBody()) return;
            Pick();
            bool playing = PlayingNow();
            string coverUrl = null, field = null;
            switch (hero)
            {
                case HeroKind.Now:
                {
                    var np = ((ActiveOutput.ServiceOutput)heroOut).Now.Np;
                    title.Set(np.Title);
                    meta.Set(TrackMeta(np.Artist, np.Album));
                    ChipLabel(ActiveOutputs.Name(heroOut, speakers));
                    coverUrl = np.LargeImageUrl ?? np.ImageUrl;
                    field = np.ImageUrl ?? coverUrl;
                    Actions(playing);
                    break;
                }
                case HeroKind.Speaker:
                {
                    var md = ((ActiveOutput.HomeOutput)heroOut).State.Media;
                    title.Set(md?.Title ?? "");
                    meta.Set(TrackMeta(md?.Artist, md?.Album));
                    ChipLabel(ActiveOutputs.Name(heroOut, speakers));
                    coverUrl = md?.Image;
                    field = md?.Image;
                    Actions(playing);
                    break;
                }
                case HeroKind.Last:
                {
                    var src = last.Service;
                    var l = last.Played;
                    title.Set(string.IsNullOrWhiteSpace(l.Track.Title) ? l.Context.Title : l.Track.Title);
                    var album = !string.IsNullOrWhiteSpace(l.Track.Detail) ? l.Track.Detail : l.Context.Kind == MusicKind.Album ? l.Context.Title : null;
                    meta.Set(TrackMeta(l.Track.Subtitle, album));
                    ChipLabel(ActiveOutputs.Navi);
                    coverUrl = l.Track.LargeImageUrl ?? l.Track.ImageUrl ?? l.Context.LargeImageUrl ?? l.Context.ImageUrl;
                    field = l.Track.ImageUrl ?? l.Context.ImageUrl ?? coverUrl;
                    SetActions($"last:{src.Id}:{l.Context.Uri}:{l.Track.Uri}:{l.PositionMs}", new[]
                    {
                        new ActionBar.Action("play", T("music.resume"), () => MusicRepo.Resume(src, l, e => { if (e != null) Act.Toast(e); }), primary: true),
                        new ActionBar.Action("lines", OpenLabel(l.Context.Kind), () => MusicViews.Open(Host, new MusicEntry(src, l.Context)), quiet: true, showLabel: true),
                    }, first: 0);
                    break;
                }
                default:
                    title.Set("");
                    meta.Set("");
                    SetActions("none", new ActionBar.Action[0], first: 0);
                    break;
            }
            bool moving = hero == HeroKind.Now || hero == HeroKind.Speaker;
            BindOutputActions(moving);
            Show(cover, hero != HeroKind.None);
            Show(progress, moving);
            Show(elapsed, moving);
            Show(total, moving);
            Position();
            Image(coverUrl, field);
            BindStrip();
        }

        static void Show(View v, bool on)
        {
            if (on == v.Visibility) return;
            if (on) v.Show(); else v.Hide();
        }

        /// <summary>Whether the hero's music plays (an ⏯ pressed a moment ago counts as done).</summary>
        bool PlayingNow()
        {
            bool real = hero == HeroKind.Now ? ((ActiveOutput.ServiceOutput)heroOut).Now.Np.Playing
                : hero == HeroKind.Speaker && ((ActiveOutput.HomeOutput)heroOut).State.Media?.Playing == true;
            if (optimistic == null) return real;
            if (Idle.Clock() - optimisticAt > OptimisticMs || optimistic == real) { optimistic = null; return real; }
            return optimistic.Value;
        }

        /// <summary>„Künstler · Album“, leaving out what repeats the title (or the artist).</summary>
        string TrackMeta(string artist, string album)
        {
            var t = title.Shown;
            bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(artist) && !Same(artist, t)) parts.Add(artist);
            if (!string.IsNullOrWhiteSpace(album) && !Same(album, t) && !Same(album, artist)) parts.Add(album);
            return string.Join(" · ", parts);
        }

        void Actions(bool playing) => SetActions("now:" + playing, new[]
        {
            new ActionBar.Action("previous", T("music.previous"), () => Control(MusicControl.Previous)),
            new ActionBar.Action(playing ? "pause" : "play", T(playing ? "music.pause" : "music.play"), Toggle, primary: true),
            new ActionBar.Action("next", T("music.next"), () => Control(MusicControl.Next)),
        }, first: 1);

        ActiveOutput ActiveOut() => hero == HeroKind.Now || hero == HeroKind.Speaker ? heroOut : null;

        static string OutputKey(ActiveOutput o) =>
            o is ActiveOutput.ServiceOutput s ? "service:" + s.Now.Service.Id + ":" + (s.Now.Np.DeviceId ?? s.Now.Np.Device ?? "")
                : "home:" + string.Join(",", ((ActiveOutput.HomeOutput)o).Ids.OrderBy(x => x, StringComparer.Ordinal));

        /// <summary>The output's volume, or one set here until the answers carry it; null unknown.</summary>
        int? ShownVolume(ActiveOutput o)
        {
            var real = ActiveOutputs.Volume(o, speakerStates);
            if (heldOutput == OutputKey(o) && heldVolume >= 0 && ActiveOutputs.Clock() - heldAt < ActiveOutputs.HoldMs && heldVolume != real) return heldVolume;
            heldVolume = -1;
            heldOutput = null;
            return real;
        }

        /// <summary>⛶ „Player“, the output chip and the volume, right-aligned at the end of ⏮ ⏯ ⏭'s row (those that apply).</summary>
        void BindOutputActions(bool moving)
        {
            var output = ActiveOut();
            var level = output != null ? ShownVolume(output) : null;
            bool lostFocus = player.Focused && !moving || volume.Focused && level == null || chip.Focused && hero == HeroKind.None;
            Show(player, moving);
            Show(chip, hero != HeroKind.None);
            Show(volume, level != null);
            if (level != null)
            {
                volume.Label = T("format.percent", level.Value);
                volume.Name = T("music.volume") + " " + volume.Label;
            }
            float x = Right;
            for (int i = outputActions.Length - 1; i >= 0; i--)
            {
                var c = outputActions[i];
                if (!c.Visibility) continue;
                float w = c == player ? player.WidthFor() : c == chip ? chip.WidthFor() : Px(112f);
                x -= w;
                if (Math.Abs(c.ShapeW - w) > 0.5f) layer.Resize(c, w);
                layer.Move(c, x, actionY);
                x -= Px(16f);
            }
            if (openSheet == volumeSheet && volumeSheet != null)
            {
                if (output == null || level == null || volumeSheet.Key != OutputKey(output)) CloseSheet(focus: true);
                else volumeSheet.Bind(level.Value);
            }
            if (openSheet == guestSheet && guestSheet != null) BindGuestPlayback();
            if (lostFocus && !bar.Focus()) FirstFilled()?.Cards.FocusCurrent();
        }

        void OpenVolume()
        {
            var o = ActiveOut();
            if (o == null || volumeSheet == null || !(ShownVolume(o) is int level)) return;
            volumeSheet.Open(OutputKey(o), level);
            Opened(volumeSheet, volume);
        }

        void OpenGuests()
        {
            if (guestSheet == null) return;
            guestSheet.Open(PluginRegistry.Config?.GuestSsid ?? "", PluginRegistry.SecretStore?.Get(GuestWifi.Secret) ?? "");
            BindGuestPlayback();
            Opened(guestSheet, guests);
        }

        void Opened(CentredSheet s, FocusItem from)
        {
            openSheet = s;
            s.From = from;
            s.Show();
            s.RaiseToTop();
            RequestFocus(s.First());
        }

        /// <summary>Closes the open sheet; [focus]: back on the item it was opened from.</summary>
        void CloseSheet(bool focus)
        {
            var s = openSheet;
            if (s == null) return;
            openSheet = null;
            s.Hide();
            if (focus && !(s.From is FocusItem f && f.Visibility && RequestFocus(f))) FocusDefault();
        }

        /// <summary>What the guests' sheet shows: the active output, else the first speaker of the home with a track.</summary>
        void BindGuestPlayback()
        {
            var o = ActiveOut();
            if (o == null)
                foreach (var s in speakers.OrderBy(x => x.Group))
                {
                    var st = SpeakerVolume.State(s, speakerStates);
                    if (st == null || string.IsNullOrWhiteSpace(st.Media?.Title)) continue;
                    o = new ActiveOutput.HomeOutput(s, st, SpeakerVolume.Members(s, speakerStates, together: true));
                    break;
                }
            guestSheet.Bind(o, o != null ? ActiveOutputs.Name(o, speakers) : null, o != null ? ShownVolume(o) : null);
        }

        void ChangeVolume(ActiveOutput o, bool up)
        {
            if (ActiveOutputs.Step(o, ShownVolume(o), up, Act.Toast) is int next)
            {
                heldOutput = OutputKey(o);
                heldVolume = next;
                heldAt = ActiveOutputs.Clock();
                BindOutputActions(ActiveOut() != null);
                if (openSheet == guestSheet && guestSheet != null) BindGuestPlayback();
            }
        }

        void SetActions(string key, IReadOnlyList<ActionBar.Action> list, int first)
        {
            if (key == barKey) return;
            // Another kind of hero (not the same one with ⏯ flipped): its primary is the first focus again.
            string Kind(string s) { int i = s.IndexOf(':'); return i < 0 ? s : s.Substring(0, i); }
            bool other = Kind(key) != Kind(barKey);
            barKey = key;
            bool focused = Act.Focused != null && bar.Owns(Act.Focused);
            if (other) bar.Reset(first);
            bar.Set(list, new ActionBar.Action[0]);
            if (list.Count == 0 && focused) FirstFilled()?.Cards.FocusCurrent();
            else if (other && focused) bar.Focus();
        }

        static string OpenLabel(MusicKind kind) =>
            kind == MusicKind.Playlist ? T("music.open_playlist") : kind == MusicKind.Artist ? T("music.open_artist") : T("music.open_album");

        void ChipLabel(string device)
        {
            const string arrow = "  ›";
            var l = Basics.Fit(device, Th.Caption, 400, Px(256f) - Basics.Measure(arrow, Th.Caption)) + arrow;
            if (l == chip.Label) return;
            chip.Label = l;
            chip.Name = device + arrow;
        }

        void Toggle()
        {
            if (hero == HeroKind.Now)
            {
                optimistic = !PlayingNow();
                optimisticAt = Idle.Clock();
                MusicRepo.Control(((ActiveOutput.ServiceOutput)heroOut).Now.Service, MusicControl.Toggle);
                BindHero();
            }
            else if (hero == HeroKind.Speaker) HomeRepo.SpeakerControl(((ActiveOutput.HomeOutput)heroOut).Speaker.Id, MusicControl.Toggle, Act.Toast);
        }

        void Control(MusicControl action)
        {
            if (hero == HeroKind.Now) MusicRepo.Control(((ActiveOutput.ServiceOutput)heroOut).Now.Service, action);
            else if (hero == HeroKind.Speaker) HomeRepo.SpeakerControl(((ActiveOutput.HomeOutput)heroOut).Speaker.Id, action, Act.Toast);
        }

        /// <summary>The progress and its times now (the service's or the speaker's last answer, run on by the clock while it plays).</summary>
        void Position()
        {
            long pos, dur;
            if (hero == HeroKind.Now) { var n = ((ActiveOutput.ServiceOutput)heroOut).Now; pos = n.PositionMs(); dur = n.Np.DurationMs; }
            else if (hero == HeroKind.Speaker) (pos, dur) = ActiveOutputs.HomePosition((ActiveOutput.HomeOutput)heroOut);
            else return;
            progress.Set(pos, dur);
            elapsed.Set(dur > 0 ? TimeText.Duration(pos) : "");
            total.Set(dur > 0 ? TimeText.Duration(dur) : "");
        }

        /// <summary>Once a second while something plays: the progress runs on (two texts and a line); idle every 5 s.</summary>
        bool Tick()
        {
            if (!showing) return false;
            bool idle = Idle.IsIdle();
            if (!idle && PlayingNow()) Position();
            uint want = idle ? 5000u : 1000u;
            if (tick.Interval != want) tick.Interval = want;
            return true;
        }

        /// <summary>The cover at its size (and the colour field's picture, <see cref="CoverField"/>).</summary>
        void Image(string url, string field)
        {
            CoverField = field;
            if (cover.Payload as string == url && (url == null || cover.Image != null || cover.Request != null)) return;
            cover.Payload = url;
            int s = (int)Px(Cover);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
        }

        // ---- scrolling and the strip --------------------------------------------------------------------------------

        /// <summary>
        /// The focus in a lower row scrolls the view so the row above it has its title at <see cref="ScrolledTitle"/>; in the
        /// first row the view stays where it is; in the hero or the header it goes back to the top.
        /// </summary>
        void Follow(IFocusItem focused)
        {
            if (focused == null || openSheet != null) return;
            int k = Array.FindIndex(rows, r => r.Cards.Owns(focused) || ReferenceEquals(focused, r.All));
            if (k >= 1) Scroll((int)Px(RowTitle(k - 1) - ScrolledTitle));
            else if (k < 0 && InLayer(focused)) Scroll(0);
        }

        /// <summary>[item] lies in the scrolling layer (the hero, the rows): the header and the strip never scroll it.</summary>
        bool InLayer(IFocusItem item)
        {
            for (var v = item.View; v != null; v = v.GetParent() as View) if (v == layer) return true;
            return false;
        }

        void Scroll(int y)
        {
            layer.To(y, animate: IsShown);
            bool on = y > 0;
            if (on == scrolled) return;
            scrolled = on;
            place.Set(on ? "·   " + T("path", T("music.title"), T("music.for_you")) : "");
            Show(place, on);
            Show(head.title, !on);
            Show(head.subtitle, !on);
            if (guests.GetParent() != null) Show(guests, !on);
            tabGroup?.Show(!on);
            Act.Current?.Moved();
            BindStrip();
        }

        /// <summary>The strip shows while scrolled and something plays (or is paused) on the service or a speaker.</summary>
        void BindStrip()
        {
            bool on = scrolled && (hero == HeroKind.Now || hero == HeroKind.Speaker);
            if (on)
            {
                bool playing = PlayingNow();
                if (hero == HeroKind.Now) { var np = ((ActiveOutput.ServiceOutput)heroOut).Now.Np; strip.Bind(np.Title, np.Artist, np.ImageUrl); }
                else { var md = ((ActiveOutput.HomeOutput)heroOut).State.Media; strip.Bind(md?.Title ?? "", md?.Artist ?? "", md?.Image); }
                stripToggle.Icon = playing ? "pause" : "play";
                stripToggle.Label = T(playing ? "music.pause" : "music.play");
                if (stripToggle.Focused) Resize(stripToggle, stripToggle.Full);
            }
            if (on == strip.Visibility) return;
            bool had = strip.Focused || stripToggle.Focused;
            Show(strip, on);
            Show(stripToggle, on);
            if (!on && had) rows[0].Cards.FocusCurrent();
        }

        /// <summary>Up from a row: the row above; from the first, the strip when it shows, else the hero (the view scrolls up).</summary>
        bool Up(Row r)
        {
            int k = Array.IndexOf(rows, r);
            for (int i = k - 1; i >= 0; i--) if (rows[i].Items.Count > 0) return rows[i].Cards.FocusCurrent();
            if (scrolled && strip.Visibility) return RequestFocus(strip);
            return HeroFocus() || ChosenTab() is ChoicePill t && RequestFocus(t);
        }

        bool Down(Row r)
        {
            int k = Array.IndexOf(rows, r);
            for (int i = k + 1; i < rows.Length; i++) if (rows[i].Items.Count > 0) return rows[i].Cards.FocusCurrent();
            return true;
        }

        bool HeroFocus()
        {
            if (hero == HeroKind.None) return FirstFilled() is Row r && r.Cards.FocusCurrent();
            Scroll(0);
            return bar.Focus();
        }
    }

    /// <summary>Musik's first view loads its data (when Musik shows, and ahead in idle time); Android's MusicStart.</summary>
    interface IMusicStart
    {
        /// <summary>The tabs for what the services offer, a step before the data.</summary>
        void LoadHeader();
        void Load();
    }

    /// <summary>The hero's progress line (variant A): the track and what has played, 6 px high (Android's HeroProgress).</summary>
    sealed class HeroProgress : View, ISized
    {
        readonly ImageView track, fill;
        int w, h;
        float part = -1f;

        public HeroProgress(Theme th)
        {
            Ui.TopLeftPlaced(this);
            track = Basics.NinePatch(Basics.Bar(6));
            fill = Basics.NinePatch(Basics.Bar(6));
            Basics.Tint(track, th.Track);
            Basics.Tint(fill, th.Ink);
            Add(track);
            Add(fill);
            fill.Hide();
        }

        public void SetSize(int w, int h)
        {
            this.w = w;
            this.h = h;
            Size2D = new Size2D(w, h);
            Basics.Frame(track, 0, 0, w, h);
            float p = part;
            part = -1f;
            SetPart(Math.Max(0f, p));
        }

        public void Set(long pos, long dur) => SetPart(dur > 0 ? Math.Max(0f, Math.Min(1f, pos / (float)dur)) : 0f);

        void SetPart(float p)
        {
            if (p == part) return;
            part = p;
            int fw = (int)(w * p);
            if (fw < h) { fill.Hide(); return; }
            Basics.Frame(fill, 0, 0, fw, h);
            fill.Show();
        }
    }

    /// <summary>
    /// The slim „Jetzt läuft“ strip at the top of the scrolled Für dich (owner 2026-11-29: „ja streifen stehen lassen“,
    /// musik-a-weiter-unten; Android's NowStrip): the cover, the title and the artist in a calm capsule; OK scrolls back up
    /// to the hero.
    /// </summary>
    sealed class NowStrip : FocusItem, IHasPictures
    {
        readonly ImageView fill;
        readonly RoundImage pic;
        readonly BaselineText titleText, artistText;
        string title = "", artist = "", url;
        float fillRadius = -1;
        /// <summary>The picture of <see cref="url"/> came (no second load for the same cover).</summary>
        bool has;

        public NowStrip(Theme th) : base(th, seam: true)
        {
            FairyX = 0.95f; FairyY = 0.1f; FairyScale = 0.36f;
            fill = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(fill, th.Calm);
            pic = AddOver(new RoundImage());
            titleText = AddOver(new BaselineText(th.Body, th.Ink, 600));
            artistText = AddOver(new BaselineText(th.Body, th.Muted));
        }

        public void Bind(string title, string artist, string image)
        {
            var a = string.IsNullOrEmpty(artist) ? "" : "  ·  " + artist;
            if (title != this.title || a != this.artist) { this.title = title ?? ""; this.artist = a; Name = this.title; Arrange(); }
            if (image == url && (image == null || has || Request != null)) return;
            url = image;
            Payload = image;
            has = false;
            int s = (int)Th.Px(44f);
            LoadPicture(image, s, s, f => { pic.Set(f); has = f != null; });
        }

        public void DropPictures()
        {
            url = null;
            has = false;
            pic.Set(null);
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float s = Th.Px(44f);
            Basics.Frame(pic, BoxX + Th.Px(10f), BoxY + (BoxH - s) / 2, s, s);
            pic.Shape((int)s, (int)s, Th.Px(8f), Th.Thumb, Th.Thumb);
            Arrange();
        }

        /// <summary>The title cut to 60 % of the room, the artist after it in what is left.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float x = BoxX + Th.Px(10f + 44f + 16f), w = BoxX + BoxW - Th.Px(24f) - x;
            float base_ = BoxY + BoxH / 2 + Th.Body * 0.36f;
            var t = Basics.Fit(title, Th.Body, 600, w * 0.6f);
            titleText.Set(t);
            float tw = Basics.Measure(t, Th.Body, 600);
            titleText.Place(x, base_, tw + Th.Px(4f));
            artistText.Set(artist);
            artistText.Place(x + tw, base_, Math.Max(1f, w - tw));
        }
    }

    /// <summary>
    /// A centred sheet over a stack's view (Android's Sheet with centred: Musik's „Gäste“ and its volume): the whole page
    /// dimmed, the light panel in the middle; the focus stays inside (<see cref="IFocusMover"/>: Android's focusSearch), Back
    /// closes it (the page's <see cref="StackPage.Dismiss"/>) and the focus goes back to <see cref="From"/>. Its parts are
    /// made once (built ahead with the view), so an opening only binds.
    /// </summary>
    abstract class CentredSheet : FixedLayer, IFocusMover
    {
        protected readonly Theme Th;
        readonly View dim;
        readonly ImageView panel;
        /// <summary>The panel's content, placed at its top left.</summary>
        protected readonly FixedLayer Box = new FixedLayer();
        readonly List<IFocusItem> items = new List<IFocusItem>();
        readonly List<IFocusItem> scratch = new List<IFocusItem>();
        /// <summary>The item it was opened from (the focus goes back there).</summary>
        public IFocusItem From;
        protected float W, H;

        protected CentredSheet(Theme th)
        {
            Th = th;
            dim = Basics.Box(Ui.W, Ui.H);
            dim.BackgroundColor = Colors.C(th.Dim);
            Add(dim);
            Add(Box);
            panel = Box.Put(Basics.NinePatch(Basics.Fill(th.PanelRadius)), 0, 0, 1, 1);
            Basics.Tint(panel, th.Sheet);
            Hide();
        }

        /// <summary>[w] × [h] in the middle of the page (Android's place with centred), inside the margins and above the overscan band.</summary>
        protected void Place(float w, float h)
        {
            W = w;
            H = h;
            float m = Th.Margin, right = Th.CanvasW * Th.Scale - m;
            float x = (m + right - w) / 2;
            float y = Math.Max(Th.Px(120f), Math.Min((Th.Px(1080f) - h) / 2, Th.Px(Basics.ContentBottom) - h));
            Box.Position2D = new Position2D((int)x, (int)y);
            Basics.Frame(panel, 0, 0, w, h);
        }

        /// <summary>An item of the sheet (the focus moves among them).</summary>
        protected T Own<T>(T item, float x, float y, float w, float h) where T : FocusItem
        {
            Box.Item(item, x, y, w, h);
            items.Add(item);
            return item;
        }

        /// <summary>The first focus when it opens.</summary>
        public abstract IFocusItem First();

        public IFocusItem Move(IFocusItem focused, Core.Navigation.FocusDirection dir)
        {
            if (!Owns(focused)) return null;
            scratch.Clear();
            foreach (var i in items) if (Ui.VisibleChain(i.View) && (!(i is IFocusable f) || f.Focusable)) scratch.Add(i);
            return Core.Navigation.FocusFinder.Find(focused, dir, scratch, Screen.RectOf) ?? focused;
        }

        public bool Owns(IFocusItem item) => item != null && items.Contains(item);
    }

    /// <summary>
    /// The output's volume (Android's VolumeSheet, 96f3733): „Lautstärke“ and „↑ 35 % ↓“ in a small centred sheet; Up/Down
    /// step it (steps of 5; a group sets every member, <see cref="SpeakerVolume"/>), OK closes it.
    /// </summary>
    sealed class VolumeSheet : CentredSheet
    {
        readonly ChoicePill control;

        public VolumeSheet(Theme th, Action close, Action<bool> step) : base(th)
        {
            Place(th.Px(352f), th.Px(196f));
            Box.Text(th.Section, th.Ink, 700, th.Px(36f), th.Px(58f), W - th.Px(72f), text: T("music.volume"));
            control = Own(new ChoicePill(th, "", th.Primary, th.Calm), th.Px(36f), th.Px(92f), W - th.Px(72f), th.ButtonHeight);
            control.Chosen = true;
            control.Ok = close;
            control.Keys = k =>
            {
                if (k != "Up" && k != "Down") return false;
                step(k == "Up");
                return true;
            };
        }

        /// <summary>The output it changes (closed when another one plays).</summary>
        public string Key { get; private set; }

        public void Open(string key, int level)
        {
            Key = key;
            Bind(level);
        }

        public void Bind(int level)
        {
            control.Label = "↑   " + T("format.percent", level) + "   ↓";
            control.Name = T("music.volume") + " " + T("format.percent", level);
        }

        public override IFocusItem First() => control;
    }
}
