using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Player;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Playback
{
    /// <summary>
    /// The player's look (Android's player/PlayerViews.kt): the design repo's template "video" (`design-system/render.py`,
    /// views 06/07/36/37), with the design's tokens (`res/designs/&lt;id&gt;/design.json`, Theme.Current), read once per player. Lengths are px of the 1920 × 1080 canvas, scaled once by [S] (exactly 1 on a TV,
    /// whose UI plane is 1920 × 1080); the token lengths below are canvas px too.
    /// </summary>
    sealed class Style
    {
        public const float CanvasW = 1920f, CanvasH = 1080f;

        // The video template's own colours (render.py), not tokens of the design.
        public const uint Dim = 0xC8FFFFFF;
        /// <summary>"#ffffff55": the unplayed part of the progress bar.</summary>
        public const uint Track = 0x55FFFFFF;
        /// <summary>"#07142b66": the veil while paused.</summary>
        public const uint Veil = 0x6607142B;
        /// <summary>"#17213b99": the pause badge.</summary>
        public const uint Badge = 0x9917213B;
        /// <summary>"#101d39cc": panels on dark pages (the music queue's surface).</summary>
        public const uint Panel = 0xCC101D39;
        /// <summary>"#ffffff33": a secondary pill on dark art.</summary>
        public const uint Secondary = 0x33FFFFFF;

        public readonly Theme Th;
        public readonly float S;
        public readonly float Margin, Right, FocusWidth, ButtonHeight, Radius;
        /// <summary>Type scale (canvas px).</summary>
        public readonly float Caption, Body, DisplaySmall;
        public readonly uint Light, Ink, Primary;
        /// <summary>The rim: a light line with a dark outer edge.</summary>
        public readonly uint FocusColor, FocusOuter;

        public Style(Theme th)
        {
            Th = th;
            S = th.Scale;
            Margin = th.Margin / S;
            Right = CanvasW - Margin;
            FocusWidth = th.FocusWidth / S;
            ButtonHeight = th.ButtonHeight / S;
            Radius = th.CardRadius / S;
            Caption = th.Caption / S;
            Body = th.Body / S;
            DisplaySmall = th.DisplaySmall / S;
            Light = th.Light;
            Ink = th.Ink;
            Primary = th.Primary;
            FocusColor = th.FocusColor;
            FocusOuter = th.FocusOuter;
        }

        public float Px(float v) => v * S;
        public int Ipx(float v) => (int)(v * S + 0.5f);

        /// <summary>The design's tokens for the player.</summary>
        public static Style Of() => new Style(Theme.Current);

        /// <summary>A single-line label at [size] canvas px in the design's [weight] (400, 500, 600) and [color].</summary>
        public BaselineText Text(float size, int weight, uint color, HorizontalAlignment align = HorizontalAlignment.Begin) =>
            new BaselineText(Px(size), color, weight, align);

        /// <summary>
        /// Places [t] with its first baseline at [baseline] (canvas px): its left edge at [x] (right edge when it is
        /// right-aligned, centre when centred), ellipsized at [maxWidth] (Android's place()).
        /// </summary>
        public void Place(BaselineText t, float x, float baseline, float maxWidth = CanvasW - 224f) => t.Place(Px(x), Px(baseline), Px(maxWidth));

        /// <summary>"HH:MM:SS" (the design's timecode with hours) into [out] (8 chars), no allocation.</summary>
        public static void Timecode(long ms, char[] o)
        {
            int sec = (int)(Math.Max(0L, ms) / 1000);
            int h = Math.Min(99, sec / 3600), m = sec / 60 % 60, s = sec % 60;
            o[0] = (char)('0' + h / 10); o[1] = (char)('0' + h % 10); o[2] = ':';
            o[3] = (char)('0' + m / 10); o[4] = (char)('0' + m % 10); o[5] = ':';
            o[6] = (char)('0' + s / 10); o[7] = (char)('0' + s % 10);
        }

        // ---- shapes (API 5 has no canvas: 9-patches of design.py, or baked once by Shapes) ------------------------------

        /// <summary>A white rounded rectangle of corner [radius] (any size), tinted by [argb].</summary>
        public static ImageView Fill(float radius, uint argb)
        {
            var v = Basics.Placed(new ImageView());
            SetPatch(v, Shapes.Fill(radius));
            Basics.Tint(v, argb);
            return v;
        }

        /// <summary>Shows the 9-patch at the absolute path [file] in [v].</summary>
        public static void SetPatch(ImageView v, string file)
        {
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.NPatch));
            map.Add(ImageVisualProperty.URL, new PropertyValue(file));
            v.Image = map;
        }

        /// <summary>A white icon of the Android app's drawables (icon_[name].png) tinted [argb].</summary>
        public static ImageView Icon(string name, uint argb)
        {
            var v = Basics.Placed(new ImageView(Ui.Res(Ui.Icon(name))));
            Basics.Tint(v, argb);
            return v;
        }

        /// <summary>
        /// Where an icon picture goes for Android's drawable bounds [x], [y], [size]: the pictures draw the drawable's
        /// viewport over 86 % of their square, 7 % in (tools/assets/specs/icons.py).
        /// </summary>
        public static void PlaceIcon(View v, float x, float y, float size)
        {
            float s = size / 0.86f;
            Basics.Frame(v, (float)Math.Round(x - s * 0.07f), (float)Math.Round(y - s * 0.07f), (float)Math.Round(s), (float)Math.Round(s));
        }

        /// <summary>A full-screen view.</summary>
        public static View Layer()
        {
            var v = Basics.Placed(new View());
            v.Size2D = new Size2D((int)CanvasW, (int)CanvasH);
            return v;
        }
    }

    /// <summary>
    /// The design's focus rim around a shape (Android: the dark edge focus_width + 4 wide, the light line focus_width,
    /// both centred on the shape's edge): design.py's two 9-patches, the dark edge under the shape's fill, the light line
    /// over everything. Shown or hidden; placed once per layout.
    /// </summary>
    sealed class Rim
    {
        readonly ImageView dark, light;

        /// <summary>Adds the dark edge to [parent] now (under what is added next); <see cref="AddLight"/> adds the line on top.</summary>
        public Rim(View parent, float radius)
        {
            dark = Basics.NinePatch(Basics.RimDark(radius), borderOnly: true);
            light = Basics.NinePatch(Basics.RimLight(radius), borderOnly: true);
            parent.Add(dark);
            dark.Hide();
            light.Hide();
        }

        public void AddLight(View parent) => parent.Add(light);

        public void Place(float x, float y, float w, float h)
        {
            Basics.Frame(dark, x - Basics.RimRoom, y - Basics.RimRoom, w + 2 * Basics.RimRoom, h + 2 * Basics.RimRoom);
            Basics.Frame(light, x - Basics.RimRoom, y - Basics.RimRoom, w + 2 * Basics.RimRoom, h + 2 * Basics.RimRoom);
        }

        public void Show(bool on)
        {
            if (on == dark.Visibility) return;
            if (on) { dark.Show(); light.Show(); } else { dark.Hide(); light.Hide(); }
        }
    }

    /// <summary>
    /// The design's "videoShade": dark at the top (breadcrumb) and the bottom (title, progress), clear between (23–55 % of
    /// the height): two bands with a gradient each, so the clear middle is not filled. Made once.
    /// </summary>
    sealed class ShadeView : View
    {
        const uint C = 0x071329;

        public ShadeView()
        {
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D((int)Style.CanvasW, (int)Style.CanvasH);
            float topEnd = Style.CanvasH * 0.23f, bottomStart = Style.CanvasH * 0.55f;
            Add(Band(0, topEnd, (199u << 24) | C, C));
            Add(Band(bottomStart, Style.CanvasH, C, (230u << 24) | C));
        }

        static View Band(float top, float bottom, uint from, uint to)
        {
            var v = Basics.Placed(new View());
            v.Position2D = new Position2D(0, (int)top);
            v.Size2D = new Size2D((int)Style.CanvasW, (int)Math.Ceiling(bottom - top));
            var stops = new PropertyArray();
            stops.Add(new PropertyValue(0f));
            stops.Add(new PropertyValue(1f));
            var colors = new PropertyArray();
            colors.Add(new PropertyValue(Colors.V4(from)));
            colors.Add(new PropertyValue(Colors.V4(to)));
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Gradient));
            map.Add(GradientVisualProperty.StartPosition, new PropertyValue(new Vector2(0f, -0.5f)));
            map.Add(GradientVisualProperty.EndPosition, new PropertyValue(new Vector2(0f, 0.5f)));
            map.Add(GradientVisualProperty.StopOffset, new PropertyValue(stops));
            map.Add(GradientVisualProperty.StopColor, new PropertyValue(colors));
            v.Background = map;
            return v;
        }
    }

    /// <summary>
    /// Elapsed time, the bar and the total (06-film), plus the knob and "Spulen" while scrubbing (37; the target's time
    /// when a preview shows above it, <see cref="TimeLabel"/>); the knob alone while
    /// the row has the focus (<see cref="Focus"/>: Left/Right seek). One view spanning the full width from canvas y
    /// <see cref="Top"/> (lifted by the bar), made once: a tick sets the two times when their second changes and moves
    /// the fill and the knob.
    /// </summary>
    sealed class ProgressRow : View
    {
        /// <summary>Canvas y of this strip (before the lift) and its height.</summary>
        public const float Top = 860f, Height = 110f;
        const float BarX = 245f, BarW = 1410f, BarY = 927f, BarH = 7f, Knob = 13f;

        readonly Style st;
        readonly BaselineText elapsed, total, label, markLabel;
        readonly ImageView track, fill, knobDark, knobLight;
        readonly char[] elapsedChars = new char[8], totalChars = new char[8];
        string elapsedText = "";
        long pos, dur;
        bool scrubbing, focused, timeLabel;
        int fillW = -1;
        /// <summary>The skippable stretches (G1): start and end ms in pairs; [markText] above the [labelled] one ("" none).</summary>
        long[] marks = new long[0];
        int labelled = -1;
        string markText = "";
        long marksDur = -1;
        readonly View stretches;
        readonly List<ImageView> stretchViews = new List<ImageView>();

        public ProgressRow(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D((int)Style.CanvasW, st.Ipx(Height));
            elapsed = st.Text(st.Caption, 400, st.Light);
            total = st.Text(st.Caption, 400, st.Light, HorizontalAlignment.End);
            label = st.Text(st.Body, 600, st.Light, HorizontalAlignment.Center);
            label.Set(T("player.scrub"));
            markLabel = st.Text(st.Body, 600, st.Light, HorizontalAlignment.Center);
            markLabel.Hide();
            stretches = Basics.Placed(new View());
            track = Style.Fill(BarH / 2, Style.Track);
            fill = Style.Fill(BarH / 2, st.Light);
            // The knob: the dark edge (focus_width + 4) and the light disc with its light line (focus_width) on a 13 px circle.
            knobDark = Style.Fill(Knob + (st.FocusWidth + 4) / 2, st.FocusOuter);
            knobLight = Style.Fill(Knob + st.FocusWidth / 2, st.Light);
            Add(elapsed);
            Add(total);
            Add(track);
            // Between the track and the played part (Android draws them there).
            Add(stretches);
            Add(fill);
            Add(knobDark);
            Add(knobLight);
            Add(label);
            Add(markLabel);
            st.Place(elapsed, st.Margin, 945f - Top);
            st.Place(total, st.Right, 945f - Top, 300f);
            Basics.Frame(track, st.Px(BarX), st.Px(BarY - Top), st.Px(BarW), st.Px(BarH));
            Basics.Frame(fill, st.Px(BarX), st.Px(BarY - Top), 0, st.Px(BarH));
            fill.Hide();
            Disc(knobDark, Knob + (st.FocusWidth + 4) / 2);
            Disc(knobLight, Knob + st.FocusWidth / 2);
            knobDark.Hide();
            knobLight.Hide();
            label.Hide();
            Style.Timecode(0, elapsedChars);
            Style.Timecode(0, totalChars);
            elapsed.Set(new string(elapsedChars));
            total.Set(new string(totalChars));
        }

        void Disc(View v, float r) => v.Size2D = new Size2D((int)Math.Round(st.Px(2 * r)), (int)Math.Round(st.Px(2 * r)));

        /// <summary>The row has the focus (the control bar's Up): the knob shows with its rim.</summary>
        public void Focus(bool on)
        {
            if (on == focused) return;
            focused = on;
            Draw();
        }

        /// <summary>Position [posMs] of [durMs]; [scrub] shows the knob. Changes only what the shown second or state changes.</summary>
        public void Set(long posMs, long durMs, bool scrub)
        {
            if (posMs / 1000 == pos / 1000 && durMs / 1000 == dur / 1000 && scrub == scrubbing && (!scrub || posMs == pos)) return;
            if (posMs / 1000 != pos / 1000 || fillW < 0) { Style.Timecode(posMs, elapsedChars); elapsedText = new string(elapsedChars); elapsed.Set(elapsedText); }
            if (durMs / 1000 != dur / 1000) { Style.Timecode(durMs, totalChars); total.Set(new string(totalChars)); }
            pos = posMs;
            dur = durMs;
            scrubbing = scrub;
            Draw();
        }

        /// <summary>Scrubbing names the target's time above the knob instead of „Spulen“ (a preview shows above it, G3).</summary>
        public bool TimeLabel
        {
            get => timeLabel;
            set { if (value == timeLabel) return; timeLabel = value; Draw(); }
        }

        /// <summary>The knob's x on the screen (px) for the position shown.</summary>
        public float KnobX() => st.Px(BarX) + st.Px(BarW) * (dur > 0 ? Math.Max(0f, Math.Min(1f, (float)pos / dur)) : 0f);

        /// <summary>The skippable stretches as start/end pairs; [text] above the one at [index] (−1: none).</summary>
        public void Marks(long[] pairs, int index, string text)
        {
            if (index == labelled && text == markText && pairs.Length == marks.Length && pairs.SequenceEqual(marks)) return;
            marks = pairs;
            labelled = index;
            markText = text ?? "";
            marksDur = -1;
            Draw();
        }

        /// <summary>Each stretch a lighter strip twice the bar's height around it; the named one's label above it (not while scrubbing).</summary>
        void DrawMarks()
        {
            marksDur = dur;
            int n = dur > 0 ? marks.Length / 2 : 0;
            uint tint = (st.Light & 0xFFFFFF) | 0x66000000;
            while (stretchViews.Count < n) { var v = Style.Fill(BarH, tint); stretches.Add(v); stretchViews.Add(v); }
            for (int i = 0; i < stretchViews.Count; i++)
            {
                if (i >= n) { stretchViews[i].Hide(); continue; }
                float a = BarX + BarW * Math.Max(0f, Math.Min(1f, (float)marks[2 * i] / dur));
                float b = BarX + BarW * Math.Max(0f, Math.Min(1f, (float)marks[2 * i + 1] / dur));
                Basics.Frame(stretchViews[i], st.Px(a), st.Px(BarY - Top - BarH / 2), Math.Max(st.Px(2 * BarH), st.Px(b - a)), st.Px(2 * BarH));
                stretchViews[i].Show();
                if (i == labelled && markText.Length > 0)
                {
                    markLabel.Set(markText);
                    markLabel.Place(st.Px((a + b) / 2), st.Px(898f - Top), st.Px(400f));
                }
            }
        }

        void Draw()
        {
            if (marksDur != dur) DrawMarks();
            Show(markLabel, labelled >= 0 && labelled < marks.Length / 2 && markText.Length > 0 && dur > 0 && !scrubbing);
            float f = dur > 0 ? Math.Max(0f, Math.Min(1f, (float)pos / dur)) : 0f;
            int w = (int)st.Px(BarW * f);
            if (w != fillW)
            {
                fillW = w;
                if (w > 0) { fill.Size2D = new Size2D(w, (int)st.Px(BarH)); fill.Show(); } else fill.Hide();
            }
            bool knob = scrubbing || focused;
            if (knob)
            {
                float cx = st.Px(BarX + BarW * f), cy = st.Px(BarY - Top + BarH / 2);
                Center(knobDark, cx, cy);
                Center(knobLight, cx, cy);
                if (scrubbing)
                {
                    label.Set(timeLabel ? elapsedText : T("player.scrub"));
                    label.Place(cx, st.Px(885f - Top), st.Px(400f));
                }
            }
            Show(knobDark, knob);
            Show(knobLight, knob);
            Show(label, scrubbing);
        }

        static void Center(View v, float cx, float cy) =>
            v.Position2D = new Position2D((int)Math.Round(cx - v.SizeWidth / 2), (int)Math.Round(cy - v.SizeHeight / 2));

        static void Show(View v, bool on)
        {
            if (on == v.Visibility) return;
            if (on) v.Show(); else v.Hide();
        }
    }

    /// <summary>
    /// Subtitles: white text with a dark outline (readable on any picture), centred, at most three lines, bottom-aligned
    /// in a fixed box 1600 px wide, 72 px above the bottom. The lines are wrapped like Android's layout (Roboto's
    /// advances) into three single-line labels made once; a cue sets their texts (and, as "Halbtransparent", sizes a box
    /// behind each). While no subtitle is on the view is hidden ([Off]).
    /// </summary>
    sealed class SubtitleView : View
    {
        const int Lines = 3;
        /// <summary>The translucent box behind each line ("Halbtransparent").</summary>
        const uint BoxColor = 0xB3000000;
        const float Width = 1600f;

        readonly Style st;
        readonly BaselineText[] lines = new BaselineText[Lines];
        readonly ImageView[] boxes = new ImageView[Lines];
        string text = "";
        bool status;
        /// <summary>The look (<see cref="SubtitleStyle.Background"/>): "none" = the outline, "shadow", "box".</summary>
        string background = "none";
        float size;

        public SubtitleView(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            size = st.Px(44f);
            Hide();
        }

        /// <summary>One line's height (Android: the paint's line spacing).</summary>
        public float LineHeight => Fonts.LineHeight(size);

        /// <summary>The box's place (px): its lower edge 72 above the bottom; the overlay moves it up from there.</summary>
        public int Top { get; private set; }

        /// <summary>The box's height: three lines and a little room.</summary>
        public int BoxHeight => (int)(LineHeight * Lines + st.Ipx(12f));

        /// <summary>The menu's look: text size and background; the box keeps room for three lines of the new size.</summary>
        public void Style(SubtitleStyle s)
        {
            float px = st.Px(s.TextPx);
            if (px == size && s.Background == background && lines[0] != null) return;
            background = s.Background;
            size = px;
            for (int i = 0; i < Lines; i++)
            {
                if (lines[i] != null) Ui.DisposeTree(lines[i]);
                if (boxes[i] == null) { boxes[i] = Playback.Style.Fill(8f, BoxColor); Add(boxes[i]); boxes[i].Hide(); }
                lines[i] = new BaselineText(size, st.Light, 500, HorizontalAlignment.Center);
                Add(lines[i]);
                Look(lines[i]);
            }
            Size2D = new Size2D(st.Ipx(Width), BoxHeight);
            Top = (int)(st.Px(Playback.Style.CanvasH - 72f) - BoxHeight);
            Position2D = new Position2D((int)((Playback.Style.CanvasW - st.Px(Width)) / 2), Top);
            Lay();
        }

        /// <summary>The outline ("none"), a tight dark shadow ("shadow": it must carry white text on a white picture too), or neither ("box").</summary>
        void Look(TextLabel t)
        {
            var outline = new PropertyMap();
            if (background == "none")
            {
                outline.Add("color", new PropertyValue(Colors.V4(0xF0000000)));
                outline.Add("width", new PropertyValue((float)Math.Round(size * 3.5f / 44f)));
            }
            t.Outline = outline;
            var shadow = new PropertyMap();
            if (background == "shadow")
            {
                shadow.Add("color", new PropertyValue(Colors.V4(0xFF000000)));
                shadow.Add("offset", new PropertyValue(new Vector2(0f, size * 0.05f)));
                shadow.Add("blurRadius", new PropertyValue(size * 0.1f));
            }
            t.Shadow = shadow;
        }

        /// <summary>Shows [cue] ("" between cues); [status] = a note about the subtitles themselves ("Untertitel werden geladen …"), dimmer.</summary>
        public void Set(string cue, bool status = false)
        {
            if (!Visibility) Show();
            cue = cue ?? "";
            if (cue == text && status == this.status) return;
            text = cue;
            this.status = status;
            Lay();
        }

        /// <summary>No subtitle is on: the line goes away.</summary>
        public void Off()
        {
            text = "";
            status = false;
            Lay();
            if (Visibility) Hide();
        }

        /// <summary>
        /// [cue]'s lines as Android's layout makes them: its own line breaks kept, each wrapped at the box's width; more than
        /// three join the third, which is ellipsized.
        /// </summary>
        System.Collections.Generic.List<string> Wrap(string cue)
        {
            var lines = new System.Collections.Generic.List<string>();
            if (cue.Length == 0) return lines;
            Func<string, float> measure = s => Basics.Measure(s, size, 500);
            float w = st.Px(Width);
            foreach (var para in cue.Replace("\r", "").Split('\n'))
                lines.AddRange(para.Trim().Length == 0 ? new[] { "" } : (System.Collections.Generic.IEnumerable<string>)PageMetrics.Wrap(para, measure, w, 99));
            if (lines.Count > Lines)
            {
                var rest = string.Join(" ", lines.GetRange(Lines - 1, lines.Count - Lines + 1));
                lines.RemoveRange(Lines - 1, lines.Count - Lines + 1);
                lines.Add(PageMetrics.Fit(rest, measure, w));
            }
            return lines;
        }

        /// <summary>The cue's lines (at most three, <see cref="Wrap"/>), bottom-aligned.</summary>
        void Lay()
        {
            if (lines[0] == null) return;
            var wrapped = Wrap(text);
            float lh = LineHeight, bottom = BoxHeight;
            int n = wrapped.Count;
            for (int i = 0; i < Lines; i++)
            {
                var t = lines[i];
                var box = boxes[i];
                if (i >= n) { t.Set(""); box.Hide(); continue; }
                t.Color = status ? Playback.Style.Dim : st.Light;
                t.Set(wrapped[i]);
                float top = bottom - (n - i) * lh;
                t.Place(st.Px(Width) / 2, top + Fonts.Ascent(size), st.Px(Width));
                if (background == "box" && wrapped[i].Length > 0)
                {
                    float w = Basics.Measure(wrapped[i], size, 500), padX = st.Px(14f), padY = st.Px(2f);
                    Basics.Frame(box, (st.Px(Width) - w) / 2 - padX, top - padY, w + 2 * padX, lh + 2 * padY);
                    box.Show();
                }
                else box.Hide();
            }
        }
    }

    /// <summary>The veil, the round badge with "Ⅱ" and "Pausiert" (36-film-pausiert). Full screen, made once.</summary>
    sealed class PauseBadge : View
    {
        public PauseBadge(Style st)
        {
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D((int)Style.CanvasW, (int)Style.CanvasH);
            BackgroundColor = Colors.Of(Style.Veil);
            float cx = st.Px(960f), cy = st.Px(506f), r = st.Px(66f);
            var badge = Style.Fill(66f, Style.Badge);
            Basics.Frame(badge, (float)Math.Round(cx - r), (float)Math.Round(cy - r), 2 * r, 2 * r);
            Add(badge);
            float bw = st.Px(11f), bh = st.Px(40f), gap = st.Px(11f);
            foreach (var x in new[] { cx - gap / 2 - bw, cx + gap / 2 })
            {
                var bar = Style.Fill(st.Px(2f), st.Light);
                Basics.Frame(bar, (float)Math.Round(x), (float)Math.Round(cy - bh / 2), bw, bh);
                Add(bar);
            }
            var text = st.Text(st.Body, 600, st.Light, HorizontalAlignment.Center);
            text.Set(T("player.paused"));
            st.Place(text, 960f, 620f, 600f);
            Add(text);
        }
    }

    /// <summary>
    /// Buffering: a ring and an arc baked once and turned by a looping animation of the view's rotation (no redraw per
    /// frame); it runs only while the spinner shows.
    /// </summary>
    sealed class Spinner : ImageView
    {
        new const int Size = 64;
        readonly Animation spin;

        public Spinner(Style st)
        {
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D(st.Ipx(Size), st.Ipx(Size));
            ResourceUrl = Picture(st.Light);
            spin = new Animation(900) { Looping = true };
            // Two half turns: a whole turn as one rotation is no turn at all (slerp takes the short way).
            using (var half = new Rotation(new Radian(new Degree(180f)), Vector3.ZAxis))
            {
                spin.AnimateBy(this, "Orientation", half, 0, 450, new AlphaFunction(AlphaFunction.BuiltinFunctions.Linear));
                spin.AnimateBy(this, "Orientation", half, 450, 900, new AlphaFunction(AlphaFunction.BuiltinFunctions.Linear));
            }
            Hide();
        }

        /// <summary>The track (#ffffff33) and a 100° arc from the top, 5 px round-capped strokes on a 27 px circle.</summary>
        static string Picture(uint light) => Shapes.Painted("player_spinner", Size, Size, 0f, (u, v) =>
        {
            double x = u * Size - Size / 2.0, y = v * Size - Size / 2.0, r = Math.Sqrt(x * x + y * y);
            const double R = 27, Half = 2.5;
            double ring = Math.Max(0, Math.Min(1, Half + 0.5 - Math.Abs(r - R)));
            double a = Math.Atan2(y, x) * 180 / Math.PI;
            double d;
            if (a >= -90 && a <= 10) d = Math.Abs(r - R);
            else
            {
                double e1 = Math.Sqrt(x * x + (y + R) * (y + R));
                double ex = R * Math.Cos(10 * Math.PI / 180), ey = R * Math.Sin(10 * Math.PI / 180);
                double e2 = Math.Sqrt((x - ex) * (x - ex) + (y - ey) * (y - ey));
                d = Math.Min(e1, e2);
            }
            double arc = Math.Max(0, Math.Min(1, Half + 0.5 - d));
            double alpha = arc + (1 - arc) * 0.2 * ring;
            return ((uint)Math.Round(alpha * 255) << 24) | (light & 0xFFFFFF);
        });

        public void Show(bool on)
        {
            if (on == Visibility) return;
            if (on) { Show(); spin.Play(); }
            else { spin.Stop(); Hide(); }
        }
    }

    /// <summary>The player's own focus (it has no page shell): what the panels' rows, the strips' cards and the dialog's pills do.</summary>
    interface IPlayerItem
    {
        View View { get; }
        void Focus(bool on);
        /// <summary>A key on the item (Left/Right on a value row); true = used.</summary>
        bool Key(string k);
        /// <summary>OK.</summary>
        void Click();
    }

    /// <summary>
    /// A pill of the design (`button()` in render.py): 64 px high, 32 px padding, primary = light fill with ink text,
    /// secondary = "#ffffff33" with light text; focus = 4 px light rim with a dark outer edge, inside the view's bounds
    /// (4 px pad on every side). [Ring] shows the rim without real focus (the one action OK triggers while the video
    /// plays). As a list row (<see cref="Checked"/> not null) it is transparent with a check mark for the selected entry.
    /// On the dark video the rim's dark edge disappears and its light line vanishes in the light primary fill, so an idle
    /// pill is drawn a little dimmer (as TextButton.OnDark): the focused one stands out.
    /// </summary>
    sealed class Pill : View, IPlayerItem
    {
        readonly Style st;
        readonly bool primary;
        readonly float pad, h;
        readonly Rim rim;
        readonly ImageView fill, check;
        readonly BaselineText label;
        string text;
        bool ring, focused;
        bool? @checked;
        uint tint;
        float fixedWidth;

        public Action OnClick;
        /// <summary>The view's size (the shape and its pad).</summary>
        public int ViewW { get; private set; }
        public int ViewH { get; private set; }

        ImageView icon;

        /// <summary>[iconName]: a line icon before the label (the still card's „▷ Weiter“).</summary>
        public Pill(Style st, string text, bool primary, string iconName = null) : this(st, text, primary)
        {
            if (iconName == null) return;
            icon = LineIcons.Picture(iconName, LineIcons.Sheet, primary ? st.Ink : st.Light);
            Add(icon);
            Lay();
        }

        public Pill(Style st, string text, bool primary)
        {
            this.st = st;
            this.primary = primary;
            Ui.TopLeftPlaced(this);
            pad = st.Px(st.FocusWidth);
            h = st.Px(st.ButtonHeight);
            rim = new Rim(this, h / 2);
            fill = Basics.NinePatch(Basics.Fill(h / 2));
            Add(fill);
            check = Basics.Picture("design_icon_check.png", 32, 32);
            Basics.Tint(check, st.Light);
            check.Hide();
            Add(check);
            label = new BaselineText(st.Px(st.Body), primary ? st.Ink : st.Light, 600);
            Add(label);
            rim.AddLight(this);
            this.text = text ?? "";
            label.Set(this.text);
            Lay();
        }

        public View View => this;

        public string Label
        {
            get => text;
            set { value = value ?? ""; if (value == text) return; text = value; label.Set(text); Lay(); }
        }

        public bool Ring
        {
            get => ring;
            set { if (value == ring) return; ring = value; Restyle(); }
        }

        /// <summary>Row mode: null = a button; true/false = a selectable row with (or without) its check mark.</summary>
        public bool? Checked
        {
            get => @checked;
            set { if (value == @checked) return; @checked = value; Lay(); }
        }

        /// <summary>Fixed width in canvas px (rows); 0 = as wide as the text.</summary>
        public float FixedWidth
        {
            get => fixedWidth;
            set { if (value == fixedWidth) return; fixedWidth = value; Lay(); }
        }

        float CheckSpace => @checked != null ? st.Px(40f) : 0f;

        void Lay()
        {
            float w = fixedWidth > 0 ? st.Px(fixedWidth) : Math.Max(st.Px(160f), Basics.Measure(text, st.Px(st.Body), 600) + st.Px(64f) + CheckSpace
                + (icon != null ? st.Px(36f) : 0f));
            ViewW = (int)(w + 2 * pad);
            ViewH = (int)(h + 2 * pad);
            Size2D = new Size2D(ViewW, ViewH);
            float l = pad, t = pad, r = ViewW - pad, b = ViewH - pad;
            Basics.Frame(fill, l, t, r - l, b - t);
            rim.Place(l, t, r - l, b - t);
            // Android: baseline = the shape's centre − (ascent + descent) / 2.
            float baseline = (t + b) / 2 + (Fonts.Ascent(st.Px(st.Body)) - Fonts.Descent(st.Px(st.Body))) / 2;
            float x = l + st.Px(@checked != null || icon != null ? 64f : 32f);
            label.Place(x, baseline, r - st.Px(24f) - x);
            if (icon != null) LineIcons.Centre(icon, LineIcons.Sheet, l + st.Px(40f), (t + b) / 2);
            // The ✓ (Android draws "✓" at left + 26 on the baseline): the design's check mark, its strokes' middle there.
            check.Position2D = new Position2D((int)(l + st.Px(18f)), (int)(baseline - st.Px(24f)));
            Restyle();
        }

        void Restyle()
        {
            bool focus = focused || ring;
            rim.Show(focus);
            uint c = primary ? st.Primary : @checked != null ? (focus ? 0x29FFFFFFu : 0u) : Style.Secondary;
            if (c == 0) fill.Hide();
            else
            {
                fill.Show();
                uint want = focus ? c : ((c >> 24) * 3 / 4) << 24 | (c & 0xFFFFFF);
                if (want != tint) { tint = want; Basics.Tint(fill, want); }
            }
            if (@checked == true) check.Show(); else check.Hide();
        }

        public void Focus(bool on)
        {
            if (on == focused) return;
            focused = on;
            Restyle();
        }

        public bool Key(string k) => false;

        public void Click() => OnClick?.Invoke();
    }

    /// <summary>
    /// „⏭ Abspann überspringen“ (owner 2026-11-29, G1, drafts g1-ueberspringen and g1-automatisch; Android's SkipPill): the
    /// light pill with the skip glyph; counting down (<see cref="Count"/> &gt; 0, „Automatisch“) the passed part of the pill
    /// lies under a darker veil (0..1, in whole seconds) and the seconds left stand at its right end. The ring shows that
    /// OK takes it.
    /// </summary>
    sealed class SkipPill : View
    {
        readonly Style st;
        readonly float pad, h;
        readonly Rim rim;
        readonly ImageView fill, veil, glyph;
        readonly View veilClip;
        readonly BaselineText label, digits;
        string text = "";
        bool ring;
        int count;
        float passed;
        public int ViewW { get; private set; }
        public int ViewH { get; private set; }

        public SkipPill(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            pad = st.Px(st.FocusWidth);
            h = st.Px(st.ButtonHeight);
            rim = new Rim(this, h / 2);
            fill = Style.Fill(h / 2, st.Primary);
            Add(fill);
            // The veil: a whole pill's shape cut at the passed part (its left end keeps the round edge).
            veilClip = Basics.Placed(new View { ClippingMode = ClippingModeType.ClipToBoundingBox });
            veil = Style.Fill(h / 2, 0x2E101D39);
            veilClip.Add(veil);
            Add(veilClip);
            glyph = LineIcons.Picture("skip", LineIcons.Sheet, st.Ink);
            Add(glyph);
            label = new BaselineText(st.Px(st.Body), st.Ink, 600);
            digits = new BaselineText(st.Px(st.Body), st.Ink, 600, HorizontalAlignment.Center);
            Add(label);
            Add(digits);
            rim.AddLight(this);
            Lay();
        }

        public string Label
        {
            get => text;
            set { value = value ?? ""; if (value == text) return; text = value; Name = value; label.Set(text); Lay(); }
        }

        public bool Ring
        {
            get => ring;
            set { if (value == ring) return; ring = value; rim.Show(value); }
        }

        /// <summary>The countdown: [n] seconds left (0: none), [part] of it passed (0..1).</summary>
        public void Count(int n, float part)
        {
            bool wide = (n > 0) != (count > 0);
            count = n;
            passed = Math.Max(0f, Math.Min(1f, part));
            if (wide) Lay(); else Veil();
        }

        public int Seconds => count;

        void Lay()
        {
            float w = st.Px(64f + 32f) + Basics.Measure(text, st.Px(st.Body), 600) + (count > 0 ? st.Px(56f) : 0f);
            ViewW = (int)(w + 2 * pad);
            ViewH = (int)(h + 2 * pad);
            Size2D = new Size2D(ViewW, ViewH);
            float l = pad, t = pad, r = ViewW - pad, b = ViewH - pad;
            Basics.Frame(fill, l, t, r - l, b - t);
            rim.Place(l, t, r - l, b - t);
            veilClip.Position2D = new Position2D((int)l, (int)t);
            Basics.Frame(veil, 0, 0, r - l, b - t);
            LineIcons.Centre(glyph, LineIcons.Sheet, l + st.Px(36f), (t + b) / 2);
            float baseline = (t + b) / 2 + (Fonts.Ascent(st.Px(st.Body)) - Fonts.Descent(st.Px(st.Body))) / 2;
            label.Place(l + st.Px(64f), baseline, r - l);
            digits.Place(r - st.Px(36f), baseline, st.Px(48f));
            Veil();
        }

        /// <summary>The seconds and the veil over the passed part.</summary>
        void Veil()
        {
            if (count <= 0) { digits.Hide(); veilClip.Hide(); return; }
            digits.Set(count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            digits.Show();
            int w = (int)((ViewW - 2 * pad) * passed);
            if (w <= 0) { veilClip.Hide(); return; }
            veilClip.Size2D = new Size2D(w, (int)h);
            veilClip.Show();
        }
    }
}
