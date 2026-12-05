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

        /// <summary>
        /// Accounts can be added beside the others (owner 2026-12-05: the profile picker's „Profil hinzufügen“, the phone
        /// page's <see cref="SignIn"/>); false hides the tile. Cheap, no network.
        /// </summary>
        bool AddsAccounts { get; }

        /// <summary>
        /// Starts adding an account on the TV (<see cref="AccountLogin"/>: a code approved in another app of the library);
        /// null when this library has no such way (the phone page's <see cref="SignIn"/> only). Throws
        /// <see cref="AccountLogin.Unavailable"/> when the server does not offer it now, anything else when it did not answer.
        /// </summary>
        Task<AccountLogin> BeginAccountLogin();

        /// <summary>Makes [id] (one of <see cref="Accounts"/>) the active account; false when the TV has no login for it.</summary>
        Task<bool> SwitchAccount(string id);

        /// <summary>Forgets [id]'s login on this TV (the active one: another becomes active, else none).</summary>
        Task SignOutAccount(string id);

        /// <summary>
        /// Approves another app's login [code] with the active account (H2: Seerr's Jellyfin Quick Connect, so the request
        /// service signs the profile in without a click; Android f542272). False when the library cannot or refused.
        /// </summary>
        Task<bool> ApproveLogin(string code);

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
        /// <summary>The title's TMDB number (H2: the request service's numbering, Android f542272); 0 = unknown (asked with the details).</summary>
        public virtual int TmdbId => 0;
    }

    /// <summary>
    /// Optional server storage for the current Navi profile's name and the overviews' looks (Android's
    /// LibraryProfilePreferences, f542272; Jellyfin's display preferences). A media library implements it beside
    /// <see cref="IMediaLibrary"/>; the caller keeps a cache per server and account (<see cref="Config.ProfilePreferencesOf"/>).
    /// </summary>
    public interface ILibraryProfilePreferences
    {
        /// <summary>Identifies the configured server (the cache's key with the account); null = none. Cheap.</summary>
        string PreferencesServer { get; }

        /// <summary>
        /// Reads [account]'s values on [server], fills the missing ones from [defaults] and applies [changes] (keys of
        /// <see cref="LibraryProfilePreferences.Keys"/>); answers every value the server now has.
        /// </summary>
        Task<IReadOnlyDictionary<string, string>> SyncPreferences(string server, string account,
            IReadOnlyDictionary<string, string> defaults, IReadOnlyDictionary<string, string> changes);
    }

    /// <summary>The keys of <see cref="ILibraryProfilePreferences"/> (Android's companion object).</summary>
    public static class LibraryProfilePreferences
    {
        /// <summary>The profile's name in Navi.</summary>
        public const string Name = "displayName";

        public static readonly IReadOnlyCollection<string> Keys = new[] { Name, "movies.view", "movies.size", "series.view", "series.size" };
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
        public virtual bool AddsAccounts => false;
        public virtual Task<AccountLogin> BeginAccountLogin() => Task.FromResult<AccountLogin>(null);
        public virtual Task<bool> SwitchAccount(string id) => Task.FromResult(false);
        public virtual Task SignOutAccount(string id) => Task.CompletedTask;
        public virtual Task<bool> ApproveLogin(string code) => Task.FromResult(false);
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

        /// <summary>
        /// The id of the channel watched last — the one Navi started, or a newer one tuned in the operator's app — or null
        /// when unknown (Android's LiveTv.lastChannel; it may ask the operator's app). Live TV shows it first (Start's
        /// slide, the guide's focus).
        /// </summary>
        Task<string> LastChannel();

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
    /// the broadcast (Tizen: its page in the operator's app), null = none; [Image] a still of it (an http(s) URL, about
    /// full-HD wide), null = none: Live TV's stages show it instead of a fixed picture (Android fe5a30f).
    /// </summary>
    public sealed class TvProgram
    {
        public string Title { get; }
        public long Start { get; }
        public long End { get; }
        public string Subtitle { get; }
        public string Id { get; }
        public string Image { get; }
        public TvProgram(string title, long start, long end, string subtitle = null, string id = null, string image = null)
        { Title = title ?? ""; Start = start; End = end; Subtitle = subtitle; Id = id; Image = image; }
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
        public virtual Task<string> LastChannel() => Task.FromResult<string>(null);
        public virtual Task<IReadOnlyDictionary<string, NowNext>> NowNext(IReadOnlyList<string> ids) =>
            Task.FromResult<IReadOnlyDictionary<string, NowNext>>(new Dictionary<string, NowNext>());
        public virtual Task<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>> Guide(IReadOnlyList<string> ids, long from, long to) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>>(new Dictionary<string, IReadOnlyList<TvProgram>>());
        /// <summary>Android's way: the channel plays (<see cref="Play(TvChannel)"/>), whatever broadcast was chosen.</summary>
        public virtual Task Play(TvChannel channel, TvProgram program) => Play(channel);
        public virtual bool OpensLater => false;
    }
}
