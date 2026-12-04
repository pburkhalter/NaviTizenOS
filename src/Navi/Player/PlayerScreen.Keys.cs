using System;
using Navi.Core.Player;

namespace Navi.Playback
{
    // The player's keys and controls: the remote, play, pause, seek, and the control API's commands.
    partial class PlayerScreen
    {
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
    }
}
