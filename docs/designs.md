# Navi's designs on Tizen

Navi carries several designs (Android's `docs/designs.md`, owner 2026-12-01: „ein zweites Design … muss modular sein“):
a design is its tokens and pictures plus the code that lays out its pages; everything else is shared — the page stack,
Back, focus, the fairy, sounds, the API, the data (Navi.Core's repositories), the settings model and the subpages. The
look and the decisions are Android's (its `docs/designs.md` → Fokus, the mockups in its `docs/designs/fokus`); this file
says how they sit in the Tizen app.

| id | Name | Modes | Fairy (fresh) | Kit | Pages |
|---|---|---|---|---|---|
| `clear` | Klar | one | on | `Ui/Pages/ClearKit` (`Navi.Pages`) | all |
| `focus` | Fokus | `dark` (default), `light` | off | `Ui/Focus/FocusKit` (`Navi.Focus`) over a `ClearKit` | the frame (wave 4a), Home; pages in 4b–4d |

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

## Start in every design (wave 4b/5: Android d9e6c57, 1f2ae65)

- **Layouts** (`ui.startStyle`, `Ui/Start/StartStyles`): `cards` = the kit's live cards (Klar's `StartScreen`, Fokus's
  `FocusHome`), `design` = the art cards (Klar's `StartScreen` in both designs), `fullscreen` = the shared
  `SpotlightStart` („Vollbild“, always Fokus's dark tokens, `StartStyles.SpotlightTheme`). Tizen makes Start once per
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
