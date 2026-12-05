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

namespace Navi.Pages
{
    /// <summary>
    /// The Audioausgabe (owner 2026-11-29, draft musik-c-audioausgabe; Android's MusicOutput.kt, a8030a7; Für dich's output
    /// chip and the player's room line): the music service's devices („Geräte · über Spotify“: OK moves the playback there),
    /// then the home's speakers („Lautsprecher im Haus · über Home Assistant“, always, not only when the service lists them):
    /// their state (spielt / bereit), the volume ‹ x % › with Left/Right (on the multiples of 5; the home's group shows its
    /// quietest member and sets every member: <see cref="SpeakerVolume"/>), OK plays what plays now (else what played last)
    /// there through the home and pauses the service's own playback; the home's group of them as one row, and „Lautsprecher
    /// gruppieren ›“. A speaker the service also lists (the same name: Sonos registers under its room) shows once, as the
    /// home's. States are pushed.
    ///
    /// Tizen: „Navi“ among the service's devices is the Navi box's player (this TV is no Connect device). The rows are made
    /// ahead (<see cref="GrowAhead"/>: a few for each list), so the answers only bind them.
    /// </summary>
    sealed class MusicOutputPage : StackPage
    {
        /// <summary>Draft C: the first section's title baseline, rows 72 high and 1000 wide, 12 apart.</summary>
        const float Top = 291f, TitleToRow = 31f, RowW = 1000f, RowH = 72f, RowGap = 12f, SectionGap = 52f;
        const string NaviDevice = "Navi";
        const long AnswerMs = 2000;
        /// <summary>Rows made ahead: the service's devices and the home's speakers (with its group).</summary>
        const int DevicesAhead = 3, SpeakersAhead = 5;

        readonly BackButton backItem;
        readonly ScrollLayer body;
        readonly BaselineText devicesTitle, homeTitle, note;
        readonly List<OutputRow> deviceRows = new List<OutputRow>(), speakerRows = new List<OutputRow>();
        readonly OutputRow groupRow;

        MusicSource src;
        MusicNow now;
        IReadOnlyList<MusicDevice> devices = new MusicDevice[0];
        IReadOnlyList<Speaker> speakers = new Speaker[0];
        readonly Dictionary<string, EntityState> states = new Dictionary<string, EntityState>();
        IDisposable watch, timeout, refresh;
        bool showing;
        int answered, req, scrollY;

        public MusicOutputPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            Heading(T("music.output"), T("music.output_path"));
            body = new ScrollLayer(Px(Top - 40f), Ui.H);
            Add(body.Window);
            devicesTitle = body.Text(Th.Body, Th.Ink, 700, M, Px(Top), Px(RowW));
            homeTitle = body.Text(Th.Body, Th.Ink, 700, M, Px(Top), Px(RowW));
            note = body.Text(Th.Body, Th.Muted, 400, M, Px(Top + 60f), Px(RowW));
            groupRow = body.Item(new OutputRow(Th), M, Px(Top), Px(RowW), Px(RowH));
            groupRow.Title = T("music.group.title");
            groupRow.Link = true;
            groupRow.Ok = () =>
            {
                var p = Host.Page(() => new MusicGroupPage(Host));
                p.Bind();
                Host.Push(p);
            };
            groupRow.Hide();
            homeTitle.Hide();
        }

        public override string Art => Th.Pages.TryGetValue("music", out var a) ? a : null;

        public override IFocusItem DefaultFocus() =>
            (IFocusItem)deviceRows.Concat(speakerRows).FirstOrDefault(r => r.Visibility && r.Checked)
            ?? deviceRows.Concat(speakerRows).FirstOrDefault(r => r.Visibility) ?? (IFocusItem)backItem;

        /// <summary>Built ahead: the rows a list usually needs, one a step; false when they are there.</summary>
        public override bool GrowAhead()
        {
            if (deviceRows.Count < DevicesAhead) { deviceRows.Add(DeviceRow()); return true; }
            if (speakerRows.Count < SpeakersAhead) { speakerRows.Add(SpeakerRow()); return true; }
            return false;
        }

        OutputRow NewRow()
        {
            var r = body.Item(new OutputRow(Th), M, Px(Top), Px(RowW), Px(RowH));
            r.Hide();
            return r;
        }

        OutputRow DeviceRow()
        {
            var r = NewRow();
            r.Ok = () => { if (r.Payload is MusicDevice d) Transfer(d); };
            return r;
        }

        OutputRow SpeakerRow()
        {
            var r = NewRow();
            r.Ok = () => { if (r.Payload is Speaker s) PlayThere(s); };
            r.Keys = k => (k == "Left" || k == "Right") && Volume(r, k == "Right");
            return r;
        }

        /// <summary>
        /// The service's devices and the home's speakers, asked now; the lists show when both answered (at most
        /// <see cref="AnswerMs"/>), so no row moves under the focus when the second one comes.
        /// </summary>
        public void Bind()
        {
            now = MusicRepo.Now;
            src = now?.Service ?? MusicRepo.Sources().FirstOrDefault();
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
            timeout = MainTimer.After(AnswerMs, () => Ui.Safe("music output", () => { if (r == req && HasBody() && answered < 2) { answered = 2; Lay(); } }));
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
                // Tizen: „Navi“ is the Navi box's own player (Android: this TV's), never this TV.
                r.Title = d.Name == NaviDevice ? T("music.output_navi_box") : d.Name;
                bool active = d.Active || d.Id == n?.DeviceId;
                r.Checked = active;
                r.Chip = active && n?.Playing == true ? T("music.state.playing") : T("music.state.ready");
                r.ChipLit = active && n?.Playing == true;
                body.Move(r, M, y);
                r.Show();
                y += Px(RowH + RowGap);
            }
            note.Set(shown.Count == 0 && src != null ? T("music.no_devices") : "");
            if (shown.Count == 0) y += Px(RowH);
            var home = HomeRepo.Status();
            if (speakers.Count == 0) homeTitle.Hide(); else homeTitle.Show();
            y += Px(SectionGap);
            homeTitle.Set(T("music.output.home") + (home?.Name != null ? "  ·  " + T("music.output.via", home.Name) : ""));
            homeTitle.Place(M, y, Px(RowW));
            y += Px(TitleToRow);
            while (speakerRows.Count < speakers.Count) speakerRows.Add(SpeakerRow());
            for (int i = 0; i < speakerRows.Count; i++)
            {
                var r = speakerRows[i];
                var s = i < speakers.Count ? speakers[i] : null;
                if (s == null) { r.Hide(); continue; }
                r.Payload = s;
                r.Title = s.Name;
                // A group: its first member that plays stands for it, its volume is the quietest member's.
                var st = SpeakerVolume.State(s, states);
                var md = st?.Media;
                r.Faded = st != null && !st.Available;
                r.Chip = st != null && !st.Available ? T("music.state.away")
                    : md?.Playing == true && !string.IsNullOrEmpty(md.Title) ? T("music.state.playing_title", md.Title)
                    : md?.Playing == true ? T("music.state.playing") : T("music.state.ready");
                r.ChipLit = md?.Playing == true;
                r.Volume = SpeakerVolume.Of(SpeakerVolume.Members(s, states), states) ?? -1;
                body.Move(r, M, y);
                r.Show();
                y += Px(RowH + RowGap);
            }
            bool canGroup = speakers.Count(s => !s.Group) >= 2;
            if (canGroup) { body.Move(groupRow, M, y); groupRow.Show(); y += Px(RowH + RowGap); }
            else groupRow.Hide();
            if (IsShown && Unchosen()) RequestFocus(DefaultFocus());
        }

        /// <summary>A lower row in view: the list scrolls so the focused row ends above the content's bottom.</summary>
        public override void FocusMoved(IFocusItem item)
        {
            if (!(item is OutputRow v) || v.GetParent() != body) return;
            float top = v.PositionY + v.Pad, end = top + Px(RowH);
            int y;
            if (end - scrollY > Px(Basics.ContentBottom)) y = (int)(end - Px(Basics.ContentBottom));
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
            // What Navi sent to a speaker comes back here: the speaker stops.
            var sent = HomeRepo.SentTo;
            if (sent != null && states.TryGetValue(sent, out var st) && st?.Media?.Playing == true) HomeRepo.SpeakerControl(sent, MusicControl.Pause, Act.Toast);
            HomeRepo.SentTo = null;
            refresh?.Dispose();
            refresh = MainTimer.After(1500, () => Ui.Safe("music output", () =>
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
                // The service's own playback pauses (the music goes on there).
                if (n?.Np.Playing == true) MusicRepo.Control(n.Service, MusicControl.Pause);
                Act.Toast(T("music.output.sent", s.Name));
            });
        }

        /// <summary>One step [up] or down (a group: every member to the new value).</summary>
        bool Volume(OutputRow r, bool up)
        {
            if (!(r.Payload is Speaker s)) return true;
            if (HomeRepo.StepVolume(SpeakerVolume.Members(s, states), up, Act.Toast) is int v) r.Volume = v;
            return true;
        }
    }

    /// <summary>
    /// Lautsprecher gruppieren (owner 2026-11-29; Android's MusicGroupPage): the speaker that leads (the one Navi sent music
    /// to, else the one that plays, else the first) with the group's volume (its quietest member's; Left/Right set every
    /// member, <see cref="SpeakerVolume"/>) and the others; OK on another one lets it play with the leader or alone again.
    /// </summary>
    sealed class MusicGroupPage : StackPage
    {
        const int RowsAhead = 4;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly List<OutputRow> rows = new List<OutputRow>();
        IReadOnlyList<Speaker> speakers = new Speaker[0];
        readonly Dictionary<string, EntityState> states = new Dictionary<string, EntityState>();
        IDisposable watch;
        Speaker leader;
        int req;

        public MusicGroupPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading(T("music.group.title"), "");
        }

        public override string Art => Th.Pages.TryGetValue("music", out var a) ? a : null;

        public override IFocusItem DefaultFocus() =>
            (IFocusItem)rows.FirstOrDefault(r => r.Visibility && r.Payload != leader) ?? backItem;

        public override bool GrowAhead()
        {
            if (rows.Count >= RowsAhead) return false;
            rows.Add(NewRow());
            return true;
        }

        OutputRow NewRow()
        {
            var r = Item(new OutputRow(Th), M, Px(300f), Px(1000f), Px(72f));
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

        void Lay()
        {
            // The leader stays while the page shows (its rows do not move under the focus when a speaker joins).
            var l = leader != null && speakers.Contains(leader) ? leader : PickLeader();
            leader = l;
            head.subtitle.Set(l == null ? T("music.output_path") : T("music.group.sub", l.Name));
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
                r.ChipLit = s == l;
                r.Checked = s != l && with.Contains(s.Id);
                r.Volume = s == l ? SpeakerVolume.Of(Together(), states) ?? -1 : -1;
                Move(r, M, Px(300f + i * 84f));
                r.Show();
            }
        }

        /// <summary>
        /// The speaker Navi sent music to (a group's first member), else the leader of the group of one that plays (Sonos
        /// names it first), else the one that plays, else the first.
        /// </summary>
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

        /// <summary>The leader and who plays with it now.</summary>
        IReadOnlyList<string> Together()
        {
            if (leader == null) return new string[0];
            var with = states.TryGetValue(leader.Id, out var st) && st?.Media != null ? st.Media.Grouped : (IReadOnlyList<string>)new string[0];
            return new[] { leader.Id }.Concat(with).Distinct().ToList();
        }

        void Toggle(OutputRow r, Speaker s)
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

    /// <summary>
    /// A row of the Audioausgabe (draft C; Android's OutputRow): the name, at the right the state as a chip („spielt“ light,
    /// „bereit“ calm), the volume („🔈 35 %“, focused „🔈 ‹ 35 % ›“: Left/Right change it), a ✓ (<see cref="Checked"/>: where
    /// it plays, a grouped speaker) or › (<see cref="Link"/>); <see cref="Faded"/> a speaker that does not answer. Tizen: the
    /// volume's two texts are two labels swapped by visibility (a focus step lays out no text).
    /// </summary>
    sealed class OutputRow : FocusItem
    {
        readonly ImageView fill, chipFill, speaker, tick, chevron;
        readonly BaselineText title, chip, value, valueFocused;
        readonly float chipSize;
        string titleText = "", chipText = "";
        int volume = -1;
        bool chipLit, isChecked, link, faded;

        public OutputRow(Theme th) : base(th)
        {
            Radius = th.RowRadius;
            FairyX = 0.985f; FairyY = 0.06f; FairyScale = 0.4f;
            chipSize = th.Px(20f);
            fill = AddOver(Basics.NinePatch(Basics.Fill(th.RowRadius)));
            Basics.Tint(fill, th.RowFill);
            chipFill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(17f))));
            chipFill.Hide();
            speaker = AddOver(LineIcons.Picture("speaker", (int)th.Px(22f), th.Ink));
            speaker.Hide();
            tick = AddOver(LineIcons.Picture("check", LineIcons.Bar, th.Ink));
            tick.Hide();
            chevron = AddOver(LineIcons.Picture("chevron", LineIcons.Sheet, th.Ink));
            chevron.Hide();
            title = AddOver(new BaselineText(th.BodyLarge, th.Ink, 600));
            chip = AddOver(new BaselineText(chipSize, th.Ink, 600));
            value = AddOver(new BaselineText(th.Body, th.Ink, 600, HorizontalAlignment.End));
            valueFocused = AddOver(new BaselineText(th.Body, th.Ink, 600, HorizontalAlignment.End));
            valueFocused.Hide();
        }

        public string Title
        {
            get => titleText;
            set { value = value ?? ""; if (value == titleText) return; titleText = value; Name = value; Arrange(); }
        }

        public string Chip
        {
            get => chipText;
            set { value = value ?? ""; if (value == chipText) return; chipText = value; chip.Set(value); Arrange(); }
        }

        public bool ChipLit
        {
            get => chipLit;
            set { if (value == chipLit) return; chipLit = value; Arrange(); }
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
            get => link;
            set { if (value == link) return; link = value; Arrange(); }
        }

        public bool Faded
        {
            get => faded;
            set { if (value == faded) return; faded = value; title.Color = value ? (Th.Ink & 0xFFFFFFu) | 0x80000000u : Th.Ink; }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        protected override void OnFocus(bool on)
        {
            Basics.Tint(fill, on ? Th.FocusFill : Th.RowFill);
            Arrange();
        }

        /// <summary>From the right: ✓ or ›, the volume with its 🔈, the chip, then the name in what is left.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, end = BoxX + BoxW - Th.Px(28f);
            if (isChecked) { LineIcons.Centre(tick, LineIcons.Bar, end - Th.Px(13f), cy); tick.Show(); end -= Th.Px(26f + 24f); } else tick.Hide();
            if (!isChecked && link) { LineIcons.Centre(chevron, LineIcons.Sheet, end - Th.Px(11f), cy); chevron.Show(); end -= Th.Px(22f + 24f); } else chevron.Hide();
            if (volume >= 0)
            {
                float base_ = cy + Th.Body * 0.36f;
                var shown = Focused ? valueFocused : value;
                var hidden = Focused ? value : valueFocused;
                float w = Basics.Measure(shown.Shown, Th.Body, 600);
                shown.Place(end, base_, w + Th.Px(4f));
                shown.Show();
                hidden.Hide();
                end -= w + Th.Px(10f);
                LineIcons.Centre(speaker, (int)Th.Px(22f), end - Th.Px(11f), cy);
                speaker.Show();
                end -= Th.Px(22f + 24f);
            }
            else { value.Hide(); valueFocused.Hide(); speaker.Hide(); }
            if (chipText.Length > 0)
            {
                float h = Th.Px(34f), w = Basics.Measure(chipText, chipSize, 600) + Th.Px(28f);
                Basics.Frame(chipFill, end - w, cy - h / 2, w, h);
                Basics.Tint(chipFill, chipLit ? Th.Primary : Th.Calm);
                chipFill.Show();
                chip.Place(end - w + Th.Px(14f), cy + chipSize * 0.36f, w);
                chip.Show();
                end -= w + Th.Px(20f);
            }
            else { chipFill.Hide(); chip.Hide(); }
            float x = BoxX + Th.Px(28f);
            title.Set(Basics.Fit(titleText, Th.BodyLarge, 600, Math.Max(1f, end - x)));
            title.Place(x, cy + Th.BodyLarge * 0.36f, Math.Max(1f, end - x));
        }
    }
}
