using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Player;
using Navi.Core.Util;
using static Navi.Text;

namespace Navi.Playback
{
    /// <summary>
    /// The player's menu (docs/design.md → player → menu; Android's player/PlayerMenu.kt): the control bar and its panels —
    /// Audio, Untertitel (with their look and delay), Qualität, Geschwindigkeit, Bild, Kapitel, Folgen, Info. Panels are
    /// built when they open (from the stream that plays) and are hidden otherwise: closed, nothing of them runs or stays.
    /// The screen routes keys and applies the choices (<see cref="IHost"/>); this class keeps them for the player's life
    /// (quality, picture) or the item's (speed, delay). On Tizen Geschwindigkeit is left out (the TV plays no other speed
    /// audibly: <see cref="Speeds.Supported"/>). Main thread.
    /// </summary>
    sealed class PlayerMenu : PlayerRemote.IMenu
    {
        /// <summary>What the menu asks of the player screen.</summary>
        public interface IHost
        {
            /// <summary>The stream that plays now, or null between streams.</summary>
            PlaybackSession Session();
            /// <summary>⏮ −10 ⏯ +30 ⏭ pressed on the bar.</summary>
            void Transport(ControlBar.Button b);
            /// <summary>A server index of the source, or a platform track index when the source lists none.</summary>
            void PickAudio(int index);
            void PickSubtitle(int index);
            /// <summary>The external subtitle [index] is being fetched.</summary>
            bool SubtitleLoading(int index);
            /// <summary>A new stream at another bit rate limit (<see cref="Navi.Core.Player.Quality"/>).</summary>
            void PickQuality(int q);
            /// <summary>False when the platform refuses [speed].</summary>
            bool PickSpeed(float speed);
            void PickFit(Fit f);
            void SeekTo(long ms);
            /// <summary>Another episode of the series.</summary>
            void Play(MediaItem item);
            /// <summary>The subtitles' look (<see cref="Style"/>) or delay (<see cref="DelayMs"/>) changed.</summary>
            void SubtitlesChanged();
            /// <summary>A panel opened or closed (timers, what the chrome shows).</summary>
            void PanelChanged();
            /// <summary>The decoder's picture size (<see cref="Fits.Pack"/>; 0 = not known yet).</summary>
            long VideoSize();
        }

        public enum Panel { None, Audio, Subtitles, Quality, Speed, Picture, Chapters, Episodes, Info }

        const long InfoMs = 2000;
        public const long DelayStepMs = 250;
        public const long MaxDelayMs = 10_000;

        readonly PlayerOverlay ui;
        readonly IMediaLibrary lib;
        readonly IHost host;
        readonly ITimers timers;
        readonly Style st;
        readonly Config cfg;
        public readonly ControlBar Bar;
        readonly MenuPanel list;
        readonly CardStrip strip;
        readonly InfoPanel info;
        readonly Action infoRun;

        Panel shown = Panel.None;

        /// <summary>The open panel (the bar's minimal row keeps its chosen name calm while one is open).</summary>
        public Panel Shown
        {
            get => shown;
            private set { shown = value; Bar.PanelOpen = value != Panel.None; }
        }
        public bool Open => Shown != Panel.None;

        /// <summary>"Qualität" for this player (kept for the next episode, not saved).</summary>
        public int Quality { get; private set; } = Navi.Core.Player.Quality.Auto;
        /// <summary>Geschwindigkeit and subtitle delay: for the item that plays (a new item starts at 1× and 0 s).</summary>
        public float Speed { get; private set; } = 1f;
        public long DelayMs { get; private set; }
        public Fit Fit { get; private set; } = Fit.Contain;
        /// <summary>How Navi draws text subtitles (saved as the default: Einstellungen → Ansehen shows the same).</summary>
        public SubtitleStyle Style { get; private set; }

        string itemId = "";
        /// <summary>The season's episodes once asked for (Folgen, ⏮), for <see cref="episodesOf"/>.</summary>
        IReadOnlyList<MediaItem> episodes;
        string episodesOf;
        bool loadingEpisodes, speedRefused;
        readonly List<ImageCache.Request> requests = new List<ImageCache.Request>();

        /// <summary>The menu over [ui] with the bar and panels of [parts] (made ahead with the overlay, <see cref="PlayerSpare"/>).</summary>
        public PlayerMenu(PlayerOverlay ui, PlayerSpare parts, IMediaLibrary lib, IHost host, ITimers timers, Config cfg)
        {
            this.ui = ui;
            this.lib = lib;
            this.host = host;
            this.timers = timers;
            this.cfg = cfg;
            st = ui.St;
            Bar = parts.Bar;
            list = parts.List;
            list.Hide();
            strip = parts.Strip;
            strip.Hide();
            info = parts.Info;
            info.Hide();
            Style = SubtitleStyle.Of(cfg);
            // While Info shows (only then): its values again every InfoMs.
            infoRun = () =>
            {
                if (Shown != Panel.Info) return;
                FillInfo();
                timers.PostDelayed(infoRun, InfoMs);
            };
        }

        /// <summary>Adds the bar to the chrome (it fades with it) and the panels to the root, above the floaters, under the dialog.</summary>
        public void Attach()
        {
            Bar.Position2D = new Tizen.NUI.Position2D(0, st.Ipx(ControlBar.Top));
            ui.Chrome.Add(Bar);
            ui.Root.Add(list);
            ui.Root.Add(info);
            ui.Root.Add(strip);
            ui.Dialog.RaiseToTop();
        }

        /// <summary>A stream opened: the bar offers what this item has; a new item starts at normal speed and no delay.</summary>
        public void Bind(PlaybackSource src)
        {
            Close();
            if (src.ItemId != itemId)
            {
                itemId = src.ItemId;
                Speed = 1f;
                DelayMs = 0;
                speedRefused = false;
            }
            bool episode = src.Kind == MediaKind.Episode && !string.IsNullOrEmpty(src.SeriesId);
            Bar.Offer(
                previous: episode && (src.EpisodeNumber > 1 || src.SeasonNumber > 1),
                next: src.Next != null,
                chapters: src.Chapters.Count > 1,
                episodes: episode,
                speed: Navi.Core.Player.Speeds.Supported);
            var key = src.SeriesId + "/" + src.SeasonId;
            if (key != episodesOf) { episodes = null; episodesOf = key; }
        }

        /// <summary>The stream plays at [v] (a speed the platform refused at the start of a new stream is 1× again).</summary>
        public void SpeedIs(float v) => Speed = v;

        // ---- open, close -----------------------------------------------------------------------------------------------

        /// <summary>OK on the bar: a transport button acts, a menu button opens its panel.</summary>
        public void Activate()
        {
            if (!(Bar.Selected is ControlBar.Button b)) return;
            if (ControlBar.IsTransport(b)) { host.Transport(b); return; }
            Show(PanelOf(b));
        }

        public void Show(Panel p)
        {
            var s = host.Session();
            if (s == null || !s.Prepared) return;
            HideViews();
            Shown = p;
            Bar.Selected = ButtonOf(p);
            IPlayerItem focus = null;
            MenuCard card = null;
            switch (p)
            {
                case Panel.Audio: focus = Audio(s); break;
                case Panel.Subtitles: focus = Subtitles(s); break;
                case Panel.Quality: focus = QualityPanel(s); break;
                case Panel.Speed: focus = SpeedPanel(); break;
                case Panel.Picture: focus = Picture(); break;
                case Panel.Chapters: card = Chapters(s); break;
                case Panel.Episodes: card = Episodes(s); break;
                case Panel.Info: FillInfo(); timers.PostDelayed(infoRun, InfoMs); break;
            }
            switch (p)
            {
                case Panel.Chapters:
                case Panel.Episodes:
                    strip.Finish();
                    strip.Show();
                    if (card != null) strip.Focus(card);
                    break;
                case Panel.Info:
                    info.Show();
                    AlignAbove(info);
                    break;
                default:
                    list.Finish();
                    AlignAbove(list);
                    list.Show();
                    if (focus != null) list.Focus(focus);
                    break;
            }
            host.PanelChanged();
        }

        public void Close()
        {
            if (Shown == Panel.None) return;
            Shown = Panel.None;
            HideViews();
            host.PanelChanged();
        }

        void HideViews()
        {
            timers.Cancel(infoRun);
            foreach (var r in requests) r.Cancel();
            requests.Clear();
            list.Hide();
            strip.Hide();
            info.Hide();
            // Rows and cards go with the panel: nothing of a closed panel stays (stills included).
            list.Reset("");
            strip.Reset("");
        }

        /// <summary>The open panel's keys (its rows or cards; Info takes none); true = used.</summary>
        public bool Key(string k)
        {
            switch (Shown)
            {
                case Panel.Chapters:
                case Panel.Episodes:
                    return strip.Key(k);
                case Panel.Info:
                case Panel.None:
                    return false;
                default:
                    return list.Key(k);
            }
        }

        static ControlBar.Button ButtonOf(Panel p)
        {
            switch (p)
            {
                case Panel.Audio: return ControlBar.Button.Audio;
                case Panel.Subtitles: return ControlBar.Button.Subtitles;
                case Panel.Quality: return ControlBar.Button.Quality;
                case Panel.Speed: return ControlBar.Button.Speed;
                case Panel.Picture: return ControlBar.Button.Picture;
                case Panel.Chapters: return ControlBar.Button.Chapters;
                case Panel.Episodes: return ControlBar.Button.Episodes;
                default: return ControlBar.Button.Info;
            }
        }

        static Panel PanelOf(ControlBar.Button b)
        {
            switch (b)
            {
                case ControlBar.Button.Audio: return Panel.Audio;
                case ControlBar.Button.Subtitles: return Panel.Subtitles;
                case ControlBar.Button.Quality: return Panel.Quality;
                case ControlBar.Button.Speed: return Panel.Speed;
                case ControlBar.Button.Picture: return Panel.Picture;
                case ControlBar.Button.Chapters: return Panel.Chapters;
                case ControlBar.Button.Episodes: return Panel.Episodes;
                default: return Panel.Info;
            }
        }

        // ---- the panels ------------------------------------------------------------------------------------------------

        IPlayerItem Audio(PlaybackSession s)
        {
            var src = s.Source;
            list.Reset(T("player.tracks.audio"));
            IPlayerItem focus = null;
            if (src.AudioTracks.Count > 0)
            {
                int cur = s.Audio ?? src.AudioTracks.FirstOrDefault(t => t.IsDefault)?.Index ?? src.AudioTracks[0].Index;
                for (int n = 0; n < src.AudioTracks.Count; n++)
                {
                    var tr = src.AudioTracks[n];
                    var row = list.Choice(PlayerText.Audio(tr, n + 1), tr.Index == cur, () => { Close(); host.PickAudio(tr.Index); });
                    if (tr.Index == cur || focus == null) focus = row;
                }
            }
            else
            {
                // A library without track lists: the platform's own tracks of the file.
                int sel = s.SelectedAudio();
                for (int n = 0; n < s.LocalAudio.Length; n++)
                {
                    int i = s.LocalAudio[n];
                    var row = list.Choice(PlayerText.Local(s.Language(TrackKind.Audio, i), n + 1), i == sel, () => { Close(); host.PickAudio(i); });
                    if (i == sel || focus == null) focus = row;
                }
                if (s.LocalAudio.Length == 0) list.Note(T("player.menu.none"));
            }
            return focus;
        }

        IPlayerItem Subtitles(PlaybackSession s)
        {
            var src = s.Source;
            list.Reset(T("player.tracks.subtitles"));
            IPlayerItem focus = null;
            if (src.SubtitleTracks.Count > 0)
            {
                focus = list.Choice(T("player.tracks.off"), s.Subtitle < 0, () => { Close(); host.PickSubtitle(-1); });
                for (int n = 0; n < src.SubtitleTracks.Count; n++)
                {
                    var tr = src.SubtitleTracks[n];
                    var label = PlayerText.Subtitle(tr, n + 1);
                    var row = list.Choice(host.SubtitleLoading(tr.Index) ? label + " · " + T("player.tracks.loading") : label,
                        tr.Index == s.Subtitle, () => { Close(); host.PickSubtitle(tr.Index); });
                    if (tr.Index == s.Subtitle) focus = row;
                }
            }
            else
            {
                int count = s.Count(TrackKind.Text);
                if (count == 0) list.Note(T("player.menu.no_subtitles"));
                else
                {
                    focus = list.Choice(T("player.tracks.off"), s.Subtitle < 0, () => { Close(); host.PickSubtitle(-1); });
                    for (int i = 0; i < count; i++)
                    {
                        int k = i;
                        var row = list.Choice(PlayerText.Local(s.Language(TrackKind.Text, k), k + 1), k == s.Subtitle, () => { Close(); host.PickSubtitle(k); });
                        if (k == s.Subtitle) focus = row;
                    }
                }
            }
            // Their look: only text subtitles (Navi draws them); a picture track is burnt into the video by the server.
            list.Section(T("player.subs.style"));
            // Above the rows (a note below them would never scroll into view: it takes no focus).
            bool burned = src.SubtitleTracks.FirstOrDefault(t => t.Index == s.Subtitle)?.Picture == true;
            list.Note(burned ? T("player.subs.picture_note") : T("player.subs.text_note"));
            var first = list.Value(T("player.subs.size"), () => PlayerText.SubtitleSize(Style.Size),
                d => SetStyle(new SubtitleStyle(Step(Config.SubtitleSizes, Style.Size, d), Style.Background, Style.Position)));
            list.Value(T("player.subs.background"), () => PlayerText.SubtitleBackground(Style.Background),
                d => SetStyle(new SubtitleStyle(Style.Size, Step(Config.SubtitleBackgrounds, Style.Background, d), Style.Position)));
            list.Value(T("player.subs.position"), () => PlayerText.SubtitlePosition(Style.Position),
                d => SetStyle(new SubtitleStyle(Style.Size, Style.Background, Step(Config.SubtitlePositions, Style.Position, d))));
            list.Value(T("player.subs.delay"), () => PlayerText.Delay(DelayMs), d =>
            {
                DelayMs = Math.Max(-MaxDelayMs, Math.Min(MaxDelayMs, DelayMs + d * DelayStepMs));
                host.SubtitlesChanged();
            });
            return focus ?? first;
        }

        /// <summary>The next (or previous, [d] −1) of [values] after [cur], going round.</summary>
        static string Step(IReadOnlyList<string> values, string cur, int d)
        {
            int i = Math.Max(0, values.ToList().IndexOf(cur));
            return values[((i + d) % values.Count + values.Count) % values.Count];
        }

        void SetStyle(SubtitleStyle s)
        {
            Style = s;
            // Saved as the default for every video (Einstellungen → Ansehen shows the same values).
            cfg.SubtitleSize = s.Size;
            cfg.SubtitleBackground = s.Background;
            cfg.SubtitlePosition = s.Position;
            host.SubtitlesChanged();
        }

        IPlayerItem QualityPanel(PlaybackSession s)
        {
            list.Reset(T("player.menu.quality"));
            long file = s.Source.Facts?.Bitrate ?? 0L;
            if (file > 0) list.Note(T("player.quality.file", PlayerText.Mbit(file)));
            IPlayerItem focus = null;
            foreach (var q in Navi.Core.Player.Quality.Options(file))
            {
                var row = list.Choice(PlayerText.QualityText(q), q == Quality, () => { Close(); ChooseQuality(q); });
                if (q == Quality || focus == null) focus = row;
            }
            return focus;
        }

        IPlayerItem SpeedPanel()
        {
            list.Reset(T("player.menu.speed"));
            if (speedRefused) list.Note(T("player.speed.refused"));
            IPlayerItem focus = null;
            foreach (var v in Navi.Core.Player.Speeds.All)
            {
                var row = list.Choice(PlayerText.Speed(v), v == Speed, () =>
                {
                    if (v == Speed) { Close(); return; }
                    if (ChooseSpeed(v)) Close(); else Show(Panel.Speed);
                });
                if (v == Speed) focus = row;
            }
            return focus;
        }

        IPlayerItem Picture()
        {
            list.Reset(T("player.menu.picture"));
            IPlayerItem focus = null;
            foreach (var f in Fits.All)
            {
                var row = list.Choice(PlayerText.FitText(f), f == Fit, () => { Close(); ChooseFit(f); });
                if (f == Fit) focus = row;
            }
            return focus;
        }

        // ---- choices (the panels' rows and the control API: docs/api.md → player) -------------------------------------

        /// <summary>"Qualität" [q] (<see cref="Navi.Core.Player.Quality"/>): a new stream when it differs.</summary>
        public void ChooseQuality(int q)
        {
            if (q != Quality) { Quality = q; host.PickQuality(q); }
        }

        /// <summary>"Geschwindigkeit" [v]; false when the platform refuses it (the panel says so the next time it opens).</summary>
        public bool ChooseSpeed(float v)
        {
            if (v == Speed) return true;
            if (!host.PickSpeed(v)) { speedRefused = true; return false; }
            Speed = v;
            speedRefused = false;
            return true;
        }

        /// <summary>"Bild" [f].</summary>
        public void ChooseFit(Fit f)
        {
            if (f != Fit) { Fit = f; host.PickFit(f); }
        }

        MenuCard Chapters(PlaybackSession s)
        {
            var src = s.Source;
            strip.Reset(T("player.menu.chapters"));
            long pos = s.Position();
            int now = 0;
            for (int i = 0; i < src.Chapters.Count; i++) if (src.Chapters[i].StartMs <= pos) now = i;
            for (int i = 0; i < src.Chapters.Count; i++)
            {
                var ch = src.Chapters[i];
                strip.Add(Card(ch.Name, TimeText.Duration(ch.StartMs), ch.Image, progress: -1f, current: i == now, () =>
                {
                    Close();
                    host.SeekTo(ch.StartMs);
                }));
            }
            strip.Near(now, LoadStill);
            return strip.Cards.Count > now ? strip.Cards[now] : null;
        }

        MenuCard Episodes(PlaybackSession s)
        {
            var src = s.Source;
            strip.Reset(src.SeasonNumber > 0 ? T("player.episodes.season", src.SeasonNumber) : T("player.menu.episodes"), T("player.episodes.loading"));
            var have = episodes;
            if (have != null) return FillEpisodes(have, src.ItemId);
            LoadEpisodes(src, l =>
            {
                if (Shown != Panel.Episodes) return;
                var c = FillEpisodes(l, src.ItemId);
                strip.Finish();
                if (c != null) strip.Focus(c);
            });
            return null;
        }

        MenuCard FillEpisodes(IReadOnlyList<MediaItem> items, string current)
        {
            if (items.Count == 0) { strip.Reset(T("player.menu.episodes"), T("player.episodes.none")); return null; }
            int now = 0;
            for (int i = 0; i < items.Count; i++) if (items[i].Id == current) { now = i; break; }
            for (int i = 0; i < items.Count; i++)
            {
                var e = items[i];
                var parts = new List<string>();
                if (e.EpisodeNumber > 0) parts.Add(T("player.episode.number", e.EpisodeNumber));
                if (e.Played) parts.Add(T("player.episode.watched"));
                else if (e.RemainingMinutes > 0 && e.Progress > 0f) parts.Add(T("player.episode.left", e.RemainingMinutes));
                else if (e.RuntimeMinutes > 0) parts.Add(T("player.episode.minutes", e.RuntimeMinutes));
                strip.Add(Card(e.Name, string.Join(" · ", parts), e.Image(ImageKind.Card, st.Ipx(MenuCard.CardW)),
                    progress: e.Played || e.Id == current ? -1f : e.Progress, current: e.Id == current, () =>
                    {
                        Close();
                        if (e.Id != current) host.Play(e);
                    }));
            }
            strip.Near(now, LoadStill);
            return strip.Cards[now];
        }

        /// <summary>The season's episodes (once per season, on a worker); [done] on the main thread, not after another item.</summary>
        void LoadEpisodes(PlaybackSource src, Action<IReadOnlyList<MediaItem>> done)
        {
            var series = src.SeriesId;
            if (series == null || loadingEpisodes) return;
            loadingEpisodes = true;
            var key = episodesOf;
            Task.Run(async () =>
            {
                IReadOnlyList<MediaItem> l;
                try { l = await lib.Episodes(series, src.SeasonId).ConfigureAwait(false) ?? new MediaItem[0]; }
                catch (Exception e) { Diag.Note("player: episodes " + PluginRegistry.Scrub(e.Message)); l = new MediaItem[0]; }
                Ui.Post(() =>
                {
                    loadingEpisodes = false;
                    if (key != episodesOf) return;
                    episodes = l;
                    done(l);
                });
            });
        }

        /// <summary>
        /// ⏮: the episode before the one that plays — in its season, else the last one of the season before (the whole
        /// series is asked only then). [done] gets null when there is none.
        /// </summary>
        public void PreviousEpisode(Action<MediaItem> done)
        {
            var src = host.Session()?.Source;
            if (src == null) return;
            var series = src.SeriesId;
            if (series == null) { done(null); return; }
            var have = episodes;
            var inSeason = have != null ? Navi.Core.Player.Episodes.Before(have, src.ItemId) : null;
            if (inSeason != null) { done(inSeason); return; }
            if (have == null)
            {
                LoadEpisodes(src, l =>
                {
                    var b = Navi.Core.Player.Episodes.Before(l, src.ItemId);
                    if (b != null) done(b); else WholeSeries(series, src.ItemId, done);
                });
                return;
            }
            WholeSeries(series, src.ItemId, done);
        }

        void WholeSeries(string series, string current, Action<MediaItem> done)
        {
            Task.Run(async () =>
            {
                IReadOnlyList<MediaItem> all;
                try { all = await lib.Episodes(series, null).ConfigureAwait(false) ?? new MediaItem[0]; }
                catch (Exception e) { Diag.Note("player: episodes " + PluginRegistry.Scrub(e.Message)); all = new MediaItem[0]; }
                Ui.Post(() => { if (host.Session()?.Source.ItemId == current) done(Navi.Core.Player.Episodes.Before(all, current)); });
            });
        }

        MenuCard Card(string title, string line, string image, float progress, bool current, Action pick)
        {
            var c = new MenuCard(st) { Image = image, OnClick = pick };
            c.Bind(title, line);
            c.Progress = progress;
            c.Current = current;
            c.OnFocus = () => strip.Near(strip.IndexOf(c), LoadStill);
            return c;
        }

        void LoadStill(MenuCard c)
        {
            var url = c.Image;
            if (url == null) return;
            var r = ImageCache.Load(url, st.Ipx(MenuCard.CardW), st.Ipx(MenuCard.CardH), false, f => { if (f != null && c.HasBody()) c.SetStill(f); });
            if (r != null) requests.Add(r);
        }

        void FillInfo()
        {
            var s = host.Session();
            if (s == null) return;
            long size = host.VideoSize();
            info.Show(T("player.info.title"), PlayerText.Info(s.Source, s.Audio, s.Subtitle, Speed, Quality,
                Fits.Width(size), Fits.Height(size), DeviceCaps.OutputNow));
            AlignAbove(info);
        }

        /// <summary>
        /// The minimal player (player_menu.png): a list or the info stands above its name in the bar's text row, inside the
        /// margins (Klar: at the right margin, where the panel placed itself).
        /// </summary>
        void AlignAbove(Tizen.NUI.BaseComponents.View v)
        {
            if (!st.Minimal || Shown == Panel.None) return;
            float x = Math.Max(st.Px(st.Margin), Math.Min(st.Px(st.Right) - v.SizeWidth, Bar.RowStart(ButtonOf(Shown))));
            v.PositionX = (int)x;
        }

        // ---- the remote's own keys -------------------------------------------------------------------------------------

        /// <summary>Captions key: subtitles off, or on again (the preferred language's track, else the first text track).</summary>
        public void ToggleSubtitles()
        {
            var s = host.Session();
            if (s == null) return;
            var tracks = s.Source.SubtitleTracks;
            if (s.Subtitle >= 0) { host.PickSubtitle(-1); return; }
            if (tracks.Count == 0) { Show(Panel.Subtitles); return; }
            var lang = cfg.SubtitleLanguage.Length > 0 ? cfg.SubtitleLanguage : Navi.Core.I18n.Language;
            var pick = tracks.FirstOrDefault(t => Langs.Same(t.Language, lang) && !t.Forced && !t.Picture)
                ?? tracks.FirstOrDefault(t => !t.Forced && !t.Picture) ?? tracks[0];
            host.PickSubtitle(pick.Index);
        }
    }
}
