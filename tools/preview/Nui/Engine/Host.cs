using System;
using System.Collections.Concurrent;
using System.IO;

namespace Navi.Preview
{
    /// <summary>
    /// Where the preview runs: the repository (found from the binary's folder), the app's folder in the git-ignored
    /// build/preview/apps/ch.pburkhalter.navi/ laid out like on the TV (res/ links to src/Navi/res, so tools/shot.py maps
    /// its pictures like a TV's; data/ and cache/ start empty), the stand-in font and the system language
    /// (NAVI_PREVIEW_LOCALE, default de_DE like the owner's TVs). Nothing is read from or written to the home folder.
    /// </summary>
    internal static class Host
    {
        public const string AppId = "ch.pburkhalter.navi";

        /// <summary>
        /// Navi asked its background service to start it again once it has ended (a design switch, UiProtocol.Relaunch): the
        /// process ends with <see cref="RelaunchExitCode"/>, and scripts/preview.sh starts it again as the service would.
        /// </summary>
        public static volatile bool RelaunchWanted;
        public const int RelaunchExitCode = 75;

        public static readonly string Root = FindRoot();
        public static readonly string AppDir = Path.Combine(Root, "build", "preview", "apps", AppId);
        public static string Resource => AppDir + "/res/";
        public static string SharedResource => AppDir + "/shared/res/";
        public static string Data => AppDir + "/data/";
        public static string Cache => AppDir + "/cache/";
        public static string FontFile => Path.Combine(Root, ".tools", "Roboto.ttf");
        public static string Locale => Environment.GetEnvironmentVariable("NAVI_PREVIEW_LOCALE") is string l && l.Length > 0 ? l : "de_DE";

        static string FindRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "src", "Navi", "res")) && File.Exists(Path.Combine(d.FullName, "scripts", "env.sh")))
                    return d.FullName;
            throw new InvalidOperationException("preview: the repository (src/Navi/res) was not found above " + AppContext.BaseDirectory);
        }

        /// <summary>The app's folder like on the TV: res and shared/res link to the repository, data and cache are its own.</summary>
        public static void PrepareAppDir()
        {
            Directory.CreateDirectory(Data);
            Directory.CreateDirectory(Cache);
            Directory.CreateDirectory(Path.Combine(AppDir, "shared"));
            Link(Path.Combine(AppDir, "res"), Path.Combine(Root, "src", "Navi", "res"));
            Link(Path.Combine(AppDir, "shared", "res"), Path.Combine(Root, "src", "Navi", "shared", "res"));
            if (!File.Exists(FontFile)) throw new FileNotFoundException("preview: .tools/Roboto.ttf is missing (scripts/setup.sh)", FontFile);
        }

        static void Link(string link, string target)
        {
            var info = new FileInfo(link);
            if (info.LinkTarget != null && Path.GetFullPath(info.LinkTarget, Path.GetDirectoryName(link)) == target) return;
            if (info.Exists || info.LinkTarget != null) File.Delete(link);
            else if (Directory.Exists(link)) throw new IOException("preview: " + link + " is a folder, expected a link to " + target);
            Directory.CreateSymbolicLink(link, target);
        }

        static readonly object logLock = new object();
        static readonly ConcurrentDictionary<string, bool> once = new ConcurrentDictionary<string, bool>();

        /// <summary>One line on stdout (scripts/preview.sh keeps it in build/preview/preview.log), like dlog's "I/NAVI".</summary>
        public static void Log(char level, string tag, string text)
        {
            lock (logLock) Console.Out.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {level}/{tag}: {text}");
        }

        /// <summary>A preview note: what the fake did instead of the TV (a launch request, a skipped decoder).</summary>
        public static void Note(string text) => Log('I', "PREVIEW", text);

        /// <summary>A note only the first time [key] comes up (a call that repeats, such as an unmodelled property).</summary>
        public static void NoteOnce(string key, string text) { if (once.TryAdd(key, true)) Note(text); }
    }
}
