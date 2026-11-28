"""The developer token Navi's developer server (the UI app's :8765) asks of every request, as the header
X-Navi-Dev-Token (Navi.Core's DevAccess). scripts/deploy.sh makes it once per Mac in ~/.config/navi-tizen/dev_token
(NAVI_TIZEN_CERT moves that folder) and builds its SHA-256 into the TV's Navi; the Mac preview has its own in
build/preview/dev_token. NAVI_DEV_TOKEN_FILE names another file. The token is read from the file only, never printed.

The tools load this file with importlib (they run as `python3 -I`):
    headers = devtoken.headers("192.168.1.20")  # {"X-Navi-Dev-Token": "…"} or {} without a token file
"""
import os
import urllib.parse

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
HEADER = "X-Navi-Dev-Token"
LOOPBACK = ("127.0.0.1", "localhost", "::1")


def host_of(target):
    """The host of an address ("192.168.1.20", "127.0.0.1:8799", "http://[::1]:8765/diag")."""
    t = target if "//" in target else "//" + target
    return (urllib.parse.urlsplit(t).hostname or "").lower()


def token_file(target):
    f = os.environ.get("NAVI_DEV_TOKEN_FILE")
    if f:
        return f
    if host_of(target) in LOOPBACK:
        return os.path.join(ROOT, "build", "preview", "dev_token")
    cert = os.environ.get("NAVI_TIZEN_CERT") or os.path.join(os.path.expanduser("~"), ".config", "navi-tizen")
    return os.path.join(cert, "dev_token")


def headers(target):
    try:
        with open(token_file(target), encoding="ascii") as f:
            token = "".join(f.read().split())
    except (OSError, UnicodeDecodeError):
        return {}
    return {HEADER: token} if token else {}
