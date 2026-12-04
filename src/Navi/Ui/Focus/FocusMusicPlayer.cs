using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Pages;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's player (Android's FocusMusicPlayer.kt; docs/designs.md → Fokus → Musik-Player; mockup musik): the cover large
    /// at the left on its own colour field, „Läuft gerade“, the title, the artist · album, ⏮ ⏯ ⏭, the queue and the volume
    /// as round controls (the volume's „↑ 35 % ↓“ beside it while focused: Up/Down), the room line (OK: the Audioausgabe), a
    /// thin progress line with the times, „Als Nächstes“ under it. The header's path ends in the album („Home · Musik ·
    /// Seenland“). It follows the active output like Klar's player (<see cref="MusicPlayerPage"/>): the service's playback
    /// or a speaker of the home that plays; the progress runs on in between (its bar and times, once a second).
    /// </summary>
    sealed class FocusPlayerPage : StackPage
    {
        /// <summary>How long the progress follows its own last seek before the service's answers count again.</summary>
        const long SeekHoldMs = 3000;
        const float TextX = 940f, Cover = 560f;

        readonly MediaCard cover;
        readonly float textX;
        readonly BaselineText nowLabel, title, artist, volumeReadout, liveText, upNext;
        readonly FButton output, stop;
        readonly FRound prev, toggle, next, queueButton, volume;
        readonly PlayerSeek seek;
        readonly FocusQueuePanel queue;
        readonly View[] dimmed;
        string artistName = "", albumName = "", coverArt, trackUri, nextFor;
        bool playing = true, showing, waiting;
        int volumeValue, heldVolume = -1;
        long heldAt, expectedAt, seekTo, seekAt;
        ActiveOutput out_;
        IReadOnlyList<Speaker> speakers = new Speaker[0];
        readonly Dictionary<string, EntityState> speakerStates = new Dictionary<string, EntityState>();
        IDisposable speakerWatch;
        MusicNow now;
        MusicItem expected;
        /// <summary>The progress's clock: once a second, every 5 s when idle; only while it shows.</summary>
        Timer tick;

        public FocusPlayerPage(IStackHost host) : base(host)
        {
            textX = Px(TextX);
            float textW = Right - textX;
            cover = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(14f) }, Px(300f), Px(210f), Px(Cover), Px(Cover));
            nowLabel = Text(Px(22f), Th.Muted, 500, textX, Px(330f), textW);
            title = Text(Px(76f), Th.Ink, 700, textX, Px(400f), textW);
            artist = Text(Px(32f), Th.Ink, 400, textX, Px(458f), textW);
            output = new FButton(Th, "", "volume_up");
            prev = new FRound(Th, "skip_previous", T("music.previous"));
            toggle = new FRound(Th, "pause", T("music.play_pause"));
            next = new FRound(Th, "skip_next", T("music.next"));
            queueButton = new FRound(Th, "list", T("music.up_next"));
            volume = new FRound(Th, "volume_up", T("music.volume"));
            volumeReadout = Text(Px(24f), Th.Ink, 500, textX + Px(452f), Px(599f), Px(200f));
            stop = new FButton(Th, T("focus.music.stop_radio"), centred: true);
            seek = new PlayerSeek(Th, Th.Ink, 5f);
            liveText = Text(Px(22f), Th.On, 600, Px(300f), Px(900f), Px(400f), text: "●  " + T("music.live"));
            upNext = Text(Px(22f), Th.Muted, 400, Px(300f), Px(963f), Px(1400f));
            queue = new FocusQueuePanel(Th);

            Item(output, textX, Px(650f), Px(300f), Px(52f));
            output.Ok = () => MusicViews.Output(Host);
            float y = Px(553f), s = Px(64f), d = Px(76f);
            Item(prev, textX, y + Px(6f), s, s);
            Item(toggle, textX + Px(86f), y, d, d);
            Item(next, textX + Px(184f), y + Px(6f), s, s);
            Item(queueButton, textX + Px(290f), y + Px(6f), s, s);
            Item(volume, textX + Px(372f), y + Px(6f), s, s);
            volume.FocusChanged += (_, on) => { if (on) volumeReadout.Show(); else volumeReadout.Hide(); };
            volume.Keys = k => k == "Up" && StepVolume(true) || k == "Down" && StepVolume(false);
            volume.Hide();
            volumeReadout.Hide();
            Item(stop, textX, y + Px(6f), stop.WantedWidth(s), s);
            Item(seek, Px(300f), Px(860f), Px(1400f), Px(80f));
            Item(queue, Right - Px(520f), Px(140f), Px(520f), Px(800f));
            prev.Ok = () => Control(MusicControl.Previous);
            toggle.Ok = () => Control(MusicControl.Toggle);
            next.Ok = () => Control(MusicControl.Next);
            stop.Ok = () => { Control(MusicControl.Pause); Act.GoBack(); };
            queueButton.Ok = () => queue.Open();
            dimmed = new View[] { cover, nowLabel, title, artist, output, seek, upNext, prev, toggle, next, queueButton, volume, volumeReadout };
            // The queue's panel over the player: the player steps back behind it.
            queue.OnShown = open => { float a = open ? 0.3f : 1f; foreach (var v in dimmed) v.Opacity = a; };
            queue.Keys = k => k == "Left" && queue.Close(queueButton);
            seek.OnSeek = delta =>
            {
                if (!(out_ is ActiveOutput.ServiceOutput svc)) return;
                var n = svc.Now;
                long to = Math.Max(0, Math.Min(n.Np.DurationMs, PositionOf(n) + delta));
                seekTo = to;
                seekAt = Idle.Clock();
                seek.SetPosition(to);
                Act.Current?.Moved();
                MusicRepo.Seek(n.Service, to);
            };
            queue.Hide();
            liveText.Hide();
            stop.Hide();
            output.Hide();
        }

        public override string Art => coverArt;
        public override string Crumb => albumName.Length > 0 ? albumName : string.IsNullOrWhiteSpace(title.Shown) ? null : title.Shown;

        public override IFocusItem DefaultFocus() => stop.Visibility ? (IFocusItem)stop : toggle;

        public override IFocusItem HeaderDown() => DefaultFocus();

        /// <summary>The queue closes first.</summary>
        public override bool Dismiss() => queue.Close(queueButton);

        protected override void ReloadPictures() => Image(cover.Payload as string, force: true);

        /// <summary>What is about to play (shown at once, until the service answers).</summary>
        public void Expect(MusicItem item)
        {
            expected = item;
            expectedAt = Idle.Clock();
            waiting = item != null;
            if (item == null) return;
            title.Set(item.Title);
            artistName = item.Subtitle;
            SetAlbum(item.Kind == MusicKind.Track ? "" : item.Title);
            Image(item.LargeImageUrl ?? item.ImageUrl);
            Field(item.ImageUrl ?? item.LargeImageUrl);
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
                tick.Tick += Ui.Tick("focus player", Tick);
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

        /// <summary>Once a second while it plays the progress runs on; ten minutes without a key it rests (every 5 s).</summary>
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
            if (n != null && n.At >= expectedAt) waiting = false;
            if (waiting) return;
            var o = ActiveOutputs.Pick(n, speakers, speakerStates, HomeRepo.SentTo);
            out_ = o;
            BindVolume();
            if (o is ActiveOutput.HomeOutput home) { BindHome(home); return; }
            var np = n?.Np;
            if (np == null) return;
            title.Set(np.Title);
            artistName = np.Artist ?? "";
            SetAlbum(np.Album ?? "");
            Room(string.Join(" · ", new[] { np.Device, np.Shuffle == true ? T("music.shuffle_on") : null }.Where(s => !string.IsNullOrEmpty(s))));
            PlayingState(np.Playing);
            bool isLive = np.DurationMs <= 0 && MusicRepo.Live(expected);
            Live(isLive);
            seek.Duration = np.DurationMs;
            seek.Seekable = n.Service.Features.Contains(MusicFeature.Seek);
            if (np.TrackUri != trackUri) { trackUri = np.TrackUri; seekAt = 0; }
            seek.SetPosition(PositionOf(n));
            Image(np.LargeImageUrl ?? np.ImageUrl);
            Field(np.ImageUrl ?? np.LargeImageUrl);
            bool canQueue = n.Service.Features.Contains(MusicFeature.Queue) && !isLive;
            queue.Available = canQueue;
            queue.OnOpen = () => LoadQueue(n);
            if (canQueue != queueButton.Visibility) { if (canQueue) queueButton.Show(); else { if (queueButton.Focused) RequestFocus(toggle); queueButton.Hide(); } }
            UpNext(canQueue ? n : null);
        }

        /// <summary>A speaker of the home plays: its track and progress (no seeking, no queue), its room line.</summary>
        void BindHome(ActiveOutput.HomeOutput o)
        {
            var md = o.State.Media;
            if (md == null) return;
            title.Set(md.Title ?? "");
            artistName = md.Artist ?? "";
            SetAlbum("");
            Room(ActiveOutputs.RoomLine(o, speakers));
            PlayingState(md.Playing);
            Live(false);
            var (pos, dur) = ActiveOutputs.HomePosition(o);
            seek.Duration = dur;
            seek.Seekable = false;
            seek.SetPosition(pos);
            Image(md.Image);
            Field(md.Image);
            queue.Close(queueButton.Focused || queue.Focused ? queueButton : null);
            queue.Available = false;
            if (queueButton.Focused) RequestFocus(toggle);
            queueButton.Hide();
            UpNext(null);
        }

        /// <summary>The album names the page in the path; a new one updates the header.</summary>
        void SetAlbum(string name)
        {
            artist.Set(string.Join(" · ", new[] { artistName, name }.Where(s => !string.IsNullOrWhiteSpace(s) && s != title.Shown).Distinct()));
            if (name != albumName) { albumName = name; Host.ArtChanged(this); }
        }

        void PlayingState(bool p)
        {
            nowLabel.Set(T(p ? "focus.music.now_playing" : "focus.music.last_played"));
            if (p == playing) return;
            playing = p;
            toggle.Icon = p ? "pause" : "play_fill";
        }

        /// <summary>The room line („Wohnzimmer · Spotify“): the active output; OK opens the Audioausgabe.</summary>
        void Room(string line)
        {
            if (line != output.Label)
            {
                output.Label = line;
                Resize(output, output.WantedWidth(Px(52f)));
            }
            bool has = line.Length > 0;
            if (has == output.Visibility) return;
            if (has) output.Show();
            else { if (output.Focused) RequestFocus(toggle); output.Hide(); }
        }

        void BindVolume()
        {
            var o = out_;
            int? real = o != null ? ActiveOutputs.Volume(o, speakerStates) : null;
            int? v = heldVolume >= 0 && ActiveOutputs.Clock() - heldAt < ActiveOutputs.HoldMs ? heldVolume : real;
            if (v == real) heldVolume = -1;
            if (v == null && volume.Focused) RequestFocus(toggle);
            if (v == null) { if (volume.Visibility) volume.Hide(); return; }
            if (!volume.Visibility) volume.Show();
            ShowVolume(v.Value);
        }

        void ShowVolume(int value)
        {
            volumeValue = value;
            var percent = T("format.percent", value);
            volumeReadout.Set("↑  " + percent + "  ↓");
            volume.Name = T("music.volume") + " " + percent;
        }

        bool StepVolume(bool up)
        {
            var o = out_;
            if (o == null) return true;
            if (ActiveOutputs.Step(o, volumeValue, up, Act.Toast) is int v)
            {
                heldVolume = v;
                heldAt = ActiveOutputs.Clock();
                ShowVolume(v);
            }
            return true;
        }

        void LoadQueue(MusicNow n)
        {
            queue.Now = (n.Np.Title, n.Np.Artist ?? "");
            MusicRepo.Queue(n.Service, q =>
            {
                if (HasBody()) queue.Items = (q ?? MusicPages.None).Take(FocusQueuePanel.Max).Select(e => (e.Item.Title, e.Item.Subtitle)).ToList();
            });
        }

        /// <summary>„Als Nächstes · Nebelbank — Lina Aurel“: asked once per track while the service can tell.</summary>
        void UpNext(MusicNow n)
        {
            if (n == null) { nextFor = null; upNext.Set(""); return; }
            var key = n.Np.TrackUri ?? n.Np.Title;
            if (key == nextFor) return;
            nextFor = key;
            MusicRepo.Queue(n.Service, q =>
            {
                if (!HasBody() || nextFor != key) return;
                var e = q?.FirstOrDefault();
                var line = e == null ? "" : T("focus.music.up_next_line", e.Item.Title, e.Item.Subtitle);
                if (line.EndsWith(" — ", StringComparison.Ordinal)) line = line.Substring(0, line.Length - 3);
                upNext.Set(line);
            });
        }

        void Live(bool on)
        {
            var controls = new FocusItem[] { prev, toggle, next, seek };
            bool losing = on ? controls.Any(c => c.Focused) || queueButton.Focused : stop.Focused;
            if (on) { if (!stop.Visibility) stop.Show(); }
            else foreach (var v in controls) if (!v.Visibility) v.Show();
            if (losing) RequestFocus(on ? (IFocusItem)stop : toggle);
            if (on) { foreach (var v in controls) if (v.Visibility) v.Hide(); queueButton.Hide(); }
            else if (stop.Visibility) stop.Hide();
            if (on != liveText.Visibility) { if (on) liveText.Show(); else liveText.Hide(); }
        }

        void Image(string url, bool force = false)
        {
            if (!force && cover.Payload as string == url && (url == null || cover.Image != null || cover.Request != null)) return;
            cover.Payload = url;
            int s = (int)Px(Cover);
            cover.LoadPicture(url, s, s, f => cover.Image = f);
        }

        /// <summary>The page's colour field: the cover's (<see cref="ThemeArt.Cover"/>).</summary>
        void Field(string url)
        {
            var a = url == null ? null : ThemeArt.Cover + url;
            if (a != coverArt) { coverArt = a; Host.ArtChanged(this); }
        }

        void Control(MusicControl action)
        {
            var o = out_;
            if (o == null) return;
            if (action == MusicControl.Toggle) PlayingState(!playing);
            if (o is ActiveOutput.ServiceOutput svc) MusicRepo.Control(svc.Now.Service, action);
            else if (o is ActiveOutput.HomeOutput h) HomeRepo.SpeakerControl(h.Speaker.Id, action, Act.Toast);
        }
    }

    /// <summary>
    /// Fokus's queue (Android's FocusQueuePanel; mockup musik_warteschlange): a panel at the right over the player, „Als
    /// Nächstes“, what plays now in the accent, then the next tracks with their artist. One focusable item: it opens from
    /// the queue's button and closes by any key that leaves it. Its labels are made once (built ahead with the player);
    /// texts are cut to the panel's width when they change.
    /// </summary>
    sealed class FocusQueuePanel : FocusItem
    {
        public const int Max = 8;
        const float PadX = 30f, RowPitch = 66f;
        public bool Available;
        public Action OnOpen;
        /// <summary>It shows or hides (the player dims behind it).</summary>
        public Action<bool> OnShown;
        readonly ImageView bg;
        readonly View line;
        readonly BaselineText head, nowTitle, nowSub;
        readonly BaselineText[] nums = new BaselineText[Max], titles = new BaselineText[Max], subs = new BaselineText[Max];
        IReadOnlyList<(string title, string sub)> items = new (string, string)[0];
        (string title, string sub)? now;
        float bgRadius = -1f;

        public FocusQueuePanel(Theme th) : base(th, bare: true)
        {
            Name = T("music.up_next");
            FairyX = 0.9f; FairyY = 0.02f; FairyScale = 0.36f;
            bg = AddOver(Basics.Placed(new ImageView()));
            line = AddOver(Basics.Box(1, 1));
            line.BackgroundColor = Colors.C(th.Divider);
            head = AddOver(new BaselineText(th.Px(26f), th.Ink, 700));
            head.Set(T("music.up_next"));
            nowTitle = AddOver(new BaselineText(th.Px(24f), th.On, 600));
            nowSub = AddOver(new BaselineText(th.Px(19f), th.Muted));
            for (int i = 0; i < Max; i++)
            {
                nums[i] = AddOver(new BaselineText(th.Px(19f), th.Muted, 400, HorizontalAlignment.End));
                nums[i].Set((i + 1).ToString());
                titles[i] = AddOver(new BaselineText(th.Px(23f), th.Ink, 500));
                subs[i] = AddOver(new BaselineText(th.Px(19f), th.Muted));
            }
        }

        /// <summary>The next tracks: title and artist.</summary>
        public IReadOnlyList<(string title, string sub)> Items
        {
            set { items = value ?? new (string, string)[0]; Arrange(); }
        }

        /// <summary>What plays now: title and artist.</summary>
        public (string title, string sub)? Now
        {
            set { now = value; Arrange(); }
        }

        protected override void Sized()
        {
            Radius = Th.Px(18f);
            if (Radius != bgRadius) { bgRadius = Radius; Basics.SetNinePatch(bg, Basics.Fill(Radius)); }
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            Basics.Tint(bg, (Th.SheetTop & 0xFFFFFFu) | 0xF5000000u);

            Arrange();
        }

        /// <summary>The texts cut to the panel's width and laid out top to bottom (on change and size only).</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float x = BoxX + Th.Px(PadX), w = BoxW - Th.Px(PadX * 2 + 40f);
            head.Place(x, BoxY + Th.Px(58f), w);
            float y = BoxY + Th.Px(110f);
            if (now.HasValue)
            {
                var n = now.Value;
                nowTitle.Set(Basics.Fit(n.title, Th.Px(24f), 600, w));
                nowSub.Set(Basics.Fit(n.sub, Th.Px(19f), 400, w));
                nowTitle.Place(x, y, w);
                nowSub.Place(x, y + Th.Px(28f), w);
                nowTitle.Show();
                nowSub.Show();
                y += Th.Px(56f);
                Basics.Frame(line, x, y, BoxX + BoxW - Th.Px(PadX) - x, Th.Px(1.5f));
                line.Show();
                y += Th.Px(46f);
            }
            else { nowTitle.Hide(); nowSub.Hide(); line.Hide(); }
            for (int i = 0; i < Max; i++)
            {
                bool on = i < items.Count && y + Th.Px(28f) <= BoxY + BoxH - Th.Px(16f);
                if (!on) { nums[i].Hide(); titles[i].Hide(); subs[i].Hide(); continue; }
                var (a, b) = items[i];
                nums[i].Place(x + Th.Px(22f), y, Th.Px(30f));
                titles[i].Set(Basics.Fit(a, Th.Px(23f), 500, w - Th.Px(40f)));
                titles[i].Place(x + Th.Px(40f), y, w - Th.Px(40f));
                subs[i].Set(Basics.Fit(b ?? "", Th.Px(19f), 400, w - Th.Px(40f)));
                subs[i].Place(x + Th.Px(40f), y + Th.Px(26f), w - Th.Px(40f));
                nums[i].Show(); titles[i].Show(); subs[i].Show();
                y += Th.Px(RowPitch);
            }
        }

        public bool Open()
        {
            if (!Available) return false;
            Show();
            OnShown?.Invoke(true);
            OnOpen?.Invoke();
            return Basics.RequestFocus(this);
        }

        /// <summary>Leaving it by any key closes it too.</summary>
        protected override void OnFocus(bool on)
        {
            if (!on && Visibility) { Hide(); OnShown?.Invoke(false); }
        }

        public bool Close(IFocusItem back)
        {
            if (!Visibility) return false;
            Hide();
            OnShown?.Invoke(false);
            if (back != null) Basics.RequestFocus(back);
            return true;
        }
    }
}
