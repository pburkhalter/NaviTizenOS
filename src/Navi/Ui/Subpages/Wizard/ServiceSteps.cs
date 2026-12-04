using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
    /// A service the phone sets up (drafts e14, e15): a music service (Spotify: its own flow, the QR code and its steps),
    /// Zuhause (Home Assistant: the address found at home when it can be, the token on the phone), Anfragen (Seerr: the
    /// address on the phone, then its own login). The TV follows the phone and moves on by itself when the service is ready.
    /// </summary>
    sealed class ServiceStep : Step
    {
        readonly string key, iconName;
        readonly IPlugin plugin;
        readonly Func<(string name, string text)> names;
        readonly Func<ServiceStep, SetupFlow> flow;

        ServiceStep(IWizardHost h, string key, IPlugin plugin, Func<(string, string)> names, string icon, Func<ServiceStep, SetupFlow> flow) : base(h)
        {
            this.key = key;
            this.plugin = plugin;
            this.names = names;
            iconName = icon;
            this.flow = flow;
        }

        public override string Key => key;
        public override string Name => names().name;
        public override string Hint => T("wizard.hint.phone");
        public override string IconName => iconName;
        public override string PhoneAnchor => plugin.Id;
        public override bool PhoneDriven => true;

        public override string Title() => Name;
        public override string Text() => names().text;
        public override bool Done() => plugin.Status().Ready;
        public override string Summary() => plugin.Status().Short ?? plugin.Status().Text;

        protected override void Build() => AddFlowPanel();

        public override void Enter(bool forward) => RunFlow(flow(this));

        /// <summary>The phone page's section of the plugin until it is ready, or until it has a flow of its own (Seerr's login).</summary>
        SetupFlow PhoneThenSetup(string title, Func<string> hint) => async ui =>
        {
            bool had = plugin.HasSetup;
            if (!plugin.Status().Ready && !had)
            {
                var url = ApiStore.SetupUrl(plugin.Id);
                ui.Show(title, ApiStore.SetupPin(), hint());
                ui.Link(url, T("wizard.phone.scan"));
                while (!ui.Cancelled && !plugin.Status().Ready && !plugin.HasSetup) await Task.Delay(700).ConfigureAwait(false);
            }
            if (!ui.Cancelled && !plugin.Status().Ready) { var f = plugin.Setup(); if (f != null) await f(ui).ConfigureAwait(false); }
            if (!ui.Cancelled && plugin.Status().Ready) ui.Show(T("wizard.service.done", plugin.Name), "✓", plugin.Status().Text);
        };

        /// <summary>Home Assistant: its address found at home first (when it is not set up), then the token on the phone.</summary>
        SetupFlow HomeFlow() => async ui =>
        {
            string found = "";
            if (!plugin.Status().Ready && plugin is IDiscoverable d)
            {
                ui.Show(T("wizard.home.searching"));
                var f = (await d.Discover(3000).ConfigureAwait(false)).FirstOrDefault();
                if (f != null && await d.UseFound(f).ConfigureAwait(false) == null) found = T("wizard.home.found", f.Address);
            }
            await PhoneThenSetup(T("wizard.home.phone_title"), () => string.Join("\n", new[] { found, T("wizard.home.phone_hint") }.Where(s => s.Length > 0)))(ui).ConfigureAwait(false);
        };

        public static ServiceStep Music(IWizardHost h, string key, IMusicService m) =>
            new ServiceStep(h, key, m, () => (m.Name, T("wizard.music.text", m.Name)), "music_note", s => m.Setup() ?? s.PhoneThenSetup(m.Name, () => T("wizard.phone.hint")));

        public static ServiceStep Home(IWizardHost h, IPlugin home) =>
            new ServiceStep(h, WizardSteps.Home, home, () => (T("wizard.home.name"), T("wizard.home.text")), "home", s => s.HomeFlow());

        public static ServiceStep Requests(IWizardHost h, IPlugin requests) =>
            new ServiceStep(h, WizardSteps.Requests, requests, () => (T("wizard.requests.name"), T("wizard.requests.text")), "add",
                s => s.PhoneThenSetup(T("wizard.requests.phone_title"), () => T("wizard.requests.phone_hint")));
    }

    /// <summary>Konsolen (owner 2026-12-04): PlayStation and Nintendo, each its own login on the phone (their flows' QR codes).</summary>
    sealed class ConsolesStep : Step
    {
        public ConsolesStep(IWizardHost h) : base(h) { }

        public override string Key => WizardSteps.Consoles;
        public override string Name => T("wizard.consoles.name");
        public override string Hint => T("wizard.hint.phone");
        public override string IconName => "sports_esports";
        public override string PhoneAnchor => running?.Id ?? PluginRegistry.Games().FirstOrDefault()?.Id ?? "";
        public override string Title() => T("wizard.consoles.title");
        public override string Text() => T("wizard.consoles.text");
        public override bool Done() => PluginRegistry.Games().Any(g => g.Status().Ready);
        public override string Summary() => string.Join(", ", PluginRegistry.Games().Where(g => g.Status().Ready).Select(g => g.Name));

        RowPool rows;
        IPlugin running;

        protected override void Build()
        {
            rows = new RowPool(Body, Math.Max(1, PluginRegistry.Games().Count), 40, 4.Dp(), 6.Dp());
            AddFlowPanel(8.Dp());
        }

        public override void Enter(bool forward) { running = null; FlowPanel().Clear(); FlowPanel().Hide(); ShowRows(); }

        public override IFocusItem Focus() => rows.First;

        void ShowRows()
        {
            bool had = H.Page.Host.Focused is IFocusItem f && rows.Has(f);
            rows.Clear();
            RowCard focusRow = null;
            foreach (var p in PluginRegistry.Games())
            {
                var st = p.Status();
                var p0 = p;
                var r = rows.Take(p.Name, st.Short ?? st.Text, "sports_esports",
                    st.Ready ? "✓" : running == p ? T("wizard.consoles.running") : T("wizard.consoles.set_up"), st.Ready ? H.Green : Colors.Text, () => Start(p0));
                if (r == null) continue;
                r.Chevron = !st.Ready;
                if (running == p) focusRow = r;
            }
            H.Changed(this);
            if (had || running != null) H.Focus(focusRow ?? rows.First);
        }

        void Start(IPlugin p)
        {
            var f = p.Setup();
            if (f == null) return;
            running = p;
            FlowPanel().Show();
            ShowRows();
            RunFlow(f, ok => { running = null; ShowRows(); });
        }
    }

    /// <summary>Profile (owner 2026-12-04): the library's accounts on this TV, whether Navi asks who watches, more on the phone.</summary>
    sealed class ProfilesStep : Step
    {
        public ProfilesStep(IWizardHost h) : base(h) { }

        public override string Key => WizardSteps.Profiles;
        public override string Name => T("wizard.profiles.name");
        public override string Hint => T("wizard.profiles.hint");
        public override string IconName => "home_star";
        public override string PhoneAnchor => WebSetup.AnchorProfiles;
        public override string Title() => T("wizard.profiles.title");
        public override string Text() => T("wizard.profiles.text");

        /// <summary>Done once seen (nothing to fill in: the accounts come from the library, the rest is optional).</summary>
        bool visited;
        int count;
        readonly List<MarkRow> list = new List<MarkRow>();
        RowCard ask;

        public override bool Done() => visited;
        public override string Summary() => count == 1 ? T("wizard.profiles.summary_one") : T("wizard.profiles.summary", count);

        protected override void Build()
        {
            var cap = WizText.Caption(T("wizard.profiles.caption"));
            Body.Add(cap, 0, (x, y, w) => { cap.Position2D = new Position2D(x, y); return (int)Fonts.LineHeight(cap.PixelSize); });
            for (int i = 0; i < 6; i++) list.Add(Body.Mark(new MarkRow(H.Accent, H.Green), i == 0 ? 4.Dp() : 0));
            ask = Body.Row(new RowCard(38), 10.Dp());
            ask.Title = T("wizard.profiles.ask");
            ask.Subtitle = T("wizard.profiles.ask_hint");
            ask.OnCycle = _ => Toggle();
            ask.Ok = Toggle;
            AddFlowPanel(16.Dp());
        }

        void Toggle()
        {
            Cfg.ProfilesAsk = !Cfg.ProfilesAsk;
            AskTrail();
        }

        void AskTrail() => ask.Trail = Cfg.ProfilesAsk ? T("wizard.yes") : T("wizard.no");

        public override IFocusItem Focus() => ask;

        public override void Enter(bool forward)
        {
            visited = true;
            AskTrail();
            foreach (var m in list) m.Hide();
            var lib = PluginRegistry.RealMedia();
            Background(async () => lib == null ? new List<string>() : (await lib.Accounts().ConfigureAwait(false)).Select(Profiles.DisplayName).ToList(), names =>
            {
                names = names ?? new List<string>();
                count = names.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    var m = list[i];
                    if (names.Count == 0 && i == 0) { m.Mark = MarkRow.Open; m.Text = T("wizard.profiles.none"); m.Show(); }
                    else if (i < names.Count) { m.Mark = MarkRow.Done; m.Text = names[i]; m.Show(); }
                    else m.Hide();
                }
                H.Changed(this);
            });
            RunFlow(PhoneFlow(WebSetup.AnchorProfiles, T("wizard.profiles.phone_title"), T("wizard.profiles.phone_hint"), () => false));
        }
    }
}
