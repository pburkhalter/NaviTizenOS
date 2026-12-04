using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Kit;

namespace Navi
{
    /// <summary>
    /// What the background service (the API) and the developer server ask of the UI (Android: the intents MainActivity
    /// handles and the API's calls on its main thread). They arrive through AppControl (Program: raises Navi), the
    /// MessagePort "navi.ui" (<see cref="Listen"/>: no raise; a request with an id gets its answer on the service's port)
    /// or LocalServer, and run on the UI thread: "open" a page (with a view, a settings category or a library item's
    /// details), "home" (Start with nothing selected, like the Menu key of the Android box), "key" (one key of the remote,
    /// only while Navi is in front), "player" (its state, or a command of POST /player), "play" (a library item in Navi's
    /// player), "say" a fairy message, "pair" (show the open pairing requests), "input" (step aside so the TV shows the
    /// input it just switched to), "omni" (a title the API brought to the front: route omni, while the page exists).
    /// </summary>
    static class Commands
    {
        /// <summary>The argument names a command may carry ("navi.&lt;name&gt;").</summary>
        public static readonly string[] Args =
            { "screen", "view", "category", "item", "back", "home", "key", "body", "brief", "start", "audio", "subtitle", "text", "seconds", "id", "omni" };

        /// <summary>A play that arrives while Navi is not in front yet waits for it this many times 100 ms (AppControl raises it).</summary>
        const int FrontTries = 30;

        static Tizen.Applications.Messages.MessagePort port;

        /// <summary>
        /// The MessagePort "navi.ui" (trusted: only apps of this package's signer reach it): commands that must not raise
        /// Navi, and the service's requests, each answered on the service's port "navi.service" by its id. Once, at start.
        /// </summary>
        public static void Listen()
        {
            try
            {
                port = new Tizen.Applications.Messages.MessagePort(UiProtocol.UiPort, true);
                port.MessageReceived += (s, e) =>
                {
                    // An item a message leaves out is null, also where the bundle throws for it.
                    string Item(string k)
                    {
                        try { return e.Message.TryGetItem(k, out string v) ? v : null; }
                        catch { return null; }
                    }
                    var cmd = Item(UiProtocol.Command);
                    var id = Item(UiProtocol.Request);
                    var args = new Dictionary<string, string>();
                    foreach (var k in Args)
                        if (Item(UiProtocol.ArgPrefix + k) is string v) args[k] = v;
                    if (string.IsNullOrEmpty(cmd)) return;
                    Ui.Post(() =>
                    {
                        var r = Run(cmd, args);
                        if (!string.IsNullOrEmpty(id)) Reply(id, r);
                    });
                };
                port.Listen();
            }
            catch (Exception e) { Diag.Note("messageport: " + e.Message); }
        }

        /// <summary>The answer to the service's request [id].</summary>
        static void Reply(string id, UiReply r)
        {
            try
            {
                using (var b = new Tizen.Applications.Bundle())
                {
                    foreach (var kv in r.Items(id)) b.AddItem(kv.Key, kv.Value);
                    port.Send(b, TvApps.ServiceId, UiProtocol.ServicePort, true);
                }
            }
            catch (Exception e) { Diag.Note("messageport reply: " + e.Message); }
        }

        /// <summary>Runs [cmd] with [args] (UI thread); the answer for the service (a refusal says why, with the API's status).</summary>
        public static UiReply Run(string cmd, IDictionary<string, string> args)
        {
            var app = App.Live;
            if (app == null) return UiReply.Refused(503, "Navi is starting; try again in a moment.");
            string Arg(string k) => args.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v) ? v : null;
            // The player's state is read often (GET /state): not worth a note.
            if (cmd != "player" || Arg("body") != null)
                Diag.Note("command " + cmd + (Arg("screen") != null ? " " + Arg("screen") : Arg("key") != null ? " " + Arg("key") : ""));
            try
            {
                switch (cmd)
                {
                    case "open":
                        return Answer(Navigate(Arg("screen") ?? Nav.Start, Arg("view"), Arg("category"), Arg("item"), back: false, home: false));
                    case "navigate":
                        return Answer(Navigate(Arg("screen"), Arg("view"), Arg("category"), Arg("item"), Arg("back") == "true", Arg("home") == "true"));
                    case "home":
                        app.Home();
                        return UiReply.Done();
                    case "key":
                        return Key(app, Arg("key"));
                    case "player":
                        return Player(Arg("body"), Arg("brief") == "true");
                    case "play":
                        return Play(app, Arg("item"), Arg("start"), Arg("audio"), Arg("subtitle"));
                    case "say":
                        var text = Arg("text");
                        if (text == null) return UiReply.Refused(400, "text missing");
                        app.Say(text, int.TryParse(Arg("seconds"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 6);
                        return UiReply.Done();
                    case "pair":
                        // Never over a video (the service asks only while Navi is in front; the player may have begun).
                        if (Playback.PlayerScreen.Active) return UiReply.Done();
                        app.Wake();
                        app.CheckPairing();
                        return UiReply.Done();
                    case "input":
                        app.StepAside();
                        return UiReply.Done();
                    case "weather":
                        // The service stored or removed an own weather picture: read the folder once (a worker).
                        Navi.Core.Data.WeatherArt.Refresh();
                        return UiReply.Done();
                    case "notifications":
                        // The API cleared a profile's titles (the bell, owner 2026-12-04): the file read again (a worker).
                        Notifications.Reload();
                        return UiReply.Done();
                    case "profile":
                        // POST /profiles/active (I1, admin): the UI switches, so its pages ask anew (the service checked the login).
                        var pid = Arg("id");
                        if (pid == null) return UiReply.Refused(400, "id missing");
                        Profiles.Use(pid, ok => { if (ok) app.Kit?.ProfileInitial(); else Diag.Note("profile: the switch failed"); });
                        return UiReply.Done();
                    case "dictation":
                        // The phone page's search field (H1): Suche takes the words when it waits for them.
                        return PhoneDictation.Deliver(Arg("text") ?? "") ? UiReply.Done() : UiReply.Refused(409, "Suche is not waiting for words.");
                    case "omni":
                        // POST /api/v1/omni (Android 96f3733): the service resolved the title; its page shows it (a newer one wins).
                        var omni = OmniContent.Parse(Arg("omni"));
                        if (omni == null) return UiReply.Refused(400, "omni missing");
                        if (!Omni.PageAvailable) return UiReply.Refused(503, Omni.Unavailable);
                        Omni.Pending = omni;
                        // Over the page shown (Back returns to it, Android's nav.open); a page showing already takes it at once.
                        app.Present(Routes.Omni);
                        app.Current?.ShowView(Routes.Omni);
                        return UiReply.Done();
                    default:
                        return UiReply.Refused(400, "unknown command '" + cmd + "'");
                }
            }
            catch (Exception e)
            {
                // Never out of a UI callback (it would end the app); the service hears what went wrong.
                Diag.Note("command " + cmd + ": " + e.GetType().Name + " " + PluginRegistry.Scrub(e.Message));
                return UiReply.Refused(500, "Navi could not do it: " + PluginRegistry.Scrub(e.Message));
            }
        }

        static UiReply Answer(string error) => error == null ? UiReply.Done() : UiReply.Refused(400, error);

        /// <summary>One key of the remote (a DALi name of <see cref="ApiArgs.Keys"/>) into Navi's own window: its page or its player.</summary>
        static UiReply Key(App app, string key)
        {
            if (key == null || key == ApiArgs.Menu || ApiArgs.Keys.All(k => k.Value != key)) return UiReply.Refused(400, "unknown key '" + key + "'");
            if (!app.IsVisible) return UiReply.Refused(409, ApiActions.NotInFront);
            app.Press(key);
            return UiReply.Done("ok");
        }

        /// <summary>The player's state ([brief]: GET /state's part), or the command [body] of POST /player (its own words or refusal).</summary>
        static UiReply Player(string body, bool brief)
        {
            var p = Playback.PlayerScreen.Live;
            if (body == null) return UiReply.Done(data: p?.Remote.State(brief) ?? new Dictionary<string, object> { ["active"] = false });
            if (p == null) return UiReply.Refused(409, ApiActions.NoVideo);
            try { return UiReply.Done(p.Remote.Run(ApiArgs.Player(Json.Parse(body) as Dictionary<string, object> ?? new Dictionary<string, object>()))); }
            catch (ApiError e) { return UiReply.Refused(e.Status, e.Message); }
        }

        /// <summary>
        /// Plays library item [item] in Navi's player, at [start] ms or at the saved position without asking (the API: nobody
        /// may be there to answer), with the API's track wishes. Raised by AppControl, Navi may not be in front yet: the
        /// player opens once it is (a player of a paused app would end with its pause).
        /// </summary>
        static UiReply Play(App app, string item, string start, string audio, string subtitle)
        {
            if (item == null) return UiReply.Refused(400, "item missing");
            long startMs = long.TryParse(start, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms >= 0 ? ms : Playback.PlayerScreen.Resume;
            int tries = 0;
            void Go()
            {
                if (App.Live != app) return;
                if (!app.IsVisible && ++tries < FrontTries) { MainTimer.After(100, Go); return; }
                app.PlayMedia(item, null, startMs, audio, subtitle);
            }
            Go();
            return UiReply.Done("ok");
        }

        /// <summary>
        /// Developer (LocalServer POST /navigate): the API's navigate body, checked like the API's (<see cref="ApiArgs.Navigate"/>),
        /// so the preview replays the reference shots' steps. An error text, or null.
        /// </summary>
        public static string Developer(Dictionary<string, object> body)
        {
            NavigateArgs a;
            try { a = ApiArgs.Navigate(body, ApiActions.Categories); }
            catch (ApiError e) { return e.Message; }
            // Counted like a key (/perf's key frames: tools/measure.py opens pages this way), not in the keys' statistics;
            // like a key it brings the fairy back (her frames close the key's frame).
            App.Live?.Wake();
            Diag.KeyBegin("navigate " + (a.ItemId != null ? "item" : a.Home ? "start" : a.Back ? "back" : a.Screen) + (a.View != null ? " " + a.View : "") + (a.Category != null ? " " + a.Category : ""));
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var error = Navigate(a.Screen, a.View, a.Category, a.ItemId, a.Back, a.Home);
            Diag.KeyEnded((float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency));
            return error;
        }

        /// <summary>
        /// The API's navigate (docs/api.md → Navigation): [back] like the remote's Back (also in the player), [home] Start
        /// with nothing selected, [item] a library item's details page on Ansehen, else
        /// [screen] (a destination, a section such as "for_you", or a subpage such as "phone") with a [view] of the page or a
        /// settings [category]. A view of Filme/Serien is kept as the active profile's look of that library
        /// (<see cref="ProfilePreferences.SelectView"/>, as its Darstellung panel keeps it), so its overview opens in it here and later. An error text when [screen] is
        /// neither, or not available here (no plugin for it, hidden).
        /// </summary>
        public static string Navigate(string screen, string view, string category, string item, bool back, bool home)
        {
            var app = App.Live;
            if (app == null) return "Navi is not running";
            if (back)
            {
                if (!app.IsVisible) return ApiActions.NotInFront;
                app.Press("XF86Back");
                return null;
            }
            if (home) { app.Home(); return null; }
            if (item != null)
            {
                app.Enter(Nav.Watch);
                app.Current?.ShowItem(item);
                return null;
            }
            var s = (screen ?? Nav.Start).Trim().ToLowerInvariant();
            var d = Nav.Get(s);
            if (d != null && PluginRegistry.Ready && !Nav.Available(d, PluginRegistry.Config))
                return "'" + s + "' is not available on this TV (no plugin for it, or hidden).";
            if (d == null && !IsSubpage(s))
                return "Unknown screen '" + screen + "'. Possible: " + string.Join(", ", Nav.Keys) + ", " + Routes.Wizard + ", " + Routes.Phone + ", setup:<plugin>";
            // The active profile's look of that library (Android 96f3733: on the library's server, else this TV's config).
            if (view != null && (s == "movies" || s == "series") && PluginRegistry.Ready) ProfilePreferences.SelectView(s, view);
            app.Enter(s, category);
            if (view != null) app.Current?.ShowView(view);
            return null;
        }

        static bool IsSubpage(string key)
        {
            switch (Routes.Parse(key))
            {
                case Routes.Route.Setup r: return PluginRegistry.Get(r.PluginId) != null;
                case Routes.Route.Page p: return p.Key == Routes.Wizard || p.Key == Routes.Phone;
                default: return true;
            }
        }
    }
}
