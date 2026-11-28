using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Plugins.HomeAssistant;
using static Check;
using static HaFixtures;

/// <summary>Android's HaDiffTest: the compact event shapes of <c>subscribe_entities</c> (homeassistant/components/websocket_api/messages.py).</summary>
static class HaDiffChecks
{
    const string Initial = @"{""a"":{
        ""light.a"":{""s"":""on"",""a"":{""brightness"":200,""color_mode"":""brightness"",""effect"":""none"",""friendly_name"":""A""},""c"":""01J1"",""lc"":1732400000.1},
        ""switch.b"":{""s"":""off"",""a"":{""friendly_name"":""B""},""c"":{""id"":""01J2"",""parent_id"":""01J0"",""user_id"":null},""lc"":1732400000.2}}}";

    static Dictionary<string, RawState> Loaded()
    {
        var m = new Dictionary<string, RawState>();
        HaDiff.Apply(O(Initial), m);
        return m;
    }

    static void Run()
    {
        AddsWholeStates();
        ChangeMergesStateAndAttributes();
        AnEmptyStateIsAChangeNullIsNot();
        RemovedAttributesGo();
        ContextOnlyChangeTouchesTheEntityButNotItsValues();
        RemoveAndUnknownChanges();
        ReaddAfterRemove();
    }

    static void AddsWholeStates()
    {
        var m = new Dictionary<string, RawState>();
        var ch = HaDiff.Apply(O(Initial), m);
        Set(new[] { "light.a", "switch.b" }, ch.Changed, "HaDiff adds: changed");
        Eq("on", m["light.a"].State, "HaDiff adds: light state");
        Eq(200, m["light.a"].Attrs.Int("brightness"), "HaDiff adds: brightness");
        Eq("off", m["switch.b"].State, "HaDiff adds: switch state");
    }

    static void ChangeMergesStateAndAttributes()
    {
        var m = Loaded();
        var ch = HaDiff.Apply(O(@"{""c"":{""light.a"":{""+"":{""s"":""off"",""lc"":1732400100.0,""c"":""01J3"",""a"":{""brightness"":null,""color_mode"":null}}}}}"), m);
        Set(new[] { "light.a" }, ch.Changed, "HaDiff change: changed");
        var a = m["light.a"];
        Eq("off", a.State, "HaDiff change: state");
        True(a.Attrs.ContainsKey("brightness") && a.Attrs["brightness"] == null, "HaDiff change: brightness is JSON null");
        Eq("A", a.Attrs.Str("friendly_name"), "HaDiff change: untouched attributes stay");
    }

    static void AnEmptyStateIsAChangeNullIsNot()
    {
        var m = Loaded();
        HaDiff.Apply(O(@"{""c"":{""switch.b"":{""+"":{""s"":""""}}}}"), m);
        Eq("", m["switch.b"].State, "HaDiff: an emptied input_text keeps its new state");
        HaDiff.Apply(O(@"{""c"":{""switch.b"":{""+"":{""s"":null,""a"":{""x"":1}}}}}"), m);
        Eq("", m["switch.b"].State, "HaDiff: a null state is no change");
    }

    static void RemovedAttributesGo()
    {
        var m = Loaded();
        HaDiff.Apply(O(@"{""c"":{""light.a"":{""+"":{""lu"":1732400200.0,""c"":""01J4""},""-"":{""a"":[""effect""]}}}}"), m);
        True(!m["light.a"].Attrs.ContainsKey("effect"), "HaDiff: removed attribute goes");
        Eq("on", m["light.a"].State, "HaDiff: removal keeps the state");
    }

    static void ContextOnlyChangeTouchesTheEntityButNotItsValues()
    {
        var m = Loaded();
        var ch = HaDiff.Apply(O(@"{""c"":{""switch.b"":{""+"":{""lu"":1732400300.0,""c"":{""parent_id"":""01J9""}}}}}"), m);
        Set(new[] { "switch.b" }, ch.Changed, "HaDiff context only: changed");
        Eq("off", m["switch.b"].State, "HaDiff context only: state stays");
    }

    static void RemoveAndUnknownChanges()
    {
        var m = Loaded();
        var ch = HaDiff.Apply(O(@"{""r"":[""switch.b"",""switch.never""],""c"":{""light.unknown"":{""+"":{""s"":""on""}}}}"), m);
        Set(new[] { "switch.b" }, ch.Removed, "HaDiff remove: removed");
        True(ch.Changed.Count == 0, "HaDiff: a diff without a base state cannot be applied");
        True(!m.ContainsKey("switch.b"), "HaDiff remove: gone");
        True(!m.ContainsKey("light.unknown"), "HaDiff: unknown change not added");
    }

    static void ReaddAfterRemove()
    {
        var m = Loaded();
        HaDiff.Apply(O(@"{""r"":[""light.a""]}"), m);
        HaDiff.Apply(O(@"{""a"":{""light.a"":{""s"":""unavailable"",""a"":{""friendly_name"":""A""},""c"":""01J5"",""lc"":1.0}}}"), m);
        Eq("unavailable", m["light.a"].State, "HaDiff readd: state");
        True(!m["light.a"].Attrs.ContainsKey("brightness"), "HaDiff readd: old attributes gone");
    }
}
