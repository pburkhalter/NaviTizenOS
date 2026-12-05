using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's Gäste (Android's FocusGuestSheet, 1f2ae65; mockup musik_gaeste): a centred panel over the dimmed page — the
    /// title, the Wi-Fi as a QR code on a white card with its name under it, the three steps beside it on calm numbered
    /// discs, a hairline, then what plays with its cover, title and the speaker's line, ⏯ and the volume as one pill
    /// („40 %“, Up/Down step it). Without the Wi-Fi's data the steps take the width, the line says what is missing and
    /// „WLAN auf dem Handy einrichten ›“ opens the phone page's Gäste-WLAN; without playback a „Schliessen“ ends the row.
    /// The data and actions are Klar's sheet's (Für dich's active output or the first speaker with a track,
    /// <see cref="GuestQr"/>'s card); built ahead with Für dich, an opening only binds.
    /// </summary>
    sealed class FocusGuestSheet : CentredSheet
    {
        /// <summary>musik_gaeste: 1400 × 662 in the middle, 60 in; the code 300, the steps beside it; 70 lower without the code.</summary>
        const float Width = 1400f, Height = 662f, Pad = 60f, Qr = 300f, Low = 70f;

        readonly IPageHost act;
        readonly Action<ActiveOutput, bool> step;
        readonly RoundImage qr;
        readonly BaselineText ssidText, missing, playTitle, playLine;
        readonly BaselineText[] steps = new BaselineText[3], numbers = new BaselineText[3];
        readonly ImageView[] discs = new ImageView[3];
        readonly View hairline;
        readonly MediaCard thumb;
        readonly FButton setup, level, close;
        readonly FRound toggle;
        ActiveOutput output;
        string qrText, qrFile, qrFor;
        bool withCode = true;
        float rowCy;

        public FocusGuestSheet(Theme th, IPageHost act, Action<ActiveOutput, bool> step, Action onClose) : base(th)
        {
            this.act = act;
            this.step = step;
            Place(th.Px(Width), th.Px(Height));
            float x = th.Px(Pad);
            Box.Text(th.Px(38f), th.Ink, 700, x, th.Px(70f), th.Px(Width - 2 * Pad), text: T("music.guests.title"));
            float qy = th.Px(122f);
            qr = Box.Put(new RoundImage(), x, qy, th.Px(Qr), th.Px(Qr));
            qr.Shape((int)th.Px(Qr), (int)th.Px(Qr), th.Px(14f), 0xFFFFFFFFu, 0xFFFFFFFFu);
            // The code carries the Wi-Fi's password: never in /scene's export.
            Scene.Secret(qr);
            ssidText = Box.Text(th.Px(20f), th.Muted, 400, x + th.Px(Qr / 2), qy + th.Px(Qr + 35f), th.Px(Qr + 80f), align: HorizontalAlignment.Center);
            missing = Box.Text(th.Px(22f), th.Muted, 400, x, 0, 1);
            setup = Own(new FButton(th, T("music.guests.setup") + "  ›", centred: true), 0, 0, th.Px(200f), th.Px(56f));
            setup.Ok = () =>
            {
                From = null;
                onClose();
                act.Open(Routes.PhoneAt(WebSetup.AnchorGuests));
            };
            for (int i = 0; i < 3; i++)
            {
                discs[i] = Box.Put(Basics.NinePatch(Basics.Fill(th.Px(18f))), 0, 0, th.Px(36f), th.Px(36f));
                Basics.Tint(discs[i], th.Calm);
                numbers[i] = Box.Text(th.Px(19f), th.Muted, 500, 0, 0, th.Px(36f), text: (i + 1).ToString(), align: HorizontalAlignment.Center);
                steps[i] = Box.Text(th.Px(26f), th.Ink, 500, 0, 0, 1, maxLines: 2);
            }
            steps[1].Set(T("focus.guests.spotify"));
            steps[2].Set(T("focus.guests.output"));
            hairline = Box.Put(Basics.Box(1, 1), 0, 0, 1, 1);
            hairline.BackgroundColor = Colors.C(th.Calm);
            thumb = Box.Item(new MediaCard(th, MediaCard.Picture) { CanFocus = false, Radius = th.Px(8f) }, 0, 0, th.Px(64f), th.Px(64f));
            playTitle = Box.Text(th.Px(26f), th.Ink, 600, 0, 0, 1);
            playLine = Box.Text(th.Px(23f), th.Muted, 400, 0, 0, 1);
            toggle = Own(new FRound(th, "pause", T("music.play_pause")), 0, 0, th.Px(54f), th.Px(54f));
            level = Own(new FButton(th, "", "volume_up"), 0, 0, th.Px(148f), th.Px(54f));
            level.Keys = k => k == "Up" && Step(true) || k == "Down" && Step(false);
            close = Own(new FButton(th, T("action.close"), centred: true), 0, 0, th.Px(160f), th.Px(52f));
            Box.Resize(close, close.WantedWidth(th.Px(52f)));
            toggle.Ok = () =>
            {
                if (output is ActiveOutput.ServiceOutput s) MusicRepo.Control(s.Now.Service, MusicControl.Toggle);
                else if (output is ActiveOutput.HomeOutput h) HomeRepo.SpeakerControl(h.Speaker.Id, MusicControl.Toggle, act.Toast);
            };
            close.Ok = onClose;
            Lay(withCode: true);
        }

        bool Step(bool up)
        {
            if (output != null) step(output, up);
            return true;
        }

        /// <summary>The panel with the code, or without it (the line about the missing Wi-Fi and its button, 70 lower).</summary>
        void Lay(bool withCode)
        {
            this.withCode = withCode;
            float low = withCode ? 0f : Th.Px(Low);
            Place(Th.Px(Width), Th.Px(Height) + low);
            float x = Th.Px(Pad), right = W - Th.Px(Pad);
            if (withCode) { qr.Show(); ssidText.Show(); missing.Hide(); setup.Hide(); }
            else
            {
                qr.Hide();
                ssidText.Hide();
                float by = Th.Px(440f), h = Th.Px(56f), w = setup.WantedWidth(h);
                Box.Resize(setup, w);
                Box.Move(setup, right - w, by);
                missing.Place(x, by + h / 2 + Th.Px(8f), Math.Max(1f, right - w - x - Th.Px(24f)));
                missing.Show();
                setup.Show();
            }
            float sx = withCode ? x + Th.Px(Qr + 60f) : x, sw = right - sx - Th.Px(54f);
            for (int i = 0; i < 3; i++)
            {
                float y = Th.Px(196f + i * 76f);
                Basics.Frame(discs[i], sx, y - Th.Px(26f), Th.Px(36f), Th.Px(36f));
                numbers[i].Place(sx + Th.Px(18f), y - Th.Px(8f) + Th.Px(19f) * 0.36f, Th.Px(36f));
                steps[i].Place(sx + Th.Px(54f), y, sw);
            }
            steps[0].Set(T(withCode ? "focus.guests.scan" : "focus.guests.wifi"));
            // The playing row (108 high), a hairline 8 above it.
            float top = low + Th.Px(500f);
            rowCy = top + Th.Px(54f);
            Basics.Frame(hairline, x, top - Th.Px(8f), right - x, Th.Px(2f));
            Box.Move(thumb, x + Th.Px(16f), rowCy - Th.Px(32f));
            float tx = x + Th.Px(100f), tw = right - x - Th.Px(390f);
            playTitle.Place(tx, rowCy - Th.Px(3f), tw);
            playLine.Place(tx, rowCy + Th.Px(27f), tw);
            float d = Th.Px(54f);
            Box.Move(level, right - Th.Px(165f), rowCy - d / 2);
            Box.Move(toggle, right - Th.Px(238f), rowCy - d / 2);
            float ch = Th.Px(52f);
            Box.Move(close, right - close.WantedWidth(ch), rowCy - ch / 2);
        }

        /// <summary>Opens it for the Wi-Fi [ssid] with [password] (""): the code when its text fits one, else the line about it.</summary>
        public void Open(string ssid, string password)
        {
            From = null;
            var text = GuestWifi.QrText(ssid, password);
            bool fits = GuestQr.Fits(text);
            Lay(fits);
            ssidText.Set(ssid ?? "");
            missing.Set(fits ? "" : T(string.IsNullOrEmpty(ssid) ? "music.guests.no_wifi" : "music.guests.too_long"));
            if (!fits) { qrText = null; return; }
            if (text != qrText || qrFile == null) { qrText = text; qr.Set(null); }
            if (qrFor == text && qrFile != null) qr.Set(qrFile); else Make(text);
        }

        /// <summary>Makes the code's picture for the Wi-Fi stored now ahead of an opening (Für dich shows). UI thread.</summary>
        public void Prepare()
        {
            var cfg = PluginRegistry.Config;
            var text = GuestWifi.QrText(cfg?.GuestSsid, PluginRegistry.SecretStore?.Get(GuestWifi.Secret));
            if (!GuestQr.Fits(text) || text == qrFor) return;
            Make(text);
        }

        void Make(string text)
        {
            int px = (int)Th.Px(Qr);
            Bg.Io.StartNew(() =>
            {
                string file = null;
                try { file = GuestQr.File(text, px); } catch (Exception e) { Diag.Note("guests qr: " + e.GetType().Name); }
                Ui.Post(() =>
                {
                    if (!HasBody() || file == null) return;
                    qrFor = text;
                    qrFile = file;
                    if (qrText == text) qr.Set(file);
                });
            });
        }

        public override IFocusItem First() => setup.Visibility ? setup : toggle.Visibility ? toggle : (IFocusItem)close;

        /// <summary>What plays now ([o]: its track on [device], its volume [volume]; null: nothing).</summary>
        public void Bind(ActiveOutput o, string device, int? volume)
        {
            output = o;
            string song = null, artist = null, image = null;
            bool playing = false;
            if (o is ActiveOutput.ServiceOutput s) { song = s.Now.Np.Title; artist = s.Now.Np.Artist; image = s.Now.Np.ImageUrl; playing = s.Now.Np.Playing; }
            else if (o is ActiveOutput.HomeOutput h) { song = h.State.Media?.Title; artist = h.State.Media?.Artist; image = h.State.Media?.Image; playing = h.State.Media?.Playing == true; }
            bool on = o != null;
            bool lostFocus = !on && (toggle.Focused || level.Focused);
            playTitle.Set(song ?? T("music.guests.nothing"));
            var parts = new List<string>();
            if (on && !string.IsNullOrWhiteSpace(artist)) parts.Add(artist);
            if (on && !string.IsNullOrWhiteSpace(device)) parts.Add(device);
            playLine.Set(string.Join(" · ", parts));
            if (on) { thumb.Show(); toggle.Show(); level.Show(); } else { thumb.Hide(); toggle.Hide(); level.Hide(); }
            if (on || withCode == false) close.Hide(); else close.Show();
            level.Label = volume != null ? T("format.percent", volume.Value) : "–";
            level.Name = T("music.volume") + " " + level.Label;
            toggle.Icon = playing ? "pause" : "play_fill";
            if (on && thumb.Payload as string != image)
            {
                thumb.Payload = image;
                int size = (int)Th.Px(64f);
                thumb.LoadPicture(image, size, size, f => thumb.Image = f);
            }
            if (lostFocus) Basics.FocusShown(First());
        }
    }
}
