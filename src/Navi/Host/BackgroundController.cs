using System;
using Tizen.NUI;

namespace Navi
{
    /// <summary>
    /// The picture behind the pages (Android's host/BackgroundController.kt): which one the kit wants for the shown page
    /// (<see cref="DesignKit.BackgroundKey"/>) and the crossfade to it; with it the fairy's blending (normal over the
    /// light pages, additive over the dark ones). A background that follows the selected item waits until the focus rests
    /// there for the kit's <see cref="DesignKit.BackgroundRestMs"/> (Fokus: 250 ms; Klar: none), so a focus running along a
    /// row bakes and fades nothing on the way; a design may hand its picture over later (<see cref="DesignKit.ResolveBackground"/>:
    /// Fokus's colour field is baked on a worker). UI thread.
    /// </summary>
    sealed class BackgroundController
    {
        readonly BackgroundView view;
        readonly DesignKit kit;
        readonly Fairy fairy;
        /// <summary>The page shown now.</summary>
        readonly Func<Screen> page;
        /// <summary>The rest before an item's background comes (kept in a field: a collected NUI timer never fires).</summary>
        readonly Timer rest;
        /// <summary>The key waiting for the focus to rest, or null.</summary>
        string resting;
        bool restFade;

        public BackgroundController(BackgroundView view, DesignKit kit, Fairy fairy, Func<Screen> page)
        {
            this.view = view;
            this.kit = kit;
            this.fairy = fairy;
            this.page = page;
            rest = new Timer((uint)Math.Max(1, kit.BackgroundRestMs));
            rest.Tick += Ui.Tick("background rest", () =>
            {
                var k = resting;
                resting = null;
                // The page's wish may have changed meanwhile (a page switch applied it already).
                if (k != null && k == KeyFor(page()) && k != Key) Apply(k, restFade);
                return false;
            });
        }

        /// <summary>The background shown (or being decoded for the shown page).</summary>
        public string Key { get; private set; }

        public string KeyFor(Screen s) => kit.BackgroundKey(s);

        /// <summary>Decodes [s]'s background ahead of its first showing; [done] on the UI thread.</summary>
        public void Decode(Screen s, Action done)
        {
            var k = KeyFor(s);
            kit.ResolveBackground(k, file => view.Preload(k, file, done, kit.BackgroundArt(k)));
        }

        /// <summary>
        /// Makes the background of [art] (<see cref="ThemeArt"/>'s art, `img:&lt;url&gt;`) ahead (Android 1f2ae65's
        /// warmBackground): a design that bakes an item's background at runtime bakes it now, so a page that follows its
        /// selection fades to it at once on the first focus. Nothing is shown or decoded by DALi.
        /// </summary>
        public void Warm(string art) => kit.ResolveBackground(ThemeArt.Key(art), _ => { });

        /// <summary>
        /// Shows the background for the current page: a crossfade on page switches ([fade]), else at once; [rest]: it follows
        /// the selected item, so it comes once the focus rested there (<see cref="DesignKit.BackgroundRestMs"/>).
        /// </summary>
        public void Load(bool fade, bool rest = false)
        {
            var k = KeyFor(page());
            if (k == Key) { Calm(); return; }
            if (rest && kit.BackgroundRestMs > 0)
            {
                resting = k;
                restFade = fade;
                this.rest.Stop();
                this.rest.Start();
                return;
            }
            Calm();
            Apply(k, fade);
        }

        /// <summary>No background waits for the focus to rest.</summary>
        void Calm()
        {
            if (resting == null) return;
            resting = null;
            rest.Stop();
        }

        void Apply(string k, bool fade)
        {
            Key = k;
            kit.ResolveBackground(k, file =>
            {
                // A newer wish came while the picture was made: it goes (the view shows only the latest anyway).
                if (k != Key) return;
                view.Show(k, file, fade, art: kit.BackgroundArt(k), halfway: () =>
                {
                    // On the light pages she is drawn normally, over the dark ones additively.
                    if (k == Key) fairy.BrightBackdrop = kit.IsBright(k);
                });
            });
        }

        /// <summary>Memory: every background goes but the shown one and [start]'s (Start stays instant).</summary>
        public void Trim(Screen start) => view.Trim(new[] { Key, KeyFor(start) });
    }
}
