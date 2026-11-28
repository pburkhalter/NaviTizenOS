using System.Collections.Generic;
using Tizen.NUI;

namespace Navi
{
    /// <summary>
    /// The subpages' colours as ARGB (Android's, the same values; compositing works on them, <see cref="GlassCard.Over"/>).
    /// NUI's Color is a native handle: <see cref="C"/> hands out one cached object per value (never change it; setters copy).
    /// </summary>
    static class Colors
    {
        public const uint Text = 0xFFFFFFFF;
        public const uint TextDim = 0xFFC6CEE4;
        // Transparent frosted glass like the mockup: a light veil over the blurred background, barely darkened.
        public const uint GlassTint = 0x17FFFFFF;
        public const uint GlassTintFocus = 0x1FFFFFFF;
        public const uint GlassShade = 0x1A0A0E1E;
        public const uint FocusBorder = 0xFAFFFFFF;
        public const uint Glow = 0xFFDCE8FF;

        static readonly Dictionary<uint, Color> cache = new Dictionary<uint, Color>();

        /// <summary>The colour [argb] as a shared NUI Color (UI thread).</summary>
        public static Color C(uint argb)
        {
            if (!cache.TryGetValue(argb, out var c)) cache[argb] = c = Of(argb);
            return c;
        }

        /// <summary>A new NUI Color for [argb].</summary>
        public static Color Of(uint argb) => new Color(((argb >> 16) & 255) / 255f, ((argb >> 8) & 255) / 255f, (argb & 255) / 255f, (argb >> 24) / 255f);

        /// <summary>[argb] as the four floats of a shader uniform (straight alpha).</summary>
        public static Vector4 V4(uint argb) => new Vector4(((argb >> 16) & 255) / 255f, ((argb >> 8) & 255) / 255f, (argb & 255) / 255f, (argb >> 24) / 255f);

        /// <summary>[rgb] with the alpha [a] (0..255).</summary>
        public static uint Alpha(uint rgb, int a) => ((uint)a << 24) | (rgb & 0xFFFFFF);
    }
}
