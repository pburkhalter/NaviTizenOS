using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Navi.Core.Player;

namespace Navi.Core.Api
{
    /// <summary>
    /// A refusal with its HTTP status (answered as <c>{"ok":false,"error":…}</c>): 400 a bad argument, 404 nothing found,
    /// 409 not possible now (no player, Navi not in front). MCP tool calls report the same message as an error.
    /// </summary>
    public class ApiError : Exception
    {
        public int Status { get; }
        public ApiError(int status, string message) : base(message) { Status = status; }
    }

    /// <summary>A track the API asks for: the track's index (as <c>GET /player</c> lists it), a language (ISO 639 code), or off. Values (Kotlin's data classes).</summary>
    public abstract class TrackArg
    {
        TrackArg() { }

        public sealed class Index : TrackArg
        {
            public int Value { get; }
            public Index(int value) { Value = value; }
            public override bool Equals(object o) => o is Index i && i.Value == Value;
            public override int GetHashCode() => Value;
            public override string ToString() => "Index(" + Value + ")";
        }

        public sealed class Language : TrackArg
        {
            public string Code { get; }
            public Language(string code) { Code = code ?? ""; }
            public override bool Equals(object o) => o is Language l && l.Code == Code;
            public override int GetHashCode() => Code.GetHashCode();
            public override string ToString() => "Language(" + Code + ")";
        }

        sealed class OffArg : TrackArg
        {
            public override string ToString() => "Off";
        }

        public static readonly TrackArg Off = new OffArg();
    }

    /// <summary>What <c>POST /play</c> plays.</summary>
    public abstract class PlayTarget
    {
        PlayTarget() { }

        public sealed class Query : PlayTarget
        {
            public string Text { get; }
            public Query(string text) { Text = text; }
            public override bool Equals(object o) => o is Query q && q.Text == Text;
            public override int GetHashCode() => Text.GetHashCode();
            public override string ToString() => "Query(" + Text + ")";
        }

        public sealed class Item : PlayTarget
        {
            public string Id { get; }
            public Item(string id) { Id = id; }
            public override bool Equals(object o) => o is Item i && i.Id == Id;
            public override int GetHashCode() => Id.GetHashCode();
            public override string ToString() => "Item(" + Id + ")";
        }

        /// <summary>The first "Weiterschauen" item.</summary>
        sealed class ContinueTarget : PlayTarget
        {
            public override string ToString() => "Continue";
        }

        public static readonly PlayTarget Continue = new ContinueTarget();

        /// <summary>A series' next-up episode.</summary>
        public sealed class SeriesNext : PlayTarget
        {
            public string Series { get; }
            public SeriesNext(string series) { Series = series; }
            public override bool Equals(object o) => o is SeriesNext s && s.Series == Series;
            public override int GetHashCode() => Series.GetHashCode();
            public override string ToString() => "SeriesNext(" + Series + ")";
        }
    }

    public sealed class PlayArgs
    {
        public PlayTarget Target { get; }
        public bool FromStart { get; }
        public TrackArg Audio { get; }
        public TrackArg Subtitle { get; }
        public bool AutoPlay { get; }
        public PlayArgs(PlayTarget target, bool fromStart, TrackArg audio, TrackArg subtitle, bool autoPlay)
        { Target = target; FromStart = fromStart; Audio = audio; Subtitle = subtitle; AutoPlay = autoPlay; }
    }

    public enum PlayerAction { Pause, Resume, Toggle, Stop, Next, Previous, Forward, Back }

    public static class PlayerActions
    {
        static readonly string[] Ids = { "pause", "resume", "toggle", "stop", "next", "previous", "forward", "back" };

        /// <summary>The API's name: "pause" … "back".</summary>
        public static string Id(PlayerAction a) => Ids[(int)a];

        public static PlayerAction? Of(string id)
        {
            int i = Array.IndexOf(Ids, id);
            return i < 0 ? (PlayerAction?)null : (PlayerAction)i;
        }

        /// <summary>Every action's name, in order.</summary>
        public static IReadOnlyList<string> All => Ids;
    }

    /// <summary>One command of <c>POST /player</c> (Android's sealed PlayerCommand; values: equal commands are equal).</summary>
    public abstract class PlayerCommand
    {
        PlayerCommand() { }

        /// <summary>[Seconds]: forward/back only (default 30 / 10).</summary>
        public sealed class Act : PlayerCommand
        {
            public PlayerAction Action { get; }
            public int Seconds { get; }
            public Act(PlayerAction action, int seconds = 0) { Action = action; Seconds = seconds; }
            public override bool Equals(object o) => o is Act a && a.Action == Action && a.Seconds == Seconds;
            public override int GetHashCode() => (int)Action * 31 + Seconds;
            public override string ToString() => "Act(" + PlayerActions.Id(Action) + ", " + Seconds + ")";
        }

        public sealed class SeekTo : PlayerCommand
        {
            public long Ms { get; }
            public SeekTo(long ms) { Ms = ms; }
            public override bool Equals(object o) => o is SeekTo s && s.Ms == Ms;
            public override int GetHashCode() => Ms.GetHashCode();
            public override string ToString() => "SeekTo(" + Ms + ")";
        }

        public sealed class SeekPercent : PlayerCommand
        {
            public double Percent { get; }
            public SeekPercent(double percent) { Percent = percent; }
            public override bool Equals(object o) => o is SeekPercent s && s.Percent.Equals(Percent);
            public override int GetHashCode() => Percent.GetHashCode();
            public override string ToString() => "SeekPercent(" + Percent.ToString(CultureInfo.InvariantCulture) + ")";
        }

        public sealed class Audio : PlayerCommand
        {
            public TrackArg Track { get; }
            public Audio(TrackArg track) { Track = track; }
            public override bool Equals(object o) => o is Audio a && Equals(a.Track, Track);
            public override int GetHashCode() => Track.GetHashCode();
            public override string ToString() => "Audio(" + Track + ")";
        }

        public sealed class Subtitle : PlayerCommand
        {
            public TrackArg Track { get; }
            public Subtitle(TrackArg track) { Track = track; }
            public override bool Equals(object o) => o is Subtitle s && Equals(s.Track, Track);
            public override int GetHashCode() => Track.GetHashCode() + 1;
            public override string ToString() => "Subtitle(" + Track + ")";
        }

        public sealed class Speed : PlayerCommand
        {
            public float Value { get; }
            public Speed(float value) { Value = value; }
            public override bool Equals(object o) => o is Speed s && s.Value.Equals(Value);
            public override int GetHashCode() => Value.GetHashCode();
            public override string ToString() => "Speed(" + ApiArgs.Fmt(Value) + ")";
        }

        /// <summary><see cref="Player.Quality.Original"/>, <see cref="Player.Quality.Auto"/> or a limit in bit/s.</summary>
        public sealed class SetQuality : PlayerCommand
        {
            public int Quality { get; }
            public SetQuality(int quality) { Quality = quality; }
            public override bool Equals(object o) => o is SetQuality q && q.Quality == Quality;
            public override int GetHashCode() => Quality;
            public override string ToString() => "SetQuality(" + Quality + ")";
        }

        public sealed class SetFit : PlayerCommand
        {
            public Fit Fit { get; }
            public SetFit(Fit fit) { Fit = fit; }
            public override bool Equals(object o) => o is SetFit f && f.Fit == Fit;
            public override int GetHashCode() => (int)Fit;
            public override string ToString() => "SetFit(" + Fits.Id(Fit) + ")";
        }
    }

    /// <summary><c>POST /navigate</c>: a screen (with a view or a settings category), an item's details, Back, or Start like the Menu key.</summary>
    public sealed class NavigateArgs
    {
        public string Screen { get; }
        public string View { get; }
        public string ItemId { get; }
        public string Category { get; }
        public bool Back { get; }
        public bool Home { get; }
        public NavigateArgs(string screen, string view = null, string itemId = null, string category = null, bool back = false, bool home = false)
        { Screen = screen; View = view; ItemId = itemId; Category = category; Back = back; Home = home; }
    }

    /// <summary>
    /// A key of <c>POST /keys</c>: [Key] the key's name as the TV's remote sends it to Navi (DALi's KeyPressedName), or
    /// <see cref="ApiArgs.Menu"/> (Navi's Start, like the Menu key on the Android box).
    /// </summary>
    public sealed class RemoteKey
    {
        public string Name { get; }
        public string Key { get; }
        public RemoteKey(string name, string key) { Name = name; Key = key; }
    }

    /// <summary><c>POST /tv/volume</c>: exactly one of the three.</summary>
    public sealed class VolumeArgs
    {
        public int? Level { get; }
        public int? Step { get; }
        public bool? Muted { get; }
        public VolumeArgs(int? level = null, int? step = null, bool? muted = null) { Level = level; Step = step; Muted = muted; }
    }

    /// <summary>
    /// <c>GET /library</c> (MCP <c>navi_library_search</c>): [Kind] null = movies and series; [Text] the search (<c>query</c>);
    /// [Genre] as given (an id or a name, <see cref="ApiArgs.GenreOf"/> finds it); [Year] 0 = any.
    /// </summary>
    public sealed class LibraryArgs
    {
        public MediaKind? Kind { get; }
        public string Text { get; }
        public string Genre { get; }
        public bool Unplayed { get; }
        public bool Resumable { get; }
        public MediaSort Sort { get; }
        public bool Reversed { get; }
        public int Year { get; }
        public int Limit { get; }

        public LibraryArgs(MediaKind? kind, string text, string genre, bool unplayed, bool resumable, MediaSort sort, bool reversed, int year, int limit)
        {
            Kind = kind; Text = text; Genre = genre; Unplayed = unplayed; Resumable = resumable; Sort = sort; Reversed = reversed; Year = year;
            Limit = limit;
        }

        /// <summary>The library's query, with [genreId] the library's id of [Genre]: the facts the answer shows, the smallest picture.</summary>
        public MediaQuery MediaQuery(string genreId) => new MediaQuery(Kind ?? MediaKind.Other, Sort, genre: genreId, limit: Limit, reversed: Reversed,
            unplayed: Unplayed, resumable: Resumable, year: Year, search: Text,
            facts: new[] { MediaFact.Overview, MediaFact.Genres, MediaFact.LastPlayed }, image: ImageKind.Poster);
    }

    /// <summary>
    /// Reads and checks the arguments of the control API's commands (docs/api.md), the same for REST bodies and MCP tool
    /// arguments (the port of Android's api/ApiArgs.kt). Pure (ApiCheck's ApiArgsChecks): every value is checked for its
    /// type, range, length or allowed names before anything runs; a bad one is an <see cref="ApiError"/> 400 that says what
    /// is allowed. Lenient only where Home Assistant's templates send text: numbers and booleans may come as strings ("30",
    /// "true"). Arguments are parsed JSON (<see cref="Json"/>: numbers are doubles; a whole one counts as an integer).
    ///
    /// Tizen: the remote's keys are DALi's key names (the UI process feeds them to its pages like the remote's).
    /// </summary>
    /// <summary>A fairy message's arguments (<see cref="ApiArgs.FairySay"/>).</summary>
    public sealed class FairyArgs
    {
        public string Text { get; }
        public int Seconds { get; }
        public bool Front { get; }
        public FairyArgs(string text, int seconds, bool front) { Text = text ?? ""; Seconds = seconds; Front = front; }
    }

    /// <summary><c>POST /music/play</c> (<see cref="ApiArgs.MusicPlay"/>): what plays, on which Connect device (null = the active one) and service.</summary>
    public sealed class MusicArgs
    {
        public Core.MusicItem Item { get; }
        public string Device { get; }
        public string Service { get; }
        public MusicArgs(Core.MusicItem item, string device, string service) { Item = item; Device = device; Service = service; }
    }

    /// <summary><c>navi_setup_input</c> (<see cref="ApiArgs.SetupInput"/>): a plugin's id, the key of a field, input or action, its value.</summary>
    public sealed class SetupInputArgs
    {
        public string Plugin { get; }
        public string Key { get; }
        public string Value { get; }
        public SetupInputArgs(string plugin, string key, string value) { Plugin = plugin; Key = key; Value = value ?? ""; }
    }

    /// <summary>The guide's window (<see cref="ApiArgs.Guide"/>): null = now / 3 hours.</summary>
    public sealed class GuideArgs
    {
        public long? From { get; }
        public int? Hours { get; }
        public GuideArgs(long? from, int? hours) { From = from; Hours = hours; }
    }

    public static partial class ApiArgs
    {
        /// <summary>The key "menu": Navi's Start (Android: the Menu key).</summary>
        public const string Menu = "menu";
        public const int MaxKeys = 16;
        public const int MaxText = 200;
        public const int MaxName = 40;
        const int MaxSeconds = 3600;
        const long MaxSeekMs = 48 * 3600_000L;
        const int MaxStep = 20;
        /// <summary>Items the library tools answer at most, and by default.</summary>
        public const int LibraryMax = 30;
        public const int LibraryDefault = 10;
        public const int MinYear = 1870;
        public const int MaxYear = 2100;

        static readonly Regex ItemIdPattern = new Regex("^[A-Za-z0-9:_.-]{1,128}$");
        static readonly Regex LanguageCode = new Regex("^[A-Za-z]{2,3}$");
        static readonly Regex Marks = new Regex("\\p{M}+");
        static readonly Regex ClientIdPattern = new Regex("^[A-Za-z0-9_-]{1,32}$");

        /// <summary>
        /// The keys <c>POST /keys</c> knows, by name (the remote's buttons) → DALi's key name on a Samsung TV (Samsung's TV
        /// key table: fast forward is "XF86AudioNext", the track keys are the chapter keys). "menu" is no key of the
        /// remote's here: Navi's Start.
        /// </summary>
        public static readonly IReadOnlyList<KeyValuePair<string, string>> Keys = new[]
        {
            K("up", "Up"), K("down", "Down"), K("left", "Left"), K("right", "Right"), K("ok", "Return"), K("back", "XF86Back"), K("menu", Menu),
            K("play_pause", "XF86PlayBack"), K("play", "XF86AudioPlay"), K("pause", "XF86AudioPause"), K("stop", "XF86AudioStop"),
            K("next", "XF86NextChapter"), K("previous", "XF86PreviousChapter"), K("rewind", "XF86AudioRewind"), K("fast_forward", "XF86AudioNext"),
            K("info", "XF86Info"), K("captions", "XF86Caption"),
        };

        static KeyValuePair<string, string> K(string name, string key) => new KeyValuePair<string, string>(name, key);

        static string KeyOf(string name) => Keys.FirstOrDefault(k => k.Key == name).Value;

        /// <summary>The views <c>navigate</c> opens per screen (Zuhause and overviews; Android's docs/design.md).</summary>
        public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Views = new Dictionary<string, IReadOnlyList<string>>
        {
            ["home"] = new[] { "overview", "all" },
            ["movies"] = new[] { "poster", "wide", "list", "compact" },
            ["series"] = new[] { "poster", "wide", "list", "compact" },
        };

        /// <summary>How the player's picture fills the screen, as the API writes it.</summary>
        public static readonly IReadOnlyList<string> Fits = Navi.Core.Player.Fits.All.Select(Navi.Core.Player.Fits.Id).ToList();

        /// <summary>The library tools' kinds and sorts, as the API writes them.</summary>
        public static readonly IReadOnlyList<string> Kinds = new[] { "movie", "series" };
        public static readonly IReadOnlyList<string> Sorts = ((MediaSort[])Enum.GetValues(typeof(MediaSort))).Select(s => s.ToString().ToLowerInvariant()).ToList();

        /// <summary>The speeds the player offers (<see cref="Navi.Core.Player.Speeds.All"/>).</summary>
        public static IReadOnlyList<float> Speeds => Navi.Core.Player.Speeds.All;

        /// <summary>The quality limits the player offers besides "original" and "auto", in Mbit/s (<see cref="Navi.Core.Player.Quality.Steps"/>).</summary>
        public static readonly IReadOnlyList<int> QualityMbit = Navi.Core.Player.Quality.Steps.Select(q => q / 1_000_000).ToList();

        // ---- play -------------------------------------------------------------------------------------------------------

        public static PlayArgs Play(Dictionary<string, object> o)
        {
            Known(o, "query", "itemId", "continue", "series", "next", "fromStart", "audio", "subtitle", "autoPlay");
            var query = Text(o, "query");
            var itemId = Text(o, "itemId");
            if (itemId != null && !ItemIdPattern.IsMatch(itemId)) Bad("itemId: letters, digits and : _ . - only (at most 128)");
            var cont = Bool(o, "continue");
            var series = Text(o, "series");
            var next = Bool(o, "next");
            if (cont == false) Bad("continue: only true");
            if (next == false) Bad("next: only true (the series' next episode)");
            if (next == true && series == null) Bad("next needs series");
            var targets = new List<PlayTarget>();
            if (query != null) targets.Add(new PlayTarget.Query(query));
            if (itemId != null) targets.Add(new PlayTarget.Item(itemId));
            if (cont == true) targets.Add(PlayTarget.Continue);
            if (series != null) targets.Add(new PlayTarget.SeriesNext(series));
            if (targets.Count != 1) Bad("give one of query, itemId, continue (true) or series (with next true)");
            var audio = Track(o, "audio", off: false);
            var subtitle = Track(o, "subtitle", off: true);
            return new PlayArgs(targets[0], Bool(o, "fromStart") ?? false, audio, subtitle, Bool(o, "autoPlay") ?? true);
        }

        // ---- player -----------------------------------------------------------------------------------------------------

        public static PlayerCommand Player(Dictionary<string, object> o)
        {
            Known(o, "action", "seconds", "seekMs", "seekPercent", "audio", "subtitle", "speed", "quality", "fit");
            var given = new[] { "action", "seekMs", "seekPercent", "audio", "subtitle", "speed", "quality", "fit" }.Where(k => o.Has(k)).ToList();
            if (given.Count != 1) Bad("give exactly one of action, seekMs, seekPercent, audio, subtitle, speed, quality or fit");
            if (o.ContainsKey("seconds") && given[0] != "action") Bad("seconds goes with action forward or back");
            switch (given[0])
            {
                case "action":
                {
                    var id = o["action"] as string ?? Bad<string>("action: a text");
                    var a = PlayerActions.Of(id.Trim().ToLowerInvariant()) ?? Bad<PlayerAction>("action: one of " + string.Join(", ", PlayerActions.All));
                    var sec = Int(o, "seconds");
                    if (sec != null && a != PlayerAction.Forward && a != PlayerAction.Back) Bad("seconds goes with action forward or back");
                    if (sec != null && (sec < 1 || sec > MaxSeconds)) Bad("seconds: 1 to " + MaxSeconds);
                    return new PlayerCommand.Act(a, sec ?? (a == PlayerAction.Forward ? 30 : a == PlayerAction.Back ? 10 : 0));
                }
                case "seekMs":
                {
                    var ms = Long(o, "seekMs").Value;
                    if (ms < 0 || ms > MaxSeekMs) Bad("seekMs: 0 to " + MaxSeekMs);
                    return new PlayerCommand.SeekTo(ms);
                }
                case "seekPercent":
                {
                    var p = Number(o, "seekPercent").Value;
                    if (double.IsNaN(p) || p < 0.0 || p > 100.0) Bad("seekPercent: 0 to 100");
                    return new PlayerCommand.SeekPercent(p);
                }
                case "audio": return new PlayerCommand.Audio(Track(o, "audio", off: false));
                case "subtitle": return new PlayerCommand.Subtitle(Track(o, "subtitle", off: true));
                case "speed":
                {
                    var v = Number(o, "speed").Value;
                    var s = Speeds.Where(x => Math.Abs(x - v) < 0.001).Select(x => (float?)x).FirstOrDefault()
                        ?? Bad<float>("speed: one of " + string.Join(", ", Speeds.Select(Fmt)));
                    return new PlayerCommand.Speed(s);
                }
                case "quality": return new PlayerCommand.SetQuality(QualityOf(o["quality"]));
                default:
                {
                    var fit = Navi.Core.Player.Fits.Of((o["fit"] as string)?.Trim().ToLowerInvariant()) ?? Bad<Fit>("fit: one of " + string.Join(", ", Fits));
                    return new PlayerCommand.SetFit(fit);
                }
            }
        }

        static int QualityOf(object v)
        {
            var s = (v as string)?.Trim().ToLowerInvariant();
            if (s == "original") return Navi.Core.Player.Quality.Original;
            if (s == "auto") return Navi.Core.Player.Quality.Auto;
            long? mbit = v is double d ? (d == Math.Floor(d) && !double.IsInfinity(d) ? (long?)d : null)
                : s != null && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : (long?)null;
            if (mbit == null || QualityMbit.All(q => q != mbit)) Bad("quality: original, auto or one of " + string.Join(", ", QualityMbit) + " (Mbit/s)");
            return (int)mbit.Value * 1_000_000;
        }

        // ---- navigate ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// [categories]: the settings' category ids. The screen itself is checked where it opens (destinations change with
        /// the plugins: <see cref="ApiActions.Open"/>).
        /// </summary>
        public static NavigateArgs Navigate(Dictionary<string, object> o, IReadOnlyList<string> categories)
        {
            Known(o, "screen", "view", "itemId", "category", "back", "home");
            var back = Bool(o, "back") ?? false;
            var home = Bool(o, "home") ?? false;
            var screen = Text(o, "screen")?.ToLowerInvariant();
            var view = Text(o, "view")?.ToLowerInvariant();
            var itemId = Text(o, "itemId");
            if (itemId != null && !ItemIdPattern.IsMatch(itemId)) Bad("itemId: letters, digits and : _ . - only (at most 128)");
            var category = Text(o, "category")?.ToLowerInvariant();
            var others = new[] { screen, view, itemId, category }.Count(x => x != null);
            if (back || home)
            {
                if (back && home || others > 0) Bad("back and home stand alone");
                return new NavigateArgs(null, back: back, home: home);
            }
            if (itemId != null)
            {
                // Omni (Android 96f3733): screen omni with a library item brings it to the front.
                if (screen == Navigation.Routes.Omni && view == null && category == null) return new NavigateArgs(screen, itemId: itemId);
                if (others > 1) Bad("itemId stands alone or goes with screen omni");
                return new NavigateArgs(null, itemId: itemId);
            }
            var s = screen ?? (view != null || category != null ? Bad<string>("view and category need a screen") : "start");
            if (view != null)
            {
                if (!Views.TryGetValue(s, out var views)) Bad("view goes with screen " + string.Join(", ", Views.Keys));
                else if (!views.Contains(view)) Bad("view for " + s + ": one of " + string.Join(", ", views));
            }
            if (category != null)
            {
                if (s != "settings") Bad("category goes with screen settings");
                if (!categories.Contains(category)) Bad("category: one of " + string.Join(", ", categories));
            }
            return new NavigateArgs(s, view: view, category: category);
        }

        // ---- keys -------------------------------------------------------------------------------------------------------

        public static IReadOnlyList<RemoteKey> RemoteKeys(Dictionary<string, object> o)
        {
            Known(o, "keys", "key");
            List<string> names;
            if (o.TryGetValue("keys", out var arr) && arr is List<object> list)
                names = list.Select(x => x as string ?? Bad<string>("keys: a list of key names")).ToList();
            else if (o.TryGetValue("key", out var one) && one is string k) names = new List<string> { k };
            else return Bad<IReadOnlyList<RemoteKey>>("keys: a list of key names (" + string.Join(", ", Keys.Select(x => x.Key)) + ")");
            if (names.Count == 0 || names.Count > MaxKeys) Bad("keys: 1 to " + MaxKeys + " keys");
            return names.Select(n =>
            {
                var name = n.Trim().ToLowerInvariant();
                return new RemoteKey(name, KeyOf(name) ?? Bad<string>("unknown key '" + n + "'; keys: " + string.Join(", ", Keys.Select(x => x.Key))));
            }).ToList();
        }

        // ---- the fairy, the TV's own keys, the guide (REST and MCP alike) ------------------------------------------------

        /// <summary>The seconds a fairy message stays (Android's ApiArgs.MAX_SAY_SECONDS: outside them a 400 on both routes).</summary>
        public const int MinSaySeconds = 1, MaxSaySeconds = 60;
        /// <summary>The longest value of a setup input (a token may be long).</summary>
        public const int MaxSetupValue = 4096;
        /// <summary>The Samsung TV's own keys a request may send at once.</summary>
        public const int MaxTvKeys = 20;
        /// <summary>The guide's hours (Android's clamp).</summary>
        public const int MinGuideHours = 1, MaxGuideHours = 6;
        static readonly Regex SamsungKey = new Regex("^(KEY_[A-Z0-9_]{1,40}|WAIT:[0-9]{1,4})$");

        /// <summary>
        /// <c>POST /fairy/say</c> and navi_fairy_say: the text (at most <see cref="MaxText"/>), the seconds (1–60, default 6)
        /// and Tizen's <c>front</c> (open Navi first).
        /// </summary>
        public static FairyArgs FairySay(Dictionary<string, object> o)
        {
            Known(o, "text", "seconds", "front");
            var text = Text(o, "text") ?? Bad<string>("text missing");
            int seconds = Int(o, "seconds") ?? 6;
            if (seconds < MinSaySeconds || seconds > MaxSaySeconds) Bad("seconds: " + MinSaySeconds + " to " + MaxSaySeconds);
            return new FairyArgs(text, seconds, Bool(o, "front") ?? false);
        }

        /// <summary><c>POST /launch</c> (<c>app</c>, or <c>package</c> as REST took it before) and navi_launch_app.</summary>
        public static string Launch(Dictionary<string, object> o)
        {
            Known(o, "app", "package");
            return Text(o, "app") ?? Text(o, "package") ?? Bad<string>("app missing");
        }

        /// <summary><c>POST /tv/source</c> and navi_tv_source: "box", a source's id or name, HDMI1-4 or TV (<see cref="ApiActions.TvSource"/>).</summary>
        public static string TvSource(Dictionary<string, object> o)
        {
            Known(o, "target");
            return Text(o, "target") ?? Bad<string>("target missing");
        }

        /// <summary><c>POST /home/scene</c> and navi_home_scene: a chosen scene's label or entity.</summary>
        public static string HomeScene(Dictionary<string, object> o)
        {
            Known(o, "name");
            return Text(o, "name") ?? Bad<string>("name missing");
        }

        /// <summary><c>POST /home/activate</c>: an entity id ("light.kitchen").</summary>
        public static string HomeEntity(Dictionary<string, object> o)
        {
            Known(o, "entity");
            var e = Text(o, "entity") ?? Bad<string>("entity missing");
            if (!ItemIdPattern.IsMatch(e)) Bad("entity: letters, digits and : _ . - only (at most 128)");
            return e;
        }

        /// <summary><c>POST /music/play</c>: a music item as <c>GET /music</c> lists it; <c>uri</c> is what plays.</summary>
        public static MusicArgs MusicPlay(Dictionary<string, object> o)
        {
            Known(o, "id", "title", "subtitle", "image", "uri", "context", "device", "service");
            var uri = Text(o, "uri") ?? Bad<string>("uri missing");
            return new MusicArgs(new Core.MusicItem(Text(o, "id") ?? "", Text(o, "title") ?? "", Text(o, "subtitle") ?? "", Text(o, "image"), uri, Text(o, "context")),
                Text(o, "device"), Text(o, "service"));
        }

        /// <summary><c>POST /music/control</c>: an action (<see cref="Core.MusicControl"/>, its id) and optionally the service's plugin id.</summary>
        public static (string action, string service) MusicControl(Dictionary<string, object> o)
        {
            Known(o, "action", "service");
            var a = Text(o, "action") ?? Bad<string>("action missing");
            var c = MusicControls.Of(a.ToLowerInvariant());
            if (c == null)
                Bad("action: one of " + string.Join(", ", ((Core.MusicControl[])Enum.GetValues(typeof(Core.MusicControl))).Select(x => x.Id())));
            return (c.Value.Id(), Text(o, "service"));
        }

        /// <summary><c>POST /music/transfer</c>: a Connect device's id and optionally the service's plugin id.</summary>
        public static (string device, string service) MusicTransfer(Dictionary<string, object> o)
        {
            Known(o, "device", "service");
            return (Text(o, "device") ?? Bad<string>("device missing"), Text(o, "service"));
        }

        /// <summary>navi_setup_input and <c>POST /api/v1/setup/input</c>: a plugin's id, the key, its value (a token may be long).</summary>
        public static SetupInputArgs SetupInput(Dictionary<string, object> o)
        {
            Known(o, "plugin", "key", "value");
            var plugin = Text(o, "plugin") ?? Bad<string>("plugin missing");
            var key = Text(o, "key") ?? Bad<string>("key missing");
            string value;
            if (!o.TryGetValue("value", out var v) || v == null) value = "";
            else value = (v as string ?? Bad<string>("value: a text")).Trim();
            if (value.Length > MaxSetupValue) Bad("value: at most " + MaxSetupValue + " characters");
            return new SetupInputArgs(plugin, key, value);
        }

        /// <summary><c>POST /tv/keys</c> ("keys" or "key"): the Samsung key codes (KEY_… or WAIT:ms), 1 to <see cref="MaxTvKeys"/>.</summary>
        public static IReadOnlyList<string> TvKeys(Dictionary<string, object> o)
        {
            Known(o, "keys", "key");
            var names = new List<string>();
            if (o.TryGetValue("keys", out var arr) && arr != null)
            {
                if (!(arr is List<object> list)) return Bad<IReadOnlyList<string>>("keys: a list of key names");
                names.AddRange(list.Select(x => x as string ?? Bad<string>("keys: a list of key names")));
            }
            else if (o.TryGetValue("key", out var one) && one != null) names.Add(one as string ?? Bad<string>("key: a key name"));
            return TvKeyList(names);
        }

        /// <summary>The Samsung keys of a request, checked (the REST route's and the tv_key tool's): 400 for none, too many or a code that is none.</summary>
        public static IReadOnlyList<string> TvKeyList(IEnumerable<string> keys)
        {
            var list = (keys ?? new string[0]).Select(k => (k ?? "").Trim()).Where(k => k.Length > 0).ToList();
            if (list.Count == 0) Bad("keys missing");
            if (list.Count > MaxTvKeys) Bad("at most " + MaxTvKeys + " keys");
            foreach (var k in list) if (!SamsungKey.IsMatch(k)) Bad("Not a Samsung key: " + k);
            return list;
        }

        /// <summary><c>GET /tv/guide</c> (query) and navi_tv_guide: from (epoch ms, null = now) and hours (1–6, null = 3).</summary>
        public static GuideArgs Guide(Dictionary<string, object> raw)
        {
            Known(raw, "from", "hours");
            var o = Given(raw);
            int? hours = Int(o, "hours");
            if (hours != null && (hours < MinGuideHours || hours > MaxGuideHours)) Bad("hours: " + MinGuideHours + " to " + MaxGuideHours);
            return new GuideArgs(Long(o, "from"), hours);
        }

        // ---- TV ---------------------------------------------------------------------------------------------------------

        public static bool Power(Dictionary<string, object> o)
        {
            Known(o, "on");
            return Bool(o, "on") ?? Bad<bool>("on: true or false");
        }

        public static VolumeArgs Volume(Dictionary<string, object> o)
        {
            Known(o, "level", "step", "mute");
            var given = new[] { "level", "step", "mute" }.Where(k => o.Has(k)).ToList();
            if (given.Count != 1) Bad("give exactly one of level (0-100), step (±1-" + MaxStep + ") or mute (true/false)");
            switch (given[0])
            {
                case "level":
                {
                    var l = Int(o, "level").Value;
                    if (l < 0 || l > 100) Bad("level: 0 to 100");
                    return new VolumeArgs(level: l);
                }
                case "step":
                {
                    var s = Int(o, "step").Value;
                    if (s == 0 || Math.Abs(s) > MaxStep) Bad("step: -" + MaxStep + " to " + MaxStep + ", not 0");
                    return new VolumeArgs(step: s);
                }
                default: return new VolumeArgs(muted: Bool(o, "mute") ?? Bad<bool>("mute: true or false"));
            }
        }

        // ---- library (REST query parameters or MCP arguments; an empty value is "not given") ------------------------------

        public static LibraryArgs Library(Dictionary<string, object> raw)
        {
            Known(raw, "kind", "query", "genre", "unplayed", "resumable", "sort", "reversed", "year", "limit");
            var o = Given(raw);
            var kind = Kind(o);
            var sortName = Text(o, "sort")?.ToLowerInvariant();
            var sort = MediaSort.Name;
            if (sortName != null)
            {
                if (!Sorts.Contains(sortName)) Bad("sort: one of " + string.Join(", ", Sorts));
                sort = (MediaSort)Enum.Parse(typeof(MediaSort), sortName, ignoreCase: true);
            }
            var resumable = Bool(o, "resumable") ?? false;
            // A movie's progress and a series' are different things; the library has no one list of both.
            if (kind == null && resumable) Bad("resumable needs kind (movie or series); navi_continue_watching lists what was started of both");
            if (kind == null && sort == MediaSort.Played) Bad("sort played needs kind (movie or series); navi_continue_watching lists what was watched last of both");
            var year = Int(o, "year");
            if (year != null && (year < MinYear || year > MaxYear)) Bad("year: " + MinYear + " to " + MaxYear);
            return new LibraryArgs(kind, Text(o, "query"), Text(o, "genre"), Bool(o, "unplayed") ?? false, resumable, sort,
                Bool(o, "reversed") ?? false, year ?? 0, Limit(o));
        }

        /// <summary><c>GET /library/genres</c>: null = the genres of movies and series.</summary>
        public static MediaKind? LibraryKind(Dictionary<string, object> raw)
        {
            Known(raw, "kind");
            return Kind(Given(raw));
        }

        /// <summary><c>GET /library/continue</c>: how many items.</summary>
        public static int ContinueLimit(Dictionary<string, object> raw)
        {
            Known(raw, "limit");
            return Limit(Given(raw));
        }

        /// <summary><c>GET /library/item/&lt;itemId&gt;</c> (MCP: the argument itemId).</summary>
        public static string LibraryItem(Dictionary<string, object> raw)
        {
            Known(raw, "itemId");
            return ItemId(raw);
        }

        static string ItemId(Dictionary<string, object> raw)
        {
            var id = Text(raw, "itemId") ?? Bad<string>("itemId: the item's id (from navi_library_search or navi_continue_watching)");
            if (!ItemIdPattern.IsMatch(id)) Bad("itemId: letters, digits and : _ . - only (at most 128)");
            return id;
        }

        /// <summary>
        /// <c>POST /library/item/&lt;itemId&gt;/played</c> (body <c>{played}</c>) and MCP <c>navi_set_played</c> (itemId,
        /// played), likewise [flag] "favorite": the item and the wanted state, both required.
        /// </summary>
        public static (string Id, bool Value) ItemFlag(Dictionary<string, object> raw, string flag)
        {
            Known(raw, "itemId", flag);
            var id = ItemId(raw);
            return (id, Bool(raw, flag) ?? Bad<bool>(flag + ": true or false"));
        }

        /// <summary>
        /// The genre [wanted] means: one of [genres] by its id, else by its name in any case, umlauts as they come
        /// ("komödie", "Komoedie" and "komodie" find „Komödie“); null = none.
        /// </summary>
        public static Genre GenreOf(string wanted, IReadOnlyList<Genre> genres)
        {
            var byId = genres.FirstOrDefault(g => g.Id == wanted);
            if (byId != null) return byId;
            var w = Fold(wanted);
            return genres.FirstOrDefault(g => Fold(g.Name) == w);
        }

        /// <summary>The genres of movies and series together: each name once (the first list's genre where both have it).</summary>
        public static IReadOnlyList<Genre> GenreUnion(IReadOnlyList<Genre> movies, IReadOnlyList<Genre> series)
        {
            var seen = new HashSet<string>();
            return movies.Concat(series).Where(g => seen.Add(Fold(g.Name))).ToList();
        }

        /// <summary>A name as it compares: lowercase, without accents, "ae"/"oe"/"ue" as the umlaut's base letter, "ß" as "ss".</summary>
        static string Fold(string s) => Marks.Replace((s ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD), "")
            .Replace("ae", "a").Replace("oe", "o").Replace("ue", "u").Replace("ß", "ss");

        static MediaKind? Kind(Dictionary<string, object> o)
        {
            switch (Text(o, "kind")?.ToLowerInvariant())
            {
                case null: return null;
                case "movie": return MediaKind.Movie;
                case "series": return MediaKind.Series;
                default: return Bad<MediaKind?>("kind: " + string.Join(" or ", Kinds) + " (leave it out for both)");
            }
        }

        static int Limit(Dictionary<string, object> o)
        {
            var l = Int(o, "limit");
            if (l != null && (l < 1 || l > LibraryMax)) Bad("limit: 1 to " + LibraryMax);
            return l ?? LibraryDefault;
        }

        /// <summary>[o] without null and blank values: Home Assistant's templates send <c>genre=</c> for a genre not asked for.</summary>
        static Dictionary<string, object> Given(Dictionary<string, object> o) =>
            o.Where(kv => kv.Value != null && !(kv.Value is string s && s.Trim().Length == 0)).ToDictionary(kv => kv.Key, kv => kv.Value);

        // ---- clients (admin) --------------------------------------------------------------------------------------------

        public static string ClientName(Dictionary<string, object> o)
        {
            Known(o, "name");
            var n = Text(o, "name") ?? Bad<string>("name: the client's name (1-" + MaxName + " characters)");
            if (n.Length > MaxName || n.Any(char.IsControl)) Bad("name: 1-" + MaxName + " characters, no control characters");
            return n;
        }

        public static string ClientId(string raw) => raw != null && ClientIdPattern.IsMatch(raw) ? raw : Bad<string>("unknown client id");

        // ---- profiles (I1) ----------------------------------------------------------------------------------------------

        static readonly Regex ProfileIdPattern = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant);

        /// <summary><c>POST /profiles/active</c> (I1): <c>{"id": "&lt;account&gt;"}</c>, one of <c>GET /profiles</c>.</summary>
        public static string ProfileId(Dictionary<string, object> o)
        {
            Known(o, "id");
            var id = Text(o, "id")?.Trim() ?? "";
            return ProfileIdPattern.IsMatch(id) ? id : Bad<string>("id: a profile's id from GET /api/v1/profiles");
        }

        // ---- values -----------------------------------------------------------------------------------------------------

        /// <summary>Unknown keys are refused (a typo must not pass as "nothing to change").</summary>
        static void Known(Dictionary<string, object> o, params string[] keys)
        {
            foreach (var k in o.Keys) if (!keys.Contains(k)) Bad("unknown argument '" + k + "'; arguments: " + string.Join(", ", keys));
        }

        /// <summary>A trimmed text of 1..<see cref="MaxText"/> characters, or null when absent (or empty).</summary>
        static string Text(Dictionary<string, object> o, string key)
        {
            if (!o.TryGetValue(key, out var raw) || raw == null) return null;
            var v = raw as string ?? Bad<string>(key + ": a text");
            var s = v.Trim();
            if (s.Length > MaxText) Bad(key + ": at most " + MaxText + " characters");
            return s.Length == 0 ? null : s;
        }

        static bool? Bool(Dictionary<string, object> o, string key)
        {
            if (!o.TryGetValue(key, out var v) || v == null) return null;
            if (v is bool b) return b;
            if (v is string s)
            {
                switch (s.Trim().ToLowerInvariant())
                {
                    case "true": return true;
                    case "false": return false;
                }
            }
            return Bad<bool?>(key + ": true or false");
        }

        static long? Long(Dictionary<string, object> o, string key)
        {
            if (!o.TryGetValue(key, out var v) || v == null) return null;
            long? n = null;
            if (v is double d) { if (d == Math.Floor(d) && !double.IsInfinity(d) && Math.Abs(d) < 9.2e18) n = (long)d; }
            else if (v is int i) n = i;
            else if (v is long l0) n = l0;
            else if (v is string s)
            {
                var t = s.Trim();
                if (t.StartsWith("+", StringComparison.Ordinal)) t = t.Substring(1);
                if (long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)) n = l;
            }
            return n ?? Bad<long?>(key + ": a whole number");
        }

        static int? Int(Dictionary<string, object> o, string key)
        {
            var l = Long(o, key);
            if (l == null) return null;
            if (l < int.MinValue || l > int.MaxValue) Bad(key + ": out of range");
            return (int)l.Value;
        }

        static double? Number(Dictionary<string, object> o, string key)
        {
            if (!o.TryGetValue(key, out var v) || v == null) return null;
            if (v is double d) return d;
            if (v is int i) return i;
            if (v is long l) return l;
            if (v is string s && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
            return Bad<double?>(key + ": a number");
        }

        /// <summary>A track: an index (number or digits), a language code (2–3 letters) or, where [off] allows it, "off".</summary>
        static TrackArg Track(Dictionary<string, object> o, string key, bool off)
        {
            if (!o.TryGetValue(key, out var v) || v == null) return null;
            var hint = off ? "a track index, a language code (de, en …) or off" : "a track index or a language code (de, en …)";
            if (v is double d)
            {
                if (d == Math.Floor(d) && d >= 0 && d <= 999) return new TrackArg.Index((int)d);
                return Bad<TrackArg>(key + ": " + hint);
            }
            if (v is string str)
            {
                var s = str.Trim().ToLowerInvariant();
                if (s == "off") return off ? TrackArg.Off : Bad<TrackArg>(key + ": " + hint);
                if (s.Length > 0 && s.Length <= 3 && s.All(c => c >= '0' && c <= '9')) return new TrackArg.Index(int.Parse(s, CultureInfo.InvariantCulture));
                if (LanguageCode.IsMatch(s)) return new TrackArg.Language(s);
            }
            return Bad<TrackArg>(key + ": " + hint);
        }

        /// <summary>"1.5", "1", "0.75".</summary>
        public static string Fmt(float v) => v == Math.Floor(v) ? ((int)v).ToString(CultureInfo.InvariantCulture) : v.ToString(CultureInfo.InvariantCulture);

        static void Bad(string msg) => throw new ApiError(400, msg);

        static T Bad<T>(string msg) => throw new ApiError(400, msg);
    }
}
