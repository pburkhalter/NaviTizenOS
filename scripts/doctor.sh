#!/usr/bin/env bash
# What is still missing before scripts/deploy.sh works on this Mac and this household's TV, in plain words: the tools
# (scripts/setup.sh), the Samsung certificate (scripts/cert.sh), the TV (reachable, developer mode on with this Mac as
# host, sdb, its device ID in the certificate) and, once installed, Navi's own answers. One line per check: "ok", "todo"
# (with what to do) or "note". Changes nothing; never prints a password, a token or a whole device ID.
#   scripts/doctor.sh [tv-ip]          the TV: the argument, else $NAVI_TV, else TV= in ~/.config/navi-tizen/tv.env
# Exit code 0 when nothing is left to do, 1 otherwise. It talks to the TV only (its info API on 8001, sdb on 26101,
# Navi's 8765 and 8770), never to another device or service.
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/env.sh

TODO=0
ok() { printf 'ok     %s\n' "$*"; }
todo() { printf 'todo   %s\n' "$*"; TODO=$((TODO + 1)); }
note() { printf 'note   %s\n' "$*"; }
mask() { printf '%s… (%s chars)' "${1:0:4}" "${#1}"; }
# The device IDs a distributor certificate holds, one per line (from -text: macOS's LibreSSL has no x509 -ext).
cert_duids() { openssl x509 -in "$1" -noout -text 2>/dev/null | grep -o 'URN:tizen:deviceid=[^,[:space:]]*' | sed 's/^URN:tizen:deviceid=//'; }

# ---- this Mac
DOTNET_WANT="$(sed -n 's/^DOTNET_VERSION=\([0-9.]*\).*/\1/p' scripts/setup.sh)"
have="$("$DOTNET_ROOT/dotnet" --version 2>/dev/null || true)"
if [ "$have" = "$DOTNET_WANT" ]; then ok ".NET SDK $have in .tools/"; else todo ".NET SDK $DOTNET_WANT missing in .tools/: scripts/setup.sh"; fi
if [ ! -x "$SDB" ]; then
  todo "sdb (Samsung's device bridge) missing in .tools/: scripts/setup.sh"
elif [ "$(uname -m)" = arm64 ] && ! /usr/bin/arch -x86_64 /usr/bin/true 2>/dev/null; then
  todo "sdb needs Rosetta 2 on this Mac: softwareupdate --install-rosetta --agree-to-license"
else
  ok "sdb $("$SDB" version 2>/dev/null | head -1)"
fi
if python3 -I -c 'import ssl, json' 2>/dev/null; then ok "python3 $(python3 -I -c 'import platform; print(platform.python_version())')"
else todo "python3 missing (the certificate and setup tools need it): xcode-select --install"; fi
command -v openssl >/dev/null && ok "openssl ($(openssl version 2>/dev/null | cut -d' ' -f1-2))" || todo "openssl missing: xcode-select --install"
[ -d "/Applications/Google Chrome.app" ] || note "no Google Chrome: only the Mac preview's screenshots and the asset tools need it"
MACIPS="$(ifconfig 2>/dev/null | awk '/inet / && $2 != "127.0.0.1" {print $2}' | tr '\n' ' ' | sed 's/ $//')"
note "this Mac's address: ${MACIPS:-none} (the TV's developer mode needs it as Host PC IP)"

# ---- the Samsung certificate
CERT="$NAVI_CERT"
if [ -f "$CERT/author.p12" ] && [ -f "$CERT/distributor.p12" ] && [ -f "$CERT/signing.env" ]; then
  if grep -q '^AuthorPass=.' "$CERT/signing.env" && grep -q '^DistributorPass=.' "$CERT/signing.env"; then
    ok "Samsung certificate in $CERT"
  else
    todo "$CERT/signing.env lacks AuthorPass= or DistributorPass=: restore it from the backup made with the certificate"
  fi
  for f in author.p12 distributor.p12 signing.env; do
    m="$(stat -f %Lp "$CERT/$f" 2>/dev/null)"
    [ "$m" = 600 ] || todo "$CERT/$f is readable by others (mode $m): chmod 600 $CERT/$f"
  done
  if [ -f "$CERT/distributor.crt" ]; then
    until="$(openssl x509 -in "$CERT/distributor.crt" -noout -enddate 2>/dev/null | cut -d= -f2)"
    if openssl x509 -in "$CERT/distributor.crt" -noout -checkend 0 >/dev/null 2>&1; then ok "distributor certificate valid until $until"
    else todo "the distributor certificate expired ($until): scripts/cert.sh (docs/setup.md → Certificate)"; fi
  fi
else
  todo "no Samsung certificate in $CERT yet: scripts/cert.sh <tv-ip> (a Samsung account login in this Mac's browser)"
fi

# ---- the TV
TV="$(navi_tv "${1:-}")"
if [ -z "$TV" ]; then
  todo "which TV? echo TV=<the TV's IP> > $CERT/tv.env (mkdir -p -m 700 $CERT first), or scripts/doctor.sh <tv-ip>"
  echo "$TODO to do"; exit 1
fi
[ -n "${1:-}${NAVI_TV:-}" ] || ok "TV $TV (from $CERT/tv.env)"
INFO="$(curl -s -m 4 "http://$TV:8001/api/v2/" 2>/dev/null || true)"
if [ -z "$INFO" ]; then
  todo "the TV does not answer at $TV (port 8001): is it switched on (not standby), in this network, and is $TV its address?"
else
  # The TV's own info API (no login): model, developer mode and the host it trusts.
  read -r MODEL YEAR DEVMODE DEVIP < <(printf '%s' "$INFO" | python3 -I -c '
import json, re, sys
d = json.loads("".join(c for c in sys.stdin.read() if c >= " ")).get("device", {})
m = re.match(r"(\d\d)_", d.get("model", ""))
print(d.get("modelName") or "?", ("20" + m.group(1)) if m else "?", d.get("developerMode") or "0", d.get("developerIP") or "-")' 2>/dev/null || echo "? ? ? ?")
  if [ "$MODEL" = "?" ] && [ "$DEVMODE" = "?" ]; then
    todo "something at $TV:8001 answers, but not like a Samsung TV: check the address"
  else
    case "$YEAR" in
      \?) ok "Samsung TV $MODEL" ;;
      *) if [ "$YEAR" -ge 2019 ]; then ok "Samsung TV $MODEL (model year $YEAR)"
         else todo "Samsung TV $MODEL is from $YEAR: Navi needs a 2019 or newer TV (Tizen 5.0)"; fi ;;
    esac
    if [ "$DEVMODE" != 1 ]; then
      todo "developer mode is off on the TV: Apps, then 1 2 3 4 5 on the remote, Developer mode On, Host PC IP ${MACIPS%% *}, restart the TV (docs/setup.md)"
    elif [ -n "$MACIPS" ] && ! printf ' %s ' "$MACIPS" | grep -q " $DEVIP "; then
      todo "the TV's developer mode trusts $DEVIP, this Mac is ${MACIPS}: Apps, 1 2 3 4 5, Host PC IP ${MACIPS%% *}, restart the TV"
    else
      ok "developer mode on, this Mac ($DEVIP) is the TV's host"
    fi
  fi
fi

if [ -x "$SDB" ] && [ -n "$INFO" ]; then
  if "$SDB" connect "$TV:26101" 2>&1 | grep -qi "connected to"; then
    ok "sdb reaches the TV ($TV:26101)"
    DUID="$("$SDB" -s "$TV:26101" shell 0 getduid 2>/dev/null | tr -d '\r' | grep -v '^[[:space:]]*$' | tail -1 | tr -d '[:space:]')"
    if [ -z "$DUID" ]; then
      note "the TV did not tell its device ID (sdb shell 0 getduid)"
    elif [ -f "$CERT/distributor.crt" ]; then
      if cert_duids "$CERT/distributor.crt" | grep -Fxq "$DUID"; then
        ok "the certificate holds this TV's device ID $(mask "$DUID")"
      else
        todo "the certificate does not hold this TV's device ID $(mask "$DUID") yet: scripts/cert.sh $TV"
      fi
    elif [ -f "$CERT/distributor.p12" ]; then
      note "no $CERT/distributor.crt: cannot tell whether the certificate holds this TV"
    fi
  else
    todo "sdb cannot connect to $TV:26101: developer mode with this Mac as host, then restart the TV"
  fi
fi

# ---- Navi on the TV (after scripts/deploy.sh)
if [ -n "$INFO" ]; then
  # The developer server answers only this Mac's developer token (made by deploy.sh, built into the TV's Navi).
  code="$(navi_dev_curl "$NAVI_DEV_TOKEN" -s -m 4 -o /dev/null -w '%{http_code}' "http://$TV:8765/diag" 2>/dev/null || true)"
  if [ "$code" = 200 ]; then ok "Navi runs on the TV (developer server :8765)"
  elif [ ! -s "$NAVI_DEV_TOKEN" ]; then
    note "this Mac has no developer token yet ($NAVI_DEV_TOKEN): scripts/deploy.sh makes it and builds it into Navi"
  elif [ "$code" = 401 ]; then
    note "Navi on the TV carries another Mac's developer token: scripts/deploy.sh from this Mac"
  else note "Navi does not answer on :8765 (not installed, not open, or a build without a developer token): scripts/deploy.sh"; fi
  health="$(curl -sk -m 4 "https://$TV:8770/api/v1/health" 2>/dev/null || true)"
  if [ -n "$health" ]; then ok "Navi's API and phone page answer (https://$TV:8770)"
  else note "Navi's API (https://$TV:8770) does not answer yet: it starts with Navi"; fi
fi

if [ "$TODO" -eq 0 ]; then echo "nothing to do"; else echo "$TODO to do"; fi
[ "$TODO" -eq 0 ]
