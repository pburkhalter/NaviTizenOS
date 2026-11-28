using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Navi.Core.Util
{
    /// <summary>
    /// The one idle rule (Android's util/Idle.kt): <see cref="IdleMs"/> without a key, nothing polls or asks the network
    /// any more (the TV may show Navi all night). The app <see cref="Touch"/>es it on every key and when Navi comes to
    /// the front; pages, repositories and pollers ask <see cref="IsIdle()"/> and may wait for the next key with
    /// <see cref="OnWake"/>. UI thread (the time itself may be read anywhere).
    /// </summary>
    public static class Idle
    {
        public const long IdleMs = 10 * 60_000L;

        static readonly Stopwatch uptime = Stopwatch.StartNew();

        /// <summary>Monotonic milliseconds (Android's uptimeMillis); a check may replace it.</summary>
        public static Func<long> Clock { get; set; } = () => uptime.ElapsedMilliseconds;

        static long lastKeyAt = Clock();
        static readonly List<KeyValuePair<object, Action>> wakers = new List<KeyValuePair<object, Action>>(2);

        /// <summary>The time of the last key (or of Navi coming to the front).</summary>
        public static long LastKeyAt => Interlocked.Read(ref lastKeyAt);

        /// <summary>A key (or Navi in front): what waits for it (<see cref="OnWake"/>) runs once now, after an idle time.</summary>
        public static void Touch()
        {
            bool was = IsIdle();
            Interlocked.Exchange(ref lastKeyAt, Clock());
            if (was && wakers.Count > 0)
            {
                var due = wakers.ToList();
                wakers.Clear();
                foreach (var w in due) w.Value();
            }
        }

        /// <summary>No key for <see cref="IdleMs"/>.</summary>
        public static bool IsIdle() => IsIdle(IdleMs, Clock());

        /// <summary>No key for [ms] at [now] (<see cref="Clock"/>'s time).</summary>
        public static bool IsIdle(long ms, long now) => now - LastKeyAt > ms;

        /// <summary>No key for [ms].</summary>
        public static bool IsIdle(long ms) => IsIdle(ms, Clock());

        /// <summary>Runs [cb] once at the next key after an idle time ([owner] replaces its earlier wish; <see cref="Cancel"/> drops it).</summary>
        public static void OnWake(object owner, Action cb)
        {
            Cancel(owner);
            wakers.Add(new KeyValuePair<object, Action>(owner, cb));
        }

        public static void Cancel(object owner) => wakers.RemoveAll(w => ReferenceEquals(w.Key, owner));
    }
}
