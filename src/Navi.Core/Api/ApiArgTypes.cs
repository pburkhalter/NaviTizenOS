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
}
