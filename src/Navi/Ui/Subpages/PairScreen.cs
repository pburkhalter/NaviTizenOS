using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using Navi.Core.Navigation;
using Navi.Core.Api;

namespace Navi
{
    /// <summary>
    /// A page that shows a pairing request (Klar's <see cref="PairScreen"/>, a design's own): while it shows one waiting
    /// for the owner's answer, a newer request does not replace it (App.CheckPairing).
    /// </summary>
    interface IPairPage
    {
        bool Busy { get; }
    }

    /// <summary>
    /// The logic of a pairing request's page, the same in every design (Android's PairScreen and FocusPairScreen): the
    /// request is read from the shared secrets on a worker thread, answered there, and the page then leaves (the next open
    /// request gets its own page). The page draws what <see cref="Shown"/> hands it (null: nothing to decide).
    /// </summary>
    sealed class PairDecision
    {
        readonly IPageHost host;
        readonly Screen page;
        readonly string id;
        bool deciding;

        /// <summary>The request on the page; null while it loads, after an answer, or when it expired.</summary>
        public ApiStore.PairRequest Current { get; private set; }

        /// <summary>The request to show (UI thread); null: it expired or could not be stored.</summary>
        public Action<ApiStore.PairRequest> Shown;

        public PairDecision(IPageHost host, Screen page, string id)
        {
            this.host = host;
            this.page = page;
            this.id = id;
        }

        /// <summary>Reads request [id] on a worker thread and hands it to <see cref="Shown"/>.</summary>
        public void Load() => Task.Run(() =>
        {
            ApiStore.PairRequest r = null;
            try { r = ApiStore.PendingPairs().FirstOrDefault(x => x.Id == id); }
            catch (Exception e) { Diag.Note("pair: " + e.Message); }
            Ui.Post(() => { if (!deciding) Set(r); });
        });

        void Set(ApiStore.PairRequest r)
        {
            Current = r;
            Shown?.Invoke(r);
        }

        /// <summary>Back refuses the request (Android: deny, then back); while it decides, Back only leaves.</summary>
        public bool Back()
        {
            if (Current != null && !deciding) Decide(false);
            else host.Back();
            return true;
        }

        public void Decide(bool yes)
        {
            if (deciding) return;
            var r = Current;
            if (r == null) { host.Back(); return; }
            deciding = true;
            Task.Run(() =>
            {
                bool done = false;
                try { done = ApiStore.Decide(r.Id, yes); }
                catch (Exception e) { Diag.Note("pair: " + e.Message); }
                Diag.Note("pair: " + r.Name + (yes ? " allowed" : " denied") + (done ? "" : " (no longer open)"));
                List<ApiStore.PairRequest> next = null;
                try { next = ApiStore.PendingPairs().Where(x => x.Id != r.Id).ToList(); } catch { }
                Ui.Post(() =>
                {
                    // Left meanwhile (Back while the worker decided: a OneShot page is disposed, another page shows): no
                    // second navigation from here, only its line.
                    // The fairy says „paired“ only once the approval is stored (Android's rule); a request that expired meanwhile
                    // or an answer that could not be written is no pairing (pair.failed).
                    if (!page.Root.HasBody() || host.Current != page) { if (yes) host.Say(done ? T("pair.done", r.Name) : T("pair.failed"), 4); return; }
                    Current = null;
                    if (yes && !done)
                    {
                        // Too late (the service dropped it after two minutes) or not stored. The page says so; Back or Ablehnen leave.
                        host.Say(T("pair.failed"), 4);
                        deciding = false;
                        Set(null);
                        return;
                    }
                    if (yes) host.Say(T("pair.done", r.Name), 4);
                    // The next request has its own page (this one leaves for good); none: back where this was opened.
                    if (next != null && next.Count > 0) host.Open(Routes.Pair(next[0].Id));
                    else host.Back();
                });
            });
        }
    }

    /// <summary>
    /// "„Home Assistant“ (192.168.0.5) möchte Navi steuern." (Android's ui/subpages/PairScreen.kt): shown when an API client
    /// asks to pair. The code also appears on the client, so the owner can check it is the right one; Zulassen hands the
    /// client its own token, Ablehnen and Back refuse. One page per request (route `pair:&lt;id&gt;`), left for good once
    /// answered.
    ///
    /// Tizen: the request lives in secrets.json (the background service wrote it and hands the token to the waiting
    /// client); it is read and answered on a worker thread (<see cref="PairDecision"/>). A request that expired meanwhile
    /// says so; the next open request gets its own page.
    /// </summary>
    sealed class PairScreen : SubpageScreen, IPairPage
    {
        readonly string id;
        readonly SubHeader header;
        readonly TextLabel text, hint;
        /// <summary>The request's text as it reads (the label shows it broken into lines, Labels.PlaceWrapped).</summary>
        string request = T("phone.loading");
        readonly SpacedLabel code;
        readonly PillButton allow, deny;
        readonly PageLayout root = new PageLayout();
        readonly PairDecision decision;

        /// <summary>A request is shown and waits for the owner's answer.</summary>
        public bool Busy => decision.Current != null;

        /// <summary>The page for pairing request [id] (read from the shared secrets on a worker thread).</summary>
        public PairScreen(IPageHost host, string id) : base(host)
        {
            this.id = id;
            header = new SubHeader(T("pair.title"), T("pair.subtitle"), "link", () => Host.Back());
            header.Position2D = new Position2D(Grid.Edge.Dp(), SubHeader.Top.Dp());
            root.Add(header);
            text = Labels.Label(request, 20f, Fonts.Medium);
            text.MultiLine = true;
            text.HorizontalAlignment = HorizontalAlignment.Center;
            root.Add(text);
            code = new SpacedLabel(0.2f, Fonts.Bold);
            root.Add(code);
            Scene.Secret(code);
            hint = Labels.Label(T("pair.hint"), 15f, Fonts.Regular, Colors.TextDim);
            hint.MultiLine = true;
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            root.Add(hint);
            allow = new PillButton(T("pair.allow"), Icons.Res("check"), 52, 17f) { MinWidthDp = 180 };
            deny = new PillButton(T("pair.deny"), Icons.Res("remove"), 52, 17f) { MinWidthDp = 180 };
            // The fairy rests at the focused button's top right corner (as on the wizard and setup pages), not a button's
            // height above it, where the code and the hint are.
            foreach (var b in new[] { allow, deny }) { b.FairyAnchorX = 1f; b.FairyAnchorY = 0f; b.FairyScale = 0.5f; root.Add(b); }
            decision = new PairDecision(host, this, id) { Shown = SetRequest };
            allow.Ok = () => decision.Decide(true);
            deny.Ok = () => decision.Decide(false);
            Layout();
            decision.Load();
        }

        public override string Key => Routes.Pair(id);
        public override View Root => root;
        public override bool OneShot => true;

        public override IFocusItem DefaultFocus() => allow.Visibility ? allow : deny;

        /// <summary>Shows [r] (UI thread); null shows that there is nothing to decide.</summary>
        void SetRequest(ApiStore.PairRequest r)
        {
            request = r == null ? T("pair.expired") : T("pair.request", r.Name, r.Remote);
            code.Set(r?.Code ?? "", 64f);
            if (r == null) allow.Hide(); else allow.Show();
            Layout();
            if (Host.Focused == null || !allow.Visibility) RequestFocus(DefaultFocus());
        }

        /// <summary>Back refuses the request (Android: deny, then back).</summary>
        public override bool OnBack() => decision.Back();

        protected override void OnWidth() => Layout();

        /// <summary>
        /// Android's column, centred on the page and 40 dp lower: the request, the code (10 dp below), the hint (8 dp,
        /// 120 dp from the sides), the buttons (22 dp; Ablehnen 16 dp to the left, the pills' glow pads overlap).
        /// </summary>
        void Layout()
        {
            int textH = Labels.PlaceWrapped(text, request, 500, 0, 0, Width, 3, centered: true);
            int hintW = Width - 240.Dp(), hintH = Labels.PlaceWrapped(hint, T("pair.hint"), 400, 120.Dp(), 0, hintW, 3, centered: true);
            int codeH = code.Value.Length > 0 ? code.LineHeight : (int)Fonts.LineHeight(64f.Sp());
            int rowH = allow.MeasureHeight(0);
            int h = textH + 10.Dp() + codeH + 8.Dp() + hintH + 22.Dp() + rowH;
            int y = (Ui.H - h) / 2 + 40.Dp();
            text.PositionY = y;
            y += textH + 10.Dp();
            code.Position2D = new Position2D((Width - code.TextWidth) / 2, y);
            y += codeH + 8.Dp();
            hint.PositionY = y;
            y += hintH + 22.Dp();
            int aw = allow.Visibility ? allow.NaturalWidth : 0;
            int rowW = aw + deny.NaturalWidth - (allow.Visibility ? 16.Dp() : 0);
            int x = (Width - rowW) / 2;
            allow.Place(x, y);
            deny.Place(x + aw - (allow.Visibility ? 16.Dp() : 0), y);
            Moved();
        }
    }
}
