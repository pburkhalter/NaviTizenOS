using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;

namespace Navi.Stack
{
    /// <summary>What a <see cref="StackPage"/> needs from the screen that shows it, its stack of views (Android's StackHost).</summary>
    interface IStackHost
    {
        IPageHost Main { get; }
        Theme Th { get; }
        /// <summary>Shows [page] on top; Back returns to the page below with its focus.</summary>
        void Push(StackPage page);
        /// <summary>A page of type [T] to bind and <see cref="Push"/>: a spare one that is not on the stack, else a new one from [make].</summary>
        T Page<T>(Func<T> make) where T : StackPage;
        /// <summary>The top page wants another background (its selected item changed).</summary>
        void ArtChanged(StackPage page);
        /// <summary>Back to the screen's first page, showing [section] (an empty list's "Filme entdecken").</summary>
        void Home(string section);
        /// <summary>
        /// The options of a media card (a long OK, d1): the screen's sheet beside [lit] over the dimmed page; the focus goes
        /// back to [lit] when it closes.
        /// </summary>
        Sheet Options(FocusItem lit, string title, string line, IReadOnlyList<SheetEntry> actions, IReadOnlyList<SheetEntry> links);
        /// <summary>A small confirmation beside [lit] (a season's mark, B3): [question], [line], „Abbrechen“ · [confirm].</summary>
        void Confirm(FocusItem lit, string question, string line, string confirm, Action onConfirm);
        /// <summary>A long text over the page ([lit]'s „Mehr lesen“): [title], [text] and „Zurück“; Back closes it.</summary>
        void TextSheet(FocusItem lit, string title, string text);
        /// <summary>
        /// A design's own view of [item]'s details (<see cref="DesignKit.OpenItem"/>); false: the shared views (Klar's
        /// details).
        /// </summary>
        bool OpenItem(MediaItem item);
        /// <summary>A design's own overview of every title of [kind] (<see cref="DesignKit.OpenAll"/>); false: the shared overview.</summary>
        bool OpenAll(MediaKind kind);
        /// <summary>
        /// The stack's form sheet of type [T] (H2: the request and problem sheets): one per type and stack, made by [make] the
        /// first time (built ahead when the screen expects it); the caller binds and opens it.
        /// </summary>
        T Form<T>(Func<T> make) where T : FormSheet;
        /// <summary>A design's own page of [title], a title only the request service knows (<see cref="DesignKit.OpenRequestTitle"/>); false: the shared page.</summary>
        bool OpenRequestTitle(RequestTitle title);
        /// <summary>A design's own view of [series]' episodes (<see cref="DesignKit.OpenEpisodes"/>); false: the shared episodes view.</summary>
        bool OpenEpisodes(MediaItem series);
    }

    /// <summary>
    /// A view's „‹ Zurück“ (the design draws it: Klar's BackButton). The stack knows it by this: the focus on it is no
    /// choice of the person's (<see cref="StackPage.Unchosen"/>), and sideways moves do not land on it.
    /// </summary>
    interface IBackItem : IFocusItem { }

    /// <summary>
    /// One view of a page (Android's StackPage: the design's views — library, all movies, details …), drawn on the
    /// design's canvas: "‹ Zurück" at the top left, the page title and subtitle on one left axis (render.py: baselines 176
    /// and 218). A full-screen layer of its <see cref="StackScreen"/>; the stack hides and shows it
    /// (<see cref="ViewStack{V}"/>).
    ///
    /// Tizen: a focus request goes through <see cref="RequestFocus"/>, which refuses items of a hidden view (Android blocks
    /// the focus of a concealed view's descendants: a late answer must not focus a view that was popped or covered). A view
    /// that left the stack for good is disposed: late callbacks check <see cref="IsShown"/> first. Explicit focus paths are
    /// an item's <see cref="FocusItem.Keys"/> (Android's keys(v) {…}).
    /// </summary>
    abstract class StackPage : FixedLayer, ViewStack.IView
    {
        public readonly IStackHost Host;
        protected readonly Theme Th;
        /// <summary>The design's margin and content edges (px).</summary>
        protected readonly float M, Right, ContentW;
        /// <summary>The focused item when the page was covered by another one (Back restores it).</summary>
        public IFocusItem LastFocus;
        /// <summary>The page's enter animation (one per page, reused: <see cref="StackScreen"/>).</summary>
        internal Tizen.NUI.Animation Entering;
        /// <summary>What held the focus while <see cref="Content"/> was not ready (<see cref="ClaimFocus"/>).</summary>
        IFocusItem standIn;
        /// <summary>Its pictures were dropped (<see cref="DropPictures"/>); they are loaded again when it shows.</summary>
        bool picturesDropped;

        protected StackPage(IStackHost host)
        {
            Host = host;
            Th = host.Th;
            M = Th.Margin;
            Right = Th.CanvasW * Th.Scale - Th.Margin;
            ContentW = Right - M;
        }

        protected IPageHost Act => Host.Main;

        /// <summary>The background art of this view (see <see cref="Screen.Art"/>).</summary>
        public virtual string Art => null;
        /// <summary>A full-screen view without the header tools (see <see cref="Screen.Fullscreen"/>).</summary>
        public virtual bool Fullscreen => false;

        /// <summary>The view's own looks (Android's StackPage.looks: the Fokus header's views tool opens them); null = none.</summary>
        public virtual Action Looks => null;

        /// <summary>The view's own heading (<see cref="Heading"/>): its title names the view in a path (<see cref="Crumb"/>).</summary>
        BaselineText headingText;

        /// <summary>
        /// The view's name in the way back (<see cref="StackScreen.Crumbs"/>, the Fokus design's path): its heading's title by
        /// default; null = the view adds no place of its own (Android's StackPage.crumb).
        /// </summary>
        public virtual string Crumb => string.IsNullOrWhiteSpace(headingText?.Shown) ? null : headingText.Shown;

        /// <summary>
        /// The item that takes the focus when this view comes up. A query: it moves nothing and changes nothing (callers ask
        /// it more than once). When the real first focus is a cell of <see cref="Content"/> that cannot take the focus yet
        /// (its cells are bound a tick or two after the view shows), a stand-in that can; <see cref="ClaimFocus"/> lets the
        /// cell take over.
        /// </summary>
        public abstract IFocusItem DefaultFocus();

        /// <summary>The recycling row or grid whose current cell is this view's first focus, if any.</summary>
        protected virtual IRecycling Content => null;

        /// <summary>
        /// Where Down from the header's tools goes: the chosen pill under them (the geometry picks whichever pill lies below
        /// the tool, e.g. "Playlists" while "Alben" is chosen); null: the nearest item below.
        /// </summary>
        public virtual IFocusItem HeaderDown() => null;

        /// <summary>Shown with every parent, and not gone for good (a late answer acts only then; Android's isShown).</summary>
        public bool IsShown => HasBody() && Ui.VisibleChain(this);

        /// <summary>Puts the focus on [item] while it shows (not into a hidden view); false otherwise.</summary>
        protected bool RequestFocus(IFocusItem item) => Basics.FocusShown(item);

        /// <summary>Focuses <see cref="DefaultFocus"/>; <see cref="Content"/>'s current cell takes the focus over as soon as it can.</summary>
        public void FocusDefault()
        {
            var v = DefaultFocus();
            RequestFocus(v);
            ClaimFocus(v);
        }

        /// <summary>
        /// The focus was put on [placed] (here or by the shell, from <see cref="DefaultFocus"/>): <see cref="Content"/>'s
        /// current cell takes it over as soon as it can take it (at once when it is bound; when its items come later, as they
        /// arrive), unless the person moved it meanwhile.
        /// </summary>
        public void ClaimFocus(IFocusItem placed)
        {
            standIn = placed;
            var c = Content;
            if (c == null) return;
            bool Still() => Content == c && IsShown && Unchosen();
            // An asynchronous first answer (the apps on a cold start) arrives after the view showed: the cell takes over then.
            if (c.Count > 0) Basics.FocusLater(c, Still);
            else c.WhenFilled(() => { if (Still()) Basics.FocusLater(c, Still); });
        }

        /// <summary>
        /// The person has not placed the focus here yet: it is nowhere, in a hidden view, on the stand-in of
        /// <see cref="ClaimFocus"/>, or on "‹ Zurück" or a header tool.
        /// </summary>
        protected bool Unchosen()
        {
            var f = Act.Focused;
            return f == null || !f.View.HasBody() || !Ui.VisibleChain(f.View) || f == standIn || f is IBackItem || f is HeaderTool;
        }

        /// <summary>A view of a moment (the HDMI view, a scene's confirmation): it leaves the stack when its page is left.</summary>
        public virtual bool Transient => false;

        /// <summary>
        /// Tizen, built ahead (<see cref="StackScreen.BuildAhead"/>): makes one more of the parts its first bind takes
        /// from pools of its own (a settings list's rows, the profile's accounts); false when it has enough. A recycling
        /// row or grid grows by itself (<see cref="IGrowable"/>).
        /// </summary>
        public virtual bool GrowAhead() => false;

        /// <summary>
        /// Tizen, built ahead (the last step of <see cref="StackScreen.BuildAhead"/>): the rim or seam of the items the focus
        /// lands on first — the default focus and a back item — made now (hidden), so opening the view makes none of them
        /// in the key's frame (<see cref="FocusItem.PrepareLook"/>).
        /// </summary>
        public virtual void PrepareFocus()
        {
            (DefaultFocus() as FocusItem)?.PrepareLook();
            for (uint i = 0; i < ChildCount; i++)
                if (GetChildAt(i) is IBackItem b && b is FocusItem f && f.Visibility) f.PrepareLook();
        }

        public virtual void OnShown() { }
        public virtual void OnHidden() { }

        /// <summary>
        /// The library changed while this view is on top and its page shows (the player's stop reached it after Navi came
        /// back, a mark from elsewhere, another profile): what it shows of the library is asked again, in place (Android
        /// fe5a30f). A view below sees it in <see cref="OnShown"/>.
        /// </summary>
        public virtual void LibraryChanged() { }

        /// <summary>The focus moved to [item] while this view is on top (a view that scrolls with the focus follows it).</summary>
        public virtual void FocusMoved(IFocusItem item) { }

        /// <summary>Back on this view: true when it closed something of its own (a panel), so the view stays.</summary>
        public virtual bool Dismiss() => false;

        /// <summary>The view's chooser that <see cref="BackToTop"/> goes to: the chosen section, tab, season or view; null: none.</summary>
        protected virtual IFocusItem Chooser() => HeaderDown();

        /// <summary>
        /// Back from deep in the view (owner 2026-11-25, „Zurück führt zuerst nach oben“): with the focus below the view's
        /// <see cref="Chooser"/>, its list goes back to the start (<see cref="IRecycling.ToStart"/>) and the chooser takes the
        /// focus; true then. With the focus on the chooser's line or above it, false: Back leaves the view as before.
        /// </summary>
        public bool BackToTop()
        {
            var to = Chooser();
            if (to == null || !Ui.VisibleChain(to.View)) return false;
            var f = Act.Focused;
            if (f == null || f == to) return false;
            // Layout positions of the views (the focus room included), like Android's.
            if (!ViewStack.BelowChooser(Ui.TopLeft(f.View).y, Ui.TopLeft(to.View).y, to.View.SizeHeight)) return false;
            Content?.ToStart();
            return RequestFocus(to);
        }

        /// <summary>
        /// Drops the pictures of its items (it left the stack, became the pool's spare, or memory is short). Late answers may
        /// still bind into it; they find it hidden and request no focus.
        /// </summary>
        public void DropPictures()
        {
            Basics.DropPicturesUnder(this);
            picturesDropped = true;
        }

        /// <summary>
        /// Before it shows: the pictures dropped meanwhile come back — its own (<see cref="ReloadPictures"/>), then those of
        /// the recycling rows' and grids' cells that still show the item they showed (<see cref="Basics.RestoreUnder"/>).
        /// Also when it was handed out as the spare: its bind may keep what it showed (the same overview again keeps its
        /// place and binds nothing). A cell bound anew since has asked for its picture already and is left alone; the view's
        /// own few pictures are asked again by their address (a fetch under way is joined, a known file comes at once).
        /// </summary>
        public void RestorePictures()
        {
            if (!picturesDropped) return;
            picturesDropped = false;
            ReloadPictures();
            Basics.RestoreUnder(this);
        }

        /// <summary>Loads its own pictures again (those outside a recycling row or grid); none by default.</summary>
        protected virtual void ReloadPictures() { }

        object ViewStack.IView.LastFocus
        {
            get => LastFocus;
            set => LastFocus = value as IFocusItem;
        }

        protected float Px(float v) => Th.Px(v);

        /// <summary>
        /// The left edges of a row of [widths], [gap] apart (&lt; 0: 18), centred on the page whatever number there are
        /// (Android's StackPage.centred; owner 2026-11-27: Ansehen's switch was off-centre without Live-TV; render.py put
        /// its two pills from x 650): the switch on the title line between the title and the tabs.
        /// </summary>
        protected float[] Centred(IList<float> widths, float gap = -1f)
        {
            if (gap < 0) gap = Px(18f);
            float sum = 0;
            foreach (var w in widths) sum += w;
            float x = (M + Right - sum - gap * (widths.Count - 1)) / 2;
            var xs = new float[widths.Count];
            for (int i = 0; i < xs.Length; i++) { xs[i] = x; x += widths[i] + gap; }
            return xs;
        }

        /// <summary>The page title (title size, bold) and its subtitle (body, muted) at the design's baselines.</summary>
        protected (BaselineText title, BaselineText subtitle) Heading(string title, string subtitle, float subBase = 218f)
        {
            headingText = Text(Th.Title, Th.Ink, 700, M, Px(176f), ContentW * 0.55f, text: title);
            return (headingText, Text(Th.Body, Th.Muted, 400, M, Px(subBase), ContentW * 0.55f, text: subtitle));
        }
    }
}
