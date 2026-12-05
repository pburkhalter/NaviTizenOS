using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Tizen.NUI.BaseComponents;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Util;

namespace Navi
{
    // The app's life cycle (Android's MainActivity.onPause/onResume/onDestroy): the start's warm-up (the fairy waits for it),
    // pause and resume, the player, installed apps, the background service.
    partial class App
    {
        // ---- the start's warm-up; the fairy waits for it ---------------------------------------------------------------

        /// <summary>Start loaded → the pages built ahead → (the fairy waiting) calm; with the fairy off too (<see cref="StartWarmup"/>).</summary>
        StartWarmup warmup;
        /// <summary>What her arrival brings: the start's call (<see cref="Sounds.Greet"/>) or a return's (<see cref="Sounds.Call"/>).</summary>
        bool greetOnArrival, callOnArrival;

        /// <summary>
        /// Start shows but still loads its cards (a cold start, or a return while they reload): the warm-up runs (nothing is
        /// built ahead until Start is loaded, also with the fairy off), and the fairy (when on) waits outside the picture
        /// until it is calm. Keys work meanwhile but do not bring her; another page releases her.
        /// </summary>
        void WarmUpStart()
        {
            if (nav == null || Current != nav.Start) return;
            if (warmup.Begin(nav.Start, fairyWaits: fairy.FairyOn)) fairy.Held = fairy.FairyOn;
        }

        /// <summary>The warm-up ended: she flies in from the side, her call with her (only while Navi is in front).</summary>
        void WarmedUp(string why)
        {
            AppsAfterStart();
            if (!fairy.Held) return;
            fairy.Held = false; // behind another app her frames rest until Navi is in front (FairyLoop.Resume)
            bool greet = greetOnArrival, call = callOnArrival;
            greetOnArrival = callOnArrival = false;
            if (!visible) return;
            if (greet) Sounds.Greet(); else if (call) Sounds.Call();
        }

        /// <summary>This TV's music app (Spotify's id) is looked up once, after the first warm-up (or a moment after the start without one).</summary>
        bool appsFollowed;

        /// <summary>Once the start is calm: the TV's app list (the cold start answered from the last run's, Apps.StartCalm), this TV's music app.</summary>
        void AppsAfterStart()
        {
            if (appsFollowed) return;
            appsFollowed = true;
            Apps.StartCalm();
            Apps.FollowTvApps();
        }

        // ---- life cycle -------------------------------------------------------------------------------------------------

        public void Pause()
        {
            visible = false;
            EndHold(); // its key's up may never come
            Playback.PlayerScreen.Live?.Stop(); // another app in front: playback ends (and is reported) here
            fairyLoop.Pause();
            warmup?.Stopped(); // calm is measured again at the resume (a calm moment behind another app says nothing)
            pump?.Stop();
            ticker?.Stop();
            prebuilder?.Pause();
            Music.Stop();
            DevTools.Detach();
            // The page hides (its polling stops); the service keeps the API.
            nav?.Stopped();
            Trim();
            pausedAt = Math.Max(1L, Idle.Clock());
            Ui.PauseLater(true); // calm steps (disposals, binds) wait for the resume
            WriteUiState();
            Task.Run(FlushConfig);
            PluginRegistry.PauseWatch(); // no looks at config.json/secrets.json behind another app
            Glow.Remember(dataDir); // for the next start's Glow.Warm
            Diag.Note("paused");
        }

        /// <summary>
        /// Navi is in front again (also right after the start). Only the page that really shows runs OnShow, with the
        /// background of now (no 3 s crossfade from the one left behind).
        /// </summary>
        public void Resume()
        {
            visible = true;
            bool longAway = pausedAt != 0 && Idle.Clock() - pausedAt >= DropSparesAfterMs;
            pausedAt = 0;
            Idle.Touch();
            pump?.Start();
            PluginRegistry.ResumeWatch(); // one look at once for what the service wrote meanwhile
            DevTools.Attach(); // Einstellungen → System → Entwicklung (the performance overlay while it is on)
            // The player still shows (it outlived a pause): the app's layers keep resting under it (its end brings them back).
            bool player = Playback.PlayerScreen.Active;
            if (!player)
            {
                WarmUpStart(); // Start reloads its cards: the warm-up (a warm return with Start loaded: nothing changes)
                warmup?.Resumed();
                fairyLoop.Resume();
                if (nav != null)
                {
                    ticker.Start();
                    prebuilder.Resume();
                    if (longAway) DropAhead();
                    BuildAheadAgain();
                    background.Load(fade: false);
                    nav.Started();
                    if (Current == nav.Start) Music.OnStart();
                    AskProfile();
                }
                // Back from the player or another app: progress, "Weiterschauen" and the next episode are asked again.
                MediaRepo.AfterPlayback();
                // The fairy greets when Navi comes back to the front (at most every 10 minutes), with her arrival while she waits.
                if (fairy.Held) callOnArrival = true; else Sounds.Call();
            }
            else fairyLoop.Resume(); // held by the player: no frames until it ends
            Ui.PauseLater(false);
            WriteUiState();
            CheckPairing();
            Diag.Note("resumed");
            // A playback the API asked for while Navi was behind it opens now.
            var play = deferredPlay;
            deferredPlay = null;
            if (play != null && Idle.Clock() - deferredPlayAt < DeferredPlayMs) play();
        }

        /// <summary>Every page's views built ahead go (disposed in calm steps); <see cref="BuildAheadAgain"/> makes them again.</summary>
        void DropAhead()
        {
            foreach (var s in nav.Pages) s.DropAhead();
            Diag.Note("ahead: dropped after " + DropSparesAfterMs / 60_000 + "+ min behind another app");
        }

        /// <summary>The app ends (Exit, the TV's task manager): the service must not think Navi is shown.</summary>
        public void Terminate()
        {
            uiState.Final(UiStateJson(running: false)); // the process ends right after
            FlushConfig();
        }

        /// <summary>A config change still waiting for its write goes to the disk now (the process may end).</summary>
        static void FlushConfig()
        {
            try { if (PluginRegistry.Ready) PluginRegistry.Config.Flush(); }
            catch (Exception e) { Diag.Note("config flush: " + e.Message); }
        }

        /// <summary>
        /// Navi went behind another app (or the player): every page's pictures go but Start's, and every background but the
        /// shown one and Start's, so coming back to Start stays instant; the repositories' answers go too (Android drops
        /// them when the box runs short of memory behind another app: a Tizen app gets no such level while it waits in the
        /// background). Pages load and ask again when they show. The views built ahead stay (they hold no pictures): after
        /// a film the next details open at once, and after a short round trip every page too; after a long one
        /// (<see cref="DropSparesAfterMs"/>) they go at the return and are built again in idle time.
        /// </summary>
        void Trim()
        {
            if (nav == null) return;
            int before = bgView.CachedCount;
            foreach (var s in nav.Pages)
                if (s != nav.Start) s.DropPictures();
            background.Trim(nav.Start);
            MediaRepo.Trim();
            MusicRepo.Trim();
            LiveTvRepo.Trim();
            RequestsRepo.Trim();
            Diag.Note($"trim: backgrounds {before} → {bgView.CachedCount}, data caches dropped");
        }

        // ---- the player ------------------------------------------------------------------------------------------------

        /// <summary>
        /// Navi's video player (<see cref="Playback.PlayerScreen"/>) lies over the app in a layer of its own, the TV's video
        /// plane under the window's transparent background (the player sets it). While it shows, the app rests as behind
        /// another app (Android stops MainActivity under its PlayerActivity): pages, chrome and fairy hidden and still,
        /// prebuilding and the ticker paused, pictures trimmed. When it ends they come back, and the page shows again
        /// (what was played is asked anew).
        /// </summary>
        void AttachPlayer()
        {
            Playback.PlayerScreen.Rest = on =>
            {
                if (on)
                {
                    Music.Stop();
                    root.Hide();
                    fairyLoop.Hold(true); // hides her too
                    ticker?.Stop();
                    prebuilder?.Pause();
                    nav?.Stopped();
                    Trim();
                    WriteUiState();
                    return;
                }
                root.Show();
                Idle.Touch();
                fairyLoop.Hold(false);
                if (visible && nav != null)
                {
                    ticker.Start();
                    prebuilder.Resume();
                    background.Load(fade: false);
                    nav.Started();
                    // After a film on Start its music comes back (as after another app, Resume).
                    if (Current == nav.Start) Music.OnStart();
                }
                MediaRepo.AfterPlayback();
                WriteUiState();
            };
            // The TV's facts for the player's decoder tables, read ahead (Android warms its caps 5 s after the start).
            MainTimer.After(5000, Playback.PlayerScreen.Warm);
        }

        // ---- installed apps -------------------------------------------------------------------------------------------

        /// <summary>Apps installed, removed or updated while Navi lives for weeks: the app lists refresh (Android's package receiver).</summary>
        void ListenToPackages()
        {
            void Changed(object s, Tizen.Applications.PackageManagerEventArgs e)
            {
                if (e.State != Tizen.Applications.PackageEventState.Completed) return;
                Ui.Post(Apps.Changed);
            }
            try
            {
                Tizen.Applications.PackageManager.InstallProgressChanged += Changed;
                Tizen.Applications.PackageManager.UninstallProgressChanged += Changed;
                Tizen.Applications.PackageManager.UpdateProgressChanged += Changed;
            }
            catch (Exception e) { Diag.Note("packages: " + e.Message); }
        }

        // ---- the background service (API: its commands arrive in Commands) --------------------------------------------

        /// <summary>Shows the oldest open pairing request (read from secrets.json on a worker thread) on its own page.</summary>
        internal void CheckPairing()
        {
            Task.Run(async () =>
            {
                await Services.Ready;
                List<ApiStore.PairRequest> open;
                try { open = ApiStore.PendingPairs(); }
                catch (Exception e) { Diag.Note("pair: " + e.Message); return; }
                if (open.Count == 0) return;
                Ui.Post(() =>
                {
                    if (nav == null || Current is IPairPage p && p.Busy) return;
                    Open(Routes.Pair(open[0].Id));
                });
            });
        }

        /// <summary>
        /// ui.json for the service (navi_get_state, "in front?"; the player's short state as it started, for when the UI does
        /// not answer): written when it changed, off the UI thread.
        /// </summary>
        void WriteUiState() => uiState?.Write(UiStateJson(running: true));

        /// <summary>What ui.json holds changed without a focus move (the wizard's step for the phone page).</summary>
        public void UiStateChanged() => WriteUiState();

        /// <summary>[v]'s description changed without a key (data arriving under the focus): the state follows if it is focused.</summary>
        public void DescriptionChanged(View v)
        {
            if (focused != null && focused.View == v) WriteUiState();
        }

        string UiStateJson(bool running)
        {
            string text = "";
            try { text = Ui.Description(focused?.View); } catch { }
            var page = Current;
            return Json.Write(new Dictionary<string, object>
            {
                ["running"] = running, ["visible"] = running && visible, ["screen"] = page?.Key ?? "", ["focused"] = text,
                ["player"] = running ? Playback.PlayerScreen.Live?.Remote.State(brief: true) : null,
                // The wizard's step while it shows (the phone page names it, <see cref="Core.Api.Setup.TvStep"/>).
                ["setup"] = running && visible ? (page as WizardScreen)?.PhoneStep?.ToJson() : null,
            });
        }
    }
}
