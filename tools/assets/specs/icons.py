"""Every vector drawable app/src/main/res/drawable/ic_<name>.xml of the Android app (Material Symbols, Apache-2.0, and
Navi's own glyphs) as a white 96 × 96 icon_<name>.png: the glyph fills 86 % of the square, centred, each path in white
with its colour's alpha (Android tints them the same way). ic_launcher.xml is Android's launcher icon (Tizen's is the
fairy's navi.png).

Today's UI still uses four names drawn before this spec, kept as they are and drawn by nobody: icon_play (Android's
ic_play_large drawn filled, gone with the old design), icon_music (ic_music_note), icon_games (ic_sports_esports) and
icon_language (Android dropped ic_language.xml in c0a133e). They go once their pages use the Android names."""
import glob, os
import xml.etree.ElementTree as ET

KIND = "canvas"
SIZE = 96
SKIP = {"ic_launcher"}
A = "{http://schemas.android.com/apk/res/android}"
# The attributes this drawing understands; anything else stops the run instead of drawing a wrong icon.
VECTOR_ATTRS = {"width", "height", "viewportWidth", "viewportHeight"}
GROUP_ATTRS = {"name", "translateX", "translateY"}
PATH_ATTRS = {"name", "pathData", "fillColor", "strokeColor", "strokeWidth", "strokeLineCap", "strokeLineJoin"}


def alpha(colour):
    """"#AARRGGBB" or "#RRGGBB" → alpha 0…1 (no attribute: no paint)."""
    if not colour:
        return 0
    if not colour.startswith("#") or len(colour) not in (7, 9):
        raise ValueError("colour " + colour)
    return round(int(colour[1:3], 16) / 255, 4) if len(colour) == 9 else 1


def drawable(path):
    root = ET.parse(path).getroot()

    def attrs(el, allowed):
        out = {}
        for k, v in el.attrib.items():
            if not k.startswith(A) or k[len(A):] not in allowed:
                raise ValueError(f"{path}: <{el.tag}> {k} is not supported")
            out[k[len(A):]] = v
        return out

    v = attrs(root, VECTOR_ATTRS)
    paths = []

    def walk(el, tx, ty):
        for child in el:
            if child.tag == "group":
                a = attrs(child, GROUP_ATTRS)
                walk(child, tx + float(a.get("translateX", 0)), ty + float(a.get("translateY", 0)))
            elif child.tag == "path":
                a = attrs(child, PATH_ATTRS)
                paths.append({"d": a["pathData"], "tx": tx, "ty": ty, "fill": alpha(a.get("fillColor")),
                              "stroke": alpha(a.get("strokeColor")) if float(a.get("strokeWidth", 0)) > 0 else 0,
                              "width": float(a.get("strokeWidth", 0)), "cap": a.get("strokeLineCap", "butt"),
                              "join": a.get("strokeLineJoin", "miter")})
            else:
                raise ValueError(f"{path}: <{child.tag}> is not supported")

    walk(root, 0.0, 0.0)
    return {"vw": float(v["viewportWidth"]), "vh": float(v["viewportHeight"]), "paths": paths}


def items(android):
    folder = os.path.join(android or "", "app/src/main/res/drawable")
    if not os.path.isdir(folder):
        raise SystemExit(f"icons: no Android checkout at {android} (pass its path)")
    files = sorted(glob.glob(os.path.join(folder, "ic_*.xml")))
    return [("icon_" + os.path.basename(f)[3:-4], SIZE, SIZE, drawable(f))
            for f in files if os.path.basename(f)[:-4] not in SKIP]


# Android's defaults: no fill or stroke without a colour, butt caps, miter joins with limit 4.
JS = r"""
for (const n of Object.keys(L)) at(n, (w) => { const ic = DATA[n], s = w / Math.max(ic.vw, ic.vh) * .86, o = w * .07;
  g.translate(o, o); g.scale(s, s);
  for (const p of ic.paths) { const path = new Path2D(p.d); g.save(); g.translate(p.tx, p.ty);
    if (p.fill) { g.globalAlpha = p.fill; g.fillStyle = '#fff'; g.fill(path); }
    if (p.stroke) { g.globalAlpha = p.stroke; g.strokeStyle = '#fff'; g.lineWidth = p.width; g.lineCap = p.cap; g.lineJoin = p.join;
      g.miterLimit = 4; g.stroke(path); }
    g.restore(); } });
"""
