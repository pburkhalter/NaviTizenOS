using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Player;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Playback
{
    /// <summary>
    /// Every view of the player (Android's player/PlayerOverlay.kt), made once per player screen (template "video" of the
    /// design repo). Hidden parts are hidden, so nothing is drawn over the video while the overlay is away; showing them
    /// changes only properties and the texts of this item. The video itself is the TV's video plane under the window's
    /// transparent background: nothing of it is a view.
    ///
    /// Z order: shutter (black over a frame that is not this stream's) → poster (backdrop until the first frame) →
    /// subtitles → chrome (shade, pause veil and badge, breadcrumb, title, progress, the menu's control bar) → spinner and
    /// its note → floaters (skip intro, next episode) → the menu's panels (<see cref="PlayerMenu.Attach"/>) → dialog
    /// (resume, error).
    ///
    /// Title and progress sit <see cref="ControlBar.Lift"/> above the design's place (06, 36, 37): the control bar takes
    /// the room under them whenever they show.
    /// </summary>
    sealed class PlayerOverlay : IMarksView, IStillView
    {
        /// <summary>Canvas y of the lower edge of floaters and subtitles while the chrome shows (above the lifted title, ≈ 755).</summary>
        public const float LiftedBottom = 730f;
        /// <summary>The note's centre below the spinner's (canvas px; the spinner is 64 high).</summary>
        public const float NoteBelow = 80f;

        public readonly Style St;
        public readonly View Root;
        /// <summary>
        /// The video plane may keep the last frame a released player showed: black over it from the end of a stream whose
        /// picture should not stay (another item, an error) until the next stream's first frame. Hidden while a stream plays.
        /// </summary>
        public readonly View Shutter;
        public readonly ImageView Poster;
        public readonly SubtitleView Subtitles;
        /// <summary>Shade, breadcrumb, title and progress: shown on a key, while paused or seeking; hidden otherwise.</summary>
        public readonly View Chrome;
        public readonly BaselineText Breadcrumb, Title;
        public readonly ProgressRow Progress;
        /// <summary>The picture above the knob while scrubbing (G3; it places and sizes itself).</summary>
        public readonly TrickplayPreview Preview;
        public readonly PauseBadge Pause;
        public readonly Spinner Spinner;
        /// <summary>Under the spinner while the server is asked for a stream that keeps less of the file (a fallback).</summary>
        public readonly BaselineText Note;
        /// <summary>„⏭ Intro überspringen“ (G1): the action OK takes while it shows (ring without real focus).</summary>
        public readonly SkipPill Skip;
        public readonly NextCard Next;
        /// <summary>„Schaust du noch?“ (G2): centred, its pills the focus (<see cref="StillCard.Key"/>).</summary>
        public readonly StillCard Still;
        public readonly DialogBlock Dialog;
        /// <summary>How far the subtitle line sits above its place while the chrome is away (px; <see cref="SubtitleStyle.Raise"/>).</summary>
        float subtitleRaise;
        bool lifted;
        float subtitleY;
        string crumb = "";
        /// <summary>Whether a next episode's card shows (its picture loads for that one only).</summary>
        ImageCache.Request nextPicture;

        public PlayerOverlay(Style st)
        {
            St = st;
            Root = Style.Layer();
            Shutter = Basics.Placed(new View { BackgroundColor = Color.Black });
            Shutter.Size2D = new Size2D((int)Style.CanvasW, (int)Style.CanvasH);
            Shutter.Hide();
            Poster = Basics.Placed(new ImageView());
            Poster.Size2D = new Size2D((int)Style.CanvasW, (int)Style.CanvasH);
            Poster.Hide();
            Subtitles = new SubtitleView(st);
            Chrome = Style.Layer();
            Chrome.Hide();
            Breadcrumb = st.Text(st.Body, 400, st.Light);
            Title = st.Text(st.DisplaySmall, 600, st.Light);
            Progress = new ProgressRow(st);
            Preview = new TrickplayPreview(st);
            Pause = new PauseBadge(st);
            Pause.Hide();
            Spinner = new Spinner(st);
            Note = st.Text(st.Body, 400, Style.Dim, HorizontalAlignment.Center);
            Note.Set(T("player.converting"));
            Note.Hide();
            Skip = new SkipPill(st) { Ring = true };
            Skip.Hide();
            Next = new NextCard(st);
            Next.Hide();
            Still = new StillCard(st);
            Still.Hide();
            Dialog = new DialogBlock(st);
            Dialog.Hide();

            Root.Add(Shutter);
            Root.Add(Poster);
            Root.Add(Subtitles);
            Chrome.Add(new ShadeView());
            // The veil and badge lie under the texts (36-film-pausiert); paused means the chrome shows.
            Chrome.Add(Pause);
            st.Place(Breadcrumb, st.Margin, 80f);
            Chrome.Add(Breadcrumb);
            st.Place(Title, st.Margin, 865f - ControlBar.Lift);
            Chrome.Add(Title);
            Progress.Position2D = new Position2D(0, st.Ipx(ProgressRow.Top - ControlBar.Lift));
            Chrome.Add(Progress);
            Chrome.Add(Preview.View);
            Root.Add(Chrome);
            Spinner.Position2D = new Position2D(st.Ipx((Style.CanvasW - 64f) / 2), st.Ipx((Style.CanvasH - 64f) / 2));
            Root.Add(Spinner);
            st.Place(Note, Style.CanvasW / 2, (st.Px(Style.CanvasH / 2 + NoteBelow) + (Fonts.Ascent(st.Px(st.Body)) - Fonts.Descent(st.Px(st.Body))) / 2) / st.S, 1200f);
            Root.Add(Note);
            Root.Add(Skip);
            Root.Add(Next);
            Root.Add(Still);
            Root.Add(Dialog);
            SubtitleStyle(new SubtitleStyle());
        }

        /// <summary>Bottom right, the lower edge on the bottom margin (lifted above the progress row while the chrome shows).</summary>
        void Float(View v, int w, int h)
        {
            float right = Style.CanvasW - (St.Margin - St.FocusWidth), bottom = Style.CanvasH - (St.Margin - St.FocusWidth);
            float dy = lifted ? -St.Px(Style.CanvasH - St.Margin - LiftedBottom) : 0f;
            v.Position2D = new Position2D(St.Ipx(right) - w, St.Ipx(bottom) - h + (int)dy);
        }

        /// <summary>
        /// Floaters and subtitles move above the title, progress and bar while the chrome shows; away, the subtitles keep
        /// the person's raise.
        /// </summary>
        public void Lift(bool up)
        {
            lifted = up;
            Float(Skip, Skip.ViewW, Skip.ViewH);
            Float(Next, Next.ViewW, Next.ViewH);
            float dy = up ? -St.Px(1008f - LiftedBottom) : -subtitleRaise;
            Subtitles.PositionY = subtitleY + (int)dy;
        }

        /// <summary>The subtitles' look changed (size, background, position): applied at once, wherever the chrome is.</summary>
        public void SubtitleStyle(SubtitleStyle s)
        {
            Subtitles.Style(s);
            subtitleY = Subtitles.Top;
            subtitleRaise = St.Px(s.Raise);
            Lift(lifted);
        }

        public void Bind(string crumb, string name)
        {
            this.crumb = crumb ?? "";
            Breadcrumb.Set("‹   " + this.crumb);
            Title.Set(name ?? "");
        }

        /// <summary>The breadcrumb has no text yet (an error before any stream).</summary>
        public bool NoCrumb => crumb.Length == 0;

        // ---- Marks' floaters ---------------------------------------------------------------------------------------

        void IMarksView.Skip(string text)
        {
            if (text == null) { Skip.Hide(); return; }
            Skip.Label = text;
            Float(Skip, Skip.ViewW, Skip.ViewH);
            Skip.Show();
        }

        void IMarksView.SkipCount(int count, float passed)
        {
            Skip.Count(count, passed);
            Float(Skip, Skip.ViewW, Skip.ViewH);
        }

        void IMarksView.BarMarks(long[] pairs, int index, string label) => Progress.Marks(pairs, index, label);

        /// <summary>Marks.SkipShown is the segment; the pill shows with it.</summary>
        public bool SkipShown => Skip.Visibility;

        // ---- „Schaust du noch?“ ------------------------------------------------------------------------------------

        void IStillView.Show(string message) => Still.Open(message);

        void IStillView.Left(string text) => Still.Left(text);

        void IStillView.Hide() => Still.Hide();

        void IMarksView.Next(MediaItem n, string heading)
        {
            nextPicture?.Cancel();
            nextPicture = null;
            if (n == null) { Next.Hide(); return; }
            var line = n.Kind == MediaKind.Episode ? Crumb.Of(n) : n.Subtitle;
            Next.Bind(heading, n.Title, line);
            Next.Image.Set(null);
            Float(Next, Next.ViewW, Next.ViewH);
            Next.Show();
            int w = St.Ipx(256f);
            var url = n.Image(ImageKind.Card, w * 2) ?? n.Image(ImageKind.Backdrop, w * 2);
            if (url != null) nextPicture = ImageCache.Load(url, w, w * 10 / 16, false, f => { nextPicture = null; if (Next.HasBody() && Next.Visibility) Next.Image.Set(f); });
        }

        /// <summary>The player closes: a next episode's picture still loading is not wanted any more (its view goes).</summary>
        public void Close()
        {
            nextPicture?.Cancel();
            nextPicture = null;
        }

        void IMarksView.NextHeading(string heading) => Next.Heading(heading);
    }

    /// <summary>The breadcrumb: "Serie · Staffel 2, Folge 4" for an episode, the title of a movie.</summary>
    static class Crumb
    {
        public static string Of(PlaybackSource s)
        {
            if (s.Kind == MediaKind.Episode && !string.IsNullOrEmpty(s.SeriesName)) return Episode(s.SeriesName, s.SeasonNumber, s.EpisodeNumber);
            if (s.Kind == MediaKind.Movie) return s.Title;
            return s.Subtitle.Length > 0 ? s.Subtitle : s.Title;
        }

        public static string Of(MediaItem n)
        {
            if (n.Kind == MediaKind.Episode && !string.IsNullOrEmpty(n.SeriesName)) return Episode(n.SeriesName, n.SeasonNumber, n.EpisodeNumber);
            return n.Subtitle.Length > 0 ? n.Subtitle : n.Title;
        }

        static string Episode(string series, int season, int episode) =>
            season > 0 && episode > 0 ? T("player.crumb.episode", series, season, episode) : series;
    }

    /// <summary>At the end of an episode: the next one with a countdown and "Jetzt ansehen" (OK). Sized by its texts.</summary>
    sealed class NextCard : View
    {
        const float Pad = 24f, ImageW = 256f, ImageH = 160f, TextMax = 400f;
        readonly Style st;
        readonly ImageView bg;
        public readonly RoundImage Image;
        readonly BaselineText heading, title, subtitle;
        readonly Pill play;
        public int ViewW { get; private set; }
        public int ViewH { get; private set; }

        public NextCard(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            bg = Style.Fill(st.Radius, Style.Panel);
            Add(bg);
            Image = new RoundImage();
            Image.Shape(st.Ipx(ImageW), st.Ipx(ImageH), st.Px(16f), 0x33FFFFFF, 0x33FFFFFF);
            Add(Image);
            heading = st.Text(st.Caption, 600, Style.Dim);
            title = st.Text(28f, 600, st.Light);
            subtitle = st.Text(st.Caption, 400, Style.Dim);
            play = new Pill(st, T("player.next.play"), primary: true) { Ring = true };
            Add(heading);
            Add(title);
            Add(subtitle);
            Add(play);
        }

        /// <summary>The play pill's ring follows the floater's (OK triggers it while the chrome is away or it has the focus).</summary>
        public bool Ring { get => play.Ring; set => play.Ring = value; }

        public void Heading(string h) => heading.Set(h);

        /// <summary>The card for [head], [name] and [line] (none: no second line), laid out like Android's LinearLayouts.</summary>
        public void Bind(string head, string name, string line)
        {
            heading.Set(head);
            title.Set(name);
            subtitle.Set(line ?? "");
            bool sub = !string.IsNullOrEmpty(line);
            if (sub) subtitle.Show(); else subtitle.Hide();
            float max = st.Px(TextMax);
            float wH = Math.Min(max, Basics.Measure(head ?? "", st.Px(st.Caption), 600));
            float wT = Math.Min(max, Basics.Measure(name ?? "", st.Px(28f), 600));
            float wS = sub ? Math.Min(max, Basics.Measure(line, st.Px(st.Caption), 400)) : 0f;
            float colW = Math.Max(Math.Max(wH, wT), Math.Max(wS, play.ViewW - st.Px(st.FocusWidth)));
            float lineC = Fonts.LineHeight(st.Px(st.Caption)), lineT = Fonts.LineHeight(st.Px(28f));
            float titleTop = lineC + st.Px(8f), subTop = titleTop + lineT + st.Px(6f);
            float playTop = (sub ? subTop + lineC : titleTop + lineT) + st.Px(14f);
            float colH = playTop + play.ViewH;
            float pad = st.Px(Pad), inner = Math.Max(st.Px(ImageH), colH);
            ViewW = (int)(pad + st.Px(ImageW) + pad + colW + pad);
            ViewH = (int)(pad + inner + pad);
            Size2D = new Size2D(ViewW, ViewH);
            Basics.Frame(bg, 0, 0, ViewW, ViewH);
            Image.Position2D = new Position2D((int)pad, (int)(pad + (inner - st.Px(ImageH)) / 2));
            float x = pad + st.Px(ImageW) + pad, top = pad + (int)((inner - colH) / 2);
            heading.Place(x, top + Fonts.Ascent(st.Px(st.Caption)), max);
            title.Place(x, top + titleTop + Fonts.Ascent(st.Px(28f)), max);
            subtitle.Place(x, top + subTop + Fonts.Ascent(st.Px(st.Caption)), max);
            play.Position2D = new Position2D((int)(x - st.Px(st.FocusWidth)), (int)(top + playTop));
        }
    }

    /// <summary>
    /// „Schaust du noch?“ (owner 2026-11-29, G2, draft g2-schaust-du-noch; Android's StillCard): a dark panel in the middle
    /// of the picture (760 wide from y 300), the question, up to three lines why, „▷ Weiter“ (focused) and „Stopp“, and
    /// „Hält in 0:45 an“ at the right while it counts down. Its pills are the focus: Left/Right move, OK answers.
    /// </summary>
    sealed class StillCard : View
    {
        public const float W = 760f, Top = 300f;
        const float Pad = 48f;
        readonly Style st;
        readonly ImageView bg;
        readonly BaselineText heading, message, left;
        readonly Pill go, stop;
        int focus;
        /// <summary>OK on a pill: „Weiter“ (true) or „Stopp“.</summary>
        public Action<bool> Answer;

        public StillCard(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            // The design's panel, nearly opaque: the picture behind does not show through the pills.
            bg = Style.Fill(st.Radius, (Style.Panel & 0xFFFFFF) | 0xF2000000);
            Add(bg);
            heading = st.Text(st.DisplaySmall, 600, st.Light);
            heading.Set(T("player.still.title"));
            message = new BaselineText(st.Px(st.Body), st.Light, 400, HorizontalAlignment.Begin, maxLines: 3,
                lineHeight: Fonts.LineHeight(st.Px(st.Body)) + st.Px(6f));
            left = st.Text(st.Caption, 600, st.Light, HorizontalAlignment.End);
            go = new Pill(st, T("player.still.continue"), primary: true, iconName: "play") { OnClick = () => Answer?.Invoke(true) };
            stop = new Pill(st, T("player.still.stop"), primary: false) { OnClick = () => Answer?.Invoke(false) };
            Add(heading);
            Add(message);
            Add(go);
            Add(stop);
            Add(left);
        }

        /// <summary>The card with [text] (why it asks); „Weiter“ has the focus.</summary>
        public void Open(string text)
        {
            message.Set(text ?? "");
            float p = st.Px(Pad), w = st.Px(W), tw = w - 2 * p;
            int lines = Math.Max(1, PageMetrics.Lines(text ?? "", t => Basics.Measure(t, st.Px(st.Body)), tw, 3).Count);
            float headTop = p - st.Px(8f), headH = Fonts.LineHeight(st.Px(st.DisplaySmall));
            heading.Place(p, headTop + Fonts.Ascent(st.Px(st.DisplaySmall)), tw);
            float msgTop = headTop + headH + st.Px(20f);
            message.Place(p, msgTop + Fonts.Ascent(st.Px(st.Body)), tw);
            float rowTop = msgTop + lines * message.LineHeight + st.Px(40f);
            float fw = st.Px(st.FocusWidth);
            go.Position2D = new Position2D((int)(p - fw), (int)rowTop);
            stop.Position2D = new Position2D((int)(p - fw + go.ViewW + st.Px(18f - 2 * st.FocusWidth)), (int)rowTop);
            float cy = rowTop + go.ViewH / 2f;
            left.Place(w - p, cy + (Fonts.Ascent(st.Px(st.Caption)) - Fonts.Descent(st.Px(st.Caption))) / 2, st.Px(300f));
            int h = (int)(rowTop + go.ViewH - fw + p);
            Size2D = new Size2D((int)w, h);
            Basics.Frame(bg, 0, 0, w, h);
            Position2D = new Position2D(st.Ipx((Style.CanvasW - W) / 2), st.Ipx(Top));
            focus = 0;
            go.Focus(true);
            stop.Focus(false);
            Show();
        }

        /// <summary>„Hält in 0:45 an“; null hides it.</summary>
        public void Left(string text)
        {
            if (text == null) { left.Hide(); return; }
            left.Set(text);
            left.Show();
        }

        /// <summary>Left/Right between the pills, OK the focused one; true = used.</summary>
        public bool Key(string k)
        {
            if (k == "Left" || k == "Right")
            {
                int to = k == "Right" ? 1 : 0;
                if (to != focus) { focus = to; go.Focus(focus == 0); stop.Focus(focus == 1); }
                return true;
            }
            if (k == "Return" || k == "KP_Enter") { (focus == 0 ? go : stop).Click(); return true; }
            return k == "Up" || k == "Down";
        }
    }

    /// <summary>
    /// Resume question and errors at the bottom left: a heading (canvas baseline 785), one line (835) and pills (from
    /// 897, the progress row's place). The chrome stays behind it with the breadcrumb; title and progress are hidden. The
    /// pills are this view's focus: Left/Right move along them, OK runs the focused one.
    /// </summary>
    sealed class DialogBlock : View
    {
        readonly Style st;
        readonly BaselineText heading, message;
        readonly List<Pill> actions = new List<Pill>();
        int focus;

        public DialogBlock(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D((int)Style.CanvasW, (int)Style.CanvasH);
            heading = st.Text(st.DisplaySmall, 600, st.Light);
            message = st.Text(st.Body, 400, Style.Dim);
            st.Place(heading, st.Margin, 785f);
            st.Place(message, st.Margin, 835f);
            Add(heading);
            Add(message);
        }

        /// <summary>Shows [head], [line] and one pill per action (the first primary and focused).</summary>
        public void Show(string head, string line, params (string label, Action action)[] buttons)
        {
            heading.Set(head);
            message.Set(line);
            if (line.Length == 0) message.Hide(); else message.Show();
            DropActions();
            float x = st.Px(st.Margin - st.FocusWidth);
            for (int i = 0; i < buttons.Length; i++)
            {
                var (label, action) = buttons[i];
                var p = new Pill(st, label, primary: i == 0) { OnClick = action };
                if (i > 0) x += st.Px(24f - 2 * st.FocusWidth);
                p.Position2D = new Position2D((int)x, st.Ipx(897f - st.FocusWidth));
                x += p.ViewW;
                Add(p);
                actions.Add(p);
            }
            focus = 0;
            if (actions.Count > 0) actions[0].Focus(true);
            Show();
        }

        public new void Hide()
        {
            if (!Visibility) return;
            base.Hide();
            DropActions();
        }

        void DropActions()
        {
            foreach (var p in actions) Ui.DisposeTree(p);
            actions.Clear();
        }

        /// <summary>Left/Right along the pills, OK the focused one; true = used.</summary>
        public bool Key(string k)
        {
            if (actions.Count == 0) return false;
            if (k == "Left" || k == "Right")
            {
                int to = Math.Max(0, Math.Min(actions.Count - 1, focus + (k == "Right" ? 1 : -1)));
                if (to != focus) { actions[focus].Focus(false); focus = to; actions[focus].Focus(true); }
                return true;
            }
            if (k == "Return" || k == "KP_Enter") { actions[focus].Click(); return true; }
            return k == "Up" || k == "Down";
        }
    }
}
