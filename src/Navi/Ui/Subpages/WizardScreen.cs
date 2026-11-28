using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// First-start setup wizard (Android's ui/subpages/WizardScreen.kt; also from Einstellungen → Allgemein → Assistent
    /// starten): Willkommen, the TV's pairing, external sources (consoles, players and the TV box as Live-TV), the media
    /// library, Spotify, addresses and tokens via phone, done. Every step can be skipped; done steps show ✓.
    ///
    /// Tizen's steps: Android's box permission, home app and Menu key steps are the box's own (platform); Tizen is
    /// standalone (owner 2026-11-27: no Navi box step). Navi runs on the TV itself, so the source detection compares with
    /// the input shown when it started (Android reads the box's). The TV's own screens (another input, its pairing prompts)
    /// pause Navi: a running step's flow goes on behind them and Navi comes back to the front after a detected input.
    /// </summary>
    sealed class WizardScreen : SubpageScreen
    {
        /// <summary>The panel's place under the step's text (dp), and its least distance to the text and the buttons.</summary>
        const int PanelTop = 240, PanelGap = 16;

        static ExternalSource Preset(string cat, string id, string name, string shortName, uint color) => new ExternalSource
        {
            Id = id, Name = name, Short = shortName, Hdmi = 0, Color = unchecked((int)color), Enabled = true, Source = "", Hint = "",
            Caption = shortName, Category = cat,
        };

        /// <summary>New sources to pick from; names in the UI language (stored as typed, changeable through the API).</summary>
        static List<ExternalSource> Presets() => new List<ExternalSource>
        {
            Preset(ExternalSource.Console, "ps5", "PlayStation 5", "PS5", 0xFF1E3F9A),
            Preset(ExternalSource.Console, "switch", "Nintendo Switch", "Switch", 0xFFC0283A),
            Preset(ExternalSource.Console, "xbox", "Xbox", "Xbox", 0xFF1F7A34),
            Preset(ExternalSource.Console, "pc", T("wizard.preset.pc"), "PC", 0xFF4A3A8C),
            Preset(ExternalSource.Console, "console", T("wizard.preset.console"), T("wizard.preset.console_short"), 0xFF3A4A6A),
            Preset(ExternalSource.Player, "appletv", "Apple TV", "Apple TV", 0xFF3A3A44),
            Preset(ExternalSource.Player, "bluray", T("wizard.preset.bluray"), T("wizard.preset.bluray_short"), 0xFF1B4F9C),
            Preset(ExternalSource.Player, "streaming", T("wizard.preset.streaming"), T("wizard.preset.streaming_short"), 0xFF6A3A8C),
            Preset(ExternalSource.Player, "player", T("wizard.preset.player"), T("wizard.preset.player_short"), 0xFF3A5A6A),
            Preset(ExternalSource.Other, "camera", T("wizard.preset.camera"), T("wizard.preset.camera_short"), 0xFF5A4A3A),
            Preset(ExternalSource.Other, "laptop", T("wizard.preset.laptop"), T("wizard.preset.laptop_short"), 0xFF3A4A5A),
            Preset(ExternalSource.Other, "other", T("wizard.preset.other"), T("wizard.preset.other_short"), 0xFF4A4A5A),
            Preset(ExternalSource.Live, "live", T("source.category.live"), T("source.category.live"), 0xFF2E4A78),
        };

        sealed class Step
        {
            public readonly string Title, Text, Action;
            public readonly Func<bool> Done;
            public readonly Func<SetupFlow> Flow;
            /// <summary>Tizen: its flow waits for the TV's own screens (another input, a pairing prompt), which pause Navi.</summary>
            public readonly bool Outside;

            public Step(string title, string text, string action, Func<bool> done, Func<SetupFlow> flow, bool outside = false)
            { Title = title; Text = text; Action = action; Done = done; Flow = flow; Outside = outside; }
        }

        List<Step> steps;
        int index;
        /// <summary>The running flow waits behind the TV's own screens: Navi pausing does not end it.</summary>
        bool outside;

        readonly TextLabel stepLabel, title, text;
        /// <summary>The step's text as it reads (the label shows it broken into lines, Labels.PlaceWrapped).</summary>
        string stepText = "";
        readonly SetupPanel panel;
        readonly PillButton primary, next;
        readonly PageLayout root = new PageLayout();
        int headBottom;

        public WizardScreen(IPageHost host) : base(host)
        {
            stepLabel = Labels.Label("", 15f, Fonts.Medium, Colors.TextDim);
            title = Labels.Label("", 34f, Fonts.SemiBold);
            text = Labels.Label("", 17f, Fonts.Regular, Colors.TextDim);
            text.MultiLine = true;
            root.Add(stepLabel);
            root.Add(title);
            root.Add(text);
            // Android's act.fairy.wake(): she comes back while the flow shows something new.
            panel = new SetupPanel(this, compact: true, onActivity: () => App.Live?.Wake());
            root.Add(panel);
            primary = new PillButton("", Icons.Res("check"), 54, 17f);
            next = new PillButton(T("wizard.skip"), Icons.Res("arrow_forward"), 54, 17f);
            foreach (var b in new[] { primary, next }) { b.FairyAnchorX = 1f; b.FairyAnchorY = 0f; b.FairyScale = 0.5f; root.Add(b); }
            primary.Ok = RunStep;
            next.Ok = () => Go(index + 1);
            panel.Resized = PlacePanel;
            panel.FallbackFocus = () => next;
        }

        public override string Key => Routes.Wizard;
        public override View Root => root;

        public override IFocusItem DefaultFocus() => primary.Visibility ? primary : next;

        /// <summary>Opened (first start, Einstellungen → Assistent starten): from step 1.</summary>
        public override void OnOpen() => index = 0;

        /// <summary>
        /// Back in front: the same step, its ✓ when it got done meanwhile. Tizen: a step whose flow still runs (it waited
        /// behind the TV's own screens) goes on as it is.
        /// </summary>
        public override void OnShow()
        {
            if (steps == null) steps = BuildSteps();
            if (panel.Running) return;
            Go(index);
        }

        public override void OnHide()
        {
            // Tizen: Navi paused for the TV's own screens (another input, its pairing prompt): the flow goes on behind them.
            if (panel.Running && outside && !Host.IsVisible) return;
            panel.Cancel();
            CloseSetup();
        }

        public override bool OnBack()
        {
            if (index > 0) { Go(index - 1); return true; }
            return false;
        }

        protected override void OnWidth() => Layout();

        void Go(int i)
        {
            panel.Cancel();
            CloseSetup();
            if (i >= steps.Count) { Finish(); return; }
            index = Math.Max(0, i);
            panel.Clear();
            FocusStep(ShowStep());
        }

        /// <summary>The current step's texts and buttons (its ✓ and „Nochmals“ once done); the panel keeps what it shows.</summary>
        Step ShowStep()
        {
            var s = steps[index];
            bool done = s.Flow != null && s.Done();
            stepLabel.Text = T("wizard.step", index + 1, steps.Count);
            title.Text = s.Title + (done ? "  ✓" : "");
            stepText = s.Text ?? "";
            if (s.Action != null) primary.Show(); else primary.Hide();
            // A step without a task (welcome) has one button only.
            if (s.Flow == null && s.Action != null) next.Hide(); else next.Show();
            primary.Text = done ? T("common.again") : s.Action ?? "";
            next.Text = index == steps.Count - 1 ? T("wizard.finish") : s.Flow == null || done ? T("common.next") : T("wizard.skip");
            Layout();
            return s;
        }

        /// <summary>A done step offers the next one, else its action.</summary>
        void FocusStep(Step s) => RequestFocus(s.Flow != null && s.Done() ? next : s.Action != null ? primary : next);

        void RunStep()
        {
            var s = steps[index];
            if (s.Flow == null) { Go(index + 1); return; }
            primary.Hide();
            next.Text = T("wizard.skip");
            Layout();
            RequestFocus(next);
            // The flow's last words stay on the panel (an error, „nicht erkannt“, ✓); the step's ✓ and buttons follow.
            outside = s.Outside;
            panel.Run(s.Flow(), ok => FocusStep(ShowStep()));
            MainTimer.After(400, () => { var c = panel.ChoiceFocus(); if (c != null) RequestFocus(c); });
        }

        void Finish()
        {
            PluginRegistry.Config.SetupDone = true;
            Host.Say(T("wizard.done_message"), 5);
            Host.GoHome();
        }

        /// <summary>Android's WebSetup.close(): the phone page's PIN closes when the step changes (a running session stays).</summary>
        static void CloseSetup()
        {
            try { if (ApiStore.SetupPin() != null) ApiStore.CloseSetup(); }
            catch (Exception e) { Diag.Note("wizard: " + e.Message); }
        }

        // ---- layout (Android's PageLayout: the head at the top, the buttons at the bottom, the panel between) ---------------

        void Layout()
        {
            int x = Grid.Edge.Dp(), w = Width - x - 140.Dp(), y = 70.Dp();
            // Single lines as wide as the head (Android: wrap_content in it; ends with "…" only past its edge).
            int stepH = (int)Fonts.LineHeight(stepLabel.PixelSize), titleH = (int)Fonts.LineHeight(title.PixelSize);
            stepLabel.Position2D = new Position2D(x, y);
            stepLabel.Size2D = new Size2D(w, stepH);
            y += stepH + 6.Dp();
            title.Position2D = new Position2D(x, y);
            title.Size2D = new Size2D(w, titleH);
            y += titleH + 8.Dp();
            headBottom = y + Labels.PlaceWrapped(text, stepText, 400, x, y, w, 4);
            // The buttons centred at the bottom (Android: the second one 10 dp to the left, the pills' glow pads overlap).
            int pw = primary.Visibility ? primary.NaturalWidth : 0;
            int rowW = pw + (next.Visibility ? next.NaturalWidth - 10.Dp() : 0);
            int top = Ui.H - 40.Dp() - primary.MeasureHeight(0), x0 = (Width - rowW) / 2;
            primary.Place(x0, top);
            next.Place(x0 + pw - 10.Dp(), top);
            panel.SetWidth(Width);
            PlacePanel();
        }

        /// <summary>
        /// The panel at its place under the step's text; a tall one (the phone step's QR code, choices in several lines)
        /// moves up just enough to end above the buttons' visible pills, never into the step's text.
        /// </summary>
        void PlacePanel()
        {
            int buttonsTop = Ui.H - 40.Dp() - primary.MeasureHeight(0);
            int end = buttonsTop + primary.GlowPad - PanelGap.Dp();
            int top = Math.Max(Math.Min(PanelTop.Dp(), end - panel.PanelHeight), headBottom + PanelGap.Dp());
            panel.Position2D = new Position2D(0, top);
            panel.GlassMoved();
            Moved();
        }

        // ---- steps -------------------------------------------------------------------------------------------------

        List<Step> BuildSteps()
        {
            var list = new List<Step> { new Step(T("wizard.welcome.title"), T("wizard.welcome.text"), T("wizard.welcome.action"), () => true, null) };
            list.Add(new Step(T("wizard.tv.title"), T("wizard.tv.text"), T("wizard.tv.action"), TvDone, TvFlow, outside: true));
            list.Add(new Step(T("wizard.sources.title"), T("wizard.sources.text"), T("wizard.sources.action"),
                () => PluginRegistry.Config.Sources().Where(s => s.Enabled).All(s => s.Source.Length > 0), SourcesFlow, outside: true));
            // The remote access (Android's tailnet build) comes with the Tailscale port (P32).
            var lib = PluginRegistry.Media();
            if (lib != null && lib.HasSetup)
                list.Add(new Step(lib.Name, lib.Description ?? "", T("wizard.media.action"), () => lib.Status().Ready, lib.Setup));
            // Spotify (owner 2026-11-27: the wizard leads through it): the QR code to its part of the phone page and its
            // steps in short, which follow the phone.
            foreach (var m in PluginRegistry.MusicServices().Where(m => m.HasSetup))
                list.Add(new Step(m.Name, m.Description ?? "", T("wizard.media.action"), () => m.Status().Ready, m.Setup));
            list.Add(new Step(T("wizard.phone.title"), T("wizard.phone.text"), T("wizard.phone.action"),
                () => PluginRegistry.All.Where(p => p.Fields.Any(f => f.Secret)).All(p => p.Status().Ready), () => WebSetup.Flow("", SetupScreen.ServiceNotice)));
            list.Add(new Step(T("wizard.done.title"), T("wizard.done.text"), null, () => true, null));
            return list;
        }

        static bool TvDone()
        {
            var want = PluginRegistry.Config.TvPlugin;
            if (want == Config.TvNone) return true;
            return want.Length > 0 && PluginRegistry.Tv()?.Status().Ready == true;
        }

        /// <summary>The TV plugin (one per make, or none: no input switching), then its pairing.</summary>
        static SetupFlow TvFlow() => async ui =>
        {
            var cfg = PluginRegistry.Config;
            var tvs = PluginRegistry.Tvs();
            int i = await ui.Choose(T("wizard.tv.which"), tvs.Select(t => t.Name).Concat(new[] { T("wizard.tv.other_tv") }).ToList()).ConfigureAwait(false);
            if (i < 0 || ui.Cancelled) return;
            if (i >= tvs.Count)
            {
                cfg.TvPlugin = Config.TvNone;
                ui.Show(T("wizard.tv.no_pairing"), "✓", T("wizard.tv.no_pairing_hint_tv"));
                return;
            }
            var tv = tvs[i];
            cfg.TvPlugin = tv.Id;
            var pair = tv.Setup();
            if (pair != null) await pair(ui).ConfigureAwait(false);
            if (ui.Cancelled) return;
            ui.Show(T("wizard.tv.paired", tv.Name), "✓");
        };

        /// <summary>External sources: detect inputs, change category, show/hide, add new ones from presets.</summary>
        static SetupFlow SourcesFlow() => async ui =>
        {
            var cfg = PluginRegistry.Config;
            while (!ui.Cancelled)
            {
                var cs = cfg.Sources();
                var opts = cs.Select(c => c.Short + " · " + ExternalSource.CategoryName(c.Category) + ": " +
                    (!c.Enabled ? T("wizard.sources.off") : c.Source.Length > 0 ? After(c.Source, ':') : "?")).ToList();
                opts.Add(T("wizard.sources.new"));
                opts.Add(T("wizard.finish"));
                int i = await ui.Choose(T("wizard.sources.which"), opts).ConfigureAwait(false);
                if (i < 0 || i > cs.Count) { ui.Show(T("wizard.sources.done"), "✓"); return; }
                var c0 = i == cs.Count ? await AddSource(ui, cfg).ConfigureAwait(false) : cs[i];
                if (c0 == null) continue;
                var cats = ExternalSource.Categories;
                var nextCat = cats[(Array.IndexOf(cats, c0.Category) + 1 + cats.Length) % cats.Length];
                int a = i == cs.Count ? 0 : await ui.Choose(c0.Name, new[]
                {
                    T("wizard.sources.detect"),
                    T("wizard.sources.category", ExternalSource.CategoryName(c0.Category), ExternalSource.CategoryName(nextCat)),
                    c0.Enabled ? T("wizard.sources.hide") : T("wizard.sources.show"), T("common.back"),
                }).ConfigureAwait(false);
                if (a == 1) { Change(cfg, c0.Id, s => s.Category = nextCat); continue; }
                if (a == 2) { Change(cfg, c0.Id, s => s.Enabled = !s.Enabled); continue; }
                if (a != 0) continue;
                // Tizen: the input shown now (Navi's own screen) is the one to leave; Android compares with the box's.
                var start = await TvRouting.CurrentRef().ConfigureAwait(false) ?? throw new IOException(T("wizard.sources.pair_first"));
                ui.Show(T("wizard.sources.switch_now", c0.Name), null, T("wizard.sources.switch_hint"));
                var until = DateTime.UtcNow.AddMinutes(2);
                string found = null;
                while (!ui.Cancelled && DateTime.UtcNow < until)
                {
                    await Task.Delay(1500).ConfigureAwait(false);
                    var cur = await TvRouting.CurrentRef().ConfigureAwait(false);
                    if (cur != null && cur != start) { found = cur; break; }
                }
                if (found == null) continue;
                int hdmi = 0;
                int at = found.IndexOf("HDMI", StringComparison.Ordinal);
                if (at >= 0) int.TryParse(found.Substring(at + 4), out hdmi);
                Change(cfg, c0.Id, s => { s.Source = found; s.Hdmi = hdmi; s.Enabled = true; s.Hint = ""; });
                await Task.Delay(1500).ConfigureAwait(false);
                // Android puts the TV back on the box; Navi on the TV comes back to the front.
                Ui.Post(Program.BringToFront);
                ui.Show(T("wizard.sources.found", c0.Name, After(found, ':')), "✓");
                await Task.Delay(1800).ConfigureAwait(false);
            }
        };

        /// <summary>New source from presets per category (no typing with the remote; names can be changed via the API).</summary>
        static async Task<ExternalSource> AddSource(ISetupUi ui, Config cfg)
        {
            var cats = ExternalSource.Categories;
            int ci = await ui.Choose(T("wizard.sources.kind"), cats.Select(ExternalSource.CategoryName).Concat(new[] { T("common.back") }).ToList()).ConfigureAwait(false);
            if (ci < 0 || ci >= cats.Length) return null;
            var cat = cats[ci];
            var presets = Presets().Where(p => p.Category == cat).ToList();
            int pi = await ui.Choose(ExternalSource.CategoryName(cat), presets.Select(p => p.Name).Concat(new[] { T("common.back") }).ToList()).ConfigureAwait(false);
            if (pi < 0 || pi >= presets.Count) return null;
            var src = presets[pi];
            var list = cfg.Sources();
            var ids = new HashSet<string>(list.Select(s => s.Id));
            var id = src.Id;
            int n = 2;
            while (ids.Contains(id)) id = src.Id + n++;
            src.Id = id;
            list.Add(src);
            cfg.SetSources(list);
            return src;
        }

        /// <summary>Changes source [id] in config sources[].</summary>
        static void Change(Config cfg, string id, Action<ExternalSource> change)
        {
            var list = cfg.Sources();
            foreach (var s in list) if (s.Id == id) change(s);
            cfg.SetSources(list);
        }

        /// <summary>Kotlin's substringAfter: the text after the first [c], all of it without one.</summary>
        static string After(string s, char c)
        {
            int i = s.IndexOf(c);
            return i < 0 ? s : s.Substring(i + 1);
        }
    }
}
