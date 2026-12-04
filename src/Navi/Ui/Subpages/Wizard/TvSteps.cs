using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Navigation;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Wizard
{
    /// <summary>A step's rows made ahead (a pool): bound to data, shown and hidden, never made in a key's frame.</summary>
    sealed class RowPool
    {
        readonly List<RowCard> rows = new List<RowCard>();
        int used;

        public RowPool(Column col, int count, int heightDp, int firstTopPx, int gapPx)
        {
            for (int i = 0; i < count; i++) rows.Add(col.Row(new RowCard(heightDp), i == 0 ? firstTopPx : gapPx));
            Clear();
        }

        /// <summary>Every row hidden, their actions gone.</summary>
        public void Clear()
        {
            used = 0;
            foreach (var r in rows) { r.Hide(); r.Ok = null; r.OnCycle = null; r.Faint = false; r.Chevron = false; r.Trail = ""; r.Subtitle = ""; }
        }

        /// <summary>The next row, shown; null when the pool is used up (more rows than it was made for).</summary>
        public RowCard Take(string title, string sub, string icon, string trail = "", uint trailColor = Colors.Text, Action go = null)
        {
            if (used >= rows.Count) return null;
            var r = rows[used++];
            r.IconName = icon;
            r.Title = title;
            r.Subtitle = sub ?? "";
            r.Trail = trail ?? "";
            r.TrailColor = trailColor;
            r.Ok = go;
            r.Show();
            return r;
        }

        public RowCard First => used > 0 ? rows[0] : null;
        public bool Has(IFocusItem f) => rows.Any(r => r == f);
    }

    /// <summary>
    /// Fernseher (drafts e6, e7): the TV the TV plugin finds (<see cref="IDiscoverable"/>; on Tizen it is Navi's own host,
    /// asked through its device API, no SSDP), „Nicht koppeln“ (no input switching, Tizen's counterpart of Android's „nur
    /// HDMI-CEC“); then the plugin's pairing (two „Zulassen“ on the TV, which send Navi behind for a moment: the flow goes
    /// on there, <see cref="Outside"/>). Android's „Nicht dabei? Adresse am Handy“ is the box's (another TV on the
    /// network); here a TV the device API does not name is paired as „Dieser Fernseher“.
    /// </summary>
    sealed class TvPairStep : Step
    {
        public TvPairStep(IWizardHost h) : base(h) { }

        public override string Key => WizardSteps.Tv;
        public override string Name => T("wizard.tv.name");
        public override string Hint => T("wizard.tv.hint");
        public override string IconName => "tv";
        public override string PhoneAnchor => PluginRegistry.Tvs().FirstOrDefault()?.Id ?? "";
        public override bool Outside => true;

        IReadOnlyList<(ITvRemote tv, Found f)> found;
        string pairing;
        TextLabel which;
        MarkRow searching;
        RowPool rows;

        public override string Title() => pairing != null ? T("wizard.tv.pair_title", pairing) : T("wizard.tv.title");
        public override string Text() => T("wizard.tv.text_tv");

        public override bool Done()
        {
            var want = Cfg.TvPlugin;
            if (want == Config.TvNone) return true;
            return want.Length > 0 && PluginRegistry.Tv()?.Status().Ready == true;
        }

        public override string Summary() => Cfg.TvPlugin == Config.TvNone ? T("wizard.tv.summary_none_tv") : T("wizard.tv.summary_tv", PluginRegistry.Tv()?.Name ?? "");

        protected override void Build()
        {
            which = WizText.Caption(T("wizard.tv.which"));
            Body.Add(which, 0, (x, y, w) => { which.Position2D = new Position2D(x, y); return (int)Fonts.LineHeight(which.PixelSize); });
            searching = Body.Mark(new MarkRow(H.Accent, H.Green) { Mark = MarkRow.Wait, Text = T("wizard.tv.searching") }, 8.Dp());
            rows = new RowPool(Body, 4, 40, 4.Dp(), 6.Dp());
            AddFlowPanel();
            FlowPanel().Hide();
        }

        public override void Enter(bool forward)
        {
            pairing = null;
            ShowList();
            if (found == null) Background(async () =>
            {
                var list = new List<(ITvRemote, Found)>();
                foreach (var tv in PluginRegistry.Tvs())
                    if (tv is IDiscoverable d) foreach (var f in await d.Discover(4000).ConfigureAwait(false)) list.Add((tv, f));
                return (IReadOnlyList<(ITvRemote, Found)>)list;
            }, r =>
            {
                found = r ?? new List<(ITvRemote, Found)>();
                if (pairing != null) return;
                ShowList();
                if (!Done()) H.Focus(rows.First);
            });
        }

        public override IFocusItem Focus() => Done() || pairing != null ? null : rows.First;

        public override bool OnBack()
        {
            if (pairing == null) return false;
            CancelFlow();
            pairing = null;
            ShowList();
            H.Focus(rows.First);
            return true;
        }

        void ShowList()
        {
            rows.Clear();
            which.Show();
            FlowPanel().Hide();
            FlowPanel().Clear();
            if (found == null) searching.Show(); else searching.Hide();
            if (found != null)
            {
                foreach (var (tv, f) in found)
                {
                    var tv0 = tv; var f0 = f;
                    var sub = string.Join(" · ", new[] { tv.Name, f.Address, f.Detail }.Where(s => !string.IsNullOrEmpty(s)));
                    var r = rows.Take(f.Name, sub, "tv", T("wizard.tv.pair"), Colors.Text, () => Pair(tv0, f0));
                    if (r != null) r.Chevron = true;
                }
                // The device API did not answer: this TV is paired all the same (its address asked again then).
                var own = PluginRegistry.Tvs().FirstOrDefault();
                if (found.Count == 0 && own != null)
                {
                    var r = rows.Take(T("wizard.tv.this_tv"), own.Name, "tv", T("wizard.tv.pair"), Colors.Text, () => Pair(own, null));
                    if (r != null) r.Chevron = true;
                }
            }
            var none = rows.Take(T("wizard.tv.other_tv"), T("wizard.tv.other_hint_tv"), "input", "", Colors.Text, NoPairing);
            if (none != null) none.Chevron = true;
            H.Changed(this);
        }

        void FlowMode(string name, SetupFlow flow)
        {
            pairing = name;
            rows.Clear();
            which.Hide();
            searching.Hide();
            FlowPanel().Show();
            H.Changed(this);
            H.Refocus();
            RunFlow(flow, ok => { if (ok && Done()) H.Changed(this); });
        }

        void Pair(ITvRemote tv, Found f) => FlowMode(f?.Name ?? T("wizard.tv.this_tv"), async ui =>
        {
            if (f != null)
            {
                ui.Show(T("wizard.tv.connecting", f.Name));
                var err = await ((IDiscoverable)tv).UseFound(f).ConfigureAwait(false);
                if (err != null) throw new IOException(err);
            }
            Bg.OnMain(() => { Cfg.TvPlugin = tv.Id; return true; });
            var pair = tv.Setup();
            if (pair != null) await pair(ui).ConfigureAwait(false);
            if (ui.Cancelled || !tv.Status().Ready) return;
            ui.Show(T("wizard.tv.paired", tv.Name), "✓");
        });

        /// <summary>No pairing: Navi switches no inputs; the sources are chosen with the TV's remote.</summary>
        void NoPairing() => FlowMode(T("wizard.tv.other_tv"), async ui =>
        {
            Bg.OnMain(() => { Cfg.TvPlugin = Config.TvNone; return true; });
            ui.Show(T("wizard.tv.no_pairing"), "✓", T("wizard.tv.no_pairing_hint_tv"));
        });
    }

    /// <summary>
    /// Quellen (draft e8): the external sources as a list — each with its input (✓), hidden ones faint, „Neue Quelle“. OK on
    /// a source: detect its input (the person switches the TV to it; Navi reads the TV's input and comes back to the front),
    /// its category, hide/show. Passed over by itself without a paired TV (not in the demo). Tizen: Navi runs on the TV, so
    /// there is no box row; the detection compares with the input shown when it started (Android's with the box's).
    /// </summary>
    sealed class SourcesStep : Step
    {
        public SourcesStep(IWizardHost h) : base(h) { }

        public override string Key => WizardSteps.Sources;
        public override string Name => T("wizard.sources.name");
        public override string Hint => T("wizard.sources.hint");
        public override string Later => T("wizard.later.sources");
        public override string IconName => "sports_esports";
        public override bool Outside => true;

        RowPool rows;
        TextLabel foot;
        bool listing;
        volatile string detecting;

        public override string Title() => T("wizard.sources.title");
        public override string Text() => T("wizard.sources.text");

        public override bool Done()
        {
            var s = Cfg.Sources().Where(x => x.Enabled).ToList();
            return s.Count > 0 && s.All(x => x.Source.Length > 0);
        }

        public override string Summary() => T("wizard.sources.summary", Cfg.Sources().Count(x => x.Enabled && x.Source.Length > 0));

        protected override void Build()
        {
            var cap = WizText.Caption(T("wizard.sources.caption"));
            Body.Add(cap, 0, (x, y, w) => { cap.Position2D = new Position2D(x, y); return (int)Fonts.LineHeight(cap.PixelSize); });
            rows = new RowPool(Body, 14, 38, 4.Dp(), 5.Dp());
            foot = Body.Text(WizText.Para(10.5f), 6.Dp(), () => T("wizard.sources.foot"), 400);
        }

        public override void Enter(bool forward)
        {
            bool tvReady = PluginRegistry.Tv()?.Status().Ready == true;
            if (Cfg.TvPlugin == Config.TvNone || (!tvReady && !Cfg.Demo)) { H.NotNeeded(this); return; }
            ShowList();
        }

        public override void Exit() { detecting = null; base.Exit(); }

        public override IFocusItem Focus() => Done() ? null : rows.First;

        public override bool OnBack()
        {
            if (listing) return false;
            ShowList();
            H.Focus(rows.First);
            return true;
        }

        void Clear(bool list)
        {
            rows.Clear();
            listing = list;
            if (list) foot.Show(); else foot.Hide();
        }

        void ShowList()
        {
            Clear(true);
            foreach (var c in Cfg.Sources())
            {
                bool waiting = detecting == c.Id;
                var sub = ExternalSource.CategoryName(c.Category);
                if (!c.Enabled) sub += " · " + T("wizard.sources.hidden");
                if (waiting) sub += " · " + T("wizard.sources.switch_now_short");
                string trail; uint color;
                if (waiting) { trail = T("wizard.sources.waiting"); color = H.Accent; }
                else if (!c.Enabled) { trail = "–"; color = 0xB3FFFFFF; }
                else if (c.Source.Length > 0) { trail = Input(After(c.Source, ':')) + " ✓"; color = H.Green; }
                else { trail = "?"; color = 0xB3FFFFFF; }
                var src = c;
                var r = rows.Take(c.Name, sub, IconOf(c.Category), trail, color, () => Menu(src));
                if (r != null) r.Faint = !c.Enabled;
            }
            var add = rows.Take(T("wizard.sources.new"), T("wizard.sources.new_hint"), "add", "", Colors.Text, Categories);
            if (add != null) add.Chevron = true;
            H.Changed(this);
        }

        /// <summary>An input as people read it: „HDMI3“ → „HDMI 3“.</summary>
        static string Input(string s) => Regex.Replace(s ?? "", "^HDMI(\\d)", "HDMI $1");

        static string After(string s, char c) { int i = s.IndexOf(c); return i < 0 ? s : s.Substring(i + 1); }

        static string IconOf(string cat) =>
            cat == ExternalSource.Console ? "sports_esports" : cat == ExternalSource.Player ? "video_library" : cat == ExternalSource.Live ? "tv" : "input";

        /// <summary>OK on a source: what to do with it.</summary>
        void Menu(ExternalSource c)
        {
            Clear(false);
            var cats = ExternalSource.Categories;
            var nextCat = cats[(Array.IndexOf(cats, c.Category) + 1 + cats.Length) % cats.Length];
            rows.Take(T("wizard.sources.detect"), c.Name, "input", go: () => Detect(c));
            rows.Take(T("wizard.sources.category", ExternalSource.CategoryName(c.Category), ExternalSource.CategoryName(nextCat)), "", IconOf(nextCat),
                go: () => { Update(c.Id, s => s.Category = nextCat); ShowList(); });
            rows.Take(c.Enabled ? T("wizard.sources.hide") : T("wizard.sources.show"), "", "remove", go: () => { Update(c.Id, s => s.Enabled = !s.Enabled); ShowList(); });
            rows.Take(T("common.back"), "", "arrow_back_ios_new", go: () => { ShowList(); H.Focus(rows.First); });
            H.Changed(this);
            H.Focus(rows.First);
        }

        void Update(string id, Action<ExternalSource> change)
        {
            var list = Cfg.Sources();
            foreach (var s in list) if (s.Id == id) change(s);
            Cfg.SetSources(list);
        }

        void Categories()
        {
            Clear(false);
            foreach (var cat in ExternalSource.Categories) { var k = cat; rows.Take(ExternalSource.CategoryName(cat), "", IconOf(cat), go: () => Presets(k)); }
            rows.Take(T("common.back"), "", "arrow_back_ios_new", go: () => { ShowList(); H.Focus(rows.First); });
            H.Changed(this);
            H.Focus(rows.First);
        }

        void Presets(string cat)
        {
            Clear(false);
            foreach (var p in Presets().Where(p => p.Category == cat)) { var p0 = p; rows.Take(p.Name, "", IconOf(cat), go: () => Add(p0)); }
            rows.Take(T("common.back"), "", "arrow_back_ios_new", go: Categories);
            H.Changed(this);
            H.Focus(rows.First);
        }

        void Add(ExternalSource p)
        {
            var list = Cfg.Sources();
            var ids = new HashSet<string>(list.Select(s => s.Id));
            var id = p.Id;
            int n = 2;
            while (ids.Contains(id)) id = p.Id + n++;
            p.Id = id;
            p.Enabled = true;
            list.Add(p);
            Cfg.SetSources(list);
            Detect(p);
        }

        /// <summary>
        /// Waits (2 min at most) until the TV shows another input than the one Navi is on, takes it, and brings Navi back
        /// to the front (Android puts the TV back on the box).
        /// </summary>
        void Detect(ExternalSource c)
        {
            detecting = c.Id;
            ShowList();
            H.Focus(rows.First);
            Task.Run(async () =>
            {
                string start = null, foundRef = null;
                try { start = await TvRouting.CurrentRef().ConfigureAwait(false); }
                catch (Exception e) { Diag.Note("wizard sources: " + e.Message); }
                var until = DateTime.UtcNow.AddMinutes(2);
                while (start != null && detecting == c.Id && DateTime.UtcNow < until)
                {
                    await Task.Delay(1500).ConfigureAwait(false);
                    string cur = null;
                    try { cur = await TvRouting.CurrentRef().ConfigureAwait(false); } catch (Exception) { }
                    if (cur != null && cur != start) { foundRef = cur; break; }
                }
                if (foundRef != null)
                {
                    int hdmi = 0, at = foundRef.IndexOf("HDMI", StringComparison.Ordinal);
                    if (at >= 0) int.TryParse(foundRef.Substring(at + 4), out hdmi);
                    var r = foundRef;
                    Bg.OnMain(() => { Update(c.Id, s => { s.Source = r; s.Hdmi = hdmi; s.Enabled = true; s.Hint = ""; }); return true; });
                    await Task.Delay(1500).ConfigureAwait(false);
                    Ui.Post(Program.BringToFront);
                }
                Ui.Post(() => Ui.Safe("wizard sources", () =>
                {
                    if (detecting == c.Id) detecting = null;
                    if (H.Shows(this) && listing) ShowList();
                }));
            });
        }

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
    }
}
