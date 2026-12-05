using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Data;
using Navi.Core.Util;
using static Navi.Core.Strings;
using Console = Navi.Core.Content.Console;

namespace Navi.Core.Summary
{
    /// <summary>
    /// The live summary of one destination behind Start's cards (Android's summary/Summaries.kt;
    /// docs/navigation.md → Start styles). It is made from the content repositories (<see cref="MediaRepo"/>,
    /// <see cref="MusicRepo"/>, <see cref="GamesRepo"/>, <see cref="HomeRepo"/>): their caches (no second request for what
    /// a page asked already), their demo stand-ins (ui.demo) and their one rule per area. Asked on the main thread; the
    /// repositories answer on the main thread.
    /// </summary>
    public interface ISummarySource
    {
        /// <summary>How often Start asks again while it is visible (ms).</summary>
        long RefreshMs { get; }

        /// <summary>
        /// Asks; [cb] on the main thread, possibly twice (what is known, then a fresh answer): the summary (null = nothing to
        /// show: the card shows its title and subtitle), or failed true (offline: the card keeps what it shows).
        /// </summary>
        void Load(Action<DestinationSummary, bool> cb);

        /// <summary>A control of the card (<see cref="SummaryAction.Id"/>); [say] gets a message for the person (main thread), if there is one.</summary>
        void Perform(string actionId, Action<string> say);

        /// <summary>While Start shows the card: changes pushed to [onChange] (main thread). Null = no pushes (the rhythm asks).</summary>
        IDisposable Watch(Action onChange);
    }

    /// <summary>Android's defaults of <see cref="ISummarySource"/>: nothing to perform, no pushes.</summary>
    public abstract class SummarySourceBase : ISummarySource
    {
        public abstract long RefreshMs { get; }
        public abstract void Load(Action<DestinationSummary, bool> cb);
        public virtual void Perform(string actionId, Action<string> say) => say(null);
        public virtual IDisposable Watch(Action onChange) => null;
    }

    public static class Summaries
    {
        /// <summary>
        /// The source of a Start entry, or null (the card shows its title and subtitle). Cheap: no network. [sourceShown]
        /// (Tizen): runs on the main thread after the Spielen card put a console on the TV (the UI steps aside:
        /// App.StepAside); null = nothing.
        /// </summary>
        public static ISummarySource Source(string key, Action sourceShown = null)
        {
            switch (key)
            {
                case "watch": return new WatchSummary();
                // Filme and Serien as cards of their own (owner 2026-11-29, Android 123ef79): config `start` may name them.
                case "movies": return new SectionSummary(MediaKind.Movie);
                case "series": return new SectionSummary(MediaKind.Series);
                case "music": return new MusicSummary();
                case "play": return new PlaySummary(sourceShown);
                case "home": return new HomeSummary();
                // Apps (owner 2026-12-04, Android 1f2ae65): the app used last, live TV with what runs.
                case "apps": return new AppsSummary();
                default: return null;
            }
        }
    }

    /// <summary>
    /// Ansehen: what to continue watching (artwork, episode, progress), from the library's "Weiterschauen"
    /// (<see cref="MediaRepo"/>), and „Weiter ansehen ›“ (id <see cref="Resume"/> + the item's id: the Start page plays it
    /// from where it stopped, without the question).
    /// </summary>
    public sealed class WatchSummary : SummarySourceBase
    {
        /// <summary>The card's button: <see cref="SummaryAction.Id"/> = this + the item's id.</summary>
        public const string Resume = "resume:";

        /// <summary>„Ansehen ›“: <see cref="SummaryAction.Id"/> = this + the item's id; Start opens its details on the card's section.</summary>
        public const string Details = "details:";

        // The resume list changes only after watching (MediaRepo drops it then); Start asks again when it is shown anyway,
        // and when the library's answers changed (MediaRepo.Listen: back from playback, another profile).
        public override long RefreshMs => 5 * 60_000L;

        public override IDisposable Watch(Action onChange) => MediaRepo.Listen(onChange);

        public override void Load(Action<DestinationSummary, bool> cb)
        {
            if (!MediaRepo.Ready()) { cb(null, false); return; }
            MediaRepo.ContinueWatching(list =>
            {
                if (list == null) { cb(null, true); return; }
                var item = list.FirstOrDefault();
                if (item == null) { cb(null, false); return; }
                cb(new DestinationSummary(
                    status: T("start.card.watch.resume"),
                    title: item.Title,
                    detail: item.Subtitle,
                    image: item.Image(ImageKind.Backdrop, 480),
                    progress: item.Progress,
                    actions: new[] { new SummaryAction(Resume + item.Id, T("start.card.watch.action"), "chevron_right") }), false);
            });
        }

        /// <summary>The button plays (the Start page does that: the player lives in the UI); nothing to do here.</summary>
        public override void Perform(string actionId, Action<string> say) => say(null);
    }

    /// <summary>
    /// Musik: what plays (album cover, title, artist, prev / play-pause / next), else what played last; over every ready
    /// music service by <see cref="MusicRepo"/>'s rule (the first that plays, else the first that has something).
    /// </summary>
    public sealed class MusicSummary : SummarySourceBase
    {
        readonly bool highResolution;

        /// <param name="highResolution">The full-screen Start (<see cref="SpotlightSummaries"/>): the large cover when the service has one.</param>
        public MusicSummary(bool highResolution = false) { this.highResolution = highResolution; }

        // The Musik page asks every 5 s while visible; Start is calmer.
        public override long RefreshMs => 10_000L;
        MusicEntry recent;
        bool playing;
        /// <summary>The service the card shows (its controls go there).</summary>
        MusicSource shown;

        public override void Load(Action<DestinationSummary, bool> cb)
        {
            if (!MusicRepo.Ready()) { cb(null, false); return; }
            MusicRepo.Glance(g =>
            {
                // Nobody answered (offline): the card keeps what it shows.
                if (g == null) { cb(null, true); return; }
                var n = g.Now;
                if (n != null)
                {
                    var np = n.Np;
                    recent = null;
                    shown = n.Service;
                    playing = np.Playing;
                    cb(new DestinationSummary(
                        status: T("start.card.music.album"),
                        title: np.Album ?? np.Title,
                        detail: np.Playing ? np.Artist : T("start.card.music.paused", np.Artist),
                        image: (highResolution ? np.LargeImageUrl : null) ?? np.ImageUrl, imageShape: ArtShape.Square,
                        progress: np.DurationMs > 0 ? Math.Max(0f, Math.Min(1f, (float)np.ProgressMs / np.DurationMs)) : -1f,
                        actions: Controls(np.Playing)), false);
                    return;
                }
                playing = false;
                recent = g.Last;
                shown = g.Last?.Service;
                var item = g.Last?.Item;
                if (item == null) { cb(null, false); return; }
                cb(new DestinationSummary(
                    status: T("start.card.music.last"), title: item.Title, detail: item.Subtitle,
                    image: (highResolution ? item.LargeImageUrl : null) ?? item.ImageUrl, imageShape: ArtShape.Square, actions: Controls(false)), false);
            });
        }

        public override void Perform(string actionId, Action<string> say)
        {
            Action<string> done = err => say(err == null ? null : err.Length == 0 ? T("common.error") : err);
            var r = recent;
            // Nothing active on any device: "play" starts the last played track instead of a dead toggle.
            var c = MusicControls.Of(actionId);
            if (c == null) { say(null); return; }
            if (c == MusicControl.Toggle && r != null && !playing) { MusicRepo.Play(r, done); return; }
            var target = shown ?? MusicRepo.Sources().FirstOrDefault();
            if (target != null) MusicRepo.Control(target, c.Value, done);
            else say(null);
        }

        public static IReadOnlyList<SummaryAction> Controls(bool playing) => new[]
        {
            new SummaryAction(MusicControl.Previous.Id(), T("music.previous"), "skip_previous"),
            new SummaryAction(MusicControl.Toggle.Id(), T("music.play_pause"), playing ? "pause" : "play_fill"),
            new SummaryAction(MusicControl.Next.Id(), T("music.next"), "skip_next"),
        };
    }

    /// <summary>
    /// Spielen: the console that matters now (the one online, else the one of the last played game, else the first) with
    /// its card art, and „Konsole öffnen ›“ to put it on the TV (<see cref="GamesRepo"/>: the same consoles and game data as
    /// the Spielen pages).
    /// </summary>
    public sealed class PlaySummary : SummarySourceBase
    {
        readonly Action sourceShown;
        readonly bool fullscreen;

        /// <param name="sourceShown">Tizen: after a console is on the TV (the UI steps aside); null = nothing.</param>
        /// <param name="fullscreen">The full-screen Start (<see cref="SpotlightSummaries"/>): the console's name, the game or its input.</param>
        public PlaySummary(Action sourceShown = null, bool fullscreen = false) { this.sourceShown = sourceShown; this.fullscreen = fullscreen; }

        // GamesRepo asks the game accounts at most every 5 minutes for every page and card together.
        public override long RefreshMs => 5 * 60_000L;

        public override void Load(Action<DestinationSummary, bool> cb) => GamesRepo.Consoles(list => cb(Make(list, fullscreen), false));

        static DestinationSummary Make(IReadOnlyList<Console> consoles, bool fullscreen)
        {
            if (consoles.Count == 0) return null;
            var online = consoles.FirstOrDefault(c => c.Online);
            // The console of the last played game (the first of equals).
            Console lastConsole = null;
            PlayedTitle lastGame = null;
            foreach (var c in consoles)
                if (c.Recent.Count > 0 && (lastGame == null || (c.Recent[0].LastPlayed ?? 0) > (lastGame.LastPlayed ?? 0)))
                { lastConsole = c; lastGame = c.Recent[0]; }
            var con = online ?? lastConsole ?? consoles[0];
            var game = ReferenceEquals(online, con) ? con.Playing : null;
            var played = ReferenceEquals(lastConsole, con) ? lastGame : null;
            string title, detail;
            if (fullscreen) title = con.Name;
            else if (ReferenceEquals(online, con)) title = T("start.card.play.online", con.Short);
            else if (played != null) title = played.Name;
            else title = con.Name;
            if (fullscreen) detail = game?.Name ?? InputOf(con.SourceRef);
            else if (game != null) detail = T("start.card.play.playing", game.Name);
            else if (ReferenceEquals(online, con) && played != null) detail = T("start.card.play.last_game", played.Name);
            else if (played?.LastPlayed != null) detail = T("start.card.play.last_played", TimeText.Ago(played.LastPlayed ?? 0L));
            else if (con.SourceRef.Length == 0) detail = T("start.card.play.not_detected");
            else detail = InputOf(con.SourceRef);
            return new DestinationSummary(
                status: T("start.card.play.ready"),
                title: title,
                detail: detail,
                // Full screen the whole 1920 picture, on a card the small one (Android 6dd827b).
                image: fullscreen ? GamesRepo.WallUrl(con.Id) : GamesRepo.ArtUrl(con.Id),
                // The console stands at the right of its art (res/sources): a narrow card keeps that side (Android d9e6c57).
                imageAlignX: 1f,
                actions: new[] { new SummaryAction("start:" + con.Id, T("start.card.play.action"), "chevron_right") });
        }

        /// <summary>"samsungtv:HDMI3" → "HDMI3" (Kotlin's substringAfter(':')).</summary>
        static string InputOf(string sourceRef)
        {
            int i = sourceRef.IndexOf(':');
            return i >= 0 ? sourceRef.Substring(i + 1) : sourceRef;
        }

        public override void Perform(string actionId, Action<string> say)
        {
            var c = GamesRepo.ConsoleOf(actionId.StartsWith("start:", StringComparison.Ordinal) ? actionId.Substring(6) : actionId);
            if (c == null) { say(null); return; }
            GamesRepo.Start(c, err =>
            {
                if (err == null) sourceShown?.Invoke();
                say(string.IsNullOrEmpty(err) ? null : err);
            });
        }
    }

    /// <summary>
    /// Zuhause: the weather (config home.weather, else the home's first weather entity, <see cref="HomeRepo.Weather()"/>:
    /// its picture for the condition by day or night — <see cref="WeatherArt"/>, an own one when uploaded —, the
    /// temperature „18°“, „Bern · Sonnig“ in the plugin's words) and two mini tiles, the first two favourites (config
    /// home.favorites) with their live values; OK opens their control page (<see cref="SummaryAction.Opens"/>, id
    /// <see cref="Open"/> + entity: the Start page opens it, nothing is switched here). Without favourites one wide button
    /// „Favoriten wählen ›“ (<see cref="Pick"/>: the Start page opens Zuhause's favourites page), with or without a weather
    /// (owner 2026-11-28: every live card has its action row; Android 4c43097). The status line is „Nicht alles
    /// erreichbar“ while a shown favourite is unavailable, else the place with a weather (config location.name), else
    /// „Zuhause in Balance“; with neither a weather nor favourites the Start subtitle. States from <see cref="HomeRepo"/>,
    /// pushed while the card shows.
    /// </summary>
    public sealed class HomeSummary : SummarySourceBase
    {
        /// <summary>A favourite's mini tile: <see cref="SummaryAction.Id"/> = this + its entity id.</summary>
        public const string Open = "open:";
        /// <summary>„Favoriten wählen ›“ (no favourites yet): Zuhause's favourites page.</summary>
        public const string Pick = "pick-favorites";
        /// <summary>Fokus's Home: „Szene starten“ runs the featured scene (<see cref="SummaryAction.Id"/> = this + its id).</summary>
        const string SceneStart = "scene-start:";

        /// <summary>
        /// Fokus's Home (Android's HomeSummary featureScene, 1f2ae65): a favourite scene (else the first one shown on Zuhause)
        /// with „Szene starten“ instead of the weather; the weather card when the home has no scene.
        /// </summary>
        readonly bool featureScene;
        HomeRepo.Scene featured;
        /// <summary>
        /// The full-screen Start's last slide (owner 2026-12-05, Android 33b577d + e212c68): „Zuhause“ over the temperature,
        /// the place and the condition below, the weather picture or else Zuhause's own art as the backdrop, and one button
        /// „Zuhause öffnen“ (owner: „nicht Favoriten, sondern einfach öffnen“; id „home“: the slide navigates to the area).
        /// </summary>
        readonly bool fullscreen;

        public HomeSummary(bool featureScene = false, bool fullscreen = false) { this.featureScene = featureScene; this.fullscreen = fullscreen; }

        // Changes are pushed (Watch); the rhythm is only a fallback for a home without push.
        public override long RefreshMs => 10 * 60_000L;

        /// <summary>The favourites the mini tiles show.</summary>
        static IReadOnlyList<string> Favs() => HomeRepo.Favorites().Take(2).ToList();

        /// <summary>What the card shows: the weather (when known) and the favourites.</summary>
        static List<string> Ids()
        {
            var w = HomeRepo.Weather();
            return (w != null ? new[] { w } : new string[0]).Concat(Favs()).Distinct().ToList();
        }

        public override IDisposable Watch(Action onChange)
        {
            if (!HomeRepo.Ready()) return null;
            var states = HomeRepo.Watch(Ids(), s => onChange());
            // A new own weather picture (the phone page while Start shows; the service stores it and tells the UI) is a change too.
            var art = WeatherArt.Watch(onChange);
            return new Both(states, art);
        }

        sealed class Both : IDisposable
        {
            readonly IDisposable a, b;
            public Both(IDisposable a, IDisposable b) { this.a = a; this.b = b; }
            public void Dispose() { a?.Dispose(); b?.Dispose(); }
        }

        public override void Load(Action<DestinationSummary, bool> cb)
        {
            if (!HomeRepo.Ready()) { cb(null, false); return; }
            if (!featureScene) { Weather(cb); return; }
            HomeRepo.Scenes(null, found =>
            {
                var hidden = PluginRegistry.Config?.HiddenHomeItems(Config.HomeShelf.Scenes) ?? new HashSet<string>();
                var allowed = (found ?? new HomeRepo.Scene[0]).Where(x => !hidden.Contains(x.Id)).ToList();
                var favs = Favs();
                var scene = allowed.FirstOrDefault(x => favs.Contains(x.Id)) ?? allowed.FirstOrDefault();
                featured = scene;
                if (scene == null) { Weather(cb); return; }
                cb(new DestinationSummary(
                    status: T("home.scene"), title: scene.Name, detail: T("home.scene"),
                    image: Images.Asset + "designs/clear/living-room.jpg",
                    actions: new[] { new SummaryAction(SceneStart + scene.Id, T("start.card.home.start_scene"), "play_fill") }), false);
            });
        }

        void Weather(Action<DestinationSummary, bool> cb)
        {
            // Which entity is the weather may have to be asked first (none chosen: the home's first one).
            HomeRepo.Weather(_ =>
            {
                var ids = Ids();
                if (ids.Count == 0) { cb(Make(), false); return; }
                // Pushed states are in HomeRepo's cache; those not known yet are asked once. The weather picture is the one
                // the last reading of the own pictures names (Start reads them when it shows, the service says when it stored
                // one: Watch); no folder reading per load.
                void Answer() => cb(Make(), false);
                var missing = ids.Where(id => HomeRepo.State(id) == null).ToList();
                if (missing.Count == 0) { Answer(); return; }
                HomeRepo.Fetch(missing, (r, _) => { if (r == null) cb(null, true); else Answer(); });
            });
        }

        DestinationSummary Make()
        {
            var favs = Favs();
            // An unreachable weather shows like none (Zuhause's own art, no lines).
            var weather = HomeRepo.Weather();
            var w = weather != null ? HomeRepo.State(weather) : null;
            if (w != null && (!w.Available || w.Kind != DeviceKind.Weather)) w = null;
            int unavailable = favs.Count(id => HomeRepo.State(id)?.Available == false);
            var cfg = PluginRegistry.Config;
            var place = cfg?.LocationName ?? "";
            string condition = "", image = null;
            if (w != null)
            {
                // The home plugin's words for the condition (structure review 2026-11-28: no longer cut out of its display,
                // which another home plugin words its own way; Android 8a414c0's EntityState.weatherText).
                condition = Capitalized(w.WeatherText ?? "");
                bool night = w.WeatherNight || Sun.IsNight(Clock.Now, cfg?.LocationLat ?? Config.DefaultLat, cfg?.LocationLon ?? Config.DefaultLon);
                image = WeatherArt.Url(WeatherArt.Id(w.Weather ?? WeatherCondition.Cloudy, night));
            }
            if (fullscreen) return Slide(w, favs, unavailable, place, condition, image);
            IReadOnlyList<SummaryAction> actions = favs.Count == 0
                ? new List<SummaryAction> { new SummaryAction(Pick, T("start.card.home.pick_favorites"), "chevron_right") }
                : favs.Select(MiniTile).ToList();
            return new DestinationSummary(
                // The place goes with the weather; without one the card says how the home is (with nothing to show: the
                // Start subtitle).
                status: unavailable > 0 ? T("start.card.home.attention") : w != null && place.Length > 0 ? place
                    : w == null && favs.Count == 0 ? "" : T("start.card.home.balance"),
                title: w?.Value ?? "",
                detail: w != null ? string.Join(" · ", new[] { place, condition }.Where(x => x.Length > 0)) : "",
                image: image,
                actions: actions);
        }

        /// <summary>
        /// The full-screen slide: the temperature as its title (without a weather „Zuhause in Balance“, or „Zuhause“ when
        /// something is unreachable or nothing is chosen) and „Zuhause öffnen“ (id <c>home</c>: the slide navigates to the area).
        /// </summary>
        static DestinationSummary Slide(EntityState w, IReadOnlyList<string> favs, int unavailable, string place, string condition, string image)
        {
            var temperature = string.IsNullOrEmpty(w?.Value) ? null : w.Value;
            return new DestinationSummary(
                status: unavailable > 0 ? T("start.card.home.attention") : temperature == null && favs.Count == 0 ? "" : T("nav.home"),
                title: temperature ?? (favs.Count == 0 || unavailable > 0 ? T("nav.home") : T("start.card.home.balance")),
                detail: w != null ? string.Join(" · ", new[] { place, condition }.Where(x => x.Length > 0)) : favs.Count == 0 ? T("nav.home.start") : "",
                image: image ?? Images.Asset + "designs/clear/living-room.jpg",
                actions: new[] { new SummaryAction("home", T("settings.open_area", T("nav.home")), "open") });
        }

        /// <summary>A favourite's mini tile: its name and live value; OK opens its control page (a scene's page).</summary>
        static SummaryAction MiniTile(string id)
        {
            var s = HomeRepo.State(id);
            // A scene (no state of its own in most homes) reads its name and "Szene", a chosen one by its label whatever
            // state its entity has (a switch used as „Gute Nacht“); a device its live value ("75 %").
            var scene = HomeRepo.ChosenScene(id);
            if (scene != null || s == null || s.Kind == DeviceKind.Scene || s.Kind == DeviceKind.Script)
                return new SummaryAction(Open + id, scene?.Name ?? HomeRepo.Name(id), "", T("home.scene"), false, tile: true, opens: true);
            return new SummaryAction(Open + id, HomeRepo.Name(id), "", !s.Available ? T("home.offline") : HomeText.Value(s),
                HomeBoard.IsOn(s), tile: true, opens: true);
        }

        /// <summary>„Sonnig“, „Leicht bewölkt“: the card's condition starts upper-case whatever the service's words do.</summary>
        static string Capitalized(string s) => s.Length == 0 ? s : char.ToUpper(s[0], I18n.Locale) + s.Substring(1);

        /// <summary>A favourite and „Favoriten wählen ›“ open (the Start page does that); Fokus's „Szene starten“ runs its scene.</summary>
        public override void Perform(string actionId, Action<string> say)
        {
            var scene = featured;
            if (scene == null || actionId != SceneStart + scene.Id) { say(null); return; }
            HomeRepo.Activate(scene, error => say(error ?? T("home.scene_done", scene.Name)));
        }
    }
}
