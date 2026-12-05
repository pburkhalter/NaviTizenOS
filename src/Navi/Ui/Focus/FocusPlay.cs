using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi.Focus
{
    /// <summary>
    /// Spielen in Fokus (docs/designs.md → Fokus → Spielen, owner 2026-12-01; Android's docs/designs.md and mockups
    /// docs/designs/fokus/spielen, spielen_eine, spielen_switch, spielen_karussell): no console page — the consoles stand
    /// free (<see cref="FocusConsolesPage"/>), „Quellen“ lists the TV's inputs (<see cref="FocusSourcesPage"/>), and a start
    /// shows the shared HDMI view (Klar's <c>HdmiPage</c>, centred in Fokus by its look). Data and starting a console are
    /// Klar's (<see cref="GamesRepo"/>, <c>PlayPages.StartConsole</c>).
    /// </summary>
    sealed class FocusPlayScreen : StackScreen
    {
        readonly FocusConsolesPage consoles;

        public FocusPlayScreen(IPageHost host, Theme th) : base(host, th)
        {
            consoles = new FocusConsolesPage(this);
            Begin(consoles);
            Likely(() => new Navi.Pages.HdmiPage(this), near: true);
            Likely(() => new FocusSourcesPage(this), near: true);
        }

        public override string Key => "play";

        public override void Prepare() => consoles.Load();

        public override void WarmPictures(Action done) => consoles.Warm(done);

        public override void OnShow()
        {
            base.OnShow();
            consoles.Load();
        }

        public override void ShowSection(string section) => PopToFirst();
    }

    /// <summary>
    /// The consoles standing free (owner 2026-12-01: „die Konsolen stehen frei … der Fokus ist die Konsole selbst“): each its
    /// own staged picture (`sources/&lt;id&gt;_shot.png`, Klar's scene) with its name and state under it. The chosen one stands in
    /// full light on a soft floor, the others dimmed; Left/Right choose another, OK starts it (wakes it, switches the TV),
    /// Down reaches „Quellen“ under it (and „Ausschalten“ once a plugin can switch a console off: no call yet), then
    /// „Zuletzt gespielt · &lt;Konsole&gt;“, which follows the choice. One console stands in the middle, two side by side, three
    /// or more as a carousel with the chosen one in the middle and its neighbours cut at the edges. The page's colour field
    /// is the chosen console's card art.
    ///
    /// Tizen: every console's views are made with the consoles' data (built ahead with the page; a new console list in a
    /// data frame), so a step only moves the track (one animation, <see cref="slide"/>: its position and the two consoles'
    /// light), recolours two names, sets the row's title and hands the games to the recycling row (bound on its own ticker).
    /// The page scrolls (<see cref="ScrollLayer"/>) while the focus is on the games.
    /// </summary>
    sealed class FocusConsolesPage : StackPage
    {
        // The mockup's geometry (design px): the stage from y 120, a console 760 × 507 (alone 780 × 520), the carousel's
        // pitch 820 with the chosen one at x 580, two at 190 and 970; the buttons 60 high, „Zuletzt gespielt“ at 900, the
        // games 226 × 300, 40 apart, at 938.
        const float StageY = 120f, ConW = 760f, ConH = 507f, SoloW = 780f, SoloH = 520f, Pitch = 820f, MidX = 580f;
        const float ButtonH = 60f, LabelBase = 919f, GamesY = 938f, GameW = 226f, GameH = 300f, GameGap = 40f;
        /// <summary>How far the page scrolls while the games have the focus (their captions on screen).</summary>
        const float GamesScroll = 300f;
        const int SlideMs = 260;
        const float DimAlpha = 0.38f;
        static AlphaFunction ease;

        readonly ScrollLayer layer;
        /// <summary>The consoles side by side (the carousel moves it).</summary>
        readonly FixedLayer track;
        readonly List<ConsoleSpot> spots = new List<ConsoleSpot>();
        readonly BaselineText hint, rowLabel;
        readonly FButton off, sources;
        readonly RecyclingRow<Navi.Pages.GameCard> row;
        readonly FocusStatus status;
        /// <summary>The track's one animation (its place and the consoles' light; Stop and Clear before reuse).</summary>
        Animation slide;
        IReadOnlyList<Console> all = new Console[0];
        IReadOnlyList<PlayedTitle> games = new PlayedTitle[0];
        bool playing;
        string spotsKey;
        int chosen;

        public FocusConsolesPage(IStackHost host) : base(host)
        {
            layer = new ScrollLayer(Px(StageY), Ui.H);
            Add(layer.Window);
            track = layer.Put(new FixedLayer(), 0, 0, Ui.W, Ui.H);
            hint = layer.Text(Px(20f), Colors.Alpha(Th.Muted, 0xC8), 400, 0, 0, Px(SoloW), text: T("play.ok_starts"), align: HorizontalAlignment.Center);
            off = new FButton(Th, T("home.turn_off"), centred: true);
            sources = new FButton(Th, T("play.sources"), centred: true);
            float h = Px(ButtonH);
            layer.Item(off, 0, 0, off.WantedWidth(h), h);
            layer.Item(sources, 0, 0, sources.WantedWidth(h), h);
            // No plugin can switch a console off yet (docs/designs.md → Fokus: not possible yet): the button stays out.
            off.Hide();
            sources.Ok = OpenSources;
            sources.Keys = k => k == "Up" && RequestFocus(Spot()) || k == "Down" && DownToGames();
            rowLabel = layer.Text(Px(21f), Th.Muted, 400, M, Px(LabelBase), ContentW);
            int pad = Basics.RimPad(Th);
            float cellH = Px(GameH) + Px(Navi.Pages.GameCard.Caption);
            row = new RecyclingRow<Navi.Pages.GameCard>(Px(GameW), cellH, Px(GameGap), () =>
            {
                var c = new Navi.Pages.GameCard(Th, Px(GameH));
                c.Ok = StartChosen;
                c.Keys = k => k == "Up" && RequestFocus(sources);
                return c;
            }, (c, i) => c.Bind(i < games.Count ? games[i] : null, i == 0 && playing));
            layer.Put(row, M - pad, Px(GamesY) - pad, ContentW + 2 * pad, cellH + 2 * pad);
            row.Hide();
            status = new FocusStatus(Th);
            Add(status);
            status.Hide();
            // The consoles as they stand (config, last game data; no network), so the first focus finds its console; built
            // ahead in a step of their own (Basics.Ahead), at the latest when the page shows.
            var none = all;
            Basics.Ahead(() => { if (ReferenceEquals(all, none)) Bind(GamesRepo.Current()); });
        }

        /// <summary>The chosen console's card art as the page's colour field, else the page's own.</summary>
        public override string Art =>
            Chosen() is Console c && GamesRepo.ArtUrl(c.Id) is string url ? ThemeArt.Img + url : Th.Pages.TryGetValue("play", out var a) ? a : null;

        public override IFocusItem DefaultFocus() => status.Visibility ? status.Primary : (IFocusItem)Spot() ?? status.Primary;

        /// <summary>Down from the header, and Back from the games: the chosen console.</summary>
        public override IFocusItem HeaderDown() => Spot();

        Console Chosen() => chosen < all.Count ? all[chosen] : null;

        ConsoleSpot Spot() => chosen < spots.Count && spots[chosen].Visibility ? spots[chosen] : null;

        public void Load() => GamesRepo.Consoles(list => { if (HasBody()) Bind(list); });

        /// <summary>Built ahead: every console's picture decoded, and their colour fields baked; [done] when the pictures are there.</summary>
        public void Warm(Action done)
        {
            foreach (var c in all) if (GamesRepo.ArtUrl(c.Id) is string url) Act.WarmBackground(ThemeArt.Img + url);
            var views = spots.Select(s => s.Picture).Where(v => v != null && !v.IsResourceReady()).ToList();
            int left = views.Count;
            if (left == 0) { done(); return; }
            // Each picture's signal once (under the guard: an exception leaving a native callback ends the app); a picture
            // that never loads lets go of every handler after WarmMs (the Prebuilder's own wait has gone on by then).
            var handlers = new List<(ImageView v, EventHandler<ImageView.ResourceReadyEventArgs> h)>();
            bool over = false;
            IDisposable timeout = null;
            void Finish()
            {
                if (over) return;
                over = true;
                timeout?.Dispose();
                foreach (var (v, h) in handlers) if (v.HasBody()) v.ResourceReady -= h;
                done();
            }
            foreach (var v in views)
            {
                bool seen = false;
                EventHandler<ImageView.ResourceReadyEventArgs> ready = (s, e) => Ui.Safe("consoles ready", () =>
                {
                    if (seen || over) return;
                    seen = true;
                    if (--left == 0) Finish();
                });
                handlers.Add((v, ready));
                v.ResourceReady += ready;
            }
            timeout = MainTimer.After(WarmMs, () => Ui.Safe("consoles ready", Finish));
        }

        /// <summary>How long <see cref="Warm"/> waits for the pictures before it lets go of their signals.</summary>
        const int WarmMs = 10_000;

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            foreach (var s in spots) s.LoadPicture();
        }

        /// <summary>The focus on the games scrolls the page up so their captions show; anywhere else it rests at the top.</summary>
        public override void FocusMoved(IFocusItem item)
        {
            bool inGames = item is Navi.Pages.GameCard g && IsUnder(g, row);
            layer.To(inGames ? (int)Px(GamesScroll) : 0, animate: IsShown);
        }

        static bool IsUnder(View v, View group)
        {
            for (var p = v; p != null; p = p.GetParent() as View) if (p == group) return true;
            return false;
        }

        bool DownToGames() => row.Visibility && row.Count > 0 && row.FocusCurrent() || true;

        void OpenSources()
        {
            var p = Host.Page(() => new FocusSourcesPage(Host));
            p.Bind(all);
            Host.Push(p);
            GamesRepo.Consoles(list => { if (p.HasBody()) p.Bind(list); });
        }

        void StartChosen()
        {
            if (Chosen() is Console c) Navi.Pages.PlayPages.StartConsole(Host, c);
        }

        // ---- the consoles ------------------------------------------------------------------------------------------

        void Bind(IReadOnlyList<Console> list)
        {
            var keep = Chosen()?.Id;
            all = list;
            if (list.Count == 0) { ShowNone(); return; }
            if (status.Visibility) status.Hide();
            layer.Window.Show();
            MakeSpots();
            for (int i = 0; i < list.Count; i++) spots[i].Bind(list[i]);
            int at = keep == null ? 0 : list.ToList().FindIndex(c => c.Id == keep);
            chosen = Math.Max(0, at);
            Choose(chosen, animate: false);
            // The view came up before its consoles (the focus on a stand-in or nowhere): the chosen console takes it.
            if (IsShown && Unchosen()) RequestFocus(Spot());
        }

        /// <summary>One spot per console, placed by their number (made only when the consoles changed: a data frame).</summary>
        void MakeSpots()
        {
            var key = string.Join("\n", all.Select(c => c.Id));
            if (key == spotsKey) return;
            spotsKey = key;
            foreach (var s in spots) { track.Remove(s); Ui.DisposeTree(s); }
            spots.Clear();
            int n = all.Count;
            bool solo = n == 1;
            float w = Px(solo ? SoloW : ConW), h = Px(solo ? SoloH : ConH);
            for (int i = 0; i < n; i++)
            {
                float x = solo ? (Ui.W - w) / 2 : n == 2 ? Px(i == 0 ? 190f : 970f) : Px(i * Pitch);
                var s = new ConsoleSpot(Th, solo);
                int k = i;
                s.Ok = StartChosen;
                s.Keys = key2 => key2 == "Left" && Step(-1) || key2 == "Right" && Step(1) || key2 == "Down" && RequestFocus(sources);
                track.Item(s, x, Px(StageY), w, h);
                spots.Add(s);
            }
        }

        /// <summary>Left/Right on the chosen console: the next one (the carousel stops at its ends); false when there is none.</summary>
        bool Step(int by)
        {
            int to = chosen + by;
            if (to < 0 || to >= all.Count) return true;
            Choose(to, animate: IsShown);
            RequestFocus(Spot());
            return true;
        }

        /// <summary>
        /// [i] becomes the chosen console: the track moves it to the middle (a carousel), its light comes on and the last
        /// one's goes (one animation), the buttons go under it, the games follow.
        /// </summary>
        void Choose(int i, bool animate)
        {
            int was = chosen;
            chosen = i;
            int n = all.Count;
            float trackX = n >= 3 ? Px(MidX) - i * Px(Pitch) : 0f;
            if (slide == null) slide = new Animation(SlideMs);
            else { slide.Stop(); slide.Clear(); }
            for (int k = 0; k < spots.Count; k++)
            {
                spots[k].CanFocus = k == i;
                spots[k].Lit(k == i, animate ? slide : null);
            }
            if (animate)
            {
                if (ease == null) ease = new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut);
                slide.AnimateTo(track, "PositionX", trackX, ease);
                slide.Play();
            }
            else track.PositionX = trackX;
            PlaceButtons();
            BindGames();
            // Not from the constructor (the stack has no view yet): the page's art is read when it shows.
            if (GetParent() != null && IsShown) Host.ArtChanged(this);
        }

        /// <summary>The hint and „Quellen“ (and „Ausschalten“) centred under the chosen console.</summary>
        void PlaceButtons()
        {
            int n = all.Count;
            bool solo = n == 1;
            float w = Px(solo ? SoloW : ConW), h = Px(solo ? SoloH : ConH);
            float cx = n == 2 ? Px(chosen == 0 ? 190f : 970f) + w / 2 : Ui.W / 2f;
            float top = Px(StageY) + h;
            hint.Place(cx, top + Px(107f), w);
            float bh = Px(ButtonH), gap = Px(16f);
            float total = sources.ShapeW + (off.Visibility ? off.ShapeW + gap : 0f);
            float x = cx - total / 2;
            if (off.Visibility) { layer.Move(off, x, top + Px(131f)); x += off.ShapeW + gap; }
            layer.Move(sources, x, top + Px(131f));
        }

        /// <summary>„Zuletzt gespielt · &lt;Konsole&gt;“ and its games (what runs now first), or why there are none.</summary>
        void BindGames()
        {
            var c = Chosen();
            if (c == null) return;
            var list = (c.Playing != null ? new[] { c.Playing } : new PlayedTitle[0]).Concat(c.Recent).GroupBy(g => g.Id).Select(g => g.First()).ToList();
            bool same = list.Select(g => g.Id).SequenceEqual(games.Select(g => g.Id));
            games = list;
            playing = c.Playing != null;
            if (list.Count > 0)
            {
                rowLabel.Set(T("start.card.play.last_played", c.Name));
                if (!row.Visibility) row.Show();
                row.SetCount(list.Count, keepFocus: same);
                row.Rebind();
                return;
            }
            if (row.Visibility)
            {
                if (Act.Focused?.View is View f && IsUnder(f, row)) RequestFocus(sources);
                row.Hide();
            }
            row.SetCount(0, keepFocus: false);
            var acc = GamesRepo.Account(c);
            rowLabel.Set(acc == null ? T("play.no_list_text", c.Short)
                : !acc.Ready ? T("play.no_account_text", c.Short)
                : c.Error ?? T("play.no_games_text", c.Short));
        }

        /// <summary>No console set up: that there is none, what to do, „Quellen einrichten“ and „Spielen ausblenden“.</summary>
        void ShowNone()
        {
            spotsKey = null;
            foreach (var s in spots) { track.Remove(s); Ui.DisposeTree(s); }
            spots.Clear();
            layer.Window.Hide();
            status.Bind(T("play.none.title"), T("status.no_service"), T("play.none"), T("play.none.set_up"),
                () => Navi.Pages.HomePages.OpenSettings(Act, "sources"), T("play.none.hide"), () => Navi.Pages.HomePages.OpenSettings(Act, "general"));
            status.Show();
            if (IsShown && Unchosen()) RequestFocus(status.Primary);
        }
    }

    /// <summary>
    /// One console standing free (the mockup's `.con`): its staged picture (the shape the focus search sees; Klar's
    /// `sources/&lt;id&gt;_shot.png`, else its card art rounded in the middle), a soft floor of light under it, its name and its
    /// state („● Bereit · HDMI 3“, in the accent while it is on) below. Lit or dimmed by the page; its focus draws nothing
    /// (the light is the focus). Every part is made once; a bind sets two texts.
    /// </summary>
    sealed class ConsoleSpot : FocusItem, IHasPictures
    {
        readonly bool solo;
        readonly ImageView floor, dot;
        ImageView shot;
        RoundImage card;
        readonly BaselineText name, state;
        ImageCache.Request request;
        string url;
        bool cardArt, lit = true, on;
        float stateW;

        public ConsoleSpot(Theme th, bool solo) : base(th, bare: true)
        {
            this.solo = solo;
            FairyX = 0.82f;
            FairyY = 0.12f;
            FairyScale = 0.6f;
            floor = AddOver(Basics.Placed(new ImageView()));
            name = AddOver(new BaselineText(th.Px(34f), th.Ink, 500, HorizontalAlignment.Center));
            dot = AddOver(Basics.Picture("design_dot_22.png", 22, 22));
            state = AddOver(new BaselineText(th.Px(22f), th.Muted, 400));
            // The floor's soft light: an ellipse painted once per ink off the UI thread.
            uint ink = th.Ink & 0xFFFFFF;
            Shapes.Get(() => Shapes.Painted($"design_floor_{ink:x6}", 500, 90, 0f, (u, v) => Floor(ink, u, v)), f => { if (floor.HasBody()) floor.ResourceUrl = f; });
        }

        /// <summary>The radial light (CSS radial-gradient(closest-side, ink 24 % → 0)) at ([u], [v]) of its ellipse.</summary>
        static uint Floor(uint ink, float u, float v)
        {
            float dx = (u - 0.5f) * 2f, dy = (v - 0.5f) * 2f;
            float t = (float)Math.Sqrt(dx * dx + dy * dy);
            float a = Math.Max(0f, 1f - t) * 0.24f;
            return (uint)(a * 255f + 0.5f) << 24 | ink;
        }

        /// <summary>The view that shows the console's picture (the warm-up waits for it), or null without one.</summary>
        public ImageView Picture => cardArt ? (ImageView)card : shot;

        public void Bind(Console c)
        {
            Name = c.Name;
            name.Set(c.Name);
            var line = Navi.Pages.PlayPages.StateLine(c);
            bool active = Navi.Pages.PlayPages.Active(c);
            if (state.Set(line) || active != on)
            {
                on = active;
                stateW = Basics.Measure(line, Th.Px(22f), 400);
                Recolor();
                PlaceState();
            }
            var shotUrl = GamesRepo.ShotUrl(c.Id);
            var next = shotUrl ?? GamesRepo.ArtUrl(c.Id);
            if (next == url) return;
            url = next;
            cardArt = shotUrl == null;
            if (cardArt && card == null)
            {
                card = AddUnder(Basics.Placed(new RoundImage()));
                PlacePicture();
            }
            if (!cardArt && shot == null)
            {
                shot = AddUnder(Basics.Placed(new ImageView()));
                PlacePicture();
            }
            LoadPicture();
        }

        /// <summary>Loads the picture at its size (built ahead; again after its pictures were dropped).</summary>
        public void LoadPicture()
        {
            request?.Cancel();
            request = null;
            if (url == null || BoxW <= 0) return;
            var (w, h) = cardArt ? ((int)(BoxW * CardW), (int)(BoxH * CardH)) : ((int)BoxW, (int)BoxH);
            bool art = cardArt;
            request = ImageCache.Load(url, w, h, false, f =>
            {
                request = null;
                if (f == null || !HasBody()) return;
                if (art) card?.Set(f); else if (shot != null) shot.ResourceUrl = f;
            });
        }

        public void DropPictures()
        {
            request?.Cancel();
            request = null;
            card?.Set(null);
            if (shot != null) shot.ResourceUrl = "";
        }

        /// <summary>A card art's part of the box (Klar's stage: 560 × 301 of 1020 × 680, centred a little high).</summary>
        const float CardW = 560f / 1020f, CardH = 301f / 680f;

        /// <summary>In full light with its floor ([on]), or dimmed; through [a] when given (the page's one animation), else at once.</summary>
        public void Lit(bool onLight, Animation a)
        {
            if (onLight == lit && a == null) { ApplyLight(); return; }
            lit = onLight;
            float pic = onLight ? 1f : 0.38f, fl = onLight ? 1f : 0f;
            var p = Picture;
            if (a != null)
            {
                if (p != null) a.AnimateTo(p, "Opacity", pic);
                a.AnimateTo(floor, "Opacity", fl);
            }
            else ApplyLight();
            Recolor();
        }

        void ApplyLight()
        {
            float pic = lit ? 1f : 0.38f;
            if (Picture is View p) p.Opacity = pic;
            floor.Opacity = lit ? 1f : 0f;
        }

        void Recolor()
        {
            name.Color = lit ? Th.Ink : Th.Muted;
            uint s = on ? Th.On : Th.Muted;
            state.Color = s;
            Basics.Tint(dot, s);
        }

        protected override void Sized()
        {
            // The floor (the mockup's `.floor`: 130 in from each side of 760, from 440 down, 90 high; alone 140 and 452).
            float fx = BoxW * (solo ? 140f / SoloW : 130f / 760f), fy = BoxH * (solo ? 452f / 520f : 440f / 507f);
            Basics.Frame(floor, BoxX + fx, BoxY + fy, BoxW - 2 * fx, Th.Px(90f));
            name.Place(BoxX + BoxW / 2, BoxY + BoxH + Th.Px(36f), BoxW);
            PlaceState();
            PlacePicture();
            ApplyLight();
            if (request == null && url != null) LoadPicture();
        }

        const float SoloW = 780f;

        void PlacePicture()
        {
            if (BoxW <= 0) return;
            if (shot != null) Basics.Frame(shot, BoxX, BoxY, BoxW, BoxH);
            if (card != null)
            {
                float w = BoxW * CardW, h = BoxH * CardH;
                Basics.Frame(card, BoxX + (BoxW - w) / 2, BoxY + BoxH * (160f / 680f), w, h);
                card.Shape((int)w, (int)h, Th.PanelRadius, Th.PlaceholderTop, Th.PlaceholderBottom);
            }
        }

        /// <summary>„● Bereit · HDMI 3“ centred under the name (the dot 9 px, 10 before the text).</summary>
        void PlaceState()
        {
            if (BoxW <= 0) return;
            float d = Th.Px(9f), gap = Th.Px(10f), total = d + gap + stateW;
            float x = BoxX + (BoxW - total) / 2, base_ = BoxY + BoxH + Th.Px(72f);
            Basics.Frame(dot, x, base_ - Th.Px(22f) * 0.36f - d / 2, d, d);
            state.Place(x + d + gap, base_, stateW + Th.Px(4f));
        }

        /// <summary>The light is the focus: nothing more is drawn.</summary>
        protected override void OnFocus(bool focused) { }
    }
}
