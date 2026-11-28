using System;
using System.Collections.Generic;

namespace Navi.Core.Theming
{
    /// <summary>
    /// The arithmetic of the design's components (Android's ui/pages Basics.kt and CoverGrid.kt top-level helpers), kept
    /// here so the checks can run it on the Mac: the room an item needs around its shape for the focus, where lists end,
    /// the design's width estimate, its word wrap and the ellipsis. Pure, any thread.
    /// </summary>
    public static class PageMetrics
    {
        /// <summary>How far the light seam's glow reaches beyond a control's shape, and how far its shadow lies below it (design px).</summary>
        public const float SeamSpread = 26f, SeamDrop = 5f;

        /// <summary>
        /// Where lists, grids and the guide end (design px): above the TV's overscan band (the bottom 5 %), so nothing
        /// focusable sits where a TV may cut it off.
        /// </summary>
        public const float ContentBottom = 1026f;

        /// <summary>The ellipsis Android's TextUtils.ellipsize appends.</summary>
        public const string Ellipsis = "…";

        /// <summary>Room an item needs around its shape for the focus rim (px): the dark edge reaches (focus_width + 4) / 2 outside.</summary>
        public static int RimPad(Theme th) => (int)Math.Ceiling((th.FocusWidth + th.Px(4)) / 2 + 1);

        /// <summary>Room a control with the light seam needs around its shape: its glow and the shadow below.</summary>
        public static int SeamPad(Theme th) => (int)Math.Ceiling(th.Px(SeamSpread + SeamDrop) + 1);

        /// <summary>
        /// The view height (screen px, the rim's room above and below included) of a list or grid whose first row's shape
        /// starts at [top] (screen px), rows [cellH] high and [pitch] apart: only whole rows that end above
        /// <see cref="ContentBottom"/> (the design shows no cut rows; the rest scrolls in with the focus).
        /// </summary>
        public static float RowsHeight(Theme th, float top, float cellH, float pitch)
        {
            int n = Math.Max(1, (int)((th.Px(ContentBottom) - top - cellH) / pitch) + 1);
            return (n - 1) * pitch + cellH + 2 * RimPad(th);
        }

        /// <summary>
        /// The design's width estimate of [s] at [size] px (render.py `text_width`, a conservative Arial approximation):
        /// the design sizes its pills with it, so using it keeps their geometry whatever font draws the label.
        /// </summary>
        public static float DesignWidth(string s, float size)
        {
            double w = 0;
            foreach (var c in s ?? "")
            {
                if (c >= 0x4E00 && c <= 0x9FFF) w += 1.0; // CJK unified ideographs
                else if (" il.,:;!|'`".IndexOf(c) >= 0) w += 0.33;
                else if ("mwMW@%&".IndexOf(c) >= 0) w += 0.98;
                else w += 0.66;
            }
            return (float)w * size;
        }

        /// <summary>
        /// [s] cut to [width] with "…" (Android's TextUtils.ellipsize END: as many characters as fit before the ellipsis),
        /// measured by [measure]; [s] itself when it fits or the width is not known yet (≤ 0).
        /// </summary>
        public static string Fit(string s, Func<string, float> measure, float width)
        {
            s = s ?? "";
            if (width <= 0f || measure(s) <= width) return s;
            int lo = 0, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (measure(s.Substring(0, mid) + Ellipsis) <= width) lo = mid; else hi = mid - 1;
            }
            // A surrogate pair is never split.
            if (lo > 0 && lo < s.Length && char.IsHighSurrogate(s[lo - 1])) lo--;
            return s.Substring(0, lo) + Ellipsis;
        }

        /// <summary>
        /// A multi-line TextView's break (Android's StaticLayout, simple strategy): [s] in lines of at most [width] at the
        /// spaces, a word wider than a line broken by characters (an address), "\n" a break of its own; at most [max]
        /// lines, the rest joining the last one, ellipsized (<see cref="Fit"/>). No text is one empty line (an empty
        /// TextView keeps its line); a width not known yet (≤ 0) breaks only at "\n".
        /// </summary>
        public static List<string> Lines(string s, Func<string, float> measure, float width, int max = int.MaxValue)
        {
            var lines = new List<string>();
            foreach (var para in (s ?? "").Split('\n'))
            {
                var line = "";
                foreach (var word in para.Split(' '))
                {
                    if (word.Length == 0) continue;
                    var cand = line.Length == 0 ? word : line + " " + word;
                    if (width <= 0f || measure(cand) <= width) { line = cand; continue; }
                    if (line.Length > 0) lines.Add(line);
                    line = word;
                    while (line.Length > 1 && measure(line) > width)
                    {
                        int n = FitCount(line, measure, width);
                        lines.Add(line.Substring(0, n));
                        line = line.Substring(n);
                    }
                }
                lines.Add(line);
            }
            max = Math.Max(1, max);
            if (lines.Count > max)
            {
                var rest = string.Join(" ", lines.GetRange(max - 1, lines.Count - max + 1));
                lines.RemoveRange(max - 1, lines.Count - max + 1);
                lines.Add(Fit(rest, measure, width));
            }
            return lines;
        }

        /// <summary>How many characters of [s] fit into [width]: at least one, a surrogate pair kept whole.</summary>
        static int FitCount(string s, Func<string, float> measure, float width)
        {
            int lo = 1, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (measure(s.Substring(0, mid)) <= width) lo = mid; else hi = mid - 1;
            }
            if (lo < s.Length && char.IsHighSurrogate(s[lo - 1])) lo = lo > 1 ? lo - 1 : 2;
            return lo;
        }

        /// <summary>
        /// The design's word wrap (render.py `wrapped`): at most [max] lines of [width], the rest joins the last one, each
        /// line ellipsized (<see cref="Fit"/>).
        /// </summary>
        public static List<string> Wrap(string s, Func<string, float> measure, float width, int max)
        {
            var outp = new List<string>();
            if (max <= 1) { outp.Add(Fit(s, measure, width)); return outp; }
            var lines = new List<string>();
            var line = "";
            foreach (var word in (s ?? "").Split(' '))
            {
                if (word.Length == 0) continue;
                var cand = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && measure(cand) > width) { lines.Add(line); line = word; } else line = cand;
            }
            if (line.Length > 0) lines.Add(line);
            if (lines.Count > max)
            {
                var rest = string.Join(" ", lines.GetRange(max - 1, lines.Count - max + 1));
                lines.RemoveRange(max - 1, lines.Count - max + 1);
                lines.Add(rest);
            }
            foreach (var l in lines) outp.Add(Fit(l, measure, width));
            return outp;
        }
    }

    /// <summary>
    /// The arithmetic of cover grids that share the content width (Android's CoverSize, JVM-tested there): the overview
    /// grids in their sizes and the fixed grids of five.
    /// </summary>
    public static class CoverSize
    {
        /// <summary>A cell's width when [columns] cells share [width], [gap] apart.</summary>
        public static float CellWidth(float width, float gap, int columns) => (width - (columns - 1) * gap) / columns;

        /// <summary>
        /// A cell's height at [columns] a row: the aspect the design's cell has at five ([heightAtFive] high), so five a
        /// row is exactly the design's.
        /// </summary>
        public static float CellHeight(float width, float gap, int columns, float heightAtFive) =>
            columns == 5 ? heightAtFive : CellWidth(width, gap, columns) * heightAtFive / CellWidth(width, gap, 5);
    }
}
