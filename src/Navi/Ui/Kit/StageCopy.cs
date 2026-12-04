using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// The words of the Apps page's stage (Android's ui/kit/StageCopy.kt, owner 2026-12-04, drafts `docs/design/apps/` b1,
    /// b2, b4, b6), one view for every design (<see cref="Style"/> holds its sizes and colours): the app chip (its icon and a
    /// line, „● Live-TV · jetzt auf Alpen 1“), the kind line, the title, the facts („Dokumentation | noch 32 Min.“), a
    /// progress line, „Danach: …“, or while arranging a paragraph and the keys („‹ › verschieben · OK ablegen · Zurück
    /// abbrechen“). Tizen (no canvas): retained views made once — texts set only when they change (the label budget),
    /// shapes tinted 9-patches — placed in <see cref="Bind"/>. <see cref="ActionsTop"/> says where the stage's buttons go
    /// (y in this view).
    /// </summary>
    sealed class StageCopy : FixedLayer
    {
        /// <summary>A design's sizes (px) and colours; the gaps follow pages_apps.py (top of each line to the one before).</summary>
        public sealed class Style
        {
            public float Chip, ChipText, ChipGap, Kind, KindTop, Title, TitleTop, TitleTopAfterKind, TitleLine, Meta, MetaGap;
            public float BarW, BarH, BarGap, Next, NextGap, ActionsGap, ArrangeTitle, Paragraph;
            public uint Ink, Soft, Muted, Accent, Track, ChipFill;
        }

        /// <summary>What the stage says; [Keys] (arranging): each a group of key caps and its word.</summary>
        public sealed class Model
        {
            public string Chip = "", Kind = "", Title = "", Next = "", Paragraph = "";
            public bool ChipLive, KindLive;
            public IReadOnlyList<string> Meta = new string[0];
            public float Progress = -1f;
            public IReadOnlyList<(IReadOnlyList<string> caps, string word)> Keys = new (IReadOnlyList<string>, string)[0];
        }

        /// <summary>b4: from the chip to „Anordnen“.</summary>
        const float ArrangeGap = 30f;
        const int MetaParts = 3, Caps = 4, Words = 3;

        readonly Theme th;
        readonly Style s;
        readonly ImageView chipBox, chipIcon, chipDot, kindDot, barTrack, barDone;
        readonly BaselineText chipText, kind, title, arrangeTitle, next, paragraph;
        readonly BaselineText[] meta = new BaselineText[MetaParts];
        readonly ImageView[] seps = new ImageView[MetaParts - 1];
        readonly ImageView[] capBoxes = new ImageView[Caps];
        readonly BaselineText[] capTexts = new BaselineText[Caps];
        readonly BaselineText[] words = new BaselineText[Words];
        string iconShown;
        bool glyphShown;
        float width;

        /// <summary>Where the buttons under the words go (y in this view), after <see cref="Bind"/>.</summary>
        public float ActionsTop { get; private set; }

        public StageCopy(Theme th, Style s)
        {
            this.th = th;
            this.s = s;
            chipBox = Shape(s.Chip * 0.22f, s.ChipFill);
            chipIcon = Add2(Basics.Placed(new ImageView()));
            chipDot = Shape(Px(5f), s.Accent);
            chipText = Label(s.ChipText, s.Ink, 500);
            kindDot = Shape(Px(5f), s.Accent);
            kind = Label(s.Kind, s.Soft, 400);
            title = Label(s.Title, s.Ink, 700);
            arrangeTitle = Label(s.ArrangeTitle, s.Ink, 700);
            for (int i = 0; i < MetaParts; i++) meta[i] = Label(s.Meta, s.Soft, 400);
            for (int i = 0; i < seps.Length; i++) seps[i] = Shape(0f, s.Muted);
            barTrack = Shape(s.BarH / 2, s.Track);
            barDone = Shape(s.BarH / 2, s.Ink);
            next = Label(s.Next, s.Muted, 400);
            paragraph = Label(s.Paragraph, s.Soft, 400);
            for (int i = 0; i < Caps; i++)
            {
                capBoxes[i] = Shape(Px(10f), s.ChipFill);
                capTexts[i] = Label(Px(20f), s.Ink, 500, HorizontalAlignment.Center);
            }
            for (int i = 0; i < Words; i++) words[i] = Label(s.Meta, s.Soft, 400);
            Basics.Frame(chipBox, 0, 0, s.Chip, s.Chip);
        }

        float Px(float v) => th.Px(v);

        T Add2<T>(T v) where T : View { Add(v); return v; }

        ImageView Shape(float radius, uint color)
        {
            var v = Basics.NinePatch(Basics.Fill(Math.Max(1f, radius)));
            Basics.Tint(v, color);
            v.Hide();
            Add(v);
            return v;
        }

        BaselineText Label(float size, uint color, int weight, HorizontalAlignment align = HorizontalAlignment.Begin)
        {
            var t = new BaselineText(size, color, weight, align);
            t.Hide();
            Add(t);
            return t;
        }

        /// <summary>The view's width (the title is cut to it).</summary>
        public void SetWidth(float w) => width = w;

        /// <summary>
        /// The chip's picture: the app's icon file, else ([glyph], an icon name of res/images) the sign on the chip's box,
        /// tinted in the ink.
        /// </summary>
        public void Icon(string file, string glyph)
        {
            var want = file ?? Ui.Res(Ui.Icon(glyph));
            bool isGlyph = file == null;
            if (want == iconShown) return;
            iconShown = want;
            chipIcon.ResourceUrl = want;
            if (isGlyph != glyphShown || isGlyph) Basics.Tint(chipIcon, isGlyph ? s.Ink : 0xFFFFFFFFu);
            glyphShown = isGlyph;
            float g = isGlyph ? s.Chip * 0.56f : s.Chip;
            Basics.Frame(chipIcon, (s.Chip - g) / 2, (s.Chip - g) / 2, g, g);
            chipIcon.Show();
            chipBox.Show();
        }

        static void Show(View v, bool on) { if (on) v.Show(); else v.Hide(); }

        /// <summary>Shows [m]; the buttons' place follows (<see cref="ActionsTop"/>).</summary>
        public void Bind(Model m)
        {
            bool arranging = m.Keys.Count > 0;
            float w = width > 0 ? width : th.CanvasW;
            // The chip: its box with the icon, then its line (a dot before it while live).
            float x = s.Chip + s.ChipGap;
            Show(chipDot, m.ChipLive);
            if (m.ChipLive) { Basics.Frame(chipDot, x, s.Chip / 2 - Px(5f), Px(10f), Px(10f)); x += Px(20f); }
            chipText.Set(m.Chip);
            chipText.Place(x, s.Chip / 2 + s.ChipText * 0.36f, w - x);
            chipText.Show();
            // Arranging (b4): the title, the paragraph and the keys.
            Show(kind, !arranging && m.Kind.Length > 0);
            Show(kindDot, !arranging && m.Kind.Length > 0 && m.KindLive);
            Show(title, !arranging);
            Show(arrangeTitle, arranging);
            Show(paragraph, arranging);
            Show(next, !arranging && m.Next.Length > 0);
            Show(barTrack, !arranging && m.Progress >= 0f && m.Progress <= 1f);
            Show(barDone, !arranging && m.Progress > 0f && m.Progress <= 1f);
            if (arranging) { BindArrange(m, w); return; }
            foreach (var c in capBoxes) c.Hide();
            foreach (var c in capTexts) c.Hide();
            foreach (var c in words) c.Hide();
            if (m.Kind.Length > 0)
            {
                float kb = s.Chip + s.KindTop + s.Kind * 0.95f, kx = 0f;
                if (m.KindLive) { Basics.Frame(kindDot, 0, kb - s.Kind * 0.36f - Px(5f), Px(10f), Px(10f)); kx = Px(20f); }
                kind.Set(m.Kind);
                kind.Place(kx, kb, w - kx);
            }
            float top = m.Kind.Length > 0 ? s.TitleTopAfterKind : s.TitleTop;
            title.Set(m.Title);
            title.Place(0, top + s.Title * 0.80f, w);
            top += s.TitleLine;
            float mx = 0f;
            float mb = top + s.MetaGap + s.Meta * 0.92f;
            for (int i = 0; i < MetaParts; i++)
            {
                var part = i < m.Meta.Count ? m.Meta[i] ?? "" : "";
                if (i > 0) seps[i - 1].Hide();
                if (part.Length == 0) { meta[i].Hide(); continue; }
                if (i > 0 && mx > 0)
                {
                    mx += Px(16f);
                    Basics.Frame(seps[i - 1], mx, mb - s.Meta * 0.78f, Math.Max(1f, Px(1.5f)), s.Meta * 0.84f);
                    seps[i - 1].Show();
                    mx += Px(17.5f);
                }
                meta[i].Set(part);
                meta[i].Place(mx, mb, Math.Max(1f, w - mx));
                meta[i].Show();
                mx += Basics.Measure(part, s.Meta);
            }
            float y = top;
            if (m.Meta.Count > 0) y += s.MetaGap + s.Meta * 1.2f;
            if (m.Progress >= 0f && m.Progress <= 1f)
            {
                float by = y + s.BarGap;
                Basics.Frame(barTrack, 0, by, s.BarW, s.BarH);
                Basics.Frame(barDone, 0, by, Math.Max(s.BarH, s.BarW * m.Progress), s.BarH);
                y = by + s.BarH;
            }
            if (m.Next.Length > 0)
            {
                next.Set(m.Next);
                next.Place(0, y + s.NextGap + s.Next * 0.92f, w);
                y += s.NextGap + s.Next * 1.25f;
            }
            ActionsTop = y + s.ActionsGap;
        }

        void BindArrange(Model m, float w)
        {
            foreach (var p in meta) p.Hide();
            foreach (var p in seps) p.Hide();
            float top = s.Chip + Px(ArrangeGap);
            arrangeTitle.Set(m.Title);
            arrangeTitle.Place(0, top + s.ArrangeTitle * 0.80f, w);
            top += s.TitleLine;
            paragraph.Set(m.Paragraph);
            paragraph.Place(0, top + s.MetaGap + s.Paragraph * 0.92f, w);
            top += s.MetaGap + s.Meta * 1.2f + Px(34f);
            float h = Px(40f), x = 0f;
            int cap = 0, word = 0;
            foreach (var (caps, wd) in m.Keys)
            {
                foreach (var c in caps)
                {
                    if (cap >= Caps) break;
                    float cw = Math.Max(Px(44f), Basics.Measure(c, Px(20f), 500) + Px(20f));
                    Basics.Frame(capBoxes[cap], x, top, cw, h);
                    capBoxes[cap].Show();
                    capTexts[cap].Set(c);
                    capTexts[cap].Place(x + cw / 2, top + h / 2 + Px(20f) * 0.36f, cw);
                    capTexts[cap].Show();
                    cap++;
                    x += cw + Px(12f);
                }
                if (word < Words)
                {
                    words[word].Set(wd);
                    words[word].Place(x, top + h / 2 + s.Meta * 0.36f, Math.Max(1f, w - x));
                    words[word].Show();
                    word++;
                    x += Basics.Measure(wd, s.Meta) + Px(28f);
                }
            }
            for (; cap < Caps; cap++) { capBoxes[cap].Hide(); capTexts[cap].Hide(); }
            for (; word < Words; word++) words[word].Hide();
            ActionsTop = top + h + s.ActionsGap;
        }
    }
}
