#!/usr/bin/env python3
"""Bakes Navi's images for the Tizen app, one spec per area (tools/assets/specs/<area>.py):

    fairy   the fairy's sprites, her speech bubble and the app icon (a 1:1 port of the Android app's FairySprites)
    icons   every Android vector drawable ic_<name>.xml as icon_<name>.png
    glass   the blurred 1/8 copy of the dark gradient the subpages' glass samples (Python, macOS sips decodes the JPEG)
    design  the pages' rims, seams, fills, bars and icons (from the Android design's tokens and components)

A spec has KIND ("canvas" or "python") and items(android). A canvas
spec lists (name, w, h[, data[, path]]) and draws them in JS (with the helpers of HARNESS below: L, DATA, D, g, rgba,
at, rr; DATA[name] is the item's data); headless Chrome renders one transparent atlas per area, cut up by png.py (no
ffmpeg). A Python spec lists (name, draw[, data[, path]]) with draw() → png.Image; its data (such as an input file's
hash) is part of the input. The path defaults to src/Navi/res/images/<name>.png.

An image is drawn only when its inputs changed: tools/assets/rendered/<area>.json keeps each image's input hash (the
drawing code, size and data such as an Android drawable), because Chrome's pixels move by a level or two with its
version and an item's place in the atlas. A missing image is always drawn; a drawn one with the file's pixels leaves
the file alone.

    python3 -I tools/assets/gen.py [--only area,…] [path/to/NaviAndroidTV]
    python3 -I tools/assets/gen.py --adopt [--only area,…]   record the existing images as drawn from today's inputs
                                                             (images made before the record, or checked by hand)

The Android checkout (for the icons) defaults to NaviAndroidTV next to the main checkout (also from a worktree).
"""
import argparse, hashlib, importlib, json, os, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)  # python3 -I leaves the script's folder out
import png  # noqa: E402
from specs import D  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(HERE))
IMAGES = "src/Navi/res/images"
AREAS = ["fairy", "icons", "glass", "design"]
CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
WIDTH = 1900

# The atlas page's helpers. at() skips an item that is not drawn this time; the white pixel at (0, 0), outside every
# item, tells that the whole script ran.
HARNESS = r"""
const L = LAYOUT, DATA = ITEMDATA, D = %(D)d;
const c = document.getElementById('c'), g = c.getContext('2d');
const rgba = (a, rgb) => `rgba(${(rgb>>16)&255},${(rgb>>8)&255},${rgb&255},${a})`;
function at(name, fn) { if (!L[name]) return; const [x, y, w, h] = L[name]; g.save(); g.translate(x, y); g.beginPath(); g.rect(0, 0, w, h); g.clip(); fn(w, h); g.restore(); }
function rr(x, y, w, h, r) { const p = new Path2D(); p.moveTo(x + r, y); p.arcTo(x + w, y, x + w, y + h, r); p.arcTo(x + w, y + h, x, y + h, r);
  p.arcTo(x, y + h, x, y, r); p.arcTo(x, y, x + w, y, r); p.closePath(); return p; }
""" % {"D": D}
DONE = "\ng.fillStyle = '#fff'; g.fillRect(0, 0, 1, 1);\n"


def android_default():
    """NaviAndroidTV next to the main checkout of this repo (a worktree's git common dir names the main one)."""
    try:
        common = subprocess.run(["git", "-C", ROOT, "rev-parse", "--path-format=absolute", "--git-common-dir"],
                                capture_output=True, text=True, check=True).stdout.strip()
        main = os.path.dirname(common)
    except (OSError, subprocess.CalledProcessError):
        main = ROOT
    return os.path.join(os.path.dirname(main), "NaviAndroidTV")


def digest(*parts):
    return hashlib.sha256(json.dumps(parts, sort_keys=True).encode()).hexdigest()[:16]


def layout(sizes):
    """Rows left to right with generous gaps, so blurs never bleed into neighbours: name → (x, y, w, h)."""
    pos, x, y, row = {}, 10, 10, 0
    for name, (w, h) in sizes.items():
        if x + w > WIDTH - 20:
            x, y, row = 10, y + row + 20, 0
        pos[name] = (x, y, w, h)
        x += w + 20
        row = max(row, h)
    return pos, y + row + 10


def render(js, pos, height, data):
    """One atlas: [js] after the harness, items at [pos], by headless Chrome → png.Image."""
    with tempfile.TemporaryDirectory() as tmp:
        page, atlas = os.path.join(tmp, "atlas.html"), os.path.join(tmp, "atlas.png")
        script = (HARNESS + js + DONE).replace("LAYOUT", json.dumps(pos)).replace("ITEMDATA", json.dumps(data))
        html = (f"<!doctype html><html><body style='margin:0;background:transparent'>"
                f"<canvas id='c' width='{WIDTH}' height='{height}'></canvas><script>{script}</script></body></html>")
        with open(page, "w") as f:
            f.write(html)
        subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1",
                        "--default-background-color=00000000", f"--window-size={WIDTH},{height}", f"--screenshot={atlas}",
                        f"--user-data-dir={os.path.join(tmp, 'profile')}", "file://" + page], check=True, capture_output=True)
        img = png.read(atlas)
    if img.rgba[:4] != b"\xff\xff\xff\xff":
        kept = tempfile.NamedTemporaryFile("w", suffix=".html", delete=False)
        kept.write(html)
        raise SystemExit(f"the atlas script stopped early: open {kept.name} in Chrome to see the error")
    return img


def plan(spec, android):
    """name → (path, input hash, draw), draw being (w, h, data) for a canvas spec and a function for a Python one."""
    if spec.KIND == "canvas":
        out = {}
        for it in spec.items(android):
            name, w, h = it[:3]
            data = it[3] if len(it) > 3 else None
            path = it[4] if len(it) > 4 else f"{IMAGES}/{name}.png"
            out[name] = (path, digest(HARNESS, spec.JS, name, w, h, data), (w, h, data))
        return out
    source = open(spec.__file__, encoding="utf-8").read() + open(png.__file__, encoding="utf-8").read()
    out = {}
    for it in spec.items(android):
        name, draw = it[:2]
        data = it[2] if len(it) > 2 else None
        path = it[3] if len(it) > 3 else f"{IMAGES}/{name}.png"
        out[name] = (path, digest(source, name, *([data] if data is not None else [])), draw)
    return out


def run_area(area, spec, android, adopt):
    record_path = os.path.join(HERE, "rendered", area + ".json")
    record = json.load(open(record_path)) if os.path.exists(record_path) else {}
    items = plan(spec, android)
    missing = {n for n, (path, _, _) in items.items() if not os.path.exists(os.path.join(ROOT, path))}
    todo = {n: v for n, v in items.items() if n in missing or (not adopt and record.get(v[0]) != v[1])}
    written = 0
    if todo and spec.KIND == "canvas":
        pos, height = layout({n: v[2][:2] for n, v in todo.items()})
        atlas = render(spec.JS, pos, height, {n: v[2][2] for n, v in todo.items()})
        for name, (x, y, w, h) in pos.items():
            path = os.path.join(ROOT, todo[name][0])
            os.makedirs(os.path.dirname(path), exist_ok=True)
            written += png.save(path, atlas.crop(x, y, w, h))
    else:
        for name, (path, _, draw) in todo.items():
            os.makedirs(os.path.dirname(os.path.join(ROOT, path)), exist_ok=True)
            written += png.save(os.path.join(ROOT, path), draw())
    new_record = {path: h for path, h, _ in items.values()}
    if new_record != record:
        os.makedirs(os.path.dirname(record_path), exist_ok=True)
        with open(record_path, "w") as f:
            f.write(json.dumps(new_record, indent=1, sort_keys=True) + "\n")
    print(f"{area}: {len(items)} images, {len(todo)} drawn, {written} written")


def main():
    ap = argparse.ArgumentParser(description="Bakes Navi's images for the Tizen app (see the docstring).")
    ap.add_argument("android", nargs="?", default=None, help="NaviAndroidTV checkout (for the icons)")
    ap.add_argument("--only", default=",".join(AREAS), help="areas, comma-separated: " + ", ".join(AREAS))
    ap.add_argument("--adopt", action="store_true", help="record existing images as current without drawing them")
    args = ap.parse_args()
    only = [a for a in args.only.split(",") if a]
    for a in only:
        if a not in AREAS:
            raise SystemExit(f"unknown area {a} (areas: {', '.join(AREAS)})")
    android = os.path.abspath(args.android or android_default())
    specs = {a: importlib.import_module("specs." + a) for a in AREAS}
    for a in only:
        run_area(a, specs[a], android, args.adopt)


if __name__ == "__main__":
    main()
