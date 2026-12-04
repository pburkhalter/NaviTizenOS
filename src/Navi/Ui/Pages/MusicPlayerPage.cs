using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Settings;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// The music player (Android's Music.kt MusicPlayerPage; design 08, 38 paused, 44 with the queue, 53 a live
    /// station): full screen on the dark gradient with the cover's art; the cover, title, artist, room; ⏮ ⏯ ⏭ (a station:
    /// "Radio beenden"), the progress with the times (Left/Right on it seek when the service can), "Als Nächstes" beside it
    /// (Right from ⏭). What plays is asked every 5 s while it shows; the progress runs on in between (only its bar and
    /// time change, once a second).
    ///
    /// Tizen (spike S1): Navi is no Spotify Connect device here; the controls act on the account's active device, and the
    /// Audioausgabe lists the account's devices (the box's „Navi“ among them) and moves the playback there.
    /// </summary>
    sealed class MusicPlayerPage : StackPage
    {
        /// <summary>How long the progress follows its own last seek before the service's answers count again.</summary>
        const long SeekHoldMs = 3000;
        /// <summary>After the output pill: it opens a choice.</summary>
        const string OutputMark = "  ›";

        readonly MediaCard cover;
        readonly BaselineText title, artist;
        /// <summary>
        /// The room line (the device and „Zufallswiedergabe an“) is a pill: OK opens the Audioausgabe (design 50: the
        /// account's devices, ✓ on the one that plays). Its text sits on the title's axis.
        /// </summary>
        readonly ChoicePill output;
        readonly PlayerButton prev, toggle, next;
        readonly TextButton stop;
        readonly PlayerSeek seek;
        readonly BaselineText liveText;
        readonly QueuePanel queue;
        readonly FocusItem[] controls;
        MusicNow now;
        MusicItem expected;
        /// <summary>When [expected] was asked to play: answers from before describe what played until then.</summary>
        long expectedAt;
        string coverArt;
        bool showing;
        /// <summary>
        /// Where the last seek went and when: the progress runs on from there for <see cref="SeekHoldMs"/> (answers in
        /// between may still describe the old position), and further seeks add to it (3 × Right = +90 s, not +30).
        /// </summary>
        long seekTo, seekAt;
        string trackUri;
        /// <summary>The progress's clock (Android's tick runnable): once a second, every 5 s when idle; only while it shows.</summary>
        Timer tick;

        public MusicPlayerPage(IStackHost host) : base(host)
        {
            Back(T("music.now_playing"), light: true);
            cover = new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.PanelRadius };
            title = Text(Th.Hero, Th.Light, 700, Dx(800f), Px(380f), Right - Dx(800f));
            artist = Text(Th.Section, Th.Light, 400, Dx(800f), Px(430f), Right - Dx(800f));
            output = new ChoicePill(Th, "", 0, size: Th.Body, inset: Px(16f)) { Light = true };
            prev = new PlayerButton(Th, PlayerButton.Previous);
            toggle = new PlayerButton(Th, PlayerButton.Pause);
            next = new PlayerButton(Th, PlayerButton.Next);
            stop = new TextButton(Th, T("music.stop_radio"), primary: false, inverse: true);
            seek = new PlayerSeek(Th);
            liveText = Text(Th.Caption, Th.Light, 600, Dx(800f), Px(685f), Px(400f), text: "●  " + T("music.live"));
            queue = new QueuePanel(Th);
            controls = new FocusItem[] { prev, toggle, next, seek };

            Item(cover, Dx(200f), Px(260f), Px(500f), Px(500f));
            // The body line at baseline 478, the pill around it (48 px, text 16 px in).
            Item(output, Dx(800f) - Px(16f), Px(478f) - Th.Body * 0.36f - Px(24f), Px(200f), Px(48f));
            output.Ok = ChooseOutput;
            // The design's glyphs "◀◀   ❚❚   ▶▶" at y 605 as three round buttons centred on them.
            float d = Px(76f);
            Item(prev, Dx(830f) - d / 2, Px(592f) - d / 2, d, d);
            Item(toggle, Dx(966f) - d / 2, Px(592f) - d / 2, d, d);
            Item(next, Dx(1096f) - d / 2, Px(592f) - d / 2, d, d);
            Item(stop, Dx(800f), Px(560f), stop.WidthFor(), Th.ButtonHeight);
            stop.OnDark = true;
            Item(seek, Dx(800f), Px(664f), Px(750f), Px(80f));
            Item(queue, Right - Px(208f), Px(260f), Px(208f), Px(500f));
            prev.Ok = () => Control(MusicControl.Previous);
            toggle.Ok = () => Control(MusicControl.Toggle);
            next.Ok = () => Control(MusicControl.Next);
            stop.Ok = () => { Control(MusicControl.Pause); Act.GoBack(); };
            seek.OnSeek = delta =>
            {
                var n = now;
                if (n == null) return;
                long to = Math.Max(0, Math.Min(n.Np.DurationMs, PositionOf(n) + delta));
                seekTo = to;
                seekAt = Idle.Clock();
                seek.SetPosition(to);
                // The fairy follows the knob (Tizen: her target is read again only when told).
                Act.Current?.Moved();
                MusicRepo.Seek(n.Service, to);
            };
            next.Keys = k => k == "Right" && queue.Open();
            // Back closes it too (Dismiss).
            queue.Keys = k => k == "Left" && queue.Close(next);
            queue.Hide();
            liveText.Hide();
            stop.Hide();
        }

        /// <summary>A design x (render.py places the player for the 112 px margin) moved with the design's margin.</summary>
        float Dx(float v) => Px(v) + M - Px(112f);

        public override bool Fullscreen => true;

        public override string Art => ThemeArt.DarkArt + (coverArt ?? "lake");

        public override IFocusItem DefaultFocus() => stop.Visibility ? (IFocusItem)stop : toggle;

        /// <summary>The cover comes back at once (not with the next answer).</summary>
        protected override void ReloadPictures() => Image(cover.Payload as string);

        /// <summary>The queue closes first (Android: Back on the panel).</summary>
        public override bool Dismiss() => queue.Close(next);

        /// <summary>What is about to play (shown at once, until the service answers).</summary>
        public void Expect(MusicItem item)
        {
            expected = item;
            expectedAt = Idle.Clock();
            if (item == null) return;
            title.Set(item.Title);
            artist.Set(item.Subtitle);
            Image(item.LargeImageUrl ?? item.ImageUrl);
            Live(item.Kind == MusicKind.Station);
        }

        public override void OnShown()
        {
            showing = true;
            MusicRepo.Watch(this, Bind);
            if (tick == null)
            {
                tick = new Timer(1000);
                tick.Tick += Ui.Tick("music player", Tick);
            }
            else tick.Stop();
            tick.Interval = 1000;
            Tick();
            tick.Start();
        }

        public override void OnHidden()
        {
            showing = false;
            MusicRepo.Unwatch(this);
            tick?.Stop();
            queue.Close(null);
        }

        /// <summary>
        /// Once a second while it plays: the progress runs on (its bar and left time). Ten minutes without a key it rests
        /// (nothing changes; checked every 5 s, the next key brings it back).
        /// </summary>
        bool Tick()
        {
            if (!showing) return false;
            bool idle = Idle.IsIdle();
            var n = now;
            if (!idle && n != null && n.Np.Playing && n.Np.DurationMs > 0) seek.SetPosition(PositionOf(n));
            uint want = idle ? 5000u : 1000u;
            if (tick.Interval != want) tick.Interval = want;
            return true;
        }

        /// <summary>The position now: from the last seek while it is fresh, else from the service's last answer.</summary>
        long PositionOf(MusicNow n)
        {
            long t = Idle.Clock();
            if (seekAt == 0 || t - seekAt >= SeekHoldMs) return n.PositionMs(t);
            return n.Np.Playing ? Math.Min(seekTo + (t - seekAt), Math.Max(n.Np.DurationMs, seekTo)) : seekTo;
        }

        /// <summary>The Audioausgabe (design 50): the service's devices as a choice; picking one moves the playback there.</summary>
        void ChooseOutput()
        {
            var n = now;
            if (n == null) return;
            MusicRepo.Devices(n.Service, list =>
            {
                if (!IsShown) return;
                if (list == null || list.Count == 0) { Act.Toast(T("music.no_devices")); return; }
                string current = list.FirstOrDefault(x => x.Active)?.Id ?? n.Np.DeviceId ?? "";
                var choice = new SettingItem.Choice(T("music.output"), list.Select(x => (x.Id, DeviceLabel(x))).ToList(),
                    () => current,
                    id =>
                    {
                        current = id;
                        MusicRepo.Transfer(n.Service, id, err => { if (!string.IsNullOrEmpty(err)) Act.Toast(err); });
                    },
                    // Tizen: Android's sentence says that „Navi“ plays on this TV; here it is the Navi box's player.
                    _ => T("music.output_text_tv"));
                var p = Host.Page(() => new ChoicePage(Host));
                p.BindChoice(choice, T("music.output_path"));
                Host.Push(p);
            });
        }

        /// <summary>"Navi · auf der Navi-Box", "TV-Box 1 · Fernseher", "Lautsprecher Büro · Lautsprecher".</summary>
        static string DeviceLabel(MusicDevice d)
        {
            // Tizen: „Navi“ is the Navi box's own player (Android: this TV's), never this TV (S1).
            if (d.Name == "Navi") return T("music.output_navi_box");
            string kind;
            switch (d.Type.ToLowerInvariant())
            {
                case "tv": kind = T("music.device_tv"); break;
                case "speaker": case "avr": case "stb": kind = T("music.device_speaker"); break;
                case "smartphone": case "tablet": kind = T("music.device_phone"); break;
                case "computer": kind = T("music.device_computer"); break;
                default: kind = ""; break;
            }
            return kind.Length == 0 ? d.Name : d.Name + " · " + kind;
        }

        void Bind(MusicNow n)
        {
            if (n != null && expected != null && n.At < expectedAt) return;
            now = n;
            var np = n?.Np;
            if (np == null) return;
            title.Set(np.Title);
            artist.Set(np.Artist);
            // The room and, when the service tells, that it shuffles ("Wohnzimmer · Zufallswiedergabe an"), as the output pill.
            var line = string.Join(" · ", new[] { np.Device, np.Shuffle == true ? T("music.shuffle_on") : null }.Where(s => s != null));
            var shownLine = output.Label.EndsWith(OutputMark, StringComparison.Ordinal) ? output.Label.Substring(0, output.Label.Length - OutputMark.Length) : output.Label;
            if (line != shownLine)
            {
                output.Label = line + OutputMark;
                Resize(output, Basics.Measure(output.Label, Th.Body, 600) + Px(32f));
            }
            bool hasLine = line.Length > 0;
            if (hasLine != output.Visibility) { if (hasLine) output.Show(); else output.Hide(); }
            toggle.Kind = np.Playing ? PlayerButton.Pause : PlayerButton.Play;
            bool isLive = np.DurationMs <= 0 && MusicRepo.Live(expected);
            Live(isLive);
            seek.Duration = np.DurationMs;
            seek.Seekable = n.Service.Features.Contains(MusicFeature.Seek);
            // Another track: an earlier seek no longer applies.
            if (np.TrackUri != trackUri) { trackUri = np.TrackUri; seekAt = 0; }
            seek.SetPosition(PositionOf(n));
            Image(np.LargeImageUrl ?? np.ImageUrl);
            bool hasQueue = n.Service.Features.Contains(MusicFeature.Queue);
            if (hasQueue && queue.Visibility) LoadQueue(n);
            queue.Available = hasQueue && !isLive;
            queue.OnOpen = () => LoadQueue(n);
        }

        void LoadQueue(MusicNow n) =>
            MusicRepo.Queue(n.Service, q => { if (HasBody()) queue.Items = (q ?? MusicPages.None).Take(8).Select(e => e.Item.Title).ToList(); });

        void Live(bool on)
        {
            // Only a focused control that is about to disappear hands the focus on (a station has only "Radio beenden"),
            // before it goes: every other answer leaves the focus where the person put it.
            bool losing = on ? controls.Any(c => c.Focused) : stop.Focused;
            if (on) { if (!stop.Visibility) stop.Show(); }
            else foreach (var v in controls) if (!v.Visibility) v.Show();
            if (losing) RequestFocus(on ? (IFocusItem)stop : toggle);
            if (on) { foreach (var v in controls) if (v.Visibility) v.Hide(); }
            else if (stop.Visibility) stop.Hide();
            if (on != liveText.Visibility) { if (on) liveText.Show(); else liveText.Hide(); }
        }

        void Image(string url)
        {
            var a = PageKit.ArtOf(Th, url);
            if (a != coverArt) { coverArt = a; Host.ArtChanged(this); }
            // The same cover again (every answer): nothing to load, unless its picture was dropped meanwhile.
            if (cover.Payload as string == url && (url == null || cover.Image != null || cover.Request != null)) return;
            cover.Payload = url;
            int s = (int)Px(500f);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
        }

        void Control(MusicControl action)
        {
            var n = now;
            if (n == null) return;
            // Shown at once; the real state follows a moment later.
            if (action == MusicControl.Toggle) toggle.Kind = toggle.Kind == PlayerButton.Pause ? PlayerButton.Play : PlayerButton.Pause;
            MusicRepo.Control(n.Service, action);
        }
    }

    /// <summary>
    /// ⏮ ⏯ ⏭ of the player (Android's PlayerButton): light glyphs like the design's (design.py's `design_player_*`, tinted),
    /// a round focus shape: the veil's disc under the glyph with the rim.
    /// </summary>
    sealed class PlayerButton : FocusItem
    {
        public const int Previous = 0, Pause = 1, Play = 2, Next = 3;
        readonly ImageView focusFill, glyph;
        int kind;

        public PlayerButton(Theme th, int kind) : base(th)
        {
            this.kind = kind;
            FairyX = 0.82f;
            FairyY = 0.12f;
            FairyScale = 0.38f;
            focusFill = AddOver(Basics.Placed(new ImageView()));
            focusFill.Hide();
            glyph = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(glyph, th.Light);
            ShowKind();
        }

        public int Kind
        {
            get => kind;
            set { if (value == kind) return; kind = value; ShowKind(); }
        }

        void ShowKind()
        {
            Name = kind == Previous ? T("music.previous") : kind == Next ? T("music.next") : T("music.play_pause");
            var file = kind == Previous ? "previous" : kind == Next ? "next" : kind == Play ? "play" : "pause";
            glyph.ResourceUrl = Basics.Img("design_player_" + file + ".png");
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.SetNinePatch(focusFill, Basics.Fill(Radius));
            Basics.Tint(focusFill, Th.Veil);
            Basics.Frame(focusFill, BoxX, BoxY, BoxW, BoxH);
            // The glyph's square is the button's shape (design.py draws it around the centre).
            Basics.Frame(glyph, BoxX, BoxY, BoxW, BoxH);
        }

        protected override void OnFocus(bool on)
        {
            if (on) focusFill.Show(); else focusFill.Hide();
        }
    }

    /// <summary>
    /// The player's progress (Android's PlayerSeek; render.py: 750 × 8 at y 674, the track `calm`, the elapsed time below
    /// on the left, the length on the right). Focusable when the service can seek: Left/Right jump −10 / +30 s; the focus is
    /// a knob with the rim on the bar's end.
    /// </summary>
    sealed class PlayerSeek : FocusItem, IKeyItem
    {
        public Action<long> OnSeek;
        readonly ImageView track, bar, knob;
        readonly BaselineText left, right;
        long duration, posMs;
        bool seekable;
        string leftText = "", rightText = "";

        public PlayerSeek(Theme th) : base(th)
        {
            CanFocus = false;
            Name = T("music.position");
            // The track and bar under the rim's dark edge (Android draws the knob's rim over them), the knob over it.
            track = AddUnder(Basics.NinePatch(Basics.Bar(8)));
            bar = AddUnder(Basics.NinePatch(Basics.Bar(8)));
            Basics.Tint(track, th.Calm);
            Basics.Tint(bar, th.Light);
            bar.Hide();
            knob = AddOver(Basics.NinePatch(Basics.Fill(13)));
            Basics.Tint(knob, th.Light);
            knob.Hide();
            left = AddOver(new BaselineText(th.Caption, th.Light));
            right = AddOver(new BaselineText(th.Caption, th.Light, 400, HorizontalAlignment.End));
        }

        public long Duration
        {
            get => duration;
            set { if (value == duration) return; duration = value; Place(); }
        }

        public bool Seekable
        {
            get => seekable;
            set { seekable = value; CanFocus = value; }
        }

        /// <summary>Shows [ms] (the bar, the knob and the times change only when they differ).</summary>
        public void SetPosition(long ms)
        {
            var l = TimeText.Duration(ms);
            var r = duration > 0 ? TimeText.Duration(duration) : "";
            if (ms == posMs && l == leftText && r == rightText) return;
            posMs = ms;
            leftText = l;
            rightText = r;
            left.Set(l);
            right.Set(r);
            Place();
        }

        float Fraction => duration > 0 ? Math.Max(0f, Math.Min(1f, posMs / (float)duration)) : 0f;

        /// <summary>render.py: the bar 8 px high at y 674 (10 below the shape's top), the times' baseline at 725.</summary>
        float BarY => BoxY + Th.Px(10f);

        protected override void Sized()
        {
            float h = Th.Px(8f), y = BarY;
            Basics.Frame(track, BoxX, y, BoxW, h);
            left.Place(BoxX, y + Th.Px(51f), BoxW / 2);
            right.Place(BoxX + BoxW, y + Th.Px(51f), BoxW / 2);
            Place();
        }

        void Place()
        {
            if (BoxW <= 0) return;
            float h = Th.Px(8f), y = BarY, bw = BoxW * Fraction;
            if (bw >= 1f)
            {
                Basics.Frame(bar, BoxX, y, Math.Max(h, bw), h);
                if (!bar.Visibility) bar.Show();
            }
            else if (bar.Visibility) bar.Hide();
            var (kx, ky, kw, kh, _) = RimShape;
            knob.Position2D = new Position2D((int)kx, (int)ky);
            knob.Size2D = new Size2D((int)kw, (int)kh);
            RimMoved();
        }

        /// <summary>The focus: a knob of 26 px on the bar's end, the rim around it.</summary>
        protected override (float x, float y, float w, float h, float r) RimShape
        {
            get
            {
                float k = Th.Px(13f), cx = BoxX + BoxW * Fraction, cy = BarY + Th.Px(4f);
                return ((float)Math.Round(cx - k), (float)Math.Round(cy - k), 2 * k, 2 * k, k);
            }
        }

        protected override void OnFocus(bool on)
        {
            if (on) knob.Show(); else knob.Hide();
        }

        /// <summary>Left/Right seek when the service can; the page's own keys for it come first.</summary>
        public bool HandleKey(string k)
        {
            if (Keys != null && Keys(k)) return true;
            long d = k == "Left" ? -10_000L : k == "Right" ? 30_000L : 0L;
            if (d == 0 || !seekable) return false;
            OnSeek?.Invoke(d);
            return true;
        }

        /// <summary>The fairy sits on the knob.</summary>
        public override (float x, float y, float scale) Anchor()
        {
            var (x, y) = Ui.TopLeft(this);
            return (x + BoxX + BoxW * Fraction + Th.Px(10f), y + BoxY, 0.36f);
        }
    }

    /// <summary>
    /// "Als Nächstes" (44; Android's QueuePanel): a dark panel at the right with the next tracks; Right from ⏭ opens it,
    /// Left or Back closes it, and so does leaving it by any key.
    /// </summary>
    sealed class QueuePanel : FocusItem
    {
        /// <summary>The most tracks it lists (the player asks for eight).</summary>
        const int Max = 8;
        public bool Available;
        public System.Action OnOpen;
        readonly ImageView bg;
        readonly BaselineText head;
        readonly BaselineText[] lines = new BaselineText[Max];
        IReadOnlyList<string> items = new string[0];

        public QueuePanel(Theme th) : base(th)
        {
            Radius = th.StatusRadius;
            Name = T("music.up_next");
            FairyX = 0.9f;
            FairyY = 0.02f;
            FairyScale = 0.36f;
            bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(bg, th.PanelDark);
            head = AddOver(new BaselineText(th.Caption, th.Light, 600));
            head.Set(T("music.up_next"));
            for (int i = 0; i < Max; i++) lines[i] = AddOver(new BaselineText(th.Caption, th.Light));
            FocusChanged += (item, has) => { if (!has && Visibility) Hide(); };
        }

        /// <summary>The next tracks' titles ("02 · Wege" …).</summary>
        public IReadOnlyList<string> Items
        {
            get => items;
            set
            {
                if (value.SequenceEqual(items)) return;
                items = value;
                for (int i = 0; i < Max; i++)
                    lines[i].Set(i < value.Count ? (i < 8 ? "0" + (i + 2) : (i + 2).ToString()) + " · " + value[i] : "");
            }
        }

        protected override void Sized()
        {
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float x = BoxX + Th.Px(24f), w = BoxW - Th.Px(48f);
            head.Place(x, BoxY + Th.Px(52f), w);
            for (int i = 0; i < Max; i++)
            {
                float y = BoxY + Th.Px(110f) + i * Th.Px(48f);
                lines[i].Place(x, y, w);
                // Only lines inside the panel (Android stops drawing 20 px above its bottom).
                if (y > BoxY + BoxH - Th.Px(20f)) lines[i].Hide(); else lines[i].Show();
            }
        }

        public bool Open()
        {
            if (!Available) return false;
            Show();
            OnOpen?.Invoke();
            return Basics.RequestFocus(this);
        }

        /// <summary>Closes it and puts the focus on [back] (null: nowhere new); false when it was closed.</summary>
        public bool Close(IFocusItem back)
        {
            if (!Visibility) return false;
            if (back != null) Basics.RequestFocus(back);
            Hide();
            return true;
        }
    }
}
