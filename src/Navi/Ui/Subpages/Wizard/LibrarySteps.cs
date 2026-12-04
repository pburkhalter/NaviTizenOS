using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Wizard
{
    /// <summary>
    /// Mediathek (drafts e11–e13, required): the server — found at home (<see cref="IDiscoverable"/>: Jellyfin's UDP
    /// question), the address entered before, or typed on the phone — then Quick Connect on the TV (the plugin's flow) or
    /// the login on the phone page. Android's „Über Fernzugang“ (Tailscale) has no counterpart on the TV.
    /// </summary>
    sealed class LibraryStep : Step
    {
        readonly IMediaLibrary lib;

        public LibraryStep(IWizardHost h, IMediaLibrary lib) : base(h) { this.lib = lib; }

        public override string Key => WizardSteps.Library;
        public override string Name => T("wizard.library.name");
        public override string IconName => "video_library";
        public override string Hint => lib.Name;
        public override string PhoneAnchor => lib.Id;

        enum Mode { Choose, Login, Phone, Done }
        Mode mode = Mode.Choose;
        RowPool rows;
        TextLabel which, problem, doneMark, doneLine, doneNote;
        MarkRow searching;
        readonly List<MarkRow> qc = new List<MarkRow>(), accounts = new List<MarkRow>();
        WizButton password, quick;
        string who = "";

        public override string Title() =>
            mode == Mode.Login || mode == Mode.Phone ? T("wizard.library.login_title", lib.Name) : mode == Mode.Done ? T("wizard.library.done_title") : T("wizard.library.title");

        public override string Text() =>
            mode == Mode.Login ? T("wizard.library.login_text") : mode == Mode.Phone ? T("wizard.library.phone_text")
            : mode == Mode.Done ? T("wizard.library.done_text") : T("wizard.library.text", lib.Name);

        public override bool Done() => lib.Status().Ready;
        public override string Summary() => who.Length == 0 ? lib.Name : T("wizard.library.summary", lib.Name, who);

        protected override void Build()
        {
            for (int i = 0; i < 3; i++)
                qc.Add(Left.Mark(new MarkRow(H.Accent, H.Green) { Mark = MarkRow.Number, NumberText = (i + 1).ToString(), Text = T(i == 0 ? "wizard.library.qc1" : i == 1 ? "wizard.library.qc2" : "wizard.library.qc3") }, 4.Dp()));
            password = new WizButton(T("wizard.library.password"), "link") { Ok = Phone };
            Left.Add(password, 14.Dp(), (x, y, w) => { password.Place(x - password.GlowPad, y - password.GlowPad); return WizButton.HeightDp.Dp(); });
            quick = new WizButton(T("wizard.library.quick_connect"), "refresh") { Ok = Login };
            Left.Add(quick, 0, (x, y, w) => { quick.Place(x - quick.GlowPad, y - quick.GlowPad); return WizButton.HeightDp.Dp(); });

            which = WizText.Caption(T("wizard.library.which"));
            Body.Add(which, 0, (x, y, w) => { which.Position2D = new Position2D(x, y); return (int)Fonts.LineHeight(which.PixelSize); });
            searching = Body.Mark(new MarkRow(H.Accent, H.Green) { Mark = MarkRow.Wait, Text = T("wizard.library.searching") }, 8.Dp());
            rows = new RowPool(Body, 6, 40, 4.Dp(), 6.Dp());
            problem = Body.Text(WizText.Para(11f), 4.Dp(), () => problemText, 400);
            doneMark = Labels.Label("✓", 30f, Fonts.Bold, H.Green);
            Body.Add(doneMark, 0, (x, y, w) => { doneMark.Position2D = new Position2D(x, y); return (int)Fonts.LineHeight(doneMark.PixelSize); });
            doneLine = Labels.Label(T("wizard.library.connected"), 17f, Fonts.SemiBold);
            Body.Add(doneLine, 6.Dp(), (x, y, w) => { doneLine.Position2D = new Position2D(x, y); doneLine.Size2D = new Size2D(w, (int)Fonts.LineHeight(doneLine.PixelSize)); return (int)Fonts.LineHeight(doneLine.PixelSize); });
            for (int i = 0; i < 6; i++) accounts.Add(Body.Mark(new MarkRow(H.Accent, H.Green) { Mark = MarkRow.Done }, i == 0 ? 10.Dp() : 0));
            doneNote = Body.Text(WizText.Para(11f), 12.Dp(), () => T("wizard.library.profiles_note"), 400);
            AddFlowPanel();
        }

        string problemText = "";

        public override void Enter(bool forward) { if (Done()) ShowDone(); else ShowChoose(); }

        public override IFocusItem Focus() => mode == Mode.Choose ? rows.First : mode == Mode.Login ? password : mode == Mode.Phone ? (IFocusItem)quick : null;

        public override bool OnBack()
        {
            if (mode == Mode.Choose || mode == Mode.Done) return false;
            CancelFlow();
            ShowChoose();
            H.Focus(rows.First);
            return true;
        }

        void SetMode(Mode m)
        {
            mode = m;
            bool flow = m == Mode.Login || m == Mode.Phone;
            foreach (var q in qc) { if (m == Mode.Login) q.Show(); else q.Hide(); }
            if (m == Mode.Login) password.Show(); else password.Hide();
            if (m == Mode.Phone) quick.Show(); else quick.Hide();
            if (m == Mode.Choose) { which.Show(); problem.Show(); } else { which.Hide(); problem.Hide(); searching.Hide(); rows.Clear(); }
            if (flow) FlowPanel().Show(); else FlowPanel().Hide();
            bool done = m == Mode.Done;
            foreach (var v in new View[] { doneMark, doneLine, doneNote }) { if (done) v.Show(); else v.Hide(); }
            if (!done) foreach (var a in accounts) a.Hide();
            H.Changed(this);
            if (flow) Ui.Post(H.Refocus);
        }

        string SavedAddress => (Cfg.PluginSetting(lib.Id, "url") as string ?? "").Trim();

        void ShowChoose()
        {
            SetMode(Mode.Choose);
            rows.Clear();
            var found = H.FoundLibraries;
            if (found == null)
            {
                searching.Show();
                Background(async () => lib is IDiscoverable d ? await d.Discover(3000).ConfigureAwait(false) : (IReadOnlyList<Found>)new Found[0], f =>
                {
                    H.FoundLibraries = f ?? new Found[0];
                    if (mode == Mode.Choose) { ShowChoose(); H.Focus(rows.First); }
                });
            }
            else searching.Hide();
            if (found != null)
                foreach (var f in found)
                {
                    var f0 = f;
                    var sub = string.Join(" · ", new[] { f.Detail, f.Address, T("wizard.found_home") }.Where(s => !string.IsNullOrEmpty(s)));
                    Chevron(rows.Take(f.Name, sub, "video_library", T("wizard.library.connect"), Colors.Text, () => Connect(f0)));
                }
            var a = SavedAddress;
            if (a.Length > 0 && (found == null || found.All(f => f.Address.TrimEnd('/') != a.TrimEnd('/'))))
                Chevron(rows.Take(T("wizard.library.saved"), a, "video_library", T("wizard.library.connect"), Colors.Text, Login));
            Chevron(rows.Take(T("wizard.library.other"), found != null && found.Count == 0 ? T("wizard.library.none_found") : T("wizard.library.other_hint"),
                "link", "", Colors.Text, Phone));
            H.Changed(this);
        }

        static void Chevron(RowCard r) { if (r != null) r.Chevron = true; }

        void Connect(Found f)
        {
            problemText = T("wizard.library.connecting", f.Name);
            H.Changed(this);
            Background(async () => lib is IDiscoverable d ? await d.UseFound(f).ConfigureAwait(false) ?? "" : null, err =>
            {
                if (err == null) problemText = Error;
                else if (err.Length > 0) problemText = err;
                else { problemText = ""; Login(); return; }
                H.Changed(this);
            });
        }

        /// <summary>Quick Connect on the TV (the plugin's flow).</summary>
        void Login()
        {
            var flow = lib.Setup();
            if (flow == null) return;
            SetMode(Mode.Login);
            RunFlow(flow, ok => { if (Done()) ShowDone(); });
        }

        /// <summary>The address and the login on the phone page: the TV follows until the library is connected.</summary>
        void Phone()
        {
            SetMode(Mode.Phone);
            RunFlow(PhoneFlow(lib.Id, T("wizard.library.phone_title"), T("wizard.library.phone_hint"), () => lib.Status().Ready), ok => { if (Done()) ShowDone(); });
        }

        void ShowDone()
        {
            SetMode(Mode.Done);
            doneLine.Text = T("wizard.library.connected");
            Background(async () =>
            {
                var list = await lib.Accounts().ConfigureAwait(false);
                return list.Select(x => (x.Id, Profiles.DisplayName(x))).ToList();
            }, list =>
            {
                list = list ?? new List<(string, string)>();
                var active = list.FirstOrDefault(x => x.Item1 == lib.Account);
                if (active.Item1 == null && list.Count > 0) active = list[0];
                who = active.Item2 ?? "";
                if (who.Length > 0) doneLine.Text = T("wizard.library.connected_as", who);
                for (int i = 0; i < accounts.Count; i++)
                {
                    if (i < list.Count) { accounts[i].Text = list[i].Item2; accounts[i].Show(); }
                    else accounts[i].Hide();
                }
                H.Changed(this);
            });
        }
    }
}
