# Measuring Navi on the TVs

The protocol of the TV round (port plan P29, owner's go needed): how fast Navi starts, what opening a page for the
first time costs, how smoothly it moves on every page, what a key costs, and how much memory it takes — on the
living-room **Q60R** (Tizen 5.0, the weakest) first, then **The Frame** (Tizen 7.0). One
tool runs it: `tools/measure.py`. It is Android's `scripts/measure.sh` for Tizen (cold start, PSS, frames while the
D-pad moves, CPU) plus what only Tizen needs (the UI thread's time per key, the first openings, the player's overlay).

## Before the round

1. The TV in developer mode with this Mac as developer host (docs/setup.md, step 1): Navi's developer server (port
   8765) answers only that host, and `sdb` reaches the TV on 26101.
2. The build to measure installed: `scripts/deploy.sh <ip>` (Release; it prints `/diag`).
3. The TV calm: on for at least 2 minutes (no first-boot work), no other app in front, no update or recording running,
   Navi in front. The first start after an install is slower (CLAUDE.md, Q60R 2026-11-21): deploy, start once, then
   measure.
4. A stream the TV can reach for the player's step (`--play-url`), a public test file such as the w3.org clip the
   demo media uses (docs: `src/Navi.Core/Player/DemoMedia.cs`). Without it the player's step is skipped (a real
   library item would report its progress to Jellyfin).

## Run

```
python3 -I tools/measure.py tv <tv-ip> --play-url <url>        # the TV's own services (as configured)
python3 -I tools/measure.py tv <tv-ip> --demo --play-url <url> # demo data: comparable with the preview and Android's emulator
NAVI_PREVIEW_PORT=8799 python3 -I tools/measure.py preview           # the Mac preview: checks the tool, numbers only relative
python3 -I tools/measure.py tv <tv-ip> --first                 # only the first openings (one cold start)
NAVI_PREVIEW_PORT=8799 python3 -I tools/measure.py preview --first   # the same in the preview (counts the work of each key frame)
```

Options: `--runs` (cold starts, TV 5, preview 3), `--key-gap` (s between keys, 0.3 like `scripts/preview.sh key`),
`--settle` (s after opening a page, TV 2.5), `--tail` (s after a step's last key, 1.5), `--out` (default
`build/measure/`, git-ignored). About 5 minutes on a TV. It prints a Markdown report and writes it with the raw readings
(`<ip>-<date>.md`, `.json`).

## What it does, in order

1. **Measured state** (`POST /config`): the performance overlay off (its label re-layouts cost UI time), the fairy on
   (her frames are the frame source); with `--demo` (always in the preview) demo data, in the preview also
   `setup.done`. These keys are put back at the end, also after an error.
2. **Cold start** × runs: the app ends (TV: `sdb … shell 0 kill ch.pburkhalter.navi`, 3 s, `0 execute`; preview:
   `scripts/preview.sh stop` + `start --no-build`), then `/diag`'s marks in ms since the process started: `main`,
   `create`, `ui built`, `pages built`, `first frame`. Median and range.
3. **Memory on Start after a cold start** (3 × settle after the last start).
4. **First openings** (see below), on the pages of the cold start, once `/perf`'s `ui.prebuilding` says everything is
   built ahead; then memory on Start. `--first` stops here.
5. **Every page**: `POST /navigate` to the page, settle, `POST /reset`, the keys below 0.3 s apart, 1.5 s for the last
   frames, `GET /perf`. D-pad only — never OK on a page, so nothing starts, switches an input or toggles a light:

   | Page | navigate | Keys |
   |---|---|---|
   | Start | home | Down, Right × 3, Left × 3 |
   | Ansehen · Für dich | `watch` | Down × 2, Right × 3, Down, Right, Left, Up × 2 |
   | Ansehen · Live-TV (the guide) | `live` | Down × 2, Right × 2, Down × 3, Left × 2, Up × 3 |
   | Ansehen · Filme | `movies` | Down × 2, Right × 2, Down, Right, Left, Up × 2 |
   | Musik | `music` | Down, Right × 2, Down, Right, Left, Up, Left |
   | Spielen | `play` | Down, Right × 2, Down, Left, Up, Left |
   | Zuhause | `home` | Down, Right × 3, Down, Left, Up, Left |
   | Einstellungen | `settings` | Down × 4, Up × 4 (the category list; each rest builds a panel) |

   A page this TV does not offer (no live TV, no library) is skipped and named under Notes.
6. **Memory on Start after every page** (prebuilt and visited pages stay built).
7. **The player's overlay** (`POST /play-test`): OK (overlay, pause), Down to the control bar, Right × 2 to Audio, OK
   opens its panel, Down × 2 (never OK there: a choice restreams), Back, Right × 3, Left × 3, Up; memory with the
   player. Then home (the player stops).

## First openings

The owner's complaint of 2026-11-27 („Beim ersten Öffnen von Seiten gibt es jeweils kleinere Lags“): the key that opens
a page or a view for the first time. Each opening (`FIRST` in the tool): back to Start, a setup that only uses
what was opened before (developer navigates and D-pad keys, not measured), a quiet moment, `POST /reset`, the opening
(one key or navigate), 1.5 s, `GET /perf`. Its row says which view it reached (a miss means the path changed) and,
from `/perf`'s `keyFrames`:

- **key ms**: the UI thread inside the key (or the developer navigate, counted like a key: `Diag.KeyBegin`).
- **frame**: the interval of the frame loop that held the key — the key's frame (the key and everything that ran
  before the fairy's next tick). A first opening that builds views shows here; on the TV this is the number to read.
- **views, labels, texts, pictures** (the preview only; a TV shows –): made or set in the key's frame, counted by the
  stand-in (`tools/preview/Nui/Engine/Work.cs`): views and labels created, label texts set to another text (a
  re-layout each, S3: 3–6 ms on the Q60R), pictures set. The stand-in's times are the Mac's; these counts are the work.
- **after v/l/t/p, after frame**: the most of each in one frame after the key until the next one (rows bound in steps,
  a spare built again 1 s later) and the slowest frame interval then; **late**, **max frame**: the step's frames.

Openings that play, switch the TV's input or send Navi behind (the music and video player, the console's HDMI view) run
in the preview only: a TV's ready plugins serve even with demo data on. The others: Ansehen with its Filme and Serien
tabs, Film details (twice: the second takes the first one's view), Episodes, Alle, Genres, Musik, Album, Spielen,
Zuhause, Room, Device, Scenes, Einstellungen, Category, Choice, Benachrichtigungen (the bell's list), Suche, Profil.

In Fokus (config `ui.design` = `focus`) Ansehen's openings take Fokus's paths (`FIRST_FOCUS`): the rows page, Filme and
Serien (views of their own over it; `nav:for_you` goes back to the rows), the details from a poster, the episodes from
the chapter „Folgen ›“, the overview from the link „Filme ›“, „Darstellung“ from the header's views tool, Anfragen with its
tabs; Genres and Studios are Klar's tabs only.

Preview, 2026-11-27 (before → after building ahead and binding in steps; the key's frame):

| Opening | views / labels / texts before | after |
|---|---|---|
| Film details (first, again) | 73 / 26 / 12, 1 / 0 / 10 | 1 / 0 / 4, 1 / 0 / 1 |
| Episodes | 157 / 58 / 34 | 3 / 0 / 2 |
| Alle (Poster) | 417 / 170 / 71 | 3 / 0 / 4 |
| Genres | 195 / 57 / 15 | 3 / 0 / 0 |
| Album | 112 / 41 / 30 | 1 / 0 / 2 |
| Music player | 45 / 19 / 7 | 3 / 0 / 2 |
| Room, Device, Scenes | 131 / 85 / 46, 35 / 15 / 14, 209 / 65 / 9 | 2 / 0 / 2, 1 / 0 / 2, 2 / 0 / 2 |
| Einstellungen, Category, Choice | 93 / 28 / 27, 56 / 20 / 21, 36 / 12 / 12 | 2 / 0 / 0, 2 / 0 / 2, 2 / 0 / 2 |
| Suche, Profil | 143 / 49 / 48, 77 / 22 / 29 | 2 / 0 / 2, 2 / 0 / 4 |
| HDMI view | 13 / 7 / 6 | 2 / 0 / 2 |
| Darstellung (panel; review 2026-11-28) | 108 / 51 / – | 2 / 0 / – |
| Series details, Episodes from a season card, Options (long OK) (Ansehen phase 1, 2026-11-29) | – | 2 / 0 / 2, 22 / 9 / 2, 2 / 0 / 2 |
| Für dich's lower row, Studios (Ansehen phase 2, 2026-11-29) | – | 2 / 0 / 0, 2 / 0 / 2 |
| Room, Device, Scenes (their paths fixed, 2026-11-29) | – | 2 / 0 / 2, 1 / 0 / 2, 2 / 0 / 2 |
| Profil: the picker (Ansehen phase 3, 2026-11-29) | 18 / 7 / 5 | 2 / 0 / 2 |
| Benachrichtigungen: the bell's list (2026-12-05) | – | 2 / 0 / 2 |
| The setup wizard (Android 1f2ae65, 2026-12-04): its opening, „Los geht's“, „Überspringen“ | – | 217 / 74 / 62, 3 / 1 / 7, 1 / 0 / 5 |
| Musik's Für dich, its lower row, Album, Audioausgabe, Volume and Gäste (sheets), Music player, Alben (Musik's Klar pages, 2026-12-04) | Alben before its tabs were built ahead: 24 / 10 / 4 | 1 / 0 / 4, 2 / 0 / 0, 1 / 0 / 2, 3 / 0 / 2, 1 / 0 / 2, 1 / 0 / 2, 3 / 0 / 2, 3 / 0 / 2 |

The bell (owner 2026-12-04): its list is built ahead in calm steps (`Ui.Later`) 8 s after the start (its frame, then
six rows), so its opening binds it (2 / 0 / 2, three pictures); the header's tools are bell · search · settings ·
profile since then, so the tool reaches Suche and Profil one Right further.

The setup wizard (2026-12-04): a subpage made when it is opened (the screen, its rail and Willkommen: 217 views in that
key's frame from Einstellungen; at the first start it is no key). Its other steps are built ahead one per idle moment
once it shows and their rows come from pools, so moving between steps makes ≤ 3 views; a step change sets ≈ 10 texts
(the rail, the head, the bar) in its frame.

Ansehen phase 1 (2026-11-29): a series opens its details (built ahead with Ansehen as a near spare, built again for its
own kind about a second after it was handed out: ≈ 72 views in that idle step), the episodes come from a season card, and
a long OK's options are their own frame (`long ok`: App times the long action like a key); the details' bars and meta
lines are made with their page (`ActionBar.Prepare`, `MetaLine.Prepare`), the sheet a row a step. The film details'
first opening stays at 2 / 0 / 3 with the bar (its five buttons bound, not made).

Ansehen phase 2 (2026-11-29): Für dich's key into its third row only moves the layer and swaps the head for the place
(2 / 0 / 0); Studios is built ahead as a far spare of Ansehen like Genres (made in the key's frame it was 218 views, 68
labels, 113 pictures); the film details' first opening stays 1 / 0 / 2 with the shelves (extras, cast, similar) and the
collection's pill made with the page. The Episodes row reads 22 / 9 / 2 in both trees (phase 1's 4e2a2e6 measured again
the same day): its season pills and the first rows are bound in the key's frame; the earlier „1 / 0 / 1“ was not
reproduced. A person's, a collection's and a studio's pages and the order page are made when first opened (one row each).

Ansehen phase 3 (2026-11-29): Zuhause opens on its scenes row since the scenes came (3b51085), so the tool's Room,
Device and Scenes openings had been landing on a scene card („missed“); their paths go one Down further and to a room's
last card now. Profil is the profile picker: its circles are built ahead (four, hidden; made in the key's frame they
were 18 views and 7 labels), the PIN panel with the page. The cold starts are measured without the picker (the tool
turns `profiles.ask` off: the demo has three accounts). The Spulen-Vorschau's memory is a device check: the preview
draws no textures; on a TV it is one tile's texture while scrubbing, at most 2048 wide (≈ 9 MB for Jellyfin's 3200 ×
1800 tiles, ≈ 12.6 MB for the demo's 3200 × 2400), gone when the preview hides, and at most two tile files in the cache
(the demo's: 1.5 MB each).

The views left in a key's frame are a focus rim or seam made at an item's first focus. Texts: at most two per 20 ms
(`TextBudget`); the key's frame of a hovering fairy is 40 ms, so up to four. The settled pages are the same as before
(`/scene` of every opening compared: no difference but the time-dependent music line). Everything built ahead holds
≈ 1,900 views at the start (the pages 1,290 and the views one OK from them; ≈ 3,230 when every view was built ahead,
RSS 93 → 84 MB and .NET 18 → 13 MB in the preview), ≈ 2,500 while Ansehen shows (its overview and genres); a page's far
views go ten minutes after it last showed. Since the review of 2026-11-28 the spares stay behind another app and go at
the return only after 2 minutes or more away (a console switch and back cost a dispose and a rebuild pass of ≈ 600
views before; preview: 2,184 → 2,177 views over a short pause); the overviews' „Darstellung“ panel grows its frame,
then one section per prebuild step (built in one step it was 106 views and 51 labels in the frame after Filmdetails;
now the largest step after any opening is 12 views and 5 labels).

Q60R, 2026-11-28 (the key Return on Start's card ≈ 25 s after a cold start, Einstellungen by navigate; key ms /
the key's frame ms). Before, the Prebuilder ran one step and stopped (CLAUDE.md → Timers): every page was built in its
first key. After: every page is built ≈ 12.8 s after the process started, everything ahead at ≈ 19.3 s.

| Page | before | after | again |
|---|---|---|---|
| Ansehen | 145 / 177 | 20–39 / 42–58 | 2 / 40 |
| Musik | 214 / 243 | 22–27 / 51–57 | 2 / 40 |
| Spielen | 83 / 123 | 10–13 / 41–43 | 2 / 40 |
| Zuhause | 331 / 365 | 9–17 / 47–52 | 2 / 40 |
| Einstellungen | 110 / 131 | 16–46 / 41–85 | 1 / 40 |

Zuhause's build step 317–371 → 186 ms since Alle Geräte's 32 rows come one a step after the pages (Übersicht never
shows them; whatever binds or focuses them first makes the rest); everything ahead then at ≈ 21.5 s. Left over 50 ms on
the TV: the prebuilder's build steps on Start in the first 13 s (a page's constructor in one step, the same cost the
second time, so not JIT: Zuhause 186 ms, Spielen 60–320, Musik 60–110 and its data 140–260, Einstellungen, Suche and
Ansehen 95–135), the
overview's constructor built ahead ≈ 1 s after Ansehen opens (64–150 ms), the live cards' first bind (≈ 80–100 ms per
card; since the review of 2026-11-28 split: the face's lines right after the card, then one control per calm step —
preview's Start ready 515–560 ms instead of 230–310, to be measured on the Q60R), `Glass.Decode` (75–185 ms at the start) and the live TV's channels answer (≈ 70–87 ms). Growing a page's pools a
cell per step (as the spares do) halved Zuhause's build step but moved cells into the first opening (Musik and Zuhause
73 ms): not done then.

The Q60R on 2026-11-28 (after a cold start, the fairy waiting for Start only): prebuild music data 209 ms, home build
176, music build 145, settings 96, search, watch and play build 78–81 ms, frames of 100–446 ms while she hovered.
Since then a page's job is smaller steps (`Host/Prebuilder`): its views, its place on the window (DALi's stage
connection of every view), its pools' cards a few per step inside the page's own job before its data (`GrowMs` 12:
one on the TV; Zuhause's room grid 20 cards, 9 views each, instead of 343 views in one step), Musik's tabs a step before
its data (`Screen.PrepareViews`), and the fairy waits for the pages (docs/parity.md → the fairy). The preview's first
openings did not change with it (key's frame before → after: Musik 2/0/2/2 → 2/0/2/2, Zuhause 2/0/0/2 → 2/0/0/2,
every other opening ≤ 5 views), as the pools are complete before the page's data comes; the steps on the Q60R are to
be read in `/diag` `slowUi` (docs/device-checks.md → 8).

## Slow UI-thread sections

`/diag` `slowUi` (since the start) and `/perf` `slowUi` (since `POST /reset`): every section of main-thread work over
16 ms by origin — a post's or calm step's method ("LibraryPage.Load"), a delayed run, a key ("key Return
(watch/LibraryPage)"), a prebuild step ("prebuild watch build"), a recycling view's binder tick (its bind method),
"texts", "list step", "fairy frame", "config listener <owner>", "<repo> answer <kind>", "picture <handler>" — with its
count, longest and total time. Its first time is also a note (`slow ui <origin>: N ms`). The report lists the run's and
each first opening's top two. The preview's Mac is too fast to show any; on the TV they are the list of what still
holds the UI thread.

## What the numbers mean

- **Frames** are the intervals of Navi's frame loop, the fairy's timer on the UI thread (`Diag.Frame`): 20 ms while
  she flies, 40 ms while she hovers. **late** = over 1.5 × the wanted interval: the UI thread was busy (a key's work,
  a layout, a GC) when her tick was due. DALi renders on its own thread and API 5 has no frame callback, so its own
  render time and the GPU time are not visible (the overlay shows "–"). No frames while she rests: away after 120 s,
  switched off, or the player shows.
- **Keys** are the UI thread's time inside `App.HandleKey` for each key: the focus move and everything the page does
  for it (P20's candidate: the subviews built on their first push in the key's frame; P19's 56 views on the first
  details). DALi's relayout of what the key changed comes after it and shows in the next frame interval.
- **CPU %** is the process's CPU time during the step over its wall time (100 % = one core).
- **Memory**: PSS from `/proc/self/smaps` where the TV lets the app read it (Android's numbers are PSS), else RSS
  from `/proc/self/status`, else .NET's working set (the Mac). `Tizen.System.ProcessMemoryUsage` throws
  UnauthorizedAccess on the Q60R (docs/research/player-tizen.md §9). **graphics** = the PSS of the GPU's and display
  buffers' mappings found by name (mali, dri, pvr, ion, dma-buf, tbm …; smaps only); 0 where the driver maps them
  without page accounting, as Android's emulator shows 0. The report lists every device mapping it saw, so the round
  shows which names this TV uses. **.NET** = the managed heap, **anonymous** = smaps' Anonymous / status' RssAnon.
- **views** = the shown page's view tree; **window views** = every view in every layer (prebuilt pages included; the
  performance plate excluded).

The same numbers live in the app: **Einstellungen → System → Entwicklung → Leistungsanzeige** (`debug.perfOverlay`)
shows them once a second in the top right corner (frames of that second, the late ones in it and since it is on,
p50/p90/max, CPU, memory every 5 s, page and views, the last and the slowest key).

## Open device checks of the round

- `/proc/self/smaps` and `/proc/thread-self/stat` readable from the app on Tizen 5 and 7 (the report's memory
  source says smaps / status); which device mappings appear and whether graphics is more than 0.
- The overlay on the TV: position and font like Android's debug shot (`android-ref`, `debug/01-perf-overlay`, taken in
  the old design; the plate is the same); with it on, moving the focus on Start must not raise `late` against a run
  with it off (its label changes, at most seven a second).
- Cold start against 2026-11-21 (first frame 1.2–2.0 s on the Q60R) and the 150 ms hitch about 0.5 s after the first
  frame (`/diag` notes `slow frame`).
- PSS on Start (Android's emulator, 2026-11-24: ≈ 58.5 MB) and the growth after every page — never measured on either
  TV (review 2026-11-28, a major finding: Samsung ends apps under memory pressure); also after a short trip to another
  app against one of 2+ minutes (the spares stay for less than 2 minutes now).
- Per page: late frames and the slowest keys; the guide; the player's panel.
- First openings (`--first`): every opening's key frame on the Q60R against the preview's counts (target: no frame over
  80 ms; before: 123–737 ms), how long building ahead takes after a cold start (`/diag` `built ahead <page>` and
  `prebuild idle`), and whether a spare built 1 s after a key shows as a hitch while the fairy hovers.

Results: the report's tables go into Tizen's CLAUDE.md as „Measured on the Q60R (date)“ / „Measured on the Frame
(date)“, the raw files stay in `build/measure/`.
