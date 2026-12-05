using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Net;

namespace Navi.Core.Plugins.HomeAssistant
{
    internal sealed partial class HaSocket
    {
        // ---- watches ------------------------------------------------------------------------------------------------

        /// <summary>
        /// A subscription to [Ids] (and, in a second one, to the members of the light groups among them). Diffs go into its
        /// own raw states; [onChange] gets an entity only when what Navi shows changed. Null [onChange]: a one-shot for
        /// <see cref="Snapshot"/>.
        /// </summary>
        internal sealed class Watcher : IDisposable
        {
            readonly HaSocket s;
            /// <summary>In the order given (no duplicates), and as a set.</summary>
            readonly List<string> ids;
            readonly HashSet<string> idSet;
            readonly Action<EntityState> onChange;
            readonly object sync = new object();
            readonly Dictionary<string, RawState> raws = new Dictionary<string, RawState>();
            readonly Dictionary<string, EntityState> last = new Dictionary<string, EntityState>();
            volatile int subscribedGen = -1;
            /// <summary>The first full state arrived (members included).</summary>
            volatile bool ready;
            volatile string error;
            bool closed;
            int mainSub = -1;
            int memberSub = -1;
            HashSet<string> members = new HashSet<string>();
            bool mainLoaded;
            bool membersLoaded = true;

            public Watcher(HaSocket s, IEnumerable<string> ids, Action<EntityState> onChange)
            {
                this.s = s;
                idSet = new HashSet<string>();
                this.ids = ids.Where(idSet.Add).ToList();
                this.onChange = onChange;
            }

            public int SubscribedGen => subscribedGen;
            public bool Ready => ready;
            public string Error => error;

            public void Subscribe(IHaWire w, int g)
            {
                lock (sync)
                {
                    if (closed || g <= subscribedGen) return;
                    subscribedGen = g;
                    // A new connection sends every state again; entities deleted meanwhile must not keep their old one.
                    raws.Clear();
                    ready = false;
                    error = null;
                    mainLoaded = false;
                    membersLoaded = true;
                    members = new HashSet<string>();
                    mainSub = -1;
                    memberSub = -1;
                    if (ids.Count == 0) ready = true;
                }
                if (ids.Count == 0) { lock (s.gate) s.Signal(); return; }
                int id = s.PostQuietly(w, SubscribeMsg(ids),
                    onReply: r => { if (r.Error != null) Fail(g, r.Error); },
                    onEvent: ev => OnEvent(g, ev, main: true));
                Keep(g, id, v => mainSub = v);
            }

            /// <summary>Stores the subscription [id] posted for [g] with [store]; one its watch closed (or replaced) meanwhile ends.</summary>
            void Keep(int g, int id, Action<int> store)
            {
                bool stale;
                lock (sync)
                {
                    stale = closed || subscribedGen != g;
                    if (!stale) store(id);
                }
                if (stale && id > 0) Unsubscribe(g, id);
            }

            public EntityState Last(string id) { lock (sync) return last.TryGetValue(id, out var st) ? st : null; }

            public RawState Raw(string id)
            {
                lock (sync) return raws.TryGetValue(id, out var r) ? new RawState(r.State, new Dictionary<string, object>(r.Attrs)) : null;
            }

            /// <summary>A copy of the raw states (call after <see cref="Dispose"/>, when no more diffs arrive).</summary>
            public Dictionary<string, RawState> Copy() { lock (sync) return new Dictionary<string, RawState>(raws); }

            void Fail(int g, string message)
            {
                lock (sync)
                {
                    if (subscribedGen != g || closed) return;
                    error = message;
                }
                s.log("subscribe_entities: " + message);
                lock (s.gate) s.Signal();
            }

            void OnEvent(int g, Dictionary<string, object> ev, bool main)
            {
                var outp = new List<EntityState>();
                HashSet<string> subscribeMembers = null;
                int oldMemberSub = -1;
                bool becameReady = false;
                lock (sync)
                {
                    if (closed || subscribedGen != g) return;
                    var ch = HaDiff.Apply(ev, raws);
                    if (main) mainLoaded = true; else membersLoaded = true;
                    // Light groups show how many members are on ("3 an"): their members are watched too.
                    var need = new HashSet<string>(ids.SelectMany(id => HaStates.GroupMembers(id, raws.TryGetValue(id, out var r) ? r : null)));
                    need.ExceptWith(idSet);
                    if (!members.IsSupersetOf(need))
                    {
                        subscribeMembers = need;
                        oldMemberSub = memberSub;
                        memberSub = -1;
                        members = need;
                        membersLoaded = false;
                    }
                    if (mainLoaded && membersLoaded)
                    {
                        becameReady = !ready;
                        ready = true;
                        if (becameReady)
                        {
                            // After a reconnect: what was shown before and is missing now was deleted meanwhile.
                            var removed = new HashSet<string>(ch.Removed);
                            removed.UnionWith(ids.Where(id => !raws.ContainsKey(id) && last.ContainsKey(id)));
                            outp = Changes(ids, removed);
                        }
                        else outp = Changes(Affected(ch), ch.Removed);
                    }
                }
                if (oldMemberSub > 0) Unsubscribe(g, oldMemberSub);
                if (subscribeMembers != null)
                {
                    var w = s.WireOf(g);
                    int id = w == null ? -1 : s.PostQuietly(w, SubscribeMsg(subscribeMembers),
                        onReply: r => { if (r.Error != null) MembersFailed(g); },
                        onEvent: e => OnEvent(g, e, main: false));
                    Keep(g, id, v => memberSub = v);
                }
                if (becameReady) lock (s.gate) s.Signal();
                Deliver(outp);
            }

            /// <summary>The member subscription failed (e.g. a malformed member id): count the members that are known.</summary>
            void MembersFailed(int g)
            {
                var outp = new List<EntityState>();
                bool becameReady = false;
                lock (sync)
                {
                    if (closed || subscribedGen != g || membersLoaded) return;
                    membersLoaded = true;
                    if (mainLoaded) { becameReady = !ready; ready = true; outp = Changes(ids, new HashSet<string>()); }
                }
                if (becameReady) lock (s.gate) s.Signal();
                Deliver(outp);
            }

            /// <summary>Watched entities touched by [ch]: directly, or a light group whose member changed.</summary>
            List<string> Affected(HaDiff.Changes ch)
            {
                var outp = new List<string>();
                if (ch.Changed.Count == 0 && ch.Removed.Count == 0) return outp;
                foreach (var id in ids)
                {
                    if (ch.Changed.Contains(id) || ch.Removed.Contains(id) ||
                        HaStates.GroupMembers(id, raws.TryGetValue(id, out var r) ? r : null).Any(m => ch.Changed.Contains(m) || ch.Removed.Contains(m)))
                        outp.Add(id);
                }
                return outp;
            }

            /// <summary>Under [sync]: the states of [affected] that differ from what was pushed last.</summary>
            List<EntityState> Changes(IEnumerable<string> affected, HashSet<string> removed)
            {
                var outp = new List<EntityState>();
                foreach (var id in affected)
                {
                    // One odd entity must not break the connection (an exception here would end the read loop).
                    EntityState st;
                    try
                    {
                        if (raws.ContainsKey(id)) st = s.mapper(id, raws);
                        else if (removed.Contains(id)) st = s.mapper(id, new Dictionary<string, RawState> { [id] = new RawState("unavailable", null) });
                        else st = null;
                    }
                    catch (Exception e)
                    {
                        s.log("map " + id + ": " + e.Message);
                        st = null;
                    }
                    if (st == null) continue;
                    if (!HaStates.Same(last.TryGetValue(id, out var before) ? before : null, st)) { last[id] = st; outp.Add(st); }
                }
                return outp;
            }

            void Deliver(List<EntityState> states)
            {
                var cb = onChange;
                if (cb == null) return;
                foreach (var st in states)
                    try { cb(st); }
                    catch (Exception e) { s.log("onChange " + st.Id + ": " + e.Message); }
            }

            void Unsubscribe(int g, int sub)
            {
                lock (s.gate) s.events.Remove(sub);
                var w = s.WireOf(g);
                if (w == null) return;
                s.PostQuietly(w, new Dictionary<string, object> { ["type"] = "unsubscribe_events", ["subscription"] = sub });
            }

            public void Dispose()
            {
                List<int> subs;
                int g;
                lock (sync)
                {
                    if (closed) return;
                    closed = true;
                    subs = new[] { mainSub, memberSub }.Where(x => x > 0).ToList();
                    g = subscribedGen;
                }
                IHaWire w;
                lock (s.gate)
                {
                    s.watches.Remove(this);
                    foreach (var sub in subs) s.events.Remove(sub);
                    // The last watch: the socket lingers (the socket thread closes it when nobody came back).
                    if (s.watches.Count == 0 && onChange != null) s.Linger(s.timing.WatchLingerMs);
                    w = s.gen == g ? s.wire : null;
                    s.Signal();
                }
                if (w != null)
                    foreach (var sub in subs) s.PostQuietly(w, new Dictionary<string, object> { ["type"] = "unsubscribe_events", ["subscription"] = sub });
            }
        }
    }
}
