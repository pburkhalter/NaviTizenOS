# Open device checks

Everything the port (P00–P30) built and checked on the Mac but could not try on a TV, in one list for the next TV
session. Nothing here may run without the TV owner's go for that session (CLAUDE.md, port plan 0.4 rule 6). The Q60R
(Tizen 5.0, the weakest) first, then The Frame (Tizen 7.0). Each item names where its details are; tick it off there
and drop it here once done.

## Before the session (no TV)

- `scripts/check.sh` green; `scripts/deploy.sh <ip>` installs the Release build (the TV in developer mode with this
  Mac as host, docs/setup.md). The first start after an install is slower: start once, then measure.
- Demo data for the looks (`POST /config {"ui":{"demo":true}}` on the developer server), the owner's services for the
  rest. A public test stream for the player (docs/measure.md, „Before the round“).
- The Android reference shots (`build/android-ref` (git-ignored)) and the preview's (`tools/reference_shots.py`,
  `build/reference/index.html`) at hand: the owner compares the TV's picture with them.

## The run log and Filme ↔ Serien (2026-12-05; docs/measure.md → Filme ↔ Serien on the Q60R)

- After any „Absturz“: `/diag` `previousRun` at the next start (`ended`: `running` = no Terminate — a native crash, the
  TV's memory killer; `exception` with its stack; `terminated` = Tizen ended it, `sdb 0 kill` too), its last minute of
  memory, `lowMemory` (Tizen's signal: whether the Q60R sends one at all before it ends an app) and the last 120 keys
  and notes. Note what the owner did and what the log says here.
- Filme ↔ Serien fast through the header (both TVs, both designs' switches): no stall, views flat (`/perf`
  `windowViews`). Left on the Q60R: the first show of Filme's Kompakt grid after a cold start took 1.6 s in the key's
  frame (before the fix too: the first `navigate movies` 1.1 s) — whether the overview built ahead shapes the grid for a
  look the server's preferences only bring later (`FocusAllPage.Ahead` before `ProfilePreferences` loaded).

## Pictures, the start and building ahead (perf round 2, 2026-12-05; docs/measure.md → The Q60R's /diag of 0.2.0)

- Covers arriving (Ansehen opened cold, a poster grid scrolled, Musik's rows): no visible stall; `/diag` `slowUi` for
  `Arrival.HandOut`, `pictures`, `picture …`, `round picture`/`picture RoundImage.ShowBaked`, `Shapes.Get` (before:
  32–40 ms) and `slow frame` notes while they come. The corners: round and soft as before, no dark fringe (premultiplied
  blending of the baked PNG), a wide console stage keeps its right side. Then the same with `debug.pictureMask` true
  (`POST /config` does not cover `debug`: edit data/config.json, restart) for the A/B; `/diag` says which way it took.
  `round: … in … ms` notes: the bake's time on the TV (worker), and the cache folder's `round/` size after a session.
- `jit: N methods prepared in … ms`: how long the worker takes on the Q60R, whether the cold start's first frame moved
  (before 1.2–2.0 s), and the prebuild steps after it (before: play build 316, home 216, settings 196, apps 134, watch
  72, music 59 ms) — if they stay, JIT was not their cost: then `slowUi` with the Mac preview's `tvCost` side by side.
- Start: `Notifications.EnsureLoaded`/`Notifications.Poll` (191/41 ms), `LiveCard.Step` (193), `later`,
  `NotifyBell.GrowAhead` (46), `HomeRepo.Fetch` (68), `Apps.All` (60: now each listener by its own name),
  `LibraryPage.Load` (114: two steps now), `NaviLiveTv answer channels` (75).

## Android 9f943a1's port (2026-12-05: header sections, A–Z bar, the scroll fade, System's versions)

- **System's versions:** `/diag`'s `system: Tizen '…', build.date '…', model '…', kernel '…' built …` on the Q60R and
  the Frame — what `system/build.date` and `model_name` really hold (the Mac has neither: „Build-Datum unbekannt“,
  „Samsung“), whether `/proc/version` is readable (else uname), and that Einstellungen → System shows „Tizen 5.0 · Build
  vom …“ and „Linux 4.x · Build vom …“ (a form KernelVersion.DateIn does not read stays „unbekannt“: add it there).
- **The scroll fade on the TV:** a cut row's opacity (Fokus's Filme in Kompakt, Für dich, Einstellungen, the bell's
  list) with the colour field behind; no hitch while a long grid scrolls (the cells' opacities animate with the scroll).
- **Fokus's header at 1080p:** Ansehen's five sections and Musik's clear the path's last part and the tools in Roboto
  as the TV draws it (its line heights differ from the preview's).

## Android eaa8f4c's port (2026-12-05: Profil hinzufügen, Zuhause's slide, console walls, Meine Anfragen)

- **Profil hinzufügen with the real Jellyfin:** the picker's tile and its sheet (Klar and Fokus): Quick Connect's code
  approved in a Jellyfin app with a second account (the sheet closes, the picker focuses the new profile, the active one
  stays until OK), the same account again (renewed, not twice), Quick Connect switched off in Jellyfin's dashboard (the
  left column says so, the QR way stays), a code left 5 minutes („Neuer Code“), and the QR code's phone page adding an
  account while the sheet is open (it closes and the new profile has the focus; the page runs in the service: within
  ≈ 1–2 s of the save, `ApiStore.SetupSaves` through the secrets' watch) and while only the picker is open (the circle
  comes with the config's change). The QR code scans (the PIN in it opens the page at its Profile section).
- **The full-screen Start's Zuhause slide:** Right on the Apps slide (past „Alle Apps ›“ and the banners) reaches it, the
  weather picture by day or night (an own one too), „Zuhause öffnen“ opens Zuhause; without Home Assistant no slide.
- **Console walls:** the Spielen slide's 1920 picture is sharp on the Q60R (the stretched card was pixelated on
  Android) and decodes off the UI thread (`/diag` `slowUi`).
- **Meine Anfragen:** six rows at the TV's 1080p in both designs, the sixth whole above the overscan band.
- **Fokus's Einstellungen:** the first row at the mockup's 150, no heading alone at a list's bottom (Ansehen, Dienste &
  Zugänge), moving onto a section's first row brings its heading in.

## Apps (2026-12-04; Android 1f2ae65, the drafts in the Android repo's docs/design/apps)

- The page in Klar and Fokus with the TV's real apps: their icons on the tiles and the stage (Tizen icons are not square
  and some are transparent: do they read on the calm surface and as Fokus's colour field?), the list's order with the
  Wingo TV / blue TV app first as „Live-TV“, a new install appearing at the end.
- Live-TV's stage: after a channel from Navi's guide, the stage, Start's Apps card and the guide's first focus show that
  channel (`lastChannel` in `plugins.swisscomtv`); zapping inside the app with the remote is not seen on Tizen (expected).
- Anordnen (long OK → Anordnen, ‹ ›, OK, Back) and Ausblenden / Einstellungen → Apps on the Q60R: the rise and the
  neighbours' room, nothing clipped at the row's top; `/diag` `slowUi` for a key on the row (budget: ≤ 3 views, no label).
- „Zuletzt geöffnet“ after an app started from a tile and from the API (`data/app_launches.json` written by both
  processes, mode of the file, no lost launch).

## Fokus's frame (wave 4a, 2026-12-04; docs/designs.md)

- Einstellungen → Aussehen → Design → Fokus: Navi ends and comes back by itself in Fokus within a few seconds (the
  service's `relaunch: launched after … ms` in `/diag`'s service notes); the same for Helligkeit and back to Klar. If it
  stays away: the service's note, and whether `ApplicationManager.IsRunning` turned false (else it launched after 10 s).
- The header: the path's pill and the tools' white discs (design_fill 26/24), the dot, the date („Fr., 4. Dezember“ —
  one dot after the weekday on the TV's ICU), Up from a page's top row onto the path's last part, OK on „Home“.
- An item's colour field from a real library (Jellyfin backdrop): `/diag` `field: baked … in … ms (decode …)` (the Mac:
  14 ms for a 160 × 90 decode), the crossfade 250 ms after the focus rests, no `slow ui` from it; the field's banding on
  the panel (320 × 180 stretched, dithered).
- Klar's controls under Fokus in both modes: a focused button, tab, season pill, chip filled white with dark text.

## Benachrichtigungen, the bell (2026-12-05; Android 1f2ae65, the drafts in the Android repo's docs/design/benachrichtigungen)

- **With the real Seerr:** a title requested and becoming available while Navi is in front (the dot within 5 minutes or
  at the next opening; nothing from before the first sync), its row's poster and OK → its details; „Meine · Alle“ only
  with an admin, „Manage requests“ or „View requests“ account; another profile's bell after a switch. Seerr's
  „available“ and permission fields are built from its source (Android's note), not yet checked against a server.
- **Problems:** Home Assistant or Jellyfin switched off (the row within a poll, „Erneut versuchen“ asks again, the row
  goes once it answers), Spotify's login refused („Einrichten ›“ to its setup); nothing while a film plays.
- **The two processes:** `GET /api/v1/notifications` answering what the bell shows (the service reads the UI's file);
  `DELETE` while the list is open (the UI reads the file again over the MessagePort and rebinds).
- **First opening on the Q60R:** the list built ahead 8 s after the start (`slowUi` of `later` steps), its opening's key
  frame; the preview's numbers are in docs/measure.md.

## The setup wizard and discovery (Android 1f2ae65, 2026-12-04)

- **Discovery on the TV:** the wizard's Mediathek with a Jellyfin server at home (its UDP question to 255.255.255.255:7359
  and the interface's own broadcast: does Tizen let a third-party app broadcast with `internet` and `network.get`, or
  does it need another privilege?), Zuhause with Home Assistant at home (the mDNS question to 224.0.0.251:5353 from an
  ordinary port: does the TV route it to the LAN, does HA answer it as legacy unicast); the log's
  `jellyfin discovery:` / `homeassistant discovery:` lines name what failed. Fernseher: „Dieser Fernseher“ with the
  TV's name and address from its device API.
- **The pairing and the source detection behind the TV's own screens:** the two „Zulassen“ and a switch of the input
  while the wizard's flow runs; Navi comes back to the same step (not entered anew).
- **Another language:** Willkommen → English: Navi ends, the service starts it again (`relaunch:` in its notes) and it
  opens the wizard at Fernseher in English.
- **First openings on the Q60R:** the wizard's steps are built ahead one per idle moment; „Los geht's“ and
  „Überspringen“ make no view in their key's frame (the preview's numbers in docs/measure.md).

## Fokus's own pages (wave 4b, 2026-12-05; docs/designs.md → Fokus's own pages)

- Zuhause with the real Home Assistant: a held slider on a light (≤ 4 calls a second, the last value on release), the
  heating's ±, a scene's question; `/perf` first openings of the room and device views (0 views in the key's frame).
- Einstellungen: a category's first opening and the rows' white fill in both modes; the toggles' track off in light
  mode; Dienste & Zugänge after „Dienste prüfen“ (the rows follow).
- Suche: the remote's digits and a USB keyboard type into the query; „Sprechen“ (the TV's recognizer or the phone).
- The phone page's QR code and PIN on Fokus's setup page with the real service; a pairing request as the dialog over a
  page, in both modes.
- The minimal player with a real film: the title and „endet um“, the transport, the menus' row with their panels, the
  resume question's still; the HDMI view centred while the TV switches to a console.

## Ansehen phase 3 (2026-11-29; Android 5e81123…02d63fc, the drafts in the Android repo's docs/design/ansehen)

- **Spulen-Vorschau (G3) with the real library:** a film whose trickplay the server made (Jellyfin's task; 320 px, 10 ×
  10 a tile, so a 3200 × 1800 tile decoded at 2048 wide): the picture matching the target across tiles, the frame time
  of the first scrub into a tile (DALi loads the tile's texture) and the memory while scrubbing through a long film
  (`/perf`'s PSS and graphics before, during and after: the texture goes when the preview hides); a film without
  trickplay: the bar as before.
- **Sprechen (H1) on the Q60R:** the log's `voice: speech.recognition …, microphone …`. Both true: a test package with
  `http://tizen.org/privilege/recorder` (does the TV install it under our certificate; does the Samsung remote's
  microphone reach Tizen.Uix.Stt; the listening field, OK, Back). Otherwise (expected): the phone page's QR code, the
  phone's keyboard dictating into the field, Suche searching the words.
- **Profiles (I1) with the real Jellyfin:** Quick Connect adding the first account, the phone page adding a second
  (account and password), a PIN; the picker after switching the TV off and on (a cold start), the PIN with the Samsung
  remote's digits, Für dich and Weiterschauen of the other account, the header's initial; „Abmelden“ of the active
  account on the phone page while Navi shows (the UI follows within a second). The server keeping both logins of one
  device id (Navi signs every account in as the same device; if Jellyfin revokes the first, the logins need their own
  device ids).
- **First openings on the Q60R:** the picker (built ahead like the other pages), the PIN panel, the phone page's
  search variant; the preview's numbers are in docs/measure.md.

## Ansehen phase 2 (2026-11-29; Android 6ff9164…a4824b7, the drafts in the Android repo's docs/design/ansehen)

- **Für dich on the Q60R:** the page scrolling to „Weil du … geschaut hast“ and „Nochmals ansehen“ (the head giving way,
  the slowest key), and Einstellungen → Ansehen → Für dich moving a row with the Samsung remote (Right to ⇅, OK, ▲▼).
- **The real library:** the cast's portraits and a person's page (titles and roles from the real server), a film with
  extras, the studios page with the real ≈ 475 studios (the grid scrolling, the stills arriving), the filter page on the
  TV (Tonsprache, Altersfreigabe, Studio; Android measured 21–70 ms per filter from the Mac — measure from the TV), „n von
  m Titeln“.
- **Trailers:** a film with only a YouTube trailer: ⌄ Mehr → Trailer opens the TV's YouTube app at that video (the log's
  `youtube: 111299001912` at the start, `youtube: AppStarted` after OK); if the app opens without playing it, the
  payload `#play=<id>` is not what this TV's app reads (then the button should go: say so);
  a library trailer plays.
- **Collections:** with collections made on the server (none were visible to the Navi user on 2026-11-29), the pill on a
  film and the collection's page.
- **Skipping:** a real episode with media segments (Intro Skipper / Jellyfin 10.10+): „Intro überspringen“, a recap,
  a film's credits with „Automatisch“ (the veil and the seconds), Back keeping the picture; OK on the Samsung remote.
- **„Schaust du noch?“:** three real episodes without a key: the card, „Weiter“, the minute's pause; a key in an episode
  counting anew.
- **First openings on the Q60R:** Studios (built ahead like Genres), a person's, a collection's and a studio's pages
  (made when first opened), the order page; the preview's numbers are in docs/measure.md.

## Ansehen phase 1 (2026-11-29; Android 9aea463, the drafts in the Android repo's docs/design/ansehen)

1. **Long OK on the Samsung remote** (and a USB keyboard's Enter held): held OK opens a card's options after 500 ms and
   its release does not also click (the Samsung remote sends one down and one up, a keyboard repeats its downs: App's
   hold takes both, `/diag` „long ok“); a short OK still opens or plays; Back closes the sheet and the focus is on the
   card again. On the Q60R and the Frame.
2. **The sheet's dim:** the four dim rectangles and the rounded hole (`Shapes.Hole`, a 9-patch tinted `dim`) meet
   without a seam or a bright line around the card (a card, an episode row, a season pill, an overview poster); the
   sheet's light surface and its rows' rim.
3. **The real library:** „Als gesehen markieren“ on an episode, a season and a series (all episodes), „Aus
   Weiterschauen entfernen“ (the film leaves `/UserItems/Resume`, its played state stays), „Aus „Als Nächstes“
   entfernen“ (the hidden list in `plugins.jellyfin.nextUpHidden`; the series comes back after the next episode was
   watched), what other Jellyfin apps show afterwards; the series details' „Nächste Folge: 14. Jan. (S4 · F1)“ (the
   TV's .NET writes `d. MMM` with the culture's month names: „14. Jan.“, not „14. Jan“ or „14. 01“) and „ab 12“ for the
   library's age ratings; a trailer under „Mehr“ plays.
4. **First openings:** the series details (built ahead with Ansehen as a near spare), Für dich's two rows while „Neu
   hinzugefügt“ scrolls in, the film details' bar growing on each step (no slow frame in `/diag`'s `slowUi`), the options
   sheet's first open (built ahead a row a step).

## 1. Start, look and text (S3, docs/research/design-on-nui.md → Open device checks)

1. Roboto loads from `res/fonts` (`/diag` „res/fonts added“) and widths match the preview's (spike rows 1); else the
   TV font's metrics for the fallback.
2. Baselines vs Android: the TV's lines are ≈ 1.25 × px (the Q60R, 2026-11-27; `/diag` „fonts: line …“ per size), the
   preview's stand-in models Roboto's hhea (≈ 1.17 ×), so its text positions are not the TV's. On the TV: every text
   whole (no „…“), and the baselines against the Android reference shots (`android-ref`) at the same places (titles,
   card lines, choice pills, settings rows); the Frame too (its line heights may differ again).
3. The glass shader (`Ui/Glass.cs`): compiles and draws on DALi 5.0; if so, `Glass.ShaderByDefault = true` (until then
   a TV draws the 9-patch form; `debug.glassShader` overrides after a restart).
4. The rims and seams: BorderOnly rims crisp with an empty centre, the seam's halo soft without bands or dark
   fringes under DALi's premultiplied blending; card corners and masks round at the picture's size.
5. The fairy's additive blending over the dark gradient (the subpages, the HDMI view) kept by DALi (`/diag` „fairy:
   additive blending …“, and no „not taken“), normal on the light pages without a square around her (the Frame: fixed in framefix,
   2026-11-27; the Q60R again with the GL factor values); her wings' rotation direction. The Q60R (Tizen 5.0): `/diag`
   says „fairy: normal blending (premultiplied …, API 5 renderer)“ on Start and „additive … API 5 renderer“ on a dark
   page instead of „fairy: blending Object reference not set …“ (2026-11-28: API 5 hands out no renderer DALi made,
   `Ui/Renderers.At`); her halo brightens the dark pages instead of covering them.
6. Every page looks like the reference shots (the owner at 3 m): the gradients without bands, the subpages' glass and
   their buttons' glow, the Leistungsanzeige's plate at the top right like Android's debug shot (`android-ref`,
   `debug/01-perf-overlay`: taken in the old design, the plate is the same).
7. The live cards (2026-11-28) against the design's renders/wetter-serie: the texts on their lines with the TV's line
   heights (titles, the two lines, the button labels and the tiles' value inside their 76 px), the weather picture by
   day and night (Home Assistant's real condition; clear-night as night), an own weather picture uploaded on the phone
   page (a real phone: picker, canvas scaling under the page's CSP, the message at the section) shows on a showing
   Start at once (the service's MessagePort `weather`, review 2026-11-28: no folder polling any more) and after a
   restart; a PNG upload stored under its `.jpg` name decodes too; a 4000 × 3000 photo over REST shows without a stall (DALi
   decodes it at the card's size), one over 8000 px is refused.
8. The start's warm-up; the fairy waits for it (2026-11-28, 2026-12-05): after a cold start and after a return with
   Start reloading, `/diag`'s `warmup: Start ready after <ms> ms` (3617 on the Q60R before), the `prebuilt <page>` notes,
   then `warmup: calm after <ms> ms (start <ms>, prebuild <ms>)` — not `not calm after 20000 ms` —, no frames of hers before it,
   then she flies in with her call and hovers without the pages' stutter (what the pages open next, `built ahead …`,
   is still built while she hovers: its steps are one view or card); a key meanwhile moves the focus but does not
   bring her; the cards come in without the lag, and a card that gets a newer summary keeps its picture until the new
   one shows. `slowUi`: no `prebuild <page> build|attach|grow|views|data` over ≈ 100 ms (before: music data 209, home
   build 176, music build 145 ms). With the fairy off (Fokus) and in the full-screen Start: `warmup: pages built after …`,
   no `prebuilt` note before `warmup: Start ready`, and the first key right after the start moves at once (owner
   2026-12-04: „Startbildschirm stockt beim ersten Navigieren im Fokus-Skin“).
9. The full-screen Start („Vollbild“) and Fokus's Home: the album backdrop and Fokus Home's cover wash (a 48 px decode
   stretched) look soft, not blocky; the slide crossfade (one DALi animation, the buttons out and in) without a hitch;
   switching the start style in Einstellungen swaps Start at once.
10. The live cards' › is now the baked chevron picture (`design_live_chevron_right.png`): its size and place against
   the old text glyph.

## 2. The measurement round (P29, docs/measure.md)

`python3 -I tools/measure.py tv <ip> [--demo] [--first] --play-url <url>`: cold start against 2026-11-21 (first frame
1.2–2.0 s) and the ≈ 150 ms hitch after the first frame; late frames and the slowest keys per page (the first pushes,
P24's view switch in the overview: the grid's pool made anew, Poster 28 cells, Liste 13 rows of 7 labels); the first
openings (`--first`, docs/measure.md → First openings; /diag `slowUi`); the player's panel; PSS on Start and after every
page; whether `/proc/self/smaps` and `/proc/thread-self/stat` are readable on Tizen 5 and 7; the overlay on must not
raise `late`. The tables go into CLAUDE.md („Measured on the Q60R / the Frame“). Review 2026-11-28: memory (PSS) has
never been measured on either TV — measure it after a cold start and after every page, and after a short trip to
another app against one of 2+ minutes (the spares now stay while Navi is behind for less than 2 minutes); if it is
high, drop the far spares first. The first OK on Filme/Serien → Sortierung („Darstellung (panel)“ in `--first`) and
`/diag` `slowUi` after holding the D-pad over a grid (ui.json is no longer synced on every key).

## 3. The player (P23, docs/research/player-tizen.md §7 and §9 „Not done“)

1. The remote's media keys (⏯ ⏪ ⏩ ⏹ ⏮ ⏭, INFO, captions, colours, digits) and Home/Source during playback; power off
   and on (App Booting): Navi stops, reports STOP, comes back on Start. The key names also for `navi_keys` (docs/api.md):
   since the review of 2026-11-28 the player takes Samsung's names of `ApiArgs.Keys` (`XF86PlayBack` = ⏯,
   `XF86NextChapter`/`XF86PreviousChapter` = next/previous episode, `XF86AudioNext` = +30 s; `Player/PlayerKeys`) and
   the X11 names as aliases — which names the real remote sends, and that each does what its button says.
7. A play from the API while Navi is behind another app opens at Navi's return (within 30 s), never behind the other
   app; Start's music comes back after a film.
2. The overlay over HDR video (colours, no fringes, no judder), the subtitle outline and shadow (the preview draws
   neither), the picture under the overlay.
3. The black shutter: an episode played to its end while the next loads, another item from the API, a fallback, an
   item that fails — black under the poster or error, never the old frame; a track change keeps the picture.
4. Audio: sound on both E-AC3 tracks after a restream (an in-player switch between two E-AC3 tracks stayed silent);
   FLAC's sound; a switch between tracks of different codecs.
5. Speed once more with sound (hidden today: no faster picture, a silent step).
6. The Frame: F1 (which spec table the 32″ FHD model follows, its Tizen version), F2 ((a), (c), AV1, 4K HEVC Main 10:
   does it decode 4K and HDR? the `DeviceCaps` table entries), F3 (the overlay check on the newer DALi).

## 4. The background service and the API (CLAUDE.md → API, MCP and the phone page)

`/diag` `service.api` „listening on 8770 (https)“ and „tls ready in … ms“ (else the RSA fallback); health over
`curl -k`; both processes on one data folder (a PATCH over the API shows in `:8765/config` within about a second; a
language change on the TV reaches the service's texts); the API with Navi closed,
behind YouTube for minutes, after standby + App Booting; pairing with Navi in front (the prompt at once over the
MessagePort), behind YouTube and closed (review 2026-11-28: no raise any more — the prompt comes when Navi is next
opened; `ui.json`'s visible flag reaches the service within ≈ 250 ms); `state.visible` in all three and `focused` (the focused item's description
since P30); the fairy's bubble (409 behind another app, `front` opens Navi); `navigate` incl. `phone` and Back;
`tv/source` ps5/box with Navi in front (MessagePort `input`: Navi steps aside and stays away; "box" = the live source);
`navi_tv_live` switching to the live source on the Q60R; the QR code with the iPhone camera, Safari's certificate
warning, the PIN session, a field saved, „Einfügen“ beside a field (iOS Safari and Chrome on a self-signed page:
the clipboard or the hint); Spotify step by step with a friend's account (the loopback redirect registered, the
browser's „Seite nicht erreichbar“ address pasted, „Spotify ist verbunden.“, the TV's page follows); Zugänge revoke → 401 within a second; Info's
fingerprint = health's; the Frame's newer .NET (TLS 1.3). Uploads: `PUT /api/v1/music` (25 MB, refused from the
headers; a non-audio file refused by its first bytes). The phone page on a real phone: its posts and uploads pass the cross-site rule (`Origin` its own, or `Sec-Fetch-Site:
same-origin`; review 2026-11-28).
The developer token (review 2026-11-28): `scripts/deploy.sh` builds it in, then `scripts/doctor.sh`, `/diag`,
`tools/shot.py`, `tools/plugin_setup.py` against the TV work, a request without the header gets 401.
„Dienste prüfen“ with a wrong Home Assistant token shows the refusal (not „erreichbar“); a blocked guide backend shows
„Keine Programminfo“. A Spotify login with another account on the phone page switches the TV's library within
seconds (the UI's token follows the service's login).

## 5. Inputs, pages and services

- A USB mouse (point = focus, click = OK, right = Back, wheel) and a USB keyboard's key names (Suche types
  letters, digits, `space`, `BackSpace`; Escape = Back).
- Which TVs answer the search operation (`AppControlOperations.Search`; else the fairy says there is none).
- Spielen: a console start switches the input and Navi steps aside; the wake device first (`sources[].wake`, the
  Switch 2's ESP32 waker through Home Assistant); the HDMI view when the console sends no signal (the Samsung plugin
  reports none yet).
- Musik: the TV's Spotify app found by its label (`Apps.FollowTvApps`, once Start is loaded: `/diag` `spotify: this
  TV's app is …`) and started as the Connect device, its id kept in `plugins.spotify.tvApp` for the service.
- Sounds after App Booting (the sound thread rebuilds its player with a back-off if audio is not ready yet).
- The review's UI round (2026-11-28): Spielen without a console on the bedroom Frame („Noch keine Konsole“, its two
  buttons), the setup page's refresh icon on „Nochmals“, Profil's short states, Einstellungen → Fee; leaving the phone
  page on the TV closes its PIN while a phone with an open session keeps working.
- IP Control from both processes (review 2026-11-28): an API `/tv/state` during a UI input switch waits for the lock
  file (flock on the TV's file system) instead of opening a second connection.
- Live-TV as a source: Ansehen's live source (its device card „TV-Box“) switches the Q60R to HDMI 4 and
  Anynet+/HDMI-CEC wakes the box; a TV migrated from the box's time keeps its live source („TV-Box“).
- Live-TV in Swisscom's TV app (2026-11-28, Q60R first): Ansehen's Live-TV shows the guide with Wingo's logos
  (DirectHttp past libcurl) and the „TV-Box“ row first; OK on a channel with Wingo closed opens its running broadcast's
  page; OK with Wingo running brings it up as it was; OK on a later broadcast (Wingo closed) opens its page; `/diag`
  notes `swisscomtv: <channel> → <app> (<state>, <broadcast>)`. The Frame without Wingo: no guide, „App Wingo TV nicht
  installiert“ under Einstellungen → Dienste & Zugänge.
- Home Assistant pushes from a TV (one WebSocket, states while a view shows them) and Jellyfin's Quick Connect on the
  hero; Home Assistant over https on both TVs: a publicly trusted certificate (the TV's trust store through SslStream,
  never pinned) and a self-signed one (pinned on first use); the wizard's TV step (IP Control pairing „Zulassen“) and source detection (the TV's own screens pause Navi).
