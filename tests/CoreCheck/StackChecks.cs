using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Navigation;
using static Check;

/// <summary>
/// The pages' stack of views (P18; Android's StackScreen, which has no JVM test: its rules from StackScreen.kt and
/// docs/design.md → Phase 2a stack, Review fixes, Design review fixes) on a test stack with fake views and a fake
/// display: Back closes a panel first, then goes up to the chooser („Zurück führt zuerst nach oben“), then pops; the pool
/// keeps at most one spare per type and never hands out a view on the stack; views of a moment leave when the page is
/// left; popTo, popToFirst and replace pass the views between silently.
/// </summary>
static class StackChecks
{
    /// <summary>A view that writes down what happens to it; [Below]: the focus lies below its chooser.</summary>
    class View : ViewStack.IView
    {
        public readonly string Name;
        public readonly List<string> Events = new List<string>();
        public bool Panel, HasChooser, Below;
        public string Focus;
        public bool AtStart = true;
        public View(string name) { Name = name; }

        public virtual bool Transient => false;
        public object LastFocus { get; set; }
        public bool Dismiss()
        {
            if (!Panel) return false;
            Panel = false;
            Events.Add("dismiss");
            return true;
        }

        /// <summary>StackPage.backToTop with the views' tops: the chooser at 130, 48 high (a tab), the focus at [Focus]'s top.</summary>
        public bool BackToTop()
        {
            if (!HasChooser || Focus == "chooser") return false;
            if (!ViewStack.BelowChooser(Below ? 700f : 130f, 130f, 48f)) return false;
            AtStart = true;
            Focus = "chooser";
            Events.Add("up");
            return true;
        }

        public void OnShown() => Events.Add("shown");
        public void OnHidden() => Events.Add("hidden");
        public void RestorePictures() => Events.Add("restore");
        public void DropPictures() => Events.Add("drop");
        public override string ToString() => Name;
    }

    sealed class Details : View { public Details(string n) : base(n) { } }
    sealed class Room : View { public Room(string n) : base(n) { } }
    sealed class Hdmi : View { public Hdmi(string n) : base(n) { } public override bool Transient => true; }
    sealed class Sources : View { public Sources(string n) : base(n) { } }

    sealed class Display : ViewStack.IDisplay<View>
    {
        public readonly List<string> Calls = new List<string>();
        public readonly HashSet<View> Attached = new HashSet<View>();
        public readonly HashSet<View> Visible = new HashSet<View>();
        public bool Current = true, Front = true;
        public object Focus;

        public bool IsCurrent => Current;
        public bool OnScreen => Current && Front;
        public object Focused => Focus;
        public void Attach(View v) { if (Attached.Add(v)) Calls.Add("attach:" + v); }
        public void Detach(View v) { Attached.Remove(v); Visible.Remove(v); Calls.Add("detach:" + v); }
        public void Reveal(View v) => Visible.Add(v);
        public void Conceal(View v) => Visible.Remove(v);
        public void Enter(View v) => Calls.Add("enter:" + v);
        public void Stop(View v) { }
        public void FocusDefault(View v) { Focus = v.Name + ":default"; Calls.Add("default:" + v); }
        public void RestoreFocus(View v) { Focus = v.LastFocus ?? v.Name + ":default"; Calls.Add("restore:" + v + "=" + Focus); }
        public void Changed() { if (Current) Calls.Add("changed"); }
        public void Sound(string name) => Calls.Add("sound:" + name);
        public string Last(string prefix) => Calls.LastOrDefault(c => c.StartsWith(prefix, StringComparison.Ordinal));
    }

    sealed class Fixture
    {
        public readonly Display Display = new Display();
        public readonly ViewStack<View> Stack;
        public readonly View Library = new View("library") { HasChooser = true };

        public Fixture()
        {
            Stack = new ViewStack<View>(Display);
            Stack.Begin(Library);
            Display.Reveal(Library);
            Stack.OnShow();
        }

        public string Names => string.Join(",", Stack.Views.Select(v => v.Name));
        public T Page<T>(Func<T> make) where T : View => Stack.Page(make);
    }

    public static void Run()
    {
        BackClosesThePanelThenGoesUpThenPops();
        BackGoesUpOnlyFromBelowTheChooser();
        BackOnTheFirstViewLeavesThePage();
        PushRemembersTheFocusAndPopRestoresIt();
        PoolKeepsOneSparePerType();
        SpareIsNeverAViewOnTheStack();
        ViewsOfAMomentLeaveWhenThePageIsLeft();
        PopToPassesTheViewsBetweenSilently();
        PopToFirstShowsOnlyTheFirstView();
        ReplaceGoesBackToTheViewBelow();
        ReplaceAlternatesTwoViewsOfOneType();
        PicturesStayWhileOnScreen();
        SparesBuiltAheadAreHandedOut();
        DroppedSparesLeaveThePage();
    }

    // Back's order (StackScreen.onBack): the view's panel, then up to its chooser, then pop.
    static void BackClosesThePanelThenGoesUpThenPops()
    {
        var f = new Fixture();
        var d = new Details("details") { HasChooser = true, Below = true, Panel = true };
        f.Stack.Push(d);
        True(f.Stack.OnBack(), "Back with a panel open: handled");
        Eq("dismiss", d.Events.Last(), "the panel closes first");
        Eq("library,details", f.Names, "the view stays");
        True(f.Stack.OnBack(), "Back below the chooser: handled");
        Eq("up", d.Events.Last(), "then the focus goes up");
        Eq("chooser", d.Focus, "to the chooser");
        Eq("library,details", f.Names, "the view still stays");
        True(f.Stack.OnBack(), "Back on the chooser: handled");
        Eq("library", f.Names, "now it pops");
        Eq("sound:back", f.Display.Last("sound:"), "with Back's sound");
    }

    // StackPage.backToTop: only a focus whose view starts at or below the chooser's bottom goes up.
    static void BackGoesUpOnlyFromBelowTheChooser()
    {
        True(ViewStack.BelowChooser(178f, 130f, 48f), "a view starting at the chooser's bottom is below it");
        True(!ViewStack.BelowChooser(177f, 130f, 48f), "one pixel higher is on its line");
        True(!ViewStack.BelowChooser(40f, 130f, 48f), "„‹ Zurück“ and the header lie above it");
        var f = new Fixture();
        f.Library.Below = true;
        f.Library.AtStart = false;
        True(f.Stack.OnBack(), "the first view: Back from deep in it goes up");
        True(f.Library.AtStart, "its list goes back to the start");
        Eq("chooser", f.Library.Focus, "and the chooser takes the focus");
        True(!f.Stack.OnBack(), "the next Back leaves the page");
    }

    static void BackOnTheFirstViewLeavesThePage()
    {
        var f = new Fixture();
        True(!f.Stack.OnBack(), "Back on the first view without a deeper focus: not handled (the page leaves)");
        Eq("library", f.Names, "the first view stays");
        True(!f.Stack.Pop(animate: true), "the first view never pops");
    }

    static void PushRemembersTheFocusAndPopRestoresIt()
    {
        var f = new Fixture();
        f.Display.Focus = "card 3";
        var d = new Details("details");
        f.Stack.Push(d);
        Eq("card 3", f.Library.LastFocus, "the covered view keeps its focus");
        True(!f.Display.Visible.Contains(f.Library), "the covered view is hidden");
        Eq("default:details", f.Display.Last("default:"), "the new view takes its default focus");
        Eq("sound:page", f.Display.Last("sound:"), "with the page sound");
        True(f.Display.Calls.Contains("changed"), "background and header follow the top view");
        True(d.Events.IndexOf("restore") >= 0 && d.Events.IndexOf("restore") < d.Events.IndexOf("shown"), "pictures come back before it starts");
        f.Stack.Pop(animate: true);
        Eq("restore:library=card 3", f.Display.Last("restore:"), "Back restores the focus it had");
        True(d.Events.LastIndexOf("hidden") >= 0 && d.Events.LastIndexOf("hidden") < d.Events.LastIndexOf("drop"), "the popped view stopped, then its pictures went");
    }

    // Review fixes: details → similar → details … and back leaves at most one hidden view per type.
    static void PoolKeepsOneSparePerType()
    {
        var f = new Fixture();
        for (int round = 0; round < 10; round++)
        {
            var a = f.Page(() => new Details("details" + round));
            f.Stack.Push(a);
            var b = f.Page(() => new Details("similar" + round));
            f.Stack.Push(b);
            f.Stack.Pop(animate: true);
            f.Stack.Pop(animate: true);
        }
        Eq("library", f.Names, "back on the first view");
        Eq(2, f.Display.Attached.Count, "the first view and one spare stay in the layer");
        Eq(1, f.Stack.Spares.Count(), "one spare per type");
        var spare = f.Stack.Spares.Single();
        Eq("drop", spare.Events.Last(), "the spare has no pictures");
    }

    static void SpareIsNeverAViewOnTheStack()
    {
        var f = new Fixture();
        var a = new Details("a");
        f.Stack.Push(a);
        f.Stack.Pop(animate: true);
        var again = f.Page(() => new Details("new"));
        True(again == a, "the spare is handed out");
        Eq("drop", a.Events.Last(), "the spare has no pictures yet");
        f.Stack.Push(again);
        // Its bind may keep what it showed (the same overview again): its pictures come back when it shows, whatever the bind did.
        int restore = a.Events.LastIndexOf("restore");
        True(restore > a.Events.LastIndexOf("drop") && restore < a.Events.LastIndexOf("shown"), "a handed-out spare restores its pictures before it starts");
        var other = f.Page(() => new Details("other"));
        True(other != a, "a spare on the stack is never handed out again");
        f.Stack.Push(other);
        Eq("library,a,other", f.Names, "both on the stack");
    }

    // Design review fixes: the HDMI view after the console started, a scene's confirmation after the Menu key.
    static void ViewsOfAMomentLeaveWhenThePageIsLeft()
    {
        var f = new Fixture();
        var room = new Room("room");
        f.Display.Focus = "card";
        f.Stack.Push(room);
        f.Display.Focus = "start console";
        var hdmi = new Hdmi("hdmi");
        f.Stack.Push(hdmi);
        f.Stack.Push(new Sources("sources"));
        f.Display.Current = false;
        True(f.Stack.OnHide(), "views of a moment left");
        Eq("library,room", f.Names, "they leave with the views opened from them");
        True(f.Display.Visible.Contains(room), "the view below shows then");
        True(!hdmi.Events.Contains("shown") || hdmi.Events.LastIndexOf("hidden") > hdmi.Events.LastIndexOf("shown"), "nothing runs for those in between");
        Eq("start console", room.LastFocus, "the page's focus is the room's again");
        f.Display.Current = true;
        f.Stack.OnShow();
        Eq("restore:room=start console", f.Display.Last("restore:"), "showing the page again restores it");
        var g = new Fixture();
        g.Stack.Push(new Room("room"));
        True(!g.Stack.OnHide(), "without views of a moment nothing changes");
        Eq("library,room", g.Names, "the stack stays");
    }

    static void PopToPassesTheViewsBetweenSilently()
    {
        var f = new Fixture();
        var room = new Room("room");
        f.Stack.Push(room);
        var a = new Details("a");
        var b = new Sources("b");
        f.Stack.Push(a);
        f.Stack.Push(b);
        int shownA = a.Events.Count(e => e == "shown");
        True(f.Stack.PopTo<Room>(), "back to the room");
        Eq("library,room", f.Names, "the views between left");
        Eq(shownA, a.Events.Count(e => e == "shown"), "the view between did not show");
        True(!f.Stack.PopTo<Hdmi>(), "no such view: false");
        True(f.Stack.PopTo<Room>(), "already on top: true");
        // A part of Fokus's path chosen (Android's popToIndex): back to that view, the ones between silently.
        var c = new Details("c");
        var d = new Sources("d");
        f.Stack.Push(c);
        f.Stack.Push(d);
        int shownC = c.Events.Count(e => e == "shown");
        True(f.Stack.PopToIndex(1), "path: back to the room");
        Eq("library,room", f.Names, "path: the views above it left");
        Eq(shownC, c.Events.Count(e => e == "shown"), "path: the view between did not show");
        True(!f.Stack.PopToIndex(1), "path: the top view itself: nothing");
        True(!f.Stack.PopToIndex(5), "path: no such view: nothing");
        True(f.Stack.PopToIndex(0), "path: back to the first view");
        Eq("library", f.Names, "path: only the first view");
    }

    static void PopToFirstShowsOnlyTheFirstView()
    {
        var f = new Fixture();
        var a = new Details("a");
        var b = new Room("b");
        f.Stack.Push(a);
        f.Stack.Push(b);
        int shownA = a.Events.Count(e => e == "shown"), shownL = f.Library.Events.Count(e => e == "shown");
        f.Stack.PopToFirst();
        Eq("library", f.Names, "only the first view");
        Eq(shownA, a.Events.Count(e => e == "shown"), "the views between did not show");
        Eq(shownL + 1, f.Library.Events.Count(e => e == "shown"), "the first view starts again");
        var g = new Fixture();
        g.Stack.Push(new Details("x"));
        g.Display.Current = false;
        int before = g.Library.Events.Count(e => e == "shown");
        g.Stack.PopToFirst();
        Eq(before, g.Library.Events.Count(e => e == "shown"), "a page not shown starts nothing");
    }

    static void ReplaceGoesBackToTheViewBelow()
    {
        var f = new Fixture();
        var scenes = new Room("scenes");
        f.Stack.Push(scenes);
        f.Display.Focus = "scene card";
        f.Stack.Push(new Details("scene"));
        f.Stack.Replace(new Sources("done"));
        Eq("library,scenes,done", f.Names, "the confirmation replaces the scene");
        f.Stack.Pop(animate: true);
        Eq("restore:scenes=scene card", f.Display.Last("restore:"), "Back from it goes to the scenes with their focus");
        var g = new Fixture();
        g.Stack.Replace(new Details("only"));
        Eq("library,only", g.Names, "on the first view a replace is a push");
    }

    // The Q60R's crash (2026-12-05): Fokus's Filme ↔ Serien replaced the section's view by a new one of its type; the old
    // one became the spare and was then removed with it, hidden in the layer for good (≈ 700 views a switch, a view made in
    // every key's frame). Now two views of one type alternate through the spare, and nothing stays unheld.
    static void ReplaceAlternatesTwoViewsOfOneType()
    {
        var f = new Fixture();
        var first = f.Page(() => new Details("movies"));
        f.Stack.Push(first);
        int made = 1;
        for (int round = 0; round < 10; round++)
        {
            var next = f.Page(() => { made++; return new Details("section" + round); });
            f.Stack.Replace(next);
        }
        Eq(2, made, "one more view of the type, then the two alternate");
        Eq(3, f.Display.Attached.Count, "the first view, the one shown and the spare: nothing else in the layer");
        Eq(1, f.Stack.Spares.Count(), "the replaced view is the spare");
        True(!f.Stack.Views.Contains(f.Stack.Spares.Single()), "never one on the stack");
        Eq("drop", f.Stack.Spares.Single().Events.Last(), "without its pictures");
        // The top view rebound in place (Replace with itself): no spare taken, nothing retired.
        var top = f.Stack.Top;
        f.Stack.Replace(top);
        Eq(top, f.Stack.Top, "the same view stays on top");
        Eq("shown", top.Events.Last(), "shown again");
        Eq(3, f.Display.Attached.Count, "still nothing more in the layer");
        Eq(1, f.Stack.Spares.Count(), "the spare stays");
        // A view of a type pushed while another of the type waits as the spare: the spare stays held.
        var g = new Fixture();
        g.Stack.AddSpare(new Details("ahead"));
        g.Stack.Push(new Details("direct"));
        Eq("ahead", g.Stack.Spares.Single().Name, "the spare built ahead stays the spare");
    }

    static void PicturesStayWhileOnScreen()
    {
        var f = new Fixture();
        f.Stack.Push(new Details("a"));
        f.Stack.Pop(animate: true);
        int drops = f.Library.Events.Count(e => e == "drop");
        f.Stack.DropPictures();
        Eq(drops, f.Library.Events.Count(e => e == "drop"), "nothing goes while the page is on screen");
        f.Display.Front = false;
        f.Stack.DropPictures();
        Eq(drops + 1, f.Library.Events.Count(e => e == "drop"), "behind another app every view's pictures go");
        Eq("drop", f.Stack.Spares.Single().Events.Last(), "the spare's too");
    }

    // Tizen: views built ahead (the Prebuilder) wait as the spare of their type; one per type.
    static void SparesBuiltAheadAreHandedOut()
    {
        var f = new Fixture();
        var ahead = new Details("ahead");
        True(f.Stack.AddSpare(ahead), "a view built ahead becomes the spare");
        True(f.Display.Attached.Contains(ahead) && !f.Display.Visible.Contains(ahead), "in the page's layer, hidden");
        True(f.Stack.HasSpare(typeof(Details)), "its type has a spare");
        True(!f.Stack.AddSpare(new Details("second")), "one spare per type");
        var got = f.Page(() => new Details("new"));
        True(got == ahead, "the view built ahead is handed out");
        f.Stack.Push(got);
        True(!f.Stack.HasSpare(typeof(Details)), "shown: no spare any more");
        True(!f.Stack.AddSpare(got), "a view on the stack never becomes the spare");
        var next = new Details("next");
        True(f.Stack.AddSpare(next), "while one shows, another is built ahead (details → similar → details)");
        True(f.Page(() => new Details("x")) == next, "and handed out");
        f.Stack.Pop(animate: true);
        Eq(1, f.Stack.Spares.Count(), "the popped one leaves: the type keeps one spare");
    }

    static void DroppedSparesLeaveThePage()
    {
        var f = new Fixture();
        var a = new Details("a");
        f.Stack.AddSpare(a);
        f.Stack.Push(new Room("room"));
        f.Stack.Pop(animate: true);
        Eq(2, f.Stack.Spares.Count(), "two spares");
        f.Stack.DropSpares();
        Eq(0, f.Stack.Spares.Count(), "none left");
        True(!f.Display.Attached.Contains(a), "detached for good");
        Eq("library", f.Names, "the stack stays");
        True(f.Page(() => new Details("fresh")).Name == "fresh", "the next one is made");

        var g = new Fixture();
        var d = new Details("d");
        var r = new Room("r");
        g.Stack.AddSpare(d);
        g.Stack.AddSpare(r);
        g.Stack.DropSpare(typeof(Details));
        True(!g.Stack.HasSpare(typeof(Details)) && g.Stack.HasSpare(typeof(Room)), "one type's spare goes, the others stay");
        True(!g.Display.Attached.Contains(d) && g.Display.Attached.Contains(r), "detached");
        g.Stack.Push(g.Page(() => new Room("x")));
        g.Stack.DropSpare(typeof(Room));
        Eq("library,r", g.Names, "a view on the stack is no spare: it stays");
    }
}
