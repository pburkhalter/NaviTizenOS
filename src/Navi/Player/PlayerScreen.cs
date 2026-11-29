using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Player;
using Navi.Core.Api;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Playback
{
    /// <summary>
    /// Navi's own video player (docs/design.md → player; Android's player/Player.kt and PlayerActivity.kt): the TV's
    /// platform player (<see cref="TizenEngine"/>, hardware decoders) on the video plane, which the window shows through its
    /// transparent background while the app's own layers rest; the player's views (<see cref="PlayerOverlay"/>) lie in a
    /// layer of their own above them and draw only while they show.
    ///
    /// Keys (docs/design.md → player → menu): with the chrome away, OK = pause/play (or the action with the rim: "Intro
    /// überspringen", the next episode), Left/Right = −10/+30 s (presses add up, one seek after a short pause; held =
    /// faster), Up/Down = the chrome with the control bar. With the chrome: three rows of focus (<see cref="Zone"/>): the
    /// floater (skip, next episode), the progress row (Left/Right seek) and the control bar (Left/Right along it, OK acts
    /// or opens a menu); focus starts on ⏯. Back closes a menu, cancels a pending seek, dismisses the next episode, hides
    /// the chrome and then stops (the position is reported). The remote's media keys act at once.
    ///
    /// The parts: <see cref="PlaybackSession"/> (one per stream: the platform player's states and the reports to the
    /// library), <see cref="SubtitleController"/> (external and in-band subtitles), <see cref="Marks"/> (intro skip, next
    /// episode), <see cref="PlayerMenu"/> (the bar and its panels) and <see cref="PlayerOverlay"/> (the views). This screen
    /// resolves streams, wires them to the overlay and handles the life cycle and the keys. Every new stream of the item
    /// that plays — another track, another quality, a fallback — goes one way (<see cref="Restream"/>): from where it is,
    /// with its tracks, its fallback step and the menu's quality. A stream that does not play as the server sent it is
    /// asked for again as a server stream (<see cref="OnFallback"/>: remux, then transcode) under one continuous
    /// spinner ("Wird umgewandelt …"). A stream resolved without a choice of tracks gets the person's defaults
    /// (<see cref="Tracks.Choose"/>). Tizen: an audio pick is a new stream (the TV went silent switching while playing)
    /// and Geschwindigkeit is left out (<see cref="TizenPlayer"/>). Main thread.
    /// </summary>
    sealed class PlayerScreen : PlaybackSession.IListener, PlayerMenu.IHost, PlayerRemote.IHost, StillWatching.IHost
    {
        // ---- the entry (Android's Player object) ---------------------------------------------------------------------

        /// <summary><see cref="Play"/>'s start: at the saved position, asking "Fortsetzen ab … / Von vorne" (the pages).</summary>
        public const long Ask = -1;
        /// <summary><see cref="Play"/>'s start: at the saved position without asking (the control API: nobody may be there to answer).</summary>
        public const long Resume = -2;

        /// <summary>The player that plays (from its start until playback ends), for the app and the control API. Main thread only.</summary>
        public static PlayerScreen Live { get; private set; }

        /// <summary>The player shows: the app's keys and pointer go to it.</summary>
        public static bool Active => Live != null;

        /// <summary>
        /// The app's layers (pages, chrome, fairy) rest while the player shows ([on] true: hidden, nothing of them runs) and
        /// come back when it ends (App sets it).
        /// </summary>
        public static Action<bool> Rest;

        /// <summary>The resolution <see cref="Play"/> started for the player it opens; taken by that player.</summary>
        static Resolution pending;
        static bool warmed;
        /// <summary>The TV's facts for <see cref="DeviceCaps"/> (read once, <see cref="Warm"/>); a stream is asked for only once they are in.</summary>
        static Task probe;
        /// <summary>The player's own layer above the app's, made once.</summary>
        static Layer layer;

        /// <summary>
        /// Reads this TV's facts for <see cref="DeviceCaps"/> ahead (once per process, on a worker), so the first playback
        /// does not wait for them. Main thread, a few seconds after the start; nothing without a library that streams.
        /// </summary>
        public static void Warm()
        {
            if (warmed || Library()?.CanStream != true) return;
            warmed = true;
            Probe();
            WarmMemory();
        }

        /// <summary>The series' remembered tracks (one per process, Android's Player.warm): read on a worker, never in a playback's first frames.</summary>
        static SeriesMemory memory;
        static Task memoryRead;

        static SeriesMemory Memory => memory ?? (memory = SeriesMemory.ForApp(Tizen.Applications.Application.Current.DirectoryInfo.Data));

        static void WarmMemory()
        {
            var m = Memory;
            if (memoryRead == null) memoryRead = Task.Run(m.Load);
        }

        static Task Probe() => probe ?? (probe = Task.Run(async () =>
        {
            try { DeviceCaps.Use(await DeviceProbe.Read().ConfigureAwait(false)); }
            catch (Exception e) { Diag.Note("player: caps " + e.GetType().Name); }
        }));

        /// <summary>[r] asked of the library once the TV's facts are in (they decide direct play, remux or transcode).</summary>
        static Resolution Start(Resolution r, bool ordered = false)
        {
            var p = Probe();
            if (p.IsCompleted) return r.Start(ordered);
            p.ContinueWith(_ => Ui.Post(() => r.Start(ordered)), TaskScheduler.Default);
            return r;
        }

        /// <summary>
        /// Plays [itemId]; [startMs] <see cref="Ask"/> resumes at the saved position asking "Fortsetzen ab … / Von vorne",
        /// <see cref="Resume"/> without asking, ≥ 0 starts there. [audio]/[subtitle]: the control API's track wishes
        /// (<see cref="PlayerRemote.Extra"/>), the person's defaults where the item has no such track. Main thread. An error
        /// text for the person when nothing can play it here (no library, one that does not stream to Navi), else null.
        /// </summary>
        public static string Play(string itemId, long startMs = Ask, string audio = null, string subtitle = null)
        {
            var lib = Library();
            if (lib == null) { Diag.Note("player: play: no media library"); return T("settings.areas.no_library"); }
            // The Jellyfin app of a Samsung TV takes no item: Navi's player is the only one (Android: the library's app).
            if (!lib.CanStream) return T("player.error.unavailable");
            pending?.Cancel();
            pending = Start(new Resolution(lib, itemId, startMs));
            if (Live != null) Live.NewItem(itemId, startMs, audio, subtitle);
            else new PlayerScreen(lib, itemId, startMs, audio, subtitle);
            return null;
        }

        /// <summary>The library behind the player: the one Ansehen shows (with `ui.demo` and no ready library, the demo one).</summary>
        static IMediaLibrary Library() => MediaRepo.Library();

        /// <summary>The resolution <see cref="Play"/> started for [itemId], if any (once; one for another item stays for its player).</summary>
        static Resolution Take(string itemId)
        {
            var r = pending;
            if (r == null || r.ItemId != itemId) return null;
            pending = null;
            return r;
        }

        /// <summary>
        /// Developer (LocalServer POST /play-test): a public test stream at [url] in the player, as a whole file without a
        /// library behind it (no reports, the platform's own tracks). Main thread.
        /// </summary>
        public static void PlayUrl(string url, long startMs, string title)
        {
            Live?.Stop();
            var lib = new UrlLibrary(url, title);
            pending?.Cancel();
            pending = Start(new Resolution(lib, UrlLibrary.Item, startMs));
            new PlayerScreen(lib, UrlLibrary.Item, startMs, null, null);
        }

        /// <summary>The one stream of <see cref="PlayUrl"/> as a library.</summary>
        sealed class UrlLibrary : MediaLibraryBase
        {
            public const string Item = "test";
            readonly string url, title;

            public UrlLibrary(string url, string title) { this.url = url; this.title = title; }

            public override string Id => "test";
            public override string Name => title;
            public override PluginStatus Status() => new PluginStatus(true, "");
            public override Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5) => Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[0]);
            public override bool CanStream => true;

            public override Task<PlaybackSource> Playback(string itemId, PlaybackDevice device, long startMs = -1, int? audioIndex = null,
                int? subtitleIndex = null, PlaybackFallback fallback = PlaybackFallback.None) =>
                Task.FromResult(new PlaybackSource(Item, url, null, PlayMethod.DirectPlay, Math.Max(0L, startMs), 0, title));
        }

        // ---- the player ------------------------------------------------------------------------------------------------

        enum Mode { First, Switch, Next, Fallback }
        enum State { Loading, Dialog, Playing, Error }
        /// <summary>Where the focus is while the chrome shows: top to bottom the floater, the progress row, the control bar.</summary>
        enum Zone { Floater, Progress, Bar }

        /// <summary>A fallback on its way: the stream it replaces, the step asked for, and what failed (shown should none come).</summary>
        sealed class Fall
        {
            public readonly PlayMethod From;
            public readonly PlaybackFallback To;
            public readonly PlaybackSession.Failure Failure;
            public readonly string Why;
            public Fall(PlayMethod from, PlaybackFallback to, PlaybackSession.Failure failure, string why) { From = from; To = to; Failure = failure; Why = why; }
        }

        /// <summary>
        /// The screen's timers on the main thread, all dropped at once when it ends (Android's removeCallbacksAndMessages):
        /// nothing posted by the session, the subtitles, the marks or the menu runs after that.
        /// </summary>
        sealed class ScreenTimers : ITimers
        {
            readonly PostTimers inner = new PostTimers();
            readonly HashSet<Action> pending = new HashSet<Action>();
            bool closed;

            public void Post(Action a) => inner.Post(() => { if (!closed) a(); });

            public void PostDelayed(Action a, long ms)
            {
                if (closed) return;
                pending.Add(a);
                inner.PostDelayed(a, ms);
            }

            public void Cancel(Action a)
            {
                pending.Remove(a);
                inner.Cancel(a);
            }

            public void Close()
            {
                closed = true;
                foreach (var a in pending) inner.Cancel(a);
                pending.Clear();
            }
        }

        const long TickMs = 500, HideMs = 4000, BackMs = 10_000, ForwardMs = 30_000, ScrubCommitMs = 700;
        const int FadeInMs = 120, FadeOutMs = 200, MaxAccel = 10;
        const float PosterAlpha = 0.72f;
        /// <summary>The loading backdrop at half the screen's size (a placeholder under the spinner, a quarter of the memory).</summary>
        const int PosterScale = 2;

        readonly ScreenTimers timers = new ScreenTimers();
        readonly PlayerOverlay ui;
        readonly IMediaLibrary lib;
        readonly Config cfg;
        readonly SubtitleController subs;
        readonly Marks marks;
        /// <summary>„Schaust du noch?“ (G2).</summary>
        readonly StillWatching still;
        readonly PlayerMenu menu;
        /// <summary>What each series remembers of the tracks picked in its episodes (<see cref="TrackPrefs.PerSeries"/>).</summary>
        readonly Action hideRun, tickRun, commitRun;
        Zone zone = Zone.Bar;
        /// <summary>Where the focus goes when the chrome comes next (null: the floater if one shows, else ⏯).</summary>
        Zone? showZone;
        /// <summary>The decoder's picture size (for "Bild" and Info); 0 until it is known.</summary>
        int videoW, videoH;

        string itemId = "";
        long requestedStart = -1;
        /// <summary>The control API's track wishes for the item's first stream (<see cref="Play"/>); gone once it opened.</summary>
        TrackArg wishAudio, wishSubtitle;
        Resolution resolution;
        Mode mode = Mode.First;
        State state = State.Loading;
        bool switching;
        /// <summary>The stream that plays (or prepares, or asks where to resume); null between streams.</summary>
        PlaybackSession session;
        /// <summary>The last stream's position once it is gone (a track change that failed meanwhile opens there).</summary>
        long lastPos;
        bool finished;
        bool askResume;
        /// <summary>Where the pending presses of Left/Right lead (−1 = none); the seek follows after <see cref="ScrubCommitMs"/>.</summary>
        long scrubTarget = -1;
        bool chromeHiding;
        string posterUrl;
        ImageCache.Request posterRequest;
        Animation chromeFade, posterFade;
        /// <summary>The item's fallback step: its track changes keep it, another item starts again at None.</summary>
        PlaybackFallback fallback = PlaybackFallback.None;
        Fall fall;
        /// <summary>A fallback loads (until its first frame): the spinner's note shows.</summary>
        bool converting;
        /// <summary>The key held down and how often it repeated (DALi sends a held key's downs without ups).</summary>
        string down;
        int repeats;
        PlayerRemote remote;

        bool Paused => session?.Paused == true;

        PlayerScreen(IMediaLibrary lib, string id, long startMs, string audio, string subtitle)
        {
            this.lib = lib;
            cfg = PluginRegistry.Config;
            itemId = id;
            requestedStart = startMs;
            ReadWishes(audio, subtitle);
            // The TV plays no other speed audibly: Geschwindigkeit is left out for the process (docs/research/player-tizen.md §9).
            if (!TizenPlayer.PlaysSpeeds) Speeds.Refuse();
            WarmMemory(); // read while the stream is resolved (the defaults need it once the answer is in)
            var r = Take(id) ?? Start(new Resolution(lib, id, requestedStart));
            ui = new PlayerOverlay(Style.Of());
            subs = new SubtitleController(timers, () => session, (text, status) => ui.Subtitles.Set(text, status), () => ui.Subtitles.Off());
            still = new StillWatching(ui, timers, () => cfg.StillWatching, this);
            ui.Still.Answer = still.Answer;
            marks = new Marks(ui, timers, () => session, PlayNext, cfg.SkipMode, () => still.AtOffer(session?.Source.Next?.Title ?? ""), SkipSegment);
            still.Start();
            menu = new PlayerMenu(ui, lib, this, timers, cfg);
            menu.Attach();
            ui.SubtitleStyle(menu.Style);
            hideRun = () => { if (CanHide()) HideChrome(); };
            tickRun = () =>
            {
                Tick();
                // Paused, the position stands still: no ticks (pause, resume and seeks tick once themselves).
                if (ui.Chrome.Visibility && !chromeHiding && !Paused) timers.PostDelayed(tickRun, TickMs);
            };
            commitRun = CommitScrub;
            if (layer == null)
            {
                layer = new Layer();
                Window.Instance.AddLayer(layer);
            }
            layer.Add(ui.Root);
            layer.Visibility = true;
            // The video plane shows through the window's transparent background. Not Window.SetTransparency(true): on the
            // Q60R the TV then paused Navi and took the decoder away right after the picture started (hotfix 939ef8c).
            Window.Instance.BackgroundColor = new Color(0, 0, 0, 0);
            Live = this;
            Rest?.Invoke(true);
            Await(r, Mode.First);
        }

        /// <summary>The views (the developer server's scene export), while the player shows.</summary>
        public View Root => ui.Root;

        void ReadWishes(string audio, string subtitle)
        {
            wishAudio = PlayerRemote.Wish(audio);
            wishSubtitle = PlayerRemote.Wish(subtitle);
        }

        /// <summary>Another <see cref="Play"/> while this one runs (Android's onNewIntent).</summary>
        void NewItem(string id, long startMs, string audio, string subtitle)
        {
            if (finished) return;
            // The item that plays (or loads, or asks where to resume) again: nothing restarts; after an error it retries.
            if (id == itemId && state != State.Error)
            {
                Diag.Note("player: already playing " + id);
                Take(id)?.Cancel();
                if (state == State.Playing) ShowChrome();
                return;
            }
            Diag.Note("player: new item " + id + " while playing " + itemId);
            CloseSession();
            itemId = id;
            requestedStart = startMs;
            ReadWishes(audio, subtitle);
            NewItem();
            ResetItemUi();
            Await(Take(id) ?? Resolve(id, requestedStart), Mode.First);
        }

        /// <summary>Navi went behind another app (Smart Hub, another input, the TV's standby): stop and free the decoder; the position is reported.</summary>
        public void Stop() => FinishPlayback();

        // ---- resolving and opening a stream --------------------------------------------------------------------------

        void Await(Resolution r, Mode m)
        {
            resolution?.Cancel();
            resolution = r;
            mode = m;
            if (m == Mode.Switch) switching = true; else state = State.Loading;
            UpdateSpinner();
            r.Observe(it => { if (it == resolution) Resolved(it); });
        }

        void Resolved(Resolution r)
        {
            resolution = null;
            var s = r.Source;
            var m = mode;
            switching = false;
            var f = m == Mode.Fallback ? fall : null;
            fall = null;
            // One line per fallback in /diag: from what, to what, why.
            if (f != null) Diag.Note("player: fallback " + f.From + " → " + (s?.Method.ToString() ?? (r.Error != null ? "error" : "no stream")) + " (asked " + f.To + "): " + f.Why);
            if (s != null && (m == Mode.First || m == Mode.Next) && !r.Explicit)
            {
                // A new item without a choice of tracks: the person's defaults, a second request only when they need one.
                var defaults = Tracks.Choose(s, TrackPrefs.Of(cfg), memory.Get(s.SeriesId), Navi.Core.I18n.Language);
                // The control API's wishes for this item, where it has such tracks (once: the next episode has defaults).
                var c = m == Mode.First && (wishAudio != null || wishSubtitle != null) ? PlayerRemote.Wished(s, wishAudio, wishSubtitle, defaults) : defaults;
                wishAudio = null;
                wishSubtitle = null;
                if (Tracks.NeedsNewStream(s, c))
                {
                    Diag.Note("player: defaults ask for audio=" + c.Audio + " subtitle=" + c.Subtitle);
                    Await(Resolve(s.ItemId, s.StartMs, c.Audio, c.Subtitle), m);
                }
                else Open(s, m, c);
            }
            else if (s != null) Open(s, m);
            else if (m == Mode.Switch)
            {
                // A track change the server could not make: keep playing what plays.
                Diag.Note("player: track change failed");
                // Its reports start again; a stream that failed meanwhile shows its error now instead.
                if (session?.RestartReports() == false) return;
                UpdateSpinner();
                ShowChrome();
            }
            // Why, in plain words (an expired login says so: log in again; Android 4029bd8); anything else of the server's:
            // it did not answer.
            else if (r.Error != null) Fail(r.Error is System.IO.IOException io ? Navi.Core.Net.Errors.Text(io) : T("player.error.server"), "");
            // The server has no stream that keeps less of the file: what failed stands.
            else if (f != null) OnFailed(f.Failure, "");
            else Fail(T("player.error.unavailable"), "");
        }

        /// <summary>Opens [s]; [choice] the tracks it starts with when they differ from the stream's own (switched in the player).</summary>
        void Open(PlaybackSource s, Mode m, TrackChoice choice = null)
        {
            long at;
            switch (m)
            {
                case Mode.First: at = requestedStart >= 0 ? requestedStart : s.StartMs; break;
                // A fallback: where the failed stream was (it is closed: its last position).
                case Mode.Switch: case Mode.Fallback: at = CurrentPos(); break;
                default: at = Math.Max(0L, s.StartMs); break;
            }
            // A track change replaces a running stream: its STOP first, so the server ends the old transcode. Its last
            // frame stays until the new stream's first.
            CloseSession(keepFrame: m == Mode.Switch);
            itemId = s.ItemId;
            // A fallback asks where to resume only if the failed stream had not begun yet (OnFallback keeps it). The control
            // API resumes without asking (Resume).
            if (m != Mode.Fallback) askResume = m == Mode.First && requestedStart < 0 && requestedStart != Resume;
            scrubTarget = -1;
            subs.Reset(keepCache: m == Mode.Switch || m == Mode.Fallback);
            var sess = new PlaybackSession(s, new TizenEngine(timers), Math.Max(0L, at), timers, r => Reports.Send(lib, r), this, fallback);
            if (choice != null)
            {
                if (choice.Audio != null) sess.Audio = choice.Audio;
                sess.Subtitle = choice.Subtitle;
            }
            session = sess;
            lastPos = sess.StartAt;
            ResetItemUi();
            // The menu's speed and delay stay with the item (a track change, another quality, a fallback keep them).
            menu.Bind(s);
            sess.SetSpeed(menu.Speed);
            sess.SetFit(menu.Fit);
            subs.DelayMs = menu.DelayMs;
            ui.Bind(Crumb.Of(s), s.Title);
            // A fallback's poster is up since OnFallback.
            if (m == Mode.First || m == Mode.Next) Poster(s.Image);
            Diag.Note("player: open " + s.ItemId + " " + s.Method + " at " + sess.StartAt + " ms (ask=" + askResume + ") " + Host(s.Url));
            state = State.Loading;
            if (!sess.Open()) return;
            UpdateSpinner();
        }

        /// <summary>The stream's server for the log (never its address: the token is in it).</summary>
        static string Host(string url)
        {
            try { return new Uri(url).Host; } catch (UriFormatException) { return "?"; }
        }

        void Begin(long at)
        {
            var s = session;
            if (s == null || !s.Prepared) return;
            ui.Dialog.Hide();
            state = State.Playing;
            SelectLocalAudio(s);
            s.Begin(at);
            SpeedChanged(s);
            menu.Bar.Paused = false;
            // Without a picture there is no first frame to wait for.
            if (!s.HasVideo) converting = false;
            if (s.Subtitle >= 0 && s.Source.Subtitles.ContainsKey(s.Subtitle)) subs.ShowExternal(s.Subtitle);
            ui.Preview.Bind(s.Source.Trickplay, s.Source.Headers);
            ShowChrome();
            marks.Update();
            // The settings offer a skip row for each kind of part the library has delivered (G1).
            cfg.SawSkips(s.Source.Segments.Select(Marks.TypeOf).Where(t => t != null));
            UpdateSpinner();
        }

        /// <summary>
        /// The whole file has every audio track the TV decodes: the one chosen (the person's defaults, the server's choice,
        /// a track kept from the stream before) is selected in the player before it starts, as the file's own default may
        /// be another. The TV lists no DTS or TrueHD, so the server's tracks are matched by the codecs it lists.
        /// </summary>
        void SelectLocalAudio(PlaybackSession s)
        {
            var src = s.Source;
            if (!Tracks.WholeFile(src) || src.AudioTracks.Count == 0) return;
            int k = Tracks.LocalAudio(src, s.Audio, s.LocalAudio.Length, TizenPlayer.UnlistedAudio);
            if (k < 0)
            {
                // The platform sees other tracks than the server lists: what plays is the stream's own (said so in reports).
                if (s.Audio != src.AudioIndex) { Diag.Note("player: cannot select audio " + s.Audio + " in the player"); s.Audio = src.AudioIndex; }
                return;
            }
            int local = s.LocalAudio[k];
            if (s.SelectedAudio() != local) s.Select(TrackKind.Audio, local);
        }

        /// <summary>The speed the stream plays at now (a refused one is 1× again): the cue and mark timers follow it.</summary>
        void SpeedChanged(PlaybackSession s)
        {
            subs.Speed = s.Speed;
            marks.Speed = s.Speed;
            menu.SpeedIs(s.Speed);
        }

        // ---- what the stream tells (PlaybackSession.IListener) -----------------------------------------------------------

        public void OnPrepared(PlaybackSession s)
        {
            if (s != session) return;
            if (askResume && s.Resumable)
            {
                long at = s.StartAt;
                state = State.Dialog;
                UpdateSpinner();
                ShowChrome(dialog: true);
                var line = s.DurationMs > 0 ? T("player.resume.line", TimeText.Duration(at), TimeText.Duration(s.DurationMs)) : "";
                ui.Dialog.Show(s.Source.Title, line,
                    (T("player.resume.from", TimeText.Duration(at)), () => Begin(at)),
                    (T("player.resume.restart"), () => Begin(0)));
            }
            // Asked to resume, but the saved position is at the very start or the end: from the beginning.
            else Begin(askResume ? 0 : s.StartAt);
        }

        public void OnFirstFrame()
        {
            converting = false;
            if (ui.Shutter.Visibility) ui.Shutter.Hide();
            HidePoster();
        }

        public void OnBuffering(bool on)
        {
            // The position stands still: the cue and mark timers wait for the end of buffering instead of polling it.
            if (on)
            {
                subs.Stop();
                marks.Cancel();
            }
            else
            {
                marks.Update();
                subs.Tick();
            }
        }

        public void OnChanged() => UpdateSpinner();

        public void OnSeekComplete()
        {
            if (ui.Chrome.Visibility) Tick();
            marks.Update();
            subs.Tick();
            UpdateSpinner();
        }

        public void OnCompleted()
        {
            // „Schaust du noch?“ waits for its answer (Weiter starts the next episode).
            if (still.Shown) { still.StreamEnded(); return; }
            if (session?.Source.Next != null && !marks.NextDismissed) PlayNext(); else FinishPlayback();
        }

        public void OnFailed(PlaybackSession.Failure failure, string code)
        {
            string reason;
            switch (failure)
            {
                case PlaybackSession.Failure.Network: reason = T("player.error.network"); break;
                // The TV's own wording (Android's says "die TV-Box").
                case PlaybackSession.Failure.Format: reason = T("player.error.format_tv"); break;
                case PlaybackSession.Failure.Open: reason = T("player.error.open"); break;
                case PlaybackSession.Failure.Denied: reason = T("player.error.denied"); break;
                case PlaybackSession.Failure.Missing: reason = T("player.error.missing"); break;
                case PlaybackSession.Failure.Server: reason = T("player.error.server"); break;
                case PlaybackSession.Failure.Stalled: reason = T("player.error.stalled"); break;
                default: reason = T("player.error.unknown"); break;
            }
            Fail(reason, code.Length == 0 ? "" : T("player.error.code", code));
        }

        /// <summary>
        /// The stream does not play as the server sent it (it told why: <see cref="PlaybackSession.FallbackAfter"/>): the
        /// same item again as a server stream of step [to], from where it was, with the tracks it played, behind the failed
        /// stream's STOP (marked failed: the server leaves the play state alone and ends that stream's job; the new one
        /// reports its own START). For the person one continuous load: poster, spinner, "Wird umgewandelt …"; Back ends
        /// it as always.
        /// </summary>
        public void OnFallback(PlaybackFallback to, PlaybackSession.Failure failure, string why)
        {
            var s = session;
            if (s == null) return;
            var src = s.Source;
            var audioIndex = ServerAudio(s);
            var subtitleIndex = ServerSubtitle(s);
            // Not begun yet: the resume question (if one was due) comes with the new stream.
            askResume = askResume && !s.Begun;
            fall = new Fall(src.Method, to, failure, why);
            fallback = to;
            converting = true;
            CloseSession(failed: true);
            ResetItemUi();
            HideChrome();
            if (posterUrl == null) Poster(src.Image);
            Restream(audioIndex, subtitleIndex, Mode.Fallback);
        }

        /// <summary>The platform took the decoder for something else (another app, an input, standby): as the app's own stop.</summary>
        public void OnInterrupted() => FinishPlayback();

        public void OnVideoSize(int width, int height)
        {
            videoW = width;
            videoH = height;
            Diag.Note("player: video " + width + "x" + height + " (" + Fits.Id(menu.Fit) + ")");
        }

        public void OnTimedText(string text) => subs.OnTimedText(text);

        /// <summary>The server's index of the audio that plays; a platform track index (a source that lists none) means nothing to it.</summary>
        static int? ServerAudio(PlaybackSession s) => s.Source.AudioTracks.Count == 0 ? null : s.Audio;

        static int? ServerSubtitle(PlaybackSession s) => s.Source.SubtitleTracks.Count == 0 ? (int?)null : s.Subtitle;

        /// <summary>A resolution of [id] with the item's fallback step and the menu's quality (every stream this player asks for).</summary>
        Resolution Resolve(string id, long start, int? audioIndex = null, int? subtitleIndex = null, bool ordered = false) =>
            Start(new Resolution(lib, id, start, audioIndex, subtitleIndex, fallback, menu.Quality), ordered);

        /// <summary>
        /// The one way to a new stream of the item that plays: another track (the server must make it, or on Tizen the
        /// player selects it before the start), another quality, a fallback. From where it is (a fallback: where the
        /// failed stream was), with [audioIndex]/[subtitleIndex], the item's fallback step and the menu's quality, behind
        /// the old stream's STOP (ordered). The menu's speed, delay, picture and subtitle look stay (<see cref="Open"/>).
        /// [m]: Switch keeps the old stream playing until the new one is there.
        /// </summary>
        void Restream(int? audioIndex, int? subtitleIndex, Mode m)
        {
            Diag.Note("player: new stream (" + m + ") for audio=" + audioIndex + " subtitle=" + subtitleIndex + " quality=" + menu.Quality + " fallback=" + fallback);
            Await(Resolve(itemId, CurrentPos(), audioIndex, subtitleIndex, ordered: true), m);
        }

        /// <summary>Another item: its streams start without a fallback.</summary>
        void NewItem()
        {
            still.NewItem();
            fallback = PlaybackFallback.None;
            fall = null;
            converting = false;
        }

        // ---- keys ------------------------------------------------------------------------------------------------------

        static bool IsOk(string k) => PlayerKeys.Of(k) == PlayerKey.Ok;

        static bool IsBack(string k) => PlayerKeys.Of(k) == PlayerKey.Back;

        static bool IsArrow(string k) => k == "Left" || k == "Right" || k == "Up" || k == "Down";

        static bool IsStop(string k) => PlayerKeys.Of(k) == PlayerKey.Stop;

        /// <summary>
        /// Keys the TV handles itself (volume, power, Smart Hub, the source list): the player leaves them alone. The media
        /// keys' DALi names below are Tizen's XF86 names; which ones a Samsung remote sends is an open device check.
        /// </summary>
        static bool PassThrough(string k)
        {
            switch (k)
            {
                case "XF86AudioRaiseVolume": case "XF86AudioLowerVolume": case "XF86AudioMute": case "XF86PowerOff":
                case "XF86Home": case "XF86Menu": case "XF86Search": case "XF86ChannelUp": case "XF86ChannelDown":
                    return true;
                default: return false;
            }
        }

        /// <summary>A key went down (DALi's name). A held key repeats its downs: they are counted until it goes up.</summary>
        public void Key(string k)
        {
            // Any key says someone is there („Schaust du noch?“ counts anew).
            still.Key();
            repeats = k == down ? repeats + 1 : 0;
            down = k;
            Dispatch(k, repeats);
        }

        public void KeyUp(string k)
        {
            if (k == down) { down = null; repeats = 0; }
        }

        void Dispatch(string k, int repeat)
        {
            if (finished || PassThrough(k)) return;
            bool back = IsBack(k);
            // „Schaust du noch?“ has the focus on its pills; Back is „Weiter“.
            if (still.Shown)
            {
                if (back) { if (repeat == 0) still.Back(); return; }
                if (IsStop(k)) { FinishPlayback(); return; }
                if (IsArrow(k) || IsOk(k)) ui.Still.Key(IsOk(k) ? "Return" : k);
                return;
            }
            // Parts with a focus of their own: the resume question, an error, the menu's lists and card rows.
            if (state == State.Dialog || state == State.Error)
            {
                if (back || IsStop(k)) { if (repeat == 0) FinishPlayback(); return; }
                ui.Dialog.Key(k);
                return;
            }
            if (menu.Open)
            {
                if (IsStop(k)) { FinishPlayback(); return; }
                bool closes = back || (menu.Shown == PlayerMenu.Panel.Info && (PlayerKeys.Of(k) == PlayerKey.Info || IsOk(k)));
                if (closes) { if (repeat == 0) menu.Close(); return; }
                if (menu.Shown == PlayerMenu.Panel.Info)
                {
                    if (!IsArrow(k)) OnKey(k, repeat);
                    return;
                }
                if (IsArrow(k) || IsOk(k)) { menu.Key(k); return; }
                OnKey(k, repeat);
                return;
            }
            OnKey(k, repeat);
        }

        void OnKey(string k, int repeat)
        {
            if (state != State.Playing)
            {
                if (IsBack(k) || IsStop(k)) FinishPlayback();
                return;
            }
            bool shown = ChromeShown();
            switch (PlayerKeys.Of(k))
            {
                case PlayerKey.Back: if (repeat == 0) Back(); break;
                case PlayerKey.Stop: FinishPlayback(); break;
                case PlayerKey.Ok: if (repeat == 0) Ok(shown); break;
                case PlayerKey.TogglePause: if (repeat == 0) TogglePause(); break;
                case PlayerKey.Play: if (Paused) ResumePlayback(); else ShowChrome(); break;
                case PlayerKey.Pause: if (!Paused) Pause(); break;
                case PlayerKey.Left: case PlayerKey.Right: Arrow(k == "Right", repeat, shown); break;
                case PlayerKey.Rewind: Nudge(-BackMs, repeat); break;
                case PlayerKey.Forward: Nudge(ForwardMs, repeat); break;
                case PlayerKey.Up: if (shown) FocusRow(-1); else ShowChrome(); break;
                case PlayerKey.Down: if (shown) FocusRow(1); else ShowChrome(); break;
                case PlayerKey.NextEpisode: if (repeat == 0 && session?.Source.Next != null) PlayNext(); break;
                case PlayerKey.PreviousEpisode: if (repeat == 0) PreviousEpisode(); break;
                // The remote's own keys (where it has them): straight to what they name.
                case PlayerKey.Subtitles: if (repeat == 0) { menu.ToggleSubtitles(); ShowChrome(); } break;
                case PlayerKey.Info: if (repeat == 0) { ShowChrome(); menu.Show(PlayerMenu.Panel.Info); } break;
                default: ShowChrome(); break;
            }
        }

        /// <summary>The chrome shows (not on its way out): keys move the focus between its rows.</summary>
        bool ChromeShown() => ui.Chrome.Visibility && !chromeHiding;

        /// <summary>Left/Right: along the bar while it has the focus, else a seek (the chrome comes with the knob focused).</summary>
        void Arrow(bool right, int repeat, bool shown)
        {
            if (shown && zone == Zone.Bar) { menu.Bar.Move(right ? 1 : -1); ShowChrome(); return; }
            if (shown && zone == Zone.Floater) { ShowChrome(); return; }
            if (!shown) showZone = Zone.Progress;
            Nudge(right ? ForwardMs : -BackMs, repeat);
        }

        /// <summary>Up (−1) / Down (+1) between the floater, the progress row and the bar, skipping what is not there.</summary>
        void FocusRow(int dir)
        {
            int i = (int)zone;
            do { i += dir; } while (i >= 0 && i <= (int)Zone.Bar && !Available((Zone)i));
            if (i >= 0 && i <= (int)Zone.Bar) SetZone((Zone)i);
            ShowChrome();
        }

        bool Available(Zone z)
        {
            switch (z)
            {
                case Zone.Floater: return marks.SkipShown || marks.NextShown;
                case Zone.Progress: return session != null && session.Prepared && session.Seekable;
                default: return true;
            }
        }

        /// <summary>Moves the focus to [z]: the bar's rim, the knob or the floater's ring show where it is.</summary>
        void SetZone(Zone z)
        {
            zone = z;
            if (z == Zone.Bar) { if (menu.Bar.Selected == null) menu.Bar.Selected = ControlBar.Button.Play; }
            else menu.Bar.Selected = null;
            ui.Progress.Focus(z == Zone.Progress);
            Rings();
        }

        /// <summary>The floater's ring: OK triggers it while the chrome is away, or while it has the focus.</summary>
        void Rings()
        {
            bool on = !ChromeShown() || zone == Zone.Floater;
            ui.Skip.Ring = on;
            ui.Next.Ring = on;
        }

        void Back()
        {
            if (scrubTarget >= 0) { scrubTarget = -1; timers.Cancel(commitRun); Tick(); ScheduleHide(); }
            else if (marks.NextShown && (!ChromeShown() || zone == Zone.Floater)) marks.DismissNext();
            // Back on the skip pill: this part plays on, its pill goes (G1).
            else if (marks.SkipShown && (!ChromeShown() || zone == Zone.Floater)) marks.DismissSkip();
            // Playing, Back first takes the chrome away; paused, the pause screen is the chrome: Back leaves.
            else if (ChromeShown() && !Paused) HideChrome();
            else FinishPlayback();
        }

        void Ok(bool shown)
        {
            if (shown && zone == Zone.Bar) { menu.Activate(); if (!menu.Open) ShowChrome(); }
            else if (shown && zone == Zone.Progress)
            {
                if (scrubTarget >= 0) { timers.Cancel(commitRun); CommitScrub(); } else TogglePause();
            }
            else if (marks.NextShown) PlayNext();
            else if (marks.SkipShown) SkipSegment();
            else TogglePause();
        }

        /// <summary>⏮: the episode before this one (its season, else the season before), when there is one.</summary>
        void PreviousEpisode() => menu.PreviousEpisode(item => { if (item != null && !finished) PlayItem(item); });

        // ---- play, pause, seek -----------------------------------------------------------------------------------------

        void TogglePause()
        {
            if (Paused) ResumePlayback(); else Pause();
        }

        void Pause()
        {
            var s = session;
            if (s == null || !s.Pause()) return;
            menu.Bar.Paused = true;
            ui.Pause.Show();
            marks.Pause();
            subs.Stop();
            ShowChrome();
            UpdateSpinner();
        }

        void ResumePlayback()
        {
            var s = session;
            if (s == null || !s.CanResume) return;
            if (!s.Resume()) return;
            menu.Bar.Paused = false;
            SpeedChanged(s);
            ui.Pause.Hide();
            marks.Resume();
            ShowChrome();
            marks.Update();
            subs.Tick();
            UpdateSpinner();
        }

        /// <summary>Left/Right: the target moves, the knob previews it; one seek follows once the presses stop.</summary>
        void Nudge(long delta, int repeat)
        {
            var s = session;
            if (s == null || !s.Prepared || !s.Seekable) { ShowChrome(); return; }
            int accel = Math.Min(MaxAccel, 1 + repeat / 6);
            long from = scrubTarget >= 0 ? scrubTarget : s.Position();
            scrubTarget = Math.Max(0L, Math.Min(s.MaxSeek, from + delta * accel));
            ShowChrome();
            timers.Cancel(commitRun);
            timers.PostDelayed(commitRun, ScrubCommitMs);
        }

        void CommitScrub()
        {
            long target = scrubTarget;
            scrubTarget = -1;
            if (target >= 0) Seek(target);
            ScheduleHide();
        }

        void Seek(long to)
        {
            var s = session;
            if (s == null || !s.Seek(to)) return;
            if (ui.Chrome.Visibility) Tick();
            marks.Update();
            subs.Tick();
        }

        long CurrentPos() => session?.Position() ?? lastPos;

        // ---- overlay ---------------------------------------------------------------------------------------------------

        /// <summary>Shows the chrome ([dialog]: only shade and breadcrumb under the resume question or an error).</summary>
        void ShowChrome(bool dialog = false)
        {
            var c = ui.Chrome;
            bool vis = !dialog;
            Show(ui.Title, vis);
            Show(ui.Progress, vis);
            Show(menu.Bar, vis);
            if (!c.Visibility || chromeHiding)
            {
                Fade(ref chromeFade, c, 1f, FadeInMs, !c.Visibility);
                chromeHiding = false;
                ui.Lift(true);
                // It comes with the focus on the floater (skip, next episode) when one shows, else on ⏯.
                menu.Bar.Selected = ControlBar.Button.Play;
                SetZone(showZone ?? (Available(Zone.Floater) ? Zone.Floater : Zone.Bar));
            }
            showZone = null;
            timers.Cancel(tickRun);
            if (!dialog)
            {
                Tick();
                if (!Paused) timers.PostDelayed(tickRun, TickMs);
            }
            ScheduleHide();
        }

        void HideChrome()
        {
            var c = ui.Chrome;
            if (!c.Visibility || chromeHiding) return;
            chromeHiding = true;
            timers.Cancel(tickRun);
            Fade(ref chromeFade, c, 0f, FadeOutMs, false, () => { if (chromeHiding) { c.Hide(); chromeHiding = false; } });
            ui.Lift(false);
            menu.Close();
            Rings();
        }

        /// <summary>
        /// One opacity animation per view ([a], reused: stopped and cleared first, two on one property make the longer
        /// one win); [fromZero] shows the view at 0 first. [done] runs at the end unless another fade took over.
        /// </summary>
        void Fade(ref Animation a, View v, float to, int ms, bool fromZero, Action done = null)
        {
            if (a == null) a = new Animation(ms);
            else { a.Stop(); a.Clear(); a.Duration = ms; }
            if (fromZero) v.Opacity = 0f;
            v.Show();
            a.AnimateTo(v, "Opacity", to);
            var anim = a;
            if (done != null)
            {
                EventHandler h = null;
                h = (o, e) => { anim.Finished -= h; Ui.Safe("player fade", done); };
                anim.Finished += h;
            }
            a.Play();
        }

        static void Show(View v, bool on)
        {
            if (on == v.Visibility) return;
            if (on) v.Show(); else v.Hide();
        }

        bool CanHide() => state == State.Playing && !Paused && scrubTarget < 0 && !menu.Open;

        void ScheduleHide()
        {
            timers.Cancel(hideRun);
            if (CanHide()) timers.PostDelayed(hideRun, HideMs);
        }

        /// <summary>Progress shown while the chrome is visible (at most every <see cref="TickMs"/>; the texts change with the second).</summary>
        void Tick()
        {
            long pos = scrubTarget >= 0 ? scrubTarget : CurrentPos();
            ui.Progress.Set(pos, session?.DurationMs ?? 0L, scrubTarget >= 0);
            // The picture at the target above the knob while scrubbing (G3), when the library made previews.
            var trick = ui.Preview;
            ui.Progress.TimeLabel = trick.Available;
            if (scrubTarget >= 0) trick.Show(scrubTarget, ui.Progress.KnobX()); else trick.Hide();
            // The floaters (skip, next episode) belong to the position that plays: they step aside for the preview.
            float aside = scrubTarget >= 0 && trick.Available ? 0f : 1f;
            if (ui.Skip.Opacity != aside) { ui.Skip.Opacity = aside; ui.Next.Opacity = aside; }
        }

        void UpdateSpinner()
        {
            var s = session;
            bool on = !finished && (state == State.Loading ||
                state == State.Playing && (switching || s != null && (s.Buffering || s.HasVideo && !s.FirstFrame && !s.Paused)));
            ui.Spinner.Show(on);
            Show(ui.Note, on && converting);
        }

        void Poster(string url)
        {
            posterUrl = url;
            var v = ui.Poster;
            posterFade?.Stop();
            posterRequest?.Cancel();
            posterRequest = null;
            v.ResourceUrl = "";
            if (url == null) { v.Hide(); return; }
            v.Opacity = PosterAlpha;
            v.Show();
            int w = ui.St.Ipx(Style.CanvasW) / PosterScale, h = ui.St.Ipx(Style.CanvasH) / PosterScale;
            posterRequest = Playback.Poster.Load(url, w, h, f =>
            {
                posterRequest = null;
                if (posterUrl == url && session?.FirstFrame != true && !finished && f != null) Ui.SetPicture(v, f, w, h, null, fill: true);
            });
        }

        void HidePoster()
        {
            posterUrl = null;
            posterRequest?.Cancel();
            posterRequest = null;
            var v = ui.Poster;
            if (!v.Visibility) return;
            Fade(ref posterFade, v, 0f, FadeOutMs, false, () => { if (posterUrl == null) { v.Hide(); v.ResourceUrl = ""; } });
        }

        /// <summary>Hides what belongs to the previous item (dialog, panel, floaters, subtitles, pause badge).</summary>
        void ResetItemUi()
        {
            ui.Dialog.Hide();
            still.Dismiss();
            menu.Close();
            ui.Pause.Hide();
            subs.Blank();
            marks.Reset();
            timers.Cancel(commitRun);
        }

        void Fail(string message, string code)
        {
            Diag.Note("player: failed: " + PluginRegistry.Scrub(message + " " + code));
            CloseSession(failed: true);
            converting = false;
            state = State.Error;
            ResetItemUi();
            UpdateSpinner();
            if (ui.NoCrumb) ui.Bind(T("player.title"), "");
            ShowChrome(dialog: true);
            var line = message.Length > 0 && code.Length > 0 ? message + "  ·  " + code : message + code;
            ui.Dialog.Show(T("player.error.title"), line, (T("player.back"), FinishPlayback));
        }

        // ---- tracks ----------------------------------------------------------------------------------------------------

        public void PickAudio(int key)
        {
            var s = session;
            if (s == null || !s.Prepared || switching) return;
            var src = s.Source;
            if (src.AudioTracks.Count == 0)
            {
                // A library without track lists: the platform's own track (before the start only on Tizen).
                if (!s.Select(TrackKind.Audio, key)) Diag.Note("player: audio track " + key + " refused while playing");
                return;
            }
            int cur = s.Audio ?? -1;
            if (s.Audio == null) foreach (var t in src.AudioTracks) if (t.IsDefault) { cur = t.Index; break; }
            if (key == cur) return;
            Remember(s, key, s.Subtitle);
            // Android switches a whole file's track in the player. On this TV a switch while playing went silent: a new
            // stream selects it before it starts (docs/research/player-tizen.md §9).
            if (TizenPlayer.SwitchesAudio && src.Method != PlayMethod.Transcode)
            {
                int k = Tracks.LocalAudio(src, key, s.LocalAudio.Length, TizenPlayer.UnlistedAudio);
                if (k >= 0 && s.Select(TrackKind.Audio, s.LocalAudio[k])) { s.Audio = key; return; }
            }
            SwitchStream(key, ServerSubtitle(s));
        }

        public void PickSubtitle(int key)
        {
            var s = session;
            if (s == null || !s.Prepared || switching) return;
            var src = s.Source;
            if (key == s.Subtitle) return;
            Remember(s, s.Audio, key);
            bool burned = src.SubtitleTracks.Count > 0 && (src.SubtitleIndex ?? -1) >= 0 && !src.Subtitles.ContainsKey(src.SubtitleIndex.Value);
            if (burned) { SwitchStream(ServerAudio(s), key); return; }
            subs.Hide();
            s.Subtitle = key;
            if (key < 0) return;
            if (src.SubtitleTracks.Count == 0) subs.ShowInBand(key);
            else if (src.Subtitles.ContainsKey(key)) subs.ShowExternal(key);
            // Image subtitles (PGS, DVB): the server burns them in.
            else { s.Subtitle = -1; SwitchStream(ServerAudio(s), key); }
        }

        /// <summary>A pick in the menu: the series keeps it for its other episodes (<see cref="TrackPrefs.PerSeries"/>).</summary>
        void Remember(PlaybackSession s, int? audio, int subtitle)
        {
            var src = s.Source;
            if (string.IsNullOrEmpty(src.SeriesId) || src.AudioTracks.Count == 0 && src.SubtitleTracks.Count == 0) return;
            if (!cfg.RememberPerSeries) return;
            memory.Put(src.SeriesId, Tracks.Remember(src, audio, subtitle));
        }

        /// <summary>
        /// A new stream with other tracks or another quality: the old one plays on meanwhile (its STOP first, so the server
        /// ends its job) and the new one opens where it is (<see cref="Restream"/>).
        /// </summary>
        void SwitchStream(int? audioIndex, int? subtitleIndex)
        {
            session?.Stop();
            Restream(audioIndex, subtitleIndex, Mode.Switch);
        }

        // ---- the menu (PlayerMenu.IHost) ---------------------------------------------------------------------------------

        public PlaybackSession Session() => session;

        public void Transport(ControlBar.Button b)
        {
            switch (b)
            {
                case ControlBar.Button.Previous: PreviousEpisode(); break;
                case ControlBar.Button.Back: Nudge(-BackMs, 0); break;
                case ControlBar.Button.Play: TogglePause(); break;
                case ControlBar.Button.Forward: Nudge(ForwardMs, 0); break;
                case ControlBar.Button.Next: PlayNext(); break;
            }
        }

        public bool SubtitleLoading(int index) => subs.IsLoading(index);

        public void PickQuality(int q)
        {
            // The same stream at another limit, from here, with its tracks (the fallback's step stays).
            var s = session;
            if (s == null || !s.Prepared || switching) return;
            SwitchStream(ServerAudio(s), ServerSubtitle(s));
        }

        public bool PickSpeed(float speed)
        {
            var s = session;
            if (s == null) return false;
            bool ok = s.SetSpeed(speed);
            SpeedChanged(s);
            subs.Tick();
            marks.Update();
            return ok;
        }

        /// <summary>"Bild" is the TV's display mode (instant); a stream that needs a new prepare for it opens again from here.</summary>
        public void PickFit(Fit f)
        {
            var s = session;
            if (s == null || s.SetFit(f) || !s.Prepared || switching) return;
            SwitchStream(ServerAudio(s), ServerSubtitle(s));
        }

        public void SeekTo(long ms)
        {
            Seek(ms);
            ShowChrome();
        }

        public void Play(MediaItem item) => PlayItem(item);

        public void SubtitlesChanged()
        {
            ui.SubtitleStyle(menu.Style);
            subs.DelayMs = menu.DelayMs;
            subs.Tick();
        }

        public void PanelChanged()
        {
            // A card row covers title and progress: they step aside while it shows.
            bool strip = menu.Shown == PlayerMenu.Panel.Chapters || menu.Shown == PlayerMenu.Panel.Episodes;
            ui.Title.Opacity = strip ? 0f : 1f;
            ui.Progress.Opacity = strip ? 0f : 1f;
            if (menu.Open) { SetZone(Zone.Bar); ShowChrome(); }
            else if (ChromeShown()) ScheduleHide();
        }

        public long VideoSize() => Fits.Pack(videoW, videoH);

        // ---- the control API (PlayerRemote.IHost) ------------------------------------------------------------------------

        /// <summary><c>GET /player</c> and <c>POST /player</c> (docs/api.md → player): what the remote and the menu do, for the API.</summary>
        public PlayerRemote Remote => remote ?? (remote = new PlayerRemote(this) { Touched = () => still.Key() });

        string PlayerRemote.IHost.ItemId => itemId;

        string PlayerRemote.IHost.Phase
        {
            get
            {
                switch (state)
                {
                    case State.Loading: return "loading";
                    case State.Dialog: return "asking";
                    case State.Playing: return "playing";
                    default: return "error";
                }
            }
        }

        bool PlayerRemote.IHost.Switching => switching;

        PlayerRemote.IMenu PlayerRemote.IHost.Menu => menu;

        void PlayerRemote.IHost.Pause() => Pause();

        void PlayerRemote.IHost.Resume() => ResumePlayback();

        void PlayerRemote.IHost.Stop() => FinishPlayback();

        void PlayerRemote.IHost.Next() => PlayNext();

        void PlayerRemote.IHost.Previous() => PreviousEpisode();

        void PlayerRemote.IHost.Seek(long ms)
        {
            // Like a seek of the remote: the chrome shows where it went.
            scrubTarget = -1;
            timers.Cancel(commitRun);
            Seek(ms);
            ShowChrome();
        }

        void PlayerRemote.IHost.PickAudio(int index) { PickAudio(index); ShowChrome(); }

        void PlayerRemote.IHost.PickSubtitle(int index) { PickSubtitle(index); ShowChrome(); }

        // ---- intro, next episode ---------------------------------------------------------------------------------------

        void SkipSegment()
        {
            var end = marks.Skip();
            if (end == null) return;
            Seek(end.Value);
            ShowChrome();
        }

        void PlayNext()
        {
            var n = session?.Source.Next;
            if (n != null) PlayItem(n);
        }

        // ---- „Schaust du noch?“'s answers (StillWatching.IHost; G2) ----------------------------------------------------

        void StillWatching.IHost.StillShows()
        {
            menu.Close();
            HideChrome();
        }

        void StillWatching.IHost.StillPause() { if (!Paused) Pause(); }

        void StillWatching.IHost.StillContinue(bool ended)
        {
            if (ended) { if (session?.Source.Next != null) PlayNext(); else FinishPlayback(); return; }
            if (Paused) ResumePlayback();
            marks.ResumeNext();
        }

        void StillWatching.IHost.StillStop() => FinishPlayback();

        bool StillWatching.IHost.StillPlaying => state == State.Playing && !Paused;

        /// <summary>Another episode (the next one, ⏮, Folgen): from its start, with the person's defaults for its tracks.</summary>
        void PlayItem(MediaItem n)
        {
            Diag.Note("player: episode " + n.Id);
            CloseSession();
            ResetItemUi();
            itemId = n.Id;
            requestedStart = 0;
            NewItem();
            ui.Bind(Crumb.Of(n), n.Title);
            Poster(n.Image(ImageKind.Backdrop, ui.St.Ipx(Style.CanvasW) / PosterScale));
            HideChrome();
            Await(Resolve(n.Id, 0), Mode.Next);
        }

        // ---- release ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// STOP for the open stream (once; [failed] after an error), then its decoder is freed. Its last frame may stay on the
        /// video plane: the shutter covers it until the next stream's first frame (the error view, another episode's poster
        /// and a fallback's load show only their own picture), except for [keepFrame] (a track change: the same picture).
        /// </summary>
        void CloseSession(bool failed = false, bool keepFrame = false)
        {
            var s = session;
            if (s == null) return;
            s.Stop(failed);
            session = null;
            lastPos = s.LastPosition;
            marks.Cancel();
            s.Release();
            if (!keepFrame) ui.Shutter.Show();
        }

        /// <summary>The end: the stream stops (reported), every timer goes, the views go, and the app's layers come back.</summary>
        void FinishPlayback()
        {
            if (finished) return;
            finished = true;
            ui.Preview.Bind(null, null);
            if (Live == this) Live = null;
            CloseSession();
            resolution?.Cancel();
            subs.Close();
            // An open Info refreshes itself: closed, nothing of the menu runs on.
            menu.Close();
            timers.Close();
            posterRequest?.Cancel();
            ui.Close();
            chromeFade?.Stop();
            posterFade?.Stop();
            ui.Spinner.Show(false);
            layer.Remove(ui.Root);
            Ui.DisposeTree(ui.Root);
            chromeFade?.Dispose();
            posterFade?.Dispose();
            layer.Visibility = false;
            Window.Instance.BackgroundColor = Color.Black;
            Rest?.Invoke(false);
            Diag.Note("player: closed " + itemId);
        }
    }
}
