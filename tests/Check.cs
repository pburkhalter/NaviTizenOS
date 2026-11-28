using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Navi.Core;

/// <summary>
/// The runner and helpers of tests/CoreCheck and tests/ApiCheck (both link this file; their Program.cs only calls
/// <see cref="RunAll"/>). A check area is a <c>static class *Checks</c> in its own file with <c>Run()</c> or
/// <c>RunAsync()</c>; the runner finds them by reflection and runs them by their <c>const int Order</c> (default 0;
/// an area that needs another's process-wide state, such as the PluginRegistry that RegistryChecks initialises, names a
/// higher one), then by name. An area may offer commands: a <c>public static</c> method taking <c>string[]</c> and
/// returning <c>int</c> or <c>Task&lt;int&gt;</c> runs instead of the checks when the first argument is its name
/// (ApiCheck: <c>serve</c>, and the child processes <c>writer</c> and <c>ui</c>). Other arguments are flags the areas
/// read from <see cref="Args"/> (CoreCheck: <c>live</c>). Before anything runs, Navi.Core's texts are English from
/// src/Navi/res/i18n (a missing key reads "!key").
/// </summary>
static class Check
{
    static int passed, failed;
    static string name = "check", dir;

    /// <summary>The command line (flags such as "live").</summary>
    public static string[] Args { get; private set; } = new string[0];

    /// <summary>The repository root (the folder with src/Navi.Core).</summary>
    public static string Repo { get; private set; }

    /// <summary>One temporary folder for this run, created on first use and deleted at the end.</summary>
    public static string Dir
    {
        get
        {
            if (dir == null)
            {
                dir = Path.Combine(Path.GetTempPath(), "navi-" + name + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(dir);
            }
            return dir;
        }
    }

    public static void Pass() => passed++;

    public static void Fail(string what)
    {
        failed++;
        Console.WriteLine("FAIL " + what);
    }

    public static void Eq(object want, object got, string what)
    {
        if (Equals(want, got)) { passed++; return; }
        Fail($"{what}: want «{want}», got «{got}»");
    }

    public static void True(bool c, string what) => Eq(true, c, what);

    public static async Task Throws(Func<Task> f, string contains, string what)
    {
        try { await f(); Fail(what + ": no exception"); }
        catch (Exception e) when (e.GetBaseException().Message.Contains(contains)) { passed++; }
        catch (Exception e) { Fail(what + ": " + e.GetBaseException().Message); }
    }

    /// <summary>A JSON object from a sample answer.</summary>
    public static Dictionary<string, object> O(string json) => (Dictionary<string, object>)Json.Parse(json);

    public static async Task<int> RunAll(string[] args, string program)
    {
        name = program;
        Args = args;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Repo = FindRepo();
        var en = TextBundle.ReadTexts(Path.Combine(Repo, "src/Navi/res/i18n"), "en");
        Strings.Translate = (k, a) => Strings.Format(en.TryGetValue(k, out var s) ? s : "!" + k, a);
        var areas = Assembly.GetExecutingAssembly().GetTypes()
            .Where(t => t.IsAbstract && t.IsSealed && t.Name.EndsWith("Checks", StringComparison.Ordinal))
            .OrderBy(t => t.GetField("Order", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as int? ?? 0)
            .ThenBy(t => t.Name, StringComparer.Ordinal).ToList();
        try
        {
            if (args.Length > 0 && Command(areas, args[0]) is MethodInfo command)
            {
                var result = command.Invoke(null, new object[] { args.Skip(1).ToArray() });
                return result is Task<int> task ? await task : (int)result;
            }
            foreach (var area in areas)
            {
                var run = area.GetMethod("Run", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
                var runAsync = area.GetMethod("RunAsync", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
                if ((run == null) == (runAsync == null)) { Fail(area.Name + ": needs exactly one of Run() and RunAsync()"); continue; }
                try
                {
                    if (run != null) run.Invoke(null, null);
                    else await (Task)runAsync.Invoke(null, null);
                }
                catch (Exception e) { Fail(area.Name + " stopped: " + (e is TargetInvocationException t ? t.InnerException : e)); }
            }
        }
        finally { if (dir != null) try { Directory.Delete(dir, true); } catch { } }
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The command named [arg] (case-insensitive): a public static (string[]) → int or Task&lt;int&gt; of an area.</summary>
    static MethodInfo Command(IEnumerable<Type> areas, string arg)
    {
        var found = areas.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => string.Equals(m.Name, arg, StringComparison.OrdinalIgnoreCase)
                && (m.ReturnType == typeof(int) || m.ReturnType == typeof(Task<int>))
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(string[]) }))
            .ToList();
        if (found.Count > 1) throw new InvalidOperationException("command " + arg + " is offered twice");
        return found.FirstOrDefault();
    }

    static string FindRepo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src/Navi.Core"))) d = d.Parent;
        return d?.FullName ?? throw new Exception("repo not found");
    }
}
