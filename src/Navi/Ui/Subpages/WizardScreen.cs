using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Api.Setup;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Kit;
using Navi.Wizard;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi
{
    /// <summary>
    /// The setup wizard (Android's ui/subpages/WizardScreen.kt, rebuilt 2026-12-04; drafts docs/design/einrichtung e1–e17 in
    /// NaviAndroidTV, docs/navigation.md → Setup wizard): the rail with every step by name, the step's words at the left and
    /// its live panel at the right, one bar at the bottom („‹ Zurück“ · „Überspringen“ · „Weiter ›“). The steps live in
    /// <c>Ui/Subpages/Wizard/</c>; this screen lays them out and moves between them. First start and Einstellungen →
    /// Allgemein → Assistent starten; one screen for every design (its accent and green from the design's tokens).
    ///
    /// Tizen's steps: Willkommen · Sprache → Fernseher → Quellen → Mediathek → music services → Zuhause → Anfragen → Konsolen
    /// → Profile → Fertig. Android's Fernbedienung (a Tizen app cannot take a key of the remote for itself), Fernzugang (no
    /// Tailscale on the TV) and the box's permission are the box's own (docs/parity.md). Each step's views are built ahead
    /// (<see cref="BuildAhead"/>: one step per idle moment) and kept, shown and hidden; their rows come from pools, so a key
    /// makes no view. The TV's own screens (its pairing prompts, another input) send Navi behind: a step's flow goes on
    /// there (<see cref="Step.Outside"/>).
    /// </summary>
    sealed class WizardScreen : SubpageScreen, IWizardHost
    {
        readonly PageLayout root = new PageLayout();
        readonly StepRail rail;
        readonly TextLabel stepLine, badge, title, text, needHint, note;
        readonly ImageView badgeBg, noteBg;
        readonly View leftHolder, panelHolder;
        readonly WizButton back, skip, next;
        WizardSteps steps;
        List<Step> all = new List<Step>();
        bool forward = true;
        IDisposable hideNote, moveOn, poll;
        int pollGen;

        public WizardScreen(IPageHost host) : base(host)
        {
            Accent = host.Kit.Theme.On;
            Green = host.Kit.Theme.Ready;
            rail = new StepRail(Accent);
            root.Add(rail);
            stepLine = Labels.Label("", 11f, Fonts.Medium, Colors.TextDim);
            badgeBg = new ImageView();
            Ui.TopLeftPlaced(badgeBg);
            float br = 8f.Dp();
            Shapes.Get(() => Shapes.Fill(br), f => { if (badgeBg.HasBody()) { badgeBg.ResourceUrl = f; Icons.Tint(badgeBg, 0x1FFFFFFF); } });
            badge = Labels.Label("", 9.5f, Fonts.Medium, Colors.TextDim);
            title = Labels.Label("", 30f, Fonts.Bold);
            title.MultiLine = true;
            text = WizText.Para();
            foreach (var v in new View[] { stepLine, badgeBg, badge, title, text }) root.Add(v);
            leftHolder = new View();
            Ui.TopLeftPlaced(leftHolder);
            panelHolder = new View();
            Ui.TopLeftPlaced(panelHolder);
            root.Add(leftHolder);
            root.Add(panelHolder);
            // Klar's navy note; the flat look (Fokus) its neutral calm fill.
            noteBg = new ImageView();
            Ui.TopLeftPlaced(noteBg);
            Shapes.Get(() => Shapes.Fill(br), f => { if (noteBg.HasBody()) { noteBg.ResourceUrl = f; Icons.Tint(noteBg, GlassCard.Flat ? GlassCard.FlatIdle : 0xCC0B1226u); } });
            note = Labels.Label("", 11f, Fonts.Regular);
            noteBg.Hide();
            note.Hide();
            root.Add(noteBg);
            root.Add(note);
            back = new WizButton(T("common.back"), "arrow_back_ios_new") { Ok = () => GoBack() };
            skip = new WizButton(T("wizard.skip")) { Ok = SkipStep };
            next = new WizButton(T("common.next"), "arrow_forward", trailing: true) { Ok = Next };
            needHint = Labels.Label(T("wizard.library.required"), 11f, Fonts.Regular, Colors.TextDim);
            foreach (var v in new View[] { back, skip, next, needHint }) root.Add(v);
        }

        public override string Key => Routes.Wizard;
        public override View Root => root;

        // ---- IWizardHost --------------------------------------------------------------------------------------------

        public Screen Page => this;
        public uint Accent { get; }
        public uint Green { get; }
        public WizardSteps Steps => steps;
        public IReadOnlyList<Step> All => all;
        public IReadOnlyList<Found> FoundLibraries { get; set; }
        public bool Focus(IFocusItem item) => item != null && RequestFocus(item);
        public bool Shows(Step s) => steps != null && all.Count > 0 && all[steps.Index] == s && Host.Current == this;

        Step Cur => all[steps.Index];

        /// <summary>The wizard's step for the phone page (ui.json's "setup", <see cref="TvStep"/>), null when it does not show.</summary>
        public TvStep PhoneStep { get; private set; }

        // ---- the steps -----------------------------------------------------------------------------------------------

        /// <summary>The steps this TV has and the plugins they set up (<see cref="MakePlan"/>); equal plans make equal steps.</summary>
        sealed class Plan
        {
            public List<string> Keys;
            public IMediaLibrary Lib;
            public IPlugin Home;
            public IMediaRequests Requests;
            public List<IMusicService> Music;
            public bool Demo;

            public bool Same(Plan o) => o != null && Keys.SequenceEqual(o.Keys) && Lib == o.Lib && Home == o.Home && Requests == o.Requests
                && Music.SequenceEqual(o.Music) && Demo == o.Demo;
        }

        /// <summary>The steps this TV has, in the owner's order (UI thread; the registry's memory only).</summary>
        static Plan MakePlan()
        {
            var avail = new HashSet<string>();
            if (PluginRegistry.Tvs().Count > 0) { avail.Add(WizardSteps.Tv); avail.Add(WizardSteps.Sources); }
            var lib = PluginRegistry.RealMedia();
            if (lib != null) { avail.Add(WizardSteps.Library); avail.Add(WizardSteps.Profiles); }
            var home = PluginRegistry.All.FirstOrDefault(p => p is IHomeControl);
            if (home != null) avail.Add(WizardSteps.Home);
            var requests = PluginRegistry.RealRequests();
            if (requests != null) avail.Add(WizardSteps.Requests);
            if (PluginRegistry.Games().Count > 0) avail.Add(WizardSteps.Consoles);
            var music = PluginRegistry.All.OfType<IMusicService>().ToList();
            return new Plan { Keys = WizardSteps.Steps(avail, music.Select(m => m.Id)), Lib = lib, Home = home, Requests = requests, Music = music,
                Demo = PluginRegistry.Config.Demo };
        }

        /// <summary>The plan of the steps made last; [fresh]: made ahead and not opened since (an opening keeps them when the plan is the same).</summary>
        Plan plan;
        bool fresh;

        /// <summary>The steps of [p]; the media library is required but in the demo.</summary>
        void BuildSteps(Plan p)
        {
            plan = p;
            var keys = p.Keys;
            var lib = p.Lib;
            var home = p.Home;
            var requests = p.Requests;
            var music = p.Music;
            steps = new WizardSteps(keys, p.Demo ? null : new[] { WizardSteps.Library });
            all = keys.Select(k =>
            {
                if (k == WizardSteps.Welcome) return (Step)new WelcomeStep(this);
                if (k == WizardSteps.Tv) return new TvPairStep(this);
                if (k == WizardSteps.Sources) return new SourcesStep(this);
                if (k == WizardSteps.Library) return new LibraryStep(this, lib);
                if (k.StartsWith(WizardSteps.Music + ":", StringComparison.Ordinal))
                    return ServiceStep.Music(this, k, music.First(m => WizardSteps.Music + ":" + m.Id == k));
                if (k == WizardSteps.Home) return ServiceStep.Home(this, home);
                if (k == WizardSteps.Requests) return ServiceStep.Requests(this, requests);
                if (k == WizardSteps.Consoles) return new ConsolesStep(this);
                if (k == WizardSteps.Profiles) return new ProfilesStep(this);
                return new DoneStep(this);
            }).ToList();
            rail.Build(all.Count, ContentW);
        }

        /// <summary>A step's views, made once and kept on the page (hidden until it shows).</summary>
        void Make(Step s)
        {
            if (s.Built) return;
            s.EnsureBuilt();
            s.Left.Root.Hide();
            s.Panel.Hide();
            leftHolder.Add(s.Left.Root);
            panelHolder.Add(s.Panel);
        }

        /// <summary>
        /// One step built ahead per idle moment (the Prebuilder), the next ones first. Before it was ever opened (built ahead
        /// while Einstellungen shows, <see cref="Screen.Opens"/>) the steps and the rail are the first such step, so its
        /// opening makes no view (it made 217 in the key's frame from Einstellungen).
        /// </summary>
        public override bool BuildAhead()
        {
            if (all.Count == 0)
            {
                BuildSteps(MakePlan());
                fresh = true;
                seenAt = Navi.Core.Util.Idle.Clock();
                return true;
            }
            // Not shown yet: its first step only (≈ 220 views with the screen); the others once it shows (≈ 720 for all).
            if (shown < 0 && Cur.Built) return false;
            for (int d = 0; d < all.Count; d++)
            {
                var s = all[(steps.Index + d) % all.Count];
                if (!s.Built)
                {
                    Make(s);
                    // Not opened yet: the rail, the head and the bar get the first step's texts now (32 label texts in the
                    // opening's frame before; the opening sets the same ones again, which costs no re-layout).
                    if (fresh && shown < 0 && s == Cur) { Refresh(); Layout(); }
                    return all.Any(x => !x.Built);
                }
            }
            return false;
        }

        public override IFocusItem DefaultFocus()
        {
            if (all.Count == 0) return next;
            var f = Cur.Focus();
            if (f != null && f.View.HasBody() && Ui.VisibleChain(f.View) && (!(f is IFocusable x) || x.Focusable)) return f;
            if (next.Visibility && !next.Dim) return next;
            if (skip.Visibility) return skip;
            return back;
        }

        /// <summary>Opened (first start, Einstellungen → Assistent starten): the steps anew, from the first (or where a restart left it).</summary>
        public override void OnOpen()
        {
            // Steps made ahead and never opened stay when this TV still has the same ones; else they are made anew.
            var p = MakePlan();
            if (!fresh || !p.Same(plan))
            {
                DisposeSteps();
                BuildSteps(p);
            }
            fresh = false;
            FoundLibraries = null;
            var resume = PluginRegistry.Config.SetupResume;
            if (resume.Length > 0) { steps.Resume(resume); PluginRegistry.Config.SetupResume = ""; } else steps.Go(0);
            forward = true;
            shown = -1;
        }

        int shown = -1;

        /// <summary>Back in front (after another app, the TV's own screens): the same step, checked anew; a flow that waited outside goes on.</summary>
        public override void OnShow()
        {
            if (all.Count == 0) OnOpen();
            if (shown == steps.Index && Cur.Running && Cur.Outside) { Refresh(); Layout(); }
            else Show(steps.Index, forward);
            StartPoll();
            Host.BuildAhead(this);
        }

        /// <summary>When its steps were made ahead or it last hid (Idle's clock): unused for ten minutes, the steps go.</summary>
        long seenAt;

        /// <summary>
        /// Every minute: steps not shown for ten minutes (Idle's rule, as a page's far views) go; Einstellungen builds
        /// them ahead again when it shows (<see cref="Screen.Opens"/>).
        /// </summary>
        public override void DropStale()
        {
            if (all.Count == 0 || Host.Current == this || Navi.Core.Util.Idle.Clock() - seenAt < Navi.Core.Util.Idle.IdleMs) return;
            DisposeSteps();
            all.Clear();
            plan = null;
            fresh = false;
            rail.Build(0, ContentW);
            Diag.Note("wizard: steps dropped (not shown for " + Navi.Core.Util.Idle.IdleMs / 60000 + " min)");
        }

        void DisposeSteps()
        {
            foreach (var s in all) { s.Exit(); if (s.Built) { leftHolder.Remove(s.Left.Root); panelHolder.Remove(s.Panel); Ui.DisposeTree(s.Left.Root); Ui.DisposeTree(s.Panel); } }
        }

        public override void OnHide()
        {
            seenAt = Navi.Core.Util.Idle.Clock();
            poll?.Dispose(); poll = null; pollGen++;
            moveOn?.Dispose(); moveOn = null;
            // Tizen: Navi went behind for the TV's own screens (a pairing prompt, another input): the flow goes on there.
            if (all.Count > 0 && Cur.Running && Cur.Outside && !Host.IsVisible) return;
            if (all.Count > 0) Cur.Exit();
            shown = -1;
            SetPhoneStep(null);
            CloseSetup();
        }

        public override bool OnBack() => GoBack();

        protected override void OnWidth()
        {
            if (all.Count == 0) return;
            rail.Build(all.Count, ContentW);
            if (shown >= 0) { Refresh(); Layout(); }
        }

        bool GoBack()
        {
            if (all.Count == 0) return false;
            if (Cur.OnBack()) { Refresh(); Layout(); return true; }
            int p = steps.PrevIndex();
            if (p < 0) return false;
            Show(p, false);
            return true;
        }

        void Show(int i, bool fwd)
        {
            if (shown >= 0 && i != steps.Index) Cur.Exit();
            moveOn?.Dispose(); moveOn = null;
            if (shown >= 0 && shown < all.Count && shown != i) { all[shown].Left.Root.Hide(); all[shown].Panel.Hide(); }
            forward = fwd;
            steps.Go(i);
            var s = Cur;
            Make(s);
            s.Left.Root.Show();
            if (s.HasPanel) s.Panel.Show(); else s.Panel.Hide();
            shown = steps.Index;
            SetPhoneStep(new TvStep(s.PhoneAnchor, steps.Index + 1, steps.Count, s.Name));
            Refresh();
            Layout();
            s.Enter(fwd);
            // Enter may have passed the step over (not needed): then another step shows already.
            if (Cur == s) { Refresh(); Layout(); RequestFocus(DefaultFocus()); }
            Host.BuildAhead(this);
        }

        void SetPhoneStep(TvStep st)
        {
            PhoneStep = st;
            App.Live?.UiStateChanged();
        }

        /// <summary>The rail, the texts and the bar as the current step stands now.</summary>
        void Refresh()
        {
            var s = Cur;
            int i = steps.Index;
            bool done = s.Done();
            bool task = steps.IsTask(s.Key);
            if (task) steps.SetDone(s.Key, done);
            rail.Set(all.Select(x => x.Name).ToList(), steps.Keys.Select(steps.State).ToList(), i, steps.Keys.Select(steps.IsRequired).ToList(),
                T("wizard.badge.required"), st => st == StepState.NotNeeded ? T("wizard.rail.not_needed") : T("wizard.rail.skipped"));
            stepLine.Text = T("wizard.step_of", i + 1, steps.Count);
            badge.Text = s.Badge;
            badge.TextColor = Colors.C(steps.IsRequired(s.Key) ? Accent : Colors.TextDim);
            if (task) { badge.Show(); badgeBg.Show(); } else { badge.Hide(); badgeBg.Hide(); }
            if (i > 0) back.Show(); else back.Hide();
            bool skipHad = Host.Focused == skip;
            if (task && steps.CanSkip(s.Key) && !done) skip.Show(); else skip.Hide();
            if (task) next.Show(); else next.Hide();
            next.Text = s.NextLabel() ?? T("common.next");
            next.Dim = !s.NextEnabled();
            if (task && steps.IsRequired(s.Key) && !done) needHint.Show(); else needHint.Hide();
            if (skipHad && !skip.Visibility) RequestFocus(!next.Dim ? next : DefaultFocus());
        }

        // ---- layout (Android's: the rail at the top, the step's words left, its panel right, the bar at the bottom) -----

        int ContentW => Width - 2 * Grid.Edge.Dp();

        void Layout()
        {
            if (all.Count == 0) return;
            int x = Grid.Edge.Dp(), w = ContentW, half = w / 2;
            rail.Position2D = new Position2D(x, 24.Dp());
            int top = 108.Dp();
            // The left column: „Schritt n von m“ with its badge, the title (two lines), the text, the step's own part.
            int leftW = half - 40.Dp();
            int lineH = (int)Fonts.LineHeight(stepLine.PixelSize);
            stepLine.Position2D = new Position2D(x, top);
            float sw = Basics.Measure(stepLine.Text, stepLine.PixelSize, 500);
            stepLine.Size2D = new Size2D((int)Math.Ceiling(sw) + 4, lineH);
            if (badge.Visibility)
            {
                float bw = Basics.Measure(badge.Text, badge.PixelSize, 500);
                int bh = (int)Fonts.LineHeight(badge.PixelSize) + 6.Dp(), bx = x + (int)sw + 8.Dp();
                int by = top + (lineH - bh) / 2;
                badgeBg.Position2D = new Position2D(bx, by);
                badgeBg.Size2D = new Size2D((int)bw + 12.Dp(), bh);
                badge.Position2D = new Position2D(bx + 6.Dp(), by + 3.Dp());
                badge.Size2D = new Size2D((int)Math.Ceiling(bw) + 4, (int)Fonts.LineHeight(badge.PixelSize));
            }
            int y = top + lineH + 10.Dp();
            y += Labels.PlaceWrapped(title, Cur.Title(), 700, x, y, leftW, 2);
            y += 12.Dp();
            y += WizText.PlacePara(text, Cur.Text(), 400, x, y, leftW, 8);
            y += 16.Dp();
            var s = Cur;
            s.ArrangeLeft(leftW);
            s.Left.Root.Position2D = new Position2D(x, y);
            // The bar: „‹ Zurück“ at the left; „Ohne Mediathek …“, „Überspringen“ and „Weiter ›“ at the right.
            int barY = Ui.H - 32.Dp() - WizButton.HeightDp.Dp();
            back.Place(x - back.GlowPad, barY - back.GlowPad);
            int right = x + w;
            if (next.Visibility) { right -= next.NaturalWidth - next.GlowPad; next.Place(right, barY - next.GlowPad); right += next.GlowPad + 4.Dp(); }
            if (skip.Visibility) { right -= skip.NaturalWidth - skip.GlowPad; skip.Place(right, barY - skip.GlowPad); right += skip.GlowPad; }
            if (needHint.Visibility)
            {
                float nw = Basics.Measure(needHint.Text, needHint.PixelSize, 400);
                right -= (int)nw + 16.Dp();
                needHint.Position2D = new Position2D(right, (int)Fonts.CenteredTop(barY + WizButton.HeightDp.Dp() / 2f, needHint.PixelSize));
                needHint.Size2D = new Size2D((int)Math.Ceiling(nw) + 4, (int)Fonts.LineHeight(needHint.PixelSize));
            }
            // The panel at the right: as tall as its content, moved up when it would reach the bar.
            if (s.HasPanel)
            {
                int pw = w - half, inner = pw - 2 * Step.Pad.Dp();
                int bodyH = s.ArrangeBody(inner);
                int ph = bodyH + 2 * (Step.Pad - 4).Dp();
                int py = Math.Max(80.Dp(), Math.Min(top, barY - 16.Dp() - ph));
                s.Panel.Body.Position2D = new Position2D(Step.Pad.Dp(), (Step.Pad - 4).Dp());
                s.Panel.Place(x + half, py, pw, ph);
            }
            PlaceNote();
            Moved();
        }

        void PlaceNote()
        {
            if (!note.Visibility) return;
            // A little room over Roboto's widths: the arrow and the rendered advances may differ (no „…“ at its end).
            float nw = Basics.Measure(note.Text, note.PixelSize, 400) * 1.04f + 8;
            int h = (int)Fonts.LineHeight(note.PixelSize) + 18.Dp(), y = Ui.H - 80.Dp() - h, x = Grid.Edge.Dp();
            noteBg.Position2D = new Position2D(x, y);
            noteBg.Size2D = new Size2D((int)nw + 28.Dp(), h);
            note.Position2D = new Position2D(x + 14.Dp(), y + 9.Dp());
            note.Size2D = new Size2D((int)Math.Ceiling(nw) + 4, (int)Fonts.LineHeight(note.PixelSize));
        }

        // ---- focus: the bar's ends hold it (Android: Right from „Überspringen“ beside a dimmed „Weiter“ found the header) --

        public override IFocusItem Next(IFocusItem from, FocusDir dir)
        {
            if (from == back && (dir == FocusDir.Left || dir == FocusDir.Down)) return back;
            if (from == skip && (dir == FocusDir.Down || (dir == FocusDir.Right && (next.Dim || !next.Visibility)))) return skip;
            if (from == next && (dir == FocusDir.Right || dir == FocusDir.Down)) return next;
            return null;
        }

        // ---- moving on -----------------------------------------------------------------------------------------------

        public void Changed(Step s, bool auto = false)
        {
            if (all.Count == 0 || s != Cur || shown < 0) return;
            bool before = steps.State(s.Key) == StepState.Done;
            Refresh();
            Layout();
            bool now = s.Done();
            if (now && !before)
            {
                // Done: „Weiter“ takes the focus (a phone-driven step moves on by itself after 2 s of ✓).
                var f = Host.Focused;
                if (!next.Dim && (f == null || f == skip || auto)) RequestFocus(next);
                if (auto) { moveOn?.Dispose(); moveOn = MainTimer.After(2000, () => Ui.Safe("wizard move on", () => { if (Host.Current == this && Cur == s && s.Done()) Next(); })); }
            }
        }

        public void Refocus() => RequestFocus(DefaultFocus());

        public void Next()
        {
            var s = Cur;
            if (s.OnNext()) { Refresh(); Layout(); return; }
            // „Weiter“ is dimmed (not focusable) until the step is done; a required step never goes on without it.
            bool task = steps.IsTask(s.Key);
            if (!s.NextEnabled() || !steps.MayLeave(s.Key, s.Done() || !task)) return;
            // Willkommen counts as done once left forward (its ✓ on the rail).
            steps.SetDone(s.Key, s.Done() || !task);
            Show(steps.NextIndex(), true);
        }

        void SkipStep()
        {
            var s = Cur;
            if (!steps.Skip(s.Key)) return;
            note.Text = T("wizard.skipped_note", s.Name, s.Later);
            note.Show();
            noteBg.Show();
            hideNote?.Dispose();
            hideNote = MainTimer.After(5000, () => Ui.Safe("wizard note", () => { if (note.HasBody()) { note.Hide(); noteBg.Hide(); } }));
            Show(steps.NextIndex(), true);
        }

        public void NotNeeded(Step s)
        {
            if (s != Cur) return;
            steps.NotNeeded(s.Key);
            int p = steps.PrevIndex();
            if (forward || p < 0) Show(steps.NextIndex(), true); else Show(p, false);
        }

        public void GoTo(string key)
        {
            int i = steps.Keys.ToList().IndexOf(key);
            if (i >= 0) Show(i, i > steps.Index);
        }

        public void Finish()
        {
            PluginRegistry.Config.SetupDone = true;
            SetPhoneStep(null);
            Host.Say(T("wizard.done_message"), 5);
            Host.GoHome();
        }

        /// <summary>Every second while it shows: the current step's ✓ follows what the phone or another process did.</summary>
        void StartPoll()
        {
            poll?.Dispose();
            int gen = ++pollGen;
            poll = MainTimer.After(1000, () => Ui.Safe("wizard poll", () =>
            {
                if (gen != pollGen || Host.Current != this || all.Count == 0) return;
                var s = Cur;
                bool was = steps.State(s.Key) == StepState.Done;
                if (steps.IsTask(s.Key) && s.Done() != was) Changed(s, s.PhoneDriven);
                StartPoll();
            }));
        }

        /// <summary>
        /// Android's WebSetup.close(): the phone page's PIN closes when the wizard is left (a running session stays). On a
        /// worker: it writes secrets.json under its lock file (the UI thread does no file work).
        /// </summary>
        static void CloseSetup() => Navi.Core.Bg.Io.StartNew(() =>
        {
            try { if (ApiStore.SetupPin() != null) ApiStore.CloseSetup(); }
            catch (Exception e) { Diag.Note("wizard: " + e.Message); }
        });

        /// <summary>
        /// The restart (a language change: texts are built once): the background service starts Navi anew
        /// (<see cref="Program.Relaunch"/>, as a design switch) and the wizard opens at <c>setup.resume</c>.
        /// </summary>
        public static Action<string> Restart = why =>
        {
            Diag.Note("wizard: restart for " + why);
            Program.Relaunch();
        };
    }
}
