# Sourced by the other scripts (and by hand: `. scripts/env.sh`): every tool of this repo lives in .tools/
# (git-ignored), nothing goes into the home folder. Set up with scripts/setup.sh.
NAVI_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]:-$0}")/.." && pwd)"
NAVI_TOOLS="$NAVI_ROOT/.tools"
export DOTNET_ROOT="$NAVI_TOOLS/dotnet"
export DOTNET_CLI_HOME="$NAVI_TOOLS/home"          # .NET's own settings and first-run marker
export NUGET_PACKAGES="$NAVI_TOOLS/nuget/packages"  # Tizen.NET.Sdk and the other NuGet packages
export NUGET_HTTP_CACHE_PATH="$NAVI_TOOLS/nuget/http-cache"
export NUGET_PLUGINS_CACHE_PATH="$NAVI_TOOLS/nuget/plugins-cache"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false MSBUILDDISABLENODEREUSE=1
export PATH="$DOTNET_ROOT:$PATH"
export SDB="${SDB:-$NAVI_TOOLS/sdb/sdb}"
# NuGet keeps its user config under $HOME/.nuget whatever else is set: dotnet sees .tools/home as its home.
dotnet() { HOME="$DOTNET_CLI_HOME" "$DOTNET_ROOT/dotnet" "$@"; }
# Outside the repo on purpose (docs/setup.md): the Samsung certificate (author.p12, distributor.p12, signing.env) and
# this household's TV (tv.env: one line TV=<the TV's IP address>).
NAVI_CERT="${NAVI_TIZEN_CERT:-$HOME/.config/navi-tizen}"
# The TV a script talks to: its argument, else $NAVI_TV, else TV= in $NAVI_CERT/tv.env; nothing when none is known.
navi_tv() {
  if [ -n "${1:-}" ]; then echo "$1"; return; fi
  if [ -n "${NAVI_TV:-}" ]; then echo "$NAVI_TV"; return; fi
  [ -f "$NAVI_CERT/tv.env" ] && sed -n 's/^[[:space:]]*TV[[:space:]]*=//p' "$NAVI_CERT/tv.env" | tail -1 | tr -d "\"' \t\r"
  return 0
}
# Navi's developer server (the UI app's :8765, docs/setup.md) answers only requests with this Mac's developer token
# (header X-Navi-Dev-Token): the TV's build carries the token's SHA-256 (deploy.sh), a build without it has no developer
# server. The token lives in a file (mode 600) and is never printed or put on a command line; the Mac preview has its
# own (build/preview/dev_token). The repo's Python tools read the same files (tools/devtoken.py).
NAVI_DEV_TOKEN="$NAVI_CERT/dev_token"
# navi_dev_hash <token file>: makes the token when the file is missing (32 random bytes as hex), prints its SHA-256.
navi_dev_hash() {
  local f="$1"
  if [ ! -s "$f" ]; then
    mkdir -p "$(dirname "$f")" && chmod 700 "$(dirname "$f")"
    (umask 077 && od -An -tx1 -N32 /dev/urandom | tr -d ' \n' >"$f")
  fi
  chmod 600 "$f"
  tr -d ' \t\r\n' <"$f" | shasum -a 256 | cut -d' ' -f1
}
# navi_dev_curl <token file> <curl arguments…>: curl with the token's header read from a file descriptor; without the file,
# plain curl (the server then answers 401).
navi_dev_curl() {
  local f="$1"; shift
  if [ -s "$f" ]; then curl -H @<(printf 'X-Navi-Dev-Token: %s\n' "$(tr -d ' \t\r\n' <"$f")") "$@"; else curl "$@"; fi
}
