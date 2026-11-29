using System;
using Navi.Core;
using Tizen.Applications;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// A web trailer in the TV's YouTube app (E4; team-lead 2026-11-29, Samsung's app control: the app id and the extra
    /// data "PAYLOAD" = "#play=&lt;videoId&gt;"). Offered only while the app is installed (looked up once on a worker; the Q60R
    /// launched `111299001912`, its list names `9Ur5IzDKqV.TizenYouTube`) and no launch failed in this run: a launch the app
    /// manager refuses, or a reply that says it failed, takes the button away and the fairy says so. Whether the app plays
    /// the video from the payload is a device check (docs/device-checks.md).
    /// </summary>
    static class YouTubeApp
    {
        /// <summary>The ids Samsung's YouTube app has had (the app control's, the store's), in the order tried.</summary>
        static readonly string[] Ids = { "111299001912", "9Ur5IzDKqV.TizenYouTube" };

        /// <summary>The installed one: null not looked up yet, "" none.</summary>
        static volatile string appId;
        static volatile bool failed, looking;

        /// <summary>The app can take a trailer now (false until <see cref="Warm"/> found it).</summary>
        public static bool Ready => !failed && !string.IsNullOrEmpty(appId);

        /// <summary>Looks the app up once, on a worker (the app manager is an IPC call).</summary>
        public static void Warm()
        {
            if (appId != null || looking) return;
            looking = true;
            Bg.Io.StartNew(() =>
            {
                string found = "";
                foreach (var id in Ids)
                    if (AppRunner.State(id) != AppRun.Missing) { found = id; break; }
                appId = found;
                looking = false;
                Diag.Note("youtube: " + (found.Length > 0 ? found : "not installed"));
            });
        }

        /// <summary>Opens [videoId] in the YouTube app (Navi pauses behind it); a failure says so and hides the button.</summary>
        public static void Play(string videoId)
        {
            var id = appId;
            if (string.IsNullOrEmpty(id) || failed) return;
            Bg.Io.StartNew(() =>
            {
                try
                {
                    // AppStarted comes back once the app runs (true: ask for that event), Failed when it could not take it.
                    var c = new AppControl(true) { ApplicationId = id, Operation = AppControlOperations.Default };
                    c.ExtraData.Add("PAYLOAD", "#play=" + videoId);
                    AppControl.SendLaunchRequest(c, (request, reply, result) =>
                    {
                        Diag.Note("youtube: " + result);
                        if (result == AppControlReplyResult.Failed) Fail("the app refused the trailer");
                    });
                }
                catch (Exception e) { Fail(e.GetType().Name + " " + e.Message); }
            });
        }

        static void Fail(string why)
        {
            failed = true;
            Diag.Note("youtube: " + why + "; no trailer button in this run");
            Ui.Post(() => App.Live?.Say(T("action.failed"), 4));
        }
    }
}
