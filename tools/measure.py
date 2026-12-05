#!/usr/bin/env python3
"""The TV round's measurements (docs/measure.md): cold start, the first opening of every page and view, frames and the
UI thread's time per key on every page, the live guide, the player's overlay, and memory on Start and after visiting
every page, against a TV in developer mode or the Mac preview. One result table
(Markdown, printed and written) plus the raw readings (JSON) in build/measure/.

    python3 -I tools/measure.py preview [--runs 3] [--key-gap 0.3] [--first] [--out build/measure]
    python3 -I tools/measure.py tv <ip> [--runs 5] [--demo] [--play-url <url>] [--key-gap 0.3] [--first] [--out build/measure]

--first runs only the first openings (one cold start); --only "Wizard,Profil" only those whose label contains one of
the words.

It talks only to Navi's developer server (port 8765, the preview's NAVI_PREVIEW_PORT): GET /diag (the cold start's
marks), GET /perf (frames and keys since POST /reset, memory, CPU time, page, views), POST /config, /navigate, /key,
/reset, /play-test. Cold starts restart the app: the preview through scripts/preview.sh (stop, start --no-build), a TV
through sdb (`0 kill` + `0 execute`, the SDB of scripts/env.sh). Keys are D-pad only on the pages (never OK: nothing
is launched, switched or toggled); the player gets OK to show its overlay and open one panel. The config keys it
changes (fairy, the overlay, demo, asking for the profile) are put back at the end; the preview also gets demo data and
setup.done. Frames come from Navi's frame loop (the fairy's: none while she rests or the player shows) — see
docs/measure.md for what each column means.
"""
import argparse, datetime, importlib.util, json, os, re, statistics, subprocess, sys, time, urllib.error, urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APP_ID = "ch.pburkhalter.navi"
# The developer server's token (tools/devtoken.py; the tools run as `python3 -I`, so it is loaded by its path).
_spec = importlib.util.spec_from_file_location("devtoken", os.path.join(ROOT, "tools", "devtoken.py"))
devtoken = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(devtoken)

# The pages: a label, the API's navigate screen (None = Start) and D-pad keys that move the focus through it.
PAGES = [
    ("Start", None, ["Down", "Right", "Right", "Right", "Left", "Left", "Left"]),
    ("Ansehen · Für dich", "watch", ["Down", "Down", "Right", "Right", "Right", "Down", "Right", "Left", "Up", "Up"]),
    ("Ansehen · Live-TV (Guide)", "live", ["Down", "Down", "Right", "Right", "Down", "Down", "Down", "Left", "Left", "Up", "Up", "Up"]),
    ("Ansehen · Filme", "movies", ["Down", "Down", "Right", "Right", "Down", "Right", "Left", "Up", "Up"]),
    ("Musik", "music", ["Down", "Right", "Right", "Down", "Right", "Left", "Up", "Left"]),
    ("Spielen", "play", ["Down", "Right", "Right", "Down", "Left", "Up", "Left"]),
    ("Apps", "apps", ["Right", "Right", "Right", "Up", "Right", "Down", "Left", "Left"]),
    ("Zuhause", "home", ["Down", "Right", "Right", "Right", "Down", "Left", "Up", "Left"]),
    ("Einstellungen", "settings", ["Down", "Down", "Down", "Down", "Up", "Up", "Up", "Up"]),
]
# The player: OK shows the overlay (and pauses), Down to the control bar, to Audio, OK opens its panel, down its list
# (no OK there: a choice restreams), Back closes it, along the bar and up to the progress row.
PLAYER_KEYS = ["Return", "Down", "Right", "Right", "Return", "Down", "Down", "XF86Back", "Right", "Right", "Right",
               "Left", "Left", "Left", "Up"]
# First openings (docs/measure.md → First openings): what opening a page or a view for the first time costs in the
# frame of the key that opens it, on pages fresh from a cold start once the prebuilder is idle (it builds every page and
# the views they open most ahead). In this order: a setup only uses what was opened before. Each entry: a label, the
# setup (not measured: "nav:<screen>", "home", DALi key names, "Right*8" repeats it), the opening (one action), the page
# or view it must reach (/perf's key frame "page", e.g. "watch/DetailsPage"; a miss is reported), whether it is safe on
# a TV (False: it plays, switches the input or sends Navi behind: the preview only — a TV's ready plugins serve even
# with demo data on), and how many Backs undo it.
FIRST = [
    ("Ansehen", [], "nav:watch", "watch/LibraryPage", True, 0),
    ("Filme (tab)", [], "nav:movies", "watch/LibraryPage", True, 0),
    ("Film details", ["nav:movies"], "Return", "watch/DetailsPage", True, 1),
    ("Film details, another", ["nav:movies", "Right"], "Return", "watch/DetailsPage", True, 1),
    ("Serien (tab)", [], "nav:series", "watch/LibraryPage", True, 0),
    # Ansehen phase 1: a series opens its details (from „Neu hinzugefügt“; the first row's cards are episodes, which play),
    # the episodes from a season card; a long OK opens a card's options (its frame: the long action's, "long ok").
    ("Series details", ["nav:series", "Down"], "Return", "watch/SeriesDetailsPage", True, 1),
    ("Episodes", ["nav:series", "Down", "Return", "Down", "Down"], "Return", "watch/EpisodesPage", True, 2),
    ("Options (long OK)", ["nav:movies"], "Return?hold=700", "watch/LibraryPage", True, 1),
    # Ansehen phase 2: Für dich scrolling to its third row (a5/a6: the head gives way), the tab Studios (F5); the tabs are
    # Für dich · Alle · Genres · Studios · Liste since then.
    ("Für dich, lower row", ["nav:series", "Down", "Down"], "Down", "watch/LibraryPage", True, 0),
    ("Alle (overview)", ["nav:movies", "Up*4", "Down", "Right*8", "Left*3"], "Return", "watch/OverviewPage", True, 1),
    ("Genres", ["nav:movies", "Up*4", "Down", "Right*8", "Left*2"], "Return", "watch/GenresPage", True, 1),
    ("Studios", ["nav:movies", "Up*4", "Down", "Right*8", "Left"], "Return", "watch/StudiosPage", True, 1),
    ("Darstellung (panel)", ["nav:movies", "Up*4", "Down", "Right*8", "Left*3", "Return", "Up", "Right*3"], "Return",
     "watch/OverviewPage", True, 2),
    # Another look (Up from the grid: the chosen look's segment, Right the next one: Poster → Liste), then back (the
    # library keeps its look: the second puts it back for the next run).
    ("Look change", ["nav:movies", "Up*4", "Down", "Right*8", "Left*3", "Return", "Up", "Right"], "Return",
     "watch/OverviewPage", True, 1),
    ("Look change back", ["nav:movies", "Up*4", "Down", "Right*8", "Left*3", "Return", "Up", "Left"], "Return",
     "watch/OverviewPage", True, 1),
    # Anfragen (H2, wave 3; the demo's requests with ui.demo): the section (its field has the focus), a row title's whole
    # list, a title's page from Entdecken's second poster (the demo's first is the library's), its request sheet, Meine Anfragen.
    ("Anfragen", [], "nav:requests", "watch/LibraryPage", True, 0),
    ("Request list (row title)", ["nav:requests", "Down"], "Return", "watch/RequestBrowsePage", True, 1),
    ("Request title", ["nav:requests", "Down", "Down", "Right"], "Return", "watch/RequestTitlePage", True, 1),
    # The row keeps its card (Der Nordpfad, after the title's opening): its page, then its „+ Anfragen“.
    ("Request sheet", ["nav:requests", "Down", "Down", "Return"], "Return", "watch/RequestTitlePage", True, 2),
    # The same title's bar: „Trailer“ beside the primary (Android 67da25a; the demo's even titles), bound when the answer came.
    ("Request title, Trailer", ["nav:requests", "Down", "Down", "Return"], "Right", "watch/RequestTitlePage", True, 1),
    ("Meine Anfragen", ["nav:requests", "Up", "Right"], "Return", "watch/LibraryPage", True, 0),
    # Musik starts on Für dich (owner 2026-11-29, variant A): the hero's bar (Up*4, Down*2 reach it from anywhere: the
    # header, its tab, a row), ⛶ „Player“, the output chip and the volume at the end of its row (Right*6: the volume),
    # „Gäste“ left of the tabs.
    ("Musik", [], "nav:music", "music/MusicForYouPage", True, 0),
    ("Album", ["nav:music", "Down"], "Return", "music/TrackListPage", True, 1),
    ("Für dich, lower row", ["nav:music", "Down"], "Down", "music/MusicForYouPage", True, 1),
    ("Audioausgabe", ["nav:music", "Up*4", "Down*2", "Right*6", "Left"], "Return", "music/MusicOutputPage", True, 1),
    ("Volume (sheet)", ["nav:music", "Up*4", "Down*2", "Right*6"], "Return", "music/MusicForYouPage", True, 1),
    ("Gäste (sheet)", ["nav:music", "Up*4", "Down*2", "Right*6", "Up", "Left"], "Return", "music/MusicForYouPage", True, 1),
    ("Music player", ["nav:music", "Up*4", "Down*2", "Right*6", "Left*2"], "Return", "music/MusicPlayerPage", True, 1),
    ("Alben (library)", ["nav:music", "Up*4", "Down", "Right"], "Return", "music/MusicLibraryPage", True, 2),
    ("Spielen", [], "nav:play", "play/ConsolesPage", True, 0),
    # Apps (Android 1f2ae65): the page, a tile's stage, a long OK on a tile (its options sheet).
    ("Apps", [], "nav:apps", "apps/AppsPage", True, 0),
    ("App stage", ["nav:apps"], "Right", "apps/AppsPage", True, 0),
    ("App options (long OK)", ["nav:apps", "Right"], "Return?hold=700", "apps/AppsPage", True, 1),
    ("Zuhause", [], "nav:home", "home/HomePage", True, 0),
    # Zuhause opens on the scenes row (since the scenes came, Tizen 3b51085): the rooms are one Down further.
    ("Room", ["nav:home", "Down"], "Return", "home/RoomPage", True, 1),
    ("Device", ["nav:home", "Down", "Return"], "Return", "home/ControlPage", True, 2),
    # A room's scenes: its last card (Wohnzimmer: the second row's fourth).
    ("Scenes", ["nav:home", "Down", "Return", "Down", "Right*3"], "Return", "home/ScenesPage", True, 2),
    ("Einstellungen", [], "nav:settings", "settings/AreasPage", True, 0),
    ("Category", ["nav:settings"], "Return", "settings/CategoryPage", True, 1),
    ("Choice", ["nav:settings", "Return"], "Return", "settings/ChoicePage", True, 2),
    # The header's tools since the bell (owner 2026-12-04): bell · search · settings · profile; Up from Start's cards
    # reaches the bell. Its list opens over Start (built ahead: the key only binds it); Back closes it.
    ("Benachrichtigungen (panel)", ["home", "Down", "Up"], "Return", "start", True, 1),
    ("Suche", ["home", "Down", "Up", "Right"], "Return", "search/SearchPage", True, 1),
    ("Profil", ["home", "Down", "Up", "Right*3"], "Return", "profile/ProfilePickerPage", True, 1),
    # „Profil hinzufügen“ (owner 2026-12-05): the row's last circle after the demo's three profiles (one more Right leaves
    # for Fokus's header), its sheet built ahead with the picker (the demo's code approves itself after 8 s: the Backs come
    # long before).
    ("Profil hinzufügen (sheet)", ["home", "Down", "Up", "Right*3", "Return", "Right*3"], "Return", "profile/ProfilePickerPage", True, 2),
    # The setup wizard (Android 1f2ae65's rebuilt one), opened from Einstellungen (Allgemein → „Assistent starten“): it is
    # built ahead while Einstellungen shows (Screen.Opens), its steps one per idle moment, so „Los geht's“ (Fernseher) and
    # „Überspringen“ (Quellen, the demo keeps it) make no view in their key's frame either.
    ("Wizard", ["nav:settings"], "nav:wizard", "wizard", True, 0),
    ("Wizard, next step", ["nav:wizard"], "Return", "wizard", True, 0),
    ("Wizard, skip", ["nav:wizard", "Return", "Down*2"], "Return", "wizard", True, 0),
    # The player rests the frame loop: its key frame has the key's own time only.
    ("Video player", ["nav:movies", "Up", "Left"], "Return", "player", False, 1),
    # Last: the console's start sends Navi behind the console's input (the preview's fake), and once more a moment
    # after it came back (the input did not change); what is built ahead goes with it.
    ("Console (HDMI view)", ["nav:play", "Down"], "Return", "play/HdmiPage", False, 0),
    # OK on the picker's focused profile (the one in use, so the run stays deterministic: the demo's kids profile has no
    # login of its own): the picker closes, Start shows. Last: a profile's OK makes the pages follow its account.
    ("Profil, OK", ["home", "Down", "Up", "Right*3", "Return"], "Return", "start", True, 0),
]
# The design Fokus (`ui.design` focus) has views of its own where Klar's paths would miss: its entries replace Klar's for
# the same page (the first entry of a page's group marks where they go). A page comes back with its last focus, so each
# setup first goes up into the header (Up*6) and down again (the view's HeaderDown). Fokus's Musik (Android 1f2ae65's
# FocusMusic*): Down from the header is ⏯; Down again Zuletzt gehört's card (an album; Left from its first card is the
# row's title, then the path's „Home“, which leads to Start), two more its Top-Künstler (the title, then an artist), Up
# from ⏯ the header's section switch (Für dich · Alben · … · Gäste), Right*2 from ⏯ „Player öffnen ›“, Down in the
# player its room line (the player opens on its „Wiedergabe“ tab: Back from the room line's Audioausgabe goes there
# first, so three Backs leave it). Fokus's Zuhause (FocusZuhause*): Up*8 reaches the header's „Zuhause“, then down
# „Favoriten wählen ›“, „Szenen ›“, the scenes' row, „Räume ›“ and the rooms (a row keeps its card: the first time
# Entspannen and Wohnzimmer). Fokus's Start: Down a card, Up its row's title, Up the path's „Home“, then right the
# header's tools bell · search · settings · profile (FOCUS_PATHS). Fokus's Spielen: the consoles' carousel (a step makes no views), Down „Quellen“. Fokus's Ansehen (wave 4d): its
# rows page; a section, a title's details and its episodes are views of their own over it, the Backs leave the stack on
# the rows page (`nav:for_you` pops back to it, `nav:watch` keeps the view on top); no Genres and Studios (Klar's tabs).
FIRST_FOCUS = {
    "watch/": [
        ("Ansehen", [], "nav:watch", "watch/FocusAnsehenPage", True, 0),
        ("Filme (tab)", [], "nav:movies", "watch/FocusAllPage", True, 1),
        ("Film details", ["nav:movies"], "Return", "watch/FocusDetailsPage", True, 2),
        ("Film details, another", ["nav:movies", "Right"], "Return", "watch/FocusDetailsPage", True, 2),
        ("Serien (tab)", [], "nav:series", "watch/FocusAllPage", True, 1),
        ("Series details", ["nav:series"], "Return", "watch/FocusDetailsPage", True, 2),
        # The details' ▶ ☆ …, Right to the chosen chapter (Übersicht), Down to „Folgen ›“.
        ("Episodes", ["nav:series", "Return", "Right*3", "Down"], "Return", "watch/FocusEpisodesPage", True, 3),
        ("Options (long OK)", ["nav:movies"], "Return?hold=700", "watch/FocusAllPage", True, 2),
        # Weiterschauen has the focus, Down reaches Filme, then Serien.
        ("Für dich, lower row", ["nav:for_you", "Down"], "Down", "watch/FocusAnsehenPage", True, 0),
        # The rows' link „Filme ›“ (Up from its row).
        ("Alle (overview)", ["nav:for_you", "Down", "Up"], "Return", "watch/FocusAllPage", True, 1),
        # The header's views tool: Up into the switch (Filme), Right past Serien, Anfragen, Live-TV and the bell.
        ("Darstellung (panel)", ["nav:movies", "Up", "Right*5"], "Return", "watch/FocusAllPage", True, 2),
        # Its first entry „Darstellung“: Right the next look (Poster by genre → Breit: the grid shows), once more (Breit →
        # Liste), then back (Liste → Breit unmeasured, Breit → Poster: the library keeps its look for the next run).
        ("Look change", ["nav:movies", "Up", "Right*5", "Return"], "Right", "watch/FocusAllPage", True, 2),
        ("Look change, another", ["nav:movies", "Up", "Right*5", "Return"], "Right", "watch/FocusAllPage", True, 2),
        # The A–Z bar off and on again (Android bd6c6ca: „A–Z-Leiste“, the panel's fifth row): the grid's gaps only, the
        # same cells (RecyclingGrid.Reshape moves them).
        ("A–Z bar off (panel)", ["nav:movies", "Up", "Right*5", "Return", "Down*4"], "Right", "watch/FocusAllPage", True, 1),
        ("A–Z bar on (panel)", ["nav:movies", "Up", "Right*5", "Return", "Down*4"], "Left", "watch/FocusAllPage", True, 1),
        ("Look change back", ["nav:movies", "Up", "Right*5", "Return", "Left"], "Left", "watch/FocusAllPage", True, 2),
        # The genre row (owner 2026-12-05, Android 5745d5d): the panel's „Genres“ (its ninth row since the A–Z bar's) to „Als Leiste“ (the panel
        # is bound again around it, the row's tabs bound), a genre chosen in the row (Up*6 to the header, Down its chosen
        # tab „Alle“, Right*3 Science-Fiction: the grid in Poster, its pool grown ahead), „Alle“ again (the overview by
        # genre), then back to „Im Menü“ (Up from the content now lands on the row: one Up more to the header).
        ("Genres as a row (panel)", ["nav:movies", "Up", "Right*5", "Return", "Down*8"], "Right", "watch/FocusAllPage", True, 1),
        ("Genre chosen (row)", ["nav:movies", "Up*6", "Down", "Right*3"], "Return", "watch/FocusAllPage", True, 0),
        ("Genre row, Alle", ["nav:movies", "Up*6", "Down", "Left*3"], "Return", "watch/FocusAllPage", True, 0),
        ("Genres in the menu (panel)", ["nav:movies", "Up*6", "Right*5", "Return", "Down*8"], "Left", "watch/FocusAllPage", True, 1),
        ("Anfragen", [], "nav:requests", "watch/FocusRequestsPage", True, 1),
        # Entdecken's first card has the focus: its row's title „Im Trend ›“ is one Up, the tabs two.
        ("Request list (row title)", ["nav:requests", "Up"], "Return", "watch/RequestBrowsePage", True, 2),
        ("Request title", ["nav:requests", "Right"], "Return", "watch/FocusRequestTitlePage", True, 2),
        # The row keeps its card (Der Nordpfad, after the title's opening): its page, then its „+ Anfragen“.
        ("Request sheet", ["nav:requests", "Return"], "Return", "watch/FocusRequestTitlePage", True, 3),
        # The same title's „▶ Trailer“ under the action (Android 67da25a; the demo's even titles), shown when the answer came.
        ("Request title, Trailer", ["nav:requests", "Return"], "Down", "watch/FocusRequestTitlePage", True, 2),
        ("Meine Anfragen", ["nav:requests", "Up", "Up", "Right"], "Return", "watch/FocusRequestsPage", True, 1),
    ],
    # Weiterschauen's first card plays.
    "player": [("Video player", ["nav:for_you"], "Return", "player", False, 1)],
    "music/": [
        ("Musik", [], "nav:music", "music/FocusMusicHomePage", True, 0),
        ("Album", ["nav:music", "Up*6", "Down", "Down"], "Return", "music/FocusAlbumPage", True, 1),
        ("Für dich, lower row", ["nav:music", "Up*6", "Down", "Down"], "Down", "music/FocusMusicHomePage", True, 1),
        ("Artist", ["nav:music", "Up*6", "Down*4"], "Return", "music/FocusArtistPage", True, 1),
        ("Music player", ["nav:music", "Up*6", "Down", "Right*2"], "Return", "music/FocusPlayerPage", True, 1),
        ("Audioausgabe", ["nav:music", "Up*6", "Down", "Right*2", "Return", "Down"], "Return", "music/FocusOutputPage", True, 3),
        ("Alben (section)", ["nav:music", "Up*6", "Down", "Up", "Right"], "Return", "music/FocusMusicGridPage", True, 1),
        ("Gäste (sheet)", ["nav:music", "Up*6", "Down", "Up", "Right*5"], "Return", "music/FocusMusicHomePage", True, 1),
    ],
    "play/": [
        ("Spielen", [], "nav:play", "play/FocusConsolesPage", True, 0),
        ("Carousel step", ["nav:play"], "Right", "play/FocusConsolesPage", True, 0),
        ("Quellen", ["nav:play", "Down"], "Return", "play/FocusSourcesPage", True, 1),
    ],
    "home/": [
        ("Zuhause", [], "nav:home", "home/FocusHomeOverview", True, 0),
        ("Room", ["nav:home", "Up*8", "Down*5"], "Return", "home/FocusRoomPage", True, 1),
        # The room's first device (Wohnzimmer's Deckenlicht): its control page.
        ("Device", ["nav:home", "Up*8", "Down*5", "Return"], "Return", "home/FocusControlPage", True, 2),
        ("Scenes", ["nav:home", "Up*8", "Down*2"], "Return", "home/FocusScenesPage", True, 1),
    ],
}
# Single openings of Klar's list with Fokus's own path (by label; the header's tools are reached from Start's path).
FOCUS_PATHS = {
    "Benachrichtigungen (panel)": ("Benachrichtigungen (panel)", ["home", "Down", "Up", "Up", "Right"], "Return", "start", True, 1),
    "Suche": ("Suche", ["home", "Down", "Up", "Up", "Right*2"], "Return", "search/SearchPage", True, 1),
    "Profil": ("Profil", ["home", "Down", "Up", "Up", "Right*4"], "Return", "profile/ProfilePickerPage", True, 1),
    "Profil hinzufügen (sheet)": ("Profil hinzufügen (sheet)", ["home", "Down", "Up", "Up", "Right*4", "Return", "Down", "Right*3"], "Return",
                                  "profile/ProfilePickerPage", True, 2),
    "Profil, OK": ("Profil, OK", ["home", "Down", "Up", "Up", "Right*4", "Return"], "Return", "start", True, 0),
}
# Start „Vollbild“ (`ui.startStyle` fullscreen, the shared SpotlightStart): Start keeps its focus (its first entry after a
# cold start), the navigation's tabs are one Up from it, and the header's tools follow them at the right: Right*12 stops
# on Profil, bell and search are left of it.
FULLSCREEN_PATHS = {
    "Benachrichtigungen (panel)": ("Benachrichtigungen (panel)", ["home", "Up", "Right*12", "Left*3"], "Return", "start", True, 1),
    "Suche": ("Suche", ["home", "Up", "Right*12", "Left*2"], "Return", "search/SearchPage", True, 1),
    "Profil": ("Profil", ["home", "Up", "Right*12"], "Return", "profile/ProfilePickerPage", True, 1),
    "Profil hinzufügen (sheet)": ("Profil hinzufügen (sheet)", ["home", "Up", "Right*12", "Return", "Right*3"], "Return",
                                  "profile/ProfilePickerPage", True, 2),
    "Profil, OK": ("Profil, OK", ["home", "Up", "Right*12", "Return"], "Return", "start", True, 0),
}


# The full-screen Start's own openings (before the rest): Zuhause's slide (owner 2026-12-05, the last one) from the
# menu — Up from the slide's button is its area's tab, Left*4 Ansehen, Right*3 Apps, Right Zuhause shows its slide.
FULLSCREEN_FIRST = [
    ("Vollbild: Zuhause slide", ["home", "Up", "Left*4", "Right*3"], "Right", "start", True, 0),
]


def first_for(design, start=""):
    """FIRST for [design] and Start's look [start]: Fokus's own views in place of Klar's (FIRST_FOCUS, FOCUS_PATHS), the
    full-screen Start's paths to the header's tools (FULLSCREEN_PATHS), Klar's list otherwise."""
    if design == "focus":
        out, done = [], set()
        for e in FIRST:
            prefix = next((p for p in FIRST_FOCUS if e[3].startswith(p)), None)
            if prefix is None:
                out.append(FOCUS_PATHS.get(e[0], e))
            elif prefix not in done:
                done.add(prefix)
                out.extend(FIRST_FOCUS[prefix])
    else:
        out = list(FIRST)
    if start == "fullscreen":
        out = FULLSCREEN_FIRST + [FULLSCREEN_PATHS.get(e[0], e) for e in out]
    return out


# Config keys the run changes, with the value they have when missing (their defaults), put back at the end.
TOUCHED = {"ui.demo": False, "fairy.enabled": True, "debug.perfOverlay": False, "profiles.ask": True}


class Navi:
    """Navi's developer server on a TV or the preview, and how to restart the app there."""

    def __init__(self, args):
        self.preview = args.target == "preview"
        if self.preview:
            self.port = int(os.environ.get("NAVI_PREVIEW_PORT", "8765"))
            self.host = "127.0.0.1"
        else:
            self.port, self.host = 8765, args.ip
        self.base = f"http://{self.host}:{self.port}"
        self.sdb = os.environ.get("SDB") or os.path.join(ROOT, ".tools/sdb/sdb")

    def call(self, method, path, body=None, timeout=15):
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

    def get(self, path):
        return self.call("GET", path)

    def post(self, path, body=None):
        return self.call("POST", path, body)

    def alive(self):
        try:
            self.get("/diag")
            return True
        except OSError:
            return False

    def front(self):
        """Navi to the front again (after a step that sent it behind)."""
        if self.preview:
            env = dict(os.environ, NAVI_PREVIEW_PORT=str(self.port))
            subprocess.run([os.path.join(ROOT, "scripts/preview.sh"), "launch"], cwd=ROOT, env=env, check=True,
                           stdout=subprocess.DEVNULL)
        else:
            subprocess.run([self.sdb, "-s", f"{self.host}:26101", "shell", "0", "execute", APP_ID], capture_output=True)
        until = time.time() + 15
        while time.time() < until and self.get("/perf").get("ui", {}).get("front") is not True:
            time.sleep(0.5)
        time.sleep(1.5)  # its pages show again, the prebuilder rests a moment

    def restart(self):
        """Ends the app and starts it again (a cold start)."""
        if self.preview:
            env = dict(os.environ, NAVI_PREVIEW_PORT=str(self.port))
            for step in (["stop"], ["start", "--no-build"]):
                subprocess.run([os.path.join(ROOT, "scripts/preview.sh")] + step, cwd=ROOT, env=env, check=True,
                               stdout=subprocess.DEVNULL)
            return
        target = f"{self.host}:26101"
        subprocess.run([self.sdb, "connect", target], check=True, capture_output=True)
        subprocess.run([self.sdb, "-s", target, "shell", "0", "kill", APP_ID], capture_output=True)
        time.sleep(3)  # the TV ends the process and its service connections
        subprocess.run([self.sdb, "-s", target, "shell", "0", "execute", APP_ID], check=True, capture_output=True)


def marks(diag):
    """The cold start's marks in ms since the process started ("first frame @1234 ms")."""
    out = {}
    for m in diag.get("marks", []):
        hit = re.match(r"(.+?) @(\d+) ms$", m)
        if hit:
            name = hit.group(1)
            out.setdefault(name, int(hit.group(2)))
    return out


def wait_started(navi, timeout=90):
    """Polls /diag until Start's first frame and its pages are there; their marks."""
    until = time.time() + timeout
    while time.time() < until:
        try:
            m = marks(navi.get("/diag"))
            if "first frame" in m and "pages built" in m:
                return m
        except OSError:
            pass
        time.sleep(0.5)
    sys.exit("measure: Navi did not start within %d s (%s)" % (timeout, navi.base))


def patch(dotted):
    """{"ui.demo": x} → {"ui": {"demo": x}} (POST /config deep-merges)."""
    out = {}
    for key, value in dotted.items():
        node = out
        parts = key.split(".")
        for p in parts[:-1]:
            node = node.setdefault(p, {})
        node[parts[-1]] = value
    return out


def lookup(config, dotted, default):
    node = config
    for p in dotted.split("."):
        if not isinstance(node, dict) or p not in node:
            return default
        node = node[p]
    return node


def set_config(navi, dotted):
    reply = navi.post("/config", patch(dotted))
    if reply.get("ok") is False or "error" in reply:
        sys.exit("measure: config refused: %s" % reply)


def wait_built(navi, timeout=180):
    """After a cold start: Start up and every page and view built ahead (/perf's ui.prebuilding; a build without it gets
    a fixed 20 s)."""
    until = time.time() + timeout
    while time.time() < until:
        ui = navi.get("/perf").get("ui", {})
        if "prebuilding" not in ui:
            time.sleep(20)
            return
        if not ui["prebuilding"]:
            return
        time.sleep(1)
    sys.exit(f"measure: still building ahead after {timeout} s")


def wait_idle(navi, timeout):
    """Until the prebuilder has nothing queued (at most [timeout] s; a build without /perf's ui.prebuilding: at once)."""
    until = time.time() + timeout
    time.sleep(1.2)  # a key holds the prebuilder for a second: let it see the setup's last key first
    while time.time() < until and navi.get("/perf").get("ui", {}).get("prebuilding"):
        time.sleep(0.5)


def act(navi, action):
    """One setup or opening action: "nav:<screen>", "home", a key name, "Key*n"."""
    if action == "home":
        navi.post("/navigate", {"home": True})
    elif action.startswith("nav:"):
        reply = navi.post("/navigate", {"screen": action[4:]})
        if reply.get("ok") is False:
            return reply.get("error") or "refused"
    else:
        key, _, n = action.partition("*")
        for i in range(int(n or 1)):
            if i:
                time.sleep(0.3)
            navi.post("/key/" + key)
    return None


def first_openings(navi, args, result):
    """Every first opening (FIRST): setup, a quiet moment, /reset, the opening, [tail] s, its key frame."""
    wait_built(navi)
    config = navi.get("/config")
    design = lookup(config, "ui.design", "clear")
    for label, setup, opening, expect, safe, backs in first_for(design, lookup(config, "ui.startStyle", "")):
        if args.only and not any(o.lower() in label.lower() for o in args.only.split(",")):
            continue
        if not safe and not navi.preview:
            result["notes"].append(f"first {label}: skipped on a TV (it plays, switches the input or sends Navi behind)")
            continue
        print(f"first {label} …", file=sys.stderr)
        if navi.get("/perf").get("ui", {}).get("front") is False:
            navi.front()  # a step before sent Navi behind (the console's start steps aside a moment later)
        error = None
        for a in ["home"] + setup:
            error = error or act(navi, a)
            time.sleep(args.key_gap * 2)
        if error:
            result["notes"].append(f"first {label}: skipped ({error})")
            continue
        # A quiet moment: what the setup's pages build ahead (their spares, Einstellungen's wizard) is done first.
        wait_idle(navi, 12)
        time.sleep(args.settle)
        navi.post("/reset")
        error = act(navi, opening)
        time.sleep(args.tail)
        p = navi.get("/perf")
        frames = [k for k in p.get("keyFrames", []) if k["key"] != "navigate start"]
        # A held key's long action is its own frame (App's long OK): that one is the opening.
        k = next((f for f in frames if f["key"] == "long ok"), frames[0] if frames else None)
        page = k and (k.get("page") or ("player" if p.get("ui", {}).get("page") == "player" else None))
        # A design's own view of the same place counts (Fokus: "settings/FocusAreasPage" for "settings/AreasPage").
        area, _, view = expect.partition("/")
        reached = k is not None and ((page or "").startswith(expect) or bool(view) and (page or "").startswith(f"{area}/Focus{view}"))
        if k is not None and not k.get("page"):
            k["page"] = page
        if error or k is None:
            result["notes"].append(f"first {label}: {error or 'no key frame'}")
        elif not reached:
            result["notes"].append(f"first {label}: reached {k.get('page')}, not {expect} (the path changed?)")
        result["first"].append((label, reached, k, p["frames"], p.get("slowUi") or []))
        for _ in range(backs):
            navi.post("/key/XF86Back")
            time.sleep(args.key_gap * 2)
        if navi.get("/perf").get("ui", {}).get("front") is False:
            navi.front()


def step(navi, keys, gap, tail):
    """One measured step: /reset, the keys [gap] s apart, [tail] s for the last frames; the readings and the step's CPU."""
    before = navi.get("/perf")
    navi.post("/reset")
    for i, k in enumerate(keys):
        if i:
            time.sleep(gap)
        navi.post("/key/" + k)
    time.sleep(tail)
    after = navi.get("/perf")
    wall = max(1, after["uptimeMs"] - before["uptimeMs"])
    after["stepMs"] = wall
    after["cpuPercent"] = round(100.0 * (after["cpuMs"] - before["cpuMs"]) / wall) if after["cpuMs"] >= 0 else -1
    return after


def fmt(v, digits=1):
    if v is None or (isinstance(v, (int, float)) and v < 0):
        return "–"
    return f"{v:.{digits}f}" if isinstance(v, float) else str(v)


def mb(kb):
    return "–" if kb is None or kb < 0 else str(kb // 1024)


def memory_cells(p):
    m = p["memory"]
    main = f"PSS {mb(m['pssKb'])}" if m["pssKb"] >= 0 else f"RSS {mb(m['rssKb'])}"
    return [main, mb(m["graphicsKb"]), mb(m["managedKb"]), mb(m["anonKb"]), str(p["ui"]["views"]), str(p["ui"]["windowViews"])]


def run(args):
    navi = Navi(args)
    if not navi.alive():
        sys.exit(f"measure: no answer from {navi.base}/diag (preview: scripts/preview.sh start; TV: developer mode, "
                 "the Mac as developer host, Navi running)")
    started = datetime.datetime.now()
    config = navi.get("/config")
    saved = {k: lookup(config, k, d) for k, d in TOUCHED.items()}
    result = {"target": "preview" if navi.preview else args.ip, "started": started.isoformat(timespec="seconds"),
              "config": saved, "starts": [], "first": [], "steps": [], "memory": [], "notes": []}
    demo = navi.preview or args.demo
    try:
        # The measured state: no overlay (it costs label re-layouts), the fairy on (her frames are the frame source);
        # demo data where asked (the preview has nothing else).
        # No „Wer sieht gerade fern?“ at the cold starts (I1: the demo has three accounts): Start is what is measured.
        base = {"debug.perfOverlay": False, "fairy.enabled": True, "profiles.ask": False}
        if demo:
            base["ui.demo"] = True
        if navi.preview:
            base["setup.done"] = True
        set_config(navi, base)

        runs = 1 if args.first else args.runs
        for i in range(runs):
            print(f"cold start {i + 1}/{runs} …", file=sys.stderr)
            navi.restart()
            result["starts"].append(wait_started(navi))
        time.sleep(args.settle * 3)
        p = navi.get("/perf")
        result["version"] = p.get("version")
        result["memory"].append(("Start after a cold start", p))

        # Fresh pages (the cold start's): their first openings before anything opens them.
        first_openings(navi, args, result)
        navi.post("/navigate", {"home": True})
        time.sleep(args.settle)
        result["memory"].append(("Start after the first openings", navi.get("/perf")))
        if args.first:
            return result
        for label, screen, keys in PAGES:
            print(f"{label} …", file=sys.stderr)
            reply = navi.post("/navigate", {"screen": screen} if screen else {"home": True})
            if reply.get("ok") is False:
                result["notes"].append(f"{label}: skipped ({reply.get('error')})")
                continue
            time.sleep(args.settle)
            p = step(navi, keys, args.key_gap, args.tail)
            result["steps"].append((label, p))
        navi.post("/navigate", {"home": True})
        time.sleep(args.settle * 2)
        result["memory"].append(("Start after every page", navi.get("/perf")))

        play = {"itemId": "demo:movie", "startMs": 0} if demo and not args.play_url else (
            {"url": args.play_url, "title": "Navi measure"} if args.play_url else None)
        if play:
            print("player …", file=sys.stderr)
            navi.post("/play-test", play)
            time.sleep(args.settle * 2)
            if navi.get("/perf")["ui"].get("page") == "player":
                p = step(navi, PLAYER_KEYS, args.key_gap, args.tail)
                result["steps"].append(("Player (overlay, Audio panel)", p))
                result["memory"].append(("Player", p))
            else:
                result["notes"].append("player: did not open (" + json.dumps(play) + ")")
            navi.post("/navigate", {"home": True})
        else:
            result["notes"].append("player: skipped (a TV needs --play-url with a stream it can reach)")
    finally:
        try:
            result["slowUi"] = navi.get("/diag").get("slowUi") or []
        except OSError:
            pass
        set_config(navi, saved)
        navi.post("/navigate", {"home": True})

    return result


def table(rows, head):
    out = ["| " + " | ".join(head) + " |", "|" + "|".join("---" for _ in head) + "|"]
    out += ["| " + " | ".join(r) + " |" for r in rows]
    return "\n".join(out)


def report(r):
    lines = [f"# Navi measurement — {r['target']}, {r['started']}", "",
             f"Navi {r.get('version') or '?'}; config before the run: " + json.dumps(r["config"], ensure_ascii=False), ""]
    if r["starts"]:
        lines += ["## Cold start (ms since the process started, median of %d; min–max)" % len(r["starts"]), ""]
        rows = []
        for name in ("main", "create", "ui built", "pages built", "first frame"):
            vals = [s[name] for s in r["starts"] if name in s]
            if vals:
                rows.append([name, str(int(statistics.median(vals))), f"{min(vals)}–{max(vals)}"])
        lines += [table(rows, ["mark", "median", "range"]), ""]
    if r.get("first"):
        lines += ["## First openings", "",
                  "The key (or developer navigate) that opens a page or a view for the first time, pages fresh from a "
                  "cold start, built ahead in idle time. key ms: the UI thread inside the key; frame: the "
                  "interval of the frame loop that held it (the key's frame); views, labels, texts (label texts set: a "
                  "re-layout each), pictures: made or set in the key's frame (the preview counts them; a TV shows –); "
                  "after: the most of each in one frame after it (bound in steps), the slowest frame after it, and the "
                  "late frames of the step; slow ui: the UI thread's sections over 16 ms in the step by origin (/perf "
                  "slowUi: a post's or step's method, a key, a config listener, a cache answer, a prebuild step).", ""]
        rows = []
        for label, reached, k, f, slow in r["first"]:
            top = "; ".join(f"{s['origin']} {s['maxMs']:.0f}" for s in slow[:2]) or "–"
            if k is None:
                rows.append([label, "–"] + ["–"] * 10 + [top])
                continue
            w, a = k.get("work") or {}, k.get("maxAfter") or {}
            rows.append([label + ("" if reached else " (missed)"), k.get("page") or "–", fmt(k["ms"]), fmt(k["frameMs"]),
                         fmt(w.get("views")), fmt(w.get("labels")), fmt(w.get("texts")), fmt(w.get("pictures")),
                         "/".join(fmt(a.get(x)) for x in ("views", "labels", "texts", "pictures")),
                         fmt(k["maxFrameAfter"]), str(f["late"]), fmt(f["max"]), top])
        lines += [table(rows, ["opening", "reached", "key ms", "frame", "views", "labels", "texts", "pictures",
                               "after v/l/t/p", "after frame", "late", "max frame", "slow ui (ms)"]), ""]
    lines += ["## Frames and keys per page", "",
              "Frames: intervals of Navi's frame loop (the fairy's; late = over 1.5 × the wanted 20/40 ms). Keys: the UI "
              "thread's time for each key (App.HandleKey). CPU: the process during the step (100 % = one core).", ""]
    rows = []
    for label, p in r["steps"]:
        f, k = p["frames"], p["keys"]
        fps = f["n"] * 1000.0 / p["stepMs"]
        rows.append([label, str(f["n"]), f"{fps:.0f}", str(f["late"]), fmt(f["p50"]), fmt(f["p90"]), fmt(f["p99"]),
                     fmt(f["max"]), str(k["n"]), fmt(k["p50"]), fmt(k["max"]), fmt(p["cpuPercent"]),
                     str(p["ui"]["views"])])
    lines += [table(rows, ["page", "frames", "fps", "late", "p50", "p90", "p99", "max", "keys", "key p50",
                           "key max", "CPU %", "views"]), ""]
    lines += ["## Memory (MB)", "", "Source: " + ", ".join(sorted({p["memory"]["source"] for _, p in r["memory"]})) +
              " (smaps = PSS, status = RSS, process = .NET's working set). Graphics: the GPU's and display buffers' "
              "mappings (smaps only).", ""]
    rows = [[label] + memory_cells(p) for label, p in r["memory"]]
    lines += [table(rows, ["when", "PSS/RSS", "graphics", ".NET", "anonymous", "page views", "window views"]), ""]
    for label, p in r["memory"]:
        pages = p["ui"].get("pageViews") or {}
        if pages:
            top = sorted(pages.items(), key=lambda kv: -kv[1])
            lines += [f"Views per built page, {label}: " + ", ".join(f"{k} {v}" for k, v in top), ""]
    devices = {}
    for _, p in r["memory"]:
        devices.update(p["memory"].get("devices") or {})
    if devices:
        lines += ["Device mappings (PSS kB, last reading): " + ", ".join(f"{k} {v}" for k, v in sorted(devices.items())), ""]
    if r.get("slowUi"):
        lines += ["## Slow UI-thread sections (the whole run, /diag slowUi)", "",
                  "Sections of main-thread work over 16 ms by origin: how often, the longest, all together.", ""]
        lines += [table([[s["origin"], str(s["n"]), fmt(float(s["maxMs"])), fmt(float(s["totalMs"]), 0)] for s in r["slowUi"]],
                        ["origin", "n", "max ms", "total ms"]), ""]
    if r["notes"]:
        lines += ["## Notes", ""] + ["- " + n for n in r["notes"]] + [""]
    return "\n".join(lines)


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    sub = ap.add_subparsers(dest="target", required=True)
    for name in ("preview", "tv"):
        s = sub.add_parser(name)
        if name == "tv":
            s.add_argument("ip", help="the TV's address (developer mode, this Mac as developer host)")
            s.add_argument("--demo", action="store_true", help="demo data instead of the TV's own services")
            s.add_argument("--play-url", help="a stream the TV can reach for the player's step")
        s.add_argument("--runs", type=int, default=3 if name == "preview" else 5, help="cold starts")
        s.add_argument("--key-gap", type=float, default=0.3, help="seconds between keys (scripts/preview.sh: 0.3)")
        s.add_argument("--settle", type=float, default=1.5 if name == "preview" else 2.5,
                       help="seconds after opening a page before its step")
        s.add_argument("--tail", type=float, default=1.5, help="seconds after the last key of a step")
        s.add_argument("--first", action="store_true", help="only the first openings (one cold start)")
        s.add_argument("--only", help="with --first: only the openings whose label contains one of these (comma-separated)")
        s.add_argument("--out", default=os.path.join(ROOT, "build/measure"))
    args = ap.parse_args()
    if args.target == "preview":
        args.demo, args.play_url = True, None
    result = run(args)
    text = report(result)
    os.makedirs(args.out, exist_ok=True)
    stem = os.path.join(args.out, "%s-%s" % ("preview" if args.target == "preview" else args.ip,
                                              datetime.datetime.now().strftime("%Y%m%d-%H%M%S")))
    with open(stem + ".md", "w", encoding="utf-8") as f:
        f.write(text + "\n")
    with open(stem + ".json", "w", encoding="utf-8") as f:
        json.dump(result, f, ensure_ascii=False, indent=1)
    print(text)
    print(f"\nwritten: {stem}.md, {stem}.json", file=sys.stderr)


if __name__ == "__main__":
    main()
