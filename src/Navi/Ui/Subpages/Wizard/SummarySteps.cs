using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Navigation;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Wizard
{
    /// <summary>
    /// Willkommen (draft e1): the language (a change restarts Navi and comes back at step 2, <see cref="WizardScreen.Restart"/>)
    /// and what comes, „nötig“ at the media library.
    /// </summary>
    sealed class WelcomeStep : Step
    {
        public WelcomeStep(IWizardHost h) : base(h) { }

        public override string Key => WizardSteps.Welcome;
        public override string Name => T("wizard.welcome.name");
        public override string Title() => T("wizard.welcome.title");
        public override string Text() => T("wizard.welcome.text");
        public override bool NextEnabled() => true;

        WizButton go;
        readonly List<WizButton> langs = new List<WizButton>();
        View langRow;

        protected override void Build()
        {
            var lang = Labels.Label(T("wizard.welcome.language"), 11f, Fonts.Medium);
            Left.Add(lang, 8.Dp(), (x, y, w) => { lang.Position2D = new Position2D(x, y); return (int)Fonts.LineHeight(lang.PixelSize); });
            langRow = new View();
            Ui.TopLeftPlaced(langRow);
            var codes = Core.I18n.Languages.Concat(new[] { "" }).ToList();
            var chosen = Core.I18n.Languages.Contains(Cfg.Language) ? Cfg.Language : "";
            foreach (var c in codes)
            {
                // The current language's own name is in memory; the others' are read on a worker below.
                var label = c.Length == 0 ? T("wizard.welcome.auto") : c == Core.I18n.Language ? Core.I18n.NameOf(c) : c;
                var b = new WizButton(label, c == chosen ? "check" : null);
                var code = c;
                b.Ok = () => Choose(code);
                langRow.Add(b);
                langs.Add(b);
            }
            Left.Add(langRow, 6.Dp(), (x, y, w) =>
            {
                int bx = x - 12.Dp();
                foreach (var b in langs) { b.Place(bx, y - b.GlowPad); bx += b.NaturalWidth - 16.Dp(); }
                langRow.Position2D = new Position2D(0, 0);
                return WizButton.HeightDp.Dp();
            });
            go = new WizButton(T("wizard.welcome.action"), "arrow_forward", trailing: true) { Ok = () => H.Next() };
            Left.Add(go, 14.Dp(), (x, y, w) => { go.Place(x - go.GlowPad, y - go.GlowPad); return WizButton.HeightDp.Dp(); });
            Task.Run(() =>
            {
                var names = codes.Select(c => c.Length == 0 ? "" : Core.I18n.NameOf(c)).ToList();
                Ui.Post(() =>
                {
                    for (int i = 0; i < langs.Count; i++) if (names[i].Length > 0 && langs[i].HasBody()) langs[i].Text = names[i];
                    H.Changed(this);
                });
            });
            var cap = WizText.Caption(T("wizard.welcome.panel"));
            Body.Add(cap, 0, (x, y, w) => { cap.Position2D = new Position2D(x, y); return (int)Fonts.LineHeight(cap.PixelSize) + 8.Dp(); });
            foreach (var s in H.All.Where(s => H.Steps.IsTask(s.Key)))
            {
                int i = H.Steps.Keys.ToList().IndexOf(s.Key);
                var m = new MarkRow(H.Accent, H.Green) { Mark = MarkRow.Number, NumberText = (i + 1).ToString(), Text = s.Name };
                m.Hint = H.Steps.IsRequired(s.Key) ? T("wizard.badge.required") : s.Hint;
                Body.Mark(m, 0);
            }
        }

        public override IFocusItem Focus() => go;

        /// <summary>Another language: stored, then Navi starts anew in it and the wizard goes on with the step after this one.</summary>
        void Choose(string code)
        {
            var now = Core.I18n.Languages.Contains(Cfg.Language) ? Cfg.Language : "";
            if (code == now) return;
            Cfg.Language = code;
            Cfg.SetupResume = H.Steps.Count > 1 ? H.Steps.Keys[1] : "";
            Cfg.Flush();
            WizardScreen.Restart("language " + (code.Length == 0 ? "auto" : code));
        }
    }

    /// <summary>
    /// Fertig (draft e16): every step with ✓, „später“ (skipped, and where to catch up) or „–“ (not needed); „Zu Navi“ sets
    /// <c>setup.done</c>, „Übersprungenes einrichten“ goes to the first skipped step. Android's line for the box's
    /// permission (the Swisscom box's live TV) is the box's own: none on a TV.
    /// </summary>
    sealed class DoneStep : Step
    {
        public DoneStep(IWizardHost h) : base(h) { }

        public override string Key => WizardSteps.Finish;
        public override string Name => T("wizard.done.name");
        public override string Title() => T("wizard.done.title");
        public override string Text() => T("wizard.done.text");

        WizButton toNavi, again;
        readonly List<RowCard> rows = new List<RowCard>();

        protected override void Build()
        {
            toNavi = new WizButton(T("wizard.done.go"), "arrow_forward", trailing: true) { Ok = () => H.Finish() };
            again = new WizButton(T("wizard.done.skipped")) { Ok = () => { int i = H.Steps.FirstSkipped(); if (i >= 0) H.GoTo(H.Steps.Keys[i]); } };
            var line = new View();
            Ui.TopLeftPlaced(line);
            line.Add(toNavi);
            line.Add(again);
            Left.Add(line, 8.Dp(), (x, y, w) =>
            {
                toNavi.Place(x - toNavi.GlowPad, y - toNavi.GlowPad);
                again.Place(x - toNavi.GlowPad + toNavi.NaturalWidth - 8.Dp(), y - again.GlowPad);
                return WizButton.HeightDp.Dp();
            });
            var cap = WizText.Caption(T("wizard.done.panel"));
            Body.Add(cap, 0, (x, y, w) => { cap.Position2D = new Position2D(x, y); return (int)Fonts.LineHeight(cap.PixelSize); });
            // One line for the language and one per task step: made here, filled when Fertig shows.
            int n = 1 + H.All.Count(s => H.Steps.IsTask(s.Key));
            for (int i = 0; i < n; i++) rows.Add(Body.Row(new RowCard(32, info: true), i == 0 ? 4.Dp() : 3.Dp()));
        }

        public override IFocusItem Focus() => toNavi;

        public override void Enter(bool forward)
        {
            if (H.Steps.FirstSkipped() >= 0) again.Show(); else again.Hide();
            int k = 0;
            Line(rows[k++], T("wizard.done.language"), Core.I18n.NameOf(Core.I18n.Language), "language", StepState.Done);
            foreach (var s in H.All)
            {
                if (!H.Steps.IsTask(s.Key) || k >= rows.Count) continue;
                // A step not touched in this run may be done from before (a library connected earlier).
                var st = H.Steps.State(s.Key);
                if (st == StepState.Open && s.Done()) st = StepState.Done;
                string sub;
                switch (st)
                {
                    case StepState.Done: sub = s.Summary(); break;
                    case StepState.NotNeeded: sub = T("wizard.rail.not_needed"); break;
                    case StepState.Skipped: sub = T("wizard.done.later_where", s.Later); break;
                    default: sub = T("wizard.done.open_where", s.Later); break;
                }
                Line(rows[k++], s.Name, sub, s.IconName, st);
            }
            for (int i = 0; i < rows.Count; i++) { if (i < k) rows[i].Show(); else rows[i].Hide(); }
        }

        void Line(RowCard r, string title, string sub, string icon, StepState st)
        {
            r.IconName = icon;
            r.Title = title;
            r.Subtitle = sub ?? "";
            r.Trail = st == StepState.Done ? "✓" : st == StepState.NotNeeded ? "–" : T("wizard.done.later");
            r.TrailColor = st == StepState.Done ? H.Green : 0xB3FFFFFF;
            r.Faint = st != StepState.Done;
        }
    }
}
