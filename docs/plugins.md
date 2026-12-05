# Plugins on the TV

Every service of Navi is a plugin behind a capability of `src/Navi.Core/Core/Capabilities.cs` (Android's `:core`,
its docs/plugins.md is the reference). `PluginRegistry` is the only place that names concrete plugins; pages, the API
and the developer server reach them through the capability and the repositories in `src/Navi.Core/Content/`. A plugin
derives from its capability's `*Base` class (the TV's .NET Core 2.1 has no default interface members), keeps its
settings in `plugins.<id>.*` and its secrets as `<id>.<name>`, and has its checks in `tests/CoreCheck`.

Rules every plugin keeps (review 2026-11-28):

- **`Check()` throws on a failure** (`Http.Unauthorized`, `Http.StatusError`, an `IOException`): its text is only for
  a working connection („Dienste prüfen“ shows `Errors.Text` of the failure, never „erreichbar“ for a refused token or
  an HTTP 500). A valid state without everything (a Samsung TV paired without IP Control) is no failure.
- **Failures read in the UI language:** a login or socket failure goes through `Errors.Text(e)`, never the platform's
  English (`e.Message`).
- **Accounts across the two processes:** a plugin that keeps an access token in memory keeps with it the login it came
  from (`Net/Auth.AccessToken`) and renews when the stored login changed (the phone page runs in the service), forgets
  an old account's cached data when the account id changes, and deletes a refused refresh token only while the file
  still holds that one (`Secrets.Update` compare).
- **TLS:** HTTP validates with the system's trust store. A LAN device with its own certificate is pinned on first use
  only when the system does not trust its certificate (`Tls.SystemOrPinned`: Home Assistant's socket; the Samsung TV
  is pinned by design), so a renewed public certificate keeps working.
- **Home control:** `IHomeControl.SceneProblem(action, entity)` is the one check of a scene's action (config patches
  and `RunScene` both ask it; Home Assistant = Android's `HaServices.scene`: only a scene-like entity — `scene`,
  `script`, `automation`, `button`, `input_button`, `input_boolean`, `light`, `switch` — with "" for its natural service
  or a service of its own domain; `RunScene` refuses with `homeassistant.error.not_a_scene` before any call; the base
  class refuses nothing, so a home plugin with its own action words checks them itself). A weather entity's
  `EntityState.WeatherText` is its condition in the UI language (Start's Zuhause card shows it). Not-ready statuses
  give `PluginStatus.Short` (core's `plugin.short.*` words) for list rows. Android's `Tunnel` capability has no Tizen
  counterpart (no Tailscale on a Samsung TV).
- **Unofficial interfaces (owner 2026-11-28, Android's words):** PlayStation and Nintendo say wherever a person meets
  them — their description, the TV setup's hint and the first line of their phone page sections (`psn.unofficial`,
  `nintendo.unofficial`) — that they use the PlayStation App's and the Nintendo Store app's own sign-in, not a public
  interface, may stop working at any time, and that Navi is not affiliated with Sony or Nintendo.
- **Music:** `IMusicService.TvAppName`/`TvApp` (Tizen-only) name the TV's own app of a service (Spotify's), found once
  Start is loaded and saved on a worker; no code outside `PluginRegistry` names the plugin for it.
- **Speakers in a home (owner 2026-11-29, Musik's Audioausgabe and Gäste; Android 5999e5b):** `IHomeControl.Speakers()`
  lists the speakers a music service can play on, a `Speaker` of a home's group carries its `Members`; their state comes
  through `Watch` (`EntityState.Media`: playing, the track's words and picture, the position at `At`, `Grouped` = who
  plays together, the leader first; `EntityState.Level` = the volume). `PlayLink(speaker, link)` plays a music service's
  share link there (a group's members join its first one, which plays), `SpeakerControl` the transport (a group's goes to
  its leader), `Group(leader, members)` / `Ungroup(speaker)` change who plays together, `SetLevel` the volume. The base
  class has none (an empty list, actions do nothing). **Home Assistant:** the Sonos players (integration `sonos` in the
  entity registry's `pl`; hidden ones too, not those with an entity category), named as their device (the Sonos room:
  the name Spotify shows), in the home's room order; then the media player groups (`group`) whose members are all of
  them, named as the group. TVs, voice satellites and the HomePod are none. A share link plays with
  `media_player.play_media` (`media_content_type` music, `enqueue` replace: Sonos plays open.spotify.com links through its
  own Spotify account), grouping with `media_player.join`/`unjoin`, the picture is Home Assistant's
  `/api/media_player_proxy/…` made absolute with the home's address (`HaStates.Media`). The checks never reach a real
  speaker: `HaSpeakersChecks` are pure, the API's run against `DemoHome` (made-up links only it knows).
- **Für dich (owner 2026-11-29, Musik variant A; Android ccb5757):** `IMusicService.RecentContexts` (what was listened to
  as its albums, playlists and artists, each once, newest first), `TopArtists`, `LastPlayed` (the context, the track,
  when, where it stopped), `Resume(last, device)` (default: the track) and `ShareLink(uri)` (a link another player
  understands; cheap, no network; null = none). **Spotify** (Development Mode endpoints only):
  `GET /me/player/recently-played?limit=50` once, each container once — an album from the track itself, a playlist by
  `GET /playlists/{id}`, an artist by `GET /artists/{id}`, kept in a small cache (64), one that cannot be read is left
  out; `GET /me/top/artists?time_range=medium_term`; the last track from `recently-played?limit=1` with the paused
  position from `GET /me/player` when it holds that track; resume = `PUT /me/player/play` with the context, the track as
  offset and `position_ms` (an artist from its start); `spotify:<type>:<id>` (also `spotify:user:x:playlist:id`) →
  `https://open.spotify.com/<type>/<id>` for album, playlist, artist, track, episode, show. The Web API's offset paging is
  `Plugins/Spotify/SpotifyPaging.cs` (Android's SpotifyPaging.kt).

## Seerr (requests, H2)

Owner 2026-11-29 (Ansehen phase 4; Android's `plugins/seerr`, f542272, translated with its tests):
`src/Navi.Core/Plugins/Seerr` (`SeerrPlugin`, `SeerrParse`), github.com/seerr-team/seerr (the merged
Overseerr/Jellyseerr), API `/api/v1`, built against the **v3.5.2 source**. Optional: nothing of it shows unless it is
ready. The server approves requests by itself (its setting). Android routes the Seerr address through its Tailscale
tunnel; Tizen has none and reaches it directly. Tizen's pages come later (wave 3); the backend, the API and MCP are here.

- **Setup:** one field, `plugins.seerr.url` (`Field.Address`: protected, a new address drops the sessions). The flow
  (`Setup()`, offered once the address is set) signs the active profile in and falls back to the phone page.
- **Login per profile, zero-click** (I1's accounts; Quick Connect exists in Seerr since **v3.4.0**):
  1. `POST /api/v1/auth/jellyfin/quickconnect/initiate` → `{code, secret}` (Seerr asks its Jellyfin);
  2. Navi approves the code at Jellyfin with the **active profile's own login**: `ILibraryBroker.ApproveLibraryLogin`
     (`AppPluginHost`: the real library, never the demo's) → `IMediaLibrary.ApproveLogin` → Jellyfin's
     `POST /QuickConnect/Authorize?code=…&userId=…` (a code of 4–16 letters and digits, else nothing is asked);
  3. `POST /api/v1/auth/jellyfin/quickconnect/authenticate {secret}` → Seerr's session cookie `connect.sid` and the
     user (`id`, `jellyfinUserId`); `403` when Seerr does not know this one (the profile is not ready until the next start).
  Only the cookie is kept, per account: secret `seerr.sessions` = `{account: {c: cookie, u: Seerr user id}}` (both
  processes read it; the phone page's login in the service reaches the UI's plugin through the secrets file). Config
  `plugins.seerr.quickConnect` = true once it worked, so every profile is ready and signs in on first use. A `401`, or a
  `403` while `/auth/me` no longer knows the session, renews it the same way once (one renewal per account at a time,
  `Net.Renewal`); a `403` with a valid session is a missing permission.
- **Fallback** (Seerr before 3.4, Quick Connect off at Jellyfin, an account Seerr refused): the phone page's Jellyfin
  user and password, sent once to `POST /api/v1/auth/jellyfin {username, password}` (the password is never stored); the
  session belongs to the Jellyfin user who signed in (`jellyfinUserId`), else to the active profile. The phone page also
  has „Automatisch anmelden“ (`signIn`: the Quick Connect login again).
- **CSRF** (Seerr's optional `network.csrfProtection`): the `_csrf` and `XSRF-TOKEN` cookies are kept from any answer
  (`GET /settings/public` first), POSTs send `X-XSRF-TOKEN`.
- **Endpoints:** `GET /settings/public` (`movie4kEnabled`, `series4kEnabled`, `partialRequestsEnabled`, `cacheImages`;
  10 min), `GET /search?query=&page=1&language=` (a space as `%20`), `GET /discover/trending`, `/discover/movies` and
  `/discover/tv` (`sortBy=popularity.desc`, `genre`), `/discover/movies/upcoming`, `/discover/tv/upcoming`,
  `GET /discover/genreslider/movie|tv`, `GET /movie/{tmdb}`, `GET /tv/{tmdb}` (seasons; the library's per season in
  `mediaInfo.seasons`), `POST /request {mediaType, mediaId (tmdb), seasons: [n] | "all", is4k}` (`201`; `202` nothing
  left to request, `409` requested already, `403` quota or permission), `GET /request?take=20&skip=0&sort=added&filter=all&requestedBy=<me>`,
  `POST /issue {mediaId (Seerr's mediaInfo.id), issueType 1 video · 2 audio · 3 subtitles · 4 other, message,
  problemSeason, problemEpisode}`, `GET /issue?take=50&skip=0&sort=added&filter=all` (no `createdBy`: Seerr's OpenAPI
  validator answers 400 to it; filtered by `createdBy.id` here), `GET /auth/me`. `SeerrChecks` runs every call against
  the query parameters of seerr-api.yml v3.5.2.
- **States:** MediaStatus 1 unknown, 2 pending → `Requested`, 3 processing, 4 partially available, 5 available, 6
  blocklisted → `Blocked`, 7 deleted → `Unknown`; MediaRequestStatus 1 pending, 2 approved, 3 declined, 4 failed, 5
  completed. Download progress from `mediaInfo.downloadStatus` / `downloadStatus4k`: 1 − left / size over every item,
  minutes to the latest end; parsed defensively (missing sizes: none).
- **Pictures:** `<seerr>/imageproxy/tmdb/t/p/w342<posterPath>` when the server caches images, else
  `https://image.tmdb.org/t/p/w342…`; a path that leaves TMDB's tree is refused.
- **Trailer** (owner 2026-12-05, Android 67da25a; `IMediaRequests.Trailer(kind, tmdb)`, null in `MediaRequestsBase`,
  asked only by a title's own page through `RequestsRepo.Trailer`, cache key `rq.trailer:`): `/movie|tv/{tmdb}`'s
  `relatedVideos` (Seerr's `mapVideos`: `site`, `key`, `name`, `size`, `type`, `url` = `https://www.youtube.com/watch?v=<key>`;
  TMDB's language and `official` dropped) and `originalLanguage`. Seerr asks TMDB in the route's `language` only and, since
  v3.3, appends English trailers (not teasers) to an answer without a trailer of its own, so an answer's teasers are its
  language's and its trailers all its language's or all English. `SeerrParse.Trailer` takes the display language's (the
  details' own answer, kept per title and language, ≤ 200), proving its trailers by asking English only when it matters
  (a teaser of the language competes, or another language comes before English), then the original language
  (`?language=<originalLanguage>`), then English; a trailer before a teaser in each, YouTube only. Usually no further
  call, at most two. The pages hand the video id (`v=`) to the TV's YouTube app (`YouTubeApp`); no app or another site:
  no button. Demo: the even titles only the service knows have a YouTube address with a made-up id of YouTube's shape
  (Android: an example.com address, which Tizen would not show).
- **A request names only its media's TMDB number:** the titles are read once (`/movie|tv/{id}`) and kept in memory (≤ 500).
- **The library wins:** `RequestsRepo.LibraryView` corrects the service's details by the library (Seerr's scan lags):
  a library film is available, every season with episodes in the library is; `MissingSeasons` lists the rest. The
  library's `MediaItem.TmdbId` comes from Jellyfin's `ProviderIds.Tmdb` (asked with the details).
- `Check()` (Tizen's, read-only): `/settings/public`, and `/auth/me` with the active profile's session when it has one;
  never signs in.
- Checks: `tests/CoreCheck/SeerrChecks.cs` (a fake Seerr: Quick Connect per account, renewal, the phone login, requests
  with seasons, details, progress, issues, CSRF, the spec, the trailer's languages: SeerrPluginTest's four cases of
  67da25a, the fake answering per query), `RequestsRepoChecks.cs` (Jellyfin's approval and TMDB number,
  the library's view, the demo), ApiCheck's `RequestJsonChecks` and `RoutesChecks.Requests`. Demo: `Content/DemoRequests`.

## Writing a live TV plugin

Ansehen's Live-TV (the guide), the app's tile and the API's `tv/guide`,
`navi_tv_channel(s)` and `navi_tv_live` talk only to `ILiveTv` through `LiveTvRepo`, so another provider is another
class next to `Plugins/SwisscomTv` (Swisscom's Wingo TV and blue TV apps), registered in `PluginRegistry.Create`, and
chosen with `watch.liveTv` (its id; "" = the first one). It provides:

- **`Status()`** — ready when it can play (its app installed, signed in), cheap: ask the platform on a worker and keep
  the answer (`IPluginHost.AppState` for another app). Live-TV and its settings row appear only while it is ready.
- **`Channels()`** — the lineup in order: `TvChannel(id, number, name)`, the id the provider's own (its guide uses it).
- **`Logo(channel)`** — an https URL or null, cheap; `ImageCache` downloads and shrinks it.
- **`NowNext(ids)`** and **`Guide(ids, from, to)`** — broadcasts as `TvProgram(title, start, end, subtitle, id, image)`,
  times in epoch ms, sorted; empty when there is no guide. Keep fetched hours yourself (the guide asks every few
  minutes while it shows, more hours as the focus moves right); a failure answers with what is known. `id` is the
  provider's id of the broadcast, null when it has none; `image` a still of it (an http(s) URL, about full-HD wide;
  `ImageCache` fetches it at the stage's size), null when it has none: the live TV app's stages (Start's Apps card,
  the full-screen Start's Live-TV slide, both designs' Apps pages) show it instead of the design's landscape.
  Swisscom's guide (`Epg`) takes it from its `level=minimal` answer: `Content.Nodes.Items[]` with `Kind` Image and
  `Role` Stage (else Landscape), `<host>/content/images/<ContentPath>_W1920.jpg` (1920 × 1080 JPEG, public; only
  W1920 is served, Android's check of 2026-12-05).
- **`Play(channel)`** and **`Play(channel, program)`** — open the channel in the provider's player, at [program]
  (a later broadcast of the guide) when it can; throw with a message for the page when it cannot. Long calls are fine
  (they run on `Bg.Flows`); Navi steps aside afterwards. **`OpensLater`** — true when `Play` shows a later broadcast,
  else the guide announces it („„…“ beginnt um …“).
- **`ResumeLive()`** and **`AppPackage`** — the provider's TV app; its tile in Ansehen's apps resumes live TV.
- **`PhoneSteps()`/`PhoneInput()`** — the lineup and options on the phone page (optional).

Network requests go through `Net/Http`, or `Net/DirectHttp` for a host the Q60R's libcurl cannot speak to (one TLS
cipher). Texts are i18n keys (`<id>.…`, in `<lang>.tizen.json` unless Android has them). The checks use a fake
`IAppHost` (`tests/CoreCheck/Fakes.cs`: other apps' states, launches with their extras) and made-up guide answers
(`SwisscomTvChecks`).
