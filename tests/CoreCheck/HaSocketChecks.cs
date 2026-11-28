using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.HomeAssistant;
using static Check;
using static HaFixtures;

/// <summary>
/// Android's HaSocketTest: the shared connection against a scripted Home Assistant (message shapes of
/// homeassistant/components/websocket_api). Each case has its own socket; a case that throws fails alone.
/// </summary>
static class HaSocketChecks
{
    const string Url = "ws://ha.test:8123/api/websocket";
    const string Token = "test-token";
    const string AOn = @"{""a"":{""light.a"":{""s"":""on"",""a"":{""brightness"":255,""supported_color_modes"":[""brightness""],""color_mode"":""brightness"",""friendly_name"":""A""},""c"":""01J1"",""lc"":1.0}}}";

    /// <summary>One connection: what Navi sends lands in [sent]; <see cref="Push"/> is what Home Assistant says.</summary>
    sealed class FakeWire : IHaWire
    {
        static readonly string Eof = new string('\0', 1);
        readonly BlockingCollection<string> toClient = new BlockingCollection<string>();
        readonly BlockingCollection<Dictionary<string, object>> sent = new BlockingCollection<Dictionary<string, object>>();
        volatile bool closed;
        public bool Closed => closed;

        /// <summary>The next message of this type waits in <see cref="Send"/> (setting [Sending]) until [ReleaseSend].</summary>
        public volatile string HoldSend;
        public readonly ManualResetEventSlim Sending = new ManualResetEventSlim(), ReleaseSend = new ManualResetEventSlim();

        /// <summary><see cref="Close"/> waits (setting [Closing]) until [ReleaseClose].</summary>
        public volatile bool HoldClose;
        public readonly ManualResetEventSlim Closing = new ManualResetEventSlim(), ReleaseClose = new ManualResetEventSlim();

        public void Push(string s) => toClient.Add(s);

        /// <summary>Home Assistant drops the connection.</summary>
        public void Drop() => toClient.Add(Eof);

        public void Send(string text)
        {
            if (closed) throw new IOException("closed");
            var m = (Dictionary<string, object>)Json.Parse(text);
            if (HoldSend != null && m.Str("type") == HoldSend)
            {
                HoldSend = null;
                Sending.Set();
                ReleaseSend.Wait(3000);
            }
            sent.Add(m);
        }

        public string Read(int timeoutMs)
        {
            if (closed) throw new IOException("closed");
            if (!toClient.TryTake(out var m, timeoutMs)) throw new SocketTimeoutException("nothing within " + timeoutMs + " ms");
            if (ReferenceEquals(m, Eof)) throw new IOException("closed by peer");
            return m;
        }

        public void Close()
        {
            if (!closed) { closed = true; toClient.Add(Eof); }
            if (HoldClose) { HoldClose = false; Closing.Set(); ReleaseClose.Wait(3000); }
        }

        /// <summary>The next message Navi sent; <c>get_config</c> (asked once, at any point) is answered on the way.</summary>
        public Dictionary<string, object> Next(int waitMs = 3000)
        {
            while (true)
            {
                if (!sent.TryTake(out var m, waitMs)) return null;
                if (m.Str("type") == "get_config") { Result(m, @"{""unit_system"":{""temperature"":""°C"",""length"":""km""},""version"":""2026.11.2""}"); continue; }
                return m;
            }
        }

        public Dictionary<string, object> Expect(string type)
        {
            var m = Next() ?? throw new Exception("nothing sent, expected " + type);
            if (m.Str("type") != type) throw new Exception("sent " + m.Str("type") + ", expected " + type);
            return m;
        }

        public void Result(Dictionary<string, object> to, string result = "null") =>
            Push(@"{""id"":" + to.Int("id") + @",""type"":""result"",""success"":true,""result"":" + result + "}");

        public void Event(Dictionary<string, object> to, string ev) => Push(@"{""id"":" + to.Int("id") + @",""type"":""event"",""event"":" + ev + "}");

        public void Handshake()
        {
            var auth = Expect("auth");
            if (auth.Str("access_token") != Token) throw new Exception("wrong token");
            Push(@"{""type"":""auth_ok"",""ha_version"":""2026.11.2""}");
        }
    }

    /// <summary>The connections one socket opens, counted.</summary>
    sealed class Rig
    {
        readonly BlockingCollection<FakeWire> wires = new BlockingCollection<FakeWire>();
        int opens;
        public int Opens => Volatile.Read(ref opens);
        /// <summary>An address other than <see cref="Url"/> the socket opened (checked on the case's thread).</summary>
        public volatile string WrongUrl;

        public static EntityState Mapper(string id, IReadOnlyDictionary<string, RawState> raws) =>
            raws.TryGetValue(id, out var r) ? HaStates.Map(id, r, HaStates.MembersOn(id, r, raws)) : null;

        IHaWire Open(HaSocket.Endpoint ep)
        {
            if (ep.Url != Url) WrongUrl = ep.Url;
            Interlocked.Increment(ref opens);
            var w = new FakeWire();
            w.Push(@"{""type"":""auth_required"",""ha_version"":""2026.11.2""}");
            wires.Add(w);
            return w;
        }

        public HaSocket Socket(long lingerMs = 30_000, long idlePingMs = 50_000, long pongMs = 15_000, long watchLingerMs = 200, long backoffMs = 20,
            Func<string, IReadOnlyDictionary<string, RawState>, EntityState> map = null) =>
            new HaSocket(() => new HaSocket.Endpoint(Url, Token), Open, map ?? Mapper,
                new HaSocket.Timing(readMs: 30, lingerMs: lingerMs, watchLingerMs: watchLingerMs, idlePingMs: idlePingMs, pongMs: pongMs, backoffMs: _ => backoffMs));

        public FakeWire NextWire() => wires.TryTake(out var w, 3000) ? w : throw new Exception("no connection opened");
    }

    static EntityState Take(BlockingCollection<EntityState> q) => q.TryTake(out var s, 3000) ? s : throw new Exception("nothing pushed");

    static bool Nothing(BlockingCollection<EntityState> q, int ms) => !q.TryTake(out _, ms);

    static void WaitUntil(string what, Func<bool> cond)
    {
        var end = DateTime.UtcNow.AddSeconds(3);
        while (!cond())
        {
            if (DateTime.UtcNow > end) throw new Exception("timeout: " + what);
            Thread.Sleep(10);
        }
    }

    static T Get<T>(Task<T> t)
    {
        if (!((IAsyncResult)t).AsyncWaitHandle.WaitOne(3000)) throw new Exception("no result in 3 s");
        return t.GetAwaiter().GetResult();
    }

    static List<string> Ids(Dictionary<string, object> sub) => sub.Arr("entity_ids").Strings();

    static void Case(string name, Action<Rig> body)
    {
        var rig = new Rig();
        try { body(rig); }
        catch (Exception e) { Fail("HaSocket " + name + ": " + e.Message); }
        True(rig.WrongUrl == null, "HaSocket " + name + ": opened " + Url);
    }

    static void Run()
    {
        Case("watchPushesStatesAndOnlyWhatChanges", WatchPushesStatesAndOnlyWhatChanges);
        Case("aPageShownAgainReusesTheSocket", APageShownAgainReusesTheSocket);
        Case("closingOnItsOwnIsNoFailedAttempt", ClosingOnItsOwnIsNoFailedAttempt);
        Case("aSubscriptionPostedWhileItsWatchClosesEnds", ASubscriptionPostedWhileItsWatchClosesEnds);
        Case("anEntityDeletedWhileDisconnectedBecomesUnavailable", AnEntityDeletedWhileDisconnectedBecomesUnavailable);
        Case("reconnectSubscribesAgainAndPushesOnlyChanges", ReconnectSubscribesAgainAndPushesOnlyChanges);
        Case("lightGroupWaitsForItsMembers", LightGroupWaitsForItsMembers);
        Case("snapshotIsOneShortSubscriptionAndTheSocketLingers", SnapshotIsOneShortSubscriptionAndTheSocketLingers);
        Case("lingerEnds", LingerEnds);
        Case("refusedTokenIsNotRetried", RefusedTokenIsNotRetried);
        Case("callSendsTogetherAndKeepsTheOrder", CallSendsTogetherAndKeepsTheOrder);
        Case("openWatchesAnswerWithoutNetwork", OpenWatchesAnswerWithoutNetwork);
        Case("aBrokenEntityDoesNotBreakTheConnection", ABrokenEntityDoesNotBreakTheConnection);
        Case("quietConnectionIsPingedAndReplacedWithoutPong", QuietConnectionIsPingedAndReplacedWithoutPong);
        Case("failuresReadInTheUiLanguage", FailuresReadInTheUiLanguage);
    }

    /// <summary>Tizen: a socket failure reaches the status views worded by <see cref="Errors.Text"/>, never as English.</summary>
    static void FailuresReadInTheUiLanguage(Rig x)
    {
        var s = x.Socket();
        var t = s.Snapshot(new[] { "light.a" }, 150);
        var w = x.NextWire();
        w.Handshake();
        w.Expect("subscribe_entities"); // and no answer
        try { Get(t); Fail("HaSocket wording: no answer"); }
        catch (Exception e) { Eq(Strings.T("net.timeout"), Errors.Text(e), "HaSocket wording: no answer = a timeout"); }

        var unset = new HaSocket(() => null, _ => throw new Exception("no endpoint, no connection"), Rig.Mapper,
            new HaSocket.Timing(readMs: 30, lingerMs: 100, watchLingerMs: 100, idlePingMs: 50_000, pongMs: 15_000, backoffMs: _ => 20));
        try { Get(unset.Snapshot(new[] { "light.a" }, 500)); Fail("HaSocket wording: not set up"); }
        catch (Exception e) { Eq(Strings.T("homeassistant.status.no_token"), Errors.Text(e), "HaSocket wording: not set up"); }
    }

    static void WatchPushesStatesAndOnlyWhatChanges(Rig x)
    {
        var s = x.Socket();
        var got = new BlockingCollection<EntityState>();
        var h = s.Watch(new[] { "switch.b", "light.a" }, got.Add);
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        Seq(new[] { "light.a", "switch.b" }, Ids(sub), "HaSocket watch: sorted ids");
        w.Result(sub);
        w.Event(sub, @"{""a"":{""light.a"":{""s"":""on"",""a"":{""brightness"":255,""supported_color_modes"":[""brightness""],""color_mode"":""brightness"",""friendly_name"":""A""},""c"":""01J1"",""lc"":1.0},
            ""switch.b"":{""s"":""off"",""a"":{""friendly_name"":""B""},""c"":""01J2"",""lc"":1.0}}}");
        var first = new[] { Take(got), Take(got) }.ToDictionary(e => e.Id);
        Eq(100, first["light.a"].Level, "HaSocket watch: first light");
        Eq("off", first["switch.b"].Display, "HaSocket watch: first switch");

        w.Event(sub, @"{""c"":{""light.a"":{""+"":{""lu"":2.0,""c"":""01J3""}}}}"); // nothing Navi shows
        w.Event(sub, @"{""c"":{""light.a"":{""+"":{""a"":{""brightness"":128},""lu"":3.0,""c"":""01J4""}}}}");
        var second = Take(got);
        Eq("light.a", second.Id, "HaSocket watch: the change");
        Eq(50, second.Level, "HaSocket watch: the new level");
        True(Nothing(got, 150), "HaSocket watch: only what changes");

        True(s.Connected, "HaSocket watch: connected");
        h.Dispose();
        Eq(sub.Int("id"), w.Expect("unsubscribe_events").Int("subscription"), "HaSocket watch: unsubscribed");
        True(s.Connected && !w.Closed, "HaSocket watch: lingers after the last watch");
        WaitUntil("closed after the linger", () => w.Closed && !s.Connected);
        Pass();
    }

    static void APageShownAgainReusesTheSocket(Rig x)
    {
        var s = x.Socket(watchLingerMs: 2_000);
        var h = s.Watch(new[] { "light.a" }, _ => { });
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, AOn);
        h.Dispose(); // the page is hidden …
        var h2 = s.Watch(new[] { "light.a" }, _ => { }); // … and shown again (the view stack does both on every push and pop)
        Eq(sub.Int("id"), w.Expect("unsubscribe_events").Int("subscription"), "HaSocket page again: unsubscribed");
        var sub2 = w.Expect("subscribe_entities");
        w.Result(sub2);
        w.Event(sub2, AOn);
        WaitUntil("ready", () => s.Cached(new[] { "light.a" }) != null);
        Eq(1, x.Opens, "HaSocket page again: one connection");
        True(!w.Closed, "HaSocket page again: still open");
        h2.Dispose();
    }

    static void ClosingOnItsOwnIsNoFailedAttempt(Rig x)
    {
        var s = x.Socket(lingerMs: 50, backoffMs: 10_000);
        var f = s.Snapshot(new[] { "light.a" }, 3000);
        var w = x.NextWire();
        w.HoldClose = true;
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, AOn);
        Get(f);
        True(w.Closing.Wait(3000), "HaSocket own close: the socket thread closes after the linger");
        True(!s.Connected, "HaSocket own close: decided together with the close");
        var got = new BlockingCollection<EntityState>();
        var h2 = s.Watch(new[] { "light.a" }, got.Add); // a page opens right then
        w.ReleaseClose.Set();
        var w2 = x.NextWire(); // at once: a backoff would wait 10 s
        w2.Handshake();
        var sub2 = w2.Expect("subscribe_entities");
        w2.Result(sub2);
        w2.Event(sub2, AOn);
        Eq("100%", Take(got).Display, "HaSocket own close: the new page's state");
        h2.Dispose();
    }

    static void ASubscriptionPostedWhileItsWatchClosesEnds(Rig x)
    {
        var s = x.Socket();
        var h = s.Watch(new[] { "light.a" }, _ => { });
        var w = x.NextWire();
        w.HoldSend = "subscribe_entities";
        w.Handshake();
        True(w.Sending.Wait(3000), "HaSocket close while posting: the socket thread is posting the subscription"); // …
        h.Dispose(); // … while the page closes its watch
        w.ReleaseSend.Set();
        var sub = w.Expect("subscribe_entities");
        Eq(sub.Int("id"), w.Expect("unsubscribe_events").Int("subscription"), "HaSocket close while posting: unsubscribed");
    }

    static void AnEntityDeletedWhileDisconnectedBecomesUnavailable(Rig x)
    {
        var s = x.Socket();
        var got = new BlockingCollection<EntityState>();
        var h = s.Watch(new[] { "light.a", "switch.b" }, got.Add);
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, @"{""a"":{""light.a"":{""s"":""on"",""a"":{""brightness"":255,""supported_color_modes"":[""brightness""],""color_mode"":""brightness"",""friendly_name"":""A""},""c"":""01J1"",""lc"":1.0},
            ""switch.b"":{""s"":""on"",""a"":{""friendly_name"":""B""},""c"":""01J2"",""lc"":1.0}}}");
        Set(new[] { "light.a", "switch.b" }, new[] { Take(got).Id, Take(got).Id }, "HaSocket deleted: both pushed");
        w.Drop();
        var w2 = x.NextWire();
        w2.Handshake();
        var sub2 = w2.Expect("subscribe_entities");
        w2.Result(sub2);
        w2.Event(sub2, AOn); // switch.b was deleted meanwhile; light.a is unchanged
        var gone = Take(got);
        Eq("switch.b", gone.Id, "HaSocket deleted: pushed");
        True(!gone.Available, "HaSocket deleted: unavailable");
        True(Nothing(got, 100), "HaSocket deleted: nothing else");
        h.Dispose();
    }

    static void ReconnectSubscribesAgainAndPushesOnlyChanges(Rig x)
    {
        var s = x.Socket();
        var got = new BlockingCollection<EntityState>();
        var h = s.Watch(new[] { "light.a" }, got.Add);
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, AOn);
        Eq("100%", Take(got).Display, "HaSocket reconnect: first state");

        w.Drop();
        var w2 = x.NextWire();
        w2.Handshake();
        var sub2 = w2.Expect("subscribe_entities");
        Seq(new[] { "light.a" }, Ids(sub2), "HaSocket reconnect: subscribed again");
        True(sub2.Int("id") > sub.Int("id"), "HaSocket reconnect: ids keep increasing");
        w2.Result(sub2);
        w2.Event(sub2, AOn); // unchanged after the gap: not pushed again
        w2.Event(sub2, @"{""c"":{""light.a"":{""+"":{""s"":""off"",""a"":{""brightness"":null,""color_mode"":null},""lc"":5.0}}}}");
        var off = Take(got);
        Eq("off", off.Display, "HaSocket reconnect: the change");
        Eq(0, off.Level, "HaSocket reconnect: level 0");
        True(Nothing(got, 100), "HaSocket reconnect: nothing else");
        Eq(2, x.Opens, "HaSocket reconnect: two connections");
        h.Dispose();
    }

    static void LightGroupWaitsForItsMembers(Rig x)
    {
        var s = x.Socket();
        var got = new BlockingCollection<EntityState>();
        var h = s.Watch(new[] { "light.group" }, got.Add);
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, @"{""a"":{""light.group"":{""s"":""on"",""a"":{""entity_id"":[""light.m1"",""light.m2""],""brightness"":255,""supported_color_modes"":[""brightness""],""friendly_name"":""G""},""c"":""01J1"",""lc"":1.0}}}");
        var members = w.Expect("subscribe_entities");
        Seq(new[] { "light.m1", "light.m2" }, Ids(members), "HaSocket group: members subscribed");
        True(Nothing(got, 150), "HaSocket group: held until the members are known");
        w.Result(members);
        w.Event(members, @"{""a"":{""light.m1"":{""s"":""on"",""a"":{},""c"":""01J2"",""lc"":1.0},""light.m2"":{""s"":""off"",""a"":{},""c"":""01J3"",""lc"":1.0}}}");
        Eq("1 on", Take(got).Display, "HaSocket group: one on");
        w.Event(members, @"{""c"":{""light.m2"":{""+"":{""s"":""on"",""lc"":2.0}}}}");
        var two = Take(got);
        Eq("light.group", two.Id, "HaSocket group: the group is pushed");
        Eq("2 on", two.Display, "HaSocket group: two on");
        h.Dispose();
    }

    static void SnapshotIsOneShortSubscriptionAndTheSocketLingers(Rig x)
    {
        var s = x.Socket();
        var f = s.Snapshot(new[] { "switch.b" }, 3000);
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, @"{""a"":{""switch.b"":{""s"":""on"",""a"":{""friendly_name"":""B""},""c"":""01J1"",""lc"":1.0}}}");
        Eq("on", Get(f)["switch.b"].State, "HaSocket snapshot: state");
        var unsub = w.Expect("unsubscribe_events");
        Eq(sub.Int("id"), unsub.Int("subscription"), "HaSocket snapshot: unsubscribed");
        True(s.Connected, "HaSocket snapshot: lingers for the next poll");

        var f2 = s.Snapshot(new[] { "switch.b" }, 3000);
        var sub2 = w.Expect("subscribe_entities");
        w.Result(sub2);
        w.Event(sub2, @"{""a"":{""switch.b"":{""s"":""off"",""a"":{""friendly_name"":""B""},""c"":""01J2"",""lc"":2.0}}}");
        Eq("off", Get(f2)["switch.b"].State, "HaSocket snapshot: second state");
        Eq(1, x.Opens, "HaSocket snapshot: one connection for both");
    }

    static void LingerEnds(Rig x)
    {
        var s = x.Socket(lingerMs: 100);
        var f = s.Snapshot(new[] { "switch.b" }, 3000);
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, @"{""a"":{}}"); // unknown entity: an empty first event
        Eq(0, Get(f).Count, "HaSocket linger: empty answer");
        WaitUntil("closed after the linger", () => w.Closed && !s.Connected);
        Pass();
    }

    static void RefusedTokenIsNotRetried(Rig x)
    {
        var s = x.Socket();
        var f = s.Snapshot(new[] { "switch.b" }, 3000);
        var w = x.NextWire();
        w.Expect("auth");
        w.Push(@"{""type"":""auth_invalid"",""message"":""Invalid access token or password""}");
        try { Get(f); Fail("HaSocket refused token: no exception"); }
        catch (HaSocket.AuthRejected) { Pass(); }
        try { Get(s.Snapshot(new[] { "switch.b" }, 1000)); Fail("HaSocket refused token again: no exception"); }
        catch (HaSocket.AuthRejected) { Pass(); }
        Eq(1, x.Opens, "HaSocket refused token: no second login with the same token");
    }

    static void CallSendsTogetherAndKeepsTheOrder(Rig x)
    {
        var s = x.Socket();
        var f = s.Call(new[]
        {
            new Dictionary<string, object> { ["type"] = "config/area_registry/list" },
            new Dictionary<string, object> { ["type"] = "config/floor_registry/list" },
        }, 3000);
        var w = x.NextWire();
        w.Handshake();
        var a = w.Expect("config/area_registry/list");
        var b = w.Expect("config/floor_registry/list");
        True(b.Int("id") > a.Int("id"), "HaSocket call: ids in order");
        // Answered in the other order; the second fails (e.g. an older Home Assistant without floors).
        w.Push(@"{""id"":" + b.Int("id") + @",""type"":""result"",""success"":false,""error"":{""code"":""unknown_command"",""message"":""Unknown command.""}}");
        w.Result(a, @"[{""area_id"":""lounge"",""name"":""Stube"",""floor_id"":null}]");
        var r = Get(f);
        Eq(1, (r[0].Result as List<object>)?.Count, "HaSocket call: first result");
        True(r[0].Error == null, "HaSocket call: first without error");
        Eq("unknown_command: Unknown command.", r[1].Error, "HaSocket call: second error");
    }

    static void OpenWatchesAnswerWithoutNetwork(Rig x)
    {
        var s = x.Socket();
        var h = s.Watch(new[] { "light.a" }, _ => { });
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, AOn);
        WaitUntil("ready", () => s.Cached(new[] { "light.a" }) != null);
        Eq(100, s.Cached(new[] { "light.a" })["light.a"].Level, "HaSocket cached: level");
        Eq("on", s.CachedRaw("light.a")?.State, "HaSocket cached raw: state");
        True(s.Cached(new[] { "light.a", "switch.b" }) == null, "HaSocket cached: not every id is watched");
        True(w.Next(150) == null, "HaSocket cached: nothing sent");
        h.Dispose();
    }

    static void ABrokenEntityDoesNotBreakTheConnection(Rig x)
    {
        var s = x.Socket(map: (id, raws) => id == "light.bad" ? throw new InvalidOperationException("bug") : Rig.Mapper(id, raws));
        var got = new BlockingCollection<EntityState>();
        var h = s.Watch(new[] { "light.a", "light.bad" }, got.Add);
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, @"{""a"":{""light.a"":{""s"":""off"",""a"":{},""c"":""01J1"",""lc"":1.0},""light.bad"":{""s"":""on"",""a"":{},""c"":""01J2"",""lc"":1.0}}}");
        Eq("light.a", Take(got).Id, "HaSocket broken entity: the other one pushed");
        w.Event(sub, @"{""c"":{""light.a"":{""+"":{""s"":""on"",""lc"":2.0}}}}");
        Eq("on", Take(got).Display, "HaSocket broken entity: later changes pushed");
        True(s.Connected, "HaSocket broken entity: connected");
        Eq(1, x.Opens, "HaSocket broken entity: one connection");
        h.Dispose();
    }

    static void QuietConnectionIsPingedAndReplacedWithoutPong(Rig x)
    {
        var s = x.Socket(idlePingMs: 100, pongMs: 150);
        var h = s.Watch(new[] { "light.a" }, _ => { });
        var w = x.NextWire();
        w.Handshake();
        var sub = w.Expect("subscribe_entities");
        w.Result(sub);
        w.Event(sub, AOn);
        w.Expect("ping"); // no pong: the socket gives up on this connection
        var w2 = x.NextWire();
        w2.Handshake();
        w2.Expect("subscribe_entities");
        True(w.Closed, "HaSocket ping: the quiet connection is closed");
        h.Dispose();
    }
}
