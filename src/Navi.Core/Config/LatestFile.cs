using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Navi.Core
{
    /// <summary>
    /// A file of which only the newest state matters and that changes often (ui.json, the UI's page and focus for the
    /// service: every focus move): written off the caller's thread, at most once per [gapMs] (a burst ends in one write of
    /// its newest state), one write at a time, and without forcing it to the disk (a temporary file and a rename: never
    /// half a file, but no flash write and journal wait per key on the TV). The same state again writes nothing.
    /// <see cref="Final"/> (the process ends) writes durably and synchronously, and nothing after it. Any thread.
    /// </summary>
    public sealed class LatestFile
    {
        readonly string path;
        readonly int gapMs;
        readonly Action<string> log;
        readonly object gate = new object(), file = new object();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        /// <summary>The newest state asked for (written, or on its way).</summary>
        string pending, last = "";
        bool busy, closed;
        long lastWriteAt = long.MinValue / 2;
        int writes;

        public LatestFile(string path, int gapMs = 250, Action<string> log = null)
        {
            this.path = path; this.gapMs = gapMs; this.log = log;
        }

        /// <summary>How many times the file was written (for the checks).</summary>
        public int Writes => System.Threading.Volatile.Read(ref writes);

        /// <summary>Writes [text] soon unless it is what the file holds (or will hold) already.</summary>
        public void Write(string text)
        {
            lock (gate)
            {
                if (closed || text == last) return;
                last = text;
                pending = text;
                if (busy) return;
                busy = true;
            }
            Task.Run(Drain);
        }

        async Task Drain()
        {
            while (true)
            {
                long wait = System.Threading.Interlocked.Read(ref lastWriteAt) + gapMs - clock.ElapsedMilliseconds;
                if (wait > 0) await Task.Delay((int)wait).ConfigureAwait(false);
                string text;
                lock (gate)
                {
                    text = pending;
                    pending = null;
                    if (text == null || closed) { busy = false; return; }
                }
                lock (file)
                {
                    lock (gate) if (closed) { busy = false; return; }
                    Save(text, durable: false);
                }
            }
        }

        /// <summary>The last state (the process ends right after): written now and durably, nothing after it.</summary>
        public void Final(string text)
        {
            lock (gate)
            {
                closed = true;
                pending = null;
                last = text;
            }
            lock (file) Save(text, durable: true);
        }

        void Save(string text, bool durable)
        {
            try
            {
                FileSync.Write(path, text, durable);
                System.Threading.Interlocked.Increment(ref writes);
            }
            catch (Exception e) { log?.Invoke(System.IO.Path.GetFileName(path) + ": " + e.Message); }
            System.Threading.Interlocked.Exchange(ref lastWriteAt, clock.ElapsedMilliseconds);
        }
    }
}
