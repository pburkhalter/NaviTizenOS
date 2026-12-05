using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Pages;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's Audioausgabe (Android's FocusMusicOutput.kt; docs/designs.md → Fokus; mockup musik_audioausgabe): a panel at
    /// the right over what plays (its cover dimmed at the left, the cover's colour field behind): the music service's
    /// devices (OK moves the playback there), then the home's speakers with their volume ‹ x % › (Left/Right in fives; a
    /// group sets every member, <see cref="SpeakerVolume"/>; OK plays what plays there), „Lautsprecher gruppieren ›“. The same
    /// data and actions as Klar's (<see cref="MusicOutputPage"/>); states pushed while it shows. The rows are made ahead
    /// (<see cref="GrowAhead"/>), so the answers only bind them.
    /// </summary>
    sealed class FocusOutputPage : StackPage
    {
        const float PanelW = 640f, PanelBottom = 980f, Pad = 30f, Top = 270f, TitleToRow = 26f, RowH = 72f, RowGap = 10f, SectionGap = 46f;
        const string NaviDevice = "Navi";
        const long AnswerMs = 2000;
        const int DevicesAhead = 3, SpeakersAhead = 5;

        readonly MediaCard cover;
        readonly float rowX, rowW;
        readonly ScrollLayer body;
        readonly BaselineText devicesTitle, homeTitle, note;
        readonly List<FocusOutputRow> deviceRows = new List<FocusOutputRow>(), speakerRows = new List<FocusOutputRow>();
        readonly FocusOutputRow groupRow;
        MusicSource src;
        MusicNow now;
        IReadOnlyList<MusicDevice> devices = new MusicDevice[0];
        IReadOnlyList<Speaker> speakers = new Speaker[0];
        readonly Dictionary<string, EntityState> states = new Dictionary<string, EntityState>();
        IDisposable watch, timeout, refresh;
        bool showing;
        int answered, req, scrollY;
        string coverArt;

        public FocusOutputPage(IStackHost host) : base(host)
        {
            cover = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(14f) }, Px(300f), Px(210f), Px(560f), Px(560f));
            cover.Opacity = 0.35f;
            float panelX = Right - Px(PanelW);
            Put(FocusMusicParts.Panel(Th), panelX, Px(140f), Px(PanelW), Px(PanelBottom - 140f));
            rowX = panelX + Px(Pad);
            rowW = Px(PanelW - 2 * Pad);
            body = new ScrollLayer(Px(Top - 40f), Px(PanelBottom));
            Add(body.Window);
            Text(Px(30f), Th.Ink, 700, rowX, Px(206f), rowW, text: T("music.output"));
            devicesTitle = body.Text(Px(20f), Th.Muted, 500, rowX, Px(Top), rowW);
            homeTitle = body.Text(Px(20f), Th.Muted, 500, rowX, Px(Top), rowW);
            note = body.Text(Px(20f), Th.Muted, 400, rowX, Px(Top + 50f), rowW);
            groupRow = body.Item(new FocusOutputRow(Th), rowX, Px(Top), rowW, Px(RowH));
            groupRow.Title = T("music.group.title");
            groupRow.Link = true;
            groupRow.Ok = () =>
            {
                var p = Host.Page(() => new FocusGroupPage(Host));
                p.Bind();
                Host.Push(p);
            };
            groupRow.Hide();
            homeTitle.Hide();
        }

        public override string Art => coverArt;
        public override string Crumb => T("music.output");

        public override IFocusItem DefaultFocus() =>
            (IFocusItem)deviceRows.Concat(speakerRows).FirstOrDefault(r => r.Visibility && r.Checked) ?? deviceRows.Concat(speakerRows).FirstOrDefault(r => r.Visibility);

        public override IFocusItem HeaderDown() => DefaultFocus();

        public override bool GrowAhead()
        {
            if (deviceRows.Count < DevicesAhead) { deviceRows.Add(DeviceRow()); return true; }
            if (speakerRows.Count < SpeakersAhead) { speakerRows.Add(SpeakerRow()); return true; }
            return false;
        }

        FocusOutputRow NewRow()
        {
            var r = body.Item(new FocusOutputRow(Th), rowX, Px(Top), rowW, Px(RowH));
            r.Hide();
            return r;
        }

        FocusOutputRow DeviceRow()
        {
            var r = NewRow();
            r.Ok = () => { if (r.Payload is MusicDevice d) Transfer(d); };
            return r;
        }

        FocusOutputRow SpeakerRow()
        {
            var r = NewRow();
            r.Ok = () => { if (r.Payload is Speaker s) PlayThere(s); };
            r.Keys = k => (k == "Left" || k == "Right") && Volume(r, k == "Right");
            return r;
        }

        /// <summary>The service's devices and the home's speakers; the lists show when both answered (at most <see cref="AnswerMs"/>).</summary>
        public void Bind()
        {
            now = MusicRepo.Now;
            src = now?.Service ?? MusicRepo.Sources().FirstOrDefault();
            var np = now?.Np;
            Image(np == null ? null : np.LargeImageUrl ?? np.ImageUrl);
            answered = 0;
            int r = ++req;
            void One() { if (r == req && HasBody() && ++answered == 2) Lay(); }
            if (src != null) MusicRepo.Devices(src, list => { if (r == req) devices = list ?? new MusicDevice[0]; One(); });
            else One();
            HomeRepo.Speakers(list =>
            {
                if (r == req && HasBody())
                {
                    speakers = list ?? new Speaker[0];
                    foreach (var s in speakers) if (HomeRepo.State(s.Id) is EntityState st) states[s.Id] = st;
                    if (showing) WatchSpeakers();
                }
                One();
            });
            timeout?.Dispose();
            timeout = MainTimer.After(AnswerMs, () => Ui.Safe("focus output", () => { if (r == req && HasBody() && answered < 2) { answered = 2; Lay(); } }));
        }

        public override void OnShown()
        {
            showing = true;
            MusicRepo.Watch(this, n => { if (!HasBody()) return; now = n; Lay(); });
            WatchSpeakers();
        }

        public override void OnHidden()
        {
            showing = false;
            MusicRepo.Unwatch(this);
            watch?.Dispose();
            watch = null;
            refresh?.Dispose();
            refresh = null;
        }

        void WatchSpeakers()
        {
            watch?.Dispose();
            watch = null;
            if (speakers.Count == 0) return;
            watch = HomeRepo.Watch(speakers.Select(s => s.Id).ToList(), st => { if (!HasBody()) return; states[st.Id] = st; Lay(); });
        }

        /// <summary>The two lists, top to bottom (rows are made ahead and reused).</summary>
        void Lay()
        {
            if (answered < 2) return;
            var names = new HashSet<string>(speakers.Select(s => s.Name.ToLowerInvariant()));
            var shown = devices.Where(d => !names.Contains(d.Name.ToLowerInvariant())).ToList();
            float y = Px(Top);
            var svc = src?.Name ?? "";
            devicesTitle.Set(T("music.output.devices") + (svc.Length == 0 ? "" : "  ·  " + T("music.output.via", svc)));
            y += Px(TitleToRow);
            while (deviceRows.Count < shown.Count) deviceRows.Add(DeviceRow());
            var n = now?.Np;
            for (int i = 0; i < deviceRows.Count; i++)
            {
                var r = deviceRows[i];
                var d = i < shown.Count ? shown[i] : null;
                if (d == null) { r.Hide(); continue; }
                r.Payload = d;
                // Tizen: „Navi“ is the Navi box's own player, never this TV.
                r.Title = d.Name == NaviDevice ? T("music.output_navi_box") : d.Name;
                bool active = d.Active || d.Id == n?.DeviceId;
                r.Checked = active;
                r.Chip = active && n?.Playing == true ? T("music.state.playing") : T("music.state.ready");
                r.ChipLit = active && n?.Playing == true;
                body.Move(r, rowX, y);
                r.Show();
                y += Px(RowH + RowGap);
            }
            note.Set(shown.Count == 0 && src != null ? T("music.no_devices") : "");
            if (shown.Count == 0) y += Px(RowH);
            var home = HomeRepo.Status();
            if (speakers.Count == 0) homeTitle.Hide(); else homeTitle.Show();
            y += Px(SectionGap);
            homeTitle.Set(T("music.output.home") + (home?.Name != null ? "  ·  " + T("music.output.via", home.Name) : ""));
            homeTitle.Place(rowX, y, rowW);
            y += Px(TitleToRow);
            while (speakerRows.Count < speakers.Count) speakerRows.Add(SpeakerRow());
            for (int i = 0; i < speakerRows.Count; i++)
            {
                var r = speakerRows[i];
                var s = i < speakers.Count ? speakers[i] : null;
                if (s == null) { r.Hide(); continue; }
                r.Payload = s;
                r.Title = s.Name;
                var st = SpeakerVolume.State(s, states);
                var md = st?.Media;
                r.Faded = st != null && !st.Available;
                r.Chip = st != null && !st.Available ? T("music.state.away")
                    : md?.Playing == true && !string.IsNullOrEmpty(md.Title) ? T("music.state.playing_title", md.Title)
                    : md?.Playing == true ? T("music.state.playing") : T("music.state.ready");
                r.ChipLit = md?.Playing == true;
                r.Volume = SpeakerVolume.Of(SpeakerVolume.Members(s, states), states) ?? -1;
                body.Move(r, rowX, y);
                r.Show();
                y += Px(RowH + RowGap);
            }
            bool canGroup = speakers.Count(s => !s.Group) >= 2;
            if (canGroup) { body.Move(groupRow, rowX, y); groupRow.Show(); }
            else groupRow.Hide();
            if (IsShown && Unchosen()) RequestFocus(DefaultFocus());
        }

        /// <summary>A lower row in view: the list scrolls inside the panel.</summary>
        public override void FocusMoved(IFocusItem item)
        {
            if (!(item is FocusOutputRow v) || v.GetParent() != body) return;
            float top = v.PositionY + v.Pad, end = top + Px(RowH);
            int y;
            if (end - scrollY > Px(PanelBottom - 30f)) y = (int)(end - Px(PanelBottom - 30f));
            else if (top - scrollY < Px(Top)) y = Math.Max(0, (int)(top - Px(Top + TitleToRow)));
            else return;
            scrollY = y;
            body.To(y, animate: IsShown);
            Act.Current?.Moved();
        }

        void Transfer(MusicDevice d)
        {
            var s = src;
            if (s == null) return;
            MusicRepo.Transfer(s, d.Id, err => { if (!string.IsNullOrEmpty(err)) Act.Toast(err); });
            var sent = HomeRepo.SentTo;
            if (sent != null && states.TryGetValue(sent, out var st) && st?.Media?.Playing == true) HomeRepo.SpeakerControl(sent, MusicControl.Pause, Act.Toast);
            HomeRepo.SentTo = null;
            refresh?.Dispose();
            refresh = MainTimer.After(1500, () => Ui.Safe("focus output", () =>
            {
                if (!HasBody() || src == null) return;
                MusicRepo.Devices(src, list => { if (list != null && HasBody()) { devices = list; Lay(); } });
            }));
        }

        /// <summary>What plays now (its album or playlist, else the track), else what played last, through the home on [s].</summary>
        void PlayThere(Speaker s)
        {
            var n = now;
            var link = n == null ? null : MusicRepo.ShareLink(n.Service, n.Np.ContextUri) ?? MusicRepo.ShareLink(n.Service, n.Np.TrackUri);
            if (link != null) { Send(s, link, n); return; }
            MusicRepo.LastPlayed(l =>
            {
                var lk = l == null ? null : MusicRepo.ShareLink(l.Service, l.Played.Context.Uri);
                if (lk == null) Act.Toast(T("music.output.nothing")); else Send(s, lk, null);
            });
        }

        void Send(Speaker s, string link, MusicNow n)
        {
            HomeRepo.PlayOn(s.Id, link, err =>
            {
                if (err != null) { Act.Toast(err); return; }
                if (n?.Np.Playing == true) MusicRepo.Control(n.Service, MusicControl.Pause);
                Act.Toast(T("music.output.sent", s.Name));
            });
        }

        bool Volume(FocusOutputRow r, bool up)
        {
            if (!(r.Payload is Speaker s)) return true;
            if (HomeRepo.StepVolume(SpeakerVolume.Members(s, states), up, Act.Toast) is int v) r.Volume = v;
            return true;
        }

        void Image(string url)
        {
            coverArt = url == null ? null : ThemeArt.Cover + url;
            Host.ArtChanged(this);
            cover.Payload = url;
            int s = (int)Px(560f);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
        }

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            int s = (int)Px(560f);
            cover.LoadPicture(cover.Payload as string, s, s, f => cover.Image = f);
        }
    }

    /// <summary>
    /// Fokus's „Lautsprecher gruppieren“ (Android's FocusGroupPage): the same panel as its Audioausgabe: the speaker that
    /// leads (its group's volume, Left/Right set every member) and the others; OK lets one play with the leader or alone
    /// again. Logic like Klar's <see cref="MusicGroupPage"/>; states pushed.
    /// </summary>
    sealed class FocusGroupPage : StackPage
    {
        const float PanelW = 640f, PanelBottom = 980f, Pad = 30f, Top = 290f, RowH = 72f, RowGap = 10f;
        const int RowsAhead = 4;
        readonly MediaCard cover;
        readonly float rowX, rowW;
        readonly BaselineText sub;
        readonly List<FocusOutputRow> rows = new List<FocusOutputRow>();
        IReadOnlyList<Speaker> speakers = new Speaker[0];
        readonly Dictionary<string, EntityState> states = new Dictionary<string, EntityState>();
        IDisposable watch;
        Speaker leader;
        int req;
        string coverArt;

        public FocusGroupPage(IStackHost host) : base(host)
        {
            cover = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(14f) }, Px(300f), Px(210f), Px(560f), Px(560f));
            cover.Opacity = 0.35f;
            float panelX = Right - Px(PanelW);
            Put(FocusMusicParts.Panel(Th), panelX, Px(140f), Px(PanelW), Px(PanelBottom - 140f));
            rowX = panelX + Px(Pad);
            rowW = Px(PanelW - 2 * Pad);
            Text(Px(30f), Th.Ink, 700, rowX, Px(206f), rowW, text: T("music.group.title"));
            sub = Text(Px(20f), Th.Muted, 500, rowX, Px(244f), rowW);
        }

        public override string Art => coverArt;
        public override string Crumb => T("music.group.title");

        public override IFocusItem DefaultFocus() =>
            (IFocusItem)rows.FirstOrDefault(r => r.Visibility && r.Payload != leader) ?? rows.FirstOrDefault(r => r.Visibility);

        public override IFocusItem HeaderDown() => DefaultFocus();

        public override bool GrowAhead()
        {
            if (rows.Count >= RowsAhead) return false;
            rows.Add(NewRow());
            return true;
        }

        FocusOutputRow NewRow()
        {
            var r = Item(new FocusOutputRow(Th), rowX, Px(Top), rowW, Px(RowH));
            r.Hide();
            r.Ok = () => { if (r.Payload is Speaker s) Toggle(r, s); };
            r.Keys = k =>
            {
                bool side = (k == "Left" || k == "Right") && r.Payload == leader && leader != null;
                if (side && HomeRepo.StepVolume(Together(), k == "Right", Act.Toast) is int v) r.Volume = v;
                return side;
            };
            return r;
        }

        public void Bind()
        {
            leader = null;
            var np = MusicRepo.Now?.Np;
            var url = np == null ? null : np.LargeImageUrl ?? np.ImageUrl;
            coverArt = url == null ? null : ThemeArt.Cover + url;
            Host.ArtChanged(this);
            cover.Payload = url;
            int size = (int)Px(560f);
            cover.LoadPicture(url, size, size, f => cover.Image = f);
            int r = ++req;
            HomeRepo.Speakers(list =>
            {
                if (r != req || !HasBody()) return;
                speakers = (list ?? new Speaker[0]).Where(s => !s.Group).ToList();
                foreach (var s in speakers) if (HomeRepo.State(s.Id) is EntityState st) states[s.Id] = st;
                watch?.Dispose();
                watch = IsShown ? Watch() : null;
                Lay();
                if (IsShown && Unchosen()) RequestFocus(DefaultFocus());
            });
        }

        IDisposable Watch() => speakers.Count == 0 ? null
            : HomeRepo.Watch(speakers.Select(s => s.Id).ToList(), st => { if (!HasBody()) return; states[st.Id] = st; Lay(); });

        public override void OnShown()
        {
            if (watch == null) watch = Watch();
        }

        public override void OnHidden()
        {
            watch?.Dispose();
            watch = null;
        }

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            int s = (int)Px(560f);
            cover.LoadPicture(cover.Payload as string, s, s, f => cover.Image = f);
        }

        void Lay()
        {
            var l = leader != null && speakers.Contains(leader) ? leader : PickLeader();
            leader = l;
            sub.Set(l == null ? T("music.output_path") : T("music.group.sub", l.Name));
            var with = l != null && states.TryGetValue(l.Id, out var ls) && ls?.Media != null ? ls.Media.Grouped : (IReadOnlyList<string>)new string[0];
            var order = (l != null ? new[] { l } : new Speaker[0]).Concat(speakers.Where(s => s != l)).ToList();
            while (rows.Count < order.Count) rows.Add(NewRow());
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var s = i < order.Count ? order[i] : null;
                if (s == null) { r.Hide(); continue; }
                r.Payload = s;
                r.Title = s.Name;
                r.Chip = s == l ? T("music.group.leads") : "";
                r.ChipLit = s == l && states.TryGetValue(s.Id, out var st) && st?.Media?.Playing == true;
                r.Checked = s != l && with.Contains(s.Id);
                r.Volume = s == l ? SpeakerVolume.Of(Together(), states) ?? -1 : -1;
                Move(r, rowX, Px(Top + i * (RowH + RowGap)));
                r.Show();
            }
        }

        Speaker PickLeader()
        {
            var sent = HomeRepo.SentTo is string id ? HomeRepo.SpeakersNow().FirstOrDefault(x => x.Id == id) : null;
            var want = sent?.Members.FirstOrDefault() ?? sent?.Id;
            var found = speakers.FirstOrDefault(x => x.Id == want);
            if (found != null) return found;
            var p = speakers.FirstOrDefault(x => states.TryGetValue(x.Id, out var st) && st?.Media?.Playing == true);
            if (p == null) return speakers.FirstOrDefault();
            var lead = states[p.Id].Media.Grouped.FirstOrDefault();
            return speakers.FirstOrDefault(x => x.Id == lead) ?? p;
        }

        IReadOnlyList<string> Together()
        {
            if (leader == null) return new string[0];
            var with = states.TryGetValue(leader.Id, out var st) && st?.Media != null ? st.Media.Grouped : (IReadOnlyList<string>)new string[0];
            return new[] { leader.Id }.Concat(with).Distinct().ToList();
        }

        void Toggle(FocusOutputRow r, Speaker s)
        {
            var l = leader;
            if (l == null || s == l) return;
            bool on = !r.Checked;
            r.Checked = on;
            // A late failure: the row may be gone (its view left meanwhile).
            if (on) HomeRepo.Group(l.Id, new[] { s.Id }, e => { Act.Toast(e); if (r.HasBody()) r.Checked = false; });
            else HomeRepo.Ungroup(s.Id, e => { Act.Toast(e); if (r.HasBody()) r.Checked = true; });
        }
    }

    /// <summary>Fokus's Musik's shared surfaces.</summary>
    static class FocusMusicParts
    {
        /// <summary>The panel behind the speakers and the queue: one rounded fill of the design's sheet colour (Android's SpeakerPanel).</summary>
        public static ImageView Panel(Theme th)
        {
            var v = Basics.NinePatch(Basics.Fill(th.Px(18f)));
            Basics.Tint(v, (th.SheetTop & 0xFFFFFFu) | 0xF0000000u);
            return v;
        }
    }

    /// <summary>
    /// One output in Fokus's Audioausgabe and grouping (Android's FocusOutputRow): its name, a state chip (in the accent while
    /// it plays), the volume „🔈 35 %“ (focused „‹ 35 % ›“), a ✓ when chosen or a › when it leads on. Idle a calm fill;
    /// focused the design's solid fill with dark text. Tizen: the volume's two texts are two labels swapped by visibility
    /// (a focus step lays out no text).
    /// </summary>
    sealed class FocusOutputRow : FocusItem
    {
        readonly ImageView fill, chipFill, speaker, tick, chevron;
        readonly BaselineText title, chip, value, valueFocused;
        readonly float nameSize, chipSize, valueSize;
        string titleText = "", chipText = "";
        int volume = -1;
        bool chipLit, isChecked, link, faded;

        public FocusOutputRow(Theme th) : base(th, bare: true)
        {
            Radius = th.Px(14f);
            FairyX = 0.985f; FairyY = 0.06f; FairyScale = 0.4f;
            nameSize = th.Px(26f);
            chipSize = th.Px(19f);
            valueSize = th.Px(22f);
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            chipFill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(16f))));
            chipFill.Hide();
            speaker = AddOver(LineIcons.Picture("speaker", (int)th.Px(22f), th.Ink));
            speaker.Hide();
            tick = AddOver(LineIcons.Picture("check", LineIcons.Bar, th.Ink));
            tick.Hide();
            chevron = AddOver(LineIcons.Picture("chevron", LineIcons.Sheet, th.Ink));
            chevron.Hide();
            title = AddOver(new BaselineText(nameSize, th.Ink, 500));
            chip = AddOver(new BaselineText(chipSize, th.Ink, 600));
            value = AddOver(new BaselineText(valueSize, th.Ink, 500, HorizontalAlignment.End));
            valueFocused = AddOver(new BaselineText(valueSize, th.Ink, 500, HorizontalAlignment.End));
            valueFocused.Hide();
            Tint();
        }

        public string Title
        {
            get => titleText;
            set { value = value ?? ""; if (value == titleText) return; titleText = value; Name = value; Arrange(); }
        }

        public string Chip
        {
            set { value = value ?? ""; if (value == chipText) return; chipText = value; chip.Set(value); Arrange(); }
        }

        public bool ChipLit
        {
            set { if (value == chipLit) return; chipLit = value; Tint(); }
        }

        /// <summary>0..100, &lt; 0 = none.</summary>
        public int Volume
        {
            get => volume;
            set
            {
                if (value == volume) return;
                volume = value;
                var v = value < 0 ? "" : T("format.percent", value);
                this.value.Set(v);
                valueFocused.Set(value < 0 ? "" : "‹  " + v + "  ›");
                Arrange();
            }
        }

        public bool Checked
        {
            get => isChecked;
            set { if (value == isChecked) return; isChecked = value; Arrange(); }
        }

        public bool Link
        {
            set { if (value == link) return; link = value; Arrange(); }
        }

        public bool Faded
        {
            set { if (value == faded) return; faded = value; Tint(); }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        protected override void OnFocus(bool on)
        {
            Tint();
            Arrange();
        }

        /// <summary>Idle the calm fill and ink; focused the solid fill and its ink; the chip lit in the accent.</summary>
        void Tint()
        {
            bool f = Focused;
            uint ink = f ? FocusedInk : Th.Ink;
            Basics.Tint(fill, f ? Th.FocusSolid ?? Th.Ink : Th.Calm);
            title.Color = faded && !f ? (Th.Ink & 0xFFFFFFu) | 0x80000000u : ink;
            value.Color = ink;
            valueFocused.Color = ink;
            foreach (var v in new View[] { speaker, tick, chevron }) Basics.Tint(v, ink);
            Basics.Tint(chipFill, chipLit ? Th.On : Th.Calm);
            chip.Color = chipLit || f ? FocusedInk : Th.Ink;
        }

        /// <summary>From the right: ✓ or ›, the volume with its 🔈, the chip, then the name in what is left.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, end = BoxX + BoxW - Th.Px(24f);
            if (isChecked) { LineIcons.Centre(tick, LineIcons.Bar, end - Th.Px(12f), cy); tick.Show(); end -= Th.Px(24f + 22f); } else tick.Hide();
            if (!isChecked && link) { LineIcons.Centre(chevron, LineIcons.Sheet, end - Th.Px(11f), cy); chevron.Show(); end -= Th.Px(22f + 22f); } else chevron.Hide();
            if (volume >= 0)
            {
                float base_ = cy + valueSize * 0.36f;
                var shown = Focused ? valueFocused : value;
                var hidden = Focused ? value : valueFocused;
                float w = Basics.Measure(shown.Shown, valueSize, 500);
                shown.Place(end, base_, w + Th.Px(4f));
                shown.Show();
                hidden.Hide();
                end -= w + Th.Px(10f);
                LineIcons.Centre(speaker, (int)Th.Px(22f), end - Th.Px(11f), cy);
                speaker.Show();
                end -= Th.Px(22f + 22f);
            }
            else { value.Hide(); valueFocused.Hide(); speaker.Hide(); }
            if (chipText.Length > 0)
            {
                float h = Th.Px(32f), w = Basics.Measure(chipText, chipSize, 600) + Th.Px(26f);
                Basics.Frame(chipFill, end - w, cy - h / 2, w, h);
                chipFill.Show();
                chip.Place(end - w + Th.Px(13f), cy + chipSize * 0.36f, w);
                chip.Show();
                end -= w + Th.Px(18f);
            }
            else { chipFill.Hide(); chip.Hide(); }
            float x = BoxX + Th.Px(24f);
            title.Set(Basics.Fit(titleText, nameSize, 500, Math.Max(1f, end - x)));
            title.Place(x, cy + nameSize * 0.36f, Math.Max(1f, end - x));
        }
    }
}
