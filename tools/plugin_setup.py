#!/usr/bin/env python3
"""Navi's services on a TV, set up from this Mac the way the phone page does it (for agents and scripts).

Talks only to Navi's developer server on the TV, http://<TV>:8765, which answers only the Mac the TV's developer mode
trusts (and the Mac preview on loopback): GET /plugins, GET /plugin/<id> (with the phone page's steps),
POST /plugin/<id> {"input":{"key","value"}} (exactly a phone page field: an address is checked, a new address drops
the service's tokens, a login value logs in) and POST /plugin/<id>/check (read-only).

Secret values (a field or step the service marks secret: Home Assistant's token, PlayStation's NPSSO) are never taken
from the command line, where they would end up in a shell history or an agent's transcript: they come from a file or
the clipboard (copied in the browser just before) and are never printed. Login addresses (Spotify's
…/callback/spotify?code=…, Nintendo's npf…://auth#session_token_code=…) may come from the clipboard too.

  python3 -I tools/plugin_setup.py status                    every service: ready, or what it still needs
  python3 -I tools/plugin_setup.py show spotify              one service's steps: links to open, values to copy, fields
  python3 -I tools/plugin_setup.py set jellyfin url http://192.168.1.5:8096
  python3 -I tools/plugin_setup.py set homeassistant token --clipboard
  python3 -I tools/plugin_setup.py set psn npsso --file ~/Downloads/npsso.json
  python3 -I tools/plugin_setup.py check homeassistant       a read-only connection check

The TV: --tv HOST[:PORT], else $NAVI_TV, else TV= in ~/.config/navi-tizen/tv.env ($NAVI_TIZEN_CERT moves the folder);
port 8765. The Mac preview: --tv 127.0.0.1:<NAVI_PREVIEW_PORT> (its sandbox keeps the services off the network).
"""

import argparse
import importlib.util
import json
import os
import re
import subprocess
import sys
import urllib.error
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# The developer server's token (tools/devtoken.py; the tools run as `python3 -I`, so it is loaded by its path).
_spec = importlib.util.spec_from_file_location("devtoken", os.path.join(ROOT, "tools", "devtoken.py"))
devtoken = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(devtoken)


class Fail(Exception):
    pass


def default_tv():
    if os.environ.get("NAVI_TV"):
        return os.environ["NAVI_TV"]
    folder = os.environ.get("NAVI_TIZEN_CERT") or os.path.expanduser("~/.config/navi-tizen")
    tv = None
    try:
        with open(os.path.join(folder, "tv.env")) as f:
            for line in f:
                m = re.match(r"\s*TV\s*=\s*['\"]?([^'\"\s]+)", line)
                if m:
                    tv = m.group(1)
    except OSError:
        pass
    return tv


def base_url(tv):
    if not tv:
        raise Fail("which TV? --tv <ip>, or TV=<ip> in ~/.config/navi-tizen/tv.env")
    if not re.fullmatch(r"[0-9.]+(:\d+)?|\[[0-9a-fA-F:]+\](:\d+)?|localhost(:\d+)?", tv):
        raise Fail(f"--tv {tv!r}: an IP address (Navi's developer server answers IP addresses only)")
    return "http://" + (tv if re.search(r"(\]|^[0-9.]+|^localhost):\d+$", tv) else tv + ":8765")


def call(base, method, path, body=None, timeout=45):
    data = None if body is None else json.dumps(body).encode()
    head = dict(devtoken.headers(base), **({"Content-Type": "application/json"} if data else {}))
    req = urllib.request.Request(base + path, data=data, method=method, headers=head)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return json.loads(r.read().decode("utf-8", "replace") or "{}")
    except urllib.error.HTTPError as e:
        try:
            msg = json.loads(e.read().decode("utf-8", "replace")).get("error") or f"HTTP {e.code}"
        except ValueError:
            msg = f"HTTP {e.code}"
        if e.code == 403:
            msg += " (the TV's developer mode must name this Mac as Host PC IP: scripts/doctor.sh)"
        elif e.code == 401:
            msg += " (Navi on the TV carries no or another Mac's developer token: scripts/deploy.sh from this Mac)"
        raise Fail(msg)
    except (urllib.error.URLError, OSError) as e:
        reason = getattr(e, "reason", e)
        raise Fail(f"Navi does not answer at {base} ({reason}): is Navi open on the TV? (scripts/deploy.sh, scripts/doctor.sh)")


def secret_keys(plugin):
    keys = {f["key"] for f in plugin.get("fields", []) if f.get("secret")}
    keys |= {s["key"] for s in plugin.get("steps", []) if s.get("type") == "input" and s.get("secret")}
    return keys


def input_keys(plugin):
    keys = [f["key"] for f in plugin.get("fields", [])]
    keys += [s["key"] for s in plugin.get("steps", []) if s.get("type") == "input" and s["key"] not in keys]
    return keys


def line(p):
    mark = "ready" if p.get("ready") else "todo "
    secrets = ", ".join(f"{k} {'set' if v else 'missing'}" for k, v in (p.get("secrets") or {}).items())
    return f"{mark}  {p['id']:<14} {p.get('status') or ''}" + (f"   [{secrets}]" if secrets else "")


def show(p):
    print(line(p))
    if p.get("description"):
        print(f"       {p['description']}")
    for s in p.get("steps", []):
        t = s.get("type")
        if t in ("text", "done"):
            print(f"  {'✓ ' if t == 'done' else ''}{s.get('text', '')}")
        elif t == "link":
            print(f"  → {s.get('label')}: {s.get('url')}")
        elif t == "copy":
            print(f"  ⧉ {s.get('label')}: {s.get('value')}")
        elif t == "input":
            print(f"  ✎ {s.get('label')}  (set {p['id']} {s.get('key')}" + (" --clipboard: secret)" if s.get("secret") else ")")
                  + (f"  {s.get('hint')}" if s.get("hint") else ""))
        elif t == "action":
            print(f"  ▶ {s.get('label')}  (on the phone page)")
    if p.get("stepsError"):
        print(f"  (steps: {p['stepsError']})")


def read_value(args, secret):
    sources = [x for x in (args.value is not None, args.file is not None, args.clipboard) if x]
    if len(sources) != 1:
        raise Fail("give the value once: as the argument, --file PATH or --clipboard")
    if args.value is not None:
        if secret:
            raise Fail(f"'{args.key}' is secret: --clipboard or --file PATH (never on the command line)")
        return args.value
    if args.file is not None:
        try:
            with open(os.path.expanduser(args.file), encoding="utf-8") as f:
                v = f.read()
        except OSError as e:
            raise Fail(f"cannot read {args.file}: {e.strerror}")
    else:
        try:
            v = subprocess.run(["pbpaste"], capture_output=True, check=True).stdout.decode("utf-8", "replace")
        except (OSError, subprocess.CalledProcessError):
            raise Fail("cannot read the clipboard (pbpaste, macOS)")
    v = v.strip()
    if not v:
        raise Fail("the value is empty (copy it first)")
    return v


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--tv", default=None, help="the TV's IP[:port] (default $NAVI_TV or tv.env; port 8765)")
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("status", help="every service, ready or not")
    for name in ("show", "check"):
        sub.add_parser(name).add_argument("plugin")
    s = sub.add_parser("set", help="one value, as the phone page's field")
    s.add_argument("plugin")
    s.add_argument("key")
    s.add_argument("value", nargs="?")
    s.add_argument("--file", help="read the value from this file")
    s.add_argument("--clipboard", action="store_true", help="read the value from the clipboard")
    args = ap.parse_args()
    try:
        base = base_url(args.tv or default_tv())
        if args.cmd == "status":
            for p in call(base, "GET", "/plugins").get("plugins", []):
                print(line(p))
        elif args.cmd == "show":
            show(call(base, "GET", f"/plugin/{args.plugin}"))
        elif args.cmd == "check":
            r = call(base, "POST", f"/plugin/{args.plugin}/check", {})
            print(f"{args.plugin}: {r.get('check') or r.get('error')}")
            return 0 if r.get("ok") else 1
        else:
            p = call(base, "GET", f"/plugin/{args.plugin}")
            keys = input_keys(p)
            if args.key not in keys:
                raise Fail(f"{args.plugin} has no field '{args.key}' now (fields and inputs: {', '.join(keys) or 'none'})")
            value = read_value(args, args.key in secret_keys(p))
            r = call(base, "POST", f"/plugin/{args.plugin}", {"input": {"key": args.key, "value": value}})
            del value
            if r.get("input"):
                print(f"{args.plugin}: {r['input']}")
            print(line(r.get("plugin") or {"id": args.plugin}))
            return 0 if r.get("ok") else 1
        return 0
    except Fail as e:
        print(f"plugin_setup: {e}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
