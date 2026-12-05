#!/usr/bin/env python3
"""The Android app's designs and console pictures for the Tizen app (docs/port-plan.md P04, P21; designs as data, wave
0b): src/Navi/res/designs/ and src/Navi/res/sources/ and res/weather/ are made here, never by hand.

    python3 -I tools/design_sync.py [path/to/NaviAndroidTV]            copy the designs, bake the pages that changed
    python3 -I tools/design_sync.py --force [path/to/NaviAndroidTV]    bake every page again (same bytes on this Mac)
    python3 -I tools/design_sync.py --check [path/to/NaviAndroidTV]    exit 1 when res/designs, sources or weather differ

Copies Android's app/src/main/assets/designs/ as it is, path for path (docs/designs.md in Android: one folder per design,
`<id>/design.json` and its own pictures; Klar's `clear/` has the art — page art 1280 x 720, Start's cards — Fokus's
`focus/` only its design.json naming Klar's pictures), and bakes each design's static page backgrounds the way Android's
theme/ThemeArt.kt bakes them at runtime (NUI API 5 has no canvas, docs/research/design-on-nui.md), at 1280 x 720
(Android's Backgrounds bakes the pages at two thirds of the 1920 x 1080 screen; DALi stretches it like HWUI does). A
design with `modes` (Fokus: dark, light) is baked once per mode with `modes.<mode>` laid over `tokens` (Android's
Theme.overlay: a group such as `colors` key by key, anything else replaced); its pages lie in `pages/<mode>/`.

Klar (ThemeArt.bake): the gradient top -> bottom over the diagonal with the art at 24 % on top:

  res/designs/clear/pages/<art>.jpg        an art on the light gradient (`top` -> `bottom`), one per name of `art`
  res/designs/clear/pages/plain.jpg        the light gradient alone (a page without art)
  res/designs/clear/pages/dark.jpg         the dark gradient (`dark_top` -> `dark_bottom`): pages with light text
  res/designs/clear/pages/dark/<art>.jpg   an art on the dark gradient (the music player)

Fokus (ThemeArt.field, FIELD below): every page is the colour field of its picture on the mode's gradient top -> bottom
(dark or not: Fokus has one gradient per mode), the picture decoded at 1/16 of the page (80 x 45: Android bakes a Fokus
page at a third of the screen and decodes its picture at 1/8 of that, ThemeArt.FIELD_DIV), box-blurred there
(radius 9, three passes: Backgrounds.blurSmall), stretched over the page at alpha 230, under a radial veil of the
mode's `bottom` colour (centre 35 % / 40 %, radius 85 % of the width; light mode a lighter veil). Only what is static is
baked here: the design's own art names and the gradient alone; a page's or item's content picture is the field of that
content and comes with Fokus's pages (a later wave):

  res/designs/focus/pages/<mode>/plain.jpg   the mode's gradient under the veil (Fokus's `plain` and `dark`)
  res/designs/focus/pages/<mode>/<art>.jpg   an art's colour field (Fokus's `<art>` and `dark/<art>`)

The file name is ThemeArt's key without `theme:` (Navi.Core's Theme.BakedPage names them per design and mode). An item's
own picture (`img:`) changes with the item and is drawn at runtime as two layers (P18).

The consoles' pictures come along (P21): Android's app/src/main/assets/sources/ is copied as it is to res/sources/
(`<id>_card.jpg`, the console art the pages show, from Android's tools/consolecards; `<id>_shot.png`, the product picture
staged for Spielen, from Android's tools/consoleshot, which needs swiftc and the owner's art/: never made here), and
so do the weather pictures of Start's Zuhause card (2026-11-28): Android's app/src/main/assets/weather/ as it is to
res/weather/ (`day-<condition>.jpg`, `night-<condition>.jpg`, 960 x 540, Navi.Core's WeatherArt). Klar's math is
ThemeArt's: Skia's two-stop gradient over the unit square stretched to the page (t = (u + v) / 2 at pixel centres) with
Android's dither (an 8 x 8 ordered dither of the gradient, as `isDither` asks), then the art drawn 1:1 at alpha
round(0.24 x 255) = 61 (src-over in 8 bit). Fokus's field follows the same steps in floating point (bilinear stretch,
the veil's stops interpolated, the ordered dither): the same picture as Android's, not its exact bytes (Android's
decoder scales the picture down itself; here sips does). macOS's sips decodes the art, scales the field's picture and
encodes the JPEG (no imaging in Python's standard library; the same bytes on every run).

A page is baked only when its inputs changed (the colours, the art's bytes, the size, the quality, BAKE / FIELD_BAKE):
tools/design_sync.json keeps each page's input hash and file hash, so another macOS's JPEG encoder does not rewrite
unchanged pages. The Android checkout defaults to NaviAndroidTV next to the main checkout (from a worktree too).
"""
import argparse, hashlib, json, math, os, shutil, struct, subprocess, sys, tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DESIGN = os.path.join(ROOT, "src/Navi/res/designs")
RECORD = os.path.join(ROOT, "tools/design_sync.json")
ANDROID_DESIGN = "app/src/main/assets/designs"
ANDROID_ASSETS = "app/src/main/assets"
# Folders copied as they are: the consoles' card art and their staged product pictures (GamesRepo.ArtUrl, ShotUrl), the
# default weather pictures of Start's Zuhause card (WeatherArt). Android's assets folder → res folder, and what it holds.
COPIED = [("sources", "console pictures"), ("weather", "weather pictures")]

# Android's Backgrounds.load: a page is baked at screenW * 2 / 3 x screenH * 2 / 3 (1920 x 1080 → 1280 x 720).
W, H = 1280, 720
# ThemeArt.ART_ALPHA (0.24) as the paint's 8-bit alpha (Paint.alpha = roundToInt(0.24 * 255)).
ALPHA = 61
QUALITY = 80
# Bumped when the bake's math changes (every page is baked again).
BAKE = 1
DARK, PLAIN, DARK_ART = "dark", "plain", "dark/"
# The designs whose pages are colour fields (Android's ThemeArt.bake: `th.id == Designs.FOCUS` → field()).
FIELD = {"focus"}
# ThemeArt.FIELD_DIV (Android's 8 at its 640 px wide bake: 16 at this file's 1280), FIELD_BLUR (three passes), the field's alpha (230) and the veil's stops (alpha of `bottom` at 0, 55 %
# and 100 % of the radius; dark and light), its centre and radius (fractions of the page).
FIELD_DIV, FIELD_BLUR, FIELD_PASSES, FIELD_ALPHA = 16, 9, 3, 230
VEIL_DARK, VEIL_LIGHT, VEIL_AT = (0x8C, 0xCC, 0xF2), (0x52, 0x8C, 0xCC), (0.0, 0.55, 1.0)
VEIL_CX, VEIL_CY, VEIL_R = 0.35, 0.4, 0.85
# Bumped when the field's math changes (every Fokus page is baked again).
FIELD_BAKE = 2

# Bayer's 8 x 8 ordered dither: the threshold of pixel (x, y) is (M[y][x] + 0.5) / 64 of one level.
BAYER = [[0, 32, 8, 40, 2, 34, 10, 42], [48, 16, 56, 24, 50, 18, 58, 26], [12, 44, 4, 36, 14, 46, 6, 38],
         [60, 28, 52, 20, 62, 30, 54, 22], [3, 35, 11, 43, 1, 33, 9, 41], [51, 19, 59, 27, 49, 17, 57, 25],
         [15, 47, 7, 39, 13, 45, 5, 37], [63, 31, 55, 23, 61, 29, 53, 21]]


def android_default():
    """NaviAndroidTV next to the main checkout of this repo (a worktree's git common dir names the main one)."""
    try:
        common = subprocess.run(["git", "-C", ROOT, "rev-parse", "--path-format=absolute", "--git-common-dir"],
                                capture_output=True, text=True, check=True).stdout.strip()
        main = os.path.dirname(common)
    except (OSError, subprocess.CalledProcessError):
        main = ROOT
    return os.path.join(os.path.dirname(main), "NaviAndroidTV")


def sha(data):
    return hashlib.sha256(data).hexdigest()[:16]


def read(path):
    with open(path, "rb") as f:
        return f.read()


def rgb(hex_):
    """'#rrggbb' (a token's colour) → (r, g, b)."""
    h = hex_.lstrip("#")
    if len(h) not in (6, 8):
        raise SystemExit(f"design colour {hex_!r} is not #rrggbb")
    return int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16)


# ---- what Android ships, and what the Tizen app gets ------------------------------------------------------------------

def android_files(android, folder=ANDROID_DESIGN):
    """Every file of Android's assets/design (or another assets [folder]), by its path below it ('lake.jpg')."""
    base = os.path.join(android, folder)
    out = {}
    for d, _, files in os.walk(base):
        for f in files:
            if f.startswith("."):
                continue
            p = os.path.join(d, f)
            out[os.path.relpath(p, base)] = p
    return dict(sorted(out.items()))


def overlay(base, mode):
    """Android's Theme.overlay: [base] with [mode]'s tokens laid over it; an object (`colors`, `radii`, `type_scale`) is
    merged key by key, anything else replaced."""
    out = json.loads(json.dumps(base))
    for k, v in (mode or {}).items():
        if isinstance(v, dict) and isinstance(out.get(k), dict):
            out[k].update(v)
        else:
            out[k] = v
    return out


def pages(android):
    """The pages to bake: res path below res/designs → spec, per design and mode. A spec is ("page", gradient, art) for
    Klar's bake or ("field", gradient, mode, art) for a colour field (FIELD); art is a file or None."""
    out = {}
    base = os.path.join(android, ANDROID_DESIGN)
    for design in sorted(os.listdir(base)):
        path = os.path.join(base, design, "design.json")
        if not os.path.isfile(path):
            continue
        d = json.loads(read(path))
        art = {name: os.path.join(android, ANDROID_ASSETS, p) for name, p in (d.get("art") or {}).items()}
        modes = d.get("modes") or {}
        for mode in list(modes) or [""]:
            tokens = overlay(d.get("tokens", {}), modes.get(mode))
            light = (rgb(tokens.get("top", "#d6d9ec")), rgb(tokens.get("bottom", "#a8b2ce")))
            dark = (rgb(tokens.get("dark_top", "#101d39")), rgb(tokens.get("dark_bottom", "#344764")))
            folder = f"{design}/pages/" + (f"{mode}/" if mode else "")
            if design in FIELD:
                specs = [(PLAIN, None)] + list(art.items())
                out.update((f"{folder}{name}.jpg", ("field", light, mode, a)) for name, a in specs)
            else:
                specs = [(name, light, a) for name, a in art.items()] + [(PLAIN, light, None), (DARK, dark, None)]
                specs += [(DARK_ART + name, dark, a) for name, a in art.items()]
                out.update((f"{folder}{name}.jpg", ("page", grad, a)) for name, grad, a in specs)
    return dict(sorted(out.items()))


def inputs(spec):
    """The hash of everything a page is made from."""
    if spec[0] == "field":
        _, grad, mode, art = spec
        parts = ["field", str(FIELD_BAKE), f"{W}x{H}", str(QUALITY), json.dumps(grad), mode, sha(read(art)) if art else "-"]
    else:
        # Klar's pages keep the hash they had before the designs moved into folders (no bake for an unchanged page).
        _, grad, art = spec
        parts = [str(BAKE), f"{W}x{H}", str(ALPHA), str(QUALITY), json.dumps(grad), sha(read(art)) if art else "-"]
    return sha("|".join(parts).encode())


# ---- the bake ---------------------------------------------------------------------------------------------------------

def bmp_pixels(path, tmp, size=None):
    """A picture's pixels through sips (scaled to [size] = (w, h) first when given): (w, h, RGB bytes top to bottom)."""
    bmp = os.path.join(tmp, "art.bmp")
    cmd = ["sips", "-s", "format", "bmp"] + (["-z", str(size[1]), str(size[0])] if size else []) + [path, "--out", bmp]
    subprocess.run(cmd, check=True, capture_output=True)
    d = read(bmp)
    off = struct.unpack("<I", d[10:14])[0]
    w, h, _, bpp = struct.unpack("<iiHH", d[18:30])
    if bpp != 24:
        raise SystemExit(f"{path}: sips wrote a {bpp}-bit BMP, 24 expected")
    stride = (w * 3 + 3) & ~3
    rows = [d[off + y * stride:off + y * stride + w * 3] for y in range(abs(h))]
    if h > 0:
        rows.reverse()  # bottom-up
    out = bytearray()
    for r in rows:
        line = bytearray(len(r))
        line[0::3], line[1::3], line[2::3] = r[2::3], r[1::3], r[0::3]  # BGR → RGB
        out += line
    return w, abs(h), bytes(out)


def decode(path, tmp):
    """The JPEG's pixels: RGB bytes, rows top to bottom (W x H expected, like Android's page art)."""
    w, h, px = bmp_pixels(path, tmp)
    if (w, h) != (W, H):
        # Android's page art is W x H, so ThemeArt draws it 1:1 (its cover scale is 1); anything else needs a resample.
        raise SystemExit(f"{path}: {w} x {h}, the page art is {W} x {H} (Android's tools/design_sync.py)")
    return px


def gradient(grad):
    """ThemeArt's diagonal gradient, dithered to 8 bit: RGB bytes, rows top to bottom."""
    (t0, t1, t2), (b0, b1, b2) = grad
    top, delta = (t0, t1, t2), (b0 - t0, b1 - t1, b2 - t2)
    # t at the pixel centre (x + 0.5, y + 0.5) of the unit square stretched to W x H: ((x + .5) / W + (y + .5) / H) / 2.
    tx = [(x + 0.5) / (2 * W) for x in range(W)]
    out = bytearray(W * H * 3)
    for y in range(H):
        ty = (y + 0.5) / (2 * H)
        dither = [(BAYER[y & 7][x & 7] + 0.5) / 64 for x in range(8)]
        i = y * W * 3
        for c in range(3):
            base, d = top[c], delta[c]
            line = bytes(min(255, max(0, int(base + d * min(1.0, tx[x] + ty) + dither[x & 7]))) for x in range(W))
            out[i + c:i + W * 3:3] = line
    return bytes(out)


# out = (g * (255 − a) + art * a + 127) // 255: Skia's 8-bit src-over of the art at paint alpha a over the gradient.
BLEND = bytes((g * (255 - ALPHA) + p * ALPHA + 127) // 255 for g in range(256) for p in range(256))


def box_blur(px, w, h, r, passes):
    """Backgrounds.boxBlur: a separable box blur of radius [r], [passes] times, edges clamped, integer division."""
    div = 2 * r + 1
    src = [list(px[i::3]) for i in range(3)]
    for _ in range(passes):
        for horizontal in (True, False):
            outer, inner = (h, w) if horizontal else (w, h)
            dst = [[0] * (w * h) for _ in range(3)]
            for c in range(3):
                s, t = src[c], dst[c]
                for o in range(outer):
                    if horizontal:
                        line = [s[o * w + min(max(i, 0), inner - 1)] for i in range(-r - 1, inner + r + 1)]
                    else:
                        line = [s[min(max(i, 0), inner - 1) * w + o] for i in range(-r - 1, inner + r + 1)]
                    # line[k] is position k - r - 1: the window of i is line[i + 1 .. i + 2r + 1].
                    acc = sum(line[1:2 * r + 2])
                    for i in range(inner):
                        t[o * w + i if horizontal else i * w + o] = acc // div
                        acc += line[i + 2 * r + 2] - line[i + 1]
            src = dst
    out = bytearray(w * h * 3)
    for c in range(3):
        out[c::3] = bytes(src[c])
    return bytes(out)


def stretch_x(sw):
    """Per page column: the picture's two columns and the weight of the right one (bilinear at pixel centres, clamped)."""
    cols = []
    for x in range(W):
        f = min(max((x + 0.5) * sw / W - 0.5, 0.0), sw - 1.0)
        cols.append((int(f), min(int(f) + 1, sw - 1), f - int(f)))
    return cols


def stretch_row(px, sw, sh, cols, y):
    """Row [y] of the [sw] x [sh] picture stretched bilinearly to W x H: 3 lists of W floats (R, G, B)."""
    fy = min(max((y + 0.5) * sh / H - 0.5, 0.0), sh - 1.0)
    y0 = int(fy)
    y1, wy = min(y0 + 1, sh - 1), fy - y0
    out = []
    for c in range(3):
        a = [px[(y0 * sw + x) * 3 + c] * (1 - wy) + px[(y1 * sw + x) * 3 + c] * wy for x in range(sw)]
        out.append([a[x0] * (1 - wx) + a[x1] * wx for x0, x1, wx in cols])
    return out


def veil(mode):
    """The radial veil's alpha (0..1) per pixel, rows top to bottom: ThemeArt.field's RadialGradient."""
    stops = [a / 255 for a in (VEIL_LIGHT if mode == "light" else VEIL_DARK)]
    cx, cy, r = W * VEIL_CX, H * VEIL_CY, W * VEIL_R
    out = []
    for y in range(H):
        dy2 = (y + 0.5 - cy) ** 2
        row = []
        for x in range(W):
            t = min(1.0, ((x + 0.5 - cx) ** 2 + dy2) ** 0.5 / r)
            i = 0 if t < VEIL_AT[1] else 1
            f = (t - VEIL_AT[i]) / (VEIL_AT[i + 1] - VEIL_AT[i])
            row.append(stops[i] + (stops[i + 1] - stops[i]) * f)
        out.append(row)
    return out


def field(grad, mode, art, tmp, cache):
    """ThemeArt.field: the gradient, the art's blurred picture stretched over it at FIELD_ALPHA, the veil of `bottom`."""
    if grad not in cache:
        cache[grad] = gradient(grad)
    if ("veil", mode) not in cache:
        cache[("veil", mode)] = veil(mode)
    g, v, bottom = cache[grad], cache[("veil", mode)], grad[1]
    tiny = None
    if art is not None:
        sw, sh = max(8, W // FIELD_DIV), max(5, H // FIELD_DIV)
        aw, ah = bmp_pixels(art, tmp)[:2]
        s = max(sw / aw, sh / ah)
        tw, th = max(sw, math.ceil(aw * s)), max(sh, math.ceil(ah * s))
        w, h, px = bmp_pixels(art, tmp, (tw, th))
        x0, y0 = (w - sw) // 2, (h - sh) // 2  # cover, centred (the decoder's crop)
        px = b"".join(px[((y0 + y) * w + x0) * 3:((y0 + y) * w + x0 + sw) * 3] for y in range(sh))
        tiny = (box_blur(px, sw, sh, FIELD_BLUR, FIELD_PASSES), sw, sh, stretch_x(sw))
    out = bytearray(W * H * 3)
    fa = FIELD_ALPHA
    for y in range(H):
        dither = [(BAYER[y & 7][x & 7] + 0.5) / 64 for x in range(8)]
        vy = v[y]
        art_row = stretch_row(*tiny, y) if tiny else None
        i = y * W * 3
        for c in range(3):
            base = g[i + c:i + W * 3:3]
            if art_row:
                a = art_row[c]
                base = [(int(a[x] + 0.5) * fa + base[x] * (255 - fa) + 127) // 255 for x in range(W)]
            b = bottom[c]
            out[i + c:i + W * 3:3] = bytes(min(255, max(0, int(base[x] + (b - base[x]) * vy[x] + dither[x & 7])))
                                           for x in range(W))
    return bytes(out)


def bake(spec, out, tmp, cache):
    if spec[0] == "field":
        _, grad, mode, art = spec
        px = field(grad, mode, art, tmp, cache)
    else:
        _, grad, art = spec
        if grad not in cache:
            cache[grad] = gradient(grad)
        g = cache[grad]
        px = g if art is None else bytes(BLEND[(a << 8) | b] for a, b in zip(g, decode(art, tmp)))
    bmp = os.path.join(tmp, "page.bmp")
    with open(bmp, "wb") as f:
        size = 54 + len(px)
        f.write(b"BM" + struct.pack("<IHHI", size, 0, 0, 54))
        f.write(struct.pack("<IiiHHIIiiII", 40, W, -H, 1, 24, 0, len(px), 2835, 2835, 0, 0))  # top-down rows
        row = bytearray(W * 3)
        for y in range(H):
            line = px[y * W * 3:(y + 1) * W * 3]
            row[0::3], row[1::3], row[2::3] = line[2::3], line[1::3], line[0::3]  # RGB → BGR
            f.write(row)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    subprocess.run(["sips", "-s", "format", "jpeg", "-s", "formatOptions", str(QUALITY), bmp, "--out", out],
                   check=True, capture_output=True)


# ---- the consoles' and the weather pictures: a plain copy ----------------------------------------------------------------

def copied_check(android, name):
    """Problems of res/<name> against Android's assets/<name> (missing, different, or not Android's)."""
    local = os.path.join(ROOT, "src/Navi/res", name)
    copied, problems = android_files(android, f"{ANDROID_ASSETS}/{name}"), []
    for rel, src in copied.items():
        dst = os.path.join(local, rel)
        if not os.path.isfile(dst):
            problems.append(f"missing {name}/{rel}")
        elif read(dst) != read(src):
            problems.append(f"{name}/{rel} differs from Android's")
    if os.path.isdir(local):
        for f in sorted(os.listdir(local)):
            if f not in copied and not f.startswith("."):
                problems.append(f"{name}/{f} is not Android's")
    return copied, problems


def copied_sync(android, name):
    """Copies what differs, removes what Android does not ship; (files, copied, removed)."""
    local = os.path.join(ROOT, "src/Navi/res", name)
    copied, changed, removed = android_files(android, f"{ANDROID_ASSETS}/{name}"), 0, 0
    os.makedirs(local, exist_ok=True)
    for rel, src in copied.items():
        dst = os.path.join(local, rel)
        if not os.path.isfile(dst) or read(dst) != read(src):
            shutil.copyfile(src, dst)
            changed += 1
    for f in os.listdir(local):
        if f not in copied and not f.startswith("."):
            os.remove(os.path.join(local, f))
            removed += 1
    return len(copied), changed, removed


# ---- the three modes --------------------------------------------------------------------------------------------------

def check(android, record):
    problems = []
    copied, baked = android_files(android), pages(android)
    for rel, src in copied.items():
        dst = os.path.join(DESIGN, rel)
        if not os.path.isfile(dst):
            problems.append(f"missing {rel}")
        elif read(dst) != read(src):
            problems.append(f"{rel} differs from Android's")
    for rel, spec in baked.items():
        dst, rec = os.path.join(DESIGN, rel), record.get(rel)
        if not os.path.isfile(dst):
            problems.append(f"missing {rel}")
        elif not rec or rec.get("inputs") != inputs(spec):
            problems.append(f"{rel} is not baked from today's inputs")
        elif rec.get("file") != sha(read(dst)):
            problems.append(f"{rel} was changed after it was baked")
    for d, _, files in os.walk(DESIGN):
        for f in files:
            rel = os.path.relpath(os.path.join(d, f), DESIGN)
            if rel not in copied and rel not in baked and not f.startswith("."):
                problems.append(f"{rel} is neither Android's nor baked")
    counts = []
    for name, what in COPIED:
        files, more = copied_check(android, name)
        problems += more
        counts.append(f"{len(files)} {what}")
    for p in problems:
        print("design: " + p, file=sys.stderr)
    if problems:
        print("design: run python3 -I tools/design_sync.py", file=sys.stderr)
    print(f"design: {len(copied)} files from Android, {len(baked)} pages baked, {', '.join(counts)}"
          + (" — out of sync" if problems else ""))
    return 1 if problems else 0


def sync(android, record, force):
    copied, baked = android_files(android), pages(android)
    changed = 0
    for rel, src in copied.items():
        dst = os.path.join(DESIGN, rel)
        if not os.path.isfile(dst) or read(dst) != read(src):
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            shutil.copyfile(src, dst)
            changed += 1
    made, cache = 0, {}
    with tempfile.TemporaryDirectory() as tmp:
        for rel, spec in baked.items():
            dst, key, rec = os.path.join(DESIGN, rel), inputs(spec), record.get(rel, {})
            if not force and os.path.isfile(dst) and rec.get("inputs") == key and rec.get("file") == sha(read(dst)):
                continue
            bake(spec, dst, tmp, cache)
            record[rel] = {"inputs": key, "file": sha(read(dst))}
            made += 1
    removed = 0
    for d, _, files in os.walk(DESIGN, topdown=False):
        for f in files:
            rel = os.path.relpath(os.path.join(d, f), DESIGN)
            if rel not in copied and rel not in baked:
                os.remove(os.path.join(d, f))
                removed += 1
        if d != DESIGN and not os.listdir(d):
            os.rmdir(d)
    for rel in [r for r in record if r not in baked]:
        del record[rel]
    with open(RECORD, "w", encoding="utf-8") as f:
        json.dump(dict(sorted(record.items())), f, indent=1)
        f.write("\n")
    print(f"design: {len(copied)} files from Android ({changed} copied), {len(baked)} pages ({made} baked), "
          f"{removed} removed → {os.path.relpath(DESIGN, ROOT)}")
    for name, what in COPIED:
        n, changed, removed = copied_sync(android, name)
        print(f"{name}: {n} {what} from Android ({changed} copied), {removed} removed → src/Navi/res/{name}")
    return 0


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("android", nargs="?", default=None, help="NaviAndroidTV checkout")
    ap.add_argument("--check", action="store_true", help="compare instead of writing; exit 1 on any difference")
    ap.add_argument("--force", action="store_true", help="bake every page again, also when its inputs are the same")
    args = ap.parse_args()
    android = os.path.abspath(args.android or android_default())
    if not os.path.isdir(os.path.join(android, ANDROID_DESIGN)):
        raise SystemExit(f"no Android checkout at {android} (pass its path)")
    record = json.loads(read(RECORD)) if os.path.isfile(RECORD) else {}
    sys.exit(check(android, record) if args.check else sync(android, record, args.force))


if __name__ == "__main__":
    main()
