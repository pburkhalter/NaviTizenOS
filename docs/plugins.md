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

## Writing a live TV plugin

Ansehen's Live-TV (the guide), the app's tile and the API's `tv/guide`,
`navi_tv_channel(s)` and `navi_tv_live` talk only to `ILiveTv` through `LiveTvRepo`, so another provider is another
class next to `Plugins/SwisscomTv` (Swisscom's Wingo TV and blue TV apps), registered in `PluginRegistry.Create`, and
chosen with `watch.liveTv` (its id; "" = the first one). It provides:

- **`Status()`** — ready when it can play (its app installed, signed in), cheap: ask the platform on a worker and keep
  the answer (`IPluginHost.AppState` for another app). Live-TV and its settings row appear only while it is ready.
- **`Channels()`** — the lineup in order: `TvChannel(id, number, name)`, the id the provider's own (its guide uses it).
- **`Logo(channel)`** — an https URL or null, cheap; `ImageCache` downloads and shrinks it.
- **`NowNext(ids)`** and **`Guide(ids, from, to)`** — broadcasts as `TvProgram(title, start, end, subtitle, id)`,
  times in epoch ms, sorted; empty when there is no guide. Keep fetched hours yourself (the guide asks every few
  minutes while it shows, more hours as the focus moves right); a failure answers with what is known. `id` is the
  provider's id of the broadcast, null when it has none.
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
