using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Focus
{
    /// <summary>
    /// The geometry of Fokus's split list (Android's FocusSplitPage; docs/designs/fokus/einstellungen*.png): the rows at the
    /// left (<see cref="FRow"/>, 720 × 58, under small muted headings), the focused one explained at the right in plain text —
    /// its name big, its value muted, up to five lines about it, and a choice's values under that (the current one marked).
    /// No panel, no action button: OK on the row does what Klar's panel action did. Tizen: every label is made once; an
    /// explanation sets texts (the label budget spreads them) and moves the lower parts by their baselines.
    /// </summary>
    abstract class FocusSplitPage : StackPage
    {
        /// <summary>The list's top (design px): under the header line.</summary>
        public const float ListTop = 150f;
        const int MaxOptions = 6;
        const float OptionsTop = 420f, OptionGap = 64f;

        protected readonly float RowW, RowH;
        readonly int rim;
        protected readonly ScrollList List = new ScrollList();
        protected readonly ListSteps Steps;
        readonly float textX, textW;
        readonly BaselineText hero, meta, desc, technical;
        readonly BaselineText[] optNames = new BaselineText[MaxOptions], optDescs = new BaselineText[MaxOptions];
        readonly ImageView[] optDots = new ImageView[MaxOptions], optChecks = new ImageView[MaxOptions];
        readonly ImageView[] optBacks = new ImageView[MaxOptions];
        float shiftHead = -1f, shiftOpts = -1f;
        /// <summary>The row the right side explains.</summary>
        protected FocusItem ShownRow;

        protected FocusSplitPage(IStackHost host) : base(host)
        {
            RowW = Px(720f);
            RowH = Px(58f);
            // The list starts at ListTop itself (the mockup's .list top 150, Android 552a20b): each row's slot carries its rim
            // (RowH + 2 × rim + 2), so the first row's shape and the first heading's box begin at ListTop, no pad above.
            rim = Basics.RimPad(Th);
            Put(List, M, Px(ListTop), RowW, Px(Basics.ContentBottom - ListTop));
            // No section heading alone at the list's bottom (Android 10b3712).
            List.KeepWithNext = c => c is SlotText;
            Steps = new ListSteps(List);
            textX = M + Px(864f);
            textW = Px(760f);
            hero = Text(Px(52f), Th.Ink, 700, textX, Px(195f), textW, maxLines: 2);
            meta = Text(Px(24f), Th.Muted, 400, textX, Px(240f), textW);
            desc = Text(Px(24f), Th.Ink, 300, textX, Px(292f), textW, maxLines: 5);
            technical = Text(Px(23f), Th.Ink, 400, textX, Px(292f), textW, maxLines: 6);
            // A choice's options under the explanation: in a step of their own when the page is built ahead (Basics.Ahead:
            // Einstellungen' build was ≈ 160 views, ≈ 115 ms of DALi work on the Q60R by the preview's counts).
            Basics.Ahead(MakeOptions);
            Shift(0f, 0f);
        }

        void MakeOptions()
        {
            if (optionsMade) return;
            for (int i = 0; i < MaxOptions; i++)
            {
                optBacks[i] = Put(Basics.NinePatch(Basics.Fill(Px(12f))), textX, 0, Px(680f), Px(56f));
                Basics.Tint(optBacks[i], Th.Calm);
                optBacks[i].Hide();
                optNames[i] = Text(Px(26f), Th.Ink, 400, textX + Px(20f), 0, Px(560f));
                optDescs[i] = Text(Px(20f), Th.Muted, 400, textX + Px(20f), 0, Px(520f));
                optDots[i] = Put(Basics.Picture("design_dot_22.png", 22, 22), 0, 0, Px(11f), Px(11f));
                Basics.Tint(optDots[i], Th.Ink);
                optDots[i].Hide();
                optChecks[i] = Put(Basics.Picture("design_icon_check.png", 32, 32), 0, 0, Px(22f), Px(22f));
                Basics.Tint(optChecks[i], Th.Ink);
                optChecks[i].Hide();
            }
            optionsMade = true;
            PlaceOptions();
        }

        bool optionsMade;

        /// <summary>Fokus's settings take the calm night sky of the design's settings art (its colour field).</summary>
        public override string Art => Th.Pages.TryGetValue("settings", out var a) ? a : null;

        /// <summary>The right side: [label] big, [value] muted, [text] up to five lines; a choice's values follow it.</summary>
        protected void ExplainText(string label, string value, string text)
        {
            label = label ?? "";
            text = text ?? "";
            hero.Set(label);
            technical.Set("");
            meta.Set(value ?? "");
            desc.Set(text);
            int headLines = Lines(label, Px(52f), 700, 2);
            int lines = text.Length == 0 ? 0 : Lines(text, Px(24f), 400, 5);
            float head = Math.Max(0, headLines - 1) * hero.LineHeight;
            Shift(head, head + desc.LineHeight * Math.Max(0, lines - 2));
        }

        /// <summary>A technical value (the API's address, a fingerprint): under its label, in up to six lines.</summary>
        protected void ExplainTechnical(string label, string value)
        {
            ExplainText(label, "", "");
            technical.Set((value ?? "").Replace('​', ' '));
        }

        int Lines(string s, float size, int weight, int max) =>
            s.Length == 0 ? 0 : Navi.Core.Theming.PageMetrics.Wrap(s, t => Basics.Measure(t, size, weight), textW, max).Count;

        /// <summary>The value and the text under a two-line name, the values under a longer text (whole pixels, by place).</summary>
        void Shift(float head, float opts)
        {
            if (head != shiftHead)
            {
                shiftHead = head;
                meta.Place(textX, Px(240f) + head, textW);
                desc.Place(textX, Px(292f) + head, textW);
                technical.Place(textX, Px(292f) + head, textW);
            }
            if (opts == shiftOpts) return;
            shiftOpts = opts;
            PlaceOptions();
        }

        void PlaceOptions()
        {
            if (!optionsMade) return;
            for (int i = 0; i < MaxOptions; i++)
            {
                float y = Px(OptionsTop + i * OptionGap) + shiftOpts;
                optBacks[i].Position2D = new Position2D((int)textX, (int)(y - Px(38f)));
                optNames[i].Place(textX + Px(20f), y, Px(560f));
                PlaceDesc(i, y);
                var d = new Position2D((int)(textX + Px(640f)), (int)(y - Px(14f)));
                optDots[i].Position2D = d;
                optChecks[i].Position2D = new Position2D((int)(textX + Px(634f)), (int)(y - Px(20f)));
            }
        }

        void PlaceDesc(int i, float y) =>
            optDescs[i].Place(textX + Px(20f) + (optNames[i].Shown.Length == 0 ? 0f : Basics.Measure(optNames[i].Shown, Px(26f)) + Px(16f)), y, Px(520f));

        /// <summary>
        /// A choice's [options] (value, label, description) under the explanation, [current] marked (a dot; [compact]: a ✓ on
        /// a calm field and no descriptions). Empty: none shown.
        /// </summary>
        protected void ShowOptions(IReadOnlyList<(string value, string label, string desc)> options, string current, bool compact = false)
        {
            if (!optionsMade && (options == null || options.Count == 0)) return; // none made, none to hide
            if (!optionsMade) MakeOptions();
            for (int i = 0; i < MaxOptions; i++)
            {
                bool has = options != null && i < options.Count;
                var o = has ? options[i] : (null, "", "");
                if (optNames[i].Set(o.label ?? "")) PlaceDesc(i, Px(OptionsTop + i * OptionGap) + shiftOpts);
                optDescs[i].Set(o.desc ?? "");
                bool selected = has && o.value == current;
                if (selected && !compact) optDots[i].Show(); else optDots[i].Hide();
                if (selected && compact) { optChecks[i].Show(); optBacks[i].Show(); } else { optChecks[i].Hide(); optBacks[i].Hide(); }
            }
        }

        /// <summary>A section heading in the list (small, muted): its view and its slot.</summary>
        protected (View view, int slot) HeadingView(string text, bool first, SlotText reuse = null)
        {
            var v = reuse ?? NewHeading();
            v.Baseline = Px(first ? 22f : 44f);
            v.Text = text;
            return (v, (int)Px(first ? 34f : 56f));
        }

        protected SlotText NewHeading() => new SlotText(Px(21f), Th.Muted, 500, 0f, Px(20f));

        /// <summary>A row in its slot (Android's: the row, its rim's room above and below, 2 px).</summary>
        protected (View view, int slot) RowLayout(FRow r)
        {
            r.SetSize((int)RowW, (int)RowH);
            return (r, (int)(RowH + 2 * rim + Px(2f)));
        }
    }
}
