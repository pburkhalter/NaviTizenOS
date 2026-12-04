using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Core.Util;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// Navi on the TV (Android's MainActivity): the window's views (background, pages, the header's tools, the fairy),
    /// keys and the pointer, the life cycle and what the pages ask of it (<see cref="IPageHost"/>). The page stack is the
    /// <see cref="Navigator{P}"/>'s, the picture behind it the <see cref="BackgroundController"/>'s, building ahead the
    /// <see cref="Prebuilder"/>'s, the pages and the tools the <see cref="PageKit"/>'s, the fairy's frames
    /// <see cref="FairyLoop"/>'s. Tizen has no focus manager: the window's focus lives here (<see cref="Focused"/>) and
    /// moves by Android's rules (<see cref="FocusFinder"/>). Commands of the background service
    /// (the API) arrive through AppControl (Program) or the MessagePort "navi.ui" and run in <see cref="Commands"/>;
    /// data/ui.json tells the service what is shown. UI thread.
    /// </summary>
    sealed class App : IPageHost, IFocusHost
    {
        /// <summary>The running app (UI thread), for the commands of the API and the developer server.</summary>
        public static App Live { get; private set; }

        /// <summary>Prebuilding waits this long after a key (and while the fairy flies or waits for Start or for calm).</summary>
        const long BusyAfterKeyMs = 1000;

        readonly Window win = Window.Instance;
        /// <summary>The window's views below the fairy: background, pages, the header's tools (in this order).</summary>
        View root, pagesView, chrome;
        BackgroundView bgView;
        Layer fairyLayer, pointerLayer;
        Fairy fairy;
        FairyLoop fairyLoop;
        Toast toast;
        Pointer pointer;
        Timer pump;
        UiStateFile uiState;

        // The pages, built once the plugins have the config.
        PageKit kit;
        Navigator<Screen> nav;
        BackgroundController background;
        Ticker ticker;
        Prebuilder prebuilder;
        readonly Dictionary<Screen, Animation> fades = new Dictionary<Screen, Animation>();

        IFocusItem focused;
        int focusVersion;
        readonly List<IFocusItem> scratch = new List<IFocusItem>();
        /// <summary>Navi is in front (between Resume and Pause).</summary>
        bool visible;
        // The step aside after a source switch checks once more whether Navi is still in front (kept: a collected timer stops).
        Timer inputCheck;
        /// <summary>The start's listing of the shapes earlier runs made (Glow.Warm follows it).</summary>
        Task shapesWarm;
        string dataDir;

        public void Start()
        {
            Live = this;
            // The UI thread's slow sections by origin (/diag slowUi, /perf since its reset): what still holds it.
            Navi.Core.Util.UiGuard.Report = Diag.SlowUi;
            win.BackgroundColor = Color.Black;
            Ui.InitDispatcher();
            // Config listeners run on the UI thread (Android posts them to the main thread): set before any registers.
            Config.Dispatch = Ui.Post;
            var data = Tizen.Applications.Application.Current.DirectoryInfo.Data;
            // Read and parsed on workers while the UI thread makes the window's layers (the UI thread does no file work):
            // the glass switch (config.json) and the UI texts (config.json, i18n), waited for before the first page; the
            // font tables and the shape list, read before a view measures.
            var reads = Task.WhenAll(
                Task.Run(() => Glass.Init(data)), // shader or 9-patches, before the first card
                Task.Run(I18n.Load)); // UI texts, before any page is built
            Task.Run(Basics.Warm);
            shapesWarm = Task.Run(Shapes.Warm); // the shapes of earlier runs known in memory: their first use asks no disk
            dataDir = data;
            Fonts.Init(); // Roboto from res/fonts, before the first label
            Theme.Log = Diag.Note;
            Theme.Init(Ui.Res(Theme.Dir), settings: () => PluginRegistry.Config); // the design `ui.design` names, once loaded
            GamesRepo.AssetDir = Ui.Res("");
            Services.Start(); // plugins load on a worker thread; Bg's main thread = Ui.Post
            uiState = new UiStateFile(data);

            root = Box();
            win.GetDefaultLayer().Add(root);
            bgView = new BackgroundView();
            root.Add(bgView);
            pagesView = Box();
            root.Add(pagesView);
            fairyLayer = new Layer();
            win.AddLayer(fairyLayer);
            fairy = new Fairy(fairyLayer) { OnEvent = e => { if (visible) Sounds.Play(e); } };
            fairyLoop = new FairyLoop(fairy, Anchor, () => (focusVersion, nav?.Current?.Version ?? 0));
            Ui.Calm = () => !fairyLoop.InMotion;
            toast = new Toast(win); // above the fairy, below the pointer's catcher
            AttachPointer();
            Basics.FocusHost = this;
            // Every native callback runs under the guard (Ui.Safe): an exception leaving one ends the app on the TV.
            win.KeyEvent += (s, e) =>
            {
                var k = e.Key.KeyPressedName;
                if (e.Key.State == Key.StateType.Down) Ui.Safe("key " + k, () => HandleKey(k));
                else if (e.Key.State == Key.StateType.Up) Ui.Safe("key up " + k, () => HandleKeyUp(k));
            };
            AttachPlayer();
            reads.Wait();
            Diag.Mark("ui built");

            // The pages come from the config (Android reads it at the activity's start): the plugins load it on their
            // worker, usually long before this.
            if (Services.Ready.Wait(5000)) Build();
            else Services.Ready.ContinueWith(_ => Ui.Post(Build), TaskScheduler.Default);
            fairyLoop.Start();
            if (Ui.NeedsPump)
            {
                // No UI synchronisation context: background results are picked up by a light timer.
                pump = new Timer(50);
                pump.Tick += Ui.Tick("pump", () => { Ui.Pump(); return true; });
                pump.Start();
            }

            LocalServer.OnKey = Press;
            LocalServer.OnHold = Hold;
            LocalServer.Navigate = Commands.Developer;
            Diag.Where = () => Playback.PlayerScreen.Live != null ? "player" : Current is StackScreen c ? c.Key + "/" + c.TopName : Current?.Key;
            LocalServer.Pointer = PointerCommand;
            LocalServer.Scene = () =>
            {
                var roots = new List<View> { root };
                for (uint i = 0; i < fairyLayer.ChildCount; i++) roots.Add(fairyLayer.GetChildAt(i));
                if (Playback.PlayerScreen.Live is Playback.PlayerScreen player) roots.Add(player.Root);
                for (uint i = 0; i < toast.Layer.ChildCount; i++) roots.Add(toast.Layer.GetChildAt(i));
                if (DevTools.Plate is View plate) roots.Add(plate);
                return Scene.Export(roots);
            };
            LocalServer.Start(8765);
            // Sounds, then their settings (they come with the config); the fairy greets once per start like on Android
            // (respecting effects and call; with her arrival, Build), then music if Start is in front.
            Task.Run(async () =>
            {
                Sounds.Load();
                await Services.Ready;
                Sounds.LoadSettings(PluginRegistry.Config);
                Sounds.VoiceLoaded();
                Ui.Post(() => { if (visible && nav != null && nav.Current == nav.Start) Music.OnStart(); });
                CheckPairing(); // a request that came while Navi was closed (the service could not raise it)
            });
            Commands.Listen();
            ListenToPackages();
            WriteUiState();
        }

        static View Box()
        {
            var v = new View();
            Ui.TopLeftPlaced(v);
            v.Size2D = new Size2D(Ui.W, Ui.H);
            return v;
        }

        // ---- the pages ----------------------------------------------------------------------------------------------

        /// <summary>The kit, the header's tools and the page stack with Start (once).</summary>
        void Build()
        {
            var cfg = PluginRegistry.Config;
            if (cfg == null) { Diag.Note("pages: no config"); return; }
            var th = Theme.Current;
            ImageCache.Art = th.ArtPath; // pictures named by the design (ImageCache's `art:`, the demo data's)
            kit = new PageKit(th);
            background = new BackgroundController(bgView, kit, fairy, () => nav?.Current);
            // The background first: DALi decodes it while the pages are built.
            background.Load(fade: true);
            ticker = new Ticker();
            ticker.OnHour = h => nav?.Start.OnHour(h);
            // Memory, every minute: what was built ahead for a page not shown for ten minutes goes (its far views).
            ticker.OnMinute = () => { if (nav != null) foreach (var s in nav.Pages) s.DropStale(); };
            chrome = Box();
            root.Add(chrome);
            kit.Decorate(this, chrome, ticker);
            prebuilder = new Prebuilder(new Prebuild(this)) { OnPagesDone = PagesBuilt };
            nav = new Navigator<Screen>(new PageDisplay(this), CreateScreen, d => Nav.Available(d, PluginRegistry.Config));
            nav.Begin(kit.Start(this));
            Park();
            ApplyFairyConfig(cfg);
            // Until the start is calm the fairy waits (Start's cards, then the pages built ahead); her call comes with her.
            HoldFairyUntilCalm();
            if (fairyHeldAt != 0) greetOnArrival = true; else if (visible) Sounds.Greet();
            // This TV's music app (Spotify's id) once the start is calm (ReleaseFairy), or a moment after the start without
            // the wait: listing every installed app costs the TV's CPU while the cards come in.
            if (fairyHeldAt == 0) MainTimer.After(3000, Apps.FollowTvApps);
            cfg.OnChange(this, ConfigChanged);
            if (visible) { ticker.Start(); nav.Started(); }
            else prebuilder.Pause();
            // First start: the setup wizard (P26).
            if (!cfg.SetupDone) Ui.Post(() => { if (nav != null && nav.Current == nav.Start) nav.Open(Routes.Wizard); });
            if (visible) AskProfile();
            YouTubeApp.Warm(); // web trailers (E4): whether the TV's YouTube app is there
            Diag.Mark("pages built");
            // The glows the pages used last time, ready on a worker before a first focus asks (Android d6086e8).
            shapesWarm?.ContinueWith(_ => Glow.Warm(dataDir), TaskScheduler.Default);
            // Build the pages in idle time, so their first opening does not stall: Ansehen first (most used, heaviest), every
            // other page later, then what each page opens next (the views: the Prebuilder queues them after the pages).
            // While the fairy waits they come once Start is loaded, all at once (StartLoaded; Prebuild.Busy). Tizen builds
            // Einstellungen too: on the Q60R its first opening was the slowest key.
            var keys = kit.PageKeys;
            MainTimer.After(700, () => prebuilder.Add(keys.Take(1)));
            MainTimer.After(3000, () => prebuilder.Add(keys.Skip(1)));
        }

        /// <summary>The kit's page for [key], else a subpage (wizard, phone page, setup, pairing).</summary>
        Screen CreateScreen(string key) => kit.ScreenFor(this, key) ?? Subpages.Create(this, key);

        /// <summary>
        /// A setting changed (settings, the API, the phone page, the other process): the fairy, the destinations and the
        /// sounds follow at once.
        /// </summary>
        void ConfigChanged()
        {
            var cfg = PluginRegistry.Config;
            ApplyFairyConfig(cfg);
            ApplyNav();
            Sounds.LoadSettings(cfg);
            if (!Sounds.MusicOn) Music.Stop();
            FollowProfiles();
        }

        IDisposable profilesLook;

        /// <summary>
        /// The profiles may have changed in the other process (I1: the phone page added or signed out an account, the API
        /// switched while the UI did not answer): a moment later (the login's secret is written after its config), with the
        /// secrets read again, another active account drops the library's answers, and the header's initial follows.
        /// </summary>
        void FollowProfiles()
        {
            profilesLook?.Dispose();
            profilesLook = MainTimer.After(ProfilesLookMs, () => Task.Run(() =>
            {
                try { PluginRegistry.SecretStore?.Refresh(); } catch (Exception e) { Diag.Note("profiles: " + e.Message); }
                Ui.Post(() =>
                {
                    if (MediaRepo.FollowAccount()) Diag.Note("profiles: another account is active");
                    Profiles.List(_ => kit?.ProfileInitial());
                });
            }));
        }

        const int ProfilesLookMs = 400;

        /// <summary>
        /// „Wer sieht gerade fern?“ (I1) at a cold start (a Samsung TV ends its apps at standby: after standby is one too),
        /// when asking is on, the setup done and there are several profiles; never on the Menu key. The header's initial
        /// follows the profiles read here.
        /// </summary>
        void AskProfile()
        {
            var cfg = PluginRegistry.Config;
            if (cfg == null || nav == null) return;
            if (!Profiles.AskDue || !cfg.SetupDone || !cfg.ProfilesAsk)
            {
                if (Profiles.AskDue && !cfg.ProfilesAsk) Profiles.AskDue = false;
                if (Profiles.Known.Count == 0) Profiles.List(_ => kit?.ProfileInitial());
                return;
            }
            Profiles.List(list =>
            {
                kit?.ProfileInitial();
                if (!Profiles.AskDue || list == null) return;
                Profiles.AskDue = false;
                if (list.Count >= 2 && visible && nav != null && Current?.Key != "profile" && !Playback.PlayerScreen.Active) nav.Open("profile");
            });
        }

        void ApplyFairyConfig(Config cfg)
        {
            fairy.FairyOn = cfg.FairyEnabled;
            fairy.Liveliness = cfg.FairyLively ? 1f : 0.45f;
            fairy.BoredMs = cfg.FairyBoredMs;
            fairy.AwayMs = cfg.FairyAwayMs;
        }

        // ---- IPageHost -----------------------------------------------------------------------------------------------

        public Screen Current => nav?.Current;
        public bool IsVisible => visible;
        public PageKit Kit => kit;
        public Fairy Fairy => fairy;
        public IFocusItem Focused => focused;

        public bool RequestFocus(Screen page, IFocusItem item)
        {
            if (nav == null || page != nav.Current) return false;
            SetFocus(item);
            return true;
        }

        /// <summary>the views ask for the focus here (<see cref="Basics.FocusHost"/>): an item of the shown page or the chrome.</summary>
        public bool RequestFocus(IFocusItem item)
        {
            if (nav == null || item == null) return false;
            if (!Current.Contains(item) && !Chrome(item)) return false;
            SetFocus(item);
            return true;
        }

        /// <summary>Whether [item] is one of the header's tools.</summary>
        bool Chrome(IFocusItem item)
        {
            for (var v = item.View; v != null; v = v.GetParent() as View) if (v == chrome) return true;
            return false;
        }

        public void Open(string key) => nav?.Open(key);

        public bool Navigate(string key, Navigator.Focus focus = Navigator.Focus.Default) => nav != null && nav.Navigate(key, focus);

        public void GoHome() => nav?.GoHome();

        public void Back() => nav?.Back();

        public void GoBack() => nav?.GoBack();

        public void RefreshBackground() => background?.Load(fade: true);

        public void BuildAhead(Screen page) => prebuilder?.AddAhead(page);

        /// <summary>The prebuilder has work queued (/perf: tools/measure.py waits until every page and view is built ahead).</summary>
        public bool Prebuilding => prebuilder != null && !prebuilder.Idle;

        /// <summary>/perf: the prebuilder's queue and why it waits.</summary>
        public string PrebuildState => prebuilder?.State;

        /// <summary>After a trim: every page builds again what it opens next (its spares went with the trim).</summary>
        void BuildAheadAgain()
        {
            if (nav == null) return;
            foreach (var s in nav.Pages) prebuilder.AddAhead(s);
        }

        /// <summary>
        /// A short message from the fairy: a bubble next to her; with her switched off a toast (only while Navi is in front:
        /// a Samsung TV has no overlays for third-party apps).
        /// </summary>
        public void Say(string text, int seconds)
        {
            if (!visible) return;
            Sounds.Play("message");
            Wake();
            if (fairy.FairyOn) fairy.Say(text, seconds * 1000L);
            else toast.Show(text, seconds > 3 ? Navi.Toast.Long : Navi.Toast.Short);
        }

        /// <summary>A short note (Android's toast).</summary>
        public void Toast(string msg)
        {
            Diag.Note("toast: " + PluginRegistry.Scrub(msg));
            toast.Show(msg);
        }

        /// <summary>
        /// Starts the TV's app [appId]; the fairy dashes into the tile while the app comes up. The operator's TV app (the
        /// live TV plugin's) resumes live TV instead.
        /// </summary>
        public void Launch(string appId, View from)
        {
            if (LiveTvRepo.ForApp(appId) != null && LiveTv(from, lt => lt.ResumeLive())) return;
            Music.Stop();
            DashTo(from);
            if (!Apps.Launch(appId)) Toast(T("error.app_not_found", appId));
        }

        public void PlayChannel(TvChannel c, View from, TvProgram program = null) =>
            LiveTv(from, lt => lt.Play(c, program));

        /// <summary>[action] on the live TV plugin (<see cref="UserActions.LiveTv"/>); the fairy dashes into [from]. False without one.</summary>
        bool LiveTv(View from, Func<ILiveTv, Task> action)
        {
            if (LiveTvRepo.Plugin() == null) return false;
            Music.Stop();
            DashTo(from);
            return UserActions.LiveTv(this, action, Toast);
        }

        /// <summary>The fairy dashes into the middle of [v] (an app, a channel, a title started from it).</summary>
        void DashTo(View v)
        {
            if (v == null || !v.HasBody()) return;
            var (x, y) = Ui.TopLeft(v);
            fairy.Dash(x + v.SizeWidth / 2f, y + v.SizeHeight / 2f);
        }

        /// <summary>
        /// Plays library item [itemId] in Navi's player (<see cref="Playback.PlayerScreen.Play"/>: [startMs], [audio] and
        /// [subtitle] as it takes them); what was played is asked again afterwards (<see cref="MediaRepo.AfterPlayback"/>).
        /// </summary>
        public void PlayMedia(string itemId, View from, long startMs = Playback.PlayerScreen.Ask, string audio = null, string subtitle = null)
        {
            if (!visible)
            {
                // Behind another app (an API play that came before Navi was in front): a player there would play under it
                // and end with the next pause; it opens when Navi is in front again (Resume), if that is soon.
                deferredPlay = () => PlayMedia(itemId, null, startMs, audio, subtitle);
                deferredPlayAt = Idle.Clock();
                Diag.Note("player: " + itemId + " waits until Navi is in front");
                return;
            }
            deferredPlay = null;
            Music.Stop();
            DashTo(from);
            MediaRepo.Playing(itemId);
            var error = Playback.PlayerScreen.Play(itemId, startMs, audio, subtitle);
            if (error != null) Toast(error);
        }

        /// <summary>Since when Navi is behind another app (<see cref="Idle.Clock"/>), 0 while in front.</summary>
        long pausedAt;
        /// <summary>
        /// Behind another app at least this long: the views built ahead go when Navi returns (and are built again); a shorter
        /// round trip (a console, an app and back) keeps them (review 2026-11-28: every pause dropped ≈ 600 views and every
        /// resume built them again).
        /// </summary>
        const long DropSparesAfterMs = 120_000;

        /// <summary>A playback asked for while Navi was behind (<see cref="PlayMedia"/>), and since when (<see cref="Idle.Clock"/>).</summary>
        Action deferredPlay;
        long deferredPlayAt;
        /// <summary>How long such a playback waits for Navi to come to the front.</summary>
        const long DeferredPlayMs = 30_000;

        /// <summary>
        /// After a source switch: step aside so the TV shows that input. When the target already is the TV's current input
        /// (the live source, the TV box on HDMI 4, while Navi is in front) the switch changes nothing and Navi stayed on screen; a
        /// real change (a console) makes the TV leave the app by itself. Lower the window; if the app is not paused shortly
        /// after, close it (the TV then shows its input).
        /// </summary>
        public void StepAside()
        {
            if (!visible) return;
            try { win.Lower(); } catch (Exception e) { Diag.Note("lower: " + e.Message); }
            if (inputCheck == null)
            {
                inputCheck = new Timer(800);
                inputCheck.Tick += Ui.Tick("input check", () =>
                {
                    if (visible) { Diag.Note("input: still in front after lowering, closing"); Tizen.Applications.Application.Current.Exit(); }
                    else Diag.Note("input: lowered");
                    return false;
                });
            }
            inputCheck.Stop();
            inputCheck.Start();
        }

        // ---- deep entries (the API, the developer server) -------------------------------------------------------------

        /// <summary>The fairy back and her frames running, the idle time starts again (a command counts like a key).</summary>
        internal void Wake()
        {
            Idle.Touch();
            fairyLoop.Wake();
        }

        /// <summary>API / deep entry (Android's handleIntent): [key] without the way that led to the current page, with a settings [category].</summary>
        internal void Enter(string key, string category = null)
        {
            if (nav == null) return;
            Playback.PlayerScreen.Live?.Stop();
            Wake();
            nav.Enter(key);
            if (category != null) nav.Current?.ShowSection(category);
        }

        /// <summary>Start with nothing selected, like the Menu key on Android (the API's navigate home): the fairy greets.</summary>
        internal void Home()
        {
            if (nav == null) return;
            Playback.PlayerScreen.Live?.Stop();
            Wake();
            if (nav.Current != nav.Start) GoHome();
            Park();
            // The fairy greets (at most every 10 minutes), with her arrival while Start still loads.
            if (fairyHeldAt != 0) callOnArrival = true; else Sounds.Call();
        }

        // ---- focus (Tizen: no focus manager) --------------------------------------------------------------------------

        /// <summary>
        /// Moves the window's focus to [item] (null: nothing selected): the old item looks idle, the new one focused, the
        /// fairy flies there, the page hears it (its own items only) and the tick sounds like Android's focus listener.
        /// </summary>
        void SetFocus(IFocusItem item)
        {
            var old = focused;
            if (old == item)
            {
                item?.SetFocused(true);
                return;
            }
            focused = item;
            if (old != null && Alive(old)) old.SetFocused(false);
            item?.SetFocused(true);
            focusVersion++;
            if (old != null && item != null) Sounds.Play("tick");
            var page = nav?.Current;
            if (page != null)
            {
                if (item != null && page.Contains(item)) page.OnFocus(item);
                else if (old != null && Alive(old) && page.Contains(old)) page.OnFocus(null);
            }
            WriteUiState();
        }

        /// <summary>Whether [item] still exists (a rebuilt row disposes its cards).</summary>
        static bool Alive(IFocusItem item) => item?.View != null && item.View.HasBody();

        /// <summary>Start with nothing selected: the fairy hovers at her home point until the first key.</summary>
        void Park()
        {
            if (nav != null && nav.Current == nav.Start) SetFocus(null);
        }

        /// <summary>The page's default focus (none: nothing selected).</summary>
        void FocusIn(Screen s)
        {
            var f = s.DefaultFocus();
            SetFocus(f != null && Ui.VisibleChain(f.View) ? f : null);
        }

        /// <summary>Where the fairy flies: the focused item's anchor, else the page's spot.</summary>
        (float x, float y, float s) Anchor()
        {
            if (focused != null && Alive(focused)) return focused.Anchor();
            return Current?.HomeAnchor() ?? Fairy.Home;
        }

        // ---- keys ------------------------------------------------------------------------------------------------------

        static bool IsOk(string k) => k == "Return" || k == "KP_Enter";

        static FocusDirection? Direction(string k)
        {
            switch (k)
            {
                case "Left": return FocusDirection.Left;
                case "Right": return FocusDirection.Right;
                case "Up": return FocusDirection.Up;
                case "Down": return FocusDirection.Down;
                default: return null;
            }
        }

        /// <summary>A key, timed: the UI thread's time for it goes to <see cref="Diag.Key"/> (/perf, the performance overlay).</summary>
        void HandleKey(string k)
        {
            if (!visible) return;
            Diag.KeyBegin(k);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            KeyDown(k);
            WriteUiState(); // the focused item's label may change with the key (a toggled button, the guide's block)
            Diag.Key((float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency));
            Navi.Core.Util.UiGuard.Done(t0, () => "key " + k + " (" + Diag.Where() + ")");
        }

        /// <summary>
        /// A key (DALi names; the remote, a keyboard, the pointer's synthetic ones, the developer server): Back and Escape
        /// are Back; with nothing selected the first D-pad/OK only selects the page's default item; else the focused item's
        /// own keys, the page's, then OK or a focus move.
        /// </summary>
        void KeyDown(string k)
        {
            if (!visible) return;
            Diag.Log("key " + k);
            Idle.Touch();
            if (Playback.PlayerScreen.Active) { Playback.PlayerScreen.Live.Key(k); return; }
            fairyLoop.Wake();
            Music.OnKey();
            // A held OK repeats its downs (the box remote, a keyboard's Enter): one hold until it goes up; another key ends it.
            if (holding != null)
            {
                if (IsOk(k)) return;
                EndHold();
            }
            // A keyboard's Escape is Back (docs/navigation.md → Keyboard and mouse), like the remote's.
            if (k == "XF86Back" || k == "Escape") { GoBack(); return; }
            if (nav == null) return;
            if (focused != null && !Alive(focused)) focused = null;
            var dir = Direction(k);
            if (focused == null)
            {
                // Nothing selected yet: the first D-pad/OK key only selects (the fairy flies there).
                if (dir == null && !IsOk(k)) return;
                FocusIn(Current);
                return;
            }
            if (!IsOk(k) && focused is IKeyItem own && own.HandleKey(k)) return;
            if (Current.Contains(focused) && Current.OnKey(k)) return;
            if (IsOk(k) && focused is FocusItem f && f.LongOk != null) { BeginHold(f); return; }
            if (IsOk(k)) { Click(focused); return; }
            if (dir != null) Move(dir.Value);
        }

        /// <summary>
        /// How long OK is held for an item's long action (owner 2026-11-29, Ansehen phase 1: ≥ 500 ms; a short OK keeps its
        /// action).
        /// </summary>
        const int LongOkMs = 500;
        /// <summary>The item OK went down on while it waits for the key to go up (<see cref="BeginHold"/>); null: none.</summary>
        FocusItem holding;
        bool holdFired;
        IDisposable holdTimer;

        /// <summary>
        /// OK went down on an item with a <see cref="FocusItem.LongOk"/>: up within <see cref="LongOkMs"/> is its OK; held
        /// that long, its long action runs at once (still held; the key's up and repeated downs are then swallowed). DALi
        /// sends the box remote's and a keyboard's held key as repeated downs and one up, the Samsung remote as one down and
        /// one up: both are one hold here.
        /// </summary>
        void BeginHold(FocusItem item)
        {
            holding = item;
            holdFired = false;
            holdTimer?.Dispose();
            holdTimer = MainTimer.After(LongOkMs, () =>
            {
                holdTimer = null;
                if (holding != item || holdFired) return;
                holdFired = true;
                if (!item.HasBody() || focused != item || !visible) return;
                Diag.Log("long ok");
                // Timed like a key (/perf's key frames: the options' first opening is this frame).
                Diag.KeyBegin("long ok");
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Sounds.Play("select");
                Ui.Safe("long ok", () => item.LongOk?.Invoke());
                Diag.Key((float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency));
            });
        }

        /// <summary>The hold ends (OK up, another key, Navi behind another app); true when its long action already ran.</summary>
        bool EndHold()
        {
            bool fired = holdFired;
            holding = null;
            holdFired = false;
            holdTimer?.Dispose();
            holdTimer = null;
            return fired;
        }

        /// <summary>
        /// A key let go: the focused item hears it first (the slider sends its final value then), else the page
        /// (Android: onKeyUp along the focused view's parents).
        /// </summary>
        void HandleKeyUp(string k)
        {
            if (!visible) return;
            if (Playback.PlayerScreen.Active) { Playback.PlayerScreen.Live.KeyUp(k); return; }
            if (holding != null && IsOk(k))
            {
                var held = holding;
                // Let go before the long action: the item's own OK (where the focus still is).
                if (!EndHold() && focused == held && Alive(held)) Click(held);
                return;
            }
            if (nav == null || focused == null || !Alive(focused)) return;
            if (focused is IKeyUpItem up && up.KeyUp(k)) return;
            if (Current.Contains(focused)) Current.OnKeyUp(k);
        }

        /// <summary>A whole key press, down and up (the pointer's synthetic keys, the developer server's /key, the API's keys).</summary>
        internal void Press(string k)
        {
            HandleKey(k);
            HandleKeyUp(k);
        }

        /// <summary>A key held for [ms] (the developer server's /key/&lt;name&gt;?hold=ms: a long OK in the preview).</summary>
        internal void Hold(string k, int ms)
        {
            HandleKey(k);
            MainTimer.After(ms, () => Ui.Safe("key up " + k, () => HandleKeyUp(k)));
        }

        /// <summary>OK on [item]: a card's own click (sound, press, action), else the select sound and its action.</summary>
        static void Click(IFocusItem item)
        {
            if (item is GlassCard g) { g.Click(); return; }
            Sounds.Play("select");
            item.Ok?.Invoke();
        }

        /// <summary>
        /// Moves the focus by Android's rules over the page's and the header tools' items (explicit neighbours first). A
        /// view that moves the focus among its own items by index (the recycling rows and grids, <see cref="IFocusMover"/>)
        /// is asked first; when it lets
        /// the focus go, the search never lands on one of its items (they may be off screen).
        /// </summary>
        void Move(FocusDirection dir)
        {
            var page = Current;
            IFocusMover mover = null;
            for (var v = focused.View.GetParent() as View; v != null && mover == null; v = v.GetParent() as View) mover = v as IFocusMover;
            if (mover != null)
            {
                var r = mover.Move(focused, dir);
                if (r != null) { if (r != focused) SetFocus(r); return; }
            }
            scratch.Clear();
            page.Focusables(scratch);
            kit.Focusables(scratch);
            IFocusItem Next(IFocusItem from, FocusDirection d) => page.Contains(from) ? page.Next(from, d) : null;
            Func<IFocusItem, bool> owned = mover == null ? (Func<IFocusItem, bool>)null : mover.Owns;
            var next = FocusFinder.Find(focused, dir, scratch, Screen.RectOf, Next, owned);
            if (next != null && next != focused) SetFocus(next);
        }

        /// <summary>Where a page sits: the kit may widen it on both sides (<see cref="PageKit.PageInset"/>: the subpages on the design's margin).</summary>
        void PlacePage(Screen s)
        {
            int inset = kit.PageInset(s);
            s.Place(inset, Ui.W - 2 * inset);
        }

        /// <summary>
        /// The destinations changed (settings, API: `ui.navHide`): a destination switched off while it shows gives way to
        /// what is left (its page, else Start). Only what `ui.navHide` takes away: a plugin that is not there yet (they
        /// load after the first pages) is not.
        /// </summary>
        void ApplyNav()
        {
            var cfg = PluginRegistry.Config;
            var here = Current != null ? Nav.Get(Current.Key) : null;
            if (here != null && !Nav.Available(here, cfg) && Nav.Available(here, new string[0])) nav.Navigate(here.Key);
        }

        // ---- what showing a page means on screen (the Navigator's display) ---------------------------------------------

        /// <summary>The pages fade, the background follows, the focus goes in.</summary>
        sealed class PageDisplay : Navigator.IDisplay<Screen>
        {
            readonly App app;

            public PageDisplay(App app) { this.app = app; }

            public void FocusIn(Screen p) => app.FocusIn(p);

            public void Leaving(Screen old)
            {
                // The header's tools are not the page's: a page left from one shows its default focus again.
                var f = app.focused;
                old.LastParked = f == null;
                old.LastFocus = f != null && old.Contains(f) ? f : null;
            }

            public void Hide(Screen old, bool animate, bool remove)
            {
                var v = old.Root;
                var a = app.Fade(old);
                if (!animate)
                {
                    v.Hide();
                    if (remove) app.Drop(old);
                    return;
                }
                a.Duration = 140;
                a.AnimateTo(v, "Opacity", 0f);
                a.AnimateTo(v, "PositionY", (float)(-10).Dp());
                a.Finished += Done;
                a.Play();

                void Done(object s, EventArgs e)
                {
                    a.Finished -= Done;
                    Ui.Safe("page hidden", () =>
                    {
                        if (app.nav?.Current == old) return;
                        v.Hide();
                        if (remove) app.Drop(old);
                    });
                }
            }

            public void Reveal(Screen p, bool animate)
            {
                var v = p.Root;
                if (v.GetParent() == null) app.pagesView.Add(v);
                app.PlacePage(p);
                var a = app.Fade(p);
                v.Show();
                if (animate)
                {
                    v.Opacity = 0f;
                    v.PositionY = 14.Dp();
                    a.Duration = 290;
                    a.AnimateTo(v, "Opacity", 1f, 70, 290, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
                    a.AnimateTo(v, "PositionY", 0f, 70, 290, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
                    a.Play();
                }
                else
                {
                    v.Opacity = 1f;
                    v.PositionY = 0f;
                }
            }

            public void Shown(Screen p, bool first, bool animate, bool back)
            {
                app.focusVersion++; // the fairy's target: another page's spot even when no item takes the focus
                app.kit.OnShow(p);
                // She waits for Start only: another page (the wizard, a deep link) does not keep her away.
                if (p != app.nav?.Start) app.ReleaseFairy("left");
                if (!first && animate) Sounds.Play(back ? "back" : "page");
                if (p == app.nav?.Start && app.visible) Music.OnStart(); else Music.Stop();
                if (!first) app.background.Load(fade: animate);
                app.WriteUiState();
            }

            public void Focus(Screen p, Navigator.Focus focus)
            {
                switch (focus)
                {
                    case Navigator.Focus.None:
                        break;
                    case Navigator.Focus.Default:
                        app.FocusIn(p);
                        break;
                    case Navigator.Focus.Last:
                        // The "nothing selected" spot belongs to Start only.
                        var f = p.LastFocus;
                        if (p.LastParked && p == app.nav.Start) app.SetFocus(null);
                        else if (f != null && Alive(f) && p.Contains(f) && Ui.VisibleChain(f.View)) app.SetFocus(f);
                        else app.FocusIn(p);
                        break;
                }
                if (p != app.nav.Start && app.focused == null) app.FocusIn(p);
            }

            public void Park() => app.Park();
        }

        /// <summary>[s]'s one fade animation (stopped and cleared for reuse: two animations on one property fight).</summary>
        Animation Fade(Screen s)
        {
            if (fades.TryGetValue(s, out var a)) { a.Stop(); a.Clear(); return a; }
            fades[s] = a = new Animation(220);
            return a;
        }

        /// <summary>A page that leaves for good (one request): its views and its listeners go.</summary>
        void Drop(Screen s)
        {
            if (fades.TryGetValue(s, out var a)) { fades.Remove(s); a.Stop(); a.Dispose(); }
            PluginRegistry.Config?.ClearListeners(s);
            if (s.Root.GetParent() != null) pagesView.Remove(s.Root);
            Ui.DisposeTree(s.Root);
        }

        /// <summary>What the prebuilder does with the pages.</summary>
        sealed class Prebuild : Prebuilder.IHost
        {
            readonly App app;

            public Prebuild(App app) { this.app = app; }

            /// <summary>
            /// A key came in the last second, the fairy flies, or she waits for Start's cards (the steps would compete with
            /// their binds and pictures on the TV's UI thread) or for calm (nothing new starts while it is measured). While
            /// she waits for the pages built ahead the steps run.
            /// </summary>
            public bool Busy => Idle.Clock() - Idle.LastKeyAt < BusyAfterKeyMs || app.fairyLoop.InMotion
                || app.fairyWait == FairyWait.Start || app.fairyWait == FairyWait.Calm;

            public bool Hurry => app.fairyWait == FairyWait.Pages;

            public string BusyWhy => $"key {Idle.Clock() - Idle.LastKeyAt} ms ago, fairy "
                + (app.fairyWait != FairyWait.None ? "waiting for " + app.fairyWait : app.fairyLoop.InMotion ? "moving" : "calm");

            public bool IsBuilt(string key) => app.nav.IsBuilt(key);

            public Screen BuildHidden(string key)
            {
                var s = app.nav.Make(key);
                app.nav.Add(key, s);
                s.Root.Hide();
                return s;
            }

            public void Attach(Screen s)
            {
                if (s.Root.GetParent() == null) app.pagesView.Add(s.Root);
                app.PlacePage(s);
            }

            public bool IsCurrent(Screen s) => app.nav.Current == s;

            public bool IsLive(Screen s) => app.nav.Pages.Contains(s);

            public void LoadBackground(Screen s, Action done) => app.background.Decode(s, done);
        }

        // ---- the fairy waits until the start is calm -------------------------------------------------------------------

        /// <summary>She comes after this at the latest (owner 2026-11-28: only once the start is calm).</summary>
        const long FairyWaitMs = 20_000;
        /// <summary>What the fairy waits for: Start's cards, then the pages built ahead, then a calm moment.</summary>
        enum FairyWait { None, Start, Pages, Calm }
        FairyWait fairyWait;
        /// <summary>Since when the fairy waits (<see cref="Idle.Clock"/> ms); 0 = she does not wait.</summary>
        long fairyHeldAt;
        /// <summary>When Start was loaded and when the pages were built, in ms since she waits (−1: not yet).</summary>
        long startReadyMs, pagesBuiltMs;
        /// <summary>What her arrival brings: the start's call (<see cref="Sounds.Greet"/>) or a return's (<see cref="Sounds.Call"/>).</summary>
        bool greetOnArrival, callOnArrival;
        IDisposable fairyFallback;
        CalmWatch calm;

        /// <summary>
        /// Start shows but still loads its cards (a cold start, or a return while they reload): the fairy waits outside the
        /// picture until the start is calm (owner 2026-11-28: „Navi fliegt immer noch rein und dann lägt's“ — on the Q60R
        /// she arrived with Start's cards and hovered through the pages built ahead, 100–450 ms frames): Start is loaded
        /// (<see cref="Screen.Loading"/>: every card's first answer and pictures, shown), then the pages are built ahead
        /// (<see cref="Prebuilder.PagesDone"/>: they run while she waits, the pause between two pages short), then
        /// <see cref="CalmWatch"/> sees half a second without a slow frame; at most <see cref="FairyWaitMs"/>. Then she
        /// flies in. Keys work meanwhile but do not bring her; another page releases her. Nothing changes with the fairy off.
        /// </summary>
        void HoldFairyUntilCalm()
        {
            if (fairyHeldAt != 0 || nav == null || !fairy.FairyOn || Current != nav.Start) return;
            if (!nav.Start.Loading(StartLoaded)) return;
            fairyHeldAt = Math.Max(1L, Idle.Clock());
            fairyWait = FairyWait.Start;
            startReadyMs = pagesBuiltMs = -1;
            fairy.Held = true;
            fairyFallback = MainTimer.After(FairyWaitMs, () => ReleaseFairy("timeout"));
        }

        /// <summary>Start is loaded: every page is built ahead now (the timers' later adds find them queued or built).</summary>
        void StartLoaded()
        {
            if (fairyWait != FairyWait.Start) return;
            startReadyMs = Idle.Clock() - fairyHeldAt;
            Diag.Note($"fairy: Start ready after {startReadyMs} ms");
            fairyWait = FairyWait.Pages;
            prebuilder.Add(kit.PageKeys);
            if (prebuilder.PagesDone) PagesBuilt();
        }

        /// <summary>The last page built ahead is done (<see cref="Prebuilder.OnPagesDone"/>): she waits for calm.</summary>
        void PagesBuilt()
        {
            if (fairyWait != FairyWait.Pages) return;
            pagesBuiltMs = Idle.Clock() - fairyHeldAt;
            fairyWait = FairyWait.Calm;
            if (visible) (calm ??= new CalmWatch()).Wait(() => ReleaseFairy("calm"));
        }

        /// <summary>She flies in from the side; her call comes with her (only while Navi is in front). One note with the times.</summary>
        void ReleaseFairy(string why)
        {
            if (fairyHeldAt == 0) return;
            long ms = Idle.Clock() - fairyHeldAt;
            fairyHeldAt = 0;
            fairyWait = FairyWait.None;
            calm?.Cancel();
            fairyFallback?.Dispose();
            fairyFallback = null;
            string times = $"start {(startReadyMs < 0 ? "-" : startReadyMs.ToString())}, prebuild {(pagesBuiltMs < 0 ? "-" : pagesBuiltMs.ToString())}";
            Diag.Note(why == "calm" ? $"fairy: calm after {ms} ms ({times})"
                : why == "timeout" ? $"fairy: not calm after {ms} ms ({times}), she comes anyway"
                : $"fairy: Start left after {ms} ms");
            fairy.Held = false; // behind another app her frames rest until Navi is in front (FairyLoop.Resume)
            Apps.FollowTvApps(); // once: the start is calm
            bool greet = greetOnArrival, call = callOnArrival;
            greetOnArrival = callOnArrival = false;
            if (!visible) return;
            if (greet) Sounds.Greet(); else if (call) Sounds.Call();
        }

        // ---- life cycle -------------------------------------------------------------------------------------------------

        public void Pause()
        {
            visible = false;
            EndHold(); // its key's up may never come
            Playback.PlayerScreen.Live?.Stop(); // another app in front: playback ends (and is reported) here
            fairyLoop.Pause();
            calm?.Cancel(); // measured again at the resume (a calm moment behind another app says nothing)
            pump?.Stop();
            ticker?.Stop();
            prebuilder?.Pause();
            Music.Stop();
            DevTools.Detach();
            // The page hides (its polling stops); the service keeps the API.
            nav?.Stopped();
            Trim();
            pausedAt = Math.Max(1L, Idle.Clock());
            Ui.PauseLater(true); // calm steps (disposals, binds) wait for the resume
            WriteUiState();
            Task.Run(FlushConfig);
            PluginRegistry.PauseWatch(); // no looks at config.json/secrets.json behind another app
            Glow.Remember(dataDir); // for the next start's Glow.Warm
            Diag.Note("paused");
        }

        /// <summary>
        /// Navi is in front again (also right after the start). Only the page that really shows runs OnShow, with the
        /// background of now (no 3 s crossfade from the one left behind).
        /// </summary>
        public void Resume()
        {
            visible = true;
            bool longAway = pausedAt != 0 && Idle.Clock() - pausedAt >= DropSparesAfterMs;
            pausedAt = 0;
            Idle.Touch();
            pump?.Start();
            PluginRegistry.ResumeWatch(); // one look at once for what the service wrote meanwhile
            DevTools.Attach(); // Einstellungen → System → Entwicklung (the performance overlay while it is on)
            // The player still shows (it outlived a pause): the app's layers keep resting under it (its end brings them back).
            bool player = Playback.PlayerScreen.Active;
            if (!player)
            {
                HoldFairyUntilCalm(); // Start reloads its cards: she waits (a warm return with Start loaded: nothing changes)
                if (fairyWait == FairyWait.Calm) (calm ??= new CalmWatch()).Wait(() => ReleaseFairy("calm"));
                fairyLoop.Resume();
                if (nav != null)
                {
                    ticker.Start();
                    prebuilder.Resume();
                    if (longAway) DropAhead();
                    BuildAheadAgain();
                    background.Load(fade: false);
                    nav.Started();
                    if (Current == nav.Start) Music.OnStart();
                    AskProfile();
                }
                // Back from the player or another app: progress, "Weiterschauen" and the next episode are asked again.
                MediaRepo.AfterPlayback();
                // The fairy greets when Navi comes back to the front (at most every 10 minutes), with her arrival while she waits.
                if (fairyHeldAt != 0) callOnArrival = true; else Sounds.Call();
            }
            else fairyLoop.Resume(); // held by the player: no frames until it ends
            Ui.PauseLater(false);
            WriteUiState();
            CheckPairing();
            Diag.Note("resumed");
            // A playback the API asked for while Navi was behind it opens now.
            var play = deferredPlay;
            deferredPlay = null;
            if (play != null && Idle.Clock() - deferredPlayAt < DeferredPlayMs) play();
        }

        /// <summary>Every page's views built ahead go (disposed in calm steps); <see cref="BuildAheadAgain"/> makes them again.</summary>
        void DropAhead()
        {
            foreach (var s in nav.Pages) s.DropAhead();
            Diag.Note("ahead: dropped after " + DropSparesAfterMs / 60_000 + "+ min behind another app");
        }

        /// <summary>The app ends (Exit, the TV's task manager): the service must not think Navi is shown.</summary>
        public void Terminate()
        {
            uiState.Final(UiStateJson(running: false)); // the process ends right after
            FlushConfig();
        }

        /// <summary>A config change still waiting for its write goes to the disk now (the process may end).</summary>
        static void FlushConfig()
        {
            try { if (PluginRegistry.Ready) PluginRegistry.Config.Flush(); }
            catch (Exception e) { Diag.Note("config flush: " + e.Message); }
        }

        /// <summary>
        /// Navi went behind another app (or the player): every page's pictures go but Start's, and every background but the
        /// shown one and Start's, so coming back to Start stays instant; the repositories' answers go too (Android drops
        /// them when the box runs short of memory behind another app: a Tizen app gets no such level while it waits in the
        /// background). Pages load and ask again when they show. The views built ahead stay (they hold no pictures): after
        /// a film the next details open at once, and after a short round trip every page too; after a long one
        /// (<see cref="DropSparesAfterMs"/>) they go at the return and are built again in idle time.
        /// </summary>
        void Trim()
        {
            if (nav == null) return;
            int before = bgView.CachedCount;
            foreach (var s in nav.Pages)
                if (s != nav.Start) s.DropPictures();
            background.Trim(nav.Start);
            MediaRepo.Trim();
            MusicRepo.Trim();
            LiveTvRepo.Trim();
            Diag.Note($"trim: backgrounds {before} → {bgView.CachedCount}, data caches dropped");
        }

        // ---- the player ------------------------------------------------------------------------------------------------

        /// <summary>
        /// Navi's video player (<see cref="Playback.PlayerScreen"/>) lies over the app in a layer of its own, the TV's video
        /// plane under the window's transparent background (the player sets it). While it shows, the app rests as behind
        /// another app (Android stops MainActivity under its PlayerActivity): pages, chrome and fairy hidden and still,
        /// prebuilding and the ticker paused, pictures trimmed. When it ends they come back, and the page shows again
        /// (what was played is asked anew).
        /// </summary>
        void AttachPlayer()
        {
            Playback.PlayerScreen.Rest = on =>
            {
                if (on)
                {
                    Music.Stop();
                    root.Hide();
                    fairyLoop.Hold(true); // hides her too
                    ticker?.Stop();
                    prebuilder?.Pause();
                    nav?.Stopped();
                    Trim();
                    WriteUiState();
                    return;
                }
                root.Show();
                Idle.Touch();
                fairyLoop.Hold(false);
                if (visible && nav != null)
                {
                    ticker.Start();
                    prebuilder.Resume();
                    background.Load(fade: false);
                    nav.Started();
                    // After a film on Start its music comes back (as after another app, Resume).
                    if (Current == nav.Start) Music.OnStart();
                }
                MediaRepo.AfterPlayback();
                WriteUiState();
            };
            // The TV's facts for the player's decoder tables, read ahead (Android warms its caps 5 s after the start).
            MainTimer.After(5000, Playback.PlayerScreen.Warm);
        }

        // ---- the pointer (a mouse or a touch screen) --------------------------------------------------------------------

        /// <summary>
        /// One empty view over everything catches the pointer's signals (DALi delivers them only to views that connect
        /// them; it draws nothing) and hands them to <see cref="Pointer"/>.
        /// </summary>
        void AttachPointer()
        {
            pointer = new Pointer(PointerItems, () => focused, SetFocus, Press, () => Press("XF86Back"));
            pointerLayer = new Layer();
            win.AddLayer(pointerLayer);
            var catcher = Box();
            pointerLayer.Add(catcher);
            catcher.HoverEvent += (s, e) =>
            {
                Ui.Safe("hover", () => OnHover(e.Hover));
                return true;
            };
            void OnHover(Hover h)
            {
                if (h.GetPointCount() == 0) return;
                var state = h.GetState(0);
                if (state == PointStateType.Leave || state == PointStateType.Interrupted) return;
                using (var p = h.GetScreenPosition(0))
                {
                    float x = p.X, y = p.Y;
                    PointerInput(() => pointer.Hover(x, y));
                }
            }
            catcher.TouchEvent += (s, e) =>
            {
                Ui.Safe("touch", () => OnTouch(e.Touch));
                return true;
            };
            void OnTouch(Touch t)
            {
                if (t.GetPointCount() == 0) return;
                var state = t.GetState(0);
                bool secondary = t.GetMouseButton(0) == MouseButton.Secondary;
                using (var p = t.GetScreenPosition(0))
                {
                    float x = p.X, y = p.Y;
                    if (state == PointStateType.Down) PointerInput(() => pointer.Press(x, y, secondary));
                    else if (state == PointStateType.Up) PointerInput(() => pointer.Release(x, y));
                    else if (state == PointStateType.Interrupted) pointer.Cancel();
                }
            }
            catcher.WheelEvent += (s, e) =>
            {
                var w = e.Wheel;
                int dir = w.Direction, z = w.Z;
                Ui.Safe("wheel", () => PointerInput(() => pointer.Wheel(dir, z)));
                return true;
            };
        }

        /// <summary>The pointer counts like a key (the fairy wakes, the idle time starts again); nothing over the player.</summary>
        void PointerInput(Action a)
        {
            if (!visible || nav == null || Playback.PlayerScreen.Active) return;
            Idle.Touch();
            fairyLoop.Wake();
            a();
        }

        /// <summary>What the pointer may focus, in drawing order: the page's items, the header's tools.</summary>
        void PointerItems(List<IFocusItem> into)
        {
            if (nav == null) return;
            Current.Focusables(into);
            kit.Focusables(into);
        }

        /// <summary>
        /// Developer (LocalServer POST /pointer; the preview has no pointer): {"action":"move"|"down"|"up"|"click"|"wheel",
        /// "x","y","button":"right","dir","z"} through the same path as DALi's signals. An error text, or null.
        /// </summary>
        string PointerCommand(Dictionary<string, object> o)
        {
            float x = (float)o.Num("x"), y = (float)o.Num("y");
            bool right = o.Str("button") == "right";
            switch (o.Str("action"))
            {
                case "move": PointerInput(() => pointer.Hover(x, y)); return null;
                case "down": PointerInput(() => pointer.Press(x, y, right)); return null;
                case "up": PointerInput(() => pointer.Release(x, y)); return null;
                case "click": PointerInput(() => { pointer.Press(x, y, right); pointer.Release(x, y); }); return null;
                case "wheel": PointerInput(() => pointer.Wheel(o.Int("dir"), o.Int("z"))); return null;
                default: return "action: move, down, up, click or wheel";
            }
        }

        // ---- installed apps -------------------------------------------------------------------------------------------

        /// <summary>Apps installed, removed or updated while Navi lives for weeks: the app lists refresh (Android's package receiver).</summary>
        void ListenToPackages()
        {
            void Changed(object s, Tizen.Applications.PackageManagerEventArgs e)
            {
                if (e.State != Tizen.Applications.PackageEventState.Completed) return;
                Ui.Post(Apps.Changed);
            }
            try
            {
                Tizen.Applications.PackageManager.InstallProgressChanged += Changed;
                Tizen.Applications.PackageManager.UninstallProgressChanged += Changed;
                Tizen.Applications.PackageManager.UpdateProgressChanged += Changed;
            }
            catch (Exception e) { Diag.Note("packages: " + e.Message); }
        }

        // ---- the background service (API: its commands arrive in Commands) --------------------------------------------

        /// <summary>Shows the oldest open pairing request (read from secrets.json on a worker thread) on its own page.</summary>
        internal void CheckPairing()
        {
            Task.Run(async () =>
            {
                await Services.Ready;
                List<ApiStore.PairRequest> open;
                try { open = ApiStore.PendingPairs(); }
                catch (Exception e) { Diag.Note("pair: " + e.Message); return; }
                if (open.Count == 0) return;
                Ui.Post(() =>
                {
                    if (nav == null || Current is PairScreen p && p.Busy) return;
                    Open(Routes.Pair(open[0].Id));
                });
            });
        }

        /// <summary>
        /// ui.json for the service (navi_get_state, "in front?"; the player's short state as it started, for when the UI does
        /// not answer): written when it changed, off the UI thread.
        /// </summary>
        void WriteUiState() => uiState?.Write(UiStateJson(running: true));

        /// <summary>[v]'s description changed without a key (data arriving under the focus): the state follows if it is focused.</summary>
        public void DescriptionChanged(View v)
        {
            if (focused != null && focused.View == v) WriteUiState();
        }

        string UiStateJson(bool running)
        {
            string text = "";
            try { text = Ui.Description(focused?.View); } catch { }
            var page = Current;
            return Json.Write(new Dictionary<string, object>
            {
                ["running"] = running, ["visible"] = running && visible, ["screen"] = page?.Key ?? "", ["focused"] = text,
                ["player"] = running ? Playback.PlayerScreen.Live?.Remote.State(brief: true) : null,
            });
        }
    }
}
