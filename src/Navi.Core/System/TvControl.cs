using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

// Namespace Navi.Core, not Navi.Core.System: that would hide the framework's System inside Navi.Core.
namespace Navi.Core
{
    /// <summary>
    /// The TV's power, volume and state for the control API (port of Android's system/TvControl.kt; docs/api.md → TV): the
    /// chosen TV plugin's local API (<see cref="ITvRemote"/>: Samsung IP Control). Android falls back to HDMI-CEC from the
    /// box to switch the TV on; here Navi runs on the TV itself, so a TV that answers is on. Android's tv.powerOffBox (the
    /// box's standby) is the box's own. Any thread; network.
    /// </summary>
    public static class TvControl
    {
        /// <summary>It cannot be done with what is set up (no TV plugin, a plugin without that call): the API answers 409.</summary>
        public sealed class Unavailable : Exception
        {
            public Unavailable(string message) : base(message) { }
        }

        static readonly TvState UnknownState = new TvState(null, null, null, null);
        static readonly object sync = new object();
        static volatile TvState cached;
        static long cachedAt;
        static Task<TvState> reading;

        /// <summary>The chosen TV plugin (the checks replace it).</summary>
        public static Func<ITvRemote> Remote { get; set; } = PluginRegistry.Tv;

        /// <summary>A monotonic clock in ms (the checks replace it).</summary>
        public static Func<long> Clock { get; set; } = () => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

        /// <summary>The chosen TV plugin when it is set up, else null.</summary>
        static ITvRemote Tv()
        {
            var t = Remote();
            return t != null && t.Status().Ready ? t : null;
        }

        static ITvRemote NeedTv() => Tv() ?? throw new Unavailable("No TV is paired (Einstellungen → Dienste & Zugänge, or the setup wizard's TV step).");

        public static async Task<string> Power(bool on)
        {
            try { return on ? await PowerOn().ConfigureAwait(false) : await PowerOff().ConfigureAwait(false); }
            finally { Forget(); }
        }

        static async Task<string> PowerOn()
        {
            var t = Tv();
            // No TV plugin: "the TV" is the one Navi runs on, and it is on (Android wakes it over HDMI-CEC from the box).
            if (t == null) return "The TV is on.";
            bool done;
            try { done = await t.Power(true).ConfigureAwait(false); }
            catch (Exception e) when (!(e is Unavailable)) { throw new IOException(t.Name + ": " + e.Message); }
            if (!done) throw new Unavailable(t.Name + " cannot switch the TV on.");
            return "The TV is switching on.";
        }

        static async Task<string> PowerOff()
        {
            var t = NeedTv();
            if (!await t.Power(false).ConfigureAwait(false)) throw new Unavailable(t.Name + " cannot switch the TV off.");
            return "The TV goes to standby.";
        }

        public static async Task<string> SetVolume(int level)
        {
            var t = NeedTv();
            try { if (!await t.SetVolume(level).ConfigureAwait(false)) throw new Unavailable(t.Name + " cannot set the volume."); }
            finally { Forget(); }
            return "Volume " + level + ".";
        }

        public static async Task<string> StepVolume(int delta)
        {
            var t = NeedTv();
            try { if (!await t.StepVolume(delta).ConfigureAwait(false)) throw new Unavailable(t.Name + " cannot change the volume."); }
            finally { Forget(); }
            return "Volume " + (delta > 0 ? "+" : "") + delta + ".";
        }

        public static async Task<string> SetMuted(bool muted)
        {
            var t = NeedTv();
            try { if (!await t.SetMuted(muted).ConfigureAwait(false)) throw new Unavailable(t.Name + " cannot mute."); }
            finally { Forget(); }
            return muted ? "Muted." : "Unmuted.";
        }

        /// <summary>
        /// What the TV tells (every field null when unknown or no TV plugin is set up): an answer at most [maxAgeMs] old,
        /// else a new read that is waited for at most [waitMs] (one at a time; a TV in standby takes its connect timeout),
        /// after which the last answer stands while the read finishes for the next call.
        /// </summary>
        public static async Task<TvState> State(long maxAgeMs, long waitMs)
        {
            var c = cached;
            if (c != null && maxAgeMs > 0 && Clock() - System.Threading.Interlocked.Read(ref cachedAt) <= maxAgeMs) return c;
            Task<TvState> f;
            lock (sync)
            {
                if (reading == null || reading.IsCompleted) reading = Task.Run(Read);
                f = reading;
            }
            var done = await Task.WhenAny(f, Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, waitMs)))).ConfigureAwait(false);
            if (done != f || f.IsFaulted || f.IsCanceled) return cached ?? UnknownState;
            return f.Result;
        }

        static async Task<TvState> Read()
        {
            var t = Tv();
            TvState s = UnknownState;
            if (t != null)
                try { s = await t.State().ConfigureAwait(false) ?? UnknownState; }
                catch (Exception) { s = UnknownState; }
            cached = s;
            System.Threading.Interlocked.Exchange(ref cachedAt, Clock());
            return s;
        }

        /// <summary>A change was sent: the next <see cref="State"/> reads again.</summary>
        static void Forget() => System.Threading.Interlocked.Exchange(ref cachedAt, long.MinValue / 2);
    }
}
