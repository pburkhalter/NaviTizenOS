#!/usr/bin/env bash
# Build Navi for Tizen (with this Mac's developer token: scripts/env.sh), sign it with the Samsung certificate, install
# it on a TV in developer mode, start it and print the measurements from the app's diagnostics server.
#   scripts/deploy.sh [tv-ip]          the TV: the argument, else $NAVI_TV, else TV= in ~/.config/navi-tizen/tv.env
# The certificate lives outside the repo in ~/.config/navi-tizen (author.p12, distributor.p12, signing.env with
# AuthorPass= and DistributorPass=, mode 600; scripts/cert.sh makes it); see docs/setup.md.
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/env.sh   # .NET, NuGet and sdb from .tools/ (scripts/setup.sh); NAVI_CERT, navi_tv
TV="$(navi_tv "${1:-}")"
if [ -z "$TV" ]; then
  echo "deploy: which TV? scripts/deploy.sh <tv-ip>, or TV=<tv-ip> in $NAVI_CERT/tv.env (docs/setup.md)" >&2
  exit 2
fi
CERT="$NAVI_CERT"

# Navi's developer server answers only this Mac's token; the build carries its SHA-256 (made once, never printed).
args=(-p:NaviDevTokenHash="$(navi_dev_hash "$NAVI_DEV_TOKEN")")
if [ -f "$CERT/author.p12" ] && [ -f "$CERT/distributor.p12" ] && [ -f "$CERT/signing.env" ]; then
  set -a; . "$CERT/signing.env"; set +a   # MSBuild reads AuthorPass / DistributorPass from the environment
  args+=(-p:AuthorPath="$CERT/author.p12" -p:DistributorPath="$CERT/distributor.p12")
else
  echo "deploy: no Samsung certificate in $CERT: SDK test signature (accepted by the Q60R in developer mode)" >&2
fi
(cd src/Navi && dotnet build -c Release -nologo -v q "${args[@]}")
VERSION="$(sed -n 's/.*package="ch.pburkhalter.navi" version="\([0-9.]*\)".*/\1/p' src/Navi/tizen-manifest.xml)"
TPK="src/Navi/bin/Release/tizen50/ch.pburkhalter.navi-$VERSION.tpk"
[ -f "$TPK" ] || { echo "deploy: $TPK not built" >&2; exit 1; }
echo "package: $TPK ($(du -h "$TPK" | cut -f1))"

# Samsung TVs run sdb with the secure protocol: `sdb install` is refused; push into the SDK tool folder and use the
# TV's own installer instead (as Tizen Studio does). The Q60R in developer mode accepts the SDK test signature.
S=(-s "$TV:26101")
TMP=/home/owner/share/tmp/sdk_tools/tmp
"$SDB" connect "$TV:26101" >/dev/null
"$SDB" "${S[@]}" shell 0 kill ch.pburkhalter.navi >/dev/null 2>&1 || true
"$SDB" "${S[@]}" push "$TPK" "$TMP/navi.tpk" >/dev/null
"$SDB" "${S[@]}" shell 0 vd_appinstall ch.pburkhalter.navi "$TMP/navi.tpk" | tr -d '\r' | grep -E "completed|fail|error|cmd_ret"
"$SDB" "${S[@]}" shell 0 execute ch.pburkhalter.navi | tr -d '\r' | tail -1
sleep 6
navi_dev_curl "$NAVI_DEV_TOKEN" -s -m 5 "http://$TV:8765/diag" | python3 -m json.tool || echo "diagnostics server not reachable (listening may be blocked)"
# The background service's API (started by the UI on launch; self-signed certificate, so -k only for this health check).
curl -sk -m 5 "https://$TV:8770/api/v1/health" || echo "API (service, :8770) not reachable yet"
echo
