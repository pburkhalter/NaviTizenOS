using System;
using System.Runtime.InteropServices;
using Navi.Preview;
using Tizen.Applications;

namespace Tizen.NUI
{
    /// <summary>
    /// A NUI application. Run sets up what the TV's runtime does before the app's code runs (the UI thread's
    /// TizenSynchronizationContext, the window) and then the life cycle on the UI thread: OnPreCreate, OnCreate, the
    /// launch request (OnAppControlReceived without extra data, as from Smart Hub), OnResume. Exit pauses a shown app,
    /// then OnTerminate, then Run returns. From outside (scripts/preview.sh): SIGTERM/SIGINT exit like the TV's task
    /// manager, SIGUSR1 launches Navi again (as from Smart Hub: brought to the front), SIGUSR2 puts another app in front
    /// (Navi pauses).
    /// </summary>
    public class NUIApplication : Application
    {
        public enum WindowMode { Opaque = 0, Transparent = 1 }

        internal static NUIApplication Instance;
        bool paused = true, terminated;
        PosixSignalRegistration[] signals;

        public NUIApplication() { Instance = this; }

        public event EventHandler Paused;
        public event EventHandler Resumed;

        public Window Window => Window.Instance;

        public static void RegisterAssembly(global::System.Reflection.Assembly assembly) { }

        /// <summary>Runs [func] once when the loop is idle (again while a bool-returning one returns true).</summary>
        public bool AddIdle(Delegate func)
        {
            void Step() { if (func.DynamicInvoke() is bool again && again) MainLoop.Post(Step); }
            MainLoop.Post(Step);
            return true;
        }

        public override void Run(string[] args)
        {
            Host.PrepareAppDir();
            TizenSynchronizationContext.Initialize();
            Window.instance = new Window();
            signals = new[]
            {
                PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; MainLoop.Post(Exit); }),
                PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; MainLoop.Post(Exit); }),
                PosixSignalRegistration.Create((PosixSignal)Sig("USR1"), c => { c.Cancel = true; MainLoop.Post(() => Front("launched from Smart Hub")); }),
                PosixSignalRegistration.Create((PosixSignal)Sig("USR2"), c => { c.Cancel = true; MainLoop.Post(() => Away("another app in front")); }),
            };
            Host.Note($"Navi preview: pid {Environment.ProcessId}, app folder {Host.AppDir}, locale {Host.Locale}");
            MainLoop.Run(() =>
            {
                OnPreCreate();
                OnCreate();
                OnAppControlReceived(new AppControlReceivedEventArgs(ReceivedAppControl.Launch()));
                Resume();
            });
            // The background service would start Navi again (a design switch): scripts/preview.sh does on this exit code.
            if (Host.RelaunchWanted) { Host.Note("exit: the service would start Navi again (exit code 75)"); Environment.Exit(Host.RelaunchExitCode); }
        }

        /// <summary>SIGUSR1/SIGUSR2: 30/31 on macOS, 10/12 on Linux.</summary>
        static int Sig(string name) => OperatingSystem.IsMacOS() ? (name == "USR1" ? 30 : 31) : (name == "USR1" ? 10 : 12);

        public override void Exit()
        {
            if (!MainLoop.OnUiThread) { MainLoop.Post(Exit); return; }
            if (terminated) return;
            terminated = true;
            if (!paused) { paused = true; OnPause(); }
            OnTerminate();
            MainLoop.Quit();
        }

        /// <summary>Navi comes to the front again (a launch request for it, the window raised).</summary>
        internal void Front(string why)
        {
            if (terminated) return;
            Host.Note("launch: " + why);
            OnAppControlReceived(new AppControlReceivedEventArgs(ReceivedAppControl.Launch()));
            Resume();
        }

        /// <summary>Navi goes to the back (another app or an input in front).</summary>
        internal void Away(string why)
        {
            if (terminated || paused) return;
            Host.Note("pause: " + why);
            paused = true;
            OnPause();
        }

        void Resume()
        {
            if (!paused) return;
            paused = false;
            OnResume();
        }

        protected virtual void OnPreCreate() { }
        protected virtual void OnCreate() { }
        protected virtual void OnAppControlReceived(AppControlReceivedEventArgs e) { }
        protected virtual void OnPause() => Paused?.Invoke(this, EventArgs.Empty);
        protected virtual void OnResume() => Resumed?.Invoke(this, EventArgs.Empty);
        protected virtual void OnTerminate() { }
        /// <summary>The system's low-memory signal (CoreApplication's on the TV): the Mac never sends one.</summary>
        protected virtual void OnLowMemory(LowMemoryEventArgs e) { }
    }
}
