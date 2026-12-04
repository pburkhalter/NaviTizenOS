using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    // Fokus's Zuhause parts (Android's ui/focus/FocusZuhauseParts.kt; docs/designs.md → Fokus; mockups zuhause_raum, _licht,
    // _rollo, _heizung, _szene, _alle, _favoriten): the same data and actions as Klar's, in Fokus's look — calm fills, the
    // design's solid focus with dark text, the accent (`on`) only for what is on. Tizen: every part makes its views once; a
    // bind sets texts (through the label budget) and tints, a focus change only tints.

    /// <summary>Zuhause's small helpers in Fokus (Android's homeIcon, deviceValue, wholeHome; Fokus names no other design's classes).</summary>
    static class Zuhause
    {
        /// <summary>The line icon of a device kind (res/images/icon_home_*.png).</summary>
        public static string Icon(DeviceKind kind)
        {
            switch (kind)
            {
                case DeviceKind.Light: return "home_light";
                case DeviceKind.Cover: return "home_cover";
                case DeviceKind.Climate: return "home_climate";
                case DeviceKind.Fan: return "home_fan";
                case DeviceKind.Media: return "home_media";
                case DeviceKind.Switch: return "home_switch";
                case DeviceKind.Scene: case DeviceKind.Script: case DeviceKind.Button: return "home_scene";
                default: return "home_device";
            }
        }

        /// <summary>A device's value on a tile or row: „75 %“, „21 °C“, „Aus“, „Zu“, „Offline“ while unreachable.</summary>
        public static string Value(EntityState s)
        {
            if (s != null && !s.Available) return T("home.offline");
            if (s?.Kind == DeviceKind.Cover && s.Level == 0) return T("home.shut");
            return HomeText.Value(s);
        }

        /// <summary>A device in no room (a favourite set elsewhere): its page says „Ganzes Haus“.</summary>
        public static Room WholeHome(string id) =>
            new Room("", T("home.whole_home"), new[] { id }, new Dictionary<string, DeviceKind> { [id] = HomeRepo.State(id)?.Kind ?? DeviceKind.Other });

        /// <summary>Shows or hides [v] (only when that changes).</summary>
        public static void Show(this View v, bool on)
        {
            if (v.Visibility == on) return;
            if (on) v.Show(); else v.Hide();
        }

        /// <summary>Kotlin's listOfNotNull(…).joinToString([sep]).</summary>
        public static string Join(string sep, params string[] parts) => string.Join(sep, parts.Where(p => !string.IsNullOrEmpty(p)));

        /// <summary>The picture of art [name] for the image cache (`art:living-room`), or null.</summary>
        public static string ArtUrl(Theme th, string name) => name != null && th.Art.ContainsKey(name) ? ImageCache.ArtPrefix + name : null;

        /// <summary>A white icon picture centred on [cx], [cy] at [size] px (the icons carry a margin: <see cref="Icons.Box"/>).</summary>
        public static void Centre(View v, float cx, float cy, float size)
        {
            int box = Icons.Box(size);
            Basics.Frame(v, (float)Math.Round(cx - box / 2f), (float)Math.Round(cy - box / 2f), box, box);
        }

        /// <summary>Shows icon [name] in [v] when it is not the one shown ([shown] holds it).</summary>
        public static void SetIcon(ImageView v, ref string shown, string name)
        {
            name = name ?? "";
            if (name == shown) return;
            shown = name;
            if (name.Length > 0) v.ResourceUrl = Ui.Res(Ui.Icon(name));
        }

        /// <summary>A 9-patch baked at runtime (an absolute path of <see cref="Shapes"/>) in [v].</summary>
        public static void Patch(ImageView v, string file)
        {
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.NPatch));
            map.Add(ImageVisualProperty.URL, new PropertyValue(file));
            v.Image = map;
        }

        /// <summary>A device's control page on [page]'s stack ([rooms] to find its room in; none: „Ganzes Haus“).</summary>
        public static void OpenDevice(StackPage page, IReadOnlyList<Room> rooms, string id)
        {
            var room = rooms.FirstOrDefault(r => r.EntityIds.Contains(id)) ?? WholeHome(id);
            var host = page.Host;
            var p = host.Page(() => new FocusControlPage(host));
            p.Bind(room, id);
            host.Push(p);
        }

        /// <summary>A scene's question (Fokus asks before it runs).</summary>
        public static void AskScene(StackPage page, HomeRepo.Scene sc, Room room)
        {
            var host = page.Host;
            var p = host.Page(() => new FocusScenePage(host));
            p.Bind(sc, room);
            host.Push(p);
        }

        /// <summary>
        /// The scene behind favourite [id] (Android's FavoriteBinder.scene): a chosen one (config home.scenes), one the home
        /// told [known], or an entity of a scene's kind; null for a device.
        /// </summary>
        public static HomeRepo.Scene SceneOf(string id, IReadOnlyDictionary<string, HomeRepo.Scene> known)
        {
            if (known != null && known.TryGetValue(id, out var found)) return found;
            var chosen = HomeRepo.ChosenScene(id);
            if (chosen != null) return chosen;
            var s = HomeRepo.State(id);
            return s != null && (s.Kind == DeviceKind.Scene || s.Kind == DeviceKind.Script) ? new HomeRepo.Scene(id, HomeRepo.Name(id)) : null;
        }
    }

    /// <summary>The loading and status lines of a Fokus page (what is loaded or why nothing shows, and what to do).</summary>
    sealed class FocusStatus : FixedLayer
    {
        readonly Theme th;
        readonly BaselineText hero, meta, text;
        public readonly FButton Primary, Second;

        public FocusStatus(Theme th)
        {
            this.th = th;
            float m = th.Margin, w = th.Px(1400f);
            hero = Text(th.Px(52f), th.Ink, 700, m, th.Px(330f), w);
            meta = Text(th.Px(26f), th.Muted, 400, m, th.Px(382f), w);
            text = Text(th.Px(24f), th.Ink, 400, m, th.Px(432f), w, maxLines: 2);
            Primary = Item(new FButton(th, ""), m, th.Px(500f), th.Px(200f), th.Px(56f));
            Second = Item(new FButton(th, ""), m, th.Px(500f), th.Px(200f), th.Px(56f));
            Second.Hide();
        }

        /// <summary>A status: [heroText], [metaText], [body] and the action [label] (none: no button, the loading lines).</summary>
        public void Bind(string heroText, string metaText, string body, string label, Action onAction, string second = "", Action onSecond = null)
        {
            hero.Set(heroText);
            meta.Set(metaText);
            text.Set(body);
            float h = th.Px(56f);
            Primary.Label = label ?? "";
            Primary.Ok = onAction;
            if (string.IsNullOrEmpty(label)) Primary.Hide(); else Primary.Show();
            Resize(Primary, Primary.WantedWidth(h));
            Second.Label = second ?? "";
            Second.Ok = onSecond;
            if (string.IsNullOrEmpty(second)) Second.Hide(); else Second.Show();
            Resize(Second, Second.WantedWidth(h));
            Move(Second, th.Margin + Primary.WantedWidth(h) + th.Px(16f), th.Px(500f));
        }
    }

    /// <summary>A row's label as a link („Szenen ›“, „Räume ›“; Android's RowLink): plain text, focused a solid pill with dark text.</summary>
    sealed class RowLink : FocusItem
    {
        const float TextPx = 24f;
        readonly ImageView fill;
        readonly BaselineText text;

        public RowLink(Theme th, string label) : base(th, bare: true)
        {
            Name = label;
            FairyX = 0.9f;
            FairyY = 0f;
            FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(22f))));
            Basics.Tint(fill, th.FocusSolid ?? th.Ink);
            fill.Hide();
            text = AddOver(new BaselineText(th.Px(TextPx), th.Ink, 500));
            text.Set(label);
            WantedWidth = Basics.Measure(label, th.Px(TextPx), 500) + th.Px(28f);
        }

        public float WantedWidth { get; }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            text.Place(BoxX + Th.Px(14f), BoxY + BoxH / 2 + Th.Px(TextPx) * 0.36f, Math.Max(1f, BoxW - Th.Px(14f)));
        }

        protected override void OnFocus(bool on)
        {
            if (on) fill.Show(); else fill.Hide();
            text.Color = on ? Th.FocusInk : Th.Ink;
        }
    }

    /// <summary>
    /// A favourite, a room's device or a scene as a calm tile (Android's FavTile): the device's sign, its name and its state;
    /// on = the sign and the state in the accent; focused it fills solid with dark text.
    /// </summary>
    sealed class FavTile : FocusItem
    {
        readonly ImageView fill, sign;
        readonly BaselineText name, state;
        string shownIcon = "", nameS = "", stateS = "";
        bool on;

        public FavTile(Theme th) : base(th, bare: true)
        {
            Radius = th.Px(14f);
            FairyX = 0.92f;
            FairyY = 0.1f;
            FairyScale = 0.45f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.Calm);
            sign = AddOver(Basics.Placed(new ImageView()));
            name = AddOver(new BaselineText(th.Px(24f), th.Ink, 500));
            state = AddOver(new BaselineText(th.Px(19f), th.Muted, 400));
        }

        public void Bind(string icon, string name, string state, bool on)
        {
            Zuhause.SetIcon(sign, ref shownIcon, icon);
            nameS = name ?? "";
            stateS = state ?? "";
            this.on = on;
            Name = nameS + ", " + stateS;
            Place();
            Tint();
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Zuhause.Centre(sign, BoxX + Th.Px(35f), BoxY + Th.Px(35f), Th.Px(30f));
            Place();
        }

        void Place()
        {
            if (BoxW <= 0) return;
            float x = BoxX + Th.Px(20f), w = Math.Max(1f, BoxW - Th.Px(40f));
            name.Set(Basics.Fit(nameS, Th.Px(24f), 500, w));
            name.Place(x, BoxY + BoxH - Th.Px(48f), w);
            state.Set(Basics.Fit(stateS, Th.Px(19f), 400, w));
            state.Place(x, BoxY + BoxH - Th.Px(20f), w);
        }

        protected override void OnFocus(bool focused) => Tint();

        void Tint()
        {
            bool f = Focused;
            Basics.Tint(fill, f ? Th.FocusSolid ?? Th.Ink : Th.Calm);
            Basics.Tint(sign, f ? Th.FocusInk : on ? Th.On : Th.Ink);
            name.Color = f ? Th.FocusInk : Th.Ink;
            state.Color = f ? Th.FocusInk : on ? Th.On : Th.Muted;
        }
    }

    /// <summary>
    /// A choice among two („An“ / „Aus“, „Offen“ / „Zu“; Android's FChip): idle a calm pill, the chosen one a ring and its
    /// text in the accent, focused the solid fill with dark text.
    /// </summary>
    sealed class FChip : FocusItem
    {
        readonly ImageView fill, ring;
        readonly BaselineText text;
        bool chosen;
        float ringR = -1f;

        public FChip(Theme th, string label) : base(th, bare: true)
        {
            FairyX = 0.85f;
            FairyY = 0f;
            FairyScale = 0.38f;
            fill = AddOver(Basics.Placed(new ImageView()));
            ring = AddOver(Basics.Placed(new ImageView()));
            ring.Hide();
            text = AddOver(new BaselineText(th.Px(22f), th.Ink, 500, HorizontalAlignment.Center));
            Label = label;
        }

        public string Label
        {
            get => text.Shown;
            set { Name = value; text.Set(value ?? ""); }
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Tint(); }
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.SetNinePatch(fill, Basics.Fill(Radius));
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Basics.Frame(ring, BoxX, BoxY, BoxW, BoxH);
            if (Radius != ringR)
            {
                float r = ringR = Radius, w = Th.Px(2f);
                Shapes.Get(() => Shapes.Ring(r, w), f => { if (HasBody()) Zuhause.Patch(ring, f); });
            }
            text.Place(BoxX + BoxW / 2, BoxY + BoxH / 2 + Th.Px(22f) * 0.36f, BoxW);
            Tint();
        }

        protected override void OnFocus(bool on) => Tint();

        void Tint()
        {
            bool f = Focused;
            Basics.Tint(fill, f ? Th.FocusSolid ?? Th.Ink : Th.Calm);
            Basics.Tint(ring, Th.On);
            if (chosen && !f) ring.Show(); else ring.Hide();
            text.Color = f ? Th.FocusInk : chosen ? Th.On : Th.Ink;
        }
    }

    /// <summary>
    /// A level as a row (Helligkeit, Position, Lautstärke; Android's FSliderRow): its name and value over a track with a
    /// knob; focused the row gets a calm fill and the focus rim (Fokus: a focused slider is a rimmed row). Left/Right in
    /// [Step]s; [OnStep] on every key, [OnRelease] when the key is let go (the shell's key-up, like Klar's slider).
    /// </summary>
    sealed class FSliderRow : FocusItem, IKeyItem, IKeyUpItem
    {
        readonly ImageView fill, track, done, knob;
        readonly BaselineText name, num;
        int value;
        public int Step = 5;
        public Action<int> OnStep { get; set; }
        public Action<int> OnRelease { get; set; }

        public FSliderRow(Theme th) : base(th)
        {
            Radius = th.Px(16f);
            FairyX = 0.97f;
            FairyY = 0.1f;
            FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.Calm);
            fill.Hide();
            name = AddOver(new BaselineText(th.Px(22f), th.Ink, 500));
            num = AddOver(new BaselineText(th.Px(22f), th.Muted, 400, HorizontalAlignment.End));
            track = AddOver(Basics.NinePatch(Basics.Bar(6)));
            done = AddOver(Basics.NinePatch(Basics.Bar(6)));
            knob = AddOver(Basics.Picture("design_dot_22.png", 22, 22));
            Basics.Tint(track, th.Track);
            Basics.Tint(done, th.Ink);
            Basics.Tint(knob, th.Ink);
        }

        public string Label { set { name.Set(value ?? ""); } }
        public string Shown { set { num.Set(value ?? ""); } }

        public int Value
        {
            get => value;
            set { value = Math.Max(0, Math.Min(100, value)); if (value == this.value) return; this.value = value; PlaceBar(); }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float x0 = BoxX + Th.Px(28f), x1 = BoxX + BoxW - Th.Px(28f);
            name.Place(x0, BoxY + Th.Px(44f), (x1 - x0) * 0.6f);
            num.Place(x1, BoxY + Th.Px(44f), (x1 - x0) * 0.35f);
            PlaceBar();
        }

        void PlaceBar()
        {
            if (BoxW <= 0) return;
            float x0 = BoxX + Th.Px(28f), x1 = BoxX + BoxW - Th.Px(28f), y = BoxY + Th.Px(86f), h = Th.Px(6f);
            float kx = x0 + (x1 - x0) * value / 100f, k = Th.Px(Focused ? 26f : 20f);
            Basics.Frame(track, x0, y - h / 2, x1 - x0, h);
            Basics.Frame(done, x0, y - h / 2, Math.Max(h, kx - x0), h);
            if (value == 0) done.Hide(); else done.Show();
            Basics.Frame(knob, kx - k / 2, y - k / 2, k, k);
        }

        protected override void OnFocus(bool on)
        {
            if (on) fill.Show(); else fill.Hide();
            PlaceBar();
        }

        public bool HandleKey(string k)
        {
            if (Keys != null && Keys(k)) return true;
            int d = k == "Left" ? -Step : k == "Right" ? Step : 0;
            if (d == 0) return false;
            int v = Math.Max(0, Math.Min(100, value + d));
            if (v != value) { Value = v; OnStep?.Invoke(v); }
            return true;
        }

        public bool KeyUp(string key)
        {
            if (key != "Left" && key != "Right") return false;
            OnRelease?.Invoke(value);
            return true;
        }
    }

    /// <summary>
    /// A device's sign on its page (Android's DeviceSign): large, on a soft glow in the accent while it is on, else on a calm
    /// disc. The glow and the disc are painted once per size on a worker (<see cref="Shapes"/>); a bind only tints.
    /// </summary>
    sealed class DeviceSign : View, ISized
    {
        readonly Theme th;
        readonly ImageView glow, disc, sign;
        string shownIcon = "";
        bool on;
        int size;

        public DeviceSign(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            glow = Basics.Placed(new ImageView());
            disc = Basics.Placed(new ImageView());
            sign = Basics.Placed(new ImageView());
            Add(glow);
            Add(disc);
            Add(sign);
            glow.Hide();
        }

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            int s = Math.Min(w, h);
            if (s == size) return;
            size = s;
            float cx = w / 2f, cy = h / 2f, dr = s / 2f * 0.62f;
            Basics.Frame(glow, cx - s / 2f, cy - s / 2f, s, s);
            Basics.Frame(disc, cx - dr, cy - dr, 2 * dr, 2 * dr);
            Zuhause.Centre(sign, cx, cy, s * 0.36f);
            uint c = th.On & 0xFFFFFF, calm = th.Calm;
            int d = (int)(2 * dr);
            Shapes.Get(() => Shapes.Painted($"focus_glow_{c:x6}", s, s, s / 2f, (u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float a = r < 0.55f ? 0x99 + (0x40 - 0x99) * (r / 0.55f) : 0x40 * Math.Max(0f, 1f - (r - 0.55f) / 0.45f);
                return ((uint)Math.Max(0, Math.Min(255, (int)a)) << 24) | c;
            }), f => { if (HasBody()) glow.ResourceUrl = f; });
            Shapes.Get(() => Basics.Flat(d, d, d / 2f, calm), f => { if (HasBody()) disc.ResourceUrl = f; });
        }

        public void Bind(string icon, bool on)
        {
            Zuhause.SetIcon(sign, ref shownIcon, icon);
            this.on = on;
            if (on) { glow.Show(); disc.Hide(); } else { glow.Hide(); disc.Show(); }
            Basics.Tint(sign, on ? th.On : th.Ink);
        }
    }

    /// <summary>„☆ Zu Favoriten“ / „★ In Favoriten“ as a Fokus pill (Android's FavoritePill); with six already it opens the edit page.</summary>
    sealed class FavoritePill
    {
        public readonly FButton Button;
        readonly StackPage page;
        string id = "";

        public FavoritePill(StackPage page, Theme th)
        {
            this.page = page;
            Button = new FButton(th, T("focus.home.fav_add"), "home_star_outline");
            Button.Ok = () =>
            {
                if (id.Length == 0) return;
                if (HomeRepo.IsFavorite(id)) HomeRepo.RemoveFavorite(id);
                else if (HomeRepo.AddFavorite(id) == HomeFavorites.Added.Full)
                {
                    var host = page.Host;
                    host.Push(host.Page(() => new FocusFavoritesPage(host)));
                }
                Refresh();
            };
        }

        public void Bind(string id) { this.id = id ?? ""; Refresh(); }

        public void Refresh()
        {
            if (id.Length == 0) return;
            bool inFav = HomeRepo.IsFavorite(id);
            Button.Label = inFav ? T("focus.home.fav_in") : T("focus.home.fav_add");
            Button.Icon = inFav ? "home_star" : "home_star_outline";
            Button.On = inFav;
        }
    }

    /// <summary>A device as a row of Alle Geräte (Android's DevRow): sign, name, value at the right; focused solid with dark text.</summary>
    sealed class DevRow : FocusItem
    {
        readonly ImageView fill, sign;
        readonly BaselineText name, value;
        string shownIcon = "", nameS = "", valueS = "";
        float valueW;
        public bool On { get; private set; }

        public DevRow(Theme th) : base(th, bare: true)
        {
            Radius = th.Px(12f);
            FairyX = 0.97f;
            FairyY = 0.08f;
            FairyScale = 0.38f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.FocusSolid ?? th.Ink);
            fill.Hide();
            sign = AddOver(Basics.Placed(new ImageView()));
            name = AddOver(new BaselineText(th.Px(23f), th.Ink, 400));
            value = AddOver(new BaselineText(th.Px(20f), th.Muted, 400, HorizontalAlignment.End));
        }

        public void Bind(string icon, string name, string value, bool on)
        {
            Zuhause.SetIcon(sign, ref shownIcon, icon);
            name = name ?? "";
            value = value ?? "";
            if (name != nameS || value != valueS)
            {
                nameS = name;
                valueS = value;
                valueW = Basics.Measure(value, Th.Px(20f), 400);
                Name = name + ", " + value;
                Arrange();
            }
            On = on;
            Tint();
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Zuhause.Centre(sign, BoxX + Th.Px(26f), BoxY + BoxH / 2, Th.Px(24f));
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float base_ = BoxY + BoxH / 2 + Th.Px(23f) * 0.36f, x = BoxX + Th.Px(52f);
            value.Set(valueS);
            value.Place(BoxX + BoxW - Th.Px(14f), base_, valueW + Th.Px(4f));
            float room = Math.Max(1f, BoxW - Th.Px(70f) - valueW - Th.Px(24f));
            name.Set(Basics.Fit(nameS, Th.Px(23f), 400, room));
            name.Place(x, base_, room);
        }

        protected override void OnFocus(bool on) => Tint();

        void Tint()
        {
            bool f = Focused;
            if (f) fill.Show(); else fill.Hide();
            Basics.Tint(sign, f ? Th.FocusInk : On ? Th.On : Th.Muted);
            name.Color = f ? Th.FocusInk : Th.Ink;
            value.Color = f ? Th.FocusInk : On ? Th.On : Th.Muted;
        }
    }

    /// <summary>
    /// A favourite as a numbered row of the edit page (Android's FavRow): number, ⋮⋮, sign, name, where; focused solid with
    /// „Verschieben · Entfernen“ at its right; picked up a ring in the accent.
    /// </summary>
    sealed class FavRow : FocusItem
    {
        readonly ImageView fill, ring, sign;
        readonly ImageView[] dots = new ImageView[6];
        readonly BaselineText num, name, where, actions;
        string shownIcon = "", nameS = "";
        bool picked;
        float ringW = -1f;

        public FavRow(Theme th) : base(th, bare: true)
        {
            Radius = th.Px(14f);
            FairyX = 0.97f;
            FairyY = 0.1f;
            FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.FocusSolid ?? th.Ink);
            fill.Hide();
            ring = AddOver(Basics.Placed(new ImageView()));
            ring.Hide();
            for (int i = 0; i < dots.Length; i++) dots[i] = AddOver(Basics.Picture("design_dot_22.png", (int)th.Px(4f), (int)th.Px(4f)));
            sign = AddOver(Basics.Placed(new ImageView()));
            num = AddOver(new BaselineText(th.Px(21f), th.Muted, 400));
            name = AddOver(new BaselineText(th.Px(25f), th.Ink, 500));
            where = AddOver(new BaselineText(th.Px(19f), th.Muted, 400));
            actions = AddOver(new BaselineText(th.Px(19f), th.FocusInk, 400, HorizontalAlignment.End));
            actions.Set(T("focus.home.fav_row_actions"));
            actions.Hide();
        }

        public void Bind(int n, string icon, string name, string where, bool picked)
        {
            Zuhause.SetIcon(sign, ref shownIcon, icon);
            nameS = name ?? "";
            num.Set(n.ToString());
            this.where.Set(where ?? "");
            this.picked = picked;
            Name = n + " " + nameS;
            Arrange();
            Tint();
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Basics.Frame(ring, BoxX, BoxY, BoxW, BoxH);
            if (BoxW != ringW)
            {
                ringW = BoxW;
                float r = Radius, w = Th.Px(2.5f);
                Shapes.Get(() => Shapes.Ring(r, w), f => { if (HasBody()) Zuhause.Patch(ring, f); });
            }
            float cy = BoxY + BoxH / 2, dx = BoxX + Th.Px(70f), d = Th.Px(4f);
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 2; c++)
                    Basics.Frame(dots[r * 2 + c], dx + c * Th.Px(8f) - d / 2, cy - Th.Px(8f) + r * Th.Px(8f) - d / 2, d, d);
            Zuhause.Centre(sign, BoxX + Th.Px(123f), cy, Th.Px(26f));
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float base_ = BoxY + BoxH / 2 + Th.Px(25f) * 0.36f, nx = BoxX + Th.Px(156f);
            num.Place(BoxX + Th.Px(24f), base_, Th.Px(40f));
            float nw = Math.Min(Basics.Measure(nameS, Th.Px(25f), 500), BoxW * 0.45f);
            name.Set(Basics.Fit(nameS, Th.Px(25f), 500, nw + 1f));
            name.Place(nx, base_, nw + 2f);
            where.Place(nx + nw + Th.Px(20f), base_, Math.Max(1f, BoxW * 0.3f));
            actions.Place(BoxX + BoxW - Th.Px(20f), base_, BoxW * 0.3f);
        }

        protected override void OnFocus(bool on) => Tint();

        void Tint()
        {
            bool f = Focused;
            if (f) { fill.Show(); actions.Show(); } else { fill.Hide(); actions.Hide(); }
            Basics.Tint(ring, Th.On);
            if (picked) ring.Show(); else ring.Hide();
            uint ink = f ? Th.FocusInk : Th.Ink, muted = f ? Th.FocusInk : Th.Muted;
            Basics.Tint(sign, ink);
            name.Color = ink;
            num.Color = muted;
            where.Color = muted;
            foreach (var d in dots) Basics.Tint(d, muted);
        }
    }
}
