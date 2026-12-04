# Navi's designs on Tizen

Navi carries several designs (Android's `docs/designs.md`, owner 2026-12-01: „ein zweites Design … muss modular sein“):
a design is its tokens and pictures plus the code that lays out its pages; everything else is shared — the page stack,
Back, focus, the fairy, sounds, the API, the data (Navi.Core's repositories), the settings model and the subpages. The
look and the decisions are Android's (its `docs/designs.md` → Fokus, the mockups in its `docs/designs/fokus`); this file
says how they sit in the Tizen app.

| id | Name | Modes | Fairy (fresh) | Kit | Pages |
|---|---|---|---|---|---|
| `clear` | Klar | one | on | `Ui/Pages/ClearKit` (`Navi.Pages`) | all |
| `focus` | Fokus | `dark` (default), `light` | off | `Ui/Focus/FocusKit` (`Navi.Focus`) over a `ClearKit` | the frame (wave 4a); pages in 4b–4d |

## How it fits together

```
Navi.Core/Theme/Designs     the registry of designs: id, texts, modes, the fairy's default (no pages: Navi.Core has none)
Navi.Core/Theme/Theme       the current design's tokens: res/designs/<id>/design.json, modes.<mode> laid over the tokens,
                            the look words (tokens.look: background art|field, player glass|minimal, hdmi margin|centre)
Navi.Core/Theme/ColourField Fokus's colour field of a picture (pure pixels: crop, blur, veil, PNG)
src/Navi/Theme/DesignKit    what a design provides (abstract class; Android's defaults as virtual members)
src/Navi/Theme/Kits         the one place naming the kits (Kits.For(theme))
src/Navi/Theme/ThemeArt     the background keys and their baked pictures (res/designs/<id>/pages[/<mode>]/)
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
  sections in the middle (`Screen.Sections`, none on Klar's pages yet), search · settings · profile and the time over
  the date. All its views (8 parts, 7 dots, 8 sections, the tools, the clock) are made once when the kit decorates the
  window; a key only binds texts (the label budget), widths (Roboto's metrics) and visibility. Up from a page into the
  path lands on its last part (`DesignKit.FocusTarget`). While Start is Klar's, its greeting keeps the top left (no
  path there).
- **Controls:** `Ui/Kit/PillButtons.cs` — `FButton` (pill, optional sign, idle `calm` or flat, focused `focus_solid`
  with `focus_ink`) and `FRound`. Klar's controls under Fokus fill solid when focused (`FocusItem.SolidFocus`) with
  their labels in `FocusedInk`.
- **Background:** the page's art as its colour field (baked at build time per mode); an item's picture (`img:<url>`)
  as its colour field baked at runtime (`FocusField` → `ColourField`, two threads below the UI's priority, never in a
  network queue; 6 MB of known fields), crossfading once the focus rested 250 ms (`BackgroundRestMs`);
  `IPageHost.WarmBackground` bakes one ahead.
- **Next (4b–4d):** Fokus's own pages in `Ui/Focus` through `FocusPages` (Start/Home, Ansehen with its details and
  episodes, Musik, Spielen, Zuhause, Einstellungen, Suche, Profil, the subpages, the player's minimal look), each built
  ahead like Klar's; `Screen.Sections`/`views` for the header's middle and its views tool; the bell is another wave's.

## Apps in both designs (Android 1f2ae65, variant B „Bühne“)

The Apps page is the first page with its own view in each design on one shared logic, the pattern for the next ones:
`Ui/Stack/AppsShared.cs` (`AppsBase`: the row, opening, the options sheet, arranging, the live TV app's stage data) names
no design; `Ui/Kit/StageCopy.cs` (the stage's words, a `Style` per design) and `Ui/Kit/AppTile.cs` are shared parts.
Klar's `AppsScreen` (`Ui/Pages/AppsPage.cs`, b6) and Fokus's `FocusAppsScreen` (`Ui/Focus/FocusApps.cs`, b1/b7, in
`FocusPages.Screen`) only lay them out. Fokus's live TV stage is the design's landscape at the right through a baked alpha
mask (`Shapes.Painted` on a worker) over its colour field; another app's background is the colour field of its icon.
