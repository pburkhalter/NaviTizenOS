using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Playback
{
    /// <summary>A picture card of a strip (a chapter, an episode): still, title, a second line, progress; the rim when focused.</summary>
    sealed class MenuCard : View, IPlayerItem
    {
        public const float CardW = 288f, CardH = 162f, CardTotalH = 238f;

        readonly Style st;
        readonly float pad, imgW, imgH;
        readonly Rim rim;
        readonly RoundImage still;
        readonly View track, bar;
        readonly ImageView badge;
        readonly BaselineText now, title, line;
        float progress = -1f;
        bool current, focused;

        /// <summary>Asked for its still once it is near the focus (the strip loads only those).</summary>
        public string Image;
        public bool Requested;
        public Action OnClick;
        /// <summary>It got the focus (the strip loads the stills around it).</summary>
        public Action OnFocus;
        public int ViewW { get; }
        public int ViewH { get; }

        public MenuCard(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            pad = st.Px(st.FocusWidth);
            imgW = st.Px(CardW);
            imgH = st.Px(CardH);
            ViewW = (int)(imgW + 2 * pad);
            ViewH = (int)(st.Px(CardTotalH) + 2 * pad);
            Size2D = new Size2D(ViewW, ViewH);
            float rad = st.Px(16f);
            rim = new Rim(this, rad);
            rim.Place(pad, pad, imgW, imgH);
            still = new RoundImage();
            still.Shape((int)imgW, (int)imgH, rad, 0x33FFFFFF, 0x33FFFFFF);
            still.Position2D = new Position2D((int)pad, (int)pad);
            Add(still);
            float barH = st.Px(6f), barY = pad + imgH - barH - st.Px(10f);
            track = Basics.Box((int)(imgW - rad), (int)barH);
            track.BackgroundColor = Colors.Of(Style.Track);
            track.Position2D = new Position2D((int)(pad + rad / 2), (int)barY);
            bar = Basics.Box(0, (int)barH);
            bar.BackgroundColor = Colors.Of(st.Light);
            bar.Position2D = new Position2D((int)(pad + rad / 2), (int)barY);
            track.Hide();
            bar.Hide();
            Add(track);
            Add(bar);
            var nowText = T("player.episode.playing");
            float nowW = Basics.Measure(nowText, st.Px(st.Caption), 400) + st.Px(24f);
            badge = Style.Fill(st.Px(16f), st.BadgeFill);
            Basics.Frame(badge, pad + st.Px(10f), pad + st.Px(10f), nowW, st.Px(32f));
            badge.Hide();
            Add(badge);
            now = st.Text(st.Caption, 400, st.Light);
            now.Set(nowText);
            now.Place(pad + st.Px(22f), pad + st.Px(26f) + st.Px(st.Caption) * 0.35f, nowW);
            now.Hide();
            Add(now);
            rim.AddLight(this);
            title = st.Text(st.Body, 600, st.Light);
            line = st.Text(st.Caption, 400, Style.Dim);
            title.Place(pad + st.Px(4f), pad + imgH + st.Px(36f), imgW - st.Px(8f));
            line.Place(pad + st.Px(4f), pad + imgH + st.Px(66f), imgW - st.Px(8f));
            Add(title);
            Add(line);
        }

        public View View => this;

        /// <summary>Texts set once per card (DALi ellipsizes them at the card's width).</summary>
        public void Bind(string title, string line)
        {
            this.title.Set(title);
            this.line.Set(line);
        }

        /// <summary>0..1 watched (a bar along the still's lower edge), negative = none.</summary>
        public float Progress
        {
            get => progress;
            set
            {
                progress = value;
                if (value > 0f)
                {
                    float rad = st.Px(16f);
                    bar.Size2D = new Size2D((int)((imgW - rad) * Math.Min(1f, value)), (int)st.Px(6f));
                    track.Show();
                    bar.Show();
                }
                else { track.Hide(); bar.Hide(); }
            }
        }

        /// <summary>Marks the item that plays now ("Läuft").</summary>
        public bool Current
        {
            get => current;
            set { current = value; if (value) { badge.Show(); now.Show(); } else { badge.Hide(); now.Hide(); } }
        }

        /// <summary>The still (a local file at the card's size), or null for the placeholder.</summary>
        public void SetStill(string file) => still.Set(file);

        public void Focus(bool on)
        {
            if (on == focused) return;
            focused = on;
            rim.Show(on);
            if (on) OnFocus?.Invoke();
        }

        public bool Key(string k) => false;

        public void Click() => OnClick?.Invoke();
    }

    /// <summary>
    /// Kapitel and Folgen: a full-width panel above the bar with a heading and a row of <see cref="MenuCard"/>s that scrolls
    /// with the focus (Android's CardStrip). Stills load only for the cards near the focus (<see cref="Near"/>).
    /// </summary>
    sealed class CardStrip : View
    {
        public const float Gap = 24f;
        /// <summary>Five and a half cards show; the stills of a screen's worth on each side of the focus load.</summary>
        public const int Ahead = 6;

        readonly Style st;
        readonly ImageView bg;
        readonly BaselineText heading, status;
        readonly View clip, row;
        readonly List<MenuCard> cards = new List<MenuCard>();
        int focus = -1;
        float scroll;

        public CardStrip(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            bg = Style.Fill(st.Radius, st.PanelFill);
            Add(bg);
            heading = st.Text(st.Caption, 600, Style.Dim);
            status = st.Text(st.Body, 400, Style.Dim);
            Add(heading);
            Add(status);
            clip = Basics.Placed(new View { ClippingMode = ClippingModeType.ClipChildren });
            Add(clip);
            row = Basics.Placed(new View());
            clip.Add(row);
        }

        public IReadOnlyList<MenuCard> Cards => cards;

        /// <summary>Empties the row under [title]; [line] a status ("Folgen werden geladen …") until cards come.</summary>
        public void Reset(string title, string line = "")
        {
            heading.Set(title);
            status.Set(line);
            if (line.Length == 0) status.Hide(); else status.Show();
            foreach (var c in cards) Ui.DisposeTree(c);
            cards.Clear();
            focus = -1;
            scroll = 0;
            Finish();
        }

        public void Add(MenuCard card)
        {
            status.Hide();
            card.Position2D = new Position2D((int)(cards.Count * (card.ViewW + st.Px(Gap - 2 * st.FocusWidth))), 0);
            row.Add(card);
            cards.Add(card);
        }

        /// <summary>Lays the strip out: margin to margin, its lower edge above the bar's labels.</summary>
        public void Finish()
        {
            float pad = st.Px(MenuPanel.Pad), w = st.Px(Style.CanvasW - 2 * st.Margin);
            float headH = Fonts.LineHeight(st.Px(st.Caption)) + st.Px(14f);
            float statusH = status.Visibility ? st.Px(12f) + Fonts.LineHeight(st.Px(st.Body)) + st.Px(12f) : 0f;
            float cardsH = cards.Count > 0 ? cards[0].ViewH : 0f;
            float h = pad + headH + statusH + cardsH + pad;
            Size2D = new Size2D((int)w, (int)h);
            Position2D = new Position2D(st.Ipx(st.Margin), (int)(st.Px(MenuPanel.StripBottom) - h));
            Basics.Frame(bg, 0, 0, w, h);
            float textX = pad + st.Px(st.FocusWidth + 4f);
            heading.Place(textX, pad + Fonts.Ascent(st.Px(st.Caption)), w - 2 * textX);
            status.Place(textX, pad + headH + st.Px(12f) + Fonts.Ascent(st.Px(st.Body)), w - 2 * textX);
            Basics.Frame(clip, pad, pad + headH + statusH, w - 2 * pad, cardsH);
            Scroll();
        }

        /// <summary>The cards within <see cref="Ahead"/> of index [i]: those load their stills.</summary>
        public void Near(int i, Action<MenuCard> load)
        {
            for (int k = Math.Max(0, i - Ahead); k < Math.Min(cards.Count, i + Ahead + 1); k++)
            {
                var c = cards[k];
                if (!c.Requested && c.Image != null) { c.Requested = true; load(c); }
            }
        }

        public int IndexOf(MenuCard c) => cards.IndexOf(c);

        public MenuCard Focused => focus >= 0 ? cards[focus] : null;

        public void Focus(MenuCard c)
        {
            int i = cards.IndexOf(c);
            if (i < 0) return;
            if (focus >= 0) cards[focus].Focus(false);
            focus = i;
            Scroll();
            c.Focus(true);
        }

        /// <summary>Left/Right along the cards, OK the focused one; true = used.</summary>
        public bool Key(string k)
        {
            if (focus < 0) return false;
            if (k == "Left" || k == "Right")
            {
                int to = focus + (k == "Right" ? 1 : -1);
                if (to >= 0 && to < cards.Count) Focus(cards[to]);
                return true;
            }
            if (k == "Return" || k == "KP_Enter") { cards[focus].Click(); return true; }
            return false;
        }

        /// <summary>The least move that shows the focused card whole (Android's HorizontalScrollView).</summary>
        void Scroll()
        {
            float view = clip.SizeWidth;
            if (focus >= 0 && view > 0)
            {
                var c = cards[focus];
                float l = c.PositionX, r = l + c.ViewW;
                if (r - scroll > view) scroll = r - view;
                if (l < scroll) scroll = l;
            }
            float total = cards.Count == 0 ? 0 : cards[cards.Count - 1].PositionX + cards[cards.Count - 1].ViewW;
            scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, total - view)));
            row.Position2D = new Position2D(-(int)scroll, 0);
        }
    }

    /// <summary>Info: label and value rows in a panel (Android's InfoPanel); not focusable (Back or Info closes it).</summary>
    sealed class InfoPanel : View
    {
        public const float LabelW = 220f, ValueW = 560f;

        readonly Style st;
        readonly ImageView bg;
        readonly BaselineText heading;
        readonly List<(BaselineText label, BaselineText value)> rows = new List<(BaselineText, BaselineText)>();

        public InfoPanel(Style st)
        {
            this.st = st;
            Ui.TopLeftPlaced(this);
            bg = Style.Fill(st.Radius, st.PanelFill);
            Add(bg);
            heading = st.Text(st.Caption, 600, Style.Dim);
            Add(heading);
        }

        /// <summary>The rows, the same views as before (a refresh while it is open changes only their texts).</summary>
        public void Show(string title, IReadOnlyList<KeyValuePair<string, string>> values)
        {
            heading.Set(title);
            float lh = Fonts.LineHeight(st.Px(st.Caption));
            while (rows.Count > values.Count)
            {
                var last = rows[rows.Count - 1];
                Ui.DisposeTree(last.label);
                Ui.DisposeTree(last.value);
                rows.RemoveAt(rows.Count - 1);
            }
            while (rows.Count < values.Count)
            {
                var l = st.Text(st.Caption, 600, Style.Dim);
                var v = new BaselineText(st.Px(st.Caption), st.Light, 400, HorizontalAlignment.Begin, 2, lh);
                Add(l);
                Add(v);
                rows.Add((l, v));
            }
            float pad = st.Px(MenuPanel.Pad + 8f), widest = 0f;
            float[] heights = new float[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                float w = Basics.Measure(values[i].Value, st.Px(st.Caption), 400);
                widest = Math.Max(widest, Math.Min(w, st.Px(ValueW)));
                heights[i] = w > st.Px(ValueW) ? 2 * lh : lh;
            }
            float y = pad + lh + st.Px(16f);
            for (int i = 0; i < values.Count; i++)
            {
                var (l, v) = rows[i];
                l.Set(values[i].Key);
                v.Place(pad + st.Px(LabelW), y + st.Px(6f) + Fonts.Ascent(st.Px(st.Caption)), st.Px(ValueW));
                v.Set(values[i].Value);
                l.Place(pad, y + st.Px(6f) + Fonts.Ascent(st.Px(st.Caption)), st.Px(LabelW));
                y += st.Px(6f) + heights[i] + st.Px(6f);
            }
            float w2 = pad + st.Px(LabelW) + widest + pad, h = y + pad;
            Size2D = new Size2D((int)w2, (int)h);
            Position2D = new Position2D((int)(st.Px(st.Right) - w2), (int)(st.Px(MenuPanel.Bottom) - h));
            Basics.Frame(bg, 0, 0, w2, h);
            heading.Place(pad, pad + Fonts.Ascent(st.Px(st.Caption)), st.Px(LabelW + ValueW));
        }
    }
}
