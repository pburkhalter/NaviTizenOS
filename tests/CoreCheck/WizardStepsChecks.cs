using System.Collections.Generic;
using System.Linq;
using Navi.Core.Navigation;
using static Check;
using static Navi.Core.Navigation.WizardSteps;

/// <summary>Android's WizardStepsTest: the owner's order, skipping, „not needed“ both ways, Fertig's first skipped step, resuming.</summary>
static class WizardStepsChecks
{
    static readonly string[] All = { Remote, Tv, Sources, Tunnel, Library, Home, Requests, Consoles, Profiles };

    static WizardSteps Model() => new WizardSteps(Steps(All, new[] { "spotify" }), new[] { Library });

    static void Run()
    {
        Eq(string.Join(",", new[] { Welcome, Remote, Tv, Sources, Tunnel, Library, "music:spotify", Home, Requests, Consoles, Profiles, Finish }),
            string.Join(",", Steps(All, new[] { "spotify" })), "wizard: the owner's order");
        Eq(string.Join(",", new[] { Welcome, Remote, Library, Finish }), string.Join(",", Steps(new[] { Library, Remote })), "wizard: what is missing is left out");
        // Tizen's steps: no remote key, no tunnel.
        Eq(string.Join(",", new[] { Welcome, Tv, Sources, Library, "music:spotify", Home, Requests, Consoles, Profiles, Finish }),
            string.Join(",", Steps(new[] { Tv, Sources, Library, Home, Requests, Consoles, Profiles }, new[] { "spotify" })), "wizard: Tizen's steps");

        var m = Model();
        Eq(false, m.CanSkip(Welcome), "wizard: Willkommen is no task");
        Eq(false, m.CanSkip(Finish), "wizard: Fertig is no task");
        Eq(false, m.CanSkip(Library), "wizard: the library is required");
        Eq(false, m.Skip(Library), "wizard: the library cannot be skipped");
        Eq(StepState.Open, m.State(Library), "wizard: the library stays open");
        Eq(true, m.Skip(Remote), "wizard: an optional step is skipped");
        Eq(StepState.Skipped, m.State(Remote), "wizard: skipped");
        Eq(false, m.MayLeave(Library, false), "wizard: the open library may not be left");
        Eq(true, m.MayLeave(Library, true), "wizard: the connected library may");
        Eq(true, m.MayLeave(Home, false), "wizard: an optional step may");

        m = Model();
        m.SetDone(Tv, true);
        m.Skip(Tv);
        Eq(StepState.Done, m.State(Tv), "wizard: done stays done when skipped");
        m.SetDone(Tv, false);
        Eq(StepState.Open, m.State(Tv), "wizard: no longer done");
        m.Skip(Tv);
        m.SetDone(Tv, false);
        Eq(StepState.Skipped, m.State(Tv), "wizard: a skip stays");

        m = Model();
        m.Go(m.Keys.ToList().IndexOf(Tv));
        m.NotNeeded(Sources);
        m.NotNeeded(Tunnel);
        Eq(Library, m.Keys[m.NextIndex()], "wizard: not needed is passed forward");
        m.Go(m.Keys.ToList().IndexOf(Library));
        Eq(Tv, m.Keys[m.PrevIndex()], "wizard: and back");
        m.Go(0);
        Eq(-1, m.PrevIndex(), "wizard: nothing before the first");

        m = Model();
        m.Go(m.Count - 1);
        Eq(m.Count - 1, m.NextIndex(), "wizard: the last step at most");
        m.Go(99);
        Eq(Finish, m.Current, "wizard: beyond the end is Fertig");

        m = Model();
        Eq(-1, m.FirstSkipped(), "wizard: nothing skipped");
        m.Skip(Home);
        m.Skip(Tv);
        Eq(Tv, m.Keys[m.FirstSkipped()], "wizard: the first skipped in order");
        m.Resume(Remote);
        Eq(Remote, m.Current, "wizard: resumed");
        m.Resume("gone");
        Eq(Welcome, m.Current, "wizard: an unknown step resumes at the first");
    }
}
