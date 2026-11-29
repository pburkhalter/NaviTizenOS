using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core
{
    // The capabilities of Android's core/Plugin.kt with their models (Tizen's own hub capabilities went with the Navi box,
    // 2026-11-27). Members returning a Task are Android's blocking calls; the rest are cheap.
    // Each capability with defaults has a base class (*Base) that holds them; static helpers on it serve plugins that
    // derive from another base.

    // ---- media library ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A media library (Jellyfin, Plex, …): what to show on "Watch" and how to play it. A new library implements one
    /// model, the full library (<see cref="Items"/> … <see cref="NextUp"/>, <see cref="ContinueWatching"/>). Android's
    /// playIntent (an external player app) has no counterpart on the TV: Navi plays in its own player.
    /// </summary>
    public interface IMediaLibrary : IPlugin
    {
        Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5);

        /// <summary>What to continue watching, most recent first ("Für dich", Start's live card); none by default.</summary>
        Task<IReadOnlyList<MediaItem>> ContinueWatching(int limit = 1);

        // ---- full library (docs/design.md → data; defaults = "not offered") ----

        /// <summary>One page of the library: all movies or series, a genre, the favourites ("Liste"); sorted by <see cref="MediaQuery.Sort"/>.</summary>
        Task<MediaPage> Items(MediaQuery query);

        /// <summary>The genres of [kind] (Movie or Series), each with a representative image when the server has one.</summary>
        Task<IReadOnlyList<Genre>> Genres(MediaKind kind);

        /// <summary>The years of release of [kind]'s titles, the newest first (a filter's choices; empty = not offered).</summary>
        Task<IReadOnlyList<int>> Years(MediaKind kind);

        /// <summary>Everything a details page shows about [id] (movie, series or episode); null when unknown.</summary>
        Task<MediaDetails> Details(string id);

        Task<IReadOnlyList<Season>> Seasons(string seriesId);

        /// <summary>The episodes of a season (all of the series when [seasonId] is null), in order; <see cref="MediaItem.Kind"/> Episode.</summary>
        Task<IReadOnlyList<MediaItem>> Episodes(string seriesId, string seasonId);

        /// <summary>The episode to continue [seriesId] with (resume or next unwatched), or null.</summary>
        Task<MediaItem> NextUp(string seriesId);

        /// <summary>The person's list ("Merken"): favourites on Jellyfin.</summary>
        Task SetFavorite(string id, bool favorite);

        /// <summary>Marks [id] watched or not: a movie or an episode, a season or a whole series (all its episodes, one call).</summary>
        Task SetPlayed(string id, bool played);

        /// <summary>Forgets [id]'s resume position, so it leaves "Weiterschauen" ("Aus Weiterschauen entfernen"); played stays.</summary>
        Task ResetProgress(string id);

        /// <summary>
        /// The next episode of every series being watched ("Als Nächstes", Jellyfin's Next Up), the series watched last
        /// first, without those <see cref="HideNextUp"/> hid.
        /// </summary>
        Task<IReadOnlyList<MediaItem>> NextUpList(int limit = 100);

        /// <summary>
        /// Hides [seriesId] from <see cref="NextUpList"/> while [episodeId] is its next episode ("Aus „Als Nächstes“
        /// entfernen"); once another episode is next, the series comes back. <see cref="NextUp"/> of the series is not affected.
        /// </summary>
        Task HideNextUp(string seriesId, string episodeId);

        // ---- Ansehen phase 2 (owner 2026-11-29) ----

        /// <summary>Whose library this is (Jellyfin: the user's id), for settings kept per account (Für dich's rows); null = none.</summary>
        string Account { get; }

        // ---- Profiles (owner 2026-11-29, I1): each person their own account and login on this TV ----

        /// <summary>The accounts signed in on this TV, in the order they were added; <see cref="Account"/> is the active one.</summary>
        Task<IReadOnlyList<LibraryAccount>> Accounts();

        /// <summary>The server's accounts a profile can be added for (its login page's list: names and pictures).</summary>
        Task<IReadOnlyList<LibraryAccount>> PublicAccounts();

        /// <summary>Signs [name] in with [password] (the phone page); kept beside the others. Null when done, else why not.</summary>
        Task<string> SignIn(string name, string password);

        /// <summary>Makes [id] (one of <see cref="Accounts"/>) the active account; false when the TV has no login for it.</summary>
        Task<bool> SwitchAccount(string id);

        /// <summary>Forgets [id]'s login on this TV (the active one: another becomes active, else none).</summary>
        Task SignOutAccount(string id);

        /// <summary>
        /// The title of [kind] finished last („Weil du … geschaut hast“): a movie watched to its end; for series the series of
        /// the episode finished last. Null when none.
        /// </summary>
        Task<MediaItem> LastFinished(MediaKind kind);

        /// <summary>Titles like [id] with their genres and seasons (a row's cards).</summary>
        Task<IReadOnlyList<MediaItem>> Similar(string id, int limit = 20);

        /// <summary>A person's page (E2): biography, birth, the library's titles with them. Null when unknown.</summary>
        Task<PersonDetails> Person(string id);

        /// <summary>The movies of the collection [id] (E5), in their order (release).</summary>
        Task<IReadOnlyList<MediaItem>> Collection(string id);

        /// <summary>The studios (movies) or networks (series) of [kind] with their counts and a few stills (F5); empty = not offered.</summary>
        Task<IReadOnlyList<Studio>> Studios(MediaKind kind);

        /// <summary>The age ratings [kind]'s titles have, as the library writes them (the overview's „Altersfreigabe“).</summary>
        Task<IReadOnlyList<string>> AgeRatings(MediaKind kind);

        /// <summary>Whether <see cref="Playback"/> can stream to Navi's player at all (cheap; decides whether the player opens).</summary>
        bool CanStream { get; }

        /// <summary>
        /// Native playback in Navi's own player (docs/design.md → player). Resolves [itemId] for this [device]: direct play
        /// when it can decode the file, else a stream the server remuxes or transcodes. [startMs] &lt; 0 resumes at the
        /// saved position. [fallback]: a stream of this item did not play, ask for one that keeps less of the file (a
        /// library without server streams may ignore it). Null = this library cannot stream to Navi.
        /// </summary>
        Task<PlaybackSource> Playback(string itemId, PlaybackDevice device, long startMs = -1, int? audioIndex = null, int? subtitleIndex = null,
            PlaybackFallback fallback = PlaybackFallback.None);

        /// <summary>Playback state for the server (resume position, "played", the server's session list). Cheap to call often.</summary>
        Task Report(PlaybackReport report);
    }

    /// <summary>Backdrop 16:9 scene, Card the landscape card image (thumb, else backdrop), Logo transparent title logo, Poster 2:3.</summary>
    public enum ImageKind { Backdrop, Card, Logo, Poster }

    /// <summary>
    /// An item of a media library. Android's interface with defaults; a plugin's item class derives from it and
    /// overrides what it knows (the optional facts default to "unknown"; a details page asks
    /// <see cref="IMediaLibrary.Details"/> for the rest).
    /// </summary>
    public abstract class MediaItem
    {
        static readonly IReadOnlyList<string> NoGenres = new string[0];

        public abstract string Id { get; }
        public abstract string Title { get; }
        /// <summary>Second line, e.g. "S2 · E3 · Name" or the year.</summary>
        public abstract string Subtitle { get; }
        /// <summary>Null = none.</summary>
        public abstract string Overview { get; }
        /// <summary>0..1 watched.</summary>
        public abstract float Progress { get; }
        public abstract int RemainingMinutes { get; }
        /// <summary>URL of an image at roughly [maxWidth] px, or null.</summary>
        public abstract string Image(ImageKind kind, int maxWidth);

        /// <summary>The item's own name: an episode's title where <see cref="Title"/> is its series.</summary>
        public virtual string Name => Title;
        public virtual MediaKind Kind => MediaKind.Other;
        /// <summary>Year of release, 0 = unknown.</summary>
        public virtual int Year => 0;
        /// <summary>Running time, 0 = unknown.</summary>
        public virtual int RuntimeMinutes => 0;
        /// <summary>The series of an episode or season; null = none.</summary>
        public virtual string SeriesId => null;
        public virtual string SeriesName => null;
        /// <summary>Season and episode number of an episode, 0 = unknown.</summary>
        public virtual int SeasonNumber => 0;
        public virtual int EpisodeNumber => 0;
        public virtual bool Favorite => false;
        public virtual bool Played => false;
        /// <summary>The community rating, 0..10; 0 = unknown.</summary>
        public virtual float Rating => 0f;
        /// <summary>A series' episodes not watched yet; 0 = none or unknown.</summary>
        public virtual int UnplayedCount => 0;
        /// <summary>A series' seasons (<see cref="MediaFact.Seasons"/>); 0 = unknown.</summary>
        public virtual int SeasonCount => 0;
        /// <summary>When it came into the library, ms since 1970 (<see cref="MediaFact.Added"/>); 0 = unknown.</summary>
        public virtual long AddedAt => 0L;
        /// <summary>Its genres' names (<see cref="MediaFact.Genres"/>).</summary>
        public virtual IReadOnlyList<string> Genres => NoGenres;
        /// <summary>When the person last played it, ms since 1970; 0 = never or unknown.</summary>
        public virtual long LastPlayedAt => 0L;
        /// <summary>The age rating as the library has it ("CH-12", "FSK-16", "TV-MA", "PG-13"); null = unknown.</summary>
        public virtual string AgeRating => null;
        /// <summary>The saved resume position, ms; 0 = from the start.</summary>
        public virtual long PositionMs => 0L;
        /// <summary>A series: whether new episodes still come (<see cref="SeriesStatus.Unknown"/> for the other kinds).</summary>
        public virtual SeriesStatus Status => SeriesStatus.Unknown;
        /// <summary>A series that ended: the year of its last episode; 0 = unknown or still running.</summary>
        public virtual int EndYear => 0;
        /// <summary>When it was (or will be) first aired or released, ms since 1970; 0 = unknown.</summary>
        public virtual long PremiereAt => 0L;
        /// <summary>Its own trailers in the library (<see cref="MediaDetails.Trailers"/>); 0 = none or unknown.</summary>
        public virtual int TrailerCount => 0;
        /// <summary>How often the person watched it to the end; 0 = never or unknown.</summary>
        public virtual int PlayCount => 0;
    }

    /// <summary>Android's defaults of <see cref="IMediaLibrary"/>.</summary>
    public abstract class MediaLibraryBase : PluginBase, IMediaLibrary
    {
        static readonly IReadOnlyList<MediaItem> NoItems = new MediaItem[0];

        public abstract Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5);

        public virtual Task<IReadOnlyList<MediaItem>> ContinueWatching(int limit = 1) => Task.FromResult(NoItems);
        public virtual Task<MediaPage> Items(MediaQuery query) => Task.FromResult(new MediaPage(NoItems, 0));
        public virtual Task<IReadOnlyList<Genre>> Genres(MediaKind kind) => Task.FromResult<IReadOnlyList<Genre>>(new Genre[0]);
        public virtual Task<IReadOnlyList<int>> Years(MediaKind kind) => Task.FromResult<IReadOnlyList<int>>(new int[0]);
        public virtual Task<MediaDetails> Details(string id) => Task.FromResult<MediaDetails>(null);
        public virtual Task<IReadOnlyList<Season>> Seasons(string seriesId) => Task.FromResult<IReadOnlyList<Season>>(new Season[0]);
        public virtual Task<IReadOnlyList<MediaItem>> Episodes(string seriesId, string seasonId) => Task.FromResult(NoItems);
        public virtual Task<MediaItem> NextUp(string seriesId) => Task.FromResult<MediaItem>(null);
        public virtual Task SetFavorite(string id, bool favorite) => Task.CompletedTask;
        public virtual Task SetPlayed(string id, bool played) => Task.CompletedTask;
        public virtual Task ResetProgress(string id) => Task.CompletedTask;
        public virtual Task<IReadOnlyList<MediaItem>> NextUpList(int limit = 100) => Task.FromResult(NoItems);
        public virtual Task HideNextUp(string seriesId, string episodeId) => Task.CompletedTask;
        public virtual string Account => null;
        static readonly IReadOnlyList<LibraryAccount> NoAccounts = new LibraryAccount[0];
        public virtual Task<IReadOnlyList<LibraryAccount>> Accounts() => Task.FromResult(NoAccounts);
        public virtual Task<IReadOnlyList<LibraryAccount>> PublicAccounts() => Task.FromResult(NoAccounts);
        public virtual Task<string> SignIn(string name, string password) => Task.FromResult(Strings.T("core.profiles.unsupported"));
        public virtual Task<bool> SwitchAccount(string id) => Task.FromResult(false);
        public virtual Task SignOutAccount(string id) => Task.CompletedTask;
        public virtual Task<MediaItem> LastFinished(MediaKind kind) => Task.FromResult<MediaItem>(null);
        public virtual Task<IReadOnlyList<MediaItem>> Similar(string id, int limit = 20) => Task.FromResult(NoItems);
        public virtual Task<PersonDetails> Person(string id) => Task.FromResult<PersonDetails>(null);
        public virtual Task<IReadOnlyList<MediaItem>> Collection(string id) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<Studio>> Studios(MediaKind kind) => Task.FromResult<IReadOnlyList<Studio>>(new Studio[0]);
        public virtual Task<IReadOnlyList<string>> AgeRatings(MediaKind kind) => Task.FromResult<IReadOnlyList<string>>(new string[0]);
        public virtual bool CanStream => false;
        public virtual Task<PlaybackSource> Playback(string itemId, PlaybackDevice device, long startMs = -1, int? audioIndex = null,
            int? subtitleIndex = null, PlaybackFallback fallback = PlaybackFallback.None) => Task.FromResult<PlaybackSource>(null);
        public virtual Task Report(PlaybackReport report) => Task.CompletedTask;
    }

    // ---- home -------------------------------------------------------------------------------------------------------

    /// <summary>A smart home (Home Assistant, …): status tiles and actions.</summary>
    public interface IHomeControl : IPlugin
    {
        Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids);

        /// <summary>Whether <see cref="Activate"/> does something for this entity. Cheap.</summary>
        bool CanActivate(string id);

        /// <summary>The natural OK action (toggle a light, run a script).</summary>
        Task Activate(string id);

        /// <summary>
        /// Runs a scene the owner chose (config <c>home.scenes[]</c>, kept as given there): [action] is the plugin's own
        /// word for how, opaque to Navi (Home Assistant: a service such as "script.turn_on"); "" = the natural
        /// <see cref="Activate"/> of [target]. [target] may be "" when the action needs none. Refuses what
        /// <see cref="SceneProblem"/> refuses.
        /// </summary>
        Task RunScene(string action, string target);

        /// <summary>
        /// Why [action] on [target] is no scene (English, agents read it), null = it is (Android's sceneProblem). A scene
        /// only activates a scene-like entity its natural way, so a chosen scene (an API client may write
        /// <c>home.scenes</c>) cannot unlock a door or restart the home. The plugin's one rule: <see cref="RunScene"/> and
        /// the config check both ask it.
        /// </summary>
        string SceneProblem(string action, string target);

        /// <summary>Entities for the settings picker.</summary>
        Task<IReadOnlyList<EntityInfo>> Entities();

        /// <summary>
        /// A readable name for [id] while its state is not known (a scene's member before it was asked, or one the home no
        /// longer has); Navi never reads the id's format itself. Cheap, no network.
        /// </summary>
        string FallbackName(string id);

        // ---- rooms and controls (docs/design.md → data; defaults = "not offered") ----

        /// <summary>The home's rooms (Home Assistant areas) with their entities, in the home's order.</summary>
        Task<IReadOnlyList<Room>> Rooms();

        /// <summary>
        /// Switches [id] on or off (light, switch, fan, cover open/close, climate on/off). The default
        /// (<see cref="HomeControlBase.DefaultTurn"/>) asks the state and runs <see cref="Activate"/> (a toggle) only when
        /// it differs from [on]; nothing happens while the state is unknown. Homes with real on and off actions override it.
        /// </summary>
        Task Turn(string id, bool on);

        /// <summary>Sets a 0..100 level: light brightness, cover position (0 = closed), fan speed, volume.</summary>
        Task SetLevel(string id, int percent);

        /// <summary>Sets a target value: the temperature of a climate entity.</summary>
        Task SetTarget(string id, double value);

        /// <summary>Scenes and scripts to offer as "Szenen" (of [roomId] when given and the home knows it, else all).</summary>
        Task<IReadOnlyList<EntityInfo>> Scenes(string roomId = null);

        /// <summary>
        /// Pushes every change of [ids] to [onChange] (any thread) while the returned handle is open (Home Assistant: one
        /// WebSocket subscription). Null = no push; Navi then polls <see cref="States"/> while a page shows them.
        /// [onChange] runs on the plugin's socket thread: it must return quickly and must not call the plugin's network
        /// methods (post to the main thread, <see cref="Bg.Post"/>).
        /// </summary>
        IDisposable Watch(IReadOnlyList<string> ids, Action<EntityState> onChange);
    }

    /// <summary>
    /// [Display] the state as shown on a tile ("3 an", "12 °C · Bewölkt"); [Value] its short main value when the display
    /// says more (the temperature of a weather entity); [Icon] a Material Symbols name that shows the state (weather
    /// condition), null = the tile's own icon. A value: an optimistic change is a <see cref="With"/> copy, and a state equal
    /// to the one shown need not be pushed again (Equals compares every field).
    /// </summary>
    public sealed class EntityState : IEquatable<EntityState>
    {
        static readonly IReadOnlyCollection<HomeFeature> NoControls = new HomeFeature[0];

        public string Id { get; }
        public string Display { get; }
        public bool Active { get; }
        public bool Available { get; }
        public string Value { get; }
        public string Icon { get; }
        /// <summary>The entity's own name without its room in front ("Deckenlicht", not "Wohnzimmer Deckenlicht"); null = unknown.</summary>
        public string Name { get; }
        /// <summary>0..100 level when the entity has one: light brightness, cover position, fan speed, volume.</summary>
        public int? Level { get; }
        /// <summary>Climate: target and current temperature, the target's range and step, its unit ("°C").</summary>
        public double? Target { get; }
        public double? Current { get; }
        public double? Min { get; }
        public double? Max { get; }
        public double? Step { get; }
        public string Unit { get; }
        /// <summary>One short extra line ("Warmweiß", "Heizen", "Position"); null = none.</summary>
        public string Detail { get; }
        /// <summary>What the entity can do (which control page fits).</summary>
        public IReadOnlyCollection<HomeFeature> Controls { get; }
        /// <summary>What it is (the words and icons Navi uses for it).</summary>
        public DeviceKind Kind { get; }
        /// <summary>A weather entity's condition (Start's Zuhause card picks its picture by it); null = none or unknown.</summary>
        public WeatherCondition? Weather { get; }
        /// <summary>The service itself says it is night (Home Assistant's clear-night); Navi's own sun decides otherwise.</summary>
        public bool WeatherNight { get; }
        /// <summary>A weather entity's condition in words, in the UI language („Bewölkt“, without the temperature); null = none (Android 8a414c0).</summary>
        public string WeatherText { get; }

        public EntityState(string id, string display, bool active, bool available, string value = null, string icon = null, string name = null,
            int? level = null, double? target = null, double? current = null, double? min = null, double? max = null, double? step = null,
            string unit = null, string detail = null, IEnumerable<HomeFeature> controls = null, DeviceKind kind = DeviceKind.Other,
            WeatherCondition? weather = null, bool weatherNight = false, string weatherText = null)
        {
            Id = id; Display = display ?? ""; Active = active; Available = available; Value = value; Icon = icon; Name = name;
            Level = level; Target = target; Current = current; Min = min; Max = max; Step = step; Unit = unit; Detail = detail;
            Controls = controls == null ? NoControls : new HashSet<HomeFeature>(controls).OrderBy(c => c).ToArray();
            Kind = kind; Weather = weather; WeatherNight = weatherNight; WeatherText = weatherText;
        }

        /// <summary>
        /// A copy with the given fields changed (Kotlin's copy); a field left null keeps its value. The nullable ones
        /// (value, level …) can only be changed to another value here, not back to null.
        /// </summary>
        public EntityState With(string display = null, bool? active = null, bool? available = null, string value = null, string icon = null,
            string name = null, int? level = null, double? target = null, double? current = null, string detail = null,
            IEnumerable<HomeFeature> controls = null, DeviceKind? kind = null) =>
            new EntityState(Id, display ?? Display, active ?? Active, available ?? Available, value ?? Value, icon ?? Icon, name ?? Name,
                level ?? Level, target ?? Target, current ?? Current, Min, Max, Step, Unit, detail ?? Detail, controls ?? Controls, kind ?? Kind,
                Weather, WeatherNight, WeatherText);

        public bool Equals(EntityState o) =>
            o != null && Id == o.Id && Display == o.Display && Active == o.Active && Available == o.Available && Value == o.Value &&
            Icon == o.Icon && Name == o.Name && Level == o.Level && Target == o.Target && Current == o.Current && Min == o.Min &&
            Max == o.Max && Step == o.Step && Unit == o.Unit && Detail == o.Detail && Kind == o.Kind && Weather == o.Weather &&
            WeatherNight == o.WeatherNight && WeatherText == o.WeatherText && Controls.SequenceEqual(o.Controls);

        public override bool Equals(object obj) => Equals(obj as EntityState);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (Id ?? "").GetHashCode();
                h = h * 31 + Display.GetHashCode();
                h = h * 31 + (Active ? 1 : 0) + (Available ? 2 : 0);
                h = h * 31 + (Level ?? -1);
                h = h * 31 + (Target ?? 0).GetHashCode();
                h = h * 31 + (int)Kind;
                return h;
            }
        }
    }

    /// <summary>
    /// An entity for pickers and scene lists. [RoomId] its room (null = home-wide or unknown); [Members] the entities a
    /// scene sets (empty = unknown, e.g. a script); [Kind] what it is.
    /// </summary>
    public sealed class EntityInfo
    {
        public string Id { get; }
        public string Name { get; }
        public string RoomId { get; }
        public IReadOnlyList<string> Members { get; }
        public DeviceKind Kind { get; }

        public EntityInfo(string id, string name, string roomId = null, IReadOnlyList<string> members = null, DeviceKind kind = DeviceKind.Other)
        { Id = id; Name = name ?? ""; RoomId = roomId; Members = members ?? new string[0]; Kind = kind; }
    }

    /// <summary>Android's defaults of <see cref="IHomeControl"/>.</summary>
    public abstract class HomeControlBase : PluginBase, IHomeControl
    {
        public abstract Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids);
        public abstract bool CanActivate(string id);
        public abstract Task Activate(string id);
        public abstract Task RunScene(string action, string target);
        public virtual string SceneProblem(string action, string target) => null;
        public abstract Task<IReadOnlyList<EntityInfo>> Entities();
        public virtual string FallbackName(string id) => id;
        public virtual Task<IReadOnlyList<Room>> Rooms() => Task.FromResult<IReadOnlyList<Room>>(new Room[0]);
        public virtual Task Turn(string id, bool on) => DefaultTurn(this, id, on);
        public virtual Task SetLevel(string id, int percent) => Task.CompletedTask;
        public virtual Task SetTarget(string id, double value) => Task.CompletedTask;
        public virtual Task<IReadOnlyList<EntityInfo>> Scenes(string roomId = null) => Task.FromResult<IReadOnlyList<EntityInfo>>(new EntityInfo[0]);
        public virtual IDisposable Watch(IReadOnlyList<string> ids, Action<EntityState> onChange) => null;

        /// <summary>Android's default of <see cref="IHomeControl.Turn"/>: a toggle only when the known state differs.</summary>
        public static async Task DefaultTurn(IHomeControl home, string id, bool on)
        {
            if (!home.CanActivate(id)) return;
            var states = await home.States(new[] { id }).ConfigureAwait(false);
            if (!states.TryGetValue(id, out var st) || st == null) return;
            if (st.Active != on) await home.Activate(id).ConfigureAwait(false);
        }
    }

    // ---- TV sources and remote ---------------------------------------------------------------------------------------

    /// <summary>Brings a source (the box itself, a console) onto the TV screen through a local API (Samsung IP Control).</summary>
    public interface ISourceControl : IPlugin
    {
        IReadOnlyList<SourceInfo> Sources();

        Task Activate(string sourceId);

        /// <summary>The source currently on screen, if this plugin can tell (e.g. the TV's input); null = unknown.</summary>
        Task<string> Current();

        /// <summary>Whether [sourceId] delivers a picture right now (the "Kein Signal" view); null = cannot tell.</summary>
        Task<bool?> Signal(string sourceId);
    }

    public sealed class SourceInfo
    {
        public string Id { get; }
        public string Name { get; }
        public SourceInfo(string id, string name) { Id = id; Name = name ?? ""; }
    }

    /// <summary>Android's defaults of <see cref="ISourceControl"/>.</summary>
    public abstract class SourceControlBase : PluginBase, ISourceControl
    {
        public abstract IReadOnlyList<SourceInfo> Sources();
        public abstract Task Activate(string sourceId);
        public virtual Task<string> Current() => Task.FromResult<string>(null);
        public virtual Task<bool?> Signal(string sourceId) => Task.FromResult<bool?>(null);
    }

    /// <summary>
    /// A TV remote over the network (volume, mute, power, …). Besides raw <see cref="Keys"/>, the control API uses the
    /// direct calls below where the TV's local API has them; each answers false when this plugin cannot do it (Navi then
    /// tries its own fallback) and throws when the TV refused or did not answer.
    /// </summary>
    public interface ITvRemote : IPlugin
    {
        /// <summary>Remote keys (Samsung: KEY_VOLUP …); "WAIT:&lt;ms&gt;" pauses.</summary>
        Task Keys(params string[] keys);

        /// <summary>Switches the TV on or to standby.</summary>
        Task<bool> Power(bool on);

        /// <summary>Sets the volume to [level] (0–100).</summary>
        Task<bool> SetVolume(int level);

        /// <summary>Changes the volume by [delta] steps (negative: quieter).</summary>
        Task<bool> StepVolume(int delta);

        Task<bool> SetMuted(bool muted);

        /// <summary>What the TV tells about itself now; null when this plugin cannot read anything.</summary>
        Task<TvState> State();
    }

    /// <summary>The TV's state as far as its API tells: every field null when unknown; [Volume] 0–100, [Input] e.g. "HDMI4".</summary>
    public sealed class TvState
    {
        public bool? Power { get; }
        public string Input { get; }
        public int? Volume { get; }
        public bool? Muted { get; }
        public TvState(bool? power, string input, int? volume, bool? muted) { Power = power; Input = input; Volume = volume; Muted = muted; }
    }

    /// <summary>
    /// Android's defaults of <see cref="ITvRemote"/> (for a TV plugin without inputs; one with inputs writes them itself).
    /// Kept as the contract's defaults although only the checks' fake TVs derive today (SamsungTv writes every member).
    /// </summary>
    public abstract class TvRemoteBase : PluginBase, ITvRemote
    {
        public abstract Task Keys(params string[] keys);
        public virtual Task<bool> Power(bool on) => Task.FromResult(false);
        public virtual Task<bool> SetVolume(int level) => Task.FromResult(false);
        public virtual Task<bool> StepVolume(int delta) => Task.FromResult(false);
        public virtual Task<bool> SetMuted(bool muted) => Task.FromResult(false);
        public virtual Task<TvState> State() => Task.FromResult<TvState>(null);
    }

    // ---- live TV ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Live TV of an operator (Swisscom/Wingo today): the channel lineup, switching channels in the operator's player and,
    /// where a public programme guide exists, what is on. Tizen: the operator's own app on the TV (Wingo TV or blue TV,
    /// owner 2026-11-28); without one, live TV is a source of category live (the TV box on an input). The guide's pages
    /// talk only to this contract, so another provider is another plugin (docs/plugins.md → Writing a live TV plugin).
    /// </summary>
    public interface ILiveTv : IPlugin
    {
        /// <summary>The operator's TV app; its app tile on Watch resumes live TV through <see cref="ResumeLive"/>. Null = none.</summary>
        string AppPackage { get; }

        /// <summary>
        /// The channels to show, in lineup order. Android reads them from its config (cheap); a call here (a plugin may have
        /// to ask, cached by it).
        /// </summary>
        Task<IReadOnlyList<TvChannel>> Channels();

        /// <summary>Logo of [channel]: an https URL, or null. Cheap.</summary>
        string Logo(TvChannel channel);

        /// <summary>Puts the TV on the box and starts [channel] in the operator's app.</summary>
        Task Play(TvChannel channel);

        /// <summary>Back to live TV on the last channel.</summary>
        Task ResumeLive();

        /// <summary>What runs now and next on the channels [ids]; empty when there is no programme guide.</summary>
        Task<IReadOnlyDictionary<string, NowNext>> NowNext(IReadOnlyList<string> ids);

        /// <summary>
        /// The broadcasts overlapping [from] … [to] (epoch ms) per channel id, sorted by start; empty when there is no
        /// programme guide. Implementations cache and keep only a few hours.
        /// </summary>
        Task<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>> Guide(IReadOnlyList<string> ids, long from, long to);

        /// <summary>
        /// Tizen-only: [channel] in the operator's app at [program] (a broadcast of the guide; null = what runs now), as far
        /// as the app can be taken there. Throws with a message for the page.
        /// </summary>
        Task Play(TvChannel channel, TvProgram program);

        /// <summary>Tizen-only: <see cref="Play(TvChannel, TvProgram)"/> shows a later broadcast too (its page in the operator's app); else the guide announces it.</summary>
        bool OpensLater { get; }
    }

    /// <summary>[Id] the operator's channel id, [Number] the position in its lineup.</summary>
    public sealed class TvChannel
    {
        public string Id { get; }
        public int Number { get; }
        public string Name { get; }
        public TvChannel(string id, int number, string name) { Id = id; Number = number; Name = name ?? ""; }
    }

    /// <summary>
    /// A broadcast; [Start] and [End] in epoch ms; [Subtitle] e.g. an episode title, null = none; [Id] the operator's id of
    /// the broadcast (Tizen: its page in the operator's app), null = none.
    /// </summary>
    public sealed class TvProgram
    {
        public string Title { get; }
        public long Start { get; }
        public long End { get; }
        public string Subtitle { get; }
        public string Id { get; }
        public TvProgram(string title, long start, long end, string subtitle = null, string id = null)
        { Title = title ?? ""; Start = start; End = end; Subtitle = subtitle; Id = id; }
    }

    public sealed class NowNext
    {
        public TvProgram Now { get; }
        public TvProgram Next { get; }
        public NowNext(TvProgram now, TvProgram next) { Now = now; Next = next; }

        /// <summary>The broadcast running at [time] (the next one once the current one is over), or null.</summary>
        public TvProgram At(long time)
        {
            if (Now != null && time < Now.End) return Now;
            if (Next != null && time >= Next.Start && time < Next.End) return Next;
            return null;
        }
    }

    /// <summary>Android's defaults of <see cref="ILiveTv"/>.</summary>
    public abstract class LiveTvBase : PluginBase, ILiveTv
    {
        public virtual string AppPackage => null;
        public abstract Task<IReadOnlyList<TvChannel>> Channels();
        public abstract string Logo(TvChannel channel);
        public abstract Task Play(TvChannel channel);
        public abstract Task ResumeLive();
        public virtual Task<IReadOnlyDictionary<string, NowNext>> NowNext(IReadOnlyList<string> ids) =>
            Task.FromResult<IReadOnlyDictionary<string, NowNext>>(new Dictionary<string, NowNext>());
        public virtual Task<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>> Guide(IReadOnlyList<string> ids, long from, long to) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>>(new Dictionary<string, IReadOnlyList<TvProgram>>());
        /// <summary>Android's way: the channel plays (<see cref="Play(TvChannel)"/>), whatever broadcast was chosen.</summary>
        public virtual Task Play(TvChannel channel, TvProgram program) => Play(channel);
        public virtual bool OpensLater => false;
    }

    // ---- music --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A music service (Spotify today; others later): shelves to browse on the Music page and playback on an output
    /// device (the service's own app on the TV or the box, speakers …).
    /// </summary>
    public interface IMusicService : IPlugin
    {
        /// <summary>
        /// The account the service is signed in with (any stable id; "" = none or unknown). Navi's cached lists belong to
        /// it: another account drops them. Cheap, no network.
        /// </summary>
        string AccountId { get; }

        /// <summary>The Music page opened: get the playback device ready without showing anything.</summary>
        Task WarmUp();

        /// <summary>
        /// Tizen: the name this TV's own app of the service goes by („Spotify“), by which Navi finds the installed app and
        /// hands its id to <see cref="TvApp"/>; null = the service has no app on the TV.
        /// </summary>
        string TvAppName { get; }

        /// <summary>
        /// Tizen: the id of this TV's app of the service (<see cref="TvAppName"/>), which the plugin starts for a play on the
        /// TV; kept in the plugin's config, so a set saves (a worker, never the UI thread).
        /// </summary>
        string TvApp { get; set; }

        /// <summary>Rows for the Music page: recently played, own playlists, top tracks …</summary>
        Task<IReadOnlyList<MusicShelf>> Shelves();

        /// <summary>What is playing now (on any device of the account), or null.</summary>
        Task<NowPlaying> NowPlaying();

        /// <summary>Plays [item] on [deviceId], or on the preferred device when null.</summary>
        Task Play(MusicItem item, string deviceId = null);

        Task Control(MusicControl action);

        Task SetVolume(int percent);

        Task<IReadOnlyList<MusicDevice>> Devices();

        /// <summary>Moves playback to [deviceId].</summary>
        Task Transfer(string deviceId);

        Task<IReadOnlyList<MusicItem>> Search(string query);

        /// <summary>Recently played tracks, newest first (Start's live card when nothing plays).</summary>
        Task<IReadOnlyList<MusicItem>> RecentlyPlayed(int limit = 1);

        // ---- library (docs/design.md → data; defaults = "not offered", the Music page hides what Features lacks) ----

        /// <summary>Cheap.</summary>
        IReadOnlyCollection<MusicFeature> Features { get; }

        /// <summary>Saved albums, newest first; <see cref="MusicItem.Kind"/> Album.</summary>
        Task<IReadOnlyList<MusicItem>> Albums(int start = 0, int limit = 50);

        /// <summary>Followed artists; kind Artist.</summary>
        Task<IReadOnlyList<MusicItem>> Artists(int start = 0, int limit = 50);

        /// <summary>Own and followed playlists; kind Playlist.</summary>
        Task<IReadOnlyList<MusicItem>> Playlists(int start = 0, int limit = 50);

        /// <summary>Live stations ("Radio"); kind Station.</summary>
        Task<IReadOnlyList<MusicItem>> Stations();

        /// <summary>The tracks of an album or playlist, in order (each with <see cref="MusicItem.ContextUri"/> = the container's uri).</summary>
        Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container);

        /// <summary>One page of <see cref="Tracks(MusicItem)"/> for long playlists; the default slices the full list.</summary>
        Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container, int start, int limit);

        /// <summary>When the login runs out (epoch ms), if it does (Spotify: 6 months); Navi reminds ahead of time. Cheap.</summary>
        long? LoginExpires();

        /// <summary>An artist's page: top tracks, albums, related artists; null when unknown.</summary>
        Task<ArtistPage> Artist(MusicItem artist);

        /// <summary>What plays after the current track.</summary>
        Task<IReadOnlyList<MusicItem>> Queue();

        Task Seek(long positionMs);

        /// <summary>Shuffle on or off (<see cref="MusicFeature.Shuffle"/>); <see cref="Core.NowPlaying.Shuffle"/> tells the state.</summary>
        Task Shuffle(bool on);

        /// <summary>How many items of [kind] (Album, Artist, Playlist) the library has, for "42 Alben" and grid sizes; -1 = unknown.</summary>
        Task<int> Count(MusicKind kind);
    }

    /// <summary>[Uri] what to play; [ContextUri] the playlist/album it came from (playback continues there).</summary>
    public sealed class MusicItem
    {
        public string Id { get; }
        public string Title { get; }
        public string Subtitle { get; }
        /// <summary>Null = none.</summary>
        public string ImageUrl { get; }
        public string Uri { get; }
        public string ContextUri { get; }
        public MusicKind Kind { get; }
        /// <summary>A track's length, 0 = unknown.</summary>
        public long DurationMs { get; }
        /// <summary>One extra line (album of a track, "12 Titel", genre); null = none.</summary>
        public string Detail { get; }
        /// <summary>The (first) artist of a track or album, to open the artist page directly; null = unknown.</summary>
        public string ArtistUri { get; }
        /// <summary>A large image (≈ 640 px) for headers and the player; null = only <see cref="ImageUrl"/>.</summary>
        public string LargeImageUrl { get; }
        /// <summary>An album/playlist whose tracks the service will not list (someone else's playlist): it plays as a whole.</summary>
        public bool TracksHidden { get; }

        public MusicItem(string id, string title, string subtitle, string imageUrl, string uri, string contextUri = null,
            MusicKind kind = MusicKind.Track, long durationMs = 0, string detail = null, string artistUri = null, string largeImageUrl = null,
            bool tracksHidden = false)
        {
            Id = id ?? ""; Title = title ?? ""; Subtitle = subtitle ?? ""; ImageUrl = imageUrl; Uri = uri ?? ""; ContextUri = contextUri;
            Kind = kind; DurationMs = durationMs; Detail = detail; ArtistUri = artistUri; LargeImageUrl = largeImageUrl; TracksHidden = tracksHidden;
        }
    }

    public sealed class MusicShelf
    {
        public string Title { get; }
        public IReadOnlyList<MusicItem> Items { get; }
        public MusicShelf(string title, IReadOnlyList<MusicItem> items) { Title = title ?? ""; Items = items ?? new MusicItem[0]; }
    }

    public sealed class MusicDevice
    {
        public string Id { get; }
        public string Name { get; }
        public string Type { get; }
        public bool Active { get; }
        /// <summary>0–100, null = unknown.</summary>
        public int? Volume { get; }
        public MusicDevice(string id, string name, string type, bool active, int? volume) { Id = id ?? ""; Name = name ?? ""; Type = type ?? ""; Active = active; Volume = volume; }
    }

    public sealed class NowPlaying
    {
        public string Title { get; }
        public string Artist { get; }
        public string ImageUrl { get; }
        public bool Playing { get; }
        public long ProgressMs { get; }
        public long DurationMs { get; }
        /// <summary>The device's name and id; null = unknown.</summary>
        public string Device { get; }
        public string DeviceId { get; }
        public int? Volume { get; }
        /// <summary>The album of the track, when the service knows it.</summary>
        public string Album { get; }
        /// <summary>The track and the album/playlist it plays from.</summary>
        public string TrackUri { get; }
        public string ContextUri { get; }
        /// <summary>A large cover (≈ 640 px) for the full-screen player; null = only <see cref="ImageUrl"/>.</summary>
        public string LargeImageUrl { get; }
        /// <summary>Null = unknown.</summary>
        public bool? Shuffle { get; }

        public NowPlaying(string title, string artist, string imageUrl, bool playing, long progressMs, long durationMs, string device, string deviceId,
            int? volume, string album = null, string trackUri = null, string contextUri = null, string largeImageUrl = null, bool? shuffle = null)
        {
            Title = title ?? ""; Artist = artist ?? ""; ImageUrl = imageUrl; Playing = playing; ProgressMs = progressMs; DurationMs = durationMs;
            Device = device; DeviceId = deviceId; Volume = volume; Album = album; TrackUri = trackUri; ContextUri = contextUri;
            LargeImageUrl = largeImageUrl; Shuffle = shuffle;
        }
    }

    /// <summary>Android's defaults of <see cref="IMusicService"/>.</summary>
    public abstract class MusicServiceBase : PluginBase, IMusicService
    {
        static readonly IReadOnlyList<MusicItem> NoItems = new MusicItem[0];
        static readonly IReadOnlyCollection<MusicFeature> NoFeatures = new MusicFeature[0];

        public virtual string AccountId => "";
        public virtual Task WarmUp() => Task.CompletedTask;
        public virtual string TvAppName => null;
        public virtual string TvApp { get => ""; set { } }
        public abstract Task<IReadOnlyList<MusicShelf>> Shelves();
        public abstract Task<NowPlaying> NowPlaying();
        public abstract Task Play(MusicItem item, string deviceId = null);
        public abstract Task Control(MusicControl action);
        public abstract Task SetVolume(int percent);
        public abstract Task<IReadOnlyList<MusicDevice>> Devices();
        public abstract Task Transfer(string deviceId);
        public virtual Task<IReadOnlyList<MusicItem>> Search(string query) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> RecentlyPlayed(int limit = 1) => Task.FromResult(NoItems);
        public virtual IReadOnlyCollection<MusicFeature> Features => NoFeatures;
        public virtual Task<IReadOnlyList<MusicItem>> Albums(int start = 0, int limit = 50) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Artists(int start = 0, int limit = 50) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Playlists(int start = 0, int limit = 50) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Stations() => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container) => Task.FromResult(NoItems);
        public virtual Task<IReadOnlyList<MusicItem>> Tracks(MusicItem container, int start, int limit) => DefaultTracks(this, container, start, limit);
        public virtual long? LoginExpires() => null;
        public virtual Task<ArtistPage> Artist(MusicItem artist) => Task.FromResult<ArtistPage>(null);
        public virtual Task<IReadOnlyList<MusicItem>> Queue() => Task.FromResult(NoItems);
        public virtual Task Seek(long positionMs) => Task.CompletedTask;
        public virtual Task Shuffle(bool on) => Task.CompletedTask;
        public virtual Task<int> Count(MusicKind kind) => Task.FromResult(-1);

        /// <summary>Android's default of the paged <see cref="IMusicService.Tracks(MusicItem, int, int)"/>: a slice of the full list.</summary>
        public static async Task<IReadOnlyList<MusicItem>> DefaultTracks(IMusicService music, MusicItem container, int start, int limit) =>
            (await music.Tracks(container).ConfigureAwait(false)).Skip(start).Take(limit).ToList();
    }

    // ---- games ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A game platform account (PlayStation Network, Nintendo …): recently played titles for the Play page and, where
    /// the platform offers it, what is being played right now.
    /// </summary>
    public interface IGameService : IPlugin
    {
        /// <summary>External sources (config <c>sources[].id</c>, e.g. "ps5", "switch") this account belongs to. Cheap.</summary>
        IReadOnlyList<string> SourceIds { get; }

        Task<IReadOnlyList<PlayedTitle>> Recent(int limit = 12);

        /// <summary>Null = the platform does not tell.</summary>
        Task<GamePresence> Presence();

        /// <summary>When the login runs out (epoch ms), if it does; Navi reminds ahead of time. Cheap.</summary>
        long? LoginExpires();
    }

    /// <summary>[LastPlayed] epoch ms and [PlayMinutes]: null = unknown.</summary>
    public sealed class PlayedTitle
    {
        public string Id { get; }
        public string Name { get; }
        public string ImageUrl { get; }
        public long? LastPlayed { get; }
        public long? PlayMinutes { get; }
        public PlayedTitle(string id, string name, string imageUrl, long? lastPlayed, long? playMinutes)
        { Id = id ?? ""; Name = name ?? ""; ImageUrl = imageUrl; LastPlayed = lastPlayed; PlayMinutes = playMinutes; }
    }

    public sealed class GamePresence
    {
        public bool Online { get; }
        /// <summary>What runs now; null = nothing.</summary>
        public PlayedTitle Playing { get; }
        /// <summary>The console's name ("PS5"); null = unknown.</summary>
        public string Device { get; }
        public GamePresence(bool online, PlayedTitle playing, string device) { Online = online; Playing = playing; Device = device; }
    }

    /// <summary>Android's defaults of <see cref="IGameService"/>.</summary>
    public abstract class GameServiceBase : PluginBase, IGameService
    {
        public abstract IReadOnlyList<string> SourceIds { get; }
        public abstract Task<IReadOnlyList<PlayedTitle>> Recent(int limit = 12);
        public virtual Task<GamePresence> Presence() => Task.FromResult<GamePresence>(null);
        public virtual long? LoginExpires() => null;
    }
}
