"""The design's shapes: what Android's ui/pages draws at runtime, baked once (gen.py area "design").

API 5 has no View.CornerRadius, no canvas and no runtime baking of blurs, so every rim, seam, rounded fill and icon of
the pages' components (src/Navi/Ui/Pages, P11) is a picture made here (spike S3, docs/research/design-on-nui.md).
Geometry and colours come from the Android checkout's design (Klar's `app/src/main/assets/designs/clear/design.json`:
tokens, `colors`, `radii`) and from the Android components' constants (FocusItem, Glow, TextButton, HeaderTool,
HeaderClock, KeyButton, ListRow, Slider, PosterCard), so nothing is guessed; headless Chrome's canvas rasterises with Skia like Android. Pictures of
a cell's own size (masks, placeholders, card shades) are made by the app at runtime (Shapes), for any size.

    python3 -I tools/assets/gen.py --only design [path/to/NaviAndroidTV]

9-patches carry DALi's 1 px guides (black = stretch); a shape the app sizes to the content is never stretched in a
direction where that would bend it (rims and fills: one straight pixel; seams: their real height, only sideways).
  design_rimdark_<r>.9      the focus rim's dark edge (focus_width + 4, focus_outer) centred on the edge of a shape of
                           corner r, RIM_PAD of room around it; the app draws it over pictures and under fills, so a
                           filled shape shows only its outer half (Android: rimOuter before drawOver)
  design_rimlight_<r>.9     the rim's light line (focus_width, focus_color) on the same edge, over everything
  design_fill_<r>.9         a white rounded rect (fills, surfaces, keys, badges), tinted by the view's colour
  design_bar_<h>.9          a white capsule h high (progress tracks and bars, sliders)
  design_seam_<h>.9         „Lichtsaum“ of a control h high (radius h/2): Android's baked Glow drawn twice, its shadow
                           SEAM_DROP lower at SEAM_SHADOW_ALPHA, the focus_lift fill and the 2 px light line; SEAM_PAD room
  design_band_<r>_<h>.9     PosterCard's shade under the progress (h = 56)
  design_badge_check        a poster's ✓ (ink at 85 % with the light check), 34 px
  design_icon_play          the button's ▷ (white, tinted), its left end at PLAY_REF
  design_icon_check         a list row's ✓ (white), centred in 32 px
  design_icon_backspace     the search keyboard's ⌫ (white), 2 px of room around its 26 × 18
  design_tool_<kind>        the header's search, settings and profile strokes (white), centred in 48 px
  design_divider            the clock's divider line in the clock view's left 8 × 40 px (white)
  design_knob_24            the slider's knob (primary with a 2 px ink edge), centred in 28 px
  design_dot_22             a white disc (a list row's level knob, drawn at 16 or 22 px)
  design_live_<glyph>       a live card's ⏮ ⏭ ⏸ ▶ › (white, tinted), around the centre of a 72 px square
  design_player_<glyph>     the music player's ⏮ ⏸ ▶ ⏭ (white, tinted), around the centre of a 76 px square
  design_icon_carry_<side>  the ‹ › at the sides of a favourite tile being moved (white), its tip at CARRY_TIP
  design_caret_<side>       Fokus's header: the small › after a collapsed path part or section, ‹ before a section
                           (white, tinted muted), its tip at CARET_TIP
  design_glyph_<g>_<size>   the overview's line icons (OverviewCells.kt Glyphs: the views, sort, filter, ★, ✓) at a
                           size, white, GLYPH_ROOM px of room around the icon's size × size box
  design_sheetshadow_<r>.9  the elevation shadow around a lifted panel of corner r (the „Darstellung“ panel: Android's
                           outline shadow in ink, ambient + spot below); its centre lies under the panel (BorderOnly)
  design_line_<icon>_<px>   Ansehen's line icons (owner 2026-11-29, the drafts' ansehen.py ICONS: the details' compact
                           bar, the options sheet, chips, the meta line), white, on a 24 px grid scaled to px, centred
                           in px + 2 × LINE_ROOM; star_filled is filled
  design_disc_check_<d>     the watched mark of a card or a thumbnail (the drafts' check(): a primary disc of d px at
                           0.96 with an ink tick); design_disc_check_dark_<d> a season pill's (ink disc, light tick)
"""
import json, os

KIND = "canvas"

# Android's constants (ui/pages/Basics.kt, ui/Glow.kt, ui/pages/Components.kt, Controls.kt, OverviewCells.kt).
RIM_PAD = 5          # rimPad: ceil((focus_width + 4) / 2 + 1)
SEAM_SPREAD = 26     # the seam's glow reach
SEAM_DROP = 5        # its shadow's offset
SEAM_SHADOW_ALPHA = 70
SEAM_PAD = 32        # seamPad: ceil(SEAM_SPREAD + SEAM_DROP + 1)
# Control heights with the seam: „Alle ansehen ›“ 40, a favourites note 44, pills/tabs/Zurück/tools 48, seasons and the
# Darstellung's sizes 52, buttons 64 (button_height).
SEAM_HEIGHTS = [40, 44, 48, 52, 64]
# Radii beyond the tokens': the music player's progress knob (26 / 2), the stepper's keys (68 / 2), an artist's circle
# in a row of 320 × 200 cards ((200 − 39) / 2), a live card's round controls (Spielen's › at button_height 64, ⏮ ⏯ ⏭ at
# 72), the music player's ⏮ ⏯ ⏭ (76 / 2), an artist among Für dich's square covers (191 / 2, Musik), a profile's
# circle (I1: 200 / 2); Fokus's posters and stills (8, 10: Ansehen's genre rows, details, episodes).
RIM_EXTRA = [8, 10, 13, 32, 34, 36, 38, 80, 95, 100]
# A live card's glyphs (LiveCard.LiveControl.glyphPath): drawn around the centre of a LIVE_GLYPH px square.
LIVE_GLYPHS = ["skip_previous", "skip_next", "pause", "play_fill", "chevron_right"]
LIVE_GLYPH = 72
# The music player's glyphs (Music.kt PlayerButton.drawOver: 26 px high), around the centre of its 76 px button.
PLAYER_GLYPHS = ["previous", "pause", "play", "next"]
PLAYER_GLYPH = 76
# Fills beyond the rims' radii: the „Neu“ badge (34 high), pills of 40/44/48/52 (half their height), buttons (64); the
# profiles' discs (I1): the PIN's dots (20), the header's initial (30), the PIN's small circle (80); Fokus's 60 px pills
# (Spielen's „Quellen“, Musik's ▶ Abspielen, 30) and Musik's output chips (16).
FILL_EXTRA = [10, 15, 16, 17, 20, 22, 24, 26, 30, 32, 33, 34, 40]
BAR_HEIGHTS = [4, 5, 6, 8, 12]  # the full-screen Start's progress, MediaCard's and PosterCard's, a list row's level, the slider
# FavoriteTile's ‹ › while it is carried (HomeViews.kt: 5 wide, 9 up and down from the tip, 3 px, round): the tip of
# design_icon_carry_left at (CARRY_TIP[0], CARRY_TIP[1]), of _right mirrored at (12 − CARRY_TIP[0], CARRY_TIP[1]).
CARRY_TIP = (3, 12)
# Fokus's header (FocusHeader.kt Part.drawChevron): a › of two 2 px lines (Paint's butt caps), 4 wide, 4 up and down from
# its tip, after a collapsed part's label (and a ‹ before a section's); the tip of design_caret_right at (CARET_TIP[0],
# CARET_TIP[1]) of its 8 × 12 picture, of _left mirrored at (8 − CARET_TIP[0], CARET_TIP[1]).
CARET_TIP = (6, 6)
# PosterCard's band under its progress, 56 high: a poster's corner (card_radius) and a compact poster's (16).
BANDS = [(22, 56), (16, 56)]
# OverviewCells.kt Glyphs at the sizes its cells draw them: the view segments (24) and the panel's tiles (30), the sort
# and filter pills (22), ★ of the compact line (18), a list row's rating (20) and favourite (24), ✓ of a chip (20), a
# list row (22) and a panel row (26).
GLYPHS = [(g, 24) for g in ("wide", "poster", "list", "compact")] + [(g, 30) for g in ("wide", "poster", "list", "compact")] + \
    [("sort", 22), ("filter", 22), ("star", 18), ("star", 20), ("star", 24), ("check", 20), ("check", 22), ("check", 26)]
GLYPH_ROOM = 2
# The „Darstellung“ panel's shadow (ViewPanel: elevation 24, outline shadows in ink), fitted to the reference shots
# (the reference shots watch/09, 12: ink at 0.33 on the panel's sides falling to 0 in ≈ 40 px, 0.10 three px above it, 0.37 below it
# and 0.13 still 33 px down): an ambient blur and a spot blur SHADOW_DY lower, alpha in 0..1, blur radii as CSS sigma.
SHEET_SHADOW = {"ambient": 0.2, "ambient_blur": 4, "spot": 0.46, "spot_blur": 24, "dy": 20}
# The ▷ in design_icon_play.png: the triangle's left end is at (PLAY_REF[0], PLAY_REF[1]) of the picture.
PLAY_REF = (3, 16)
# Ansehen's line icons (the approved drafts, ansehen.py ICONS / FILLED: SVG paths on a 24 px grid around (0, 0), drawn like
# the header's tools: 2.5 px, round caps and joins). Each at the scales its places draw it, with the stroke they use:
# the details' compact bar 1.05 (kompakt.py icon_bar), the options sheet 1.0 (d1), a chip on a picture 0.72 / 2.2 (the
# series details' „Weiterschauen“ chip), the meta line 0.9 / 2.3 (the next episode's date, ★), a link at 20 px (the
# collection's pill, the Darstellung panel's rows that lead somewhere: F1).
LINE_PATHS = {
    'play': 'M-6 -9L8 0L-6 9Z',
    'start': 'M-8 -8v16 M8 -8L-3 0L8 8Z',
    'check': 'M-8.5 .5L-2.5 6.5L9 -7',
    'remove': 'M-7 -7L7 7M7 -7L-7 7',
    'chevron': 'M-3.5 -8L4.5 0L-3.5 8',
    'down': 'M-7 -3.5L0 3.5L7 -3.5',
    'up': 'M-7 3.5L0 -3.5L7 3.5',
    'shuffle': 'M-10 -6h3.5c5.5 0 7.5 12 13 12h3.5 M-10 6h3.5c5.5 0 7.5 -12 13 -12h3.5 M6.5 -9.5l3.5 3.5l-3.5 3.5 M6.5 2.5l3.5 3.5l-3.5 3.5',
    'bookmark': 'M-6.5 -10h13v20l-6.5 -5.5l-6.5 5.5z',
    'trailer': 'M-10 -8.5h20v17h-20z M-5.5 -8.5v17 M5.5 -8.5v17 M-10 -3h4.5 M-10 3h4.5 M5.5 -3h4.5 M5.5 3h4.5',
    'calendar': 'M-9 -6.5h18v15.5h-18z M-9 -1.5h18 M-4.5 -9.5v5 M4.5 -9.5v5',
    'ring': 'M-9.5 0a9.5 9.5 0 1 0 19 0a9.5 9.5 0 1 0 -19 0',
    # An order row's handle (a7; Android's Glyphs.UPDOWN).
    'updown': 'M-5.5 -3L0 -8.5L5.5 -3 M-5.5 3L0 8.5L5.5 3',
    # A film's collection pill (e5; Android's Glyphs.STACK).
    'stack': 'M-9.5 -4.5h14v13h-14z M-5 -9h14.5v13.5',
    # The player's skip pill ▷| (G1; Android's SkipPill: a triangle and a bar, 22 px).
    'skip': 'M-8.8 -11L6.6 0L-8.8 11Z M10.45 -11v22',
    # Suche's „Sprechen“ key and its listening field (H1; Android's micGlyph, 16 × 26): the capsule, the cup, the stand.
    'mic': 'M-5 -8a5 5 0 0 1 10 0v5a5 5 0 0 1 -10 0z M8 -1a8 8 0 0 1 -16 0 M0 7v6',
    # A profile's PIN after its name (I1; Android's ProfileAvatar: a 14 × 11 body with 2 px corners, a shackle of 4).
    'lock': 'M-5 -2h10a2 2 0 0 1 2 2v7a2 2 0 0 1 -2 2h-10a2 2 0 0 1 -2 -2v-7a2 2 0 0 1 2 -2z M-4 -2v-1a4 4 0 0 1 8 0v1',
    # Requests (H2, drafts s1–s4; Android's Glyphs PLUS, WARN, HALF, CLOCK, DOWNLOAD, SEARCH, PHONE): the bar's „+ Anfragen“
    # and „⚠ Problem melden“, the states' chips and rows, the note's phone; the sheets' boxes (☐, ○, s1/s4).
    'warn': 'M0 -9L10 8.5H-10Z M0 -2.5v4.5',
    'half': 'M-9 0a9 9 0 1 0 18 0a9 9 0 1 0 -18 0',
    'clock': 'M-9.5 0a9.5 9.5 0 1 0 19 0a9.5 9.5 0 1 0 -19 0 M0 -5.5V0L3.5 2.5',
    'download': 'M0 -9V3 M-5.5 -2L0 3.5L5.5 -2 M-8 8.5H8',
    'search': 'M-8 -1.5a6.5 6.5 0 1 0 13 0a6.5 6.5 0 1 0 -13 0 M3.5 3.5L8.5 8.5',
    'phone': 'M-3.5 -9.5h7a2.5 2.5 0 0 1 2.5 2.5v14a2.5 2.5 0 0 1 -2.5 2.5h-7a2.5 2.5 0 0 1 -2.5 -2.5v-14a2.5 2.5 0 0 1 2.5 -2.5z M-1.5 6h3',
    'box': 'M-7 -12h14a5 5 0 0 1 5 5v14a5 5 0 0 1 -5 5h-14a5 5 0 0 1 -5 -5v-14a5 5 0 0 1 5 -5z',
    'radio': 'M-12 0a12 12 0 1 0 24 0a12 12 0 1 0 -24 0',
    # The bell (owner 2026-12-04; Android's BellTool: its body, the stem and the clapper's lower half around (0, 9.5), r 3).
    'bell': 'M-10 6L-8 3L-8 -2C-8 -12 8 -12 8 -2L8 3L10 6Z M0 -12L0 -10 M3 9.5A3 3 0 0 1 -3 9.5',
    # „Alle löschen“'s bin (Android's NotifyButton trash: five lines, 2 px).
    'trash': 'M-8 -6h16 M-3 -9h6 M-6 -6L-5 9 M6 -6L5 9 M-5 9h10',
    # Musik (owner 2026-11-29, variant A + C + D; Android's Glyphs PREVIOUS … MINUS, a8030a7): Für dich's ⏮ ⏸ ⏭ and „Album
    # öffnen“ ≡ on its bar, ⛶ „Player“, 🔈 the output chip, the volume and the Audioausgabe's rows, 👥 „Gäste“, − + of the
    # guests' volume. Android's arcs (addArc on an oval, degrees) as SVG arcs between the same end points.
    'previous': 'M-7 -7V7 M7 -7L-3 0L7 7Z',
    'next': 'M7 -7V7 M-7 -7L3 0L-7 7Z',
    'pause': 'M-4 -7V7 M4 -7V7',
    'lines': 'M-8.5 -6a.5 .5 0 1 0 1 0a.5 .5 0 1 0 -1 0 M-3.5 -6H8.5 M-8.5 0a.5 .5 0 1 0 1 0a.5 .5 0 1 0 -1 0 M-3.5 0H8.5 '
             'M-8.5 6a.5 .5 0 1 0 1 0a.5 .5 0 1 0 -1 0 M-3.5 6H8.5',
    'expand': 'M2 -8.5H8.5V-2 M8.5 -8.5L2 -2 M-2 8.5H-8.5V2 M-8.5 8.5L-2 2',
    'speaker': 'M-8.5 -3H-4.5L.5 -7.5V7.5L-4.5 3H-8.5Z M3.571 -3.064A4 4 0 0 1 3.571 3.064 M6.678 -5.745A6.5 7.5 0 0 1 6.678 5.745',
    'people': 'M-6.5 -4a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0 M-9.5 8C-9.5 3.5 -6.5 1.5 -3 1.5C.5 1.5 3.5 3.5 3.5 8 '
              'M4.392 -7.447A3.5 3.5 0 1 1 4.392 -.553 M5 1.6C7.8 2.2 9.5 4.2 9.5 8',
    'minus': 'M-7 0H7',
    'plus': 'M0 -7.5V7.5 M-7.5 0H7.5',
}
# Parts filled besides the stroke (◐'s left half, the dot of ⚠).
LINE_FILLS = {
    'half': 'M0 -9A9 9 0 0 0 0 9Z',
    'warn': 'M1.4 5.2a1.4 1.4 0 1 0 -2.8 0a1.4 1.4 0 1 0 2.8 0',
}
STAR = 'M0.00 -9.50L2.70 -2.72L9.99 -2.24L4.37 2.42L6.17 9.49L0.00 5.60L-6.17 9.49L-4.37 2.42L-9.99 -2.24L-2.70 -2.72Z'
# A saved title's bookmark on the bar is filled (Android's BarButton.on: the path filled and stroked).
LINE_ICONS = [(k, 1.05, 2.5) for k in ('play', 'start', 'bookmark', 'check', 'down', 'up', 'trailer', 'shuffle', 'bookmark_filled')] + \
    [(k, 1.0, 2.5) for k in ('play', 'start', 'check', 'bookmark', 'remove', 'chevron', 'ring', 'updown', 'stack', 'skip', 'mic')] + \
    [('play', 0.72, 2.2), ('calendar', 0.9, 2.3), ('star_filled', 0.9, 0), ('lock', 1.0, 2.2)] + \
    [(k, 20 / 24, 2.5) for k in ('chevron', 'up', 'down')] + \
    [(k, 1.05, 2.5) for k in ('plus', 'warn', 'chevron')] + \
    [(k, 1.0, 2.5) for k in ('plus', 'warn', 'half', 'clock', 'download', 'search', 'phone', 'box', 'radio')] + \
    [(k, 0.72, 2.2) for k in ('check', 'half', 'clock', 'download', 'remove', 'plus', 'calendar', 'ring', 'warn')] + \
    [('check', 0.75, 3.0)] + \
    [(k, 1.05, 2.5) for k in ('previous', 'next', 'pause', 'lines')] + [('pause', 1.0, 2.5), ('speaker', 1.25, 2.5)] + \
    [(k, 22 / 24, 2 * 22 / 24) for k in ('speaker', 'people', 'expand', 'minus', 'plus')] + \
    [('bell', 1.0, 2.5), ('trash', 1.0, 2.0)]
LINE_ROOM = 4
# The watched marks: ansehen.py check(cx, cy, r): a card's (r 15) and a thumbnail's (r 13) light, a season pill's (r 11) dark.
# The bar's ✓ of a watched title is the dark disc too (Android's BarButton.on, r 15).
DISC_CHECKS = [(30, False), (26, False), (22, True), (30, True)]


def rgba(hex_):
    """'#rrggbb' or '#rrggbbaa' (alpha last, the design's order) → [r, g, b, a 0..1]."""
    h = hex_.lstrip("#")
    a = int(h[6:8], 16) / 255 if len(h) == 8 else 1.0
    return [int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16), round(a, 4)]


def items(android):
    theme = json.load(open(os.path.join(android, "app/src/main/assets/designs/clear/design.json")))
    t = theme["tokens"]
    c = {k: rgba(v) for k, v in t["colors"].items()}
    ink, light = rgba(t["ink"]), rgba(t["light"])
    radii = sorted(set(int(v) for v in t["radii"].values()) | {int(t["card_radius"])} | set(RIM_EXTRA))
    out = []
    for r in radii:
        s = 2 * (RIM_PAD + r) + 1 + 2
        out.append((f"design_rimdark_{r}.9", s, s, {"kind": "rim", "r": r, "width": t["focus_width"] + 4, "color": rgba(t["focus_outer"])}))
        out.append((f"design_rimlight_{r}.9", s, s, {"kind": "rim", "r": r, "width": t["focus_width"], "color": rgba(t["focus_color"])}))
    for r in sorted(set(radii) | set(FILL_EXTRA)):
        out.append((f"design_fill_{r}.9", 2 * r + 3, 2 * r + 3, {"kind": "fill", "r": r}))
    for h in BAR_HEIGHTS:
        out.append((f"design_bar_{h}.9", 2 * -(-h // 2) + 3, h + 2, {"kind": "bar", "h": h}))
    seam = {"glow": c["focus_glow"], "shadow": c["focus_shadow"], "lift": c["focus_lift"]}
    for h in SEAM_HEIGHTS:
        out.append((f"design_seam_{h}.9", h + 2 + 2 * SEAM_PAD + 2, h + 2 * SEAM_PAD + 2, dict(seam, kind="seam", h=h)))
    for r, h in BANDS:
        out.append((f"design_band_{r}_{h}.9", 2 * r + 3, h + 2, {"kind": "band", "r": r, "h": h, "color": c["shade_bottom"]}))
    out.append(("design_badge_check", 34, 34, {"kind": "badge_check", "ink": ink, "light": light}))
    out.append(("design_icon_play", 24, 32, {"kind": "play", "size": t["type_scale"]["body"], "ref": list(PLAY_REF)}))
    out.append(("design_icon_check", 32, 32, {"kind": "check"}))
    out.append(("design_icon_backspace", 30, 22, {"kind": "backspace"}))
    for tool in ["search", "settings", "profile"]:
        out.append((f"design_tool_{tool}", 48, 48, {"kind": "tool", "tool": tool}))
    out.append(("design_divider", 8, 40, {"kind": "divider"}))
    out.append(("design_knob_24", 28, 28, {"kind": "knob", "fill": rgba(t["primary"]), "edge": ink}))
    out.append(("design_dot_22", 22, 22, {"kind": "dot"}))
    for glyph in LIVE_GLYPHS:
        out.append((f"design_live_{glyph}", LIVE_GLYPH, LIVE_GLYPH, {"kind": "live", "glyph": glyph}))
    for glyph in PLAYER_GLYPHS:
        out.append((f"design_player_{glyph}", PLAYER_GLYPH, PLAYER_GLYPH, {"kind": "player", "glyph": glyph}))
    for side in ["left", "right"]:
        out.append((f"design_icon_carry_{side}", 12, 24, {"kind": "carry", "side": side, "tip": list(CARRY_TIP)}))
        out.append((f"design_caret_{side}", 8, 12, {"kind": "caret", "side": side, "tip": list(CARET_TIP)}))
    for glyph, size in GLYPHS:
        out.append((f"design_glyph_{glyph}_{size}", size + 2 * GLYPH_ROOM, size + 2 * GLYPH_ROOM,
                     {"kind": "glyph", "glyph": glyph, "size": size, "room": GLYPH_ROOM}))
    for kind, scale, stroke in LINE_ICONS:
        px = round(24 * scale)
        path = STAR if kind == 'star_filled' else LINE_PATHS[kind.replace('_filled', '')]
        out.append((f"design_line_{kind}_{px}", px + 2 * LINE_ROOM, px + 2 * LINE_ROOM,
                    {"kind": "line", "path": path, "scale": scale, "stroke": stroke, "filled": kind.endswith('_filled'),
                     "fill": LINE_FILLS.get(kind)}))
    primary = rgba(t["primary"])
    for d, dark in DISC_CHECKS:
        out.append((f"design_disc_check{'_dark' if dark else ''}_{d}", d, d,
                    {"kind": "disc_check", "d": d, "disc": ink if dark else primary[:3] + [0.96], "tick": light if dark else ink}))
    r = int(t["radii"]["panel"])
    reach = 3 * SHEET_SHADOW["spot_blur"] + SHEET_SHADOW["dy"]
    inner, pad = 2 * (r + reach) + 1, reach + 4
    out.append((f"design_sheetshadow_{r}.9", inner + 2 * pad + 2, inner + 2 * pad + 2,
                dict(SHEET_SHADOW, kind="sheetshadow", r=r, inner=inner, pad=pad, ink=ink)))
    return out


JS = r"""
const css = (c) => `rgba(${c[0]},${c[1]},${c[2]},${c[3]})`;
function crr(x, y, w, h, r) { g.beginPath(); g.roundRect(x, y, w, h, Math.min(r, w / 2, h / 2)); }
// DALi's n-patch guides: one black pixel row on top (columns that stretch), one column on the left (rows).
function guides(x0, x1, y0, y1) { g.save(); g.globalAlpha = 1; g.filter = 'none'; g.fillStyle = '#000';
  g.fillRect(1 + x0, 0, x1 - x0, 1); g.fillRect(0, 1 + y0, 1, y1 - y0); g.restore(); }
// Skia's BlurMaskFilter radius → sigma (SkBlurMask::ConvertRadiusToSigma), as Android's Glow passes it.
const sigma = (radius) => 0.57735 * radius + 0.5;
// Android's Glow.bake: a wide soft and a tight hot stroke on the shape's edge, one bitmap per (radius, spread, colour).
function bakeGlow(r, spread, color) {
  const k = Math.floor(r) + spread, size = 2 * k + 2, c = document.createElement('canvas'); c.width = c.height = size;
  const q = c.getContext('2d'), x = spread, w = size - 2 * spread;
  q.strokeStyle = css([color[0], color[1], color[2], 1]);
  q.lineWidth = spread * 0.30; q.filter = `blur(${sigma(spread * 0.42)}px)`; q.globalAlpha = 150 / 255;
  q.beginPath(); q.roundRect(x, x, w, w, r); q.stroke();
  q.lineWidth = spread * 0.10; q.filter = `blur(${sigma(spread * 0.14)}px)`; q.globalAlpha = 230 / 255;
  q.beginPath(); q.roundRect(x, x, w, w, r); q.stroke();
  const d = q.getImageData(k, k, 2, 2).data; let centre = 0; for (let i = 3; i < 16; i += 4) centre = Math.max(centre, d[i]);
  return { c, k, size, centre: centre > 1 };
}
// Android's Glow.draw: the baked glow as a 9-slice around [l, t, w, h], [alpha] 0..255.
function drawGlow(glow, l0, t0, w0, h0, spread, alpha) {
  const { c, k, size } = glow, l = l0 - spread, t = t0 - spread, rr_ = l0 + w0 + spread, bb = t0 + h0 + spread;
  const xs = [0, k, k + 2, size], dx = [l, l + k, rr_ - k, rr_], dy = [t, t + k, bb - k, bb];
  g.save(); g.globalAlpha = alpha / 255;
  for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++) {
    if (i == 1 && j == 1 && !glow.centre) continue;
    if (dx[i + 1] <= dx[i] || dy[j + 1] <= dy[j]) continue;
    g.drawImage(c, xs[i], xs[j], xs[i + 1] - xs[i], xs[j + 1] - xs[j], dx[i], dy[j], dx[i + 1] - dx[i], dy[j + 1] - dy[j]);
  }
  g.restore();
}
// Strokes of the design's icons: white, round caps and joins.
function pen(width) { g.strokeStyle = '#fff'; g.lineWidth = width; g.lineCap = 'round'; g.lineJoin = 'round'; }
const SEAM_PAD = %(seam_pad)d, RIM_PAD = %(rim_pad)d, SPREAD = %(spread)d, DROP = %(drop)d, SHADOW_ALPHA = %(shadow)d;
const draw = {
  // One stroke of FocusItem's rim (the dark edge or the light line), centred on the shape's edge.
  rim(d) { const P = RIM_PAD, r = d.r; g.translate(1, 1);
    g.lineWidth = d.width; g.strokeStyle = css(d.color); crr(P, P, 2 * r + 1, 2 * r + 1, r); g.stroke();
    g.translate(-1, -1); guides(P + r, P + r + 1, P + r, P + r + 1); },
  fill(d) { const r = d.r; g.translate(1, 1); g.fillStyle = '#fff'; crr(0, 0, 2 * r + 1, 2 * r + 1, r); g.fill();
    g.translate(-1, -1); guides(r, r + 1, r, r + 1); },
  bar(d) { const h = d.h, r = h / 2, W = 2 * Math.ceil(r) + 1; g.translate(1, 1); g.fillStyle = '#fff'; crr(0, 0, W, h, r); g.fill();
    g.translate(-1, -1); guides(Math.ceil(r), Math.ceil(r) + 1, Math.floor(h / 2), Math.floor(h / 2) + 1); },
  // FocusItem's light seam, in Android's order: shadow (DROP lower, SHADOW_ALPHA), glow twice, the lift, the 2 px line.
  seam(d) { const Q = SEAM_PAD, h = d.h, r = h / 2, w = 2 * r + 2; g.translate(1, 1);
    const shadow = bakeGlow(r, SPREAD, d.shadow), glow = bakeGlow(r, SPREAD, d.glow);
    drawGlow(shadow, Q, Q + DROP, w, h, SPREAD, SHADOW_ALPHA);
    drawGlow(glow, Q, Q, w, h, SPREAD, 255); drawGlow(glow, Q, Q, w, h, SPREAD, 255);
    g.fillStyle = css(d.lift); crr(Q, Q, w, h, r); g.fill();
    g.lineWidth = 2; g.strokeStyle = css(d.glow); crr(Q - 1, Q - 1, w + 2, h + 2, r + 1); g.stroke();
    g.translate(-1, -1); guides(Q + r, Q + r + 2, Q + r, Q + r + 1); },
  // PosterCard's band under the progress: transparent → shade_bottom at 0x80.
  band(d) { const r = d.r, h = d.h, W = 2 * r + 1, b = d.color; g.translate(1, 1);
    const gr = g.createLinearGradient(0, 0, 0, h); gr.addColorStop(0, 'rgba(0,0,0,0)'); gr.addColorStop(1, css([b[0], b[1], b[2], 0x80 / 255]));
    g.fillStyle = gr; crr(0, 0, W, h, r); g.fill(); g.translate(-1, -1); guides(r, r + 1, Math.floor(h / 2), Math.floor(h / 2) + 1); },
  // PosterCard's ✓: a 34 px disc of ink at 0xD9 with Glyphs.CHECK (20 px, 2-unit stroke) in light.
  badge_check(d) { const i = d.ink; g.fillStyle = css([i[0], i[1], i[2], 0xD9 / 255]); g.beginPath(); g.arc(17, 17, 17, 0, 2 * Math.PI); g.fill();
    const s = 20 / 24, o = 7; g.lineWidth = 2 * s; g.lineCap = 'round'; g.lineJoin = 'round'; g.strokeStyle = css(d.light);
    g.beginPath(); g.moveTo(o + 5 * s, o + 12.5 * s); g.lineTo(o + 9.5 * s, o + 17 * s); g.lineTo(o + 19 * s, o + 7.5 * s); g.stroke(); },
  // TextButton's ▷: h = 0.62 × size, 0.82 h wide, stroke 2.2, round joins; its left end at ref.
  play(d) { const h = d.size * 0.62, [x, y] = d.ref; g.lineWidth = 2.2; g.lineJoin = 'round'; g.strokeStyle = '#fff'; g.beginPath();
    g.moveTo(x, y - h / 2); g.lineTo(x + h * 0.82, y); g.lineTo(x, y + h / 2); g.closePath(); g.stroke(); },
  // ListRow's ✓ around the centre: (−10, 0) → (−3, 8) → (11, −11), 3.5 px.
  check(d) { pen(3.5); g.beginPath(); g.moveTo(6, 16); g.lineTo(13, 24); g.lineTo(27, 5); g.stroke(); },
  // KeyButton's ⌫: the 26 × 18 outline from (x0, cy) and its × around x0 + 16.5, 2.5 px; 2 px of room.
  backspace(d) { const x0 = 2, cy = 11, h = 9; pen(2.5); g.beginPath();
    g.moveTo(x0, cy); g.lineTo(x0 + 8, cy - h); g.lineTo(x0 + 26, cy - h); g.lineTo(x0 + 26, cy + h); g.lineTo(x0 + 8, cy + h); g.closePath();
    const cx = x0 + 16.5, e = 3.5; g.moveTo(cx - e, cy - e); g.lineTo(cx + e, cy + e); g.moveTo(cx + e, cy - e); g.lineTo(cx - e, cy + e); g.stroke(); },
  // HeaderTool's strokes around the 48 px circle's centre (24, 24), 2.5 px.
  tool(d) { const cx = 24, cy = 24; pen(2.5); g.beginPath();
    if (d.tool == 'search') { const sy = cy + 2; g.arc(cx - 2.5, sy - 2.5, 8, 0, 2 * Math.PI); g.moveTo(cx + 3.5, sy + 3.5); g.lineTo(cx + 10.5, sy + 10.5); }
    else if (d.tool == 'settings') { g.moveTo(cx, cy - 9); g.lineTo(cx, cy + 9); g.moveTo(cx - 9, cy); g.lineTo(cx + 9, cy);
      g.moveTo(cx - 6.5, cy - 6.5); g.lineTo(cx + 6.5, cy + 6.5); g.moveTo(cx + 6.5, cy - 6.5); g.lineTo(cx - 6.5, cy + 6.5); }
    else { g.arc(cx, cy - 5, 5, 0, 2 * Math.PI); g.moveTo(cx - 9, cy + 11); g.bezierCurveTo(cx - 8, cy + 4, cx + 8, cy + 4, cx + 9, cy + 11); }
    g.stroke(); },
  // HeaderClock's divider: from (4, 9) to (4, 36), 2.5 px, round caps.
  divider(d) { pen(2.5); g.beginPath(); g.moveTo(4, 9); g.lineTo(4, 36); g.stroke(); },
  // Slider's knob: a 24 px disc in primary with a 2 px ink edge centred on its rim.
  knob(d) { g.fillStyle = css(d.fill); g.beginPath(); g.arc(14, 14, 12, 0, 2 * Math.PI); g.fill();
    g.lineWidth = 2; g.strokeStyle = css(d.edge); g.stroke(); },
  dot(d) { g.fillStyle = '#fff'; g.beginPath(); g.arc(11, 11, 11, 0, 2 * Math.PI); g.fill(); },
  // LiveCard's glyphs around the square's centre (g = 22): ⏮ ⏭ ⏸ ▶ filled, › a 3 px stroke with round ends.
  live(d, w) { const cx = w / 2, cy = w / 2, G = 22; g.fillStyle = '#fff'; g.beginPath();
    const tri = (x0, dir) => { g.moveTo(x0, cy - G / 2); g.lineTo(x0 + dir * G * 0.8, cy); g.lineTo(x0, cy + G / 2); g.closePath(); };
    const bar = (x0, bw) => g.rect(x0, cy - G / 2, bw, G);
    if (d.glyph == 'skip_previous') { bar(cx - G * 0.62, 4); tri(cx + G * 0.5, -1); }
    else if (d.glyph == 'skip_next') { tri(cx - G * 0.5, 1); bar(cx + G * 0.62 - 4, 4); }
    else if (d.glyph == 'pause') { bar(cx - 8, 6); bar(cx + 2, 6); }
    else if (d.glyph == 'play_fill') tri(cx - G * 0.3, 1);
    else { pen(3); g.moveTo(cx - 4, cy - 8); g.lineTo(cx + 4, cy); g.lineTo(cx - 4, cy + 8); g.stroke(); return; }
    g.fill(); },
  // The music player's PlayerButton.drawOver around the square's centre (h = 26): ⏮ ⏭ two triangles 1 px off the
  // centre, ▶ one 0.32 h left of it, ⏸ two bars of 7 px (from −9 and +2).
  player(d, w) { const cx = w / 2, cy = w / 2, h = 26; g.fillStyle = '#fff'; g.beginPath();
    const tri = (x0, dir) => { g.moveTo(x0, cy - h / 2); g.lineTo(x0 + dir * h * 0.8, cy); g.lineTo(x0, cy + h / 2); g.closePath(); };
    if (d.glyph == 'previous') { tri(cx + 1, -1); tri(cx + h * 0.8 + 1, -1); }
    else if (d.glyph == 'next') { tri(cx - 1, 1); tri(cx - h * 0.8 - 1, 1); }
    else if (d.glyph == 'play') tri(cx - h * 0.32, 1);
    else { g.rect(cx - 9, cy - h / 2, 7, h); g.rect(cx + 2, cy - h / 2, 7, h); }
    g.fill(); },
  // OverviewCells.kt Glyphs.add at d.size with its paint (a 2-unit stroke, round ends; ★ filled and stroked), d.room in.
  glyph(d) { const s = d.size / 24, R = d.room; pen(2 * s); g.fillStyle = '#fff'; g.beginPath();
    const rr_ = (l, t, w, h, r) => g.roundRect(R + l * s, R + t * s, w * s, h * s, r * s);
    const poly = (...p) => { g.moveTo(R + p[0] * s, R + p[1] * s); for (let i = 2; i < p.length; i += 2) g.lineTo(R + p[i] * s, R + p[i + 1] * s); };
    if (d.glyph == 'wide') { rr_(2.5, 4.5, 8.5, 6.2, 1.4); rr_(13, 4.5, 8.5, 6.2, 1.4); rr_(2.5, 13.3, 8.5, 6.2, 1.4); rr_(13, 13.3, 8.5, 6.2, 1.4); }
    else if (d.glyph == 'poster') { rr_(2.2, 3.5, 5.4, 17, 1.3); rr_(9.3, 3.5, 5.4, 17, 1.3); rr_(16.4, 3.5, 5.4, 17, 1.3); }
    else if (d.glyph == 'list') { rr_(2.5, 4, 5, 4, 1); rr_(2.5, 10, 5, 4, 1); rr_(2.5, 16, 5, 4, 1);
      poly(11, 6, 21.5, 6); poly(11, 12, 21.5, 12); poly(11, 18, 21.5, 18); }
    else if (d.glyph == 'compact') { for (const ty of [3.5, 13.1]) for (const tx of [2.5, 7.8, 13.1, 18.4]) rr_(tx, ty, 4, 7.4, 0.9); }
    else if (d.glyph == 'sort') { poly(7, 20, 7, 4); poly(3.5, 7.5, 7, 4, 10.5, 7.5); poly(17, 4, 17, 20); poly(13.5, 16.5, 17, 20, 20.5, 16.5); }
    else if (d.glyph == 'filter') { poly(3, 6, 21, 6); poly(6.5, 12, 17.5, 12); poly(10, 18, 14, 18); }
    else if (d.glyph == 'star') { poly(12, 3.2, 14.7, 8.7, 20.7, 9.6, 16.35, 13.85, 17.35, 19.85, 12, 17, 6.65, 19.85, 7.65, 13.85, 3.3, 9.6, 9.3, 8.7);
      g.closePath(); g.fill(); }
    else poly(5, 12.5, 9.5, 17, 19, 7.5);
    g.stroke(); },
  // Ansehen's line icons: the drafts' SVG path on its 24 px grid at d.scale around the picture's centre, the stroke d.stroke
  // px wide whatever the scale (ansehen.py icon(): stroke / size inside scale(size)); ★ filled.
  line(d, w, h) { g.save(); g.translate(w / 2, h / 2); g.scale(d.scale, d.scale); const p = new Path2D(d.path);
    if (d.filled) { g.fillStyle = '#fff'; g.fill(p); if (d.stroke > 0) { pen(d.stroke / d.scale); g.stroke(p); } }
    else { pen(d.stroke / d.scale); g.stroke(p); }
    if (d.fill) { g.fillStyle = '#fff'; g.fill(new Path2D(d.fill)); }
    g.restore(); },
  // The watched mark (ansehen.py check()): a disc of d px, the tick (−6.5k, 0.5k) → +(4.5k, 4.5k) → +(8.5k, −9.5k), 2.6k.
  disc_check(d) { const r = d.d / 2, k = r / 15; g.fillStyle = css(d.disc); g.beginPath(); g.arc(r, r, r, 0, 2 * Math.PI); g.fill();
    g.lineWidth = 2.6 * k; g.lineCap = 'round'; g.lineJoin = 'round'; g.strokeStyle = css(d.tick); g.beginPath();
    g.moveTo(r - 6.5 * k, r + 0.5 * k); g.lineTo(r - 2 * k, r + 5 * k); g.lineTo(r + 6.5 * k, r - 4.5 * k); g.stroke(); },
  // ViewPanel's shadow: a corner-r shape `inner` px square at `pad`, ink blurred twice (ambient, spot `dy` lower).
  sheetshadow(d) { const P = d.pad, S = d.inner, r = d.r, k = d.ink; g.translate(1, 1);
    g.filter = `blur(${d.ambient_blur}px)`; g.fillStyle = css([k[0], k[1], k[2], d.ambient]); crr(P, P, S, S, r); g.fill();
    g.filter = `blur(${d.spot_blur}px)`; g.fillStyle = css([k[0], k[1], k[2], d.spot]); crr(P, P + d.dy, S, S, r); g.fill();
    g.filter = 'none'; g.translate(-1, -1); const m = P + Math.floor(S / 2); guides(m, m + 1, m, m + 1); },
  // FavoriteTile's ‹ / ›: from (tip + 5, tip − 9) to the tip and on to (tip + 5, tip + 9), mirrored for ›; 3 px, round.
  carry(d, w) { const [x0, y0] = d.tip, x = d.side == 'left' ? x0 : w - x0, s = d.side == 'left' ? 1 : -1; pen(3); g.beginPath();
    g.moveTo(x + s * 5, y0 - 9); g.lineTo(x, y0); g.lineTo(x + s * 5, y0 + 9); g.stroke(); },
  // FocusHeader's › / ‹: two lines from (tip − 4, tip − 4) to the tip and from the tip to (tip − 4, tip + 4), mirrored for ‹;
  // 2 px with butt caps (Android's drawLine with a plain Paint).
  caret(d, w) { const [x0, y0] = d.tip, x = d.side == 'right' ? x0 : w - x0, s = d.side == 'right' ? -1 : 1;
    g.strokeStyle = '#fff'; g.lineWidth = 2; g.lineCap = 'butt';
    g.beginPath(); g.moveTo(x + s * 4, y0 - 4); g.lineTo(x, y0); g.stroke();
    g.beginPath(); g.moveTo(x, y0); g.lineTo(x + s * 4, y0 + 4); g.stroke(); },
};
for (const name in L) at(name, (w, h) => draw[DATA[name].kind](DATA[name], w, h));
""" % {"seam_pad": SEAM_PAD, "rim_pad": RIM_PAD, "spread": SEAM_SPREAD, "drop": SEAM_DROP, "shadow": SEAM_SHADOW_ALPHA}
