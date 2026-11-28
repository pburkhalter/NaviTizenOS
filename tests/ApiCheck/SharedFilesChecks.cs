using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using static Check;

/// <summary>Config and secrets shared by the UI app and the service: two instances in one process, then three processes writing at once.</summary>
static class SharedFilesChecks
{
    /// <summary>Command <c>writer &lt;dir&gt; &lt;key&gt; &lt;count&gt;</c> (a child process): [count] read-modify-write increments of secret [key] in [dir].</summary>
    public static int Writer(string[] args)
    {
        string dir = args[0], key = args[1];
        int count = int.Parse(args[2]);
        var s = Secrets.Load(dir);
        for (int i = 0; i < count; i++)
            s.Update(key, cur => (int.Parse(cur.Length > 0 ? cur : "0", CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture));
        var c = Config.Load(dir);
        for (int i = 0; i < count; i++) c.SetPluginSetting("writer", key, (double)i);
        return 0;
    }

    static async Task RunAsync()
    {
        var dir = Path.Combine(Check.Dir, "shared");
        Directory.CreateDirectory(dir);
        // Two instances in one process behave like the UI app and the service.
        var a = Config.Load(dir);
        var b = Config.Load(dir);
        a.SoundVolume = 35; a.Save();
        b.StartStyle = "design"; b.Save();
        a.Refresh();
        b.Refresh();
        Eq(35, b.SoundVolume, "B sees A's sound change");
        Eq("design", a.StartStyle, "A sees B's start style");
        // An unsaved change survives the other process's save and is written with the next own save.
        a.SoundTick = false; // not saved yet (the default is on since 2026-11-27)
        b.SetPluginSetting("spotify", "clientId", "abc");
        a.Refresh();
        Eq(false, a.SoundTick, "unsaved own change kept after reading the other's save");
        Eq("abc", a.PluginSetting("spotify", "clientId"), "other's save read");
        a.Save();
        var c = Config.Load(dir);
        Eq(false, c.SoundTick, "unsaved change written by the next save");
        Eq("abc", c.PluginSetting("spotify", "clientId"), "other's change not overwritten");
        Eq("design", c.StartStyle, "first change still there");
        long gen = b.Generation;
        b.Refresh();
        True(b.Generation > gen, "generation counts a change read from disk");
        // Patches are applied on top of the newest file too.
        b.Patch(new Dictionary<string, object> { ["tv"] = new Dictionary<string, object> { ["plugin"] = "none" } });
        a.SoundVolume = 40; a.Save();
        var d = Config.Load(dir);
        Eq("none", d.TvPlugin, "patch kept when the other process saves");
        Eq(40, d.SoundVolume, "later save on top");

        var sa = Secrets.Load(dir);
        var sb = Secrets.Load(dir);
        sa.Set("x.token", "one");
        sb.Set("y.token", "two");
        var sc = Secrets.Load(dir);
        Eq("one", sc.Get("x.token"), "secret of A kept");
        Eq("two", sc.Get("y.token"), "secret of B written on top");
        sa.Refresh();
        Eq("two", sa.Get("y.token"), "A reads B's secret");
        sa.Set("x.token", null);
        sb.Refresh();
        Eq("", sb.Get("x.token"), "deletion seen by B");

        // Real processes: two children and this process increment counters in the same files at the same time.
        var exe = Environment.ProcessPath;
        var procs = new[] { "p1", "p2" }.Select(k => Process.Start(new ProcessStartInfo(exe, $"writer \"{dir}\" {k} 60") { UseShellExecute = false })).ToList();
        var mine = Secrets.Load(dir);
        for (int i = 0; i < 60; i++) mine.Update("p0", cur => (int.Parse(cur.Length > 0 ? cur : "0", CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture));
        foreach (var p in procs) { p.WaitForExit(60_000); Eq(0, p.ExitCode, "writer process exit"); }
        var fin = Secrets.Load(dir);
        Eq("60", fin.Get("p0"), "60 updates of this process");
        Eq("60", fin.Get("p1"), "60 updates of process 1 (none lost)");
        Eq("60", fin.Get("p2"), "60 updates of process 2 (none lost)");
        var finC = Config.Load(dir);
        Eq(59.0, finC.PluginSetting("writer", "p1"), "config writes of process 1 all there");
        Eq(59.0, finC.PluginSetting("writer", "p2"), "config writes of process 2 all there");
        Eq("none", finC.TvPlugin, "earlier settings survived the writers");
        True(!Directory.GetFiles(dir, "*.tmp").Any(), "no temporary files left");
        await Task.CompletedTask;
    }
}
