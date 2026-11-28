using System;
using System.Threading;
using Navi.Core;
using Navi.Core.Content;
using Tizen.Multimedia;

namespace Navi
{
    /// <summary>
    /// Quiet background music on Start, off by default (like the Android app's Music): the owner's song "Waldlicht"
    /// (res/sounds/music.m4a, made by the owner), or an own file uploaded on the phone page (<see cref="Navi.Core.Api.MusicFile"/>, in
    /// the data folder; it wins). Plays only while Navi is in front and shows Start, never while the
    /// music service plays somewhere (Spotify on any device; checked before starting and every 20 s). Starts after 1 s
    /// with a 2 s fade-in to the configured volume, fades out in 0.4 s when leaving Start or pausing and then releases
    /// the player; stops after 3 minutes without a key. One worker thread owns the Tizen.Multimedia.Player, so the UI
    /// thread only sets flags and never waits for the media framework.
    /// </summary>
    static class Music
    {
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static volatile bool wanted;
        static long lastKey = Environment.TickCount;
        static Thread worker;

        /// <summary>Start shown while Navi is in front: play if enabled. UI thread.</summary>
        public static void OnStart()
        {
            Interlocked.Exchange(ref lastKey, Environment.TickCount);
            if (!Sounds.MusicOn || wanted) return;
            wanted = true;
            if (worker == null)
            {
                worker = new Thread(Loop) { IsBackground = true, Name = "music" };
                worker.Start();
            }
            wake.Set();
        }

        public static void OnKey() => Interlocked.Exchange(ref lastKey, Environment.TickCount);

        /// <summary>Left Start, paused, switched off: fade out and release.</summary>
        public static void Stop()
        {
            if (!wanted) return;
            wanted = false;
            wake.Set();
        }

        /// <summary>The slider moved: a playing song follows at once.</summary>
        public static void VolumeChanged() => wake.Set();

        static void Loop()
        {
            Player p = null;
            float cur = 0f;
            long checkedAt = 0;
            while (true)
            {
                try
                {
                    if (!wanted)
                    {
                        if (p != null)
                        {
                            Fade(p, ref cur, 0f, 400, () => wanted);
                            if (wanted) continue; // back on Start during the fade: keep playing
                            Release(ref p);
                            cur = 0f;
                            Diag.Note("music: stopped");
                        }
                        wake.WaitOne();
                        continue;
                    }
                    if (p == null)
                    {
                        wake.WaitOne(1000); // after 1 s, like Android: a quick look at Start plays nothing
                        if (!wanted) continue;
                        if (Elsewhere()) { Diag.Note("music: the music service plays, staying quiet"); wanted = false; continue; }
                        if (!wanted) continue;
                        p = Begin();
                        if (p == null) { wanted = false; continue; }
                        checkedAt = Environment.TickCount;
                        Fade(p, ref cur, Sounds.MusicVolume / 100f, 2000, () => !wanted);
                        continue;
                    }
                    // Playing: follow the volume; stop after 3 minutes without a key or when other music starts.
                    wake.WaitOne(1000);
                    if (!wanted) continue;
                    float target = Sounds.MusicVolume / 100f;
                    if (Math.Abs(target - cur) > 0.001f) { cur = target; p.Volume = cur; }
                    long now = Environment.TickCount;
                    if (now - Interlocked.Read(ref lastKey) > 3 * 60_000L) { Diag.Note("music: 3 min without a key"); wanted = false; continue; }
                    if (now - checkedAt > 20_000)
                    {
                        checkedAt = now;
                        if (Elsewhere()) { Diag.Note("music: other music started"); wanted = false; }
                    }
                }
                catch (Exception e)
                {
                    Diag.Note("music: " + e.GetType().Name + " " + e.Message);
                    wanted = false;
                    Release(ref p);
                    cur = 0f;
                }
            }
        }

        static Player Begin()
        {
            var p = new Player();
            try
            {
                // An own uploaded file wins; otherwise the owner's song "Waldlicht" (asked at every start: the phone page may
                // have changed it meanwhile).
                var file = Navi.Core.Api.MusicFile.File(Tizen.Applications.Application.Current.DirectoryInfo.Data) ?? Ui.Res("sounds/music.m4a");
                p.SetSource(new MediaUriSource(file));
                p.IsLooping = true;
                p.Volume = 0f;
                // Another app's playback or a resource conflict interrupts ours: stop (like Android's audio focus loss).
                p.PlaybackInterrupted += (s, e) => { Diag.Note("music: interrupted (" + e.Reason + ")"); wanted = false; wake.Set(); };
                p.ErrorOccurred += (s, e) => { Diag.Note("music: error " + e.Error); wanted = false; wake.Set(); };
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (!p.PrepareAsync().Wait(10_000)) throw new TimeoutException("prepare");
                if (!wanted) { Release(ref p); return null; }
                p.Start();
                Diag.Note($"music: start at {Sounds.MusicVolume} % (prepared in {sw.ElapsedMilliseconds} ms)");
                return p;
            }
            catch (Exception e)
            {
                Diag.Note("music: " + e.GetBaseException().GetType().Name + " " + e.GetBaseException().Message);
                Release(ref p);
                return null;
            }
        }

        /// <summary>Changes the volume in 40 ms steps; stops early when [abort] says so.</summary>
        static void Fade(Player p, ref float cur, float target, int ms, Func<bool> abort)
        {
            float from = cur;
            int steps = Math.Max(1, ms / 40);
            for (int i = 1; i <= steps; i++)
            {
                if (abort()) return;
                cur = from + (target - from) * i / steps;
                p.Volume = Math.Max(0f, Math.Min(1f, cur));
                Thread.Sleep(40);
            }
        }

        static void Release(ref Player p)
        {
            if (p == null) return;
            try { if (p.State == PlayerState.Playing || p.State == PlayerState.Paused) p.Stop(); } catch { }
            try { if (p.State != PlayerState.Idle) p.Unprepare(); } catch { }
            try { p.Dispose(); } catch { }
            p = null;
        }

        /// <summary>
        /// Music plays on any ready service, on any device of its account (the pages' rule, <see cref="MusicRepo.PlayingBlocking"/>;
        /// Android's Sounds). Network; worker thread.
        /// </summary>
        static bool Elsewhere()
        {
            try
            {
                if (!Services.Ready.Wait(3000)) return false;
                var t = MusicRepo.PlayingBlocking();
                return t.Wait(6000) && t.Result;
            }
            catch { return false; }
        }
    }
}
