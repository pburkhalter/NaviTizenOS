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
using Console = Navi.Core.Content.Console;

namespace Navi.Pages
{
    /// <summary>
    /// Spielen in the design (Android's ui/pages/Play.kt; docs/design.md; the owner's renderings 16/17 of
    /// 2026-11-25 for the consoles, design views 29 Quellen, 15/45/46 details, 09/39/40/75/76 HDMI): the consoles in the
    /// scene with their games, source cards in each console's colour, details, and the HDMI view while the TV switches to
    /// the console. Data only through <see cref="GamesRepo"/>; "Zuletzt gespielt" is information, OK on a console (or its
    /// game) puts the console on the TV.
    /// </summary>
    sealed class PlayScreen : StackScreen
    {
        readonly ConsolesPage consoles;

        public PlayScreen(IPageHost host, Theme th) : base(host, th)
        {
            consoles = new ConsolesPage(this);
            Begin(consoles);
            Likely(() => new HdmiPage(this), near: true);
            Likely(() => new ConsoleDetailsPage(this), near: false);
        }

        public override string Key => "play";

        public override void Prepare() => consoles.Load();

        public override void WarmPictures(System.Action done) => consoles.Warm(done);

        public override void OnShow()
        {
            base.OnShow();
            consoles.Load();
        }

        public override void ShowSection(string section) => PopToFirst();
    }

    /// <summary>Android's top-level functions of Play.kt: the consoles' wording and colours, and starting one.</summary>
    static class PlayPages
    {
        /// <summary>"Bereit", "Verbunden", "Aus" or "Eingang unbekannt".</summary>
        internal static string StateText(Console c)
        {
            switch (c.State)
            {
                case ConsoleState.Ready: return T("play.ready");
                case ConsoleState.Online: return T("play.online");
                case ConsoleState.Off: return T("play.off");
                default: return T("play.unknown");
            }
        }

        /// <summary>"Bereit · HDMI 1" (the input only when it is known).</summary>
        internal static string StateLine(Console c) => string.Join(" · ", new[] { StateText(c), c.Input }.Where(s => s.Length > 0));

        /// <summary>The design's console colours (05, 29) by id; other consoles get their configured colour, darkened.</summary>
        static readonly Dictionary<string, uint> ConsoleColors = new Dictionary<string, uint>
        {
            ["ps5"] = 0xFF152C56, ["switch"] = 0xFF49243E, ["xbox"] = 0xFF174137,
        };

        internal static uint ConsoleColor(Console c)
        {
            if (ConsoleColors.TryGetValue(c.Id, out var known)) return known;
            uint Ch(int s) => (uint)(int)((((uint)c.Color >> s) & 255) * 0.45f) << s;
            return 0xFF000000 | Ch(16) | Ch(8) | Ch(0);
        }

        /// <summary>Ready or online: the console's dot is green.</summary>
        internal static bool Active(Console c) => c.State == ConsoleState.Ready || c.State == ConsoleState.Online;

        /// <summary>"Spielt gerade: …", "Zuletzt gespielt: Astro Bot · Horizon", or "".</summary>
        internal static string PlayedLine(Console c)
        {
            if (c.Playing != null) return T("play.playing", c.Playing.Name);
            if (c.Recent.Count > 0) return T("play.last", string.Join(" · ", c.Recent.Take(2).Select(t => t.Name)));
            return "";
        }

        /// <summary>„Gestern · 42 Std.“, „Läuft gerade · 3 Std.“: when it was played (or that it runs now) and how long in all.</summary>
        internal static string PlayedMeta(PlayedTitle g, bool playing)
        {
            string start = playing ? T("play.playing_now") : g.LastPlayed is long at ? Capitalized(TimeText.Ago(at)) : null;
            string time = g.PlayMinutes is long m && m > 0 ? (m >= 60 ? T("play.hours", m / 60) : T("play.minutes", m)) : null;
            return string.Join(" · ", new[] { start, time }.Where(s => s != null));
        }

        static string Capitalized(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>How often and how far apart the picture is asked after switching (a console takes a moment to send one).</summary>
        const int SignalTries = 3;
        const int SignalMs = 1500;

        /// <summary>
        /// Starts [c]: the HDMI view while the TV switches (39); no signal or no input known: 40 with what to do. Answers that
        /// come late act only while this start's view still shows (the page on top, its screen current): Back, another
        /// page or another console's start make them stale.
        ///
        /// Tizen: switching the TV to a console's input sends Navi behind it, and the HDMI view leaves with the pause (a
        /// view of a moment): the start then went through, and Navi goes back to Start for when the person returns, as
        /// Android's leftForSource does (<see cref="Behind"/>).
        /// </summary>
        internal static void StartConsole(IStackHost host, Console c)
        {
            var p = host.Page(() => new HdmiPage(host));
            int token = p.Connecting(c);
            host.Push(p);
            GamesRepo.Start(c, err =>
            {
                if (!p.Showing(token)) { if (err == null) Behind(host, p, token); return; }
                if (err == null) CheckSignal(host, p, token, c, SignalTries);
                else p.NoSignal(c, err.Length > 0 ? err : T("play.check_console"));
            });
        }

        /// <summary>
        /// The TV switched to [c]: where the source plugin can tell, asks a few times whether the console delivers a
        /// picture (only while the view shows). A picture or no way to tell: quietly back to Start for when the person
        /// returns (Android does the same; the TV shows the console), Navi steps aside. None after <see cref="SignalTries"/>: the view
        /// says what to check (Android first puts the TV back on the box; on Tizen Navi is the TV's own app, in front while
        /// it shows the view).
        /// </summary>
        static void CheckSignal(IStackHost host, HdmiPage p, int token, Console c, int tries)
        {
            GamesRepo.Signal(c, signal =>
            {
                if (!p.Showing(token)) { Behind(host, p, token); return; }
                if (signal == false && tries > 1)
                    p.After(SignalMs, () => { if (p.Showing(token)) CheckSignal(host, p, token, c, tries - 1); else Behind(host, p, token); });
                else if (signal == false) p.NoSignal(c, T("play.check_console"));
                else UserActions.LeftForSource(host.Main);
            });
        }

        /// <summary>
        /// Tizen: start [token] went through while Navi is behind the console's picture (its screen still current, nothing
        /// newer started): Navi waits on Start as after a start it saw through (<see cref="UserActions.LeftForSource"/>).
        /// </summary>
        static void Behind(IStackHost host, HdmiPage p, int token)
        {
            if (p.Token == token && !host.Main.IsVisible && host.Main.Current == host as Screen) UserActions.LeftForSource(host.Main);
        }

        internal static void OpenDetails(IStackHost host, Console c, IReadOnlyList<Console> all)
        {
            var p = host.Page(() => new ConsoleDetailsPage(host));
            p.Bind(c, all);
            host.Push(p);
        }

        /// <summary>Shows or hides [v] (Android's visibility VISIBLE / INVISIBLE).</summary>
        internal static void Shown(View v, bool on)
        {
            if (on) v.Show(); else v.Hide();
        }
    }

    /// <summary>
    /// The consoles (owner 2026-11-25, renderings 16-a1 and 17-a2b, variant A): the shown console's name, state and what
    /// runs on it next to its product picture (<see cref="ConsoleStage"/>), one row of console pills under it — Left/Right
    /// switch the shown console at once, OK starts it, Down goes to its games — and „Zuletzt gespielt auf …“ with the
    /// console's games as cards (OK starts the console too: a game cannot be started from here). Without games a calm panel
    /// says why (no account yet: „Am Handy anmelden“). Every set-up console has its pill, no filter (owner 2026-11-27).
    ///
    /// Tizen (Spielen per console prebuilt and swapped, CLAUDE.md; S3's budget of two label layouts in a key's frame):
    /// each console has a <see cref="Sheet"/> of its own (name, state, what runs, the row's title, its games or the
    /// panel's texts), made one per calm step and bound from data frames; moving to another pill only swaps sheets, stage
    /// pictures and the pills' weights by visibility. A TV without consoles (the bedroom Frame) shows the design's empty
    /// state (19, Android's): „Noch keine Konsole“, what to do, „Quellen einrichten“ and „Spielen ausblenden“.
    /// </summary>
    sealed class ConsolesPage : StackPage
    {
        static readonly IReadOnlyList<Console> NoConsoles = new Console[0];
        readonly BackButton backItem;
        // The stage first: its haze and picture lie under everything else.
        readonly ConsoleStage stage;
        // The renderings' geometry, 40 px lower (owner: the block sat close under the title, far above the games): the pad
        // (124 px) at y 310 with a 2 px line at x 268, the name (hero, bold) at 370, the state at 416, a third line at 454,
        // the pills (64 px, 16 apart) at 492; „Zuletzt gespielt auf …“ at 664, the games (four across, 16:9) at 694.
        readonly Glyph glyph;
        /// <summary>The 2 px line beside the pad: it hides with the glyph (Android f6a4576).</summary>
        readonly PanelSurface line;
        /// <summary>No console set up (19): the state, what to do, „Quellen einrichten“ and „Spielen ausblenden“.</summary>
        readonly StatusBlock status;
        readonly List<ConsolePill> pills = new List<ConsolePill>();
        string pillsKey;
        readonly float cardW, cardH;
        readonly PanelSurface panel;
        readonly Glyph panelGlyph;
        readonly TextButton signIn;
        readonly Dictionary<string, Sheet> sheets = new Dictionary<string, Sheet>();
        bool sheetsQueued;
        IReadOnlyList<Console> all = NoConsoles;
        Console shown;

        public ConsolesPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            stage = Put(new ConsoleStage(Th), Px(ConsoleStage.X), Px(ConsoleStage.Y), Px(ConsoleStage.W), Px(ConsoleStage.H));
            Heading(T("play.title"), T("play.subtitle"));
            glyph = Put(new Glyph(Th, "console_pad"), M, Px(310f), Px(124f), Px(124f));
            line = Put(new PanelSurface(Th.Ink & 0xFFFFFF | 0x40000000u, 0f), Px(268f), Px(304f), Px(2f), Px(136f));
            cardW = (ContentW - 3 * Th.CardGap) / 4;
            cardH = cardW * 9 / 16;
            // Under the sheets' panel texts.
            panel = Put(new PanelSurface(Th.Calm, Th.CardRadius), M, Px(694f), ContentW, cardH);
            panelGlyph = Put(new Glyph(Th, "console_pad"), M + Px(44f), Px(752f), Px(56f), Px(56f));
            signIn = new TextButton(Th, T("play.sign_in"), primary: false);
            Item(signIn, M + Px(132f), Px(836f), signIn.WidthFor(), Th.ButtonHeight);
            signIn.Ok = () => { var route = SheetOf(shown)?.SignInRoute; if (route != null) Act.Open(route); };
            signIn.Keys = k => k == "Up" && UpToPill();
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
            // The consoles as they stand (config, last game data; no network), so the first focus finds its pill; built
            // ahead in a step of their own (their pills, sheet and stage; Basics.Ahead), at the latest when the page shows.
            Basics.Ahead(() => { if (ReferenceEquals(all, NoConsoles)) Bind(GamesRepo.Current()); });
        }

        public override string Art => Th.Pages.TryGetValue("play", out var a) ? a : null;

        /// <summary>The shown console's pill; without any „Quellen einrichten“; before the consoles came "‹ Zurück".</summary>
        public override IFocusItem DefaultFocus() => (IFocusItem)ShownPill() ?? NoneAction() ?? backItem;

        IFocusItem NoneAction() => status.Visibility ? status.Primary : null;

        /// <summary>Down from the header's tools, and Back from the games (<see cref="StackPage.Chooser"/>): the shown console's pill.</summary>
        public override IFocusItem HeaderDown() => ShownPill();

        ConsolePill ShownPill() => shown == null ? null : pills.FirstOrDefault(p => p.Console?.Id == shown.Id);

        /// <summary>
        /// Down from a pill goes to the shown console's games (the current card, or „Am Handy anmelden“), never to whatever
        /// card lies under that pill; with neither it stays.
        /// </summary>
        bool DownFromPill()
        {
            var row = SheetOf(shown)?.Row;
            if (row != null && row.Visibility && row.Count > 0 && row.FocusCurrent()) return true;
            if (signIn.Visibility) RequestFocus(signIn);
            return true;
        }

        /// <summary>Up from the games (or „Am Handy anmelden“) goes back to the shown console's pill.</summary>
        bool UpToPill()
        {
            RequestFocus(ShownPill());
            return true;
        }

        /// <summary>The stage's picture comes back with the cards' (<see cref="StackPage.ReloadPictures"/>).</summary>
        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            if (shown != null) stage.Show(shown);
        }

        public void Load() => GamesRepo.Consoles(list => { if (HasBody()) Bind(list); });

        /// <summary>Built ahead, after <see cref="Load"/>: the stage loads every console's picture (<see cref="ConsoleStage.Warm"/>).</summary>
        public void Warm(System.Action done) => stage.Warm(all, done);

        void Bind(IReadOnlyList<Console> list)
        {
            all = list;
            LayPills();
            // Fresh data for the sheets made so far (a data frame, not a key's); those of consoles that went, go.
            foreach (var id in sheets.Keys.Where(id => list.All(c => c.Id != id)).ToList())
            {
                var gone = sheets[id];
                sheets.Remove(id);
                Remove(gone);
                Ui.DisposeTree(gone);
            }
            foreach (var c in list) if (sheets.TryGetValue(c.Id, out var s)) s.Bind(c);
            var sel = list.FirstOrDefault(c => c.Id == shown?.Id) ?? list.FirstOrDefault();
            if (sel != null) Show(sel); else ShowNone();
            // The view came up before its consoles (the focus on a stand-in, "Zurück" or nowhere): the pill takes it.
            if (IsShown && Unchosen()) RequestFocus((IFocusItem)ShownPill() ?? NoneAction());
            QueueSheets();
        }

        /// <summary>One pill per console from the margin, 16 px apart, each as wide as its bold name; made only when the consoles changed.</summary>
        void LayPills()
        {
            var key = string.Join("\n", all.Select(c => c.Id + "\t" + c.Name));
            if (key == pillsKey)
            {
                for (int i = 0; i < pills.Count; i++) pills[i].Console = all[i];
                return;
            }
            pillsKey = key;
            foreach (var p in pills) { Remove(p); Ui.DisposeTree(p); }
            pills.Clear();
            float x = M;
            foreach (var c in all)
            {
                var p = new ConsolePill(Th) { Console = c };
                Item(p, x, Px(492f), p.WidthFor(), Px(64f));
                x += p.ShapeW + Px(16f);
                p.Ok = () => { if (p.Console != null) PlayPages.StartConsole(Host, p.Console); };
                p.FocusChanged += (item, has) => { if (has && p.Console != null) FocusConsole(p.Console); };
                p.Keys = k => k == "Down" && DownFromPill();
                pills.Add(p);
            }
        }

        /// <summary>A pill took the focus: its console shows at once (its games from the start when it already showed).</summary>
        void FocusConsole(Console c)
        {
            if (c.Id != shown?.Id) Show(c);
            else if (SheetOf(c)?.Row is RecyclingRow<GameCard> row && row.FocusIndex != 0) row.ToStart();
        }

        /// <summary>[c] in the stage, its sheet (texts and games) and its pill chosen.</summary>
        void Show(Console c)
        {
            bool same = c.Id == shown?.Id;
            shown = c;
            glyph.Show();
            line.Show();
            status.Hide();
            var sheet = SheetOf(c, make: true);
            sheet.Finish();
            sheet.Bind(c);
            // Another console: its games from the start (Android binds its row anew).
            if (!same && sheet.Row != null && sheet.Row.FocusIndex != 0) sheet.Row.SetCount(sheet.Games.Count, keepFocus: false);
            foreach (var s in sheets.Values) PlayPages.Shown(s, s == sheet);
            stage.Show(c);
            foreach (var p in pills) p.Chosen = p.Console?.Id == c.Id;
            ShowGames(sheet);
        }

        /// <summary>
        /// No console set up (the design's empty state, 19; Android's): that there is none, what to do, „Quellen
        /// einrichten“ (Einstellungen → Quellen) and „Spielen ausblenden“ (Einstellungen → Allgemein → Bereiche).
        /// </summary>
        void ShowNone()
        {
            shown = null;
            glyph.Hide();
            line.Hide();
            status.Bind(T("play.none.title"), T("status.no_service"), T("play.none"), T("play.none.set_up"), () => HomePages.OpenSettings(Act, "sources"),
                T("play.none.hide"), () => HomePages.OpenSettings(Act, "general"));
            status.Show();
            stage.Clear();
            foreach (var s in sheets.Values) s.Hide();
            foreach (var p in pills) p.Chosen = false;
            ShowGames(null);
        }

        /// <summary>The games' row, or the panel in its place (with „Am Handy anmelden“ where an account waits); nothing without a console.</summary>
        void ShowGames(Sheet s)
        {
            bool games = s != null && s.Games.Count > 0, calm = s != null && !games;
            if (s?.Row != null) PlayPages.Shown(s.Row, games);
            PlayPages.Shown(panel, calm);
            PlayPages.Shown(panelGlyph, calm);
            if (s != null) { PlayPages.Shown(s.PanelTitle, calm); PlayPages.Shown(s.PanelText, calm); }
            bool sign = calm && s.SignInRoute != null;
            if (!sign && signIn.Focused) RequestFocus(ShownPill());
            PlayPages.Shown(signIn, sign);
        }

        /// <summary>
        /// [c]'s sheet; [make]: made now when it was not made ahead yet (in a key's frame its views then come with the key);
        /// [growing]: its games' row comes in later calm steps (<see cref="Sheet.GrowStep"/>).
        /// </summary>
        Sheet SheetOf(Console c, bool make = false, bool growing = false)
        {
            if (c == null) return null;
            if (sheets.TryGetValue(c.Id, out var s) || !make) return s;
            s = new Sheet(this) { Growing = growing };
            s.Hide();
            Add(s);
            sheets[c.Id] = s;
            s.Bind(c);
            return s;
        }

        /// <summary>The sheet made last in calm steps whose games' row still grows.</summary>
        Sheet growingSheet;

        /// <summary>
        /// The consoles' sheets not made yet, in calm steps (<see cref="Ui.Later"/>): a sheet's texts in one, then its games'
        /// row with its pool waiting, one card a step, its games bound on the row's own ticker (a whole sheet with its
        /// cards was 23 views in one step); the shown one Show made.
        /// </summary>
        void QueueSheets()
        {
            if (sheetsQueued || all.All(c => sheets.ContainsKey(c.Id))) return;
            sheetsQueued = true;
            Ui.Later(() =>
            {
                if (!HasBody()) { sheetsQueued = false; return false; }
                if (growingSheet != null && growingSheet.HasBody() && growingSheet.GrowStep()) return true;
                growingSheet = null;
                var next = all.FirstOrDefault(c => !sheets.ContainsKey(c.Id));
                if (next == null) { sheetsQueued = false; return false; }
                growingSheet = SheetOf(next, make: true, growing: true);
                return true;
            });
        }

        /// <summary>
        /// One console's texts and games (Tizen, see the page): its name (hero, bold), the state line, what runs on it (or
        /// its hint while its input is unknown), „Zuletzt gespielt auf …“, the games' row (made with the first games) and
        /// the calm panel's title and text (why there are none). Bound from data frames; the page swaps sheets.
        /// </summary>
        sealed class Sheet : FixedLayer
        {
            static readonly IReadOnlyList<PlayedTitle> NoGames = new PlayedTitle[0];
            readonly ConsolesPage page;
            readonly Theme th;
            public readonly BaselineText ConsoleName, Extra, RowTitle, PanelTitle, PanelText;
            public readonly StateLine StateRow;
            public RecyclingRow<GameCard> Row;
            /// <summary>The console's games: what runs now first, then the recently played.</summary>
            public IReadOnlyList<PlayedTitle> Games = NoGames;
            /// <summary>Where „Am Handy anmelden“ leads (the console's game account), or null.</summary>
            public string SignInRoute;
            bool playing;
            string gamesKey = "";
            /// <summary>Made in calm steps: its games' row comes from <see cref="GrowStep"/> (or <see cref="Finish"/>).</summary>
            public bool Growing;
            List<IGrowable> rowPools;

            public Sheet(ConsolesPage page)
            {
                this.page = page;
                th = page.Th;
                float m = th.Margin, contentW = page.ContentW;
                ConsoleName = Text(th.Hero, th.Ink, 700, th.Px(300f), th.Px(370f), th.Px(ConsoleStage.X - 320f));
                StateRow = new StateLine(th);
                Put(StateRow, th.Px(302f), th.Px(416f) - StateRow.Ascent, th.Px(700f), StateRow.BoxHeight);
                Extra = Text(th.Body, th.Muted, 400, th.Px(302f), th.Px(454f), contentW - th.Px(190f));
                RowTitle = Text(th.Section, th.Ink, 700, m, th.Px(664f), contentW);
                PanelTitle = Text(th.Section, th.Ink, 700, m + th.Px(132f), th.Px(772f), contentW - th.Px(176f));
                PanelText = Text(th.Body, th.Muted, 400, m + th.Px(132f), th.Px(812f), contentW - th.Px(176f));
            }

            /// <summary>The games' row, made with the first games (a console without any makes none).</summary>
            RecyclingRow<GameCard> MakeRow()
            {
                int pad = Basics.RimPad(th);
                float cellH = page.cardH + th.Px(GameCard.Caption);
                var row = new RecyclingRow<GameCard>(page.cardW, cellH, th.CardGap, () =>
                {
                    var c = new GameCard(th, page.cardH);
                    c.Ok = () => { if (page.shown != null) PlayPages.StartConsole(page.Host, page.shown); };
                    c.Keys = k => k == "Up" && page.UpToPill();
                    return c;
                }, (c, i) => c.Bind(i < Games.Count ? Games[i] : null, i == 0 && playing));
                return Put(row, th.Margin - pad, th.Px(694f) - pad, page.ContentW + 2 * pad, cellH + 2 * pad);
            }

            /// <summary>
            /// One calm step of a sheet made ahead: its games' row with the pool waiting (<see cref="Basics.BuildingAhead"/>),
            /// then one card a step; false when the row is complete (its games then bind on the row's own ticker).
            /// </summary>
            public bool GrowStep()
            {
                if (!Growing) return false;
                if (Games.Count == 0) { Growing = false; return false; }
                if (Row == null) { Row = Basics.BuildingAhead(MakeRow, out rowPools); return true; }
                if (rowPools != null) foreach (var p in rowPools) if (p.Grow()) return true;
                Finish();
                return false;
            }

            /// <summary>The games' row complete and bound now (the sheet shows before its calm steps finished).</summary>
            public void Finish()
            {
                if (!Growing) return;
                Growing = false;
                rowPools = null;
                if (Games.Count == 0) return;
                if (Row == null) Row = MakeRow();
                Row.SetCount(Games.Count, keepFocus: true);
                Row.Rebind();
            }

            /// <summary>[c]'s texts and games; labels and cards change only where the data did.</summary>
            public void Bind(Console c)
            {
                ConsoleName.Set(c.Name);
                StateRow.Bind(PlayPages.StateLine(c), PlayPages.Active(c));
                Extra.Set(c.Playing != null ? T("play.playing", c.Playing.Name) : c.State == ConsoleState.Unknown ? c.Hint : "");
                RowTitle.Set(T("play.recent_on", c.Name));
                var list = (c.Playing != null ? new[] { c.Playing } : new PlayedTitle[0]).Concat(c.Recent).ToList();
                var key = (c.Playing != null ? "1" : "0") + string.Concat(list.Select(g => "\n" + g.Id + "\t" + g.Name + "\t" + g.ImageUrl + "\t" + g.LastPlayed + "\t" + g.PlayMinutes));
                if (key != gamesKey)
                {
                    bool sameIds = list.Select(g => g.Id).SequenceEqual(Games.Select(g => g.Id));
                    gamesKey = key;
                    Games = list;
                    playing = c.Playing != null;
                    if (list.Count > 0 && Row == null && !Growing) Row = MakeRow();
                    // Growing: its row binds the games when its calm steps finish.
                    if (Row != null && !Growing)
                    {
                        if (!sameIds) Row.SetCount(list.Count, keepFocus: true);
                        Row.Rebind();
                    }
                }
                if (list.Count > 0) { SignInRoute = null; return; }
                // No games: why, and the way to them where there is one.
                var acc = GamesRepo.Account(c);
                if (acc == null) { PanelTitle.Set(T("play.no_list")); PanelText.Set(T("play.no_list_text", c.Short)); }
                else if (!acc.Ready) { PanelTitle.Set(T("play.no_account")); PanelText.Set(T("play.no_account_text", c.Short)); }
                else if (c.Error != null) { PanelTitle.Set(T("play.games_error")); PanelText.Set(c.Error); }
                else { PanelTitle.Set(T("play.no_games")); PanelText.Set(T("play.no_games_text", c.Short)); }
                SignInRoute = acc != null && !acc.Ready && acc.SetupRoute.Length > 0 ? acc.SetupRoute : null;
            }
        }
    }
}
