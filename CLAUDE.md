# NaviTizenOS — agent notes

Navi (the Android TV client NaviAndroidTV, local `../NaviAndroidTV`, read its CLAUDE.md for the design, the fairy and the plugins) as
a real app for Samsung TVs. Started 2026-11-21 on the owner's "go". Since 2026-11-27 friends set it up on their own Samsung TVs with their own agents (owner:
„README und das Agent- oder Claude-File überarbeiten, damit die Session meines Freundes auf seinem Samsung das sehr
schnell einrichten kann“).

**Whose facts are these?** This file describes the code and binds every change to it; the owner's quotes and dates
are the history of why. The owner's own household — TVs, addresses, home network — is in the git-ignored
`CLAUDE.local.md` on the owner's Mac only; if you work for another household, it is not there and none of it is yours.
Keep every such fact out of tracked files.

## Setting up for a new household (agents start here)

You set Navi up on the Samsung TV of the person you work with, from their Mac. They decide about their TV, their
accounts and their network. `docs/setup.md` explains every step and service for humans; this is the order and the
rules. Run `scripts/doctor.sh` after each step: it names what is missing in plain words and changes nothing.

1. `scripts/setup.sh` (tools into the repo's `.tools/`, ≈ 0.7 GB, no questions). Missing Rosetta 2 or Apple's Command
   Line Tools (doctor says so): ask the person to run `softwareupdate --install-rosetta --agree-to-license` or
   `xcode-select --install` — system installs are theirs.
2. **Person:** developer mode on the TV with this Mac's address as Host PC IP (doctor prints it; `docs/setup.md` → 2),
   then a TV restart. Ask them for the TV's IP address.
3. `mkdir -p -m 700 ~/.config/navi-tizen && echo TV=<ip> > ~/.config/navi-tizen/tv.env`, then `scripts/doctor.sh`
   until only the certificate is left. Without `tv.env` and without an argument, `scripts/deploy.sh` asks which TV.
4. `scripts/cert.sh`: reads the TV's DUID, opens Samsung's login page. **Person:** logs in with their Samsung account
   in that browser on this Mac (the tool waits 15 minutes). Then ask them to back up `~/.config/navi-tizen` (every
   update needs the same author certificate). A second TV later: `scripts/cert.sh <ip>` (keeps the author).
5. Ask before installing („Navi jetzt auf den Fernseher spielen?“), then `scripts/deploy.sh`. Navi starts with the
   wizard.
6. **Person, at the TV and the phone:** the wizard (`docs/setup.md` → 6; Android 1f2ae65's, a rail of steps, all
   skippable but the media library): Willkommen (a language change restarts Navi at step 2), „Fernseher“ („Zulassen“
   twice on the TV), „Quellen“ (a new source waits until they switch the TV's input with its remote), „Mediathek“
   (Navi finds Jellyfin at home by UDP 7359, else „Andere Adresse“ on the phone; Quick Connect shows a code they
   confirm in Jellyfin), Spotify, „Zuhause“ (Home Assistant found by mDNS, the token on the phone), „Anfragen“,
   „Konsolen“, „Profile“, „Fertig“. Each step that needs typing shows its own QR code to its part of the phone page
   and goes on by itself once the phone finished it.
7. Help from the Mac with `tools/plugin_setup.py` (Navi's developer server; it answers only this Mac, and only with
   this Mac's developer token, which `scripts/deploy.sh` made in `~/.config/navi-tizen/dev_token` and built into the
   TV's Navi: a Navi installed from another Mac answers 401 — deploy again from this one): `status`,
   `show <service>` (the links and values the person needs), `set <service> url <address>` for addresses the person
   gives you (Jellyfin and Home Assistant have none by default; the wizard finds them when they answer at home, else set them
   before its „Mediathek“ and „Zuhause“ steps if you can), `check <service>` (read-only). Spotify: the developer app's redirect is exactly
   `http://127.0.0.1:8770/callback/spotify` (Spotify refuses a TV's private address), so the login ends on an
   unreachable page whose address carries the login — the person copies it (`set spotify callback --clipboard`, or
   the phone page). Secrets — Home
   Assistant's token, the NPSSO, Spotify's and Nintendo's login addresses — the person copies in their browser; then
   `set <service> <key> --clipboard` (or `--file`), or they paste them on the phone page themselves.
8. Done when `scripts/doctor.sh` says „nothing to do“ and `tools/plugin_setup.py status` shows every service they want
   as ready. `scripts/check.sh` is for code changes, not for a setup (it builds without `NaviAndroidTV` and skips
   the two steps that need it).

**Only the person can:** switch developer mode on and enter the Host PC IP; restart the TV; log in to Samsung (the
certificate), Jellyfin, Home Assistant, Spotify, PlayStation and Nintendo; choose „Zulassen“ on the TV (pairing, API
clients); switch the TV's input during „Eingang erkennen“; scan QR codes and accept the TV's own certificate on their
phone; approve installs outside the repo.

**Never:**
- print, echo, log or commit a token, password, NPSSO, login address, certificate password or a whole DUID; never read
  `signing.env`, `secrets.json` or a token file's content (names and `ls -l` are fine). Secrets travel only through a
  file or the clipboard into `tools/plugin_setup.py`, or the phone page — never on a command line, in a curl body or in
  the chat. Never ask the person to paste a secret into the chat.
- touch a device without the person's go for this session: `scripts/doctor.sh`, `cert.sh`, `deploy.sh` and
  `tools/plugin_setup.py` talk to their TV (info API, sdb, Navi's ports) — run them once they agreed to set it up, and
  ask again before each install. No other device at all, and no remote-key emulation for developer mode, pairing
  prompts or logins.
- use another household's facts (addresses, TVs, accounts) or contact its services.
- install anything outside `.tools/` and `~/.config/navi-tizen`; change the app's code to make a setup work (report
  what failed — doctor's output, `/diag` on port 8765 — to the owner instead, without personal data); push to or open
  pull requests on this project's repository (local commits only when the person asks).

## Parity with Android (owner rule, 2026-11-22)

Every user-visible change (texts, settings, features) exists in both apps unless it is clearly platform-specific
(Menu key, box power-on/debugging, Samsung App Booting …). **`docs/parity.md`** lists every feature as same / Tizen
missing / platform-specific / Tizen-only: update it with every change in either repo. Shared i18n keys have identical
wording in both apps (generated from Android's bundles, see Languages); a Tizen-specific meaning gets its own key
(`settings.language.hint_tv`, `homeassistant.status.token_missing`).

## Decisions and findings (2026-11-21)

- **App type:** third parties may build web apps (.wgt) and **C#/.NET apps (.tpk)**; native C/C++ is partner-only.
  Flutter for Tizen needs Tizen 6.0+ (not the Q60R). Chosen: **C#/.NET with NUI** (DALi scene graph on the GPU, fits
  the fairy's retained-sprite design), so PSN/Nintendo/Spotify logins can later run on the TV itself.
- **API level:** Tizen 5.0 = TizenFX **API 5** (`tizen50`), Tizen 7.0 = API 10; .NET 6+ targets only from Tizen 8.0.
  We compile against **API 5** (`TizenNetPackageVersion 5.0.0.14629`): one package for every 2019+ TV
  (Tizen 5.0 Q60R and Tizen 7.0 Frame tested). Never use newer APIs without a runtime check (e.g. `View.CornerRadius` does not exist in API 5: rounded shapes are 9-patch PNGs).
- **No launcher:** the Home key belongs to Smart Hub; only unofficial tricks (vconf `db/appfw/home_appid`,
  AeroTizen) can redirect it, model- and firmware-dependent. Not used yet.
- **Install:** developer mode (Apps → 12345, host PC IP = the Mac) and a **Samsung** certificate with the TVs' DUIDs.
  Both are steps for the person whose TV it is (security switch, Samsung account): the owner on the owner's TVs, the
  person you work for in another household. Do not enable developer mode by emulating remote keys.

## Toolchain (Mac, Apple Silicon, little disk space: the full 15 GB Tizen SDK does not fit)

- **Setup (owner, 2026-11-23: nothing into the home folder, "klar und einfach reproduzierbar"):** `scripts/setup.sh`
  puts every tool into git-ignored `.tools/`, pinned and SHA-256 checked: .NET SDK 8.0.428 (`dotnet-install.sh`),
  NuGet packages, dotnet's home, `sdb` 2.2.91 (Tizen's official `sdb_2.2.91_macos-64.zip`, x86_64 → Rosetta; 4.2.36 is
  x86_64 too) and Roboto for `tools/shot.py`. `scripts/env.sh` sets the environment (sourced by `deploy.sh`; by hand
  `. scripts/env.sh`); its `dotnet()` wrapper gives dotnet `.tools/home` as HOME because NuGet writes its user config to
  `~/.nuget` otherwise. README "Develop on a Mac" is the reference — keep it and the scripts in sync; README „Install
  on your Samsung TV“, docs/setup.md and the new-household section above too (2026-11-27: README = the human
  quickstart, docs/setup.md = the details, CLAUDE.md = the agent's order and rules).
- Build: `Tizen.NET.Sdk/1.2.1` from NuGet, `dotnet build -c Release` in `src/Navi` → `bin/Release/tizen50/
  ch.pburkhalter.navi-<version>.tpk` (signed with the SDK's test certificate unless `AuthorPath`/`DistributorPath` +
  `AuthorPass`/`DistributorPass` are given; `deploy.sh` passes the Samsung certificate from `~/.config/navi-tizen`).
  Every build (the tpk, the preview) carries its commit's time (`src/Navi/BuildTime.targets`: `git log -1 %ct` into
  AssemblyMetadata `NaviBuildTime`, `NaviVersion.BuiltMs`; reproducible, none without git): Einstellungen → System's
  „Navi 0.2.0 · Build vom …“ (Android d24b38f's BUILD_TIME).
- `sdb`: TV port 26101; start an app with `sdb shell 0 execute <appid>`.
- **Preview on the Mac (2026-11-26; no Tizen TV emulator for Apple Silicon, the TVs are off limits for tests):**
  `scripts/preview.sh start [--fresh] | key <name>… | shot <out.png> | launch | away | status | log | stop | fakebox` runs
  `src/Navi` unchanged for .NET 8 (`tools/preview/Preview.csproj`, C# 8, `PREVIEW` defined) on 127.0.0.1:8765, so
  `tools/shot.py` and `/key` work as against a TV; README "Preview on the Mac". `tools/preview/Nui` stands in for TizenFX
  API 5: only API 5 members, checked on every build by `tools/preview/SurfaceCheck` (each public member against the
  reference assemblies in `.tools/nuget`; it also dumps real signatures: `dump <ref-dir> <type>`, and lists what an
  app assembly uses: `uses <dll>`). DALi semantics it models: getters return event-side values (an animation's target
  from Play on, so `/scene` shows end states as on the TV), rendered values per 60 Hz update frame from the base value
  (DALi's alpha functions; Stop bakes per EndAction and signals Finished after the next frame, Clear does not; two
  animators on one property: the later wins each frame), Ecore timer schedule (SetInterval restarts), a C# Timer or
  Animation that nothing references is collected and stops (as on the TV), one UI thread with
  TizenSynchronizationContext, an exception leaving a callback ends the process, size negotiation (a dimension never
  sized takes the natural size: labels from text, images from the file header), View defaults (PivotPoint Center,
  PositionUsesPivotPoint false), BaseHandle equality (disposed == null), DALi property indexes (fairy: x=13 … a=55
  rot=20). Text: Roboto (`.tools/Roboto.ttf`) read directly (hmtx, HVAR for bold, GPOS kerning with variations; within
  0.02 px of Chrome's layout), line height round(asc) + round(−desc) like FreeType for a font with head flag 8 (Roboto; docs/research/design-on-nui.md). Not modelled: pixels (shot.py
  redraws), the TV's line heights (the Q60R, 2026-11-27: ≈ 1.25 × px — 24 → 30, 28 → 34, 30 → 36, 34 → 42, 42 → 50,
  64 → 76 — where the stand-in's Roboto hhea gives ≈ 1.17 ×; `Fonts.LineHeight` measures each size from DALi once, the
  stand-in answers the formula, so the preview's text heights and baselines are not the TV's), sound, video, JPEG
  encoding (the decoders decode through macOS ImageIO, wave 4a: Fokus's colour field bakes there too), the background
  service (no API 8770; its relaunch after a design switch is preview.sh's loop on exit code 75), TV interfaces; `Environment.OSVersion` shows the Mac's. Fakes: a neutral app
  list (`PreviewApp.*`, no icons), launching another app pauses Navi, Window.Lower pauses after 100 ms, MessagePort
  never receives. The only seam: `LocalServer` binds loopback under `PREVIEW` (the TV build's IL is unchanged). App
  folder `build/preview/apps/ch.pburkhalter.navi` (git-ignored; `res` links to `src/Navi/res` so shot.py maps its
  pictures as for a TV). The process runs under `sandbox-exec` with network to loopback only (no service is
  reachable from it).
- Samsung certificates: `tools/samsung_cert.py` (Python stdlib + openssl, Samsung's certificate service as in the
  official extension): the owner logs in once in the browser on this Mac, the tool writes `author.p12`,
  `distributor.p12` and `signing.env` (mode 600) to `~/.config/navi-tizen` for every DUID given; `--distributor-only`
  adds a TV. The real run also works with macOS's own python3 3.9 and LibreSSL (the SANs are read from `x509 -text`;
  LibreSSL has no `-ext`; checked offline 2026-11-27); `--selftest`'s fake CA needs OpenSSL 3. `scripts/cert.sh` wraps
  it for a household: the TV's DUID over sdb into `duids.txt`, every DUID the current `distributor.crt` holds kept,
  `--distributor-only` when an author exists, a new distributor certificate when the old one expired.
- **The TV and the checks (2026-11-27):** `~/.config/navi-tizen/tv.env` (`TV=<ip>`) names a household's TV for every
  script (`navi_tv` in `scripts/env.sh`: argument, `$NAVI_TV`, `tv.env`); `scripts/deploy.sh` asks which TV when
  none is given (no built-in default). `scripts/doctor.sh` checks the
  tools, the certificate files (mode, passwords present, expiry), the TV's info API (`:8001/api/v2/`: model year,
  `developerMode`, `developerIP` against this Mac's addresses), sdb, the DUID in the certificate, and Navi's 8765/8770.
  `tools/plugin_setup.py` sets a service's phone-page fields through LocalServer's `/plugin/<id>` (`input`, as
  `PluginRegistry.ApplyInput`), secret values only from a file or the clipboard (checked against the preview with fake
  values only).
- Assets: `tools/assets/gen.py` bakes the images from one spec per area (`tools/assets/specs/{fairy,icons,glass,design}.py`,
  `--only <area>`): the Android FairySprites drawing ported to an HTML canvas, every Android vector drawable
  `ic_<name>.xml` as `icon_<name>.png`, the subpages' blurred glass copy, the design's rims, seams, fills and icons
  (`design_*`), the app icon; headless Chrome renders one atlas per area and `png.py` cuts it (Python stdlib, no ffmpeg). It draws an image only when its inputs changed
  (`tools/assets/rendered/<area>.json`): Chrome's pixels move by a level or two with its version and atlas position
  (measured 2026-11-26: Chrome 158 vs. the committed images, ≤ 4 of 255). Today's `icon_play`, `icon_music`,
  `icon_games`, `icon_language` are kept as they are (pre-spec names; `icon_play` is Android's outline triangle drawn
  filled, `icon_play_large` is the outline). `tools/design_sync.py` copies Android's design (`res/design`: `design.json`
  and its art; the page backgrounds baked with sips), console pictures (`res/sources`: `<id>_card.jpg` 640 × 344 for
  cards, tiles and colour fields, `GamesRepo.ArtUrl`; `<id>_wall.jpg` 1920 × 1080 where a console fills the screen, the
  full-screen Start's Spielen slide, `GamesRepo.WallUrl`, Android 6dd827b; `<id>_shot.png`) and weather pictures
  (`res/weather`) and `--check`s them (in `scripts/check.sh`).

## Architecture (the port of 2026-11-26/27: the Android app's structure in C#, docs/port-plan.md)

- **Standalone (owner 2026-11-27: „Die Tizen-App ist komplett eigenständig. Keine Verbindung mit der Android-Box.“;
  2026-11-21: "Tizen und Android sollen unabhängig vollwertig sein"):** every service is this TV's own plugin; the
  Navi box plugin, its hub capabilities, `services.<capability>`, `box.source`, `/provision` and the box's picture proxy
  are gone (hubfix). `src/Navi.Core` (netstandard2.0, no Tizen, no extra dependencies; runs on the TV's .NET Core 2.1
  and on the Mac) mirrors the Android `:core`. **Contracts (P02, 2026-11-26; frozen, changes through the orchestrator):**
  `Core/Plugin.cs` (`IPlugin`/`PluginBase`: id, name, status, fields with `Address`, `ProtectedKeys`, licences, tools,
  phone steps as `PhoneStep.Text/Link/Copy/Input/Done/Action`, phone input, TV setup flow with `Ask`/`Choose`, read-only
  `Check()`; `IPluginHost`, `IHttpCallback`), `Core/Capabilities.cs` (+ `.Home`, `.Music`; Android's `IMediaLibrary`, `IHomeControl`,
  `ISourceControl`, `ITvRemote`, `ILiveTv`, `IMusicService`, `IGameService` with their models and the
  defaults in `*Base` classes — no default interface members on .NET Core 2.1; Android's `Tunnel` has no Tizen
  counterpart (no Tailscale here); added on review 2026-11-28: `IHomeControl.SceneProblem` (the one check of a
  scene's action, both apps) and Tizen-only `IMusicService.TvAppName`/`TvApp` (the TV's own app of a service); added
  2026-12-05 with Android 46dd7b4: `IMediaLibrary.AddsAccounts`/`BeginAccountLogin()` (defaults false/null in
  `MediaLibraryBase`) and `Core/Media.cs`'s `AccountLogin` (`Code`, `Hint`, `Poll()`; `Expired`, `Unavailable`: an abstract
  class where Android has an interface, for its nested exceptions); with Android 67da25a: `IMediaRequests.Trailer` (a
  title's trailer address, null in `MediaRequestsBase`); with Android fe5a30f: `TvProgram.Image` (a broadcast's still, an
  http(s) URL or null; Swisscom's guide fills it, the demo's live TV not), `Core/Media.cs`, `Core/Library.cs`, `Core/Bg.cs` (`Bg.Post` = the UI thread in the
  app, a dispatcher thread elsewhere; `OnMain` ≤ 3 s). Android's blocking calls are Tasks; the "none" convention holds
  (optional texts null, never ""). `Net/` (Android's net helpers): `Http` (`Request`: per-read timeout + deadline,
  `maxBytes`, headers, `followRedirects`; Tizen's pin/TOFU), `WebSocket` (own RFC 6455 framing: a wait that times out
  before a message keeps the connection, a broken frame closes it), `Tls`, `Auth` (`AuthExpired`, `LoginState`,
  `SocketTimeoutException`), `Errors` (a failure in the UI language: `net.*`; `RequireOk` throws `Http.StatusError`/`Http.Unauthorized`), `OAuth` (PKCE); `Json`'s `J` has Android's opt helpers (`StrOrNull`, `IntOrNull`, `Strings`,
  `Objects` …). `AppPluginHost` is the plugins' host (config section, secrets, launch-and-return).
  `Config/` (`data/config.json`: `sources[]`, `home.weather/scenes/favorites`, `plugins.<id>.*`, defaults like Android without
  "box"; a file from the box's time loses its keys at load, `Config.Standalone`: `box.source` becomes a live source
  „TV-Box“), `Secrets` (`data/secrets.json`, write-only: no endpoint returns one, `PluginRegistry.Scrub` removes them
  from messages), `TvRouting` (a source's `sources[].source` = `"<plugin>:<input>"`; "box"/"live" = the first live
  source). `PluginRegistry` is the only place that lists concrete plugins: **HomeAssistant**, **Spotify** (PKCE; redirect `SpotifyPlugin.RedirectFor`: loopback
  `http://127.0.0.1:8770/callback/spotify` unless `api.url` is https under a name; the person pastes the address the browser ended on), **PlayStation** (keeps the NPSSO, renews the 10-day refresh
  token with it), **Nintendo** (session token ≈ 2 years), **SamsungTv** (IP Control on the TV's own LAN address from
  `127.0.0.1:8001/api/v2/` → `device.ip`, calls serialised, one write per request; keys over wss :8002), **Jellyfin**
  (the full library, playback info and reports, Quick Connect), **SwisscomTv** (live TV in the Wingo TV or blue TV app on the TV:
  below). The plugins are Android's, translated with their tests
  (CoreCheck). Above them, as on Android: `Content/` (the repositories `MediaRepo`, `MusicRepo`, `GamesRepo`, `HomeRepo`,
  `LiveTvRepo`, `SearchRepo` on one `AsyncCache`, `AreaStatus`; the demo stand-ins `Demo*` for `ui.demo`), `Summary/`
  (Start's live cards), `Settings/` (the settings model; System's versions from `ISettingsHost.Platform()`, the UI's `Host/SystemInfo` and Navi.Core's `Util/KernelVersion`, Android d24b38f), `Nav/` (destinations, routes, the navigator, `FocusFinder`,
  the pages' `ViewStack`), `Theme/` (the design's tokens, `PageMetrics` with Roboto's metrics), `Player/` (session, resolution,
  reports, subtitles, marks, prefs, `DeviceCaps`), `Api/` (REST, MCP, phone page, pairing). Pages and the API read data
  only through the repositories.
- **Who serves what (Android's registry):** each capability's plugin (`watch.library`, `watch.liveTv` and `tv.plugin`
  pick among several, "none" = no TV plugin); a plugin that is not set up says so in its status, and the pages show
  Android's status views. `ui.demo` puts `PluginRegistry.Demo`'s stand-ins (P06) where an area's plugin is not ready.
- **No page waits for good (2026-11-27, every area hangs on its direct plugin):** one request (connect and the
  answer's beginning) ends within its `timeoutMs` (`Http`: once, not Android's connect + read), a page's whole call
  within `AsyncCache.LimitMs` (20 s; callers then get the failure, a late answer is still cached); parallel calls share
  one token renewal (`Net.Renewal`: Spotify, PlayStation, Nintendo); the status views say why (`*Repo.LastError`,
  `Errors.Text`), a refused login turns into the setup view. `tests/CoreCheck/StatusChecks.cs` holds every direct
  plugin, the repositories and Start's cards to it against local servers (`NetFakes`: silent, closed, 401, wrong pin).
  Pages call `PluginRegistry.Home()/MusicServices()/Games()/Router()` every time, so a change works without a restart
  (rows rebuild only when their content changes). After every successful source switch the page calls
  `PageHost.StepAside` (lower the window, exit after 800 ms if not paused).
- **Live TV in Swisscom's TV app (owner 2026-11-28: „baue im Tizen den EPG ein wie in Android, und öffne das auf diese
  Weise“, then „baue einfach EPG“; the EPG stays a plugin others can replace):** plugin `swisscomtv` (Android's id,
  `Plugins/SwisscomTv`, `watch.liveTv` picks it) with config `brand` = `wingo` (app `SKCwdZ5Hwg.wingotv`, guide host
  `services.sg101.wingo.winp01.sctv.ch`) | `blue` (`SKCwdZ5Hxp.swisscombluetv`, `services.sg101.prd.sctv.ch`); unset,
  the installed one, Wingo first (asked on a worker, `IPluginHost.AppState`). Lineup `plugins.swisscomtv.channels`
  (Android's preset of 20, phone page add/remove/brand), guide and logos from the brand's public backend (`Epg`,
  Android's, keeping each broadcast's id; ≤ every 5 min, only while Live-TV shows or is built ahead; `epg` false hides
  it). Both hosts accept one cipher the Q60R's libcurl fails (ECDHE-ECDSA-AES256-GCM-SHA384): every request goes through
  `Net/DirectHttp` (socket + SslStream, gzip, chunked; ImageCache's fallback uses it too). Ansehen's Live-TV is the
  guide (`GuideView`/`GuideController` in `LiveSection`), talking only to
  `ILiveTv` (docs/plugins.md → Writing a live TV plugin), the live sources leading as rows of their own. OK on a channel:
  the app not running → Smart Hub's deep link (AppControl operation `http://samsung.com/appcontrol/operation/eden_resume`,
  extra `PAYLOAD` = `{"values":"/tv/detail/<broadcast id>"}`: the running broadcast's page, the person presses play;
  tested on the Q60R 2026-11-28); the app running (in front, behind, or started ahead by the TV) ignores every payload,
  so it is just launched and comes up as it was. Never end the app, no hint (owner: „das ist Gebastel“, „brauchen wir
  auch nicht“). `/tv/start/channel/<id>`, the web's `/player/livetv/<id>` and the box's `companionPath` do nothing. The
  hand-over is one method (`SwisscomTvPlugin.Hand`) for a better carrier later (Samsung's MSF channel message, as the
  phone app uses: being researched).
- **Live TV = a source (owner 2026-11-27: „wie bei einer Konsole auf den richtigen HDMI-Port umschalten, und mit CEC
  wird dann das Live-TV eingeschaltet“):** `sources[]` category `live` (Android's `ExternalSource.LIVE`,
  `source.category.live`; Einstellungen → Quellen, the wizard's presets, the phone page). Ansehen's Live-TV exists
  while one is enabled or the Swisscom TV plugin is ready (`Nav`, `GamesRepo.LiveSources`): without the plugin it shows its
  device card; with it, its row leads the guide („TV-Box · Live-TV über HDMI 4“). OK switches the TV to its input like a console (`GamesRepo.Start`: its wake
  device, then the input), Samsung's Anynet+/HDMI-CEC wakes the box. `navi_tv_live` without the plugin switches to it.
- **Start's live cards and weather pictures (owner 2026-11-28: „baue die home cards (live cards) so um, dass sie alle ein
  sauberes layout haben“, „per default die wetter cards …, aber so machen, dass man eigene hinterlegen kann“; Android's
  spec, both apps):** `LiveCard` is the design's card system (variant A, `card_varianten.py`,
  `card_interaktiv.py`, `wetterkarten.py`): every card the header, a picture stage, two lines and an action row
  („Weiter ansehen ›“ plays on from where it stopped, ⏮ ⏯ ⏭, „Konsole öffnen ›“, Zuhause's first two favourites as
  mini tiles under the weather of `home.weather`, without favourites „Favoriten wählen ›“ to Zuhause's favourites
  page; an old `home.tiles` became `home.weather` and the favourites once), 550 px from y 318,
  tokens `live_*` and `start_art` from Android's design.json. Zuhause's stage is a weather picture: the core's
  `WeatherCondition` on `EntityState.Weather` (the home plugin maps its states), day or night by `Sun.IsNight` or the
  service's night, `Data/WeatherArt`: 16 defaults in `res/weather` (Android's assets), own ones in the data folder's
  `weather/` (`<id>.<stamp>.jpg`: DALi keeps a picture by its path) through `PUT /api/v1/weather/<id>` or the phone
  page's „Wetterbilder“ (its CSP allows `img-src blob:` for the canvas); Einstellungen → Zuhause → „Wetterbilder“ and
  „Standardbilder verwenden“. Nothing polls the folder (review 2026-11-28): the service tells the UI after a save or a
  removal (MessagePort command `weather`, never raising Navi), and the UI reads the folder once on a worker when Start
  shows (uploads while it did not run). Uploads take Android's rule (owner 2026-11-28): JPEG or PNG up to 10 MB and
  8000 px a side (larger by its header → 400 „Not a JPEG or PNG picture (at most 10 MB).“); Android scales a large one
  at save, Tizen keeps the file and DALi decodes it at the card's size (`RoundImage`'s desired size, `/scene` shows it
  as `"decode"`), the same for the person (the phone page scales to 960×540 anyway).
- **Pictures:** `ImageCache` downloads them and shrinks JPEGs that are ≥ 2× the display size with Tizen's
  `JpegDecoder.Downscale` (1/2, 1/4, 1/8) + `JpegEncoder`. Rounded pictures (`RoundImage`: every card, cover, poster,
  stage) get their corners baked in on two own threads (`Ui/RoundPictures`, perf round 2026-12-05 after the owner's „es
  lagt zum Teil deutlich wenn content cover geladen werden“): decoded small, cropped to exactly the view's size at its
  side (alignX), box-then-linear, the corners transparent, a PNG in the cache folder's `round/` (Navi.Core's
  `Theming/RoundedPicture`, CoreCheck); DALi decodes only that, no alpha mask, no PixelArea window, a texture of the
  view's size. A picture that cannot be baked (a PNG over 4 Mpx) falls back to DALi's mask; config `debug.pictureMask`
  true keeps the mask (after a restart: the device check's A/B). Every picture a worker hands to a view goes through
  `Ui/Pictures.HandOut` (ImageCache's answers, the bakes, shapes baked late): at most 3 and 4 ms of the UI thread per
  20 ms window, one at least. A view that leaves the stack, becomes the spare or waits behind another app drops its
  pictures (`StackPage.DropPictures`, each cell marked `FocusItem.PicturesDropped`); when it shows again
  (`RestorePictures`, also a spare handed out whose bind keeps what it showed: Fokus's Filme after Anfragen stayed on its
  placeholders, 2026-12-05) its own pictures load again (`ReloadPictures`) and its rows and grids bind again only the
  cells still without theirs (`IRecycling.RestorePictures`). `tools/revisit_check.py` (preview, both designs) fails on a
  placeholder left after a revisit.
- **Developer setup (LocalServer :8765; the owner's way is the phone page):** only in a build that carries a
  developer token (security review 2026-11-28: it was an open door in every build): `scripts/deploy.sh` makes the token
  once per Mac (`~/.config/navi-tizen/dev_token`, 64 hex characters, mode 600, never printed) and builds its SHA-256
  into the TV's Navi (`-p:NaviDevTokenHash`, an `AssemblyMetadata`); the preview has its own
  (`build/preview/dev_token`, `scripts/preview.sh`). A build without one (`scripts/check.sh`'s tpk, a friend's release)
  has no developer server. Every request carries the header `X-Navi-Dev-Token` (else 401, `Navi.Core`'s `DevAccess`),
  comes from the developer host or loopback with an IP as Host, and has no `Origin` (else 403); the repo's tools read
  the file (`tools/devtoken.py`, `navi_dev_curl` in `scripts/env.sh`: curl reads the header from a file descriptor,
  never the command line). `/scene` shows the phone page's PIN, the setup and pairing codes, the link with the PIN and
  the QR code as dots, `/file` never serves the QR code. Routes:
  `GET /plugins` (status, non-secret settings, which secrets are set), `GET /plugin/<id>` (+ phone steps), `POST /plugin/<id>`
  `{"config":{…},"secrets":{…},"input":{"key","value"}}` (a new `url`/`host` drops the old tokens),
  `POST /plugin/<id>/check` (read-only), `POST /image-test`, `GET /config` and `POST /config` (deep-merge patch of this
  TV's own settings: `sources`, `home`, `sound`, `watch`, `ui`; not `plugins`; pages follow it live since P10). For the
  preview and the reference shots, what the background service would hand the UI: `POST /navigate` (the API's body),
  `/command` (a service command), `/say`, `/pair-test`, `/music-test`, `/play-test`, `/pointer` (LocalServer's summary
  lists them). Other apps' deep links (`Debug/AppProbe`): `GET /appinfo?id=<appId>[&op=…]`
  (read-only: application and package info, every metadata key, privileges, and per operation — Smart Hub's
  `http://samsung.com/appcontrol/operation/eden_resume`, view, default, plus `op` — whether
  `AppControl.GetMatchedApplicationIds` lists it) and `POST /appcontrol` `{"appId","operation","uri","mime","extra":{…}}`
  (one launch request; an object extra goes as its JSON text, e.g. `"PAYLOAD":{"values":"…"}`; the developer host
  only, never loopback; it starts another app, so only with the owner's OK).
- **Inputs per TV (owner, 2026-11-22):** each TV's `config.json` names what hangs on its inputs; the defaults name
  none. A fresh install (data deleted) needs its inputs again: the wizard, or `POST /config` `{"sources":[…]}` (each
  household's own list). Without a token the Home Assistant check only reads the public
  `/manifest.json` (an unauthenticated `/api/` counts as a failed login there).
- **Checks on the Mac:** `scripts/check.sh` runs what every change must pass (`docs/port-plan.md` 0.4: i18n and design
  sync checks, the shaders, the Release tpk, the preview's build against API 5, CoreCheck, ApiCheck; one line each,
  stops at the first failure; 2026-11-28 after the review's fix round: CoreCheck 4411, ApiCheck 1738 checks; 2026-12-05: 5603 and 2243, after the 9f943a1 port 5854 and 2243, with the stack's replace check 5864, after the fe5a30f port 5870 and 2243). Both check programs share
  `tests/Check.cs` (helpers, a runner that finds every `static class *Checks` with `Run()`/`RunAsync()`, ordered by an
  optional `const int Order`, then by name; one file per area, `Program.cs` only calls it).
  `cd tests/CoreCheck && dotnet run -c Release [-- live]` (parsing of sample answers, config,
  secrets, registry choice, routing, setup inputs; `live` adds Jellyfin's public info and IP Control's TLS + JSON-RPC
  without a token). `cd tests/ApiCheck && dotnet run -c Release` (≈ 2 min, 127.0.0.1 only): the API's real classes
  over TLS with the service's own certificate factory against a fake TV (pairing decided, PIN opened and a client
  revoked from a second process, auth, limits, REST, MCP, the phone page), config/secrets written by three processes at
  once (nothing lost), the QR encoder decoded by macOS Core Image (`qrdecode.swift`), the i18n keys in both languages;
  `dotnet run -c Release serve [port] [data folder]` keeps a server with a fake TV for a browser; with the Mac preview's
  data folder (`build/preview/apps/ch.pburkhalter.navi/data`) it plays the TV's service beside the preview: uploads land
  where the preview reads them, the phone page and REST work against it (a local test token in `api-check.token` there).
  Fake tokens only ever go to closed local ports. The checks' servers listen on ports the system picks (`ApiServer(0, …)`, then `Port`), so several
  worktrees run `check.sh` at once.
- **Pages (the port, P10–P29; one design since 2026-11-28, owner: „das alte design kommt weg, löschen“):** Android's
  pages, translated file by file (the mapping is docs/port-plan.md 1.3; every feature's state in docs/parity.md):
  `Ui/Pages/` (Klar's look: its components; Start, Ansehen with its overviews and details, Musik with the full-screen
  player, Spielen in the scene, Zuhause with favourites, scenes, rooms and controls, Einstellungen, Suche, Profil, each a
  `StackScreen` of views made by `ClearKit`) and `Ui/Subpages/` (wizard, phone page, plugin setup, pairing prompt: glass
  on the dark gradient). **Component structure (2026-12-04, Android's of the same day):** `Ui/Kit` (namespace
  `Navi.Kit`: pieces any design may use, drawn only from Theme tokens), `Ui/Stack` (`Navi.Stack`: the page stack for
  every design: `StackScreen`, `StackPage` + `IStackHost`, the base `Sheet`), `Ui/Start` (`Navi.Start`: `StartStyles`,
  the layout `ui.startStyle` asks for — the kit supplies the card looks, the full-screen `SpotlightStart` is shared;
  a style change swaps Start through `Navigator.ReplaceStart`; its slides Filme, Serien, Live-TV, Musik, Spielen, Apps and
  Zuhause last, owner 2026-12-05, Android e212c68: the weather picture or the living room, „Zuhause“ over the
  temperature, one „Zuhause öffnen“, `HomeSummary(fullscreen: true)`), `Ui/Pages` (`Navi.Pages`: Klar). The skin seam is
  `Theme/DesignKit` (Android's DesignKit: Start, a page per key, backgrounds, the header, the fairy's home, the stack's
  sheet, `OpenItem/OpenAll/OpenEpisodes`, `PageBack`, `SectionHasFocus/SectionPart`, `PageInset`; Android's defaults as
  virtual members; Tizen adds `ResolveBackground`/`BackgroundRestMs` and `FocusTarget`) and `Theme/Kits` (the one
  place naming a kit: `clear` → `ClearKit`, `focus` → `FocusKit` over a `ClearKit` it is handed). `Screen` has
  Android's neutral `StartFocused`, `Crumbs()` (`StackScreen`: each view's `StackPage.Crumb`, `PopToIndex`),
  `Sections()`. **Stricter than Android:** shared code (App, Host, Kit, Stack, Start, the player) never names a
  design's classes — the namespaces enforce it (only `Kits` has `using Navi.Pages`/`using Navi.Focus`); a design reaches
  the shared code (`IBackItem`, `Sheet`, `ClearStack.Back/TabGroup` as `this.Back()`), not the reverse. **Fokus (wave
  4a, docs/designs.md):** `Ui/Focus` (`Navi.Focus`): `FocusKit` (Klar's pages in Fokus's tokens until `FocusPages`
  names its own, 4b–4d), `FocusHeader` (the path, sections, tools, time over date; made once, bound on show),
  `FocusField` (an item's colour field on two below-normal threads, Navi.Core's `ColourField`); `Ui/Kit/PillButtons`
  (FButton, FRound); Klar's controls fill `focus_solid` with `focus_ink` (`FocusItem.SolidFocus`), `GlassCard.Flat`.
  **Wave 4b:** Fokus's Zuhause (`FocusZuhause*`), Einstellungen (`FocusSettings`, `FocusSplitPage`, `FRow`; its list
  from y 150 itself, the rows' slots carry their rims, and no section heading alone at its bottom: `ScrollList.KeepWithNext`,
  Android 552a20b/10b3712), Suche,
  Profil (Klar's picker without its accounts row), the subpages (`FocusSubpages`, `PairDecision` shared), the player's
  `look.player = minimal` (only `PlayerViews.Style` reads `Theme.MinimalPlayer`) and the centred HDMI view
  (`Theme.CentredHdmi`); the header's views tool (`Screen.Views`/`StackPage.Looks`). Fokus may reuse a Klar page
  unchanged by its full name (`Navi.Pages.ProfilePickerPage`), never shared code. **Wave 4d:** Fokus's Ansehen
  (`FocusWatch*`: rows, Filme/Serien by genre or in a „Darstellung“ look — or with the genres as a row of tabs under
  the header, `FocusTabStrip`, Android 5745d5d/560a65b —, the A–Z bar on or off in the panel, `LibraryView.Letters`/`Fit`,
  Android bd6c6ca —, details with „…“, Folgen Bilder/Raster/Liste,
  Live-TV, Anfragen, the request title; `FocusMenu` the lists made with their page) and Omni (`FocusOmni`);
  `tools/measure.py --first` takes Fokus's paths (`FIRST_FOCUS`) when `ui.design` is focus. Fokus's header keeps the
  page's sections whole unless the path has the focus (Android a327713; Up from a page with sections lands on the
  current one, `FocusKit.FocusTarget`).
  A design switch restarts Navi through the background service (`UiProtocol.Relaunch`). Files stay below ≈ 800 lines (a class in parts:
  `App` + `App.Keys` + `App.Life`, `PlayerScreen` + `.Keys` + `.Overlay`, `GuideView` + `.Slots`). One navigation model (`Navi.Core.Navigation`: `Nav`, `Routes`, `Navigator`), one settings
  model (`SettingsModel`), the fairy
  (`Fairy/`), the player (`Player/`: `PlayerScreen` on `TizenEngine` = Tizen.Multimedia.Player with
  `Display(Window.Instance)` on the video plane; the window keeps only a transparent background colour — never
  `SetTransparency(true)`, which makes the TV pause Navi (measured 2026-11-27); the app's layers rest while it plays;
  docs/research/player-tizen.md) and the Leistungsanzeige (`Debug/`). Tizen's own on top: per-TV inputs and Live-TV as
  a source (above). The Jellyfin Tizen app (store id `rTn6ClEurC.Jellyfin`) reads no launch
  parameter, so Navi's player is the only one. `POST /play-test {"url"}` plays a public test stream (developer).
- **Anfragen (Ansehen phase 4, H2, wave 3; Android 33dcfc8…96f3733, 1f2ae65, 67da25a):** Ansehen's section `requests` (only while
  `RequestsRepo.Ready`) with Entdecken and Meine Anfragen (`Ui/Pages/Requests.cs`: `RequestsSection`, its list down to
  the overscan band, 6 whole rows at 1080p and the next one fading in, `Basics.RowsHeight`, Android eaa8f4c/c1b9661; built ahead with the
  library in `LibraryPage.GrowAhead`), a title's page at Seerr and the request/problem sheets (`RequestSheets.cs`;
  `RequestText.cs` the words for every design), row 2's request actions on the details, Suche's „Nicht in der
  Bibliothek“. The sheets are `Ui/Stack/FormSheet`s: one per stack and type (`IStackHost.Form<T>`), built ahead
  (`StackScreen.LikelyForm`, `Likely(…, when:)` builds only while a condition holds); `KeepOnHide` keeps the problem sheet
  open behind the note's phone page (`phone:note`, `POST /setup/note` → UI request `dictation` → `PhoneDictation`).
  A design's own title page: `DesignKit.OpenRequestTitle`. A title's page has „Trailer“ when Seerr knows one (owner
  2026-12-05: the display language's, else the original's, else English; `RequestsRepo.Trailer`, the TV's YouTube app).
- **Musik (owner 2026-11-29, variant A + C + D; Android a8030a7…96f3733):** Für dich is Musik's first view
  (`Ui/Pages/MusicForYou.cs`: the hero follows `ActiveOutputs.Pick` — the service, a playing speaker of the home, what is
  paused, what played last —, ⛶ „Player“, the output chip and the volume at the end of ⏮ ⏯ ⏭'s row, three rows, the
  „Jetzt läuft“ strip when scrolled), the Audioausgabe (`MusicOutput.cs`: devices, the home's speakers and their group,
  „Lautsprecher gruppieren“), Gäste (`MusicGuests.cs`: the QR code a `qr_wifi_…` PNG made on a worker, a /scene secret).
  The volume's and the guests' sheets are `CentredSheet` layers of Für dich built ahead (`GrowAhead`); pages open each
  other only through `MusicViews` (a design swaps its views there). Never a real speaker: demo data or fakes only.
- **Ansehen phase 3 (owner 2026-11-29; Android 5e81123…02d63fc):** the player's Spulen-Vorschau (`Player/Trickplay.cs`:
  Jellyfin's trickplay tiles fetched to the cache, the picture shown out of its tile by `ImageView.PixelArea` — API 5 has
  no region decoder —, one texture at most 2048 wide, gone when the preview hides); Suche's „Sprechen“ (`Ui/Kit/Voice.cs`:
  Tizen.Uix.Stt while the TV reports speech recognition and a microphone, behind an interface so a TV without the
  assembly falls back; the package does not ask for the recorder privilege yet, so the phone page's search field
  dictates: `POST /setup/search` → UI request `dictation` → `PhoneDictation`); profiles (`Ui/Pages/ProfilesPage.cs`: the
  picker is page `profile`, the PIN panel, the header's initial; `Navi.Core/Content/Profiles.cs`; Jellyfin's login per
  account in `jellyfin.tokens`; asked at a cold start, which on a Samsung TV is also after standby; the UI follows an
  account the service made active, `MediaRepo.FollowAccount`, and the API's switch goes through the UI request `profile`).
  **„Profil hinzufügen“** (owner 2026-12-05, Android 46dd7b4): the picker's last circle while `IMediaLibrary.AddsAccounts`
  (both designs), a centred sheet (`Ui/Stack/ProfileAddSheet`, each design's `Look`: Klar's `ClearProfileAdd`, Fokus's in
  `FocusProfilesScreen`; built ahead with the picker, its buttons' rims too) with the library's code (`BeginAccountLogin` →
  `AccountLogin`: Jellyfin's Quick Connect, kept beside the others, a known account renewed, the active one unchanged;
  Quick Connect off → the sheet says so) beside the QR code to the phone page's Profile section (`ApiStore.SetupUrl`
  with its PIN, a `qr_profiles_…` card made on a worker by `Kit/QrCards`, a /scene secret); `Navi.Core/Content/ProfileAdd`
  runs both (500 ms tick, a look every 2 s, a code lives 5 min, „Neuer Code“): the phone page runs in the service, so the
  flow watches `ApiStore.SetupSaves` (the shared count the page bumps after a save, in the same secrets file as the new
  login); the first account added closes the sheet and the picker focuses it. The picker follows a phone-page change while
  it shows (a config change: `Profiles.List(fresh: true)` reads the secrets from disk first; the login is saved before its
  name). The demo's code approves itself after 8 s („Besuch“).
- **Benachrichtigungen, the bell (owner 2026-12-04; Android 1f2ae65, drafts in its `docs/design/benachrichtigungen`):** the
  first header tool, always shown, a dot while unread; its list („Dienste“ on top, „Jetzt verfügbar“, Meine · Alle only
  when the Seerr login sees everyone's, „Alle löschen“) per profile, 30 days, the first sync is the baseline. The model in
  Navi.Core `Content/Notifications*` (+ `Seerr`'s `SeesAllRequests`/`AvailableRequests`, `MediaRequest.RequestedBy/
  RequesterAccount/Mine`); the UI app polls (start, profile switch, opening, every 5 min in front; not during playback;
  the plugins' states, the probes and the requests on a worker, only the merge on the UI thread, listeners told only
  when it changed what they show — the Q60R's first poll held the UI thread 191 ms, 2026-12-05) and writes `data/notifications.json` through `Notifications.Update` (lock file, re-read, atomic replace); the service's
  `GET/DELETE /api/v1/notifications` reads it and clears, then MessagePort `notifications` (`Notifications.Reload`). The
  skins: `Ui/Kit/{BellTool,NotifyBell,NotifyPanel,NotifyRows}` (the list built ahead in `Ui.Later` steps 8 s after the
  start — its frame in three, then a row a step —, kept, bound on opening; `DesignKit.Notifications/Back/Modal`: Back closes it, the focus stays in it) Klar's
  `Ui/Pages/ClearNotifyPanel`, Fokus's `Ui/Focus/FocusNotifyPanel` (its header's first tool) and the full-screen Start's own bell
  (`SpotlightStart` → `Notifications.AddBell`).
- **Ansehen phase 2 (owner 2026-11-29: „die Renderings alle gut, setze nun um“; Android 6ff9164…a4824b7):** Für dich's
  rows „Weil du … geschaut hast“ and „Nochmals ansehen“ in the order and choice of Einstellungen → Ansehen → Für dich
  (`watch.forYou` per library account; `OrderPage`), the page scrolling in a lower row (`LibraryPage.Shelf`; `Shelves` on
  the film details); Besetzung and a person's page (`People.cs`), extras, collections (`Collection.cs`), the filter page
  of the Darstellung panel (`ViewPanel`'s three layers; no HDR), Studios / Sender (`Studios.cs`); the player's skipping
  (`Marks` modes `watch.skip.<type>`, `SkipPill`, the bar's stretches) and „Schaust du noch?“ (`StillWatching` in
  Navi.Core, `StillCard`); API item details add cast, collection, extras, trailer. Tizen: a web trailer opens in the TV's YouTube app
  (`YouTubeApp`: app control `111299001912` with `PAYLOAD` = `#play=<id>`, only while installed and not refused).
- **Ansehen phase 1 (owner 2026-11-29; Android 0b38c6d…2940472, the approved drafts and the owner's decisions in the
  Android repo's `docs/design/ansehen`):** Für dich's rows to continue („Weiterschauen“ / „Als Nächstes“ over „Neu
  hinzugefügt“, a `ScrollLayer`), watched marks (cards, episode thumbnails, season pills of their own widths in a
  `PillStrip`), the series details (`SeriesDetailsPage`) and the film details with the compact `ActionBar` (the primary
  always a pill with its label, the owner's refinement)
  (`Ui/Pages/WatchDetails.cs`, `SeriesDetails.cs`, `ActionBar.cs`, `SeasonPills.cs`, `Sheets.cs`, `Ui/Kit/MetaLine.cs`, `Glyphs.cs`: `BarButton`, `MetaLine`, `SeasonPill`, `OptionsSheet`, `LineIcons` —
  design.py's `design_line_*`, `design_disc_check_*`). **A long OK** (≥ 500 ms) is `FocusItem.LongOk`: App holds OK on
  such an item until its key goes up (a held key's repeated downs are one hold), runs the long action at 500 ms while held
  and the item's OK on an earlier release; the developer server's `POST /key/Return?hold=700` (`scripts/preview.sh key
  longok`) holds it in the preview. The options sheet (d1) is the `StackScreen`'s one `OptionsSheet` (built ahead a row a
  step; Back closes it, a change of the stack's top too): the page dimmed by four rectangles and a rounded hole 9-patch
  over the card (`Shapes.Hole`), so the card stays lit without being drawn twice; `WatchPages.Options` builds Android's
  entries, `ConfirmSeason` its confirmation.
- **Setup wizard (Android 1f2ae65, rebuilt 2026-12-04, owner: „denke neu durch … alles skipbar ausser Jellyfin“; drafts
  e1–e17 in the Android repo's `docs/design/einrichtung`):** `Ui/Subpages/WizardScreen` lays out `Ui/Subpages/Wizard/`'s
  steps (one `Step` each: its words left, its glass panel right; `StepRail`, `WizButton`, `RowCard`, `MarkRow`, `Column`),
  the order and states in Navi.Core's `Navigation/WizardSteps`. Tizen's steps: Willkommen · Sprache → Fernseher →
  Quellen → Mediathek (required unless `ui.demo`) → music services → Zuhause → Anfragen → Konsolen → Profile → Fertig;
  Fernbedienung, Fernzugang and the box's permission are the box's own. Addresses are found at home (`IDiscoverable`:
  Jellyfin `JfDiscovery` UDP 7359, Home Assistant `HaDiscovery` over `Net/Mdns`, a one-shot mDNS question answered as
  legacy unicast; the Samsung plugin names this TV from its device API), else each step's QR code leads to its part of
  the phone page, which shows the TV's step (ui.json's `setup`, `Core.Api.Setup.TvStep`; the service reads it). A
  language change stores `ui.language` and `setup.resume` and calls `WizardScreen.Restart` (the restart seam: today Navi
  ends and the next start resumes there; the service's relaunch of the UI connects to it). Every step's views are built
  ahead (`BuildAhead`, one step per idle moment) and its rows come from a `RowPool`, so a key makes no view; the pairing
  and the source detection go on while the TV's own screens pause Navi (`Step.Outside`).
- **Apps (owner 2026-12-04, Android 1f2ae65, variant B „Bühne“):** a page of its own between Spielen and Zuhause
  (`Nav.Apps`, Start's card `AppsSummary`), Ansehen without Apps. Navi.Core's `AppsRepo` (the TV's apps from
  `Data/Apps` on its worker through `AppsRepo.Installed`, the live TV app first as „Live-TV“, `apps.order`/`apps.hidden`,
  launches in `data/app_launches.json` from both processes) and `AppsModel`; the shared page logic `Ui/Stack/AppsShared`,
  Klar's `Ui/Pages/AppsPage`, Fokus's `Ui/Focus/FocusApps` (docs/designs.md → Apps). The channel watched last
  (`ILiveTv.LastChannel`, `LiveTvRepo.Last`): on Tizen only what Navi handed to Swisscom's app (`lastChannel` in the
  plugin's settings) — the TV's app keeps its zapping to itself (docs/parity.md).
- **The reference shots (P30):** `tools/reference_shots.py` replays every state of Android's reference shots
  (`build/android-ref/manifest.json`) in the Mac preview and puts them side by side
  (`build/reference/index.html`, contact sheets per area); `tools/reference_notes.json` says why a shot differs.
- **Downloads:** the Q60R's libcurl fails the TLS handshake with some servers (Swisscom's logo server accepts only
  ECDHE-ECDSA-AES256-GCM-SHA384), so `ImageCache` falls back to `Net/DirectHttp` (SslStream) for a host that failed
  once; the Swisscom TV plugin's guide always uses it.
- **Fairy idle** ported: tricks after 60 s, after 120 s she shrinks where she is, a shooting-star flash, then the frame
  loop **stops** (a separate 50 ms pump runs network results,
  server calls and remote keys); any key brings her in from the side.
- **The start's warm-up; the fairy waits for it (owner 2026-11-28: „bis das ui geladen ist … die fee noch nicht zeigen,
  da sie sonst laggt“, then „Navi fliegt immer noch rein und dann lägt's“; 2026-12-04, Android 1f2ae65: „Startbildschirm
  stockt beim ersten Navigieren im Fokus-Skin“ — with the fairy off the pages built ahead competed with Start's cards
  and the first key landed in them):** on the Q60R she came with Start's cards (3.6 s) and hovered through the pages
  built ahead (until ≈ 11.6 s, frames of 100–446 ms). At a cold start and on a return while Start reloads,
  `Host/StartWarmup` runs, with the fairy on or off and in every design and Start layout: (1) `Screen.Loading` says
  Start is loaded (every source's first answer, `SummaryPoller.Answered`, a failure too; each live card's summary bound
  and its stage picture shown; the art cards' pictures; the full-screen Start's shown picture; Fokus's Home cards'
  pictures; shown = DALi's ResourceReady, then 40 ms for DALi's frame) — until then nothing is built ahead
  (`StartWarmup.Busy` → `Prebuild.Busy`) —, (2) the pages are built ahead (`Prebuilder.PagesDone`: every page at once;
  30 ms pauses only while the fairy waits, `StartWarmup.Hurry`) and (3), only while the fairy waits, `Host/CalmWatch`
  saw 500 ms without a 20 ms timer interval over 50 ms; at most 20 s. Meanwhile `Fairy.Held` keeps her out of the
  picture with her frames stopped (fairy on); then she flies in from the side and her call comes with her
  (`Sounds.Greet`; a return's or Home's call waits too). Keys work meanwhile but do not bring her; another page
  (wizard, deep link, the profile picker) ends the warm-up. No polling but the calm watch's second. `/diag` notes
  `warmup: Start ready after <ms> ms`, `prebuilt <page> @<ms>`, then `warmup: calm after <ms> ms (start <ms>, prebuild
  <ms>)` (the fairy waiting), `warmup: pages built after …` (fairy off), `warmup: not calm after … going on` or
  `warmup: Start left after …`. Preview with demo data (2026-12-05): Klar's Start ready ≈ 480 ms, calm ≈ 3.2–3.7 s
  with the fairy, pages built ≈ 3.6–4.2 s without; Fokus's Home and the full-screen Start ready ≈ 55 ms; a key
  during the warm-up takes < 1 ms of the UI thread and makes no view in its frame. A live card's newer picture
  replaces the shown one once decoded (no placeholder in between).
- **Sounds (like Android's Klänge):** config `sound` (effects on, volume 5, tick on, call on, music off, musicVolume
  10 in a fresh file: Android's defaults since 2026-11-27; a TV migrated from version 1 keeps its 20 / 10); the WAVs through one `AudioPlayback`, rescaled into fixed buffers on a volume change; a failing write or player
  rebuilds it with a back-off of 1 s up to 60 s instead of ending the sound thread (review 2026-11-28). The fairy calls
  once per start and then at most every 10 min when Navi comes back to the front (voice: the owner's recording).
  Background music (the owner's song "Waldlicht", `res/sounds/music.m4a` from the Android app) on Start only:
  `Tizen.Multimedia.Player` owned by one worker thread, 1 s delay, 2 s fade-in, 0.4 s fade-out and release when leaving
  Start or pausing, stops after 3 min without a key and while Spotify plays anywhere (Q60R: prepared in 170–310 ms).
- **Screenshots:** impossible on the TV (no capture API in this firmware's DALi, checked in all `libdali*`; secure sdb).
  `GET /scene` exports the live scene graph; `tools/shot.py` redraws it in Chrome with the same images (icons of other
  apps via `GET /file?p=`). Not pixel-exact (font, blending), but layout, focus, data and the fairy's pose are real.

## Performance and safety rules (review of 2026-11-21, keep them)

- **Crash safety (review 2026-11-28: an exception leaving a native callback ends the app):** every callback DALi calls
  runs under `Ui.Safe` or `Ui.Tick` — keys and key-ups, hover/touch/wheel, pause/resume/terminate, animation ends,
  `ResourceReady`, every NUI timer tick (fairy loop, recycling binders, `ListSteps`, the text budget, picture
  deliveries, the performance overlay, `Ui.Later`) — and an error is noted in `/diag` as `ui <origin>: …` (the first
  three per origin, then every thousandth); a row bind or a picture handler fails alone. Late answers (cache, pictures)
  check that their view still has a body (`HasBody()`) before they touch it.
- **The run log (2026-12-05, the Q60R's „Absturz“ while switching Filme ↔ Serien; the secure sdb gives no dlog and no
  crash dumps):** `Debug/RunLog` keeps `data/runlog.json` current on a worker (at most once a second, a temporary file
  renamed over it): the run's uptime, how it ended (`running` until Terminate writes `terminated`; an exception the
  runtime's last-chance handler sees writes `exception` with its scrubbed stack), the memory every 5 s (the last minute
  and the peak), Tizen's low-memory signals (`Program.OnLowMemory`) and the last 120 breadcrumbs (every key with the
  page it reached, every `Diag.Note`). The next start reads it first: `/diag` `previousRun` and the note
  `previous run: <ended> after <s> s, peak rss …`. `running` there = the process ended without Terminate (a native
  crash, the TV's memory killer, `sdb 0 kill`).
- **One view per type and place on the stack (2026-12-05):** `ViewStack.Replace`/`Push` take only the page itself out
  of the spare pool (before, Replace retired the old view as the spare and then removed it with the new one: hidden in
  the layer for good — Fokus's Filme ↔ Serien left ≈ 700 views a switch and built a new overview in the key's frame,
  0.6 s rising to 12.2 s on the Q60R, 33,300 views and 316 MB RSS after 45 switches; after: ≈ 20 ms, 5,700 views flat,
  154 MB; docs/measure.md → Filme ↔ Serien on the Q60R). A section switch between views of one type rebinds the view
  on top (`FocusWatchScreen.SectionPage`, Fokus's music sections); `StackChecks.ReplaceAlternatesTwoViewsOfOneType`
  holds the pool to it.
- **Animations:** never a local `new Animation(...)…Play()`: a collected NUI Animation stops where it is (pages stayed
  half visible). Keep one animation field per item (`Stop(); Clear();` before reuse — two animations on one property
  make the longer one win).
- **Timers:** a NUI `Timer` whose Tick returns false is stopped by DALi after the tick, also when the tick started it
  again (the preview's stand-in keeps it): restart it after the tick (`Ui.Post`) or return true. The Prebuilder did this
  and built nothing on the Q60R for minutes after the start (2026-11-28); `/perf` `ui.prebuild` shows its queue.
- **Fairy:** no NUI value objects per frame (Position/Vector3/Rotation are native handles with finalizers): `Sprite`
  writes changed values through `SetProperty` with `using` PropertyValues; the fairy's target is recomputed only when
  the focus or the page's `Screen.Version` changes. DALi's blend factors are GL's values (`ONE_MINUS_SRC_ALPHA` =
  0x0303, not 5): Tizen 8 takes a wrong one as ZERO (the Frame, 2026-11-27: a dark square around her on the light
  pages). TizenFX API 5 hands out no renderer DALi made (`View.GetRendererAt` returns null for a picture's renderer:
  only NUI's own are in its registry), so on the Q60R the blending threw a NullReferenceException and she was always
  drawn normally (2026-11-28); `Ui/Renderers.At` then takes API 5's internal way (`NDalicPINVOKE.Actor_GetRendererAt`,
  `View.getCPtr`, the renderer's handle constructor, by reflection: what API 6+ does). `Fairy.Blend` notes in `/diag`
  the mode, `API 5 renderer` when that way was taken, and a factor the TV did not take; the preview's stand-in answers
  GetRendererAt like API 5, so it runs the Q60R's path.
- **Multi-line labels break in Navi:** `Labels.PlaceWrapped` (Roboto's widths, `PageMetrics.Lines`), never DALi's
  `GetHeightForWidth` (Tizen 8 answered one line for a long setup error on a label that had shown a short one).
- **Rows from data are built in calm frames:** the recycling views bind on their own 40 ms ticker within S3's label
  budget (docs/research/design-on-nui.md), a long list fills in steps (`ListSteps`); pages are built ahead one step per idle moment
  (`Host/Prebuilder`). A card with its texts costs 20–30 ms on the Q60R; whole rows at once (Spielen: 23 covers) made
  her stall for up to 1.1 s right after the start (measured 2026-11-21).
- **First openings are built ahead, never in the key's frame (owner 2026-11-27: „Beim ersten Öffnen von Seiten gibt
  es jeweils kleinere Lags“; TV /diag: slow frames 123–737 ms):** DALi makes views on the UI thread only, so the
  `Prebuilder` builds in idle steps (1 s after a key, not while the fairy flies or the warm-up waits for Start or for calm, not
  behind another app or the player; 30 ms pauses while the fairy waits for the pages)
  every page (`DesignKit.PageKeys`, Suche and Profil too: its views, then its place on the window, then its recycling
  rows' and grids' cards a few per step — made under `Basics.BuildingAhead`, `GrowMs` 12; on the Q60R a page with its
  pools was one step of 80–180 ms, Zuhause 343 views —, or at once when its data comes first; the parts of a page's
  build it names with `Basics.Ahead` (Spielen's consoles in both designs, Zuhause's six tiles, Suche's lower three
  keyboard rows, Einstellungen' first explanation) each in a grow step of their own, at the latest when the page shows
  (`Prebuilder.Flush` from `Reveal`), so no build step is over ≈ 80 ms of the Q60R's DALi work by `tvCost`; Musik's tabs a step before
  its data, `Screen.PrepareViews`), then what each page opens next: a stack's likely views
  (`StackScreen.Likely<T>`: details — also while one shows, for „Ähnliche Filme“
  —, episodes, the overview in the library's look, genres, album, player, artist, grids, room, device, scenes, settings
  category and choice, search hits, HDMI view, console details) as the `ViewStack`'s spares, one view or one card of
  its pool a step (`Basics.BuildingAhead` defers a recycling view's pool, `IGrowable.Grow`, `StackPage.GrowAhead` for
  list rows a view keeps itself; the overviews' „Darstellung“ panel grows its frame, then one section a step,
  `ViewPanel.Grow`; a season strip grows its pills, `PillStrip`), the video player's overlay and menu after Ansehen's
  views (`PlayerSpare`, ≈ 150 views the film's OK made in its frame), and the pages of other keys a page opens while it
  shows (`Screen.Opens`: Einstellungen builds the setup wizard and its first step, 216 views in the key's frame before;
  its steps go after ten minutes unused). A push that took a spare asks for the next (`IPageHost.BuildAhead`); behind another app the
  spares stay, and only after 2 minutes or more behind they go at the return and are built again (review 2026-11-28:
  every switch to a console and back disposed and rebuilt ≈ 600 views); `Ui.Later` steps (disposals, binds) wait while
  Navi is behind (`Ui.PauseLater`); under the player they stay (no pictures). Start's live cards make their face's two
  lines in a calm frame right after the card and bind one control per step, the old controls working until a swap in
  the last step; their › is the baked chevron picture, not a label.
  Memory: only the views one OK from a page's first view (`Likely(…, near: true)`: details, episodes, album, player,
  room, device, HDMI view, settings category) are built for every page; the far ones (overview, genres, artist, music
  grid, scenes, choice, search hits, console details) only while their page shows, and they go when it was not shown
  for ten minutes (`DropStale` on the minute ticker, Idle's rule). Preview: 1,900 views built ahead at the start
  (3,230 with every view; 1,290 the pages alone), 2,500 while Ansehen shows.
  Retired views are disposed in a calm step. A new view: give its screen a `Likely` and keep its constructor free
  of requests and listeners (it may run long before the view shows).
- **The scroll fade** (owner 2026-12-05, Android c1b9661; docs/designs.md → One scroll fade): `ScrollLayer` (on by
  default), `ScrollList`, `RecyclingGrid` and the bell's list fade content cut by their edges (38 px at the bottom, 28 at
  the top once scrolled; Navi.Core's `Theme/EdgeFade`), lists and grids reach the content's bottom line
  (`PageMetrics.RowsHeight(th, top)`). DALi on API 5 masks no subtree without rendering it again offscreen, so a cut
  piece fades as a whole by opacity (the mean of the gradient over what shows; `Basics.FadeChildren`), animated with the
  scroll's own animation: never a view, never an offscreen layer; a page that moves its pieces without scrolling calls
  `ScrollLayer.Refade`. A page's own use of a direct piece's `Opacity` would fight the fade: dim a piece's parts instead.
- **Data binds in steps:** a recycling row or grid binds new data (`SetCount`) and a `Rebind` on its own 40 ms ticker
  (the current cell at once, the visible ones first; a stale cell keeps its texts until rebound); only a scroll binds the
  rows it uncovers at once. The labels change at most two texts per 20 ms (`TextBudget` in `BaselineText`; the rest in
  order a moment later). Result handlers (cache answers, config listeners, pictures) only set data; /diag names a slow
  one (`slowUi`, the guard below).
  Measured in the preview (`tools/measure.py preview --first`, docs/measure.md → First openings; since 2026-12-05 in
  Klar, Fokus dark and light and with Start „Vollbild“): every first opening makes ≤ 4 views (a first focus's rim or
  seam) and no label in its key's frame, ≤ 2 texts per 20 ms but a wizard step's 6–11 (before: details 73 views/26
  labels, episodes 157/58, Alle 417/170, Szenen 209/65, Suche 143/49, the wizard 216/73).
  `RecyclingGrid` keeps a pool per look (`Reshape`, `GrowKind`: another look's cells wait hidden, grown a card per idle
  step once the overview opened; a look change 208–420 views → 0, at ≈ 1,000–1,750 more views held); the first focus's
  rim or seam of a view built ahead is made in its last build step (`FocusItem.PrepareLook` via
  `StackPage.PrepareFocus`: the default focus, the back item, a grid's first cell; a sheet built ahead prepares its own,
  `ProfileAddSheet.PrepareLooks`); long lists and sheets fill in steps (a request sheet's seasons one per 40 ms tick,
  Fokus's device board updated in place, `ListSteps` elsewhere).
- **The UI thread does no I/O (owner 2026-11-27: „Laden von Informationen immer unabhängig vom UI in einem eigenen
  Thread … Wir wollen keine Lags“):** only NUI objects are made and changed there; files, decodes, IPC and parsing run
  on workers and post back. `ImageCache` asks the disk cache on its worker (the UI thread only its memory) and hands
  pictures to views through `Pictures.HandOut` (≤ 3 and ≤ 4 ms per 20 ms); logos' sizes come from their headers read there (`ImageHeader`, not
  DALi's natural size). Shapes the UI thread binds (a picture's mask and placeholder, a card's shade, the glass's
  shades) come through `Shapes.Get`: from memory at once, else from disk or baked on a worker. The glass's 9-patch
  form decodes its copy on a worker and paints a large surface's picture there. App lookups by id are done by the
  list's worker; existence checks are asked once (icons). At the start the texts, the glass form and the font tables
  are read on workers while the UI thread makes the layers; `design.json` is parsed once by the plugins' worker
  (`Theme.Current`: the build and the player find it parsed); the shapes of earlier runs are known from one listing of the
  cache folder on a worker (`Shapes.Warm`: no disk check on a shape's first use, e.g. the glass's fills per radius);
  the glows the pages used are remembered (data/glows.json at pause, `Glow.Remember`) and made ready on a worker
  at the next start (`Glow.Warm`, Android d6086e8); a focus before its glow's bake gets it when it is there (`Glow.Get`). **Guard:** every post, calm
  step, delayed run, NUI timer tick (`Ui.Tick`), animation end, background ready, key, prebuild step, binder tick,
  config listener, cache answer and picture handler over 16 ms is counted by origin (`UiGuard` in
  Navi.Core; `/diag` `slowUi` since the start with a `slow ui <origin>` note at its first time, `/perf` `slowUi` since
  its reset, tools/measure.py lists them): the TV round's list of what still holds the UI thread. The Mac preview is
  no guide to the TV's times (a page it builds in 3 ms took the Q60R 316 ms): `NAVI_SLOW_MS` (preview only) lowers the
  threshold, and `/diag` / `/perf` `tvCost` estimates each section's lasting Q60R cost from the stand-in's counts
  (`Diag.TvViewMs` …: 0.3 ms a view, 0.8 a label, 0.5 a text, 0.3 a picture, fitted to the TV's warm builds).
- **Navi's code is compiled on a worker (`Host/JitWarm`, perf round 2026-12-05):** the Q60R's first build of a page and
  first answers' binds took 60–320 ms where the views they made explain a fifth (Spielen 40 views / 15 labels: 316 ms,
  Ansehen 108 / 48: 72 ms): the JIT of each page's own code on the UI thread (the install-time AOT shortened the cold
  start by < 0.2 s only). At the start a thread below normal priority prepares every method of Navi.dll and
  Navi.Core.dll (`RuntimeHelpers.PrepareMethod`; the pages' namespaces first, not Navi.Core.Api): the preview 14,600
  methods in 0.4 s; `/diag` notes `jit: … methods prepared in … ms`.
- **Remote pictures only through `ImageCache`:** downloaded and shrunk to the display size (JPEG scaled decode), kept
  in the app's cache folder, and DALi only decodes local files. DALi's own loading of 1024² covers
  stalled the UI thread, and even local full-size covers cost 30–40 ms each (now: the corners baked on a worker, above,
  `Pictures`). Start diagnostics in `/diag` (first
  minute): `slow frame` (> 80 ms, with GCs), `prebuilt <page>`; always: `slowUi` (above).
  One ~150 ms hitch about 0.5 s after the first frame remains; it is inside DALi (not GC, not our timers, not the
  backdrop).
- **No rebuilds for refreshes:** rows are rebuilt only when their content signature changed (Musik, Spielen per
  console prebuilt and swapped, Zuhause's states updated in place); replaced views go through `Ui.DisposeTree`.
- **Threads:** background results reach the UI through `Ui.Post` (TizenSynchronizationContext; a 50 ms pump only as a
  fallback); `Pause` stops every timer, the page's polling and the config/secrets watch (`PluginRegistry.PauseWatch`,
  one read at `Resume`). Sounds play on one audio thread. A play request while Navi is behind another app waits and
  opens at the next `Resume` if that comes within 30 s; `Resume` leaves the app's layers resting while a player is
  still active; after a film `Rest(false)` starts Start's music again. `Apps.FollowTvApps` (which TV app is a
  service's) runs when the fairy is released (Start loaded), not in the cold start, and lists the TV's apps only when a
  stored app no longer resolves; it saves on a worker.
  Start's Apps card answers the cold start from the last run's app list (`data/apps_list.json`); the TV's list is asked
  once the warm-up ended (`Apps.StartCalm`, perf round 2026-12-05: Start's loading waited for ≈ 300 apps' IPC).
- **Local server (developer):** only in a build with a developer token, every request with the token's header
  (`DevAccess`), no `Origin`, from the developer host (the TV's developer-mode IP) or loopback (loopback alone is no
  longer enough); IP Host headers only; state changes are POST; `/file` serves the cache and weather folders by folder
  and other apps' icons from a list capped at 1024, never the QR code; `/scene` dots out codes and the PIN; 8 KB
  headers, 16 KB body, 5 s, 4 connections. `POST /api-token` and `/admin-token` only from the developer host, never
  loopback.
- **API server (service, :8770):** HTTPS only, a paired client's token for everything but health/pairing/setup/
  callbacks, no loopback exemption; 8 connections, 8 KB headers, 64 KB bodies (Content-Length only), 10 s handshake and
  read, 60 requests per 10 s per address, 20 failed logins a minute → 429 (sliding windows, Android's `AddressLimits`),
  a foreign `Origin` → 403; its own threads, never the UI thread
  (the UI app only gets commands, which run through `Ui.Post`).
- **Secrets:** only in `data/secrets.json`; never in config, `/diag`, logs or replies (replies say only whether a
  secret is set). Plugin log lines and page errors go through `PluginRegistry.Scrub`. The API's state lives there too:
  `api.clients` (token hashes), `api.pair.<id>`, `api.setup` (PIN). The only reply with a secret is a token handed
  out once (pairing poll, developer `/api-token`).
- **Two processes, one data folder:** the UI app and the service both write `config.json` and `secrets.json`; only
  through `Config`/`Secrets` (lock file + re-read + atomic replace, `FileSync`), never `File.WriteAllText` on them.
  Each process sees the other's saves through `FileWatch`: a file is read only when its time or length changed (a
  safety read every 30 s), and the UI's watch rests behind another app. `config.json` is written only when a load
  really added something (`DefaultPlugins` = Defaults' plugins). `ui.json` (the UI's page, focus, visibility for the
  service) is written at most every 250 ms without fsync, newest state winning (`LatestFile`); the last write at
  Terminate is durable. IP Control's calls take a lock file in the shared data folder too, so the UI and the service
  never open two connections to the TV at once.
- **Accounts across the processes (review 2026-11-28):** a login made in the service (phone page, callback) reaches
  the UI's plugin at once: Spotify, PlayStation and Nintendo keep with each token the login it came from
  (`Net/Auth.AccessToken`: Spotify's `loginAt`, the NPSSO, Nintendo's session) and renew when the stored one differs;
  Spotify forgets the old account's library when `userId` changes; a refused refresh token or session is deleted only
  while the file still holds that one.
- **TLS to the household's services:** HTTP uses the system's validation. Home Assistant's WebSocket validates against
  the system first (chain and host name, `Tls.SystemOrPinned`) and pins on first use only a certificate the system does
  not trust (a self-signed LAN HA), so a renewed public certificate keeps working (review 2026-11-28; before, the first
  socket sent the token without a chain check and a renewal stopped it). A self-signed HA works over the socket only
  (REST validates like Android). Samsung's IP Control and remote stay pinned on first use (the TV's own certificate).

## Languages (2026-11-21: English + German)

- **Format** (the same as the Android app): flat JSON objects key → text in `src/Navi/res/i18n`. Keys are lowercase
  and dot-separated by area (`start.greeting.evening`, `nav.watch`, `watch.all_apps`, `play.recent`, `time.days_ago`,
  `error.box_not_connected` …); `language.name` is the language's own name ("Deutsch") for the settings card.
  Placeholders are positional, `{0}`, `{1}`; plural-like cases get separate keys (`time.yesterday`, `time.days_ago`,
  `time.month_ago`, `time.months_ago`, `time.year_ago`, `time.years_ago`).
- **Two files per language (2026-11-26, P00):** `<lang>.json` is **generated** by `python3 -I tools/i18n_sync.py`
  from every Android bundle (app, `core`, each plugin), sorted, Android's wording winning; never edit it by hand, re-run
  the tool when Android adds or rewords keys. The tool's `EXCLUDED` list leaves out the platform-only and later keys
  (Tailscale, Swisscom TV's texts about the box's app, CEC, the Menu key, the box's own rows and wizard steps, Android's settings screens, HWUI debug
  views, sharing the APK), with the reason per group. `<lang>.tizen.json` holds Tizen's own keys (routing, the live
  source's texts, Swisscom TV's `*_tv` keys, `settings.language.hint_tv`, `homeassistant.status.token_missing` …): add a key there in sorted
  position, in every language; a key Android also defines does not belong there (a Tizen meaning gets its own key).
  Both loaders read `<lang>.json`, then `<lang>.tizen.json` on top (Navi.Core's `TextBundle.ReadTexts`/`Languages`,
  used by the UI's `I18n` and the service). `tools/i18n_sync.py --check` (in `scripts/check.sh`) fails on drift from
  Android, on a `.tizen.json` that is unsorted, differs between languages in keys or placeholders, repeats an Android
  key or names a key nothing in `src/` uses (its name or a prefix ending in "." as a string literal), on a generated
  key nothing in `src/` uses (the same rule since the review of 2026-11-28: an Android key Tizen does not show goes
  into `EXCLUDED` with its reason, so no text ships unread), and on a literal `T("…")` key in `src/` without a text in
  every language. 2026-11-28 (Android 5e2676e): 1149 keys per language (1097 of Android's 1259, 162 excluded; 52
  Tizen-only).
- **Add a language:** the Android app gets it first (its own rule: a file next to every `en.json`); then run the tool
  and add `<lang>.tizen.json` with the Tizen-only keys. The settings card and the system-locale match pick it up.
  Missing keys fall back to English, then to the key itself (noted once in `/diag` as `i18n: missing <key>`).
- **Code:** `using static Navi.Text;` then `T("play.recent", name)`; never a UI literal in the .cs files; literal keys
  (Android's rule: the key check sees only literals; today's `T("watch.tab." + id)` and the settings tables' keys are
  not checked). `I18n.Load()` runs once at the top of `App.Start` (after `Ui.InitDispatcher`, before any page):
  language = config `ui.language` (`""` = Auto; a v1 `settings.json` is migrated into it, read by the UI and the
  service alike) → system locale (`SystemSettings.LocaleLanguage`, "de_DE" → "de") → `en`. Settings → Allgemein → "Anzeigesprache" steps
  through `Auto` + `I18n.Languages`; it takes effect after a restart (pages are built once, no rebuilds).
- Code, comments, `Diag` notes and `LocalServer` replies stay English. The owner's German wording lives in Android's
  `de.json` files (and `de.tizen.json` for Tizen's own keys).

## Navi at power-on (tested 2026-11-21, Q60R, owner)

- Samsung's "Autorun Last App" (Einstellungen → Allgemein → Smart-Funktionen; "Smart Hub automatisch starten" off)
  restarts only apps that opt in to **App Booting**: `<metadata key="http://samsung.com/tv/metadata/appbootingsupport"
  value="true"/>` in the ui-application (private key from Samsung's own .NET samples; web apps get it automatically).
  With it, Navi came back after 8 minutes of standby (the TV powers fully off after about a minute). Conditions: Navi
  in front when switching off with the remote's power key; pulling the plug forgets the app. Without the key the TV
  showed the last input instead.
- Standby ends every app including services; `on-boot`/`auto-restart` of the service are ignored for third-party
  apps. A service cannot bring Navi back.

## Background service (tested 2026-11-21, developer mode, Q60R)

- The UI app keeps its threads (and the local server) while paused: with another app in front for 3 minutes it still
  answered.
- `src/NaviService` is a headless **service application** in the same package (`ch.pburkhalter.navi.service`,
  `background-category` background-network): started alone it ran without any UI for 5+ minutes. Standby ends it like
  every app; `on-boot`/`auto-restart` (still in the manifest, harmless) are ignored at power-on for third-party apps.

## API, MCP and the phone page (phase 2, 2026-11-22, owner: "Tizen und Android sollen unabhängig vollwertig sein", "MCP und API fest auch in Tizen App")

Built and checked on the Mac (`tests/ApiCheck`), **not yet on a TV** (docs/device-checks.md → 4). Details and
routes: `docs/api.md`.

- **Host: the background service, not the UI process.** The API must answer whenever Navi has been started since
  power-on. The UI process does not stay: it exits after a source switch that leaves it in front (`PageHost.StepAside`:
  the live source on the current input), the Exit key or the TV's task manager end it, and a 2019 TV may reclaim a
  backgrounded NUI app. The service has no window, is small, survives all of these and is started by the UI on every
  launch and every return to the front (`Program.StartService`, AppControl). Costs, and how they are paid: (1) two
  processes write `config.json`/`secrets.json` → `Config`/`Secrets` keep unsaved changes as mutations, save under an
  exclusive lock file after re-reading, write atomically, and re-read the other's saves every second (`FileSync`;
  checked with three processes writing at once); Spotify re-reads its refresh token before dropping it (rotation by
  the other process). (2) Screen work must reach the UI → AppControl with extra data raises Navi (`open`, `say` with
  `front`, `pair`) and starts it when needed; MessagePort `navi.ui` reaches it without raising (`say` while in front,
  `input` = step aside after a switch); since P28 every UI-bound API request (navigate, keys, play, player, state) is
  a request with an id on `navi.ui` that the UI's `Host/Commands` answers on the service's port `navi.service`
  (`Api/UiRequests`: 3 s, then 503; late answers dropped). (3) The service must know what the UI shows → `ApplicationManager.IsRunning` +
  `ApplicationRunningContext.State` for "in front", the UI's `ui.json` for page and focus.
- **Ports:** API **8770** (HTTPS); 8765 stays the UI app's developer server (deploy.sh, tools/shot.py, `/diag`). The old
  test endpoint of the service (:8766, uptime, no auth) is gone.
- **TLS:** EC P-256, self-signed, 20 years, made once by the service with .NET's `CertificateRequest` (in the TV's .NET
  Core 2.1, not in netstandard2.0: `src/NaviService/SelfSigned.cs`, also compiled into tests/ApiCheck; RSA 2048 as
  fallback), stored as `data/api_tls.pfx` (+ `api_tls.cer` for the UI's Info). TLS 1.2 on .NET Core 2.1, OS choice
  (1.2/1.3) on newer runtimes.
- **Pairing like Android:** `POST /api/v1/pair` → the service stores the request in secrets.json (`api.pair.<id>`) and,
  only while Navi is in front without a video, tells the UI over the MessagePort (`pair`, never raising it: an
  unauthenticated request must not take the screen from another app or a film — parity review 2026-11-28; otherwise
  the prompt comes when Navi is next opened, open requests are shown at every start/resume) → `PairScreen` (Android's:
  "„Name“ (IP) möchte Navi steuern.", the code, Zulassen focused first, Back = Ablehnen; Back while it decides leaves
  it alone) → the UI writes the decision → the poll stores the client first, then removes the request (at most 50
  clients, then 409), and hands out a 256-bit token once; only its SHA-256 is stored. Einstellungen → Dienste & Zugänge lists clients, OK twice revokes (the service sees it
  within a second).
- **Fairy messages:** bubble next to her (`Fairy.Say`, Android's Bubble: dark card, up to three lines, follows her through
  the retained-sprite property writes, the loop keeps running while it shows; with the fairy off a toast). Only while Navi is in front; `front:
  true` opens Navi first, otherwise 409.
- **Phone page:** `SetupScreen` on route `phone` (Einstellungen → Allgemein → „Am Handy einrichten“, or
  `navi_open_screen phone`): QR code
  (Navi.Core's port of Android's `Qr.kt`, rendered as a PNG at whole pixels per module into the cache folder, named by
  content because DALi caches by path), PIN, address, what is still open; served by the service's `WebSetup` (port of
  Android's) with the same i18n bundles. Spotify's redirect: `http://127.0.0.1:8770/callback/spotify` (Spotify takes no LAN IP; an https `api.url` under a
  name keeps `<api.url>/callback/spotify`); the phone pastes the address of the page that does not load (step ④).
- **Diagnostics:** the service writes `data/service.json` (API status, port, fingerprint, language, last 60 notes);
  the developer `/diag` shows it with `ui.json`. The service follows the language through the config's change listener
  and flushes its config in `Stop()` (standby ends it; the phone page's debounced saves are written then). An
  unreadable API certificate is tried once more, then kept aside as `.bad-<ts>`, never overwritten.
- **Open device checks:** docs/device-checks.md → 4 (the service, pairing, the phone page, TLS on both TVs).

## Layout

```
src/Navi/   Program (life cycle) · App (Android's MainActivity: App.cs layers, Navigator<Screen>, pages show from
            Resume, live config; App.Keys.cs keys incl. Escape, focus by FocusFinder, pointer; App.Life.cs the start's warm-up
            (the fairy waits for it), pause/resume, player, service) · Host/ (Screen + Crumb/Section/Sections, PageHost, Prebuilder,
            StartWarmup, CalmWatch, JitWarm, Ticker, BackgroundController, Subpages, UserActions, Pointer, Commands, UiStateFile)
            Theme/ (ThemeArt: page backgrounds; DesignKit: what a design provides; Kits: the one place naming kits)
            Ui/ (shared pieces: Ui, Renderers, Fonts (Roboto), Colors, Glass (shader or 9-patch form), GlassCard, Glow, Shapes,
            Buttons, Grid, Icons, Pictures (the hand-out), RoundPictures, BackgroundView, GuideView (+ .Slots), SetupPanel, Toast)
            Ui/Kit/ (Navi.Kit: Basics — FixedLayer, ScrollLayer, BaselineText, TextBudget, the focus and recycling
            interfaces —, FocusItem, RoundImage, RecyclingGrid, RecyclingRow, CoverGrid, ListSteps, HeaderTool, MediaCard,
            MetaLine, ScrollList + SlotText, Glyphs + LineIcons, Voice: VoiceInput, PhoneDictation, PillButtons:
            FButton, FRound, LinkPill, DateClock, ToolRow (the header's clock and tools), ProfileNames)
            Ui/Focus/ (Navi.Focus, Fokus: FocusKit, FocusPages, FocusHeader (Ui/Kit's ToolRow; collapsed parts show ‹ › as `design_caret_*`), FocusField, FocusMenu, FocusWatch* (+ FocusTabStrip: Filme/Serien's genre row) + FocusOmni, FocusHome +
            FocusHomeCard)
            Ui/Stack/ (Navi.Stack: StackScreen, StackPage + IStackHost + IBackItem, Sheet + SheetEntry, FormSheet,
            CentredSheet, ProfileAddSheet („Profil hinzufügen“, a design's Look))
            Ui/Start/ (Navi.Start: StartStyles, SpotlightStart + SpotlightParts) · Ui/Pages/ (Navi.Pages, Klar: ClearKit + HeaderTools, ClearParts —
            TabGroup, StatusBlock, LoadingBlock, ClearStack —, Components, Controls, Sheets, ActionBar, SeasonPills,
            SplitPage, Start + LiveCard, Watch + WatchLibrary/WatchLive/WatchGenres/WatchDetails/SeriesDetails/
            WatchEpisodes, Overview + ViewPanel + OverviewCells, Music + MusicLibrary/MusicTracks/MusicPlayer/
            MusicPlayerControls, Play + PlayCells/PlaySources, Home + HomePage/HomeShared/HomeRooms/HomeFavorites/
            HomeScenes + HomeViews, Settings, ChoicePage, OrderPage, Search, ProfilesPage, People, Studios, Collection,
            Shelves, MediaText) · Ui/Subpages/ (SubpageScreen and the wizard, phone page, pairing; Wizard/: the
            wizard's steps, rail and rows)
            Fairy/FairyLoop + Fairy (port of FairyLayer) · Diag (marks, frame stats; LocalServer :8765 /diag)
            I18n (locale provider; texts in Navi.Core) · Services · Sounds · Music · ImageCache (Android's contract:
            display size, two threads, disk cap) · Data/Apps · LocalServer (diag, scene, keys, navigate, pointer,
            plugin setup, config, the preview's stand-ins for the service) · Player/ (PlayerScreen + .Keys +
            .Overlay, TizenEngine, DeviceProbe, overlay, views, pills, menu) · Debug/ (PerfOverlay, RunLog)
            res/images and res/glass (generated), res/design, res/sources, res/weather (design_sync.py), res/fonts, res/i18n (<lang>.json
            generated from Android's bundles, <lang>.tizen.json Tizen's own keys),
            shared/res/navi.png, tizen-manifest.xml (api 5, tv-samsung, App Booting opt-in)
src/Navi.Core/  Core/ (Plugin, Capabilities, Media, Library, Bg: the frozen contracts), Config/ (Config partial per area,
            Secrets, FileSync, ConfigPatch), Data/, Util/, PluginRegistry, AppPluginHost, TvRouting, TvApps,
            Strings (T() hook, Format, TextBundle), Json (+ opt helpers), NaviVersion,
            Net/ (Http, DirectHttp, WebSocket, Tls, Auth, OAuth),
            Plugins/{HomeAssistant, Spotify, Psn, Nintendo, SamsungTv, Jellyfin, SwisscomTv},
            Api/ (HttpServer, ApiRouter, ApiActions, Mcp, WebSetup, ApiStore, ApiTls, ApiHost, Qr + Png)
src/NaviService/    the background service: Program (life cycle), Service (plugins, TLS, API, AppControl/MessagePort
            to the UI, ui.json/service.json), SelfSigned (the certificate)
tests/Check.cs      the checks' runner and helpers (linked into both check programs)
tests/CoreCheck/    Navi.Core checks on the Mac (net8.0), one *Checks.cs per area
tests/ApiCheck/     the API on the Mac (TLS, pairing, REST, MCP, phone page, shared files, QR via qrdecode.swift)
tools/              i18n_sync.py (Android's texts), design_sync.py, glsl_check.py, assets/ (gen.py, png.py, specs/,
            rendered/), shot.py, measure.py, revisit_check.py (pictures after a revisit, preview),
            reference_shots.py + reference_notes.json, samsung_cert.py,
            plugin_setup.py (a TV's services from the Mac through the developer server, secrets from file/clipboard)
scripts/check.sh    i18n and design sync checks → shaders → Release tpk → preview build → CoreCheck → ApiCheck (the
            Android steps skipped without NaviAndroidTV, the shaders without Chrome)
scripts/deploy.sh   build → sign (Samsung cert in ~/.config/navi-tizen) → sdb install → start → /diag
scripts/doctor.sh   what a household still lacks: tools, certificate, the TV (developer mode, host IP, sdb, DUID), Navi
scripts/cert.sh     the Samsung certificate for a TV (DUID over sdb → tools/samsung_cert.py, keeps the TVs it holds)
scripts/env.sh      the tools' environment (.tools/), NAVI_CERT and navi_tv (the TV: argument, $NAVI_TV, tv.env)
scripts/preview.sh  the UI app on the Mac (build, SurfaceCheck, sandboxed start on 127.0.0.1:8765, keys, shots)
tools/preview/      Preview.csproj (src/Navi for net8.0) · Nui/ (API 5 stand-in: NUI/ scene graph, animations, timers,
            window, app life cycle; Applications/, Multimedia/ fakes; Engine/ main loop, stage, Roboto metrics, host)
            · SurfaceCheck/ (the stand-in against the API 5 reference assemblies)
docs/setup.md       setting Navi up on a Samsung TV: every step, who does it, every service, troubleshooting
docs/plugins.md     what a plugin of a capability must provide (Writing a live TV plugin)
docs/parity.md      feature parity with the Android app (keep it current)
docs/designs.md     the designs on Tizen (Klar, Fokus): the seam, adding a design, Fokus's state
docs/api.md         the TV's API, MCP and phone page
docs/device-checks.md  what the next TV session checks (everything built on the Mac, not yet on a TV)
```

## Rules

- Owner rules from NaviAndroidTV apply: never print secrets, keep personal data out of outside requests and out of
  tracked files (examples use `192.168.1.x`, `example.com` and the demo's neutral ids; a household's facts go into
  the git-ignored `CLAUDE.local.md`), commit per finished phase, the owner decides about pushes.
- Certificates and passwords live only in `~/.config/navi-tizen` (mode 600), never in the repo or the chat.
- In another household its person takes the owner's place for their TV, accounts and network (setting up: the
  section near the top); this repo stays the owner's (no pushes, no pull requests without the owner's go).

## Measured on a Q60R (2026-11-21, prototype 0.1.0)

- **Install:** developer mode was already on (host IP = the Mac). `sdb install` is refused (secure
  protocol); `sdb push` into `/home/owner/share/tmp/sdk_tools/tmp` + `sdb shell 0 vd_appinstall <appid> <tpk>` works,
  and the TV **accepts the SDK test signature** (no Samsung certificate needed for testing on the Q60R).
  `0 execute <appid>` starts, `0 kill <appid>` stops. `scripts/deploy.sh` does all of it.
- **Cold start** (kill, execute; marks in `/diag`): JIT 1.2–1.4 s to the first frame tick; with
  `prefer_dotnet_aot` 1.14–1.18 s. Runtime start ≈ 0.5 s before `Main`, NUI init ≈ 0.33 s; our UI ≈ 0.12 s.
  A start from Smart Hub may be faster (pre-warmed .NET candidate process), untested.
- **Fairy loop:** hovering at 25 fps p50 40.0 / p99 46 / max 49 ms, 0 late; flying at 50 fps p50 20.0 / p99 30.9 /
  max 40 ms, 1.3 % late (> 1.5 × interval). (Update-loop timing; DALi renders on its own thread.)
- **Local server:** `TcpListener` on 8765 works and is reachable from the LAN → local API/MCP on the TV possible.
- **App list:** `ApplicationManager.GetInstalledApplicationsAsync()` returns 302 apps (system ones included).
- **AppControl:** YouTube (`111299001912`) starts; Navi pauses and resumes in the same process on `0 execute`.
- **Local TV interfaces from the app:** 127.0.0.1:8001 and :8002 (remote-control API) open; IP Control :1515 only on
  the TV's LAN address (`<tv-ip>:1515` open, loopback closed) → input switching through IP Control (the owner's
  chosen API, pairing "Zulassen" on the TV) is possible from the app. No TV-window/source API in .NET API 5.
- **Not verified:** the real pixels (only reconstructions): wing rotation direction (assumed DALi +Z = clockwise, like
  Android), font and glow; sounds. The owner checks on the TV.
- **Full app (later the same day):** HDMI switch PS5 tested (input HDMI4 → HDMI3, Navi pauses); Spotify: the TV's
  Spotify app does not register as a Connect device (most likely signed out) → then the box's fallback played (gone
  since 2026-11-27: Tizen is standalone, the TV's app stays in front with its sign-in). Fairy away after 120 s stops
  the loop (frames over a long session: p99 41 ms, 0.4 % late). Cold start 1.2–2.0 s (first start after install
  slower).

- **Direct plugins (Navi.Core, later the same day):** from the app, the Samsung plugin finds the TV's own address
  (from `:8001/api/v2/`) and Tizen's .NET completes TLS with IP Control (the Mac's OpenSSL 4 refuses
  its 1024-bit DHE; Tizen's accepts it) and gets the JSON-RPC answer (`-32700` = not paired). Jellyfin's public info
  and Home Assistant answer from the TV. JPEG shrink on the TV: 1920×1080 → 480×270 in 55 ms, → 960×540 in 47 ms.
  All pages on the direct path without credentials show the plugin's status ("Spotify ist nicht eingerichtet:
  Client-ID fehlt", "Nintendo ist nicht verbunden." under the focused console). Cold start unchanged (first frame 1.85–1.9 s).
