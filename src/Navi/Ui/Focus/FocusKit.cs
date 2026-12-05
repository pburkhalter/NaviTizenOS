using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// The design „Fokus“ (Android's ui/focus/FocusKit.kt; owner 2026-12-01: „absolut minimal, content steht im Fokus“;
    /// docs/designs.md → Fokus): dark and light, the content's own pictures large, little chrome. Its chrome is its own: one
    /// header line with the path from Home (<see cref="FocusHeader"/>) instead of the views' „‹ Zurück“ and Klar's tools,
    /// and behind every page the colour field of what it shows (<see cref="FocusField"/> for an item's picture; the pages'
    /// art baked at build time). Its pages come here one by one (<see cref="FocusPages"/>); until a page has its own, the
    /// base kit's (Klar's) page is shown, drawn with Fokus's tokens — Android's <c>DesignKit by ClearKit(theme)</c>.
    ///
    /// Tizen: the base kit is handed in by <see cref="Kits"/> (the one place naming the kits), so this design names no
    /// other design's classes; the header is made once at <see cref="Decorate"/> and only bound afterwards.
    /// </summary>
    sealed class FocusKit : DesignKit
    {
        /// <summary>The colour field follows the focus once it rested this long (Android's PageHost.warmBackground).</summary>
        const int RestMs = 250;
        readonly DesignKit base_;
        FocusHeader header;
        IPageHost host;
        Kit.NotifyBell bell;

        /// <summary>The bell (owner 2026-12-04): its list is Fokus's dark sheet under the header line.</summary>
        public override Kit.NotifyBell Notifications => bell;

        public FocusKit(Theme theme, DesignKit baseKit) : base(theme) { base_ = baseKit; }

        /// <summary>
        /// Start in the configured layout (Android's FocusKit: <c>StartStyles(liveCards = FocusHomeScreen, artCards =
        /// StartScreen)</c>): Fokus's Home for the live cards, the base kit's Start for the art cards, the shared full-screen
        /// Start for „Vollbild“.
        /// </summary>
        public override Screen Start(IPageHost host)
        {
            ownStart = null;
            return Navi.Start.StartStyles.Create(host, Theme,
                liveCards: () => (ownStart = FocusPages.Start(host, Theme)) ?? base_.Start(host),
                artCards: () => base_.Start(host));
        }

        /// <summary>Fokus's own Start (its path „Home“ at the top left); the base kit's Start draws its greeting there.</summary>
        Screen ownStart;

        public override Screen ScreenFor(IPageHost host, string key) => FocusPages.Screen(host, Theme, key) ?? base_.ScreenFor(host, key);

        public override IReadOnlyList<string> PageKeys => base_.PageKeys;

        /// <summary>
        /// The base kit's subpages (the wizard: white texts and glass made for the dark gradient) keep dark mode's gradient in
        /// light mode too, as Klar's subpages stay dark in its light design; Fokus's own subpages take the mode's.
        /// </summary>
        public override string BackgroundKey(Screen s) =>
            Theme.Mode == Designs.Light && s is SubpageScreen && !(s is FocusSetupScreen) && !(s is FocusPairScreen) ? DarkSubpage : base_.BackgroundKey(s);

        /// <summary>A dark key (<see cref="ThemeArt.IsDark"/>: the fairy glows) for dark mode's plain gradient.</summary>
        static readonly string DarkSubpage = ThemeArt.Key(ThemeArt.DarkArt + "subpage");

        public override string BackgroundFile(string key) =>
            key == DarkSubpage ? Ui.Res(Theme.Dir + "/" + Theme.Id + "/pages/" + Designs.Dark + "/" + ThemeArt.Plain + ".jpg") : base.BackgroundFile(key);

        /// <summary>An item's picture is in its colour field (no second layer over the gradient).</summary>
        public override (string url, float opacity) BackgroundArt(string key) => (null, 0f);

        /// <summary>An item's background: its colour field, baked on a worker (the page's gradient while it cannot be had).</summary>
        public override void ResolveBackground(string key, Action<string> done)
        {
            var url = ThemeArt.PictureUrl(key);
            if (url == null) { done(BackgroundFile(key)); return; }
            FocusField.Get(Theme, url, f => done(f ?? BackgroundFile(key)));
        }

        public override int BackgroundRestMs => RestMs;

        /// <summary>Dark mode: every page is dark, the fairy glows (additive); light mode as the base kit's pages say.</summary>
        public override bool IsBright(string key) => Theme.Mode == Designs.Light && base_.IsBright(key);

        public override Sheet NewSheet(Theme th) => base_.NewSheet(th);

        /// <summary>Fokus's own subpages are laid out on the design's canvas (no widening); the base kit's keep their margin.</summary>
        public override int PageInset(Screen s) => s is FocusSetupScreen || s is FocusPairScreen ? 0 : base_.PageInset(s);

        /// <summary>The path leads back: the views drop their „‹ Zurück“.</summary>
        public override bool PageBack => false;

        /// <summary>Without a focus the fairy hovers in the free space right of the path (Android: 1330, 150, Klar's scale).</summary>
        public override (float x, float y, float scale) FairyHome() => (Theme.Px(1330f), Theme.Px(150f), 0.75f);

        /// <summary>
        /// The header over the pages, below the fairy; once. The subpages' glass buttons take Fokus's flat look
        /// (<see cref="GlassCard.Flat"/>: set before any subpage is built). Its clock follows the shell's minute ticker.
        /// </summary>
        public override void Decorate(IPageHost host, View root, Ticker ticker)
        {
            this.host = host;
            GlassCard.Flat = true;
            var h = new FocusHeader(Theme);
            root.Add(h);
            ticker.Listen(h.Tick);
            h.Search.Ok = () => { if (host.Current?.Key != "search") host.Open("search"); };
            h.Settings.Ok = () => host.Navigate("settings");
            // The profiles: the picker; without a media library the accounts in Dienste & Zugänge.
            h.Profile.Ok = () =>
            {
                if (!MediaRepo.Ready()) OpenServices(host);
                else if (host.Current?.Key != "profile") host.Open("profile");
            };
            h.Down = () => Modal ? null : host.Current?.HeaderDown();
            h.Focus = item => host.Current != null && host.RequestFocus(host.Current, item);
            header = h;
            bell = Kit.NotifyBell.Attach(host, root, h.Bell, ticker, () => new FocusNotifyPanel(Theme));
            ProfileInitial();
        }

        /// <summary>
        /// [s] is shown (or its top view changed): the path follows; no header over full-screen views (players, HDMI, the
        /// profiles) and the subpages, which keep their own heading here (Klar's subpages; Fokus's own come later).
        /// </summary>
        public override void OnShow(Screen s)
        {
            var h = header;
            if (h == null) return;
            bell?.OnShow(s);
            bool show = !s.Fullscreen;
            if (h.Visibility != show) { if (show) h.Show(); else h.Hide(); }
            if (show)
            {
                bool start = s.Key == Nav.Start;
                // The base kit's Start draws its greeting where the path goes: no path over it.
                var home = start && (ownStart == null || s != ownStart) ? null : new Crumb(T("path.home"), () => host?.GoHome());
                var path = start ? (IReadOnlyList<Crumb>)new Crumb[0] : s.Crumbs();
                var sections = s.Sections();
                h.Show(home, sections == null ? path : path.Take(1).ToList(), sections, s.Views());
            }
            ProfileInitial();
        }

        /// <summary>The header's items; the bell's list alone while it shows.</summary>
        public override void Focusables(List<IFocusItem> into)
        {
            if (Modal) bell.Focusables(into); else header?.Focusables(into);
        }

        /// <summary>Up from a page into the path lands on its last part (where the page is), wherever the geometry pointed.</summary>
        public override IFocusItem FocusTarget(IFocusItem from, FocusDirection dir, IFocusItem next)
        {
            var h = header;
            if (h == null || dir != FocusDirection.Up || next == null || !h.IsPart(next) || h.IsPart(from)) return next;
            return h.LastPart ?? next;
        }

        public override bool SectionHasFocus() => header?.SectionHasFocus ?? false;

        public override IFocusItem SectionPart() => header?.SectionPart;

        /// <summary>The profile tool: the active profile's initial while there are several (I1), else the person glyph.</summary>
        public override void ProfileInitial()
        {
            var h = header;
            if (h == null) return;
            var p = Profiles.Known;
            var active = Profiles.Active();
            var f = p.Count < 2 ? null : p.FirstOrDefault(x => x.Id == active);
            var name = f == null ? "" : (f.Guest ? T("profiles.guest") : f.Account.Name).Trim();
            h.Profile.Initial = name.Length == 0 ? "" : name.Substring(0, 1).ToUpperInvariant();
            bell?.ProfileMaybeChanged();
        }

        public override bool OpenItem(IStackHost host, MediaItem item) => FocusPages.OpenItem(host, item) || base_.OpenItem(host, item);

        public override bool OpenAll(IStackHost host, MediaKind kind) => FocusPages.OpenAll(host, kind) || base_.OpenAll(host, kind);

        public override bool OpenEpisodes(IStackHost host, MediaItem series) => FocusPages.OpenEpisodes(host, series) || base_.OpenEpisodes(host, series);

        public override bool OpenRequestTitle(IStackHost host, RequestTitle title) => FocusPages.OpenRequestTitle(host, title) || base_.OpenRequestTitle(host, title);
    }
}
