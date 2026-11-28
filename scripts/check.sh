#!/usr/bin/env bash
# Every change's definition of done (docs/port-plan.md 0.4), on the Mac, no TV: the texts and the design in sync with
# the Android app, the custom shaders compiled as GLSL ES 1.00 (WebGL in headless Chrome), the Release build of the TV
# app (tpk), the Mac preview's build (its stand-in checked against API 5), Navi.Core's checks and the API's checks
# (≈ 2 min). One line per step; stops at the first failure with the end of its log. Never contacts a TV or the box.
#   scripts/check.sh [path/to/NaviAndroidTV]
# Without the Android checkout (none given and no NaviAndroidTV next to the main checkout, e.g. another household's
# Mac) the texts and design steps are skipped, and without Google Chrome the shaders step; each says so.
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/env.sh
TMP="${TMPDIR:-/tmp}"
LOGS="$(mktemp -d "${TMP%/}/navi-check.XXXXXX")"

step() { # name, then the command; prints the log's last line as the result
  local name="$1"; shift
  if "$@" >"$LOGS/$name.log" 2>&1; then
    printf '%-10s ok    %s\n' "$name" "$(grep -v '^[[:space:]]*$' "$LOGS/$name.log" | tail -1)"
  else
    printf '%-10s FAILED\n' "$name"
    tail -30 "$LOGS/$name.log" | sed 's/^/  /'
    echo "  (log: $LOGS/$name.log)"
    exit 1
  fi
}

tpk() { (cd src/Navi && dotnet build -c Release -nologo -v quiet) && ls src/Navi/bin/Release/tizen50/*.tpk; }

skip() { printf '%-10s skip  %s\n' "$1" "$2"; }

# The tools' own default: NaviAndroidTV next to the main checkout (a worktree's git common dir names the main one).
main="$(dirname "$(git rev-parse --path-format=absolute --git-common-dir 2>/dev/null || echo "$PWD/.git")")"
if [ -n "${1:-}" ] || [ -d "$(dirname "$main")/NaviAndroidTV/app/src/main/assets/i18n" ]; then
  step i18n python3 -I tools/i18n_sync.py --check ${1:+"$1"}
  step design python3 -I tools/design_sync.py --check ${1:+"$1"}
else
  skip i18n "no NaviAndroidTV next to this checkout: the texts are checked against the Android app's"
  skip design "no NaviAndroidTV next to this checkout: the design is checked against the Android app's"
fi
if [ -x "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome" ]; then
  step glsl python3 -I tools/glsl_check.py
else
  skip glsl "no Google Chrome: the shaders are compiled in its WebGL"
fi
step build tpk
step preview scripts/preview.sh build
step CoreCheck dotnet run --project tests/CoreCheck -c Release
step ApiCheck dotnet run --project tests/ApiCheck -c Release
rm -rf "$LOGS"
