using System.Collections.Generic;

namespace Navi.Core.Plugins.HomeAssistant
{
    /// <summary>
    /// The compact events of Home Assistant's <c>subscribe_entities</c> (homeassistant/components/websocket_api/messages.py):
    /// <c>{"a": {id: {"s", "a", "c", "lc"|"lu"}}}</c> adds whole states (the first event lists every subscribed entity),
    /// <c>{"c": {id: {"+": {"s", "a": {changed attributes}, …}, "-": {"a": [removed attribute names]}}}}</c> changes one
    /// and <c>{"r": [id, …]}</c> removes entities. Port of Android's HaDiff.kt.
    /// </summary>
    internal static class HaDiff
    {
        internal sealed class Changes
        {
            public readonly HashSet<string> Changed, Removed;
            public Changes(HashSet<string> changed, HashSet<string> removed) { Changed = changed; Removed = removed; }
        }

        /// <summary>Applies [ev] to [into]; returns which entities it touched. A change of an unknown entity is ignored.</summary>
        public static Changes Apply(Dictionary<string, object> ev, Dictionary<string, RawState> into)
        {
            var changed = new HashSet<string>();
            var removed = new HashSet<string>();
            var adds = ev.Obj("a");
            if (adds != null)
                foreach (var kv in adds)
                {
                    if (!(kv.Value is Dictionary<string, object> o)) continue;
                    into[kv.Key] = new RawState(o.StrOrNull("s") ?? "", o.Obj("a") ?? new Dictionary<string, object>());
                    changed.Add(kv.Key);
                }
            var diffs = ev.Obj("c");
            if (diffs != null)
                foreach (var kv in diffs)
                {
                    if (!into.TryGetValue(kv.Key, out var raw)) continue;
                    if (!(kv.Value is Dictionary<string, object> d)) continue;
                    var plus = d.Obj("+");
                    if (plus != null)
                    {
                        // A new state may be "" (an emptied input_text): only a missing or null one is no change.
                        if (plus.Has("s")) raw.State = plus.Str("s");
                        var attrs = plus.Obj("a");
                        if (attrs != null) foreach (var a in attrs) raw.Attrs[a.Key] = a.Value;
                    }
                    var minus = d.Obj("-");
                    if (minus != null) foreach (var name in minus.Arr("a").Strings()) raw.Attrs.Remove(name);
                    changed.Add(kv.Key);
                }
            foreach (var id in ev.Arr("r").Strings()) if (into.Remove(id)) removed.Add(id);
            return new Changes(changed, removed);
        }
    }
}
