using System;
using System.IO;
using System.Text;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Net;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// „Gäste“ (owner 2026-11-29, draft D; Android's GuestSheet, a8030a7, 4b82ec3, 96f3733): joining Spotify on the home's
    /// speakers from a guest's own phone, with what plays now underneath. The Wi-Fi as a QR code with its name
    /// (<see cref="GuestWifi"/>: config `guests.ssid`, the password the secret `guests.wifi`, shown only inside the code),
    /// the three steps, and the current playback with ⏯ and − 35 % +. Without the Wi-Fi's data step 1 names the home's
    /// Wi-Fi, a line says what is missing and „WLAN auf dem Handy einrichten ›“ opens the phone page's Gäste-WLAN.
    ///
    /// Tizen: the parts of both variants are made once (built ahead with Für dich) and an opening shows one of them; the QR
    /// code is a PNG in the cache folder made on a worker (<see cref="Prepare"/>, named `qr_…` so the developer server's
    /// /file never serves it, and dotted out of /scene).
    /// </summary>
    sealed class GuestSheet : CentredSheet
    {
        const float Width = 1240f, Pad = 56f, Qr = 308f;
        /// <summary>The QR encoder's limit (version 6, level M, byte mode: 106 bytes).</summary>
        const int QrMaxBytes = 106;
        /// <summary>Per process: the QR file's name says nothing about the password it carries.</summary>
        static readonly string Salt = Guid.NewGuid().ToString("N");

        readonly IPageHost act;
        readonly Action<ActiveOutput, bool> step;
        readonly ChoicePill close;
        readonly RoundImage qr;
        readonly BaselineText ssidText, missing, title, detail, value;
        readonly TextButton setup, toggle;
        readonly RoundGlyph minus, plus;
        readonly MediaCard thumb;
        readonly BaselineText[] numbers = new BaselineText[3], heads = new BaselineText[3], subs = new BaselineText[3];
        readonly View divider;
        readonly ImageView volumePill;
        readonly float toggleW;
        ActiveOutput output;
        /// <summary>The QR text shown now and the file made for it (null: not yet).</summary>
        string qrText, qrFile, qrFor;
        bool withCode;
        float trackY;

        public GuestSheet(Theme th, IPageHost act, Action<ActiveOutput, bool> step, Action onClose) : base(th)
        {
            this.act = act;
            this.step = step;
            Place(th.Px(Width), th.Px(740f));
            float x = th.Px(Pad), right = W - th.Px(Pad);
            Box.Text(th.DisplaySmall, th.Ink, 700, x, th.Px(97f), right - x - th.Px(88f), text: T("music.guests.title"));
            close = Own(new ChoicePill(th, "×", th.Primary, th.Calm, th.Section), right - th.Px(64f), th.Px(45f), th.Px(64f), th.Px(64f));
            close.Name = T("action.close");
            close.Ok = onClose;

            float qy = th.Px(162f), sx = x + th.Px(370f);
            qr = Box.Put(new RoundImage(), x, qy, th.Px(Qr), th.Px(Qr));
            qr.Shape((int)th.Px(Qr), (int)th.Px(Qr), th.Px(16f), 0xFFFFFFFFu, 0xFFFFFFFFu);
            // The code carries the Wi-Fi's password: never in /scene's export.
            Scene.Secret(qr);
            ssidText = Box.Text(th.Body, th.Ink, 600, x + th.Px(Qr / 2), qy + th.Px(Qr + 44f), th.Px(Qr + 28f), maxLines: 2, align: HorizontalAlignment.Center);
            missing = Box.Text(th.Body, th.Muted, 400, x, qy + th.Px(44f), th.Px(315f), maxLines: 2);
            setup = Own(new TextButton(th, T("music.guests.setup") + "  ›", primary: true), x, th.Px(470f), th.Px(160f), th.ButtonHeight);
            Box.Resize(setup, setup.WidthFor());
            setup.Ok = () =>
            {
                From = null;
                onClose();
                act.Open(Routes.PhoneAt(WebSetup.AnchorGuests));
            };
            var steps = new[] { T("music.guests.step1"), T("music.guests.step2"), T("music.guests.step3") };
            for (int i = 0; i < 3; i++)
            {
                float y = qy + th.Px(38f + i * 113f);
                numbers[i] = Box.Text(th.Body, th.Muted, 400, sx, y, th.Px(32f), text: (i + 1) + ".");
                heads[i] = Box.Text(th.BodyLarge, th.Ink, 700, sx + th.Px(44f), y, right - sx - th.Px(44f), text: steps[i]);
                subs[i] = Box.Text(th.Caption, th.Muted, 400, sx + th.Px(44f), y + th.Px(38f), right - sx - th.Px(44f), maxLines: 2);
            }
            subs[1].Set(T("music.guests.step2_sub"));
            subs[2].Set(T("music.guests.step3_sub"));

            divider = Box.Put(Basics.Box(1, 1), 0, 0, 1, 1);
            divider.BackgroundColor = Colors.C(th.Divider);
            thumb = Box.Item(new MediaCard(th, MediaCard.Picture) { CanFocus = false, Radius = th.Px(14f) }, x, 0, th.Px(86f), th.Px(86f));
            toggle = Own(new TextButton(th, T("music.pause"), primary: true, lineIcon: "pause"), 0, 0, th.Px(160f), th.ButtonHeight);
            toggleW = Math.Max(toggle.WidthFor(T("music.play")), toggle.WidthFor(T("music.pause")));
            Box.Resize(toggle, toggleW);
            volumePill = Box.Put(Basics.NinePatch(Basics.Fill(th.ButtonHeight / 2)), 0, 0, 1, 1);
            Basics.Tint(volumePill, th.Calm);
            minus = Own(new RoundGlyph(th, "minus", T("music.volume_down")), 0, 0, th.ButtonHeight, th.ButtonHeight);
            plus = Own(new RoundGlyph(th, "plus", T("music.volume_up")), 0, 0, th.ButtonHeight, th.ButtonHeight);
            title = Box.Text(th.Body, th.Ink, 700, 0, 0, 1, maxLines: 2);
            detail = Box.Text(th.Caption, th.Muted, 400, 0, 0, 1);
            value = Box.Text(th.Caption, th.Ink, 700, 0, 0, 1, align: HorizontalAlignment.Center);
            toggle.Ok = () =>
            {
                if (output is ActiveOutput.ServiceOutput s) MusicRepo.Control(s.Now.Service, MusicControl.Toggle);
                else if (output is ActiveOutput.HomeOutput h) HomeRepo.SpeakerControl(h.Speaker.Id, MusicControl.Toggle, act.Toast);
            };
            minus.Ok = () => { if (output != null) step(output, false); };
            plus.Ok = () => { if (output != null) step(output, true); };
            Lay(withCode: true);
        }

        /// <summary>The panel for [withCode] (the QR code, or the line about the missing Wi-Fi and its button): the lower part placed.</summary>
        void Lay(bool withCode)
        {
            this.withCode = withCode;
            Place(Th.Px(Width), Th.Px(withCode ? 740f : 716f));
            float x = Th.Px(Pad), right = W - Th.Px(Pad), h = Th.ButtonHeight;
            trackY = H - Th.Px(89f);
            Basics.Frame(divider, x, trackY - Th.Px(83f), right - x, 1);
            float cover = Th.Px(86f);
            Box.Move(thumb, x, trackY - cover / 2);
            float groupW = Th.Px(230f), gap = Th.Px(20f);
            float textX = x + cover + gap;
            float textW = right - groupW - toggleW - textX - 2 * gap;
            title.Place(textX, trackY - Th.Px(8f), textW);
            detail.Place(textX, trackY + Th.Px(46f), textW);
            Basics.Frame(volumePill, right - groupW, trackY - h / 2, groupW, h);
            Box.Move(minus, right - groupW, trackY - h / 2);
            Box.Move(plus, right - h, trackY - h / 2);
            value.Place(right - groupW / 2, trackY + Th.Caption * 0.36f, groupW - 2 * h);
            Box.Move(toggle, right - groupW - gap - toggleW, trackY - h / 2);
            if (withCode) { qr.Show(); ssidText.Show(); missing.Hide(); setup.Hide(); }
            else { qr.Hide(); ssidText.Hide(); missing.Show(); setup.Show(); }
            subs[0].Set(T(withCode ? "music.guests.step1_sub" : "music.guests.step1_home"));
        }

        /// <summary>
        /// Opens it for the Wi-Fi [ssid] with [password] (""): the QR code when its text fits one, else the line about it.
        /// UI thread; the code's picture comes from a worker when it is not made yet.
        /// </summary>
        public void Open(string ssid, string password)
        {
            From = null;
            var text = GuestWifi.QrText(ssid, password);
            bool fits = text != null && Encoding.UTF8.GetByteCount(text) <= QrMaxBytes;
            Lay(fits);
            ssidText.Set(ssid ?? "");
            missing.Set(fits ? "" : T(string.IsNullOrEmpty(ssid) ? "music.guests.no_wifi" : "music.guests.too_long"));
            if (!fits) { qrText = null; return; }
            if (text != qrText || qrFile == null) { qrText = text; qr.Set(null); }
            if (qrFor == text && qrFile != null) qr.Set(qrFile); else Make(text);
        }

        /// <summary>Makes the QR code's picture for the Wi-Fi stored now ahead of an opening (Für dich shows). UI thread.</summary>
        public void Prepare()
        {
            var cfg = PluginRegistry.Config;
            var text = GuestWifi.QrText(cfg?.GuestSsid, PluginRegistry.SecretStore?.Get(GuestWifi.Secret));
            if (text == null || Encoding.UTF8.GetByteCount(text) > QrMaxBytes || text == qrFor) return;
            Make(text);
        }

        /// <summary>The QR card of [text] as a PNG in the cache folder (a worker), then shown when it is still the one asked for.</summary>
        void Make(string text)
        {
            int px = (int)Th.Px(Qr);
            Bg.Io.StartNew(() =>
            {
                string file = null;
                try { file = QrFile(text, px); } catch (Exception e) { Diag.Note("guests qr: " + e.GetType().Name); }
                Ui.Post(() =>
                {
                    if (!HasBody() || file == null) return;
                    qrFor = text;
                    qrFile = file;
                    if (qrText == text) qr.Set(file);
                });
            });
        }

        /// <summary>Worker: the card's file, named by a salted hash of its text (DALi caches pictures by path); older ones go.</summary>
        static string QrFile(string text, int px)
        {
            var dir = Tizen.Applications.Application.Current.DirectoryInfo.Cache;
            var name = "qr_wifi_" + Tls.Sha256Hex(Encoding.UTF8.GetBytes(Salt + "|" + px + "|" + text)).Substring(0, 16) + ".png";
            var f = System.IO.Path.Combine(dir, name);
            if (File.Exists(f)) return f;
            var card = QrCode.Encode(text).Card(px);
            foreach (var old in Directory.GetFiles(dir, "qr_wifi_*.png")) { try { File.Delete(old); } catch { } }
            FileSync.WriteBytes(f, card);
            return f;
        }

        public override IFocusItem First() => setup.Visibility ? setup : toggle.Visibility ? toggle : (IFocusItem)close;

        /// <summary>What plays now ([o]: its track on [device], its volume [level]; null: nothing).</summary>
        public void Bind(ActiveOutput o, string device, int? level)
        {
            output = o;
            string song = null, artist = null, image = null;
            bool playing = false;
            if (o is ActiveOutput.ServiceOutput s) { song = s.Now.Np.Title; artist = s.Now.Np.Artist; image = s.Now.Np.ImageUrl; playing = s.Now.Np.Playing; }
            else if (o is ActiveOutput.HomeOutput h) { song = h.State.Media?.Title; artist = h.State.Media?.Artist; image = h.State.Media?.Image; playing = h.State.Media?.Playing == true; }
            bool lostFocus = o == null && toggle.Focused || level == null && (minus.Focused || plus.Focused);
            var t = song ?? T("music.guests.nothing");
            title.Set(t);
            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrWhiteSpace(artist)) parts.Add(artist);
            if (!string.IsNullOrWhiteSpace(device)) parts.Add(device);
            detail.Set(string.Join(" · ", parts));
            bool twoLines = Basics.Measure(t, Th.Body, 700) > title.Width;
            float x = title.PositionX;
            title.Place(x, trackY - Th.Px(twoLines ? 19f : 8f), title.Width);
            detail.Place(x, trackY + Th.Px(twoLines ? 48f : 28f), detail.Width);
            if (o != null) { thumb.Show(); toggle.Show(); } else { thumb.Hide(); toggle.Hide(); }
            if (level != null) { minus.Show(); plus.Show(); volumePill.Show(); } else { minus.Hide(); plus.Hide(); volumePill.Hide(); }
            value.Set(level != null ? T("format.percent", level.Value) : "");
            toggle.Label = T(playing ? "music.pause" : "music.play");
            toggle.LineIcon = playing ? "pause" : "play";
            // The transport against the current set of controls.
            float right = W - Th.Px(Pad), edge = level != null ? right - Th.Px(230f) - Th.Px(20f) : right;
            Box.Move(toggle, edge - toggleW, trackY - Th.ButtonHeight / 2);
            if (thumb.Payload as string != image)
            {
                thumb.Payload = image;
                int size = (int)Th.Px(86f);
                thumb.LoadPicture(image, size, size, f => thumb.Image = f);
            }
            if (lostFocus) Basics.FocusShown(First());
        }
    }

    /// <summary>A round control with a line icon (the guests' volume − and +; Android's RoundGlyph unfilled): the light seam when focused.</summary>
    sealed class RoundGlyph : FocusItem
    {
        readonly ImageView icon;
        readonly int size;

        public RoundGlyph(Theme th, string kind, string desc) : base(th, seam: true)
        {
            Name = desc;
            FairyX = 0.5f; FairyY = 0f; FairyScale = 0.34f;
            size = (int)th.Px(22f);
            icon = AddOver(LineIcons.Picture(kind, size, th.Ink));
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            LineIcons.Centre(icon, size, BoxX + BoxW / 2, BoxY + BoxH / 2);
        }
    }
}
