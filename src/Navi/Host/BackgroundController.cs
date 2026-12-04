using Navi.Pages;
using System;

namespace Navi
{
    /// <summary>
    /// The picture behind the pages (Android's host/BackgroundController.kt): which one the kit wants for the shown page
    /// (<see cref="PageKit.BackgroundKey"/>) and the crossfade to it; with it the fairy's blending (normal over the
    /// light pages, additive over the dark ones). UI thread.
    /// </summary>
    sealed class BackgroundController
    {
        readonly BackgroundView view;
        readonly PageKit kit;
        readonly Fairy fairy;
        /// <summary>The page shown now.</summary>
        readonly Func<Screen> page;

        public BackgroundController(BackgroundView view, PageKit kit, Fairy fairy, Func<Screen> page)
        {
            this.view = view;
            this.kit = kit;
            this.fairy = fairy;
            this.page = page;
        }

        /// <summary>The background shown (or being decoded for the shown page).</summary>
        public string Key { get; private set; }

        public string KeyFor(Screen s) => kit.BackgroundKey(s);

        /// <summary>Decodes [s]'s background ahead of its first showing; [done] on the UI thread.</summary>
        public void Decode(Screen s, Action done)
        {
            var k = KeyFor(s);
            view.Preload(k, kit.BackgroundFile(k), done, kit.BackgroundArt(k));
        }

        /// <summary>Shows the background for the current page: a crossfade on page switches ([fade]), else at once.</summary>
        public void Load(bool fade)
        {
            var k = KeyFor(page());
            if (k == Key) return;
            Key = k;
            view.Show(k, kit.BackgroundFile(k), fade, art: kit.BackgroundArt(k), halfway: () =>
            {
                // On the light pages she is drawn normally, over the dark ones additively.
                if (k == Key) fairy.BrightBackdrop = kit.IsBright(k);
            });
        }

        /// <summary>Memory: every background goes but the shown one and [start]'s (Start stays instant).</summary>
        public void Trim(Screen start) => view.Trim(new[] { Key, KeyFor(start) });
    }
}
