#!/usr/bin/env python3
"""Pictures after a revisit (2026-12-05: Fokus's Filme came back with every poster on its placeholder after Anfragen):
each path opens a page, counts the pictures it shows, goes away (another section, a page, a view and Back, another app),
comes back and counts again. A placeholder still on screen after the settle time (the demo's titles all have pictures)
fails the path.
Against the Mac preview (scripts/preview.sh start; demo data, setup done), in the design it runs; --design runs Klar and
Fokus one after the other (a design switch restarts Navi).

    python3 -I tools/revisit_check.py [--design clear,focus] [--only Filme,Musik] [--settle 3]

What counts: every picture on screen at least 150 px high (cards, posters, covers, hero pictures; /scene's views with
an image, their opacity and position through their parents); a placeholder is one of the design's baked fills
(`design_diag_…`). It talks only to the preview's developer server (NAVI_PREVIEW_PORT) and changes the config keys it
needs (demo, setup, the fairy off, no profile question, the design), putting them back at the end. Keys are D-pad and
OK on cards (details, an album) and Back; nothing is played, switched or launched.
"""
import argparse, importlib.util, json, os, subprocess, sys, time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_spec = importlib.util.spec_from_file_location("measure", os.path.join(ROOT, "tools", "measure.py"))
measure = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(measure)

# A path: a label, the steps to the page (measure.act's: "nav:<screen>", "home", a key, "Key*n"; "away": another app in
# front and Navi back), the steps away, the steps back. Counted after the first steps and after the steps back.
COMMON = [
    ("Musik ↔ Spielen", ["nav:music"], ["nav:play"], ["nav:music"]),
    ("Spielen ↔ Zuhause", ["nav:play"], ["nav:home"], ["nav:play"]),
    ("Zuhause ↔ Musik", ["nav:home"], ["nav:music"], ["nav:home"]),
    ("Start ↔ Filme", ["home"], ["nav:movies"], ["home"]),
    ("Filme behind another app", ["nav:movies"], ["away"], []),
    ("Filme after another app and Musik", ["nav:movies"], ["away", "nav:music"], ["nav:movies"]),
    ("Musik behind another app", ["nav:music"], ["away"], []),
]
PATHS = {
    "focus": [
        ("Filme ↔ Anfragen", ["nav:movies"], ["nav:requests"], ["nav:movies"]),
        ("Anfragen ↔ Filme", ["nav:requests"], ["nav:movies"], ["nav:requests"]),
        ("Serien ↔ Filme", ["nav:series"], ["nav:movies"], ["nav:series"]),
        # The header's switch (Up*2 from the first genre row: the section Filme), OK on Serien and back on Filme: the
        # overview on top shows the other library itself (2026-12-05, the Q60R's crash: a new overview every switch).
        ("Filme ↔ Serien (header)", ["nav:movies"], ["Up*2", "Right", "Return"], ["Up*2", "Left", "Return"]),
        ("Für dich ↔ Filme", ["nav:for_you"], ["nav:movies"], ["nav:for_you"]),
        ("Filme, header and down", ["nav:movies"], ["Up*2"], ["Down*2"]),
        # A title's details, Back, the same details again (the spare handed out for the same title).
        ("Filme → details → Back", ["nav:movies"], ["Return", "XF86Back"], []),
        ("Details, Back, details again", ["nav:movies", "Return"], ["XF86Back"], ["Return"]),
        # „Darstellung“ (the header's views tool, Right*5 from the switch): Breit and back to Poster, the panel closed.
        ("Filme, look Breit and back", ["nav:movies"], ["Up", "Right*5", "Return", "Right", "Left", "XF86Back"], []),
        ("Album, Back, album again", ["nav:music", "Up*6", "Down", "Down", "Return"], ["XF86Back"], ["Return"]),
    ],
    "clear": [
        ("Filme ↔ Serien", ["nav:movies"], ["nav:series"], ["nav:movies"]),
        ("Filme ↔ Anfragen", ["nav:movies"], ["nav:requests"], ["nav:movies"]),
        ("Anfragen ↔ Filme", ["nav:requests"], ["nav:movies"], ["nav:requests"]),
        ("Für dich ↔ Filme", ["nav:for_you"], ["nav:movies"], ["nav:for_you"]),
        ("Filme → details → Back", ["nav:movies", "Down"], ["Return", "XF86Back"], []),
        ("Details, Back, details again", ["nav:movies", "Down", "Return"], ["XF86Back"], ["Return"]),
    ],
}
TOUCHED = {"ui.demo": False, "setup.done": False, "fairy.enabled": True, "profiles.ask": True, "ui.design": "clear"}


def pictures(scene):
    """(pictures, placeholders) on screen: images at least 150 px high, by their file's name."""
    shown, held = [], []

    def walk(n, ox, oy, a):
        if n is None:
            return
        x, y, a = ox + n.get("x", 0), oy + n.get("y", 0), a * n.get("a", 1)
        if a <= 0.01:
            return
        if n.get("t") == "img" and n.get("h", 0) >= 150 and -50 < x < 1920 and -50 < y < 1080:
            name = os.path.basename(n.get("url") or "")
            if name.startswith("design_diag") or not name:
                held.append((round(x), round(y)))
            elif not name.startswith("design_"):
                shown.append((round(x), round(y)))
        for k in n.get("kids") or []:
            walk(k, x, y, a)

    walk(scene, 0, 0, 1)
    return shown, held


def step(navi, action):
    if action == "away":
        env = dict(os.environ, NAVI_PREVIEW_PORT=str(navi.port))
        subprocess.run([os.path.join(ROOT, "scripts/preview.sh"), "away"], cwd=ROOT, env=env, check=True,
                       stdout=subprocess.DEVNULL)
        time.sleep(2)
        navi.front()
        return None
    err = measure.act(navi, action)
    time.sleep(0.4)
    return err


def count(navi):
    return pictures(navi.call("GET", "/scene", timeout=30))


def run_design(navi, design, args):
    paths = PATHS[design] + COMMON
    if args.only:
        words = [w.strip() for w in args.only.split(",") if w.strip()]
        paths = [p for p in paths if any(w in p[0] for w in words)]
    failed = []
    for label, first, away, back in paths:
        step(navi, "home")
        time.sleep(1)
        for a in first:
            step(navi, a)
        time.sleep(args.settle)
        shown, held = count(navi)
        for a in away:
            step(navi, a)
        time.sleep(1.5)
        for a in back:
            step(navi, a)
        time.sleep(args.settle)
        shown2, held2 = count(navi)
        # Every title of the demo has its picture: a placeholder that stays is one that never came (also in the first count,
        # when an earlier path left the page without its pictures).
        ok = not held and not held2 and (len(shown2) > 0 or len(shown) == 0)
        print(f"{'ok  ' if ok else 'FAIL'} {design:5} {label}: {len(shown)} pictures / {len(held)} placeholders, "
              f"after the return {len(shown2)} / {len(held2)}")
        if not ok:
            failed.append(f"{design}: {label}")
        for _ in range(4):
            step(navi, "XF86Back")
    return failed


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--design", help="clear, focus or both (comma-separated; default: the one running)")
    ap.add_argument("--only", help="only the paths whose label contains one of these (comma-separated)")
    ap.add_argument("--settle", type=float, default=3.0, help="seconds before counting (pictures arrive on workers)")
    args = ap.parse_args()
    args.target = "preview"
    navi = measure.Navi(args)
    if not navi.alive():
        sys.exit(f"revisit_check: no answer from {navi.base}/diag (scripts/preview.sh start)")
    config = navi.get("/config")
    saved = {k: measure.lookup(config, k, d) for k, d in TOUCHED.items()}
    designs = [d.strip() for d in args.design.split(",")] if args.design else [saved["ui.design"]]
    failed = []
    try:
        measure.set_config(navi, {"ui.demo": True, "setup.done": True, "fairy.enabled": False, "profiles.ask": False})
        for d in designs:
            if measure.lookup(navi.get("/config"), "ui.design", "clear") != d:
                measure.set_config(navi, {"ui.design": d})
                navi.restart()
                measure.wait_started(navi)
            measure.wait_built(navi)
            failed += run_design(navi, d, args)
    finally:
        design = saved.pop("ui.design")
        measure.set_config(navi, saved)
        if measure.lookup(navi.get("/config"), "ui.design", "clear") != design:
            measure.set_config(navi, {"ui.design": design})
            navi.restart()
    if failed:
        sys.exit("revisit_check: pictures missing after the return: " + "; ".join(failed))
    print("revisit_check: every picture came back")


if __name__ == "__main__":
    main()
