using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Navi.Core;
using Tizen.Multimedia;

namespace Navi
{
    /// <summary>
    /// Navi's own UI sounds (the Android app's WAVs, 48 kHz mono 16-bit) with the Android settings (config "sound"):
    /// effects on/off and volume (default on, 20 %), the focus tick (default off), the fairy's call (on, at most every
    /// 10 minutes, never while she is switched off). One audio thread with one long-lived AudioPlayback plays them. The samples are scaled once at load
    /// by each sound's gain and again into fixed buffers whenever the volume changed (no allocation per sound).
    /// Requests within 20 ms are merged and the most important wins; the tick is rate-limited. A write blocks for the
    /// sound's length (the call is 1.25 s); what was asked for meanwhile is dropped when older than 300 ms.
    /// </summary>
    static class Sounds
    {
        /// <summary>Default volumes in % (owner): effects 20, background music 10.</summary>
        public const int EffectsDefault = 20, MusicDefault = 10;

        static readonly Dictionary<string, int> Prio = new Dictionary<string, int>
        {
            ["tick"] = 0, ["select"] = 1, ["fairy_in"] = 2, ["fairy_out"] = 2, ["back"] = 3, ["page"] = 3,
            ["message"] = 5, ["fairy_call"] = 5,
        };
        static readonly Dictionary<string, float> Gain = new Dictionary<string, float>
        {
            ["tick"] = 0.45f, ["select"] = 0.85f, ["page"] = 0.9f, ["back"] = 0.8f, ["fairy_in"] = 0.7f, ["fairy_out"] = 0.85f,
            ["fairy_call"] = 0.8f, ["message"] = 0.85f,
        };

        // Settings (config "sound"); read on any thread, written on the UI thread.
        public static volatile bool EffectsOn = true, TickOn, CallOn = true, MusicOn;
        /// <summary>Einstellungen → Aussehen → Fee zeigen (config fairy.enabled): her voice belongs to her.</summary>
        public static volatile bool FairyOn = true;
        public static volatile int Volume = EffectsDefault, MusicVolume = MusicDefault;

        /// <summary>Per sound: PCM with its gain (source) and the buffer played (source × volume). Audio thread only after load.</summary>
        static volatile Dictionary<string, (short[] src, byte[] outp)> ready;
        static int scaledFor = -1;
        /// <summary>Requests with their time: one played after a long sound (the 1.25 s call) only while still fresh.</summary>
        static readonly BlockingCollection<(string name, int at)> queue = new BlockingCollection<(string, int)>(16);
        static long lastTick, lastCall = -1;

        /// <summary>Once the plugins are up: the saved settings (defaults like Android when not set).</summary>
        public static void LoadSettings(Config c)
        {
            if (c == null) return;
            EffectsOn = c.SoundEffects;
            TickOn = c.SoundTick;
            CallOn = c.SoundCall;
            MusicOn = c.Music;
            Volume = c.SoundVolume;
            MusicVolume = c.MusicVolume;
            FairyOn = c.FairyEnabled;
        }

        public static void Load()
        {
            var map = new Dictionary<string, (short[], byte[])>();
            foreach (var n in Prio.Keys)
            {
                try
                {
                    var b = File.ReadAllBytes(Ui.Res("sounds/" + n + ".wav"));
                    int data = FindData(b);
                    float g = Gain[n];
                    var src = new short[(b.Length - data) / 2];
                    for (int i = 0; i < src.Length; i++)
                    {
                        int v = (short)(b[data + 2 * i] | (b[data + 2 * i + 1] << 8));
                        src[i] = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, v * g));
                    }
                    map[n] = (src, new byte[src.Length * 2]);
                }
                catch (Exception e) { Diag.Note("sound " + n + ": " + e.Message); }
            }
            ready = map;
            new Thread(Loop) { IsBackground = true, Name = "sounds" }.Start();
        }

        static int FindData(byte[] b)
        {
            for (int i = 12; i < b.Length - 8; i++)
                if (b[i] == 'd' && b[i + 1] == 'a' && b[i + 2] == 't' && b[i + 3] == 'a') return i + 8;
            return 44;
        }

        /// <summary>Plays [name] (merged with other requests in the same moment; the most important wins).</summary>
        public static void Play(string name)
        {
            if (!EffectsOn || ready == null || !ready.ContainsKey(name)) return;
            if (name == "tick")
            {
                if (!TickOn) return;
                long now = Environment.TickCount;
                if (now - Interlocked.Read(ref lastTick) < 90) return;
                Interlocked.Exchange(ref lastTick, now);
            }
            queue.TryAdd((name, Environment.TickCount));
        }

        static readonly object greetLock = new object();
        static bool voiceLoaded, greetPending;

        /// <summary>The fairy arrived at Navi's start (Android's greet): her call now, or once her voice and the settings are loaded.</summary>
        public static void Greet()
        {
            lock (greetLock) if (!voiceLoaded) { greetPending = true; return; }
            Call(force: true);
        }

        /// <summary>Her voice and the settings are loaded (the start's worker): a greeting asked for before comes now.</summary>
        public static void VoiceLoaded()
        {
            bool greet;
            lock (greetLock) { voiceLoaded = true; greet = greetPending; greetPending = false; }
            if (greet) Call(force: true);
        }

        /// <summary>
        /// The fairy's call (a wordless chirp): at most every 10 minutes unless [force] (the start, the settings preview);
        /// never while the fairy is switched off (Einstellungen → Aussehen → Fee zeigen).
        /// </summary>
        public static void Call(bool force = false)
        {
            if (!CallOn || !FairyOn) return;
            long now = Environment.TickCount;
            long last = Interlocked.Read(ref lastCall);
            if (!force && last >= 0 && now - last < 10 * 60_000L) return;
            Interlocked.Exchange(ref lastCall, now);
            Play("fairy_call");
        }

        /// <summary>Scales every sound into its play buffer for the current volume (only after a change).</summary>
        static void Rescale(int volume)
        {
            float v = volume / 100f;
            foreach (var kv in ready)
            {
                var (src, outp) = kv.Value;
                for (int i = 0; i < src.Length; i++)
                {
                    int s = (int)(src[i] * v);
                    outp[2 * i] = (byte)(s & 0xff);
                    outp[2 * i + 1] = (byte)((s >> 8) & 0xff);
                }
            }
            scaledFor = volume;
        }

        /// <summary>
        /// The sound thread: one AudioPlayback, made ahead. A failing write or a player that cannot be made (audio not ready
        /// yet at App Booting) does not end the thread: the player is made again for a later sound, after a pause that grows
        /// (1 s, 2 s … 64 s at most 60 s) while it keeps failing; the sounds in between are skipped. One note per failing run.
        /// </summary>
        static void Loop()
        {
            AudioPlayback player = null;
            int failures = 0;
            long retryAt = 0;
            void Failed(string what, Exception e)
            {
                failures++;
                if (failures == 1) Diag.Note("sound: " + what + " " + e.GetType().Name + " " + e.Message);
                try { player?.Unprepare(); player?.Dispose(); } catch { }
                player = null;
                retryAt = Environment.TickCount + Math.Min(60_000, 1000 << Math.Min(failures - 1, 6));
            }
            // Made ahead, so the first sound does not wait for it.
            try { player = new AudioPlayback(48000, AudioChannel.Mono, AudioSampleType.S16Le); player.Prepare(); }
            catch (Exception e) { Failed("player", e); }
            while (true)
            {
                string name = null;
                try
                {
                    var (first, at) = queue.Take();
                    name = first;
                    // Asked for while a long sound played (writes block for its length): too late now, skip it.
                    if (Environment.TickCount - at > 300) continue;
                    Thread.Sleep(20); // merge what arrives in the same moment; the most important wins
                    while (queue.TryTake(out var more)) if (Prio[more.name] >= Prio[name]) name = more.name;
                    int vol = Volume;
                    if (vol <= 0) continue;
                    if (player == null)
                    {
                        if (Environment.TickCount - retryAt < 0) continue; // still in the pause after a failure
                        player = new AudioPlayback(48000, AudioChannel.Mono, AudioSampleType.S16Le);
                        player.Prepare();
                    }
                    if (vol != scaledFor) Rescale(vol);
                    // Android's log line (dlog): which sound at which level, the timeline of what was heard.
                    Diag.Log("play " + name + " " + (vol / 100f * Gain[name]).ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                    player.Write(ready[name].outp);
                    failures = 0;
                }
                catch (Exception e) { Failed(name ?? "", e); }
            }
        }
    }
}
