using System;
using System.Collections.Generic;
using Navi.Core.Navigation;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// A full-screen page (Android's host/Screen.kt). Built lazily on first show (or ahead, <see cref="Prebuilder"/>),
    /// then kept. The subpages extend <see cref="SubpageScreen"/> (glass, their header); the pages of the navigation extend
    /// <see cref="StackScreen"/> or it directly.
    ///
    /// Tizen has no focus manager: the window's focus (the app's, <see cref="IPageHost.Focused"/>) is an
    /// <see cref="IFocusItem"/> of the shown page or of the header's tools, or nothing (Start's "nothing
    /// selected"). A page lists the items the focus may move to (<see cref="Focusables"/>: by default every shown item
    /// below <see cref="Root"/>, Android's focusables of the view tree), names explicit neighbours (<see cref="Next"/>:
    /// Android's nextFocus*Id and a group's focusSearch), takes keys before the focus moves
    /// (<see cref="OnKey"/>: a view's onKeyDown) and hears where the focus went (<see cref="OnFocus"/>: Android's focus
    /// listeners, e.g. a scroll that follows it). The focus itself moves by Android's rules (<see cref="FocusFinder"/>).
    /// </summary>
    abstract class Screen : Navigator.IPage
    {
        protected Screen(IPageHost host) { Host = host; }

        /// <summary>What the page may use of the launcher (Android: act).</summary>
        public IPageHost Host { get; }

        public abstract string Key { get; }
        public abstract View Root { get; }

        /// <summary>
        /// Where the focus was when the page was left: an item of the page, or nothing selected (<see cref="LastParked"/>,
        /// Start only). Null and not parked: the page's default focus next time.
        /// </summary>
        public IFocusItem LastFocus;
        public bool LastParked;

        /// <summary>The item the focus goes to when the page is entered (a pure query; null: none, nothing selected).</summary>
        public abstract IFocusItem DefaultFocus();

        /// <summary>
        /// The art behind the page (<see cref="ThemeArt"/>: an art name of the design, or `img:&lt;url&gt;`, an item's picture);
        /// null = the page's own art (<see cref="Navi.Core.Theming.Theme.Pages"/>).
        /// </summary>
        public virtual string Art => null;

        /// <summary>A full-screen view (the music player, HDMI) or a subpage: no header tools over it.</summary>
        public virtual bool Fullscreen => false;

        /// <summary>Start opens with its primary action focused when the selected layout has one (else nothing is selected).</summary>
        public virtual bool StartFocused => false;

        /// <summary>
        /// The way from Start to this page's current view, Start not included (a destination: its title), for a design that
        /// draws it as its path (Android's Fokus: „Home · Serien · Nordlicht“). Klar draws none.
        /// </summary>
        public virtual IReadOnlyList<Crumb> Crumbs()
        {
            var d = Nav.Get(Key);
            return d == null ? new Crumb[0] : new[] { new Crumb(d.Title(), () => { }) };
        }

        /// <summary>
        /// The sections the page switches between as they stand now (Ansehen's Filme · Serien · …, Musik's library), for a
        /// design's header to draw; null = none at this view (a details view, a design that draws its own switch: Klar).
        /// </summary>
        public virtual Sections Sections() => null;

        /// <summary>
        /// The page's looks as they show now (Android's Screen.views: a design's header opens them, Fokus's views tool —
        /// Zuhause's „Übersicht anpassen“); null = none.
        /// </summary>
        public virtual System.Action Views() => null;

        /// <summary>
        /// Whether the page is still loading what its first frames show (Start: every card's first answer and its pictures,
        /// shown); then [whenLoaded] runs once, on the UI thread. False: loaded now, [whenLoaded] is not kept.
        /// </summary>
        public virtual bool Loading(Action whenLoaded) => false;

        /// <summary>Where Down from the header's tools goes; null: the nearest item below them.</summary>
        public virtual IFocusItem HeaderDown() => null;

        /// <summary>
        /// Built ahead, in a step before <see cref="Prepare"/>: the views its data needs (Musik: the tabs and the service
        /// switch), so neither step holds the TV's UI thread long; false when there are none (no step of its own).
        /// </summary>
        public virtual bool PrepareViews() => false;

        /// <summary>Built ahead of time (idle after start): load data now, so the first opening is instant.</summary>
        public virtual void Prepare() { }

        /// <summary>
        /// Built ahead, after <see cref="Prepare"/>: loads the pictures the page's first steps show besides the first one
        /// (Spielen: every console's art for its hero), so the first move onto one does not wait for its decode.
        /// [done] on the UI thread when they are there (at once when there are none).
        /// </summary>
        public virtual void WarmPictures(Action done) => done();

        /// <summary>
        /// One step of building ahead what this page opens next (the stack's likely views as its spares, one view or
        /// one card of a view's pool a step): false when everything is built. The <see cref="Prebuilder"/> calls it in idle
        /// time, also while the page shows, never while Navi is behind another app.
        /// </summary>
        public virtual bool BuildAhead() => false;

        /// <summary>
        /// The pages of other keys this page opens (Einstellungen: the setup wizard): built ahead by the
        /// <see cref="Prebuilder"/> once this page shows, as its far views are (not for every page at the start).
        /// </summary>
        public virtual IReadOnlyList<string> Opens => System.Array.Empty<string>();

        /// <summary>Memory short (Navi behind another app, the player): what was built ahead goes; it is built again later.</summary>
        public virtual void DropAhead() { }

        /// <summary>
        /// Every minute while Navi is in front: what was built ahead for a page not shown for long goes (the views
        /// further away than one OK, <see cref="StackScreen"/>).
        /// </summary>
        public virtual void DropStale() { }

        /// <summary>
        /// The page is opened by going to it (not by Back, not by Navi coming to the front again): a page with steps
        /// starts over. Runs before <see cref="OnShow"/>.
        /// </summary>
        public virtual void OnOpen() { }

        /// <summary>On screen while Navi is in front (again after another app); <see cref="OnHide"/> when it leaves the screen or Navi pauses.</summary>
        public virtual void OnShow() { }
        public virtual void OnHide() { }

        /// <summary>A page of one request (a pairing, a phone page for one service): dropped (views and all) once it is left.</summary>
        public virtual bool OneShot => false;

        /// <summary>Return true when the page handled Back itself (e.g. closing a tab).</summary>
        public virtual bool OnBack() => false;

        /// <summary>Shows a section of the page (Ansehen: "for_you", "live" …; Einstellungen: a category).</summary>
        public virtual void ShowSection(string section) { }

        /// <summary>
        /// The control API's navigate (docs/api.md → Navigation): a view of the page (Zuhause "overview"/"all",
        /// Filme/Serien "poster", "wide", "list", "compact"). False when the page has no such view.
        /// </summary>
        public virtual bool ShowView(string view) => false;

        /// <summary>The control API's navigate: library item [itemId]'s details page; false when the page has none.</summary>
        public virtual bool ShowItem(string itemId) => false;

        /// <summary>The hour changed (Start's greeting follows the time of day).</summary>
        public virtual void OnHour(int hour) { }

        /// <summary>
        /// Memory is short or the page is hidden for long: its decoded pictures go (they come again when it shows).
        /// Cheap; UI thread; nothing while the page is on screen.
        /// </summary>
        public virtual void DropPictures() { }

        // ---- placement (Tizen: Android lays a page out in the margins the activity gives it) ----------------------------

        /// <summary>The page's width on screen (the screen's, less the kit's inset).</summary>
        public int Width { get; private set; } = Ui.W;

        /// <summary>The host puts the page at [left] with [width] (the kit's inset); <see cref="OnWidth"/> when it changed.</summary>
        internal void Place(int left, int width)
        {
            if ((int)Root.PositionX != left)
            {
                Root.PositionX = left;
                // Glass samples the background where a card is on screen: it moved with the page.
                Glass.Moved(Root);
                Moved();
            }
            if (width == Width) return;
            Width = width;
            OnWidth();
        }

        /// <summary>The page got another width (once, when it is first placed): a page laid out by width lays out again.</summary>
        protected virtual void OnWidth() { }

        // ---- focus (Tizen) -------------------------------------------------------------------------------------------

        /// <summary>
        /// Changes when the focused item moved on screen without a focus change (a scroll, new rows): the fairy reads her
        /// target again (it is computed only when this or the focus changes).
        /// </summary>
        public int Version { get; private set; }

        /// <summary>The focused item (or the page's spot) moved on screen.</summary>
        public void Moved() => Version++;

        /// <summary>Where the fairy hovers while nothing of the page has the focus (x, y, scale on screen): Android's home point.</summary>
        public virtual (float x, float y, float scale) HomeAnchor() => Fairy.Home;

        /// <summary>
        /// The items the focus may move to now (Android's focusables): by default every <see cref="IFocusItem"/> below
        /// <see cref="Root"/> that is shown with all its parents and can take the focus (<see cref="IFocusable"/>). Asked
        /// per key (Android searches per key too) and by the pointer.
        /// </summary>
        public virtual void Focusables(List<IFocusItem> into) => Collect(Root, into);

        /// <summary>The shown, focusable items below [v] in drawing order (a hidden group's items are left out).</summary>
        protected static void Collect(View v, List<IFocusItem> into)
        {
            var kids = v.Children;
            for (int i = 0; i < kids.Count; i++)
            {
                var c = kids[i];
                var item = c as IFocusItem;
                // Leaves that are no item cost nothing (no native call); groups and items are asked whether they show.
                if (item == null && c.Children.Count == 0) continue;
                if (!c.Visibility) continue;
                if (item != null && (!(item is IFocusable f) || f.Focusable)) into.Add(item);
                if (c.Children.Count > 0) Collect(c, into);
            }
        }

        /// <summary>
        /// The explicit neighbour of [from] in [dir] (a page's own rule: Android's nextFocus*Id and the focusSearch of a
        /// group); null: Android's geometry decides; [from] itself: the focus stays.
        /// </summary>
        public virtual IFocusItem Next(IFocusItem from, FocusDirection dir) => null;

        /// <summary>A key for the page before the focus moves (DALi names: "Left", "Return" …); true = handled.</summary>
        public virtual bool OnKey(string key) => false;

        /// <summary>A key let go while the focus is on the page and its item did not take it (Android's onKeyUp); true = handled.</summary>
        public virtual bool OnKeyUp(string key) => false;

        /// <summary>The focus moved onto [item] of this page (null: off the page, or nothing selected).</summary>
        public virtual void OnFocus(IFocusItem item) { }

        /// <summary>Puts the focus on [item] (Android's requestFocus): only on the page shown; false otherwise.</summary>
        protected bool RequestFocus(IFocusItem item) => Host.RequestFocus(this, item);

        /// <summary>Whether [item]'s view lies below this page's root.</summary>
        public bool Contains(IFocusItem item)
        {
            for (var v = item?.View; v != null; v = v.GetParent() as View) if (v == Root) return true;
            return false;
        }

        /// <summary>
        /// [item]'s focus rectangle on screen (Android's getFocusedRect in the window): its resting bounds (no focus scale),
        /// or the part it names itself (<see cref="IFocusArea"/>).
        /// </summary>
        public static FocusRect RectOf(IFocusItem item)
        {
            if (item is IFocusArea a) return a.FocusArea();
            var v = item.View;
            var (x, y) = Ui.TopLeft(v);
            return FocusRect.Of(x, y, v.SizeWidth, v.SizeHeight);
        }
    }

    /// <summary>
    /// A place on the way from Start to what shows (<see cref="Screen.Crumbs"/>): its name and how to go back there (Android's
    /// host/Screen.kt; the Fokus design draws them as its path).
    /// </summary>
    sealed class Crumb
    {
        public readonly string Label;
        public readonly Action Go;

        public Crumb(string label, Action go) { Label = label; Go = go; }
    }

    /// <summary>
    /// One entry of a page's section switch (<see cref="Screen.Sections"/>): its name and what choosing it does; [Go] gets the
    /// item that was chosen (a sheet opened from it returns its focus there). Design-neutral: Fokus draws the entries in the
    /// middle of its header line, another design may draw them its own way or not at all.
    /// </summary>
    sealed class Section
    {
        public readonly string Label;
        public readonly Action<IFocusItem> Go;

        public Section(string label, Action<IFocusItem> go) { Label = label; Go = go; }
    }

    /// <summary>A page's section switch as it stands now: its [Entries] and the [Active] one's index (−1: none).</summary>
    sealed class Sections
    {
        public readonly IReadOnlyList<Section> Entries;
        public readonly int Active;

        public Sections(IReadOnlyList<Section> entries, int active) { Entries = entries; Active = active; }
    }

    /// <summary>Something the remote can select: shows focus, offers a fairy anchor, does something on OK.</summary>
    interface IFocusItem
    {
        View View { get; }
        void SetFocused(bool on);
        (float x, float y, float scale) Anchor();
        Action Ok { get; set; }
    }

    /// <summary>An item with its own D-pad moves inside (the programme guide); false = the page moves the focus.</summary>
    interface IKeyItem
    {
        bool HandleKey(string k);
    }

    /// <summary>An item that hears a key being let go (Android's onKeyUp: the slider sends its final value then); true = handled.</summary>
    interface IKeyUpItem
    {
        bool KeyUp(string key);
    }

    /// <summary>An item that cannot take the focus right now (Android's isFocusable false: a glass panel, a disabled row).</summary>
    interface IFocusable
    {
        bool Focusable { get; }
    }

    /// <summary>
    /// An item whose focus rectangle is not its bounds (Android's getFocusedRect: the controls draw their glow in a
    /// larger room, which overlaps their neighbours; FocusItem's shape): the rectangle on screen, at its resting place.
    /// </summary>
    interface IFocusArea
    {
        FocusRect FocusArea();
    }

    /// <summary>
    /// Root of a page (Android's PageLayout): a plain full-screen container placed by its top-left corner. DALi fades a
    /// group without an offscreen layer, so fading it costs nothing extra (Android: hasOverlappingRendering false).
    /// </summary>
    class PageLayout : View
    {
        public PageLayout()
        {
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D(Ui.W, Ui.H);
        }
    }
}
