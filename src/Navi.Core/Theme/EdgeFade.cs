using System;

namespace Navi.Core.Theming
{
    /// <summary>
    /// The one fade of every surface whose content scrolls up and down (owner 2026-12-05: „wenn Content overflowt, weil wir
    /// scrollen müssen, den gleichen Fade-Effekt überall“; Android c1b9661's ui/kit/EdgeFade, Fokus's Musik the reference):
    /// content cut by a surface's bottom edge fades over <see cref="Bottom"/> (38 px), by its top edge once scrolled over
    /// <see cref="Top"/> (28 px), only where something crosses the edge, never above the top (at the top edge: below the
    /// bottom) of the content it cuts, the opacity by the distance from the edge.
    ///
    /// Tizen: Android masks the cut strip's pixels in an offscreen layer; DALi on API 5 has no mask for a subtree short of
    /// rendering it again offscreen (a render task each frame), and a baked shade of one colour would show as a band over
    /// Fokus's colour field or Klar's art. So a piece cut by an edge fades as a whole (like Fokus's genre row,
    /// <c>TabStrip</c>): its opacity is the mean of the edge's gradient over the part of it that shows (<see cref="Alpha"/>),
    /// the gradient as long as Android's for a thin piece (a settings row) and longer for a tall one (half its height, at
    /// most <see cref="Stretch"/> times Android's: a poster row peeking in 112 px shows at about half), so what peeks in is
    /// faint and a nearly whole piece nearly opaque; the edge itself stays hard. Alpha only, so it works on any background;
    /// nothing is made, only opacities change, animated with the scroll. Pure (CoreCheck runs it).
    /// </summary>
    public static class EdgeFade
    {
        /// <summary>The fade's length at a surface's top edge (design px).</summary>
        public const float Top = 28f;
        /// <summary>The fade's length at a surface's bottom edge (design px).</summary>
        public const float Bottom = 38f;
        /// <summary>A tall piece's gradient: up to this many times the edge's length (Tizen: the piece fades as a whole).</summary>
        public const float Stretch = 3f;

        /// <summary>
        /// The opacity of content whose shape spans [top]…[bottom] in a surface that shows [from]…[to] (the same
        /// coordinates, the scroll included): 1 unless an edge cuts it — the bottom edge always, the top edge only when
        /// [fadeTop] (scrolled) —, else the mean of the edge's gradient (0 at the edge, 1 at [lenTop] / [lenBottom] px from
        /// it, longer for a tall piece: <see cref="Length"/>) over the part that shows; 0 when none of it shows across a cut.
        /// </summary>
        public static float Alpha(float top, float bottom, float from, float to, bool fadeTop, float lenTop, float lenBottom)
        {
            float a = 1f, h = bottom - top;
            if (lenBottom > 0f && top < to && bottom > to) a = Math.Min(a, Mean(to - Math.Max(top, from), Length(lenBottom, h)));
            if (fadeTop && lenTop > 0f && top < from && bottom > from) a = Math.Min(a, Mean(Math.Min(bottom, to) - from, Length(lenTop, h)));
            return a;
        }

        /// <summary>The gradient for a piece [height] tall: the edge's [length], or half the piece, at most <see cref="Stretch"/> × [length].</summary>
        public static float Length(float length, float height) => Math.Max(length, Math.Min(Stretch * length, height / 2f));

        /// <summary>The mean of the gradient over [shown] px from the edge: [shown] / 2·[length] within the fade, then rising towards 1.</summary>
        static float Mean(float shown, float length)
        {
            if (shown <= 0f) return 0f;
            return shown <= length ? shown / (2f * length) : 1f - length / (2f * shown);
        }
    }
}
