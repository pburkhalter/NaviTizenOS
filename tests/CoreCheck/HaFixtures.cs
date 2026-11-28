using System.Collections.Generic;
using System.IO;
using System.Linq;
using Navi.Core;
using Navi.Core.Plugins.HomeAssistant;

/// <summary>
/// Android's Fixtures.kt: synthetic Home Assistant responses (Fixtures/ha, copied from the Android plugin's test
/// resources, invented names). The English texts come from the runner (tests/Check.cs).
/// </summary>
static class HaFixtures
{
    public static string Text(string name) => File.ReadAllText(Path.Combine(Check.Repo, "tests/CoreCheck/Fixtures/ha", name));

    public static List<object> Array(string name) => (List<object>)Json.Parse(Text(name));

    public static Dictionary<string, object> Obj(string name) => (Dictionary<string, object>)Json.Parse(Text(name));

    /// <summary>The states of <c>states.json</c> by entity id.</summary>
    public static Dictionary<string, RawState> States() =>
        Array("states.json").Objects().ToDictionary(o => o.Str("entity_id"), RawState.Of);

    /// <summary>Kotlin's assertEquals on two lists: same entries in the same order.</summary>
    public static void Seq<T>(IEnumerable<T> want, IEnumerable<T> got, string what) =>
        Check.Eq(string.Join(", ", want), string.Join(", ", got), what);

    /// <summary>Kotlin's assertEquals on two sets.</summary>
    public static void Set<T>(IEnumerable<T> want, IEnumerable<T> got, string what) =>
        Check.True(new HashSet<T>(want).SetEquals(got), what + ": want {" + string.Join(", ", want) + "}, got {" + string.Join(", ", got) + "}");
}
