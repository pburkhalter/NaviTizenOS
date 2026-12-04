#!/usr/bin/env python3
"""A "screenshot" of Navi on the TV: fetches the live scene graph (GET http://<tv>:8765/scene) and redraws it with the
same images in headless Chrome (1920×1080 PNG). The TV itself cannot capture its screen (no capture API in the
firmware's DALi, no framebuffer access over the secure sdb protocol). Not pixel-exact: the TV's font is replaced by
Roboto and DALi's blending by the browser's; positions, sizes, images, text, opacity and the fairy's pose are real.
Texts sit where DALi puts them: the first baseline at the label's top + the font's ascender as FreeType rounds it (line
height = ascender + descent, see tools/preview/Nui/Engine/Font.cs). Gradient backgrounds are drawn in the view's
bounding box like DALi's gradient visual; a view's colour tints its (white) picture, a grey one darkens any picture;
ScaleToFill pictures are cropped.
Views placed by their top-left corner ("tl", PositionUsesPivotPoint false) and an image's pixel area are honoured; the
glass shader's surfaces (src/Navi/Ui/Glass.cs: glass sampled from the blurred copy, flat fills; stroke, sheen and idle
rim) are drawn as CSS layers; a picture DALi blends additively ("blend":"add", the fairy on a
dark sky) with mix-blend-mode plus-lighter.

    python3 -I tools/shot.py [tv-ip[:port]] [out.png]      (default the Mac preview on 127.0.0.1; port 8765 unless given:
                                                           the preview's NAVI_PREVIEW_PORT)
"""
import base64, importlib.util, json, os, subprocess, sys, tempfile, urllib.error, urllib.parse, urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RES = os.path.join(ROOT, "src/Navi/res")
CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
# The developer server's token (tools/devtoken.py; the tools run as `python3 -I`, so it is loaded by its path).
_spec = importlib.util.spec_from_file_location("devtoken", os.path.join(ROOT, "tools", "devtoken.py"))
devtoken = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(devtoken)
tv = sys.argv[1] if len(sys.argv) > 1 else "127.0.0.1"  # the Mac preview
out = sys.argv[2] if len(sys.argv) > 2 else "shot.png"
if ":" not in tv:
    tv += ":8765"
AUTH = devtoken.headers(tv)


def get(url, timeout=10):
    return urllib.request.urlopen(urllib.request.Request(url, headers=AUTH), timeout=timeout)


try:
    scene = json.load(get(f"http://{tv}/scene"))
except urllib.error.HTTPError as e:
    sys.exit(f"scene: HTTP {e.code}" + (" (no or another developer token: scripts/deploy.sh, docs/setup.md)" if e.code == 401 else ""))
if "error" in scene:
    sys.exit("scene: " + scene["error"])


def font_metrics(path):
    """Roboto's hhea ascender/descender, units per em and head flag 8 (FreeType's TrueType driver rounds then)."""
    import struct
    d = open(path, "rb").read()
    tables = {d[12 + 16 * i:16 + 16 * i].decode(): struct.unpack(">I", d[20 + 16 * i:24 + 16 * i])[0]
              for i in range(struct.unpack(">H", d[4:6])[0])}
    head, hhea = tables["head"], tables["hhea"]
    flags, upm = struct.unpack(">HH", d[head + 16:head + 20])
    asc, desc = struct.unpack(">hh", d[hhea + 4:hhea + 8])
    return asc, desc, upm, bool(flags & 8)


ASC, DESC, UPM, ROUNDED = font_metrics(os.path.join(ROOT, ".tools/Roboto.ttf"))


def line_height(px):
    """DALi's line: FreeType's ascender + descent at px per em (rounded for Roboto, else ceil / floor)."""
    import math
    a, dsc = ASC * px / UPM, -DESC * px / UPM
    if ROUNDED:
        return math.floor(a + 0.5) + math.floor(dsc + 0.5)
    return math.ceil(a) + math.ceil(dsc)


fetched = {}


def local(url):
    if not url:
        return ""
    if url.startswith("http"):
        return url
    i = url.find("/res/")
    if i >= 0 and "ch.pburkhalter.navi" in url:
        return "file://" + os.path.join(RES, url[i + 5:])
    # Files only the TV has (other apps' icons, Navi's cache: pictures, baked glows) come from the app's /file route,
    # inlined as data: URLs, so a 9-patch drawn through a canvas can still read its guide pixels (no tainted canvas).
    if url not in fetched:
        try:
            data = get(f"http://{tv}/file?p=" + urllib.parse.quote(url, safe="")).read()
            kind = "png" if data[:4] == b"\x89PNG" else "jpeg"
            fetched[url] = f"data:image/{kind};base64," + base64.b64encode(data).decode()
        except OSError:
            fetched[url] = ""
    return fetched[url]


def rgba(c):
    return f"rgba({int(c[0]*255)},{int(c[1]*255)},{int(c[2]*255)},{c[3]:.3f})"


parts = []
grads = [0]


def gradient(g):
    """DALi's gradient visual in bounding-box units (-0.5…0.5), stretched with the view like an SVG gradient."""
    grads[0] += 1
    gid = f"g{grads[0]}"
    (sx, sy), (ex, ey) = g["s"], g["e"]
    stops = "".join(f"<stop offset='{o}' stop-color='rgb({int(r*255)},{int(gg*255)},{int(b*255)})' stop-opacity='{a}'/>"
                    for o, r, gg, b, a in g["stops"])
    return (f"<svg width='100%' height='100%' viewBox='0 0 1 1' preserveAspectRatio='none' style='position:absolute;left:0;top:0'>"
            f"<defs><linearGradient id='{gid}' gradientUnits='userSpaceOnUse' x1='{sx+.5}' y1='{sy+.5}' x2='{ex+.5}' y2='{ey+.5}'>{stops}"
            f"</linearGradient></defs><rect width='1' height='1' fill='url(#{gid})'/></svg>")


def rgba4(v):
    return f"rgba({int(v[0]*255)},{int(v[1]*255)},{int(v[2]*255)},{v[3]:.3f})"


def surface(n, u):
    """The glass shader (Ui/Glass.cs) as CSS: the base (glass or flat) and its layers, clipped to the radius."""
    s = n["surf"]
    shape = s.get("uShape", [0, 0, 0, 0])
    w, h = n["w"], n["h"]
    r, mode = min(shape[0], w / 2, h / 2), round(shape[1])
    veil = s.get("uVeil", [0, 0, 0, 0])
    layers = []
    if mode == 0:  # glass: the blurred copy stretched over the screen, the surface's part of it (uArea), then the veil
        a = s.get("uArea", [0, 0, 1, 1])
        bw, bh = w / max(a[2], 1e-6), h / max(a[3], 1e-6)
        layers.append(f"<div style='position:absolute;inset:0;background:url({u}) no-repeat;background-size:{bw}px {bh}px;"
                      f"background-position:{-a[0] * bw}px {-a[1] * bh}px'></div>")
        layers.append(f"<div style='position:absolute;inset:0;background:{rgba4(veil)}'></div>")
    else:
        layers.append(f"<div style='position:absolute;inset:0;background:{rgba4(veil)}'></div>")
    st = s.get("uStroke", [0, 0, 0, 0])
    if st[0] > 0:
        layers.append(f"<div style='position:absolute;inset:0;border-radius:{r}px;box-shadow:inset 0 0 0 {st[0]}px "
                      f"{rgba4(s.get('uStrokeC', [1, 1, 1, 1]))}'></div>")
    if shape[2] > 0.5:  # sheen
        layers.append("<div style='position:absolute;inset:0;background:linear-gradient(180deg,rgba(255,255,255,.0784) 0%,"
                      "rgba(255,255,255,.0196) 45%,rgba(255,255,255,0) 80%)'></div>")
    if shape[3] > 0.5:  # idle rim: 2 px inside the edge, a vertical gradient of white
        layers.append(f"<div style='position:absolute;inset:0;border-radius:{r}px;padding:2px;"
                      "background:linear-gradient(180deg,rgba(255,255,255,.18),rgba(255,255,255,.0588) 50%,rgba(255,255,255,.0314));"
                      "-webkit-mask:linear-gradient(#000 0 0) content-box,linear-gradient(#000 0 0);-webkit-mask-composite:xor'></div>")
    return f"border-radius:{r}px;overflow:hidden;", "".join(layers)


def grey(t):
    """A tint with equal red, green and blue (a darkening, not a colour)."""
    return abs(t[0] - t[1]) < 0.002 and abs(t[1] - t[2]) < 0.002


def node(n):
    if n is None:
        return
    w, h = n["w"], n["h"]
    # DALi: a view placed by its pivot point, or (PositionUsesPivotPoint false) by its top-left corner.
    left, top = (n["x"], n["y"]) if n.get("tl") else (n["x"] - n["px"] * w, n["y"] - n["py"] * h)
    tf = []
    if n.get("rot"):
        tf.append(f"rotate({n['rot']}deg)")
    if n["sx"] != 1 or n["sy"] != 1:
        tf.append(f"scale({n['sx']},{n['sy']})")
    style = (f"position:absolute;left:{left}px;top:{top}px;width:{w}px;height:{h}px;opacity:{n['a']};"
             f"transform-origin:{n['px']*100}% {n['py']*100}%;" + (f"transform:{' '.join(tf)};" if tf else ""))
    if n.get("clip"):
        style += "overflow:hidden;"
    if n.get("blend") == "add":
        style += "mix-blend-mode:plus-lighter;"
    if n.get("bg"):
        style += f"background:{rgba(n['bg'])};"
    inner = gradient(n["grad"]) if n.get("grad") else ""
    tint = rgba(n["tint"] + [1]) if n.get("tint") else ""
    if n.get("surf"):
        clip, inner = surface(n, local(n.get("url", "")))
        style += clip
    elif n["t"] == "img" and n.get("url"):
        u = local(n["url"])
        if n["url"].endswith(".9.png"):
            # A block: inline, a 9-patch lower than the default line box sat on its baseline (a 6 px bar 9 px too low).
            inner = f"<canvas class='np' data-src='{u}' data-tint='{tint}' width='{int(w)}' height='{int(h)}' style='display:block'></canvas>"
        elif tint and grey(n["tint"]):
            # DALi multiplies the picture by the view's colour: a grey one darkens any picture alike, exactly what
            # brightness() does.
            inner = (f"<img src='{u}' style='width:100%;height:100%;display:block;filter:brightness({n['tint'][0]});"
                     + ("object-fit:cover;" if n.get("fit") == "cover" else "") + "'>")
        elif tint:
            # A coloured tint: the app tints white pictures only, so the picture's alpha takes the colour.
            inner = (f"<div style='width:100%;height:100%;background:{tint};-webkit-mask-image:url({u});"
                     f"-webkit-mask-size:100% 100%'></div>")
        else:
            mask = local(n["mask"]) if n.get("mask") else ""
            ms = f"-webkit-mask-image:url({mask});-webkit-mask-size:100% 100%;" if mask else ""
            fit = "object-fit:cover;" if n.get("fit") == "cover" else ""
            if n.get("pa"):
                # The pixel area: the picture scaled so that this part of it fills the view.
                x, y, pw, ph = n["pa"]
                bw, bh = w / max(pw, 1e-6), h / max(ph, 1e-6)
                # DALi masks the decoded picture, then shows the area: the mask lies on the whole picture (RoundImage's
                # window into a wider picture, Shapes.Window).
                if mask:
                    ms = (f"-webkit-mask-image:url({mask});-webkit-mask-size:{bw}px {bh}px;-webkit-mask-repeat:no-repeat;"
                          f"-webkit-mask-position:{-x * bw}px {-y * bh}px;")
                inner = (f"<div style='width:100%;height:100%;background:url({u}) no-repeat;background-size:{bw}px {bh}px;"
                         f"background-position:{-x * bw}px {-y * bh}px;{ms}'></div>")
            else:
                inner = f"<img src='{u}' style='width:100%;height:100%;display:block;{fit}{ms}'>"
    elif n["t"] == "text":
        if n.get("tint"):  # the view's colour multiplies its text too
            n["color"] = [c * t for c, t in zip(n["color"], n["tint"] + [1])]
        align = {"Begin": "left", "Center": "center", "End": "right"}.get(n.get("align"), "left")
        txt = (n.get("text") or "").replace("&", "&amp;").replace("<", "&lt;")
        style += (f"font-size:{n['size']}px;line-height:{line_height(n['size']) + n.get('ls', 0)}px;color:{rgba(n['color'])};text-align:{align};"
                  f"font-weight:{n.get('weight', 700 if n.get('bold') else 400)};overflow:hidden;tab-size:6;"
                  + ("white-space:pre-wrap;" if n.get("multi") else "white-space:pre;text-overflow:ellipsis;"))
        if n.get("multi") and n.get("ls"):
            # DALi adds a label's line spacing below each line; CSS splits a line box's extra height above and below.
            style += f"translate:0 {-n['ls'] / 2}px;"
        if w < 2:
            style += "width:auto;"
        if n.get("valign") == "Center" and not n.get("multi"):
            style += f"line-height:{h}px;"
        inner = txt
    parts.append(f"<div style=\"{style}\">{inner}")
    for k in n.get("kids", []):
        node(k)
    parts.append("</div>")


for k in scene["kids"]:
    node(k)

# 9-patch: read the 1 px guides, draw nine slices without them.
JS = """
for (const c of document.querySelectorAll('canvas.np')) {
  const im = new Image(); im.onload = () => {
    const t = document.createElement('canvas'); t.width = im.width; t.height = im.height; const g = t.getContext('2d'); g.drawImage(im, 0, 0);
    const row = g.getImageData(0, 0, im.width, 1).data, col = g.getImageData(0, 0, 1, im.height).data;
    let x0 = -1, x1 = -1, y0 = -1, y1 = -1;
    for (let i = 1; i < im.width - 1; i++) if (row[i*4+3] > 128) { if (x0 < 0) x0 = i; x1 = i + 1; }
    for (let i = 1; i < im.height - 1; i++) if (col[i*4+3] > 128) { if (y0 < 0) y0 = i; y1 = i + 1; }
    const W = c.width, H = c.height, sw = im.width - 2, sh = im.height - 2, L = x0 - 1, R = sw - (x1 - 1), T = y0 - 1, B = sh - (y1 - 1);
    const d = c.getContext('2d'), xs = [0, L, sw - R, sw], ys = [0, T, sh - B, sh], dx = [0, L, W - R, W], dy = [0, T, H - B, H];
    for (let a = 0; a < 3; a++) for (let b = 0; b < 3; b++)
      d.drawImage(im, 1 + xs[a], 1 + ys[b], xs[a+1] - xs[a], ys[b+1] - ys[b], dx[a], dy[b], dx[a+1] - dx[a], dy[b+1] - dy[b]);
    if (c.dataset.tint) { d.globalCompositeOperation = 'source-atop'; d.fillStyle = c.dataset.tint; d.fillRect(0, 0, W, H); }
    window.__np = (window.__np || 0) + 1; };
  im.src = c.dataset.src; }
"""
font = os.path.join(ROOT, ".tools/Roboto.ttf")
html = (f"<!doctype html><html><head><meta charset='utf-8'><style>@font-face{{font-family:R;src:url('file://{font}')}}"
        "html,body{margin:0;width:1920px;height:1080px;overflow:hidden;background:#000;font-family:R,sans-serif}</style></head>"
        f"<body>{''.join(parts)}<script>{JS}</script></body></html>")
with tempfile.TemporaryDirectory() as tmp:
    page = os.path.join(tmp, "scene.html")
    open(page, "w").write(html)
    # All compositor stages before the shot: without it a picture still decoding (top down) left a black band at the
    # bottom of some shots.
    subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--allow-file-access-from-files",
                    "--run-all-compositor-stages-before-draw",
                    "--force-device-scale-factor=1", "--window-size=1920,1080", "--virtual-time-budget=6000",
                    f"--screenshot={os.path.abspath(out)}", "file://" + page], check=True, capture_output=True)
print(out)
