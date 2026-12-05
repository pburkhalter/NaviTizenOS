using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// The music player (Android's MusicPlayer.kt MusicPlayerPage; design 08, 38 paused, 44 with the queue, 53 a live
    /// station; owner 2026-11-29, vol-a-player-gruppe): full screen on the dark gradient with the cover's art; the cover,
    /// title, artist, the room line; ⏮ ⏯ ⏭ and the volume (variant A: a round 🔈 that grows into „🔈 ↑ 35 % ↓“ when focused,
    /// Up/Down in steps of 5) (a station: "Radio beenden"), the progress with the times (Left/Right on it seek when the
    /// service can), "Als Nächstes" beside it (Right from the room line). It follows the active output
    /// (<see cref="ActiveOutputs"/>): the service's playback, or a speaker of the home that plays (its pushed state; the
    /// controls and the volume go through the home; the room line „Lautsprecher Wohnung · 3 Lautsprecher“). The room line
    /// opens the Audioausgabe. What the service plays is asked every 5 s while it shows; the progress runs on in between
    /// (only its bar and time change, once a second).
    ///
    /// The backdrop is the cover's colour field on the dark gradient (`dark/cover:`, <see cref="ThemeArt.Cover"/>; baked on a
    /// worker by <see cref="PictureFields"/>).
    /// </summary>
    sealed class MusicPlayerPage : StackPage
    {
        /// <summary>How long the progress follows its own last seek before the service's answers count again.</summary>
        const long SeekHoldMs = 3000;
        /// <summary>After the output pill: it opens a choice.</summary>
        const string OutputMark = "  ›";

        readonly MediaCard cover;
        readonly BaselineText title, artist;
        /// <summary>The room line (the device and „Zufallswiedergabe an“) is a pill: OK opens the Audioausgabe. Its text sits on the title's axis.</summary>
        readonly ChoicePill output;
        readonly PlayerButton prev, toggle, next;
        readonly VolumeButton volume;
        readonly TextButton stop;
        readonly PlayerSeek seek;
        readonly BaselineText liveText;
        readonly QueuePanel queue;
        readonly FocusItem[] controls;
        MusicNow now;
        MusicItem expected;
        /// <summary>When [expected] was asked to play: answers from before describe what played until then.</summary>
        long expectedAt;
        /// <summary>[expected] has no answer of the service yet (a speaker's state does not replace it meanwhile).</summary>
        bool waiting;
        /// <summary>The output the page shows (<see cref="ActiveOutputs.Pick"/>); the home's speakers and their pushed states for it.</summary>
        ActiveOutput out_;
        IReadOnlyList<Speaker> speakers = new Speaker[0];
        readonly Dictionary<string, EntityState> speakerStates = new Dictionary<string, EntityState>();
        IDisposable speakerWatch;
        /// <summary>A volume set here, shown until the answers carry it.</summary>
        int heldVolume = -1;
        long heldAt;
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
            this.Back(T("music.now_playing"), light: true);
            cover = new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Th.PanelRadius };
            title = Text(Th.Hero, Th.Light, 700, Dx(800f), Px(380f), Right - Dx(800f));
            artist = Text(Th.Section, Th.Light, 400, Dx(800f), Px(430f), Right - Dx(800f));
            output = new ChoicePill(Th, "", 0, size: Th.Body, inset: Px(16f)) { Light = true };
            prev = new PlayerButton(Th, PlayerButton.Previous);
            toggle = new PlayerButton(Th, PlayerButton.Pause);
            next = new PlayerButton(Th, PlayerButton.Next);
            volume = new VolumeButton(Th);
            stop = new TextButton(Th, T("music.stop_radio"), primary: false, inverse: true);
            seek = new PlayerSeek(Th);
            liveText = Text(Th.Caption, Th.Light, 600, Dx(800f), Px(685f), Px(400f), text: "●  " + T("music.live"));
            queue = new QueuePanel(Th);
            controls = new FocusItem[] { prev, toggle, next, seek };

            Item(cover, Dx(200f), Px(260f), Px(500f), Px(500f));
            // The body line at baseline 478, the pill around it (48 px, text 16 px in).
            Item(output, Dx(800f) - Px(16f), Px(478f) - Th.Body * 0.36f - Px(24f), Px(200f), Px(48f));
            output.Ok = () => MusicViews.Output(Host);
            // The design's glyphs "◀◀   ❚❚   ▶▶" at y 605 as three round buttons centred on them.
            float d = Px(76f);
            Item(prev, Dx(830f) - d / 2, Px(592f) - d / 2, d, d);
            Item(toggle, Dx(966f) - d / 2, Px(592f) - d / 2, d, d);
            Item(next, Dx(1096f) - d / 2, Px(592f) - d / 2, d, d);
            // vol-a-player-gruppe: the round 🔈 at 1226, growing to the right into its value when focused.
            Item(volume, Dx(1226f) - d / 2, Px(592f) - d / 2, volume.Full, d);
            volume.OnStep = StepVolume;
            var volumeKeys = volume.Keys;
            volume.Keys = k =>
            {
                if (volumeKeys(k)) return true;
                if (k == "Left") return RequestFocus(next) || RequestFocus(output);
                if (k == "Right") return queue.Open() || RequestFocus(output);
                return false;
            };
            volume.Hide();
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
                if (!(out_ is ActiveOutput.ServiceOutput svc)) return;
                var n = svc.Now;
                long to = Math.Max(0, Math.Min(n.Np.DurationMs, PositionOf(n) + delta));
                seekTo = to;
                seekAt = Idle.Clock();
                seek.SetPosition(to);
                // The fairy follows the knob (Tizen: her target is read again only when told).
                Act.Current?.Moved();
                MusicRepo.Seek(n.Service, to);
            };
            // „Als Nächstes“ from the room line (Right from ⏭ is the volume now); Back closes it too (Dismiss).
            output.Keys = k => k == "Right" && queue.Open();
            queue.Keys = k => k == "Left" && queue.Close(output);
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
        public override bool Dismiss() => queue.Close(output);

        /// <summary>What is about to play (shown at once, until the service answers).</summary>
        public void Expect(MusicItem item)
        {
            expected = item;
            expectedAt = Idle.Clock();
            waiting = item != null;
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
            HomeRepo.Speakers(list =>
            {
                if (!HasBody()) return;
                speakers = list ?? new Speaker[0];
                foreach (var s in speakers) if (HomeRepo.State(s.Id) is EntityState st) speakerStates[s.Id] = st;
                speakerWatch?.Dispose();
                speakerWatch = !showing || speakers.Count == 0 ? null : HomeRepo.Watch(speakers.Select(s => s.Id).ToList(), st =>
                {
                    if (!HasBody()) return;
                    speakerStates[st.Id] = st;
                    Bind(now);
                });
                Bind(now);
            });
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
            speakerWatch?.Dispose();
            speakerWatch = null;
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
            if (!idle)
            {
                if (out_ is ActiveOutput.ServiceOutput svc && svc.Now.Np.Playing && svc.Now.Np.DurationMs > 0) seek.SetPosition(PositionOf(svc.Now));
                else if (out_ is ActiveOutput.HomeOutput h && h.State.Media?.Playing == true) seek.SetPosition(ActiveOutputs.HomePosition(h).positionMs);
            }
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

        void Bind(MusicNow n)
        {
            if (!HasBody()) return;
            if (n != null && expected != null && n.At < expectedAt) return;
            now = n;
            // Something asked to play here and not answered yet: it stays what the page shows.
            if (n != null && n.At >= expectedAt) waiting = false;
            if (waiting) return;
            var o = ActiveOutputs.Pick(n, speakers, speakerStates, HomeRepo.SentTo);
            out_ = o;
            BindVolume();
            if (o is ActiveOutput.HomeOutput home) { BindHome(home); return; }
            var np = n?.Np;
            if (np == null) return;
            title.Set(np.Title);
            artist.Set(np.Artist);
            // The room and, when the service tells, that it shuffles ("Wohnzimmer · Zufallswiedergabe an"), as the output pill.
            Room(string.Join(" · ", new[] { np.Device, np.Shuffle == true ? T("music.shuffle_on") : null }.Where(s => s != null)));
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

        /// <summary>A speaker of the home plays: its track, its progress (no seeking, no queue), its room line „… · 3 Lautsprecher“.</summary>
        void BindHome(ActiveOutput.HomeOutput o)
        {
            var md = o.State.Media;
            if (md == null) return;
            title.Set(md.Title ?? "");
            artist.Set(md.Artist ?? "");
            Room(ActiveOutputs.RoomLine(o, speakers));
            toggle.Kind = md.Playing ? PlayerButton.Pause : PlayerButton.Play;
            Live(false);
            var (pos, dur) = ActiveOutputs.HomePosition(o);
            seek.Duration = dur;
            seek.Seekable = false;
            seek.SetPosition(pos);
            Image(md.Image);
            queue.Close(queue.Focused ? output : null);
            queue.Available = false;
        }

        /// <summary>The room line as the output pill („Wohnzimmer · Zufallswiedergabe an“, „Lautsprecher Wohnung · 3 Lautsprecher“).</summary>
        void Room(string line)
        {
            var shownLine = output.Label.EndsWith(OutputMark, StringComparison.Ordinal) ? output.Label.Substring(0, output.Label.Length - OutputMark.Length) : output.Label;
            if (line != shownLine)
            {
                output.Label = line + OutputMark;
                Resize(output, Basics.Measure(output.Label, Th.Body, 600) + Px(32f));
            }
            bool hasLine = line.Length > 0;
            if (hasLine != output.Visibility) { if (hasLine) output.Show(); else output.Hide(); }
        }

        /// <summary>The output's volume (variant A): shown while it is known; a value set here stays until the answers carry it.</summary>
        void BindVolume()
        {
            var o = out_;
            int? real = o != null ? ActiveOutputs.Volume(o, speakerStates) : null;
            int? v = heldVolume >= 0 && ActiveOutputs.Clock() - heldAt < ActiveOutputs.HoldMs ? heldVolume : real;
            if (v == real) heldVolume = -1;
            if (v == null && volume.Focused) RequestFocus(toggle);
            if (v == null) { if (volume.Visibility) volume.Hide(); return; }
            if (!volume.Visibility) volume.Show();
            volume.Value = v.Value;
        }

        void StepVolume(bool up)
        {
            var o = out_;
            if (o == null) return;
            if (ActiveOutputs.Step(o, volume.Value, up, Act.Toast) is int v)
            {
                heldVolume = v;
                heldAt = ActiveOutputs.Clock();
                volume.Value = v;
            }
        }

        void LoadQueue(MusicNow n) =>
            MusicRepo.Queue(n.Service, q => { if (HasBody()) queue.Items = (q ?? MusicPages.None).Take(8).Select(e => e.Item.Title).ToList(); });

        void Live(bool on)
        {
            // Only a focused control that is about to disappear hands the focus on (a station has only "Radio beenden"),
            // before it goes: every other answer leaves the focus where the person put it.
            bool losing = on ? controls.Any(c => c.Focused) || volume.Focused : stop.Focused;
            if (on) { if (!stop.Visibility) stop.Show(); }
            else foreach (var v in controls) if (!v.Visibility) v.Show();
            if (losing) RequestFocus(on ? (IFocusItem)stop : toggle);
            if (on) { foreach (var v in controls) if (v.Visibility) v.Hide(); }
            else if (stop.Visibility) stop.Hide();
            if (on != liveText.Visibility) { if (on) liveText.Show(); else liveText.Hide(); }
        }

        void Image(string url)
        {
            var a = url == null ? null : ThemeArt.Cover + url;
            if (a != coverArt) { coverArt = a; Host.ArtChanged(this); }
            // The same cover again (every answer): nothing to load, unless its picture was dropped meanwhile.
            if (cover.Payload as string == url && (url == null || cover.Image != null || cover.Request != null)) return;
            cover.Payload = url;
            int s = (int)Px(500f);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
        }

        void Control(MusicControl action)
        {
            var o = out_;
            if (o == null) return;
            // Shown at once; the real state follows a moment later.
            if (action == MusicControl.Toggle) toggle.Kind = toggle.Kind == PlayerButton.Pause ? PlayerButton.Play : PlayerButton.Pause;
            if (o is ActiveOutput.ServiceOutput svc) MusicRepo.Control(svc.Now.Service, action);
            else if (o is ActiveOutput.HomeOutput h) HomeRepo.SpeakerControl(h.Speaker.Id, action, Act.Toast);
        }
    }
}
