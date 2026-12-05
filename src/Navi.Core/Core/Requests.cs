using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core
{
    // Requests (owner 2026-11-29, Ansehen phase 4, H2; Android's core/Requests.kt, f542272): a service that brings missing
    // films and series into the library (Seerr). Titles are numbered as TMDB numbers them, so they can be named before the
    // library has them. Members returning a Task are Android's blocking calls.

    /// <summary>Whether a title is in the library or on its way.</summary>
    public enum Availability { Unknown, Requested, Processing, Partial, Available, Blocked }

    /// <summary>
    /// A title as the request service knows it: [Kind] Movie or Series, its TMDB number, the pictures' addresses (any size
    /// the service chose; null = none), its [Status] (and [Status4k]), [Progress] 0..1 while it downloads (-1: nothing
    /// known) and [LibraryId], the library's own item when the library has it (null = not there).
    /// </summary>
    public sealed class RequestTitle
    {
        public MediaKind Kind { get; }
        public int TmdbId { get; }
        public string Title { get; }
        public int Year { get; }
        public string Overview { get; }
        public string Poster { get; }
        public string Backdrop { get; }
        public Availability Status { get; }
        public Availability Status4k { get; }
        public float Progress { get; }
        public string LibraryId { get; }

        public RequestTitle(MediaKind kind, int tmdbId, string title, int year = 0, string overview = null, string poster = null,
            string backdrop = null, Availability status = Availability.Unknown, Availability status4k = Availability.Unknown,
            float progress = -1f, string libraryId = null)
        {
            Kind = kind; TmdbId = tmdbId; Title = title ?? ""; Year = year; Overview = overview; Poster = poster; Backdrop = backdrop;
            Status = status; Status4k = status4k; Progress = progress; LibraryId = libraryId;
        }

        /// <summary>"movie:603", "tv:1399".</summary>
        public string Key => KeyOf(Kind, TmdbId);

        public static string KeyOf(MediaKind kind, int tmdbId) => (kind == MediaKind.Series ? "tv:" : "movie:") + tmdbId;
    }

    /// <summary>A series' season as the request service sees it: its episodes, whether the library has it, when it airs (ms, 0 = unknown).</summary>
    public sealed class RequestSeason
    {
        public int Number { get; }
        public int Episodes { get; }
        public Availability Status { get; }
        public long AirDate { get; }
        public RequestSeason(int number, int episodes, Availability status, long airDate = 0L)
        { Number = number; Episodes = episodes; Status = status; AirDate = airDate; }
    }

    /// <summary>
    /// A title's details for a request: its seasons (series), whether 4K can be asked for ([Can4k]), whether single
    /// seasons can ([Partial]; else a series is asked for whole), [MediaId] the service's own number of it (0: it does not
    /// know the title yet, so no issue can be reported).
    /// </summary>
    public sealed class RequestDetails
    {
        public RequestTitle Title { get; }
        public IReadOnlyList<RequestSeason> Seasons { get; }
        public bool Can4k { get; }
        public bool Partial { get; }
        public int MediaId { get; }
        public RequestDetails(RequestTitle title, IReadOnlyList<RequestSeason> seasons = null, bool can4k = false, bool partial = true, int mediaId = 0)
        { Title = title; Seasons = seasons ?? new RequestSeason[0]; Can4k = can4k; Partial = partial; MediaId = mediaId; }
    }

    /// <summary>A request's state at the service.</summary>
    public enum RequestState { Pending, Approved, Declined, Failed, Completed }

    /// <summary>
    /// One of the person's requests: [Seasons] asked for (empty: a film or every season), [Progress] 0..1 while it
    /// downloads (-1: nothing known) with [MinutesLeft] (-1 unknown), [AvailableAt] when it became available (0 unknown).
    /// Who asked (<see cref="IMediaRequests.AvailableRequests"/> also lists other people's; Android 1f2ae65): [RequestedBy]
    /// the service's name of the person ("" unknown), [RequesterAccount] the media-library account behind it ("" unknown),
    /// [Mine] whether it is the active profile's own.
    /// </summary>
    public sealed class MediaRequest
    {
        public int Id { get; }
        public RequestTitle Title { get; }
        public IReadOnlyList<int> Seasons { get; }
        public bool Is4k { get; }
        public long RequestedAt { get; }
        public RequestState State { get; }
        public float Progress { get; }
        public int MinutesLeft { get; }
        public long AvailableAt { get; }
        public string RequestedBy { get; }
        public string RequesterAccount { get; }
        public bool Mine { get; }

        public MediaRequest(int id, RequestTitle title, IReadOnlyList<int> seasons = null, bool is4k = false, long requestedAt = 0L,
            RequestState state = RequestState.Pending, float progress = -1f, int minutesLeft = -1, long availableAt = 0L,
            string requestedBy = "", string requesterAccount = "", bool mine = true)
        {
            Id = id; Title = title; Seasons = seasons ?? new int[0]; Is4k = is4k; RequestedAt = requestedAt; State = state;
            Progress = progress; MinutesLeft = minutesLeft; AvailableAt = availableAt;
            RequestedBy = requestedBy ?? ""; RequesterAccount = requesterAccount ?? ""; Mine = mine;
        }
    }

    /// <summary>What a reported problem is about (Seerr's issue types 1–4).</summary>
    public enum IssueKind { Video, Audio, Subtitles, Other }

    /// <summary>A problem the person reported ([Season]/[Episode] 0: the whole title).</summary>
    public sealed class MediaIssue
    {
        public int Id { get; }
        public RequestTitle Title { get; }
        public IssueKind Kind { get; }
        public int Season { get; }
        public int Episode { get; }
        public long CreatedAt { get; }
        public bool Open { get; }

        public MediaIssue(int id, RequestTitle title, IssueKind kind, int season = 0, int episode = 0, long createdAt = 0L, bool open = true)
        { Id = id; Title = title; Kind = kind; Season = season; Episode = episode; CreatedAt = createdAt; Open = open; }
    }

    /// <summary>The service's suggestion lists (the kind each holds: <see cref="DiscoverLists.Kind"/>).</summary>
    public enum DiscoverList { Trending, PopularMovies, PopularSeries, UpcomingMovies, UpcomingSeries }

    /// <summary>Android's DiscoverList(kind): the kind of a list's titles, null = both (Trending).</summary>
    public static class DiscoverLists
    {
        public static MediaKind? Kind(this DiscoverList list)
        {
            switch (list)
            {
                case DiscoverList.PopularMovies:
                case DiscoverList.UpcomingMovies: return MediaKind.Movie;
                case DiscoverList.PopularSeries:
                case DiscoverList.UpcomingSeries: return MediaKind.Series;
                default: return null;
            }
        }
    }

    public sealed class DiscoverPage
    {
        public IReadOnlyList<RequestTitle> Titles { get; }
        public bool HasMore { get; }
        public DiscoverPage(IReadOnlyList<RequestTitle> titles, bool hasMore = false) { Titles = titles ?? new RequestTitle[0]; HasMore = hasMore; }
    }

    /// <summary>A genre of the request service with a picture ([Backdrop], null = none). A value (Android's data class).</summary>
    public sealed class RequestGenre : IEquatable<RequestGenre>
    {
        public int Id { get; }
        public string Name { get; }
        public string Backdrop { get; }
        public MediaKind Kind { get; }
        public RequestGenre(int id, string name, string backdrop, MediaKind kind) { Id = id; Name = name ?? ""; Backdrop = backdrop; Kind = kind; }

        public bool Equals(RequestGenre o) => o != null && Id == o.Id && Name == o.Name && Backdrop == o.Backdrop && Kind == o.Kind;
        public override bool Equals(object obj) => Equals(obj as RequestGenre);
        public override int GetHashCode() { unchecked { return (Id * 31 + Name.GetHashCode()) * 31 + (int)Kind; } }
    }

    /// <summary>
    /// A request service (Seerr; Android's MediaRequests). Every call is per the active profile's own login
    /// (<see cref="ILibraryBroker.LibraryAccount"/>). Errors fault the task (network, an expired login the plugin could
    /// not renew); <see cref="Request"/> and <see cref="ReportIssue"/> answer null when done, else why not in the
    /// person's words.
    /// </summary>
    public interface IMediaRequests : IPlugin
    {
        /// <summary>Films and series by name, also those the library does not have.</summary>
        Task<IReadOnlyList<RequestTitle>> Search(string query);

        Task<DiscoverPage> Discover(DiscoverList list, int page = 1, int? genreId = null);

        Task<IReadOnlyList<RequestGenre>> Genres(MediaKind kind);

        /// <summary>[kind] Movie or Series; null when the service does not know the title.</summary>
        Task<RequestDetails> Details(MediaKind kind, int tmdbId);

        /// <summary>
        /// The title's trailer on the web (a YouTube address; owner 2026-12-05, Android 67da25a), null: none known. In the
        /// display language first, else the title's original language, else English; in each a trailer before a teaser.
        /// Asked only by a title's own page (it may take further calls).
        /// </summary>
        Task<string> Trailer(MediaKind kind, int tmdbId);

        /// <summary>Asks for a film, or for a series' [seasons] (null: every season); [is4k] the 4K version.</summary>
        Task<string> Request(MediaKind kind, int tmdbId, IReadOnlyList<int> seasons, bool is4k);

        /// <summary>The person's own requests, the newest first.</summary>
        Task<IReadOnlyList<MediaRequest>> MyRequests();

        /// <summary>The problems the person reported, the newest first.</summary>
        Task<IReadOnlyList<MediaIssue>> MyIssues();

        /// <summary>
        /// Whether the active profile's login may see everyone's requests (Seerr: an admin, „Manage requests“ or „View
        /// requests“); the bell's filter „Alle“ shows only then (Android 1f2ae65).
        /// </summary>
        Task<bool> SeesAllRequests();

        /// <summary>
        /// Requests whose titles the library has now (a film, or a series' asked-for seasons), the latest change first, one
        /// page at most (the bell, owner 2026-12-04; Android 1f2ae65); [everyone] also other people's (only with
        /// <see cref="SeesAllRequests"/>). [named] says which request ids need their title's name and pictures (a lookup
        /// each where the service does not send them; null: every one); the others may come with the number alone. Their
        /// <see cref="RequestTitle.Status"/> is <see cref="Availability.Available"/>.
        /// </summary>
        Task<IReadOnlyList<MediaRequest>> AvailableRequests(bool everyone, Func<int, bool> named = null);

        /// <summary>Reports a problem with a title the service knows ([season]/[episode] 0: the whole title).</summary>
        Task<string> ReportIssue(MediaKind kind, int tmdbId, IssueKind issue, int season, int episode, string message);
    }

    /// <summary>
    /// The base of a request service: Android's MediaRequests' defaults (C# 8 on .NET Core 2.1 has no default interface
    /// members): no trailer, nobody else's requests, and the available ones among the person's own.
    /// </summary>
    public abstract class MediaRequestsBase : PluginBase, IMediaRequests
    {
        public abstract Task<IReadOnlyList<RequestTitle>> Search(string query);
        public abstract Task<DiscoverPage> Discover(DiscoverList list, int page = 1, int? genreId = null);
        public abstract Task<IReadOnlyList<RequestGenre>> Genres(MediaKind kind);
        public abstract Task<RequestDetails> Details(MediaKind kind, int tmdbId);
        public virtual Task<string> Trailer(MediaKind kind, int tmdbId) => Task.FromResult<string>(null);
        public abstract Task<string> Request(MediaKind kind, int tmdbId, IReadOnlyList<int> seasons, bool is4k);
        public abstract Task<IReadOnlyList<MediaRequest>> MyRequests();
        public abstract Task<IReadOnlyList<MediaIssue>> MyIssues();
        public virtual Task<bool> SeesAllRequests() => Task.FromResult(false);

        public virtual async Task<IReadOnlyList<MediaRequest>> AvailableRequests(bool everyone, Func<int, bool> named = null) =>
            (await MyRequests().ConfigureAwait(false)).Where(r => r.Title.Status == Availability.Available).ToList();

        public abstract Task<string> ReportIssue(MediaKind kind, int tmdbId, IssueKind issue, int season, int episode, string message);
    }
}
