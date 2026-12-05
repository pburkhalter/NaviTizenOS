# Navi's designs on Tizen

Navi carries several designs (Android's `docs/designs.md`, owner 2026-12-01: „ein zweites Design … muss modular sein“):
a design is its tokens and pictures plus the code that lays out its pages; everything else is shared — the page stack,
Back, focus, the fairy, sounds, the API, the data (Navi.Core's repositories), the settings model and the subpages. The
look and the decisions are Android's (its `docs/designs.md` → Fokus, the mockups in its `docs/designs/fokus`); this file
says how they sit in the Tizen app.

| id | Name | Modes | Fairy (fresh) | Kit | Pages |
|---|---|---|---|---|---|
| `clear` | Klar | one | on | `Ui/Pages/ClearKit` (`Navi.Pages`) | all |
| `focus` | Fokus | `dark` (default), `light` | off | `Ui/Focus/FocusKit` (`Navi.Focus`) over a `ClearKit` | the frame (4a); Home (Start's live cards), Zuhause, Einstellungen, Suche, Profil, the subpages, the player's and HDMI's look (4b); Ansehen with its details, episodes, Live-TV, Anfragen and Omni (4d); the rest Klar's in Fokus's tokens |

## How it fits together

```
Navi.Core/Theme/Designs     the registry of designs: id, texts, modes, the fairy's default (no pages: Navi.Core has none)
Navi.Core/Theme/Theme       the current design's tokens: res/designs/<id>/design.json, modes.<mode> laid over the tokens,
                            the look words (tokens.look: background art|field, player glass|minimal, hdmi margin|centre)
Navi.Core/Theme/ColourField Fokus's colour field of a picture and Klar's cover field (pure pixels: crop, blur, veil, PNG)
src/Navi/Theme/DesignKit    what a design provides (abstract class; Android's defaults as virtual members)
src/Navi/Theme/Kits         the one place naming the kits (Kits.For(theme))
src/Navi/Theme/ThemeArt     the background keys and their baked pictures (res/designs/<id>/pages[/<mode>]/)
src/Navi/Theme/PictureFields an item's background baked at runtime on its two workers (Fokus's field, Klar's cover field)
res/designs/<id>/           design.json and the baked page backgrounds (tools/design_sync.py from Android's assets)
```

- **Config:** `ui.design` (`clear` by default and for an unknown id), `ui.designMode` (`dark`/`light` where the design
  has both; "" = its first). Einstellungen → Aussehen → Design / Helligkeit; `POST /config` sets both.
- **A change restarts Navi at once** (Android 7da59ec): tokens, backgrounds and the pages are built once per process.
  A Tizen UI app cannot relaunch itself, so `SettingsHost.Restart` → `Program.Relaunch` sends the background service a
  launch request with `navi.cmd` = `relaunch` (`UiProtocol.Relaunch`) and ends Navi (Terminate writes the config); the
  service (`Service.RelaunchUi`) waits until `ApplicationManager.IsRunning` says the UI is gone (≤ 10 s, then 300 ms)
  and launches it. The Mac preview has no service: its stand-in remembers the request and ends with exit code 75,
  and `scripts/preview.sh`'s loop starts the app again.
- **Fairy:** each design says whether she is on in a fresh setup; `fairy.enabled` unset = that default; switching the
  design removes it.
- **The seam is strict** (stricter than Android): shared code (App, Host, `Ui/Kit`, `Ui/Stack`, `Ui/Start`, the player)
  never names a design's classes; only `Kits.cs` has `using Navi.Pages` / `using Navi.Focus`. A design reaches the
  shared code, never the reverse; Fokus gets Klar's kit handed in as a `DesignKit` (Android: `DesignKit by ClearKit`).
- **One scroll fade (owner 2026-12-05: „wenn Content overflowt, weil wir scrollen müssen, den gleichen Fade-Effekt
  überall“; Android c1b9661, Fokus's Musik the reference):** every surface whose content scrolls up and down —
  `ScrollLayer` (on by default; `fade: false` a hard edge), `ScrollList`, `RecyclingGrid`, the bell's list — fades
  content cut by its bottom edge (`EdgeFade.Bottom`, 38 px) and, once scrolled, by its top edge (`EdgeFade.Top`, 28 px):
  alpha only, so it matches any background (Fokus's colour field, dark or light, Klar's art), only while something
  crosses the edge, never above the top of the content it cuts. Lists and grids reach the content's bottom line
  (`PageMetrics.RowsHeight(th, top)`; a grid takes the height it is given), so a row that does not fit peeks in there,
  faded; the focus moves through whole rows. Fokus's Für dich, Filme/Serien and Folgen end at the content's bottom like
  Musik; Klar's keep their lines (most at the screen's edge). No sideways fade (Musik's rows have none; the genre row has
  its own soft edge); the Live-TV guide keeps whole rows.
  Tizen: Android masks the cut strip's pixels in an offscreen layer; DALi on API 5 masks no subtree short of rendering it
  again offscreen each frame, and a baked shade of one colour would band over the colour field. So a piece cut by an
  edge fades as a whole, like the genre row's tabs (Navi.Core's `Theme/EdgeFade.Alpha`): its opacity is the mean of the
  edge's gradient over the part of it that shows, the gradient as long as Android's for a thin piece (a settings row)
  and up to three times as long for a tall one (half its height), so a poster row peeking in 112 px shows at about half
  and a nearly whole block nearly opaque; the edge itself stays hard. `Basics.FadeChildren` sets the opacities of a
  surface's direct pieces (a `FocusItem` by its shape) for the resting scroll, animated with the scroll's own animation;
  `ScrollLayer.Refade` after a page moved its pieces without scrolling (its rows' `Arrange`/`PlaceRows`). Nothing is made,
  only opacities change, so a key's frame costs no view.
- **Performance rules hold for every design** (CLAUDE.md → Performance): views made ahead (`Likely<T>`, the
  Prebuilder), no I/O on the UI thread, `Ui.Safe`/`Ui.Tick` around callbacks, one animation field per item,
  `Labels.PlaceWrapped`, API 5 only (rounded shapes are 9-patches of tools/assets/specs/design.py).

### Adding a design

1. Android has it first: `assets/designs/<id>/design.json` (tokens, `modes`, `look`, `art`, `pages`); run
   `tools/design_sync.py` (it copies the tokens and bakes the page backgrounds per mode) and `tools/i18n_sync.py`
   (`design.<id>`, `design.<id>_sub`).
2. One `Design(...)` line in Navi.Core's `Designs.All`.
3. A kit in `src/Navi/Ui/<Name>/` (its own namespace) deriving from `DesignKit`; start like Fokus with a base kit
   handed in by `Kits.For` and replace page by page.
4. One `case` in `Kits.For`. CoreCheck's ThemeChecks reads the bundled design.

## Fokus (wave 4a: the frame; Android f542272, 1f2ae65)

- **FocusKit** delegates every page it does not have to the `ClearKit` it was given (`FocusPages` answers null; its
  `OpenItem`/`OpenAll`/`OpenEpisodes` false), so Klar's pages show in Fokus's tokens. `PageBack` is false (Klar's views
  drop their „‹ Zurück“), `IsBright` only in light mode, `FairyHome` right of the path. `GlassCard.Flat` gives the
  subpages' buttons Fokus's flat look.
- **FocusHeader** (one line, y 40–104): the path from Home (`Screen.Crumbs`: a stack's views by `StackPage.Crumb` — its
  heading's title, Klar's library its section; OK on a part pops back there with `StackScreen.PopToIndex`), the page's
  sections in the middle (`Screen.Sections`, none on Klar's pages yet), the bell, the views tool, search · settings ·
  profile, the divider and the time over the date (`Ui/Kit/ToolRow`: the same piece on the full-screen Start, which
  shares no class with a design; the profile's initial from `Ui/Kit/ProfileNames`). The sections stand whole while the
  focus is on the content, a section or a tool (owner 2026-12-05, Android a327713: „nur kollapsen …, wenn wir links das
  Menü fokussieren, damit es nie Platzprobleme gibt“): the current one in ink with a 3 px line under its text (TextTab's
  chosen look), the others muted, a focused one the solid pill; the path then shows only its last part. They fold to
  „‹ Filme ›“ only while the path has the focus, which then stands whole (measured at 1080p in the preview: Ansehen's
  five and Musik's sections clear the path and the tools). Collapsed, a part shows Android's small hint: › 8 px after its name, a section also ‹ 8 px before it (Part.drawChevron: two 2 px lines 4 × 8, muted;
  baked as `design_caret_left/right`, tinted `muted`, so dark and light mode follow the token); a focused part never
  shows it. A path wider than its room (the tools, or the sections
  while they show) keeps Home · … · its last parts and ellipsizes the last one at worst; a part named like the next
  (the player under its album) shows once. All its views (8 parts with their carets, 7 dots, 8 sections, the tools, the clock) are made once when the kit decorates the
  window; a key only binds texts (the label budget), widths (Roboto's metrics) and visibility. Up from a page into the
  header lands on the current section while the page has sections, else into the path on its last part
  (`DesignKit.FocusTarget`: whatever the geometry pointed at — a tool or the path above would fold the sections). While Start is Klar's, its greeting keeps the top left (no
  path there).
- **Controls:** `Ui/Kit/PillButtons.cs` — `FButton` (pill, optional sign, idle `calm` or flat, focused `focus_solid`
  with `focus_ink`) and `FRound`. Klar's controls under Fokus fill solid when focused (`FocusItem.SolidFocus`) with
  their labels in `FocusedInk`.
- **Background:** the page's art as its colour field (baked at build time per mode); an item's picture (`img:<url>`)
  as its colour field baked at runtime (`FocusField` → `PictureFields` → `ColourField`, two threads below the UI's priority, never in a
  network queue; 6 MB of known fields), crossfading once the focus rested 250 ms (`BackgroundRestMs`);
  `IPageHost.WarmBackground` bakes one ahead.

## Fokus's own pages (wave 4b; Android 1f2ae65 FocusZuhause*, FocusSettings*, FocusSplitPage, FocusSearch, FocusProfile, FocusSubpages, the player's `Style.minimal`)

`FocusPages.Screen` names them: `home`, `settings`, `search`, `profile`, and the subpages in its default branch. Each is
a `StackScreen` of `StackPage`s built ahead like Klar's (`Likely<T>` for every view one OK away; recycling rows and
grids; rows and pools grown in idle steps, `GrowAhead`). Fokus names Klar's classes only where Android's Fokus reuses
Klar's page unchanged (the profile picker, Suche's opening of a title or album: `Navi.Pages.…` by its full name, no
`using`); shared code still names neither design.

- **Zuhause** (`FocusZuhause*.cs`): the Übersicht — up to six favourites as calm tiles (the sign and state in the
  accent while on, the solid white focus) with „Bearbeiten“, or „Favoriten wählen ›“ without any; „Szenen ›“ as
  pictures; „Räume ›“ four across, the focused room's picture the page's colour field. The header's views tool
  (`Screen.Views`, `StackPage.Looks`, drawn left of search) opens „Übersicht anpassen“: scenes and rooms hidden from the
  Übersicht (`home.hiddenOverview`, `Config.HomeShelf`). A room: its picture, line, scenes and its devices as tiles. A
  device: its sign lit while on, chips Ein/Aus or Offen/Zu, a rimmed slider row (Helligkeit, Position, Lautstärke; a
  held key sends at most every 250 ms, the final value on release) or the heating's target with − and +, ☆ Zu
  Favoriten. A scene asks before it runs (its panel `SheetTop` over a 0x55 veil: Android's `panelDark` was nearly
  invisible in dark mode). Alle Geräte: columns by room, name or kind, „Nur eingeschaltete“. The favourites: numbered
  rows, OK lifts one, ▲▼ move it, ◀ removes it, „+ Favorit hinzufügen · n von 6“. Its loading and status lines are
  Fokus's own (`FocusStatus`).
- **Einstellungen** (`FocusSettings.cs`, `FocusSplitPage.cs`, `FocusRow.cs`): the split list the other way round —
  rows at the left (`FRow`, 720 × 58 in the rim's pitch: title, value muted at the right, a switch, a bar, ›, ✓ or ⇅;
  focused the solid fill with `focus_ink`), the focused row explained at the right in plain text (52 px name, its
  value, five lines; a choice of two to six values listed under it, the current one with a dot, the start style's as ✓
  on a calm field). OK does what Klar's panel action did; the choice and the order (`FocusChoicePage`,
  `FocusOrderPage`: grip ⇅ with Right, OK lifts, Up/Down move, Back puts back, „Standard wiederherstellen“) are rows
  too. Behaviour and Tizen's API reading are Klar's (`SettingsHost`, notes as rows in a section of notes alone). The
  list starts at the mockup's 150 itself (each row's slot carries its rim; Android 552a20b) and keeps a section heading
  with its first row (`ScrollList.KeepWithNext`: never alone at the bottom, scrolled in with that row; Android 10b3712).
- **Suche** (`FocusSearch.cs`): the query 52 px over a hairline, a quiet keyboard (`FKey`: `FButton` with a 10 px
  radius, `FButton.FillRadius`) a–z ä ö ü 0–9 seven a row, Leerzeichen · Löschen · Sprechen, the recent searches as
  pills; at the right the hits grouped (titles as 168 × 252 posters, music as squares, the home's as pills), a focused
  picture's colour field behind the page. Session, timing, the TV's dictation and the phone's are Klar's; a home hit
  opens Zuhause's room or device view in Suche's stack.
- **Profil** (`FocusProfile.cs`): Klar's picker without its accounts row (`ProfilePickerPage(accountsRow: false)`),
  under the path „Home · Profil“ instead of full screen. „Profil hinzufügen“ (2026-12-05, Android 46dd7b4) is the shared
  `Ui/Stack/ProfileAddSheet` in Fokus's `Look` (`FocusProfilesScreen.AddLook`: the guests sheet's sizes — title 38, heads
  26, body 22, the code 80 —, centred `FButton`s 52 high); Klar's look (`ClearProfileAdd`) takes its type tokens and
  `TextButton`s. Opened from the header's profile tool, the focus stays on the tool; Down goes to the active profile
  (`ProfilePickerPage.HeaderDown`).
- **Subpages** (`FocusSubpages.cs`): the phone page and a plugin's setup under the path („Home · Am Handy
  einrichten“), the title at the left with „Nochmals“ and the `SetupPanel` in the right half (its inks by `Ink()`); the
  pairing request a dialog of 780 × 520 over the page (the calm fill in light mode, where the sheet would equal the
  white focus). The decision is shared with Klar's (`PairDecision`, `IPairPage`); `PageInset` 0 for Fokus's own. The
  wizard keeps Klar's layout in the flat look (`GlassCard.Flat`: its buttons and rows dark on the white fill, the panel
  a calm fill); in light mode it keeps dark mode's gradient (`FocusKit.BackgroundKey`: its texts are made for it).
- **Light mode's sheets:** the bell's list and the „Darstellung“ list lie on the light page's grey (`top`), not the
  white `sheet`, so the white selection (Android 275136f: „Selektion bleibt hell“) stands out as on the settings rows.
- **The minimal player** (`look.player = minimal`, `Theme.MinimalPlayer`; read only by `Player/PlayerViews` `Style`,
  never a design's class): black panels, the focused control white with dark ink and no rim; the title large at the top
  left with its second line, the time with „endet um HH:MM“ at the top right; the transport centred as round buttons
  (the focused one's name above it); moving onto the menus turns the bar into a centred row of their names (the chosen
  one in a white pill, calm while its panel is open), each panel above its name; the resume question centred with the
  still (560 wide) and its watched part, „Staffel · Folge · Titel“, „▶ Weiter bei …“, „Von vorne“ (API 5 has no blur:
  the backdrop is only dimmed).
- **HDMI** (`look.hdmi = centre`, `Theme.CentredHdmi`, read by Klar's HDMI view): its lines and button centred, in the
  design's ink.
- **Not yet:** Start's Zuhause live card does
  not open Fokus's Zuhause views (Start casts to Klar's `HomeScreen`; Fokus's screen answers `ShowItem`/`ShowView`);
  colour temperature and a blind's stop (no core call, as on Android); the light mode and the pairing prompt on a TV.

- **Next (4b–4d):** Fokus's own pages in `Ui/Focus` through `FocusPages` (Start/Home, Ansehen with its details and
  episodes, Musik, Spielen, Zuhause, Einstellungen, Suche, Profil, the subpages, the player's minimal look), each built
  ahead like Klar's; `Screen.Sections`/`views` for the header's middle and its views tool; the bell is another wave's.

## Fokus's Ansehen and Omni (wave 4d; Android 1f2ae65 FocusWatch*, mockups ansehen, serien, filme_*, details*, folgen_*, live_tv, anfragen_*, omni_*)

`FocusPages.Screen` names `watch` (`FocusWatchScreen`) and `omni` (`FocusOmniScreen`); `FocusPages.OpenItem`/`OpenAll`/
`OpenEpisodes`/`OpenRequestTitle` (through the kit) give every stack Fokus's details, overview, episodes and request title
— Suche's and a person's page's too. The page logic shared with Klar stays Klar's (`WatchPages.Options`/`OpenDetails`,
`RequestPages`, `LiveSection`, `RequestsSection`, the request and problem sheets, `PersonCell`, `PosterCard`/`TitleRow`,
`LetterBar`: named by their full name where Android's Fokus reuses them); data only through the repositories.

- **The rows page** (`FocusWatchHome.cs`, `FocusAnsehenPage`): „Weiterschauen“ (402 × 226 cards with the bar; OK plays),
  „Filme ›“ and „Serien ›“ (212 × 318 posters; the label a `RowLink` to the section), only the sections that exist; Down
  goes to the next row's cards, Up to the row's link, then the row above, then the header's switch. The switch (`Sections`):
  Für dich · Filme · Serien · Anfragen · Live-TV; on a section's own view the path is „Ansehen“, on a title's details
  „Home · Serien · <Titel>“ (`Crumbs` drops Ansehen under a section).
- **Filme / Serien** (`FocusWatchAll.cs`, `FocusAllPage`): by genre — small labels and seven posters a row; four rows
  (the focused one, one above, two below) are recycled vertically and rebound as the focus moves; a genre is asked when its
  row comes near. The views tool opens „Darstellung“ (`FocusMenu`: Ansicht, Titeldetails oben, Sortierung, Reihenfolge,
  Ungesehen, Angefangen, Favoriten, Genre, Jahr, Zurücksetzen; a choice steps with Left/Right/OK and applies at once): any
  other look, sort or filter shows one paged `RecyclingGrid` in that look beside the A–Z bar while sorted by name; nothing
  found: „Keine Filme gefunden“ with „Filter zurücksetzen“ and „Darstellung ›“. Kept per library through
  `ProfilePreferences` (view and size the profile's), `selectionInfo` this TV's (`LibraryView.SelectionInfo`); with it the
  focused title's name and line stand above, and scrolled rows pass under them (`ScrollLayer.ClipTop`).
  **Genre row** (owner 2026-12-05, Android 5745d5d and 560a65b): the panel's „Genres ‹ Im Menü | Als Leiste ›“ right
  above „Genre“ (per library, `watch.views.<key>.genres` = `row`, `LibraryView.GenreRow`; the panel is bound again with
  the focus on it). Als Leiste: „Alle“ and the library's genres as text tabs under the header (`FocusTabStrip.cs`,
  `TabStrip`: y 136, 56 high, a pool of 24 `TextTab`s made with the page, labels bound when the genres come), flush with
  the content (1080p: 96 … 1824; the first tab's text on the margin like Anfragen's, its box from 80; scrolled all the
  way the last tab ends on 1824): while more lies one way „‹“ / „›“ stand at that edge, the tabs are clipped 32 px inside
  it with a 40 px soft edge, the focused tab is revealed within 168 … 1752 and no sliver of the first or last tab stays
  under an edge. The soft edge fades a tab as a whole (its opacity by how far it reaches into the 40 px, animated with
  the scroll's one animation): Android fades the pixels in an offscreen layer, which DALi has not here, and a baked shade
  of one colour would show as a band over the colour field. OK chooses: the same genre filter as the panel's (one
  source of truth, so the panel then has no „Genre“ row), „Alle“ the overview by genre; the grid fills in steps, its
  Poster pool grown ahead while the overview shows by genre (`RecyclingGrid.GrowKind` for the kind shown without cells).
  The chosen tab keeps its line while the focus is below; Up from the content (and Back to the top) lands on it, Up from
  it goes to the header's path, Down from the header to it; Left/Right hold at the ends. Under the row everything moves
  down 84 px; the A–Z bar starts under the row (not under the title's lines: Android's place) and ends at the content's
  bottom. Klar keeps its Genres tab and the panel's filter.
  **A–Z-Leiste ‹ An | Aus ›** (owner 2026-12-05, Android bd6c6ca and df9d205; after „Reihenfolge“, per library
  `watch.views.<key>.letters` = `off`, absent = right): beside a grid sorted by name the bar stands at the right (56 px,
  24 from the grid); off, the cells keep the size they have beside it and the gaps widen until the last column ends on
  the content's right edge (`LibraryView.Fit`: cell = (W − 80 − (n−1)·g) / n, gap = (width − n·cell) / (n−1), width
  W − 80 beside the bar, W without; a list row takes the width; 1080p: Poster 20 → 33.3, Breitbild 20 → 40, Kompakt
  20 → 28.9). A bar at the left is one more `BarSide` (Fit and `PlaceBar` place it: the bar from the grid's top, the
  grid 80 px later, the titles and the genre row at the margin), ready but not offered: the owner chose the right.
  Switching the bar moves the same cells (`RecyclingGrid.Reshape` with other gaps only: no view made, nothing bound).
- **Details** (`FocusWatchDetails.cs`): Android's layout (poster 420 × 630, ▶ ☆ … as wide as it, title 76 px, the facts
  line, „◐ Teilweise verfügbar“, the chapters at 720 and their bodies at 1000); a chapter is chosen once the focus rested
  120 ms; Right from „…“ goes to the chosen chapter. „…“ lists the request service's actions, Von vorne, the trailer (the
  library's, else YouTube's app), Audio & Untertitel (the player's wishes), gesehen; its list is made with the page.
- **Folgen** (`FocusWatchEpisodes.cs`): season tabs (`TextTab`, a season loads once its tab rested 120 ms; a watched
  season's tab carries ✓ after its name in the label's colour, the baked `design_line_check_17` tinted, its 24 px only
  then, Android fe5a30f), Bilder (a
  `RecyclingRow` one still wide, `Ahead` 2 and clipping off, so the next stills read on beyond the edge), Raster (four a
  row), Liste (rows with the still, line, length, ✓); config `watch.episodes` (`Config.EpisodesView`); only the look shown
  has cells.
- **Back from playback** (Android fe5a30f, both designs): the player's STOP reaches the library a moment after Navi is
  back (`PlayerScreen.Report` → `MediaRepo.StopReported`), after the pages asked again; the stack's view on top then asks
  once more in place (`StackPage.LibraryChanged`, while its page shows: `StackScreen` listens to `MediaRepo.Listen`), a
  view below asks when it shows again (`MediaRepo.Changes`). Fokus: Für dich's rows, Filme/Serien around the focus (the
  genre rows above and below it, the grid's page of it), the details (texts and ▶ in place, no rebuild; a mark in „…“
  comes back the same way) and the episodes (the seasons' tabs again only when their ✓ changed, the focus and the
  colour field stay).
- **Live-TV** (`FocusLivePage`): Klar's guide under the header; without a live TV plugin the live sources as pills (OK
  switches the input like a console). **Anfragen** (`FocusRequestsPage`): text tabs over `RequestsSection(inlineSearch:
  false)`; a title only the service knows: `FocusRequestTitlePage` (the details' layout, one action; „▶ Trailer“ under it
  when the service knows one and the TV's YouTube app takes it, Android 67da25a: made with the page, shown when the
  answer comes, Down/Up between the two). A centred `FButton` with a sign centres sign and label as one group (Android
  50e0134; owner: „nicht mittig, wie bei Meine Anfragen“): the action, Trailer, the details' „▶ Abspielen“, the Home
  card's action.
- **Omni** (`FocusOmni.cs`): under the path „Home · <Titel>“ the kind, the title 96 px, facts, two lines, the pills and
  the cover at the right (a poster; music a square), the quiet line „Geöffnet auf Wunsch · Zurück führt zur vorherigen
  Seite“ (Tizen-only key `omni.requested_tv`); the colour field of the title.
- **Built ahead** (`Likely`): details (again), episodes and the overview near; Live-TV, Anfragen, the request title, a
  person's page far; the request and problem sheets; Suche builds the details for its title hits. New pictures in
  design.py: rims 8 and 10, the fill 30 (the 60 px pills); `icon_more_horiz`.

## Start in every design (wave 4b/5: Android d9e6c57, 1f2ae65)

- **Layouts** (`ui.startStyle`, `Ui/Start/StartStyles`): `cards` = the kit's live cards (Klar's `StartScreen`, Fokus's
  `FocusHome`), `design` = the art cards (Klar's `StartScreen` in both designs), `fullscreen` = the shared
  `SpotlightStart` („Vollbild“, always Fokus's dark tokens, `StartStyles.SpotlightTheme`; its slides end with Zuhause's,
  2026-12-05: the weather picture, „Zuhause“ over the temperature, one „Zuhause öffnen“; Spielen's backdrop the console's
  1920 wall). Tizen makes Start once per
  layout; a style change makes the new one and swaps it in (`StartStyles.Fits`, `Navigator.ReplaceStart`, App's
  `SwapStart`; the old page goes in a calm step). Klar's `StartScreen` draws both card looks, so cards ↔ design is no
  swap there.
- **Fokus's Home** (`Ui/Focus/FocusHome`, `FocusHomeCard`; `FocusPages.Start`): Android's `home_live_einheitlich` — the
  greeting, the entries as minimal live cards (heading link, picture, two lines, the focused card's action as a solid
  pill), the focused card's colour field after the rest, every card's field baked ahead (`WarmBackground`). Its path
  „Home“ shows at the top left (the kit knows its own Start).
- **Blur without a blur API:** a soft copy is the picture decoded tiny (DALi's box decode) and stretched by the GPU —
  the full-screen Start's album backdrop (48 × 27), Fokus Home's cover wash (48 px wide, through the stage's mask);
  Fokus's backgrounds keep `FocusField`/`ColourField`.
- **The warm-up** (`Host/StartWarmup`, CLAUDE.md → The start's warm-up) runs for every design and layout, with the fairy
  off too: nothing is built ahead until Start is loaded.

## Apps in both designs (Android 1f2ae65, variant B „Bühne“)

The Apps page is the first page with its own view in each design on one shared logic, the pattern for the next ones:
`Ui/Stack/AppsShared.cs` (`AppsBase`: the row, opening, the options sheet, arranging, the live TV app's stage data) names
no design; `Ui/Kit/StageCopy.cs` (the stage's words, a `Style` per design) and `Ui/Kit/AppTile.cs` are shared parts.
Klar's `AppsScreen` (`Ui/Pages/AppsPage.cs`, b6) and Fokus's `FocusAppsScreen` (`Ui/Focus/FocusApps.cs`, b1/b7, in
`FocusPages.Screen`) only lay them out. Fokus's live TV stage is the broadcast's still (the guide's `TvProgram.Image`,
fetched through `ImageCache` at the stage's size; Android fe5a30f), else the design's landscape, at the right through a
baked alpha mask (`Shapes.Painted` on a worker) over its colour field; another app's background is the colour field of
its icon. Klar's stage card shows the same still in its `RoundImage`.

## Musik's cover field (both designs; Android's ThemeArt.COVER)

A `cover:<url>` key (`ThemeArt.Cover`; the player's `dark/cover:<url>`) is the playing cover behind Musik's views. Klar
bakes it as Android's cover field (`DesignKit.ResolveBackground` → `PictureFields` kind Cover / DarkCover →
`ColourField.BakeCover`: 24² squeezed and softened, 50 % over the upper half back to the gradient, the dark gradient's
45 % under a 35 % veil); Fokus bakes it as its colour field like an `img:` (`ThemeArt.PictureUrl`). Klar's Für dich
(`MusicForYouPage.CoverField`) and full-screen player use it.

## Fokus's Musik (Android 1f2ae65's ui/focus/FocusMusic*)

- `FocusMusic.Create` swaps `MusicViews` once per process (Start, Player, TrackList, Library/Grid, List, Artist, Output)
  and returns `FocusMusicScreen`, Klar's `MusicScreen` with Fokus's spares (`LikelyViews`) and the header's sections
  (Für dich · the library's grids the services offer · Gäste) over Für dich and the grids.
- Views (`Ui/Focus/`): `FocusMusicHomePage` (Für dich; the guests' sheet `FocusGuestSheet`, Android's layout on the shared
  `Ui/Stack/CentredSheet` and `Ui/Kit/GuestQr`, as its layer, built
  ahead), `FocusMusicGridPage` (eight a row; Up from the first row to the section), `FocusAlbumPage` (album, playlist,
  „Alle Titel“; `FocusTrackRow`), `FocusArtistPage`, `FocusPlayerPage` (not full screen: the path ends in the album;
  `FocusQueuePanel`; Klar's `PlayerSeek` in Fokus's ink, 5 px), `FocusOutputPage` and `FocusGroupPage` (a panel at the
  right, `FocusOutputRow`, rows made ahead). Every background is the cover's (`ThemeArt.Cover`), the grids' and rows'
  the focused card's after the rest.

## Fokus's Spielen (the design's mockups spielen*; Android's FocusPlay.kt at 1f2ae65 is still the earlier layout)

- `FocusPlay.cs`: `FocusPlayScreen` and `FocusConsolesPage` — one `ConsoleSpot` per console made with the data (built
  ahead), standing free: one centred, two side by side, three or more a carousel with the chosen one in the middle; the
  chosen one in full light on a soft floor (painted once per ink off the UI thread), the others dimmed. Left/Right move
  the track with one animation field (a step makes no views); OK starts it through `PlayPages.StartConsole` (the shared
  HDMI view); Down → „Quellen“ (`FocusSourcesPage`, `FocusPlaySources.cs`), then the games („Zuletzt gespielt ·
  <Konsole>“ following the choice; the page scrolls while they have the focus). The background is the chosen console's
  art as its colour field. Android's Fokus Spielen shows the console's whole key art as a hero (`wallUrl`, 6dd827b);
  Tizen's carousel stages the shot (the card ≈ 430 px wide without one), so it keeps the card and the colour field.
- Not yet: „Ausschalten“ (built, hidden: no plugin call switches a console off, both apps); the dimmed consoles are not
  desaturated (API 5 has no filter).
