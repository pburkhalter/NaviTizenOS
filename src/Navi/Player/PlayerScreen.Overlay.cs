using System;
using Navi.Core;
using Navi.Core.Player;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Playback
{
    // The player's overlay: its views, the tracks, the menu, the intro and next episode, „Schaust du noch?“.
    partial class PlayerScreen
    {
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
            if (dialog) ui.Ends(CurrentPos(), session?.DurationMs ?? 0L);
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
            // The minimal player's time and end time (texts change once a minute).
            ui.Ends(CurrentPos(), session?.DurationMs ?? 0L);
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
            posterFile = null;
            var v = ui.Poster;
            posterFade?.Stop();
            posterRequest?.Cancel();
            posterRequest = null;
            v.ResourceUrl = "";
            if (url == null) { v.Hide(); return; }
            v.Opacity = ui.Softened ? PlayerOverlay.SoftAlpha : PosterAlpha;
            v.Show();
            int w = ui.St.Ipx(Style.CanvasW) / PosterScale, h = ui.St.Ipx(Style.CanvasH) / PosterScale;
            posterRequest = Playback.Poster.Load(url, w, h, f =>
            {
                posterRequest = null;
                if (posterUrl != url || session?.FirstFrame == true || finished || f == null || !v.HasBody()) return;
                posterFile = f;
                Ui.SetPicture(v, f, w, h, null, fill: true);
                // The minimal resume question asked before the picture came: its still now.
                if (state == State.Dialog && ui.Softened) ui.Dialog.Picture(f, session != null && session.DurationMs > 0 ? (float)session.StartAt / session.DurationMs : 0f);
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
            ui.Soften(false, PosterAlpha);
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
    }
}
