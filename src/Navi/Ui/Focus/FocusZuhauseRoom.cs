using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// A room in Fokus (Android's FocusRoomPage; mockup zuhause_raum): its picture with its name and „2 von 6 an · 21,5 °C“ at
    /// the left; at the right its scenes (when the home tells them) and its devices as calm tiles, three across.
    /// </summary>
    sealed class FocusRoomPage : StackPage
    {
        const float DeviceH = 166f;
        readonly MediaCard pic;
        readonly BaselineText name, line, devLabel;
        readonly float x0;
        readonly FocusSceneRow sceneRow;
        readonly RecyclingGrid<FavTile> grid;
        Room room;
        IReadOnlyList<string> ids = new string[0];
        IDisposable watch;
        int req;

        public FocusRoomPage(IStackHost host) : base(host)
        {
            float gap = Px(24f);
            pic = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(14f) }, M, Px(150f), Px(560f), Px(470f));
            name = Text(Px(56f), Th.Ink, 700, M, Px(700f), Px(560f));
            line = Text(Px(24f), Th.Muted, 400, M, Px(746f), Px(560f));
            x0 = M + Px(664f);
            devLabel = Text(Px(21f), Th.Muted, 500, x0, Px(168f), Px(400f), text: T("focus.home.devices"));
            float tileW = (Right - x0 - 2 * gap) / 3;
            sceneRow = new FocusSceneRow(Th, Right - x0, 4, 112f, sc => Zuhause.AskScene(this, sc, room), () =>
            {
                var p = Host.Page(() => new FocusScenesPage(Host));
                p.Bind(room);
                Host.Push(p);
            });
            sceneRow.AddTo(this, x0, Px(150f));
            int pad = Basics.RimPad(Th);
            grid = new RecyclingGrid<FavTile>(3, tileW, Px(DeviceH), gap, Px(DeviceH + 24f), () =>
            {
                var c = new FavTile(Th);
                c.Ok = () => { if (c.Payload is string id && room != null) Zuhause.OpenDevice(this, new[] { room }, id); };
                return c;
            }, BindTile);
            Put(grid, x0 - pad, Px(190f) - pad, Right - x0 + 2 * pad, Basics.RowsHeight(Th, Px(190f), Px(DeviceH), Px(DeviceH + 24f)));
        }

        public override string Crumb => room?.Name;
        public override string Art => RoomArt.Of(Th, room?.Name);
        protected override IRecycling Content => grid;

        public override IFocusItem DefaultFocus() =>
            grid.Ready() ? grid.CellFor(grid.FocusIndex) : (IFocusItem)sceneRow.First();

        public void Bind(Room r)
        {
            bool same = r.Id == room?.Id;
            room = r;
            ids = r.EntityIds;
            name.Set(r.Name);
            pic.LoadPicture(Zuhause.ArtUrl(Th, RoomArt.Of(Th, r.Name)), (int)Px(560f), (int)Px(470f), f => pic.Image = f);
            BindLine();
            int n = ++req;
            if (!same) BindScenes(new HomeRepo.Scene[0]);
            grid.SetCount(ids.Count, keepFocus: same);
            grid.Rebind();
            HomeRepo.Scenes(r.Id, s =>
            {
                if (n != req || s == null || !HasBody()) return;
                BindScenes(HomeRepo.RoomScenes(s, r.Id));
            });
        }

        void BindLine()
        {
            var states = ids.Select(HomeRepo.State).ToList();
            int on = states.Count(HomeBoard.IsOn);
            var climate = states.FirstOrDefault(s => s?.Kind == DeviceKind.Climate && s.Available && s.Current != null);
            var temp = climate != null ? HomeText.Temperature(climate.Current.Value, climate.Unit) : null;
            line.Color = on > 0 ? Th.On : Th.Muted;
            line.Set(Zuhause.Join(" · ", on > 0 ? T("home.n_of_m_on", on, ids.Count) : T("home.all_off"), temp));
        }

        void BindScenes(IReadOnlyList<HomeRepo.Scene> scenes)
        {
            sceneRow.Bind(scenes);
            float offset = sceneRow.HasScenes ? sceneRow.HeightUnits + 22f : 0f;
            float top = Px(190f + offset);
            devLabel.Place(x0, Px(168f + offset), Px(400f));
            int pad = Basics.RimPad(Th);
            int y = (int)(top - pad);
            if (grid.PositionY != y) grid.PositionY = y;
            grid.SetSize((int)(Right - x0 + 2 * pad), (int)Basics.RowsHeight(Th, top, Px(DeviceH), Px(DeviceH + 24f)));
        }

        public override void OnShown()
        {
            watch?.Dispose();
            watch = HomeRepo.Watch(ids, s =>
            {
                if (!HasBody()) return;
                for (int i = 0; i < ids.Count; i++) if (ids[i] == s.Id && grid.CellFor(i) is FavTile c) BindTile(c, i);
                BindLine();
            });
            grid.Rebind();
        }

        public override void OnHidden()
        {
            watch?.Dispose();
            watch = null;
        }

        void BindTile(FavTile c, int i)
        {
            var id = i < ids.Count ? ids[i] : null;
            if (id == null) return;
            c.Payload = id;
            var s = HomeRepo.State(id);
            var kind = room?.Kind(id) ?? s?.Kind ?? DeviceKind.Other;
            c.Bind(Zuhause.Icon(kind), HomeText.Name(s, kind) ?? HomeText.KindLabel(kind), Zuhause.Value(s), HomeBoard.IsOn(s));
        }
    }

    /// <summary>
    /// One device in Fokus (Android's FocusControlPage; mockups zuhause_licht, _rollo, _heizung): its sign large at the left
    /// (glowing in the accent while on) and „☆ Zu Favoriten“ under it; at the right its name, „Wohnzimmer · An“, then its
    /// controls: „Ein / Aus“ (chips; a blind „Offen / Zu“), the level as a rimmed slider row (Helligkeit, Position,
    /// Lautstärke), a heating's target with − and +. Values go out like Klar's control page: a held slider at most every
    /// <see cref="SendMs"/>, the final value on release; pushes never move what the person just set.
    /// </summary>
    sealed class FocusControlPage : StackPage
    {
        public const long SendMs = 250;
        const long EditMs = 1200;
        readonly DeviceSign sign;
        readonly FavoritePill favorite;
        readonly float x0;
        readonly BaselineText title, where, toggleLabel, targetLabel, targetValue, current;
        readonly FChip onChip, offChip;
        readonly FSliderRow slider;
        readonly FRound minus, plus;
        Room room;
        string id = "";
        IDisposable watch, sendLater, finalTarget;
        long editUntil, sentAt;
        object sent, pending;
        double target;
        bool finalPending;

        public FocusControlPage(IStackHost host) : base(host)
        {
            sign = Put(new DeviceSign(Th), M + Px(80f), Px(260f), Px(420f), Px(420f));
            favorite = new FavoritePill(this, Th);
            x0 = M + Px(624f);
            float w0 = Right - x0;
            title = Text(Px(76f), Th.Ink, 700, x0, Px(300f), w0);
            where = Text(Px(24f), Th.Muted, 400, x0, Px(346f), w0);
            toggleLabel = Text(Px(22f), Th.Ink, 500, x0 + Px(28f), Px(440f), w0);
            onChip = Item(new FChip(Th, T("focus.home.on")), x0 + Px(28f), Px(464f), Px(128f), Px(56f));
            offChip = Item(new FChip(Th, T("focus.home.off")), x0 + Px(172f), Px(464f), Px(128f), Px(56f));
            slider = Item(new FSliderRow(Th), x0, Px(560f), w0, Px(124f));
            targetLabel = Text(Px(22f), Th.Ink, 500, x0 + Px(28f), Px(600f), w0, text: T("focus.home.target"));
            targetValue = Text(Px(64f), Th.Ink, 300, x0 + Px(28f), Px(690f), Px(360f));
            minus = Item(new FRound(Th, "remove", "−"), x0 + Px(400f), Px(630f), Px(72f), Px(72f));
            plus = Item(new FRound(Th, "add", "+"), x0 + Px(492f), Px(630f), Px(72f), Px(72f));
            current = Text(Px(22f), Th.Muted, 400, x0 + Px(28f), Px(760f), w0);
            var fb = favorite.Button;
            float fh = Px(56f);
            Item(fb, M + Px(80f), Px(760f), fb.WantedWidth(fh), fh);
            onChip.Ok = () => Turn(true);
            offChip.Ok = () => Turn(false);
            slider.OnStep = v => { Edited(); slider.Shown = T("format.percent", v); Send(v); };
            slider.OnRelease = v => Flush(v);
            minus.Ok = () => StepTarget(-1);
            plus.Ok = () => StepTarget(1);
            slider.Keys = k => k == "Up" && onChip.Visibility && RequestFocus(onChip);
        }

        DeviceKind Kind => room != null && room.Kinds.TryGetValue(id, out var k) ? k : State?.Kind ?? DeviceKind.Other;
        EntityState State => HomeRepo.State(id);

        public override string Crumb => id.Length == 0 ? null : HomeText.Name(State, Kind) ?? HomeText.KindLabel(Kind);
        public override string Art => RoomArt.Of(Th, room?.Name);

        public override IFocusItem DefaultFocus()
        {
            var k = Kind;
            if (slider.Visibility && (k == DeviceKind.Cover || k == DeviceKind.Media)) return slider;
            if (onChip.Visibility) return State?.Active == true ? onChip : offChip;
            if (minus.Visibility) return minus;
            if (slider.Visibility) return slider;
            return favorite.Button;
        }

        public void Bind(Room r, string entity)
        {
            room = r;
            id = entity;
            editUntil = 0;
            sent = null;
            pending = null;
            sendLater?.Dispose();
            sendLater = null;
            finalTarget?.Dispose();
            finalTarget = null;
            finalPending = false;
            favorite.Bind(entity);
            BindState();
            if (State == null) HomeRepo.Fetch(new[] { entity }, (_, __) =>
            {
                if (id != entity || !HasBody()) return;
                BindState();
                var f = Act.Focused;
                if (IsShown && (f == null || !Ui.VisibleChain(f.View))) RequestFocus(DefaultFocus());
            });
        }

        public override void OnShown()
        {
            watch?.Dispose();
            watch = HomeRepo.Watch(new[] { id }, s => { if (s.Id == id && HasBody()) BindState(); });
            favorite.Refresh();
        }

        public override void OnHidden()
        {
            watch?.Dispose();
            watch = null;
            if (pending != null) { sendLater?.Dispose(); sendLater = null; Out(pending); }
            if (finalPending) { finalTarget?.Dispose(); finalTarget = null; finalPending = false; Flush(target); }
        }

        void BindState()
        {
            var s = State;
            var k = Kind;
            bool on = HomeBoard.IsOn(s);
            title.Set(HomeText.Name(s, k) ?? HomeText.KindLabel(k));
            sign.Bind(Zuhause.Icon(k), on || k == DeviceKind.Cover && (s?.Level ?? 0) > 0);
            string word = s == null ? "…" : !s.Available ? T("home.offline") : k == DeviceKind.Cover ? HomeText.Value(s)
                : s.Active ? T("focus.home.on") : T("focus.home.off");
            where.Set(Zuhause.Join(" · ", room?.Name, word));
            where.Color = on ? Th.On : Th.Muted;
            bool editing = Idle.Clock() < editUntil;
            int? level = s != null && s.Available && s.Controls.Contains(HomeFeature.Level) ? s.Level : null;
            bool canToggle = s != null && s.Available && s.Controls.Contains(HomeFeature.Toggle);
            bool stepper = s != null && s.Available && s.Controls.Contains(HomeFeature.Target) && (s.Active || !s.Controls.Contains(HomeFeature.Toggle));
            var f = Act.Focused;
            toggleLabel.Show(canToggle);
            onChip.Show(canToggle);
            offChip.Show(canToggle);
            bool open = (level ?? (s?.Active == true ? 100 : 0)) > 0;
            bool cover = k == DeviceKind.Cover;
            toggleLabel.Set(cover ? T("focus.home.cover") : T("focus.home.on_off"));
            onChip.Label = cover ? T("focus.home.open") : T("focus.home.on");
            offChip.Label = cover ? T("focus.home.closed") : T("focus.home.off");
            onChip.Chosen = cover ? open : s?.Active == true;
            offChip.Chosen = cover ? !open : s?.Active == false;
            slider.Show(level != null);
            slider.Label = cover ? T("focus.home.position") : k == DeviceKind.Media ? T("focus.home.volume") : T("focus.home.brightness");
            if (level != null && !editing)
            {
                int shown = cover || k == DeviceKind.Media || s.Active ? level.Value : 0;
                slider.Value = shown;
                slider.Shown = T("format.percent", shown);
            }
            // The level row sits under the chips; without chips (a blind or a speaker with none) it takes their place.
            Move(slider, x0, Px(canToggle ? 560f : 420f));
            bool sv = stepper && level == null;
            targetLabel.Show(sv);
            targetValue.Show(sv);
            minus.Show(sv);
            plus.Show(sv);
            if (stepper && !editing && s.Target != null) target = s.Target.Value;
            if (sv) targetValue.Set(HomeText.Temperature(target, s?.Unit));
            current.Set(s?.Current != null && s.Available ? T("home.current", HomeText.Temperature(s.Current.Value, s.Unit)) : "");
            bool gone = f != null && !Ui.VisibleChain(f.View);
            if (IsShown && (f == null || gone)) RequestFocus(DefaultFocus());
        }

        void Edited() => editUntil = Idle.Clock() + EditMs;

        void Turn(bool on)
        {
            var s = State;
            if (s == null) return;
            editUntil = 0;
            bool now = Kind == DeviceKind.Cover ? (s.Level ?? (s.Active ? 100 : 0)) > 0 : s.Active;
            if (now == on) return;
            HomeRepo.Turn(id, on, err => Act.Say(err, 5));
        }

        void StepTarget(int d)
        {
            var s = State;
            if (s == null) return;
            double step = s.Step ?? 0.5;
            double v = Math.Max(s.Min ?? double.NegativeInfinity, Math.Min(s.Max ?? double.PositiveInfinity, target + d * step));
            if (v == target) return;
            target = v;
            Edited();
            targetValue.Set(HomeText.Temperature(v, s.Unit));
            Send(v);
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
    }
}
