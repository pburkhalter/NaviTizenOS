using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using static Check;

/// <summary>
/// TvControl (Android's system/TvControl.kt has no test of its own): the chosen TV plugin's calls, "cannot" as
/// <see cref="TvControl.Unavailable"/>, power on without a TV plugin (Navi runs on the TV), and the state's cache and
/// wait. A fake TV plugin and clock stand in; both are put back afterwards.
/// </summary>
static class TvControlChecks
{
    /// <summary>A TV plugin that records its calls and answers as told.</summary>
    sealed class FakeTv : TvRemoteBase
    {
        public bool Ready = true, CanPower = true, CanVolume = true;
        public Exception PowerFails;
        public TvState Answer = new TvState(true, "HDMI4", 12, false);
        public TaskCompletionSource<bool> Hold;
        public readonly List<string> Calls = new List<string>();
        public int Reads;

        public override string Id => "faketv";
        public override string Name => "Fake TV";
        public override PluginStatus Status() => new PluginStatus(Ready, Ready ? "paired" : "not paired");
        public override Task Keys(params string[] keys) { Calls.Add("keys " + string.Join(",", keys)); return Task.CompletedTask; }

        public override Task<bool> Power(bool on)
        {
            Calls.Add("power " + on);
            if (PowerFails != null) throw PowerFails;
            return Task.FromResult(CanPower);
        }

        public override Task<bool> SetVolume(int level) { Calls.Add("volume " + level); return Task.FromResult(CanVolume); }
        public override Task<bool> StepVolume(int delta) { Calls.Add("step " + delta); return Task.FromResult(CanVolume); }
        public override Task<bool> SetMuted(bool muted) { Calls.Add("mute " + muted); return Task.FromResult(CanVolume); }

        public override async Task<TvState> State()
        {
            Interlocked.Increment(ref Reads);
            if (Hold != null) await Hold.Task;
            return Answer;
        }
    }

    static async Task RunAsync()
    {
        var remote = TvControl.Remote;
        var clock = TvControl.Clock;
        long now = 1_000_000;
        try
        {
            TvControl.Clock = () => now;
            ITvRemote chosen = null;
            TvControl.Remote = () => chosen;

            // No TV plugin: Navi runs on the TV, so it is on; everything else cannot be done.
            Eq("The TV is on.", await TvControl.Power(true), "tv on without a plugin");
            await Unavailable(() => TvControl.Power(false), "tv off without a plugin");
            await Unavailable(() => TvControl.SetVolume(20), "volume without a plugin");
            var unknown = await TvControl.State(0, 500);
            True(unknown.Power == null && unknown.Input == null && unknown.Volume == null && unknown.Muted == null, "state unknown without a plugin");

            // A plugin that is not paired counts as none.
            var tv = new FakeTv { Ready = false };
            chosen = tv;
            await Unavailable(() => TvControl.SetMuted(true), "an unpaired TV cannot mute");
            Eq(0, tv.Calls.Count, "nothing sent to an unpaired TV");

            tv.Ready = true;
            Eq("The TV is switching on.", await TvControl.Power(true), "tv on");
            Eq("The TV goes to standby.", await TvControl.Power(false), "tv off");
            Eq("Volume 30.", await TvControl.SetVolume(30), "volume");
            Eq("Volume +2.", await TvControl.StepVolume(2), "volume up");
            Eq("Volume -3.", await TvControl.StepVolume(-3), "volume down");
            Eq("Muted.", await TvControl.SetMuted(true), "mute");
            Eq("Unmuted.", await TvControl.SetMuted(false), "unmute");
            Eq("power True|power False|volume 30|step 2|step -3|mute True|mute False", string.Join("|", tv.Calls), "the plugin's calls");

            tv.CanPower = false;
            tv.CanVolume = false;
            await Unavailable(() => TvControl.Power(true), "a plugin that cannot switch on");
            await Unavailable(() => TvControl.Power(false), "a plugin that cannot switch off");
            await Unavailable(() => TvControl.StepVolume(1), "a plugin without volume");
            tv.PowerFails = new IOException("refused");
            await Throws(() => TvControl.Power(true), "Fake TV: refused", "a failed switch-on names the plugin");
            tv.PowerFails = null;

            // The state: one read, then from memory within maxAge; a change forgets it.
            var s = await TvControl.State(5000, 1000);
            Eq("HDMI4", s.Input, "state read");
            Eq(1, tv.Reads, "one read");
            now += 3000;
            await TvControl.State(5000, 1000);
            Eq(1, tv.Reads, "from memory within maxAge");
            now += 3000;
            await TvControl.State(5000, 1000);
            Eq(2, tv.Reads, "read again after maxAge");
            tv.CanVolume = true;
            await TvControl.SetVolume(10);
            await TvControl.State(5000, 1000);
            Eq(3, tv.Reads, "a change forgets the state");

            // A slow TV: the last answer stands after the wait, one read at a time, the next call gets the new answer.
            tv.Hold = new TaskCompletionSource<bool>();
            tv.Answer = new TvState(true, "HDMI3", 12, false);
            now += 60_000;
            Eq("HDMI4", (await TvControl.State(5000, 50)).Input, "the last answer while the TV is slow");
            Eq("HDMI4", (await TvControl.State(5000, 50)).Input, "still the last one");
            Eq(4, tv.Reads, "one read at a time");
            tv.Hold.SetResult(true);
            for (int i = 0; i < 100; i++)
            {
                if ((await TvControl.State(5000, 0)).Input == "HDMI3") break;
                await Task.Delay(10);
            }
            Eq("HDMI3", (await TvControl.State(5000, 1000)).Input, "the new answer once it arrived");
            tv.Hold = null;
        }
        finally
        {
            TvControl.Remote = remote;
            TvControl.Clock = clock;
        }
    }

    static async Task Unavailable(Func<Task> f, string what)
    {
        try { await f(); Fail(what + ": no exception"); }
        catch (TvControl.Unavailable) { Pass(); }
        catch (Exception e) { Fail(what + ": " + e.GetType().Name + " " + e.Message); }
    }
}
