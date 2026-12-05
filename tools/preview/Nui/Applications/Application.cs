using System;
using System.Threading;
using Navi.Preview;

namespace Tizen.Applications
{
    /// <summary>A Tizen application: the running one (Current), its folders, its life cycle.</summary>
    public abstract class Application : IDisposable
    {
        static Application current;
        readonly DirectoryInfo directories = new DirectoryInfo();

        protected Application() { current = this; }

        public static Application Current => current;
        public DirectoryInfo DirectoryInfo => directories;
        public ApplicationInfo ApplicationInfo => new ApplicationInfo(Host.AppId);

        public virtual void Run(string[] args) { }
        public abstract void Exit();

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { }
    }

    /// <summary>How short of memory the system is (the low-memory signal's argument).</summary>
    public enum LowMemoryStatus { None = 0, Normal = 1, SoftWarning = 2, HardWarning = 4 }

    public class LowMemoryEventArgs : EventArgs
    {
        public LowMemoryEventArgs(LowMemoryStatus status) { LowMemoryStatus = status; }
        public LowMemoryStatus LowMemoryStatus { get; }
    }

    /// <summary>
    /// The app's folders, like the TV's (trailing slash): res/ and shared/res/ are the repository's (through links),
    /// data/ and cache/ the preview's own in build/preview/apps/ch.pburkhalter.navi/ (git-ignored).
    /// </summary>
    public class DirectoryInfo
    {
        internal DirectoryInfo() { }

        public string Resource => Host.Resource;
        public string SharedResource => Host.SharedResource;
        public string Data => Host.Data;
        public string Cache => Host.Cache;
        public string SharedData => Host.AppDir + "/shared/data/";
        public string SharedTrusted => Host.AppDir + "/shared/trusted/";
        public string ExternalData => Host.Data;
        public string ExternalCache => Host.Cache;
        public string ExternalSharedData => Host.AppDir + "/shared/data/";
        public string ExpansionPackageResource => "";
    }

    /// <summary>The UI thread's synchronisation context on Tizen: Post queues on the main loop, Send runs there and waits.</summary>
    public class TizenSynchronizationContext : SynchronizationContext
    {
        public TizenSynchronizationContext() { }

        public static void Initialize() => SetSynchronizationContext(new TizenSynchronizationContext());

        public override void Post(SendOrPostCallback d, object state) => MainLoop.Post(d, state);

        public override void Send(SendOrPostCallback d, object state)
        {
            if (MainLoop.OnUiThread) { d(state); return; }
            using (var done = new ManualResetEventSlim())
            {
                Exception error = null;
                MainLoop.Post(_ => { try { d(state); } catch (Exception e) { error = e; } finally { done.Set(); } }, null);
                done.Wait();
                if (error != null) throw error;
            }
        }
    }
}
