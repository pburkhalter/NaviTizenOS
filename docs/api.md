# Navi on Samsung TVs: control API and MCP

Each Samsung TV with Navi runs its own HTTPS server (port **8770**) in Navi's background service
(`ch.pburkhalter.navi.service`, same package as the app). It serves a REST API (`/api/v1/…`), an MCP endpoint (`/mcp`,
Streamable HTTP, JSON answers) with the same functions, and the phone setup page (`/setup`). The names and JSON shapes
follow the Android app's API (NaviAndroidTV `docs/api.md`) wherever the feature exists on a Samsung TV; Tizen and
Android are independent and complete, neither needs the other.

- Addresses: `https://<TV>:8770` (e.g. `https://192.168.1.30:8770`), shown on the TV
  under Einstellungen → System. Config `api.url` (only on the TV or in `config.json`, never over the API) replaces it,
  e.g. with a reverse proxy; `api.port` changes the port (not 8765).
- Port 8765 is the UI app's **developer** server (`LocalServer`: `/diag`, `/scene`, `/plugins`, …): only in a build
  with a developer token (`scripts/deploy.sh`), every request with that token as `X-Navi-Dev-Token`, from the developer
  Mac or the TV itself, never with an `Origin`. It is not part of the API.

## When it answers

Samsung TVs end every app, services included, in standby and never start a third-party service at power-on. The UI app
starts the service on every launch and every return to the front (Samsung App Booting brings the UI back after
power-on when Navi was in front at power-off). From then on the API answers until the TV goes into standby, also when
the UI app was closed or sits behind another app. Before Navi has been opened once after power-on there is no API.

## TLS

The service creates an EC P-256 key with a self-signed certificate ("CN=Navi TV", 20 years) once, in the package's
data folder (`api_tls.pfx`, private to Navi; `api_tls.cer`, the public part). `GET /api/v1/health`, the pairing answer
and Einstellungen → System show its SHA-256 fingerprint (`tlsSha256`, `AB:CD:…`); clients pin it. TLS 1.2 on Tizen 5.0
(.NET Core 2.1), TLS 1.2/1.3 by the platform's choice on newer TVs. Plain HTTP is never served (if the certificate
cannot be made, the API stays off and `service.json` says why).

## Authentication and pairing

- `Authorization: Bearer <token>`: a paired client's token, or the **admin token** (secret `api`). Tokens are 256-bit
  random, stored only as SHA-256 (`api.clients` and `api` in `secrets.json`; Android keeps its admin token itself),
  compared in constant time; clients are revocable one by one under Einstellungen → Dienste & Zugänge.
- Open: `GET /api/v1/health`, the pairing requests (while REST is on), `/setup` (PIN from the TV) and
  `/callback/<plugin>` (OAuth redirects; the plugin checks its own state). **No loopback exemption** (other apps on the
  TV would get in) and no IP allow-list (Android's `api.allow` has no counterpart).
- What a caller may do (`ApiStore`, Android's `Access.kt`): everything below with either token, except
  `PUT /api/v1/secrets/…` and the clients routes (`/api/v1/clients`), which need the admin token (`403` otherwise: a
  paired client could otherwise plant an admin token or mint itself tokens that outlive its revocation, swap a
  service's token or revoke other clients). Services are set up on the phone page or with `navi_setup_input`; a
  paired client's `navi_setup_input` (and `POST /api/v1/setup/input`) may not set a secret field or input, an address
  field or a plugin's protected key: `403` / tool error "'<plugin>.<key>' can only be set with the admin token or on
  the phone setup page" (security review 2026-11-28: a client could otherwise move a service's token-bearing traffic;
  Android the same); a key the plugin does not offer is `400` "unknown key '<k>' for <plugin>".
- A request with an `Origin` that is not its own host (a page of another site, DNS rebinding) is refused before any
  token: `403` "cross-origin request refused" (REST, MCP and uploads; Android the same).
- Every argument of the routes and tools that Android checks in one place is checked before anything runs
  (`Api/ApiArgs.cs`, the same for REST bodies, query parameters and MCP arguments): types, ranges, lengths, the allowed
  names; unknown arguments are refused (`400`). Numbers and booleans may also come as text (`"30"`, `"true"`: Home
  Assistant's templates write them so).
- Where tokens are sent never changes over `PATCH /api/v1/config` (`403`): `api.*` and each plugin's protected keys
  (`IPlugin.ProtectedKeys`: its address fields such as `plugins.jellyfin.url`, `plugins.homeassistant.url`,
  `plugins.samsungtv.host`, and certificate pins and ports such as `wsCertSha256`,
  `ipCertSha256`, `ipPort`, `certSha256`), also not by removing or replacing `plugins` or a plugin's section. They change
  on the TV or on the phone page (or `navi_setup_input` with the admin token); a new address there removes that
  plugin's tokens.

```sh
B=https://192.168.1.31:8770
curl -sk -X POST $B/api/v1/pair -H 'Content-Type: application/json' -d '{"name":"Home Assistant"}'
# → {"id":"…","code":"4821","expiresIn":120}; while Navi is in front (no video) the TV asks at once, else when Navi is
#   next opened — an unauthenticated request never raises Navi over another app or a film (Android's rule):
#   "„Home Assistant“ (192.168.0.5) möchte Navi steuern." with the code, Zulassen / Ablehnen (Zulassen has the focus
#   first, like Android; Back = Ablehnen)
curl -sk $B/api/v1/pair/<id>      # poll: pending → once {"status":"approved","token":"…","tlsSha256":"AB:CD:…"}
                                  # or "denied" / "expired" (2 minutes); the token is handed out exactly once
```

(`-k` only for this first contact; from then on a client pins `tlsSha256`, the SHA-256 of the certificate's DER bytes,
as Navi.Core's `Http.Send(pin:)` does for a LAN device.)

**Provisioning without the TV prompt (developer only):** `. scripts/env.sh; navi_dev_curl "$NAVI_DEV_TOKEN" -s -X POST
http://<TV>:8765/api-token -d '{"name":"My agent"}'` from the developer Mac (the TV's developer-mode host IP, with the
developer token `scripts/deploy.sh` built in; refused from loopback) returns `{"ok":true,"token":"…"}`, like the
Android box's AdminReceiver over adb. Pipe it into a secret store, do not print it. The admin token comes the same way:
`navi_dev_curl "$NAVI_DEV_TOKEN" -s -X POST http://<TV>:8765/admin-token` → `{"ok":true,"token":"…"}` (Android: adb);
a new one replaces the old, only its SHA-256 is kept.

**Clients with the admin token** (no TV prompt; listed and revocable on the TV like a paired client; at most 50):

```sh
curl -sk -X POST $B/api/v1/clients -H "Authorization: Bearer $ADMIN" -d '{"name":"Home Assistant"}'
# → {"ok":true,"id":"QG1QQdol4gkr","name":"Home Assistant","token":"…"}   (the token is shown this once)
curl -sk $B/api/v1/clients -H "Authorization: Bearer $ADMIN"            # → {"clients":[{"id","name","created"}]}
curl -sk -X DELETE $B/api/v1/clients/QG1QQdol4gkr -H "Authorization: Bearer $ADMIN"   # 404 when unknown
```

`name`: 1–40 characters without control characters. **Secrets with the admin token:** `PUT /api/v1/secrets/<name>`
with the value as the body (text, or `{"value":"…"}`; empty removes it): `api` (the admin token itself, stored as its
hash) or a secret a plugin declares (`jellyfin.token`, `homeassistant.token`, …); another name is `404
{"error":"unknown secret"}`.

## Switching the API off

Einstellungen → Dienste & Zugänge → Steuerung von aussen has two switches (config `api.rest` and `api.mcp`, default
`true`; the rows come with the settings page, P17), applied from the next request on (`Api/ApiSwitch.cs`):

| Off | What stops | Answer |
|---|---|---|
| „REST-API“ (`api.rest`) | every `/api/…` route except health: pairing (`/api/v1/pair…`), the tools' REST twins (`/api/v1/tools/<name>`), `/api/v1/config` | `403 {"ok":false,"error":"<text>","code":"disabled"}` |
| „MCP für KI-Agenten“ (`api.mcp`) | `/mcp` | each request in the POST (one or a batch): a JSON-RPC error with its id, HTTP `200`: `{"jsonrpc":"2.0","id":1,"error":{"code":-32003,"message":"<text>","data":{"code":"disabled"}}}`; a POST with no request in it (notifications only, no JSON-RPC): `403` with the same error and `"id":null`; `GET /mcp`: the REST answer |

- The switch is checked before any token, so every caller gets the same answer, the admin token included: a
  switched-off API is never switched back on through itself (`api.*` is a protected key; MCP has no config tool). The
  way back is the TV (or `config.json` on the developer route).
- `code` (REST) and `error.data.code` (MCP) are stable for clients; the text is in the TV's UI language, for the person
  who wonders why a command stopped („Die REST-API ist in Navi ausgeschaltet (Einstellungen → Dienste & Zugänge →
  Steuerung von aussen).“).
- Always on, whatever the switches say: `GET /api/v1/health` (it says which part is on, so a client tells "switched
  off" from "offline"), the phone setup page `/setup` and the plugins' login callbacks (`/callback/<plugin>`).
- The tools' REST twins follow REST, not MCP: with MCP off and REST on, `POST /api/v1/tools/<name>` still runs.
- Paired client tokens stay while a part is off; they work again as soon as it is switched on.

```sh
curl -sk $B/api/v1/health         # → {"ok":true,"version":"…","rest":false,"mcp":true,"tls":true,"tlsSha256":"…","app":"navi-tizen"}
curl -sk $B/api/v1/state -H "Authorization: Bearer $T"
# → 403 {"ok":false,"error":"Die REST-API ist in Navi ausgeschaltet (…).","code":"disabled"}
```

## Limits

One request per connection; at most 8 connections at a time (a ninth is dropped); 8 KB of headers (431; also a line
over 8 KB or more than 100 headers), 64 KB of body (413), bodies only with `Content-Length` (411 for chunked); uploads
(`PUT /setup/music`, `/api/v1/music`, `/setup/weather/<id>`, `/api/v1/weather/<id>`, like Android)
up to 25 MB (a weather picture 10 MB: 413 `{"ok":false,"error":"picture larger than 10 MB"}`), authorized from their
headers before the body is read (the phone page's session, else REST on and a token; `Expect: 100-continue` is
answered), the body streamed into a file of the data folder's `uploads/` within 3 minutes; 10 s for
the TLS handshake and one 10 s deadline for the whole request, however its bytes trickle in; the answer taken within
15 s plus its size at 64 KB/s (a peer that stops reading is closed); 60 requests per 10 s per client address (429);
after 20 failed logins in a minute an address gets 429 for the rest of the minute (health and the setup page stay
open). At most 3 open pairing requests, one per address every 5 s, six per 10 minutes in all; five wrong setup PINs
close the setup. A weather picture over 8000 px a side is refused by its header before it is stored (`400` "Not a JPEG
or PNG picture (at most 10 MB).", Android's rule; a large one is fine: the card decodes it at its own size, where
Android scales it at save); an own music file must start like an audio file (`400` "Not an audio file (MP3,
M4A/AAC, Ogg, FLAC or WAV)."; the phone page „Keine Audiodatei …“). A phone page POST or PUT (`/setup…`) whose
`Origin` is not the page's own, or without an `Origin` whose `Sec-Fetch-Site` is not `same-origin`/`none`, is a
cross-site request: `403` with the page „Diese Anfrage kam von einer anderen Seite und wurde abgelehnt.“ (uploads
before their body is read; a request with neither header passes, the session cookie is SameSite=Lax too).

## REST v1

Errors: `{"ok":false,"error":"…"}` (the text is meant for a person or a model) with 400 (bad input: the text says what
is allowed), 401 (`{"error":"unauthorized"}`), 403 (a protected config key, an admin route, or `"code":"disabled"`),
404 (nothing found; an unknown path is `{"error":"not found","see":"docs/api.md"}`), 409 (not possible now: Navi not in
front, no library set up, too many clients), 429, 502 (a device or service did not answer), 503 (still starting).
Empty text arguments are refused before anything runs (`"app missing"`, `"target missing"`, `"keys missing"`: Android
the same since the review of 2026-11-28). Successful actions
answer `{"ok":true,"message":"…"}`. `POST /api/v1/tools/<name>` always answers `200`, a failure as
`{"ok":false,"error"}` (Android's rule).

| Method | Path | Body | Does |
|---|---|---|---|
| GET | `/api/v1/health` | – | `{"ok":true,"version","rest","mcp","tls","tlsSha256","app":"navi-tizen"}` (open and always on; `rest`/`mcp`: the switches) |
| GET | `/api/v1/state` | – | `visible` (Navi in front), `running`, `screen`, `focused` (the focused item's description, current after every key and focus move and when data changes it — Android's contentDescription where the item keeps one: the pages' items, the live cards and their controls, the now-playing card — else its first text), `player` (short, see Player), `tv` (`power`, `input`, `volume`, `muted`: at most 5 s old, waited for at most 1.5 s), `version`, `platform:"tizen"`, `plugins` (name, ready, status) |
| GET | `/api/v1/apps` | – | the apps people open: `[{"package":<Tizen app id>,"label","page","hidden"}]` — the Apps page's apps first in its order (`page`: true; the live TV app as „Live-TV“), its hidden ones (`hidden`: true), then the others (Android 1f2ae65); a launch through `/launch` counts for the page's „Zuletzt geöffnet“ |
| POST | `/api/v1/launch` | `{"app":"Netflix"}` | starts an app (app id, name or part of it; `package` is taken as `app`; empty: `400` "app missing") |
| POST | `/api/v1/navigate` | `{"screen":"series","view":"poster"}` | Navi to the front on a screen, a view, a settings category, an item's details; Back; Start (see Navigation) |
| POST | `/api/v1/omni` | `{"kind":"music","query":"Self Control"}` | shows a title in the foreground, `play:true` opens its player (see Omni) |
| POST | `/api/v1/keys` | `{"keys":["down","ok"]}` | keys of the remote in Navi while it is in front (see Keys) |
| POST | `/api/v1/play` | `{"continue":true}` | plays from the media library in Navi's player (see Playback) |
| GET / POST | `/api/v1/player` | – / `{"action":"pause"}` | the player's state / a command (see Player) |
| POST | `/api/v1/fairy/say` | `{"text":"Die Wäsche ist fertig","seconds":8,"front":false}` | the fairy's bubble (`text`: else `400` "text missing"; `seconds` 1–60, default 6, else `400` "seconds: 1 to 60", as the tool; `front` also as text, any case). Samsung TVs have no overlays over other apps: shown only while Navi is in front (then without raising anything); otherwise 409 "not in front", or with `"front":true` Navi opens first |
| GET | `/api/v1/library?kind=&query=&genre=&unplayed=&resumable=&sort=&reversed=&year=&limit=` | – | searches and lists the media library: `{total, items}` (see Library) |
| GET | `/api/v1/library/genres?kind=` | – | the library's genres `{genres: [{id, name}]}` (see Library) |
| GET | `/api/v1/library/continue?limit=` | – | the „Weiterschauen“ list (see Library) |
| GET | `/api/v1/library/item/<itemId>` | – | an item's details; a series with its seasons and next-up episode (see Library) |
| POST | `/api/v1/library/item/<itemId>/played` | `{"played": true}` | marks it watched or not (a season or series: all its episodes) (see Library) |
| POST | `/api/v1/library/item/<itemId>/favorite` | `{"favorite": true}` | puts it on the list („Merken“) or takes it off (see Library) |
| GET | `/api/v1/requests` | – | the active profile's requests and reported problems at the request service (H2, Seerr): `{requests, issues}` (see Requests) |
| POST | `/api/v1/requests` | `{"query":"Dune"}`, `{"tmdbId":1399,"kind":"series","seasons":[3]}` | requests a title the library lacks (see Requests) |
| GET | `/api/v1/notifications` | `?profile=<id>` (optional) | the bell's list of a profile (the active one): problems and titles now available, as the TV last polled (see Notifications) |
| DELETE | `/api/v1/notifications` | `?profile=<id>` (optional) | „Alle löschen“: the profile's titles go (problems stay); the list after it with `cleared` |
| POST | `/api/v1/tv/source` | `{"target":"ps5"}` | in Android's order: the box's names (`box`, `tv-box`, `tvbox`, `kabelbox`, `wingo`, `navi`, `live`, `livetv`: the first source of category live, the TV box) → a source's id, name or short name → a source whose name contains the text (3 letters or more) → `HDMI1`…`HDMI4`, `TV`; through this TV's IP Control (its wake device first). Navi in front steps aside. Unknown: `400` „No source '<t>'. Possible: box, <ids>, HDMI1-4, TV“ |
| POST | `/api/v1/tv/keys` | `{"keys":["KEY_VOLUP","WAIT:300"]}` | Samsung remote keys (`KEY_…`, `WAIT:<ms>`, 1–20; `keys` a list or `key` one): `400` "keys missing", "at most 20 keys", "Not a Samsung key: <k>", "keys: a list of key names" |
| POST | `/api/v1/tv/power` | `{"on":false}` | the TV on or to standby (see TV) |
| POST | `/api/v1/tv/volume` | `{"step":-2}` | exactly one of `level` (0–100), `step` (±1–20), `mute` (see TV) |
| GET | `/api/v1/tv/state` | – | `{"power","input","volume","muted"}`, each null when unknown (see TV) |
| GET / POST | `/api/v1/clients` | – / `{"name":"Home Assistant"}` | admin token only: the paired clients / a new client token without the TV prompt (see Authentication) |
| DELETE | `/api/v1/clients/<id>` | – | admin token only: removes a client (its token stops working at once) |
| GET | `/api/v1/profiles` | – | the profiles (I1): `id`, `name` (the library's user name), `displayName` (the person's name in Navi), `active`, `pin`, `guest`; `ask` (Navi asks at a start) |
| POST | `/api/v1/profiles/active` | `{"id":"…"}` | makes a profile active (admin token only: it passes the PIN; `403` else, `404` unknown, `400` a malformed id or another key). Tizen: the UI switches it when it runs (its pages ask anew; UI request `profile`), else the service does |
| GET | `/api/v1/home` | – | Zuhause (this TV's config `home.weather`/`home.favorites`/`home.scenes`): `ready`, `weather` (`entity`, `label`, `display`, `active`, `available`, `canActivate`, `value`; null without one), `favorites` (the same fields; the states as the pages know them, the rest asked), `scenes` (`label`, `icon`); Tizen adds `message` when not ready. Since 2026-11-28 no `tiles` (owner: no Zuhause tiles, Android ebf7e69) |
| POST | `/api/v1/home/activate` | `{"entity":"light.x"}` | switches an entity like OK on its control (the pages show it at once; `400` "entity missing" or the id rule's text). Product behaviour, as on Android: a client may activate or toggle **every actionable Home Assistant entity** (lights, switches, covers, scripts, scenes, buttons …), not only the chosen tiles |
| POST | `/api/v1/home/scene` | `{"name":"Moodlight"}` | runs a Zuhause scene (label in any case, or entity id; `400` "name missing"). A scene's action is checked in one place, the home plugin (`IHomeControl.SceneProblem`, Android's `HaServices.scene`): only a scene-like entity (`scene`, `script`, `automation`, `button`, `input_button`, `input_boolean`, `light`, `switch`) with "" (its natural service: `turn_on`, `trigger`, `press`, `toggle`) or a service of its own domain (`scene.turn_on`, `script.turn_on`, `automation.trigger`, `button.press`, `input_button.press`, `turn_on`/`turn_off`/`toggle` of the other three); anything else is refused before Home Assistant is called („… ist keine Szene, die Navi auslösen darf“) |
| GET | `/api/v1/music[?shelves=0]` | – | of the service that plays, else the first ready one: `ready`, `service`, `nowPlaying` (`title`, `artist`, `image`, `playing`, `progressMs`, `durationMs`, `device`, `deviceId`), `shelves` (`title`, `items`: `id`, `title`, `subtitle`, `image`, `uri`, `context`), `devices`; not ready: `status` |
| GET | `/api/v1/music/devices` | – | Connect devices (`id`, `name`, `type`, `active`) |
| GET | `/api/v1/music/speakers` | – | the home's speakers (owner 2026-11-29; Home Assistant's Sonos and their groups, the demo's with `ui.demo`): `id`, `name`, `group` (`members` when it is one), `available`, `playing` (a group: any member), `title`, `artist`, `album` (a group: the member that plays), `volume` (a group or speakers playing together: the quietest one's), `grouped` (who plays together, the leader first); empty without a ready home |
| POST | `/api/v1/music/speakers` | `{"speaker":"media_player.x","action":"send","volume":…,"members":[…],"uri":…}` | `send` plays `uri` (a music service's uri) or what plays now in Navi's music — its album or playlist, else the track; with nothing playing what played last — on the speaker through the home (its share link) and pauses Navi's own playback; `play`, `pause`, `toggle`, `next`, `previous`; `volume` (0–100; a group sets every member); `group` (`members` play with it, only single speakers); `ungroup`. `404` an unknown speaker or member, `400` "speaker missing", "action: one of …", "volume: 0 to 100", "members missing", "uri only with send" |
| POST | `/api/v1/music/play` | `{"uri","context","title","device","service"}` | plays an item (on `device`, else the service's choice; `service`: a music plugin's id, default the one that plays, else the first ready) |
| POST | `/api/v1/music/control` / `transfer` | `{"action":"pause","service":…}` / `{"device":…,"service":…}` | `toggle`, `play`, `pause`, `next`, `previous` (anything else 400) / playback to a Connect device; `service` as for play |
| GET | `/api/v1/games/recent[?source=ps5]` | – | recently played on that source's accounts (every account without it; the pages' data, the accounts asked at most every 5 min): `titles` (`name`, `image`, `playing`, `lastPlayed`, `minutes`), `hint` when an account is not connected, `error` when one failed |
| GET | `/api/v1/tv/guide?from=<epoch ms>&hours=<1..6>` | – | the live TV guide in Android's format (`from`, `to`, `last` — the channel watched last, absent when unknown; on Tizen the one Navi handed to the app —, `channels[]`: `id`, `number`, `name`, `logo`, `programs[]`: `title`, `start`, `end`, `subtitle`, and Tizen's `id` — the broadcast's page in the app); only with a ready live TV plugin (Swisscom TV's: the Wingo TV or blue TV app on the TV, since 2026-11-28; the demo's with `ui.demo`), else `400` with the plugin's reason („Wingo TV app not installed“) or that live TV is a source; arguments: `400` "hours: 1 to 6", "hours: a whole number", "from: a whole number" |
| GET | `/api/v1/tv/channels` | – | Tizen alias of the tool `navi_tv_channels` (now/next per channel) |
| POST | `/api/v1/tv/channel` | `{"channel":"SRF 1"}` | Tizen alias of `navi_tv_channel`: name, lineup number or `id:<id>`; opens the running broadcast's page in Swisscom TV's app while it is not running (its deep link works only when it starts); a running app comes up as it was |
| POST | `/api/v1/tv/live` | `{"action":"live"}` | Tizen alias of `navi_tv_live`: `live` opens Swisscom TV's app as it was; without it, the TV goes to the first live source (the TV box) |
| GET | `/api/v1/setup` | – | the phone page's steps per service (as `navi_setup_list`) |
| POST | `/api/v1/setup/input` | `{"plugin":"spotify","key":"clientId","value":"…"}` | a setup value (as `navi_setup_input`; only keys the service offers, else `400` "unknown key '<k>' for <plugin>"; secret fields and inputs, address fields and protected keys only with the admin token, see Authentication; "plugin missing", "key missing", "value: at most 4096 characters") |
| PUT | `/api/v1/music` | the audio file's bytes, header `X-Name` (URL-encoded) | own background music for Start instead of „Waldlicht“ (as the phone page's upload; its name in `sound.musicName`, `music` without the header); an audio file by its first bytes, else `400` "Not an audio file (MP3, M4A/AAC, Ogg, FLAC or WAV)." |
| GET | `/api/v1/weather` | – | Start's weather pictures (owner 2026-11-28): `{"ok":true,"ids":[16 ids],"own":[ids with an own picture]}`; ids `day-<condition>` / `night-<condition>`, conditions `clear`, `partly-cloudy`, `cloudy`, `fog`, `rain`, `sleet`, `snow`, `thunder` |
| PUT | `/api/v1/weather/<id>` | JPEG/PNG bytes (≤ 10 MB) | an own picture for that id (the others stay the default): „Own weather picture <id> saved.“; `400` for an unknown id („Unknown weather picture '<id>'. Ids: …“) or a body that is no JPEG/PNG by its first bytes („Not a JPEG or PNG picture (at most 10 MB).“) or over 8000 px a side (the same text). The service tells the UI at once (MessagePort, Navi is not raised); a UI that did not run reads the folder when Start shows |
| DELETE | `/api/v1/weather` / `/api/v1/weather/<id>` | – | every own picture („Default weather pictures in use.“) / that one („Weather picture <id> is the default again.“) |
| GET | `/api/v1/config` | – | this TV's whole config (no secrets) |
| PATCH/POST | `/api/v1/config` | JSON patch | deep merge, `null` removes; **403** for `api.*` and the plugins' protected keys (see Authentication); **400** for `version`, a `start` list that names anything but Start's pages (Android's check and texts: „'<k>' is not a page Start can show …“) and `home.scenes` that is no list ("home.scenes: must be a list of scenes"), an entry that is no object ("home.scenes[<i>]: must be an object with label and entity") or has no entity ("home.scenes[<i>]: entity missing"), or an action the home plugin does not allow ("home.scenes[<i>]: '<action>' is not a scene action for '<entity>'", see `/home/scene`) |
| PUT | `/api/v1/secrets/<name>` | value | admin token only: `api` or a plugin secret (see Authentication) |
| POST | `/api/v1/tools/<name>` | arguments | runs any MCP tool: `{"ok":true,"result":…}` |

Not on Samsung TVs: `/api/v1/image` (the box's proxy for weak clients).

```sh
T=…   # a paired token
curl -sk -X POST $B/api/v1/fairy/say -H "Authorization: Bearer $T" -d '{"text":"Die Wäsche ist fertig","front":true}'
curl -sk -X POST $B/api/v1/tv/source -H "Authorization: Bearer $T" -d '{"target":"ps5"}'
curl -sk "$B/api/v1/tv/guide?hours=2" -H "Authorization: Bearer $T"
```

### Navigation (`POST /api/v1/navigate`)

`screen` is a destination of the navigation model (Android's docs/navigation.md): the pages `start`, `watch`, `music`,
`play`, `apps` (the Apps page, Android 1f2ae65), `home`, `settings` and Ansehen's sections `for_you`, `live`, `movies`, `series`, `requests` (while the request service is ready; a section opens Ansehen
with it chosen). A
destination that does not exist on this TV (`live` without live TV here, `movies`/`series` without a media library,
anything in `ui.navHide` or Ansehen with all of its sections hidden; Start and Einstellungen cannot be hidden) answers
`400`. The subpages `phone` (the QR code for the phone page) and `setup:<plugin>` (a
plugin with a setup flow on the TV: Jellyfin, Spotify, PlayStation, Nintendo, Samsung TV) are not
destinations; they open with a Back chip. Android's `share` (its APK for another box) has no counterpart. Navi comes to
the front for it (it starts when it does not run).

Besides `screen` (default `start`), one of:

| Body | Does |
|---|---|
| `{"screen":"movies"\|"series","view":"poster"\|"wide"\|"list"\|"compact"}` | keeps the look as the active profile's look of that library (`ProfilePreferences.SelectView`: on the library's server with the profile's other settings, else this TV's `watch.views.<library>.view`; like its Darstellung panel) and opens its „Alle“ overview in it |
| `{"screen":"home","view":"overview"\|"all"}` | Zuhause: Übersicht or Alle Geräte |
| `{"screen":"settings","category":"…"}` | Einstellungen at a category: `general`, `look`, `sounds`, `watch`, `music`, `sources`, `home`, `services`, `system` |
| `{"itemId":"…"}` | the item's details page: Filmdetails for a movie, the episodes of a series (an episode: its series' episodes); `404` in the UI language for an unknown item |
| `{"screen":"omni","itemId":"…"}` | the item in Omni (see Omni) |
| `{"back":true}` | one step back, like the remote's Back (also in the player); `409` while Navi is not in front |
| `{"home":true}` | Start with nothing selected, like the Menu key of Navi's Android box (ends the player; also leaves the setup wizard) |

A view for another screen, a category without `screen: settings`, or `back`/`home`/`itemId` together with anything
else (but `screen: omni` with `itemId`) is `400`.

### Omni (`POST /api/v1/omni`, MCP `navi_omni`; Android 96f3733)

Provide a `query` with `kind` set to `movie`, `series` or `music`, or a known video library `itemId` (exactly one of the
two; `400` otherwise). Music searches every ready music service (an exact title, a track first; else a track with every
word in its title or artist; else the first track, else the first hit); a video searches the library (an exact title
of the kind, else the first; `series` also takes an episode). A series shows the episode one is watching, else the
library's next one, else the first not watched of its first regular season. Not found: `404` in the UI language. The
title opens on its own foreground page (UI command `omni`, route `omni`; Back returns to the previous Navi screen).
With `play:true` the relevant player opens and plays: a film or an episode in Navi's player as `POST /play` does (a
series its episode; `404` without one). Answers `{ok, title, itemId?, message}`. `navi_open_screen` also accepts
`{"screen":"omni","itemId":"…"}`.

Tizen (wave 3): Klar's Omni page (`Ui/Pages/Omni.cs`) shows it over the page that was in front — Navi raised by
AppControl when it is behind — with „‹ Zurück“ and the clock, the kind, the title, its facts and overview, the cover at
the right (music) and two buttons (Film ansehen / Folge ansehen / Weiterschauen and Details / Folgen; Abspielen and Zur
Musik), the item's picture as the background; a newer request while it shows replaces it. Music with `play:true` plays
and opens the music player over it. A Navi built without the page (`Omni.PageAvailable` false) answers `503` „Omni is
not available in this Navi yet.“ for showing.

```sh
curl -sk -X POST $B/api/v1/navigate -H "Authorization: Bearer $T" -d '{"screen":"series","view":"poster"}'
curl -sk -X POST $B/api/v1/navigate -H "Authorization: Bearer $T" -d '{"itemId":"0f3c…"}'
curl -sk -X POST $B/api/v1/navigate -H "Authorization: Bearer $T" -d '{"home":true}'
```

### Playback (`POST /api/v1/play`)

Plays in Navi's own player (there is no other: the Jellyfin app of a Samsung TV reads no launch argument). Exactly one
of:

| Body | Plays |
|---|---|
| `{"query":"Dune"}` | the library search's first hit |
| `{"itemId":"…"}` | that item |
| `{"continue":true}` | the first „Weiterschauen“ item |
| `{"series":"Slow Horses","next":true}` | that series' next-up episode (the resumed one or the next unwatched; `next` may be left out) |

A series found by `query` or `itemId` plays its next-up episode. Every play **resumes at the saved position without the
resume question** (nobody may be at the TV to answer it); `"fromStart":true` starts at the beginning. Optional
`"audio"`: a track index or a language code (`de`, `en`, `deu` …) and `"subtitle"`: an index, a code or `"off"` choose
the tracks where the item has them (else the person's defaults of Einstellungen → Ansehen apply); `"autoPlay":false`
opens the item's details page instead (as `navigate` with `itemId`). Navi in front plays at once; behind another app or
closed, Navi comes to the front with it (the player opens once Navi is in front: a play that reaches the UI while it is
still behind waits for its return, at most 30 s, and never starts behind another app).

Answers `{"ok":true,"title":"Slow Horses S2E3 · …","itemId":"…","message":"Playing '…'."}`. Nothing that matches is
`404` with a message **in the TV's UI language** (a voice assistant may say it as it is), e.g. „Es gibt nichts zum
Weiterschauen.“, „Keine Serie „X“ gefunden.“, „Von „X“ gibt es keine nächste Folge.“, „Nichts gefunden für „X“.“,
„Diesen Titel gibt es in der Mediathek nicht.“; no library set up, or one that does not stream to Navi, is `409`.

```sh
curl -sk -X POST $B/api/v1/play -H "Authorization: Bearer $T" -d '{"continue":true}'
curl -sk -X POST $B/api/v1/play -H "Authorization: Bearer $T" -d '{"series":"Slow Horses","next":true,"audio":"de","subtitle":"off"}'
```

### Player (`GET` / `POST /api/v1/player`)

`GET` (Navi.Core's `Player/PlayerRemote.cs`; `{"active":false}` while no player plays, also when Navi does not run):

```json
{
  "active": true, "state": "playing", "itemId": "…", "title": "Ferne Sterne",
  "series": "Nordlicht", "season": 1, "episode": 2,
  "positionMs": 1245000, "durationMs": 3180000, "paused": false, "method": "direct",
  "audio": {"current": 1, "tracks": [{"index": 1, "language": "de", "label": "Deutsch · E-AC3 · 5.1"}]},
  "subtitle": {"current": null, "tracks": [{"index": 3, "language": "de", "label": "Deutsch · Extern"}]},
  "speed": 1, "quality": "auto", "fit": "fit"
}
```

`state`: `loading`, `asking` (the resume question of a play from the pages), `playing` (also while paused: see
`paused`), `error`. `series`/`season`/`episode` are null for a movie; `method`: `direct`, `remux`, `transcode`; a
track's `index` is the library's (what `audio`/`subtitle` take), `language` ISO 639-1 where known, `label` in the TV's
UI language; `subtitle.current` null = off; `quality`: `original`, `auto` or the limit in Mbit/s; `fit`: `fit`,
`fill`, `stretch`. `GET /state` carries `player` short: `active`, `state`, `itemId`, `title`, `positionMs`,
`durationMs`, `paused` (asked of the player live; when Navi does not answer in time, as it was when playback began).

`POST` takes exactly one of (each does what the remote or the player menu does, the chrome shows it; like a key it
tells „Schaust du noch?“ that someone is there):

| Body | Does |
|---|---|
| `{"action":"pause"\|"resume"\|"toggle"}` | pause / play (`409` while it loads or asks where to resume) |
| `{"action":"stop"}` | ends playback (the position is reported; Navi shows the page it came from) |
| `{"action":"next"\|"previous"}` | the next episode (`409` without one) / the episode before |
| `{"action":"forward"\|"back","seconds":N}` | seeks by N seconds (1–3600; default 30 forward, 10 back) |
| `{"seekMs":N}` / `{"seekPercent":P}` | seeks to a position / to P % (0–100) |
| `{"audio":1}` / `{"audio":"de"}` | an audio track by index or language (on a TV every audio change asks the server for a new stream); `404` when there is none |
| `{"subtitle":3}` / `{"subtitle":"de"}` / `{"subtitle":"off"}` | subtitles by index or language, or off |
| `{"speed":1}` | **only 1×** on Samsung TVs: any other speed of Android's (0.5, 0.75, 1.25, 1.5, 2) is `409` „Samsung TVs play Navi's videos only at normal speed (1×).“ (the TV accepts a rate, but nobody sees or hears it faster: docs/research/player-tizen.md § 9) |
| `{"quality":"original"\|"auto"\|N}` | the bit rate limit, N in Mbit/s: 40, 20, 10, 6, 4, 2 (a new stream from here) |
| `{"fit":"fit"\|"fill"\|"stretch"}` | how the picture fills the screen |

`409` when no video plays; a track change or another quality is refused with `409` while the previous one is still on
its way. A pick of a track in a series is remembered for its other episodes like one made in the menu.

```sh
curl -sk $B/api/v1/player -H "Authorization: Bearer $T"
curl -sk -X POST $B/api/v1/player -H "Authorization: Bearer $T" -d '{"action":"forward","seconds":60}'
```

### Keys (`POST /api/v1/keys`)

`{"keys":["up","down","left","right","ok","back","menu","play_pause"]}` (1–16 keys; also `play`, `pause`, `stop`,
`next`, `previous`, `rewind`, `fast_forward`, `info`, `captions`; `{"key":"ok"}` for one). Each key is pressed and
released in Navi — its pages or its player — 200 ms apart, exactly like the remote: the UI app feeds it to its own
window as DALi's key name (`ok` = `Return`, `back` = `XF86Back`, `play_pause` = `XF86PlayBack`, `fast_forward` =
`XF86AudioNext`, `next`/`previous` = the chapter keys …), never to another app. `menu` is Navi's Start like the Menu key
of the Android box (a Samsung remote has no key for it; like `navigate` home it also leaves the setup wizard); the next
keys wait until Start is in front (up to 4 s: Navi may have to start). `409` while Navi is not in front (another app or
input has the screen); the keys before it were pressed. The names of the media keys on a real Samsung remote are an
open device check.

### TV (`POST /api/v1/tv/power`, `POST /api/v1/tv/volume`, `GET /api/v1/tv/state`)

Through the TV plugin chosen in the wizard (`tv.plugin`, today Samsung's IP Control on the TV's own LAN address;
Navi.Core's `TvControl`):

| Call | Does |
|---|---|
| `POST /tv/power {"on":true}` | IP Control `powerControl powerOn`; without a TV plugin the answer is „The TV is on.“ (Navi runs on it; Android wakes the TV over HDMI-CEC from the box) |
| `POST /tv/power {"on":false}` | IP Control `powerOff` (KEY_POWER where the TV lacks it); standby ends Navi and its API with it |
| `POST /tv/volume {"level":20}` | volume 0–100 |
| `POST /tv/volume {"step":+2}` | 1–20 steps up or down (`"step":-3`; also as text `"+2"`) |
| `POST /tv/volume {"mute":true}` | mute on/off |
| `GET /tv/state` | `{"power":true,"input":"HDMI4","volume":11,"muted":false}`, each null when unknown |

`409` when no TV is paired or the plugin cannot do it, `502` when the TV refused or did not answer. `GET /tv/state` asks
the TV; `GET /state`'s `tv` is at most 5 s old and never waits longer than 1.5 s. Android's `tv.powerOffBox` is the
box's own.

### Library (`GET /api/v1/library…`)

Read only but for `played` and `favorite` (nothing changes on the TV), for a language model that chooses before anything plays — the voice wishes „Spiel
was Lustiges, das wir noch nicht gesehen haben“, „Mach weiter mit der Serie von gestern“, „Gibt es neue Folgen von …?“.
The answers come through Navi.Core's `MediaRepo` in the service like the pages' (the same 5-minute cache, the demo
library with `ui.demo`); `itemId` is what Android's `/play` and `/navigate` take. Arguments are query parameters (MCP:
the same names as arguments), checked by `ApiArgs`; an empty one (`genre=`) counts as not given, an unknown one is
`400`. `409` while no library is set up, `502` when it does not answer.

`GET /api/v1/library` — every parameter optional:

| Parameter | Values |
|---|---|
| `kind` | `movie` \| `series`; left out = movies and series together |
| `query` | words of the title (the server's own search, Jellyfin `searchTerm`) |
| `genre` | a genre's `id` or its name, any case, umlauts as they come (`Komödie`, `komoedie`, `komodie`); Navi finds it in the genre list (without `kind`: of both); an unknown one is `404` in the TV's UI language: `{"ok":false,"error":"Genre „Western“ nicht gefunden."}` |
| `unplayed` | `true`: only what was not watched (a series: with episodes not watched) |
| `resumable` | `true`: started and not finished (a series: being watched, i.e. it has a next episode); needs `kind` |
| `sort` | `name` (A–Z, default), `added` (newest in the library first), `released` (newest first), `rating` (best first), `played` (the last watched first: Jellyfin `DatePlayed`, for series `SeriesDatePlayed`; needs `kind`) |
| `reversed` | `true`: the sort the other way round |
| `year` | released in that year (1870–2100) |
| `limit` | 1–30, default 10 (no paging: `total` says how many match) |

```json
{"total": 24, "items": [
  {"itemId": "…", "kind": "series", "title": "Aurora", "year": 2025, "genres": ["Drama", "Abenteuer"], "rating": 7.1,
   "ageRating": "CH-12", "runtimeMinutes": null, "overview": "≤ 200 characters, cut after a word …", "played": false,
   "favorite": false, "progressPercent": 53, "remainingMinutes": null, "unplayedEpisodes": 7,
   "lastPlayed": "2026-11-24T15:25:19+01:00"}
]}
```

`kind` `movie` | `series` (`episode` only where an item is one); unknown values are `null`. `rating` 0–10 (one
decimal), `ageRating` as the library has it („CH-12“, „FSK-16“, „TV-MA“; the pages write an age as „ab 12“), `favorite`
on the household's list („Merken“), `progressPercent` how far it is watched (a series: its episodes; `null` = not
started), `remainingMinutes` what is left of a started movie or episode, `unplayedEpisodes` a series' episodes not
watched yet (`null` for a movie), `lastPlayed` ISO 8601 in the TV's time zone, to the second (`null` = never). No
pictures.

`GET /api/v1/library/genres?kind=` → `{"genres":[{"id":"…","name":"Komödie"}]}`, the names as the server has them
(German); without `kind` the genres of movies and series together, each name once.

`GET /api/v1/library/continue?limit=` (1–30, default 10) → the „Weiterschauen“ list, the last watched first:

```json
[{"itemId": "…", "kind": "episode", "title": "Die verlorene Stadt", "series": "Aurora", "season": 2, "episode": 4,
  "progressPercent": 42, "lastPlayed": "2026-11-24T15:25:19+01:00"}]
```

`title` is an episode's own title; a movie has `series`, `season`, `episode` `null`.

`GET /api/v1/library/item/<itemId>` → the same facts as a list item with the whole `overview` (no `lastPlayed`), and
for a series its seasons, `status` (`continuing` | `ended`), `endYear` (an ended series' last year), the next-up episode
(the one `/play` plays for it) and `upcoming` (its next episode not aired yet, with its `date`, when the library knows
one); `null` for the others. Every item also names `cast` (up to 10: `personId`, `name`, `role` or null, `kind`:
`actor`, `director`, `writer`, `producer`, `guest_star`, `other`), its `collection` (`{id, name, part, of}`, null when
none), `extras` (how many) and `trailer` (`local`, `web` or null; the TV plays only `local` ones, see docs/parity.md).
`404` in the TV's UI language for an unknown item („Diesen Titel gibt es in der Mediathek nicht.“).

```json
{"itemId": "…", "kind": "series", "title": "Aurora", "year": 2023, "genres": ["Drama"], "rating": 7.1,
 "ageRating": "CH-12", "runtimeMinutes": null, "overview": "…", "played": false, "favorite": false,
 "progressPercent": 53, "remainingMinutes": null, "unplayedEpisodes": 7,
 "seasons": [{"id": "…", "number": 2, "episodeCount": 5, "unplayed": 2, "played": false}],
 "status": "continuing", "endYear": null,
 "nextUp": {"itemId": "…", "season": 2, "episode": 4, "title": "Die verlorene Stadt"},
 "upcoming": {"itemId": "…", "season": 4, "episode": 1, "title": "Neue Ufer", "date": "2027-01-14T00:00:00+01:00"},
 "cast": [{"personId": "…", "name": "Lena Varga", "role": "Mara Venn", "kind": "actor"}],
 "collection": null, "extras": 0, "trailer": "web"}
```

`episodeCount` without missing episodes, `unplayed` those not watched, `played` all of them watched (all three `null`
when the library does not know).

**Marking** (owner 2026-11-29, Ansehen phase 1; the pages' „Als gesehen markieren“ and „Merken“, on the media server):
`POST /api/v1/library/item/<itemId>/played` with `{"played": true|false}` marks a movie, an episode, a season (its id
from the details' `seasons`) or a whole series with all its episodes; `POST /api/v1/library/item/<itemId>/favorite`
with `{"favorite": true|false}` puts a movie or series on the list or takes it off. Both answer
`{"ok": true, "itemId": "…", "title": "…", "played"|"favorite": …}`; the item id only in the path (a body with
`itemId` is `400`), the state is required (`400` without it), `404` for an unknown item. The pages show it at their
next look (the repository's answers about it are dropped).

```sh
curl -sk "$B/api/v1/library?genre=Komödie&unplayed=true&limit=5" -H "Authorization: Bearer $T"
curl -sk "$B/api/v1/library?kind=series&sort=played&limit=3" -H "Authorization: Bearer $T"
curl -sk "$B/api/v1/library/item/0f3c…" -H "Authorization: Bearer $T"
curl -sk -X POST "$B/api/v1/library/item/0f3c…/played" -H "Authorization: Bearer $T" -d '{"played":true}'
```

### Requests (`GET` / `POST /api/v1/requests`)

Owner 2026-11-29 (Ansehen phase 4, H2; Android f542272): films and series the library lacks, through the request service
(the `seerr` plugin; with `ui.demo` the demo's, `Content/DemoRequests`), as the **active profile** (each profile has its
own Seerr login). Through `Content/RequestsRepo` (the pages' cache; `ApiActions.Requests.cs`). Without a ready service
both answer `409` (`api.requests.unavailable`, in the TV's UI language).

`GET /api/v1/requests` answers the person's requests and reported problems, the newest first (`Api/RequestJson`):

```json
{"requests": [{"id": 1, "title": {"kind": "series", "tmdbId": 1399, "title": "Nordstern", "year": 2023,
   "status": "processing", "progressPercent": 62, "itemId": null}, "seasons": [2], "is4k": false, "state": "approved",
   "running": true, "progressPercent": 62, "minutesLeft": 14, "requestedAt": "2026-11-24T13:35:11+01:00",
   "availableAt": null}],
 "issues": [{"id": 3, "title": {"kind": "series", "tmdbId": 20000, "title": "Aurora", "year": 2023, "status": "available",
   "progressPercent": null, "itemId": "…"}, "kind": "audio", "season": 2, "episode": 4, "open": true,
   "createdAt": "2026-11-29T13:28:00+01:00"}]}
```

A title's `status`: `available`, `partial` (some seasons), `requested`, `processing` (approved, downloading or being
searched), `blocked`, `unknown` (nobody asked for it); `itemId` is the library's item when it has the title (play or
show it with the library's tools). A request's `state`: `pending`, `approved`, `declined`, `failed`, `completed`;
`running` is what Meine Anfragen counts as „Laufend“; `progressPercent` and `minutesLeft` only while it downloads.

`POST /api/v1/requests` asks for a title: `query` (its name: the service's best hit, a title of exactly that name first;
`kind` narrows it) or `tmdbId` with `kind` (`movie` or `series`); a series' `seasons` (numbers; left out: every missing
season), `is4k` (only when the server offers it). It answers `{"ok": true, "message": "„Dune“ ist angefragt.", "title":
{…}}`; `404` when nothing is found, `409` when the service says no (in the library already, requested already, nothing
left to request, not allowed for the account) — the messages in the TV's UI language, as `/play`'s, since a voice
assistant says them. Arguments are checked in `ApiArgs.Request` (`400`: neither or both of `query` and `tmdbId`,
`tmdbId` without `kind`, `seasons` for a film or out of 1–999, unknown keys).

```sh
curl -sk "$B/api/v1/requests" -H "Authorization: Bearer $T"
curl -sk -X POST "$B/api/v1/requests" -H "Authorization: Bearer $T" -d '{"query":"Dune","kind":"movie"}'
curl -sk -X POST "$B/api/v1/requests" -H "Authorization: Bearer $T" -d '{"tmdbId":1399,"kind":"series","seasons":[3,4]}'
```

### Notifications (`GET` / `DELETE /api/v1/notifications`, MCP `navi_notifications`)

Owner 2026-12-04 (the bell, Android 1f2ae65 `docs/design/benachrichtigungen/`): per Navi profile (the library account;
`?profile=` names another, `_` is the bell without any profile), what the TV's bell lists. Only two kinds: **problems** of
configured, used services (`unreachable`: the media library, Home Assistant or the request service gives no answer at
all; `login`: a login ran out, e.g. Spotify's) — TV-wide, they go by themselves once the service is back — and **titles
that became available** after a request (Seerr; requests are approved by the server, so nothing else of them is told).
The answer is what the UI app last polled while Navi was in front (at the start, after a profile switch, when the bell
opens, every 5 minutes unless idle; not while a film plays): the service never polls, it reads the shared
`data/notifications.json` (`Content/Notifications`: the UI writes it under its lock file, atomically; Tizen keeps the
current problems in it too). Android's problem kind `disconnected` (Tailscale) does not exist on Tizen.

```json
{"profile": "…", "unread": 1, "filter": "mine", "seesAll": true,
 "problems": [{"id": "homeassistant", "kind": "unreachable", "service": "Home Assistant", "area": "Zuhause",
   "text": "Home Assistant nicht erreichbar", "since": "2026-12-04T19:52:00+01:00", "action": "retry"}],
 "available": [{"requestId": 42, "kind": "series", "tmdbId": 20000, "title": "Hochland", "seasons": [2],
   "text": "Hochland · Staffel 2 ist verfügbar.", "itemId": "…", "requestedBy": null, "mine": true,
   "at": "2026-12-04T20:02:00+01:00", "read": false}]}
```

`unread` is the bell's dot (the profile's own unread titles and problems since the list was last opened; other
people's titles never count). `seesAll`: the request login may see everyone's requests (Seerr: admin, „Manage
requests“ or „View requests“), so the TV offers „Meine · Alle“ (`filter`); `available` always lists every kept title
with `mine` and `requestedBy` (the Navi profile's name for that account, else Seerr's; null for one's own). `text` is
in the TV's UI language (a voice assistant says it); `itemId` opens the title with the library's tools. Titles are kept
30 days. `DELETE` (MCP `action: "clear"`) removes the profile's titles (`{"ok": true, "cleared": 2, …}` with the list
after it; they never come back) and tells the UI (MessagePort `notifications`: the bell reads the file again); problems
stay. Arguments in `ApiArgs.Notifications` (`400`: a malformed profile, unknown keys, MCP `action` other than
`list`/`clear`; the query takes no `action`). Code: `ApiActions.Notify.cs`, `NotifyJson`; checks: ApiCheck
`NotifyApiChecks`, CoreCheck `NotificationsChecks`.

```sh
curl -sk "$B/api/v1/notifications" -H "Authorization: Bearer $T"
curl -sk -X DELETE "$B/api/v1/notifications?profile=_" -H "Authorization: Bearer $T"
```

## MCP

`POST /mcp`: JSON-RPC 2.0 (`initialize`, `ping`, `tools/list`, `tools/call`; batches up to 20, a larger one is `-32600`
"batch too large"; protocol versions 2024-11-05, 2025-03-26, 2025-06-18, unknown → the newest). Invalid JSON is
`-32700` "parse error: …" at HTTP 200 (some MCP clients hang on HTTP errors), a message that is no object `-32600`
"invalid request"; `"id": null` is a request, answered with id null (Android's rule); error texts are scrubbed of
stored secrets. Notifications (no `id` member) get 202, `GET /mcp` 405 (no SSE). Server name
`navi-tizen`. Switched off on the TV (`api.mcp`), every request gets a JSON-RPC error `-32003` with `data.code`
`"disabled"` (see Switching the API off). Navi's own tools (`Api/McpTools.cs`) carry Android's typed JSON schemas
(integers with ranges, enums, `additionalProperties: false`) and run through the same argument checks and actions as
REST: a refusal comes back as `isError: true` with the same text; unknown tools are JSON-RPC error -32602. Every tool
is also `POST /api/v1/tools/<name>`. Admin-only routes (clients, secrets) have no tool. Tools of a capability that
nothing serves are not listed (live TV without the box on this TV), nor a plugin's tools while it is not ready.

| Tool | REST | Arguments | Listed |
|---|---|---|---|
| `navi_get_state` | `GET /state` | – | always |
| `navi_open_screen` | `POST /navigate` | `screen` (every destination, `phone`, `setup:<plugin>`), `view`, `category`; or `itemId`, `back`, `home` alone; `screen` `omni` with `itemId` | always |
| `navi_omni` | `POST /omni` | `kind` + `query`, or `itemId`; `play` | always |
| `navi_list_apps` | `GET /apps` | – | always |
| `navi_launch_app` | `POST /launch` | `app` | always |
| `navi_play_media` | `POST /play` | one of `query`, `itemId`, `continue`, `series` (+ `next`); `fromStart`, `audio`, `subtitle` | always |
| `navi_library_search` | `GET /library` | all optional: `kind`, `query`, `genre` (id or name), `unplayed`, `resumable`, `sort`, `reversed`, `year`, `limit` | always |
| `navi_library_genres` | `GET /library/genres` | `kind` (optional) | always |
| `navi_continue_watching` | `GET /library/continue` | `limit` (optional) | always |
| `navi_item_details` | `GET /library/item/<itemId>` | `itemId` | always |
| `navi_set_played` | `POST /library/item/<itemId>/played` | `itemId`, `played` (both required) | always |
| `navi_set_favorite` | `POST /library/item/<itemId>/favorite` | `itemId`, `favorite` (both required) | always |
| `navi_request_media` | `POST /requests` | one of `query` or `tmdbId` (+ `kind`); `seasons`, `is4k` (see Requests) | always (`409` without a request service) |
| `navi_my_requests` | `GET /requests` | – | always (`409` without a request service) |
| `navi_notifications` | `GET` / `DELETE /notifications` | `profile`, `action` (`list` or `clear`; both optional) | always |
| `navi_profiles` | `GET /profiles` | – | always |
| `navi_switch_profile` | `POST /profiles/active` | `id` (admin token only) | always |
| `navi_player_state` | `GET /player` | – | always |
| `navi_player_control` | `POST /player` | one of `action` (+ `seconds`), `seekMs`, `seekPercent`, `audio`, `subtitle`, `speed` (Samsung TVs: 1 only), `quality`, `fit` | always |
| `navi_keys` | `POST /keys` | `keys` (1–16 names) | always |
| `navi_tv_source` | `POST /tv/source` | `target` | always |
| `navi_tv_power` | `POST /tv/power` | `on` | always |
| `navi_tv_volume` | `POST /tv/volume` | one of `level`, `step`, `mute` | always |
| `navi_tv_state` | `GET /tv/state` | – | always |
| `navi_fairy_say` | `POST /fairy/say` | `text`, `seconds` (1–60), `front` (`true`: open Navi first) | always |
| `navi_home_scene` | `POST /home/scene` | `name` | always |
| `navi_speakers` | `GET /music/speakers` | – | always (empty without a home) |
| `navi_speaker` | `POST /music/speakers` | `speaker`, `action`, `volume`, `members`, `uri` | always |
| `navi_tv_guide` | `GET /tv/guide` | `from` (epoch ms), `hours` (1–6) | always (like Android; without a ready live TV plugin it answers why) |
| `navi_setup_list` | – | – | always |
| `navi_setup_input` | – | `plugin`, `key`, `value` | always |

A plugin's own tools come next while it is ready (Home Assistant: `home_state`, `home_rooms`; text arguments). For the
tools Android's plugins offer, Tizen has stand-ins (a ready plugin's tool of the same name wins):

| Tool | Arguments | Listed |
|---|---|---|
| `navi_tv_channel` | `channel` (name, number, `id:<id>`) | a ready live TV plugin |
| `navi_tv_channels` | – | a ready live TV plugin |
| `navi_tv_live` | `action` (`live` only: the box's other actions do not exist on a TV) | a live TV plugin or a live source |
| `home_state` | `entities` (comma-separated) | home served and ready |
| `music_play` | `query` | music ready |
| `music_control` | `action` | music ready |
| `music_devices` | – | music ready |
| `music_now_playing` | – | music ready |
| `tv_input` | `input` (`HDMI1`…`HDMI4`, `TV`) | a TV source plugin |
| `tv_state` | – (the current input) | a TV source plugin |
| `tv_key` | `key` (`KEY_…`) | a TV remote plugin |

## Phone setup page

`https://<TV>:8770/setup`: on the TV Einstellungen → Allgemein → „Am Handy einrichten“ (or `navi_open_screen` `phone`)
shows a QR code with the PIN filled in, the PIN itself and the address. The first visit with the right PIN starts a
30-minute session (cookie `navi_setup`, HttpOnly, Secure, SameSite=Lax, path `/setup`), so logins that leave the page
and come back need no PIN again; five wrong PINs close it; the PIN stays valid 30 minutes while its TV page shows and
closes when that page is left (a session already started keeps its 30 minutes; both apps since 2026-11-28). The QR code's
address names the section the TV sent the person to (`/setup?pin=…&at=<section>#<section>`, `ApiStore.SetupUrl`); a QR
code scanned again within the session makes its section the TV's and takes the PIN out of the address.

**One page, one flow** (Android 1f2ae65, owner 2026-12-04, drafts `docs/design/einrichtung/` h4–h7 in the Android repo;
`src/Navi.Core/Api/Setup/*`, `WebSetup` the front): which TV on top (its name from the TV's device API, else
„Fernseher“), then the „now“ card — the wizard's step the TV shows („Gerade am Fernseher · Schritt 5 von 10“, its
section one tap away; Tizen: from the UI app's ui.json `setup`, only while Navi is in front), else the section the TV's
QR code opened, else „n von m eingerichtet · Als Nächstes: …“ —, then the groups „Einrichtung“ (the services in the
wizard's order: Samsung TV, Jellyfin, Spotify, Home Assistant, Seerr, PlayStation, Nintendo, Swisscom TV), „Anpassen“
and „Werkzeuge“. Each section is a fold (`<details>`) with its short status as a chip and „Ändern“ / „Einrichten“ /
„Öffnen“; it is open when the address' `at`, the wizard's step or the TV's QR code names it, when a save came from it,
else the first service still open. A service's section: what is done first (✓), its steps from `PhoneSteps()` (texts,
buttons to the provider's pages, values with a copy button such as Spotify's redirect URI
`http://127.0.0.1:8770/callback/spotify`, fields with „Einfügen“ beside them — the clipboard where the browser lets the
page read it, else the field focused with a hint); a plugin's „N. …“ is a numbered step, its consecutive fields one form
with one button (`PhoneStep.Input.Button`, else „Verbinden“ for several while not set up, else „Speichern“), the first
action the section's one primary button, a sign-out or reset outlined red, every target at least 44 px; a saved
secret's field stays empty with „gespeichert“ (never sent back; empty keeps it). Anpassen: Zuhause (the weather Start's card shows — Automatisch or a weather entity of the home —, which
scripts/scenes are scenes, up to 5, and the favourites: checkboxes in their order, ↑ ↓ move a row, the first six
checked count; every device listed once), Quellen aufwecken (per enabled source
the Home device, a button or scene, that wakes it before the TV switches), Hintergrundmusik (an own file, only on
this TV, `data/music_custom.bin`, played on Start instead of „Waldlicht“) and Wetterbilder (an own picture per weather
id, below). While the background service does not answer, the TV's phone page shows only that notice and
„Nochmals“, no PIN and no address. Gast-WLAN (owner 2026-11-29, Musik's „Gäste“): the Wi-Fi guests join, its name
(config `guests.ssid`, shown) and password (secret `guests.wifi`, never shown: the field stays empty, empty keeps the
stored one, „Offenes WLAN“ drops it; 8–63 characters, a name of at most 32 bytes); its forms carry the session's
synchronizer token (`guest_form_token`) instead of the origin check, as Android's do. Texts in the TV's UI language. Secrets are
written, never shown. After a save the page opens at its section (303 to `/setup?at=<section>#<section>`); the message is
kept in the session and shown once in that section (never in the address: a link from elsewhere cannot put words on the
page); a save that connected its service shows the success view (a big ✓, „<Dienst> ist verbunden.“, „Am Fernseher
geht es weiter.“ during the wizard, „Weiter: <next open service>“). With a script the forms save in place (`fetch`,
only their section swapped, what is typed elsewhere kept) and the page asks `GET /setup/now` every 4 s for its
signature (the wizard's step and every section's status, hashed; 401 without a session) to follow the TV; without a
script the plain forms work the same.

**Spotify, step by step** (owner 2026-11-27: a friend opens the developer portal with one button and follows the
steps; the same in the Android app): ① „Spotify-Entwicklerportal öffnen“ (developer.spotify.com/dashboard, new tab)
and what to do there (Create app, name „Navi“, the redirect URI with a copy button, „Web API“, the terms, Save,
Settings → Client ID; Premium needed, Development Mode works for the app owner's account); ② the client id; once it is
saved ③ „Mit Spotify anmelden“ (new tab) and ④ „Danach zeigt der Browser „Seite nicht erreichbar“ – das ist richtig …“
with the address field and „Verbinden“. Spotify takes https or a loopback IP over http, nothing else (no LAN address,
no `localhost`; exact match; `SpotifyPlugin.RedirectFor`): a TV without a public https address (`api.url` under a
name) gets `http://127.0.0.1:8770/callback/spotify`, the same on every TV, and the phone's browser ends on a page that
does not load whose address carries the code; behind a reverse proxy `<api.url>/callback/spotify` comes back by itself
(no ④); config `plugins.spotify.redirectUri` overrides both (a protected key). The pasted address (`ParseReturn`):
whitespace, quotes, no scheme or only the query are fine; an address of Spotify's own (its error page for a wrong
redirect URI or client id stays on accounts.spotify.com/authorize), `access_denied`, a state of another try and a
used code („Bitte die Anmeldung neu starten“) are said in plain words. The TV's side (Einstellungen → Dienste &
Zugänge → Spotify, the wizard's Spotify step) shows the QR code to the section with the steps in one line and follows
the phone (client id saved, then the account).

Routes: `GET /setup/app.css` and `/setup/app.js` (the page's own stylesheet and script, no session, cached a day, the
address carries their hash), `GET /setup/now`, `POST /setup` (PIN, `at`), `POST /setup/input` (`plugin` and
`v.<key>` per field in the form's order, empty ones kept; or `key`, `value`, `action=1` for a button; only keys the
plugin offers, „Nichts eingegeben.“ when every field was empty), `POST /setup/home`
(`scene` checkboxes; `fav` in page order with `favs=1`, else the favourites stay), `POST /setup/wake`
(`wake.<source id>` = entity id or "" per source), `PUT /setup/music` (raw file, header `X-Name`, at least 1 KB, at most
25 MB, a sound file by its first bytes), `POST /setup/music/remove`, `PUT /setup/weather/<id>` (one picture of the „Wetterbilder“ section: the page matches
each chosen file's name — the id itself or the design's German `tag-…`/`nacht-…` names, `sonnig`/`klar` = clear — and
sends it scaled to a 960 × 540 JPEG; `{"ok":true}`, else 400 `{"ok":false,"error":…}`), `POST /setup/weather/remove`
(the defaults again), `POST /setup/search` (`q`, squeezed, at most 100 characters: Suche's dictation, H1; the service hands
it to the UI as the request `dictation`; „Die Suche ist auf dem Fernseher nicht offen.“ when Suche did not ask or the UI
does not run), `POST /setup/note` (`note`, trimmed, at most 2000 characters: a reported problem's note, H2 s4; the section „Notiz zum Problem“ shows only while the TV shows the note's phone page, `phone:note` in ui.json; handed to the UI as `dictation`, the waiting problem sheet takes it; „Am Fernseher ist gerade keine Meldung offen.“ otherwise), `POST /setup/profiles/add` (`name`, `password`: an account signed in as a profile, I1; the password is
not stored), `POST /setup/profiles/pin` (`account`, `pin`: four digits, empty removes it), `POST /setup/profiles/name` (`account`,
`name`: the profile's name in Navi, at most 40 characters, white space folded, empty: from the user name again; kept on the
library's server with the profile's preferences when the library keeps them, else in `profiles.names`), `POST /setup/profiles/remove`
(`account`: signed out on this TV; the UI follows when it was the active one), `POST /setup/guests` (`guest_form_token`,
`ssid`, `password`, `open=1`; a missing or wrong token: „Dieses Formular ist abgelaufen …“) and `POST /setup/guests/remove`
(`guest_form_token`: name and password gone). The sections Profile (I1) and Suche (H1)
follow the others. The TV's page says „Gespeichert“ after each save (counted in `api.setup`); its panel is titled
„PIN“ (the page's title is in its header). A POST or PUT from another site's page is refused (see Limits: the session
cookie's SameSite=Lax alone let a same-site page post), and an http address outside the home network is saved with a
warning („Achtung: Diese Adresse ist nicht im Heimnetz und unverschlüsselt (http) …“). Headers:
CSP `default-src 'none'; style-src 'self'; script-src 'self'; img-src blob:; connect-src 'self'; form-action 'self';
frame-ancestors 'none'; base-uri 'none'` (no inline code at all: the script's texts travel as a JSON data block), no
framing, `Referrer-Policy: same-origin` (the page's own POSTs carry its Origin — with no-referrer a browser sends
„Origin: null“ and the page refused its own forms; no other site learns the address, which carries the PIN at first),
`Cache-Control: no-store` (the stylesheet and script: `private, max-age=86400`).

## How the processes work together

- **Service** (API host): its own Navi.Core `PluginRegistry` on the package's shared `config.json`/`secrets.json`.
  Both files are shared with the UI app: every change re-reads the file under an exclusive lock file
  (`<file>.lock`, FileShare.None = flock) and writes atomically (temp + rename); each process re-reads the other's
  changes within a second (each process reads a file only when its time or length changed, a safety read every 30 s;
  the UI's watch rests behind another app). The service follows the UI language through the config's listener and
  flushes the config when it stops. Spotify's refresh token is re-read before it is given up (the other process may just have
  rotated it). The API's data comes through Navi.Core's repositories (`Content/`: MediaRepo, HomeRepo, MusicRepo,
  GamesRepo, LiveTvRepo, as on Android) with their caches and rules; their main thread in the service is Navi.Core's own
  serial dispatcher (`Bg`), the connection threads await their blocking variants, and the service opens no watches.
- **Service → UI, raising Navi** (AppControl to `ch.pburkhalter.navi` with extra data `navi.cmd` = `open` (`screen`,
  `view`, `category`, `item`) | `home` | `play` (`item`, `start`, `audio`, `subtitle`) | `say` and
  `navi.<arg>`): pages, Start, playback while Navi is not in front, a fairy message with `front`. Navi starts when it
  does not run. A pairing request never raises Navi (parity review 2026-11-28). No answer comes back (Android's startActivity): the service checks what it can first.
- **Service → UI, not raising** (MessagePort `navi.ui`, trusted): `say` while Navi is in front, `input` (step aside
  after a source switch: lower the window, exit if still in front after 800 ms, like the pages do), `pair` (only while
  Navi is in front without a video: the prompt; otherwise it comes at the next open), `weather` (an own weather picture
  saved or removed: the UI reads the folder once).
- **Service → UI with an answer** (Navi.Core's `UiRequests`; Android's calls on its main thread): the same port with a
  request id `navi.req`: `key` (one key, `409` when Navi is not in front), `player` (its state, `brief` for `/state`, or
  `body` = a `POST /player` command), `play` while Navi is in front, `dictation` (`text`: the phone page's search words,
  H1; `409` when Suche does not wait for them), `profile` (`id`: `POST /profiles/active`, I1; the UI switches and its
  pages ask anew). The UI runs it on its main thread and answers on the
  service's own port `navi.service` with `navi.req`, `navi.status` (200, or the API's 400/404/409), `navi.message` and
  `navi.data` (JSON); the service matches it by the id. Not delivered (Navi not running or not listening): the route's
  own answer (`409` not in front, `{"active":false}`); no answer within 3 s: `503` „Navi is busy“ (a late one is
  dropped). The developer server's `POST /command` runs the same answers in the UI without the port (the Mac preview).
- **UI → service:** state in files: `ui.json` (running, visible, screen, focused label, the player's
  short state at its start and end; written when it changes, at most every 250 ms without fsync, the last one at
  Terminate durable), pairing decisions and the setup PIN in `secrets.json`
  (`api.pair.<id>`, `api.setup`), paired clients (`api.clients`). The service writes `service.json` (API status, port,
  the switches `rest`/`mcp`, fingerprint, language, requests waiting for the UI, last 60 notes), which the developer
  `/diag` includes.
