using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Player;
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
    sealed class PlayerOverlay : IMarksView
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
        public readonly PauseBadge Pause;
        public readonly Spinner Spinner;
        /// <summary>Under the spinner while the server is asked for a stream that keeps less of the file (a fallback).</summary>
        public readonly BaselineText Note;
        /// <summary>"Intro überspringen": the action OK takes while it shows (ring without real focus).</summary>
        public readonly Pill Skip;
        public readonly NextCard Next;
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
            Pause = new PauseBadge(st);
            Pause.Hide();
            Spinner = new Spinner(st);
            Note = st.Text(st.Body, 400, Style.Dim, HorizontalAlignment.Center);
            Note.Set(T("player.converting"));
            Note.Hide();
            Skip = new Pill(st, T("player.skip_intro"), primary: true) { Ring = true };
            Skip.Hide();
            Next = new NextCard(st);
            Next.Hide();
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
            Root.Add(Chrome);
            Spinner.Position2D = new Position2D(st.Ipx((Style.CanvasW - 64f) / 2), st.Ipx((Style.CanvasH - 64f) / 2));
            Root.Add(Spinner);
            st.Place(Note, Style.CanvasW / 2, (st.Px(Style.CanvasH / 2 + NoteBelow) + (Fonts.Ascent(st.Px(st.Body)) - Fonts.Descent(st.Px(st.Body))) / 2) / st.S, 1200f);
            Root.Add(Note);
            Root.Add(Skip);
            Root.Add(Next);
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

        /// <summary>Marks.SkipShown is the segment; the pill shows with it.</summary>
        public bool SkipShown => Skip.Visibility;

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
