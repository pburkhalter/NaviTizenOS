using System;
using Navi.Core.Content;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// The design's line icons (Android's Glyphs: 24-unit outlines, 2 units wide, round ends), baked by design.py at the
    /// sizes the cells draw them (`design_glyph_&lt;name&gt;_&lt;size&gt;.png`, white, <see cref="Room"/> px of room around the
    /// icon's box) and tinted per use.
    /// </summary>
    static class Glyphs
    {
        public const int Wide = 0, Poster = 1, List = 2, Compact = 3, Sort = 4, Filter = 5, Star = 6, Check = 7;
        static readonly string[] Names = { "wide", "poster", "list", "compact", "sort", "filter", "star", "check" };
        /// <summary>design.py's GLYPH_ROOM: the picture is the icon's size + 2 × this.</summary>
        public const int Room = 2;

        /// <summary>The icon of a view (in the order of <see cref="LibraryLook"/>).</summary>
        public static int Of(LibraryLook look) => (int)look;

        /// <summary>[kind] at [size] px in [color] (Android's Glyphs.add with Glyphs.paint).</summary>
        public static ImageView Picture(int kind, int size, uint color)
        {
            var v = Basics.Picture($"design_glyph_{Names[kind]}_{size}.png", size + 2 * Room, size + 2 * Room);
            Basics.Tint(v, color);
            return v;
        }

        /// <summary>Puts [v] so its icon's box has its top left at [x], [y] (Android: the path's box at x, y).</summary>
        public static void Place(View v, float x, float y) =>
            v.Position2D = new Position2D((int)Math.Round(x) - Room, (int)Math.Round(y) - Room);
    }

    /// <summary>
    /// Ansehen's line icons (owner 2026-11-29, the approved drafts' ansehen.py ICONS; Android's Glyphs PLAY … RING): white
    /// pictures of design.py (design_line_&lt;icon&gt;_&lt;px&gt;) tinted by their place, the icon's px box centred in the
    /// picture with <see cref="Room"/> around it. The sizes design.py bakes: 25 (the details' action bar), 24 (the sheets'
    /// rows, a button's icon), 22 (the meta line), 17 (a chip on a picture).
    /// </summary>
    static class LineIcons
    {
        public const int Room = 4;
        public const int Bar = 25, Sheet = 24, Meta = 22, Chip = 17;
        /// <summary>The collection pill's › (e5; design.py bakes only the chevron at this size).</summary>
        public const int Pill = 20;

        public static ImageView Picture(string icon, int px, uint color)
        {
            var v = Basics.Picture(File(icon, px), px + 2 * Room, px + 2 * Room);
            Basics.Tint(v, color);
            return v;
        }

        public static string File(string icon, int px) => $"design_line_{icon}_{px}.png";

        /// <summary>Shows [icon] in [v] (a picture made by <see cref="Picture"/> at the same [px]).</summary>
        public static void Set(ImageView v, string icon, int px) => v.ResourceUrl = Basics.Img(File(icon, px));

        /// <summary>Puts [v] (an icon of [px]) with its centre at [cx], [cy].</summary>
        public static void Centre(View v, int px, float cx, float cy) =>
            v.Position2D = new Position2D((int)Math.Round(cx - px / 2f - Room), (int)Math.Round(cy - px / 2f - Room));
    }
}
