using System;
using System.Collections.Generic;

namespace Navi.Core.Navigation
{
    /// <summary>
    /// What <see cref="Navigator{P}"/> needs of its pages and its display (Android's nested types of host/Navigator.kt;
    /// C# keeps them outside the generic class so every page type shares them).
    /// </summary>
    public static class Navigator
    {
        /// <summary>What the navigator needs of a page.</summary>
        public interface IPage
        {
            string Key { get; }
            /// <summary>Leaves for good once hidden (a pairing request): dropped from the pages and the history.</summary>
            bool OneShot { get; }
            /// <summary>Opened by going to it (not by Back, not by Navi coming back to the front).</summary>
            void OnOpen();
            void OnShow();
            void OnHide();
            /// <summary>True when the page handled Back itself (closing a tab).</summary>
            bool OnBack();
            void ShowSection(string section);
        }

        /// <summary>Where the focus goes when a page is shown: its last focus, its default focus, or nowhere (it stays put).</summary>
        public enum Focus { Last, Default, None }

        /// <summary>What showing a page means on screen.</summary>
        public interface IDisplay<P>
        {
            /// <summary>[p]'s default focus.</summary>
            void FocusIn(P p);
            /// <summary>[old] is about to leave the screen: where its focus was is kept.</summary>
            void Leaving(P old);
            /// <summary>[old] leaves the screen (a fade with [animate]); [remove]: its views go for good.</summary>
            void Hide(P old, bool animate, bool remove);
            /// <summary>[p] comes onto the screen (a fade with [animate]).</summary>
            void Reveal(P p, bool animate);
            /// <summary>[p] is the current page now: the header's tools, the sound ([back]: Back's), music, background.</summary>
            void Shown(P p, bool first, bool animate, bool back);
            /// <summary>Puts the focus into [p] as [focus] says.</summary>
            void Focus(P p, Focus focus);
            /// <summary>Start with nothing selected (the fairy at her home point).</summary>
            void Park();
        }
    }

    /// <summary>
    /// The launcher's page stack (Android's host/Navigator.kt, docs/navigation.md): the pages built so far, the one
    /// shown and the history Back walks (pages open on top of each other and Back returns). It decides what shows; what
    /// that looks like (fades, focus, sounds) is its <see cref="Navigator.IDisplay{P}"/>'s. Pages hear when they are opened, shown and
    /// hidden, shown only while Navi is in front (<see cref="Started"/> … <see cref="Stopped"/>): a page switched to while
    /// Navi is behind another app starts nothing until Navi is back. UI thread; checked with fake pages (NavigatorChecks).
    /// </summary>
    public sealed class Navigator<P> where P : class, Navigator.IPage
    {
        readonly Navigator.IDisplay<P> display;
        readonly Func<string, P> build;
        /// <summary>Whether a destination exists now (its plugin, `ui.navHide`): <see cref="Nav.Available"/>.</summary>
        readonly Func<Destination, bool> available;

        public Navigator(Navigator.IDisplay<P> display, Func<string, P> build, Func<Destination, bool> available)
        {
            this.display = display;
            this.build = build;
            this.available = available;
        }

        public P Start { get; private set; }
        readonly Dictionary<string, P> built = new Dictionary<string, P>();
        /// <summary>Every page built so far (shown, hidden, built ahead).</summary>
        public ICollection<P> Pages => built.Values;
        readonly List<P> history = new List<P>();
        /// <summary>The pages Back walks through, oldest first (a test seam: NavigatorChecks read the history; Android's backStack).</summary>
        public IReadOnlyList<P> BackStack => history;
        public P Current { get; private set; }
        /// <summary>Navi is in front: pages are shown and hidden only then.</summary>
        public bool Visible { get; private set; }
        bool goingBack;

        /// <summary>Shows [start] as the first page.</summary>
        public void Begin(P start)
        {
            Start = start;
            built[start.Key] = start;
            Show(start, animate: false);
        }

        /// <summary>
        /// Start in another layout (config `ui.startStyle`: Tizen makes Start once per layout instead of Android's StartStyles
        /// page that swaps them inside): [start] takes the old one's place, in the history too, and shows without a fade when
        /// the old one showed. The caller disposes the old one (returned).
        /// </summary>
        public P ReplaceStart(P start)
        {
            var old = Start;
            if (old == null || old == start) return null;
            Start = start;
            built[start.Key] = start;
            for (int i = 0; i < history.Count; i++) if (history[i] == old) history[i] = start;
            if (Current == old) Show(start, animate: false, focus: Navigator.Focus.Default);
            return old;
        }

        public bool IsBuilt(string key) => built.ContainsKey(key);

        /// <summary>Page [key] if it was built (shown or ahead), else null.</summary>
        public P BuiltPage(string key) => built.TryGetValue(key, out var p) ? p : null;

        /// <summary>Builds page [key] without showing it (<see cref="Add"/> keeps it).</summary>
        public P Make(string key) => build(key);

        /// <summary>Keeps [p] (built ahead) as page [key].</summary>
        public void Add(string key, P p) => built[key] = p;

        P Page(string key)
        {
            if (!built.TryGetValue(key, out var p)) built[key] = p = Make(key);
            return p;
        }

        /// <summary>Opens a page; Back returns to the page we came from. [focus]: where it was (default), or its default focus.</summary>
        public void Open(string key, Navigator.Focus focus = Navigator.Focus.Last)
        {
            var s = Page(key);
            var c = Current;
            if (c != null && c != s)
            {
                history.Remove(s);
                history.Add(c);
            }
            Show(s, focus: focus);
        }

        /// <summary>One page back (Start when there is no history), without asking the page.</summary>
        public void Back()
        {
            goingBack = true;
            P prev;
            if (history.Count == 0) prev = Start;
            else { prev = history[history.Count - 1]; history.RemoveAt(history.Count - 1); }
            Show(prev);
        }

        /// <summary>
        /// Goes to a destination of the navigation model (<see cref="Nav"/>): a page or one of Ansehen's sections, like
        /// <see cref="Open"/> (Back returns), a section selects its tab. A destination that is not available
        /// (live TV without its plugin, switched off) falls back to its parent, else to Start. False when [key] is no
        /// destination (subpages: Open).
        /// </summary>
        public bool Navigate(string key, Navigator.Focus focus = Navigator.Focus.Default)
        {
            var d = Nav.Get(key);
            if (d == null) return false;
            if (!available(d))
            {
                // Its page (live TV without its source, switched off), else Start when the page is gone too.
                var page = d.Parent != null ? Nav.Get(d.Parent) : null;
                d = page != null && available(page) ? page : Nav.Get(Nav.Start);
                if (d == null) return false;
            }
            Go(d, focus);
            return true;
        }

        /// <summary>Shows [d] (known to be available).</summary>
        void Go(Destination d, Navigator.Focus focus)
        {
            if (d.Key == Nav.Start)
            {
                GoHome();
                return;
            }
            var s = Page(d.Screen);
            if (d.Section != null) s.ShowSection(d.Section);
            if (Current != s)
            {
                // A section shows other content than the page was left with: its default focus. The page's last focus
                // belongs to the section shown before (it stayed on that section's pill, V8).
                Open(d.Screen, d.Section != null && focus != Navigator.Focus.None ? Navigator.Focus.Default : Navigator.Focus.Last);
            }
            else if (focus != Navigator.Focus.None) display.FocusIn(s);
        }

        public void GoHome()
        {
            history.Clear();
            Show(Start);
        }

        /// <summary>From outside (API, a deep link): [key] without the way that led to the current page.</summary>
        public void Enter(string key)
        {
            if (key == Nav.Start) GoHome();
            else
            {
                history.Clear();
                if (!Navigate(key)) Open(key);
            }
        }

        public void Show(P s, bool animate = true, Navigator.Focus focus = Navigator.Focus.Last)
        {
            var old = Current;
            var first = old == null;
            if (old == s)
            {
                if (focus != Navigator.Focus.None) display.FocusIn(s);
                return;
            }
            if (old != null)
            {
                display.Leaving(old);
                // While Navi is stopped its page was hidden in Stopped already (the next one shows in Started).
                if (Visible) old.OnHide();
                // A page of one request (a pairing, a phone page for one service) leaves for good once hidden.
                var gone = old.OneShot;
                if (gone)
                {
                    if (built.TryGetValue(old.Key, out var b) && b == old) built.Remove(old.Key);
                    history.Remove(old);
                }
                display.Hide(old, animate, remove: gone);
            }
            display.Reveal(s, animate);
            Current = s;
            var back = goingBack;
            goingBack = false;
            display.Shown(s, first, animate, back);
            if (!back) s.OnOpen();
            if (Visible) s.OnShow();
            display.Focus(s, focus);
        }

        /// <summary>What the remote's Back does: the page's own Back first, then one page back.</summary>
        public void GoBack()
        {
            var c = Current;
            if (c == null) return;
            if (c.OnBack()) return;
            if (c != Start) Back();
            // On Start, Back deselects: nothing focused, the fairy returns to her home point.
            else display.Park();
        }

        /// <summary>
        /// Navi came to the front: the current page shows (also one switched to while Navi was stopped). The app calls
        /// this once the request that brought it there was handled, so only the page that really shows starts its work.
        /// </summary>
        public void Started()
        {
            if (Visible) return;
            Visible = true;
            Current?.OnShow();
        }

        /// <summary>
        /// Navi left the front: the current page hides (its polling stops; the service keeps the API). Not when it never
        /// showed (pages made while Navi was behind).
        /// </summary>
        public void Stopped()
        {
            if (!Visible) return;
            Visible = false;
            Current?.OnHide();
        }
    }
}
