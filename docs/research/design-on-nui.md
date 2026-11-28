# The design on NUI API 5 (spike S3, 2026-11-26)

Names in this record are the spike's: the design was then called „Klar“, one of two. Since 2026-11-28 it is Navi's
one design, and the names went with the other one (Android's docs/design.md): `Ui/Clear` is `Ui/Pages`, `clear.json`
and `res/themes/clear` are `res/design`, the images `clear_*` are `design_*` (gen.py's area `design`,
`tools/assets/specs/design.py`), `tools/theme_sync.py` is `tools/design_sync.py`, ClearCard is MediaCard; the spike's
own code (Klar*) stays as it was on branch `port/s3`.

Can the Android theme „Klar“ (`ui/clear`, docs/themes.md of NaviAndroidTV) be built on TizenFX API 5 (Tizen 5.0, the
Q60R) without `CornerRadius`, canvas or runtime baking, look the same and stay fast? The spike built the hardest pieces
in the Mac preview and compared them with the Android reference shots. **No TV time yet** (the owner's go is open):
everything the Q60R must answer is listed under „Open device checks“ as one short session.

Code (throwaway, P11's starting point, marked SPIKE): `src/Navi/Spike/` (KlarTheme, KlarParts, KlarGrid, KlarData,
KlarSpike, KlarBench), shown over the app by the developer route `POST /spike/klar` (LocalServer, the developer Mac and
loopback only; keys go to it first through one line in `App.HandleKey`, Back closes it). Assets: `tools/assets/specs/
clear.py`. Units: Klar's tokens are px of the design's 1920 × 1080 canvas, which is the UI plane on both platforms
(Android's `Theme.scale` is 1 on the box), so Klar takes **no × 2** (that rule is navi's dp).

**Since P11 (2026-11-27)** the product components live in `src/Navi/Ui/Clear/` and `Spike/` with its route is gone; the
probe (bench, metrics, the views) stays on branch `port/s3` (1fef25c) for the device session below. What P11 changed
against this text: the rim is two BorderOnly 9-patches (`clear_rimdark_<r>`: the dark edge over pictures and under the
element's fills, `clear_rimlight_<r>` on top), so any fill under it is right without a pre-mixed `rimfill` per colour;
masks, placeholders and card shades are baked at runtime for any picture size (P03's `Shapes`, once per size, kept in the
cache folder) instead of `clear_mask_*`/`clear_placeholder_*`/`clear_shade_*`; clear.py is gen.py's area `clear`
(only changed images are drawn); spare rows are bound on the view's own ticker also while it scrolls, nearest row in the
scroll's direction first: in the preview 0 texts in every key's frame at keys 0.6 s and 0.25 s apart (grid of 5 × 2
rows, row of five; waiting for the scroll's end left 6–8 per key at 0.25 s); widths come from the shipped Roboto
(`Navi.Core.Theming.FontMetrics`: hmtx and GPOS kerning, „Hamburgefonstiv“ within 1.5 px of the numbers below).

## Verdict per element

| Element | How on API 5 | Preview against Android | Verdict | Fallback |
|---|---|---|---|---|
| Focus rim (cards, pictures, rows) | `clear_rim_<r>.9.png` over the content, `ImageVisualProperty.BorderOnly` (DALi skips the transparent centre), made at the first focus, then Show/Hide; over a focused fill `clear_rimfill_<r>` (the dark band inside the shape is pre-mixed with `focus_fill`, as Android draws the fill between the two strokes) | identical to 19 (card) and settings/04 (row) except antialiasing | **go** | BorderOnly not honoured: the same 9-patch with its centre drawn (costs fill rate only) |
| „Lichtsaum“ seam (buttons, pills, tabs, Zurück, tools) | `clear_seam_<h>.9.png` per control height (40, 48, 52, 64): Android's `Glow` bake and 9-slice draw ported 1:1 (Chrome's canvas rasterises with Skia like Android), the shadow 5 px lower at 70/255, the glow twice, `focus_lift`, the 2 px line; under the content, the control raised (sibling order) like Android's translationZ; stretched sideways only | 16 (primary) and 17 (secondary): the halo, lift and line match; the difference image is black around the buttons | **go** | the halo too strong/weak under DALi's blending: one constant in clear.py; worst case the line + lift without glow |
| ClearCard 16:10 | photo `ImageView` with `DesiredWidth/Height` = the card, `FittingMode.ScaleToFill` (centre crop like `RoundImage`), `AlphaMaskURL` = `clear_mask_<w>x<h>_<r>.png` of exactly that size; `clear_shade_<r>_<h>.9.png` (tileShade, stretched sideways only); title/second line on render.py's baselines; progress = two tinted capsule 9-patches; placeholder = a JPEG gradient through the same mask | 19/02: pictures, corners, shade, title and progress match (text ±1 px) | **go**, DALi masks on its loader thread (device check: delay and quality) | ImageCache writes the rounded picture itself (decode at cell size, alpha from the mask in C#, PNG), once per picture on its thread |
| Page background | runtime: `View.Background` = gradient map (`GradientVisualProperty`, bounding box (−0.5, −0.5) → (0.5, 0.5), so lines of equal colour follow the other diagonal like Android's stretched unit square) + the art `ImageView` at `Opacity` 0.24 (2 full-screen layers); baked: `clear_page_<art>.jpg` (gradient + art at 24 %, made by clear.py like `ThemeArt.bake`, 80 KB, 1 layer) | both within 1 grey level of 16 (mean 0.66 / 0.76, max 2 / 3 of 255 over the free sky) | **go**: pages baked (P04), runtime only for item backgrounds (hero, details) | gradient bands on the TV: a small gradient PNG stretched with linear filtering under the art |
| 6 × 3 poster grid (recycling) | `KlarGrid`: a fixed pool = rows on screen + 2 buffer rows (one above, one below: 24 cells at 6, 28 at 7 columns), one track view scrolled by one 180 ms animation, clipped by `ClipToBoundingBox` (scissor); a scroll moves positions only; buffer rows are bound one cell per 40 ms tick on the grid's own ticker once the scroll animation ended; a row that must show unbound is bound at once (counted); every label's text is set only when it changes | 04 (Mittel, 7 columns): layout, badges (✓, „Neu“), progress, lines match within ±1 px; texts in key frames: see „Preview measurements“ | **go** with the label budget below | under fast auto-repeat: show the row's pictures first and its texts one per tick (labels hidden until set) |
| Texts on render.py's baselines, Roboto | `FontClient.Instance.AddCustomFontDirectory(res/fonts)` (in API 5: `SurfaceCheck dump`), `FontFamily = "Roboto"`, `FontStyle` weight ("semiBold", "bold"); label top = baseline − A(px), height = one line, width = the design's ellipsis width, all whole pixels | every text of 16, 04 and settings/04 within ±1 px in x and y (table below) | **go** (device check: the font loads, the rounding rule) | TV font: the same formula with its own A(px) (read its hhea from the font file, else one NaturalSize table per size); widths then differ from Android (pills keep render.py's width estimate) |

## Assets (`tools/assets/specs/clear.py`)

Self-contained: reads the Android checkout's `assets/themes/clear.json` (tokens, `colors`, `radii`) and the Android
components' constants (RIM_PAD 5, seam spread 26 / drop 5 / shadow alpha 70 / pad 32, Glow's strokes and blur radii
with Skia's radius → sigma rule), draws every image in headless Chrome's canvas and reads it back through the DOM
(`toDataURL`, `--dump-dom`): no ffmpeg (not installed on this Mac any more), no Python packages, ≈ 0.6 s, the same
bytes on every run. It also copied
`clear.json` and the art to `src/Navi/res/themes/` until P04 (now `tools/theme_sync.py`'s, with the baked pages); it staged `.tools/Roboto.ttf`
into `src/Navi/res/fonts/` for a device test until P03 shipped the font. **Plugging into `gen.py --only
clear`:** `from specs.clear import build; build(android_checkout, ROOT)` — the module has no side effects on import and
removes only `res/images/clear_*` files it no longer makes. P11 extends `shapes()` with its sizes (one line per
picture size or control height).

Every 9-patch has DALi's 1 px guides (black = stretch). Shapes the app sizes to the content are never stretched in that
direction (one straight pixel for rims and fills; seams and shades are made at their real height).

| File | Size | 9-patch (content, stretch) | Use |
|---|---|---|---|
| `clear_rim_<r>.9.png`, r ∈ 12 14 16 18 20 22 24 26 28 175 | 37² … 69², 175: 363² | (2 (5 + r) + 1)², x = y = 5 + r | rim around a shape of radius r (card 22, cover 24, start 26, panel 28, row 16, key 14, field 18, status 20, thumb 12, artist 175), view = shape + 2 × 5 |
| `clear_rimfill_<r>.9.png` (same r) | same | same | the rim over `focus_fill` (rows, keys) |
| `clear_fill_<r>.9.png`, r as above + 17, 32 | 27² … 67², 175: 353² | (2r + 1)², x = y = r | white rounded fill, tinted by the view's colour (`SetProperty(color)`): `surface`, `primary`, `calm`, `row`, `chosen`, `focus_fill`; 17: the „Neu“ badge, 32: buttons |
| `clear_bar_5.9.png`, `clear_bar_6.9.png` | 9 × 7, 9 × 8 | 7 × h, x 3, y ⌊h/2⌋ | progress track (tinted `calm`) and bar (white) of cards (5) and posters (6) |
| `clear_seam_<h>.9.png`, h ∈ 40 48 52 64 | 108 × 106 … 132 × 130 | (h + 2 + 64) × (h + 64), x = 32 + h/2 (2 px), y never stretched | Lichtsaum of a control h high (radius h/2): „Alle ansehen ›“ 40, pills/tabs/Zurück/tools 48, seasons 52, buttons 64; view = shape + 2 × 32 |
| `clear_shade_22_200.9.png` | 47 × 202 | 45 × 200, x 22 | the card's tileShade (`shade_top` → `shade_bottom`) |
| `clear_band_22_56.9.png` | 47 × 58 | 45 × 56, x 22 | a poster's band under its progress (clear → `shade_bottom` at 0x80) |
| `clear_mask_<w>x<h>_<r>.png` | 320 × 200, 262 × 393, 221 × 332, 191 × 287 (r 22), 350 × 350 (r 175) | — | `AlphaMaskURL` of a picture loaded at exactly w × h: card, poster Gross/Mittel/Klein (2:3 rounded half up, as the app does), artist |
| `clear_placeholder_<w>x<h>.jpg` (same sizes) | 2.4–3.6 KB | — | a picture not there yet (`placeholder_top` → `placeholder_bottom`), through the same mask |
| `clear_badge_check.png` | 34 × 34 | — | a poster's ✓ (ink at 85 %, the check in light) |
| `clear_icon_play.png` | 24 × 32 | — | the button's ▷ (white, tinted ink; its left end at (3, 16)) |
| `clear_page_landscape.jpg` | 1920 × 1080, 80 KB | — | a page background baked on the Mac; since P04 `tools/theme_sync.py` bakes every static key at Android's 1280 × 720 into `res/themes/clear/pages/<spec>.jpg` (`Theme.BakedPage`) |

Total 53 files, 0.33 MB (the rims/fills at r 175 are 34 + 10 KB; drop them if no round focus is needed). The art
(`res/themes/clear/*.jpg`, 1.2 MB, 1280 × 720) is Android's, copied as it is.

## Baseline formula

DALi has no baseline API: a label's first baseline lies at its top + the line ascender of FreeType's size metrics, and
one line is ascender + descender high. Roboto (hhea ascender 1900, descender −500, 2048 units per em) has head flag 8
(„force integer ppem“), for which FreeType's TrueType driver rounds the scaled metrics (`tt_size_reset`) instead of the
generic grid fit (ascender up, descender down):

```
A(px) = round(px × 1900 / 2048)        (round half up)
L(px) = A(px) + round(px × 500 / 2048)  one line's height
label.Position.Y = round(baseline) − A(px);  label.Size2D = (round(width), L(px));  x whole pixels too
centred in a pill (render.py): baseline = pill centre + 0.36 × size;  buttons: top + (64 + 0.82 × size) / 2
```

| px (token) | 20 caption | 24 body | 26 body_large | 30 section | 32 symbol | 42 display_small | 56 title | 64 hero | 80 metric |
|---|---|---|---|---|---|---|---|---|---|
| A (round) / L | 19 / 24 | 22 / 28 | 24 / 30 | 28 / 35 | 30 / 38 | 39 / 49 | 52 / 66 | 59 / 75 | 74 / 94 |
| A (ceil) / L, if the TV grid-fits instead | 19 / 24 | 23 / 29 | 25 / 32 | 28 / 36 | 30 / 38 | 39 / 50 | 52 / 66 | 60 / 76 | 75 / 95 |

**Measured on the Q60R (2026-11-27, main 8a70d76):** neither row — DALi lays a line ≈ 1.25 × px (24 → 30, 28 → 34,
30 → 36, 34 → 42, 42 → 50, 64 → 76), so labels sized by the formula were too short and showed „…“. `Fonts.LineHeight`
now measures each size once from DALi (a label's natural height) and `Ascent` = line − descent; the stand-in still
answers the formula, so the preview's text heights and baselines differ from the TV's by those pixels (device check:
baselines vs Android, docs/device-checks.md).

`KlarText.Ascent/LineHeight` implement the rounded rule; the device check (metrics, below) decides between the rows
(a one-line label's `NaturalSize` height at 24 px: 28 = rounded, 29 = grid fit). The stand-in now models the same rule
(`Engine/Font.cs`: `Ascent`/`Descent`, head flag 8; before it always grid-fitted), and `tools/shot.py` draws labels with
that line height, so the preview's text positions are DALi's. Every label has a fixed size: a text change never
negotiates sizes beyond the label, and fractional positions would blur DALi's text textures (bilinear sampling).

Widths: the stand-in measures unhinted advances with GPOS kerning (Roboto's variable font, `.tools/Roboto.ttf`); DALi
1.4 shapes with HarfBuzz over FreeType (hb-ft, unhinted advances by default), so the two should agree; whether DALi
rounds per glyph is a device check (metrics). Android's Roboto (the system's) is a little wider at 700: the „Neu“ badge
came out 3–4 px narrower than in 04.

## Counts and the Q60R estimate

| Piece | Views | Labels | Pictures | Est. creation on the Q60R |
|---|---|---|---|---|
| ClearCard (16:10) | 7 (+1 rim at first focus) | 2 | 4 | 26–33 ms |
| Poster cell | 10 (+1 rim) | 3 | 6 | 38–47 ms |
| Button (▷) | 3–4 (+1 seam) | 1 | 1–2 | 12–18 ms |
| Pill / Zurück / tab | 2 (+1 seam) | 1 | 0 | ≈ 11 ms |
| Settings row (›) | 4 (+1 rim) | 2 | 1 | ≈ 21 ms |
| Background | runtime 2 / baked 1 | 0 | 1 + gradient / 1 | < 5 ms |
| Details page (16): header, hero, 2 buttons, „Alle ansehen“, 5 cards, background | 56 | 20 | 25 | 0.23–0.28 s |
| Poster page, pool of 28 cells (7 columns) / 24 (6) | 290 / 250 | 87 / 75 | 170 / 146 | 1.1–1.4 s / 0.9–1.2 s |
| Settings list, 8 rows | 33 | 16 | 8 | ≈ 0.17 s |

The estimate splits the one measured number — a navi `Card` with its texts (5 views, 2 labels) costs 20–30 ms on the
Q60R, 23 Spielen covers stalled 1.1 s — two ways, because which part dominates is not known: (A) a label with its view
≈ 9 ms, another view ≈ 1.5 ms; (B) a label ≈ 7.5 ms, a view ≈ 3.5 ms. A text change alone (no new view) is assumed
at 3–6 ms for a short label: DALi 1.4 lays out and rasterises the whole label on the event thread. So Android's way of
rebinding a poster row (14 texts) costs 42–84 ms in the key's frame (2–4 dropped frames at 50 Hz), a tab's focus with
Android's 400 → 600 weight change 6–12 ms. The bench (below) replaces these brackets with measured numbers.

## Label budget (to confirm with the bench)

- **A key's frame** (20 ms at 50 fps while the fairy flies): at most **2 label re-layouts** (a text, a FontStyle — and
  a TextColor if the bench shows it re-lays out), **no label or view creation**, no picture map changes except the
  focused item's. Everything else a key does is Show/Hide, positions, opacity, tint (`color`), sibling order.
- **A binder tick** (40 ms, the recycling view's own ticker, not gated by the fairy): **one cell** (≤ 3 label changes and
  one picture map, ≈ 6–18 ms). Gating it on the fairy's calm (`Ui.Later`) is too slow: in the preview, while she did
  her idle tricks, one cell got bound per 1.2 s and a key 1.5 s later still found 12 of 14 texts unbound.
- **Building ahead** (Prebuilder, calm steps): **≤ 25 ms a step** ≈ one card, one settings row, three labels, or half a
  poster cell (split a cell: pictures, then labels). A Klar page with a 28-cell pool is ≈ 30–60 steps.
- **Recycling:** pool = rows on screen + 2 (above and below); a scroll moves only positions; buffers bound by the ticker
  after the scroll animation; a row shown unbound is bound at once and noted (`/diag`: „texts in the key's frame“).
- **Focus looks without text work:** a label whose weight changes with the focus (pills, tabs, Zurück) becomes two
  labels (400 and 600) swapped by visibility (bench `label.toggle` vs `pill.focus`); constant glyphs (▷, ›, ✓) are
  pictures or labels set once.
- Final numbers from the bench: cells per binder tick = ⌊20 ms / (poster.bind cs + settle)⌋, re-layouts per key frame
  = ⌊(20 ms − the frame's own work) / label.text⌋, prebuild step = card.create.

## Preview measurements

- Builds (the spike's counters): details 56 views / 20 labels / 25 pictures, 15 text sets; Poster (7 columns, 2
  buffers) 290 / 87 / 170, 59 text sets at build (2 visible rows bound, the buffer row on the ticker); settings list
  26 / 13 / 6.
- Texts changed in the key's frame per scroll key (`/diag` „klar grid“), 8 keys (4 Down, 4 Up):

| Grid | Keys 0.6 s apart | Keys 0.25 s apart (auto-repeat) |
|---|---|---|
| 2 buffer rows, own ticker (proposal) | 0 0 0 0 0 0 0 0 | 0 10 10 0 0 0 0 10 |
| 2 buffer rows, `Ui.Later` (fairy calm) | 0 0 0 0 0 0 0 0 when she rests; 12 with her tricks (keys 1.5 s apart) | — |
| 1 buffer row below (Android's pool) | 0 0 0 0 0 2 14 14 | — |
| 6 columns, own ticker, 0.4 s | 0 0 2 0 0 0 2 0 | — |

- The bench runs in the preview (16 cases × 12 runs, ≈ 45 s); its times there are only the stand-in's timer
  granularity (settle ≈ 1.5 ms) and prove the code path.

## Comparison (preview shots next to android-ref, × 2, with the difference)

Scratch folder of that session (not kept):
`contact-sheet.png` (all of them), `cmp-header.png` (16: Zurück, title, hero texts), `cmp-seam-primary.png` (16),
`cmp-seam-secondary.png` (17), `cmp-card-rim.png` (19), `cmp-poster.png`, `cmp-poster-badges.png`,
`cmp-poster-right.png` (04), `cmp-rows.png` (settings/04), `cmp-bg-runtime.png`, `cmp-bg-baked.png` (16); the full
shots `details-{play,save,card1}.png`, `details-play-baked.png`, `poster7.png`, `poster6-scrolled.png`, `rows.png`.
The helpers `compare.py` (crops side by side with the difference) and `offsets.py` (best integer shift of the text ink
per region, pure Python PNG decoding) are in the same folder.

Text offsets, preview − Android (dx, dy) in px: 16 — Zurück +1 0, title −1 0, subtitle −1 +1, hero 0 +1, meta 0 +1,
text 0 +1, „Film ansehen“ +1 0, „Merken“ 0 0, „Ähnliche Filme“ 0 0, „Alle ansehen ›“ 0 0, card titles 0 0 / −1 0;
04 — title −1 0, subtitle 0 +1, poster titles and lines within ±1 0, „Neu“ −1 0; settings/04 — headings 0 0, rows
0 0 / −1 0, chevron 0 0. The +1 in y comes from Chrome's baseline in `shot.py` (DALi's integer top plus CSS's own
rounding), not from the formula.

## Stand-in and tool changes (in this branch)

- Stand-in (all checked by SurfaceCheck: 88 types, 1188 members in API 5): `FontClient` (`Instance`,
  `AddCustomFontDirectory`), `View.Background` (property map), `PropertyArray` + `PropertyValue(PropertyArray)` /
  `Get(PropertyArray)`, `GradientVisualProperty`; `Font.Ascent/Descent/LineHeight` with FreeType's rounding for head
  flag 8 (CLAUDE.md's „line height ceil(asc) − floor(desc)“ is now only the rule for fonts without that flag).
- `Scene.cs` (`/scene`): gradient backgrounds, a view's tint (`color`), `ScaleToFill` pictures, font weights,
  bounding-box clipping.
- `tools/shot.py`: DALi's line height for labels (it used CSS 1.25), spaces kept (`white-space: pre`; „‹   Zurück“ lost
  its spaces), 9-patches as blocks (a 6 px bar was drawn 9 px low on the inline baseline), gradients, tints, cover
  crops, `host:port`.
- `scripts/preview.sh`: `NAVI_PREVIEW_PORT` (another worktree's preview held 8765; this spike ran on 8773).

## Open device checks (one Q60R session, ≈ 30 min, after the owner's go)

Prepare on the Mac: `python3 -I tools/assets/specs/clear.py ../NaviAndroidTV` (Roboto ships in res/fonts since P03:
static Regular, Medium, Bold), `scripts/deploy.sh`, Navi in front, the fairy resting. All calls against
`http://<tv-ip>:8765`.

1. **Font and baseline:** `POST /spike/klar {"metrics":true}` → `font` says „res/fonts added“; every row's `h` equals
   `expectH` (rounded rule; 29 at 24 px means grid fit: switch `KlarText.Ascent` to ceil); widths within 1 px per
   100 px of the preview's (preview: „Hamburgefonstiv“ 20/24/26/30/42/56/64 px = 155/186/201/232/324/432/494; „Wähle
   einen Film.“ 24 px 400/600/700 = 188/191/191; „Das Archiv“ 64 px = 304/308/310); 600 and 700 wider than 400 (the
   variable font's named instances resolve; P03 ships static 400/500/700, 600 is Bold). Run once more with
   res/fonts moved aside to record the TV font's metrics (the fallback's numbers).
2. **Look** (the owner judges at 3 m, a phone photo for the record): `{"view":"details","focus":"play"}`, then Right,
   Down, Right … Back closes: the seam's halo soft and unbanded, no dark fringe (premultiplied blending); the rim
   crisp, its centre empty (BorderOnly); card corners round (mask at the picture's size, not stretched); shade and
   placeholder smooth; texts sharp and in Roboto; the background gradient without bands. `{"view":"details","bg":
   "baked"}` side by side.
3. **Grid:** `{"view":"poster","columns":7}`: single Downs/Ups 0.6 s apart, then Down held 3 s → `/diag` notes „klar
   grid … texts in the key's frame“ and `frames` (p99, late) during the scroll; how long a poster scrolled into view
   shows its placeholder (DALi's loader thread decodes and masks).
4. **Rows:** `{"view":"rows"}`, Up/Down: the rim over the focused fill without a doubled fill at its inner edge.
5. **Bench:** `POST /spike/klar {"bench":true}`, ≈ 45 s without keys, then `GET /spike/klar`: per case `cs` (C#) and
   `settle` (until DALi's event processing is done): label.create(.600), label.text(.long), label.color, label.toggle,
   card.create, poster.create, poster.bind, row.bind, panel.build, row.focus, rim.focus, seam.focus, pill.focus,
   grid.scroll. These numbers replace the brackets above and set the budget (cells per binder tick, re-layouts per key
   frame, prebuild step).
6. **Two layers vs one:** with the fairy flying (any key), `frames` in `/diag` for the runtime and the baked background
   (Tizen 5.0's DALi most likely redraws the whole screen every frame, so the second full-screen layer costs fill rate).

## For P11 (and P03/P04)

- Ship Roboto as static instances (400, 600, 700) unless check 1 shows the variable font's weights resolve; P03 owns
  `res/fonts/` (done: Regular, Medium, Bold of roboto-3-classic v3.016, which has no static SemiBold; the `.gitignore`
  line and the `--fonts` staging are gone).
- Port a Roboto advance table to Navi.Core (pure C#, testable): pill widths, ellipsis decisions and render.py's word
  wrap without asking DALi (`NaturalSize` lays the text out on the UI thread; the spike uses it for three widths only).
- Keep the spike's patterns: shape at `Pad` inside the item, `Place` truncating like Android's margins (whole pixels),
  white 9-patches tinted per use, rims/seams made at the first focus and toggled by visibility, labels with fixed sizes
  whose texts are set only on change, pictures at exactly their mask's size, the grid's own binder ticker.
- Bake the page backgrounds on the Mac (`clear_page_<art>.jpg` shows the way); runtime gradient + art only for
  backgrounds of an item's own picture.
