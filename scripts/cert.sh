#!/usr/bin/env bash
# The Samsung certificate for this household's TVs, made by tools/samsung_cert.py (no Tizen Studio): reads the TV's
# device ID (DUID) over sdb and asks Samsung's certificate service for an author and a distributor certificate that
# hold it. The person logs in with their Samsung account in this Mac's browser (the page opens by itself; Samsung's
# page hands the login back to this Mac on localhost:4794). The files go to ~/.config/navi-tizen (mode 600):
# author.p12, distributor.p12, signing.env (their passwords), the certificates' public parts, duids.txt.
#   scripts/cert.sh [tv-ip]            the TV: the argument, else $NAVI_TV, else TV= in ~/.config/navi-tizen/tv.env
# Another TV later, or the distributor certificate expired (about a year): run it again. The author certificate stays
# (every update of Navi must be signed with the same one); the distributor certificate is made again with every TV the
# current one holds plus the new one.
# Needs the TV in developer mode with this Mac as host (scripts/doctor.sh). Prints no password, token or whole DUID.
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/env.sh
CERT="$NAVI_CERT"
TV="$(navi_tv "${1:-}")"
[ -n "$TV" ] || { echo "cert: which TV? scripts/cert.sh <tv-ip>, or TV=<tv-ip> in $CERT/tv.env" >&2; exit 2; }
[ -x "$SDB" ] || { echo "cert: sdb missing: scripts/setup.sh" >&2; exit 1; }
mask() { printf '%s… (%s chars)' "${1:0:4}" "${#1}"; }
# The device IDs a distributor certificate holds, one per line (from -text: macOS's LibreSSL has no x509 -ext).
cert_duids() { openssl x509 -in "$1" -noout -text 2>/dev/null | grep -o 'URN:tizen:deviceid=[^,[:space:]]*' | sed 's/^URN:tizen:deviceid=//'; }

"$SDB" connect "$TV:26101" 2>&1 | grep -qi "connected to" || {
  echo "cert: sdb cannot reach $TV:26101: developer mode on with this Mac as host, then restart the TV (scripts/doctor.sh)" >&2
  exit 1
}
DUID="$("$SDB" -s "$TV:26101" shell 0 getduid 2>/dev/null | tr -d '\r' | grep -v '^[[:space:]]*$' | tail -1 | tr -d '[:space:]')"
[[ "$DUID" =~ ^[A-Za-z0-9#.:=-]{4,128}$ ]] || { echo "cert: the TV did not tell a device ID (sdb shell 0 getduid)" >&2; exit 1; }
echo "cert: TV $TV, device ID $(mask "$DUID")"

mkdir -p "$CERT" && chmod 700 "$CERT"
mode=()
if [ -f "$CERT/distributor.p12" ]; then
  [ -f "$CERT/distributor.crt" ] || {
    echo "cert: $CERT/distributor.p12 exists without distributor.crt: cannot tell which TVs it holds. Put every TV's" \
      "DUID into $CERT/duids.txt and run tools/samsung_cert.py --distributor-only --duids-file $CERT/duids.txt --open" >&2
    exit 1
  }
  if ! openssl x509 -in "$CERT/distributor.crt" -noout -checkend 0 >/dev/null 2>&1; then
    echo "cert: the distributor certificate expired: a new one for every TV it holds"
  elif cert_duids "$CERT/distributor.crt" | grep -Fxq "$DUID"; then
    echo "cert: the certificate in $CERT holds this TV already; nothing to do"
    exit 0
  fi
fi
if [ -f "$CERT/author.p12" ]; then
  mode=(--distributor-only)   # keep the author: a new one would mean uninstalling Navi on every TV first
  echo "cert: keeping the author certificate; a new distributor certificate for every TV it holds plus this one"
fi

# Every TV of the current distributor certificate, the ones listed before and this one (one per line, mode 600).
(umask 077
 { [ -f "$CERT/distributor.crt" ] && cert_duids "$CERT/distributor.crt"
   [ -f "$CERT/duids.txt" ] && grep -v '^[[:space:]]*$' "$CERT/duids.txt"
   echo "$DUID"; } | awk '!seen[$0]++' > "$CERT/duids.txt.new")
mv "$CERT/duids.txt.new" "$CERT/duids.txt"
echo "cert: $(grep -c . "$CERT/duids.txt") TV(s) in $CERT/duids.txt"
echo "cert: now log in with the Samsung account in the browser that opens (free account: account.samsung.com)"
python3 -I tools/samsung_cert.py --duids-file "$CERT/duids.txt" --out "$CERT" --open ${mode[@]+"${mode[@]}"}
echo "cert: back up $CERT (author.p12 and signing.env above all) in a password manager: updates need the same author"
