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
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Start
{
    /// <summary>
    /// The full-screen Start („Vollbild“, Android's ui/start/SpotlightStart.kt, d9e6c57 and 1f2ae65), the same in every
    /// design (<see cref="StartStyles"/>) and always in Fokus's dark tokens (<see cref="StartStyles.SpotlightTheme"/>): the
    /// last-used content on the whole screen (<see cref="SpotlightSummaries"/>: Filme and Serien lead with what was watched
    /// last, Live-TV, Musik, Spielen), its kind, title and one line, and one primary button (Abspielen, Weiter ansehen, Folge
    /// starten, Live ansehen, Weiterhören, Zur Konsole wechseln …). Left/Right step through the slides (page dots at the
    /// bottom; the picture crossfades, the words slide 22 px), Up reaches the top menu of the areas, the header's tools (the
    /// pages' geometry: search, settings, profile, divider, the time over the date), Back toggles between the menu and the
    /// content. A menu entry that gains the focus shows its area's slide; Down returns to the content. Start opens with the
    /// button focused (<see cref="StartFocused"/>).
    ///
    /// Tizen: Android blurs an album's backdrop once on its decoding worker; API 5 has no blur, so it is the cover decoded
    /// tiny and stretched (<see cref="SpotlightWallpaper"/>). Every view is made with the page; a slide binds texts,
    /// pictures and visibility, and its crossfade is one animation (the buttons a second one: out, rebound, in). Start is
    /// loaded (<see cref="Loading"/>, the start's warm-up) once every slide's source answered and the shown picture is drawn.
    ///
    /// Extension point for the Apps page (wave 5a): its `apps` destination joins <see cref="Keys"/> and <see cref="Areas"/>
    /// once it is a top-level destination (<see cref="AppsTopLevel"/>), its slide's source is
    /// <c>SpotlightSummaries.Source("apps")</c>, its button opens the app (<see cref="AppOpen"/> + the app's id,
    /// <see cref="IPageHost.Launch"/>), „Alle Apps ›“ is the extra button (<see cref="BindExtra"/>). Android's three small
    /// banners of recent apps (b5, `SummaryAction.Tile`) are <see cref="AppTile"/>s right of it (<see cref="BindMinis"/>).
    /// </summary>
    sealed class SpotlightStart : Screen
    {
        static readonly string[] WatchKeys = { "movies", "series", "live" };
        /// <summary>Android's AppsSummary.OPEN: a button that opens an app (the Apps wave's slide).</summary>
        const string AppOpen = "app:";
        const string Apps = "apps";
        const float Margin = 96f, ActionH = 66f, ActionBottom = 164f;
        /// <summary>Android's HeaderTool geometry (the pages' header).</summary>
        const float ToolR = 24f, ToolPitch = 50f, ToolY = 72f, DividerGap = 22f, DividerTop = 58f, DividerH = 28f, DividerW = 2f,
            ClockTop = 40f, ClockH = 64f;
        /// <summary>The crossfade (Android: 260 ms, the words swapped at its middle).</summary>
        const int SlideMs = 260, HalfMs = 130;

        readonly Theme th;
        readonly FixedLayer layer = new FixedLayer();
        readonly View walls = new View(), words = new View();
        readonly FixedLayer buttons = new FixedLayer();
        readonly SpotlightWallpaper[] images;
        readonly SpotlightCaption[] captions;
        readonly FButton action, extra;
        /// <summary>The Apps slide's small tiles of the apps used last (b5, „Ebenfalls zuletzt“) and their line; made with the page.</summary>
        readonly AppTile[] minis = new AppTile[AppsSummary.Minis];
        readonly BaselineText minisLabel;
        const float MiniW = 192f, MiniH = 108f, MiniGap = 16f;
        float minisBase;
        readonly DateClock clock;
        readonly View divider;
        readonly SpotlightDots dots;
        readonly Dictionary<string, LinkPill> menu = new Dictionary<string, LinkPill>();
        readonly Dictionary<string, DestinationSummary> summaries = new Dictionary<string, DestinationSummary>();
        readonly HeaderTool search, settings, profile;
        /// <summary>The bell (owner 2026-12-04: first of the tools, on this header too); its list is the design's (<see cref="DesignKit.Notifications"/>).</summary>
        readonly BellTool bell;
        readonly SummaryPoller poller;
        List<string> enabledKeys;
        string mediaAccount = "";
        bool demo;
        List<string> slides = new List<string>();
        string selected, menuArea, displayedKey;
        DestinationSummary displayed;
        int front;
        bool visible, initialSelection = true;
        /// <summary>The slide's crossfade and the buttons' swap (one animation each, reused).</summary>
        Animation slideAnim, buttonAnim;
        int slideFrom = -1;
        /// <summary>The buttons fade out, are bound to this, then fade in (null: no swap under way).</summary>
        DestinationSummary buttonNext;
        bool buttonIn;
        IDisposable clockTick;
        Action whenLoaded;
        bool checkQueued;
        /// <summary>DALi draws what is ready in its next update: the loaded check runs after that (Klar's Start: the same).</summary>
        const int DrawnMs = 40;

        public SpotlightStart(IPageHost host, Theme skin) : base(host)
        {
            th = StartStyles.SpotlightTheme();
            demo = PluginRegistry.Config?.Demo ?? false;
            float m = th.Px(Margin);
            Ui.TopLeftPlaced(walls);
            walls.Size2D = new Size2D(Ui.W, Ui.H);
            Ui.TopLeftPlaced(words);
            words.Size2D = new Size2D(Ui.W, Ui.H);
            layer.Add(walls);
            layer.Add(words);
            images = new[] { new SpotlightWallpaper(th), new SpotlightWallpaper(th) };
            captions = new[] { new SpotlightCaption(th), new SpotlightCaption(th) };
            foreach (var i in images) { i.OnPicture = LoadChanged; walls.Add(i); }
            foreach (var c in captions) words.Add(c);
            images[1].Opacity = 0f;
            captions[1].Opacity = 0f;
            layer.Add(buttons);

            float ah = th.Px(ActionH), ay = Ui.H - th.Px(ActionBottom) - ah;
            action = buttons.Item(new FButton(th, "", "play_fill"), m, ay, th.Px(200f), ah);
            action.Ok = Perform;
            extra = buttons.Item(new FButton(th, "", null), m, ay, th.Px(200f), ah);
            extra.Hide();
            extra.Ok = () => Host.Navigate(displayedKey == Apps ? Apps : "live");
            minisBase = ay + ah - th.Px(MiniH) - th.Px(14f);
            minisLabel = buttons.Text(th.Px(20f), th.Muted, 500, 0f, minisBase, th.Px(400f), text: T("apps.also"));
            minisLabel.Hide();
            for (int i = 0; i < minis.Length; i++)
            {
                var tile = minis[i] = buttons.Item(new AppTile(th), m, ay + ah - th.Px(MiniH), th.Px(MiniW), th.Px(MiniH));
                tile.Ok = () => { if (tile.Item != null) Host.Launch(tile.Item.Id, tile); };
                tile.Hide();
            }
            var row = new FocusItem[] { action, extra }.Concat(minis).ToArray();
            for (int i = 0; i < row.Length; i++)
            {
                int at = i;
                row[i].Keys = k =>
                {
                    switch (k)
                    {
                        case "Up": return FocusMenu();
                        case "Left":
                            if (at > 0 && row[at - 1].Visibility) Focus(row[at - 1]); else Move(-1);
                            return true;
                        case "Right":
                            if (at + 1 < row.Length && row[at + 1].Visibility) Focus(row[at + 1]); else Move(1);
                            return true;
                        case "Down": return true;
                        default: return false;
                    }
                };
            }

            dots = new SpotlightDots(th);
            layer.Add(dots);
            dots.Size2D = new Size2D(Ui.W, Ui.H);

            foreach (var key in Areas)
            {
                var d = Nav.Get(key);
                var item = layer.Item(new LinkPill(th, d?.Title() ?? key, 27f), m - th.Px(12f), th.Px(45f), th.Px(100f), th.Px(52f));
                var k = key;
                item.Ok = () => Host.Navigate(k);
                item.FocusChanged += (_, on) =>
                {
                    if (!on) return;
                    menuArea = k;
                    if (k != AreaOf(displayedKey)) ShowSlide(ScrollKey(k), 0);
                };
                item.Keys = x => x == "Down" && ReturnToContent();
                menu[key] = item;
            }

            // The pages' header geometry (HeaderTool): the tools, the divider and the clock stand as on every page.
            float r = th.Px(ToolR);
            clock = layer.Put(new DateClock(th), 0f, th.Px(ClockTop), th.Px(10f), th.Px(ClockH));
            divider = layer.Put(new View { BackgroundColor = Colors.C((th.Muted & 0xFFFFFF) | 0x80000000u) }, 0f, th.Px(DividerTop), th.Px(DividerW), th.Px(DividerH));
            search = layer.Item(new HeaderTool(th, HeaderTool.Search, T("topbar.search")), 0f, th.Px(ToolY) - r, 2 * r, 2 * r);
            settings = layer.Item(new HeaderTool(th, HeaderTool.Settings, T("settings.title")), 0f, th.Px(ToolY) - r, 2 * r, 2 * r);
            profile = layer.Item(new HeaderTool(th, HeaderTool.Profile, T("profile")), 0f, th.Px(ToolY) - r, 2 * r, 2 * r);
            bell = layer.Item(new BellTool(th), 0f, th.Px(ToolY) - r, 2 * r, 2 * r);
            foreach (var t in new FocusItem[] { bell, search, settings, profile }) t.Keys = x => x == "Down" && ReturnToContent();
            search.Ok = () => Host.Open("search");
            settings.Ok = () => Host.Navigate("settings");
            profile.Ok = () => { if (MediaRepo.Ready()) Host.Open("profile"); else Host.Kit.OpenServices(Host); };
            clock.WidthChanged = PlaceTools;
            clock.Update();
            if (clock.TextWidth > 0) PlaceTools(clock.TextWidth);

            poller = new SummaryPoller((key, s) =>
            {
                if (s == null) summaries.Remove(key); else summaries[key] = s;
                if (visible) Update();
            }, sourceShown: host.StepAside, sources: SpotlightSummaries.Source)
            {
                OnAnswer = () => { if (visible) Update(); LoadChanged(); },
            };
            PluginRegistry.Config?.OnChange(this, () => { if (visible) Configure(); });
            ShowSlide(null, 0);
            Configure();
        }

        public override string Key => Nav.Start;
        public override View Root => layer;
        public override bool Fullscreen => true;
        public override bool StartFocused => true;
        public override IFocusItem DefaultFocus() => action;

        /// <summary>The Apps page is a destination of its own (wave 5a): its area and slide join.</summary>
        static bool AppsTopLevel => Nav.Get(Apps) is Destination d && d.Parent == null;

        /// <summary>The slides' keys, in their order (the one watched last leads, <see cref="Update"/>).</summary>
        static IEnumerable<string> Keys => WatchKeys.Concat(new[] { "music", "play" }).Concat(AppsTopLevel ? new[] { Apps } : new string[0]);

        /// <summary>The top menu's areas.</summary>
        static IEnumerable<string> Areas => new[] { Nav.Watch, "music", "play" }.Concat(AppsTopLevel ? new[] { Apps } : new string[0]).Concat(new[] { "home" });

        static void Focus(IFocusItem item) { if (item != null) Basics.RequestFocus(item); }

        /// <summary>The divider and the tools for a clock text [w] wide, as the pages' header places them.</summary>
        void PlaceTools(float w)
        {
            float right = Ui.W - th.Px(Margin), gap = th.Px(DividerGap), r = th.Px(ToolR), cy = th.Px(ToolY);
            Basics.Frame(clock, right - w, th.Px(ClockTop), w, th.Px(ClockH));
            clock.Laid(w);
            float divX = right - w - gap;
            divider.Position2D = new Position2D((int)divX, (int)th.Px(DividerTop));
            float last = divX - gap - r;
            layer.Move(profile, last - r, cy - r);
            layer.Move(settings, last - th.Px(ToolPitch) - r, cy - r);
            layer.Move(search, last - 2 * th.Px(ToolPitch) - r, cy - r);
            layer.Move(bell, last - 3 * th.Px(ToolPitch) - r, cy - r);
        }

        // ---- the page's life ---------------------------------------------------------------------------------------------

        public override bool Loading(Action whenLoaded)
        {
            if (Loaded()) return false;
            this.whenLoaded = whenLoaded;
            return true;
        }

        /// <summary>Every slide's source answered once and the shown picture is drawn (or there is none).</summary>
        bool Loaded() => poller.Answered && images[front].Loaded;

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

        public override void OnOpen()
        {
            initialSelection = true;
            menuArea = null;
        }

        public override void OnShow()
        {
            visible = true;
            // The design's bell behaviour exists once the shell decorated its window (after this page was built).
            Host.Kit?.Notifications?.AddBell(bell);
            ProfileInitial();
            Configure();
            poller.OnShow();
            Tick();
        }

        public override void OnHide()
        {
            visible = false;
            poller.OnHide();
            clockTick?.Dispose();
            clockTick = null;
            EndAnimations();
        }

        /// <summary>The minute: the time, then again at the next full minute.</summary>
        void Tick()
        {
            clock.Update();
            clockTick?.Dispose();
            clockTick = MainTimer.After(60_000L - Clock.NowMs % 60_000L, () => { if (visible && layer.HasBody()) Tick(); });
        }

        /// <summary>Back: from the button to the menu, from the menu (or a tool) back to the content.</summary>
        public override bool OnBack() => Host.Focused == action ? FocusMenu() : ReturnToContent();

        public override void DropPictures()
        {
            if (visible) return;
            foreach (var i in images) i.Clear();
            displayed = null;
        }

        /// <summary>The profile tool: the active profile's initial while there are several, else the person glyph.</summary>
        void ProfileInitial()
        {
            var p = Profiles.Known;
            var active = Profiles.Active();
            var f = p.Count < 2 ? null : p.FirstOrDefault(x => x.Account.Id == active);
            var name = f == null ? "" : (f.Guest ? T("profiles.guest") : f.Account.Name).Trim();
            profile.Initial = name.Length == 0 ? "" : name.Substring(0, 1).ToUpperInvariant();
        }

        // ---- slides --------------------------------------------------------------------------------------------------------

        /// <summary>The areas and slides that exist now (`ui.navHide`, the plugins); another library account or demo starts over.</summary>
        void Configure()
        {
            var cfg = PluginRegistry.Config;
            if (cfg == null) return;
            float x = th.Px(Margin) - th.Px(12f);
            foreach (var kv in menu)
            {
                var d = Nav.Get(kv.Key);
                bool on = d != null && Nav.Available(d, cfg);
                if (!on) { if (kv.Value.Focused) Focus(action); kv.Value.Hide(); continue; }
                float w = kv.Value.WantedWidth;
                kv.Value.SetSize((int)Math.Ceiling(w + 2 * kv.Value.Pad), kv.Value.ViewH);
                layer.Move(kv.Value, x, th.Px(45f));
                kv.Value.Show();
                x += w + th.Px(12f);
            }
            var allowed = Keys.Where(k => Nav.Get(k) is Destination d && Nav.Available(d, cfg)).ToList();
            var account = MediaRepo.Library()?.Account ?? "";
            bool changedSource = account != mediaAccount || demo != cfg.Demo;
            if (enabledKeys == null || !allowed.SequenceEqual(enabledKeys) || changedSource)
            {
                enabledKeys = allowed;
                mediaAccount = account;
                demo = cfg.Demo;
                if (changedSource) { summaries.Clear(); initialSelection = true; }
                else foreach (var k in summaries.Keys.ToList()) if (!allowed.Contains(k)) summaries.Remove(k);
                poller.SetKeys(allowed);
            }
            Update();
        }

        /// <summary>The slides in order: what was watched last first (its <see cref="DestinationSummary.ResumeRank"/>), then the rest.</summary>
        void Update()
        {
            string first = null;
            int best = int.MaxValue;
            foreach (var k in WatchKeys)
                if (summaries.TryGetValue(k, out var s) && s.ResumeRank < best) { best = s.ResumeRank; first = k; }
            var available = Keys.Where(k => summaries.ContainsKey(k)).ToList();
            slides = first == null ? available : new[] { first }.Concat(available.Where(k => k != first)).ToList();
            if (initialSelection && (first != null && summaries[first].ResumeRank == 0 || poller.Answered))
            {
                selected = slides.FirstOrDefault();
                initialSelection = false;
            }
            else if (selected == null || !slides.Contains(selected)) selected = slides.FirstOrDefault();
            var area = menuArea;
            var key = area == null ? selected
                : displayedKey != null && slides.Contains(displayedKey) && AreaOf(displayedKey) == area ? displayedKey
                : ScrollKey(area);
            ShowSlide(key, 0);
        }

        string ScrollKey(string area) => slides.FirstOrDefault(k => AreaOf(k) == area) ?? area;

        static string AreaOf(string key) => key == null || WatchKeys.Contains(key) ? Nav.Watch : key;

        void Move(int step)
        {
            if (slides.Count == 0) return;
            if (Host.Focused != action) Focus(action); // the other slide's buttons differ: back to its action
            initialSelection = false;
            int at = Math.Max(0, slides.IndexOf(selected));
            int next = Math.Max(0, Math.Min(slides.Count - 1, at + step));
            if (next == at) return;
            selected = slides[next];
            ShowSlide(selected, step);
        }

        bool FocusMenu()
        {
            menu.TryGetValue(AreaOf(displayedKey), out var item);
            IFocusItem target = item != null && item.Visibility ? item : menu.Values.FirstOrDefault(x => x.Visibility) ?? (IFocusItem)search;
            Focus(target);
            return true;
        }

        bool ReturnToContent()
        {
            if (displayedKey != null && slides.Contains(displayedKey)) selected = displayedKey;
            menuArea = null;
            Focus(action);
            return true;
        }

        void ShowSlide(string key, int direction)
        {
            var area = AreaOf(key);
            var summary = key != null && summaries.TryGetValue(key, out var s) ? s : Fallback(area);
            foreach (var kv in menu) kv.Value.Current = kv.Key == area;
            dots.Show(slides.Count, slides.IndexOf(key), Ui.W, Ui.H - th.Px(56f) - th.Px(13f));
            if (displayedKey == key && Equals(displayed, summary)) return;
            var previous = displayed;
            bool changedSlide = key != displayedKey;
            displayed = summary;
            displayedKey = key;
            EndAnimations();
            if (!changedSlide && previous?.Image == summary.Image)
            {
                captions[front].Bind(summary);
                BindButton(summary);
                return;
            }
            bool animate = previous != null && changedSlide && visible;
            if (!animate)
            {
                images[front].Bind(summary);
                captions[front].Bind(summary);
                BindButton(summary);
                LoadChanged();
                return;
            }
            int from = front, to = 1 - front;
            images[to].Bind(summary);
            captions[to].Bind(summary);
            images[to].RaiseToTop();
            front = to;
            slideFrom = from;
            float shift = th.Px(22f) * direction;
            captions[to].PositionX = shift;
            if (slideAnim == null)
            {
                slideAnim = new Animation(SlideMs);
                slideAnim.Finished += (o, e) => Ui.Safe("spotlight slide", SlideDone);
            }
            var ease = new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseInOut);
            slideAnim.AnimateTo(images[to], "Opacity", 1f, ease);
            slideAnim.AnimateTo(captions[from], "Opacity", 0f, 0, HalfMs);
            slideAnim.AnimateTo(captions[from], "PositionX", -shift, ease);
            slideAnim.AnimateTo(captions[to], "Opacity", 1f, 114, SlideMs);
            slideAnim.AnimateTo(captions[to], "PositionX", 0f, ease);
            slideAnim.Play();
            // The buttons fade with the words, are bound to the new slide in the middle and come back.
            buttonNext = summary;
            buttonIn = false;
            if (buttonAnim == null)
            {
                buttonAnim = new Animation(HalfMs);
                buttonAnim.Finished += (o, e) => Ui.Safe("spotlight buttons", ButtonsHalf);
            }
            buttonAnim.AnimateTo(buttons, "Opacity", 0f);
            buttonAnim.Play();
        }

        void SlideDone()
        {
            if (slideFrom < 0) return;
            int from = slideFrom;
            slideFrom = -1;
            slideAnim.Clear();
            images[from].Opacity = 0f;
            captions[from].Opacity = 0f;
            captions[from].PositionX = 0f;
            captions[front].Opacity = 1f;
            captions[front].PositionX = 0f;
            images[front].Opacity = 1f;
        }

        void ButtonsHalf()
        {
            buttonAnim.Clear();
            if (buttonNext == null) return;
            if (!buttonIn)
            {
                BindButton(buttonNext);
                buttonIn = true;
                buttonAnim.AnimateTo(buttons, "Opacity", 1f);
                buttonAnim.Play();
                return;
            }
            buttonNext = null;
            buttons.Opacity = 1f;
        }

        /// <summary>Android's animator.end(): the slide and the buttons where they end (a new slide comes, the page hides).</summary>
        void EndAnimations()
        {
            if (slideAnim != null && slideFrom >= 0) { slideAnim.Stop(); SlideDone(); }
            if (buttonAnim != null && buttonNext != null)
            {
                buttonAnim.Stop();
                buttonAnim.Clear();
                if (!buttonIn) BindButton(buttonNext);
                buttonNext = null;
                buttons.Opacity = 1f;
            }
        }

        // ---- the buttons -------------------------------------------------------------------------------------------------

        void BindButton(DestinationSummary summary)
        {
            var primary = Primary(summary);
            action.Label = primary?.Label ?? summary.Title;
            action.Icon = primary?.Icon == "pause" ? "pause" : primary?.Icon == "open" ? "arrow_forward"
                : displayedKey == "play" ? "input" : "play_fill";
            float ah = th.Px(ActionH), aw = action.WantedWidth(ah);
            buttons.Resize(action, aw);
            BindExtra(summary, aw);
        }

        /// <summary>„Programm“ beside Live-TV's button (Ansehen's guide), „Alle Apps ›“ on the Apps slide (wave 5a).</summary>
        void BindExtra(DestinationSummary summary, float actionWidth)
        {
            var key = displayedKey;
            BindMinis(summary);
            string label = key == "live" && summary.Actions.Count > 0 && summary.Actions[0].Id.StartsWith(SpotlightSummaries.Channel, StringComparison.Ordinal)
                ? T("apps.guide") : key == Apps && summaries.ContainsKey(Apps) ? T("apps.all") : "";
            if (label.Length == 0)
            {
                if (Host.Focused == extra) Focus(action);
                extra.Hide();
                return;
            }
            extra.Label = label;
            extra.Icon = key == "live" ? "list" : null;
            float ah = th.Px(ActionH);
            buttons.Resize(extra, extra.WantedWidth(ah));
            buttons.Move(extra, th.Px(Margin) + actionWidth + th.Px(16f), Ui.H - th.Px(ActionBottom) - ah);
            extra.Show();
        }

        /// <summary>
        /// The Apps slide's small tiles (b5: the apps used last after the first, <see cref="SummaryAction.Tile"/> with the
        /// app's id as its state and its icon file as its icon), right-aligned on the buttons' line under „Ebenfalls
        /// zuletzt“; hidden on every other slide. Bound only when they change (a tile's texts and picture).
        /// </summary>
        void BindMinis(DestinationSummary summary)
        {
            var tiles = displayedKey == Apps ? summary.Actions.Where(a => a.Tile).Take(minis.Length).ToList() : new List<SummaryAction>();
            float w = th.Px(MiniW), gap = th.Px(MiniGap), right = Ui.W - th.Px(Margin);
            float x0 = right - tiles.Count * w - Math.Max(0, tiles.Count - 1) * gap;
            for (int i = 0; i < minis.Length; i++)
            {
                var m = minis[i];
                if (i >= tiles.Count)
                {
                    if (Host.Focused == m) Focus(action);
                    m.Hide();
                    continue;
                }
                var t = tiles[i];
                if (m.Item?.Id != t.State) m.Item = new AppItem(t.State, t.Label, t.Icon.Length > 0 ? t.Icon : null);
                buttons.Move(m, x0 + i * (w + gap), m.PositionY + m.Pad);
                m.Show();
            }
            if (tiles.Count == 0) { minisLabel.Hide(); return; }
            minisLabel.Place(x0, minisBase, th.Px(400f));
            minisLabel.Show();
        }

        /// <summary>The button's action: an album's ⏯ as „Weiterhören“ / „Pause“, Spielen's as „Zur Konsole wechseln“, else the first.</summary>
        SummaryAction Primary(DestinationSummary summary)
        {
            if (summary.ImageShape != ArtShape.Square)
            {
                var first = summary.Actions.FirstOrDefault();
                if (first == null) return null;
                return displayedKey == "play" ? new SummaryAction(first.Id, T("start.fullscreen.console_open"), first.Icon) : first;
            }
            var toggle = summary.Actions.FirstOrDefault(a => a.Id == MusicControl.Toggle.Id());
            if (toggle == null) return null;
            return new SummaryAction(toggle.Id, T(toggle.Icon == "pause" ? "start.fullscreen.pause" : "start.fullscreen.music"), toggle.Icon);
        }

        void Perform()
        {
            if (slideFrom >= 0) return; // mid-crossfade: the button is the old slide's
            var key = displayedKey;
            var summary = displayed;
            if (summary == null) return;
            var id = Primary(summary)?.Id;
            if (id == null) return;
            if (id.StartsWith(WatchSummary.Resume, StringComparison.Ordinal))
                Host.PlayMedia(id.Substring(WatchSummary.Resume.Length), action, Playback.PlayerScreen.Resume);
            else if (id.StartsWith(WatchSummary.Details, StringComparison.Ordinal))
            {
                Host.Navigate(key ?? Nav.Watch);
                Host.Current?.ShowItem(id.Substring(WatchSummary.Details.Length));
            }
            else if (SpotlightSummaries.StartsAtBeginning(id)) Host.PlayMedia(SpotlightSummaries.StartingItem(id), action, 0L);
            else if (id.StartsWith(AppOpen, StringComparison.Ordinal)) Host.Launch(id.Substring(AppOpen.Length), action);
            else if (id.StartsWith(SpotlightSummaries.Channel, StringComparison.Ordinal))
            {
                var cid = id.Substring(SpotlightSummaries.Channel.Length);
                var channel = LiveTvRepo.ChannelsNow()?.FirstOrDefault(c => c.Id == cid);
                if (channel == null) Host.Navigate("live"); else Host.PlayChannel(channel, action);
            }
            else if (Areas.Contains(id)) Host.Navigate(id);
            else if (key != null) poller.Perform(key, id, msg => Host.Say(msg, 5));
        }

        /// <summary>An area without a slide: its title on the design's picture of it, the button opens it.</summary>
        static DestinationSummary Fallback(string area)
        {
            var title = Nav.Get(area)?.Title() ?? "";
            string asset = area == "music" ? "lake" : area == "play" ? "console" : area == "home" ? "living-room" : "landscape";
            return new DestinationSummary("", title, image: ImageCache.Asset + "designs/clear/" + asset + ".jpg",
                actions: new[] { new SummaryAction(area, title, "chevron_right") });
        }
    }
}
