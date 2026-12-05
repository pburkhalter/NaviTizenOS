using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core.Settings;
using Navi.Core.Util;

namespace Navi
{
    /// <summary>
    /// The system under Navi for Einstellungen → System (owner 2026-12-05; Android's system/SystemInfo): Tizen's version
    /// and build date and the TV's model from the system information (`platform.version`, `system/build.date`,
    /// `system/model_name`), the kernel's release and build date from `/proc/version` (uname(2) where the file is closed),
    /// parsed by Navi.Core's <see cref="KernelVersion"/>. Read once on a worker (<see cref="Warm"/>); until then the
    /// platform is „Tizen“ without a version or dates. `/diag` notes what was read (the raw build date, for the TV session).
    /// </summary>
    static class SystemInfo
    {
        static volatile Platform platform = new Platform("Tizen", null, null, null, null);
        static volatile string model = "";
        static int started;
        static event Action Read;

        /// <summary>The platform as read so far.</summary>
        public static Platform Platform => platform;

        /// <summary>The TV's model as the system names it ("" until read or when it names none).</summary>
        public static string Model => model;

        /// <summary>
        /// Reads the system's facts once, on a worker; [done] runs once on the UI thread when they are read (not when they
        /// were read already: the caller has them then).
        /// </summary>
        public static void Warm(Action done = null)
        {
            if (Volatile.Read(ref started) == 2) return;
            if (done != null) { Read -= done; Read += done; }
            if (Interlocked.CompareExchange(ref started, 1, 0) != 0) return;
            Task.Run(() =>
            {
                string version = Info("http://tizen.org/feature/platform.version");
                string buildDate = Info("http://tizen.org/system/build.date");
                model = Info("http://tizen.org/system/model_name");
                var kernel = KernelVersion.Parse(ProcVersion() ?? Uname() ?? "");
                var built = KernelVersion.DateIn(buildDate);
                platform = new Platform(version.Length > 0 ? "Tizen " + version : "Tizen", built.HasValue ? Platform.Ms(built.Value) : (long?)null,
                    null, kernel != null ? "Linux " + kernel.Version : null, kernel?.Built.HasValue == true ? Platform.Ms(kernel.Built.Value) : (long?)null);
                Diag.Note($"system: Tizen '{version}', build.date '{buildDate}', model '{model}', kernel '{kernel?.Release}' built {kernel?.Built:yyyy-MM-dd}");
                Volatile.Write(ref started, 2);
                Ui.Post(() =>
                {
                    var r = Read;
                    Read = null;
                    r?.Invoke();
                });
            });
        }

        static string Info(string key)
        {
            try { return Tizen.System.Information.TryGetValue(key, out string v) && v != null ? v.Trim() : ""; }
            catch (Exception) { return ""; }
        }

        /// <summary>`/proc/version` (one line), or null when it cannot be read.</summary>
        static string ProcVersion()
        {
            try { return File.Exists("/proc/version") ? File.ReadAllText("/proc/version") : null; }
            catch (Exception) { return null; }
        }

        [DllImport("libc", EntryPoint = "uname")]
        static extern int UnameNative(IntPtr buf);

        /// <summary>
        /// The same line from uname(2) where the file is closed: Linux's struct utsname is six fields of 65 bytes (sysname,
        /// nodename, release, version, …); only on Linux (the Mac's preview has neither, its kernel is no TV's).
        /// </summary>
        static string Uname()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return null;
            const int field = 65;
            var buf = Marshal.AllocHGlobal(field * 6 + 1024);
            try
            {
                if (UnameNative(buf) != 0) return null;
                string At(int i) => Marshal.PtrToStringAnsi(buf + i * field) ?? "";
                return At(0) == "Linux" ? $"Linux version {At(2)} {At(3)}" : null;
            }
            catch (Exception) { return null; }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }
}
