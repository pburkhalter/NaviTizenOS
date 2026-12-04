using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>A room's devices and scenes (60; Android's RoomPage): one card per device (its kind as title when it is the only one), then "Szenen".</summary>
    sealed class RoomPage : StackPage
    {
        static readonly object ScenesCard = new object();
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly RecyclingGrid<HomeDeviceCard> grid;
        Room room;
        IReadOnlyList<string> ids = new string[0];
        IReadOnlyList<HomeRepo.Scene> scenes = new HomeRepo.Scene[0];
        IDisposable watch;
        int req;

        public RoomPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading("", T("path", T("home.title"), T("home.devices")));
            Text(Th.Section, Th.Ink, 700, M, Px(320f), ContentW, text: T("home.devices_row"));
            float w = (ContentW - 3 * Th.CardGap) / 4;
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<HomeDeviceCard>(4, w, Px(320f), Th.CardGap, Px(344f), () =>
            {
                var c = new HomeDeviceCard(Th);
                c.Ok = () => Open(c);
                return c;
            }, BindCard);
            Put(grid, M - pad, Px(360f) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(360f), Px(320f), Px(344f)));
        }

        public override string Art => RoomArt.Of(Th, room?.Name);

        protected override IRecycling Content => grid;

        public override IFocusItem DefaultFocus() => grid.Ready() ? grid.CellFor(grid.FocusIndex) ?? (IFocusItem)backItem : backItem;

        public void Bind(Room r)
        {
            bool same = r.Id == room?.Id;
            room = r;
            ids = r.EntityIds;
            head.title.Set(r.Name);
            int n = ++req;
            if (!same) scenes = new HomeRepo.Scene[0];
            grid.SetCount(ids.Count + (scenes.Count == 0 ? 0 : 1), keepFocus: same);
            grid.Rebind();
            HomeRepo.Scenes(r.Id, s =>
            {
                if (n != req || s == null || !HasBody()) return;
                // The room's own scenes (the home tells their rooms); the card counts only those.
                scenes = HomeRepo.RoomScenes(s, r.Id);
                grid.SetCount(ids.Count + (scenes.Count == 0 ? 0 : 1));
                grid.Rebind();
            });
        }

        public override void OnShown()
        {
            watch?.Dispose();
            watch = HomeRepo.Watch(ids, s =>
            {
                int i = HomePages.IndexOf(ids, s.Id);
                if (i >= 0 && HasBody() && grid.CellFor(i) is HomeDeviceCard c) BindCard(c, i);
            });
            grid.Rebind();
        }

        public override void OnHidden()
        {
            watch?.Dispose();
            watch = null;
        }

        void BindCard(HomeDeviceCard c, int i)
        {
            var id = i < ids.Count ? ids[i] : null;
            if (id == null)
            {
                c.Payload = ScenesCard;
                c.Title = T("home.scenes");
                c.Value = scenes.Count > 0 ? scenes[0].Name : "";
                c.Detail = HomePages.NScenes(scenes.Count);
                return;
            }
            c.Payload = id;
            var s = HomeRepo.State(id);
            var kind = room?.Kind(id) ?? DeviceKind.Other;
            bool alone = ids.Count(x => room?.Kind(x) == kind) == 1;
            var name = HomeText.Name(s, kind);
            c.Title = alone || name == null ? HomeText.KindLabel(kind) : name;
            c.Value = HomeText.Value(s);
            // "Deckenlicht · An" under its kind, "Licht · An" under its name (render.py 60).
            var word = HomeText.StateWord(s);
            c.Detail = HomePages.Join(" · ", alone ? name : HomeText.KindLabel(kind), word.Length == 0 ? null : word);
        }

        void Open(HomeDeviceCard c)
        {
            var r = room;
            if (r == null) return;
            if (c.Payload is string id)
            {
                var p = Host.Page(() => new ControlPage(Host));
                p.Bind(r, id);
                Host.Push(p);
            }
            else if (c.Payload == ScenesCard)
            {
                var p = Host.Page(() => new ScenesPage(Host));
                p.Bind(r);
                Host.Push(p);
            }
        }
    }

    /// <summary>
    /// One device (render.py `home` 10/41 and `control` 61/62/79/80; Android's ControlPage): the room as title, the kind,
    /// the big value, the slider (Left/Right in 5 % steps) or the stepper (by the device's step), a line ("Warmweiß ·
    /// Deckenlicht") and the on/off action. Lights and fans: the action is primary at 620 and has the focus (one OK
    /// switches); blinds and media: the slider has it, the action is secondary at 740; heating: "−" has it, the action at
    /// 740 (primary while it is off, the stepper hidden). While held, the slider sends at most every <see cref="SendMs"/>
    /// and the final value on release (the shell's key-up).
    /// </summary>
    sealed class ControlPage : StackPage
    {
        /// <summary>A held slider sends at most this often (the design's rule: smooth, not a request per key repeat).</summary>
        public const long SendMs = 250;
        const long EditMs = 1200;
        readonly BackButton backItem;
        readonly BaselineText title, subtitle, value, line;
        readonly Slider slider;
        readonly KeyButton minus, plus;
        readonly TextButton primary, secondary;
        readonly FavoriteControl favorite;
        Room room;
        string id = "";
        IDisposable watch, sendLater, finalTarget;
        /// <summary>Until then the page keeps what the person set (pushes and binds do not move the slider back).</summary>
        long editUntil;
        long sentAt;
        object sent, pending;
        double target;
        /// <summary>A stepper's last value waits to go out (<see cref="FinalTarget"/>).</summary>
        bool finalPending;

        public ControlPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            title = Text(Th.Hero, Th.Ink, 700, M, Px(260f), ContentW * 0.6f);
            subtitle = Text(Th.BodyLarge, Th.Muted, 400, M, Px(310f), ContentW * 0.6f);
            value = Text(Th.Metric, Th.Ink, 400, M, Px(460f), ContentW * 0.6f);
            line = Text(Th.Body, Th.Ink, 400, M, Px(570f), ContentW * 0.6f);
            slider = new Slider(Th);
            minus = new KeyButton(Th, "−", Th.Surface, Th.Primary, Th.Symbol);
            plus = new KeyButton(Th, "+", Th.Surface, Th.Primary, Th.Symbol);
            primary = new TextButton(Th, "", primary: true);
            secondary = new TextButton(Th, "", primary: false);
            favorite = new FavoriteControl(this, Th, ContentW * 0.8f);
            this.PutSlider(slider, Th, M, Px(500f), Px(640f));
            Item(minus, M, Px(620f), Px(128f), Px(68f));
            Item(plus, M + Px(148f), Px(620f), Px(128f), Px(68f));
            Item(primary, M, Px(620f), Px(160f), Th.ButtonHeight);
            Item(secondary, M, Px(740f), Px(160f), Th.ButtonHeight);
            slider.OnStep = v => { Edited(); ShowLevel(v); Send(v); };
            slider.OnRelease = v => Flush(v);
            minus.Ok = () => StepTarget(-1);
            plus.Ok = () => StepTarget(1);
            primary.Ok = Toggle;
            secondary.Ok = Toggle;
            minus.Keys = k => k == "Down" && secondary.IsShown && RequestFocus(secondary);
            plus.Keys = k => k == "Down" && secondary.IsShown && RequestFocus(secondary);
            // Down from the slider: the action, not the favourite pill beside it that the geometry would pick (08).
            slider.Keys = k => k == "Down" && RequestFocus(primary.IsShown ? primary : secondary.IsShown ? secondary : null);
        }

        public override string Art => RoomArt.Of(Th, room?.Name);

        DeviceKind Kind => room != null && room.Kinds.TryGetValue(id, out var k) ? k : State?.Kind ?? DeviceKind.Other;

        EntityState State => HomeRepo.State(id);

        public override IFocusItem DefaultFocus()
        {
            var s = State;
            var k = Kind;
            if (s == null || !s.Available) return backItem;
            if (k == DeviceKind.Climate) return minus.Visibility ? minus : (IFocusItem)primary;
            if (k == DeviceKind.Cover || k == DeviceKind.Media) return slider.Visibility ? slider : VisibleButton();
            return VisibleButton();
        }

        /// <summary>The shown action, else the slider (Tizen: else "Zurück", so the view always has a focus).</summary>
        IFocusItem VisibleButton() =>
            primary.Visibility ? primary : secondary.Visibility ? secondary : slider.Visibility ? slider : (IFocusItem)backItem;

        public void Bind(Room r, string entity)
        {
            room = r;
            id = entity;
            editUntil = 0;
            sent = null;
            pending = null;
            // Nothing of the device shown before goes out to this one (the view is reused from the pool).
            sendLater?.Dispose();
            sendLater = null;
            finalTarget?.Dispose();
            finalTarget = null;
            finalPending = false;
            title.Set(r.Name);
            BindState();
            // The state arrives: the focus moves from "Zurück" (where it waited) to the control, not from where the person put it.
            if (State == null) HomeRepo.Fetch(new[] { entity }, (_, __) =>
            {
                if (id != entity || !HasBody()) return;
                BindState();
                var f = Act.Focused;
                if (IsShown && (f == null || ReferenceEquals(f, backItem) || !Ui.VisibleChain(f.View))) RequestFocus(DefaultFocus());
            });
        }

        public override void OnShown()
        {
            watch?.Dispose();
            watch = HomeRepo.Watch(new[] { id }, s => { if (s.Id == id && HasBody()) BindState(); });
            // Back from the edit page (a favourite removed there).
            favorite.Refresh();
        }

        public override void OnHidden()
        {
            watch?.Dispose();
            watch = null;
            // A value still waiting goes out now (to this device, before the view is reused).
            if (pending != null) { sendLater?.Dispose(); sendLater = null; Out(pending); }
            if (finalPending) { finalTarget?.Dispose(); finalTarget = null; finalPending = false; Flush(target); }
        }

        void BindState()
        {
            var s = State;
            var k = Kind;
            subtitle.Set(HomeText.KindLabel(k));
            bool editing = Idle.Clock() < editUntil;
            int? level = s != null && s.Controls.Contains(HomeFeature.Level) ? s.Level : null;
            bool stepper = s != null && s.Controls.Contains(HomeFeature.Target) && (s.Active || !s.Controls.Contains(HomeFeature.Toggle));
            Show(slider, level != null && s.Available);
            Show(minus, stepper && s.Available);
            Show(plus, stepper && s.Available);
            if (!editing)
            {
                if (level != null) slider.Value = level.Value;
                if (s?.Target != null) target = s.Target.Value;
                string v;
                if (s == null) v = "…";
                else if (k == DeviceKind.Climate && stepper) v = HomeText.Temperature(target, s.Unit);
                else if (level != null && (k == DeviceKind.Cover || k == DeviceKind.Media)) v = T("format.percent", level.Value);
                else if (level != null) v = s.Active ? T("format.percent", level.Value) : T("format.percent", 0);
                else v = HomeText.Value(s);
                value.Set(v);
            }
            line.Set(Describe(s));
            // The action: on/off by kind; lights and fans primary at 620, the others at 740 (primary while off: 80).
            bool canToggle = s != null && s.Available && s.Controls.Contains(HomeFeature.Toggle);
            string label;
            if (!canToggle) label = "";
            else if (k == DeviceKind.Cover) label = (level ?? (s.Active ? 100 : 0)) > 0 ? T("home.close") : T("home.open_cover");
            else if (k == DeviceKind.Climate) label = s.Active ? T("home.turn_off_kind", HomeText.KindLabel(k)) : T("home.turn_on_kind", HomeText.KindLabel(k));
            else label = s.Active ? T("home.turn_off") : T("home.turn_on");
            // render.py: the `home` page (lights) has its action at 620, the `control` pages (blinds, heating) at 740.
            bool lightLike = k != DeviceKind.Climate && (k != DeviceKind.Cover && k != DeviceKind.Media || !slider.Visibility);
            bool usePrimary = canToggle && (lightLike || k == DeviceKind.Climate && !stepper);
            var f = Act.Focused;
            bool had = ReferenceEquals(f, primary) || ReferenceEquals(f, secondary);
            Show(primary, usePrimary);
            Show(secondary, canToggle && !usePrimary);
            var b = usePrimary ? primary : secondary;
            b.Label = label;
            Resize(b, b.WidthFor());
            Move(b, M, Px(lightLike ? 620f : 740f));
            // 08: "☆ Zu Favoriten" 20 px right of the action (where there is none: in its place), its hint below.
            favorite.Bind(id, s != null ? HomeText.Name(s, k) ?? HomeText.KindLabel(k) : HomeText.KindLabel(k));
            favorite.Place(canToggle ? M + b.WidthFor() + Px(20f) : M, Px(lightLike ? 620f : 740f));
            // The focus stays on the action when it changed its kind (heating switched off: "−" disappears).
            bool gone = f != null && !Ui.VisibleChain(f.View);
            if (IsShown && (had || gone) && b.Visibility && !b.Focused) RequestFocus(b);
            else if (IsShown && gone) RequestFocus(DefaultFocus());
        }

        static void Show(View v, bool on) { if (on) v.Show(); else v.Hide(); }

        /// <summary>"Warmweiß · Deckenlicht", "Position · Wohnzimmer", "Solltemperatur · Aktuell 20 °C".</summary>
        string Describe(EntityState s)
        {
            if (s == null) return "";
            if (!s.Available) return T("home.unavailable_line");
            var k = Kind;
            var name = HomeText.Name(s, k);
            switch (k)
            {
                case DeviceKind.Climate:
                    // Tizen: "Solltemperatur" only where there is one (a home that tells no target).
                    return HomePages.Join(" · ",
                        !s.Active && s.Controls.Contains(HomeFeature.Toggle) ? T("home.climate_off", HomeText.KindLabel(k)) : s.Target != null ? T("home.state.target") : null,
                        s.Current != null ? T("home.current", HomeText.Temperature(s.Current.Value, s.Unit)) : null);
                case DeviceKind.Cover:
                    return HomePages.Join(" · ", HomeText.StateWord(s), room?.Name);
                default:
                    return HomePages.Join("  ·  ", s.Active && k == DeviceKind.Light ? s.Detail : null, name ?? room?.Name);
            }
        }

        void Edited() => editUntil = Idle.Clock() + EditMs;

        void ShowLevel(int level) => value.Set(T("format.percent", level));

        void StepTarget(int d)
        {
            var s = State;
            if (s == null) return;
            double step = s.Step ?? 0.5;
            double v = Math.Max(s.Min ?? double.NegativeInfinity, Math.Min(s.Max ?? double.PositiveInfinity, target + d * step));
            if (v == target) return;
            target = v;
            Edited();
            value.Set(HomeText.Temperature(v, s.Unit));
            Send(v);
            // A press is a release too: the last value goes out once the presses stop.
            finalTarget?.Dispose();
            finalPending = true;
            finalTarget = MainTimer.After(SendMs, FinalTarget);
        }

        void FinalTarget()
        {
            finalTarget = null;
            finalPending = false;
            Flush(target);
        }

        /// <summary>At most every <see cref="SendMs"/> while the value changes; the rest waits for the next slot.</summary>
        void Send(object v)
        {
            long now = Idle.Clock();
            sendLater?.Dispose();
            sendLater = null;
            if (now - sentAt >= SendMs) Out(v);
            else { pending = v; sendLater = MainTimer.After(SendMs - (now - sentAt), SendPending); }
        }

        void SendPending()
        {
            sendLater = null;
            if (pending != null) Out(pending);
        }

        /// <summary>The key was let go: the final value (unless it went out already).</summary>
        void Flush(object v)
        {
            sendLater?.Dispose();
            sendLater = null;
            Edited();
            if (!Equals(v, sent)) Out(v);
        }

        void Out(object v)
        {
            pending = null;
            sent = v;
            sentAt = Idle.Clock();
            var e = id;
            if (v is int i) HomeRepo.SetLevel(e, i, err => Act.Say(err, 5));
            else if (v is double t) HomeRepo.SetTarget(e, t, err => Act.Say(err, 5));
        }

        void Toggle()
        {
            var s = State;
            if (s == null) return;
            editUntil = 0;
            bool on = Kind == DeviceKind.Cover ? (s.Level ?? (s.Active ? 100 : 0)) == 0 : !s.Active;
            HomeRepo.Turn(id, on, err => Act.Say(err, 5));
        }
    }

    /// <summary>
    /// „☆ Zu Favoriten“ / „★ In Favoriten“ on a device's or a scene's page (08; Android's FavoriteControl): a secondary pill
    /// (64 px, body, bold, `surface`, at least 268 wide) beside the main action and one line under it ("Deckenlicht
    /// erscheint auf Zuhause unter Favoriten. OK entfernt es wieder."). With six favourites already that line is a link,
    /// „Höchstens 6 Favoriten · bearbeiten ›“ (the edit page); OK on „Zu Favoriten“ then moves the focus to it.
    /// </summary>
    sealed class FavoriteControl
    {
        readonly StackPage page;
        readonly Theme th;
        readonly IconPill pill;
        readonly BaselineText hint;
        readonly ChoicePill full;
        string id = "", name = "";

        public FavoriteControl(StackPage page, Theme th, float hintW, int hintLines = 1)
        {
            this.page = page;
            this.th = th;
            pill = page.Item(new IconPill(th, T("home.fav_add"), "home_star_outline", th.Body, th.Px(26f), th.Px(32f), th.Px(12f), th.Px(32f),
                th.Surface, bold: true), 0f, 0f, th.Px(268f), th.ButtonHeight);
            hint = page.Text(th.Body, th.Muted, 400, 0f, 0f, hintW, maxLines: hintLines);
            full = new ChoicePill(th, T("home.fav_full"), 0, size: th.Body, inset: th.Px(16f));
            page.Item(full, 0f, 0f, Basics.Measure(full.Label, th.Body, 600) + th.Px(32f), th.Px(44f));
            full.Hide();
            pill.Ok = Toggle;
            full.Ok = () => page.Host.Push(page.Host.Page(() => new FavoritesPage(page.Host)));
        }

        /// <summary>The device or scene [entity] (its [label] in the line).</summary>
        public void Bind(string entity, string label)
        {
            id = entity;
            name = label;
            Refresh();
        }

        /// <summary>The pill's shape at [x], [y]; the line starts at [textX], its baseline 130 px below the pill's top (08: 620 → 750).</summary>
        public void Place(float x, float y, float textX = -1f)
        {
            if (textX < 0) textX = th.Margin;
            page.Move(pill, x, y);
            float b = y + th.Px(130f);
            hint.Place(textX, b, hint.Width);
            // The link's text on the same baseline and edge (its pill reaches 16 px further left, render.py's links).
            page.Move(full, textX - th.Px(16f), b - th.Body * 0.36f - th.Px(22f));
        }

        /// <summary>The pill and the line for the favourites as they are now (also after the edit page changed them).</summary>
        public void Refresh()
        {
            if (id.Length == 0) return;
            var favs = HomeRepo.Favorites();
            bool inFav = favs.Contains(id);
            pill.Label = inFav ? T("home.fav_in") : T("home.fav_add");
            pill.Icon = inFav ? "home_star" : "home_star_outline";
            page.Resize(pill, Math.Max(pill.WidthFor(), th.Px(268f)));
            bool isFull = !inFav && favs.Count >= HomeFavorites.Max;
            if (isFull) { full.Show(); hint.Hide(); } else { full.Hide(); hint.Show(); }
            hint.Set(inFav ? T("home.fav_in_hint", name) : T("home.fav_add_hint", name));
        }

        void Toggle()
        {
            if (HomeRepo.IsFavorite(id)) HomeRepo.RemoveFavorite(id);
            else if (HomeRepo.AddFavorite(id) == HomeFavorites.Added.Full)
            {
                Refresh();
                if (Ui.VisibleChain(full)) Basics.RequestFocus(full);
                return;
            }
            Refresh();
        }
    }
}
