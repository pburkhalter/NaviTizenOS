using Navi.Core;
using Navi.Core.Navigation;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// What pages, the kit and the settings use of the launcher (Android's host/PageHost.kt):
    /// going places, Back, the focus, the fairy, messages, starting apps and playback. Everything else of the app (its
    /// page stack, background, prebuilding, keys and life cycle) stays behind it. UI thread.
    /// </summary>
    interface IPageHost
    {
        /// <summary>The page shown now (also while Navi is behind another app).</summary>
        Screen Current { get; }
        /// <summary>Navi is in front (between Resume and Pause).</summary>
        bool IsVisible { get; }
        /// <summary>The kit: the pages, their backgrounds and the header's tools.</summary>
        DesignKit Kit { get; }
        Fairy Fairy { get; }

        /// <summary>The window's focus (Android: root.findFocus()): an item of the page or the header's tools; null = nothing selected.</summary>
        IFocusItem Focused { get; }
        /// <summary>Puts the focus on [item] of [page] when [page] is shown (Android's requestFocus); false otherwise.</summary>
        bool RequestFocus(Screen page, IFocusItem item);

        /// <summary>Opens a page or subpage; Back returns to the page it was opened on.</summary>
        void Open(string key);
        /// <summary>Goes to a destination of the navigation model; false when [key] is none (subpages: <see cref="Open"/>).</summary>
        bool Navigate(string key, Navigator.Focus focus = Navigator.Focus.Default);
        void GoHome();
        /// <summary>One page back, without asking the page (its own "leave" buttons).</summary>
        void Back();
        /// <summary>What the remote's Back does: the page's own Back first, then one page back.</summary>
        void GoBack();
        /// <summary>
        /// The shown page wants another background: its view changed, or ([rest]) it follows its selected item, which the
        /// design may wait for until the focus rests (<see cref="DesignKit.BackgroundRestMs"/>: Fokus's colour field).
        /// </summary>
        void RefreshBackground(bool rest = false);
        /// <summary>
        /// Makes the background of [art] (an art name or `img:&lt;url&gt;`) ahead, so a page that follows its selection
        /// (Fokus's Start, its rows) fades to it at once on the first focus instead of waiting for the bake.
        /// </summary>
        void WarmBackground(string art);
        /// <summary>[page] handed out what it had built ahead (a view pushed): it builds the next one in idle time.</summary>
        void BuildAhead(Screen page);

        /// <summary>A short message from the fairy (a bubble next to her; Samsung TVs have no overlay over other apps).</summary>
        void Say(string text, int seconds);
        /// <summary>A short note for the person (Android's toast).</summary>
        void Toast(string msg);
        /// <summary>Starts the TV's app [appId]; the fairy dashes into [from]. The operator's TV app resumes live TV instead.</summary>
        void Launch(string appId, View from);
        /// <summary>
        /// Starts live TV channel [c] in the operator's app, at [program] when given (a later broadcast's page); the fairy
        /// dashes into [from].
        /// </summary>
        void PlayChannel(TvChannel c, View from, TvProgram program = null);
        /// <summary>
        /// Plays library item [itemId] in Navi's player; the fairy dashes into [from]. [startMs], [audio] and [subtitle] as
        /// <see cref="Playback.PlayerScreen.Play"/> takes them (the pages: at the saved position, asking).
        /// </summary>
        void PlayMedia(string itemId, View from, long startMs = Playback.PlayerScreen.Ask, string audio = null, string subtitle = null);
        /// <summary>
        /// Tizen: the TV switched to another input (a console, the box): Navi steps aside so the TV shows it (the window
        /// goes down; Navi closes when it is still in front shortly after, which it is when the input did not change).
        /// </summary>
        void StepAside();
    }
}
