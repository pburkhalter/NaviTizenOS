# Navi for Samsung TVs (Tizen)

The Navi launcher ([NaviAndroidTV](https://github.com/pburkhalter/NaviAndroidTV), Android TV) as a real Tizen
app for Samsung TVs: C#/.NET with Samsung's NUI toolkit (GPU scene graph), one package for TizenFX API 5, so it runs
on 2019 (Tizen 5.0) and newer TVs.

![Navi's Start page: the greeting, four live cards (Ansehen, Musik, Spielen, Zuhause) and the fairy](docs/media/start.png)

Start with its live cards — continue watching, the album playing with ⏮ ⏯ ⏭, the console that is ready, the weather
and two Home favourites. More pages under „What it is“.

## Install on your Samsung TV

For a new household, about half an hour. Every command can be run by an agent (Claude Code reads `CLAUDE.md` →
„Setting up for a new household“); the steps marked **(you)** need a person at the TV or a login. Details, every
service and troubleshooting: [`docs/setup.md`](docs/setup.md).

**You need:** a Samsung TV from **2019 or newer** (Tizen 5.0+; so far Navi ran on a 2019 Q60R only, and the current
version's checks on a TV are still open: expect rough edges, `docs/device-checks.md`); a **Mac** (Apple Silicon or
Intel) in the same network as the TV, with Apple's Command Line Tools (`xcode-select --install`) and, on Apple
Silicon, Rosetta 2 (`softwareupdate --install-rosetta --agree-to-license`); about 1 GB of disk; a free **Samsung
account**. For the services, your own accounts — each one is optional.

1. **Tools on the Mac** (once): `git clone https://github.com/pburkhalter/NaviTizenOS.git && cd NaviTizenOS &&
   scripts/setup.sh` — .NET 8, Samsung's `sdb` and a font, pinned, into the repo's `.tools/` (nothing system-wide).
2. **Developer mode on the TV (you):** open **Apps**, press **1 2 3 4 5** on the remote, switch **Developer mode** on,
   enter the Mac's address as **Host PC IP** (`scripts/doctor.sh` prints it), then restart the TV (hold the power key
   until it restarts).
3. **Name the TV** (once): `mkdir -p -m 700 ~/.config/navi-tizen && echo TV=<the TV's IP> > ~/.config/navi-tizen/tv.env`
   (Settings → General → Network → Network Status → IP Settings on the TV), then `scripts/doctor.sh`: it checks the
   tools, the TV, developer mode and the certificate and says in plain words what is still missing.
4. **Samsung certificate:** `scripts/cert.sh` reads the TV's device ID and opens Samsung's login page; **(you)** log in
   with the Samsung account. The certificate lands in `~/.config/navi-tizen/` — back that folder up (a password
   manager): every later update must be signed with the same certificate.
5. **Install:** `scripts/deploy.sh` builds, signs, installs and starts Navi (later updates: the same command). Navi
   then sits in the TV's Apps; move it to the home row. The TV's Home key stays Samsung's.
6. **First start (you):** the wizard on the TV, a rail of steps — Willkommen (the language), „Fernseher“ (pair:
   choose „Zulassen“ twice on the TV), „Quellen“ (consoles, players, a TV box for Live-TV: Navi detects each HDMI
   input), „Mediathek“ (the only step that is needed: Navi finds a Jellyfin server at home, then Quick Connect),
   Spotify, „Zuhause“ (Home Assistant, found at home too), „Anfragen“ (Seerr), „Konsolen“, „Profile“, „Fertig“. Every
   other step can be skipped; each step that needs typing brings its own QR code to its part of the **phone page**,
   where addresses, tokens and logins are entered and the TV follows (later: Einstellungen → Allgemein → „Am Handy
   einrichten“).

| Service | What Navi needs | Where it comes from (docs/setup.md → Services) |
|---|---|---|
| Samsung TV | pairing for inputs and volume | the wizard's „Fernseher“: „Zulassen“ twice on the TV (inputs need IP Remote on; without it once, volume and keys only) |
| Consoles, players, Live-TV | the HDMI input of each device | the wizard's „Quellen“ → a source → „Eingang erkennen“ |
| Jellyfin | the server address, then a Quick Connect code | found at home by the wizard (else the phone page); the code on the TV, confirmed in Jellyfin |
| Home Assistant | the address and a long-lived token | a non-admin user „Navi TV“ → Profile → Security → token |
| Spotify | the Client ID of your own developer app, then a login | developer.spotify.com (Premium) with the redirect `http://127.0.0.1:8770/callback/spotify`; the login ends on an unreachable page whose address goes onto the phone page |
| PlayStation | the NPSSO (≈ 60 days) | playstation.com login, then Sony's ssocookie page |
| Nintendo | a login link (≈ 2 years) | the phone page's Nintendo login |
| Wingo TV or blue TV (Live-TV guide) | the app installed and signed in on the TV | Samsung's app store; Navi finds it (the phone page's „Swisscom TV“: channels, which app) |

## What it is

Status (2026-11-27): **the port of the Android app is complete on the Mac** (`docs/port-plan.md`, P00–P30): every
page, the player and its menu, the wizard, the API and MCP, checked in the Mac preview against the
Android app's reference shots (`docs/parity.md`). The prototype ran on the 2019 Q60R (2026-11-21: cold start ≈ 1.15 s
with AOT, the fairy at 25/50 fps); the ported app has not been on a TV yet — `docs/device-checks.md` lists what the
next TV session checks. Details: `CLAUDE.md`.

| | |
|---|---|
| ![Ansehen: Filme with the hero „Echoes“ and the row „Deine Auswahl“](docs/media/ansehen.png) | ![Musik: Alben with the album playing and „Deine Alben“](docs/media/musik.png) |
| **Ansehen** — Jellyfin's films and series, Live-TV, the TV's apps | **Musik** — Spotify: albums, artists, playlists, radio |
| ![Spielen: the PlayStation 5 in the scene, the consoles and „Zuletzt gespielt“](docs/media/spielen.png) | ![Zuhause: favourites and the rooms with their devices](docs/media/zuhause.png) |
| **Spielen** — the consoles on the TV's inputs, recently played | **Zuhause** — Home Assistant's rooms, devices and scenes |
| ![Einstellungen: the areas Allgemein to Zuhause](docs/media/einstellungen.png) | |
| **Einstellungen** — every setting, the wizard, the phone page | |

The pictures come from the Mac preview (`scripts/preview.sh`, `tools/shot.py`) with demo data (`ui.demo`) at 21:30:
the app's real layout, redrawn in a browser with Roboto instead of the TV's font.

- Android's design (one since 2026-11-28): live cards or art cards on Start, overviews, details, the full-screen music
  player, the console scene, rooms and controls, search and profile; the fairy flies over every page.
- Ansehen (Jellyfin with Navi's own player, Live-TV: the programme guide of Swisscom's Wingo TV or blue TV app, OK opens
  the channel there, and a TV box as a source the TV switches to, the TV's apps),
  Musik (Spotify, plays on the TV), Spielen (consoles, the TV's inputs over IP Control, recently played), Zuhause (Home
  Assistant), Einstellungen (Android's nine categories), the setup wizard and the phone page.
- Standalone (owner 2026-11-27): every service directly from this app (`src/Navi.Core`: Home Assistant, Jellyfin,
  Spotify, PlayStation, Nintendo, Samsung IP Control — Android's plugins translated with their tests); no connection
  with the Android box. PlayStation and Nintendo are unofficial: they use the PlayStation App's and the Nintendo Store
  app's own sign-in, not a public interface, may stop working at any time, and their use may be against the providers'
  terms: use them at your own risk. Navi is not affiliated with or endorsed by Sony, Nintendo, Microsoft, Samsung,
  Swisscom, Spotify, Jellyfin or Home Assistant; the console pictures show no brand logos.
- Its own control API and MCP on every TV (`https://<TV>:8770`, served by Navi's background service): pairing with
  „Zulassen“ on the TV, REST and MCP with the Android app's names, the phone setup page with a QR code on the TV
  (Einstellungen → Allgemein → „Am Handy einrichten“). See `docs/api.md`.
- Diagnostics (developer server :8765, only in a Navi built by `scripts/deploy.sh` or the preview, and only with that
  Mac's developer token): `GET /diag`, `/scene` (+ `tools/shot.py` for reconstructed screenshots), `/perf`,
  `/key/<name>` to drive the UI; the Leistungsanzeige (Einstellungen → System → Entwicklung).

## Develop on a Mac

All tools live in the repo's git-ignored `.tools/` folder, nothing is installed system-wide or into the home folder;
deleting `.tools/` removes everything. Downloads are pinned to exact versions and checked by SHA-256.

```
scripts/setup.sh                                  # once: .NET SDK 8, sdb 2.2.91, Roboto (≈ 0.7 GB in .tools/)
. scripts/env.sh                                  # in a shell: use the repo's dotnet and sdb
scripts/check.sh                                  # every change: texts, design, shaders, Release tpk, preview, CoreCheck, ApiCheck (≈ 2 min)
dotnet run --project tests/CoreCheck -c Release   # Navi.Core on the Mac
dotnet run --project tests/ApiCheck -c Release    # the API (TLS, pairing, REST, MCP, phone page) on the Mac
scripts/doctor.sh [tv-ip]                         # what is missing: tools, certificate, TV, developer mode, sdb, Navi
scripts/cert.sh [tv-ip]                           # the Samsung certificate for a TV (Samsung login in the browser)
scripts/deploy.sh [tv-ip]                         # build, sign, install, start, show measurements and the API's health
python3 -I tools/plugin_setup.py status|show|set|check   # a TV's services from the Mac, as the phone page (values never on the command line)
scripts/preview.sh start|key|shot|stop            # the UI app on this Mac without a TV (below: Preview on the Mac)
python3 -I tools/i18n_sync.py [--check]           # the Android app's texts → src/Navi/res/i18n/<lang>.json
python3 -I tools/design_sync.py [--check]         # the Android app's designs → res/designs/<id>, their pages baked per mode (sips); consoles, weather
python3 -I tools/assets/gen.py [--only icons]     # bake sprites, icons, the design's shapes, the glass copy (Chrome/sips; only changed inputs)
python3 -I tools/glsl_check.py                    # the app's DALi shaders compiled as GLSL ES 1.00 (WebGL in headless Chrome)
python3 -I tools/fonts.py                         # Roboto (pinned release, SHA-256) → src/Navi/res/fonts (in the repo already)
python3 -I tools/reference_shots.py all           # Android's reference shots replayed in the preview, side by side (below)
NAVI_PREVIEW_PORT=8799 python3 -I tools/measure.py preview   # the TV round's measurements (docs/measure.md), here on the preview
```

The tools that read the Android app (`i18n_sync.py`, `design_sync.py`, `gen.py`'s icons) find `NaviAndroidTV` next to
the main checkout, also from a worktree; another path is their last argument. Building and installing never need it:
the generated texts and the design are in the repo, and `scripts/check.sh` skips its two Android steps (and the shaders
step without Google Chrome) with a note when they are missing.

- **Needs on the Mac:** curl/unzip/shasum (built in), Rosetta 2 on Apple Silicon (Samsung ships `sdb` for macOS as
  x86_64 only; `softwareupdate --install-rosetta`), Google Chrome for `tools/shot.py` and `tools/assets/gen.py`. Not
  Docker: the build would work in a container, but `sdb` would need x86 emulation there too and the screen
  reconstruction its own Chromium.
- **What is where:** `.tools/dotnet` (.NET SDK 8.0.428 from Microsoft's `dotnet-install.sh`), `.tools/nuget`
  (NuGet packages incl. `Tizen.NET.Sdk/1.2.1`), `.tools/home` (dotnet's settings; `scripts/env.sh` gives dotnet this
  as its home so NuGet writes nothing to `~`), `.tools/sdb/sdb`, `.tools/Roboto.ttf`.
- **Outside the repo on purpose:** the Samsung signing certificates in `~/.config/navi-tizen/` (secret; created with
  `scripts/cert.sh` → `tools/samsung_cert.py`, see `docs/setup.md`; back them up — every update needs the same author
  certificate), `tv.env` there (`TV=<ip>`: the TV the scripts use without an argument) and `dev_token` (secret, mode
  600: the developer token `scripts/deploy.sh` makes once per Mac and builds into the TV's Navi as its SHA-256; the
  developer server answers only requests that carry it as `X-Navi-Dev-Token`, and a build without one — e.g. a
  friend's release — has no developer server at all).
- **TVs:** developer mode with the Mac's IP as host PC (`docs/setup.md`). Install on a TV only when its owner says so.

### Preview on the Mac

There is no Tizen TV emulator for Apple Silicon. `scripts/preview.sh` runs the real UI app (`src/Navi`, unchanged) on
the Mac instead: `tools/preview` compiles it for .NET 8 against a stand-in for TizenFX API 5 and serves the app's own
developer routes on 127.0.0.1:8765, so screenshots and keys work exactly as against a TV. Like a TV's, the preview's
server answers only with its developer token (`build/preview/dev_token`, made by `preview.sh`); the repo's tools send
it, and by hand `navi_dev_curl` (from `scripts/env.sh`) reads it from the file — never put it on a command line.

```
scripts/preview.sh start [--fresh]        # build, check the stand-in against API 5, start in the background
scripts/preview.sh key right right ok     # keys through /key (DALi names such as XF86Back, or left/right/up/down/ok/back)
scripts/preview.sh shot out.png           # a screenshot: tools/shot.py against the preview
scripts/preview.sh launch | away          # Navi to the front again (as from Smart Hub) | another app in front (pause)
scripts/preview.sh status | log | stop
. scripts/env.sh; D=build/preview/dev_token     # navi_dev_curl = curl with the token's header from the file
navi_dev_curl $D -X POST 127.0.0.1:8765/config -d '{"ui":{"startStyle":"design"}}'  # this TV's settings, deep-merged: the app follows at once
navi_dev_curl $D -X POST 127.0.0.1:8765/navigate -d '{"screen":"settings","category":"general"}'   # the API's navigate ({"home":true},
                                          # {"back":true}): the reference shots' steps
navi_dev_curl $D -X POST 127.0.0.1:8765/pointer -d '{"action":"click","x":750,"y":850}'   # the mouse (move, down, up, click, wheel)
navi_dev_curl $D -X POST 127.0.0.1:8765/say -d '{"text":"Hallo","seconds":6}'      # the fairy's message as the API hands it over
navi_dev_curl $D -X POST 127.0.0.1:8765/pair-test -d '{"name":"Home Assistant"}'   # a pairing request and its prompt (no service here)
navi_dev_curl $D -X POST 127.0.0.1:8765/command -d '{"cmd":"play","args":{"item":"m9"}}'   # a service command as the UI answers it
navi_dev_curl $D -X POST 127.0.0.1:8765/play-test -d '{"itemId":"demo:movie"}'     # the player on the demo library (no video drawn)
```

- **What it is:** DALi's behaviour where the app can see it: a retained scene graph whose getters return the event-side
  values (an animation's target from the moment it plays, so `/scene` shows end states like a TV), animations with
  DALi's alpha functions and end actions, Ecore timers, one UI thread with Tizen's synchronisation context, size
  negotiation (a label without a size takes its text's natural size). Text is measured with Roboto (`.tools/Roboto.ttf`,
  the font `tools/shot.py` draws with), so layout and rendering agree. The app's folder is
  `build/preview/apps/ch.pburkhalter.navi` (git-ignored): `res/` links to `src/Navi/res`, `data/` and `cache/` start
  empty (`--fresh` empties them again), so nothing is configured. System language: `NAVI_PREVIEW_LOCALE` (default de_DE).
  Port: `NAVI_PREVIEW_PORT` (default 8765) for every `preview.sh` command, so previews of several worktrees run at once.
  Time of day: `NAVI_CLOCK=21:30 scripts/preview.sh start` (or an ISO date-time) pins Navi's clock for the greeting
  and the header's clock, like the Android reference shots' evening (Navi.Core's `Util/Clock`).
- **What it is not:** not pixel-exact (the picture is `tools/shot.py`'s reconstruction: Roboto instead of the TV's font,
  the browser's blending), no sound, no video, no JPEG decoding, no background service (no API on 8770, no phone
  page), no TV interfaces (IP Control, the TV's API on 8001). Installed apps are a fixed, neutral list without icons.
- **Safe by construction:** the app runs in a macOS sandbox (`sandbox-exec`, part of macOS) that allows network
  connections to this Mac only, so configured service addresses and the TVs stay out of reach whatever a key
  starts. Never put tokens into `build/preview`.
- **API 5 only:** `tools/preview/SurfaceCheck` compares every public member of the stand-in with the API 5 reference
  assemblies on each build and fails on a difference: code that runs in the preview also compiles for the TV.

### The Android reference shots

`build/android-ref` holds 281 shots of the Android app with demo data (German, the autumn night) and a
manifest of how each was reached. `tools/reference_shots.py` replays every one in the preview and compares:

```
python3 -I tools/reference_shots.py shoot [--only 'home/*'] [--force]   # the preview's shots (port 8801, ≈ 30 min)
python3 -I tools/reference_shots.py compare                                  # contact sheets and build/reference/index.html
```

It pins the preview's clock to the evening each shot was taken, applies the shot's config, replays its steps on the
developer server (navigate, config, keys, play, the fairy's message, a pairing request) and draws the shot with
`tools/shot.py`; shots of what a Samsung TV has not (the box's permission, home app and Menu key steps, sharing the APK,
HWUI's redrawn areas, the player's speed) and the old design's (gone since 2026-11-28; its player's stay) are left out. `tools/reference_notes.json` says why a shot differs (platform,
data, font, preview, gap); `build/reference/index.html` shows Android | Tizen | difference for every shot.

## Licence

All of the repository, code and media (pictures, sounds and the song „Waldlicht“), is under the MIT licence
([`LICENSE`](LICENSE), owner 2026-11-28, like the Android app). The weather pictures were generated with an image
model; their provenance is embedded in the originals (NaviAndroidTV, `art/weather/*.png`). Shipped
third-party parts: the icons are Material Symbols by Google (Apache License 2.0) and the font is Roboto (SIL Open Font
License 1.1); [`NOTICE.md`](NOTICE.md) lists them with what is not shipped and the trademarks. Their licence texts
are in the tpk (`res/licenses/navi.txt`, `res/fonts/OFL.txt`) and listed under Einstellungen → System → Open Source.
