#!/usr/bin/env python3
"""The Android app's texts for the Tizen app (owner rule: shared keys have identical wording; Android's wins).

src/Navi/res/i18n/<lang>.json is generated from every Android bundle (app, core, each plugin), sorted, minus the
platform-only and later keys in EXCLUDED; never edit it by hand. Tizen's own keys live in <lang>.tizen.json, which
both loaders read after it (src/Navi/I18n.cs, Navi.Core's TextBundle); a package adds a key there in sorted position,
in every language.

    python3 -I tools/i18n_sync.py [path/to/NaviAndroidTV]           write the generated files
    python3 -I tools/i18n_sync.py --check [path/to/NaviAndroidTV]   exit 1 on drift and say what differs

--check also checks the .tizen.json files (same keys and placeholders in every language, sorted, no key Android
defines too), that no generated or Tizen key is one src/ never names (a key counts as used where its text or a prefix
of it ending in "." appears as a string literal: an unused Android key goes into EXCLUDED) and that every literal key
of a T("…") call in src/ exists in every language. The Android checkout
defaults to NaviAndroidTV next to the main checkout (from a worktree in ../NaviTizenOS-wt/<id> too).
"""
import argparse, glob, json, os, re, subprocess, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
I18N = os.path.join(ROOT, "src/Navi/res/i18n")

# Android keys the Tizen app does not get. A pattern ending in "." is a prefix, any other is one exact key.
EXCLUDED = [
    # The overview panel's old chips „Genre: Alle ›“ / „Jahr: Alle ›“: since F1 (Ansehen phase 2) rows on both apps; the
    # keys stay in Android's files unused.
    ("filter.genre", "unused"),
    ("filter.year", "unused"),
    # The tailnet flavour's Tailscale plugin and its rows: later on Tizen (P32 after spike S2).
    ("tailscale.", "later"),
    ("settings.tunnel.", "later"),
    ("wizard.tunnel.", "later"),
    # The bell's „Fernzugang getrennt“ (a Tunnel's problem): with the Tailscale plugin.
    ("notify.problem.remote", "later"),
    ("notify.area.remote", "later"),
    # The Swisscom plugin's texts about the box's own app; on a TV the plugin plays in Wingo TV or blue TV (own keys).
    ("swisscomtv.description", "box"),
    ("swisscomtv.status.no_app", "box"),
    ("swisscomtv.error.no_app", "box"),
    # HDMI-CEC and the box shell (adb on the box itself, its "Allow USB debugging?" prompt and network debugging).
    ("cec.", "box"),
    ("box.shell_unavailable", "box"),
    ("box.debugging_off", "box"),
    ("box.not_allowed", "box"),
    # The Menu key service: on a Samsung TV the Home key belongs to Smart Hub.
    ("keys.", "box"),
    ("settings.menu_key", "box"),
    ("settings.menu_key.sub", "box"),
    # The box's own rows and wizard steps: power-on (Tizen: App Booting in the manifest), home app, box permission.
    ("settings.power_on", "box"),
    ("settings.home_app", "box"),
    ("settings.home_app_sub", "box"),
    ("settings.section.box", "box"),
    ("wizard.box.", "box"),
    # Android's own settings screens.
    ("settings.section.android", "android"),
    ("settings.setup.android_settings", "android"),
    ("settings.setup.developer_options", "android"),
    # HWUI's redrawn areas and overdraw through the box shell: DALi on API 5 has neither.
    ("settings.debug.dirty", "android"),
    ("settings.debug.dirty_sub", "android"),
    ("settings.debug.overdraw", "android"),
    ("settings.debug.overdraw_sub", "android"),
    ("settings.debug.needs_shell", "android"),
    ("debug.perf.damage", "android"),  # the performance overlay's redrawn share (Tizen shows a key's cost there)
    # The Kotlin standard library in Open Source: Android ships it, the tpk does not (its .NET parts are the TV's).
    ("settings.licenses.kotlin", "android"),
    # Sideloading Navi on another Android TV through Downloader: Samsung TVs install from the store or developer mode.
    # The box's own words where the TV has none: its foreground service's notification, the Moonfin player choice and
    # the apps it needs, the box's Spotify app and the box's own Spotify player „Navi“, the TV's address typed in (on a
    # TV it is the TV itself), the box's HDMI input in the wizard, Android's relaunch after a language change (an app
    # cannot relaunch itself on Tizen: a note instead), the menu-key test's yes/no, Java's heap in the overlay.
    ("api.notification", "box"),
    ("settings.watch.player", "box"),
    ("settings.watch.player.", "box"),
    ("error.no_app", "box"),
    ("player.no_app", "box"),
    ("spotify.error.box_app_missing", "box"),
    ("spotify.error.no_device", "box"),
    ("music.output_navi", "box"),
    ("samsungtv.field.host_hint", "box"),
    ("samsungtv.setup.no_host", "box"),
    ("samsungtv.setup.no_host_hint", "box"),
    ("wizard.tv.box_input", "box"),
    ("settings.restart_now", "android"),
    ("common.yes", "box"),
    ("common.no", "box"),
    ("debug.perf.heap", "android"),
    # Android's security patch level in Einstellungen → System (Android d24b38f): Tizen has none to show.
    ("settings.info.patch", "android"),
    # Android's Google Play build (d5f0b20): the wizard's „Beispiele ansehen“ for a reviewer, the samples' playback note
    # and the privacy policy's row; Navi on a Samsung TV is a developer-mode install (no store build). Its sideload build
    # shows „Beispielinhalte“ while ui.demo is on, and so does Tizen (settings.demo stays).
    ("wizard.welcome.demo", "android: Play build"),
    ("player.error.demo", "android: Play build"),
    ("settings.info.privacy", "android: Play build"),
    # Android 4b24952's self-update of the sideload build from its GitHub releases (Einstellungen → System → Updates, the
    # download and the package installer's prompt): a Samsung TV app cannot install a package; Navi comes through
    # developer mode (scripts/deploy.sh).
    ("settings.update", "android: sideload updater"),
    ("settings.update.", "android: sideload updater"),
    ("update.", "android: sideload updater"),
    # The player's old device choice (its sentence and the devices' kinds): Android's Audioausgabe (a8030a7) shows neither.
    ("music.output_text", "android"),
    ("music.device_tv", "android"),
    ("music.device_speaker", "android"),
    ("music.device_phone", "android"),
    ("music.device_computer", "android"),
    # A Tizen key with the TV's own words replaces the box's (<key>_tv or its Tizen name in .tizen.json).
    ("net.unknown_host", "tv-key"),                  # net.unknown_host_tv: is the TV on the network (not the box)
    ("player.error.format", "tv-key"),               # player.error.format_tv
    ("settings.text.general", "tv-key"),             # settings.text.general_tv
    ("settings.text.system", "tv-key"),              # settings.text.system_tv
    ("settings.text.watch", "tv-key"),               # settings.text.watch_tv (no player choice)
    ("settings.outside.rest_on", "tv-key"),          # settings.outside.rest_on_tv (no Samsung app reads the API)
    ("settings.outside.rest_off", "tv-key"),         # settings.outside.rest_off_tv
    ("spotify.error.box_app_silent", "tv-key"),      # spotify.error.tv_app_silent
    ("spotify.phone.box_app", "tv-key"),             # spotify.phone.tv_app
    ("spotify.phone.box_device", "tv-key"),          # spotify.phone.tv_device
    ("spotify.setup.connected_hint", "tv-key"),      # spotify.setup.connected_hint_tv
    ("web.music.intro", "tv-key"),                   # web.music.intro_tv
    ("wizard.tv.other", "tv-key"),                   # wizard.tv.other_tv
    ("wizard.tv.no_pairing_hint", "tv-key"),         # wizard.tv.no_pairing_hint_tv
    # Android's features after 2026-11-29 (Android f542272) that later waves port ("later wave: …" = pending: a key of
    # such a group is generated as soon as code in src/ names it; drop the group once its feature is complete). Wave 0b brought the designs as data (Navi.Core's Designs with their names `design.*`, Theme's
    # modes). The second design Fokus (docs/designs.md in Android): its pages, the path header, Einstellungen →
    # Aussehen's Design and Helligkeit with the fairy's own section, Fokus's search groups and Apps row.
    ("focus.", "later wave: Fokus"),
    ("path.", "later wave: Fokus"),
    ("settings.design.", "later wave: Fokus"),
    ("settings.section.design", "later wave: Fokus"),
    ("settings.section.fairy", "later wave: Fokus"),
    ("search.group.", "later wave: Fokus"),
    # Start in full screen (`ui.startStyle` fullscreen: recently used content on full-screen artwork).
    ("start.fullscreen.", "later wave: Vollbild"),
    ("settings.start_style.fullscreen", "later wave: Vollbild"),
    ("settings.start_style.fullscreen_sub", "later wave: Vollbild"),
    # Start's cards per section (Filme, Serien, a scene), their order page, the greeting with the profile's name and the
    # name set on the phone page.
    ("start.card.home.start_scene", "later wave: Start cards"),
    ("start.card.movies.new", "later wave: Start cards"),
    ("start.card.movies.resume", "later wave: Start cards"),
    ("start.card.section.open", "later wave: Start cards"),
    ("start.card.section.resume", "later wave: Start cards"),
    ("start.card.series.new", "later wave: Start cards"),
    ("start.card.series.next", "later wave: Start cards"),
    ("start.greeting.morning_name", "later wave: Start cards"),
    ("start.greeting.day_name", "later wave: Start cards"),
    ("start.greeting.evening_name", "later wave: Start cards"),
    ("start.greeting.night_name", "later wave: Start cards"),
    ("settings.start_cards.", "later wave: Start cards"),
    ("web.profiles.name_format", "later wave: Start cards"),
    ("web.profiles.name_hint", "later wave: Start cards"),
    ("web.profiles.name_label", "later wave: Start cards"),
    ("web.profiles.name_reset", "later wave: Start cards"),
    ("web.profiles.name_save", "later wave: Start cards"),
    ("web.profiles.name_saved", "later wave: Start cards"),
    # Musik's Für dich (its rows, the resume card, the music library's lines in the demo and Spotify's).
    ("music.for_you", "later wave: Musik Für dich"),
    ("music.player_short", "later wave: Musik Für dich"),
    ("music.play", "later wave: Musik Für dich"),
    ("music.pause", "later wave: Musik Für dich"),
    ("music.paused", "later wave: Musik Für dich"),
    ("music.recent", "later wave: Musik Für dich"),
    ("music.last_played", "later wave: Musik Für dich"),
    ("music.continue_at", "later wave: Musik Für dich"),
    ("music.continue_with", "later wave: Musik Für dich"),
    ("music.resume", "later wave: Musik Für dich"),
    ("music.open_album", "later wave: Musik Für dich"),
    ("music.open_playlist", "later wave: Musik Für dich"),
    ("music.open_artist", "later wave: Musik Für dich"),
    ("music.top_artists", "later wave: Musik Für dich"),
    ("music.volume", "later wave: Musik Für dich"),
    ("spotify.album_by", "later wave: Musik Für dich"),
    ("spotify.playlist_count", "later wave: Musik Für dich"),
    ("demo.music.album_line", "later wave: Musik Für dich"),
    ("demo.music.playlist_line", "later wave: Musik Für dich"),
    # Musik's Audioausgabe: the household's speakers, their states and groups.
    ("music.output.", "later wave: Audioausgabe"),
    ("music.state.", "later wave: Audioausgabe"),
    ("music.group.", "later wave: Audioausgabe"),
    ("music.speaker_and", "later wave: Audioausgabe"),
    ("demo.music.phone", "later wave: Audioausgabe"),
    ("demo.home.speaker.", "later wave: Audioausgabe"),
    # Musik's Gäste: the guests' Wi-Fi and music from their phones.
    ("music.guests", "later wave: Gäste"),
    ("music.guests.", "later wave: Gäste"),
    ("web.guests.", "later wave: Gäste"),
    ("music.volume_up", "later wave: Gäste"),
    ("music.volume_down", "later wave: Gäste"),
    ("action.close", "later wave: Gäste"),
    # Seerr and Ansehen's Anfragen (the plugin, its pages and sheets, the problem's note from the phone, the API).
    ("seerr.", "later wave: Seerr/Anfragen"),
    ("requests.", "later wave: Seerr/Anfragen"),
    ("api.requests.", "later wave: Seerr/Anfragen"),
    ("demo.requests.", "later wave: Seerr/Anfragen"),
    ("nav.requests.subtitle", "later wave: Seerr/Anfragen"),
    ("watch.tab.requests", "later wave: Seerr/Anfragen"),
    ("settings.areas.no_requests", "later wave: Seerr/Anfragen"),
    ("search.not_in_library", "later wave: Seerr/Anfragen"),
    ("phone.note.", "later wave: Seerr/Anfragen"),
    ("web.note.", "later wave: Seerr/Anfragen"),
    ("web.tv.note", "later wave: Seerr/Anfragen"),
    ("web.tv.scan_note", "later wave: Seerr/Anfragen"),
    # Android 1f2ae65 (2026-12-04): the rebuilt setup wizard with discovery, the phone page as one flow, the bell, Apps as
    # a page of its own. Pending like the groups above; until a wave ports its feature, an Android key it removed that the
    # TV app still names lives in <lang>.tizen.json (dropped with the old code).
    ("wizard.", "later wave: setup wizard (Android 1f2ae65)"),
    ("samsungtv.discovery.", "later wave: setup wizard (Android 1f2ae65)"),
    ("jellyfin.discovery.", "later wave: setup wizard (Android 1f2ae65)"),
    ("homeassistant.discovery.", "later wave: setup wizard (Android 1f2ae65)"),
    ("web.", "later wave: phone page (Android 1f2ae65)"),
    ("notify.", "later wave: the bell (Android 1f2ae65)"),
    # The Apps page is ported (its keys come as the code names them); the full-screen Start's „Alle Apps ›“ and
    # „Ebenfalls zuletzt“ wait for that page.
    ("apps.", "later wave: Apps page (Android 1f2ae65)"),
    ("nav.apps", "later wave: Apps page (Android 1f2ae65)"),
    ("nav.apps.", "later wave: Apps page (Android 1f2ae65)"),
    ("settings.apps.", "later wave: Apps page (Android 1f2ae65)"),
    # App-Info opens Android's settings page of an app; a Samsung TV has none an app can open.
    ("apps.info", "Android: an app's system settings page"),
    ("apps.info_hint", "Android: an app's system settings page"),
    # Omni: the page an agent or the API brings to the front.
    ("omni.", "later wave: Omni"),
    # Klar's refinements: the player's menu bar, end time and resume question, Spielen's recent row, Apps without a
    # choice, the wizard's short step line.
    ("player.bar.resume", "later wave: Klar refinements"),
    ("player.menu.tracks", "later wave: Klar refinements"),
    ("player.menu.options", "later wave: Klar refinements"),
    ("player.ends_at", "later wave: Klar refinements"),
    ("player.resume.continue_at", "later wave: Klar refinements"),
    ("player.resume.episode", "later wave: Klar refinements"),
    ("player.resume.season", "later wave: Klar refinements"),
    ("play.recent", "later wave: Klar refinements"),
    ("play.ok_starts", "later wave: Klar refinements"),
]

PLACEHOLDER = re.compile(r"\{[0-9]+\}")
# A literal key in T("area.name") or Strings.T("area.name", …); keys always have a dot ("watch.tab." + x is a prefix).
CODE_KEY = re.compile(r'\bT\(\s*"([a-z0-9_]+(?:\.[a-z0-9_]+)+)"')
LITERAL = re.compile(r'"([a-z0-9_]+(?:\.[a-z0-9_]+)*\.?)"')


def android_default():
    """NaviAndroidTV next to the main checkout of this repo (a worktree's git common dir names the main one)."""
    try:
        common = subprocess.run(["git", "-C", ROOT, "rev-parse", "--path-format=absolute", "--git-common-dir"],
                                capture_output=True, text=True, check=True).stdout.strip()
        main = os.path.dirname(common)
    except (OSError, subprocess.CalledProcessError):
        main = ROOT
    return os.path.join(os.path.dirname(main), "NaviAndroidTV")


PENDING = "later wave"


def matches(key, p):
    return key.startswith(p) if p.endswith(".") else key == p


def used(key, literals):
    """A key is used where its name or a prefix of it ending in "." is a string literal in src/."""
    parts = key.split(".")
    return key in literals or any(".".join(parts[:i]) + "." in literals for i in range(1, len(parts)))


def excluded(key, literals):
    """Left out of <lang>.json: a platform group always; a pending group ("later wave: …") only while no code names the
    key, so a wave's keys arrive as its code uses them and the rest of the group stays out (nothing ships unread)."""
    reasons = [r for p, r in EXCLUDED if matches(key, p)]
    if any(not r.startswith(PENDING) for r in reasons):
        return True
    return bool(reasons) and not used(key, literals)


def bundles(android, lang):
    """Android's load order: the app bundle, then each module's (core and the plugins; a later one wins)."""
    app = os.path.join(android, "app/src/main/assets/i18n", lang + ".json")
    modules = sorted(glob.glob(os.path.join(android, "core/src/main/assets/i18n/*", lang + ".json"))
                     + glob.glob(os.path.join(android, "plugins/*/src/main/assets/i18n/*", lang + ".json")),
                     key=lambda f: os.path.basename(os.path.dirname(f)))
    return [app] + modules


def read(path):
    with open(path, encoding="utf-8") as f:
        d = json.load(f)
    if not isinstance(d, dict) or not all(isinstance(v, str) for v in d.values()):
        raise SystemExit(f"{path}: not a flat object of texts")
    return d


def android_texts(android, lang, problems):
    out, origin = {}, {}
    for path in bundles(android, lang):
        for k, v in read(path).items():
            if k in out and out[k] != v:
                problems.append(f"Android defines {k} twice with different texts ({origin[k]}, {path})")
            out[k], origin[k] = v, path
    return out


def dump(d):
    return json.dumps(d, ensure_ascii=False, indent=2, sort_keys=True) + "\n"


def placeholders(s):
    return sorted(PLACEHOLDER.findall(s))


def code_literals():
    """Every string literal's text in src/**/*.cs (a .tizen.json key is used where its name or a prefix of it is one)."""
    found = set()
    for path in glob.glob(os.path.join(ROOT, "src/**/*.cs"), recursive=True):
        with open(path, encoding="utf-8") as f:
            found.update(LITERAL.findall(f.read()))
    return found


def code_keys():
    keys = {}
    for path in glob.glob(os.path.join(ROOT, "src/**/*.cs"), recursive=True):
        with open(path, encoding="utf-8") as f:
            for n, line in enumerate(f, 1):
                for m in CODE_KEY.finditer(line):
                    keys.setdefault(m.group(1), f"{os.path.relpath(path, ROOT)}:{n}")
    return keys


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("android", nargs="?", default=None, help="NaviAndroidTV checkout")
    ap.add_argument("--check", action="store_true", help="compare instead of writing; exit 1 on any difference")
    args = ap.parse_args()
    android = os.path.abspath(args.android or android_default())
    if not os.path.isdir(os.path.join(android, "app/src/main/assets/i18n")):
        raise SystemExit(f"no Android checkout at {android} (pass its path)")

    langs = sorted(os.path.basename(f)[:-5] for f in glob.glob(os.path.join(android, "app/src/main/assets/i18n/*.json")))
    problems, notes, merged, sources = [], [], {}, {}
    literals = code_literals()
    for lang in langs:
        source = sources[lang] = android_texts(android, lang, problems)
        generated = {k: v for k, v in source.items() if not excluded(k, literals)}
        path = os.path.join(I18N, lang + ".json")
        text = dump(generated)
        old = open(path, encoding="utf-8").read() if os.path.exists(path) else None
        if old != text:
            if args.check:
                was = json.loads(old) if old else {}
                added = sorted(set(generated) - set(was))
                gone = sorted(set(was) - set(generated))
                changed = sorted(k for k in set(was) & set(generated) if was[k] != generated[k])
                problems.append(f"{lang}.json is not Android's: {len(added)} new, {len(gone)} gone, {len(changed)} changed"
                                + "".join(f"\n    {s} {k}" for s, ks in (("+", added), ("-", gone), ("~", changed))
                                          for k in ks[:8])
                                + "\n    (run python3 -I tools/i18n_sync.py)")
            else:
                with open(path, "w", encoding="utf-8") as f:
                    f.write(text)
                notes.append(f"wrote {os.path.relpath(path, ROOT)}")
        own_path = os.path.join(I18N, lang + ".tizen.json")
        own = read(own_path) if os.path.exists(own_path) else {}
        if list(own) != sorted(own):
            problems.append(f"{lang}.tizen.json: keys not sorted")
        for k in sorted(set(own) & set(source)):
            problems.append(f"{lang}.tizen.json: {k} is Android's key too (drop it; a Tizen meaning gets its own key)")
        merged[lang] = (generated, own)

    base = "en" if "en" in langs else langs[0]
    for p, _ in EXCLUDED:
        if not any(k.startswith(p) if p.endswith(".") else k == p for k in sources[base]):
            notes.append(f"exclusion {p} matches no Android key any more (drop it)")

    for lang in langs:
        for part, name in ((0, ".json"), (1, ".tizen.json")):
            a, b = merged[base][part], merged[lang][part]
            for k in sorted(set(a) ^ set(b)):
                problems.append(f"{lang}{name}: {k} {'missing' if k in a else 'not in ' + base + name}")
            for k in sorted(set(a) & set(b)):
                if placeholders(a[k]) != placeholders(b[k]):
                    problems.append(f"{lang}{name}: placeholders of {k} differ from {base}")

    def unused(key):
        return not used(key, literals)

    for key in merged[base][1]:
        if unused(key):
            problems.append(f"{base}.tizen.json: {key} is used nowhere in src/ (drop it in every language)")
    # A generated key the TV app never names ships Android's words for nothing (often the box's: „Ist die Box im Netz?“).
    for key in merged[base][0]:
        if unused(key):
            problems.append(f"{base}.json: Android's {key} is used nowhere in src/ (add it to EXCLUDED with its reason, "
                            "or give the TV its own key)")

    for key, where in sorted(code_keys().items()):
        for lang in langs:
            generated, own = merged[lang]
            if key not in generated and key not in own:
                problems.append(f"{where}: T(\"{key}\") has no {lang} text")

    for n in notes:
        print(n)
    for p in problems:
        print("i18n: " + p, file=sys.stderr)
    generated, own = merged[base]
    total, kept = len(sources[base]), len(generated)
    print(f"i18n: {len(generated) + len(own)} keys per language ({kept} of Android's {total}, {total - kept} excluded; "
          f"{len(own)} Tizen-only){'' if problems else ', in sync' if args.check else ''}")
    sys.exit(1 if problems else 0)


main()
