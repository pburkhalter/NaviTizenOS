using System;
using Navi.Core.Theming;

namespace Navi
{
    /// <summary>
    /// The page backgrounds (Android's theme/ThemeArt.kt, docs/design.md → Backgrounds): the gradient `top → bottom`
    /// (diagonal, like the design's SVG gradient over the whole canvas) with the page's art at 24 %.
    ///
    /// Keys: `theme:&lt;art&gt;`; art = a name of the design's `art` map, <see cref="Dark"/> (the dark gradient for
    /// pages with light text, no art), <see cref="Plain"/> (the gradient alone), `img:&lt;url&gt;` (an item's own picture: http(s)
    /// or `asset:&lt;path&gt;`), or one of these after <see cref="DarkArt"/> (`dark/lake`, `dark/img:&lt;url&gt;`: the dark gradient
    /// with the art at 24 %, the design's music player).
    ///
    /// Tizen (API 5 has no canvas): every key but an item's is baked at build time by tools/design_sync.py into one picture
    /// per design and mode (res/designs/&lt;id&gt;/pages, <see cref="Theme.BakedPage"/>: Klar's gradient with the art, Fokus's
    /// colour field), so a frame draws one full-screen texture as on Android. An
    /// item's picture changes with the item, so it is drawn at runtime as two layers: the baked gradient
    /// (<see cref="File"/>: `plain` or `dark`) with the picture over it at <see cref="ArtAlpha"/> (<see cref="ItemUrl"/>;
    /// BackgroundView shows the pair, cover-cropped like Android's "xMidYMid slice").
    /// </summary>
    static class ThemeArt
    {
        public const string Prefix = "theme:";
        public const string Dark = "dark";
        public const string Plain = "plain";
        /// <summary>Prefix of an art on the dark gradient (full-screen views with light text: the music player).</summary>
        public const string DarkArt = "dark/";
        /// <summary>Prefix of an item's own picture as art (`img:&lt;url&gt;`, the url as ImageCache loads it).</summary>
        public const string Img = "img:";
        /// <summary>The art's opacity over the gradient (render.py: 0.24; video 0.72 and HDMI 0 come with the player pages).</summary>
        public const float ArtAlpha = 0.24f;

        public static string Key(string art) => Prefix + (art ?? Plain);

        public static bool IsDark(string key)
        {
            if (key == null) return false;
            var spec = Spec(key);
            return spec == Dark || spec.StartsWith(DarkArt, StringComparison.Ordinal);
        }

        /// <summary>A background of an item's own picture (a hero, details, an album, what plays): drawn at runtime, two layers.</summary>
        public static bool IsItem(string key) => key != null && key.StartsWith(Prefix, StringComparison.Ordinal) && Unprefixed(Spec(key)).StartsWith(Img, StringComparison.Ordinal);

        /// <summary>The part after `theme:`.</summary>
        static string Spec(string key) => key != null && key.StartsWith(Prefix, StringComparison.Ordinal) ? key.Substring(Prefix.Length) : key ?? "";

        static string Unprefixed(string spec) => spec.StartsWith(DarkArt, StringComparison.Ordinal) ? spec.Substring(DarkArt.Length) : spec;

        /// <summary>
        /// The picture DALi shows for [key] of [th] (an absolute path): the baked page, or for an item the baked gradient
        /// it lies on (`plain`, or `dark` after <see cref="DarkArt"/>); art that is not baked falls back to the gradient.
        /// </summary>
        public static string File(Theme th, string key)
        {
            var spec = Spec(key);
            bool dark = spec == Dark || spec.StartsWith(DarkArt, StringComparison.Ordinal);
            var base_ = dark ? Dark : Plain;
            var baked = IsItem(key) ? th.BakedPage(base_) : th.BakedPage(spec) ?? th.BakedPage(base_);
            return Ui.Res(baked ?? th.PagesDir + (th.Design.ColourField ? Plain : base_) + ".jpg");
        }

        /// <summary>The item's picture of an item key (drawn at <see cref="ArtAlpha"/> over <see cref="File"/>), else null.</summary>
        public static string ItemUrl(string key) => IsItem(key) ? Unprefixed(Spec(key)).Substring(Img.Length) : null;

        /// <summary>
        /// The background art for an item's picture [url] (Android's ThemeArt.artOf): the design's own art name when the
        /// picture is one of its arts (demo data names them, `art:`; or one of its assets: no second copy in the cache), else
        /// `img:&lt;url&gt;`; null without a picture.
        /// </summary>
        public static string ArtOf(Theme th, string url)
        {
            if (url == null) return null;
            if (url.StartsWith(ImageCache.ArtPrefix, StringComparison.Ordinal) && th.ArtName(url.Substring(ImageCache.ArtPrefix.Length)) is string name)
                return name;
            if (url.StartsWith(ImageCache.Asset, StringComparison.Ordinal))
            {
                var path = url.Substring(ImageCache.Asset.Length);
                foreach (var kv in th.Art) if (kv.Value == path) return kv.Key;
            }
            return Img + url;
        }
    }
}
