using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Navi.Core
{
    /// <summary>
    /// Shared worker threads and the main thread's queue (the port of Android's core/Bg.kt). Core code awaits its network
    /// calls (async, ConfigureAwait(false)); what must run on the main thread goes through <see cref="Post"/>: in the UI
    /// app that is <c>Ui.Post</c> (set at start with <see cref="SetMain"/>), in the background service and on the Mac a
    /// serial dispatcher thread of its own.
    /// </summary>
    public static class Bg
    {
        /// <summary>Blocking work (decoding, a library without async I/O): three low-priority threads, in order.</summary>
        public static readonly TaskFactory Io = new TaskFactory(new Workers("navi-io", 3));

        /// <summary>Setup flows and other long waits (minutes): own threads, so they never block <see cref="Io"/>.</summary>
        public static readonly TaskFactory Flows = new TaskFactory(TaskCreationOptions.LongRunning, TaskContinuationOptions.None);

        static Action<Action> main;

        /// <summary>The process's main-thread queue (once at start; the UI app: Ui.Post).</summary>
        public static void SetMain(Action<Action> post) => main = post;

        /// <summary>Runs [a] on the main thread, later.</summary>
        public static void Post(Action a) => (main ?? (main = Dispatcher.Instance.Post))(a);

        /// <summary>
        /// Runs [block] on the main thread and waits for the result (≤ 3 s). Never call from the main thread. On a timeout
        /// the block is dropped if it has not started yet, so a caller told "failed" does not see it happen later anyway.
        /// </summary>
        public static T OnMain<T>(Func<T> block)
        {
            int state = 0; // 0 queued, 1 running, 2 dropped
            T result = default;
            Exception error = null;
            // Not disposed: a block that started just before the timeout still sets it.
            var done = new ManualResetEventSlim();
            Post(() =>
            {
                if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
                try { result = block(); }
                catch (Exception e) { error = e; }
                finally { done.Set(); }
            });
            if (!done.Wait(3000))
            {
                // Dropped unless it started meanwhile; either way the caller is told it failed (Android: FutureTask.get timed out).
                Interlocked.CompareExchange(ref state, 2, 0);
                throw new TimeoutException("main thread busy");
            }
            if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            return result;
        }

        /// <summary>One serial thread (the service's and the Mac's main thread).</summary>
        sealed class Dispatcher
        {
            public static readonly Dispatcher Instance = new Dispatcher();
            readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();

            Dispatcher() => new Thread(Loop) { IsBackground = true, Name = "navi-main" }.Start();

            public void Post(Action a) => queue.Add(a);

            void Loop()
            {
                foreach (var a in queue.GetConsumingEnumerable())
                {
                    try { a(); }
                    catch (Exception e) { System.Diagnostics.Debug.WriteLine("navi-main: " + e.Message); }
                }
            }
        }

        /// <summary>
        /// A fixed number of low-priority background threads that run queued tasks in order; like Java's fixed pool, a
        /// thread starts with a task while fewer than [count] run (none before the first task).
        /// </summary>
        sealed class Workers : TaskScheduler
        {
            readonly BlockingCollection<Task> queue = new BlockingCollection<Task>();
            readonly string name;
            readonly int count;
            int started;

            public Workers(string name, int count) { this.name = name; this.count = count; }

            void Loop()
            {
                foreach (var t in queue.GetConsumingEnumerable()) TryExecuteTask(t);
            }

            protected override void QueueTask(Task task)
            {
                queue.Add(task);
                if (Volatile.Read(ref started) < count && Interlocked.Increment(ref started) <= count)
                    new Thread(Loop) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal }.Start();
            }

            protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

            protected override IEnumerable<Task> GetScheduledTasks() => queue.ToArray();

            public override int MaximumConcurrencyLevel => count;
        }
    }
}
