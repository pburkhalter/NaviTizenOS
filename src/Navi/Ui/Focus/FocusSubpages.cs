using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's subpages (Android's ui/focus/FocusSubpages.kt; docs/designs/fokus/handy.png, koppeln.png): the phone page and
    /// a plugin's setup as text at the left and the flow's panel (PIN, QR code, choices) at the right; a pairing request as
    /// a quiet dialog. The flows and their logic are the shared ones (<see cref="Subpages"/>, <see cref="SetupPanel"/>,
    /// <see cref="PairDecision"/>); the wizard stays the shared screen in Fokus's tokens. Null: no Fokus page for [key]
    /// (the wizard, a destination's page, an unknown key).
    /// </summary>
    static class FocusSubpages
    {
        public static Screen Create(IPageHost host, Theme th, string key)
        {
            switch (Routes.Parse(key))
            {
                case Routes.Route.PairRequest r:
                    return new FocusPairScreen(host, th, r.Id);
                case Routes.Route.Phone r:
                    return r.Anchor == WebSetup.AnchorSearch
                        ? new FocusSetupScreen(host, th, key, T("phone.search.title"), T("phone.search.subtitle"),
                            () => WebSetup.SearchFlow(SetupScreen.ServiceNotice))
                        : new FocusSetupScreen(host, th, key, T("phone.title"), T("phone.subtitle"),
                            () => WebSetup.Flow(r.Anchor, SetupScreen.ServiceNotice));
                case Routes.Route.Setup r:
                    var p = PluginRegistry.Get(r.PluginId);
                    return p == null ? null : new FocusSetupScreen(host, th, Routes.Flow(p.Id), T("setup.plugin_title", p.Name), p.Description ?? "", p.Setup);
                case Routes.Route.Page _:
                    return key == Routes.Phone
                        ? new FocusSetupScreen(host, th, key, T("phone.title"), T("phone.subtitle"), () => WebSetup.Flow("", SetupScreen.ServiceNotice))
                        : null;
            }
            return null;
        }
    }

    /// <summary>
    /// A <see cref="SetupFlow"/> in Fokus (handy.png): the title big and what it is at the left with „Nochmals“, the flow's
    /// panel (its PIN, QR code and address, a code, choices) in the right half on the page's colour field. Under Fokus's
    /// header (the path names it and leads back). Leaving it closes the PIN it showed, like the shared setup page.
    /// </summary>
    sealed class FocusSetupScreen : SubpageScreen
    {
        const float PanelX = 860f, PanelW = 1000f, PanelTop = 170f;
        readonly string key, title;
        readonly Func<SetupFlow> flow;
        readonly Theme th;
        readonly PageLayout root = new PageLayout();
        readonly FixedLayer layer = new FixedLayer();
        readonly SetupPanel panel;
        readonly FButton again;

        public FocusSetupScreen(IPageHost host, Theme th, string key, string title, string subtitle, Func<SetupFlow> flow) : base(host)
        {
            this.th = th;
            this.key = key;
            this.title = title;
            this.flow = flow;
            root.Add(layer);
            float m = th.Margin;
            layer.Text(th.Px(60f), th.Ink, 700, m, th.Px(236f), th.Px(760f), maxLines: 2, text: title);
            layer.Text(th.Px(24f), th.Muted, 400, m, th.Px(300f), th.Px(700f), maxLines: 4, text: subtitle);
            again = new FButton(th, T("common.again"), "refresh");
            float h = th.Px(56f);
            layer.Item(again, m, th.Px(440f), again.WantedWidth(h), h);
            again.Ok = Start;
            // Android's act.fairy.wake(): she comes back while the flow shows something new.
            panel = new SetupPanel(this, onActivity: () => App.Live?.Wake());
            panel.Ink(th.Ink, th.Muted);
            panel.SetWidth((int)th.Px(PanelW));
            panel.Position2D = new Position2D((int)th.Px(PanelX), (int)th.Px(PanelTop));
            panel.Resized = () => { panel.GlassMoved(); Moved(); };
            panel.FallbackFocus = () => again;
            root.Add(panel);
        }

        public override string Key => key;
        public override View Root => root;
        /// <summary>The phone page for one service (`phone:&lt;anchor&gt;`): one per request, not kept.</summary>
        public override bool OneShot => key.StartsWith("phone:", StringComparison.Ordinal);
        /// <summary>Under Fokus's header: its path names the page and leads back.</summary>
        public override bool Fullscreen => false;
        /// <summary>The page's colour field (Fokus's subpages follow the mode; the panel takes the design's ink).</summary>
        public override string Art => null;

        public override IReadOnlyList<Crumb> Crumbs() => new[] { new Crumb(title, () => { }) };

        public override IFocusItem DefaultFocus() => panel.ChoiceFocus() ?? again;

        public override void OnShow()
        {
            SetupScreen.Showing();
            Start();
        }

        /// <summary>Left: the flow stops; the PIN it showed stops working (a new one when it shows again).</summary>
        public override void OnHide()
        {
            panel.Cancel();
            SetupScreen.Left();
        }

        void Start()
        {
            var f = flow();
            if (f == null) return;
            panel.Run(f, ok => RequestFocus(again));
        }
    }

    /// <summary>
    /// A pairing request in Fokus (koppeln.png): a quiet dialog in the middle — the link sign, who asks, the code it shows,
    /// Zulassen / Ablehnen, the hint. The logic is the shared <see cref="PairDecision"/>: read and answered on a worker,
    /// Back or Ablehnen deny.
    /// </summary>
    sealed class FocusPairScreen : SubpageScreen, IPairPage
    {
        const float DialogW = 780f, DialogH = 520f, DialogTop = 250f, CodePx = 56f;
        readonly string id;
        readonly Theme th;
        readonly PageLayout root = new PageLayout();
        readonly FixedLayer layer = new FixedLayer();
        readonly BaselineText request;
        readonly SpacedLabel code;
        readonly FButton allow, deny;
        readonly PairDecision decision;
        readonly float ix, top, buttonsY;

        public FocusPairScreen(IPageHost host, Theme th, string id) : base(host)
        {
            this.th = th;
            this.id = id;
            root.Add(layer);
            float w = th.Px(DialogW), h = th.Px(DialogH);
            float x = (th.CanvasW * th.Scale - w) / 2;
            top = th.Px(DialogTop);
            var surface = Basics.NinePatch(Basics.Fill(th.Px(18f)));
            // The sheet's colour, unless the focused button's fill is the same (the light mode's white): then the calm fill,
            // so „Zulassen“ stands out when focused.
            Basics.Tint(surface, th.FocusSolid == th.SheetTop ? th.Calm : th.SheetTop);
            layer.Put(surface, x, top, w, h);
            ix = x + th.Px(54f);
            var sign = Basics.Placed(new ImageView(Ui.Res(Ui.Icon("link"))));
            Basics.Tint(sign, th.Ink);
            layer.Put(sign, ix, top + th.Px(48f), th.Px(44f), th.Px(44f));
            float tw = w - th.Px(108f);
            layer.Text(th.Px(40f), th.Ink, 700, ix, top + th.Px(150f), tw, text: T("pair.title"));
            request = layer.Text(th.Px(23f), th.Muted, 400, ix, top + th.Px(196f), tw, maxLines: 2, text: T("phone.loading"));
            code = new SpacedLabel(0.18f, Fonts.Bold) { Color = th.Ink };
            code.Position2D = new Position2D((int)ix, (int)Fonts.Top(top + th.Px(300f), th.Px(CodePx)));
            layer.Add(code);
            Scene.Secret(code);
            allow = new FButton(th, T("pair.allow"));
            deny = new FButton(th, T("pair.deny"));
            buttonsY = top + th.Px(350f);
            float bh = th.Px(56f);
            layer.Item(allow, ix, buttonsY, allow.WantedWidth(bh), bh);
            layer.Item(deny, ix + allow.WantedWidth(bh) + th.Px(16f), buttonsY, deny.WantedWidth(bh), bh);
            layer.Text(th.Px(19f), th.Muted, 400, ix, top + th.Px(456f), tw, maxLines: 2, text: T("pair.hint"));
            decision = new PairDecision(host, this, id) { Shown = SetRequest };
            allow.Ok = () => decision.Decide(true);
            deny.Ok = () => decision.Decide(false);
            decision.Load();
        }

        public override string Key => Routes.Pair(id);
        public override View Root => root;
        public override bool OneShot => true;
        /// <summary>Under Fokus's header (koppeln.png: the path is Home alone).</summary>
        public override bool Fullscreen => false;
        public override string Art => null;
        public bool Busy => decision.Current != null;

        public override IReadOnlyList<Crumb> Crumbs() => new Crumb[0];

        public override IFocusItem DefaultFocus() => allow.Visibility ? allow : deny;

        public override bool OnBack() => decision.Back();

        /// <summary>Shows [r] (UI thread); null: nothing to decide (only „Ablehnen“, which leaves).</summary>
        void SetRequest(ApiStore.PairRequest r)
        {
            request.Set(r == null ? T("pair.expired") : T("pair.request", r.Name, r.Remote));
            code.Set(r?.Code ?? "", th.Px(CodePx) / Ui.Density);
            float bh = th.Px(56f);
            if (r == null)
            {
                allow.Hide();
                layer.Move(deny, ix, buttonsY);
            }
            else
            {
                allow.Show();
                layer.Move(deny, ix + allow.WantedWidth(bh) + th.Px(16f), buttonsY);
            }
            Moved();
            if (Host.Focused == null || !allow.Visibility) RequestFocus(DefaultFocus());
        }
    }
}
