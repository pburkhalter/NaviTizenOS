using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// A line of facts with chips and icons (owner 2026-11-29, drafts c1/c2: „2023– · ab 12 · 3 Staffeln · [Fortlaufend] ·
    /// Drama“, „📅 Nächste Folge: 14. Jan. (S4 · F1)   ★ 7.8“; Android's MetaLine, kompakt.py inline()): texts in the
    /// line's colour, a light chip with 10 px on either side, an icon with its label in ink (the rating bold), a gap. Its
    /// parts are views of the page made once and placed when it is set (a set lays out only the texts that changed).
    /// </summary>
    sealed class MetaLine
    {
        /// <summary>A part: plain text, a chip, an icon with its label, or a gap of [Gap] px.</summary>
        public sealed class Part
        {
            public string Text, Icon;
            public bool Chip, Bold;
            public float Gap;

            public static Part Of(string text) => new Part { Text = text };
            public static Part ChipOf(string label, string icon = null) => new Part { Text = label, Chip = true, Icon = icon };
            public static Part IconOf(string icon, string label, bool bold = false) => new Part { Icon = icon, Text = label, Bold = bold };
            public static Part GapOf(float px) => new Part { Gap = px };
        }

        const float ChipH = 34f, ChipPad = 14f, ChipMargin = 10f, IconRoom = 28f;
        readonly FixedLayer layer;
        readonly Theme th;
        readonly float x, baseline, width, size;
        readonly uint color;
        readonly List<BaselineText> texts = new List<BaselineText>(), chipTexts = new List<BaselineText>();
        readonly List<ImageView> icons = new List<ImageView>(), chips = new List<ImageView>(), chipIcons = new List<ImageView>();
        readonly List<string> iconNames = new List<string>(), chipIconNames = new List<string>();

        public MetaLine(FixedLayer layer, Theme th, float x, float baseline, float width, float size, uint color)
        {
            this.layer = layer;
            this.th = th;
            this.x = x;
            this.baseline = baseline;
            this.width = width;
            this.size = size;
            this.color = color;
        }

        /// <summary>
        /// Tizen: [texts] labels, [icons] icons and [chips] chips made ahead (hidden), so the first <see cref="Set"/> only
        /// binds them (a first opening makes no views in its key's frame).
        /// </summary>
        public void Prepare(int texts, int icons, int chips)
        {
            for (int i = this.texts.Count; i < texts; i++) Label(i, size, color, 400).Hide();
            for (int i = this.icons.Count; i < icons; i++) { Add(this.icons, LineIcons.Picture("star_filled", LineIcons.Meta, th.Ink)).Hide(); iconNames.Add("star_filled"); }
            for (int i = this.chips.Count; i < chips; i++) Add(this.chips, Basics.NinePatch(Basics.Fill(th.Px(ChipH / 2)))).Hide();
            for (int i = chipTexts.Count; i < chips; i++) ChipText(i).Hide();
            for (int i = chipIcons.Count; i < chips; i++) ChipIcon(i, "half").Hide();
        }

        /// <summary>Shows [parts] from the line's start; its last text is cut at the line's width.</summary>
        public void Set(IReadOnlyList<Part> parts)
        {
            int t = 0, ic = 0, ch = 0;
            float at = x, right = x + width;
            foreach (var p in parts)
            {
                if (p.Gap > 0) { at += p.Gap; continue; }
                if (string.IsNullOrEmpty(p.Text) && p.Icon == null) continue;
                if (p.Chip)
                {
                    // A chip with a state's icon (H2: „◐ Teilweise verfügbar“): the icon's 17 px and 8 more before the label.
                    float room = p.Icon != null ? th.Px(LineIcons.Chip + 8f) : 0f;
                    float cw = th.Px(2 * ChipPad) + room + Basics.Measure(p.Text, th.Caption, 600), cx = at + th.Px(ChipMargin);
                    float top = baseline - size * 0.36f - th.Px(ChipH / 2);
                    var fill = ch < chips.Count ? chips[ch] : Add(chips, Basics.NinePatch(Basics.Fill(th.Px(ChipH / 2))));
                    ch++;
                    Basics.Tint(fill, th.ChipLight);
                    Basics.Frame(fill, cx, top, cw, th.Px(ChipH));
                    fill.Show();
                    if (p.Icon != null)
                    {
                        var ci = ChipIcon(ch - 1, p.Icon);
                        LineIcons.Centre(ci, LineIcons.Chip, cx + th.Px(ChipPad) + LineIcons.Chip / 2f, top + th.Px(ChipH / 2));
                        ci.Show();
                    }
                    else if (ch - 1 < chipIcons.Count) chipIcons[ch - 1].Hide();
                    var label = ChipText(ch - 1);
                    label.Show();
                    label.Set(p.Text);
                    label.Place(cx + th.Px(ChipPad) + room, top + th.Px(ChipH / 2) + th.Caption * 0.36f, cw);
                    at = cx + cw + th.Px(ChipMargin);
                    continue;
                }
                uint c = color;
                if (p.Icon != null)
                {
                    c = th.Ink;
                    int px = LineIcons.Meta;
                    var v = ic < icons.Count ? icons[ic] : Add(icons, LineIcons.Picture(p.Icon, px, c));
                    if (ic >= iconNames.Count) iconNames.Add(p.Icon);
                    else if (iconNames[ic] != p.Icon) { iconNames[ic] = p.Icon; LineIcons.Set(v, p.Icon, px); }
                    LineIcons.Centre(v, px, at + th.Px(11f), baseline - size * 0.36f);
                    v.Show();
                    ic++;
                    at += th.Px(IconRoom);
                }
                if (!string.IsNullOrEmpty(p.Text))
                {
                    int weight = p.Bold ? 700 : 400;
                    var label = Label(t++, size, c, weight);
                    label.Set(p.Text);
                    float w = Basics.Measure(p.Text, size, weight);
                    label.Place(at, baseline, Math.Max(1f, Math.Min(w + th.Px(4f), right - at)));
                    at += w;
                }
            }
            for (; t < texts.Count; t++) texts[t].Hide();
            for (; ic < icons.Count; ic++) icons[ic].Hide();
            for (int c = ch; c < chipTexts.Count; c++) chipTexts[c].Hide();
            for (int c = ch; c < chipIcons.Count; c++) chipIcons[c].Hide();
            for (; ch < chips.Count; ch++) chips[ch].Hide();
        }

        /// <summary>A chip's icon (ink, 17 px), made once per chip and set to [icon].</summary>
        ImageView ChipIcon(int i, string icon)
        {
            while (chipIcons.Count <= i)
            {
                var v = LineIcons.Picture(icon, LineIcons.Chip, th.Ink);
                layer.Add(v);
                chipIcons.Add(v);
                chipIconNames.Add(icon);
            }
            if (chipIconNames[i] != icon) { chipIconNames[i] = icon; LineIcons.Set(chipIcons[i], icon, LineIcons.Chip); }
            return chipIcons[i];
        }

        /// <summary>A chip's label (caption, bold, ink), made once per chip.</summary>
        BaselineText ChipText(int i)
        {
            while (chipTexts.Count <= i)
            {
                var l = new BaselineText(th.Caption, th.Ink, 600);
                layer.Add(l);
                chipTexts.Add(l);
            }
            return chipTexts[i];
        }

        BaselineText Label(int i, float sz, uint c, int weight)
        {
            BaselineText l;
            if (i < texts.Count) l = texts[i];
            else { l = new BaselineText(sz, c, weight); layer.Add(l); texts.Add(l); }
            l.Color = c;
            l.Weight = weight;
            l.Show();
            return l;
        }

        /// <summary>A picture made for the line: kept in [into] and put into the page's layer.</summary>
        ImageView Add(List<ImageView> into, ImageView v)
        {
            into.Add(v);
            layer.Add(v);
            return v;
        }
    }
}
