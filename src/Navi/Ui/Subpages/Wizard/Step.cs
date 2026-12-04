using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Navigation;
using Navi.Core.Net;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Wizard
{
    /// <summary>What a step may ask of the wizard (Android's WizardHost; <see cref="WizardScreen"/>).</summary>
    interface IWizardHost
    {
        Screen Page { get; }
        /// <summary>The design's accent (the current step, a key that listens) and its green (✓).</summary>
        uint Accent { get; }
        uint Green { get; }
        WizardSteps Steps { get; }
        /// <summary>Every step, in <see cref="Steps"/>' order.</summary>
        IReadOnlyList<Step> All { get; }
        /// <summary>Servers the media library found at home (null: not asked yet).</summary>
        IReadOnlyList<Found> FoundLibraries { get; set; }

        /// <summary>[s] changed (done, its title, its buttons, its rows); [auto]: the phone finished it, the wizard moves on after 2 s of ✓.</summary>
        void Changed(Step s, bool auto = false);
        /// <summary>„Weiter“: the next needed step.</summary>
        void Next();
        /// <summary>[s] is not needed here: passed over in the direction the person was going.</summary>
        void NotNeeded(Step s);
        void GoTo(string key);
        /// <summary>The step's own focus again (its focused view went away: a list became a flow).</summary>
        void Refocus();
        bool Focus(IFocusItem item);
        void Finish();
        /// <summary>The step shows now (its late answers may touch it).</summary>
        bool Shows(Step s);
    }

    /// <summary>
    /// One step of the setup wizard (Android's ui/subpages/wizard/Step.kt): its words at the left (<see cref="Title"/>,
    /// <see cref="Text"/>, then its own <see cref="Left"/> part: actions, notes) and its live <see cref="Panel"/> at the
    /// right (drafts e1–e16). Built ahead or when it first shows (<see cref="EnsureBuilt"/>), then kept; <see cref="Enter"/>
    /// each time it shows, <see cref="Exit"/> when it goes (flows stop there). <see cref="Done"/> is asked often (the rail,
    /// „Weiter“): cheap, UI thread, no I/O (a plugin's status reads memory).
    /// </summary>
    abstract class Step
    {
        protected readonly IWizardHost H;
        protected Config Cfg => PluginRegistry.Config;

        protected Step(IWizardHost h)
        {
            H = h;
            Left = new Column(Placed(new View()));
            Panel = new PanelFrame();
            Body = new Column(Panel.Body);
        }

        static View Placed(View v) { Ui.TopLeftPlaced(v); return v; }

        public abstract string Key { get; }
        /// <summary>The step's name on the rail and in the summary.</summary>
        public abstract string Name { get; }
        /// <summary>What it is about, in two words (Willkommen's list: „koppeln“, „am Handy“).</summary>
        public virtual string Hint => "";
        /// <summary>Where Fertig says it can be done later.</summary>
        public virtual string Later => T("wizard.later.services");
        /// <summary>The icon of its summary line (Android's drawable name).</summary>
        public virtual string IconName => "settings";
        /// <summary>The phone page's section for this step (the TV's step on the phone page); "" = none.</summary>
        public virtual string PhoneAnchor => "";
        /// <summary>The phone drives it: the focus rests on „Überspringen“ and the TV moves on by itself when it is done.</summary>
        public virtual bool PhoneDriven => false;
        /// <summary>
        /// Tizen: its flow waits for the TV's own screens (a pairing prompt, another input), which send Navi behind: the
        /// flow goes on there and the step is not entered anew when Navi comes back.
        /// </summary>
        public virtual bool Outside => false;
        /// <summary>The label beside „Schritt n von m“.</summary>
        public virtual string Badge => H.Steps.IsRequired(Key) ? T("wizard.badge.required") : T("wizard.badge.optional");

        public abstract string Title();
        public abstract string Text();

        /// <summary>The step's part of the left column, below its text.</summary>
        public readonly Column Left;
        public readonly PanelFrame Panel;
        /// <summary>The panel's content column (inside its padding).</summary>
        protected readonly Column Body;
        bool built;

        public bool Built => built;

        public void EnsureBuilt()
        {
            if (built) return;
            built = true;
            Build();
        }

        protected abstract void Build();

        public virtual bool Done() => false;
        public virtual void Enter(bool forward) { }
        public virtual void Exit() => flowPanel?.Cancel();
        /// <summary>The step's own action to focus first; null: „Weiter“ when done, else „Überspringen“.</summary>
        public virtual IFocusItem Focus() => null;
        /// <summary>A label for „Weiter“ while the step has a move of its own; null = „Weiter“.</summary>
        public virtual string NextLabel() => null;
        public virtual bool NextEnabled() => Done();
        /// <summary>„Weiter“ pressed: true when the step took it (a phase of its own).</summary>
        public virtual bool OnNext() => false;
        /// <summary>Back pressed: true when the step went back inside itself.</summary>
        public virtual bool OnBack() => false;
        /// <summary>Fertig's line for this step once done.</summary>
        public virtual string Summary() => T("wizard.summary.done");
        /// <summary>The panel shows (false: the step has none).</summary>
        public virtual bool HasPanel => true;

        /// <summary>Lays out both parts in their widths; the panel's content height.</summary>
        public int ArrangeLeft(int w) => Left.Arrange(w);
        public int ArrangeBody(int w)
        {
            flowPanel?.SetWidth(w);
            return Body.Arrange(w);
        }

        // ---- a setup flow in the panel -------------------------------------------------------------------------------

        SetupPanel flowPanel;

        /// <summary>A <see cref="SetupPanel"/> for the plugins' flows (pairing, Quick Connect, logins with QR codes); made once.</summary>
        protected SetupPanel FlowPanel()
        {
            if (flowPanel != null) return flowPanel;
            flowPanel = new SetupPanel(H.Page, compact: true, onActivity: () => App.Live?.Wake(), choiceInset: 0, textScale: 0.72f);
            flowPanel.Resized = () => H.Changed(this);
            // A choice that closes hands the focus to the step's own (else the bar's).
            flowPanel.FallbackFocus = () => H.Page.DefaultFocus();
            return flowPanel;
        }

        /// <summary>The flow panel as an entry of the panel's column.</summary>
        protected void AddFlowPanel(int topPx = 0)
        {
            var p = FlowPanel();
            Body.Add(p, topPx, (x, y, w) => { p.SetWidth(w); p.Position2D = new Tizen.NUI.Position2D(x, y); p.GlassMoved(); return p.PanelHeight; });
        }

        /// <summary>A flow runs in the panel.</summary>
        public bool Running => flowPanel?.Running == true;

        /// <summary>Runs [flow] in the flow panel; [then] on the UI thread when it ends (ok: no error, not cancelled).</summary>
        protected void RunFlow(SetupFlow flow, Action<bool> then = null)
        {
            FlowPanel().Run(flow, ok => { then?.Invoke(ok); H.Changed(this); });
            // A flow that offers choices: its first pill takes the focus once it shows (SetupPanel asks for it itself).
        }

        protected void CancelFlow() => flowPanel?.Cancel();

        /// <summary>The phone page for [anchor] as a flow: its QR code and PIN, until [until] holds (asked every 0.7 s on the flow's worker).</summary>
        protected SetupFlow PhoneFlow(string anchor, string title, string hint, Func<bool> until) => async ui =>
        {
            var url = ApiStore.SetupUrl(anchor);
            ui.Show(title, ApiStore.SetupPin(), hint);
            ui.Link(url, T("wizard.phone.scan"));
            while (!ui.Cancelled && !until()) await Task.Delay(700).ConfigureAwait(false);
        };

        /// <summary>The words of the last failure of <see cref="Background{T}"/>.</summary>
        protected string Error = "";

        /// <summary>
        /// Runs [work] on a worker, then [ui] with its answer (default when it failed; <see cref="Error"/> its words) on the
        /// UI thread while this step still shows.
        /// </summary>
        protected void Background<T>(Func<Task<T>> work, Action<T> ui)
        {
            Task.Run(async () =>
            {
                T r = default;
                try { r = await work().ConfigureAwait(false); }
                catch (Exception e) { Error = Errors.Text(e); Diag.Note("wizard " + Key + ": " + PluginRegistry.Scrub(e.GetBaseException().Message)); }
                Ui.Post(() => Ui.Safe("wizard " + Key, () => { if (H.Shows(this)) ui(r); }));
            });
        }

        /// <summary>The panel's inner margin (dp).</summary>
        public const int Pad = 24;
    }
}
