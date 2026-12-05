using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Stack
{
    /// <summary>
    /// A page made of a stack of views (Android's ui/pages/StackScreen.kt; Ansehen, Musik, Spielen, Zuhause,
    /// Einstellungen, Suche, Profil): the first view stays, a card or an action pushes one, Back closes the top view's
    /// panel, then goes up to its chooser, then pops it and restores its focus (a grid cell: its item, wherever the grid
    /// scrolled); Back on the first view leaves the page. Views are reused from a pool of at most one spare per type, and a
    /// view of a moment (<see cref="StackPage.Transient"/>) leaves the stack when the page is left: the bookkeeping is
    /// Navi.Core's <see cref="ViewStack{V}"/> (CoreCheck runs it), this class does what it means on screen. The page's
    /// background and header follow the top view (<see cref="Art"/>, <see cref="Fullscreen"/>).
    ///
    /// Tizen: the views the page opens most (<see cref="Likely{T}"/>: details, an album, a room …) are built ahead as the
    /// stack's spares in the Prebuilder's idle steps (<see cref="BuildAhead"/>: one view, then its cards one a step), so
    /// a first opening only binds; a push that took one asks for the next (<see cref="IPageHost.BuildAhead"/>). Memory
    /// stays bounded: the views one OK from the page's first view (near) are built for every page; the others (an
    /// overview, genres, an artist, the scenes, a choice …) only while the page shows, and they go when it was not shown
    /// for <see cref="FarKeepMs"/> (<see cref="DropStale"/>, Idle's ten minutes).
    /// </summary>
    abstract class StackScreen : Screen, IStackHost, ViewStack.IDisplay<StackPage>
    {
        static AlphaFunction decel;
        readonly FixedLayer layer = new FixedLayer();
        protected readonly ViewStack<StackPage> Stack;
        readonly List<IFocusItem> scratch = new List<IFocusItem>();
        /// <summary>The views built ahead as spares, in this order (<see cref="Likely{T}"/>).</summary>
        readonly List<(Type type, Func<StackPage> make, bool again, bool near)> likely = new List<(Type, Func<StackPage>, bool, bool)>();
        /// <summary>A page not shown for this long loses its far spares (Idle's rule: ten minutes).</summary>
        const long FarKeepMs = Navi.Core.Util.Idle.IdleMs;
        /// <summary>When the page last showed or hid (Idle's clock); long.MinValue: never shown.</summary>
        long seenAt = long.MinValue;
        /// <summary>The spare built last and the pools it still grows a card a step.</summary>
        StackPage growing;
        List<IGrowable> pools;
        int growSteps;
        /// <summary>
        /// The sheet of a media card's options (<see cref="Options"/>), a confirmation or a long text: the design's
        /// (<see cref="DesignKit.NewSheet"/>), made when the page first builds ahead.
        /// </summary>
        Sheet sheet;
        /// <summary>The form sheets made for this stack (one per type: the request and problem sheets, H2), and those built ahead.</summary>
        readonly List<FormSheet> forms = new List<FormSheet>();
        readonly List<(Type type, Func<FormSheet> make)> likelyForms = new List<(Type, Func<FormSheet>)>();
        /// <summary>Views and forms built ahead only while a condition holds (the request pages while the request service is ready).</summary>
        readonly Dictionary<Type, Func<bool>> wanted = new Dictionary<Type, Func<bool>>();

        protected StackScreen(IPageHost host, Theme th) : base(host)
        {
            Th = th;
            Stack = new ViewStack<StackPage>(this);
        }

        public Theme Th { get; }
        public IPageHost Main => Host;
        public override View Root => layer;
        public override string Art => Stack.Views.Count > 0 ? Top.Art : null;
        public override bool Fullscreen => Stack.Views.Count > 0 && Top.Fullscreen;
        protected StackPage Top => Stack.Top;
        /// <summary>The top view's type (/perf's key frames: "watch/DetailsPage").</summary>
        public string TopName => Stack.Views.Count > 0 ? Top.GetType().Name : null;

        /// <summary>Puts the first view in place (from the subclass's constructor, once its view exists).</summary>
        protected void Begin(StackPage first) => Stack.Begin(first);

        public override IFocusItem DefaultFocus() => Top.DefaultFocus();

        public override IFocusItem HeaderDown() => Top.HeaderDown();

        /// <summary>The top view's looks (<see cref="StackPage.Looks"/>).</summary>
        public override Action Views() => Stack.Views.Count > 0 ? Top.Looks : null;

        /// <summary>
        /// The first view names the destination (its own <see cref="StackPage.Crumb"/>, else the destination's title), then
        /// every view above it that names itself; each part leads back to its view (<see cref="PopToIndex"/>).
        /// </summary>
        public override IReadOnlyList<Crumb> Crumbs()
        {
            var outp = new List<Crumb>();
            var views = Stack.Views;
            if (views.Count == 0) return base.Crumbs();
            var first = views[0].Crumb ?? (base.Crumbs().Count > 0 ? base.Crumbs()[0].Label : null);
            if (first != null) outp.Add(new Crumb(first, () => PopToIndex(0)));
            for (int i = 1; i < views.Count; i++)
            {
                int at = i;
                var label = views[i].Crumb;
                if (label != null) outp.Add(new Crumb(label, () => PopToIndex(at)));
            }
            return outp;
        }

        /// <summary>Back to the [i]-th view of the stack (a part of a design's path chosen), one animated step; the top view: nothing.</summary>
        public void PopToIndex(int i) => Stack.PopToIndex(i);

        /// <summary>While the page shows: a change in the library reaches the view on top (<see cref="StackPage.LibraryChanged"/>).</summary>
        IDisposable library;

        public override void OnShow()
        {
            seenAt = Navi.Core.Util.Idle.Clock();
            Host.BuildAhead(this);
            library?.Dispose();
            library = Navi.Core.Content.MediaRepo.Listen(() => { if (Stack.Views.Count > 0) Top.LibraryChanged(); });
            Stack.OnShow();
            // The shell puts the focus on DefaultFocus (or where it was) right after this, and the page's data may bind after
            // this too: then a row not ready yet takes the focus over from its stand-in.
            var placed = Top.DefaultFocus();
            Ui.Post(() => { if (Host.Current == this) Top.ClaimFocus(placed); });
        }

        public override void OnHide()
        {
            library?.Dispose();
            library = null;
            sheet?.Close(focus: false);
            // A form waiting for the phone page (s4's note) stays open behind it.
            foreach (var f in forms) if (!f.KeepOnHide) f.Close(focus: false);
            seenAt = Navi.Core.Util.Idle.Clock();
            // Views of a moment left: the shell restores the page's focus from here when it shows the page again.
            if (Stack.OnHide()) { LastFocus = Top.LastFocus; LastParked = false; }
        }

        /// <summary>
        /// The options sheet first, then the top view's panel, then up to its chooser (<see cref="StackPage.BackToTop"/>),
        /// else it is popped.
        /// </summary>
        /// <summary>The focus moved: the top view hears it (<see cref="StackPage.FocusMoved"/>).</summary>
        public override void OnFocus(IFocusItem item)
        {
            base.OnFocus(item);
            if (Stack.Views.Count > 0) Top.FocusMoved(item);
        }

        public override bool OnBack()
        {
            if (sheet != null && sheet.IsOpen) { sheet.Close(focus: true); return true; }
            foreach (var f in forms) if (f.IsOpen) { f.Close(focus: true); return true; }
            // A design that draws the page's sections in its header (Android's Fokus): Back from the switch leaves the view,
            // Back from the content goes to the active section first. Klar draws none (both hooks off): the stack decides.
            if (Host.Kit.SectionHasFocus()) return Stack.Pop(animate: true);
            var part = Host.Kit.SectionPart();
            if (part == null) return Stack.OnBack();
            if (Top.Dismiss()) return true;
            if (Contains(Host.Focused) && Host.RequestFocus(this, part)) return true;
            return Top.BackToTop() || Stack.Pop(animate: true);
        }

        // ---- the options of a media card (owner 2026-11-29, d1) -----------------------------------------------------

        /// <summary>The page has media cards with options (a long OK): its sheet is built ahead with its views.</summary>
        protected virtual bool HasOptions => false;

        Sheet Sheet()
        {
            if (sheet != null) return sheet;
            sheet = Host.Kit.NewSheet(Th);
            layer.Add(sheet);
            return sheet;
        }

        public Sheet Options(FocusItem lit, string title, string line, IReadOnlyList<SheetEntry> actions, IReadOnlyList<SheetEntry> links)
        {
            if (Host.Current != this || actions.Count + links.Count == 0) return null;
            var s = Sheet();
            s.Open(lit, title, line, actions, links, GiveBack);
            return s;
        }

        /// <summary>
        /// This stack's form sheet of type [T] (made by [make] the first time, then the same one, built ahead when the screen
        /// named it with <see cref="LikelyForm{T}"/>); the caller binds and opens it.
        /// </summary>
        public T Form<T>(Func<T> make) where T : FormSheet
        {
            foreach (var f in forms) if (f is T t) return t;
            var made = make();
            AddForm(made);
            return made;
        }

        void AddForm(FormSheet f)
        {
            f.GiveBack = GiveBack;
            forms.Add(f);
            layer.Add(f);
        }

        /// <summary>A form sheet this page opens (the request sheet of its details): built ahead with the views, a part a step.</summary>
        protected void LikelyForm<T>(Func<T> make, Func<bool> when = null) where T : FormSheet
        {
            likelyForms.Add((typeof(T), () => make()));
            if (when != null) wanted[typeof(T)] = when;
        }

        bool Wanted(Type t) => !wanted.TryGetValue(t, out var w) || w();

        public bool OpenItem(MediaItem item) => Host.Kit.OpenItem(this, item);

        public bool OpenAll(MediaKind kind) => Host.Kit.OpenAll(this, kind);

        public bool OpenRequestTitle(RequestTitle title) => Host.Kit.OpenRequestTitle(this, title);

        public bool OpenEpisodes(MediaItem series) => Host.Kit.OpenEpisodes(this, series);

        public void Confirm(FocusItem lit, string question, string line, string confirm, Action onConfirm)
        {
            if (Host.Current != this) return;
            Sheet().Confirm(lit, question, line, confirm, onConfirm, GiveBack);
        }

        public void TextSheet(FocusItem lit, string title, string text)
        {
            if (Host.Current != this) return;
            Sheet().ShowText(lit, title, text, GiveBack);
        }

        /// <summary>The focus back on the item a sheet belonged to (a recycled cell: its row's current item), else the view's default.</summary>
        void GiveBack(IFocusItem back)
        {
            if (Host.Current != this) return;
            if (back != null && back.View.HasBody())
            {
                for (var p = back.View.GetParent() as View; p != null && p != Top; p = p.GetParent() as View)
                    if (p is IRecycling r) { if (r.FocusCurrent()) return; break; }
                if (Ui.VisibleChain(back.View) && Host.RequestFocus(this, back)) return;
            }
            Top.FocusDefault();
        }

        public void Push(StackPage page)
        {
            Stack.Push(page);
            Host.BuildAhead(this);
        }

        /// <summary>Replaces the top view by [page] (a scene's confirmation replaces the scene: Back goes to the scenes).</summary>
        public void Replace(StackPage page)
        {
            Stack.Replace(page);
            Host.BuildAhead(this);
        }

        /// <summary>Back to the nearest view of type [T] on the stack (one animated step); false when there is none.</summary>
        public bool PopTo<T>() where T : StackPage => Stack.PopTo<T>();

        /// <summary>Back to the first view without passing the views between (a destination opened again); the caller places the focus.</summary>
        protected void PopToFirst() => Stack.PopToFirst();

        protected bool Pop(bool animate) => Stack.Pop(animate);

        public T Page<T>(Func<T> make) where T : StackPage => Stack.Page(make);

        public void ArtChanged(StackPage page)
        {
            // Its selected item changed: a design may wait until the focus rests there (Fokus's colour field).
            if (page == Top && Host.Current == this) Host.RefreshBackground(rest: true);
        }

        public virtual void Home(string section)
        {
            PopToFirst();
            if (Host.Current == this) Top.FocusDefault();
        }

        /// <summary>Memory: every view's pictures go while the page is not on screen; a view loads them again when it shows.</summary>
        public override void DropPictures() => Stack.DropPictures();

        // ---- building ahead (Tizen) ---------------------------------------------------------------------------------

        /// <summary>
        /// A view this page opens often (from the subclass's constructor): one is built ahead as its spare, unless one of its
        /// type is on the stack ([again]: also then, for a view that opens its own kind — details → similar → details).
        /// [near]: one OK from the page's first view, built for every page; else only while the page shows or showed
        /// within <see cref="FarKeepMs"/>.
        /// </summary>
        protected void Likely<T>(Func<T> make, bool near, bool again = false, Func<bool> when = null) where T : StackPage
        {
            likely.Add((typeof(T), () => make(), again, near));
            if (when != null) wanted[typeof(T)] = when;
        }

        /// <summary>The page shows, or showed within <see cref="FarKeepMs"/>: its far views are built ahead and kept.</summary>
        bool Recent => Host.Current == this || seenAt != long.MinValue && Navi.Core.Util.Idle.Clock() - seenAt < FarKeepMs;

        /// <summary>Not shown for <see cref="FarKeepMs"/>: the far views' spares go (the near ones stay, so a first OK stays instant).</summary>
        public override void DropStale()
        {
            if (Recent) return;
            foreach (var (type, _, again, near) in likely)
            {
                if (near && !again) continue;
                if (!Stack.HasSpare(type)) continue;
                // A near type built again for its own kind (details → similar): one spare of it stays, the extra one goes.
                if (near && !OnStack(type)) continue;
                if (growing != null && growing.GetType() == type) { growing = null; pools = null; }
                Stack.DropSpare(type);
                Diag.Note($"ahead {Key}/{type.Name}: dropped (not shown for {FarKeepMs / 60000} min)");
            }
        }

        /// <summary>
        /// One step: a part of the views on the stack that they still make for their first bind (<see cref="StackPage.GrowAhead"/>:
        /// the first view's list rows), else a card of the spare built last while its pools grow, else the next likely view
        /// without a spare (made with its pools waiting, <see cref="Basics.BuildingAhead"/>); false when every one is built.
        /// </summary>
        public override bool BuildAhead()
        {
            foreach (var v in Stack.Views) if (v.GrowAhead()) return true;
            // The options sheet: its frame, then a row a step (a long OK only binds it).
            if (HasOptions && (sheet == null ? Sheet() != null : sheet.Grow())) return true;
            // The form sheets (H2's request and problem sheets): made, then a part a step.
            foreach (var (type, make) in likelyForms)
            {
                if (!Wanted(type)) continue;
                var f = forms.Find(x => x.GetType() == type);
                if (f == null) { AddForm(make()); return true; }
                if (f.Grow()) return true;
            }
            while (pools != null && pools.Count > 0)
            {
                if (growing.HasBody() && pools[0].Grow()) { growSteps++; return true; }
                pools.RemoveAt(0);
            }
            if (growing != null && growing.HasBody() && growing.GrowAhead()) { growSteps++; return true; }
            if (growing != null)
            {
                if (growing.HasBody()) growing.PrepareFocus();
                Diag.Note($"ahead {Key}/{growing.GetType().Name}: built in {growSteps + 1} steps");
            }
            growing = null;
            pools = null;
            bool recent = Recent;
            foreach (var (type, make, again, near) in likely)
            {
                if (Stack.HasSpare(type) || !again && OnStack(type) || !near && !recent || !Wanted(type)) continue;
                var v = Basics.BuildingAhead(make, out pools);
                if (!Stack.AddSpare(v)) { Ui.DisposeTree(v); pools = null; continue; }
                growing = v;
                growSteps = 0;
                return true;
            }
            return false;
        }

        bool OnStack(Type t)
        {
            foreach (var v in Stack.Views) if (v.GetType() == t) return true;
            return false;
        }

        /// <summary>Memory short: the spares go (built again ahead once Navi is in front).</summary>
        public override void DropAhead()
        {
            Stack.DropSpares();
            growing = null;
            pools = null;
        }

        /// <summary>Without a focus the fairy hovers in the free sky right of the title (the design's spot, <see cref="DesignKit.FairyHome"/>).</summary>
        public override (float x, float y, float scale) HomeAnchor() => Host.Kit.FairyHome();

        /// <summary>
        /// Left/Right never jump up to "‹ Zurück" (Android's StackPage.focusSearch): its pill starts left of the margin, so the
        /// geometry finds it "left of" everything on the margin (DESIGN.md: the arrows go to the spatially nearest element).
        /// Up reaches it.
        /// </summary>
        public override IFocusItem Next(IFocusItem from, FocusDir dir)
        {
            var to = base.Next(from, dir);
            if (to != null || dir != FocusDir.Left && dir != FocusDir.Right || from is IBackItem) return to;
            IFocusMover mover = null;
            for (var v = from.View.GetParent() as View; v != null && mover == null; v = v.GetParent() as View) mover = v as IFocusMover;
            scratch.Clear();
            Focusables(scratch);
            Host.Kit.Focusables(scratch);
            var found = FocusFinder.Find(from, dir, scratch, RectOf, exclude: mover == null ? (Func<IFocusItem, bool>)null : mover.Owns);
            return found is IBackItem ? from : found;
        }

        // ---- what the stack's moves mean on screen (ViewStack.IDisplay) ------------------------------------------------

        bool ViewStack.IDisplay<StackPage>.IsCurrent => Host.Current == this;

        bool ViewStack.IDisplay<StackPage>.OnScreen => Host.Current == this && Host.IsVisible;

        object ViewStack.IDisplay<StackPage>.Focused => Host.Focused;

        void ViewStack.IDisplay<StackPage>.Attach(StackPage v)
        {
            if (v.GetParent() == null) layer.Add(v);
        }

        /// <summary>
        /// [v] leaves for good: hidden now, its views disposed in a calm moment after (Tizen: a view with its cards is
        /// dozens of DALi objects, not for the Back key's frame).
        /// </summary>
        void ViewStack.IDisplay<StackPage>.Detach(StackPage v)
        {
            if (v.Entering != null) { v.Entering.Stop(); v.Entering.Dispose(); v.Entering = null; }
            v.Hide();
            Ui.Later(() =>
            {
                if (!v.HasBody()) return false;
                if (v.GetParent() == layer) layer.Remove(v);
                Ui.DisposeTree(v);
                return false;
            });
        }

        void ViewStack.IDisplay<StackPage>.Reveal(StackPage v) => v.Show();

        /// <summary>Hidden: the shell's focus search skips it, and its views ask for no focus (<see cref="StackPage.RequestFocus"/>).</summary>
        void ViewStack.IDisplay<StackPage>.Conceal(StackPage v) => v.Hide();

        /// <summary>A view comes in: a short fade and rise (one animation per view, reused).</summary>
        void ViewStack.IDisplay<StackPage>.Enter(StackPage v)
        {
            var a = v.Entering;
            if (a == null) v.Entering = a = new Animation(200);
            else { a.Stop(); a.Clear(); }
            if (decel == null) decel = new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut);
            v.Opacity = 0f;
            v.PositionY = (int)Th.Px(14f);
            a.AnimateTo(v, "Opacity", 1f, decel);
            a.AnimateTo(v, "PositionY", 0f, decel);
            a.Play();
        }

        void ViewStack.IDisplay<StackPage>.Stop(StackPage v)
        {
            if (v.Entering == null) return;
            v.Entering.Stop();
            v.Entering.Clear();
            v.Opacity = 1f;
            v.PositionY = 0f;
        }

        void ViewStack.IDisplay<StackPage>.FocusDefault(StackPage v) => v.FocusDefault();

        /// <summary>The view's last focus (a grid or row cell: its item, wherever it scrolled), else its default.</summary>
        void ViewStack.IDisplay<StackPage>.RestoreFocus(StackPage v)
        {
            var f = v.LastFocus;
            if (f != null && f.View.HasBody())
            {
                for (var p = f.View.GetParent() as View; p != null && p != v; p = p.GetParent() as View)
                    if (p is IRecycling r) { if (r.FocusCurrent()) return; break; }
                if (Ui.VisibleChain(f.View) && Host.RequestFocus(this, f)) return;
            }
            v.FocusDefault();
        }

        /// <summary>The top view changed: its background and the header (tools hidden over full-screen views).</summary>
        void ViewStack.IDisplay<StackPage>.Changed()
        {
            // Another view on top (an entry pushed a page, the API navigated): a sheet of the view below goes.
            sheet?.Close(focus: false);
            foreach (var f in forms) f.Close(focus: false);
            if (Host.Current != this) return;
            Host.RefreshBackground();
            Host.Kit.OnShow(this);
        }

        void ViewStack.IDisplay<StackPage>.Sound(string name) => Sounds.Play(name);
    }
}
