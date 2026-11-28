#!/usr/bin/env python3
"""Roboto for the TV app (src/Navi/res/fonts): the Android app draws Roboto, so Navi ships it and adds the folder to
DALi's font client (src/Navi/Ui/Fonts.cs) instead of drawing in the TV's own font. The files are the static Regular,
Medium and Bold of googlefonts/roboto-3-classic v3.016 (its Android build; OFL-1.1, the licence goes along). The
release has no static SemiBold: Fonts.SemiBold is Bold.

The fonts are part of the repo; this tool only makes them again (a new release: change the pins below). The release
zip (≈ 29 MB) is fetched into .tools/cache and checked by SHA-256.

    python3 -I tools/fonts.py
"""
import hashlib, os, sys, urllib.request, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "src/Navi/res/fonts")
CACHE = os.path.join(ROOT, ".tools/cache")
RELEASE = "https://github.com/googlefonts/roboto-3-classic/releases/download/v3.016/Roboto_v3.016.zip"
RELEASE_SHA256 = "1653dbe12f248da8fb0b9920db7b9496cd677ed3981154f6f15285c8bd4e334f"
LICENCE = "https://raw.githubusercontent.com/googlefonts/roboto-3-classic/5166f3d07889bf7d3732fb72e09623d7e52f862b/OFL.txt"
LICENCE_SHA256 = "061402327a96aadb0bfb694a960ed289ecd38d383e396243831ab81feb109c41"
FONTS = {
    "Roboto-Regular.ttf": "e688a215e0841b6e4edb1207c93f88f4c609f82e870884349a7257e449eb9355",
    "Roboto-Medium.ttf": "3e4dca65eead6ff95f6963ab1f489d055086bcc5a62b2afed5d72e62b0c04ba5",
    "Roboto-Bold.ttf": "9aa793ad5e12c3b2486464ec6f047f16ac6d30bb06c8b4d162ba313459794968",
}


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def fetch(url, path, want):
    if not os.path.exists(path) or sha256(open(path, "rb").read()) != want:
        with urllib.request.urlopen(url, timeout=120) as r:
            data = r.read()
        if sha256(data) != want:
            sys.exit(f"checksum mismatch: {url}")
        with open(path, "wb") as f:
            f.write(data)
    return open(path, "rb").read()


def main():
    os.makedirs(CACHE, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    zpath = os.path.join(CACHE, "Roboto_v3.016.zip")
    fetch(RELEASE, zpath, RELEASE_SHA256)
    with zipfile.ZipFile(zpath) as z:
        for name, want in FONTS.items():
            data = z.read("android/static/" + name)
            if sha256(data) != want:
                sys.exit(f"checksum mismatch: {name}")
            with open(os.path.join(OUT, name), "wb") as f:
                f.write(data)
    with open(os.path.join(OUT, "OFL.txt"), "wb") as f:
        f.write(fetch(LICENCE, os.path.join(CACHE, "roboto-OFL.txt"), LICENCE_SHA256))
    print(f"{len(FONTS)} fonts and OFL.txt in {os.path.relpath(OUT, ROOT)}")


if __name__ == "__main__":
    main()
