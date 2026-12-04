"""The subpages' glass: a blurred 1/8 copy of the design's dark gradient (src/Navi/res/designs/clear/pages/dark.jpg,
tools/design_sync.py's bake, 1280 × 720 → src/Navi/res/glass/dark.png, 160 × 90; Glass.Copy), made like
the Android app makes it at runtime (Backgrounds.kt: the JPEG decoded at 1/8 — libjpeg's DCT scaling, here the mean of
each 8×8 block — then a 3-pass box blur of radius 4 with integer division). macOS's sips decodes the JPEG (no JPEG
decoder in Python's standard library). Written as RGB: DALi loads it without alpha, so the glass shader
(src/Navi/Ui/Glass.cs) blends it as straight colour."""
import hashlib, os, struct, subprocess, tempfile

import png

KIND = "python"
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
# The design's dark gradient, under the subpages (wizard, phone page …), and where its copy goes.
SOURCE, COPY = "src/Navi/res/designs/clear/pages/dark.jpg", "src/Navi/res/glass/dark.png"
SCALE, RADIUS, PASSES = 8, 4, 3


def decode(path):
    """The JPEG's pixels through sips: (w, h, rows of RGB bytes, top to bottom)."""
    with tempfile.TemporaryDirectory() as tmp:
        bmp = os.path.join(tmp, "x.bmp")
        subprocess.run(["sips", "-s", "format", "bmp", path, "--out", bmp], check=True, capture_output=True)
        d = open(bmp, "rb").read()
    off = struct.unpack("<I", d[10:14])[0]
    w, h, _, bpp = struct.unpack("<iiHH", d[18:30])
    if bpp != 24:
        raise SystemExit(f"{path}: sips wrote a {bpp}-bit BMP, 24 expected")
    stride = (w * 3 + 3) & ~3
    rows = [d[off + y * stride:off + y * stride + w * 3] for y in range(abs(h))]
    if h > 0:
        rows.reverse()  # bottom-up
    return w, abs(h), [_rgb(r) for r in rows]


def _rgb(bgr):
    """BMP's BGR as RGB."""
    out = bytearray(len(bgr))
    out[0::3], out[1::3], out[2::3] = bgr[2::3], bgr[1::3], bgr[0::3]
    return out


def shrink(w, h, rows):
    """The mean of each 8×8 block (libjpeg's 1/8 DCT scaling keeps the block's DC: its mean)."""
    sw, sh = w // SCALE, h // SCALE
    out = []
    for by in range(sh):
        acc = [0] * (sw * 3 * SCALE)
        for y in range(by * SCALE, by * SCALE + SCALE):
            r = rows[y]
            for i in range(sw * SCALE * 3):
                acc[i] += r[i]
        line = []
        for bx in range(sw):
            for c in range(3):
                line.append(sum(acc[(bx * SCALE + k) * 3 + c] for k in range(SCALE)) // (SCALE * SCALE))
        out.append(line)
    return sw, sh, out


def blur_line(src, dst, w, h, r, horizontal):
    """Android's blurLine: a box of 2r + 1 with the edge pixel repeated, integer division."""
    outer, inner, div = (h, w, 2 * r + 1) if horizontal else (w, h, 2 * r + 1)
    for o in range(outer):
        def px(i, o=o):
            c = min(max(i, 0), inner - 1)
            return src[o][c] if horizontal else src[c][o]
        s = [0, 0, 0]
        for i in range(-r, r + 1):
            p = px(i)
            s[0] += p[0]; s[1] += p[1]; s[2] += p[2]
        for i in range(inner):
            v = (s[0] // div, s[1] // div, s[2] // div)
            if horizontal:
                dst[o][i] = v
            else:
                dst[i][o] = v
            pa, pr = px(i + r + 1), px(i - r)
            s[0] += pa[0] - pr[0]; s[1] += pa[1] - pr[1]; s[2] += pa[2] - pr[2]


def blurred(path):
    w, h, rows = decode(path)
    sw, sh, small = shrink(w, h, rows)
    src = [[tuple(line[x * 3:x * 3 + 3]) for x in range(sw)] for line in small]
    tmp = [[None] * sw for _ in range(sh)]
    for _ in range(PASSES):
        blur_line(src, tmp, sw, sh, RADIUS, True)
        blur_line(tmp, src, sw, sh, RADIUS, False)
    rgba = bytearray()
    for line in src:
        for p in line:
            rgba += bytes((p[0], p[1], p[2], 255))
    return png.Image(sw, sh, rgba, opaque=True)


def items(android):
    src = os.path.join(ROOT, SOURCE)
    data = hashlib.sha256(open(src, "rb").read()).hexdigest()[:16]
    return [("glass/dark", lambda: blurred(src), data, COPY)]
