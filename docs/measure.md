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
NAVI_PREVIEW_PORT=8799 python3 -I tools/measure.py preview --first --only "Wizard,Episodes"   # only those openings
```

The design and Start's look are the running app's (`ui.design`, `ui.designMode`, `ui.startStyle`): set them in the
preview's `data/config.json` (with `setup.done` and `ui.demo` true) and start it again with `--no-build` for each table
below.

Options: `--runs` (cold starts, TV 5, preview 3), `--key-gap` (s between keys, 0.3 like `scripts/preview.sh key`),
`--settle` (s after opening a page, TV 2.5), `--tail` (s after a step's last key, 1.5), `--out` (default
`build/measure/`, git-ignored). About 5 minutes on a TV. It prints a Markdown report and writes it with the raw readings
(`<ip>-<date>.md`, `.json`).

Pictures after a revisit (2026-12-05: Fokus's Filme stayed on its placeholders after Anfragen) have a check of their own
in the preview: `NAVI_PREVIEW_PORT=8799 python3 -I tools/revisit_check.py --design focus,clear` opens a page, goes away
(another section, a view and Back, the same details again, a look and back, another app) and comes back; a placeholder
on screen after the settle time fails its path (≈ 4 minutes per design).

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
tabs; Genres and Studios are Klar's tabs only. Musik, Spielen and Zuhause have Fokus groups of their own too, and the
header's tools (bell, Suche, Profil) Fokus's path from Start (`FOCUS_PATHS`: Down, Up to the row's title, Up to the
path's „Home“, then right). With Start „Vollbild“ (`ui.startStyle` fullscreen) Start keeps its focus and the tools are
reached along the navigation's tabs (`FULLSCREEN_PATHS`). Before each opening the tool waits until nothing is queued for
building ahead (at most 12 s; `/perf` `ui.prebuilding`), so an opening meets what its setup's pages build ahead (the
wizard is opened from Einstellungen, which builds it ahead). The memory rows list each built page's views
(`/perf` `ui.pageViews`).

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

The setup wizard (2026-12-04; since 2026-12-05 built ahead while
Einstellungen shows, see the perf round below): a subpage made when it is opened (the screen, its rail and Willkommen: 217 views in that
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

### The perf round of 2026-12-05 (both designs, after Klar/Fokus as skins)

Preview, every first opening in Klar, Fokus dark, Fokus light and Klar with Start „Vollbild“ (NAVI_CLOCK=21:30, demo
data). Each cell: views / labels / texts made or set in the key's frame, then (in brackets) the most views / labels in
one frame after it (building ahead again, rows bound in steps); „key … ms“ where the frame loop rests (the player); ·
not in that design's list.

| Opening | Klar | Fokus dark | Fokus light | Vollbild (Klar) |
|---|---|---|---|---|
| Ansehen | 2/0/0 (0/0) | 3/0/2 (0/0) | 3/0/2 (0/0) | 2/0/0 (78/30) |
| Filme (tab) | 0/0/0 (0/0) | 2/0/2 (0/0) | 2/0/4 (0/0) | 0/0/0 (0/0) |
| Film details | 2/0/2 (64/23) | 0/0/2 (0/0) | 0/0/2 (0/0) | 2/0/2 (64/23) |
| Film details, another | 2/0/4 (64/23) | 0/0/2 (53/19) | 0/0/2 (0/0) | 2/0/4 (64/23) |
| Serien (tab) | 1/0/2 (1/0) | 0/0/2 (0/0) | 0/0/2 (0/0) | 1/0/2 (1/0) |
| Series details | 2/0/2 (94/34) | 0/0/4 (0/0) | 0/0/2 (0/0) | 1/0/2 (94/34) |
| Episodes | 4/0/2 (1/0) | 0/0/1 (2/0) | 2/0/4 (0/0) | 4/0/2 (1/0) |
| Options (long OK) | 2/0/2 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) | 2/0/4 (0/0) |
| Für dich, lower row | 2/0/0 (0/0) | 2/0/0 (0/0) | 2/0/0 (0/0) | 2/0/0 (0/0) |
| Alle (overview) | 1/0/2 (2/0) | 0/0/0 (0/0) | 0/0/0 (0/0) | 3/0/4 (0/0) |
| Genres | 3/0/4 (0/0) | · | · | 3/0/2 (0/0) |
| Studios | 2/0/2 (0/0) | · | · | 2/0/2 (0/0) |
| Darstellung (panel) | 2/0/0 (0/0) | 0/0/0 (0/0)¹ | 0/0/2 (0/0)¹ | 2/0/0 (0/0) |
| Anfragen | 2/0/2 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) | 2/0/4 (0/0) |
| Request list (row title) | 2/0/2 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) |
| Request title | 1/0/4 (0/0) | 0/0/4 (0/0) | 0/0/4 (0/0) | 1/0/2 (0/0) |
| Request sheet | 1/0/2 (0/0) | 1/0/2 (0/0) | 1/0/2 (0/0) | 1/0/2 (0/0) |
| Meine Anfragen | 0/0/2 (0/0) | 0/0/4 (0/0) | 0/0/0 (0/0) | 0/0/4 (0/0) |
| Musik | 2/0/4 (0/0) | 2/0/4 (1/0) | 2/0/4 (1/0) | 2/0/2 (10/6) |
| Album | 1/0/2 (0/0) | 0/0/4 (0/0) | 0/0/2 (0/0) | 1/0/2 (0/0) |
| Audioausgabe | 1/0/0 (2/0) | 0/0/1 (0/0) | 0/0/2 (0/0) | 3/0/2 (0/0) |
| Volume (sheet) | 1/0/2 (0/0) | · | · | 1/0/2 (0/0) |
| Gäste (sheet) | 1/0/2 (0/0) | 1/0/4 (0/0) | 1/0/4 (0/0) | 1/0/4 (0/0) |
| Music player | 3/0/4 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) | 3/0/4 (0/0) |
| Alben (library) | 3/0/2 (0/0) | · | · | 3/0/2 (0/0) |
| Spielen | 1/0/0 (0/0) | 1/0/1 (0/0) | 1/0/1 (0/0) | 1/0/0 (20/11) |
| Apps | 2/0/0 (0/0) | 3/0/1 (0/0) | 3/0/1 (0/0) | 2/0/0 (0/0) |
| App stage | 2/0/4 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) |
| App options (long OK) | 2/0/4 (0/0) | 2/0/4 (0/0) | 2/0/2 (0/0) | 2/0/4 (0/0) |
| Zuhause | 3/0/2 (0/0) | 1/0/1 (0/0) | 1/0/1 (0/0) | 3/0/4 (32/15) |
| Room | 2/0/2 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) | 2/0/2 (0/0) |
| Device | 1/0/2 (0/0) | 0/0/4 (0/0) | 0/0/2 (0/0) | 1/0/4 (0/0) |
| Scenes | 2/0/2 (0/0) | 0/0/3 (0/0) | 0/0/2 (0/0) | 2/0/2 (0/0) |
| Einstellungen | 2/0/0 (30/10) | 0/0/1 (37/16) | 0/0/1 (26/9) | 2/0/0 (29/9) |
| Category | 2/0/2 (8/2) | 0/0/4 (12/3) | 0/0/2 (12/3) | 2/0/2 (8/2) |
| Choice | 2/0/2 (0/0) | 0/0/4 (0/0) | 0/0/4 (0/0) | 2/0/2 (0/0) |
| Benachrichtigungen (panel) | 2/0/4 (0/0) | 0/0/0 (0/0) | 0/0/0 (0/0) | 2/0/2 (0/0) |
| Suche | 2/0/2 (9/5) | 0/0/1 (14/4) | 0/0/1 (14/4) | 2/0/2 (9/5) |
| Profil | 2/0/4 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) | 2/0/4 (0/0) |
| Wizard | 0/0/0 (139/65) | 0/0/0 (0/0) | 0/0/0 (0/0) | 0/0/0 (139/65) |
| Wizard, next step | 2/0/11 (0/0) | 0/0/11 (0/0) | 0/0/11 (0/0) | 2/0/11 (0/0) |
| Wizard, skip | 1/0/9 (0/0) | 0/0/9 (0/0) | 0/0/9 (0/0) | 1/0/9 (0/0) |
| Video player | key 7.8 ms (0/0) | key 0.0 ms (0/0) | key 0.1 ms (0/0) | key 3.5 ms (0/0) |
| Console (HDMI view) | 2/0/2 (0/0) | · | · | 2/0/2 (0/0) |
| Profil, OK | – | 0/0/0 (0/0) | 0/0/0 (0/0) | – |
| Artist | · | 0/0/4 (0/0) | 0/0/4 (0/0) | · |
| Alben (section) | · | 0/0/2 (0/0) | 0/0/1 (0/0) | · |
| Carousel step | · | 0/0/2 (1/0) | 0/0/2 (1/0) | · |
| Quellen | · | 0/0/2 (0/0) | 0/0/4 (0/0) | · |

¹ This round's Fokus „Darstellung (panel)“ measured the bell: measure.py's path (Right × 4 from the section switch)
ended on the header's first tool since the bell came; Right × 5 reaches the views tool (fixed in 2f96eed). Re-measured
on the right path after the leftovers below (2026-12-05): Fokus dark 0/0/0 (0/0), Fokus light 0/0/2 (0/0).

- Klar, Start after a cold start: window views 1791, managed 15 MB; watch 460, home 396, music 234, search 148, play 142, settings 100
- Klar, Start after the first openings: window views 8305, managed 35 MB; watch 3754, home 1200, music 1035, wizard 730, search 532, settings 295
- Fokus dark, Start after a cold start: window views 1433, managed 12 MB; search 262, home 246, music 174, settings 158, watch 119, start 92
- Fokus dark, Start after the first openings: window views 6653, managed 31 MB; watch 2222, home 949, music 849, wizard 716, search 673, settings 511
- Fokus light, Start after a cold start: window views 1421, managed 12 MB; search 262, home 246, music 174, settings 158, watch 107, start 92
- Fokus light, Start after the first openings: window views 6653, managed 32 MB; watch 2222, home 949, music 849, wizard 716, search 673, settings 511
- Vollbild (Klar), Start after a cold start: window views 2048, managed 12 MB; watch 699, home 396, music 234, search 148, play 142, settings 100
- Vollbild (Klar), Start after the first openings: window views 8318, managed 45 MB; watch 3754, home 1200, music 1035, wizard 730, search 532, settings 287

Fixed in this round (before → after, the key's frame unless said):

- **The setup wizard from Einstellungen**: 216 / 73 / 63 → 0 / 0 / 0. Einstellungen names it as a page it opens
  (`Screen.Opens`): the Prebuilder builds the wizard's screen while Einstellungen shows, then its steps' plan, the rail
  and its first step with their texts (`WizardScreen.BuildAhead`: an opening that finds the same plan keeps them); the
  other steps one per idle moment once it shows (all of them hold ≈ 720 views, the first ≈ 220). Unused for ten minutes,
  its steps go (`DropStale`) and Einstellungen builds them again. A step change still sets 6–11 texts (rail, head, bar).
- **Klar's Episodes** (from a season card): the frame after the key made the season pills (3 seasons: 21 views, 9
  labels) → 1 / 0; `PillStrip` grows four pills ahead with its page (`IGrowable`).
- **The video player** (Klar): the key 17.3 ms (the slowest `slowUi` of the run: the overlay and the menu's bar and
  panels, ≈ 150 views) → ≈ 7 ms; Ansehen builds them ahead after its likely views (`PlayerSpare`, both designs; a
  memory trim drops them).
- **Fokus's Category**: 12 / 3 → 0 / 0 (its pools ahead: 14 rows, 8 headings).
- **Fokus's details**: the spare made again a second after one was handed out was 98 views and 39 labels in one idle
  step → the menu's ten rows come a step later (`FocusDetailsPage.GrowAhead`): Film details 0 after.
- tools/measure.py: the Fokus paths that missed (Musik's Album, Artist, Audioausgabe's Backs, Alben, Gäste; Zuhause,
  Room, Device, Scenes; Suche, Profil, the bell) and the full-screen Start's; „Profil, OK“ (the picker's OK on the
  profile in use: 0 views in its frame in every run; the 42 views once seen there were not reproduced).

Left, with the reason: the frames after a key that show 30–140 views are idle steps of building ahead, a second after
the key (the Prebuilder waits that long): Einstellungen's far views and the wizard (30–37), Suche's (9–14), Klar's
details and series details made again as spares (64 / 23, 94 / 34: Klar's details make their page in one step, Fokus's
grow their menu a step later), the wizard's next steps once it shows (139 / 65), and with Start „Vollbild“ the pages'
far views that were still queued when the navigate came (Ansehen 78 / 30, Zuhause 32 / 15). The views left in a key's
frame (≤ 4) are a rim or seam made at an item's first focus. „Profil, OK“ has no key frame in Klar's runs: it comes
after the console's start, whose return leaves the frame loop resting until the next key (0 / 0 / 0 when measured
alone). Memory: everything built after the first openings holds 6,650 (Fokus) to 8,300 (Klar) views, Ansehen alone
2,200 / 3,750 (its far views, Anfragen's section and its sheets, the overview's looks); its far views go after ten
minutes, the wizard's steps too.

Done right after the round (2f96eed, „Perf leftovers“; preview, the whole list in Klar and Fokus dark):

- **Changing the look in „Darstellung“**: `RecyclingGrid` keeps a pool per look (`Reshape`, `GrowKind`): another look's
  cells wait hidden and come back; Klar's overview and Fokus's „Alle“ grow the other looks' pools a card per idle step
  once opened. Look change in the key's frame: Klar 208 / 336 views → 0 / 0, Fokus 210 / 208 / 420 → 0 / 0 / 0.
- **The request sheet** of a long series: its rows up to the last ticked season at once, the rest one per 40 ms tick
  (15 seasons: 72 views → 2).
- **Episodes** (Klar): the first-focus rims built ahead (`FocusItem.PrepareLook` in `StackPage.PrepareFocus`: a view's
  default focus, its back item, a grid's first cell): 4 → 0–1 views in the key's frame.
- Memory after the first openings, as the pools per look stay: Klar 8,305 → 9,311 window views, Fokus 6,653 → 8,404.

### Profil hinzufügen, Zuhause's slide, Meine Anfragen (Android eaa8f4c, 2026-12-05)

Preview, demo data, `--first --only` the new openings (same format as above; Vollbild = Klar with Start „Vollbild“):

| Opening | Klar | Fokus dark | Fokus light | Vollbild (Klar) |
|---|---|---|---|---|
| Profil | 2/0/2 (0/0) | 2/0/4 (0/0) | 2/0/4 (0/0) | 2/0/2 (0/0) |
| Profil hinzufügen (sheet) | 0/0/1 (0/0) | 0/0/4 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Profil, OK | 0/0/0 (0/0) | 0/0/0 (0/0) | 0/0/0 (0/0) | 0/0/2 (0/0) |
| Meine Anfragen | 0/0/1 (0/0) | 0/0/2 (0/0) | · | · |
| Vollbild: Zuhause slide | · | · | · | 0/0/3 (0/0) |

The sheet is built ahead with the picker (a step after its circles: the tile, then the sheet with its buttons' rims,
`ProfileAddSheet.PrepareLooks`); its first measure showed 1 view in Klar (the „Schliessen“ pill's rim at its first
focus) before the rims were made ahead. Opening it binds four texts and starts the flow; the QR card is made on a
worker. measure.py's paths: Right × 3 from the active profile reaches the tile (Fokus: Down from the header's profile
tool first — the picker opened from it keeps the focus there; one more Right leaves for the header); Zuhause's slide
from the full-screen Start's menu (Up, Left × 4, Right × 3 to Apps, the measured Right shows Zuhause's slide).

### The genre row and the request title's trailer (Android 5745d5d, 560a65b, 67da25a, 2026-12-05)

Preview, demo data, `--first --only` Ansehen's openings in their order (same format as above; · not in that design's
list). The new openings: „Genres as a row (panel)“ (the panel's „Genres“ to „Als Leiste“: the panel bound again around
the entry, the row's tabs bound), „Genre chosen (row)“ (Science-Fiction: the grid in Poster), „Genre row, Alle“ (the
overview by genre again), „Genres in the menu (panel)“ (back), „Request title, Trailer“ (Klar: Right to the bar's
„Trailer“; Fokus: Down to „▶ Trailer“).

| Opening | Klar | Fokus dark | Fokus light |
|---|---|---|---|
| Filme (tab) | 0/0/0 (0/0) | 0/0/2 (2/0) | 2/0/2 (0/0) |
| Darstellung (panel) | 2/0/0 (0/0) | 0/0/0 (0/0) | 0/0/2 (0/0) |
| Look change | 0/0/2 (0/0) | 0/0/2 (1/0) | 0/0/4 (1/0) |
| Genres as a row (panel) | · | 0/0/4 (0/0) | 0/0/2 (0/0) |
| Genre chosen (row) | · | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Genre row, Alle | · | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Genres in the menu (panel) | · | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Anfragen | 2/0/2 (0/0) | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Request title | 1/0/4 (0/0) | 0/0/4 (0/0) | 0/0/2 (0/0) |
| Request sheet | 1/0/2 (0/0) | 1/0/2 (0/0) | 1/0/2 (0/0) |
| Request title, Trailer | 1/0/0 (0/0) | 0/0/0 (0/0) | 0/0/0 (0/0) |

What keeps them at that: the row's 24 tabs are made with the page (`TabStrip.Pool`) and only bound (texts through the
text budget) when the genres come; the panel is bound again, not made; a genre chosen from the overview by genre shows
the grid in Poster, whose cells grew ahead while the overview showed by genre (`RecyclingGrid.GrowKind` now grows the
kind shown while it has no cells: before, the first filter or genre from the overview by genre made ≈ 35 posters in the
key's frame). The Trailer buttons are made ahead (Klar's bar `Prepare(2, 0)`, Fokus's with its page) and shown when the
answer comes, after the opening's frame. Klar's „Request title, Trailer“ 1 view: the „Trailer“ pill's rim at its first
focus. An `--only` run that skips the openings before it can show a page not built ahead yet (Klar's Anfragen 3/1 alone,
2/0 in order). `tools/revisit_check.py --design focus,clear`: every path ok, also with the row on and a genre chosen.

### Header sections, the A–Z bar, the scroll fade, System's versions (Android 9f943a1, 2026-12-05)

Preview, every first opening in Klar, Fokus dark and Fokus light (NAVI_CLOCK=21:30, demo data; same format as above:
views / labels / texts in the key's frame, then the most views / labels in one frame after it; · not in that design's
list). Fokus's panel openings (from „Film details, another“ to „Genres in the menu“) are from a second run on fresh
data with `--only`: the full run still walked the panel by its old order (the „Genres“ row is the ninth since the
„A–Z-Leiste“ came after „Reihenfolge“: `measure.py` now goes Down × 8), and the earlier preview had a library view of
the manual checks kept. New: „A–Z bar off (panel)“ / „A–Z bar on (panel)“ (the same cells at other gaps: 0 views, one
text, the panel's value).

| Opening | Klar | Fokus dark | Fokus light |
| Ansehen | 2/0/0 (0/0) | 3/0/2 (0/0) | 3/0/2 (0/0) |
| Filme (tab) | 0/0/0 (0/0) | 0/0/0 (7/2) | 0/0/2 (7/2) |
| Film details | 1/0/4 (64/23) | 0/0/2 (53/19) | 0/0/2 (53/19) |
| Film details, another | 1/0/2 (64/23) | 0/0/2 (53/19) | 0/0/2 (0/0) |
| Serien (tab) | 1/0/2 (1/0) | 2/0/2 (0/0) | 0/0/2 (2/0) |
| Series details | 1/0/2 (94/34) | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Episodes | 1/0/2 (1/0) | 2/0/2 (0/0) | 0/0/1 (2/0) |
| Options (long OK) | 2/0/2 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) |
| Für dich, lower row | 2/0/0 (0/0) | 0/0/0 (0/0) | 0/0/0 (0/0) |
| Alle (overview) | 0/0/2 (7/2) | 0/0/0 (0/0) | 0/0/0 (0/0) |
| Genres | 0/0/2 (0/0) | · | · |
| Studios | 0/0/2 (0/0) | · | · |
| Darstellung (panel) | 0/0/0 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Look change | 2/0/0 (0/0) | 0/0/2 (1/0) | 0/0/2 (1/0) |
| Look change back | 0/0/4 (0/0) | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Anfragen | 2/0/4 (0/0) | 0/0/2 (0/0) | 0/0/0 (0/0) |
| Request list (row title) | 0/0/4 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Request title | 1/0/2 (0/0) | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Request sheet | 1/0/2 (0/0) | 1/0/2 (0/0) | 1/0/2 (0/0) |
| Request title, Trailer | 1/0/0 (0/0) | 0/0/0 (0/0) | 0/0/0 (0/0) |
| Meine Anfragen | 0/0/2 (0/0) | 0/0/0 (0/0) | 0/0/2 (0/0) |
| Musik | 2/0/4 (0/0) | 2/0/4 (1/0) | 2/0/2 (1/0) |
| Album | 0/0/4 (0/0) | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Audioausgabe | 2/0/2 (0/0) | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Volume (sheet) | 1/0/2 (0/0) | · | · |
| Gäste (sheet) | 1/0/2 (0/0) | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Music player | 1/0/2 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Alben (library) | 3/0/2 (0/0) | · | · |
| Spielen | 1/0/0 (0/0) | 1/0/1 (0/0) | 1/0/1 (0/0) |
| Apps | 2/0/0 (0/0) | 3/0/1 (0/0) | 3/0/1 (0/0) |
| App stage | 2/0/2 (0/0) | 2/0/4 (0/0) | 2/0/4 (0/0) |
| App options (long OK) | 2/0/4 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) |
| Zuhause | 3/0/2 (0/0) | 1/0/2 (0/0) | 1/0/2 (0/0) |
| Room | 0/0/4 (0/0) | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Device | 1/0/2 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Scenes | 0/0/2 (0/0) | 0/0/3 (0/0) | 0/0/2 (0/0) |
| Einstellungen | 2/0/0 (30/10) | 0/0/1 (26/9) | 0/0/1 (37/16) |
| Category | 2/0/2 (8/2) | 0/0/2 (12/3) | 0/0/2 (12/3) |
| Choice | 2/0/4 (0/0) | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Benachrichtigungen (panel) | 2/0/2 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Suche | 2/0/2 (9/5) | 0/0/1 (14/4) | 0/0/1 (14/4) |
| Profil | 2/0/2 (0/0) | 2/0/2 (0/0) | 2/0/2 (0/0) |
| Profil hinzufügen (sheet) | 0/0/4 (0/0) | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Wizard | 0/0/0 (139/65) | 0/0/0 (0/0) | 0/0/0 (0/0) |
| Wizard, next step | 1/0/6 (1/0) | 0/0/6 (0/0) | 0/0/6 (0/0) |
| Wizard, skip | 1/0/9 (0/0) | 0/0/9 (0/0) | 0/0/9 (0/0) |
| Video player | key 1.3 ms | key 0.2 ms | key 0.0 ms |
| Console (HDMI view) | 1/0/3 (0/0) | · | · |
| Profil, OK | – | 0/0/0 (0/0) | 0/0/0 (0/0) |
| Look change, another | · | 0/0/4 (0/0) | 0/0/4 (0/0) |
| A–Z bar off (panel) | · | 0/0/1 (0/0) | 0/0/1 (0/0) |
| A–Z bar on (panel) | · | 0/0/1 (0/0) | 0/0/1 (0/0) |
| Genres as a row (panel) | · | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Genre chosen (row) | · | 0/0/2 (0/0) | 0/0/4 (0/0) |
| Genre row, Alle | · | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Genres in the menu (panel) | · | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Artist | · | 0/0/2 (0/0) | 0/0/2 (0/0) |
| Alben (section) | · | 0/0/4 (0/0) | 0/0/1 (0/0) |
| Carousel step | · | 0/0/2 (1/0) | 0/0/3 (1/0) |
| Quellen | · | 0/0/2 (0/0) | 0/0/2 (0/0) |

Every opening in every design: at most 3 views and no label in the key's frame. The fade adds no view: it only sets the
opacities of the pieces an edge cuts (`Basics.FadeChildren`, a grid's placed rows), animated with the scroll; a bar-only
switch moves the same cells (`RecyclingGrid.PlaceCells`). Header sections that stand whole make no view either (the
pool of parts, a line view per part made with it). `tools/revisit_check.py --design focus,clear`: every path ok (16 in
Fokus, 13 in Klar, every picture back).

- Klar, Start after a cold start: window views 1796; after the first openings 9339
- Fokus dark, Start after a cold start: window views 1494; after the first openings 8513 (watch 3568, search 1098, home 949, music 849, wizard 716, settings 523)

### The UI-thread audit of 2026-12-05

Read for file work, blocking waits, timers, animations, unguarded callbacks, late answers, missing building ahead and
duplicated helpers (Ui/Focus, Ui/Kit, Ui/Stack, Ui/Start, Theme, Host, the wizard, the newer Klar pages, the player).
Fixed:

- Start's Apps card listed every TV app (≈ 300, an IPC each) during the cold start, and Start's loading — so the fairy
  and everything built ahead — waited for it: the cold start answers from the last run's list (`data/apps_list.json`),
  the TV is asked once the warm-up ended (`Apps.StartCalm`); only the very first start lists them at once.
- Colour fields fetched their remote pictures on ImageCache's threads (every download's) without a limit: the newest
  three fetches stay, an older one is cancelled (`PictureFields`).
- Suche's recent searches were read and parsed on the UI thread (its page's constructor, built ahead): read on a worker
  at the start (`SearchRepo.Warm`).
- The wizard's close of the phone page's PIN wrote secrets.json on the UI thread: on a worker.
- The bell's list was built ahead at a fixed 8 s, inside the start's calm window: it waits for the warm-up.
- The header's profile ring was baked on the UI thread at first use: through `Shapes.Get`.
- Late answers without `HasBody()` (Musik's count, both Audioausgaben's group failures, the player's poster, Fokus's app
  count); the pointer's wheel read the event outside `Ui.Safe`; the HDMI view's retry ran inside its timer's tick (a
  retry asked there would have been stopped with it); Klar's scene and favourites pages are built ahead with Zuhause.
- Duplicates: the header's profile initial (Klar's, Fokus's, the full-screen Start's: now `Kit/ProfileNames.ActiveInitial`),
  Fokus's `Show(view, on)` copies (`ViewShows.Show`).

Left (the clock and the header's tools were merged in perf round 2: FocusHeader already used `Kit/DateClock`, and the
right end of FocusHeader and the full-screen Start is one `Kit/ToolRow`): `SpotlightParts.Over` and `GlassCard.Over` round
differently (merging them moves colours by a level). Done since (2f96eed): the request sheet's season rows past the ones
made ahead come one per 40 ms tick (15 seasons: 72 views → 2 in the key's frame); `RequestsSection.BindMine` skips the
answer it bound already (one bind per load); Fokus's „Nur eingeschaltete“ updates the board in place
(`FocusBoard.Update`: only rows that show another device now), and new groups bind the focus row at once, the rest on
the board's ticker (Klar's `DeviceBoard` too: 32 rows were 64 texts in the key's frame).

### The Q60R's /diag of 0.2.0 and perf round 2 (2026-12-05)

Navi 0.2.0 (main 30f4333) on the living-room Q60R, the owner: „es lagt zum Teil deutlich wenn content cover geladen
werden“. Its `/diag` `slowUi` (**TV**, the longest of each origin): pictures `picture FocusItem.LoadPicture` 32 ms,
`ImageCache.Work` 32 (the hand-out's post, a lambda written in `Work`: the name misled), `pictures` 19, `Shapes.Get` 40
(a picture set after its mask's bake), `MusicForYouPage.MakeRow` 72 (a row's bind), `AsyncCache.Get` 78 (5×),
`LibraryPage.Load` 114, `NaviMedia answer because` 49, `NaviLiveTv answer channels` 75; Start
`Notifications.EnsureLoaded` 191, `LiveCard.Step` 193, `later` 193 (19×, the steps above counted again), `HomeRepo.Fetch`
68, `Notifications.Poll` 41, `NotifyBell.GrowAhead` 46, `Apps.All` 60, `ConsolesPage.QueueSheets` 32; the prebuild steps
`play build` 316, `home build` 216, `settings build` 196, `apps build` 134, `watch build` 72, `music build` 59.

What the preview's counts say about them (`prebuild <page> build` notes, Klar, demo data): Ansehen's build made 108
views / 48 labels (TV 72 ms), Musik's 106 / 45 (59 ms), Spielen's 40 / 15 (316 ms), Apps' 52 / 25 (134 ms). The TV's
time does not follow the views: the pages with much code of their own were the slow ones, each once — the JIT of that
code on the UI thread (design-on-nui.md's 20–30 ms per card of 2026-11-21 included it too). Causes and fixes:

- **Compiling on the UI thread** (the prebuild steps, the first answers' binds, `LiveCard.Step`, `MakeRow`): `JitWarm`
  prepares Navi's own methods on a thread below normal priority from the start (preview: 14,600 methods in 0.4 s;
  `jit: …` in `/diag`).
- **Pictures' corners by DALi's alpha mask** (a mask texture per size, the mask applied per picture, a PixelArea window
  for a wide stage; the TV's `Shapes.Get` 40 ms was one picture set): `RoundPictures` bakes the corners into a PNG of
  exactly the view's size on two own threads (preview: a 1280×720 art to 264×198 in 5–13 ms, 70–150 KB);
  `debug.pictureMask` true keeps the mask for the A/B on the TV. Every picture from a worker reaches its view through
  `Pictures.HandOut`: ≤ 3 and ≤ 4 ms of the UI thread per 20 ms (before: ImageCache's 3 per 20 ms only; the shapes'
  late bakes came at once). No picture fades in by itself (only the page backgrounds cross-fade).
- **Start:** the bell's first poll asked every plugin's state on the UI thread (191 ms with its listeners): on a worker,
  listeners only on a change; its list's frame in three steps (was one of ≈ 25 views); a live card's step binds the
  face, or makes one control, or swaps them (was: face + control, or control + swap); `HomeRepo.Fetch` applies only
  changed states; `Apps.All` tells each listener in its own post, named; `LibraryPage.Load`'s guide ahead in two steps.
  PictureFields: keys hashed once, a memory hit touches its file on a worker (the trim by time could delete a file the
  index still handed out).
- **Building ahead:** `Basics.Ahead` parts in grow steps of their own (Spielen's consoles in both designs, Zuhause's
  tiles, Suche's lower keyboard rows in both, Einstellungen' first explanation, Fokus's split page's options), flushed
  when the page shows. By `tvCost` (the lasting cost without the JIT, Klar): Zuhause's build 124 → 64 ms, Suche's 106
  → 52, Spielen's 40 → 27 (its consoles 41 in their own step); Fokus: Einstellungen 116 → 91, Suche 158 → 88.

First openings (preview, Klar and Fokus dark, the whole list): the key's frame unchanged (views ≤ 4, no label); the
pictures set in a key's frame or the frame after it fewer (Klar's Benachrichtigungen 15 → 9, Meine Anfragen 9 → 0 in
the key's frame); memory on Start after a cold start 1,794 window views, .NET 14–21 MB (unchanged within the run's
spread).

Left: Fokus's Einstellungen and Suche builds ≈ 90 ms and Klar's spares built ahead (details 64 / 23, series details
94 / 34: ≈ 95–110 ms by `tvCost`) are over the 80 ms aim; whether the JIT was the TV's cost, and the picture A/B, are
the next TV session's (docs/device-checks.md → Pictures, the start and building ahead).

### Filme ↔ Serien on the Q60R (2026-12-05, the owner's „Absturz“)

The owner, on main 3e4c0a3 (Fokus, the full-screen Start, the household's Jellyfin library: Filme in Kompakt, Serien in
Poster by genre): „Auf dem Q60R stürzt Navi ab, wenn die Ansehen-Content-Seiten laden und ich zu schnell wechsle“,
then „als ich die Seiten Filme und Serien gewechselt habe“. Reproduced on the TV with the header's switch (Up to the
section, Left/Right, OK; Down into the titles while their posters load; a script reading `ui.json`'s focus so OK only
lands on Filme or Serien) and `/perf` after each switch:

| Q60R, Fokus | before (3e4c0a3 + the run log) | after |
|---|---|---|
| switches | 45 | 30 |
| OK on the section (the key's frame) | 0.6–1.4 s at first, rising to 12.2 s (234 s held in 45 keys) | median 19 ms, 29 of 30 ≤ 63 ms; one 1.6 s (the first show of Kompakt's grid) |
| window views (Ansehen's page) | 4,931 → 33,323 (30,261) | 4,602 → 5,715, flat from the 22nd switch |
| RSS / PSS | 133 / 88 → 316 / 271 MB | 133 / 89 → 154 / 110 MB |
| .NET heap | 9 → 41 MB | 9 → 15 MB |

The cause: `FocusWatchScreen.SwitchSection` asked the stack for a `FocusAllPage` while one was on top; the pool had
none (the one built ahead was on the stack), so every switch made a whole overview in the key's frame, and
`ViewStack.Replace` then retired the old overview as the spare and removed it again with the new page's type — hidden in
the page's layer with nothing holding it: ≈ 700 views and their textures' handles per switch, never disposed. Keys
pressed during a stall queue behind it, each another overview. No exception and no low-memory signal in the run log
(`previousRun` after the reinstall: `terminated`, peak RSS 309 MB); the TV kept the process up to 316 MB here, so the
owner's end was most likely the TV ending an app frozen for many seconds or short of memory after more switches — the
run log names it next time (`running` = no Terminate). Fix: the overview on top shows the other library itself
(`Replace` with the same view), and `ViewStack` takes only the page itself out of the pool (two views of a type
alternate through it; `StackChecks.ReplaceAlternatesTwoViewsOfOneType`). Fokus's music sections had the same pattern.
Left: the first show of a library's grid look after a cold start (1.1–1.6 s on the TV, before and after: the look's
pool when the overview built ahead had another look) — docs/device-checks.md.

## Slow UI-thread sections

`/diag` `slowUi` (since the start) and `/perf` `slowUi` (since `POST /reset`): every section of main-thread work over
16 ms by origin — a post's or calm step's method ("LibraryPage.Load"), a delayed run, a key ("key Return
(watch/LibraryPage)"), a prebuild step ("prebuild watch build"), a recycling view's binder tick (its bind method),
"texts", "list step", "fairy frame", "config listener <owner>", "<repo> answer <kind>", "picture <handler>" — with its
count, longest and total time. Its first time is also a note (`slow ui <origin>: N ms`). The report lists the run's and
each first opening's top two. The preview's Mac is too fast to show any; on the TV they are the list of what still
holds the UI thread.

The preview has two helpers for them (perf round 2, 2026-12-05). `NAVI_SLOW_MS=<ms>` given to `scripts/preview.sh
start` lowers the threshold (its slowUi then lists the Mac's longest sections). And `/diag` `tvCost` (since the
start) and `/perf` `tvCost` (since the reset) estimate each section's lasting cost on the Q60R from the stand-in's
counts of the work it gave DALi (`Diag.TvViewMs` …: 0.3 ms a view, 0.8 a label, 0.5 a text, 0.3 a picture; fitted to
the Q60R's prebuild steps of Ansehen and Musik), listed over 10 ms; the preview also notes every prebuild step's counts
(`prebuild <page> <step>: N views, M labels, …`). The Mac's own times are no guide: a page it builds in 3 ms took the
Q60R 316 ms, most of it compiling the page's code the first time (`JitWarm`).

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
