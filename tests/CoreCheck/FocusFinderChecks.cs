using System.Collections.Generic;
using System.Linq;
using Navi.Core.Navigation;
using static Check;

/// <summary>
/// Android's focus search on rectangles (FocusFinder): moves in a grid, beams (sideways always, up and down only up to a
/// point), the weighted distance, ties (the list's order), explicit neighbours (stay, chains, not focusable now), nothing
/// focused yet, and items left out (exclude). Coordinates are px of the 1920 × 1080 plane, the numbers navi's pages use (dp × 2).
/// </summary>
static class FocusFinderChecks
{
    sealed class Item
    {
        public readonly string Name;
        public readonly FocusRect Rect;
        public Item(string name, int x, int y, int w, int h) { Name = name; Rect = new FocusRect(x, y, x + w, y + h); }
        public override string ToString() => Name;
    }

    static FocusRect R(Item i) => i.Rect;

    static string Name(Item i) => i?.Name ?? "-";

    static string Move(Item from, FocusDirection d, IReadOnlyList<Item> items, System.Func<Item, FocusDirection, Item> next = null) =>
        Name(FocusFinder.Find(from, d, items, R, next));

    /// <summary>[n] cards of w × h in [cols] columns from (x, y), [gap] apart: navi's GridRow.</summary>
    static List<Item> Grid(int n, int cols, int x, int y, int w, int h, int gap) =>
        Enumerable.Range(0, n).Select(i => new Item("c" + i, x + i % cols * (w + gap), y + i / cols * (h + gap), w, h)).ToList();

    public static void Run()
    {
        GridRows();
        Beams();
        WeightedDistance();
        Ties();
        Overrides();
        NothingFocused();
        Excluded();
    }

    static void GridRows()
    {
        // Zuhause's five tiles a row (294 × 180 px, 40 apart), seven tiles: a full row and a short one.
        var g = Grid(7, 5, 144, 300, 294, 180, 40);
        Eq("c1", Move(g[0], FocusDirection.Right, g), "grid: Right to the neighbour");
        Eq("c5", Move(g[0], FocusDirection.Down, g), "grid: Down to the card below");
        Eq("c2", Move(g[1], FocusDirection.Right, g), "grid: Right again");
        Eq("-", Move(g[4], FocusDirection.Right, g), "grid: no wrap at the row's end");
        Eq("-", Move(g[5], FocusDirection.Left, g), "grid: nothing left of the first column");
        Eq("-", Move(g[2], FocusDirection.Up, g), "grid: nothing above the top row");
        Eq("c1", Move(g[6], FocusDirection.Up, g), "grid: Up to the card above");
        // Down from a column the short row does not reach: the nearest card below (c6), not the first (c5).
        Eq("c6", Move(g[3], FocusDirection.Down, g), "grid: Down from a longer column → the nearest below");
        Eq("c6", Move(g[4], FocusDirection.Down, g), "grid: also from the last column");
        Eq("-", Move(g[6], FocusDirection.Down, g), "grid: nothing below the last row");
        // FocusRect.Of rounds a view's float position and size to Android's whole pixels.
        Eq(new FocusRect(144, 300, 438, 480), FocusRect.Of(143.6f, 300.2f, 294.2f, 179.6f), "grid: rectangles in whole pixels");
    }

    static void Beams()
    {
        var src = new Item("src", 0, 0, 200, 100);
        // Sideways, a card in the source's row beats a nearer one that is only partly lower.
        var inBeam = new Item("inBeam", 1200, 0, 200, 100);
        var nearLow = new Item("nearLow", 240, 150, 200, 100);
        Eq("inBeam", Move(src, FocusDirection.Right, new[] { nearLow, inBeam }), "beam: sideways the row's card wins");
        Eq("inBeam", Move(src, FocusDirection.Right, new[] { inBeam, nearLow }), "beam: in either order");
        // Up and down only up to a point: a card far down in the column loses to one completely closer beside it.
        var farBelow = new Item("farBelow", 0, 1000, 200, 100);
        var nearAside = new Item("nearAside", 300, 150, 200, 100);
        Eq("nearAside", Move(src, FocusDirection.Down, new[] { farBelow, nearAside }), "beam: down, a completely closer card wins");
        // … but the column's card wins while the other is not completely closer.
        var below = new Item("below", 0, 160, 200, 100);
        var aside = new Item("aside", 300, 140, 200, 100);
        Eq("below", Move(src, FocusDirection.Down, new[] { aside, below }), "beam: down, the column's card wins otherwise");
        // A card beside that lies only partly below loses to the column's card, even a far one (another key reaches it),
        // though its weighted distance is smaller.
        var partlyBelow = new Item("partlyBelow", 250, 50, 200, 100);
        var farColumn = new Item("farColumn", 0, 400, 200, 100);
        Eq("farColumn", Move(src, FocusDirection.Down, new[] { partlyBelow, farColumn }), "beam: a card not completely below loses");
        True(FocusFinder.BeamsOverlap(FocusDirection.Down, src.Rect, below.Rect), "beam: columns overlap");
        True(!FocusFinder.BeamsOverlap(FocusDirection.Down, src.Rect, nearAside.Rect), "beam: columns apart");
        True(!FocusFinder.IsCandidate(src.Rect, new FocusRect(-10, 0, 190, 100), FocusDirection.Right), "candidate: must reach further right");
        True(FocusFinder.IsCandidate(src.Rect, new FocusRect(150, 300, 250, 400), FocusDirection.Down), "candidate: below, partly beside");
    }

    static void WeightedDistance()
    {
        var src = new FocusRect(0, 0, 200, 100);
        var a = new FocusRect(300, 200, 500, 300);
        Eq(100, FocusFinder.MajorAxisDistance(FocusDirection.Down, src, a), "distance: the gap along the direction");
        Eq(200, FocusFinder.MajorAxisDistanceToFarEdge(FocusDirection.Down, src, a), "distance: to the far edge");
        Eq(300, FocusFinder.MinorAxisDistance(FocusDirection.Down, src, a), "distance: between the centre lines");
        Eq(0, FocusFinder.MajorAxisDistance(FocusDirection.Down, src, new FocusRect(0, 50, 200, 150)), "distance: overlapping = 0");
        Eq(13L * 100 * 100 + 300 * 300, FocusFinder.WeightedDistance(100, 300), "distance: 13 × major² + minor²");
        // The gap along the direction weighs 13 times: out of the beam both, the nearer row wins although it lies twice
        // as far aside (13 × 20² + 600² < 13 × 240² + 300²).
        var nearRowFarAside = new Item("nearRowFarAside", 600, 120, 200, 100);
        var farRowNearAside = new Item("farRowNearAside", 300, 340, 200, 100);
        Eq("nearRowFarAside", Move(new Item("s", 0, 0, 200, 100), FocusDirection.Down, new[] { farRowNearAside, nearRowFarAside }), "distance: the nearer row");
        // Integer halves like Android's Rect.width() / 2: an odd width rounds its centre down (1, not 1.5).
        Eq(2, FocusFinder.MinorAxisDistance(FocusDirection.Down, new FocusRect(0, 0, 3, 1), new FocusRect(2, 5, 4, 6)), "distance: integer centres");
    }

    static void Ties()
    {
        // Two cards mirrored below: equal distances, the earlier in the list wins (Android: the view tree's order).
        var src = new Item("src", 400, 0, 200, 100);
        var left = new Item("left", 100, 200, 200, 100);
        var right = new Item("right", 700, 200, 200, 100);
        Eq("left", Move(src, FocusDirection.Down, new[] { left, right }), "tie: the first of the list");
        Eq("right", Move(src, FocusDirection.Down, new[] { right, left }), "tie: the list's order decides");
        // The focused item itself is never a candidate, also when it is in the list.
        Eq("left", Move(src, FocusDirection.Down, new[] { src, left, right }), "tie: the focused item is skipped");
    }

    static void Overrides()
    {
        var row = Grid(3, 3, 144, 300, 294, 180, 40);
        var header = new Item("header", 1500, 40, 96, 96);
        var chosenPill = new Item("chosenPill", 900, 200, 160, 48);
        var otherPill = new Item("otherPill", 1500, 200, 160, 48);
        var items = new List<Item>(row) { header, chosenPill, otherPill };
        // The header's tools: Down goes to the page's chosen pill, not whichever pill the geometry finds (V6).
        System.Func<Item, FocusDirection, Item> next = (i, d) => i == header && d == FocusDirection.Down ? chosenPill : null;
        Eq("otherPill", Move(header, FocusDirection.Down, items), "override: the geometry alone");
        Eq("chosenPill", Move(header, FocusDirection.Down, items, next), "override: the explicit neighbour wins");
        Eq("-", Move(header, FocusDirection.Up, items, next), "override: other directions keep the geometry");
        // Naming the focused item keeps the focus there (a recycling grid's last row: Down stays).
        System.Func<Item, FocusDirection, Item> stay = (i, d) => d == FocusDirection.Down ? i : null;
        Eq("c0", Move(row[0], FocusDirection.Down, items, stay), "override: itself = stay");
        // A neighbour that is not focusable now (hidden): its own neighbour, else the geometry.
        var hidden = new Item("hidden", 0, 0, 10, 10);
        System.Func<Item, FocusDirection, Item> chain = (i, d) => i == row[0] ? hidden : i == hidden ? row[2] : null;
        Eq("c2", Move(row[0], FocusDirection.Right, items, chain), "override: followed through a hidden item");
        System.Func<Item, FocusDirection, Item> dead = (i, d) => i == row[0] ? hidden : null;
        Eq("c1", Move(row[0], FocusDirection.Right, items, dead), "override: a dead end falls back to the geometry");
        System.Func<Item, FocusDirection, Item> loop = (i, d) => i == row[0] ? hidden : i == hidden ? hidden : null;
        Eq("c1", Move(row[0], FocusDirection.Right, items, loop), "override: a loop ends");
        // An excluded item (a group that blocks its descendants) is neither a neighbour nor a candidate.
        System.Func<Item, bool> noC1 = i => i == row[1];
        System.Func<Item, FocusDirection, Item> toC1 = (i, d) => i == row[0] ? row[1] : null;
        Eq("c2", Name(FocusFinder.Find(row[0], FocusDirection.Right, items, R, toC1, noC1)), "override: excluded items are skipped");
    }

    static void NothingFocused()
    {
        var root = new FocusRect(0, 0, 1920, 1080);
        var g = Grid(6, 3, 144, 300, 294, 180, 40);
        Eq(new FocusRect(0, 0, 0, 0), FocusFinder.Edge(root, FocusDirection.Down), "edge: Down starts top left");
        Eq(new FocusRect(1920, 1080, 1920, 1080), FocusFinder.Edge(root, FocusDirection.Up), "edge: Up starts bottom right");
        Eq("c0", Name(FocusFinder.FindFrom(FocusFinder.Edge(root, FocusDirection.Down), FocusDirection.Down, g, R)), "edge: Down → the top-left card");
        Eq("c5", Name(FocusFinder.FindFrom(FocusFinder.Edge(root, FocusDirection.Up), FocusDirection.Up, g, R)), "edge: Up → the bottom-right card");
    }

    static void Excluded()
    {
        // App's search leaves items of another part out (e.g. the header's tools while a page's own search runs).
        var aside = new Item("x", 84, 300, 80, 80);
        var page = Grid(6, 3, 216, 300, 300, 180, 40);
        var items = new List<Item> { aside };
        items.AddRange(page);
        Eq("x", Move(page[0], FocusDirection.Left, items), "exclude: the plain geometry finds the item beside");
        Eq("-", Name(FocusFinder.Find(page[0], FocusDirection.Left, items, R, exclude: i => i == aside)), "exclude: an excluded item is never chosen");
        Eq("c0", Name(FocusFinder.Find(page[1], FocusDirection.Left, items, R, exclude: i => i == aside)), "exclude: the others are");
    }
}
