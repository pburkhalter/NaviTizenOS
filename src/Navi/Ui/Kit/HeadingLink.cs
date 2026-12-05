using Navi.Core.Theming;

namespace Navi.Kit
{
    /// <summary>
    /// A row's title that opens the whole row („Im Trend ›“), instead of a separate „Alle ansehen ›“ at the right (owner
    /// 2026-12-04: „den Titel anklicken, wie auf den anderen Seiten“; Android's HeadingLink, 1f2ae65): the section's type,
    /// focused with the design's light seam. Its text starts <see cref="Inset"/> inside the shape, so a page puts the shape
    /// that far left of its text column.
    /// </summary>
    sealed class HeadingLink : FocusItem
    {
        /// <summary>The text's room inside the pill on each side (design px).</summary>
        public const float Inset = 16f;
        readonly BaselineText text;
        string label = "";

        public HeadingLink(Theme th, string label) : base(th, seam: true)
        {
            FairyX = 0.9f; FairyY = 0f; FairyScale = 0.4f;
            text = AddOver(new BaselineText(th.Section, th.Ink, 700));
            Label = label;
        }

        public string Label
        {
            get => label;
            set { value = value ?? ""; if (value == label) return; label = value; Name = value; text.Set(value); Sized(); }
        }

        /// <summary>The shape's width for its label.</summary>
        public float WantedWidth => Basics.Measure(label, Th.Section, 700) + 2 * Th.Px(Inset);

        /// <summary>Where the text's baseline sits below the shape's top, for a shape [h] tall (to line it up with a plain title).</summary>
        public float BaselineIn(float h) => h / 2 + Th.Section * 0.36f;

        /// <summary>Fokus: dark on its solid focus fill (the ink stayed light: a blank white pill in dark mode).</summary>
        protected override void OnFocus(bool on) => SolidInk(Th.Ink, text);

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (BoxW <= 0) return;
            text.Place(BoxX + Th.Px(Inset), BoxY + BaselineIn(BoxH), BoxW);
        }
    }
}
