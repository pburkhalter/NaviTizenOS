using System.Collections.Generic;
using Navi.Core.Content;
using static Check;

/// <summary>Android's HomeFavoritesTest: Zuhause's favourites as a list: at most six, no doubles, the owner's order.</summary>
static class HomeFavoritesChecks
{
    static readonly IReadOnlyList<string> Six = new[] { "light.a", "light.b", "cover.c", "climate.d", "switch.e", "scene.f" };

    static string L(IEnumerable<string> l) => string.Join(",", l);

    static void Run()
    {
        // addAppendsAtTheEnd
        var (l, r) = HomeFavorites.Add(new[] { "light.a" }, "scene.x");
        Eq(HomeFavorites.Added.Added, r, "favourites: added");
        Eq("light.a,scene.x", L(l), "favourites: appended");

        // addKeepsAFavouriteOnce
        IReadOnlyList<string> start = new[] { "light.a", "light.b" };
        (l, r) = HomeFavorites.Add(start, "light.b");
        Eq(HomeFavorites.Added.Already, r, "favourites: already one");
        True(ReferenceEquals(start, l), "favourites: the same list");

        // aSeventhIsRefused
        (l, r) = HomeFavorites.Add(Six, "light.g");
        Eq(HomeFavorites.Added.Full, r, "favourites: a seventh is refused");
        Eq(L(Six), L(l), "favourites: unchanged when full");
        // One already in a full list is no error.
        Eq(HomeFavorites.Added.Already, HomeFavorites.Add(Six, "scene.f").Result, "favourites: one already in a full list");

        // removeKeepsTheOrder
        Eq("light.a,cover.c,climate.d,switch.e,scene.f", L(HomeFavorites.Remove(Six, "light.b")), "favourites: removed in order");
        Eq(L(Six), L(HomeFavorites.Remove(Six, "light.zzz")), "favourites: removing an unknown one");

        // moveShiftsTheOthers
        Eq("light.b,cover.c,light.a,climate.d,switch.e,scene.f", L(HomeFavorites.Move(Six, 0, 2)), "favourites: moved right");
        Eq("scene.f,light.a,light.b,cover.c,climate.d,switch.e", L(HomeFavorites.Move(Six, 5, 0)), "favourites: moved to the front");
        // One step to the side swaps neighbours.
        Eq("light.b,light.a,cover.c,climate.d,switch.e,scene.f", L(HomeFavorites.Move(Six, 1, 0)), "favourites: neighbours swapped");

        // moveIsClampedToTheList
        Eq("light.b,cover.c,climate.d,switch.e,scene.f,light.a", L(HomeFavorites.Move(Six, 0, 99)), "favourites: clamped to the end");
        True(ReferenceEquals(Six, HomeFavorites.Move(Six, 0, -3)), "favourites: clamped to where it is");
        True(ReferenceEquals(Six, HomeFavorites.Move(Six, 7, 0)), "favourites: an index outside");

        // normalizeDropsBlanksDoublesAndTheRest
        var stored = new[] { "light.a", "", "light.a", " ", "light.b", "cover.c", "climate.d", "switch.e", "scene.f", "light.g" };
        Eq(L(Six), L(HomeFavorites.Normalize(stored)), "favourites: normalized");
    }
}
