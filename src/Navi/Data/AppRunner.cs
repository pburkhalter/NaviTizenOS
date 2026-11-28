using System;
using System.Collections.Generic;
using Navi.Core;
using Tizen.Applications;

namespace Navi
{
    /// <summary>
    /// Other apps for the plugins (<see cref="IAppHost"/> of the UI app and of the background service: this file is
    /// compiled into both): whether one is installed and how it runs, and a launch with data (one AppControl). Calls into
    /// the TV's app manager (IPC): never on the UI thread.
    /// </summary>
    internal static class AppRunner
    {
        /// <summary>Whether [appId] is installed and how it runs now.</summary>
        public static AppRun State(string appId)
        {
            try
            {
                using (var a = ApplicationManager.GetInstalledApplication(appId))
                    // An unknown id throws on the TV and answers without a label in the preview: not installed (Apps.Lookup's rule).
                    if (a == null || string.IsNullOrEmpty(a.ApplicationId) || string.IsNullOrEmpty(a.Label)) return AppRun.Missing;
            }
            catch (Exception) { return AppRun.Missing; }
            try
            {
                if (!ApplicationManager.IsRunning(appId)) return AppRun.Stopped;
                using (var ctx = new ApplicationRunningContext(appId))
                    return ctx.State == ApplicationRunningContext.AppState.Foreground ? AppRun.Front : AppRun.Background;
            }
            catch (Exception) { return AppRun.Stopped; } // it ended between the two calls
        }

        /// <summary>One launch request for [appId] with [operation] (null = Tizen's default) and the string extras [extra].</summary>
        public static void Launch(string appId, string operation, IReadOnlyDictionary<string, string> extra)
        {
            var c = new AppControl { ApplicationId = appId, Operation = string.IsNullOrEmpty(operation) ? AppControlOperations.Default : operation };
            if (extra != null)
                foreach (var kv in extra) c.ExtraData.Add(kv.Key, kv.Value);
            AppControl.SendLaunchRequest(c);
        }
    }
}
