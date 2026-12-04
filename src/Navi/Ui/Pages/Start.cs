using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Summary;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Start;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Start in the design (Android's ui/pages/Start.kt; design 00-start): the greeting as the title („Guten Abend, Patrik.“:
    /// the hour and the active profile's first name; owner 2026-11-29, Android de75b56: it replaced „Willkommen zu Hause.“
    /// and the small greeting at the top left), the subtitle, and Start's entries (config `start`, <see cref="Nav.StartEntries"/>,
    /// Filme and Serien among them when chosen) in one of two looks (config `ui.startStyle`, Einstellungen → Allgemein →
    /// Bedienung → Startseite; applies at once): the live cards (`cards`, the default, <see cref="LiveCard"/>: the design's
    /// card system, one structure for every card, the live content and an action row), or the design's tall art cards
    /// (`design`), each with one live line from its <see cref="ISummarySource"/> ("Weiterschauen · Nordlicht", "Jetzt läuft ·
    /// Waldlicht"). Up to five cards share the content width; with six or more each keeps the five-card width and the row
    /// scrolls sideways in whole-card steps as the focus moves (owner 2026-11-29, Android 946da06: <see cref="row"/>). Both
    /// ask the same <see cref="SummaryPoller"/> (demo data with `ui.demo`). Start counts as loaded (<see cref="Loading"/>)
    /// once every card has its first answer and its pictures, shown: the fairy waits for that (App). Nothing is selected
    /// after opening; the first key selects the first card.
    /// </summary>
    sealed class StartScreen : Screen
    {
        /// <summary>Cards that share the content width; more scroll sideways (each keeps this many's width).</summary>
        const int MaxShared = 5;
        /// <summary>Room left of the first card in the row (its rim: more than any card's pad).</summary>
        const float RowRoom = 24f;
        /// <summary>The row's sideways step (Android's 180 ms, like the other rows).</summary>
        const int ScrollMs = 180;
        readonly Theme th;
        readonly FixedLayer layer = new FixedLayer();
        readonly float m, contentW;
        readonly BaselineText title;
        /// <summary>
        /// The cards' row: a window from the content's left edge less the rim's room to the screen's right edge (the next card
        /// peeks in there), and in it the strip that holds the cards and moves sideways (<see cref="Reveal"/>).
        /// </summary>
        readonly View rowWindow;
        readonly FixedLayer row = new FixedLayer();
        /// <summary>The row's step (a card and its gap), its cards, the first one whole on screen, and its one animation.</summary>
        float pitch = 1f;
        int count, first;
        Animation rowAnim;
        /// <summary>The design's art cards, or the live cards (one list is empty).</summary>
        List<StartCard> cards = new List<StartCard>();
        List<LiveCard> live = new List<LiveCard>();
        string builtKey = "";
        readonly SummaryPoller poller;
        /// <summary>Waits for Start to be loaded (<see cref="Loading"/>); a check is queued for the frame that draws the last piece.</summary>
        Action whenLoaded;
        bool checkQueued;
        /// <summary>DALi draws what is ready in its next update (20 ms at the TV's 50 Hz): the check runs after that.</summary>
        const int DrawnMs = 40;
        int hour = Clock.Now.Hour;
        /// <summary>The profiles were asked once for the greeting's name (the picker reads them otherwise).</summary>
        bool askedProfiles;
        /// <summary>Where the fairy hovers without a focus: right of the title, however long the name (Android: 1330, else 150 after its end, at most 1480).</summary>
        float homeX;

        public StartScreen(IPageHost host, Theme th) : base(host)
        {
            this.th = th;
            m = th.Margin;
            contentW = th.CanvasW * th.Scale - 2 * m;
            homeX = th.Px(1330f);
            // Zuhause's live card shows the favourites (OK opens their control page here, OpenFavorite; none: PickFavorites).
            // Tizen: after the Spielen card put a console on the TV, Navi steps aside.
            poller = new SummaryPoller((k, s) =>
            {
                var c = cards.FirstOrDefault(x => x.Entry.Key == k);
                if (c != null) c.Line = Line(c.Entry, s);
                live.FirstOrDefault(x => x.Entry.Key == k)?.Bind(s);
            }, sourceShown: host.StepAside) { OnAnswer = LoadChanged };
            title = layer.Text(th.Hero, th.Ink, 700, m, th.Px(195f), contentW);
            layer.Text(th.Section, th.Muted, 400, m, th.Px(245f), contentW, text: T("start.subtitle"));
            rowWindow = layer.Put(new View { ClippingMode = ClippingModeType.ClipToBoundingBox }, m - th.Px(RowRoom), 0f,
                th.CanvasW * th.Scale - m + th.Px(RowRoom), Ui.H);
            rowWindow.Add(row);
            Greet();
            Build();
            // The entries and look (`start`, `ui.startStyle`) and a profile's name (`profiles.names`) follow at once.
            PluginRegistry.Config.OnChange(this, () => { Build(); Greet(); });
        }

        public override string Key => Nav.Start;
        public override View Root => layer;

        public override bool Loading(Action whenLoaded)
        {
            if (Loaded()) return false;
            this.whenLoaded = whenLoaded;
            return true;
        }

        /// <summary>Every card has its first answer and the pictures it shows (decoded; drawn is the frame after, <see cref="LoadChanged"/>).</summary>
        bool Loaded() => poller.Answered && cards.All(c => c.PictureLoaded) && live.All(c => c.Loaded);

        /// <summary>An answer or a picture came: once all is there, [whenLoaded] runs after the frame that draws it.</summary>
        void LoadChanged()
        {
            if (whenLoaded == null || checkQueued || !Loaded()) return;
            checkQueued = true;
            MainTimer.After(DrawnMs, () =>
            {
                checkQueued = false;
                if (whenLoaded == null || !Loaded()) return;
                var w = whenLoaded;
                whenLoaded = null;
                w();
            });
        }

        public override void OnHour(int hour)
        {
            this.hour = hour;
            Greet();
        }

        /// <summary>
        /// The title: the hour's greeting with the active profile's first name (none without a media library, and for the
        /// guest). The profiles are asked once when nobody read them yet (the picker reads them otherwise); the header's
        /// initial follows the same answer. The fairy's spot without a focus stays right of the title.
        /// </summary>
        void Greet()
        {
            var lib = MediaRepo.Library();
            string name = null;
            if (lib != null)
            {
                var p = Profiles.ActiveProfile();
                if (p != null && !p.Guest) name = p.FirstName;
                if (name == null && !askedProfiles && lib.Status().Ready)
                {
                    askedProfiles = true;
                    Profiles.List(_ =>
                    {
                        if (!title.HasBody()) return;
                        Greet();
                        Host.Kit.ProfileInitial();
                    });
                }
            }
            title.Set(Greeting.Title(hour, name));
            float end = m + Basics.Measure(title.Shown, th.Hero, 700);
            homeX = Math.Min(th.Px(1480f), Math.Max(th.Px(1330f), end + th.Px(150f)));
        }

        /// <summary>The cards for Start's entries; rebuilt only when the look, the entries or the data source changed.</summary>
        void Build()
        {
            var cfg = PluginRegistry.Config;
            var list = Nav.StartEntries(cfg);
            bool liveStyle = StartStyles.IsLive(cfg.StartStyle);
            var k = (liveStyle ? "live|" : "design|") + string.Join(",", list.Select(e => e.Key)) + "|" + cfg.Demo;
            if (k == builtKey) return;
            builtKey = k;
            // The entry with the focus (a card or one of its controls) keeps it in the new look.
            var f = Host.Focused;
            int focusAt = f == null ? -1 : Math.Max(cards.FindIndex(c => ReferenceEquals(c, f)), live.FindIndex(c => c.Owns(f)));
            foreach (var c in cards) { c.Request?.Cancel(); row.Remove(c); Ui.DisposeTree(c); }
            foreach (var c in live) { c.Drop(); row.Remove(c); Ui.DisposeTree(c); }
            // render.py "start": the entries share the content width, 24 px apart, 480 px tall from y 340, radius 26; the live
            // cards (card_varianten.py) 550 px tall from y 318. Fewer entries make them wider, never narrower than five
            // (their labels and controls fit whole); more than five scroll.
            int n = Math.Max(1, list.Count), shared = Math.Min(n, MaxShared);
            float w = (contentW - th.CardGap * (shared - 1)) / shared, h = th.Px(480f), y = th.Px(340f);
            float lh = th.Px(550f), ly = th.Px(318f), x0 = th.Px(RowRoom);
            SetupRow(w + th.CardGap, list.Count);
            cards = new List<StartCard>();
            live = new List<LiveCard>();
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                int at = i;
                if (liveStyle)
                {
                    var card = new LiveCard(th, e, i, w, lh, d => at + d >= 0 && at + d < live.Count ? live[at + d].Face : null, (key, id, from) =>
                    {
                        if (id.StartsWith(HomeSummary.Open, StringComparison.Ordinal)) OpenFavorite(id.Substring(HomeSummary.Open.Length));
                        else if (id == HomeSummary.Pick) PickFavorites();
                        // The Apps card (Android 1f2ae65): the app used last (the operator's TV app resumes live TV).
                        else if (id.StartsWith(AppsSummary.Open, StringComparison.Ordinal)) Host.Launch(id.Substring(AppsSummary.Open.Length), from);
                        // „Weiter ansehen“: the item from where it stopped, without the question (the Ansehen pages' path).
                        else if (id.StartsWith(WatchSummary.Resume, StringComparison.Ordinal))
                            Host.PlayMedia(id.Substring(WatchSummary.Resume.Length), from, Playback.PlayerScreen.Resume);
                        // Filme's or Serien's „Ansehen ›“: the title's details on that section (Android 123ef79).
                        else if (id.StartsWith(WatchSummary.Details, StringComparison.Ordinal))
                        {
                            Host.Navigate(key);
                            Host.Current?.ShowItem(id.Substring(WatchSummary.Details.Length));
                        }
                        else poller.Perform(key, id, msg => Host.Say(msg, 5));
                    }, LoadChanged);
                    card.Face.Ok = () => Host.Navigate(e.Key);
                    int pad = card.Face.Pad;
                    row.Put(card, x0 + i * pitch - pad, ly - pad, w + 2 * pad, lh + 2 * pad);
                    live.Add(card);
                }
                else
                {
                    var c = row.Item(new StartCard(th, e), x0 + i * pitch, y, w, h);
                    c.Ok = () => Host.Navigate(e.Key);
                    c.OnPicture = LoadChanged;
                    var p = th.StartCardOf(e.Key);
                    var url = p != null ? ImageCache.Asset + p : th.TileArtUrl(i);
                    c.LoadPicture(url, (int)w, (int)h, file => { c.Image = file; LoadChanged(); });
                    cards.Add(c);
                }
            }
            if (focusAt >= 0)
            {
                var mains = Mains();
                if (mains.Count > 0) RequestFocus(mains[Math.Min(focusAt, mains.Count - 1)]);
            }
            poller.SetKeys(list.Select(e => e.Key));
            LoadChanged();
        }

        /// <summary>The row for [n] cards [step] apart, scrolled to its start.</summary>
        void SetupRow(float step, int n)
        {
            pitch = step;
            count = n;
            first = 0;
            if (rowAnim != null) { rowAnim.Stop(); rowAnim.Clear(); }
            row.PositionX = 0;
        }

        /// <summary>
        /// The focus moved onto [item]: with more than <see cref="MaxShared"/> cards the row scrolls only as far as its card
        /// needs to be whole on screen (whole-card steps, 180 ms; only the strip's position moves, nothing is laid out).
        /// </summary>
        public override void OnFocus(IFocusItem item)
        {
            if (item == null || count <= MaxShared) return;
            int i = live.Count > 0 ? live.FindIndex(c => c.Owns(item)) : cards.FindIndex(c => ReferenceEquals(c, item));
            if (i >= 0) Reveal(i);
        }

        void Reveal(int i)
        {
            int f = i < first ? i : i > first + MaxShared - 1 ? i - MaxShared + 1 : first;
            f = Math.Max(0, Math.Min(count - MaxShared, f));
            if (f == first) return;
            first = f;
            if (rowAnim == null) rowAnim = new Animation(ScrollMs);
            else { rowAnim.Stop(); rowAnim.Clear(); }
            rowAnim.AnimateTo(row, "PositionX", (float)-Math.Round(f * pitch), new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            rowAnim.Play();
        }

        /// <summary>A favourite's mini tile on Zuhause's card: Zuhause with the favourite's control page on top (Back: Zuhause).</summary>
        void OpenFavorite(string entity)
        {
            Host.Navigate("home");
            Host.Current?.ShowItem(entity); // the design's Zuhause opens it (no cast to a design's screen)
        }

        /// <summary>„Favoriten wählen ›“ on Zuhause's card (none yet): Zuhause with its favourites page on top (Back: Zuhause).</summary>
        void PickFavorites()
        {
            Host.Navigate("home");
            Host.Current?.ShowView("favorites");
        }

        /// <summary>The items that stand for the entries (Left/Right between them, OK opens the destination).</summary>
        List<IFocusItem> Mains() => live.Count > 0 ? live.Select(c => (IFocusItem)c.Face).ToList() : cards.Cast<IFocusItem>().ToList();

        public override IFocusItem DefaultFocus() => live.Count > 0 ? (IFocusItem)live[0].Face : cards.FirstOrDefault();

        /// <summary>Back from a live card's control returns to its card first (then the shell deselects).</summary>
        public override bool OnBack()
        {
            var f = Host.Focused;
            if (f == null) return false;
            var card = live.FirstOrDefault(c => c.Controls.Contains(f));
            if (card == null) return false;
            RequestFocus(card.Face);
            return true;
        }

        public override void OnShow()
        {
            // Back from the picker or another profile chosen over the API: its name.
            OnHour(Clock.Now.Hour);
            Build();
            poller.OnShow();
            // The own weather pictures, once (uploads while Navi was not running; later ones the service announces).
            Navi.Core.Data.WeatherArt.Refresh();
        }

        public override void OnHide() => poller.OnHide();

        /// <summary>Without a focus the fairy hovers in the free sky right of the title, not over the cards (<see cref="homeX"/>).</summary>
        public override (float x, float y, float scale) HomeAnchor()
        {
            var h = ClearKit.Home(th);
            return (homeX, h.y, h.scale);
        }

        /// <summary>One short live line per destination from its summary; without one, the entry's Start subtitle.</summary>
        static string Line(StartEntry e, DestinationSummary s)
        {
            if (s == null) return e.Subtitle;
            string Join(string a, string b) => string.Join(" · ", new[] { a, b }.Where(x => x.Length > 0));
            string line;
            switch (e.Key)
            {
                case "watch":
                case "movies":
                case "series": line = Join(s.Status, s.Title); break;
                case "music": line = s.Actions.Any(a => a.Icon == "pause") ? T("start.now_playing", s.Title) : Join(s.Status, s.Title); break;
                case "play": line = s.Title.Length > 0 ? s.Title : s.Status; break;
                case "home": line = Join(s.Title, s.Detail); break;
                default: line = s.Status; break;
            }
            return line.Length > 0 ? line : e.Subtitle;
        }
    }

    /// <summary>
    /// A Start card (Android's StartCard; render.py "start"): the destination's art cropped tall, the design's veil
    /// (#17213b at 33 %), the title (display size, bold, light) and one live line (body, light) near its bottom. Under the
    /// texts the media cards' shade from 55 % of the card's height down (not in render.py: live lines are longer than the
    /// design's "Bereit", and light text over bright art such as the white controller was unreadable). Tizen: the veil is
    /// a tinted fill over the picture (Android folds it into the art's draw), both under the rim's dark edge.
    /// </summary>
    sealed class StartCard : FocusItem
    {
        /// <summary>Where the shade under the texts starts (fraction of the card's height).</summary>
        const float ShadeFrom = 0.55f;
        public readonly StartEntry Entry;
        readonly RoundImage picture;
        readonly ImageView veil, shade;
        readonly BaselineText title, sub;
        string image, line;
        int shadeAsked;

        public StartCard(Theme th, StartEntry entry) : base(th)
        {
            Entry = entry;
            Radius = th.StartRadius;
            Name = entry.Title;
            FairyX = 0.94f;
            FairyY = 0.03f;
            FairyScale = 0.55f;
            picture = AddUnder(new RoundImage());
            veil = AddUnder(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(veil, th.StartVeil);
            shade = AddOver(Basics.Placed(new ImageView()));
            title = AddOver(new BaselineText(th.DisplaySmall, th.Light, 700));
            sub = AddOver(new BaselineText(th.Body, th.Light));
            title.Set(entry.Title);
            Line = entry.Subtitle;
        }

        /// <summary>The art (a local file from ImageCache); null: the placeholder under the veil.</summary>
        public string Image
        {
            get => image;
            set { image = value; picture.Set(value); }
        }

        /// <summary>The art came and is shown, or there is none (Start's <see cref="StartScreen.Loading"/>).</summary>
        public bool PictureLoaded => Request == null && picture.Ready;

        /// <summary>Once its art is decoded and shown.</summary>
        public Action OnPicture { set => picture.OnReady = value; }

        /// <summary>The live line under the title.</summary>
        public string Line
        {
            get => line;
            set { line = value ?? ""; sub.Set(line); }
        }

        protected override void Sized()
        {
            Basics.Frame(picture, BoxX, BoxY, BoxW, BoxH);
            picture.Shape((int)BoxW, (int)BoxH, Radius, Th.PlaceholderTop, Th.PlaceholderTop);
            Basics.Frame(veil, BoxX, BoxY, BoxW, BoxH);
            Basics.Frame(shade, BoxX, BoxY, BoxW, BoxH);
            // The shade of this size: known in this run at once, else from the disk (or baked) on a worker, never in Start's build.
            int sw = (int)BoxW, sh = (int)BoxH, ask = ++shadeAsked;
            float sr = Radius;
            uint bottom = Th.ShadeBottom;
            Shapes.Get(() => Basics.Vertical(sw, sh, sr, bottom & 0xFFFFFF, bottom, ShadeFrom), u => { if (ask == shadeAsked && shade.HasBody()) shade.ResourceUrl = u; });
            // Baselines 390 and 436 px below the card's top (730 and 776 at y 340), 28 px in.
            float x = BoxX + Th.Px(28f), w = BoxW - Th.Px(56f);
            title.Place(x, BoxY + BoxH * 390 / 480, w);
            sub.Place(x, BoxY + BoxH * 436 / 480, w);
        }
    }
}
