#!/usr/bin/env python3
"""The Android reference shots once more in the Mac preview, and side by side with Android's (port plan P30, section 6).

    python3 -I tools/reference_shots.py shoot [--only GLOB …] [--force] [--no-build] [--trace]   the preview's shots
    python3 -I tools/reference_shots.py compare [--only GLOB …]                            sheets and index.html
    python3 -I tools/reference_shots.py all [--only …]                                     both

The reference is build/android-ref (--ref): 1920 × 1080 shots of the Android app with demo data in German,
and manifest.json, which says for each how it was reached (the config in effect, the steps since the last reset and
Navi's GET /api/v1/state then). Nothing here talks to a TV or the box: only the preview on 127.0.0.1.

shoot: the shots in the order Android took them (the manifest's, the retakes at f6701dd after the others), each in the
preview (scripts/preview.sh, port NAVI_PREVIEW_PORT, default 8801, so a preview of the main checkout on 8765 keeps
running). The preview's clock is pinned to the evening the shot was taken (NAVI_CLOCK: 21:30 for build 66a65fa, 23:43
for the retakes at f6701dd — the demo programme guide repeats every 35 h, so the date counts). After every start the
plugins' addresses go to closed local ports and a fresh start gets Android's default inputs, as Android's base sequence
did. A shot whose steps continue the previous one's in its folder continues from there (the Android run took them one
after the other, so a slider moved or a favourite added stays); any other shot starts from the shot's own config (POST
/config: Start style, the overviews' looks, fairy, the overlay, demo data, setup.done,
Android's default inputs, Zuhause's favourites) and replays all its steps. Steps on the developer server (LocalServer,
the API's bodies): navigate → POST /navigate, PATCH config → POST /config, keys → POST /key/<DALi name> 0.35 s apart,
play → POST /command play, fairy/say → POST /say, pair → POST /pair-test, the player's adb start → POST /play-test,
`input text`/DEL → letter keys/BackSpace, "fresh data" → start --fresh, "after the relaunch" → a restart; the tool's own
"# wait N s" and "# pause the music" (POST /music-test); the wizard's Quick Connect gets a stand-in server on 127.0.0.1
like Android's. The pages reopen on their last view and focus, so a shot in UNWIND (Android took them from a page
opened afresh) that starts over restarts the preview on fresh data first, as the run's first start does. Shots of what a
Samsung TV does not have (PLATFORM) are not taken; where the TV reaches Android's state by other keys (the wizard
without the box's three steps, the player's bar without Geschwindigkeit, Einstellungen without the „Player“ row) or the
manifest's steps miss what its state shows, STEPS names the TV's steps. Each shot waits 1.5 s after its last step
(Android 1.2 s), then tools/shot.py draws the scene and data/ui.json gives the screen and the focused label (--trace
prints them after every key). Results in build/reference/ (git-ignored): tizen/<id>.png, results.json.

compare: per shot the share of pixels that differ — at 480 × 270, a pixel whose luminance is more than 40 of 255 away
from everything within one pixel (±4 px at 1920 × 1080, the plan's tolerance) in the other shot, both ways — and whether
the screen and the focused label match Android's state; a difference picture (red = beyond the tolerance); one contact
sheet per area and page of eight rows (sheets/<design>-<area>-<n>.png: Android | Tizen | difference), compare.json and
build/reference/index.html with every shot, its numbers and the reason it differs (tools/reference_notes.json: id →
[kind, note]; kinds platform, data, preview, font, newer — changed in both apps after the shot —, gap, fixed). The share
sorts, it does not judge: the fairy flies, clocks and demo states move, glass and glow blend differently in Chrome; the
plan's tolerance (same elements, texts, order and focus) is judged on the sheets.

The reference keeps each design's shots in a folder of its own: the old design's (the theme "navi", gone since
2026-11-28) are left out (OLD), but its player's, which looks the same in every design; a shot's id is its file
without that folder (shot_id).
"""
import argparse, fnmatch, html, http.server, importlib.util, json, os, re, shutil, struct, subprocess, sys, tempfile
import threading, time, urllib.error, urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "build/reference")
APP = os.path.join(ROOT, "build/preview/apps/ch.pburkhalter.navi")
NOTES = os.path.join(ROOT, "tools/reference_notes.json")
# The developer server's token (tools/devtoken.py; the tools run as `python3 -I`, so it is loaded by its path).
_spec = importlib.util.spec_from_file_location("devtoken", os.path.join(ROOT, "tools", "devtoken.py"))
devtoken = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(devtoken)
CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"

# When each build's shots were taken (android-ref/README.md): the preview's pinned clock.
CLOCK = {"66a65fa": "2026-11-26T21:30", "f6701dd": "2026-11-26T23:43"}
# The old design's shots (the theme "navi"): not taken, but the player's (it looks the same in every design).
OLD, KEPT = "navi/", "navi/player/"
# Android shots of what a Samsung TV has not (decided in docs/parity.md): not taken.
PLATFORM = {
    "wizard/02-box-permission": "the box's adb permission (a Samsung TV has no box)",
    "subpages/02-share": "installing the APK on another Android TV",
    "player/14b-next-episode-video-error": "the emulator cannot decode episode 2 (Android's 805 view; Tizen's check is open on a TV)",
    "player/09-menu-speed": "Geschwindigkeit: a Samsung TV plays no other speed audibly (player-tizen.md §9), the bar has no button",
    "play/05-tab-connected": "the Alle · Verbunden chooser: gone in both apps since the shot (Android 88b730a)",
}
# Where the TV app reaches Android's state by other keys, or the manifest's steps miss what its state shows.
_PANEL = ['POST /api/v1/keys {"keys":["back"]}', 'POST /api/v1/keys {"keys":["right","ok"]}']
_EIGHT = 'POST /api/v1/keys {"keys":["right","right","right","right","right","right","right","right"]}'


def _without_speed(steps):
    """The player's bar without Geschwindigkeit: the panels after it are one Right closer."""
    for i in range(len(steps) - 1, 0, -1):
        if steps[i - 1:i + 1] == _PANEL:
            return steps[:i - 1] + steps[i + 1:]
    return steps


_FROM_START = 'POST /api/v1/play {"itemId":"m9","fromStart":true}'


def _waiting(seconds):
    """The player's position as Android's shot shows it: the emulator's clip took that long to come; the preview's
    stand-in plays from the first moment (`# wait` is the tool's own step)."""
    def edit(steps):
        i = steps.index(_FROM_START) + 1
        return steps[:i] + [f"# wait {seconds} s"] + steps[i:]
    return edit


def _keys(*names):
    return ['POST /api/v1/keys {"keys":["%s"]}' % n for n in names]


# Musik: Android's recorded detours (Up ×4, Left ×4, OK …; Left, Left, OK, …) reach other states in both apps today
# (Left from the header's „Suchen“ goes to „‹ Zurück“ on Android too, checked on its emulator; a track's OK opens the
# full-screen player): the same states by direct keys.
_MUSIC_TABS = _keys("up", "up", "up", "up", "left", "left", "left", "left", "ok", "left", "left", "left")
_MUSIC_ARTIST = _keys("left", "left", "ok", "down", "down", "ok") + ['POST /api/v1/keys {"keys":["down","down"]}'] + \
    _keys("back", "up", "up", "right", "ok", "down", "down", "ok")


def _music(steps):
    for old, new in ((_MUSIC_TABS, _keys("up", "up")), (_MUSIC_ARTIST, _keys("up", "up", "right", "ok", "down", "down", "ok"))):
        i = 2  # after navigate home, the pause and navigate music
        if steps[i + 1:i + 1 + len(old)] == old:
            return steps[:i + 1] + new + steps[i + 1 + len(old):]
    return steps


# Spielen: Android started the Xbox from its Verbunden tab over the Alle tab; since Android 88b730a (Tizen
# follows) Spielen has no Alle · Verbunden chooser and shows every set-up console: the TV goes right twice to the Xbox
# and starts it. The no-signal view comes after the three signal checks (4.5 s).
_PLAY_XBOX = ['POST /api/v1/navigate {"home":true}', 'POST /api/v1/navigate {"screen":"play"}'] + \
    _keys("down", "right", "ok", "left", "ok", "down", "ok")
_TV_XBOX = _keys("right", "right", "ok")


def _play(wait):
    def edit(steps):
        if steps[:len(_PLAY_XBOX)] != _PLAY_XBOX:
            return steps
        return _PLAY_XBOX[:2] + _TV_XBOX + (["# wait 6 s"] if wait else []) + steps[len(_PLAY_XBOX):]
    return edit


STEPS = {
    "play/06-hdmi-connecting": _play(False),
    **{f"play/{n}": _play(True) for n in ("07-hdmi-no-signal", "08-sources", "09-source-details",
                                                "10-source-details-switch", "11-source-details-xbox")},
    "player/01-intro-skip": _waiting(8),  # inside the intro (0:05–0:20): „Intro überspringen“
    "player/02-chrome-playing": _waiting(35),  # 0:38, the intro over
    "player/03-paused": _waiting(35),
    "player/04-seek-while-paused": _waiting(35),
    "player/14-next-episode": lambda s: s + ["# wait 7 s"],  # the outro (from 0:40) with its floater
    "player/07b-menu-subtitles-delay": lambda s: [x.replace('"left","left","left","left","left"', '"left","left","left","left"')
                                                       for x in s],
    "player/10-menu-picture": _without_speed,
    # Android's Einstellungen reopened a category (its last view in that run); here the areas list shows already.
    "settings/03-areas-system": lambda s: [x for x in s if x != 'POST /api/v1/keys {"keys":["back"]}'],
    # Ansehen without Android's „Player“ row: Untertitel-Modus is one row higher.
    "settings/28-choice-subtitle-mode": lambda s: s[:2] + s[3:],
    "player/11-menu-chapters": _without_speed,
    "player/12-menu-info": _without_speed,
    "player/16-menu-episodes": lambda s: [_EIGHT.replace('"right",', "", 1) if x == _EIGHT else x for x in s],
    # Liste holds the film shot 18 noted (Android's run came from there); the replay starts afresh (UNWIND), so it notes
    # Das Archiv first and goes back to the library.
    "watch/20-movies-list-filled": lambda s: s[:1] + ['POST /api/v1/navigate {"itemId":"m9"}'] + _keys("right", "ok", "back")
                                                   + s[1:],
}
# Android's three box steps after Willkommen (permission, home app, Menu key) are not on a TV: Willkommen's OK leads
# to the TV step, so their three skips go.
_BOX = ['POST /api/v1/keys {"keys":["ok"]}', 'POST /api/v1/keys {"keys":["right","ok"]}',
        'POST /api/v1/keys {"keys":["right","ok"]}', 'POST /api/v1/keys {"keys":["right","ok"]}']
_TIZEN_BOX = ['POST /api/v1/keys {"keys":["ok"]}']


def tizen_steps(shot):
    """The shot's steps as the TV app takes them (its own wizard steps, STEPS); Android's otherwise."""
    steps = list(shot["steps"])
    if shot_id(shot) in STEPS:
        return STEPS[shot_id(shot)](steps)
    if shot_id(shot).startswith("music/"):
        # Nothing played when Android took Musik (its hero shows the album, not „Player öffnen“).
        steps.insert(1, "# pause the music")
        steps = _music(steps)
    if shot_id(shot).startswith("wizard/"):
        # Allgemein without the box's rows: „Assistent starten“ is one row higher.
        steps.remove('POST /api/v1/keys {"keys":["down"]}')
    for i in range(len(steps) - len(_BOX) + 1):
        if steps[i:i + len(_BOX)] == _BOX and "wizard" in shot["file"]:
            return steps[:i] + _TIZEN_BOX + steps[i + len(_BOX):]
    return steps


KEYS = {"up": "Up", "down": "Down", "left": "Left", "right": "Right", "ok": "Return", "back": "XF86Back"}
KEY_GAP, NAV_SETTLE, SETTLE = 0.35, 1.0, 1.5


def shot_id(shot):
    """A shot's id: its file without the reference's design folder and ".png" ("music/01-library")."""
    return shot["file"].split("/", 1)[1][:-4]


def default_ref():
    return os.path.join(ROOT, "build", "android-ref")


# ---- the preview ------------------------------------------------------------------------------------------------------

class Preview:
    def __init__(self, port, trace=False):
        self.port, self.clock, self.base, self.trace = port, None, f"http://127.0.0.1:{port}", trace

    def script(self, *args, clock=None):
        env = dict(os.environ, NAVI_PREVIEW_PORT=str(self.port))
        if clock:
            env["NAVI_CLOCK"] = clock
        subprocess.run([os.path.join(ROOT, "scripts/preview.sh"), *args], cwd=ROOT, env=env, check=True,
                       stdout=subprocess.DEVNULL)

    def start(self, clock, fresh=False):
        self.script("start", "--no-build", *(["--fresh"] if fresh else []), clock=clock)
        self.clock = clock
        until = time.time() + 60
        while time.time() < until:  # Start's first frame and the plugins
            try:
                if self.call("GET", "/plugins").get("plugins") is not None:
                    break
            except (OSError, ValueError):
                pass
            time.sleep(0.3)
        # Android's base sequence: the plugins' addresses on closed local ports (their errors name 127.0.0.1), and a
        # fresh config's inputs (the wizard's Externe Quellen step lists them).
        for plugin, conf in PLUGINS.items():
            self.call("POST", "/plugin/" + plugin, {"config": conf})
        if fresh:
            self.call("POST", "/config", {"sources": SOURCES})
        time.sleep(2.0)

    def stop(self):
        self.script("stop")
        self.clock = None

    def call(self, method, path, body=None, timeout=20):
        data = json.dumps(body).encode() if body is not None else (b"" if method == "POST" else None)
        req = urllib.request.Request(self.base + path, data=data, method=method, headers=devtoken.headers(self.base))
        try:
            with urllib.request.urlopen(req, timeout=timeout) as r:
                return json.loads(r.read().decode() or "{}")
        except urllib.error.HTTPError as e:
            try:
                return json.loads(e.read().decode())
            except ValueError:
                return {"ok": False, "error": f"HTTP {e.code}"}

    def key(self, name):
        self.call("POST", "/key/" + name)
        time.sleep(KEY_GAP)
        if self.trace:
            ui = self.ui()
            print(f"    {name:>9} → {ui.get('screen')} · {ui.get('focused')!r}", flush=True)

    def ui(self):
        try:
            with open(os.path.join(APP, "data/ui.json"), encoding="utf-8") as f:
                return json.load(f)
        except (OSError, ValueError):
            return {}

    def player_state(self):
        return (self.call("POST", "/command", {"cmd": "player"}).get("data") or {}).get("state")


class QuickConnect(http.server.BaseHTTPRequestHandler):
    """Android's stand-in for the wizard's Quick Connect code: a code that is never confirmed."""

    def answer(self, body):
        data = json.dumps(body).encode() if body is not None else b""
        self.send_response(200 if body is not None else 404)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_POST(self):
        self.answer({"Code": "482913", "Secret": "demo-secret"} if self.path.startswith("/QuickConnect/Initiate") else None)

    def do_GET(self):
        if self.path.startswith("/QuickConnect/Connect"):
            self.answer({"Authenticated": False})
        elif self.path.startswith("/System/Info/Public"):
            self.answer({"ServerName": "Demo", "Version": "10.10.0", "Id": "demo"})
        else:
            self.answer(None)

    def log_message(self, *args):
        pass


def quick_connect():
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), QuickConnect)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


# ---- steps ------------------------------------------------------------------------------------------------------------

def nested(dotted):
    """The manifest's config ({"watch.liveView": …, "ui": {…}}) as one nested patch."""
    out = {}
    for key, value in dotted.items():
        node, parts = out, key.split(".")
        for p in parts[:-1]:
            node = node.setdefault(p, {})
        if isinstance(value, dict) and isinstance(node.get(parts[-1]), dict):
            node[parts[-1]].update(value)
        else:
            node[parts[-1]] = value
    return out


# Android's base sequence set the plugins' addresses to closed local ports before any shot (nothing real answers).
PLUGINS = {"jellyfin": {"url": "http://127.0.0.1:8096"}, "homeassistant": {"url": "http://127.0.0.1:8123"},
           "samsungtv": {"host": "127.0.0.1"}}
# The inputs of Android's fresh config (its defaults(), German like the reference): a Samsung TV names none until its
# owner sets them (per-TV inputs), so the shots give the preview the living room's, as Android's emulator had them.
SOURCES = [
    {"id": "ps5", "category": "console", "name": "PlayStation 5", "short": "PS5", "hdmi": 3, "color": "#1E3F9A",
     "enabled": True, "source": "samsungtv:HDMI3", "caption": "PS5",
     "hint": "PS-Taste am Controller drücken, um die PS5 einzuschalten."},
    {"id": "switch", "category": "console", "name": "Nintendo Switch", "short": "Switch", "hdmi": 0, "color": "#C0283A",
     "enabled": True, "source": "", "caption": "",
     "hint": "Eingang der Switch noch unbekannt: Einstellungen → Allgemein → Assistent starten."},
    {"id": "xbox", "category": "console", "name": "Xbox", "short": "Xbox", "hdmi": 0, "color": "#1F7A34",
     "enabled": False, "source": "", "caption": "",
     "hint": "Eingang der Xbox noch unbekannt: Einstellungen → Allgemein → Assistent starten."},
]


# Klänge as Android's shots show them (its defaults at 66a65fa; the preview plays no sound): a run that toggles a row
# must not carry it into the next shot.
SOUND = {"effects": True, "volume": 40, "tick": False, "call": True, "music": False, "musicVolume": 20}
START = ["watch", "music", "play", "home"]


def shot_config(shot, favorites):
    """The state a shot starts from: its config with every key the run touches set (absent = Android's default)."""
    c = nested(shot["config"])
    ui = c.get("ui", {})
    views = c.get("watch", {}).get("views", {})
    return {
        "ui": {"language": ui.get("language", "de"), "startStyle": ui.get("startStyle", "design"),
               "demo": bool(ui.get("demo", False)), "demoMedia": "http://127.0.0.1:8642/"},
        "watch": {"views": {"movies": {"view": views.get("movies", {}).get("view", "poster")},
                            "series": {"view": views.get("series", {}).get("view", "poster")}}},
        "fairy": {"enabled": c.get("fairy", {}).get("enabled", True)},
        "sound": SOUND,
        "debug": {"perfOverlay": bool(c.get("debug", {}).get("perfOverlay", False))},
        "setup": {"done": bool(c.get("setup", {}).get("done", False))},
        "home": {"favorites": favorites},
        "sources": SOURCES,
        "start": START,
    }


def body_of(step):
    """The JSON body of an API step ("POST /api/v1/x {…}  (a note)")."""
    i = step.find("{")
    return json.JSONDecoder().raw_decode(step[i:])[0] if i >= 0 else {}


class Runner:
    def __init__(self, preview):
        self.p, self.qc, self.log, self.shot = preview, None, [], None

    def note(self, text):
        self.log.append(text)

    def run(self, step, clock):
        p = self.p
        if step.startswith("# fresh data"):
            p.stop()
            p.start(clock, fresh=True)
            # A fresh config has today's defaults (live cards since Android 7124ced); the shot shows its own time's.
            ui = shot_config(self.shot, [])["ui"]
            p.call("POST", "/config", {"ui": {"startStyle": ui["startStyle"]}, "sound": SOUND})
            time.sleep(2.0)
        elif step.startswith("# first navigate") and "relaunch" in step:
            p.stop()
            p.start(clock)
        elif step == "# pause the music":
            p.call("POST", "/music-test", {"action": "pause"})
            time.sleep(4.0)  # until the pause reached Musik's hero (the page is built ahead)
        elif re.match(r"# wait \d+ s$", step):
            time.sleep(int(step.split()[2]))
        elif step.startswith("# wait until episode 2"):
            until = time.time() + 90
            while time.time() < until and p.player_state() != "error":
                time.sleep(1)
        elif step.startswith("POST /api/v1/navigate"):
            r = p.call("POST", "/navigate", body_of(step))
            if r.get("ok") is not True:
                self.note(f"navigate {body_of(step)}: {r.get('error')}")
            time.sleep(NAV_SETTLE)
        elif step.startswith("PATCH /api/v1/config"):
            p.call("POST", "/config", body_of(step))
            time.sleep(NAV_SETTLE)
        elif step.startswith("POST /api/v1/keys"):
            for k in body_of(step)["keys"]:
                p.key(KEYS[k])
        elif step.startswith("POST /api/v1/play"):
            b = body_of(step)
            r = p.call("POST", "/command", {"cmd": "play", "args": {"item": b["itemId"], "start": "0" if b.get("fromStart") else ""}})
            if r.get("status", 200) >= 400:
                self.note(f"play: {r.get('message')}")
            time.sleep(3.0)
        elif step.startswith("POST /api/v1/fairy/say"):
            p.call("POST", "/say", body_of(step))
            time.sleep(0.8)
        elif step.startswith("POST /api/v1/pair"):
            p.call("POST", "/pair-test", {"name": body_of(step).get("name", "")})
            time.sleep(NAV_SETTLE)
        elif "PlayerActivity" in step:
            item = re.search(r"--es item (\S+)", step).group(1)
            start = re.search(r"--el startMs (\d+)", step)
            p.call("POST", "/play-test", {"itemId": item, **({"startMs": int(start.group(1))} if start else {})})
            time.sleep(3.0)
        elif step.startswith("adb shell input text "):
            for ch in step.split()[4]:
                p.key(ch)
        elif step.startswith("adb shell input keyevent"):
            for k in step.split()[4:]:
                p.key({"DEL": "BackSpace"}.get(k, k))
        elif step.startswith("adb: AdminReceiver") and "jellyfin" in step:
            self.qc = self.qc or quick_connect()
            p.call("POST", "/plugin/jellyfin", {"config": {"url": f"http://127.0.0.1:{self.qc.server_address[1]}"}})
        else:
            self.note("step not replayed: " + step[:80])


# A page opens on the view (and the focus) it was left on (Android's rule too). Android took Musik in another
# order than its numbers (16 → 18, 15 → 17 → 19), each from a page opened afresh, and Ansehen's Genres and filled Liste
# from the library: a replay of these that starts over restarts the preview on fresh data first (what other areas'
# shots left, the wizard's above all, does not reach them).
UNWIND = ("music/", "watch/13-", "watch/20-")


def shoot(args, shots):
    os.makedirs(os.path.join(OUT, "tizen"), exist_ok=True)
    results_path = os.path.join(OUT, "results.json")
    results = json.load(open(results_path)) if os.path.exists(results_path) else {}
    if not args.no_build:
        subprocess.run([os.path.join(ROOT, "scripts/preview.sh"), "build"], cwd=ROOT, check=True,
                       env=dict(os.environ, NAVI_PREVIEW_PORT=str(args.port)))
    p = Preview(args.port, args.trace)
    runner = Runner(p)
    prev = {}  # per folder: the last shot's Tizen steps
    try:
        for shot in shots:
            sid, folder = shot_id(shot), os.path.dirname(shot["file"])
            if sid in PLATFORM:
                results[sid] = {"skipped": PLATFORM[sid]}
                continue
            out = os.path.join(OUT, "tizen", shot["file"])
            steps = tizen_steps(shot)
            clock = CLOCK.get(shot.get("build"), CLOCK["66a65fa"])
            if not args.force and os.path.exists(out) and sid in results and "error" not in results[sid]:
                prev.pop(folder, None)
                continue
            t0 = time.time()
            runner.log, runner.shot = [], shot
            if p.clock != clock:
                first = p.clock is None
                p.stop()
                p.start(clock, fresh=first)  # a run starts from fresh data, whatever the last one left
                prev.clear()
            before = prev.get(folder)
            if before is not None and steps[:len(before)] == before and len(steps) >= len(before):
                todo = steps[len(before):]
            else:
                todo = steps
                if shot_id(shot).startswith(UNWIND):
                    p.stop()
                    p.start(clock, fresh=True)
                if not steps or not steps[0].startswith("# fresh data"):
                    p.call("POST", "/config", shot_config(shot, shot["config"].get("home.favorites", [])))
                    time.sleep(2.0)
                    p.call("POST", "/navigate", {"home": True})
                    time.sleep(NAV_SETTLE)
            for step in todo:
                runner.run(step, clock)
            time.sleep(SETTLE)
            os.makedirs(os.path.dirname(out), exist_ok=True)
            r = subprocess.run([sys.executable, "-I", os.path.join(ROOT, "tools/shot.py"), f"127.0.0.1:{args.port}", out],
                               capture_output=True, text=True)
            ui = p.ui()
            results[sid] = {"screen": ui.get("screen"), "focused": ui.get("focused"), "seconds": round(time.time() - t0, 1),
                            "notes": runner.log, **({"error": r.stderr.strip()[-300:]} if r.returncode else {})}
            prev[folder] = steps
            print(f"{sid}: {ui.get('screen')} · {ui.get('focused')!r} ({results[sid]['seconds']} s)"
                  + (f" — {'; '.join(runner.log)}" if runner.log else ""), flush=True)
            with open(results_path, "w") as f:
                json.dump(results, f, ensure_ascii=False, indent=1)
    finally:
        if runner.qc:
            runner.qc.shutdown()
        p.stop()
        with open(results_path, "w") as f:
            json.dump(results, f, ensure_ascii=False, indent=1)


# ---- compare ----------------------------------------------------------------------------------------------------------

def load_png_module():
    spec = importlib.util.spec_from_file_location("png", os.path.join(ROOT, "tools/assets/png.py"))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


W, H = 480, 270


def small(png, cache):
    """[png] at W × H as rows of (r, g, b) through macOS sips (BMP: no decoder needed)."""
    bmp = os.path.join(cache, re.sub(r"[^A-Za-z0-9]+", "_", os.path.relpath(png, os.path.dirname(OUT))) + ".bmp")
    if not os.path.exists(bmp) or os.path.getmtime(bmp) < os.path.getmtime(png):
        subprocess.run(["sips", "-s", "format", "bmp", "--resampleHeightWidth", str(H), str(W), png, "--out", bmp],
                       check=True, capture_output=True)
    d = open(bmp, "rb").read()
    off, w, h, bpp = struct.unpack_from("<I", d, 10)[0], *struct.unpack_from("<iiH", d, 18)[:2], struct.unpack_from("<H", d, 28)[0]
    masks = struct.unpack_from("<III", d, 54) if struct.unpack_from("<I", d, 30)[0] == 3 else (0xFF0000, 0xFF00, 0xFF)
    shifts = [(m & -m).bit_length() - 1 for m in masks]
    step, stride = bpp // 8, ((bpp * w + 31) // 32) * 4
    rows = []
    for y in range(abs(h)):
        row_y = y if h < 0 else abs(h) - 1 - y
        base, row = off + row_y * stride, []
        for x in range(w):
            v = int.from_bytes(d[base + x * step:base + x * step + step], "little")
            row.append(tuple((v & m) >> s for m, s in zip(masks, shifts)))
        rows.append(row)
    return rows


def luminance(rows):
    return [[(r * 3 + g * 6 + b) // 10 for r, g, b in row] for row in rows]


def spread(img, fn):
    """Each pixel's min or max over its 3 × 3 neighbourhood (one pixel at W × H is 4 at 1920 × 1080: the plan's ±4 px)."""
    def line(v):
        return [fn(v[max(0, x - 1):x + 2]) for x in range(len(v))]
    rows = [line(r) for r in img]
    cols = [line([rows[y][x] for y in range(len(rows))]) for x in range(len(rows[0]))]
    return [[cols[x][y] for x in range(len(cols))] for y in range(len(rows))]


def compare_pair(a, b, png, out):
    """The share of pixels whose luminance differs by more than 40 of 255 from everything within ±4 px in the other
    shot (both ways: a shift within the plan's tolerance is no difference), and a difference picture (red = beyond)."""
    la, lb = luminance(a), luminance(b)
    lo_a, hi_a, lo_b, hi_b = spread(la, min), spread(la, max), spread(lb, min), spread(lb, max)
    diff, n = bytearray(), 0
    for y in range(H):
        for x in range(W):
            va, vb = la[y][x], lb[y][x]
            d = max(lo_b[y][x] - va, va - hi_b[y][x], lo_a[y][x] - vb, vb - hi_a[y][x], 0)
            if d > 40:
                n += 1
            v = min(255, d * 3)
            diff += bytes((v, v // 3, v // 3, 255)) if d > 40 else bytes((v, v, v, 255))
    png.save(out, png.Image(W, H, diff, opaque=True))
    return round(100.0 * n / (W * H), 1)


def label_match(android, tizen):
    """Android's focused label against the TV's: "Navi" is nothing focused there, "" a view without a description."""
    a, t = (android or "").strip(), (tizen or "").strip()
    if a == "Navi":
        return t == ""
    return a == "" or t != "" and (t in a or a in t)


def compare(args, shots):
    png = load_png_module()
    results = json.load(open(os.path.join(OUT, "results.json")))
    notes = json.load(open(NOTES)) if os.path.exists(NOTES) else {}
    cache, diffs, sheets = (os.path.join(OUT, d) for d in ("cache", "diff", "sheets"))
    for d in (cache, diffs):
        os.makedirs(d, exist_ok=True)
    shutil.rmtree(sheets, ignore_errors=True)
    os.makedirs(sheets)
    rows = []
    for shot in shots:
        sid = shot_id(shot)
        r = results.get(sid, {})
        ref = os.path.join(args.ref, shot["file"])
        tz = os.path.join(OUT, "tizen", shot["file"])
        row = {"id": sid, "file": shot["file"], "page": shot["page"], "state": shot["state"], "build": shot.get("build"),
               "android": shot["navi_state"], "tizen": {k: r.get(k) for k in ("screen", "focused")},
               "skipped": r.get("skipped"), "notes": r.get("notes", []), "note": notes.get(sid)}
        if not r.get("skipped") and os.path.exists(tz):
            out = os.path.join(diffs, shot["file"])
            os.makedirs(os.path.dirname(out), exist_ok=True)
            row["pixels"] = compare_pair(small(ref, cache), small(tz, cache), png, out)
            row["diff"] = out
            row["screen_ok"] = (r.get("screen") or "").split(":")[0] == (shot["navi_state"].get("screen") or "").split(":")[0]
            row["focus_ok"] = label_match(shot["navi_state"].get("focused"), r.get("focused"))
            row["tizen_png"] = tz
        rows.append(row)
    write_sheets(args, rows, sheets)
    write_index(args, rows)
    with open(os.path.join(OUT, "compare.json"), "w") as f:
        json.dump([{k: r.get(k) for k in ("id", "pixels", "focus_ok", "screen_ok", "android", "tizen", "skipped", "note")}
                   for r in rows], f, ensure_ascii=False, indent=1)
    taken = [r for r in rows if "pixels" in r]
    noted = [r for r in taken if r["note"]]
    kinds = {}
    for r in noted:
        kinds[r["note"][0]] = kinds.get(r["note"][0], 0) + 1
    print(f"compare: {len(rows)} reference shots, {len(taken)} taken, {len(rows) - len(taken)} not "
          f"({sum(1 for r in rows if r['skipped'])} platform); {len(taken) - len(noted)} match, {len(noted)} differ "
          f"({', '.join(f'{k} {v}' for k, v in sorted(kinds.items()))}); focus off in "
          f"{sum(1 for r in taken if not r['focus_ok'])}, screen off in {sum(1 for r in taken if not r['screen_ok'])}")
    print("index: " + os.path.join(OUT, "index.html"))


def rel(path, start):
    return os.path.relpath(path, start)


def caption(r):
    a, t = r["android"], r["tizen"]
    out = (f"<b>{html.escape(r['id'])}</b> · {html.escape(r['page'])} — {html.escape(r['state'])}<br>"
           f"Android {html.escape(a.get('screen') or '')} · „{html.escape(a.get('focused') or '')}“ &nbsp;|&nbsp; "
           f"Tizen {html.escape(t.get('screen') or '–')} · „{html.escape(t.get('focused') or '')}“")
    if "pixels" in r:
        out += f" &nbsp;|&nbsp; {r['pixels']} % px" + ("" if r["focus_ok"] else " · <span class=bad>focus</span>") + \
               ("" if r["screen_ok"] else " · <span class=bad>screen</span>")
    if r["note"]:
        out += f"<br><span class='kind {r['note'][0]}'>{r['note'][0]}</span> {html.escape(r['note'][1])}"
    if r["skipped"]:
        out += f"<br><span class='kind platform'>platform</span> {html.escape(r['skipped'])}"
    if r["notes"]:
        out += "<br><i>" + html.escape("; ".join(r["notes"])) + "</i>"
    return out


STYLE = """body{font:14px/1.35 -apple-system,Helvetica,sans-serif;margin:16px;background:#f4f4f6;color:#1d1d22}
h1{font-size:22px}h2{font-size:17px;margin-top:28px}.row{margin:0 0 14px}.imgs{display:flex;gap:6px}
.imgs img{width:32%;height:auto;border:1px solid #ccc;background:#000}.bad{color:#b00020;font-weight:600}
.kind{font-size:12px;padding:1px 6px;border-radius:8px;background:#ddd}.gap{background:#f8c4c4}.fixed{background:#c4f0cf}
.platform{background:#dde6f8}.newer{background:#e4dcf6}.data,.font,.preview{background:#f3e8c0}table{border-collapse:collapse;font-size:13px}
td,th{border-bottom:1px solid #ddd;padding:3px 8px;text-align:left;vertical-align:top}
@media (prefers-color-scheme:dark){body{background:#17171b;color:#e6e6ea}.imgs img{border-color:#444}
.kind{color:#111}td,th{border-color:#333}}"""


def write_sheets(args, rows, sheets):
    """Contact sheets as PNGs (headless Chrome): per design and area, eight rows per sheet."""
    by_area = {}
    for r in rows:
        by_area.setdefault("-".join(r["file"].split("/")[:2]), []).append(r)
    for area, rs in by_area.items():
        for n in range(0, len(rs), 8):
            part = rs[n:n + 8]
            body = []
            for r in part:
                imgs = [os.path.join(args.ref, r["file"]), r.get("tizen_png"), r.get("diff")]
                body.append(f"<div class=row><div>{caption(r)}</div><div class=imgs>"
                            + "".join(f"<img src='file://{html.escape(p)}'>" if p else "<img>" for p in imgs) + "</div></div>")
            page = (f"<!doctype html><meta charset=utf-8><style>{STYLE}body{{width:1888px;background:#fff;color:#111}}"
                    f"</style><h1>{area} ({n // 8 + 1}) — Android | Tizen | difference</h1>{''.join(body)}")
            out = os.path.join(sheets, f"{area}-{n // 8 + 1}.png")
            with tempfile.TemporaryDirectory() as tmp:
                path = os.path.join(tmp, "sheet.html")
                open(path, "w").write(page)
                height = 70 + 420 * len(part)
                subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--allow-file-access-from-files",
                                "--force-device-scale-factor=1", f"--window-size=1920,{height}", "--virtual-time-budget=4000",
                                f"--screenshot={out}", "file://" + path], check=True, capture_output=True)


def write_index(args, rows):
    sections, current = [], None
    for r in rows:
        area = "/".join(r["file"].split("/")[:2])
        if area != current:
            current = area
            sections.append(f"<h2 id='{area}'>{area}</h2>")
        imgs = [os.path.join(args.ref, r["file"]), r.get("tizen_png"), r.get("diff")]
        sections.append(f"<div class=row><div>{caption(r)}</div><div class=imgs>"
                        + "".join(f"<img loading=lazy src='{html.escape(rel(p, OUT))}'>" if p else "<img>" for p in imgs)
                        + "</div></div>")
    differ = [(r, r["note"] or ["platform", r["skipped"]]) for r in rows if r["note"] or r["skipped"]]
    table = "".join(f"<tr><td><a href='#{'/'.join(r['file'].split('/')[:2])}'>{html.escape(r['id'])}</a></td>"
                    f"<td><span class='kind {n[0]}'>{n[0]}</span></td><td>{html.escape(n[1])}"
                    + (" (not taken)" if r["skipped"] else "") + "</td></tr>" for r, n in differ)
    kinds = {}
    for _, n in differ:
        kinds[n[0]] = kinds.get(n[0], 0) + 1
    taken = sum(1 for r in rows if "pixels" in r)
    sheets = sorted(os.listdir(os.path.join(OUT, "sheets")))
    page = (f"<!doctype html><html lang=en><meta charset=utf-8><meta name=viewport content='width=device-width'>"
            f"<title>Reference shots</title><style>{STYLE}</style><h1>Android | Tizen preview | difference</h1>"
            f"<p>{len(rows)} reference shots of android-ref/manifest.json, the Tizen ones from the Mac preview "
            f"(tools/reference_shots.py): {taken} taken, {taken - sum(1 for r, _ in differ if not r['skipped'])} within the "
            f"plan's tolerance; differing or not taken: " + ", ".join(f"{k} {v}" for k, v in sorted(kinds.items()))
            + ". Contact sheets: "
            + ", ".join(f"<a href='sheets/{s}'>{s[:-4]}</a>" for s in sheets)
            + f"</p><h2>Shots that differ</h2><table><tr><th>Shot</th><th>Kind</th><th>Why</th></tr>{table}</table>"
            + "".join(sections))
    open(os.path.join(OUT, "index.html"), "w").write(page)


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("what", choices=["shoot", "compare", "all"])
    ap.add_argument("--ref", default=default_ref(), help="the Android reference folder (manifest.json)")
    ap.add_argument("--only", nargs="*", default=[], help="shot ids or globs (start/*)")
    ap.add_argument("--force", action="store_true", help="take shots again that are there already")
    ap.add_argument("--no-build", action="store_true", help="the preview as it was built last")
    ap.add_argument("--trace", action="store_true", help="print the screen and the focused label after every key")
    ap.add_argument("--port", type=int, default=int(os.environ.get("NAVI_PREVIEW_PORT", "8801")))
    args = ap.parse_args()
    args.ref = os.path.abspath(args.ref)
    shots = [s for s in json.load(open(os.path.join(args.ref, "manifest.json")))["shots"]
             if not s["file"].startswith(OLD) or s["file"].startswith(KEPT)]
    if args.only:
        shots = [s for s in shots if any(fnmatch.fnmatch(shot_id(s), g) or fnmatch.fnmatch(s["file"], g) for g in args.only)]
    if args.what in ("shoot", "all"):
        # In the order Android took them: the first build's shots, then the retakes (a session of their own).
        shoot(args, sorted(shots, key=lambda s: list(CLOCK).index(s.get("build", "66a65fa"))))
    if args.what in ("compare", "all"):
        compare(args, shots)


main()
