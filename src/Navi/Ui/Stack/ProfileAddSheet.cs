using System;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Stack
{
    /// <summary>
    /// „Profil hinzufügen“ (owner 2026-12-05, Android's ui/stack/ProfileAddSheet.kt, 46dd7b4; docs/design.md → Profile): a
    /// centred sheet over the dimmed picker with the two ways side by side — left „Hier am Fernseher“: the library's code,
    /// large, and where to approve it (<see cref="ProfileAdd"/>: Jellyfin's Quick Connect, approved with the account that is
    /// to come); right „Am Handy“: the QR code to the phone page's Profile section (account and password; the link carries
    /// the page's PIN like the wizard's codes, so the card is made on a worker and dotted out of /scene). The first account
    /// added closes it and [onAdded] gets its id (the picker focuses it); Back closes it and ends the flow. Built ahead by
    /// the picker and kept: <see cref="Start"/> only binds and starts the flow. A design gives its type and buttons
    /// (<see cref="Look"/>).
    /// </summary>
    sealed class ProfileAddSheet : CentredSheet
    {
        /// <summary>
        /// A design's sizes (px; [TitleY] in design px from the panel's top) and its buttons: [Button] makes one for a label
        /// ([primary]: the one that acts) and answers it with its width at [ButtonH].
        /// </summary>
        public sealed class Look
        {
            public float Title, Head, Body, Caption, Code, TitleY, ButtonH;
            public Func<string, bool, (FocusItem item, float width)> Button;
        }

        const float Width = 1240f, Pad = 56f, Qr = 240f;

        readonly Look look;
        readonly Action<string> onAdded;
        readonly BaselineText code, hint, waiting;
        readonly RoundImage qr;
        readonly FocusItem renew, close;
        readonly float hintBase, hintHigh, colW;
        ProfileAdd flow;

        public ProfileAddSheet(Theme th, Look look, Action onClose, Action<string> onAdded) : base(th)
        {
            this.look = look;
            this.onAdded = onAdded;
            float colGap = th.Px(80f), inner = th.Px(Width - 2 * Pad), qrSize = th.Px(Qr);
            colW = (inner - colGap) / 2;
            Place(th.Px(Width), th.Px(look.TitleY + 160f + Qr + 40f + Pad) + look.ButtonH);
            float x0 = th.Px(Pad), x1 = x0 + colW + colGap;
            Box.Text(look.Title, th.Ink, 700, x0, th.Px(look.TitleY), inner, text: T("profiles.add.title"));
            // One line, cut with an ellipsis like Android's (German is longer than the sheet at Klar's body size: a second line
            // sat on the columns' headings).
            Box.Text(look.Body, th.Muted, 400, x0, th.Px(look.TitleY + 48f), inner, text: T("profiles.add.text"));
            float colTop = th.Px(look.TitleY + 120f);
            var divider = Box.Put(Basics.Box(1, 1), x0 + colW + colGap / 2, colTop - th.Px(30f), Math.Max(1f, th.Px(1f)), th.Px(70f) + qrSize);
            divider.BackgroundColor = Colors.C(th.Divider);

            Box.Text(look.Head, th.Ink, 700, x0, colTop, colW, text: T("profiles.add.tv"));
            float codeBase = colTop + th.Px(40f) + look.Code;
            code = Box.Text(look.Code, th.Ink, 700, x0, codeBase, colW);
            // The code is the login's: never in /scene's export.
            Scene.Secret(code);
            hintBase = codeBase + th.Px(56f);
            hintHigh = colTop + th.Px(40f) + look.Body;
            hint = Box.Text(look.Body, th.Muted, 400, x0, hintBase, colW, maxLines: 4);

            Box.Text(look.Head, th.Ink, 700, x1, colTop, colW, text: T("profiles.add.phone"));
            qr = Box.Put(new RoundImage(), x1, colTop + th.Px(40f), qrSize, qrSize);
            qr.Shape((int)qrSize, (int)qrSize, th.Px(14f), 0xFFFFFFFFu, 0xFFFFFFFFu);
            // The link carries the phone page's PIN.
            Scene.Secret(qr);
            float sx = x1 + qrSize + th.Px(32f);
            Box.Text(look.Body, th.Muted, 400, sx, colTop + th.Px(40f) + look.Body, x1 + colW - sx, maxLines: 6, text: T("profiles.add.phone_hint"));

            float by = H - th.Px(Pad) - look.ButtonH, right = W - th.Px(Pad);
            // „Warte auf die Bestätigung …“ on the buttons' line, at the left.
            waiting = Box.Text(look.Caption, th.Muted, 400, x0, by + look.ButtonH / 2 + look.Caption * .36f, colW);
            var (c, cw) = look.Button(T("action.close"), false);
            close = Own(c, right - cw, by, cw, look.ButtonH);
            var (r, rw) = look.Button(T("profiles.add.renew"), true);
            renew = Own(r, right - cw - th.Px(20f) - rw, by, rw, look.ButtonH);
            close.Ok = onClose;
            renew.Ok = () => flow?.Renew();
            Show(renew, false);
        }

        /// <summary>Built ahead, once on its page: the buttons' rims made now, hidden (the focus lands on one at the opening).</summary>
        public void PrepareLooks()
        {
            close.PrepareLook();
            renew.PrepareLook();
        }

        /// <summary>Binds the sheet afresh and starts the flow on [lib] (the picker opens it right after). UI thread.</summary>
        public void Start(IMediaLibrary lib)
        {
            flow?.Cancel();
            Bind(ProfileAdd.State.Requesting, null, T("profiles.add.requesting"));
            qr.Set(null);
            if (lib == null) return;
            ProfileAdd f = null;
            f = new ProfileAdd(lib, new Listener(this, () => f), a => Ui.Post(() => Ui.Safe("profile add", a)), ApiStore.SetupSaves);
            flow = f;
            Task.Run(async () =>
            {
                try { await f.Run().ConfigureAwait(false); }
                catch (Exception e) { Diag.Note("profile add: " + PluginRegistry.Scrub(e.GetBaseException().Message)); }
            });
            int px = (int)Th.Px(Qr);
            Task.Run(() =>
            {
                string file = null;
                try { file = QrCards.File("profiles", ApiStore.SetupUrl(WebSetup.AnchorProfiles), px); }
                catch (Exception e) { Diag.Note("profile add qr: " + e.GetType().Name); }
                Ui.Post(() => { if (flow == f && file != null && HasBody()) qr.Set(file); });
            });
        }

        /// <summary>The sheet closed (Back, „Schliessen“, an account added): the flow ends at its next look.</summary>
        public void Stop()
        {
            flow?.Cancel();
            flow = null;
        }

        sealed class Listener : ProfileAdd.IListener
        {
            readonly ProfileAddSheet s;
            readonly Func<ProfileAdd> mine;
            public Listener(ProfileAddSheet s, Func<ProfileAdd> mine) { this.s = s; this.mine = mine; }

            public void State(ProfileAdd.State state, string code, string text)
            {
                if (s.flow == mine() && s.HasBody()) s.Bind(state, code, text);
            }

            public void Added(string accountId)
            {
                if (s.flow != mine() || !s.HasBody()) return;
                s.Stop();
                s.onAdded(accountId);
            }
        }

        void Bind(ProfileAdd.State st, string c, string text)
        {
            code.Set(c ?? "");
            hint.Set(text ?? "");
            hint.Place(Th.Px(Pad), c != null ? hintBase : hintHigh, colW);
            waiting.Set(st == ProfileAdd.State.Waiting ? T("profiles.add.waiting") : "");
            bool again = st == ProfileAdd.State.Expired || st == ProfileAdd.State.Failed;
            bool had = renew.Focused;
            Show(renew, again);
            if (had && !again) Basics.FocusHost?.RequestFocus(close);
            if (again && close.Focused) Basics.FocusHost?.RequestFocus(renew);
        }

        static void Show(FocusItem v, bool on)
        {
            if (on) v.Show(); else v.Hide();
            v.CanFocus = on;
        }

        public override IFocusItem First() => renew.Visibility ? renew : close;
    }
}
