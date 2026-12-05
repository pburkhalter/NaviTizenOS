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
    sealed partial class PlayerScreen : PlaybackSession.IListener, PlayerMenu.IHost, PlayerRemote.IHost, StillWatching.IHost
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
        /// <summary>The poster's local file once loaded (the minimal resume question's still); null before.</summary>
        string posterFile;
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
            // Its views made ahead in idle time when Ansehen could (PlayerSpare), else now.
            var parts = PlayerSpare.Take();
            ui = parts.Overlay;
            subs = new SubtitleController(timers, () => session, (text, status) => ui.Subtitles.Set(text, status), () => ui.Subtitles.Off());
            still = new StillWatching(ui, timers, () => cfg.StillWatching, this);
            ui.Still.Answer = still.Answer;
            marks = new Marks(ui, timers, () => session, PlayNext, cfg.SkipMode, () => still.AtOffer(session?.Source.Next?.Title ?? ""), SkipSegment);
            still.Start();
            menu = new PlayerMenu(ui, parts, lib, this, timers, cfg);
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
            var sess = new PlaybackSession(s, new TizenEngine(timers), Math.Max(0L, at), timers, r => Report(lib, r), this, fallback);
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
            ui.Soften(false, PosterAlpha);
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
                if (ui.St.Minimal)
                {
                    // The minimal player (weiter_frage): the still with its watched part, the series or film, the episode's line.
                    var src = s.Source;
                    bool episode = src.Kind == MediaKind.Episode && !string.IsNullOrEmpty(src.SeriesName);
                    var head = episode ? src.SeriesName : src.Title;
                    var parts = new List<string>();
                    if (episode)
                    {
                        if (src.SeasonNumber > 0) parts.Add(T("player.resume.season", src.SeasonNumber));
                        if (src.EpisodeNumber > 0) parts.Add(T("player.resume.episode", src.EpisodeNumber));
                        if (!string.IsNullOrEmpty(src.Title)) parts.Add(src.Title);
                    }
                    ui.Soften(true, PosterAlpha);
                    ui.Dialog.Show(head, episode ? string.Join(" · ", parts) : line,
                        ("▶  " + T("player.resume.continue_at", TimeText.Duration(at)), () => Begin(at)),
                        (T("player.resume.restart"), () => Begin(0)));
                    ui.Dialog.Picture(posterFile, s.DurationMs > 0 ? (float)at / s.DurationMs : 0f);
                }
                else ui.Dialog.Show(s.Source.Title, line,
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

        /// <summary>
        /// The session's reports go to [lib] in order, on their own thread (<see cref="Reports"/>); once a STOP is there, Navi's
        /// answers about progress are asked again (<see cref="MediaRepo.StopReported"/>, Android fe5a30f's PlayerActivity: the
        /// page shows again right after <see cref="FinishPlayback"/>, before the STOP reached the server).
        /// </summary>
        static void Report(IMediaLibrary lib, PlaybackReport r) => Reports.Execute(() =>
        {
            lib.Report(r).GetAwaiter().GetResult();
            if (r.Event == PlaybackEvent.Stop) Bg.Post(() => Ui.Safe("stop reported", MediaRepo.StopReported));
        });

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
