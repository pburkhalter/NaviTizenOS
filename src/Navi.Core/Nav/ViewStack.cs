using System;
using System.Collections.Generic;

namespace Navi.Core.Navigation
{
    /// <summary>
    /// What <see cref="ViewStack{V}"/> needs of its views and its display (outside the generic class, like
    /// <see cref="Navigator"/>), and Back's rule for going up first.
    /// </summary>
    public static class ViewStack
    {
        /// <summary>What the stack needs of a view (Android's StackPage).</summary>
        public interface IView
        {
            /// <summary>A view of a moment (the HDMI view, a scene's confirmation): it leaves the stack when its page is left.</summary>
            bool Transient { get; }
            /// <summary>The focus when another view covered it (Back restores it); the display's focus item, or null.</summary>
            object LastFocus { get; set; }
            /// <summary>Back on this view: true when it closed something of its own (a panel), so the view stays.</summary>
            bool Dismiss();
            /// <summary>Back from deep in the view: true when the focus went up to its chooser (<see cref="BelowChooser"/>).</summary>
            bool BackToTop();
            void OnShown();
            void OnHidden();
            /// <summary>
            /// Before it shows: the pictures it dropped meanwhile come back, also when it was handed out as the spare (its
            /// bind may keep what it showed: the same overview again keeps its place, so new data cannot be counted on).
            /// </summary>
            void RestorePictures();
            /// <summary>Its pictures go (it left the stack for good, became the spare, or memory is short).</summary>
            void DropPictures();
        }

        /// <summary>What the stack's moves mean on screen (Android does them on the views directly).</summary>
        public interface IDisplay<V>
        {
            /// <summary>The stack's page is the one shown (Android: act.current === this).</summary>
            bool IsCurrent { get; }
            /// <summary>The page is shown and Navi is in front: its pictures stay.</summary>
            bool OnScreen { get; }
            /// <summary>The window's focus now (kept as the covered view's <see cref="IView.LastFocus"/>).</summary>
            object Focused { get; }
            /// <summary>[v] into the page's layer, when it is not there yet.</summary>
            void Attach(V v);
            /// <summary>[v] out of the page's layer for good.</summary>
            void Detach(V v);
            void Reveal(V v);
            /// <summary>[v] goes out of sight: hidden, and no focus may land in it any more (a late answer's request).</summary>
            void Conceal(V v);
            /// <summary>[v] comes in: a short fade and rise.</summary>
            void Enter(V v);
            /// <summary>[v]'s running animation stops.</summary>
            void Stop(V v);
            /// <summary>[v]'s default focus (its content's cell takes over when it can).</summary>
            void FocusDefault(V v);
            /// <summary>[v]'s last focus (a grid or row cell: its item, wherever it scrolled), else its default.</summary>
            void RestoreFocus(V v);
            /// <summary>The top view changed: the page's background and header follow it (only while the page is shown).</summary>
            void Changed();
            void Sound(string name);
        }

        /// <summary>
        /// Back goes up first (owner 2026-11-25, „Zurück führt zuerst nach oben“): only a focus whose view starts at or
        /// below the chooser's bottom edge (layout positions, the views' tops and the chooser's height) goes up; on the
        /// chooser's line or above it, Back leaves the view.
        /// </summary>
        public static bool BelowChooser(float focusTop, float chooserTop, float chooserHeight) => focusTop >= chooserTop + chooserHeight;
    }

    /// <summary>
    /// The stack of views of a page (Android's ui/pages/StackScreen.kt, StackScreen, without the views: a state
    /// machine like <see cref="Navigator{P}"/>, so CoreCheck runs it). The first view stays, a card or an action pushes
    /// one, Back pops it and restores its focus, Back on the first view leaves the page. Views are reused from a pool of
    /// at most one spare per type (never one that is on the stack); a popped view becomes the spare without its pictures
    /// (they come back when it shows again), or, when its type has a spare already, leaves the page; so going details
    /// → similar → details … and back never piles up hidden views or pictures. A view of a moment
    /// (<see cref="ViewStack.IView.Transient"/>) leaves the stack when the page is left.
    ///
    /// Tizen: a view is also built ahead as the spare of its type (<see cref="AddSpare"/>, the app's Prebuilder in idle
    /// time: making a view with its cards costs DALi 0.2–1.4 s on the Q60R, which the first opening's key waited for), and
    /// memory short (Navi behind another app, the player) drops every spare (<see cref="DropSpares"/>). Main thread.
    /// </summary>
    public sealed class ViewStack<V> where V : class, ViewStack.IView
    {
        readonly ViewStack.IDisplay<V> display;
        readonly List<V> stack = new List<V>();
        readonly Dictionary<Type, V> spare = new Dictionary<Type, V>();
        /// <summary>Views of a moment left the stack while the page was hidden: its header and focus follow when it shows.</summary>
        bool unwound;

        public ViewStack(ViewStack.IDisplay<V> display) { this.display = display; }

        public V Top => stack[stack.Count - 1];
        public IReadOnlyList<V> Views => stack;
        /// <summary>The views built ahead (a test seam: StackChecks count them).</summary>
        public IEnumerable<V> Spares => spare.Values;

        /// <summary>Puts the first view in place (once, from the page's constructor).</summary>
        public void Begin(V first)
        {
            display.Attach(first);
            stack.Add(first);
        }

        /// <summary>The page shows: the top view starts; when views of a moment left meanwhile, header and focus follow.</summary>
        public void OnShow()
        {
            Shown(Top);
            if (!unwound) return;
            unwound = false;
            display.Changed();
            display.RestoreFocus(Top);
        }

        /// <summary>
        /// The page hides. A view of a moment does not wait for the next visit (the HDMI view after the console started, a
        /// scene's confirmation after the Menu key): it leaves with the views opened from it, the view below shows then,
        /// nothing runs for those in between. True then: the page restores the top view's focus when it shows again.
        /// </summary>
        public bool OnHide()
        {
            Top.OnHidden();
            int first = stack.FindIndex(v => v.Transient);
            if (first < 1) return false;
            while (stack.Count > first) Retire(TakeTop());
            display.Reveal(Top);
            unwound = true;
            return true;
        }

        /// <summary>
        /// Back: the top view closes what it has open first (an overview's „Darstellung“ panel), then the focus goes up to
        /// its chooser, else it is popped; false on the first view (the page leaves).
        /// </summary>
        public bool OnBack() => Top.Dismiss() || Top.BackToTop() || Pop(animate: true);

        /// <summary>Shows [page] on top; Back returns to the view below with its focus.</summary>
        public void Push(V page)
        {
            var old = Top;
            old.LastFocus = display.Focused;
            old.OnHidden();
            Unspare(page);
            display.Attach(page);
            stack.Add(page);
            page.LastFocus = null;
            display.Reveal(page);
            display.Enter(page);
            display.Conceal(old);
            Shown(page);
            display.FocusDefault(page);
            display.Changed();
            display.Sound("page");
        }

        /// <summary>
        /// Replaces the top view by [page]: a scene's confirmation replaces the scene's view, so Back from it goes to the
        /// scenes. The view below keeps the focus it had. [page] may be the top view itself (bound anew: a section switch
        /// that rebinds its view) or the spare; the replaced view becomes the spare of its type unless that is taken.
        /// </summary>
        public void Replace(V page)
        {
            if (stack.Count <= 1) { Push(page); return; }
            var old = TakeTop();
            old.OnHidden();
            // [page] leaves the pool first, so the replaced view of the same type can take its place there (two views of
            // one type alternate: Fokus's Filme ↔ Serien, Musik's sections). Before, the replaced view became the spare and
            // was then removed with it: hidden in the page's layer for good, on the Q60R ≈ 700 views a switch (2026-12-05).
            Unspare(page);
            if (old != page) Retire(old);
            display.Attach(page);
            stack.Add(page);
            page.LastFocus = null;
            display.Reveal(page);
            display.Enter(page);
            Shown(page);
            display.FocusDefault(page);
            display.Changed();
            display.Sound("page");
        }

        /// <summary>Back to the nearest view of type [T] on the stack (one animated step); false when there is none.</summary>
        public bool PopTo<T>() where T : V
        {
            int i = stack.FindLastIndex(v => v is T);
            if (i < 0 || i == stack.Count - 1) return i >= 0;
            return PopToIndex(i);
        }

        /// <summary>
        /// Back to the [i]-th view of the stack (Android's StackScreen.popToIndex: a part of a design's path chosen), one
        /// animated step: the views between leave without showing. False when [i] is not below the top view.
        /// </summary>
        public bool PopToIndex(int i)
        {
            if (i < 0 || i >= stack.Count - 1) return false;
            // The views between leave without showing (they were hidden when covered).
            while (stack.Count > i + 2)
            {
                var v = stack[stack.Count - 2];
                stack.RemoveAt(stack.Count - 2);
                Retire(v);
            }
            return Pop(animate: true);
        }

        /// <summary>
        /// Back to the first view (a destination opened again, an empty list's "Filme entdecken") without passing the views
        /// between: they leave silently, only the first one shows (its watches, its background); the caller places the focus.
        /// </summary>
        public void PopToFirst()
        {
            if (stack.Count <= 1) return;
            bool on = display.IsCurrent;
            if (on) Top.OnHidden();
            while (stack.Count > 1) Retire(TakeTop());
            display.Reveal(Top);
            if (on) { Shown(Top); display.Changed(); }
        }

        /// <summary>Pops the top view; false on the first one.</summary>
        public bool Pop(bool animate)
        {
            if (stack.Count <= 1) return false;
            var page = TakeTop();
            page.OnHidden();
            Retire(page);
            var back = Top;
            display.Reveal(back);
            if (animate) display.Enter(back);
            Shown(back);
            display.RestoreFocus(back);
            if (animate) { display.Changed(); display.Sound("back"); }
            return true;
        }

        /// <summary>A view of type [T] to bind and <see cref="Push"/>: the spare one when it is not on the stack, else a new one.</summary>
        public T Page<T>(Func<T> make) where T : class, V
        {
            if (spare.TryGetValue(typeof(T), out var s) && s is T t && !stack.Contains(t)) return t;
            return make();
        }

        /// <summary>Whether a view of type [t] waits as the spare (<see cref="Page{T}"/> hands it out next).</summary>
        public bool HasSpare(Type t) => spare.ContainsKey(t);

        /// <summary>
        /// [v], built ahead, waits hidden as the spare of its type for <see cref="Page{T}"/>; false (and it is not kept) when
        /// that type has a spare already. A view of the type may be on the stack meanwhile: details → similar → details then
        /// finds one too.
        /// </summary>
        public bool AddSpare(V v)
        {
            if (spare.ContainsKey(v.GetType()) || stack.Contains(v)) return false;
            display.Attach(v);
            display.Conceal(v);
            spare[v.GetType()] = v;
            return true;
        }

        /// <summary>Memory short (Navi behind another app, the player): the spares leave the page for good (built again ahead later).</summary>
        public void DropSpares()
        {
            foreach (var v in spare.Values) display.Detach(v);
            spare.Clear();
        }

        /// <summary>The spare of type [t] leaves the page for good (its page was not shown for long); one on the stack stays.</summary>
        public void DropSpare(Type t)
        {
            if (!spare.TryGetValue(t, out var v)) return;
            spare.Remove(t);
            display.Detach(v);
        }

        /// <summary>Memory: every view's pictures go while the page is not on screen; a view loads them again when it shows.</summary>
        public void DropPictures()
        {
            if (display.OnScreen) return;
            foreach (var v in stack) v.DropPictures();
            foreach (var v in spare.Values) v.DropPictures();
        }

        /// <summary>
        /// [page] goes on the stack: it is no longer its type's spare. Another view waiting as the spare of that type stays
        /// the spare (removing it by type would leave it in the page's layer with nothing holding it).
        /// </summary>
        void Unspare(V page)
        {
            var t = page.GetType();
            if (spare.TryGetValue(t, out var s) && s == page) spare.Remove(t);
        }

        V TakeTop()
        {
            var v = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1);
            return v;
        }

        /// <summary>[v] shows (again): the pictures it dropped meanwhile come back, then its own start (watches, data).</summary>
        void Shown(V v)
        {
            v.RestorePictures();
            v.OnShown();
        }

        /// <summary>
        /// [v] left the stack: hidden, without its pictures; the spare of its type unless there is one already, then it
        /// leaves the page for good.
        /// </summary>
        void Retire(V v)
        {
            display.Stop(v);
            display.Conceal(v);
            v.LastFocus = null;
            v.DropPictures();
            var t = v.GetType();
            if (!spare.TryGetValue(t, out var cur) || cur == v) { spare[t] = v; return; }
            display.Detach(v);
        }
    }
}
