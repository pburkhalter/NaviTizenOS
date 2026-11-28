using System;
using System.Collections.Generic;

namespace Navi.Core.Navigation
{
    /// <summary>The four D-pad directions of a focus search.</summary>
    public enum FocusDirection { Left, Right, Up, Down }

    /// <summary>
    /// A focus rectangle in screen px, Android's Rect (right and bottom exclusive, whole pixels: Tizen's px are Android's
    /// px on the 1920 × 1080 plane, dp × 2, so the integer rules below give Android's answers).
    /// </summary>
    public readonly struct FocusRect : IEquatable<FocusRect>
    {
        public readonly int Left, Top, Right, Bottom;

        public FocusRect(int left, int top, int right, int bottom) { Left = left; Top = top; Right = right; Bottom = bottom; }

        /// <summary>A view's rectangle from its position and size (rounded to whole pixels, edges rounded separately).</summary>
        public static FocusRect Of(float x, float y, float w, float h) =>
            new FocusRect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(x + w), (int)Math.Round(y + h));

        public int Width => Right - Left;
        public int Height => Bottom - Top;

        public bool Equals(FocusRect o) => Left == o.Left && Top == o.Top && Right == o.Right && Bottom == o.Bottom;
        public override bool Equals(object o) => o is FocusRect r && Equals(r);
        public override int GetHashCode() => ((Left * 31 + Top) * 31 + Right) * 31 + Bottom;
        public override string ToString() => $"[{Left},{Top} {Right},{Bottom}]";
    }

    /// <summary>
    /// Android's focus search on rectangles (android.view.FocusFinder, findNextFocusInAbsoluteDirection), so every page
    /// move the focus as on Android without NUI's focus manager: a candidate must lie in the direction; one in the source's
    /// beam (overlapping it across the direction) beats one outside it — sideways always, up and down only while it is
    /// not completely farther than the other — else the smaller 13 × major² + minor² wins (major: the gap along the
    /// direction, minor: the distance between the centre lines). Ties: the earlier item of the list wins (Android: the
    /// view tree's order). An explicit neighbour (Android's nextFocus*Id, a view's own focusSearch) comes first: returning
    /// the focused item itself keeps the focus there. Pure, any thread; checked in FocusFinderChecks.
    /// </summary>
    public static class FocusFinder
    {
        /// <summary>
        /// The item the focus moves to from [focused] in [dir]: [next]'s explicit neighbour when it names a focusable item
        /// (followed through items that are not focusable now, like Android's user-set chain), else the best of
        /// [focusables] by geometry; null when there is none (the caller may hand the key on, e.g. to the header).
        /// [focused] itself is skipped; [rect] gives each item's focus rectangle in one coordinate system; [exclude] leaves
        /// items out without a list of their own (Android: a group that blocks its descendants). Allocates nothing.
        /// </summary>
        public static T Find<T>(T focused, FocusDirection dir, IReadOnlyList<T> focusables, Func<T, FocusRect> rect,
            Func<T, FocusDirection, T> next = null, Func<T, bool> exclude = null) where T : class
        {
            if (focused == null) throw new ArgumentNullException(nameof(focused));
            if (next != null)
            {
                // A chain longer than the list has a loop.
                var n = next(focused, dir);
                for (int k = 0; n != null && k <= focusables.Count; k++, n = next(n, dir))
                {
                    if (n == focused) return focused;
                    if (Contains(focusables, n) && exclude?.Invoke(n) != true) return n;
                }
            }
            return FindFrom(rect(focused), dir, focusables, rect, focused, exclude);
        }

        /// <summary>
        /// The best of [focusables] from the rectangle [source] in [dir] (no item: nothing focused yet, see
        /// <see cref="Edge"/>); [skip] and the [exclude]d are left out. Null when no item lies in that direction.
        /// </summary>
        public static T FindFrom<T>(FocusRect source, FocusDirection dir, IReadOnlyList<T> focusables, Func<T, FocusRect> rect,
            T skip = null, Func<T, bool> exclude = null) where T : class
        {
            // An impossible best to start with: the source moved one width (height) the wrong way, so the first plausible
            // item becomes the best choice.
            FocusRect best;
            switch (dir)
            {
                case FocusDirection.Left: best = Offset(source, source.Width + 1, 0); break;
                case FocusDirection.Right: best = Offset(source, -(source.Width + 1), 0); break;
                case FocusDirection.Up: best = Offset(source, 0, source.Height + 1); break;
                default: best = Offset(source, 0, -(source.Height + 1)); break;
            }
            T closest = null;
            for (int i = 0; i < focusables.Count; i++)
            {
                var f = focusables[i];
                if (f == null || f == skip || exclude?.Invoke(f) == true) continue;
                var r = rect(f);
                if (IsBetterCandidate(dir, source, r, best))
                {
                    best = r;
                    closest = f;
                }
            }
            return closest;
        }

        /// <summary>
        /// Where a search starts when nothing is focused (Android's setFocusTopLeft / setFocusBottomRight): the top-left
        /// corner of [root] for Right and Down, its bottom-right corner for Left and Up, as an empty rectangle.
        /// </summary>
        public static FocusRect Edge(FocusRect root, FocusDirection dir) =>
            dir == FocusDirection.Right || dir == FocusDirection.Down
                ? new FocusRect(root.Left, root.Top, root.Left, root.Top)
                : new FocusRect(root.Right, root.Bottom, root.Right, root.Bottom);

        static bool Contains<T>(IReadOnlyList<T> list, T item) where T : class
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == item) return true;
            return false;
        }

        static FocusRect Offset(FocusRect r, int dx, int dy) => new FocusRect(r.Left + dx, r.Top + dy, r.Right + dx, r.Bottom + dy);

        // ---- Android's rules (FocusFinder.java), the same names ----------------------------------------------------------

        /// <summary>Whether [rect1] is a better candidate than [rect2] for a move from [source] in [dir].</summary>
        public static bool IsBetterCandidate(FocusDirection dir, FocusRect source, FocusRect rect1, FocusRect rect2)
        {
            // To be a better candidate, it needs to be a candidate in the first place.
            if (!IsCandidate(source, rect1, dir)) return false;
            // rect1 is a candidate: if rect2 is not, rect1 is better.
            if (!IsCandidate(source, rect2, dir)) return true;
            // If rect1 is better by beam, it wins; if rect2 is, rect1 cannot be.
            if (BeamBeats(dir, source, rect1, rect2)) return true;
            if (BeamBeats(dir, source, rect2, rect1)) return false;
            // Otherwise the weighted comparison of the major and minor axis.
            return WeightedDistance(MajorAxisDistance(dir, source, rect1), MinorAxisDistance(dir, source, rect1))
                < WeightedDistance(MajorAxisDistance(dir, source, rect2), MinorAxisDistance(dir, source, rect2));
        }

        /// <summary>
        /// One rectangle beats the other by beam when it lies in the source's beam and the other does not: sideways always;
        /// up and down only while the other is not completely closer (its far edge nearer than this one's near edge).
        /// </summary>
        public static bool BeamBeats(FocusDirection dir, FocusRect source, FocusRect rect1, FocusRect rect2)
        {
            var rect1InSrcBeam = BeamsOverlap(dir, source, rect1);
            var rect2InSrcBeam = BeamsOverlap(dir, source, rect2);
            // If rect1 is not exclusively in the source's beam, it does not win.
            if (rect2InSrcBeam || !rect1InSrcBeam) return false;
            // rect1 is in the beam and rect2 is not: if rect2 does not lie in the direction at all (it could be reached by
            // another key), rect1 wins.
            if (!IsToDirectionOf(dir, source, rect2)) return true;
            // Sideways, being exclusively in the beam always wins.
            if (dir == FocusDirection.Left || dir == FocusDirection.Right) return true;
            // Up and down: as long as rect2 is not completely closer, rect1 wins.
            return MajorAxisDistance(dir, source, rect1) < MajorAxisDistanceToFarEdge(dir, source, rect2);
        }

        /// <summary>Fudge-factor the major axis: 13 × major² + minor².</summary>
        public static long WeightedDistance(long majorAxisDistance, long minorAxisDistance) =>
            13 * majorAxisDistance * majorAxisDistance + minorAxisDistance * minorAxisDistance;

        /// <summary>Whether [dest] is a candidate for a move from [src] in [dir]: it lies (at least partly) in that direction.</summary>
        public static bool IsCandidate(FocusRect src, FocusRect dest, FocusDirection dir)
        {
            switch (dir)
            {
                case FocusDirection.Left: return (src.Right > dest.Right || src.Left >= dest.Right) && src.Left > dest.Left;
                case FocusDirection.Right: return (src.Left < dest.Left || src.Right <= dest.Left) && src.Right < dest.Right;
                case FocusDirection.Up: return (src.Bottom > dest.Bottom || src.Top >= dest.Bottom) && src.Top > dest.Top;
                default: return (src.Top < dest.Top || src.Bottom <= dest.Top) && src.Bottom < dest.Bottom;
            }
        }

        /// <summary>Whether the beams of the two rectangles across [dir] overlap (rows for Left/Right, columns for Up/Down).</summary>
        public static bool BeamsOverlap(FocusDirection dir, FocusRect rect1, FocusRect rect2) =>
            dir == FocusDirection.Left || dir == FocusDirection.Right
                ? rect2.Bottom > rect1.Top && rect2.Top < rect1.Bottom
                : rect2.Right > rect1.Left && rect2.Left < rect1.Right;

        /// <summary>Whether [dest] lies completely in [dir] of [src].</summary>
        public static bool IsToDirectionOf(FocusDirection dir, FocusRect src, FocusRect dest)
        {
            switch (dir)
            {
                case FocusDirection.Left: return src.Left >= dest.Right;
                case FocusDirection.Right: return src.Right <= dest.Left;
                case FocusDirection.Up: return src.Top >= dest.Bottom;
                default: return src.Bottom <= dest.Top;
            }
        }

        /// <summary>The gap from [source]'s edge to [dest]'s near edge along [dir] (0 when they overlap).</summary>
        public static int MajorAxisDistance(FocusDirection dir, FocusRect source, FocusRect dest) =>
            Math.Max(0, MajorAxisDistanceRaw(dir, source, dest));

        static int MajorAxisDistanceRaw(FocusDirection dir, FocusRect source, FocusRect dest)
        {
            switch (dir)
            {
                case FocusDirection.Left: return source.Left - dest.Right;
                case FocusDirection.Right: return dest.Left - source.Right;
                case FocusDirection.Up: return source.Top - dest.Bottom;
                default: return dest.Top - source.Bottom;
            }
        }

        /// <summary>The distance from [source]'s edge to [dest]'s far edge along [dir] (at least 1).</summary>
        public static int MajorAxisDistanceToFarEdge(FocusDirection dir, FocusRect source, FocusRect dest) =>
            Math.Max(1, MajorAxisDistanceToFarEdgeRaw(dir, source, dest));

        static int MajorAxisDistanceToFarEdgeRaw(FocusDirection dir, FocusRect source, FocusRect dest)
        {
            switch (dir)
            {
                case FocusDirection.Left: return source.Left - dest.Left;
                case FocusDirection.Right: return dest.Right - source.Right;
                case FocusDirection.Up: return source.Top - dest.Top;
                default: return dest.Bottom - source.Bottom;
            }
        }

        /// <summary>The distance between the centre lines across [dir] (integer halves, as Android's Rect.height() / 2).</summary>
        public static int MinorAxisDistance(FocusDirection dir, FocusRect source, FocusRect dest) =>
            dir == FocusDirection.Left || dir == FocusDirection.Right
                ? Math.Abs(source.Top + source.Height / 2 - (dest.Top + dest.Height / 2))
                : Math.Abs(source.Left + source.Width / 2 - (dest.Left + dest.Width / 2));
    }
}
