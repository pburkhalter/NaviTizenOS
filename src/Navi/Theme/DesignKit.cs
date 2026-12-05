using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Theming;
using Navi.Stack;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// What differs per design (Android's theme/DesignKit.kt, docs/designs.md → DesignKit): its pages and their layout, the
    /// background behind each page, and the design-wide chrome (the header's tools). The app keeps the page stack, Back,
    /// focus parking, API navigation, sounds and the fairy; the data comes from the same Content repositories and Summary
    /// sources for every design, and the subpages (wizard, phone page, pairing, setup) are shared (<see cref="Subpages"/>).
    /// A new design = one kit, listed in <see cref="Designs"/>. One kit per app (it holds the app's header).
    ///
    /// The seam: App, the Host, the page stack (Ui/Stack), the kit (Ui/Kit), Start's layouts (Ui/Start) and the player talk
    /// to the current kit only and never name a design's own classes; a design's pages (Klar's in Ui/Pages, <c>ClearKit</c>)
    /// reach the shared code, not the reverse. C# 8 on the TV's .NET Core 2.1 has no default interface members, so the
    /// kit is an abstract class and Android's defaults are its virtual members.
    ///
    /// Not ported (yet): Android's <c>onBackground</c> (a subpage's glass samples the loaded background: Tizen's glass
    /// follows the background by itself, <see cref="Glass"/>).
    /// </summary>
    abstract class DesignKit
    {
        protected DesignKit(Theme theme) { Theme = theme; }

        /// <summary>The design's tokens.</summary>
        public Theme Theme { get; }

        /// <summary>The Start page (<see cref="Navi.Start.StartStyles"/>: the layout `ui.startStyle` asks for).</summary>
        public abstract Screen Start(IPageHost host);

        /// <summary>The design's page for [key] (a destination's page, search, profile), or null: a subpage (Android's screen()).</summary>
        public abstract Screen ScreenFor(IPageHost host, string key);

        /// <summary>
        /// Tizen: every page of <see cref="ScreenFor"/> besides Start, in the order they are built ahead after the start (the
        /// most used first; <see cref="Prebuilder"/>: a page made on its first opening stalled that key on the Q60R).
        /// </summary>
        public abstract IReadOnlyList<string> PageKeys { get; }

        /// <summary>The background key (<see cref="ThemeArt"/>) behind [s] right now (null: Start's).</summary>
        public abstract string BackgroundKey(Screen s);

        /// <summary>Tizen: the picture file of background [key] (the page backgrounds are baked at build time by tools/design_sync.py).</summary>
        public virtual string BackgroundFile(string key) => ThemeArt.File(Theme, key);

        /// <summary>
        /// Tizen: the picture file of background [key] to [done] on the UI thread — at once for what is baked at build time
        /// (<see cref="BackgroundFile"/>); a design that bakes an item's background at runtime on a worker (Fokus's colour
        /// field) hands it over when it is there. A cover key (<see cref="ThemeArt.Cover"/>: Musik's cover field, Android's
        /// ThemeArt.COVER) is baked on <see cref="PictureFields"/>' workers on the design's gradient (the dark one under
        /// <see cref="ThemeArt.DarkArt"/>); the gradient alone while it cannot be had.
        /// </summary>
        public virtual void ResolveBackground(string key, Action<string> done)
        {
            if (ThemeArt.CoverUrl(key) is string cover)
            {
                var kind = ThemeArt.IsDark(key) ? PictureFields.Kind.DarkCover : PictureFields.Kind.Cover;
                PictureFields.Get(Theme, cover, kind, f => done(f ?? BackgroundFile(key)));
                return;
            }
            done(BackgroundFile(key));
        }

        /// <summary>
        /// How long the focus rests on an item before the background follows it (ms; Fokus: 250, so a focus running along a
        /// row bakes and fades nothing on the way); 0: at once (Klar).
        /// </summary>
        public virtual int BackgroundRestMs => 0;

        /// <summary>
        /// Tizen: where a focus move from [from] in [dir] lands, given the geometry's choice [next] (Fokus: Up from a page into
        /// its path reaches the path's last part). Default: the geometry's.
        /// </summary>
        public virtual IFocusItem FocusTarget(IFocusItem from, Navi.Core.Navigation.FocusDirection dir, IFocusItem next) => next;

        /// <summary>Tizen: an item's own picture over its gradient (two layers: API 5 cannot bake it at runtime); (null, 0) for none.</summary>
        public virtual (string url, float opacity) BackgroundArt(string key) =>
            ThemeArt.ItemUrl(key) is string url ? (url, ThemeArt.ArtAlpha) : (null, 0f);

        /// <summary>Over a bright background the fairy is drawn normally, over a dark one additively (she glows).</summary>
        public abstract bool IsBright(string key);

        /// <summary>Adds the design-wide views above the pages and below the fairy, once; [ticker] drives a clock.</summary>
        public virtual void Decorate(IPageHost host, View root, Ticker ticker) { }

        /// <summary>[s] is shown (header tools hide over full-screen views and the subpages).</summary>
        public virtual void OnShow(Screen s) { }

        /// <summary>
        /// The bell's behaviour (<see cref="Kit.NotifyBell"/>: one per app, owner 2026-12-04; Android's <c>notifications</c>),
        /// for a page with its own header to add its bell; null before <see cref="Decorate"/> or in a design without one.
        /// </summary>
        public virtual Kit.NotifyBell Notifications => null;

        /// <summary>
        /// Tizen: Back for the design-wide views first (the bell's open list closes, the focus back on the bell); false: the
        /// page's Back (Android: the list's own dispatchKeyEvent).
        /// </summary>
        public virtual bool Back() => Notifications?.Back() == true;

        /// <summary>
        /// Tizen: a design-wide view holds the focus (the bell's open list): the page's items are out of the focus search and
        /// the pointer's reach (Tizen has no focus manager: Android's list keeps the focus by itself).
        /// </summary>
        public virtual bool Modal => Notifications?.Modal == true;

        /// <summary>
        /// Tizen: the design-wide items the focus may move to besides the page's (the header's tools while they show; Tizen
        /// has no focus manager, the app searches these with the page's).
        /// </summary>
        public virtual void Focusables(List<IFocusItem> into) { }

        /// <summary>Tizen: where the fairy hovers on a page without a focus (x, y, scale on screen; Android's homeX/homeY/homeScale).</summary>
        public virtual (float x, float y, float scale) FairyHome() => Fairy.Home;

        /// <summary>
        /// Tizen: the sheet a page stack shows over its views (<see cref="IStackHost.Options"/>, a confirmation, a long text):
        /// the design's look of <see cref="Sheet"/>, made once per stack.
        /// </summary>
        public abstract Sheet NewSheet(Theme th);

        /// <summary>The design's own view of [item]'s details pushed onto [host] (Fokus); false: the shared views.</summary>
        public virtual bool OpenItem(IStackHost host, MediaItem item) => false;

        /// <summary>The design's own overview of every title of [kind] on [host]; false: the shared overview.</summary>
        public virtual bool OpenAll(IStackHost host, MediaKind kind) => false;

        /// <summary>The design's own view of [series]' episodes on [host]; false: the shared episodes view.</summary>
        public virtual bool OpenEpisodes(IStackHost host, MediaItem series) => false;

        /// <summary>
        /// The design's own page of [title], a title only the request service knows (H2; Android's openRequestTitle), on
        /// [host]; false: the shared page (Klar's <c>RequestTitlePage</c>).
        /// </summary>
        public virtual bool OpenRequestTitle(IStackHost host, RequestTitle title) => false;

        /// <summary>The views draw their own „‹ Zurück“ (Klar); false: the design leads back through its own header (Fokus's path).</summary>
        public virtual bool PageBack => true;

        /// <summary>The profile tool shows the active profile's initial (after a profile change); nothing in a design without it.</summary>
        public virtual void ProfileInitial() { }

        /// <summary>Einstellungen at Dienste &amp; Zugänge: the accounts (the picker's „Konten und Dienste“, the tool without a library).</summary>
        public virtual void OpenServices(IPageHost host)
        {
            if (host.Navigate("settings")) host.Current?.ShowSection("services");
        }

        /// <summary>
        /// The header's section switch (<see cref="Screen.Sections"/>) holds the focus: Back leaves the section's view (Fokus);
        /// false in a design that draws no switch in its header.
        /// </summary>
        public virtual bool SectionHasFocus() => false;

        /// <summary>
        /// The header's active section entry while it shows (<see cref="Screen.Sections"/>), where Back from a page's content
        /// goes before it leaves the page (Fokus); null in a design that draws no switch in its header.
        /// </summary>
        public virtual IFocusItem SectionPart() => null;

        /// <summary>Extra room of page [s] on each side (px; negative = wider): the shared subpages on the design's content edge.</summary>
        public virtual int PageInset(Screen s) => 0;
    }
}
