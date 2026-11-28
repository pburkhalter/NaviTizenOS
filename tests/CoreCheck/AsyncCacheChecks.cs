using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Navi.Core.Content;
using static Check;

/// <summary>Android's AsyncCacheTest: the repositories' cache with a hand-moved clock; requests run when the check says so ([work]), answers inline.</summary>
static class AsyncCacheChecks
{
    sealed class Bench
    {
        public long Now = 1_000;
        public readonly Queue<Action> Work = new Queue<Action>();
        public readonly AsyncCache Cache;
        public int Asked;

        public Bench() { Cache = new AsyncCache("test", ttlMs: 100, max: 3, main: a => a(), clock: () => Now); }

        public void Get(string key, List<string> into, string value = "v", bool fail = false, bool force = false) =>
            Cache.Get<string>(key, v => into.Add(v), () =>
            {
                Asked++;
                if (fail) throw new InvalidOperationException("down");
                return Task.FromResult(value);
            }, force, a => Work.Enqueue(a));

        public void RunAll() { while (Work.Count > 0) Work.Dequeue()(); }
    }

    static string L(List<string> l) => string.Join(",", l.ConvertAll(x => x ?? "null"));

    static void Run()
    {
        {
            // aFreshAnswerComesAtOnceWithoutAskingAgain
            var b = new Bench();
            var got = new List<string>();
            b.Get("a", got, "one");
            Eq(0, got.Count, "cache: nothing before the request ran");
            b.RunAll();
            Eq("one", L(got), "cache: the answer");
            b.Now += 99;
            b.Get("a", got, "two");
            Eq("one,one", L(got), "cache: a fresh answer at once");
            Eq(1, b.Asked, "cache: asked once");
            True(b.Cache.Fresh("a"), "cache: fresh");
        }
        {
            // anOldAnswerIsAskedAgainAndForceAsksAlways
            var b = new Bench();
            var got = new List<string>();
            b.Get("a", got, "one"); b.RunAll();
            b.Now += 100;
            Eq(false, b.Cache.Fresh("a"), "cache: ran out");
            b.Get("a", got, "two"); b.RunAll();
            b.Get("a", got, "three", force: true); b.RunAll();
            Eq("one,two,three", L(got), "cache: asked again, force always");
            Eq(3, b.Asked, "cache: three requests");
        }
        {
            // callersOfAKeyUnderWayShareOneRequest
            var b = new Bench();
            List<string> first = new List<string>(), second = new List<string>();
            b.Get("a", first, "one");
            b.Get("a", second, "other");
            Eq(1, b.Work.Count, "cache: one request under way");
            b.RunAll();
            Eq("one", L(first), "cache: the first caller");
            Eq("one", L(second), "cache: the second caller gets the same answer");
            Eq(1, b.Asked, "cache: one request per key");
        }
        {
            // aFailureAnswersNullIsNotCachedAndKeepsTheLastAnswer
            var b = new Bench();
            var got = new List<string>();
            b.Get("a", got, "one"); b.RunAll();
            b.Now += 100;
            b.Get("a", got, fail: true); b.RunAll();
            Eq("one,null", L(got), "cache: a failure answers null");
            Eq("one", b.Cache.Last<string>("a"), "cache: the last answer stays");
            // Not cached: the next call asks again.
            b.Get("a", got, "two"); b.RunAll();
            Eq(3, b.Asked, "cache: a failure is not cached");
        }
        {
            // anAnswerAskedBeforeADropIsHandedOnButNotCached
            var b = new Bench();
            var got = new List<string>();
            b.Get("a", got, "before");
            b.Cache.Drop();
            b.RunAll();
            Eq("before", L(got), "cache: handed on after a drop");
            Eq(null, b.Cache.Last<string>("a"), "cache: but not cached");
            b.Get("a", got, "after"); b.RunAll();
            Eq("before,after", L(got), "cache: asked again");
        }
        {
            // theLeastUsedAnswerGoesFirst
            var b = new Bench();
            var got = new List<string>();
            foreach (var k in new[] { "a", "b", "c" }) { b.Get(k, got, k); b.RunAll(); }
            b.Get("a", got); // a used again: b is now the least used
            b.Get("d", got, "d"); b.RunAll();
            Eq(null, b.Cache.Last<string>("b"), "cache: the least used went");
            Eq("a", b.Cache.Last<string>("a"), "cache: the one used again stays");
            Eq("d", b.Cache.Last<string>("d"), "cache: the new one is kept");
        }
        {
            // aDropByKeyForgetsOnlyThoseAnswers
            var b = new Bench();
            var got = new List<string>();
            foreach (var k in new[] { "details:1", "details:2", "rows" }) { b.Get(k, got, k); b.RunAll(); }
            b.Cache.Drop(k => k.StartsWith("details:", StringComparison.Ordinal));
            Eq(null, b.Cache.Last<string>("details:1"), "cache: dropped by key 1");
            Eq(null, b.Cache.Last<string>("details:2"), "cache: dropped by key 2");
            Eq("rows", b.Cache.Last<string>("rows"), "cache: the others stay");
        }
        {
            // A value type: a failure is its default (MusicRepo's counts use int?).
            var c = new AsyncCache("test", 100, 3, a => a(), () => 0);
            int? n = 5;
            c.Get<int?>("n", v => n = v, () => throw new InvalidOperationException("down"), executor: a => a());
            Eq(null, n, "cache: a failed int? is null");
        }
        {
            // Tizen: why the last request failed, in the page's words; an answer clears it.
            var b = new Bench();
            var got = new List<string>();
            b.Cache.Get<string>("a", v => got.Add(v), () => Task.FromException<string>(new System.IO.IOException("Am Fernseher abgelehnt")), executor: a => a());
            Eq("Am Fernseher abgelehnt", b.Cache.LastError, "cache: the failure's words");
            b.Get("a", got, "one"); b.RunAll();
            Eq(null, b.Cache.LastError, "cache: an answer clears them");
        }
        {
            // Tizen: a request that does not answer in time: its callers get the failure ("no answer in time"), a later caller
            // asks anew, and the late answer is still cached.
            var main = new System.Collections.Concurrent.ConcurrentQueue<Action>();
            var c = new AsyncCache("test", 100_000, 3, main.Enqueue, () => 1_000, limitMs: 50);
            var late = new TaskCompletionSource<string>();
            var got = new List<string>();
            c.Get<string>("a", v => got.Add(v ?? "null"), () => late.Task);
            bool Pump(Func<bool> until)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 3000) { while (main.TryDequeue(out var a)) a(); if (until()) return true; System.Threading.Thread.Sleep(2); }
                return false;
            }
            True(Pump(() => got.Count == 1), "cache: the limit answers the callers");
            Eq("null", L(got), "cache: as a failure");
            Eq(Navi.Core.Strings.T("net.timeout"), c.LastError, "cache: no answer in time");
            int asked = 0;
            c.Get<string>("a", v => got.Add(v ?? "null"), () => { asked++; return Task.FromResult("new"); }, executor: a => a());
            True(Pump(() => got.Count == 2), "cache: a later caller");
            Eq(1, asked, "cache: asks anew");
            late.SetResult("late");
            Pump(() => c.Last<string>("a") == "late");
            Eq("late", c.Last<string>("a"), "cache: the late answer is cached");
            Eq("null,new", L(got), "cache: the first callers are not told twice");
        }
    }
}
