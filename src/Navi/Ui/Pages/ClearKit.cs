using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Navi.Start;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// The design „Klar“ (Android's ui/pages/ClearKit.kt, docs/design.md; `clear`): its pages in
    /// Ui/Pages — every destination, plus search and profile (anything else is a subpage, <see cref="Subpages"/>) —, the
    /// background behind each page, and the header's tools (search, settings, profile, clock) as one row over the pages.
    /// The app keeps the page stack, Back, focus parking, API navigation and sounds. The shared subpages (wizard, phone
    /// page, setup, pairing) lie on the design's dark gradient, so their light text stays readable, placed on the design's
    /// margin; they read as a mode of their own (no header tools). One per app (it holds the app's header).
    ///
    /// Tizen differences: a background key names a picture file (the art is baked at build time by tools/design_sync.py,
    /// Android bakes it at runtime), and the header's tools take part in the focus search (<see cref="Focusables"/>).
    /// </summary>
    sealed class ClearKit : DesignKit
    {
        HeaderTools tools;
        NotifyBell bell;

        public ClearKit(Theme theme) : base(theme) { }

        /// <summary>The bell (owner 2026-12-04): its list is Klar's light sheet under it.</summary>
        public override NotifyBell Notifications => bell;

        /// <summary>Start in the configured layout: Klar's <see cref="StartScreen"/> draws both the live cards and the art cards.</summary>
        public override Screen Start(IPageHost host) =>
            StartStyles.Create(host, liveCards: () => new StartScreen(host, Theme), artCards: () => new StartScreen(host, Theme));

        static readonly string[] pageKeys = { "watch", "music", "play", "home", "settings", "search", "profile" };

        /// <summary>
        /// Every page of <see cref="ScreenFor"/> besides Start, in the order they are built ahead after the start (the most
        /// used first; Tizen's <see cref="Prebuilder"/>: a page made on its first opening stalled that key on the Q60R).
        /// </summary>
        public override IReadOnlyList<string> PageKeys => pageKeys;

        /// <summary>The page for [key] (a destination's page, or search and profile), or null: a subpage (Android's screen()).</summary>
        public override Screen ScreenFor(IPageHost host, string key)
        {
            switch (key)
            {
                case "watch": return new WatchScreen(host, Theme);
                case "home": return new HomeScreen(host, Theme);
                case "settings": return new SettingsScreen(host, Theme);
                case "music": return new MusicScreen(host, Theme);
                case "play": return new PlayScreen(host, Theme);
                case "search": return new SearchScreen(host, Theme);
                case "profile": return new ProfilesScreen(host, Theme);
                // Omni (Android 96f3733): a title the API brought to the front; made when one comes (a page of one request).
                case Routes.Omni: return new OmniScreen(host, Theme);
                default: return null;
            }
        }

        /// <summary>The background behind [s] right now (null: Start's): its view's art (an item's picture or the page's).</summary>
        public override string BackgroundKey(Screen s) =>
            ThemeArt.Key(s?.Art ?? (Theme.Pages.TryGetValue(s?.Key ?? Nav.Start, out var a) ? a : null));

        /// <summary>A light background (every page but the dark ones): the fairy is drawn normally instead of additively.</summary>
        public override bool IsBright(string key) => !ThemeArt.IsDark(key);

        /// <summary>
        /// The header's tools over the pages, above them and below the fairy; once. Their clock follows the shell's
        /// <see cref="Ticker"/> (one timer, none while Navi is hidden).
        /// </summary>
        public override void Decorate(IPageHost host, View root, Ticker ticker)
        {
            var t = new HeaderTools(Theme);
            // Above the pages, below the fairy (her own layer).
            root.Add(t);
            ticker.Listen(t.Clock.Update);
            // Search (16) and the profiles are pages of their own; Back returns to the page they were opened on.
            t.Search.Ok = () => { if (host.Current?.Key != "search") host.Open("search"); };
            t.Settings.Ok = () => host.Navigate("settings");
            // The profiles (I1, owner 2026-11-29): the picker; without a media library the accounts in Dienste & Zugänge.
            t.Profile.Ok = () =>
            {
                if (!MediaRepo.Ready()) OpenServices(host);
                else if (host.Current?.Key != "profile") host.Open("profile");
            };
            // Down goes to the page's chosen pill under the tools, not whichever pill the geometry finds (V6).
            foreach (var tool in new FocusItem[] { t.Bell, t.Search, t.Settings, t.Profile })
                tool.Keys = k => k == "Down" && !Modal && host.Current?.HeaderDown() is IFocusItem d && host.RequestFocus(host.Current, d);
            tools = t;
            // The bell (owner 2026-12-04): its list is Klar's light sheet under it.
            bell = NotifyBell.Attach(host, root, t.Bell, ticker, () => new ClearNotifyPanel(Theme));
            ProfileInitial();
        }

        /// <summary>The profile tool: the active profile's initial while there are several (I1), else the person glyph.</summary>
        public override void ProfileInitial()
        {
            var t = tools;
            if (t == null) return;
            var p = Profiles.Known;
            var active = Profiles.Active();
            var f = p.Count < 2 ? null : p.FirstOrDefault(x => x.Id == active);
            t.Profile.Initial = f == null ? "" : ProfilePages.InitialOf(f);
            bell?.ProfileMaybeChanged();
        }

        /// <summary>
        /// [s] is shown: the tools hide over full-screen views (player, HDMI) and the subpages (they read as a mode of their
        /// own, with their own Back, G7).
        /// </summary>
        public override void OnShow(Screen s)
        {
            var t = tools;
            if (t == null) return;
            bell?.OnShow(s);
            t.Show(!s.Fullscreen);
            ProfileInitial();
        }

        /// <summary>
        /// Extra room of page [s] on each side (px; negative = wider than the screen, so its content edge moves outwards):
        /// the shared subpages on the design's margin (112 px instead of their 72 dp edge; G7).
        /// </summary>
        public override int PageInset(Screen s) => s is SubpageScreen ? (int)System.Math.Round(Theme.Margin - Grid.Edge.Dp()) : 0;

        /// <summary>The header's tools while they show (the focus may move to them); the bell's list alone while it shows.</summary>
        public override void Focusables(List<IFocusItem> into)
        {
            var t = tools;
            if (t == null || !t.Visibility) return;
            if (Modal) { bell.Focusables(into); return; }
            into.Add(t.Bell);
            into.Add(t.Search);
            into.Add(t.Settings);
            into.Add(t.Profile);
        }

        /// <summary>The fairy's home on Klar's pages (<see cref="Home"/>).</summary>
        public override (float x, float y, float scale) FairyHome() => Home(Theme);

        /// <summary>
        /// Where the fairy hovers without a focus: the free sky right of Start's title, not over the cards, a
        /// quarter smaller than at full size (owner 2026-11-27, Android's ClearKit.HOME_SCALE).
        /// </summary>
        public static (float x, float y, float scale) Home(Theme th) => (th.Px(1330f), th.Px(150f), 0.75f);

        /// <summary>Klar's sheet over a stack's views: the light <see cref="OptionsSheet"/> (d1).</summary>
        public override Sheet NewSheet(Theme th) => new OptionsSheet(th);

        /// <summary>
        /// The background art for an item's picture [url]: the design's own art name when the picture is one of its arts
        /// (demo data names them, `art:`; or one of its assets: no second copy in the cache), else `img:&lt;url&gt;`; null
        /// without a picture.
        /// </summary>
        public static string ArtOf(Theme th, string url)
        {
            if (url == null) return null;
            if (url.StartsWith(ImageCache.ArtPrefix, System.StringComparison.Ordinal) && th.ArtName(url.Substring(ImageCache.ArtPrefix.Length)) is string name)
                return name;
            if (url.StartsWith(ImageCache.Asset, System.StringComparison.Ordinal))
            {
                var path = url.Substring(ImageCache.Asset.Length);
                foreach (var kv in th.Art) if (kv.Value == path) return kv.Key;
            }
            return ThemeArt.Img + url;
        }
    }

    /// <summary>
    /// The header's tools (Android's HeaderTools; render.py header, right end): the bell, search, settings, profile, a divider
    /// and the clock, in ink over the light pages. Up from a page's top row reaches them.
    /// </summary>
    sealed class HeaderTools : FixedLayer
    {
        /// <summary>Design px the three icons sit left of the design's places: room between the focused circle and the divider.</summary>
        const float IconsLeft = 14f;
        public readonly HeaderTool Search, Settings, Profile;
        /// <summary>The bell (owner 2026-12-04): the first of the tools, left of search.</summary>
        public readonly BellTool Bell;
        public readonly HeaderClock Clock;

        public HeaderTools(Theme th)
        {
            Size2D = new Size2D(Ui.W, (int)th.Px(112f));
            Bell = new BellTool(th);
            Search = new HeaderTool(th, HeaderTool.Search, T("topbar.search"));
            Settings = new HeaderTool(th, HeaderTool.Settings, T("settings.title"));
            Profile = new HeaderTool(th, HeaderTool.Profile, T("profile"));
            // The icons' centres in the design (1920 px canvas, margin 112): search 1602.5/70.5, settings 1651/68, profile
            // 1702/68; the divider at 1730, the clock ending at 1808 (baseline 80). Shifted with the margin, and the icons
            // IconsLeft further left: the focused profile's light circle touched the divider (owner 2026-11-25). The three
            // boxes share one centre line (68): the focus search sees one row; the magnifier is drawn lower inside its box.
            float shift = th.CanvasW * th.Scale - th.Margin - th.Px(1808f) - th.Px(IconsLeft), r = th.Px(24f);
            void At(FocusItem v, float cx, float cy) => Item(v, th.Px(cx) + shift - r, th.Px(cy) - r, 2 * r, 2 * r);
            At(Bell, 1553.5f, 68f);
            At(Search, 1602.5f, 68f);
            At(Settings, 1651f, 68f);
            At(Profile, 1702f, 68f);
            Clock = Put(new HeaderClock(th), th.Px(1726f) + shift + th.Px(IconsLeft), th.Px(46f), th.Px(82f), th.Px(44f));
        }
    }
}
