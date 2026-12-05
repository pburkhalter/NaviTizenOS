using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi.Pages
{
    /// <summary>The sources (29): every console as a tall card in its colour with "Details ›".</summary>
    sealed class SourcesPage : StackPage
    {
        readonly BackButton backItem;
        readonly RecyclingGrid<DeviceCard> grid;
        IReadOnlyList<Console> all = new Console[0];

        public SourcesPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            Heading(T("play.sources"), T("path", T("play.nav"), T("play.sources")));
            Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW, text: T("play.available"));
            float cellW = (ContentW - 2 * Th.CardGap) / 3;
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<DeviceCard>(3, cellW, Px(240f), Th.CardGap, Px(264f), () =>
            {
                var c = new DeviceCard(Th, tall: true);
                c.Ok = () => { if (c.Console != null) PlayPages.OpenDetails(Host, c.Console, all); };
                return c;
            }, (c, i) => c.Console = i < all.Count ? all[i] : null);
            Put(grid, M - pad, Px(350f) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(350f), Px(240f), Px(264f)));
        }

        public override string Art => Th.Pages.TryGetValue("play", out var a) ? a : null;

        protected override IRecycling Content => grid;

        // Before the grid has its cells "Zurück" holds the focus; the card takes it as soon as they exist.
        public override IFocusItem DefaultFocus() => (grid.Ready() ? grid.CellFor(grid.FocusIndex) : null) ?? (IFocusItem)backItem;

        /// <summary>The consoles; asked again (fresh game data) with the same consoles, the focus stays where it is.</summary>
        public void Bind(IReadOnlyList<Console> list)
        {
            if (!HasBody()) return;
            bool same = all.Select(c => c.Id).SequenceEqual(list.Select(c => c.Id));
            all = list;
            grid.SetCount(list.Count, keepFocus: same);
            grid.Rebind();
            if (IsShown && !same) grid.FocusCurrent(0);
        }
    }

    /// <summary>
    /// A console's details (15, 45, 46): the panel with its state ("Bereit", "Quelle verbunden", what was played or which
    /// input it is on) and "Konsole starten" / "Quelle öffnen"; the list of all sources ("HDMI 1 · PlayStation 5 ›") — OK
    /// on another shows that one here.
    /// </summary>
    sealed class ConsoleDetailsPage : SplitPage
    {
        Console console;
        IReadOnlyList<Console> all = new Console[0];

        public ConsoleDetailsPage(IStackHost host) : base(host, playIcon: false)
        {
            Action.Ok = () => { if (console != null) PlayPages.StartConsole(Host, console); };
        }

        public override string Art => Th.Pages.TryGetValue("play", out var a) ? a : null;

        /// <summary>The console's own row takes the focus once the list has its cells (the action stands in until then).</summary>
        protected override IRecycling Content => List;

        public void Bind(Console c, IReadOnlyList<Console> list)
        {
            all = list;
            Show(c);
            List.SetCount(list.Count, keepFocus: false);
            List.Rebind();
            // The design (15, 45, 46) focuses the console's own row; it takes the focus as soon as the list has its cells.
            int at = 0;
            for (int i = 0; i < list.Count; i++) if (list[i].Id == c.Id) { at = i; break; }
            List.FocusCurrent(at);
        }

        void Show(Console c)
        {
            console = c;
            Head.title.Set(c.Name);
            Head.subtitle.Set(string.Join(" · ", new[] { T("play.console"), c.Input }.Where(s => s.Length > 0)));
            Hero.Set(PlayPages.StateText(c));
            bool active = PlayPages.Active(c);
            Meta.Set(active ? T("play.source_connected") : T("play.source_inactive"));
            var played = PlayPages.PlayedLine(c);
            Desc.Set(played.Length > 0 ? played : c.Input.Length > 0 ? T("play.assigned", c.Name, c.Input) : c.Hint);
            ActionLabel(active ? T("play.start") : T("play.open_source"));
            ListLabel.Set(T("play.available"));
            List.Rebind();
        }

        protected override void BindRow(ListRow c, int i)
        {
            var s = i < all.Count ? all[i] : null;
            c.Payload = s;
            c.Title = s == null ? "" : string.Join(" · ", new[] { s.Input, s.Name }.Where(x => x.Length > 0));
            c.Value = "";
        }

        protected override void RowClicked(ListRow c)
        {
            if (c.Payload is Console s) Show(s);
        }
    }

    /// <summary>
    /// The HDMI view (09, 39 connecting, 40/76 no signal, 75): full screen on the dark gradient without art; the input,
    /// the console's name and the state; without a signal what to check and "Quelle wechseln" (the sources, 29).
    /// </summary>
    sealed class HdmiPage : StackPage
    {
        readonly BackButton backItem;
        readonly BaselineText input, title, status, hint;
        readonly TextButton change;
        /// <summary>Counts the starts shown here: an answer for an older one (this pooled view shows another console now) is stale.</summary>
        int token;
        /// <summary>The next signal question (one timer, kept: a collected NUI timer never fires).</summary>
        Timer retry;
        System.Action pending;

        public HdmiPage(IStackHost host) : base(host)
        {
            backItem = this.Back(T("play.source"), light: true);
            // A design that centres it (Fokus, spielen_hdmi: `look.hdmi` = centre): the lines and the button centred on the
            // page, in the design's ink (its page follows the mode: a colour field has no separate dark gradient); the way
            // back is the design's own (Fokus: no „‹ Quelle“).
            bool centred = Th.CentredHdmi;
            var align = centred ? HorizontalAlignment.Center : HorizontalAlignment.Begin;
            float x = centred ? (M + Right) / 2 : M;
            uint ink = centred ? Th.Ink : Th.Light;
            input = Text(Th.Section, centred ? Th.Muted : ink, 400, x, Px(460f), ContentW, align: align);
            title = Text(Th.Hero, ink, 700, x, Px(540f), ContentW, align: align);
            status = Text(Th.BodyLarge, ink, 400, x, Px(590f), ContentW, align: align);
            hint = Text(Th.Body, centred ? Th.Muted : ink, 400, x, Px(640f), ContentW, align: align);
            change = new TextButton(Th, T("play.change_source"), primary: true);
            Item(change, centred ? (Th.CanvasW * Th.Scale - change.WidthFor()) / 2 : M, Px(685f), change.WidthFor(), Th.ButtonHeight);
            change.OnDark = true;
            change.Ok = () =>
            {
                var p = Host.Page(() => new SourcesPage(Host));
                GamesRepo.Consoles(p.Bind);
                Host.Push(p);
            };
        }

        public override string Art => ThemeArt.Dark;

        public override bool Fullscreen => true;

        /// <summary>The view of a start: leaving Spielen (the console is on the TV, back to Start) takes it off the stack.</summary>
        public override bool Transient => true;

        public override IFocusItem DefaultFocus() => change.Visibility ? (IFocusItem)change : backItem;

        /// <summary>The start shown now (<see cref="Connecting"/>'s last answer).</summary>
        public int Token => token;

        void Show(Console c, string state, string h, bool button)
        {
            input.Set(c.Input);
            title.Set(c.Name);
            status.Set(state);
            hint.Set(h);
            if (!button && change.Focused) RequestFocus(backItem);
            PlayPages.Shown(change, button);
            if (button && IsShown) RequestFocus(change);
        }

        /// <summary>A new start of [c] (the view is reused): its token, which <see cref="Showing"/> checks for the answers.</summary>
        public int Connecting(Console c)
        {
            Show(c, T("play.connecting"), "", false);
            return ++token;
        }

        /// <summary>Still the start [t], on top of its stack and its screen the current page (late answers act only then).</summary>
        public bool Showing(int t) => t == token && IsShown && Act.Current == Host as Screen;

        public void NoSignal(Console c, string why) => Show(c, T("play.no_signal"), why, true);

        /// <summary>Runs [a] once after [ms] (Android's postDelayed on the view; a newer call replaces one that has not run).</summary>
        public void After(int ms, System.Action a)
        {
            if (retry == null)
            {
                retry = new Timer((uint)ms);
                retry.Tick += Ui.Tick("hdmi retry", () =>
                {
                    var run = pending;
                    pending = null;
                    // Outside the tick: a run that asks After() again would start the timer DALi stops when this tick
                    // returns false (CLAUDE.md → Timers).
                    if (run != null)
                        Ui.Post(() =>
                        {
                            try { run(); }
                            catch (Exception ex) { Diag.Note("play: signal " + ex.Message); }
                        });
                    return false;
                });
            }
            retry.Stop();
            retry.Interval = (uint)ms;
            pending = a;
            retry.Start();
        }
    }
}
