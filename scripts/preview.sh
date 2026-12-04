#!/usr/bin/env bash
# The Tizen UI app (src/Navi, unchanged) on this Mac, without a TV: tools/preview builds it for .NET 8 against a stand-in
# for TizenFX API 5 and runs it on 127.0.0.1:8765, so tools/shot.py and the /key route work as against a TV.
#   scripts/preview.sh start [--fresh] [--no-build]   build, start in the background, wait until /diag answers
#                                                     (--fresh: empty data and cache folders first)
#   scripts/preview.sh stop | status | log
#   scripts/preview.sh shot <out.png>                 a screenshot through tools/shot.py
#   scripts/preview.sh key <name>…                    DALi key names (Left Right Up Down Return XF86Back Escape …) or
#                                                     left/right/up/down/ok/back; longok = OK held 0.7 s (a long OK);
#                                                     <name>?hold=<ms> holds any key; 0.3 s apart
#   scripts/preview.sh launch | away                  Navi to the front again (as from Smart Hub) | another app in front
#   scripts/preview.sh build                          build and check the stand-in against API 5 (tools/preview/SurfaceCheck)
# The app's folder is build/preview/apps/ch.pburkhalter.navi (git-ignored): res/ links to src/Navi/res, data/ and cache/
# are the preview's own and start empty (nothing configured; never put tokens there). The process runs in a macOS
# sandbox that allows network connections to this Mac only: configured service addresses and the
# TVs stay out of reach whatever a key press starts. System language: NAVI_PREVIEW_LOCALE (default de_DE). Port:
# NAVI_PREVIEW_PORT (default 8765), so previews of several worktrees can run at once (give it to every command).
# Time of day: NAVI_CLOCK given to start pins Navi's clock (the greeting and the header's clock), e.g. NAVI_CLOCK=21:30 like
# the Android reference shots, or an ISO date-time (Navi.Core's Util/Clock); the app inherits the environment. A design
# switch (Einstellungen → Aussehen) ends Navi with exit code 75 and the preview starts it again, as the TV's service does.
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/env.sh

OUT=build/preview
BIN="$OUT/bin"
PIDFILE="$OUT/preview.pid"
LOG="$OUT/preview.log"
APP="$OUT/apps/ch.pburkhalter.navi"
PORT="${NAVI_PREVIEW_PORT:-8765}"
export NAVI_PREVIEW_PORT="$PORT"
URL=http://127.0.0.1:$PORT
# The preview's own developer token (git-ignored; the build carries its SHA-256, tools/devtoken.py reads it).
TOKEN="$OUT/dev_token"
dcurl() { navi_dev_curl "$TOKEN" "$@"; }
API5="$(sed -n 's:.*<TizenNetPackageVersion>\(.*\)</TizenNetPackageVersion>.*:\1:p' src/Navi/Navi.csproj)"
REF="$NUGET_PACKAGES/tizen.net.api5/$API5/ref/netstandard2.0"
# Loopback only: everything else on the network is refused inside the process (sandbox-exec ships with macOS).
SANDBOX='(version 1)(allow default)(deny network-outbound (remote ip "*:*"))(allow network-outbound (remote ip "localhost:*"))'

pid() { [ -f "$PIDFILE" ] && kill -0 "$(cat "$PIDFILE")" 2>/dev/null && cat "$PIDFILE"; }

QUIET=(-nologo -v q "-clp:ErrorsOnly;NoSummary")

build() {
  dotnet build tools/preview/Preview.csproj -c Release -o "$BIN" "${QUIET[@]}" -p:NaviDevTokenHash="$(navi_dev_hash "$TOKEN")"
  # The TV build restores the API 5 reference assemblies; restore them here when it never ran.
  [ -d "$REF" ] || (cd src/Navi && dotnet restore -v q >/dev/null)
  dotnet build tools/preview/SurfaceCheck -c Release -o "$OUT/surfacecheck" "${QUIET[@]}"
  dotnet "$OUT/surfacecheck/SurfaceCheck.dll" "$BIN/Navi.Preview.Tizen.dll" "$REF"
}

stop() {
  local p; p="$(pid)" || return 0
  kill -TERM "$p"   # the app pauses and terminates (writes ui.json), like the TV's task manager
  for _ in $(seq 50); do kill -0 "$p" 2>/dev/null || break; sleep 0.1; done
  kill -0 "$p" 2>/dev/null && kill -KILL "$p"
  rm -f "$PIDFILE"
  echo "preview: stopped"
}

start() {
  local fresh= nobuild=
  for a in "$@"; do case "$a" in --fresh) fresh=1 ;; --no-build) nobuild=1 ;; *) echo "start: unknown option $a" >&2; exit 2 ;; esac; done
  stop
  if dcurl -s -m 1 -o /dev/null "$URL/diag"; then echo "preview: something else answers on $URL" >&2; exit 1; fi
  command -v sandbox-exec >/dev/null || { echo "preview: sandbox-exec (macOS) is missing; refusing to run without the network sandbox" >&2; exit 1; }
  [ -n "$nobuild" ] || build
  [ -z "$fresh" ] || rm -rf "$APP/data" "$APP/cache"
  mkdir -p "$OUT"
  : >"$LOG"
  rm -f "$PIDFILE"
  HOME="$DOTNET_CLI_HOME" nohup "$0" _run >/dev/null 2>&1 &
  for _ in $(seq 50); do [ -s "$PIDFILE" ] && break; sleep 0.1; done
  for _ in $(seq 150); do
    if dcurl -s -m 1 -o /dev/null "$URL/diag"; then echo "preview: running on $URL (pid $(cat "$PIDFILE"), log $LOG)"; return; fi
    kill -0 "$(cat "$PIDFILE")" 2>/dev/null || { tail -20 "$LOG" >&2; echo "preview: the app ended" >&2; exit 1; }
    sleep 0.2
  done
  echo "preview: no answer on $URL after 30 s (log $LOG)" >&2
  exit 1
}

# The app in the sandbox, started again when it ends with 75: it asked its background service to start it once it has
# ended (a design switch; the service is not part of the preview, so this loop plays it). Any other end stops the loop.
run() {
  local rc
  while :; do
    sandbox-exec -p "$SANDBOX" "$DOTNET_ROOT/dotnet" "$BIN/Navi.dll" >>"$LOG" 2>&1 &
    echo $! >"$PIDFILE"
    rc=0
    wait $! || rc=$?
    [ "$rc" = 75 ] || break
    echo "preview: started again (Navi asked its service for it)" >>"$LOG"
  done
}

running() { pid >/dev/null ||{ echo "preview: not running (scripts/preview.sh start)" >&2; exit 1; }; }

key() {
  running
  local first=1
  for k in "$@"; do
    case "$k" in
      left) k=Left ;; right) k=Right ;; up) k=Up ;; down) k=Down ;; ok) k=Return ;; back) k=XF86Back ;; longok) k='Return?hold=700' ;;
    esac
    [ -n "$first" ] || sleep 0.3
    first=
    dcurl -s -m 5 -X POST "$URL/key/$k" >/dev/null && echo "key $k"
    # A held key goes up in the app after its time: the next key waits for that.
    case "$k" in *'?hold='*) local ms="${k##*hold=}"; sleep "$((ms / 1000)).$(printf '%03d' $((ms % 1000)))" ;; esac
  done
}

cmd="${1:-}"
[ $# -gt 0 ] && shift
case "$cmd" in
  build) build ;;
  start) start "$@" ;;
  _run) run ;;
  stop) stop ;;
  status) if p="$(pid)"; then echo "preview: running (pid $p)"; dcurl -s -m 5 "$URL/diag"; echo; else echo "preview: not running"; fi ;;
  shot) running; [ $# -eq 1 ] || { echo "usage: scripts/preview.sh shot <out.png>" >&2; exit 2; }; python3 -I tools/shot.py "127.0.0.1:$PORT" "$1" ;;
  key) [ $# -gt 0 ] || { echo "usage: scripts/preview.sh key <name>…" >&2; exit 2; }; key "$@" ;;
  launch) running; kill -USR1 "$(pid)"; echo "preview: launched (Navi to the front)" ;;
  away) running; kill -USR2 "$(pid)"; echo "preview: another app in front (Navi pauses)" ;;
  log) tail -n 60 -f "$LOG" ;;
  *) sed -n '2,15p' "$0" | sed 's/^# \{0,1\}//'; exit 2 ;;
esac
