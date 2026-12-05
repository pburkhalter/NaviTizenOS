using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Playback
{
    /// <summary>
    /// The control bar under the progress row (docs/design.md → player → menu; Android's ControlBar): transport on the
    /// title's axis on the left (⏮, −10 s, ⏯, +30 s, ⏭), the menus on the right edge. Made once: a key changes only which
    /// button wears the rim (one rim moved, two fills retinted, the name above it set), no focus of its own (the screen
    /// moves <see cref="Selected"/>). Canvas y <see cref="Top"/> … <see cref="Top"/> + <see cref="Height"/>.
    /// </summary>
    sealed class ControlBar : View
    {
        public enum Button { Previous, Back, Play, Forward, Next, Audio, Subtitles, Quality, Speed, Picture, Chapters, Episodes, Info }

        /// <summary>Canvas y of this view and its height: the button's name above, the round buttons below.</summary>
        public const float Top = 884f, Height = 124f, ButtonTop = 932f, LabelBaseline = 916f, Gap = 16f;
        public new const float Size = 64f;
        /// <summary>How far title and progress move up while the bar shows (canvas px).</summary>
        public const float Lift = 76f;

        static readonly Button[] All = (Button[])Enum.GetValues(typeof(Button));
        static readonly string[] IconNames =
        {
            "skip_previous", "replay_10", "play_fill", "forward_30", "skip_next", "volume_up", "subtitles", "high_quality", "speed",
            "aspect_ratio", "list", "video_library", "info",
        };

        public static bool IsTransport(Button b) => b <= Button.Next;

        readonly Style st;
        readonly bool[] shown = new bool[All.Length];
        readonly float[] left = new float[All.Length];
        readonly ImageView[] fills = new ImageView[All.Length], icons = new ImageView[All.Length];
        readonly uint[] tints = new uint[All.Length];
        readonly ImageView pauseIcon;
        readonly Rim rim;
        readonly BaselineText label;
        readonly string[] names;
        readonly string pauseName = T("player.bar.pause");
        Button? selected = Button.Play;
        bool paused, panelOpen;
        /// <summary>
        /// The minimal player (<see cref="Style.Minimal"/>, Fokus's player_menu): the menus as a centred row of their names,
        /// shown instead of the transport while one of them is chosen; the chosen one in a pill (white while no panel is
        /// open). Made once, only in that look.
        /// </summary>
        readonly BaselineText[] menuText;
        readonly float[] menuLeft = new float[All.Length], menuWidth = new float[All.Length];
        readonly ImageView menuPill;
        uint menuPillTint = 1;
        /// <summary>The minimal row's text size, the pill's height and padding, the gap between names (canvas px).</summary>
        const float MenuTextPx = 24f, MenuPillH = 56f, MenuPad = 24f, MenuGap = 8f;

        public ControlBar(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            Size2D = new Size2D((int)Style.CanvasW, st.Ipx(Height));
            names = new string[All.Length];
            for (int i = 0; i < All.Length; i++) { names[i] = Name(All[i]); shown[i] = true; }
            float size = st.Px(Size);
            rim = new Rim(this, size / 2);
            for (int i = 0; i < All.Length; i++)
            {
                fills[i] = Basics.NinePatch(Basics.Fill(size / 2));
                Add(fills[i]);
            }
            rim.AddLight(this);
            for (int i = 0; i < All.Length; i++)
            {
                icons[i] = Style.Icon(IconNames[i], All[i] == Button.Play ? st.Ink : st.Light);
                Add(icons[i]);
            }
            pauseIcon = Style.Icon("pause", st.Ink);
            Add(pauseIcon);
            label = st.Text(st.Caption, 600, st.Light, HorizontalAlignment.Center);
            Add(label);
            if (st.Minimal)
            {
                menuPill = Basics.NinePatch(Basics.Fill(st.Px(MenuPillH) / 2));
                menuPill.Hide();
                Add(menuPill);
                menuText = new BaselineText[All.Length];
                for (int i = 0; i < All.Length; i++)
                {
                    if (IsTransport(All[i])) continue;
                    menuText[i] = st.Text(MenuTextPx, 500, st.Light, HorizontalAlignment.Center);
                    menuText[i].Set(names[i]);
                    menuText[i].Hide();
                    Add(menuText[i]);
                    menuWidth[i] = Basics.Measure(names[i], st.Px(MenuTextPx), 500) + 2 * st.Px(MenuPad);
                }
            }
            Place();
        }

        /// <summary>A panel of the bar is open: the minimal row's chosen name stays in a calm pill instead of the white one.</summary>
        public bool PanelOpen
        {
            get => panelOpen;
            set { if (value == panelOpen) return; panelOpen = value; Restyle(); }
        }

        /// <summary>
        /// The left edge (px) of [b] on the bar: in the minimal row its name's pill, where its panel stands
        /// (<see cref="PlayerMenu"/>); else its round button.
        /// </summary>
        public float RowStart(Button b) => st.Minimal && !IsTransport(b) ? menuLeft[(int)b] : left[(int)b];

        /// <summary>The button with the rim; null = none (the progress row or a floater has the focus).</summary>
        public Button? Selected
        {
            get => selected;
            set { if (value == selected) return; selected = value; Restyle(); }
        }

        /// <summary>⏯ shows "play" while paused, else "pause".</summary>
        public bool Paused
        {
            get => paused;
            set { if (value == paused) return; paused = value; Restyle(); }
        }

        /// <summary>
        /// Which buttons this item offers (⏮/⏭ with episodes around it, Kapitel with chapters, Folgen for episodes) and
        /// whether the TV plays another speed at all (Tizen: Geschwindigkeit left out, docs/research/player-tizen.md §9).
        /// </summary>
        public void Offer(bool previous, bool next, bool chapters, bool episodes, bool speed = true)
        {
            shown[(int)Button.Previous] = previous;
            shown[(int)Button.Next] = next;
            shown[(int)Button.Chapters] = chapters;
            shown[(int)Button.Episodes] = episodes;
            shown[(int)Button.Speed] = speed;
            if (selected is Button s && !shown[(int)s]) selected = Button.Play;
            Place();
        }

        public bool IsShown(Button b) => shown[(int)b];

        /// <summary>Moves the rim [dir] buttons along the bar (-1 left, +1 right); false at an end.</summary>
        public bool Move(int dir)
        {
            int i = (int)(selected ?? Button.Play);
            do { i += dir; } while (i >= 0 && i < All.Length && !shown[i]);
            if (i < 0 || i >= All.Length) return false;
            Selected = All[i];
            return true;
        }

        static new string Name(Button b)
        {
            switch (b)
            {
                case Button.Previous: return T("player.bar.previous");
                case Button.Back: return T("player.bar.back");
                case Button.Play: return T("player.bar.play");
                case Button.Forward: return T("player.bar.forward");
                case Button.Next: return T("player.bar.next");
                case Button.Audio: return T("player.tracks.audio");
                case Button.Subtitles: return T("player.tracks.subtitles");
                case Button.Quality: return T("player.menu.quality");
                case Button.Speed: return T("player.menu.speed");
                case Button.Picture: return T("player.menu.picture");
                case Button.Chapters: return T("player.menu.chapters");
                case Button.Episodes: return T("player.menu.episodes");
                default: return T("player.menu.info");
            }
        }

        /// <summary>Transport from the left margin, menus ending at the right margin.</summary>
        void Place()
        {
            float size = st.Px(Size), gap = st.Px(Gap), top = st.Px(ButtonTop - Top);
            float x = st.Px(st.Margin);
            if (st.Minimal) PlaceMinimal(size, gap, top);
            else
            {
                for (int i = 0; i < All.Length; i++) if (IsTransport(All[i]) && shown[i]) { left[i] = x; x += size + gap; }
                x = st.Px(st.Right);
                for (int i = All.Length - 1; i >= 0; i--) if (!IsTransport(All[i]) && shown[i]) { x -= size; left[i] = x; x -= gap; }
            }
            float inset = size * 0.22f;
            for (int i = 0; i < All.Length; i++)
            {
                if (!shown[i] || st.Minimal && !IsTransport(All[i])) { fills[i].Hide(); icons[i].Hide(); continue; }
                Basics.Frame(fills[i], left[i], top, size, size);
                fills[i].Show();
                // Android's drawable bounds, truncated like setBounds.
                float il = (int)(left[i] + inset), it = (int)(top + inset), ir = (int)(left[i] + size - inset);
                Style.PlaceIcon(icons[i], il, it, ir - il);
                if (All[i] == Button.Play) Style.PlaceIcon(pauseIcon, il, it, ir - il);
            }
            Restyle();
        }

        /// <summary>The transport centred on the page (player.png), the menus' names centred in a row of their own (player_menu.png).</summary>
        void PlaceMinimal(float size, float gap, float top)
        {
            int n = 0;
            float row = 0f;
            for (int i = 0; i < All.Length; i++)
            {
                if (!shown[i]) continue;
                if (IsTransport(All[i])) n++;
                else row += (row > 0 ? st.Px(MenuGap) : 0f) + menuWidth[i];
            }
            float x = (st.Px(Style.CanvasW) - n * size - Math.Max(0, n - 1) * gap) / 2;
            float mx = (st.Px(Style.CanvasW) - row) / 2;
            float baseline = top + size / 2 + (Fonts.Ascent(st.Px(MenuTextPx)) - Fonts.Descent(st.Px(MenuTextPx))) / 2;
            for (int i = 0; i < All.Length; i++)
            {
                if (!shown[i]) continue;
                if (IsTransport(All[i])) { left[i] = x; x += size + gap; continue; }
                menuLeft[i] = mx;
                left[i] = mx;
                menuText[i].Place(mx + menuWidth[i] / 2, baseline, menuWidth[i]);
                mx += menuWidth[i] + st.Px(MenuGap);
            }
        }

        void Restyle()
        {
            if (st.Minimal) { RestyleMinimal(); return; }
            float size = st.Px(Size), top = st.Px(ButtonTop - Top);
            for (int i = 0; i < All.Length; i++)
            {
                var b = All[i];
                uint c = b == Button.Play ? st.Primary : Style.Secondary;
                // Idle a little dimmer on the dark video (as the pills): the focused one stands out.
                uint want = b == selected ? c : ((c >> 24) * 3 / 4) << 24 | (c & 0xFFFFFF);
                if (want != tints[i]) { tints[i] = want; Basics.Tint(fills[i], want); }
            }
            int play = (int)Button.Play;
            bool showPause = shown[play] && !paused;
            if (showPause) { pauseIcon.Show(); icons[play].Hide(); }
            else { pauseIcon.Hide(); if (shown[play]) icons[play].Show(); }
            if (selected is Button s && shown[(int)s])
            {
                int i = (int)s;
                rim.Place(left[i], top, size, size);
                rim.Show(true);
                var text = s == Button.Play && !paused ? pauseName : names[i];
                label.Set(text);
                // Kept inside the margins: the outermost buttons' names do not run off the edge.
                float half = Basics.Measure(text, st.Px(st.Caption), 600) / 2;
                float cx = Math.Max(st.Px(st.Margin) + half, Math.Min(st.Px(st.Right) - half, left[i] + size / 2));
                label.Place(cx, st.Px(LabelBaseline - Top), 2 * half + st.Px(8f));
                label.Show();
            }
            else
            {
                rim.Show(false);
                label.Hide();
            }
        }

        /// <summary>
        /// The minimal look (Android's drawFocus): a menu chosen, the row of the menus' names with the chosen one in a pill
        /// (white while no panel is open) and no transport; else the centred round transport, the focused one white with a
        /// dark sign and its name above it. Only tints, texts and visibility change.
        /// </summary>
        void RestyleMinimal()
        {
            float size = st.Px(Size), top = st.Px(ButtonTop - Top);
            bool menus = selected is Button chosen && !IsTransport(chosen) && shown[(int)chosen];
            int play = (int)Button.Play;
            for (int i = 0; i < All.Length; i++)
            {
                var b = All[i];
                if (!IsTransport(b))
                {
                    bool on = menus && shown[i];
                    if (on != menuText[i].Visibility) { if (on) menuText[i].Show(); else menuText[i].Hide(); }
                    if (on) menuText[i].Color = b == selected && !panelOpen ? Style.LitInk : st.Light;
                    continue;
                }
                if (!shown[i]) continue;
                if (menus) { fills[i].Hide(); icons[i].Hide(); continue; }
                fills[i].Show();
                if (b != Button.Play) icons[i].Show();
                bool lit = b == selected;
                uint want = lit ? Style.Lit : Style.Secondary;
                if (want != tints[i]) { tints[i] = want; Basics.Tint(fills[i], want); }
                uint ink = lit ? Style.LitInk : st.Light;
                Basics.Tint(icons[i], ink);
                if (b == Button.Play) Basics.Tint(pauseIcon, ink);
            }
            bool showPause = !menus && shown[play] && !paused;
            if (showPause) { pauseIcon.Show(); icons[play].Hide(); }
            else { pauseIcon.Hide(); if (shown[play] && !menus) icons[play].Show(); }
            rim.Show(false);
            if (menus)
            {
                int i = (int)selected.Value;
                float ph = st.Px(MenuPillH);
                Basics.Frame(menuPill, menuLeft[i], top + (size - ph) / 2, menuWidth[i], ph);
                uint pill = panelOpen ? Style.Secondary : Style.Lit;
                if (pill != menuPillTint) { menuPillTint = pill; Basics.Tint(menuPill, pill); }
                menuPill.Show();
                label.Hide();
                return;
            }
            menuPill.Hide();
            if (selected is Button s && shown[(int)s])
            {
                int i = (int)s;
                var text = s == Button.Play && !paused ? pauseName : names[i];
                label.Set(text);
                float half = Basics.Measure(text, st.Px(st.Caption), 600) / 2;
                label.Place(left[i] + size / 2, st.Px(LabelBaseline - Top), 2 * half + st.Px(8f));
                label.Show();
            }
            else label.Hide();
        }
    }

    /// <summary>
    /// A dark panel of the design ("#101d39cc", radius 22) with a heading and a vertical list that scrolls with the focus
    /// (Android's MenuPanel): its rows are made when a panel opens and go when it closes; a key only moves the focus and
    /// the list's offset.
    /// </summary>
    sealed class MenuPanel : View
    {
        public const float Pad = 28f, RowWidth = 600f;
        /// <summary>From below the breadcrumb (≈ 140) to <see cref="Bottom"/>.</summary>
        public const float MaxHeight = 692f;
        /// <summary>
        /// Canvas y of the list panels' lower edge (and Info's): above the progress row, whose bar (927 − LIFT = 851) and
        /// total time run under the panel's right end, so both stay readable.
        /// </summary>
        public const float Bottom = 832f;
        /// <summary>Canvas y of the card strips' lower edge (Kapitel, Folgen: margin to margin over title and progress).</summary>
        public const float StripBottom = 880f;

        readonly Style st;
        readonly ImageView bg;
        readonly BaselineText heading;
        readonly View clip, rows;
        readonly List<(View view, float height)> lines = new List<(View, float)>();
        readonly List<IPlayerItem> items = new List<IPlayerItem>();
        readonly List<float> itemTop = new List<float>();
        int focus = -1;
        float scroll, viewport;

        public MenuPanel(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            bg = Style.Fill(st.Radius, st.PanelFill);
            Add(bg);
            heading = st.Text(st.Caption, 600, Style.Dim);
            Add(heading);
            clip = Basics.Placed(new View { ClippingMode = ClippingModeType.ClipChildren });
            Add(clip);
            rows = Basics.Placed(new View());
            clip.Add(rows);
        }

        float HeadingHeight => Fonts.LineHeight(st.Px(st.Caption)) + st.Px(14f);

        /// <summary>Empties the list under [title] (rows are added by the caller, then <see cref="Finish"/>).</summary>
        public void Reset(string title)
        {
            heading.Set(title);
            foreach (var (v, _) in lines) Ui.DisposeTree(v);
            lines.Clear();
            items.Clear();
            itemTop.Clear();
            focus = -1;
            scroll = 0;
        }

        /// <summary>A selectable row (✓ when [checked]); OK runs [pick].</summary>
        public Pill Choice(string label, bool @checked, Action pick)
        {
            var p = new Pill(st, label, primary: false) { Checked = @checked, FixedWidth = RowWidth, OnClick = pick };
            AddItem(p, p.ViewH);
            return p;
        }

        /// <summary>A value that Left/Right (and OK) step through ("Grösse ‹ Mittel ›"): [step] moves it, [text] words it.</summary>
        public ValueRow Value(string label, Func<string> text, Action<int> step)
        {
            var r = new ValueRow(st, label, text, step);
            AddItem(r, r.ViewH);
            return r;
        }

        public void Section(string text)
        {
            var v = Basics.Placed(new View());
            var t = st.Text(st.Caption, 600, Style.Dim);
            t.Set(text);
            st.Place(t, st.FocusWidth + 24f, 22f + Fonts.Ascent(st.Px(st.Caption)) / st.S, RowWidth);
            v.Add(t);
            AddLine(v, st.Px(22f) + Fonts.LineHeight(st.Px(st.Caption)) + st.Px(10f));
        }

        /// <summary>A dim line of explanation (wraps).</summary>
        public void Note(string text)
        {
            var v = Basics.Placed(new View());
            // Android's note is a match_parent row of the list (its maxWidth does not apply then): the rows' width less its padding.
            float w = st.Px(RowWidth + 2 * st.FocusWidth) - st.Px(st.FocusWidth + 24f) - st.Px(24f);
            float lh = Fonts.LineHeight(st.Px(st.Caption));
            int n = PageMetrics.Wrap(text, s => Basics.Measure(s, st.Px(st.Caption), 400), w, 8).Count;
            var t = new BaselineText(st.Px(st.Caption), Style.Dim, 400, HorizontalAlignment.Begin, n, lh);
            t.Place(st.Px(st.FocusWidth + 24f), st.Px(10f) + Fonts.Ascent(st.Px(st.Caption)), w);
            t.Set(text);
            v.Add(t);
            AddLine(v, st.Px(10f) + n * lh + st.Px(6f));
        }

        void AddItem(IPlayerItem item, float height)
        {
            itemTop.Add(ContentHeight());
            items.Add(item);
            AddLine(item.View, height);
        }

        float ContentHeight()
        {
            float h = 0;
            foreach (var (_, lh) in lines) h += lh;
            return h;
        }

        void AddLine(View v, float height)
        {
            v.Position2D = new Position2D(0, (int)ContentHeight());
            rows.Add(v);
            lines.Add((v, height));
        }

        /// <summary>
        /// Lays the panel out for its rows: at most <see cref="MaxHeight"/> tall (longer lists scroll), its lower edge on
        /// [bottom] and its right edge on the right margin.
        /// </summary>
        public void Finish(float bottom = Bottom)
        {
            float pad = st.Px(Pad), content = ContentHeight();
            float width = st.Px(RowWidth) + 2 * st.Px(st.FocusWidth);
            viewport = Math.Min(content, st.Px(MaxHeight) - 2 * pad - HeadingHeight);
            float w = pad + width + pad, h = pad + HeadingHeight + viewport + pad;
            Size2D = new Size2D((int)w, (int)h);
            Position2D = new Position2D((int)(st.Px(st.Right) - w), (int)(st.Px(bottom) - h));
            Basics.Frame(bg, 0, 0, w, h);
            st.Place(heading, (Pad + st.FocusWidth + 24f), Pad + Fonts.Ascent(st.Px(st.Caption)) / st.S, RowWidth);
            Basics.Frame(clip, pad, pad + HeadingHeight, width, viewport);
            Scroll();
        }

        public IPlayerItem Focused => focus >= 0 ? items[focus] : null;

        /// <summary>The focus to [item] of this list (scrolled into view, as Android's ScrollView does).</summary>
        public void Focus(IPlayerItem item)
        {
            int i = items.IndexOf(item);
            if (i < 0) return;
            if (focus >= 0) items[focus].Focus(false);
            focus = i;
            item.Focus(true);
            Scroll();
        }

        /// <summary>The list's keys: Up/Down along the rows, the rest to the focused row; true = used.</summary>
        public bool Key(string k)
        {
            if (focus < 0) return false;
            if (k == "Up" || k == "Down")
            {
                int to = focus + (k == "Down" ? 1 : -1);
                if (to >= 0 && to < items.Count) Focus(items[to]);
                return true;
            }
            if (k == "Return" || k == "KP_Enter") { items[focus].Click(); return true; }
            return items[focus].Key(k);
        }

        /// <summary>The least move that shows the focused row whole.</summary>
        void Scroll()
        {
            if (focus >= 0)
            {
                float top = itemTop[focus], bottom = top + lines[LineOf(items[focus])].height;
                if (bottom - scroll > viewport) scroll = bottom - viewport;
                if (top < scroll) scroll = top;
            }
            scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, ContentHeight() - viewport)));
            rows.Position2D = new Position2D(0, -(int)scroll);
        }

        int LineOf(IPlayerItem item)
        {
            for (int i = 0; i < lines.Count; i++) if (lines[i].view == item.View) return i;
            return 0;
        }
    }

    /// <summary>
    /// A setting inside a panel (Android's ValueRow): the label left, "‹ value ›" right. Left/Right step it ([step] gets
    /// -1/+1), OK steps forward; [valueText] words the value (asked after each step). Focus as the list rows (the design's
    /// rim on a light veil).
    /// </summary>
    sealed class ValueRow : View, IPlayerItem
    {
        readonly Style st;
        readonly Func<string> valueText;
        readonly Action<int> step;
        readonly Rim rim;
        readonly ImageView veil;
        readonly BaselineText label, value;
        bool focused;

        public int ViewW { get; }
        public int ViewH { get; }

        public ValueRow(Style st, string label, Func<string> valueText, Action<int> step)
        {
            this.st = st;
            this.valueText = valueText;
            this.step = step;
            Ui.TopLeftPlaced(this);
            float pad = st.Px(st.FocusWidth), h = st.Px(st.ButtonHeight);
            ViewW = (int)(st.Px(MenuPanel.RowWidth) + 2 * pad);
            ViewH = (int)(h + 2 * pad);
            Size2D = new Size2D(ViewW, ViewH);
            rim = new Rim(this, h / 2);
            veil = Basics.NinePatch(Basics.Fill(h / 2));
            // The minimal player: the focused row white with dark text, no rim.
            Basics.Tint(veil, st.Minimal ? Style.Lit : 0x29FFFFFFu);
            veil.Hide();
            Add(veil);
            this.label = new BaselineText(st.Px(st.Body), st.Light, 600);
            value = new BaselineText(st.Px(st.Body), Style.Dim, 400, HorizontalAlignment.End);
            Add(this.label);
            Add(value);
            rim.AddLight(this);
            float l = pad, t = pad, r = ViewW - pad, b = ViewH - pad;
            Basics.Frame(veil, l, t, r - l, b - t);
            rim.Place(l, t, r - l, b - t);
            float baseline = (t + b) / 2 + (Fonts.Ascent(st.Px(st.Body)) - Fonts.Descent(st.Px(st.Body))) / 2;
            this.label.Set(label);
            this.label.Place(l + st.Px(64f), baseline, st.Px(300f));
            value.Place(r - st.Px(28f), baseline, st.Px(260f));
            Refresh();
        }

        public View View => this;

        void Refresh() => value.Set("‹  " + valueText() + "  ›");

        void Change(int dir)
        {
            step(dir);
            Refresh();
        }

        public void Focus(bool on)
        {
            if (on == focused) return;
            focused = on;
            if (on) veil.Show(); else veil.Hide();
            if (st.Minimal)
            {
                label.Color = on ? Style.LitInk : st.Light;
                value.Color = on ? Style.LitInk : Style.Dim;
                return;
            }
            rim.Show(on);
            value.Color = on ? st.Light : Style.Dim;
        }

        public bool Key(string k)
        {
            if (k == "Left") { Change(-1); return true; }
            if (k == "Right") { Change(1); return true; }
            return false;
        }

        public void Click() => Change(1);
    }
}
