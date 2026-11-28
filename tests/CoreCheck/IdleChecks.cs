using Navi.Core.Util;
using static Check;

/// <summary>The one idle rule (Android's util/Idle.kt has no test): idle after 10 min, wakers once at the next key.</summary>
static class IdleChecks
{
    static void Run()
    {
        var clock = Idle.Clock;
        long now = 1_000_000;
        Idle.Clock = () => now;
        try
        {
            Idle.Touch();
            Eq(false, Idle.IsIdle(), "a key: not idle");
            now += Idle.IdleMs;
            Eq(false, Idle.IsIdle(), "exactly 10 min: not yet");
            now += 1;
            Eq(true, Idle.IsIdle(), "over 10 min: idle");
            Eq(true, Idle.IsIdle(5000), "idle for a shorter time too");
            Eq(false, Idle.IsIdle(Idle.IdleMs, Idle.LastKeyAt + 10), "at a given time");

            object a = new object(), b = new object();
            int woke = 0, wokeB = 0, early = 0;
            Idle.OnWake(a, () => early++);
            Idle.OnWake(a, () => woke++);
            Idle.OnWake(b, () => wokeB++);
            Idle.Cancel(b);
            Idle.Touch();
            Eq(1, woke, "the wish runs at the next key after the idle time");
            Eq(0, early, "an owner's later wish replaces its earlier one");
            Eq(0, wokeB, "a cancelled wish never runs");
            Idle.Touch();
            Eq(1, woke, "once");
            Idle.OnWake(a, () => woke++);
            now += 1000;
            Idle.Touch();
            Eq(1, woke, "a key before the idle time runs nothing");
            now += Idle.IdleMs + 1;
            Idle.Touch();
            Eq(2, woke, "kept until the next idle time ends");
        }
        finally { Idle.Clock = clock; Idle.Touch(); }
    }
}
