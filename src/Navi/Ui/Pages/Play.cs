using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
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
            backItem = Back();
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
            // The consoles as they stand (config, last game data; no network), so the first focus finds its pill.
            Bind(GamesRepo.Current());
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

    /// <summary>
    /// The shown console in the scene (renderings 16-a1, 17-a2b): a soft haze of light behind it (radial gradients; the
    /// Switch's with a blue and a red tint like its controllers) and its product picture (`sources/&lt;id&gt;_shot.png`: the
    /// device with its floor shadow and reflection, made by Android's tools/consoleshot for exactly this stage, copied by
    /// tools/design_sync.py). A console without one shows its card art in the haze. Not focusable.
    ///
    /// Tizen (API 5 has no canvas): each haze is a picture of the stage's size, painted once with Android's gradients into
    /// the cache folder off the UI thread (<see cref="Shapes.Painted"/>, half size); every console's picture is a view of
    /// its own, loaded when the page is built ahead (<see cref="Warm"/>), so moving to a console only shows it (Android
    /// draws the warmed bitmaps once and keeps them in its image cache); <see cref="DropPictures"/> lets them go.
    /// </summary>
    sealed class ConsoleStage : View, IHasPictures, ISized
    {
        /// <summary>The stage on the canvas (design px): tools/consoleshot/stage.swift crops the pictures to exactly this.</summary>
        public const float X = 900f, Y = 90f, W = 1020f, H = 680f;
        /// <summary>A console's card art without a staged picture: 560 × 301 centred on the haze.</summary>
        const float CardX = 1100f, CardY = 250f, CardW = 560f, CardH = 301f;

        /// <summary>One radial haze: its centre and radii on the canvas (design px) and its stops.</summary>
        sealed class Haze
        {
            public readonly float Cx, Cy, Rx, Ry;
            public readonly uint[] Colors;
            public readonly float[] Stops;
            public Haze(float cx, float cy, float rx, float ry, uint[] colors, float[] stops) { Cx = cx; Cy = cy; Rx = rx; Ry = ry; Colors = colors; Stops = stops; }
        }

        // The renderings' CSS gradients (#rrggbbaa → 0xAARRGGBB), bottom layer first.
        static readonly Haze[] HazeCool =
        {
            new Haze(1380f, 400f, 560f, 380f, new[] { 0xE6FFFFFFu, 0xB3E9EEFFu, 0x40C9D4FFu, 0x00FFFFFFu }, new[] { 0f, 0.32f, 0.58f, 0.78f }),
        };
        static readonly Haze[] HazeSwitch =
        {
            new Haze(1720f, 430f, 280f, 240f, new[] { 0x33FF9AA3u, 0x00FF9AA3u }, new[] { 0f, 0.7f }),
            new Haze(1150f, 450f, 280f, 240f, new[] { 0x338FD3FFu, 0x008FD3FFu }, new[] { 0f, 0.7f }),
            new Haze(1430f, 440f, 640f, 400f, new[] { 0xE0FFFFFFu, 0xA6EEF0FFu, 0x40D9DCF0u, 0x00FFFFFFu }, new[] { 0f, 0.34f, 0.6f, 0.8f }),
        };

        /// <summary>A console's picture: its view (the staged shot at the stage's size, or the card art rounded) while it loads and after.</summary>
        sealed class Picture
        {
            public ImageView View;
            public ImageCache.Request Request;
        }

        readonly Theme th;
        /// <summary>The two hazes (made at first use: the cool one, the Switch's tinted one).</summary>
        readonly ImageView[] hazes = new ImageView[2];
        readonly Dictionary<string, Picture> pictures = new Dictionary<string, Picture>();
        string id;
        int haze = -1;

        public ConsoleStage(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
        }

        public void SetSize(int w, int h) => Size2D = new Size2D(w, h);

        public void Show(Console c)
        {
            if (c.Id == id) return;
            id = c.Id;
            ShowHaze(c.Id == "switch" ? 1 : 0);
            foreach (var kv in pictures) if (kv.Key != c.Id) kv.Value.View.Hide();
            PictureOf(c)?.View.Show();
        }

        /// <summary>No console to show.</summary>
        public void Clear()
        {
            id = null;
            ShowHaze(-1);
            foreach (var p in pictures.Values) p.View.Hide();
        }

        /// <summary>Memory: the pictures go (the hazes too); <see cref="Show"/> and <see cref="Warm"/> load them again.</summary>
        public void DropPictures()
        {
            id = null;
            haze = -1;
            foreach (var p in pictures.Values) { p.Request?.Cancel(); Remove(p.View); Ui.DisposeTree(p.View); }
            pictures.Clear();
            for (int i = 0; i < hazes.Length; i++)
            {
                if (hazes[i] == null) continue;
                Remove(hazes[i]);
                Ui.DisposeTree(hazes[i]);
                hazes[i] = null;
            }
        }

        /// <summary>
        /// Built ahead: every console's picture loaded at the stage's size (hidden but for the shown one), so the first move
        /// onto a console finds it decoded, and both hazes painted; [done] when the pictures are there.
        /// </summary>
        public void Warm(IReadOnlyList<Console> consoles, System.Action done)
        {
            for (int k = 0; k < hazes.Length; k++) HazeView(k);
            var views = consoles.Select(PictureOf).Where(p => p != null).Select(p => p.View).Where(v => !v.IsResourceReady()).ToList();
            int left = views.Count;
            if (left == 0) { done(); return; }
            foreach (var v in views)
            {
                EventHandler<ImageView.ResourceReadyEventArgs> ready = null;
                ready = (s, e) =>
                {
                    v.ResourceReady -= ready;
                    if (--left == 0) Ui.Safe("console pictures ready", done);
                };
                v.ResourceReady += ready;
            }
        }

        /// <summary>[c]'s picture (made and loaded at first use, hidden), or null when it has neither a staged shot nor card art.</summary>
        Picture PictureOf(Console c)
        {
            if (pictures.TryGetValue(c.Id, out var known)) return known;
            var shot = GamesRepo.ShotUrl(c.Id);
            var url = shot ?? GamesRepo.ArtUrl(c.Id);
            if (url == null) return null;
            var p = new Picture();
            int w, h;
            if (shot != null)
            {
                w = (int)th.Px(W);
                h = (int)th.Px(H);
                p.View = Basics.Placed(new ImageView());
                p.View.Size2D = new Size2D(w, h);
            }
            else
            {
                w = (int)th.Px(CardW);
                h = (int)th.Px(CardH);
                var card = Basics.Placed(new RoundImage());
                card.Position2D = new Position2D((int)th.Px(CardX - X), (int)th.Px(CardY - Y));
                card.Shape(w, h, th.PanelRadius, th.PlaceholderTop, th.PlaceholderBottom);
                p.View = card;
            }
            p.View.Hide();
            Add(p.View);
            pictures[c.Id] = p;
            var view = p.View;
            p.Request = ImageCache.Load(url, w, h, false, f =>
            {
                p.Request = null;
                if (f == null || !view.HasBody()) return;
                if (view is RoundImage rounded) rounded.Set(f); else view.ResourceUrl = f;
            });
            return p;
        }

        void ShowHaze(int k)
        {
            haze = k;
            for (int i = 0; i < hazes.Length; i++) if (hazes[i] != null) PlayPages.Shown(hazes[i], i == k);
            if (k >= 0) HazeView(k).Show();
        }

        /// <summary>Haze [k]'s view (made at first use, under the pictures, hidden unless it is the shown one); its picture is painted off the UI thread.</summary>
        ImageView HazeView(int k)
        {
            if (hazes[k] != null) return hazes[k];
            var v = hazes[k] = Basics.Placed(new ImageView());
            v.Size2D = new Size2D((int)th.Px(W), (int)th.Px(H));
            PlayPages.Shown(v, k == haze);
            Add(v);
            v.LowerToBottom();
            var layers = k == 1 ? HazeSwitch : HazeCool;
            var name = k == 1 ? "design_haze_switch" : "design_haze_cool";
            Task.Run(() => Shapes.Painted(name, (int)W, (int)H, 0f, (u, t) => HazeAt(layers, X + u * W, Y + t * H)))
                .ContinueWith(painted =>
                {
                    if (painted.IsFaulted) { Diag.Note("play: haze " + painted.Exception?.GetBaseException().Message); return; }
                    Ui.Post(() => { if (v.HasBody()) v.ResourceUrl = painted.Result; });
                });
            return v;
        }

        /// <summary>
        /// The hazes at canvas point ([x], [y]) drawn bottom first (src-over), as Android's stage draws them: each a radial
        /// gradient of radius rx stretched to ry vertically (its local matrix), its colours interpolated unpremultiplied
        /// (Skia's default) and clamped after the last stop. Unpremultiplied ARGB.
        /// </summary>
        static uint HazeAt(Haze[] layers, float x, float y)
        {
            float a = 0f, r = 0f, g = 0f, b = 0f; // premultiplied
            foreach (var h in layers)
            {
                float dx = (x - h.Cx) / h.Rx, dy = (y - h.Cy) / h.Ry;
                uint c = StopColor(h, (float)Math.Sqrt(dx * dx + dy * dy));
                float ca = (c >> 24) / 255f, keep = 1f - ca;
                r = ((c >> 16) & 255) * ca + r * keep;
                g = ((c >> 8) & 255) * ca + g * keep;
                b = (c & 255) * ca + b * keep;
                a = ca + a * keep;
            }
            if (a <= 0f) return 0;
            uint Ch(float v) => (uint)Math.Max(0, Math.Min(255, (int)Math.Round(v / a)));
            return (uint)Math.Round(a * 255) << 24 | Ch(r) << 16 | Ch(g) << 8 | Ch(b);
        }

        static uint StopColor(Haze h, float t)
        {
            var s = h.Stops;
            if (t <= s[0]) return h.Colors[0];
            for (int i = 0; i + 1 < s.Length; i++)
                if (t <= s[i + 1]) return Basics.Mix(h.Colors[i], h.Colors[i + 1], (t - s[i]) / Math.Max(s[i + 1] - s[i], 1e-6f));
            return h.Colors[h.Colors.Length - 1];
        }
    }

    /// <summary>
    /// A glyph of the page (the pad left of the console's name, in the panel), tinted with the ink (Android's Glyph: a
    /// vector drawable at the view's bounds). Tizen: the drawable is res/images/icon_&lt;name&gt;.png, whose viewport fills only
    /// the middle <see cref="IconFill"/> of the picture (tools/assets/specs/icons.py), so the picture is that much larger
    /// than the view and centred on it.
    /// </summary>
    sealed class Glyph : View, ISized
    {
        /// <summary>The share of an icon picture its drawable's viewport fills (icons.py: 86 %, centred).</summary>
        const float IconFill = 0.86f;
        readonly ImageView icon;

        public Glyph(Theme th, string name)
        {
            Ui.TopLeftPlaced(this);
            icon = Basics.Placed(new ImageView(Ui.Res(Ui.Icon(name))));
            Basics.Tint(icon, th.Ink);
            Add(icon);
        }

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            Place(icon, w / 2f, h / 2f, Math.Min(w, h));
        }

        /// <summary>Places icon picture [v] so its drawable fills a [size] px square centred on ([cx], [cy]) (Android's drawIcon).</summary>
        public static void Place(ImageView v, float cx, float cy, float size)
        {
            int s = (int)Math.Round(size / IconFill);
            v.Size2D = new Size2D(s, s);
            v.Position2D = new Position2D((int)Math.Round(cx - s / 2f), (int)Math.Round(cy - s / 2f));
        }
    }

    /// <summary>„● Bereit · HDMI 3“: a 12 px dot (`ready` while ready or online, else `inactive`) 12 px before the text (body_large).</summary>
    sealed class StateLine : View, ISized
    {
        readonly Theme th;
        readonly ImageView dot;
        readonly BaselineText text;
        uint color;

        public StateLine(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            dot = Basics.Picture("design_dot_22.png", (int)th.Px(12f), (int)th.Px(12f));
            Add(dot);
            text = new BaselineText(th.BodyLarge, th.Ink);
            Add(text);
            Bind("", false);
        }

        /// <summary>Distance from the view's top to the baseline, and the view's height.</summary>
        public float Ascent => Fonts.Ascent(th.BodyLarge);
        public int BoxHeight => text.BoxHeight;

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            text.Place(th.Px(24f), Ascent, w - th.Px(24f));
            // The rendering's dot sits 2 px above the baseline (its centre 8 px above it).
            float d = th.Px(12f);
            dot.Position2D = new Position2D((int)Math.Round(th.Px(6f) - d / 2), (int)Math.Round(Ascent - th.Px(8f) - d / 2));
        }

        public void Bind(string s, bool on)
        {
            uint c = on ? th.Ready : th.Inactive;
            if (c != color) { color = c; Basics.Tint(dot, c); }
            s = s ?? "";
            PlayPages.Shown(dot, s.Length > 0);
            text.Set(s);
        }
    }

    /// <summary>
    /// A console of the Spielen row (renderings 16): its glyph (26 px), name (body) and a 12 px state dot, 64 px tall,
    /// `calm`; the shown console's pill `chosen` with its name bold, the focused one the light seam. Its width comes from
    /// <see cref="WidthFor"/> (the bold name, so nothing moves when it is chosen). Tizen: the two weights are two labels
    /// swapped by visibility (no text work for a focus); the dot follows the shown one.
    /// </summary>
    sealed class ConsolePill : FocusItem
    {
        // The rendering's pill: 24 in, the 26 px glyph, 12 to the name, 14 to the dot (12 px), 30 to the end.
        const float PadL = 24f, IconSize = 26f, Gap = 12f, DotGap = 14f, DotSize = 12f, PadR = 30f;
        readonly ImageView fill, icon, dot;
        readonly BaselineText regular, bold;
        Console console;
        bool chosen;
        string iconName, label = "";
        float regularW, boldW, fillRadius = -1f;
        uint tint, dotColor;

        public ConsolePill(Theme th) : base(th, seam: true)
        {
            FairyX = 0.9f;
            FairyY = 0f;
            FairyScale = 0.4f;
            fill = AddOver(Basics.Placed(new ImageView()));
            icon = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(icon, th.Ink);
            regular = AddOver(new BaselineText(th.Body, th.Ink, 400));
            bold = AddOver(new BaselineText(th.Body, th.Ink, 600));
            dot = AddOver(Basics.Picture("design_dot_22.png", (int)th.Px(DotSize), (int)th.Px(DotSize)));
        }

        public Console Console
        {
            get => console;
            set
            {
                console = value;
                var n = value?.Name ?? "";
                if (n != label)
                {
                    label = n;
                    Name = n;
                    regular.Set(n);
                    bold.Set(n);
                    regularW = Basics.Measure(n, Th.Body, 400);
                    boldW = Basics.Measure(n, Th.Body, 600);
                }
                string ic;
                switch (value?.Id)
                {
                    case "ps5": ic = "console_tower"; break;
                    case "switch": ic = "console_handheld"; break;
                    case "xbox": ic = "console_box"; break;
                    default: ic = "sports_esports"; break;
                }
                if (ic != iconName) { iconName = ic; icon.ResourceUrl = Ui.Res(Ui.Icon(ic)); }
                uint c = value != null && PlayPages.Active(value) ? Th.Ready : Th.Inactive;
                if (c != dotColor) { dotColor = c; Basics.Tint(dot, c); }
                Restyle();
            }
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); }
        }

        public float WidthFor() => Th.Px(PadL + IconSize + Gap + DotGap + DotSize + PadR) + Basics.Measure(label, Th.Body, 600);

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float x = BoxX + Th.Px(PadL), cy = BoxY + BoxH / 2, tx = x + Th.Px(IconSize + Gap), base_ = cy + Th.Body * 0.36f;
            Glyph.Place(icon, x + Th.Px(IconSize) / 2, cy, Th.Px(IconSize));
            regular.Place(tx, base_, BoxX + BoxW - tx);
            bold.Place(tx, base_, BoxX + BoxW - tx);
            Restyle();
        }

        protected override void OnFocus(bool on) => Restyle();

        void Restyle()
        {
            PlayPages.Shown(fill, !Focused);
            uint want = chosen ? Th.Chosen : Th.Calm;
            if (want != tint) { tint = want; Basics.Tint(fill, want); }
            bool heavy = Focused || chosen;
            PlayPages.Shown(bold, heavy);
            PlayPages.Shown(regular, !heavy);
            if (BoxW <= 0) return;
            float tx = BoxX + Th.Px(PadL + IconSize + Gap), d = Th.Px(DotSize);
            float cx = tx + (heavy ? boldW : regularW) + Th.Px(DotGap + DotSize / 2), cy = BoxY + BoxH / 2;
            int l = (int)Math.Round(cx - d / 2), t = (int)Math.Round(cy - d / 2);
            if (dot.PositionX != l || dot.PositionY != t) dot.Position2D = new Position2D(l, t);
        }
    }

    /// <summary>
    /// A game of „Zuletzt gespielt auf …“ (renderings 16): its picture 16:9 ([picH] high, the rim around it only), the title
    /// (body, 600) 36 px and „Gestern · 42 Std.“ (caption, muted) 66 px under it. Without a picture the design's
    /// placeholder gradient.
    /// </summary>
    sealed class GameCard : FocusItem, IHasPictures
    {
        /// <summary>Room under the picture for the title and the line under it (design px).</summary>
        public const float Caption = 76f;
        readonly float picH;
        readonly RoundImage picture;
        readonly BaselineText title, meta;

        public GameCard(Theme th, float picH) : base(th)
        {
            this.picH = picH;
            FairyX = 0.95f;
            FairyY = 0.04f;
            picture = AddUnder(new RoundImage());
            title = AddOver(new BaselineText(th.Body, th.Ink, 600));
            meta = AddOver(new BaselineText(th.Caption, th.Muted));
        }

        /// <summary>Shows [g] ([playing]: it runs now); its picture is loaded at the card's size.</summary>
        public void Bind(PlayedTitle g, bool playing)
        {
            Payload = g;
            Name = g?.Name ?? "";
            title.Set(g?.Name ?? "");
            meta.Set(g != null ? PlayPages.PlayedMeta(g, playing) : "");
            LoadPicture(g?.ImageUrl, (int)BoxW, (int)picH, f => picture.Set(f));
        }

        public void DropPictures() => picture.Set(null);

        /// <summary>The shape is the picture; the texts lie under it, inside the view.</summary>
        protected override void Sized()
        {
            BoxH = picH;
            Basics.Frame(picture, BoxX, BoxY, BoxW, picH);
            picture.Shape((int)BoxW, (int)picH, Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
            title.Place(BoxX, BoxY + picH + Th.Px(36f), BoxW);
            meta.Place(BoxX, BoxY + picH + Th.Px(66f), BoxW);
        }
    }

    /// <summary>A console card of the row (05): its colour, name and "Bereit · HDMI 1"; [tall] (29): with "Details ›".</summary>
    sealed class DeviceCard : FocusItem
    {
        readonly bool tall;
        readonly ImageView bg;
        readonly BaselineText name, state, link;
        Console console;
        uint tint;

        public DeviceCard(Theme th, bool tall = false) : base(th)
        {
            this.tall = tall;
            FairyX = 0.95f;
            FairyY = 0.04f;
            FairyScale = 0.5f;
            bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            name = AddOver(new BaselineText(th.Section, th.Light, 700));
            state = AddOver(new BaselineText(tall ? th.Body : th.Caption, th.Light));
            if (tall)
            {
                link = AddOver(new BaselineText(th.Caption, th.Light, 600));
                link.Set(T("action.details") + "  ›");
            }
            Recolor(th.ConsoleCard);
        }

        public Console Console
        {
            get => console;
            set
            {
                console = value;
                Name = value?.Name ?? "";
                name.Set(value?.Name ?? "");
                state.Set(value != null ? PlayPages.StateLine(value) : "");
                Recolor(value != null ? PlayPages.ConsoleColor(value) : Th.ConsoleCard);
            }
        }

        void Recolor(uint c)
        {
            if (c == tint) return;
            tint = c;
            Basics.Tint(bg, c);
        }

        protected override void Sized()
        {
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float w = BoxW - Th.Px(56f);
            if (tall)
            {
                // render.py source-grid: name at 80, state at 128, "Details ›" at 204 of 240, 28 px in.
                float x = BoxX + Th.Px(28f);
                name.Place(x, BoxY + Th.Px(80f), w);
                state.Place(x, BoxY + Th.Px(128f), w);
                link.Place(x, BoxY + Th.Px(204f), w);
            }
            else
            {
                // render.py library "device": name at 82, state at 126 of 200, 24 px in.
                float x = BoxX + Th.Px(24f);
                name.Place(x, BoxY + Th.Px(82f), w);
                state.Place(x, BoxY + Th.Px(126f), w);
            }
        }
    }

    /// <summary>The sources (29): every console as a tall card in its colour with "Details ›".</summary>
    sealed class SourcesPage : StackPage
    {
        readonly BackButton backItem;
        readonly RecyclingGrid<DeviceCard> grid;
        IReadOnlyList<Console> all = new Console[0];

        public SourcesPage(IStackHost host) : base(host)
        {
            backItem = Back();
            Heading(T("play.sources"), T("path", T("play.nav"), T("play.sources")));
            Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW, text: T("play.available"));
            float cellW = (ContentW - 2 * Th.CardGap) / 3;
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<DeviceCard>(3, cellW, Px(240f), Th.CardGap, Px(264f), () =>
            {
                var c = new DeviceCard(Th, tall: true);
                c.Ok = () => { if (c.Console != null) PlayPages.OpenDetails(Host, c.Console, all); };
                return c;
            }, (c, i) => c.Console = i < all.Count ? all[i] : null);
            Put(grid, M - pad, Px(350f) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(350f), Px(240f), Px(264f)));
        }

        public override string Art => Th.Pages.TryGetValue("play", out var a) ? a : null;

        protected override IRecycling Content => grid;

        // Before the grid has its cells "Zurück" holds the focus; the card takes it as soon as they exist.
        public override IFocusItem DefaultFocus() => (grid.Ready() ? grid.CellFor(grid.FocusIndex) : null) ?? (IFocusItem)backItem;

        /// <summary>The consoles; asked again (fresh game data) with the same consoles, the focus stays where it is.</summary>
        public void Bind(IReadOnlyList<Console> list)
        {
            if (!HasBody()) return;
            bool same = all.Select(c => c.Id).SequenceEqual(list.Select(c => c.Id));
            all = list;
            grid.SetCount(list.Count, keepFocus: same);
            grid.Rebind();
            if (IsShown && !same) grid.FocusCurrent(0);
        }
    }

    /// <summary>
    /// A console's details (15, 45, 46): the panel with its state ("Bereit", "Quelle verbunden", what was played or which
    /// input it is on) and "Konsole starten" / "Quelle öffnen"; the list of all sources ("HDMI 1 · PlayStation 5 ›") — OK
    /// on another shows that one here.
    /// </summary>
    sealed class ConsoleDetailsPage : SplitPage
    {
        Console console;
        IReadOnlyList<Console> all = new Console[0];

        public ConsoleDetailsPage(IStackHost host) : base(host, playIcon: false)
        {
            Action.Ok = () => { if (console != null) PlayPages.StartConsole(Host, console); };
        }

        public override string Art => Th.Pages.TryGetValue("play", out var a) ? a : null;

        /// <summary>The console's own row takes the focus once the list has its cells (the action stands in until then).</summary>
        protected override IRecycling Content => List;

        public void Bind(Console c, IReadOnlyList<Console> list)
        {
            all = list;
            Show(c);
            List.SetCount(list.Count, keepFocus: false);
            List.Rebind();
            // The design (15, 45, 46) focuses the console's own row; it takes the focus as soon as the list has its cells.
            int at = 0;
            for (int i = 0; i < list.Count; i++) if (list[i].Id == c.Id) { at = i; break; }
            List.FocusCurrent(at);
        }

        void Show(Console c)
        {
            console = c;
            Head.title.Set(c.Name);
            Head.subtitle.Set(string.Join(" · ", new[] { T("play.console"), c.Input }.Where(s => s.Length > 0)));
            Hero.Set(PlayPages.StateText(c));
            bool active = PlayPages.Active(c);
            Meta.Set(active ? T("play.source_connected") : T("play.source_inactive"));
            var played = PlayPages.PlayedLine(c);
            Desc.Set(played.Length > 0 ? played : c.Input.Length > 0 ? T("play.assigned", c.Name, c.Input) : c.Hint);
            ActionLabel(active ? T("play.start") : T("play.open_source"));
            ListLabel.Set(T("play.available"));
            List.Rebind();
        }

        protected override void BindRow(ListRow c, int i)
        {
            var s = i < all.Count ? all[i] : null;
            c.Payload = s;
            c.Title = s == null ? "" : string.Join(" · ", new[] { s.Input, s.Name }.Where(x => x.Length > 0));
            c.Value = "";
        }

        protected override void RowClicked(ListRow c)
        {
            if (c.Payload is Console s) Show(s);
        }
    }

    /// <summary>
    /// The HDMI view (09, 39 connecting, 40/76 no signal, 75): full screen on the dark gradient without art; the input,
    /// the console's name and the state; without a signal what to check and "Quelle wechseln" (the sources, 29).
    /// </summary>
    sealed class HdmiPage : StackPage
    {
        readonly BackButton backItem;
        readonly BaselineText input, title, status, hint;
        readonly TextButton change;
        /// <summary>Counts the starts shown here: an answer for an older one (this pooled view shows another console now) is stale.</summary>
        int token;
        /// <summary>The next signal question (one timer, kept: a collected NUI timer never fires).</summary>
        Timer retry;
        System.Action pending;

        public HdmiPage(IStackHost host) : base(host)
        {
            backItem = Back(T("play.source"), light: true);
            input = Text(Th.Section, Th.Light, 400, M, Px(460f), ContentW);
            title = Text(Th.Hero, Th.Light, 700, M, Px(540f), ContentW);
            status = Text(Th.BodyLarge, Th.Light, 400, M, Px(590f), ContentW);
            hint = Text(Th.Body, Th.Light, 400, M, Px(640f), ContentW);
            change = new TextButton(Th, T("play.change_source"), primary: true);
            Item(change, M, Px(685f), change.WidthFor(), Th.ButtonHeight);
            change.OnDark = true;
            change.Ok = () =>
            {
                var p = Host.Page(() => new SourcesPage(Host));
                GamesRepo.Consoles(p.Bind);
                Host.Push(p);
            };
        }

        public override string Art => ThemeArt.Dark;

        public override bool Fullscreen => true;

        /// <summary>The view of a start: leaving Spielen (the console is on the TV, back to Start) takes it off the stack.</summary>
        public override bool Transient => true;

        public override IFocusItem DefaultFocus() => change.Visibility ? (IFocusItem)change : backItem;

        /// <summary>The start shown now (<see cref="Connecting"/>'s last answer).</summary>
        public int Token => token;

        void Show(Console c, string state, string h, bool button)
        {
            input.Set(c.Input);
            title.Set(c.Name);
            status.Set(state);
            hint.Set(h);
            if (!button && change.Focused) RequestFocus(backItem);
            PlayPages.Shown(change, button);
            if (button && IsShown) RequestFocus(change);
        }

        /// <summary>A new start of [c] (the view is reused): its token, which <see cref="Showing"/> checks for the answers.</summary>
        public int Connecting(Console c)
        {
            Show(c, T("play.connecting"), "", false);
            return ++token;
        }

        /// <summary>Still the start [t], on top of its stack and its screen the current page (late answers act only then).</summary>
        public bool Showing(int t) => t == token && IsShown && Act.Current == Host as Screen;

        public void NoSignal(Console c, string why) => Show(c, T("play.no_signal"), why, true);

        /// <summary>Runs [a] once after [ms] (Android's postDelayed on the view; a newer call replaces one that has not run).</summary>
        public void After(int ms, System.Action a)
        {
            if (retry == null)
            {
                retry = new Timer((uint)ms);
                retry.Tick += Ui.Tick("hdmi retry", () =>
                {
                    var run = pending;
                    pending = null;
                    try { run?.Invoke(); }
                    catch (Exception ex) { Diag.Note("play: signal " + ex.Message); }
                    return false;
                });
            }
            retry.Stop();
            retry.Interval = (uint)ms;
            pending = a;
            retry.Start();
        }
    }
}
