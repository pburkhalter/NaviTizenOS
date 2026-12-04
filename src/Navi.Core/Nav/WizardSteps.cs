using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Navigation
{
    /// <summary>How a step stands on the wizard's rail and its summary.</summary>
    public enum StepState { Open, Done, Skipped, NotNeeded }

    /// <summary>
    /// The setup wizard's steps in order (Android's ui/subpages/wizard/WizardSteps.kt, docs/navigation.md → Setup wizard)
    /// and where the person is: which are done, skipped or not needed, which one shows, where „Weiter“ and „Zurück“ lead.
    /// Pure (CoreCheck's WizardStepsChecks); the screen decides what each step is and when it is done.
    ///
    /// Every step but the [required] ones may be skipped; the first (Willkommen) and the last (Fertig) are no tasks. A step
    /// marked <see cref="StepState.NotNeeded"/> (Quellen without a paired TV) is passed over both ways. Tizen offers no
    /// <see cref="Remote"/> (a Tizen app cannot take a key of the remote for itself) and no <see cref="Tunnel"/> (no
    /// Tailscale on the TV): the screen never names them available, the order keeps Android's.
    /// </summary>
    public sealed class WizardSteps
    {
        public const string Welcome = "welcome", Remote = "remote", Tv = "tv", Sources = "sources", Tunnel = "tunnel", Library = "library",
            Music = "music", Home = "home", Requests = "requests", Consoles = "consoles", Profiles = "profiles", Finish = "done";

        /// <summary>The owner's order (2026-12-04); <see cref="Music"/> stands for every music service, each its own step.</summary>
        public static readonly IReadOnlyList<string> Order = new[] { Welcome, Remote, Tv, Sources, Tunnel, Library, Music, Home, Requests, Consoles, Profiles, Finish };

        /// <summary>
        /// The steps there are: those of <see cref="Order"/> in [available] (Willkommen and Fertig always), <see cref="Music"/>
        /// replaced by one key per music service in [music] (<c>music:&lt;plugin id&gt;</c>).
        /// </summary>
        public static List<string> Steps(ICollection<string> available, IEnumerable<string> music = null) => Order.SelectMany(k =>
            k == Welcome || k == Finish ? new[] { k }
            : k == Music ? (music ?? Enumerable.Empty<string>()).Select(m => Music + ":" + m)
            : available.Contains(k) ? new[] { k }
            : Enumerable.Empty<string>()).ToList();

        readonly Dictionary<string, StepState> states = new Dictionary<string, StepState>();
        readonly HashSet<string> required;

        public IReadOnlyList<string> Keys { get; }
        public int Index { get; private set; }

        public WizardSteps(IReadOnlyList<string> keys, IEnumerable<string> required = null)
        {
            if (keys == null || keys.Count == 0) throw new ArgumentException("no steps");
            Keys = keys;
            this.required = new HashSet<string>(required ?? Enumerable.Empty<string>());
        }

        public string Current => Keys[Index];
        public int Count => Keys.Count;

        public StepState State(string key) => states.TryGetValue(key, out var s) ? s : StepState.Open;
        public bool IsRequired(string key) => required.Contains(key);
        public bool IsTask(string key) => key != Keys[0] && key != Keys[Keys.Count - 1];
        public bool CanSkip(string key) => IsTask(key) && !IsRequired(key);

        /// <summary>[key] is done now (true) or no longer (false: back to open; a skip or „not needed“ stays).</summary>
        public void SetDone(string key, bool done)
        {
            if (done) states[key] = StepState.Done;
            else if (State(key) == StepState.Done) states.Remove(key);
        }

        /// <summary>Skipped by the person: kept as skipped unless it is done; a required step cannot be skipped.</summary>
        public bool Skip(string key)
        {
            if (!CanSkip(key)) return false;
            if (State(key) != StepState.Done) states[key] = StepState.Skipped;
            return true;
        }

        /// <summary>Not needed here (passed over by itself).</summary>
        public void NotNeeded(string key)
        {
            if (State(key) != StepState.Done) states[key] = StepState.NotNeeded;
        }

        public void Go(int i) => Index = Math.Max(0, Math.Min(Keys.Count - 1, i));

        /// <summary>The step after [from] (default: the current one) that is needed (the last step at most).</summary>
        public int NextIndex(int from = -1)
        {
            int i = (from < 0 ? Index : from) + 1;
            while (i < Keys.Count - 1 && State(Keys[i]) == StepState.NotNeeded) i++;
            return Math.Min(i, Keys.Count - 1);
        }

        /// <summary>The needed step before [from] (default: the current one); −1 when there is none (Back then leaves the wizard).</summary>
        public int PrevIndex(int from = -1)
        {
            int i = (from < 0 ? Index : from) - 1;
            while (i > 0 && State(Keys[i]) == StepState.NotNeeded) i--;
            return i;
        }

        /// <summary>„Weiter“ may leave [key]: done, or not required.</summary>
        public bool MayLeave(string key, bool done) => done || !IsRequired(key);

        /// <summary>The first skipped step (Fertig's „Übersprungenes einrichten“); −1 when none.</summary>
        public int FirstSkipped()
        {
            for (int i = 0; i < Keys.Count; i++) if (State(Keys[i]) == StepState.Skipped) return i;
            return -1;
        }

        /// <summary>Where a wizard that restarted Navi (a language change) goes on: [key]'s index, else the first step.</summary>
        public void Resume(string key)
        {
            int i = -1;
            for (int k = 0; k < Keys.Count; k++) if (Keys[k] == key) { i = k; break; }
            Go(Math.Max(0, i));
        }
    }
}
