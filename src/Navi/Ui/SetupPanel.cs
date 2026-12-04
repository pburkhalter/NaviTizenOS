using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Net;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// Renders a <see cref="SetupFlow"/> (Android's ui/SetupPanel.kt): status line, big code, hint, choice buttons and a
    /// QR code. Used by the per-plugin setup page and the phone page (<see cref="SetupScreen"/>) and by the setup wizard.
    /// The flow runs on a worker thread; <see cref="Cancel"/> ends its waits. Laid out like Android's vertical
    /// LinearLayout on the page's width (<see cref="SetWidth"/>); its height follows the content, and
    /// <see cref="Resized"/> tells the page, which places what comes below.
    ///
    /// [compact] (the wizard: its step text and buttons share the screen with the panel): a QR code stands beside the code
    /// instead of below it, the code a size smaller next to it, so the panel fits between the step's text and its buttons.
    ///
    /// Tizen: the code's letter spacing (NUI API 5 has none) is one label per character; the QR code is a PNG card in the
    /// cache folder made on the flow's thread (Android's QrView geometry, rounded by a mask). The TV has no text entry here
    /// (no flow asks for one: addresses and tokens are typed on the phone page), so <see cref="ISetupUi.Ask"/> answers
    /// "cancelled".
    /// </summary>
    sealed class SetupPanel : View
    {
        const float CodeSp = 64f;
        /// <summary>The code beside a QR code ([compact]): about as tall as the QR code with its caption and URL.</summary>
        const float CodeBesideQrSp = 46f;
        /// <summary>A <see cref="PillButton"/>'s glow pad (GlassCard's default) in dp: the choices' visible pills start on the page edge.</summary>
        const int GlowPadDp = 18;
        const int QrDp = 132;

        readonly Screen page;
        readonly bool compact;
        /// <summary>Room at each side of the choices (px; −1: the page grid's edge); the wizard's panel is narrower than a page.</summary>
        readonly int choiceInset;
        /// <summary>Its texts smaller (the wizard's panel shares the screen with the step's words); 1 = the setup pages' size.</summary>
        readonly float textScale;
        readonly Action onActivity;
        readonly TextLabel status, hint, qrUrl, qrCaption;
        // Their texts as the flow gave them: the labels show them broken into lines (Labels.PlaceWrapped).
        string statusText = "", hintText = "", urlText = "", captionText = "";
        readonly SpacedLabel code;
        readonly ImageView qr;
        readonly WrapRow choices;
        int width = Ui.W;
        bool codeOn, qrOn, qrPicture, choicesOn;

        volatile int session;
        TaskCompletionSource<int> choice;

        /// <summary>The panel's height changed: the page places it and what follows again.</summary>
        public Action Resized;
        /// <summary>Where the focus goes when it was on a choice that closed (the wizard's next step, the page's „Nochmals“).</summary>
        public Func<IFocusItem> FallbackFocus;

        public SetupPanel(Screen page, bool compact = false, Action onActivity = null, int choiceInset = -1, float textScale = 1f)
        {
            this.page = page;
            this.compact = compact;
            this.choiceInset = choiceInset;
            this.textScale = textScale;
            this.onActivity = onActivity ?? (() => { });
            Ui.TopLeftPlaced(this);
            status = Text(22f * textScale, Fonts.Medium, Colors.Text, centered: true);
            hint = Text(15f * textScale, Fonts.Regular, Colors.TextDim, centered: true);
            qrCaption = Text(15f * textScale, Fonts.Regular, Colors.TextDim, centered: false);
            qrUrl = Text(15f * textScale, Fonts.Medium, Colors.Text, centered: false);
            code = new SpacedLabel(0.14f, Fonts.Bold);
            Add(code);
            qr = new ImageView();
            Ui.TopLeftPlaced(qr);
            qr.Size2D = new Size2D(QrDp.Dp(), QrDp.Dp());
            Add(qr);
            // The PIN, a setup code, the link with the PIN and its QR code never leave the TV through /scene.
            Scene.Secret(code);
            Scene.Secret(qrUrl);
            Scene.Secret(qr);
            choices = new WrapRow((-14).Dp(), (-14).Dp());
            Add(choices);
            Clear();
        }

        TextLabel Text(float sp, Fonts.Face face, uint color, bool centered)
        {
            var t = Labels.Label("", sp, face, color);
            t.MultiLine = true;
            if (centered) t.HorizontalAlignment = HorizontalAlignment.Center;
            Add(t);
            return t;
        }

        /// <summary>
        /// The texts in a design's [text] and [dim] colours (Fokus's subpages: its ink, which is dark in its light mode); the
        /// subpages' white by default.
        /// </summary>
        public void Ink(uint text, uint dim)
        {
            status.TextColor = Colors.C(text);
            qrUrl.TextColor = Colors.C(text);
            hint.TextColor = Colors.C(dim);
            qrCaption.TextColor = Colors.C(dim);
            code.Color = text;
        }

        /// <summary>The panel is as wide as the page (Android: match_parent).</summary>
        public void SetWidth(int w)
        {
            if (w == width) return;
            width = w;
            Arrange();
        }

        /// <summary>The panel's height as laid out (Android: wrap_content).</summary>
        public int PanelHeight => (int)SizeHeight;

        /// <summary>First focusable element of an open choice, if any.</summary>
        public IFocusItem ChoiceFocus() => choicesOn && choices.Pills.Count > 0 ? choices.Pills[0] : null;

        /// <summary>The page moved the panel: the choices' glass samples the background at their new place.</summary>
        public void GlassMoved() => Glass.Moved(choices);

        /// <summary>A flow runs (from <see cref="Run"/> until it ends or is cancelled).</summary>
        public bool Running { get; private set; }

        public void Cancel()
        {
            session++;
            Running = false;
            choice?.TrySetResult(-1);
        }

        public void Clear()
        {
            statusText = hintText = "";
            SetCode(null);
            CloseChoices();
            ShowQr(false, null);
            Arrange();
        }

        /// <summary>The big code (null or "": none).</summary>
        void SetCode(string c)
        {
            codeOn = !string.IsNullOrEmpty(c);
            code.Set(codeOn ? c : "", (qrOn && compact ? CodeBesideQrSp : CodeSp) * textScale);
        }

        /// <summary>Shows or hides the QR code with its caption and URL ([compact]: the code beside it a size smaller).</summary>
        void ShowQr(bool on, string file)
        {
            qrOn = on;
            // A URL too long for a QR code: its caption and the URL alone.
            qrPicture = on && file != null;
            if (qrPicture) { Ui.SetPicture(qr, file, QrDp.Dp(), QrDp.Dp(), "mask_square"); qr.Show(); }
            else qr.Hide();
            if (on) { qrCaption.Show(); qrUrl.Show(); } else { qrCaption.Hide(); qrUrl.Hide(); }
            code.Set(code.Value, (on && compact ? CodeBesideQrSp : CodeSp) * textScale);
        }

        void CloseChoices()
        {
            choicesOn = false;
            choice = null;
            if (choices.Pills.Count == 0) return;
            // The focus was on a choice: it goes where the page wants it (Android finds the next focusable view).
            var f = page.Host.Focused;
            if (f != null && choices.Pills.Contains(f as PillButton)) { var to = FallbackFocus?.Invoke(); if (to != null) page.Host.RequestFocus(page, to); }
            choices.Clear();
        }

        // ---- layout (Android's vertical LinearLayout, centre_horizontal) -----------------------------------------------

        const int Regular = 400, Medium = 500;

        /// <summary>
        /// [t] with [text] at ([x], [y]), [w] wide and [lines] at most (Android's maxLines; the hint has none: a setup
        /// error is read whole); returns its height, one line when empty (an empty TextView keeps its line).
        /// </summary>
        static int Put(TextLabel t, string text, int weight, int x, int y, int w, int lines = int.MaxValue) =>
            Labels.PlaceWrapped(t, text, weight, x, y, w, lines, centered: t.HorizontalAlignment == HorizontalAlignment.Center);

        /// <summary>A wrap_content width with a max width (Android: the single-line width, else the max).</summary>
        static int WrapW(TextLabel t, string text, int weight, int max)
        {
            float widest = 0f;
            foreach (var line in text.Split('\n')) widest = Math.Max(widest, Basics.Measure(line, t.PixelSize, weight));
            return text.Length == 0 ? 0 : Math.Min((int)Math.Ceiling(widest), max);
        }

        void Arrange()
        {
            int y = Put(status, statusText, Medium, 0, 0, width, 2);
            if (compact)
            {
                if (codeOn || qrOn) y = PlaceQrRowBeside(y + 6.Dp());
                else code.Hide();
                y += 10.Dp();
                y += Put(hint, hintText, Regular, 80.Dp(), y, width - 160.Dp());
                y = PlaceChoices(y);
            }
            else
            {
                if (codeOn)
                {
                    y += 6.Dp();
                    code.Show();
                    code.Position2D = new Position2D((width - code.TextWidth) / 2, y);
                    y += code.LineHeight;
                }
                else code.Hide();
                y += 8.Dp();
                y += Put(hint, hintText, Regular, 80.Dp(), y, width - 160.Dp());
                y = PlaceChoices(y);
                if (qrOn) y = PlaceQrRowBelow(y + 12.Dp());
            }
            int old = (int)SizeHeight;
            Size2D = new Size2D(width, y);
            if (y != old) Resized?.Invoke();
        }

        int PlaceChoices(int y)
        {
            if (!choicesOn) { choices.Hide(); return y; }
            choices.Show();
            int side = choiceInset >= 0 ? choiceInset : (Grid.Edge - GlowPadDp).Dp();
            choices.Layout(width - 2 * side);
            choices.Position2D = new Position2D(side, y + 14.Dp());
            return y + 14.Dp() + choices.LinesHeight;
        }

        /// <summary>The phone page and the setup pages: the QR code, beside it the caption and the URL in a 340 dp column.</summary>
        int PlaceQrRowBelow(int y)
        {
            int q = qrPicture ? QrDp.Dp() : 0, gap = qrPicture ? 20.Dp() : 0, col = 340.Dp();
            int capW = Math.Max(1, WrapW(qrCaption, captionText, Regular, col)), urlW = Math.Max(1, WrapW(qrUrl, urlText, Medium, col));
            // Measured where they go (the heights centre the column on the QR code), then placed.
            int capH = Put(qrCaption, captionText, Regular, 0, y, capW, 4), urlH = Put(qrUrl, urlText, Medium, 0, y, urlW, 3);
            int textH = capH + 6.Dp() + urlH;
            int rowH = Math.Max(q, textH), x0 = (width - (q + gap + col)) / 2;
            qr.Position2D = new Position2D(x0, y + (rowH - q) / 2);
            int ty = y + (rowH - textH) / 2, tx = x0 + q + gap;
            qrCaption.Position2D = new Position2D(tx, ty);
            qrUrl.Position2D = new Position2D(tx, ty + capH + 6.Dp());
            return y + rowH;
        }

        /// <summary>The wizard: one row, the QR code (while a flow links one) and beside it the code, the caption and the URL.</summary>
        int PlaceQrRowBeside(int y)
        {
            int q = qrPicture ? QrDp.Dp() : 0, left = qrOn ? 24.Dp() : 0;
            // A narrow panel (the wizard's) keeps the column beside the QR code inside it.
            int max = Math.Max(80.Dp(), Math.Min(440.Dp(), width - q - left));
            int capW = qrOn ? WrapW(qrCaption, captionText, Regular, max) : 0, urlW = qrOn ? WrapW(qrUrl, urlText, Medium, max) : 0;
            int textW = Math.Max(codeOn ? code.TextWidth : 0, Math.Max(capW, urlW));
            int capH = qrOn ? Put(qrCaption, captionText, Regular, 0, y, Math.Max(1, capW), 4) : 0;
            int urlH = qrOn ? Put(qrUrl, urlText, Medium, 0, y, Math.Max(1, urlW), 3) : 0;
            int textH = (codeOn ? code.LineHeight : 0) + (qrOn ? 4.Dp() + capH + 6.Dp() + urlH : 0);
            int rowH = Math.Max(q, textH), x0 = (width - (q + left + textW)) / 2, tx = x0 + q + left;
            int ty = y + (rowH - textH) / 2;
            if (qrPicture) qr.Position2D = new Position2D(x0, y + (rowH - q) / 2);
            if (codeOn)
            {
                code.Show();
                // Beside a QR code the code starts on the column's edge; alone it is centred (the row wraps it).
                code.Position2D = new Position2D(qrOn ? tx : (width - code.TextWidth) / 2, ty);
                ty += code.LineHeight;
            }
            else code.Hide();
            if (qrOn)
            {
                ty += 4.Dp();
                qrCaption.Position2D = new Position2D(tx, ty);
                qrUrl.Position2D = new Position2D(tx, ty + capH + 6.Dp());
            }
            return y + rowH;
        }

        // ---- running a flow ---------------------------------------------------------------------------------------------

        /// <summary>Runs [flow]; [done] is called on the UI thread afterwards (ok = no exception), unless it was cancelled.</summary>
        public void Run(SetupFlow flow, Action<bool> done = null)
        {
            Cancel();
            int my = ++session;
            Running = true;
            Clear();
            statusText = "…";
            Arrange();
            var ui = new PanelUi(this, my);
            Task.Run(async () =>
            {
                bool ok = true;
                try { await flow(ui).ConfigureAwait(false); }
                catch (Exception e)
                {
                    ok = false;
                    // The person reads what went wrong in their words (Errors); the technical message goes to /diag.
                    Diag.Note("setup failed: " + e.GetType().Name + ": " + PluginRegistry.Scrub(e.GetBaseException().Message));
                    ui.Show(T("common.error"), null, Errors.Text(e));
                }
                Ui.Post(() =>
                {
                    if (my != session) return;
                    Running = false;
                    done?.Invoke(ok);
                });
            });
        }

        /// <summary>What a flow of session [my] sees; anything from a cancelled session leaves the panel alone.</summary>
        sealed class PanelUi : ISetupUi
        {
            readonly SetupPanel p;
            readonly int my;

            public PanelUi(SetupPanel p, int my) { this.p = p; this.my = my; }

            public bool Cancelled => my != p.session;

            public void Show(string status, string code = null, string hint = "") => Ui.Post(() =>
            {
                if (Cancelled) return;
                p.statusText = status ?? "";
                p.SetCode(code);
                p.hintText = hint ?? "";
                // ISetupUi.Link's contract: the QR code stays until the next Show or Link (a flow links it again after
                // the status when it still applies).
                p.ShowQr(false, null);
                p.onActivity();
                p.Arrange();
            });

            public void Link(string url, string caption = "")
            {
                string file = null;
                try { file = QrFile(url); } catch (Exception e) { Diag.Note("setup qr: " + e.Message); }
                Ui.Post(() =>
                {
                    if (Cancelled) return;
                    p.urlText = url ?? "";
                    p.captionText = caption ?? "";
                    p.ShowQr(true, file);
                    p.onActivity();
                    p.Arrange();
                });
            }

            public Task<string> Ask(string prompt, bool numeric)
            {
                Diag.Note("setup: a flow asked for text (" + prompt + "); the TV has no text entry here");
                return Task.FromResult<string>(null);
            }

            public async Task<int> Choose(string prompt, IReadOnlyList<string> options)
            {
                var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                Ui.Post(() =>
                {
                    // Cancelled meanwhile: the next session's panel is not touched; the flow stops waiting.
                    if (Cancelled) { tcs.TrySetResult(-1); return; }
                    p.choice = tcs;
                    p.statusText = prompt ?? "";
                    p.SetCode(null);
                    p.choices.Clear();
                    for (int i = 0; i < options.Count; i++)
                    {
                        int k = i;
                        var b = new PillButton(options[i], null, Math.Max(34, (int)(48 * p.textScale)), 16f * Math.Max(p.textScale, 0.8f))
                            { MinWidthDp = 120, FairyAnchorX = 1f, FairyAnchorY = 0f, FairyScale = 0.42f };
                        b.Ok = () => tcs.TrySetResult(k);
                        p.choices.AddPill(b);
                    }
                    p.choicesOn = true;
                    p.Arrange();
                    var first = p.ChoiceFocus();
                    if (first != null) p.page.Host.RequestFocus(p.page, first);
                });
                var done = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromMinutes(10))).ConfigureAwait(false);
                int answer = done == tcs.Task ? tcs.Task.Result : -1;
                Ui.Post(() =>
                {
                    if (Cancelled) return;
                    p.CloseChoices();
                    p.Arrange();
                });
                return Cancelled ? -1 : answer;
            }
        }

        /// <summary>
        /// The QR card of [url] (Android's QrView: white, 132 dp) as a PNG in the cache folder, named by its content (DALi
        /// caches pictures by path); older ones go. Flow thread.
        /// </summary>
        static string QrFile(string url)
        {
            var q = QrCode.Encode(url);
            int px = QrDp.Dp();
            var dir = Tizen.Applications.Application.Current.DirectoryInfo.Cache;
            var name = "qr_" + Tls.Sha256Hex(Encoding.UTF8.GetBytes("rgba|" + px + "|" + url)).Substring(0, 16) + ".png";
            var f = System.IO.Path.Combine(dir, name);
            if (!File.Exists(f))
            {
                foreach (var old in Directory.GetFiles(dir, "qr_*.png")) { try { File.Delete(old); } catch { } }
                FileSync.WriteBytes(f, q.Card(px));
            }
            return f; // not for the developer server's /file: it carries the phone page's PIN
        }

        /// <summary>
        /// Children in lines that fit the width, each line centred; [gapX] between two in a line and [gapY] between lines
        /// (negative: the pills' glow pads overlap). For a setup flow's choices, whose number and labels are not known ahead.
        /// </summary>
        sealed class WrapRow : View
        {
            readonly int gapX, gapY;
            public readonly List<PillButton> Pills = new List<PillButton>();
            public int LinesHeight { get; private set; }

            public WrapRow(int gapX, int gapY)
            {
                this.gapX = gapX;
                this.gapY = gapY;
                Ui.TopLeftPlaced(this);
            }

            public void AddPill(PillButton b)
            {
                Pills.Add(b);
                Add(b);
            }

            public void Clear()
            {
                foreach (var b in Pills) { Remove(b); Ui.DisposeTree(b); }
                Pills.Clear();
                LinesHeight = 0;
            }

            /// <summary>Lines of at most [maxW], each centred in it.</summary>
            public void Layout(int maxW)
            {
                var lines = new List<List<PillButton>>();
                int lineW = 0;
                foreach (var b in Pills)
                {
                    int w = b.NaturalWidth;
                    if (lines.Count == 0 || lineW + gapX + w > maxW) { lines.Add(new List<PillButton> { b }); lineW = w; }
                    else { lines[lines.Count - 1].Add(b); lineW += gapX + w; }
                }
                int y = 0;
                for (int n = 0; n < lines.Count; n++)
                {
                    int w = -gapX, h = 0;
                    foreach (var b in lines[n]) { w += gapX + b.NaturalWidth; h = Math.Max(h, b.MeasureHeight(0)); }
                    int x = (maxW - w) / 2;
                    foreach (var b in lines[n])
                    {
                        b.Place(x, y + (h - b.MeasureHeight(0)) / 2);
                        x += b.NaturalWidth + gapX;
                    }
                    y += h + (n + 1 < lines.Count ? gapY : 0);
                }
                LinesHeight = y;
                Size2D = new Size2D(maxW, y);
            }
        }
    }

    /// <summary>
    /// A single-line text with Android's letter spacing ([spacing] em after every character, half of it before the first
    /// and after the last, like Minikin): one label per character, rebuilt only when the text or the size changes.
    /// </summary>
    sealed class SpacedLabel : View
    {
        readonly float spacing;
        readonly Fonts.Face face;
        readonly List<TextLabel> chars = new List<TextLabel>();
        float sp;

        public string Value { get; private set; } = "";
        /// <summary>The characters' colour (white by default; a design's ink on a light page).</summary>
        public uint Color
        {
            get => color;
            set { if (value == color) return; color = value; foreach (var c in chars) c.TextColor = Colors.C(value); }
        }
        uint color = Colors.Text;
        /// <summary>The text's width with its spacing, and its line height.</summary>
        public int TextWidth { get; private set; }
        public int LineHeight { get; private set; }

        public SpacedLabel(float spacing, Fonts.Face face)
        {
            this.spacing = spacing;
            this.face = face;
            Ui.TopLeftPlaced(this);
        }

        public void Set(string text, float sizeSp)
        {
            text = text ?? "";
            if (text == Value && sizeSp == sp && (chars.Count > 0 || text.Length == 0)) return;
            Value = text;
            sp = sizeSp;
            foreach (var c in chars) { Remove(c); c.Dispose(); }
            chars.Clear();
            float px = sizeSp.Sp(), extra = spacing * px, x = extra / 2f;
            foreach (var ch in text)
            {
                var l = Labels.Label(ch.ToString(), sizeSp, face, color);
                l.Ellipsis = false;
                l.Position2D = new Position2D((int)Math.Round(x), 0);
                Add(l);
                chars.Add(l);
                x += Ui.NaturalWidth(l) + extra;
            }
            TextWidth = (int)Math.Round(x - extra / 2f);
            LineHeight = (int)Fonts.LineHeight(px);
            Size2D = new Size2D(TextWidth, LineHeight);
        }
    }
}
