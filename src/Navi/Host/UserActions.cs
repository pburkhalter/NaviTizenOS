using System;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Net;
using Console = Navi.Core.Content.Console;

namespace Navi
{
    /// <summary>
    /// What the person can do from several places (Android's host/UserActions.kt): the pages, Start's cards and
    /// the API's UI commands run these, so starting a console or live TV behaves the same wherever it comes from. The
    /// data work belongs to the repositories (<see cref="GamesRepo"/>, <see cref="LiveTvRepo"/>); this is the glue around
    /// it (Navi back to Start, stepping aside for the input the TV switched to). Long calls (switching the TV, the
    /// operator's live TV) run on <see cref="Bg.Flows"/>. Android's blocking variants for its API live in Tizen's service.
    /// </summary>
    static class UserActions
    {
        /// <summary>
        /// Puts [c] on the TV; when it worked and [leave] is given (a page), Navi quietly goes back to Start and steps
        /// aside (<see cref="LeftForSource"/>; Start's own card passes none and stays where it is). [done] on the UI
        /// thread: null = it worked, else what went wrong ("" = nothing to say).
        /// </summary>
        public static void StartConsole(Console c, IPageHost leave, Action<string> done) => GamesRepo.Start(c, err =>
        {
            if (err == null && leave != null) LeftForSource(leave);
            done(err);
        });

        /// <summary>
        /// The TV shows another source now: the fairy leaves, Navi goes back to Start for when the person returns, and steps
        /// aside so the TV shows the input (Tizen: an app stays in front of an input until it goes). UI thread.
        /// </summary>
        public static void LeftForSource(IPageHost host)
        {
            host.Fairy?.Leave();
            host.GoHome();
            host.StepAside();
        }

        /// <summary>
        /// Runs [action] on the live TV plugin on <see cref="Bg.Flows"/> (it starts the operator's app, which takes up to
        /// seconds); then Navi steps aside on [host]. [fail] gets what went wrong on the UI thread. False without a usable
        /// live TV plugin (Tizen has none: its live TV is a source, <see cref="StartConsole"/>).
        /// </summary>
        public static bool LiveTv(IPageHost host, Func<ILiveTv, Task> action, Action<string> fail)
        {
            var lt = LiveTvRepo.Plugin();
            if (lt == null) return false;
            Bg.Flows.StartNew(async () =>
            {
                try
                {
                    await action(lt).ConfigureAwait(false);
                    Bg.Post(host.StepAside);
                }
                catch (Exception e)
                {
                    Diag.Note("live TV: " + PluginRegistry.Scrub(e.Message));
                    Bg.Post(() => fail(Errors.Text(e)));
                }
            });
            return true;
        }
    }
}
