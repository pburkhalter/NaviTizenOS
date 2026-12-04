using System;
using System.Threading;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Navigation;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// A page that renders a <see cref="SetupFlow"/> in a <see cref="SetupPanel"/> (Android's ui/subpages/SetupScreen.kt):
    /// a plugin's setup (route `setup:&lt;plugin&gt;`: login, pairing), or the phone setup page with its QR code (routes
    /// `phone` and `phone:&lt;anchor&gt;`, <see cref="WebSetup.Flow"/>; the page itself is served by Navi's background
    /// service, https://&lt;TV&gt;:8770/setup). Leaving the page closes the PIN it may have shown (a phone that came in keeps
    /// its 30-minute session; Android 69c942f: no PIN valid behind the person's back), the next showing makes a new one.
    /// The flow starts whenever the page shows; „Nochmals“ (the refresh icon) starts it again.
    /// </summary>
    sealed class SetupScreen : SubpageScreen
    {
        readonly string key;
        readonly Func<SetupFlow> flow;
        readonly SubHeader header;
        readonly SetupPanel panel;
        readonly PillButton again;
        readonly PageLayout root = new PageLayout();
        /// <summary>Counts the showings of every setup page: a PIN is closed only when none showed since its page was left.</summary>
        static int shows;

        /// <summary>Below the header (a panel with a QR code is tall; centring it pushed it into the header).</summary>
        static int Top => 150.Dp();

        public SetupScreen(IPageHost host, string key, string title, string subtitle, string icon, Func<SetupFlow> flow) : base(host)
        {
            this.key = key;
            this.flow = flow;
            header = new SubHeader(title, subtitle, icon, () => Host.Back());
            header.Position2D = new Position2D(Grid.Edge.Dp(), SubHeader.Top.Dp());
            root.Add(header);
            // Android's act.fairy.wake(): she comes back while the flow shows something new.
            panel = new SetupPanel(this, onActivity: () => App.Live?.Wake()) { Resized = Place };
            root.Add(panel);
            again = new PillButton(T("common.again"), Icons.Res("refresh"), 52, 17f) { FairyAnchorX = 1f, FairyAnchorY = 0f, FairyScale = 0.5f };
            again.Ok = Start;
            root.Add(again);
            panel.FallbackFocus = () => again;
            Place();
        }

        public SetupScreen(IPageHost host, IPlugin plugin)
            : this(host, Routes.Flow(plugin.Id), T("setup.plugin_title", plugin.Name), plugin.Description ?? "", "link", plugin.Setup) { }

        /// <summary>The phone setup page (route `phone`, or `phone:&lt;anchor&gt;` scrolled to a plugin or a section).</summary>
        public static SetupScreen Phone(IPageHost host, string key, string anchor) => anchor == WebSetup.AnchorSearch
            // Suche's dictation (H1): the code to the page's search field, Suche takes the words.
            ? new SetupScreen(host, key, T("phone.search.title"), T("phone.search.subtitle"), "link", () => WebSetup.SearchFlow(ServiceNotice))
            // A problem's note (H2, s4): the code to the page's note field, the problem sheet takes the words.
            : anchor == WebSetup.AnchorNote
            ? new SetupScreen(host, key, T("phone.note.title"), T("phone.note.subtitle"), "link", () => WebSetup.NoteFlow(ServiceNotice))
            : new SetupScreen(host, key, T("phone.title"), T("phone.subtitle"), "link", () => WebSetup.Flow(anchor, ServiceNotice));

        public override string Key => key;
        public override View Root => root;
        /// <summary>The phone page for one service (`phone:&lt;anchor&gt;`): one per request, not kept.</summary>
        public override bool OneShot => key.StartsWith("phone:", StringComparison.Ordinal);

        public override IFocusItem DefaultFocus() => panel.ChoiceFocus() ?? again;

        public override void OnShow()
        {
            Showing();
            Start();
        }

        /// <summary>Left: the flow stops, and the phone page's PIN stops working (off the UI thread: the secrets file).</summary>
        public override void OnHide()
        {
            panel.Cancel();
            Left();
        }

        /// <summary>A setup page (this one or a design's own) shows: a PIN closed for an earlier one that left stays open.</summary>
        internal static void Showing() => Interlocked.Increment(ref shows);

        /// <summary>
        /// A setup page (this one or a design's own) was left: the phone page's PIN stops working unless another setup page
        /// showed meanwhile (off the UI thread: the secrets file).
        /// </summary>
        internal static void Left()
        {
            int at = Volatile.Read(ref shows);
            Bg.Io.StartNew(() =>
            {
                // Another setup page showed meanwhile: its flow may be showing the same PIN.
                if (Volatile.Read(ref shows) != at) return;
                try { if (ApiStore.SetupPin() != null) ApiStore.CloseSetup(); }
                catch (Exception e) { Diag.Note("setup: the PIN not closed: " + e.Message); }
            });
        }

        protected override void OnWidth() => Place();

        void Start()
        {
            var f = flow();
            if (f == null) return;
            panel.Run(f, ok => RequestFocus(again));
        }

        /// <summary>The panel under the header on the page's width, „Nochmals“ 16 dp below it.</summary>
        void Place()
        {
            panel.SetWidth(Width);
            panel.Position2D = new Position2D(0, Top);
            panel.GlassMoved();
            again.Place((Width - again.NaturalWidth) / 2, Top + panel.PanelHeight + 16.Dp());
            Moved();
        }

        /// <summary>
        /// Tizen: the phone page lives in Navi's background service; while it does not answer (not started, or its port
        /// failed) the TV says so instead of what is still open. Null when it listens.
        /// </summary>
        internal static string ServiceNotice()
        {
            try
            {
                if (!Tizen.Applications.ApplicationManager.IsRunning(TvApps.ServiceId)) return T("phone.service_off");
                var dir = Tizen.Applications.Application.Current.DirectoryInfo.Data;
                var s = Json.Parse(FileSync.Read(System.IO.Path.Combine(dir, UiProtocol.ServiceStateFile)) ?? "{}");
                return s.Str("api").StartsWith("listening", StringComparison.Ordinal) ? null : T("phone.service_off");
            }
            catch { return T("phone.service_off"); }
        }
    }
}
