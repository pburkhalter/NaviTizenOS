using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// Navi on the TV (Android's MainActivity): the window's views (background, pages, the header's tools, the fairy),
    /// keys and the pointer, the life cycle and what the pages ask of it (<see cref="IPageHost"/>). The page stack is the
    /// <see cref="Navigator{P}"/>'s, the picture behind it the <see cref="BackgroundController"/>'s, building ahead the
    /// <see cref="Prebuilder"/>'s, the pages and the tools the <see cref="DesignKit"/>'s, the fairy's frames
    /// <see cref="FairyLoop"/>'s. Tizen has no focus manager: the window's focus lives here (<see cref="Focused"/>) and
    /// moves by Android's rules (<see cref="FocusFinder"/>). Commands of the background service
    /// (the API) arrive through AppControl (Program) or the MessagePort "navi.ui" and run in <see cref="Commands"/>;
    /// data/ui.json tells the service what is shown. UI thread.
    /// </summary>
    sealed partial class App : IPageHost, IFocusHost
    {
        /// <summary>The running app (UI thread), for the commands of the API and the developer server.</summary>
        public static App Live { get; private set; }

        /// <summary>Prebuilding waits this long after a key (and while the fairy flies or the warm-up waits for Start or for calm).</summary>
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
        DesignKit kit;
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
            Diag.CountCosts(); // the preview: every section also by its estimated cost on the Q60R (/diag tvCost)
#if PREVIEW
            // The Mac preview runs 3–5× faster than the Q60R: NAVI_SLOW_MS (scripts/preview.sh) lowers the threshold so its
            // slowUi lists what the TV's would (docs/measure.md → Slow UI-thread sections).
            if (double.TryParse(Environment.GetEnvironmentVariable("NAVI_SLOW_MS"), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var slow) && slow > 0) Navi.Core.Util.UiGuard.SlowMs = slow;
#endif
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
                Task.Run(() => RoundPictures.Init(data)), // pictures' corners baked or DALi's mask, before the first picture
                Task.Run(I18n.Load)); // UI texts, before any page is built
            Task.Run(Basics.Warm);
            JitWarm.Start(); // Navi's own code compiled on a worker before the pages built ahead and the first answers need it
            shapesWarm = Task.Run(Shapes.Warm); // the shapes of earlier runs known in memory: their first use asks no disk
            SearchRepo.Warm(data); // Suche's recent searches, read before its page is built ahead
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
            Apps.ServeRepo(); // the Apps page's list (Navi.Core's AppsRepo) from the TV's apps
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
            kit = Kits.For(th);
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
            prebuilder = new Prebuilder(new Prebuild(this)) { OnPagesDone = () => warmup.PagesBuilt() };
            warmup = new StartWarmup(() => prebuilder, () => kit.PageKeys, WarmedUp);
            NotifyBell.StartBusy = () => warmup.Busy; // the bell's list is built ahead once the start is calm
            nav = new Navigator<Screen>(new PageDisplay(this), CreateScreen, d => Nav.Available(d, PluginRegistry.Config));
            nav.Begin(kit.Start(this));
            // Start opens with nothing selected, unless its layout has a primary action focused (Android's startFocused).
            if (nav.Start.StartFocused) FocusIn(nav.Start); else Park();
            ApplyFairyConfig(cfg);
            // Start's cards first, then the pages built ahead (with the fairy off too); until then the fairy waits, and her
            // call comes with her.
            WarmUpStart();
            if (fairy.Held) greetOnArrival = true; else if (visible) Sounds.Greet();
            // This TV's music app (Spotify's id) once the warm-up ended (WarmedUp), or a moment after the start without
            // one: listing every installed app costs the TV's CPU while the cards come in.
            if (!warmup.Running) MainTimer.After(3000, AppsAfterStart);
            cfg.OnChange(this, ConfigChanged);
            if (visible) { ticker.Start(); nav.Started(); }
            else prebuilder.Pause();
            // First start: the setup wizard (P26); also after a restart the wizard asked for (a language change, setup.resume).
            if (!cfg.SetupDone || cfg.SetupResume.Length > 0) Ui.Post(() => { if (nav != null && nav.Current == nav.Start) nav.Open(Routes.Wizard); });
            if (visible) AskProfile();
            YouTubeApp.Warm(); // web trailers (E4): whether the TV's YouTube app is there
            Diag.Mark("pages built");
            // The glows the pages used last time, ready on a worker before a first focus asks (Android d6086e8).
            shapesWarm?.ContinueWith(_ => Glow.Warm(dataDir), TaskScheduler.Default);
            // Build the pages in idle time, so their first opening does not stall: Ansehen first (most used, heaviest), every
            // other page later, then what each page opens next (the views: the Prebuilder queues them after the pages).
            // While Start loads they wait for it, then come all at once (StartWarmup; Prebuild.Busy). Tizen builds
            // Einstellungen too: on the Q60R its first opening was the slowest key.
            var keys = kit.PageKeys;
            MainTimer.After(700, () => prebuilder.Add(keys.Take(1)));
            MainTimer.After(3000, () => prebuilder.Add(keys.Skip(1)));
        }

        /// <summary>The kit's page for [key], else a subpage (wizard, phone page, setup, pairing).</summary>
        Screen CreateScreen(string key) => kit.ScreenFor(this, key) ?? Subpages.Create(this, key);

        /// <summary>
        /// A setting changed (settings, the API, the phone page, the other process): the fairy, the destinations and the
        /// sounds follow at once, and Start's layout (`ui.startStyle`).
        /// </summary>
        void ConfigChanged()
        {
            var cfg = PluginRegistry.Config;
            ApplyFairyConfig(cfg);
            ApplyNav();
            Sounds.LoadSettings(cfg);
            if (!Sounds.MusicOn) Music.Stop();
            FollowProfiles();
            if (nav != null && !Navi.Start.StartStyles.Fits(nav.Start)) SwapStart();
        }

        /// <summary>
        /// Start in another layout (Android's StartStyles swaps them inside one page): the kit makes the new Start, it takes
        /// the old one's place (in front without a fade when that showed), and the old one goes in a calm step.
        /// </summary>
        void SwapStart()
        {
            bool shown = nav.Current == nav.Start;
            warmup.Left(); // nobody waits for the old Start's cards any more
            var old = nav.ReplaceStart(kit.Start(this));
            if (old == null) return;
            if (shown)
            {
                if (nav.Start.StartFocused) FocusIn(nav.Start); else Park();
                background.Load(fade: false);
            }
            Diag.Note("start: layout " + PluginRegistry.Config.StartStyle);
            Ui.Later(() => { Drop(old); return false; });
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
        public DesignKit Kit => kit;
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

        public void RefreshBackground(bool rest = false) => background?.Load(fade: true, rest: rest);

        public void WarmBackground(string art) { if (art != null) background?.Warm(art); }

        public void BuildAhead(Screen page) => prebuilder?.AddAhead(page);

        /// <summary>The prebuilder has work queued (/perf: tools/measure.py waits until every page and view is built ahead).</summary>
        public bool Prebuilding => prebuilder != null && !prebuilder.Idle;

        /// <summary>/perf: the prebuilder's queue and why it waits.</summary>
        public string PrebuildState => prebuilder?.State;

        /// <summary>/perf: every built page (its key) and its root (the views each page holds, built ahead or shown).</summary>
        public IEnumerable<(string key, View root)> BuiltPages => nav == null ? Enumerable.Empty<(string, View)>() : nav.Pages.Select(s => (s.Key, s.Root));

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
            // Every start Navi makes counts for the Apps page („Zuletzt geöffnet“, Start's app used last).
            AppsRepo.Launched(appId);
            if (LiveTvRepo.ForApp(appId) != null && LiveTv(from, lt => lt.ResumeLive())) return;
            Music.Stop();
            DashTo(from);
            if (!Apps.Launch(appId)) Toast(T("error.app_not_found", appId));
        }

        public void PlayChannel(TvChannel c, View from, TvProgram program = null)
        {
            // A channel starts the operator's app: its launch counts too (Android: „a channel in the operator's app“).
            var app = LiveTvRepo.Plugin()?.AppPackage;
            if (!string.IsNullOrEmpty(app)) AppsRepo.Launched(app);
            LiveTv(from, lt => lt.Play(c, program));
        }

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

        /// <summary>The API's foreground page [key] (Omni) over the page shown: Back returns to it (Android's nav.open).</summary>
        internal void Present(string key)
        {
            if (nav == null) return;
            Playback.PlayerScreen.Live?.Stop();
            Wake();
            nav.Open(key, Navigator.Focus.Default);
        }

        /// <summary>Start with nothing selected, like the Menu key on Android (the API's navigate home): the fairy greets.</summary>
        internal void Home()
        {
            if (nav == null) return;
            Playback.PlayerScreen.Live?.Stop();
            Wake();
            if (nav.Current != nav.Start) GoHome();
            if (nav.Start.StartFocused) FocusIn(nav.Start); else Park();
            // The fairy greets (at most every 10 minutes), with her arrival while Start still loads.
            if (fairy.Held) callOnArrival = true; else Sounds.Call();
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
                app.prebuilder?.Flush(p); // the parts of its build still waiting (Basics.Ahead) first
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
                if (p != app.nav?.Start) app.warmup?.Left();
                if (!first && animate) Sounds.Play(back ? "back" : "page");
                if (p == app.nav?.Start && app.visible) Music.OnStart(); else Music.Stop();
                if (!first) app.background.Load(fade: animate);
                // What it opens of other keys (Einstellungen: the wizard, 217 views in the key's frame when made there).
                foreach (var k in p.Opens)
                {
                    // Built already: its own steps again (the wizard's go after ten minutes unused, DropStale).
                    var built = app.nav.BuiltPage(k);
                    if (built != null) app.prebuilder?.AddAhead(built); else app.prebuilder?.Add(new[] { k });
                }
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
            /// A key came in the last second, the fairy flies, or the start's warm-up waits for Start's cards (the steps would
            /// compete with their binds and pictures on the TV's UI thread; with the fairy off too, Android 1f2ae65) or for
            /// calm (nothing new starts while it is measured). While she waits for the pages built ahead they come in a hurry.
            /// </summary>
            public bool Busy => Idle.Clock() - Idle.LastKeyAt < BusyAfterKeyMs || app.fairyLoop.InMotion || app.warmup.Busy;

            public bool Hurry => app.warmup.Hurry;

            public string BusyWhy => $"key {Idle.Clock() - Idle.LastKeyAt} ms ago, "
                + (app.warmup.Waiting.Length > 0 ? "warm-up: " + app.warmup.Waiting : "fairy " + (app.fairyLoop.InMotion ? "moving" : "calm"));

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
    }
}
