using System.Collections.Generic;
using System.Linq;
using Navi.Core.Navigation;
using static Check;
using Focus = Navi.Core.Navigation.Navigator.Focus;

/// <summary>
/// The page stack (Android's NavigatorTest, case by case, with fake pages and a fake display): history, pages shown only
/// while Navi is in front, one-shot pages, destinations and their fallback, sections' focus, Back on Start, entering from
/// outside.
/// </summary>
static class NavigatorChecks
{
    /// <summary>A page that writes down what happens to it.</summary>
    sealed class FakePage : Navigator.IPage
    {
        public readonly List<string> Events = new List<string>();
        public bool HandlesBack;

        public FakePage(string key, bool oneShot = false) { Key = key; OneShot = oneShot; }

        public string Key { get; }
        public bool OneShot { get; }
        public void OnOpen() => Events.Add("open");
        public void OnShow() => Events.Add("show");
        public void OnHide() => Events.Add("hide");
        public bool OnBack() { Events.Add("back"); return HandlesBack; }
        public void ShowSection(string section) => Events.Add("section:" + section);
        public int Count(string e) => Events.Count(x => x == e);
        public string Last(string prefix) => Events.LastOrDefault(x => x.StartsWith(prefix));
    }

    sealed class FakeDisplay : Navigator.IDisplay<FakePage>
    {
        public readonly List<string> Calls = new List<string>();

        public void FocusIn(FakePage p) => Calls.Add("focusIn:" + p.Key);
        public void Leaving(FakePage old) { }
        public void Hide(FakePage old, bool animate, bool remove) => Calls.Add("hide:" + old.Key + ":" + (remove ? "true" : "false"));
        public void Reveal(FakePage p, bool animate) => Calls.Add("reveal:" + p.Key);
        public void Shown(FakePage p, bool first, bool animate, bool back) => Calls.Add("shown:" + p.Key + ":back=" + (back ? "true" : "false"));
        public void Focus(FakePage p, Focus focus) => Calls.Add("focus:" + p.Key + ":" + focus.ToString().ToUpperInvariant());
        public void Park() => Calls.Add("park");
    }

    /// <summary>Android's setUp: Start shown, Navi in front.</summary>
    sealed class Fixture
    {
        public readonly FakeDisplay Display = new FakeDisplay();
        public readonly Dictionary<string, FakePage> Built = new Dictionary<string, FakePage>();
        public HashSet<string> Unavailable = new HashSet<string>();
        public readonly Navigator<FakePage> Nav;

        public Fixture()
        {
            Nav = new Navigator<FakePage>(Display, key =>
            {
                var p = new FakePage(key, oneShot: key.StartsWith("pair:"));
                Built[key] = p;
                return p;
            }, d => !Unavailable.Contains(d.Key));
            var start = new FakePage("start");
            Built["start"] = start;
            Nav.Begin(start);
            Nav.Started();
        }

        public FakePage Page(string key) => Built[key];
        public string Stack => string.Join(",", Nav.BackStack.Select(p => p.Key));
        public string LastCall(string prefix) => Display.Calls.LastOrDefault(c => c.StartsWith(prefix));
    }

    public static void Run()
    {
        OpenAndBackWalkTheHistory();
        PagesShowOnlyWhileNaviIsInFront();
        MenuKeyFromAnotherAppShowsOnlyStart();
        APageThatNeverShowedDoesNotHide();
        OpenedOnlyWhenGoneTo();
        OneShotPagesLeaveWhenHidden();
        NavigateFallsBackToTheParentAndRejectsSubpages();
        NavigateFallsBackToStartWhenItsPageIsGoneToo();
        ASectionOpensWithItsDefaultFocusAfterAConfigChange();
        APageWithoutSectionKeepsItsLastFocus();
        BackOnStartDeselects();
        EnterFromOutsideDropsTheWay();
        AnotherStartTakesTheOldOnesPlace();
    }

    // Tizen: Start in another layout (`ui.startStyle`, App.SwapStart) replaces the old one, in the history too.
    static void AnotherStartTakesTheOldOnesPlace()
    {
        var f = new Fixture();
        var old = f.Page("start");
        var fresh = new FakePage("start");
        Eq(old, f.Nav.ReplaceStart(fresh), "start swap: the old one is handed back (shown)");
        True(f.Nav.Current == fresh && f.Nav.Start == fresh, "start swap: the new one shows at once");
        Eq("hide", old.Events.Last(), "start swap: the old one hid");
        Eq("show", fresh.Events.Last(), "start swap: the new one showed");
        f.Nav.Open("watch");
        var third = new FakePage("start");
        f.Nav.ReplaceStart(third);
        True(f.Nav.Current == f.Page("watch"), "start swap behind a page: that page stays");
        Eq(0, third.Count("show"), "start swap behind a page: the new Start shows only when gone to");
        f.Nav.Back();
        True(f.Nav.Current == third, "start swap: Back reaches the new Start (the history was updated)");
        Eq(null, f.Nav.ReplaceStart(third), "start swap: the same page again changes nothing");
    }

    // openAndBackWalkTheHistory
    static void OpenAndBackWalkTheHistory()
    {
        var f = new Fixture();
        f.Nav.Open("watch");
        f.Nav.Open("wizard");
        Eq("start,watch", f.Stack, "history: the pages Back walks");
        f.Nav.Back();
        True(f.Nav.Current == f.Page("watch"), "history: back to watch");
        f.Nav.Back();
        True(f.Nav.Current == f.Page("start"), "history: back to start");
        f.Nav.Back(); // no history: Start stays
        True(f.Nav.Current == f.Page("start"), "history: Start stays without history");
    }

    // pagesShowOnlyWhileNaviIsInFront
    static void PagesShowOnlyWhileNaviIsInFront()
    {
        var f = new Fixture();
        f.Nav.Open("watch");
        f.Nav.Stopped();
        Eq("hide", f.Page("watch").Events.Last(), "in front: stopping hides the page");
        // The API switches the page while another app is in front: nothing starts, nothing hides twice.
        var shows = f.Page("start").Count("show");
        f.Nav.GoHome();
        Eq("hide", f.Page("watch").Events.Last(), "in front: no second hide");
        Eq(shows, f.Page("start").Count("show"), "in front: nothing shows behind another app");
        f.Nav.Started();
        Eq("show", f.Page("start").Events.Last(), "in front: Start shows when Navi is back");
        Eq(shows + 1, f.Page("start").Count("show"), "in front: once");
    }

    // menuKeyFromAnotherAppShowsOnlyStart
    static void MenuKeyFromAnotherAppShowsOnlyStart()
    {
        var f = new Fixture();
        f.Nav.Open("watch");
        f.Nav.Stopped();
        var watchShows = f.Page("watch").Count("show");
        // Resume → the Menu key's request (Start) → started: the page left behind does not show on the way.
        f.Nav.GoHome();
        f.Nav.Started();
        f.Nav.Started(); // a second resume changes nothing
        Eq(watchShows, f.Page("watch").Count("show"), "menu key: the page left behind does not show");
        Eq("show", f.Page("start").Events.Last(), "menu key: Start shows");
        var tail = f.Page("start").Events;
        var sinceHide = tail.Skip(tail.FindLastIndex(e => e == "hide") + 1);
        Eq(1, sinceHide.Count(e => e == "show"), "menu key: Start shows once");
    }

    // aPageThatNeverShowedDoesNotHide
    static void APageThatNeverShowedDoesNotHide()
    {
        var f = new Fixture();
        f.Nav.Stopped();
        var events = f.Page("start").Events.Count;
        f.Nav.Stopped(); // stopped again without showing (made while Navi was behind): nothing to stop
        Eq(events, f.Page("start").Events.Count, "never shown: no hide");
    }

    // openedOnlyWhenGoneTo
    static void OpenedOnlyWhenGoneTo()
    {
        var f = new Fixture();
        f.Nav.Open("wizard");
        f.Nav.Open("phone");
        f.Nav.Back();
        var w = f.Page("wizard");
        Eq(1, w.Count("open"), "opened: once by going to it, not by Back");
        f.Nav.Stopped();
        f.Nav.Started();
        Eq(1, w.Count("open"), "opened: not by coming back to the front");
        Eq("show", w.Events.Last(), "opened: shown again");
        f.Nav.GoHome();
        f.Nav.Open("wizard");
        Eq(2, w.Count("open"), "opened: again when gone to again");
    }

    // oneShotPagesLeaveWhenHidden
    static void OneShotPagesLeaveWhenHidden()
    {
        var f = new Fixture();
        f.Nav.Open("pair:a");
        var pair = f.Page("pair:a");
        f.Nav.Open("watch");
        True(f.Display.Calls.Contains("hide:pair:a:true"), "one-shot: removed when hidden");
        True(!f.Nav.Pages.Contains(pair), "one-shot: not among the pages");
        True(!f.Nav.BackStack.Contains(pair), "one-shot: not in the history");
        f.Nav.Back();
        True(f.Nav.Current == f.Page("start"), "one-shot: Back skips it");
        f.Nav.Open("pair:a"); // a new request with the same id is a new page
        True(f.Nav.Current != pair, "one-shot: the same id again is a new page");
    }

    // navigateFallsBackToTheParentAndRejectsSubpages
    static void NavigateFallsBackToTheParentAndRejectsSubpages()
    {
        var f = new Fixture();
        f.Unavailable = new HashSet<string> { "live" };
        True(f.Nav.Navigate("live"), "navigate: an unavailable destination is still handled");
        Eq("watch", f.Nav.Current?.Key, "navigate: falls back to its parent");
        True(!f.Page("watch").Events.Contains("section:live"), "navigate: the unavailable section is not selected");
        True(f.Nav.Navigate("movies"), "navigate: a section");
        Eq("section:movies", f.Page("watch").Last("section:"), "navigate: the section is selected");
        True(!f.Nav.Navigate("wizard"), "navigate: a subpage is no destination");
    }

    // navigateFallsBackToStartWhenItsPageIsGoneToo
    static void NavigateFallsBackToStartWhenItsPageIsGoneToo()
    {
        var f = new Fixture();
        f.Nav.Navigate("music");
        // Ansehen switched off as a whole (Einstellungen → Bereiche: its last section; the API: `watch` itself).
        f.Unavailable = new HashSet<string> { "live", "watch" };
        True(f.Nav.Navigate("live"), "navigate: a section of a page that is gone is still handled");
        Eq("start", f.Nav.Current?.Key, "navigate: falls back to Start when its page is gone too");
    }

    // aSectionOpensWithItsDefaultFocusAfterAConfigChange
    static void ASectionOpensWithItsDefaultFocusAfterAConfigChange()
    {
        var f = new Fixture();
        // Ansehen was left on Apps (its focus on the Apps tab or pill), then another page showed.
        f.Nav.Navigate("apps");
        f.Nav.Navigate("home");
        // A config change while Zuhause shows: nothing changes.
        True(f.Nav.Navigate("movies"), "section focus: navigate to a section");
        True(f.Nav.Current == f.Page("watch"), "section focus: Ansehen shows");
        Eq("section:movies", f.Page("watch").Last("section:"), "section focus: its section is selected");
        // The section's default focus, not the page's last one: that belongs to the section shown before (Ansehen kept
        // the focus on the pill of the section it was left on).
        Eq("focus:watch:DEFAULT", f.LastCall("focus:"), "section focus: its default focus");
        // Back still returns to the page it came from.
        Eq("start,home", f.Stack, "section focus: Back returns to where it came from");
    }

    // aPageWithoutSectionKeepsItsLastFocus
    static void APageWithoutSectionKeepsItsLastFocus()
    {
        var f = new Fixture();
        f.Nav.Navigate("music");
        f.Nav.GoHome();
        f.Nav.Navigate("music");
        Eq("focus:music:LAST", f.LastCall("focus:"), "last focus: a page without section keeps it");
    }

    // backOnStartDeselects
    static void BackOnStartDeselects()
    {
        var f = new Fixture();
        f.Nav.GoBack();
        Eq("park", f.Display.Calls.Last(), "back on Start: deselects");
        f.Nav.Open("watch");
        f.Page("watch").HandlesBack = true;
        f.Nav.GoBack();
        True(f.Nav.Current == f.Page("watch"), "back: a page that handles Back stays");
    }

    // enterFromOutsideDropsTheWay
    static void EnterFromOutsideDropsTheWay()
    {
        var f = new Fixture();
        f.Nav.Open("watch");
        f.Nav.Open("music");
        f.Nav.Enter("wizard");
        // Back from it returns to the page it was opened on, not further.
        Eq("music", f.Stack, "enter: only the page it was opened on");
        Eq("wizard", f.Nav.Current?.Key, "enter: the subpage shows");
        f.Nav.Enter(Nav.Start);
        True(f.Nav.Current == f.Page("start"), "enter: Start");
        Eq(0, f.Nav.BackStack.Count, "enter: Start drops the way");
    }
}
