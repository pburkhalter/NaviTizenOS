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
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Start in the design (Android's ui/pages/Start.kt; design 00-start): the greeting at the top left ("Guten
    /// Abend"), "Willkommen zu Hause.", the subtitle, and Start's entries (config `start`, <see cref="Nav.StartEntries"/>)
    /// across the content width in one of two looks (config `ui.startStyle`, Einstellungen → Allgemein → Bedienung →
    /// Startseite; applies at once): the live cards (`cards`, the default, <see cref="LiveCard"/>: the design's card system,
    /// one structure for every card, the live content and an action row), or the design's tall art cards (`design`), each
    /// with one live line from its <see cref="ISummarySource"/> ("Weiterschauen · Nordlicht", "Jetzt läuft · Waldlicht"). Both ask the same <see cref="SummaryPoller"/> (demo data with
    /// `ui.demo`). Start counts as loaded (<see cref="Loading"/>) once every card has its first answer and its pictures,
    /// shown: the fairy waits for that (App). Nothing is selected after opening; the first key selects the first card.
    /// </summary>
    sealed class StartScreen : Screen
    {
        readonly Theme th;
        readonly FixedLayer layer = new FixedLayer();
        readonly float m, contentW;
        readonly BaselineText greeting;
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

        public StartScreen(IPageHost host, Theme th) : base(host)
        {
            this.th = th;
            m = th.Margin;
            contentW = th.CanvasW * th.Scale - 2 * m;
            greeting = layer.Text(th.Body, th.Ink, 400, m, th.Px(80f), th.Px(900f));
            // Zuhause's live card shows the favourites (OK opens their control page here, OpenFavorite; none: PickFavorites).
            // Tizen: after the Spielen card put a console on the TV, Navi steps aside.
            poller = new SummaryPoller((k, s) =>
            {
                var c = cards.FirstOrDefault(x => x.Entry.Key == k);
                if (c != null) c.Line = Line(c.Entry, s);
                live.FirstOrDefault(x => x.Entry.Key == k)?.Bind(s);
            }, sourceShown: host.StepAside) { OnAnswer = LoadChanged };
            layer.Text(th.Hero, th.Ink, 700, m, th.Px(195f), contentW, text: T("start.title"));
            layer.Text(th.Section, th.Muted, 400, m, th.Px(245f), contentW, text: T("start.subtitle"));
            OnHour(Clock.Now.Hour);
            Build();
            PluginRegistry.Config.OnChange(this, Build);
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

        /// <summary>"Guten Abend" (the design writes the greeting without the period).</summary>
        public override void OnHour(int hour) => greeting.Set(Greeting.Title(hour).TrimEnd('.'));

        /// <summary>Live cards (`cards`); anything else is the design's art cards.</summary>
        public static bool IsLive(string style) => style == Config.StartCards;

        /// <summary>The cards for Start's entries; rebuilt only when the look, the entries or the data source changed.</summary>
        void Build()
        {
            var cfg = PluginRegistry.Config;
            var list = Nav.StartEntries(cfg);
            bool liveStyle = IsLive(cfg.StartStyle);
            var k = (liveStyle ? "live|" : "design|") + string.Join(",", list.Select(e => e.Key)) + "|" + cfg.Demo;
            if (k == builtKey) return;
            builtKey = k;
            // The entry with the focus (a card or one of its controls) keeps it in the new look.
            var f = Host.Focused;
            int focusAt = f == null ? -1 : Math.Max(cards.FindIndex(c => ReferenceEquals(c, f)), live.FindIndex(c => c.Owns(f)));
            foreach (var c in cards) { c.Request?.Cancel(); layer.Remove(c); Ui.DisposeTree(c); }
            foreach (var c in live) { c.Drop(); layer.Remove(c); Ui.DisposeTree(c); }
            // render.py "start": the entries share the content width, 24 px apart, 480 px tall from y 340, radius 26; the live
            // cards (card_varianten.py) 550 px tall from y 318. Fewer entries make them wider, nothing else changes.
            int n = Math.Max(1, list.Count);
            float w = (contentW - th.CardGap * (n - 1)) / n, h = th.Px(480f), y = th.Px(340f);
            float lw = w, lh = th.Px(550f), ly = th.Px(318f);
            cards = new List<StartCard>();
            live = new List<LiveCard>();
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                int at = i;
                if (liveStyle)
                {
                    var card = new LiveCard(th, e, lw, lh, d => at + d >= 0 && at + d < live.Count ? live[at + d].Face : null, (key, id, from) =>
                    {
                        if (id.StartsWith(HomeSummary.Open, StringComparison.Ordinal)) OpenFavorite(id.Substring(HomeSummary.Open.Length));
                        else if (id == HomeSummary.Pick) PickFavorites();
                        // „Weiter ansehen“: the item from where it stopped, without the question (the Ansehen pages' path).
                        else if (id.StartsWith(WatchSummary.Resume, StringComparison.Ordinal))
                            Host.PlayMedia(id.Substring(WatchSummary.Resume.Length), from, Playback.PlayerScreen.Resume);
                        else poller.Perform(key, id, msg => Host.Say(msg, 5));
                    }, LoadChanged);
                    card.Face.Ok = () => Host.Navigate(e.Key);
                    int pad = card.Face.Pad;
                    layer.Put(card, m + i * (lw + th.CardGap) - pad, ly - pad, lw + 2 * pad, lh + 2 * pad);
                    live.Add(card);
                }
                else
                {
                    var c = layer.Item(new StartCard(th, e), m + i * (w + th.CardGap), y, w, h);
                    c.Ok = () => Host.Navigate(e.Key);
                    c.OnPicture = LoadChanged;
                    var url = th.StartCards.TryGetValue(e.Key, out var p) ? ImageCache.Asset + p : th.TileArtUrl(i);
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

        /// <summary>A favourite's mini tile on Zuhause's card: Zuhause with the favourite's control page on top (Back: Zuhause).</summary>
        void OpenFavorite(string entity)
        {
            Host.Navigate("home");
            (Host.Current as HomeScreen)?.OpenFavorite(entity);
        }

        /// <summary>„Favoriten wählen ›“ on Zuhause's card (none yet): Zuhause with its favourites page on top (Back: Zuhause).</summary>
        void PickFavorites()
        {
            Host.Navigate("home");
            (Host.Current as HomeScreen)?.OpenFavorites();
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
            OnHour(Clock.Now.Hour);
            Build();
            poller.OnShow();
            // The own weather pictures, once (uploads while Navi was not running; later ones the service announces).
            Navi.Core.Data.WeatherArt.Refresh();
        }

        public override void OnHide() => poller.OnHide();

        /// <summary>Without a focus the fairy hovers in the free sky right of the title, not over the cards.</summary>
        public override (float x, float y, float scale) HomeAnchor() => PageKit.FairyHome(th);

        /// <summary>One short live line per destination from its summary; without one, the entry's Start subtitle.</summary>
        static string Line(StartEntry e, DestinationSummary s)
        {
            if (s == null) return e.Subtitle;
            string Join(string a, string b) => string.Join(" · ", new[] { a, b }.Where(x => x.Length > 0));
            string line;
            switch (e.Key)
            {
                case "watch": line = Join(s.Status, s.Title); break;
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
