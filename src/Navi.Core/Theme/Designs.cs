using System;
using System.Collections.Generic;
using System.Linq;
using static Navi.Core.Strings;

namespace Navi.Core.Theming
{
    /// <summary>
    /// The designs Navi offers (Android's theme/Designs.kt, its docs/designs.md): config `ui.design` picks one
    /// (<see cref="Clear"/> by default, also for an unknown id), `ui.designMode` its brightness where it has
    /// <see cref="Design.Modes"/>; a change applies at the next start (like the language: tokens and baked backgrounds are
    /// made once per process). Each design's tokens and pictures live in res/designs/&lt;id&gt;/ (<see cref="Theme.Get"/>,
    /// tools/design_sync.py).
    ///
    /// Android's registry also names each design's kit (`kit: (Theme) -> DesignKit`, the one place naming ClearKit and
    /// FocusKit). Navi.Core knows no pages: the UI (src/Navi) maps a design's <see cref="Design.Id"/> to the kit that
    /// builds its pages, today Klar's PageKit for every design (a design without a kit of its own draws Klar's pages
    /// with its own tokens, as Android's FocusKit delegated before it had its pages).
    /// </summary>
    public static class Designs
    {
        public const string Clear = "clear";
        public const string Focus = "focus";
        public const string Dark = "dark";
        public const string Light = "light";

        /// <summary>
        /// A design: its id, texts (literal keys, the i18n check greps them), its brightness modes (the first the default;
        /// empty = one look), whether the fairy is on in a fresh setup of it, and (Tizen) whether its pages' backgrounds
        /// are the colour field of their picture (Android's ThemeArt.field: Fokus) rather than Klar's gradient with the art
        /// at 24 % (tools/design_sync.py bakes each kind; <see cref="Theme.BakedPage"/> names them).
        /// </summary>
        public sealed class Design
        {
            public string Id { get; }
            public Func<string> Name { get; }
            public Func<string> Description { get; }
            public IReadOnlyList<string> Modes { get; }
            public bool FairyByDefault { get; }
            public bool ColourField { get; }

            public Design(string id, Func<string> name, Func<string> description, IReadOnlyList<string> modes, bool fairyByDefault,
                bool colourField = false)
            {
                Id = id;
                Name = name;
                Description = description;
                Modes = modes;
                FairyByDefault = fairyByDefault;
                ColourField = colourField;
            }
        }

        public static readonly IReadOnlyList<Design> All = new[]
        {
            new Design(Clear, () => T("design.clear"), () => T("design.clear_sub"), new string[0], true),
            // Owner 2026-12-01: „absolut minimal, content steht im Fokus“; dark and light, the fairy off unless switched on.
            new Design(Focus, () => T("design.focus"), () => T("design.focus_sub"), new[] { Dark, Light }, false, colourField: true),
        };

        /// <summary>The design [id], or <see cref="Clear"/> for an unknown one (null and "" too).</summary>
        public static Design ById(string id) => All.FirstOrDefault(d => d.Id == id) ?? All[0];

        /// <summary>[mode] when design [d] has it, else its default ("" for a design with one look).</summary>
        public static string Mode(Design d, string mode) =>
            mode != null && d.Modes.Contains(mode) ? mode : d.Modes.Count > 0 ? d.Modes[0] : "";

        public static string ModeName(string mode) => mode == Light ? T("design.mode.light") : T("design.mode.dark");
    }
}
