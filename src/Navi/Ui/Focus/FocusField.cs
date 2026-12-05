using System;
using Navi.Core.Theming;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's colour field of an item's picture (Android's ThemeArt.field for `img:` and `cover:` keys; docs/designs.md →
    /// Fokus): <see cref="PictureFields"/>'s <see cref="PictureFields.Kind.Field"/>, baked once per item, design and mode on
    /// its worker threads and handed to the background as a file.
    /// </summary>
    static class FocusField
    {
        /// <summary>[url]'s field for [th]: [done] gets the PNG's path on the UI thread (null: the page's gradient). UI thread.</summary>
        public static void Get(Theme th, string url, Action<string> done) => PictureFields.Get(th, url, PictureFields.Kind.Field, done);
    }
}
