using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// The icons' pictures: every Android vector drawable ic_&lt;name&gt; is baked white as res/images/icon_&lt;name&gt;.png
    /// (tools/assets, area icons) and tinted by the view's colour.
    /// </summary>
    static class Icons
    {
        /// <summary>The baked picture of Android's ic_[name] (res path), auto_awesome when there is none.</summary>
        public static string Res(string name) => Ui.Icon(name);

        /// <summary>How much of an icon_*.png the drawable's viewport fills (tools/assets/specs/icons.py: 86 %, centred).</summary>
        public const float Fill = 0.86f;

        /// <summary>
        /// The square an icon picture is shown in so its viewport spans [size] px, like Android drawing the vector in a
        /// [size] square (the icons are drawn at their design size: shown at [size] the glyph came out 14 % small).
        /// </summary>
        public static int Box(float size) => (int)System.Math.Round(size / Fill);

        static int colorIndex = -1;

        /// <summary>Tints a white icon (the view's colour multiplies its picture; alpha too).</summary>
        public static void Tint(View icon, uint argb)
        {
            if (colorIndex < 0) colorIndex = icon.GetPropertyIndex("color");
            using (var c = Colors.V4(argb)) using (var v = new PropertyValue(c)) icon.SetProperty(colorIndex, v);
        }
    }
}
